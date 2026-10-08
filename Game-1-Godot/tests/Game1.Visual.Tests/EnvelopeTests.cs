using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json.Nodes;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

// =====================================================================================================================
// THE FIGURE PROBE: what W2d's six files share (PEOPLE_AND_GEAR_BUILD_SPEC 9, 10.1, 11.1 T4/T11/T13/T22/T29/T30).
//
// Every W2d check measures a LOOK the way the game would draw it, never a model of one: the base body and the pieces
// meshed by the unchanged mesher in piece mode (PieceBuilder, LookAssembler), assembled by the one assembler with its
// masking, and CPU-skinned with the people rest layer (or the walk8 / run8 gait poses of spec 3.1.8) through the one
// pose solver. Spec 11.1's "Why these numbers" states the reason for the replica's insistence on meshes: a check that
// rasterises or tests its own primitives has to get every flat cap and every cut right again, and the first scratch model
// of D89 did not. So these files own no geometry: they read meshes, skin them, and measure.
//
// Lives here, in the first of W2d's files, because section 14 gives W2d exactly six files and no helper file; the five
// others reach it as internal types of the same test assembly.
// =====================================================================================================================

/// <summary>One armor item of an outfit: the family of an equipment slot at a step, and the variant index into
/// <see cref="KitFamily.VariantsAt"/> (-1 when the family has none at that step).</summary>
internal sealed record Outfit(string Slot, string Family, int Step, int Variant = -1);

/// <summary>
/// A kit (the shipped humanoid-kit.json, or a fixture made from it by editing the JSON) with everything a look is built
/// from: the PeopleKit (base bodies and lattices), the PieceBuilder, the LookContext (placement parameters and hide rules
/// through LookOutfit.Finish, the one implementation) and a LookAssembler. Meshes and poses are cached by what they are
/// a pure function of (a recipe's hash, a base recipe's hash and the pose's inputs), so a fixture world that leaves a
/// piece or the base body untouched reuses the shipped mesh instead of meshing it again.
/// </summary>
internal sealed class PeopleWorld
{
    internal static readonly ParallelOptions Par = new() { MaxDegreeOfParallelism = 8 };

    private static readonly ConcurrentDictionary<string, Lazy<BaseMesh>> BaseCache = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, Lazy<PieceMesh>> PieceCache = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, Lazy<(BodyRig Rig, BodyRecipe Recipe)>> RigCache = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, Lazy<IReadOnlyList<PosedSkin>>> PoseCache = new(StringComparer.Ordinal);

    public static readonly Lazy<PeopleWorld> Shipped = new(() =>
        new PeopleWorld("shipped", PeopleShipped.Catalog.Value, PeopleShipped.Kit.Value, PeopleShipped.Builder.Value,
                        PeopleShipped.Context.Value));

    private PeopleWorld(string name, KitCatalog kit, PeopleKit people, PieceBuilder builder, LookContext ctx)
    {
        Name = name;
        Kit = kit;
        People = people;
        Builder = builder;
        Ctx = ctx;
        Assembler = new LookAssembler(kit, Cfg, PeopleShipped.Palette.Value, PeopleShipped.Npc.Value.Muted, ctx.Gear.SlotCodes, Par);
    }

    public string Name { get; }
    public KitCatalog Kit { get; }
    public PeopleKit People { get; }
    public PieceBuilder Builder { get; }
    public LookContext Ctx { get; }
    public LookAssembler Assembler { get; }
    public static BodyConfig Cfg => PeopleShipped.Config.Value;

    /// <summary>The shipped humanoid-kit.json as a mutable tree (a fixture edits its own copy).</summary>
    public static JsonObject KitJson()
        => (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(Env.Root, "Definitions.JSON", KitCatalog.FileName)))!;

    /// <summary>A world over the shipped kit edited by <paramref name="edit"/>. The fixture must still load (a fixture
    /// that broke the parser would test the parser, not the rule); its catalog notices are returned for the case to
    /// assert on when the fixture is ABOUT a lint.</summary>
    public static PeopleWorld Fixture(string name, Action<JsonObject> edit) => Fixture(name, edit, out _);

    public static PeopleWorld Fixture(string name, Action<JsonObject> edit, out IReadOnlyList<string> notices)
    {
        var json = KitJson();
        edit(json);
        var kit = KitCatalog.Parse(json.ToJsonString());
        notices = kit.Notices;
        // A fixture's own pieces and families must load: one the catalog refused would be drawn as the marked
        // placeholder, and a case would then be red for the placeholder's sake, not for the rule it is about.
        foreach (var p in kit.Pieces.Values.Where(p => p.Id.StartsWith("test.", StringComparison.Ordinal)))
            Assert.True(p.InvalidReason is null, $"fixture '{name}': piece {p.Id} is invalid: {p.InvalidReason}");
        foreach (var f in kit.Families.Values.SelectMany(fs => fs.Values).Where(f => f.Name.StartsWith("test.", StringComparison.Ordinal)))
            Assert.True(f.InvalidReason is null, $"fixture '{name}': family {f.Name} is invalid: {f.InvalidReason}");
        var people = new PeopleKit(kit, Cfg, Env.Rows, Par);
        return new PeopleWorld(name, kit, people,
                               new PieceBuilder(people, PeopleShipped.Palette.Value, PeopleShipped.Npc.Value.Muted),
                               PeopleShipped.ContextFor(kit));
    }

    // ---- JSON helpers for fixtures --------------------------------------------------------------------------------

    /// <summary>The piece object with this (authored) id in a kit tree.</summary>
    public static JsonObject PieceJson(JsonObject kit, string id)
        => kit["pieces"]!.AsArray().OfType<JsonObject>().Single(p => (string?)p["id"] == id);

    public static JsonObject FamilyJson(JsonObject kit, string slot, string family) => kit["families"]![slot]![family]!.AsObject();

    /// <summary>Adds a piece object to a kit tree (a fixture's own piece).</summary>
    public static void AddPiece(JsonObject kit, string json) => kit["pieces"]!.AsArray().Add(JsonNode.Parse(json));

    // ---- meshes ---------------------------------------------------------------------------------------------------

    public BaseMesh Base(string build, string head)
    {
        var r = People.BaseRecipe(build, head);
        return BaseCache.GetOrAdd($"{r.Hash:x16}|{build}|{head}",
                                  _ => new Lazy<BaseMesh>(() => Assembler.MeshBase(People, build, head))).Value;
    }

    /// <summary>A worn piece meshed at all three LODs. Keyed by the recipe the builder makes (its hash carries every
    /// geometry and palette input, the lattice included) plus the look's own key for the piece, so the mesh served is
    /// exactly the one this world's builder would mesh.</summary>
    public PieceMesh Piece(string build, string head, LookPiece p, bool muted)
    {
        var built = Builder.Build(build, head, p, muted);
        Kit.Pieces.TryGetValue(p.PieceId, out var kp);
        var masks = kp is { InvalidReason: null, Forms.Count: > 0 } && kp.Forms.All(f => f.Kind is KitFormKind.Shell or KitFormKind.Band);
        var key = $"{built.Recipe.Hash:x16}|{built.Recipe.EnemyId}|{p.PieceId}@{p.Material}#{p.Param}|{muted}|{masks}|{p.Layer}|{p.Slot}";
        return PieceCache.GetOrAdd(key, _ => new Lazy<PieceMesh>(() => Assembler.MeshPiece(Builder, build, head, p, muted))).Value;
    }

    // ---- looks ----------------------------------------------------------------------------------------------------

    /// <summary>The material GearLook would give a family's body surface for a preview: the family's base material, or
    /// iron where the family is the item's (material never shapes, T3, so any one material measures every one).</summary>
    public static string BodyMaterial(KitFamily f) => f.BaseMaterial == "item" ? "iron" : f.BaseMaterial;

    /// <summary>The pieces of the outfit, as GearLook lists them, finished by the ONE implementation (hide rules,
    /// placement parameters for this build, the sort): LookOutfit.Finish through PeopleShipped.Finish.</summary>
    public IReadOnlyList<LookPiece> Dress(string build, IEnumerable<Outfit> items, IEnumerable<LookPiece>? extra = null)
    {
        var worn = new List<LookPiece>();
        foreach (var o in items)
        {
            var f = Kit.Families[o.Slot][o.Family];
            worn.AddRange(Kit.PiecesFor(f, o.Step, o.Variant).Select(id => PeopleShipped.Worn(Kit.Pieces[id], BodyMaterial(f))));
        }
        if (extra is not null) worn.AddRange(extra);
        return PeopleShipped.Finish(worn, build, Ctx);
    }

    /// <summary>The rest splay a look takes: its chest family's (spec 3.1.7, D31), else PlayerLook's default.</summary>
    public float SplayOf(IEnumerable<Outfit> items)
    {
        var chest = items.FirstOrDefault(o => o.Slot == "chestplate");
        return chest is null ? PlayerLook.DefaultSplayDeg : (float)Kit.Families["chestplate"][chest.Family].ArmSplayDeg;
    }

    /// <summary>A player look over finished pieces: the kit's player identity, unmuted, the mark on (spec 4.4).</summary>
    public LookRecipe Player(string build, string head, IReadOnlyList<LookPiece> pieces, float splay) => new()
    {
        KitVersion = Kit.KitVersion, Build = build, Head = head, SkinTone = Kit.Player.Skin, HairTone = Kit.Player.HairTone,
        UnderlayerTint = Kit.Player.Underlayer, Muted = false, ArmSplayDeg = splay, Pieces = pieces,
        Held = Array.Empty<HeldLook>(), Flair = Array.Empty<FlairItem>(), Mark = true, DevMarker = false,
        Notices = Array.Empty<string>(),
    };

    /// <summary>An outfit worn by the player (round head unless named), dressed and finished.</summary>
    public LookRecipe Wear(string build, IReadOnlyList<Outfit> items, string head = "round", IEnumerable<LookPiece>? extra = null)
        => Player(build, head, Dress(build, items, extra), SplayOf(items));

    /// <summary>Every family of every armor slot at every step and every variant, worn alone (spec 3.1.8 scope).</summary>
    public IEnumerable<Outfit> EveryFamilyAlone()
    {
        foreach (var (slot, fams) in Kit.Families)
            foreach (var (name, f) in fams)
                for (var step = 1; step <= 4; step++)
                {
                    var n = f.VariantsAt(step).Count;
                    for (var v = n == 0 ? -1 : 0; v < Math.Max(n, 0); v++) yield return new Outfit(slot, name, step, v);
                }
    }

    /// <summary>
    /// Spec 3.1.8's random outfits: every armor slot a family, step and variant drawn by hash from the clearance block's
    /// seed (no RNG: D14 and determinism, 10.1), so the same 200 outfits are drawn on every machine and run.
    /// </summary>
    public IReadOnlyList<Outfit[]> RandomOutfits()
    {
        var c = Kit.Clearance;
        var list = new List<Outfit[]>();
        for (var i = 0; i < c.RandomOutfits; i++)
        {
            var items = new List<Outfit>();
            foreach (var (slot, fams) in Kit.Families)
            {
                var key = $"clearance:{c.RandomSeed}:{i}:{slot}";
                var names = fams.Keys.ToArray();
                var name = names[LookHash.Pick(key + ":family", names.Length)];
                var step = 1 + LookHash.Pick(key + ":step", 4);
                var n = fams[name].VariantsAt(step).Count;
                items.Add(new Outfit(slot, name, step, n == 0 ? -1 : LookHash.Pick(key + ":variant", n)));
            }
            list.Add(items.ToArray());
        }
        return list;
    }

    /// <summary>
    /// Spec 3.1.8's clearance scope for villagers: every role preset at variants 0-3, without and with the veteran bonus
    /// (the preset's step and the step above it, capped by stepBonus.max: steps 1 to 3 over the shipped presets), on a
    /// nation with an emblem, worn props on; then the Battle Master (combat_trainer) built from his own definition.
    /// Held props are separate nodes (spec 5.6) and never part of the look mesh.
    /// </summary>
    public IReadOnlyList<(string Name, LookRecipe Look)> RoleLooks()
    {
        var npc = Ctx.Npc;
        var table = EmblemTable.Build(new[] { "Korsheim", "Stonereach" }, new[] { "guild:hubtown_militia" }, npc);
        var settlement = npc.RoleRules.Single(r => r.Source == "settlementRole");
        var template = npc.RoleRules.Single(r => r.Source == "templateName");
        var list = new List<(string, LookRecipe)>();
        foreach (var (role, preset) in npc.Presets.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (preset.Variants <= 0) continue;   // a "same" alias (crowd) draws another role's preset
            var sr = settlement.Map.FirstOrDefault(kv => kv.Value == role).Key;
            var tn = template.Map.FirstOrDefault(kv => kv.Value == role).Key;
            foreach (var veteran in new[] { false, true })
            {
                var seen = new HashSet<int>();
                for (var i = 0; i < 400 && seen.Count < Math.Min(4, preset.Variants); i++)
                {
                    var seed = $"{role}:{i}";
                    var v = LookHash.Pick(seed + ":v", Math.Max(1, preset.Variants));
                    if (!seen.Add(v)) continue;
                    var facts = new NpcFacts
                    {
                        Id = seed, LookSeed = seed, SettlementRole = sr, TemplateName = sr is null ? tn : null, Nation = "Korsheim",
                        Tags = veteran ? new[] { "veteran" } : Array.Empty<string>(),
                    };
                    list.Add(($"{role} v{v}{(veteran ? " veteran" : "")}", NpcLook.For(facts, Ctx, table, devMarkersOn: false)));
                }
            }
        }
        list.Add(("battle master", BattleMaster()));
        return list;
    }

    /// <summary>The Battle Master (combat_trainer: guard, veteran, the guild:hubtown_militia emblem) from his definition
    /// in M/progression/npcs-3.JSON, as NpcLookTests builds him (spec 3.1.8's named fixture).</summary>
    public LookRecipe BattleMaster()
    {
        var db = new NpcDatabase();
        db.LoadFromFiles(Env.Root);
        var facts = NpcLook.FactsOf(db.Npcs["combat_trainer"]);
        var table = EmblemTable.Build(new[] { "Korsheim", "Stonereach" }, new[] { "guild:hubtown_militia" }, Ctx.Npc);
        return NpcLook.For(facts, Ctx, table, devMarkersOn: false);
    }

    // ---- assembly -------------------------------------------------------------------------------------------------

    public Figure Assemble(LookRecipe look, int lod)
    {
        var b = Base(look.Build, look.Head);
        var meshes = look.Pieces.Select(p => Piece(look.Build, look.Head, p, look.Muted)).ToArray();
        return new Figure(this, look, lod, b, meshes, () =>
        {
            var arrays = Assembler.Assemble(look, b, meshes, lod, out _, out var sources);
            return (arrays, sources);
        });
    }

    // ---- poses (spec 3.1.8 clearance poses; 5.7's rest layer) ----------------------------------------------------

    private (BodyRig Rig, BodyRecipe Recipe) RigOf(string build, string head)
    {
        var b = Base(build, head);
        return RigCache.GetOrAdd($"{b.Recipe.Hash:x16}", _ => new Lazy<(BodyRig, BodyRecipe)>(() => (Assembler.Rig(b), b.Recipe))).Value;
    }

    private const float Dt = 1f / 60f;

    private PeopleInput PeopleOf(float splay) => new()
    {
        Motion = PeopleMotion.From(Kit.Motion), BindSplayDeg = (float)Kit.BindSplayDeg, ArmSplayDeg = splay, FacingOverrideDeg = 0f,
    };

    private static PoseInput InputOf(PeopleInput people) => new()
    {
        Dt = Dt, CameraDistance = 5f, SpeedNominal = 6f, HpFrac = 1f, Alive = true, Ai = BodyAiState.Idle,
        Phase = BodyAttackPhase.Idle, StrikeU = float.NaN, StatusHue = Colors.White, People = people,
    };

    private static float Ground(double x, double z) => 0f;

    /// <summary>
    /// The rest pose (spec 9.1, 5.7): speed 0, the people rest layer lowering the bound A-pose arm to the look's splay.
    /// Thirty ticks from phase seed 0, so the idle settles and the pose is one fixed frame on every run.
    /// </summary>
    public PosedSkin Rest(string build, string head, float splay)
        => PoseCache.GetOrAdd($"{Base(build, head).Recipe.Hash:x16}|rest|{splay.ToString("R", CultureInfo.InvariantCulture)}", _ =>
            new Lazy<IReadOnlyList<PosedSkin>>(() =>
            {
                var (rig, recipe) = RigOf(build, head);
                var s = new BodyPoseSolver(rig, recipe, Cfg, 0f, SpawnReason.Streamed);
                var input = InputOf(PeopleOf(splay));
                for (var t = 1; t <= 30; t++) { input.Tick = t; s.Solve(input, Ground); }
                return new[] { new PosedSkin("rest", SkinOf(s, rig)) };
            })).Value[0];

    /// <summary>
    /// walk8 or run8 (spec 3.1.8): Walk at 1.5 tiles/s or Run at 6 tiles/s, sampled at gait phases 0, 0.125, ..., 0.875.
    /// After two seconds of warm-up the solver's own gait phase (GaitPhase, the phase the legs read) is followed for one
    /// whole cycle, and for each target the tick whose phase lies nearest it is kept, so the eight frames are the gait's
    /// own eight phases, not eight frames of the clock.
    /// </summary>
    public IReadOnlyList<PosedSkin> Gait(string build, string head, float splay, bool run)
        => PoseCache.GetOrAdd($"{Base(build, head).Recipe.Hash:x16}|{(run ? "run8" : "walk8")}|{splay.ToString("R", CultureInfo.InvariantCulture)}", _ =>
            new Lazy<IReadOnlyList<PosedSkin>>(() =>
            {
                var (rig, recipe) = RigOf(build, head);
                var s = new BodyPoseSolver(rig, recipe, Cfg, 0f, SpawnReason.Streamed);
                var speed = run ? 6f : 1.5f;
                var people = PeopleOf(splay);
                people.Gait = run ? PeopleGait.Run : PeopleGait.Walk;
                people.TravelWorld = new Vector3(speed, 0f, 0f);
                var input = InputOf(people);
                var tick = 0;
                void Step() { tick++; input.Tick = tick; input.RootWorld += new Vector3(speed, 0f, 0f) * Dt; s.Solve(input, Ground); }
                for (var i = 0; i < 120; i++) Step();
                var start = s.GaitPhase;
                var frames = new List<(double Phase, Transform3D[] Skin)>();
                while (s.GaitPhase - start < 1.0 && tick < 2000)
                {
                    Step();
                    frames.Add((s.GaitPhase - Math.Floor(s.GaitPhase), SkinOf(s, rig)));
                }
                Assert.True(s.GaitPhase - start >= 1.0, $"the {(run ? "run" : "walk")} gait did not complete a cycle in {tick} ticks");
                var name = run ? "run8" : "walk8";
                return Enumerable.Range(0, 8).Select(k =>
                {
                    var target = k / 8.0;
                    var best = frames.OrderBy(f => Math.Min(Math.Abs(f.Phase - target), 1 - Math.Abs(f.Phase - target))).First();
                    return new PosedSkin($"{name}@{target:0.###}", best.Skin);
                }).ToArray();
            })).Value;

    /// <summary>The hard poses of the clearance block, in its order: rest, walk8's eight, run8's eight.</summary>
    public IReadOnlyList<PosedSkin> HardPoses(string build, string head, float splay)
    {
        var list = new List<PosedSkin>();
        foreach (var name in Kit.Clearance.HardPoses)
        {
            if (name == "rest") list.Add(Rest(build, head, splay));
            else if (name == "walk8") list.AddRange(Gait(build, head, splay, run: false));
            else if (name == "run8") list.AddRange(Gait(build, head, splay, run: true));
            else throw new InvalidOperationException($"clearance.hardPoses names '{name}', which this probe does not pose");
        }
        return list;
    }

    /// <summary>The skin matrix of every joint this tick: JointGlobal (body space) times the joint's bind, exactly what
    /// the GPU applies through the Skeleton3D and the Skin (BodyAssets.ToSkin: bind = Identity.Translated(-pivot)).</summary>
    private static Transform3D[] SkinOf(BodyPoseSolver s, BodyRig rig)
    {
        var g = s.JointGlobals;
        var m = new Transform3D[rig.JointCount];
        for (var j = 0; j < m.Length; j++) m[j] = g[j] * rig.Binds[j];
        return m;
    }
}

/// <summary>A named pose: one skin matrix per joint, in body space (x forward, y up, z the right side).</summary>
internal sealed record PosedSkin(string Name, Transform3D[] Skin);

/// <summary>Linear blend skinning of mesh arrays on the CPU, as the GPU skins them: four weighted joints per vertex.</summary>
internal static class CpuSkin
{
    public static (Vector3[] P, Vector3[] N) Apply(BodyArrays a, Transform3D[] skin)
    {
        var n = a.Positions.Length;
        var p = new Vector3[n];
        var nn = new Vector3[n];
        if (n == 0) return (p, nn);
        var k = a.Bones.Length / n;
        for (var v = 0; v < n; v++)
        {
            Vector3 sp = Vector3.Zero, sn = Vector3.Zero;
            var wsum = 0f;
            for (var i = 0; i < k; i++)
            {
                var w = a.Weights[v * k + i];
                if (w == 0f) continue;
                var m = skin[a.Bones[v * k + i]];
                sp += (m * a.Positions[v]) * w;
                sn += (m.Basis * a.Normals[v]) * w;
                wsum += w;
            }
            p[v] = wsum > 0f ? sp / wsum : a.Positions[v];
            nn[v] = sn.LengthSquared() > 1e-20f ? sn.Normalized() : a.Normals[v];
        }
        return (p, nn);
    }

    /// <summary>The joint each vertex is weighted MOST to (D37's rule), ties to the lower index.</summary>
    public static int[] DominantJoint(BodyArrays a)
    {
        var n = a.Positions.Length;
        var d = new int[n];
        if (n == 0) return d;
        var k = a.Bones.Length / n;
        for (var v = 0; v < n; v++)
        {
            var best = -1f;
            for (var i = 0; i < k; i++)
            {
                var w = a.Weights[v * k + i];
                if (w > best || (w == best && a.Bones[v * k + i] < d[v])) { best = w; d[v] = a.Bones[v * k + i]; }
            }
        }
        return d;
    }
}

/// <summary>
/// One assembled look at one LOD, with where each output vertex came from (AssemblySources: -1 the base body, else an
/// index into Look.Pieces) and the piece meshes it was assembled from (unmasked, for the per-piece checks).
/// </summary>
internal sealed class Figure
{
    private readonly Lazy<(BodyArrays Arrays, AssemblySources Sources)> _assembled;

    /// <summary>The assembly runs on first use of <see cref="Arrays"/> or <see cref="Sources"/>: the per-piece checks
    /// read the source meshes only and never pay for the masking.</summary>
    public Figure(PeopleWorld world, LookRecipe look, int lod, BaseMesh b, PieceMesh[] meshes, Func<(BodyArrays, AssemblySources)> assemble)
    {
        World = world; Look = look; Lod = lod; Base = b; Meshes = meshes;
        _assembled = new Lazy<(BodyArrays, AssemblySources)>(assemble);
    }

    public PeopleWorld World { get; }
    public LookRecipe Look { get; }
    public int Lod { get; }
    public BaseMesh Base { get; }
    public PieceMesh[] Meshes { get; }
    public BodyArrays Arrays => _assembled.Value.Arrays;
    public AssemblySources Sources => _assembled.Value.Sources;

    /// <summary>Tiles per plan unit: the build's fit (the base recipe's Unit).</summary>
    public float Unit => Base.Recipe.Unit;

    public LookPiece? PieceAt(int v) => Sources.Mesh[v] < 0 ? null : Look.Pieces[Sources.Mesh[v]];

    /// <summary>The layer of a vertex's source: 0 for the base body, else the piece's (spec 3.1.3).</summary>
    public int LayerAt(int v) => Sources.Mesh[v] < 0 ? 0 : Look.Pieces[Sources.Mesh[v]].Layer;

    public KitPiece? KitPieceAt(int v) => PieceAt(v) is { } p && World.Kit.Pieces.TryGetValue(p.PieceId, out var kp) ? kp : null;

    public (Vector3[] P, Vector3[] N) Posed(PosedSkin pose) => CpuSkin.Apply(Arrays, pose.Skin);

    public PosedSkin Rest() => World.Rest(Look.Build, Look.Head, Look.ArmSplayDeg);

    public IReadOnlyList<PosedSkin> HardPoses() => World.HardPoses(Look.Build, Look.Head, Look.ArmSplayDeg);

    /// <summary>The look's triangles (solid then flame), three indices each.</summary>
    public int[] Triangles => Arrays.IndicesCcw.Concat(Arrays.FlameIndicesCcw).ToArray();
}

/// <summary>
/// One figure in one pose, per SOURCE mesh (the base body and each worn piece, unmasked, at the figure's LOD), with
/// triangle hierarchies built on first use. The per-piece checks (T22's penetration, T30's enclosure and burial, T4's
/// standing proud) measure a piece against the pieces and base parts under it, so they read the pieces whole: masking
/// removes only what is already inside an outer shell and never changes whether a piece clears another.
/// </summary>
internal sealed class PosedLook
{
    private readonly Figure _f;
    private readonly Lazy<(Vector3[] P, Vector3[] N)> _base;
    private readonly Lazy<(Vector3[] P, Vector3[] N)>[] _pieces;
    private readonly ConcurrentDictionary<int, TriBvh> _pieceBvh = new();
    private readonly ConcurrentDictionary<string, TriBvh> _regionBvh = new(StringComparer.Ordinal);

    public PosedLook(Figure f, PosedSkin pose)
    {
        _f = f;
        Pose = pose;
        _base = new(() => CpuSkin.Apply(f.Base.Lod(f.Lod), pose.Skin));
        _pieces = f.Meshes.Select(m => new Lazy<(Vector3[] P, Vector3[] N)>(() => CpuSkin.Apply(m.Lod(f.Lod), pose.Skin))).ToArray();
    }

    public PosedSkin Pose { get; }
    public Figure Figure => _f;
    public int Count => _pieces.Length;
    public LookPiece Piece(int i) => _f.Look.Pieces[i];
    public KitPiece Kit(int i) => _f.World.Kit.Pieces[_f.Look.Pieces[i].PieceId];
    public Vector3[] Points(int i) => _pieces[i].Value.P;
    public Vector3[] BasePoints => _base.Value.P;
    public Vector3[] BaseNormals => _base.Value.N;

    /// <summary>The whole base body (every triangle of its unmasked mesh at the figure's LOD), posed.</summary>
    public TriBvh BaseBvh => _pieceBvh.GetOrAdd(-1, _ =>
    {
        var a = _f.Base.Lod(_f.Lod);
        return new TriBvh(_base.Value.P, _base.Value.N, a.IndicesCcw.Concat(a.FlameIndicesCcw).ToArray());
    });

    public TriBvh PieceBvh(int i) => _pieceBvh.GetOrAdd(i, _ =>
    {
        var a = _f.Meshes[i].Lod(_f.Lod);
        return new TriBvh(_pieces[i].Value.P, _pieces[i].Value.N, a.IndicesCcw.Concat(a.FlameIndicesCcw).ToArray());
    });

    /// <summary>The base body's triangles of one part (region and side), posed.</summary>
    public TriBvh RegionBvh(string part) => _regionBvh.GetOrAdd(part, p =>
        new TriBvh(_base.Value.P, _base.Value.N, PieceParts.BaseTriangles(_f.Base, p, _f.Lod)));

    /// <summary>The base body's vertex indices of one part (region and side).</summary>
    public IEnumerable<int> RegionVertices(string part)
    {
        var (region, side) = PieceParts.Region(part);
        var a = _f.Base.Lod(_f.Lod);
        var kinds = _f.Base.Kinds[_f.Lod]!;
        for (var v = 0; v < kinds.Length; v++)
            if (kinds[v] == (byte)region && (side == 0 || Math.Sign(a.Positions[v].Z) == side)) yield return v;
    }

    /// <summary>The parts a piece lies on (PieceParts.Of).</summary>
    public IReadOnlySet<string> PartsOf(int i) => PieceParts.Of(_f.World.Kit, Kit(i));

    /// <summary>
    /// What lies under piece i (spec 3.1.8's "shell on the base part it is seated on or anchored to"): every shell piece
    /// of the look (layers 0-3: hair, garment shells, over-garments, bands) whose own base part is one of i's parts, and
    /// the base body's region of each of i's parts. The base is the innermost surface (spec 3.1.3 layer 0): a panel over a
    /// bare leg clears the leg, as one over trousers clears the trousers. A part the piece encloses (PieceParts.Encloses)
    /// is not under it.
    /// </summary>
    public IEnumerable<(string Name, TriBvh Bvh)> Under(int i)
    {
        var parts = PartsOf(i).Except(PieceParts.Encloses(Kit(i))).ToHashSet(StringComparer.Ordinal);
        foreach (var part in parts.OrderBy(p => p, StringComparer.Ordinal))
            if (PieceParts.Region(part).Region != PeopleVertexKind.Other)
            {
                var bvh = RegionBvh(part);
                if (!bvh.Empty) yield return ("base." + part, bvh);
            }
        for (var j = 0; j < Count; j++)
        {
            if (j == i || Piece(j).Layer > 3) continue;
            if (!PieceParts.Of(_f.World.Kit, Kit(j)).Overlaps(parts)) continue;
            var bvh = PieceBvh(j);
            if (!bvh.Empty) yield return (Piece(j).PieceId, bvh);
        }
    }
}

/// <summary>
/// The kit's base-body geometry the width estimate reads (spec 9.1): a bone's rest polyline in plan units, parameterised
/// by arc length (the spec's own numbers for a point "at arm s" are this polyline's: at s 0.82 the hanging arm's drop is
/// 0.346 and its forward offset 0.023, the table's 0.344 and 0.022), and a loft's radius at s from its profile keys.
/// </summary>
internal static class KitShape
{
    public static (double X, double Y, double Z) At(IReadOnlyList<(double X, double Y, double Z)> ctrl, double s)
    {
        var len = new double[ctrl.Count];
        for (var i = 1; i < ctrl.Count; i++)
        {
            var (ax, ay, az) = ctrl[i - 1];
            var (bx, by, bz) = ctrl[i];
            len[i] = len[i - 1] + Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay) + (bz - az) * (bz - az));
        }
        var at = Math.Clamp(s, 0, 1) * len[^1];
        for (var i = 1; i < ctrl.Count; i++)
            if (at <= len[i] || i == ctrl.Count - 1)
            {
                var seg = len[i] - len[i - 1];
                var t = seg <= 1e-12 ? 0 : (at - len[i - 1]) / seg;
                var (ax, ay, az) = ctrl[i - 1];
                var (bx, by, bz) = ctrl[i];
                return (ax + (bx - ax) * t, ay + (by - ay) * t, az + (bz - az) * t);
            }
        return ctrl[^1];
    }

    public static IReadOnlyList<(double X, double Y, double Z)> Hang(KitCatalog kit) => kit.HangCtrl.Select(v => (v.X, v.Y, v.Z)).ToArray();

    public static IReadOnlyList<(double X, double Y, double Z)> BoneCtrl(KitCatalog kit, string boneId)
    {
        var bone = kit.Base["bones"]!.AsArray().OfType<JsonObject>().Single(b => (string?)b["id"] == boneId);
        return bone["ctrl"]!.AsArray().Select(c => ((double)c![0]!, (double)c[1]!, (double)c[2]!)).ToArray();
    }

    /// <summary>A base loft's half-WIDTH (b, the lateral axis, spec 3.1.1) at s, linear between its profile keys.</summary>
    public static double LoftB(KitCatalog kit, string partId, double s)
    {
        var part = kit.Base["parts"]!.AsArray().OfType<JsonObject>().Single(p => (string?)p["id"] == partId);
        var keys = part["prof"]!.AsArray().Select(k => ((double)k![0]!, (double)k[2]!)).ToArray();
        if (s <= keys[0].Item1) return keys[0].Item2;
        for (var i = 1; i < keys.Length; i++)
            if (s <= keys[i].Item1)
                return keys[i - 1].Item2 + (keys[i].Item2 - keys[i - 1].Item2) * (s - keys[i - 1].Item1) / (keys[i].Item1 - keys[i - 1].Item1);
        return keys[^1].Item2;
    }

    /// <summary>A base blob's radii.</summary>
    public static (double X, double Y, double Z) BlobRadii(KitCatalog kit, string partId)
    {
        var part = kit.Base["parts"]!.AsArray().OfType<JsonObject>().Single(p => (string?)p["id"] == partId);
        var r = part["radii"]!.AsArray();
        return ((double)r[0]!, (double)r[1]!, (double)r[2]!);
    }

    /// <summary>The s along a bone's rest polyline where it reaches height y (plan units), by bisection.</summary>
    public static double SAtHeight(IReadOnlyList<(double X, double Y, double Z)> ctrl, double y)
    {
        double lo = 0, hi = 1;
        for (var i = 0; i < 60; i++)
        {
            var mid = (lo + hi) / 2;
            if (At(ctrl, mid).Y > y) lo = mid; else hi = mid;
        }
        return (lo + hi) / 2;
    }

    /// <summary>One form of a piece, by kind (the first of that kind).</summary>
    public static KitForm Form(KitCatalog kit, string pieceId, KitFormKind kind) => kit.Pieces[pieceId].Forms.First(f => f.Kind == kind);

    public static double Num(KitForm f, string key) => (double)f.Json[key]!;

    /// <summary>A panel's side in degrees from the front toward outer (spec 3.1.5: front 0, outer 90, back 180).</summary>
    public static double Side(KitForm panel)
    {
        var n = panel.Json["side"]!;
        if (n is JsonValue v && v.TryGetValue<string>(out var word))
            return word switch { "front" => 0, "outer" => 90, "back" => 180, _ => throw new FormatException($"panel side '{word}'") };
        return (double)n;
    }

    /// <summary>A layer-1 shell's t at s (the piece's first shell form).</summary>
    public static double ShellT(KitCatalog kit, string pieceId, double s) => Form(kit, pieceId, KitFormKind.Shell).ValueAt(s);
}

/// <summary>
/// A bounding-volume hierarchy over a triangle set (posed positions and normals), for the two queries the W2d checks
/// make: every hit of a ray (T29, the tabard rays of T30, the outline replica) and the signed distance from a point to the
/// set (T22's penetration, T30's enclosure and burial, T4's standing proud). The sign is the ANGLE-WEIGHTED PSEUDO-NORMAL
/// of the closest feature (Baerentzen and Aanaes): the triangle's own normal when the closest point is inside a face, the
/// sum of the two faces' normals on an edge, the angle-weighted sum of the incident faces' normals at a vertex. On a closed
/// mesh that sign is exact. Not every set here is closed: a base-body region is cut out of the body, and a band demoted
/// to DETAIL may be an open ring (the mail belt, one lattice cell tall, called a point 0.4 tiles below it "inside" by its
/// rim's normal). So every INSIDE verdict is confirmed by the generalised winding number (the solid angle the set
/// subtends, over 4 pi; Jacobson et al. 2013): at least one half is inside, on an open set as on a closed one, and on
/// overlapping closed solids (the base's DETAIL limbs inside its torso) the count only grows. Outside verdicts are not
/// re-checked, which keeps the cost to the few points that matter. Faces are oriented by the mesh's own vertex normals
/// (the winding whose normals agree with them is outward), so the convention of IndicesCcw is never assumed.
/// </summary>
internal sealed class TriBvh
{
    private readonly Vector3[] _p;
    private readonly Vector3[] _n;
    private readonly int[] _v;       // three vertex indices per triangle
    private readonly int[] _tag;     // the caller's tag per triangle
    private readonly int[] _order;   // triangles in leaf order
    private readonly List<Node> _nodes = new();
    private readonly Vector3[] _fn;                    // oriented face normals
    private readonly Dictionary<int, Vector3> _vn;     // angle-weighted vertex pseudo-normals
    private readonly Dictionary<long, Vector3> _en;    // edge pseudo-normals (sum of the faces on the edge)
    private readonly bool _flip;                       // the stored winding is inward: swap two corners to orient it

    private static long EdgeKey(int a, int b) => a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;

    private struct Node
    {
        public Vector3 Min, Max;
        public int Left, Right, Start, Count;
    }

    public readonly record struct Hit(float T, int Tri, int Tag, bool Front, Vector3 Normal);

    public TriBvh(Vector3[] positions, Vector3[] normals, IReadOnlyList<int> triangles, IReadOnlyList<int>? tags = null)
    {
        _p = positions;
        _n = normals;
        _v = triangles.ToArray();
        var count = _v.Length / 3;
        _tag = tags?.ToArray() ?? new int[count];
        _order = Enumerable.Range(0, count).ToArray();
        // Face normals, oriented as a whole by the vertex normals, then the vertex and edge pseudo-normals.
        _fn = new Vector3[count];
        var agree = 0.0;
        for (var t = 0; t < count; t++)
        {
            var a = _p[_v[3 * t]]; var b = _p[_v[3 * t + 1]]; var c = _p[_v[3 * t + 2]];
            var cr = (b - a).Cross(c - a);
            _fn[t] = cr.LengthSquared() > 1e-30f ? cr.Normalized() : Vector3.Zero;
            agree += _fn[t].Dot(_n[_v[3 * t]] + _n[_v[3 * t + 1]] + _n[_v[3 * t + 2]]);
        }
        _flip = agree < 0;
        if (_flip) for (var t = 0; t < count; t++) _fn[t] = -_fn[t];
        _vn = new Dictionary<int, Vector3>();
        _en = new Dictionary<long, Vector3>();
        for (var t = 0; t < count; t++)
            for (var k = 0; k < 3; k++)
            {
                int i0 = _v[3 * t + k], i1 = _v[3 * t + (k + 1) % 3], i2 = _v[3 * t + (k + 2) % 3];
                var e1 = _p[i1] - _p[i0]; var e2 = _p[i2] - _p[i0];
                var ang = e1.LengthSquared() > 1e-30f && e2.LengthSquared() > 1e-30f ? e1.Normalized().AngleTo(e2.Normalized()) : 0f;
                _vn[i0] = _vn.GetValueOrDefault(i0) + _fn[t] * ang;
                var key = EdgeKey(i0, i1);
                _en[key] = _en.GetValueOrDefault(key) + _fn[t];
            }
        var cent = new Vector3[count];
        for (var t = 0; t < count; t++) cent[t] = (_p[_v[3 * t]] + _p[_v[3 * t + 1]] + _p[_v[3 * t + 2]]) / 3f;
        if (count > 0) Build(0, count, cent);
    }

    public int Count => _v.Length / 3;
    public bool Empty => _v.Length == 0;

    /// <summary>Whether a point lies inside the set's bounding box grown by <paramref name="margin"/>: a point outside it
    /// cannot be inside the surface, so the inside tests skip it without a nearest-point search.</summary>
    public bool NearBox(Vector3 q, float margin)
        => _nodes.Count > 0 && BoxDist2(q, _nodes[0].Min, _nodes[0].Max) <= margin * margin;

    /// <summary>Whether two sets' bounding boxes, each grown by <paramref name="margin"/>, overlap.</summary>
    public bool BoxesOverlap(TriBvh other, float margin)
    {
        if (_nodes.Count == 0 || other._nodes.Count == 0) return false;
        var a = _nodes[0]; var b = other._nodes[0];
        return a.Min.X - margin <= b.Max.X && b.Min.X - margin <= a.Max.X && a.Min.Y - margin <= b.Max.Y && b.Min.Y - margin <= a.Max.Y
               && a.Min.Z - margin <= b.Max.Z && b.Min.Z - margin <= a.Max.Z;
    }

    private int Build(int start, int count, Vector3[] cent)
    {
        var node = new Node { Start = start, Count = count, Left = -1, Right = -1 };
        Vector3 min = new(float.MaxValue, float.MaxValue, float.MaxValue), max = -min;
        Vector3 cmin = min, cmax = max;
        for (var i = start; i < start + count; i++)
        {
            var t = _order[i];
            for (var k = 0; k < 3; k++) { var q = _p[_v[3 * t + k]]; min = min.Min(q); max = max.Max(q); }
            cmin = cmin.Min(cent[t]); cmax = cmax.Max(cent[t]);
        }
        node.Min = min; node.Max = max;
        var index = _nodes.Count;
        _nodes.Add(node);
        if (count <= 6) return index;
        var ext = cmax - cmin;
        var axis = ext.X >= ext.Y && ext.X >= ext.Z ? 0 : ext.Y >= ext.Z ? 1 : 2;
        var keys = new float[count];
        var items = new int[count];
        for (var i = 0; i < count; i++) { items[i] = _order[start + i]; keys[i] = cent[items[i]][axis]; }
        Array.Sort(keys, items);
        Array.Copy(items, 0, _order, start, count);
        var half = count / 2;
        var left = Build(start, half, cent);
        var right = Build(start + half, count - half, cent);
        node.Left = left; node.Right = right; node.Count = 0;
        _nodes[index] = node;
        return index;
    }

    /// <summary>Every intersection of the ray o + t d (t &gt; 0) with the set, unsorted. Front means the ray enters the
    /// surface there (it travels against the oriented face normal, which the hit carries).</summary>
    public void Hits(Vector3 o, Vector3 d, List<Hit> into)
    {
        if (_nodes.Count == 0) return;
        var inv = new Vector3(1f / d.X, 1f / d.Y, 1f / d.Z);
        var stack = new Stack<int>();
        stack.Push(0);
        while (stack.Count > 0)
        {
            var node = _nodes[stack.Pop()];
            if (!RayBox(o, inv, node.Min, node.Max)) continue;
            if (node.Left < 0)
            {
                for (var i = node.Start; i < node.Start + node.Count; i++)
                {
                    var t = _order[i];
                    if (RayTri(o, d, t, out var dist, out var u, out var v))
                    {
                        into.Add(new Hit(dist, t, _tag[t], _fn[t].Dot(d) < 0f, _fn[t]));
                    }
                }
                continue;
            }
            stack.Push(node.Left);
            stack.Push(node.Right);
        }
    }

    private static bool RayBox(Vector3 o, Vector3 inv, Vector3 min, Vector3 max)
    {
        float t0 = 0f, t1 = float.MaxValue;
        for (var a = 0; a < 3; a++)
        {
            var ta = (min[a] - o[a]) * inv[a];
            var tb = (max[a] - o[a]) * inv[a];
            if (ta > tb) (ta, tb) = (tb, ta);
            t0 = Math.Max(t0, ta);
            t1 = Math.Min(t1, tb);
            if (t0 > t1) return false;
        }
        return true;
    }

    private bool RayTri(Vector3 o, Vector3 d, int t, out float dist, out float u, out float v)
    {
        dist = u = v = 0f;
        var a = _p[_v[3 * t]];
        var e1 = _p[_v[3 * t + 1]] - a;
        var e2 = _p[_v[3 * t + 2]] - a;
        var pv = d.Cross(e2);
        var det = e1.Dot(pv);
        if (Math.Abs(det) < 1e-14f) return false;
        var inv = 1f / det;
        var tv = o - a;
        u = tv.Dot(pv) * inv;
        if (u < 0f || u > 1f) return false;
        var qv = tv.Cross(e1);
        v = d.Dot(qv) * inv;
        if (v < 0f || u + v > 1f) return false;
        dist = e2.Dot(qv) * inv;
        return dist > 1e-7f;
    }

    /// <summary>The signed distance from <paramref name="q"/> to the set (positive outside), the triangle it was measured
    /// to, and that triangle's tag. +inf on an empty set.</summary>
    public (float Signed, int Tri, int Tag) Signed(Vector3 q)
    {
        if (_nodes.Count == 0) return (float.PositiveInfinity, -1, -1);
        var best = float.MaxValue;
        var bestTri = -1;
        var bestFeature = 0;
        Vector3 bestC = default;
        var stack = new Stack<int>();
        stack.Push(0);
        while (stack.Count > 0)
        {
            var node = _nodes[stack.Pop()];
            if (BoxDist2(q, node.Min, node.Max) >= best) continue;
            if (node.Left < 0)
            {
                for (var i = node.Start; i < node.Start + node.Count; i++)
                {
                    var t = _order[i];
                    var (c, feature) = Closest(q, _p[_v[3 * t]], _p[_v[3 * t + 1]], _p[_v[3 * t + 2]]);
                    var d2 = (q - c).LengthSquared();
                    if (d2 < best) { best = d2; bestTri = t; bestC = c; bestFeature = feature; }
                }
                continue;
            }
            var l = _nodes[node.Left];
            var r = _nodes[node.Right];
            var dl = BoxDist2(q, l.Min, l.Max);
            var dr = BoxDist2(q, r.Min, r.Max);
            if (dl < dr) { stack.Push(node.Right); stack.Push(node.Left); }
            else { stack.Push(node.Left); stack.Push(node.Right); }
        }
        int va = _v[3 * bestTri], vb = _v[3 * bestTri + 1], vc = _v[3 * bestTri + 2];
        var n = bestFeature switch
        {
            1 => _vn[va], 2 => _vn[vb], 3 => _vn[vc],
            4 => _en[EdgeKey(va, vb)], 5 => _en[EdgeKey(va, vc)], 6 => _en[EdgeKey(vb, vc)],
            _ => _fn[bestTri],
        };
        var dist = MathF.Sqrt(best);
        var inside = (q - bestC).Dot(n) < 0f && Winding(q) >= 0.5;
        return (inside ? -dist : dist, bestTri, _tag[bestTri]);
    }

    /// <summary>The generalised winding number of the set at q: the sum of every oriented triangle's solid angle seen
    /// from q, over 4 pi (Van Oosterom and Strackee's formula), in double precision.</summary>
    public double Winding(Vector3 q)
    {
        var sum = 0.0;
        for (var t = 0; t < _v.Length / 3; t++)
        {
            var pa = _p[_v[3 * t]]; var pb = _p[_v[3 * t + 1]]; var pc = _p[_v[3 * t + 2]];
            if (_flip) (pb, pc) = (pc, pb);
            double ax = pa.X - q.X, ay = pa.Y - q.Y, az = pa.Z - q.Z;
            double bx = pb.X - q.X, by = pb.Y - q.Y, bz = pb.Z - q.Z;
            double cx = pc.X - q.X, cy = pc.Y - q.Y, cz = pc.Z - q.Z;
            double la = Math.Sqrt(ax * ax + ay * ay + az * az), lb = Math.Sqrt(bx * bx + by * by + bz * bz), lc = Math.Sqrt(cx * cx + cy * cy + cz * cz);
            var det = ax * (by * cz - bz * cy) - ay * (bx * cz - bz * cx) + az * (bx * cy - by * cx);
            var den = la * lb * lc + (ax * bx + ay * by + az * bz) * lc + (bx * cx + by * cy + bz * cz) * la + (cx * ax + cy * ay + cz * az) * lb;
            sum += 2 * Math.Atan2(det, den);
        }
        return sum / (4 * Math.PI);
    }

    private static float BoxDist2(Vector3 q, Vector3 min, Vector3 max)
    {
        var dx = Math.Max(Math.Max(min.X - q.X, 0f), q.X - max.X);
        var dy = Math.Max(Math.Max(min.Y - q.Y, 0f), q.Y - max.Y);
        var dz = Math.Max(Math.Max(min.Z - q.Z, 0f), q.Z - max.Z);
        return dx * dx + dy * dy + dz * dz;
    }

    /// <summary>The point of triangle abc closest to p, and the feature it lies on: 1-3 the vertex a, b or c, 4-6 the
    /// edge ab, ac or bc, 0 the face (Ericson, Real-Time Collision Detection 5.1.5).</summary>
    private static (Vector3 C, int Feature) Closest(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        var ab = b - a; var ac = c - a; var ap = p - a;
        float d1 = ab.Dot(ap), d2 = ac.Dot(ap);
        if (d1 <= 0f && d2 <= 0f) return (a, 1);
        var bp = p - b;
        float d3 = ab.Dot(bp), d4 = ac.Dot(bp);
        if (d3 >= 0f && d4 <= d3) return (b, 2);
        var vc = d1 * d4 - d3 * d2;
        if (vc <= 0f && d1 >= 0f && d3 <= 0f) return (a + ab * (d1 / (d1 - d3)), 4);
        var cp = p - c;
        float d5 = ab.Dot(cp), d6 = ac.Dot(cp);
        if (d6 >= 0f && d5 <= d6) return (c, 3);
        var vb = d5 * d2 - d1 * d6;
        if (vb <= 0f && d2 >= 0f && d6 <= 0f) return (a + ac * (d2 / (d2 - d6)), 5);
        var va = d3 * d6 - d5 * d4;
        if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f) return (b + (c - b) * ((d4 - d3) / ((d4 - d3) + (d5 - d6))), 6);
        var denom = 1f / (va + vb + vc);
        return (a + ab * (vb * denom) + ac * (vc * denom), 0);
    }
}

/// <summary>
/// The parts a piece lies on (spec 3.1.5): a shell's or band's base part, a tube's bone, a panel's leg, a seat's part,
/// an anchor's blob, a joint's bone; side-resolved ("arm.X" on the right piece is arm.R). What T22 and T30 call "the
/// shell it sits on" is a shell whose own base part is one of these, and the base body's region of the same part.
/// </summary>
internal static class PieceParts
{
    public static IReadOnlySet<string> Of(KitCatalog kit, KitPiece p)
    {
        var side = p.Side.Length > 0 ? p.Side : p.Id.EndsWith(".L", StringComparison.Ordinal) ? "L" : "R";
        // ".X" is the authored side wherever it stands: a part ("arm.X") or a joint ("leg.X.0").
        string S(string id) => id.EndsWith(".X", StringComparison.Ordinal) ? id[..^1] + side : id.Replace(".X.", "." + side + ".", StringComparison.Ordinal);
        static string BoneOfJoint(string j) => j.Length > 2 && j[^2] == '.' && char.IsDigit(j[^1]) ? j[..^2] : j;
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in p.Forms)
        {
            switch (f.Kind)
            {
                case KitFormKind.Cut: continue;
                case KitFormKind.Shell or KitFormKind.Band: set.Add(S(f.Base)); continue;
                case KitFormKind.Tube: set.Add(S(f.Bone)); continue;
                case KitFormKind.Panel: set.Add(BoneOfJoint(S(f.Joint))); continue;
            }
            if (f.Place is not { } pl) continue;
            switch (pl.Mode)
            {
                case "seat" or "anchor": set.Add(S(pl.Target)); break;
                case "joint": set.Add(BoneOfJoint(S(pl.Target))); break;
                case "panelEdge":
                    if (kit.Pieces.TryGetValue(S(pl.Target), out var host)) set.UnionWith(Of(kit, host));
                    break;
            }
        }
        return set;
    }

    /// <summary>
    /// The parts a rigid piece ENCLOSES (spec 3.1.3 layer 4: "seated ... or enclosing a named blob (R+)"): its `covers`
    /// part, and the blob of every anchored form sized from that blob's radii (an "R." term in its half extents or radii:
    /// the great helm, the gauntlet block, the toe cap, the straw hat's crown). An encloser's own surface necessarily
    /// passes through what it encloses wherever it is open (a crown's underside cuts the skull), so it is never measured
    /// against the part it encloses or the shells on it; it is still measured against everything else.
    /// </summary>
    public static IReadOnlySet<string> Encloses(KitPiece p)
    {
        var side = p.Side.Length > 0 ? p.Side : p.Id.EndsWith(".L", StringComparison.Ordinal) ? "L" : "R";
        string S(string id) => id.EndsWith(".X", StringComparison.Ordinal) ? id[..^1] + side : id;
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (p.Covers is { } c) set.Add(c);
        foreach (var f in p.Forms.Where(f => f.Kind != KitFormKind.Cut && f.Place is { Mode: "anchor" }))
        {
            var sized = new[] { "half", "radii" }.Any(k => f.Json[k] is JsonArray a && a.Any(n => n is JsonValue v && v.TryGetValue<string>(out var t) && t.Contains("R.", StringComparison.Ordinal)));
            if (sized) set.Add(S(f.Place!.Target));
        }
        return set;
    }

    /// <summary>The base body region of a part and its side (+z is the right side, spec 3.1.5).</summary>
    public static (PeopleVertexKind Region, int Side) Region(string part)
    {
        var side = part.EndsWith(".R", StringComparison.Ordinal) ? 1 : part.EndsWith(".L", StringComparison.Ordinal) ? -1 : 0;
        var id = side != 0 ? part[..^2] : part;
        var region = id switch
        {
            "torso" => PeopleVertexKind.Torso, "neck" => PeopleVertexKind.Neck, "head" => PeopleVertexKind.Head,
            "arm" => PeopleVertexKind.Arm, "hand" => PeopleVertexKind.Hand, "leg" => PeopleVertexKind.Leg,
            "foot" => PeopleVertexKind.Foot, _ => PeopleVertexKind.Other,
        };
        return (region, side);
    }

    /// <summary>The base body's triangles (unmasked LOD0) whose three vertices lie in the part's region and side.</summary>
    public static int[] BaseTriangles(BaseMesh b, string part, int lod = 0)
    {
        var (region, side) = Region(part);
        var a = b.Lod(lod);
        var kinds = b.Kinds[lod]!;
        bool In(int v) => kinds[v] == (byte)region && (side == 0 || Math.Sign(a.Positions[v].Z) == side);
        var list = new List<int>();
        var idx = a.IndicesCcw;
        for (var t = 0; t + 2 < idx.Length; t += 3)
            if (In(idx[t]) && In(idx[t + 1]) && In(idx[t + 2])) list.AddRange(new[] { idx[t], idx[t + 1], idx[t + 2] });
        return list.ToArray();
    }

    /// <summary>A rigid piece: layer 4 or 5 (spec 3.1.3: plates, panels, pads, cups, tubes, studs; accessories, the
    /// tabard, the apron, worn props). Layers 0-3 are the base, hair, shells and bands.</summary>
    public static bool IsRigid(LookPiece p) => p.Layer >= 4;
}

/// <summary>
/// T13, THE WIDTH ENVELOPE (PEOPLE_AND_GEAR_BUILD_SPEC 9.1, 9.2, D10, D84, D69; task W2d).
///
/// What these cases pin, measured on the ASSEMBLED LOD0 look CPU-skinned in the rest pose with the look's arm splay (the
/// people rest layer, 5.7), from the vertical axis through the root (body space x = z = 0):
///   * R_body, the largest horizontal distance of any vertex outside the exempt pieces (visual slot SHOULDERS, WRIST or
///     FINGER, or any piece of the gauntlets equipment slot: KitCatalog.IsExempt, by slot and never by hide group), is
///     within hitRadius + epsilon for every build x armor slot x family x step x variant worn alone, and for the widest
///     combinations (heavy everything and robes everything at each step, on every build); an owner-recorded
///     envelopeExceptions row raises its own family's limit, never above `significant`;
///   * R_exempt over the exempt pieces is within exemptCap;
///   * each section 9.1 case whose arithmetic the spec writes is within 0.010 of EnvelopeEstimate called with the
///     shipped kit's own values (fit, armZ, legZ, limb, splay, t, d, standoff, panel numbers, the base's radii), so a
///     tuned kit is compared with its own estimate (EnvelopeEstimateTests keep the typed revision-2 inputs).
/// Every limit is READ from humanoid-kit.json's envelope block, never typed here: the hit radius is the player's
/// hurtbox (fact 11) read for the check, and a reshaped base body (the owner's lineup of 2026-10-08) changes the
/// measured looks, not this file.
///
/// The shipped-kit cases carry KitTuningSkip (W2c tunes the kit and clears it). The fixture cases run unskipped and
/// each is red as designed: the family test.fat (a torso shell t = 0.20) is past the limit; a pauldron at radius 0.30
/// plan units is past the exempt cap and is NOT counted as body; a lame with no group is refused by W0d's lint, and a
/// lame with no slot (defaulting to TORSO) is measured as body and fails the envelope, so a lame can never pass as body
/// by accident. Their passing twins (the same family at t = 0.020, the shipped pauldron) are green.
///
/// Mutations that turn this file red (records in scratchpad/w13/appendixA/W2d.md): measure in the bind pose instead of
/// the rest pose (the bind's A-pose arm puts every bare hand past 0.405: the passing twin goes red); exempt by hide group
/// instead of slot (the slotless-lame row goes green where it must be red); drop the gauntlets equipment-slot exemption
/// (the pauldron fixture's body radius is unaffected, but the gauntlet rows of the shipped run go red); read the limit as
/// hitRadius alone (no epsilon) - no fixture moves, which is why the limit is printed beside every row.
/// </summary>
public class EnvelopeTests
{
    private readonly ITestOutputHelper _out;

    public EnvelopeTests(ITestOutputHelper output) => _out = output;

    private static PeopleWorld Shipped => PeopleWorld.Shipped.Value;

    /// <summary>R_body and R_exempt of a figure at rest, with the piece (or base region) that sets each.</summary>
    internal static (double Body, string BodyAt, double Exempt, string ExemptAt) Radii(Figure f)
    {
        var (p, _) = f.Posed(f.Rest());
        double body = 0, exempt = 0;
        string bodyAt = "-", exemptAt = "-";
        for (var v = 0; v < p.Length; v++)
        {
            var r = Math.Sqrt(p[v].X * p[v].X + p[v].Z * p[v].Z);
            var kp = f.KitPieceAt(v);
            if (kp is not null && f.World.Kit.IsExempt(kp))
            {
                if (r > exempt) { exempt = r; exemptAt = kp.Id; }
            }
            else if (r > body)
            {
                body = r;
                bodyAt = kp?.Id ?? "base." + ((PeopleVertexKind)f.Base.Kinds[f.Lod]![f.Sources.Vertex[v]]).ToString().ToLowerInvariant();
            }
        }
        return (body, bodyAt, exempt, exemptAt);
    }

    /// <summary>The largest horizontal radius over the vertices of the named pieces (or, for "base.hand", the base
    /// body's hand region) at rest.</summary>
    internal static double RadiusOf(Figure f, Func<int, bool> select)
    {
        var (p, _) = f.Posed(f.Rest());
        var best = double.NaN;
        for (var v = 0; v < p.Length; v++)
            if (select(v))
            {
                var r = Math.Sqrt(p[v].X * p[v].X + p[v].Z * p[v].Z);
                if (double.IsNaN(best) || r > best) best = r;
            }
        return best;
    }

    /// <summary>The body limit for a family: hitRadius + epsilon, or an owner-recorded exception's maxR (never above
    /// `significant`: 9.2's band (0.405, 0.44] is the most an exception may allow).</summary>
    private static double LimitFor(KitCatalog kit, string family)
    {
        var e = kit.Envelope;
        var exception = kit.EnvelopeExceptions.FirstOrDefault(x => x.Family == family);
        return exception is null ? e.HitRadius + e.Epsilon : Math.Min(exception.MaxR, e.Significant);
    }

    /// <summary>Measures a set of looks; returns the failures (one line each) and prints every row.</summary>
    private List<string> Measure(PeopleWorld w, IEnumerable<(string Name, string Family, LookRecipe Look)> looks)
    {
        var e = w.Kit.Envelope;
        var fails = new List<string>();
        var rows = looks.ToArray();
        var results = new (double Body, string BodyAt, double Exempt, string ExemptAt)[rows.Length];
        Parallel.For(0, rows.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => results[i] = Radii(w.Assemble(rows[i].Look, 0)));
        for (var i = 0; i < rows.Length; i++)
        {
            var (name, family, _) = rows[i];
            var r = results[i];
            var limit = LimitFor(w.Kit, family);
            var line = string.Create(CultureInfo.InvariantCulture,
                $"{name,-44} R_body {r.Body:0.0000} ({r.BodyAt}) limit {limit:0.000}   R_exempt {r.Exempt:0.0000} ({r.ExemptAt}) cap {e.ExemptCap:0.000}");
            _out.WriteLine(line);
            if (!(r.Body <= limit)) fails.Add($"{line}  <- R_body over by {r.Body - limit:0.0000}");
            if (!(r.Exempt <= e.ExemptCap)) fails.Add($"{line}  <- R_exempt over by {r.Exempt - e.ExemptCap:0.0000}");
        }
        return fails;
    }

    // ==================================================================================================================
    // Shipped kit (KitTuningSkip: W2c tunes the kit and clears it)
    // ==================================================================================================================

    [Fact(Skip = PeopleTestGates.KitTuningSkip)]
    public void EveryWearableLookIsInsideTheEnvelope()
    {
        var w = Shipped;
        var looks = new List<(string, string, LookRecipe)>();
        foreach (var build in PeopleKit.Builds)
        {
            foreach (var o in w.EveryFamilyAlone())
                looks.Add(($"{build} {o.Slot}.{o.Family} s{o.Step} v{o.Variant}", $"{o.Slot}.{o.Family}", w.Wear(build, new[] { o })));
            // The widest combinations (spec 11.1 T13): heavy everything and robes everything, every slot at one step.
            foreach (var weight in new[] { "heavy", "robes" })
                for (var step = 1; step <= 4; step++)
                {
                    var items = w.Kit.Families.Where(kv => kv.Value.ContainsKey(weight))
                                 .Select(kv => new Outfit(kv.Key, weight, step, kv.Value[weight].VariantsAt(step).Count == 0 ? -1 : 0)).ToArray();
                    looks.Add(($"{build} {weight} everything s{step}", $"chestplate.{weight}", w.Wear(build, items)));
                }
        }
        var fails = Measure(w, looks);
        Assert.True(fails.Count == 0, $"{fails.Count} looks outside the envelope:\n" + string.Join("\n", fails));
    }

    /// <summary>
    /// Each section 9.1 case whose arithmetic the spec writes, measured (the named pieces' largest radius at rest in the
    /// named look) and estimated (EnvelopeEstimate with the shipped kit's values), within 0.010 tiles. The rows the spec
    /// gives without arithmetic (the billow, the bucket top, the gaiter and flare, the great pauldron, the lames, the
    /// great couter) have no estimate to compare with and are covered by EveryWearableLookIsInsideTheEnvelope only.
    /// </summary>
    [Fact(Skip = PeopleTestGates.KitTuningSkip)]
    public void MeasuredCasesMatchTheirEstimates()
    {
        var w = Shipped;
        var fails = new List<string>();
        foreach (var c in EnvelopeCases.All(w.Kit))
        {
            var look = w.Wear(c.Build, c.Outfit, extra: c.Extra?.Select(id => PeopleShipped.Worn(w.Kit.Pieces[id])));
            var f = w.Assemble(look, 0);
            var measured = RadiusOf(f, v => c.Measures(f, v));
            var line = string.Create(CultureInfo.InvariantCulture,
                $"{c.Name,-70} measured {measured:0.0000} estimate {c.Estimate:0.0000} diff {measured - c.Estimate:+0.0000;-0.0000}");
            _out.WriteLine(line);
            if (double.IsNaN(measured)) fails.Add(line + "  <- no vertex of the measured pieces in the look");
            else if (Math.Abs(measured - c.Estimate) > 0.010) fails.Add(line + "  <- more than 0.010 from its estimate");
        }
        Assert.True(fails.Count == 0, $"{fails.Count} section 9.1 cases off their estimates:\n" + string.Join("\n", fails));
    }

    // ==================================================================================================================
    // Fixtures (unskipped): the machinery seen red and green
    // ==================================================================================================================

    /// <summary>test.fat (spec 11.1 T13): a chest family whose only piece is a torso shell t = 0.20 is past the limit
    /// (and past `significant`: the look the hitbox does not match); its twin at t = 0.020 is inside.</summary>
    [Fact]
    public void AFatTorsoShellIsOutsideTheEnvelope()
    {
        PeopleWorld Fat(double t) => PeopleWorld.Fixture($"test.fat t={t}", j =>
        {
            PeopleWorld.AddPiece(j, $$"""{ "id": "test.fat.torso", "layer": 1, "surface": "body", "parts": [ { "form": "shell", "base": "torso", "span": [0, 1], "t": {{t.ToString(CultureInfo.InvariantCulture)}} } ] }""");
            j["families"]!["chestplate"]!["test.fat"] = JsonNode.Parse("""
                { "weight": "medium", "baseMaterial": "cloth", "armSplayDeg": 6,
                  "steps": { "1": ["test.fat.torso"], "2": [], "3": [], "4": [] }, "replaces": {}, "variants": [], "signature": [] }
                """);
        });
        var fat = Fat(0.20);
        var r = Radii(fat.Assemble(fat.Wear("standard", new[] { new Outfit("chestplate", "test.fat", 1) }), 0));
        _out.WriteLine($"test.fat t 0.20: R_body {r.Body:0.0000} at {r.BodyAt}");
        Assert.Equal("test.fat.torso", r.BodyAt);
        Assert.True(r.Body > fat.Kit.Envelope.Significant, $"a 0.20 torso shell measured {r.Body}, not past significant {fat.Kit.Envelope.Significant}");
        var fails = Measure(fat, new[] { ("test.fat t 0.20", "chestplate.test.fat", fat.Wear("standard", new[] { new Outfit("chestplate", "test.fat", 1) })) });
        Assert.NotEmpty(fails);

        var thin = Fat(0.020);
        var ok = Measure(thin, new[] { ("test.fat t 0.020", "chestplate.test.fat", thin.Wear("standard", new[] { new Outfit("chestplate", "test.fat", 1) })) });
        Assert.Empty(ok);
    }

    /// <summary>A pauldron at radius 0.30 plan units (spec 11.1 T13) is past the exempt cap; it is exempt by its slot, so
    /// it never counts toward R_body. Its twin, the pauldron at its shipped step, is inside the cap.</summary>
    [Fact]
    public void AnOversizedPauldronIsPastTheExemptCap()
    {
        var big = PeopleWorld.Fixture("pauldron r 0.30", j =>
        {
            var p = PeopleWorld.PieceJson(j, "pauldron.X");
            var pad = p["parts"]![0]!.AsObject();
            p["parts"] = JsonNode.Parse($$"""[ { "kind": "blob", "place": {{pad["place"]!.ToJsonString()}}, "radii": [0.30, 0.10, 0.30], "e": 2.0 } ]""");
        });
        var items = new[] { new Outfit("chestplate", "heavy", 1) };
        var r = Radii(big.Assemble(big.Wear("standard", items), 0));
        _out.WriteLine($"pauldron r 0.30: R_exempt {r.Exempt:0.0000} at {r.ExemptAt}; R_body {r.Body:0.0000} at {r.BodyAt}");
        Assert.True(r.Exempt > big.Kit.Envelope.ExemptCap, $"a 0.30 pauldron measured R_exempt {r.Exempt}, inside the cap");
        Assert.StartsWith("pauldron.", r.ExemptAt, StringComparison.Ordinal);
        Assert.False(r.BodyAt.StartsWith("pauldron.", StringComparison.Ordinal), "an exempt pauldron counted as body");
        Assert.NotEmpty(Measure(big, new[] { ("pauldron r 0.30", "chestplate.heavy", big.Wear("standard", items)) }));

        // Twin: the same look with the shipped pauldron (its exempt radius under the cap; whether its BODY radius is
        // inside is the shipped run's business, so only the exempt half is asserted here).
        var shipped = Radii(Shipped.Assemble(Shipped.Wear("standard", items), 0));
        _out.WriteLine($"shipped pauldron: R_exempt {shipped.Exempt:0.0000} at {shipped.ExemptAt}");
        Assert.True(shipped.Exempt <= Shipped.Kit.Envelope.ExemptCap, $"the shipped pauldron's R_exempt {shipped.Exempt}");
    }

    /// <summary>
    /// A lame can never be counted as body by accident (spec 11.1 T13): with no group it is refused by W0d's slot lint;
    /// with no slot it defaults to TORSO (D84), is measured as body, and the heavy chest on the broad build is then
    /// outside the envelope. Either way it does not pass silently.
    /// </summary>
    [Fact]
    public void ALameWithNoSlotNeverPassesAsBody()
    {
        PeopleWorld.Fixture("lame without group", j => PeopleWorld.PieceJson(j, "pauldron.lame.X").Remove("group"), out var notices);
        Assert.Contains(notices, n => n.Contains("pauldron.lame.R", StringComparison.Ordinal) && n.Contains("hide group shoulder", StringComparison.Ordinal));

        var slotless = PeopleWorld.Fixture("lame without slot", j => PeopleWorld.PieceJson(j, "pauldron.lame.X").Remove("slot"), out var n2);
        var lame = slotless.Kit.Pieces["pauldron.lame.R"];
        var refused = n2.Any(n => n.Contains("pauldron.lame", StringComparison.Ordinal));
        _out.WriteLine($"slotless lame: slot {lame.Slot}, exempt {slotless.Kit.IsExempt(lame)}, refused by a lint: {refused}");
        if (!refused)
        {
            Assert.False(slotless.Kit.IsExempt(lame), "a slotless lame is exempt: it would be counted as nothing");
            var items = new[] { new Outfit("chestplate", "heavy", 1) };
            var r = Radii(slotless.Assemble(slotless.Wear("broad", items), 0));
            _out.WriteLine($"slotless lame, broad heavy chest: R_body {r.Body:0.0000} at {r.BodyAt}");
            Assert.StartsWith("pauldron.lame", r.BodyAt, StringComparison.Ordinal);
            Assert.NotEmpty(Measure(slotless, new[] { ("slotless lame", "chestplate.heavy", slotless.Wear("broad", items)) }));
        }
    }
}

/// <summary>
/// The section 9.1 cases whose arithmetic the spec writes, as (look, measured pieces, estimate). Every estimate input that
/// is a kit number is READ from the kit (build fit, armZ, legZ and limb; the family's splay; shell t, tube d, layering
/// standoff and tMin, panel length, flare, width, thick, standoff and side; the base's loft and blob radii; the hanging
/// arm's and the leg's rest polylines, by arc length). The model's own terms stay the spec's: drop and forward offset come
/// from the hanging polyline at the case's s, and the panel rows ride over the thickest leg shell, the heavy cuisse.
/// </summary>
internal static class EnvelopeCases
{
    internal sealed record Case(string Name, string Build, Outfit[] Outfit, string[]? Extra, Func<Figure, int, bool> Measures, double Estimate);

    private static Func<Figure, int, bool> Pieces(params string[] prefixes)
        => (f, v) => f.PieceAt(v) is { } p && prefixes.Any(x => p.PieceId.StartsWith(x, StringComparison.Ordinal));

    private static bool BaseHand(Figure f, int v)
        => f.Sources.Mesh[v] < 0 && f.Base.Kinds[f.Lod]![f.Sources.Vertex[v]] == (byte)PeopleVertexKind.Hand;

    public static IEnumerable<Case> All(KitCatalog kit)
    {
        var hang = KitShape.Hang(kit);
        var shoulder = hang[0];
        var legCtrl = KitShape.BoneCtrl(kit, "leg.R");
        double Splay(string fam) => kit.Families["chestplate"][fam].ArmSplayDeg;
        double Drop(double s) => shoulder.Y - KitShape.At(hang, s).Y;
        double Fwd(double s) => KitShape.At(hang, s).X;
        double ArmR(double s) => KitShape.LoftB(kit, "arm.R", s);
        double LegR(double s) => KitShape.LoftB(kit, "leg.R", s);
        var handR = KitShape.BlobRadii(kit, "hand.R").Z;
        var standoff = kit.Layering.Standoff;
        var tMin = kit.Layering.TMin;
        var cuisseT = KitShape.ShellT(kit, "cuisse.R", 0);
        double ArmZ(string b) => kit.Builds[b].ArmZ;
        double Fit(string b) => kit.Builds[b].Fit;
        double Limb(string b) => kit.Builds[b].Limb;
        // The leg's lateral offset on a build: the leg's hanging z (its second control) moved by legZ as the arm's is
        // (spec 3.1.2: every control shifts by the root z times (legZ - 1)).
        double LegZ(string b) => legCtrl[1].Z + legCtrl[0].Z * (kit.Builds[b].LegZ - 1);
        Outfit Chest(string fam, int step) => new("chestplate", fam, step, kit.Families["chestplate"][fam].VariantsAt(step).Count == 0 ? -1 : 0);
        var heavyLegs = new Outfit("leggings", "heavy", 1);

        // Bare hands at each family's splay (R_hand, r_end the hand blob's lateral radius).
        foreach (var (b, fam) in new[] { ("standard", "light"), ("standard", "padded"), ("standard", "heavy"), ("slim", "heavy"),
                                         ("broad", "light"), ("broad", "padded"), ("broad", "heavy") })
            yield return new($"{b}, {fam} chest ({Splay(fam)}), bare hands", b, new[] { Chest(fam, 1) }, null, BaseHand,
                             EnvelopeEstimate.Hand(Fit(b), ArmZ(b), Limb(b), Splay(fam), handR, 0));

        // The robe's bell cuff at the hand.
        yield return new("broad, robes, the bell cuff at the hand", "broad", new[] { Chest("robes", 1) }, null, Pieces("robe.cuff."),
                         EnvelopeEstimate.Hand(Fit("broad"), ArmZ("broad"), Limb("broad"), Splay("robes"), ArmR(1), KitShape.ShellT(kit, "robe.cuff.R", 1)));
        // Sleeves.
        yield return new("broad, mail sleeve at s 0.82", "broad", new[] { Chest("mail", 1) }, null, Pieces("mail.sleeve."),
                         EnvelopeEstimate.Arm(Fit("broad"), ArmZ("broad"), Limb("broad"), Splay("mail"), Fwd(0.82), Drop(0.82), ArmR(0.82),
                                              KitShape.ShellT(kit, "mail.sleeve.R", 0.82)));
        yield return new("broad, plate sleeve at s 0.55 (full plate)", "broad", new[] { Chest("heavy", 3) }, null, Pieces("plate.sleeve."),
                         EnvelopeEstimate.Arm(Fit("broad"), ArmZ("broad"), Limb("broad"), Splay("heavy"), 0, Drop(0.55), ArmR(0.55),
                                              KitShape.ShellT(kit, "plate.sleeve.R", 0.55)));

        // Panels over the thickest leg shell (the heavy cuisse).
        Case Panel(string name, string fam, int step, string piece, double hangY = double.NaN)
        {
            var f = KitShape.Form(kit, piece, KitFormKind.Panel);
            var top = KitShape.Num(f, "top");
            var y = double.IsNaN(hangY) ? top : hangY;
            var legR = LegR(KitShape.SAtHeight(legCtrl, y)) * Limb("broad");
            var prefix = piece[..^1];   // "robe.panel.O.R" -> "robe.panel.O."
            return new($"broad, {name}", "broad", new[] { Chest(fam, step), heavyLegs }, null, Pieces(prefix),
                       EnvelopeEstimate.Panel(Fit("broad"), LegZ("broad"), legR, cuisseT, KitShape.Num(f, "standoff"), KitShape.Num(f, "thick"),
                                              KitShape.Num(f, "length"), KitShape.Num(f, "flare"), KitShape.Num(f, "width") / 2, KitShape.Side(f)));
        }
        yield return Panel("robe outer panel hem", "robes", 1, "robe.panel.O.R");
        yield return Panel("plate tasset hem (full plate)", "heavy", 3, "plate.tasset.O.R");
        yield return Panel("light tunic hem", "light", 1, "tunic.hem.O.R");
        yield return Panel("robe diagonal panel hem", "robes", 3, "robe.panel.D.R");
        yield return Panel("light peplum (diagonal)", "light", 3, "tunic.peplum.D.R");
        yield return Panel("mail tier (60)", "mail", 3, "mail.tier.60.R");
        yield return Panel("padded side skirt (diagonal)", "padded", 3, "padded.skirt.D.R");

        // Arm tubes over their sleeves (D89): the sleeve's t at s, the standoff, the tube's d at s.
        Case Tube(string name, string fam, int step, string tube, string sleeve, double s)
        {
            var d = KitShape.Form(kit, tube, KitFormKind.Tube).ValueAt(s);
            return new($"broad, {name} at arm s {s}", "broad", new[] { Chest(fam, step) }, null, Pieces(tube[..^1]),
                       EnvelopeEstimate.Arm(Fit("broad"), ArmZ("broad"), Limb("broad"), Splay(fam), Fwd(s), Drop(s), ArmR(s),
                                            KitShape.ShellT(kit, sleeve, s) + standoff + d));
        }
        yield return Tube("robes, the mantle bell", "robes", 3, "robe.mantle.bell.R", "robe.sleeve.R", 0.36);
        yield return Tube("padded, the puff", "padded", 3, "padded.puff.R", "padded.sleeve.R", 0.24);
        yield return Tube("mail, the tippet", "mail", 3, "mail.tippet.R", "mail.sleeve.R", 0.40);

        // Leg pieces at the knee (D89).
        {
            var d = KitShape.Form(kit, "legs.kneeguard.R", KitFormKind.Tube).ValueAt(0.53);
            yield return new("broad, the light knee guard at shin s 0.53", "broad", new[] { new Outfit("leggings", "light", 3) }, null,
                             Pieces("legs.kneeguard."),
                             EnvelopeEstimate.LegOut(Fit("broad"), LegZ("broad"), LegR(0.53) * Limb("broad"), KitShape.ShellT(kit, "trousers.R", 0.53) + standoff + d));
        }
        {
            var poleyn = KitShape.Form(kit, "poleyn.broad.R", KitFormKind.Part);
            var radii = poleyn.Json["radii"]!.AsArray();
            var e = (double)poleyn.Json["e"]!;
            var s = poleyn.Place!.S0;
            double rx = (double)radii[0]! * Limb("broad"), rz = (double)radii[2]! * Limb("broad");
            var cx = KitShape.At(legCtrl, s).X + LegR(s) * Limb("broad") + poleyn.Place.Standoff + rx;
            yield return new("broad, the broad poleyn", "broad", new[] { new Outfit("leggings", "heavy", 3) }, null, Pieces("poleyn.broad."),
                             EnvelopeEstimate.SuperEllipse(Fit("broad"), cx, LegZ("broad"), rx, rz, e));
        }

        // The plate torso at the chest: the torso's half-width plus the shell's t at s 0.75.
        yield return new("broad, plate torso at the chest", "broad", new[] { Chest("heavy", 1) }, null, Pieces("plate.torso"),
                         EnvelopeEstimate.Sum(Fit("broad"), KitShape.LoftB(kit, "torso", 0.75), KitShape.ShellT(kit, "plate.torso", 0.75)));

        // Exempt arm-borne cases (D89): the layer-2 shell's effective t over the sleeve under it (spec 3.1.3).
        double Eff(string layer2, string sleeve, double s) => Math.Max(KitShape.ShellT(kit, layer2, s), KitShape.ShellT(kit, sleeve, s) + tMin);
        {
            var stone = KitShape.Form(kit, "acc.bracelet", KitFormKind.Part);
            var sr = (double)stone.Json["radii"]![0]!;
            var s = stone.Place!.S0;
            yield return new("broad, heavy chest, bracelet stone over a light bracer (exempt)", "broad",
                             new[] { Chest("heavy", 1), new Outfit("gauntlets", "light", 1) }, new[] { "acc.bracelet" }, Pieces("acc.bracelet"),
                             EnvelopeEstimate.Arm(Fit("broad"), ArmZ("broad"), Limb("broad"), Splay("heavy"), 0, Drop(s), ArmR(s),
                                                  KitShape.ShellT(kit, "bracer.light.R", s) + stone.Place.Standoff + 2 * sr));
        }
        yield return new("broad, heavy gauntlet block (exempt)", "broad", new[] { Chest("heavy", 1), new Outfit("gauntlets", "heavy", 1) }, null,
                         Pieces("gauntlet.block."),
                         EnvelopeEstimate.Hand(Fit("broad"), ArmZ("broad"), Limb("broad"), Splay("heavy"), handR,
                                               KitExprR(kit, "gauntlet.block.R", 2)));
        {
            var d = KitShape.Form(kit, "wraps.bell.R", KitFormKind.Tube).ValueAt(0.87);
            yield return new("broad, mail chest, the robe wraps' bell at arm s 0.87 (exempt)", "broad",
                             new[] { Chest("mail", 1), new Outfit("gauntlets", "robes", 3) }, null, Pieces("wraps.bell."),
                             EnvelopeEstimate.Arm(Fit("broad"), ArmZ("broad"), Limb("broad"), Splay("mail"), 0, Drop(0.87), ArmR(0.87),
                                                  Eff("wraps.arm.R", "mail.sleeve.R", 0.87) + standoff + d));
        }
        {
            var d = KitShape.Form(kit, "bracer.flare.R", KitFormKind.Tube).ValueAt(0.54);
            yield return new("broad, heavy chest, the light bracer's flare at arm s 0.54 (exempt)", "broad",
                             new[] { Chest("heavy", 3), new Outfit("gauntlets", "light", 3) }, null, Pieces("bracer.flare."),
                             EnvelopeEstimate.Arm(Fit("broad"), ArmZ("broad"), Limb("broad"), Splay("heavy"), 0, Drop(0.54), ArmR(0.54),
                                                  KitShape.ShellT(kit, "plate.sleeve.R", 0.54) + standoff + d));
        }
        {
            var d = KitShape.Form(kit, "cuff.flare2.R", KitFormKind.Tube).ValueAt(0.88);
            yield return new("broad, mail chest, the medium double cuff at arm s 0.88 (exempt)", "broad",
                             new[] { Chest("mail", 1), new Outfit("gauntlets", "medium", 3) }, null, Pieces("cuff.flare2."),
                             EnvelopeEstimate.Arm(Fit("broad"), ArmZ("broad"), Limb("broad"), Splay("mail"), 0, Drop(0.88), ArmR(0.88),
                                                  Eff("bracer.medium.R", "mail.sleeve.R", 0.88) + standoff + d));
        }
    }

    /// <summary>The added term of a size written "R.c+d" in a piece's half extents (the gauntlet block's oversize over
    /// the hand blob: spec 9.1's t_end 0.012).</summary>
    private static double KitExprR(KitCatalog kit, string pieceId, int axis)
    {
        var text = KitShape.Form(kit, pieceId, KitFormKind.Part).Json["half"]![axis]!.ToString();
        var plus = text.IndexOf('+');
        return plus < 0 ? 0 : double.Parse(text[(plus + 1)..], CultureInfo.InvariantCulture);
    }
}
