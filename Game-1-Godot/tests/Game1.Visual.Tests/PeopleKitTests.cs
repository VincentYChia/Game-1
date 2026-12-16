using System.Reflection;
using System.Text.Json.Nodes;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Core.Vfx;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// The shipped people data every W1c test reads, loaded once per test run: the creature-body config, the kit, the
/// palette, the muted rule, the PeopleKit (whose lattices are meshed once and kept) and the PieceBuilder, plus a look
/// context for the placement parameters. Shared because the lattices mesh three base bodies per build, and paying that
/// once is the difference between a suite that runs in seconds and one that runs in minutes.
/// </summary>
internal static class PeopleShipped
{
    public static readonly Lazy<BodyConfig> Config = new(() =>
    {
        var (cfg, warning, _) = BodyConfig.Load(Env.Root);
        Assert.True(cfg is not null, $"creature-bodies config did not load: {warning}");
        return cfg!;
    });

    public static readonly Lazy<KitCatalog> Catalog = new(() =>
    {
        var (kit, warning, _) = KitCatalog.Load(Env.Root);
        Assert.True(kit is not null, $"humanoid-kit.json did not load: {warning}");
        return kit!;
    });

    public static readonly Lazy<MaterialPaletteConfig> Palette = new(() => MaterialPaletteConfig.Load(Env.Root).Config);

    public static readonly Lazy<NpcLooksConfig> Npc = new(() => NpcLooksConfig.Load(Env.Root).Config);

    public static readonly Lazy<PeopleKit> Kit = new(() => new PeopleKit(Catalog.Value, Config.Value, Env.Rows));

    public static readonly Lazy<PieceBuilder> Builder = new(() => new PieceBuilder(Kit.Value, Palette.Value, Npc.Value.Muted));

    public static readonly Lazy<LookContext> Context = new(() => ContextFor(Catalog.Value));

    public static LookContext ContextFor(KitCatalog kit)
    {
        var (weapons, warning, _) = WeaponModelsCatalog.Load(Env.Root);
        Assert.True(weapons is not null, $"weapon-models.json did not load: {warning}");
        var (ctx, _) = LookContext.Create(GearLooksConfig.Load(Env.Root).Config, kit, weapons!, Palette.Value, Npc.Value,
                                          Env.Rows, WeaponFxConfig.Load(Env.Root), null, Env.Root);
        return ctx;
    }

    /// <summary>A builder over another kit (a fixture), on the shipped body config and palette.</summary>
    public static PieceBuilder BuilderFor(KitCatalog kit)
        => new(new PeopleKit(kit, Config.Value, Env.Rows), Palette.Value, Npc.Value.Muted);

    /// <summary>
    /// The placement parameters of a set of worn pieces (spec 5.4), computed by the ONE implementation: Game1.Core's
    /// LookOutfit.Finish (internal, reached by reflection so this suite never re-derives the arithmetic W0e owns), which
    /// also applies the hide rules and sorts. A test that dresses pieces the way PlayerLook and NpcLook dress them gets
    /// exactly the Param they would carry.
    /// </summary>
    public static IReadOnlyList<LookPiece> Finish(IEnumerable<LookPiece> pieces, string build, LookContext? ctx = null)
    {
        var type = typeof(LookContext).Assembly.GetType("Game1.Core.Looks.LookOutfit", throwOnError: true)!;
        var finish = type.GetMethod("Finish", BindingFlags.Public | BindingFlags.Static)
                     ?? throw new InvalidOperationException("Game1.Core.Looks.LookOutfit.Finish is gone; the placement parameters have one implementation");
        return (IReadOnlyList<LookPiece>)finish.Invoke(null, new object[] { pieces, build, ctx ?? Context.Value })!;
    }

    /// <summary>A worn piece as GearLook would list it, before placement: its material is its fixed one, else the
    /// given body material (trim and hum surfaces the given item material).</summary>
    public static LookPiece Worn(KitPiece p, string bodyMaterial = "leather", string itemMaterial = "iron")
        => new(p.Id, p.Material ?? (p.Surface is "trim" or "hum" ? itemMaterial : p.Surface == "hair" ? "" : bodyMaterial),
               p.Layer, p.Slot, p.Surface, p.EquipSlot, "");

    /// <summary>
    /// Every distinct worn piece of the shipped kit as an outfit gives it (spec 14 W1c's done-when: "every piece of
    /// every family"): every family of every armor slot at every step and every variant, worn alone over the base, each
    /// piece with the Param that outfit gives it; then every piece no family lists (hair, beards, accessories, the
    /// faction pieces, worn props), each worn alone. One entry per distinct (piece, Param).
    /// Revision 3: these are built on PLANOMAN, so the list is what a Planoman can wear: a race-only family (its `races`
    /// list, S7c) and a piece with a race owner (S7b's feature and always pieces, S7c's garments; the builder refuses
    /// them on another race as the marked placeholder) are left out. They are built on their own race, at every build
    /// and LOD, by RaceBaseTests and RaceFitTests (FX2-2S).
    /// </summary>
    public static readonly Lazy<IReadOnlyList<LookPiece>> EveryWornPiece = new(() =>
    {
        var kit = Catalog.Value;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var list = new List<LookPiece>();
        void Take(IEnumerable<LookPiece> ps)
        {
            foreach (var p in ps)
                if (seen.Add(p.PieceId + "|" + p.Param)) list.Add(p);
        }
        foreach (var (_, fams) in kit.Families)
            foreach (var (_, f) in fams.Where(kv => kv.Value.Races.Count == 0))
                for (var step = 1; step <= 4; step++)
                {
                    var variants = f.VariantsAt(step);
                    for (var v = variants.Count == 0 ? -1 : 0; v < Math.Max(variants.Count, 0); v++)
                        Take(Finish(kit.PiecesFor(f, step, v).Select(id => Worn(kit.Pieces[id])), "standard"));
                }
        foreach (var p in kit.Pieces.Values.Where(p => p.Families.Count == 0 && p.Race is null))
        {
            var material = p.Surface switch { "tabard" => "tabard.1", "emblem" => "emblem.1", _ => null };
            var worn = Worn(p);
            Take(Finish(new[] { material is null ? worn : worn with { Material = material } }, "standard"));
        }
        return list;
    });
}

/// <summary>
/// THE PEOPLE BASE BODIES (PEOPLE_AND_GEAR_BUILD_SPEC 3.1.1, 3.1.2, 5.1, 5.2 item 5, 11.3 PeopleKitTests, T31; task W1c).
///
/// What these cases pin:
///   * the kit loads clean, every family has steps 1 to 4, the bind is the rotated hang;
///   * the 9 base recipes (3 builds x 3 heads) resolve through the injected species route with no MISS, the biped's 19
///     joints and the published sockets; the key colours skin, under and shoe survive the resolver exactly
///     (KeysSurviveTheResolver), because LookAssembler recovers each vertex's blend weights from them;
///   * the profile axes (spec 3.1.1): a prof key's a is the half-DEPTH (x) and b the half-WIDTH (z), measured on the
///     standard body's LOD0 torso at chest height;
///   * one lattice per build (OneLatticePerBuild): the three base bodies of a build report identical cells and grid
///     origins at every LOD;
///   * the cut pieces build on every head and build with their join (CutPiecesBuild);
///   * T31, the arm's gap (D78): in the A-pose bind the arm's surface clears the torso's at the same height by more
///     than the join k plus one LOD1 cell, from arm s 0.30 to the hand, on every build.
///
/// Revision 3 (S7a, the heroic G of spec 3.1.1a; D91, D101, D108): the typed revision-2 values are re-typed to G's (the
/// broad shoulder 0.1359 x 1.03, the broad fist 0.0415 x 1.07, the square head's e 3.0; the revision-0 fixture moved to
/// G's shoulder), T31 gains its second failing fixture (G's own arm bound at 30 degrees instead of the shipped 45: FX-2S
/// binds at 45, not D101's 55, which clamped the third-person bow draw), and two
/// cases hold what S7a measured: HeroicRestApex (the standard round body stands 1.70 +- 0.03 tiles under the rest
/// crouch, its eye within 0.06 of the 1.55 first-person pivot; a fixture standard build at fit 1.55 must fail both
/// rows) and RestLegHangsTheRobePanels (D108: with each build's restLeg the robe's leg panels, posed by the rig's own
/// rest crouch, hang at their flare from the vertical within 0.5 degrees; the kit without restLeg must fail it).
///
/// Mutations that turn this file red (section 11): bind the shipped arm hanging (revision 0's controls) - the T31 fixture
/// row shows it red, and ArmGapClears on the shipped kit fails if the base row's controls are reverted; drop the lattice
/// tokens from PeopleKit.BaseRecipe - OneLatticePerBuild; let the build scale the torso or the head shape miss the head
/// blob - the build and head rows of BuildsAndHeadsEditOnlyTheirParts; swap a and b in the torso profile - the
/// profile-axis fixture's "swapped" verdict (the shipped verdict then reads swapped too); make the piece builder write a
/// cut with no join - CutPiecesBuild's shipped rows; drop the rest crouch's lowering (BodyLocal) from the apex -
/// HeroicRestApex's apex row (1.70 then passes the fixture build too); switch the rest frame off - RestLegHangsTheRobePanels.
/// </summary>
public class PeopleKitTests
{
    private readonly ITestOutputHelper _out;

    public PeopleKitTests(ITestOutputHelper output) => _out = output;

    private static readonly ParallelOptions Par = new() { MaxDegreeOfParallelism = 4 };

    private static readonly string[] BipedJoints =
    {
        "root", "spine.0", "spine.1", "spine.2", "neck.0", "head.0", "jaw.0",
        "arm.R.0", "arm.R.1", "arm.R.2", "arm.L.0", "arm.L.1", "arm.L.2",
        "leg.R.0", "leg.R.1", "leg.R.2", "leg.L.0", "leg.L.1", "leg.L.2",
    };

    [Fact]
    public void TheKitLoadsCleanWithEveryStep()
    {
        var kit = PeopleShipped.Catalog.Value;
        Assert.Empty(kit.Notices);
        foreach (var (slot, fams) in kit.Families)
            foreach (var (name, f) in fams)
            {
                Assert.True(f.InvalidReason is null, $"{slot}.{name}: {f.InvalidReason}");
                for (var k = 1; k <= 4; k++) Assert.True(f.Steps.ContainsKey(k), $"{slot}.{name} has no step {k}");
            }
        Assert.Empty(KitLints.BindIsTheRotatedHang(kit));
    }

    [Fact]
    public void TheNineBaseRecipesResolve()
    {
        var kit = PeopleShipped.Kit.Value;
        foreach (var build in PeopleKit.Builds)
            foreach (var head in PeopleKit.Heads)
            {
                var r = kit.BaseRecipe(build, head, out var notices);
                Assert.False(r.IsMiss, $"{build}/{head}: MISS {r.MissReason}");
                Assert.Empty(notices);
                Assert.Equal(PeopleKit.BaseId(build, head), r.EnemyId);
                Assert.Equal("species", r.Route);
                var joints = BodyRules.JointOrder(r);
                Assert.Equal(19, joints.Count);
                Assert.Equal("root", joints[0]);
                Assert.Equal(BipedJoints.OrderBy(j => j, StringComparer.Ordinal), joints.OrderBy(j => j, StringComparer.Ordinal));
                var sockets = r.Sockets.Select(s => s.Socket).ToHashSet();
                foreach (var need in new[] { BodySocket.Maw, BodySocket.HandR, BodySocket.HandL, BodySocket.LimbR, BodySocket.Core, BodySocket.Base })
                    Assert.True(sockets.Contains(need), $"{build}/{head}: socket {need} is not published");
                Assert.Equal(kit.Catalog.Builds[build].Fit, r.Unit, 5);
                Assert.Equal(head == PeopleKit.LatticeHead, r.PieceCells is null);
                Assert.Equal(BodyRecipe.Fnv1a64(r.CanonicalText()), r.Hash);
                if (build == "standard" && head == "round") _out.WriteLine($"joint order: {string.Join(" ", joints)}");
            }
    }

    [Fact]
    public void KeysSurviveTheResolver()
    {
        // LookAssembler (W2a) solves each base vertex's blend of skin, under and shoe from the three key colours, so a
        // resolver that leaned, jittered or re-coloured a key by one bit would make every substituted colour wrong.
        var kit = PeopleShipped.Kit.Value;
        var authored = (JsonObject)kit.Catalog.Base["palette"]!;
        foreach (var build in PeopleKit.Builds)
            foreach (var head in PeopleKit.Heads)
            {
                var r = kit.BaseRecipe(build, head);
                foreach (var key in new[] { "skin", "under", "shoe" })
                {
                    var hex = (string)authored[key]!["hex"]!;
                    var rgb = Convert.ToInt32(hex[1..], 16);
                    var want = new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, 1f);
                    Assert.True(r.Palette.TryGetValue(key, out var sw), $"{build}/{head}: the resolved palette has no '{key}'");
                    Assert.Equal(want, sw!.Srgb);
                    Assert.Equal(0f, sw.Emit);
                }
            }
    }

    [Fact]
    public void BuildsAndHeadsEditOnlyTheirParts()
    {
        // Spec 3.1.2 / D23: a build changes the fit, the limbs' z and thickness and nothing else; a head shape changes
        // the head blob and nothing else. Read off the rows, against the standard round row.
        var kit = PeopleShipped.Kit.Value;
        var reference = kit.BaseRow("standard", "round");
        // The standard round row draws the authored body: its head radii are the base row's own.
        double[] Radii(JsonObject row) => row["parts"]!.AsArray().First(p => (string?)p!["id"] == "head")!["radii"]!.AsArray()
                                             .Select(x => x!.GetValue<double>()).ToArray();
        Assert.Equal(Radii(kit.Catalog.Base), Radii(reference));
        string PartText(JsonObject row, string id) => row["parts"]!.AsArray().First(p => (string?)p!["id"] == id)!.ToJsonString();
        string BoneText(JsonObject row, string id) => row["bones"]!.AsArray().First(b => (string?)b!["id"] == id)!.ToJsonString();
        foreach (var build in PeopleKit.Builds)
            foreach (var head in PeopleKit.Heads)
            {
                var row = kit.BaseRow(build, head);
                // G's own head-riding parts (jaw, ear) are head anatomy, untouched by a build or a head shape.
                foreach (var id in new[] { "torso", "neck", "eye.R", "jaw", "ear.R" }) Assert.Equal(PartText(reference, id), PartText(row, id));
                foreach (var id in new[] { "spine", "neck", "head", "jaw" }) Assert.Equal(BoneText(reference, id), BoneText(row, id));
                Assert.Equal(head == "round", PartText(reference, "head") == PartText(row, "head"));
                Assert.Equal(build == "standard", PartText(reference, "arm.R") == PartText(row, "arm.R"));
                Assert.Equal(build == "standard", BoneText(reference, "leg.R") == BoneText(row, "leg.R"));
            }
        // S7a re-typed these from revision 2's (0.135, 0.042, 3.2) to G's (spec 3.1.1a, 3.1.2): armZ moves the shoulder
        // by its own z (hangCtrl[0].z = 0.1359), limb scales the fist (0.0415), and the square head's e is 3.0.
        // Revision 4 (F1a, re-typing W2c's tuning, D162): W2c set the broad build's armZ to 1.02 (from 1.03), so the
        // shoulder is 0.1359 x 1.02 = 0.138618; the legacy kit keeps it until AR8. The row still proves the mechanism
        // (armZ scales the shoulder's z and nothing else): a build that stopped applying armZ, or applied it twice, is red.
        var broad = kit.BaseRow("broad", "square");
        var arm = broad["bones"]!.AsArray().First(b => (string?)b!["id"] == "arm.R")!["ctrl"]!.AsArray();
        Assert.Equal(0.1359 * 1.02, arm[0]![2]!.GetValue<double>(), 9);
        var hand = broad["parts"]!.AsArray().First(p => (string?)p!["id"] == "hand.R")!["radii"]!.AsArray();
        Assert.Equal(0.0415 * 1.07, hand[0]!.GetValue<double>(), 9);
        var headPart = broad["parts"]!.AsArray().First(p => (string?)p!["id"] == "head")!;
        Assert.Equal(3.0, headPart["e"]!.GetValue<double>());
    }

    // ---- profile axes (spec 3.1.1) ----------------------------------------------------------------------------------

    /// <summary>The torso's LOD0 MASS vertices at chest height (the profile's widest key: G's s 0.7333, S7a; revision
    /// 2's was s 0.75): their largest distance from the spine in x and in z, in plan units.</summary>
    private static (double X, double Z, int N) ChestSpan(BodyRecipe r)
    {
        var cfg = PeopleShipped.Config.Value;
        var a = BodyMesher.Build(r, cfg, 0, Par, out var rep);
        var torso = Array.FindIndex(r.Parts, p => p.Id == "torso");
        var spine = r.Bones.First(b => b.Id == "spine");
        var spline = new BodyGeometry.BoneSpline(spine.Ctrl, spine.Frame, spine.RmfRef);
        var c = spline.PointAt(ChestS);
        double mx = 0, mz = 0;
        var n = 0;
        for (var v = 0; v < rep.MassVertexCount; v++)
        {
            if (rep.VertexPart[v] != torso) continue;
            var p = a.Positions[v] / r.Unit;
            if (Math.Abs(p.Y - c.Y) > 0.01) continue;
            mx = Math.Max(mx, Math.Abs(p.X - c.X));
            mz = Math.Max(mz, Math.Abs(p.Z - c.Z));
            n++;
        }
        return (mx, mz, n);
    }

    /// <summary>G's widest torso profile key (spec 3.1.1a): s, a (half-depth, x), b (half-width, z).</summary>
    private const float ChestS = 0.7333f;
    private const double ChestA = 0.0852, ChestB = 0.1244;

    /// <summary>"depth-width" when the chest's x span reads the a column and its z span the b column, "swapped" when the
    /// other way round, "unclear" when neither fits within a quarter of the key.</summary>
    private static string AxisVerdict((double X, double Z, int N) span, double a, double b)
    {
        bool Near(double got, double want) => Math.Abs(got - want) <= 0.25 * want;
        if (Near(span.X, a) && Near(span.Z, b)) return "depth-width";
        if (Near(span.X, b) && Near(span.Z, a)) return "swapped";
        return "unclear";
    }

    [Fact]
    public void ProfileAxesAreDepthThenWidth()
    {
        // Spec 3.1.1: prof keys are [s, a, b] with a the half-depth (x) and b the half-width (z). Checked numerically
        // before any shell is built, because every shell profile adds the same t to both and would sit on the wrong
        // axis if the convention were the other way round. G's widest torso key (spec 3.1.1a, s 0.7333) is a 0.0852,
        // b 0.1244 (S7a re-typed it from revision 2's s 0.75, a 0.080, b 0.118).
        var kit = PeopleShipped.Kit.Value;
        var span = ChestSpan(kit.BaseRecipe("standard", "round"));
        _out.WriteLine($"standard LOD0 chest: {span.N} torso vertices, |x| up to {span.X:0.0000}, |z| up to {span.Z:0.0000} (a {ChestA}, b {ChestB})");
        Assert.True(span.N >= 8, $"only {span.N} torso vertices at chest height");
        Assert.Equal("depth-width", AxisVerdict(span, ChestA, ChestB));

        // The check can fail: the same row with a and b swapped in the torso profile must read "swapped".
        var row = kit.BaseRow("standard", "round");
        foreach (var k in row["parts"]!.AsArray().First(p => (string?)p!["id"] == "torso")!["prof"]!.AsArray().OfType<JsonArray>())
            (k[1], k[2]) = (JsonValue.Create(k[2]!.GetValue<double>()), JsonValue.Create(k[1]!.GetValue<double>()));
        var cfg = PeopleShipped.Config.Value;
        var swapped = BodyResolver.ResolveRow("people.test.swapped", cfg.ParseSpeciesRow(row, "people.test.swapped", "fixture", new List<string>()), cfg, Env.Rows);
        Assert.False(swapped.IsMiss, swapped.MissReason);
        var sspan = ChestSpan(swapped);
        _out.WriteLine($"swapped fixture: |x| {sspan.X:0.0000}, |z| {sspan.Z:0.0000}");
        Assert.Equal("swapped", AxisVerdict(sspan, ChestA, ChestB));
    }

    // ---- one lattice per build (spec 5.2 item 5) ---------------------------------------------------------------------

    [Fact]
    public void OneLatticePerBuild()
    {
        var kit = PeopleShipped.Kit.Value;
        var cfg = PeopleShipped.Config.Value;
        foreach (var build in PeopleKit.Builds)
        {
            var lattice = kit.Lattice(build);
            for (var lod = 0; lod < 3; lod++)
            {
                var reports = new List<(string Head, float Cell, Vector3 Origin)>();
                foreach (var head in PeopleKit.Heads)
                {
                    BodyMesher.Build(kit.BaseRecipe(build, head), cfg, lod, Par, out var rep);
                    reports.Add((head, rep.Cell, rep.GridOrigin));
                }
                _out.WriteLine($"{build} LOD{lod}: " + string.Join("; ", reports.Select(x => $"{x.Head} cell {x.Cell:0.000000} origin {x.Origin}")));
                foreach (var x in reports)
                {
                    Assert.True(x.Cell == lattice.Cells[lod], $"{build}/{x.Head} LOD{lod}: cell {x.Cell} is not the build's {lattice.Cells[lod]}");
                    Assert.True(x.Origin == lattice.Origins[lod], $"{build}/{x.Head} LOD{lod}: grid origin {x.Origin} is not the build's {lattice.Origins[lod]}");
                }
            }
        }
    }

    // ---- the cut pieces (spec 3.1.5 CUT, fact 71) ---------------------------------------------------------------------

    private static readonly string[] CutPieces = { "hair.crop", "hood.deep", "cap.soft", "helm.open", "prop.softcap" };

    [Fact]
    public void CutPiecesBuild()
    {
        var builder = PeopleShipped.Builder.Value;
        var kit = PeopleShipped.Catalog.Value;
        var cfg = PeopleShipped.Config.Value;
        foreach (var id in CutPieces)
        {
            var worn = PeopleShipped.Finish(new[] { PeopleShipped.Worn(kit.Pieces[id]) }, "standard")[0];
            foreach (var build in PeopleKit.Builds)
                foreach (var head in PeopleKit.Heads)
                {
                    var res = builder.Build(build, head, worn, muted: false);
                    Assert.True(res.InvalidReason is null, $"{id} {build}/{head}: {res.InvalidReason}");
                    Assert.Empty(res.Notices);
                    Assert.True(res.HeadBuilt, $"{id} is built on the head and must be keyed by it");
                    var cuts = res.Recipe.Parts.Where(p => p.Op == PartOp.Subtract).ToArray();
                    Assert.NotEmpty(cuts);
                    var carved = res.Recipe.Parts.First(p => p.Op == PartOp.Union && p.Fuse != Fuse.Detail);
                    foreach (var c in cuts)
                    {
                        Assert.Equal(carved.Id, c.JoinPart);
                        Assert.Equal(0f, c.JoinK);
                    }
                    var mesh = BodyMesher.Build(res.Recipe, cfg, 0, Par);
                    Assert.True(mesh.IndicesCcw.Length > 0, $"{id} {build}/{head} meshed nothing");
                }
        }

        // Its fixtures: a cut with no join comes back invalid - a subtract part written with no join (the parser's own
        // refusal, fact 71), and a cut whose carved form does not exist (the builder cannot name one, so it writes none).
        var json = File.ReadAllText(System.IO.Path.Combine(Env.Root, "Definitions.JSON", KitCatalog.FileName));
        var root = JsonNode.Parse(json)!.AsObject();
        root["pieces"]!.AsArray().Add(JsonNode.Parse("""
            { "id": "test.nojoin", "slot": "HEAD", "layer": 1, "surface": "body", "parts": [
                { "form": "shell", "base": "head", "t": 0.014 },
                { "kind": "slab", "op": "subtract", "place": { "anchor": "head", "off": [0, -0.075, 0] }, "half": [0.20, 0.080, 0.20] } ] }
            """));
        root["pieces"]!.AsArray().Add(JsonNode.Parse("""
            { "id": "test.badcut", "slot": "HEAD", "layer": 1, "surface": "body", "parts": [
                { "form": "shell", "base": "head", "t": 0.014 },
                { "form": "cut", "kind": "slab", "in": "nothing", "place": { "anchor": "head", "off": [0, -0.075, 0] }, "half": [0.20, 0.080, 0.20] } ] }
            """));
        var fixture = KitCatalog.Parse(root.ToJsonString());
        var fb = PeopleShipped.BuilderFor(fixture);
        foreach (var id in new[] { "test.nojoin", "test.badcut" })
        {
            var res = fb.Build("standard", "round", PeopleShipped.Worn(fixture.Pieces[id]), muted: false);
            _out.WriteLine($"fixture {id}: {res.InvalidReason}");
            Assert.NotNull(res.InvalidReason);
            Assert.Contains("join", res.InvalidReason!, StringComparison.Ordinal);
            Assert.Contains(res.Recipe.Parts, p => p.Swatch == PieceBuilder.MissDarkSwatch);
        }
    }

    // ---- T31, the arm's gap (D78) ---------------------------------------------------------------------------------

    /// <summary>
    /// The smallest clearance, over arm s 0.30 to 1 in steps of 0.05, between the arm loft's surface and the torso's
    /// surface at the same height, in plan units: for each s, a ring of 72 points on the arm's surface (its section at s),
    /// each measured against the torso's cross-section at that point's own height (signed: negative inside). The arm and
    /// the torso are read as the mesher draws them: the bone splines and monotone profiles of the resolved recipe.
    /// </summary>
    internal static (double Min, double AtS) ArmGap(BodyRecipe r)
    {
        var arm = (LoftDef)r.Parts.First(p => p.Id == "arm.R");
        var torso = (LoftDef)r.Parts.First(p => p.Id == "torso");
        BodyGeometry.BoneSpline Spline(LoftDef l)
        {
            var b = r.Bones.First(x => x.Id == l.Bone);
            return new BodyGeometry.BoneSpline(b.Ctrl, l.Frame, l.Ref);
        }
        (float A, float B) Prof(LoftDef l, float s)
        {
            var k = l.Prof.OrderBy(x => x.S).ToArray();
            var ks = k.Select(x => x.S).ToArray();
            return (MathF.Max(0.002f, BodyGeometry.Profile.Monotone(ks, k.Select(x => x.A).ToArray(), s)),
                    MathF.Max(0.002f, BodyGeometry.Profile.Monotone(ks, k.Select(x => x.B).ToArray(), s)));
        }
        var armSpline = Spline(arm);
        var torsoSpline = Spline(torso);
        double TorsoS(float y)
        {
            double lo = 0, hi = 1;
            for (var i = 0; i < 40; i++)
            {
                var mid = (lo + hi) / 2;
                if (torsoSpline.PointAt((float)mid).Y < y) lo = mid; else hi = mid;
            }
            return (lo + hi) / 2;
        }
        double EllipseDistance(double u, double v, double a, double b)
        {
            var best = double.MaxValue;
            for (var i = 0; i < 1440; i++)
            {
                var th = i * Math.PI / 720;
                var du = u - a * Math.Cos(th);
                var dv = v - b * Math.Sin(th);
                best = Math.Min(best, Math.Sqrt(du * du + dv * dv));
            }
            return (u / a) * (u / a) + (v / b) * (v / b) < 1 ? -best : best;
        }
        var y0 = torsoSpline.PointAt(0).Y;
        var y1 = torsoSpline.PointAt(1).Y;
        var min = double.MaxValue;
        var atS = 0.0;
        for (var i = 0; i <= 14; i++)
        {
            var s = 0.30f + 0.05f * i;
            var fr = armSpline.FrameAt(s);
            var c = armSpline.PointAt(s);
            var (a, b) = Prof(arm, s);
            for (var j = 0; j < 72; j++)
            {
                var th = j * Math.PI / 36;
                var q = c + fr.N * (float)(a * Math.Cos(th)) + fr.B * (float)(b * Math.Sin(th));
                if (q.Y < y0 || q.Y > y1) continue;
                var st = (float)TorsoS(q.Y);
                var tf = torsoSpline.FrameAt(st);
                var tc = torsoSpline.PointAt(st);
                var (ta, tb) = Prof(torso, st);
                var d = q - tc;
                var gap = EllipseDistance(d.Dot(tf.N), d.Dot(tf.B), ta, tb);
                if (gap < min) { min = gap; atS = s; }
            }
        }
        return (min, atS);
    }

    [Fact]
    public void ArmGapClears()
    {
        // T31 (D78): the A-pose bind keeps the upper arm out of the torso's smooth union, which would otherwise web the
        // arm to the chest and stretch the web whenever the arm lifts. The bar is the arm's join k plus one LOD1 cell of
        // the base body: the fillet cannot reach across that, and Surface Nets at LOD1 cannot bridge it.
        var kit = PeopleShipped.Kit.Value;
        foreach (var build in PeopleKit.Builds)
        {
            var r = kit.BaseRecipe(build, "round");
            var k = ((LoftDef)r.Parts.First(p => p.Id == "arm.R")).JoinK;
            var bar = k + kit.Lattice(build).Cells[1];
            var (gap, at) = ArmGap(r);
            _out.WriteLine($"{build}: smallest arm-torso gap {gap:0.0000} at arm s {at:0.00}; bar k {k:0.000} + LOD1 cell {kit.Lattice(build).Cells[1]:0.0000} = {bar:0.0000}");
            Assert.True(gap > bar, $"{build}: the arm comes within {gap:0.0000} of the torso at arm s {at:0.00}, under {bar:0.0000}");
        }

        // Its fixtures, each on every build, each red:
        //  (1) revision 0's hanging arm (its inner edge about 0.012 inside revision 2's torso), carried to G's own
        //      composed shoulder (S7a: revision 0's offsets from its shoulder (0, 0.925, 0.135), so the fixture is the
        //      same arm on the body under test; on G's broader chest it sinks deeper);
        //  (2) G's own arm bound at 30 degrees instead of the shipped 45 (spec 3.1.1a's second failing fixture): the
        //      composed row's hanging arm turned 30 degrees outward about its shoulder, exactly as Compose binds at 45.
        // S7a measured G's gap at 30, 35, 40, 45, 50 and 55 degrees (its records): 0.051-0.055 at 30 (red by
        // 0.006-0.010), 0.061-0.066 at 35, 0.070-0.076 at 40, 0.079-0.085 at 45, 0.094-0.101 at 55, against a bar of
        // 0.0608. FX-2S ships 45 (D101 said 55; at 55 the shoulder's limit cone, measured from the bind, stopped the bow
        // draw short of the nock) and measured 0.0789 / 0.0818 / 0.0846 on the shipped kit.
        var cfg = PeopleShipped.Config.Value;
        var hang = kit.Catalog.HangCtrl;
        foreach (var build in PeopleKit.Builds)
        {
            var bar = 0.0;
            foreach (var (name, ctrlOf) in new (string, Func<JsonArray, JsonArray>)[]
            {
                ("revision-0 hanging arm", sh => new JsonArray(Pt(sh, 0, 0, 0), Pt(sh, 0.01, -0.19, 0.015), Pt(sh, 0.025, -0.37, 0.025), Pt(sh, 0.04, -0.42, 0.03))),
                ("G bound at 30 degrees", sh => new JsonArray(hang.Select(h => (JsonNode)Turned(sh, h.X - hang[0].X, h.Y - hang[0].Y, h.Z - hang[0].Z, 30)).ToArray())),
            })
            {
                var row = kit.BaseRow(build, "round");
                var bone = row["bones"]!.AsArray().First(b => (string?)b!["id"] == "arm.R")!;
                bone["ctrl"] = ctrlOf(bone["ctrl"]![0]!.AsArray());
                var id = $"people.test.armgap.{build}";
                var r0 = BodyResolver.ResolveRow(id, cfg.ParseSpeciesRow(row, id, "fixture", new List<string>()), cfg, Env.Rows);
                Assert.False(r0.IsMiss, r0.MissReason);
                bar = ((LoftDef)r0.Parts.First(p => p.Id == "arm.R")).JoinK + kit.Lattice(build).Cells[1];
                var (gap, at) = ArmGap(r0);
                _out.WriteLine($"{build} fixture '{name}': gap {gap:0.0000} at arm s {at:0.00} (bar {bar:0.0000}, margin {bar - gap:0.0000})");
                Assert.True(gap <= bar, $"{build}: the fixture '{name}' passed the gap check ({gap:0.0000})");
            }
        }

        // A point at (dx, dy, dz) from the composed shoulder, and a hanging offset turned deg outward about the forward
        // (x) axis through it: the bind's own turn (RaceTree.ApplyHang, spec 3.1.2), the outer side +z on the right arm.
        static JsonArray Pt(JsonArray sh, double dx, double dy, double dz)
            => new(sh[0]!.GetValue<double>() + dx, sh[1]!.GetValue<double>() + dy, sh[2]!.GetValue<double>() + dz);
        static JsonArray Turned(JsonArray sh, double dx, double dy, double dz, double deg)
        {
            var a = deg * Math.PI / 180;
            return Pt(sh, dx, dy * Math.Cos(a) + dz * Math.Sin(a), -dy * Math.Sin(a) + dz * Math.Cos(a));
        }
    }

    // ---- the heroic body at rest (spec 11.3 HeroicRestApex, D91; D108's rest frame) ----------------------------------

    /// <summary>
    /// The standard round body as the game draws it standing still: the solver's rest pose after thirty ticks (the
    /// idle settled, the arms at the light family's 6-degree splay), CPU-skinned at LOD0 and placed by BodyLocal, which
    /// carries the rig's rest crouch (fact 109: the root lowered by the crouch, about 0.0175 tiles on G). Returns the
    /// apex (the highest vertex) and the eye centre (eye.R's bind centre carried by head.0), both in tiles above the feet.
    /// </summary>
    private static (double Apex, double Eye) RestApexAndEye(PeopleWorld w, string build, string head)
    {
        var b = w.Base(build, head);
        var rig = w.Assembler.Rig(b);
        var s = new BodyPoseSolver(rig, b.Recipe, PeopleShipped.Config.Value, 0f, SpawnReason.Streamed);
        var people = new PeopleInput { Motion = PeopleMotion.From(w.Kit.Motion), BindSplayDeg = (float)w.Kit.BindSplayDeg, ArmSplayDeg = 6f, FacingOverrideDeg = 0f };
        var input = new PoseInput
        {
            Dt = 1f / 60f, CameraDistance = 5f, SpeedNominal = 6f, HpFrac = 1f, Alive = true, Ai = BodyAiState.Idle,
            Phase = BodyAttackPhase.Idle, StrikeU = float.NaN, StatusHue = Colors.White, People = people,
        };
        for (var t = 1; t <= 30; t++) { input.Tick = t; s.Solve(input, (_, _) => 0f); }
        var skin = new Transform3D[rig.JointCount];
        for (var j = 0; j < skin.Length; j++) skin[j] = s.JointGlobals[j] * rig.Binds[j];
        var (p, _) = CpuSkin.Apply(b.Lods[0]!, skin);
        var body = s.BodyLocal;
        var apex = p.Max(v => (body * v).Y);
        var eye = (BlobDef)b.Recipe.Parts.First(x => x.Id == "eye.R");
        var eyeY = (body * (skin[rig.IndexOf("head.0")] * (eye.Center * b.Recipe.Unit))).Y;
        return (apex, eyeY);
    }

    [Fact]
    public void HeroicRestApex()
    {
        // Spec 11.3 (S7a; D91): G keeps today's 1.70 tiles while the head shrinks to 7.5 heads and the hip rises, so
        // the figure the game draws at rest still stands 1.70 +- 0.03 (the crouch lowers it about 0.02) and its eye sits
        // within 0.06 of the 1.55 first-person pivot (OrbitCamera, fact 3), which spec 6's framing was tuned at.
        var (apex, eye) = RestApexAndEye(PeopleWorld.Shipped.Value, "standard", "round");
        _out.WriteLine($"standard round at rest: apex {apex:0.0000} tiles, eye {eye:0.0000} tiles");
        Assert.InRange(apex, 1.67, 1.73);
        Assert.InRange(eye, 1.49, 1.61);

        // The case can fail: a standard build at fit 1.55 (a 1.79-tile body) stands too tall and sees from too high.
        var tall = PeopleWorld.Fixture("standard at fit 1.55", j => j["builds"]!["standard"]!["fit"] = 1.55);
        var (tApex, tEye) = RestApexAndEye(tall, "standard", "round");
        _out.WriteLine($"fixture fit 1.55: apex {tApex:0.0000}, eye {tEye:0.0000}");
        Assert.False(tApex is >= 1.67 and <= 1.73, $"the fit-1.55 fixture's apex {tApex:0.0000} passed");
        Assert.False(tEye is >= 1.49 and <= 1.61, $"the fit-1.55 fixture's eye {tEye:0.0000} passed");
    }

    /// <summary>The leg panels of the robe's step 1, each posed by the rig's own rest crouch (a fresh solver's rest
    /// pose: the crouched root and each leg's two-bone IK to its foot rest, before any idle), as (id, tilt from the
    /// vertical in degrees, authored flare).</summary>
    private static List<(string Id, double Tilt, double Flare)> RobePanelTilts(PeopleWorld w, string build)
    {
        var b = w.Base(build, "round");
        var rig = w.Assembler.Rig(b);
        var rest = new BodyPoseSolver(rig, b.Recipe, PeopleShipped.Config.Value, 0f, SpawnReason.Streamed);
        var robe = w.Dress(build, new[] { new Outfit("chestplate", "robes", 1, -1) });
        var list = new List<(string, double, double)>();
        foreach (var lp in robe.Where(p => p.PieceId.StartsWith("robe.panel.", StringComparison.Ordinal)))
        {
            var flare = (double)w.Kit.Pieces[lp.PieceId].Forms.Single(f => f.Kind == KitFormKind.Panel).Json["flare"]!;
            var slab = w.Builder.Build(build, "round", lp, false).Recipe.Parts.OfType<SlabDef>().Single();
            var up = rest.JointGlobals[rig.IndexOf(slab.Rides!)].Basis * (slab.Rot * Vector3.Up);
            list.Add((lp.PieceId, Math.Acos(Math.Clamp(up.Y / up.Length(), -1, 1)) * 180 / Math.PI, flare));
        }
        return list;
    }

    [Fact]
    public void RestLegHangsTheRobePanels()
    {
        // D108 (S7a's done-when: "each build's restLeg written and one robe panel measured to hang at its flare at
        // rest"): the builder turns every leg panel by the inverse of its build's restLeg, so the rig's rest crouch
        // (fact 109: the thigh about 9 degrees forward on G) brings it back to its flare. The 2-degree-of-freedom frame
        // cannot undo the crouch's small twist about the leg, so each panel lands within 0.5 degrees, not exactly
        // (S7a measured 7.96-12.04 against flares 8 and 12). Every build, both sides.
        var w = PeopleWorld.Shipped.Value;
        foreach (var build in PeopleKit.Builds)
        {
            var tilts = RobePanelTilts(w, build);
            Assert.Equal(8, tilts.Count);
            foreach (var (id, tilt, flare) in tilts)
            {
                _out.WriteLine($"{build} {id}: {tilt:0.000} degrees from vertical at rest (flare {flare})");
                Assert.True(Math.Abs(tilt - flare) < 0.5, $"{build} {id} hangs {tilt:0.000} degrees from vertical, not its flare {flare}");
            }
        }
        // The case can fail: without restLeg the crouch swings the thigh panels out of their flare.
        var straight = PeopleWorld.Fixture("no restLeg", j => { foreach (var (_, b) in j["builds"]!.AsObject()) b!.AsObject().Remove("restLeg"); });
        var front = RobePanelTilts(straight, "standard").First(t => t.Id == "robe.panel.F.R");
        _out.WriteLine($"no restLeg: robe.panel.F.R {front.Tilt:0.000} degrees (flare {front.Flare})");
        Assert.True(Math.Abs(front.Tilt - front.Flare) > 3, $"without restLeg the front panel still hung at its flare ({front.Tilt:0.000})");
    }
}
