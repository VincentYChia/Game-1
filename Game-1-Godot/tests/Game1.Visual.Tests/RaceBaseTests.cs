using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// THE RACES' BASE BODIES AND THE PIECES ON THEM (PEOPLE_AND_GEAR_BUILD_SPEC 5.1, 5.2 and 5.5's revision 3; 3.1.5's
/// frames; T42's S4 rows; RV3R-23, RV3R-32; task S4).
///
/// The fixture half runs on S1a's toy-race kit (tests/Game1.Core.Tests/fixtures/humanoid-kit-races.json: a posture, wing
/// and tail bones, a claw on the wrist, a jaw on jaw.0, a ctrl-loft cranium with a race helmet on it, a trapezius with a
/// shellWith companion, feature pieces one of which is an absolute hanging-frame trailer, a fixed-surface wing mount
/// through seats, per-build restLeg and a canon block). What it pins:
///   * every toy build x head resolves through PeopleKit with no MISS and no notice, keeps G's 19 joints in G's order
///     with the wing joints after, and the race's heads share one lattice per (race, build)
///     (ToyBasesResolveWithTheirJointsAndOneLatticePerBuild); Core's twin of the body spline reads the composed rows as
///     the engine does (CoreSplineAgreesWithTheEngine, S1b's flag 4);
///   * every feature and always piece builds at every LOD with no builder notice, and a skin-to-accent gradient decodes
///     between the two piece keys exactly and assembles to the look's skin and accent tones
///     (FeaturePiecesBuildAndTheirKeysDecode);
///   * D110: a torso shell is wider by the toy's torso and shells its trapezius companion, which stands proud of the
///     shell without it (ATorsoShellCoversItsCompanion); a shell on the ctrl-loft cranium builds, is keyed by the head
///     and encloses it, a band on it builds, and a stud seated on it stands on its own spline's surface
///     (ACraniumShellBuildsAndEnclosesIt);
///   * D100 and D108: a knee pad authored at the canonical knee sits at the toy's knee and a robe panel hangs from the
///     toy's mapped hip with its mapped length (TheMapsCarryAKneePadAndAPanel); a hip panel and a knee panel, posed by
///     the rig's rest crouch, hang at their flare from the vertical (TheRestFrameHangsThePanels);
///   * D106: a trailer's root lands on the postured, bound and build-shifted shoulder (ATrailerRootRidesThePosturedShoulder);
///   * spec 5.5 revision 3: a fixed-swatch anatomy part (the claw, the wing blade) keeps its baked colour, a joint-region
///     part (the toy jaw) takes the skin tone at the head band, and the apex leaves the wings out
///     (AssemblySubstitutesByJointAndKeepsFixedColours);
///   * Planoman's ids are as before revision 3 (PlanomanIdsAreUnprefixed).
/// The shipped half (behind PeopleTestGates.RaceDataSkip, which S7c clears) runs the same checks on the shipped races:
/// the 24 base recipes, T31 on every race and build, S7b's stature and wing-apex rows, and RolePropsFitEveryRace.
///
/// Mutations that turn this file red (section 11; seen red at S4): carry absolute arm-chain points by the bind alone
/// (no posture shoulder carry) - ATrailerRootRidesThePosturedShoulder; switch the canonical maps off in the builder -
/// TheMapsCarryAKneePadAndAPanel; switch the rest frame off - TheRestFrameHangsThePanels; drop the shellWith
/// companions - ATorsoShellCoversItsCompanion; substitute every base part whatever its swatch -
/// AssemblySubstitutesByJointAndKeepsFixedColours (the claw); let the wings into the apex - the same case's apex row;
/// skip the feature decode - FeaturePiecesBuildAndTheirKeysDecode; key the lattice by build alone -
/// ToyBasesResolveWithTheirJointsAndOneLatticePerBuild; write a ctrl loft's shell without its ctrl, or sample a ctrl loft
/// along a bone it does not have - ACraniumShellBuildsAndEnclosesIt (its shell row and its seated-stud row). The fixtures inside the cases are permanent: the toy kit without its shellWith
/// key, without its canon block and without its restLeg rows, and a cranium shell 0.012 thinner than the cranium.
/// </summary>
public class RaceBaseTests
{
    private readonly ITestOutputHelper _out;

    public RaceBaseTests(ITestOutputHelper output) => _out = output;

    private const string Toy = "toy";
    private static readonly ParallelOptions Par = new() { MaxDegreeOfParallelism = 4 };

    // ---- the fixture kits ----------------------------------------------------------------------------------------------

    /// <summary>A Core fixture, found by walking up from the test binary to the repository's tests/Game1.Core.Tests.</summary>
    internal static string CoreFixture(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = System.IO.Path.Combine(dir.FullName, "tests", "Game1.Core.Tests", "fixtures", name);
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new FileNotFoundException($"tests/Game1.Core.Tests/fixtures/{name} not found above {AppContext.BaseDirectory}");
    }

    /// <summary>The toy-race kit as JSON, with this file's two test-only pieces added: a knee pad authored at the
    /// canonical knee (revision 2's leg s 0.44849306, D100 rule 1) and the spined crest with a skin-to-accent gradient
    /// on every spike (the Versyn crest's fire tips, D103), so the two piece keys meet in one mesh.</summary>
    private static JsonObject ToyJson()
    {
        var json = JsonNode.Parse(File.ReadAllText(CoreFixture("humanoid-kit-races.json")))!.AsObject();
        var pieces = json["pieces"]!.AsArray();
        pieces.Add(JsonNode.Parse("""
            { "id": "test.kneepad.X", "slot": "LEGS", "layer": 4, "surface": "body", "parts": [
                { "form": "pad", "place": { "seat": { "part": "leg.X", "s": 0.44849306, "dir": "front" }, "standoff": 0.006 }, "step": 1 } ] }
            """));
        var crest = (JsonObject)pieces.OfType<JsonObject>().First(p => (string?)p["id"] == "toy.crest.spined").DeepClone();
        crest["id"] = "test.crest.gradient";
        foreach (var part in crest["parts"]!.AsArray().OfType<JsonObject>())
            part["regions"] = JsonNode.Parse("""[ { "kind": "gradient", "axis": "s", "stops": [[0.4, "skin"], [1, "accent"]] } ]""");
        pieces.Add(crest);
        // A stud seated on the cranium, a base loft with its own ctrl (D110: "shells, bands and seats ... on a base loft
        // with explicit ctrl"): the seat must sample the cranium's own spline.
        pieces.Add(JsonNode.Parse("""
            { "id": "test.cranium.stud", "race": "toy", "slot": "HEAD", "layer": 4, "surface": "trim", "parts": [
                { "kind": "blob", "place": { "seat": { "part": "cranium", "s": 0.5, "dir": "top" }, "standoff": 0.004 }, "radii": [0.010, 0.010, 0.010] } ] }
            """));
        return json;
    }

    private sealed record Fixture(KitCatalog Catalog, PeopleKit Kit, PieceBuilder Builder, LookAssembler Assembler);

    private static Fixture Make(Action<JsonObject>? edit = null)
    {
        var json = ToyJson();
        edit?.Invoke(json);
        var catalog = KitCatalog.Parse(json.ToJsonString());
        var kit = new PeopleKit(catalog, PeopleShipped.Config.Value, Env.Rows, Par);
        var builder = new PieceBuilder(kit, PeopleShipped.Palette.Value, PeopleShipped.Npc.Value.Muted);
        var assembler = new LookAssembler(catalog, PeopleShipped.Config.Value, PeopleShipped.Palette.Value, PeopleShipped.Npc.Value.Muted,
                                          PeopleShipped.Context.Value.Gear.SlotCodes, Par);
        return new Fixture(catalog, kit, builder, assembler);
    }

    private static readonly Lazy<Fixture> ToyKit = new(() => Make());

    /// <summary>The routine mesher diagnostics enemies print at boot too (PieceBuilderTests' list).</summary>
    private static bool Routine(string notice)
        => notice.Contains("demoted to DETAIL", StringComparison.Ordinal)
           || notice.Contains("clamped to", StringComparison.Ordinal) && notice.Contains("bevel", StringComparison.Ordinal)
           || notice.Contains("curvature guard", StringComparison.Ordinal)
           || notice.Contains("root is not buried", StringComparison.Ordinal);

    private static LookPiece Worn(KitCatalog kit, string id, string param = "", string material = "leather")
    {
        var p = kit.Pieces[id];
        return new LookPiece(p.Id, p.Material ?? (p.Surface is "body" or "trim" or "hum" ? material : ""), p.Layer, p.Slot, p.Surface,
                             p.EquipSlot, param);
    }

    private static readonly string[] BipedJoints =
    {
        "root", "spine.0", "spine.1", "spine.2", "neck.0", "head.0", "jaw.0",
        "arm.R.0", "arm.R.1", "arm.R.2", "arm.L.0", "arm.L.1", "arm.L.2",
        "leg.R.0", "leg.R.1", "leg.R.2", "leg.L.0", "leg.L.1", "leg.L.2",
    };

    private static void CheckBase(PeopleKit kit, string race, string build, string head, IReadOnlyList<string> planomanOrder, List<string> problems)
    {
        var r = kit.BaseRecipe(race, build, head, out var notices);
        var tag = $"{race}/{build}/{head}";
        if (r.IsMiss) { problems.Add($"{tag}: MISS {r.MissReason}"); return; }
        foreach (var n in notices) problems.Add($"{tag}: notice {n}");
        if (r.EnemyId != PeopleKit.BaseId(race, build, head)) problems.Add($"{tag}: id {r.EnemyId}");
        var joints = BodyRules.JointOrder(r);
        if (!joints.Take(19).SequenceEqual(planomanOrder)) problems.Add($"{tag}: the first 19 joints are {string.Join(" ", joints.Take(19))}");
        foreach (var j in joints.Skip(19))
            if (!(j.StartsWith("wing.", StringComparison.Ordinal) || j.StartsWith("wingtail.", StringComparison.Ordinal)))
                problems.Add($"{tag}: joint {j} after G's 19 is not a wing joint");
        if (Math.Abs(r.Unit - RaceTree.BuildOf(kit.Catalog, race, build).Fit) > 1e-5) problems.Add($"{tag}: unit {r.Unit}");
        if ((head == kit.LatticeHeadOf(race)) != (r.PieceCells is null)) problems.Add($"{tag}: piece mode on the wrong head");
    }

    /// <summary>Every head of the race's build meshed at every LOD on one grid (spec 5.2 item 5 per race).</summary>
    private static void CheckLattice(PeopleKit kit, string race, string build, List<string> problems)
    {
        var lattice = kit.Lattice(race, build);
        foreach (var head in kit.HeadsOf(race))
            for (var lod = 0; lod < 3; lod++)
            {
                BodyMesher.Build(kit.BaseRecipe(race, build, head), kit.Config, lod, Par, out var rep);
                if (rep.Cell != lattice.Cells[lod] || rep.GridOrigin != lattice.Origins[lod])
                    problems.Add($"{race}/{build}/{head} LOD{lod}: cell {rep.Cell} origin {rep.GridOrigin}, lattice {lattice.Cells[lod]} {lattice.Origins[lod]}");
            }
    }

    // ==================================================================================================================
    // The fixture half
    // ==================================================================================================================

    [Fact]
    public void PlanomanIdsAreUnprefixed()
    {
        // D102: Planoman's ids, keys and texts keep no race segment, which is what proves S4 inert; the other races carry
        // theirs in every id.
        Assert.Equal("people.base.standard.round", PeopleKit.BaseId(KitCatalog.Planoman, "standard", "round"));
        Assert.Equal(PeopleKit.BaseId("standard", "round"), PeopleKit.BaseId(KitCatalog.Planoman, "standard", "round"));
        Assert.Equal("people.base.toy.standard.blunt", PeopleKit.BaseId(Toy, "standard", "blunt"));
        Assert.Equal(PieceBuilder.RecipeId("slim", "-", "tunic.torso", "cloth", false, ""),
                     PieceBuilder.RecipeId(KitCatalog.Planoman, "slim", "-", "tunic.torso", "cloth", false, ""));
        Assert.Equal("people.piece.toy.slim.-.tunic.torso.cloth.0.", PieceBuilder.RecipeId(Toy, "slim", "-", "tunic.torso", "cloth", false, ""));
        // The two-argument forms are Planoman's own recipe, hash for hash (on the shipped kit, as the game builds it).
        var shipped = PeopleShipped.Kit.Value;
        Assert.Equal(shipped.BaseRecipe("broad", "square").Hash, shipped.BaseRecipe(KitCatalog.Planoman, "broad", "square").Hash);
        var piece = PeopleShipped.Finish(new[] { PeopleShipped.Worn(PeopleShipped.Catalog.Value.Pieces["tunic.torso"]) }, "standard")[0];
        Assert.Equal(PeopleShipped.Builder.Value.Build("standard", "round", piece, false).Recipe.Hash,
                     PeopleShipped.Builder.Value.Build(KitCatalog.Planoman, "standard", "round", piece, false).Recipe.Hash);
    }

    [Fact]
    public void ToyBasesResolveWithTheirJointsAndOneLatticePerBuild()
    {
        var f = ToyKit.Value;
        Assert.Empty(f.Catalog.Notices);
        var planoman = BodyRules.JointOrder(f.Kit.BaseRecipe("standard", "round"));
        Assert.Equal(19, planoman.Count);
        Assert.Equal(BipedJoints.OrderBy(j => j, StringComparer.Ordinal), planoman.OrderBy(j => j, StringComparer.Ordinal));
        var problems = new List<string>();
        var count = 0;
        foreach (var build in f.Kit.BuildsOf(Toy))
            foreach (var head in f.Kit.HeadsOf(Toy))
            {
                CheckBase(f.Kit, Toy, build, head, planoman, problems);
                count++;
            }
        foreach (var build in f.Kit.BuildsOf(Toy)) CheckLattice(f.Kit, Toy, build, problems);
        var toyJoints = BodyRules.JointOrder(f.Kit.BaseRecipe(Toy, "standard", "blunt"));
        _out.WriteLine($"toy: {count} bases; joints {toyJoints.Count}: {string.Join(" ", toyJoints)}");
        _out.WriteLine($"lattice cell LOD0: toy standard {f.Kit.Lattice(Toy, "standard").Cells[0]:0.00000}, planoman standard {f.Kit.Lattice("standard").Cells[0]:0.00000}");
        foreach (var p in problems) _out.WriteLine("PROBLEM " + p);
        Assert.Empty(problems);
        Assert.Equal(6, count);
        Assert.Equal(25, toyJoints.Count);
        Assert.Equal(new[] { "wing.L.0", "wing.L.1", "wing.R.0", "wing.R.1", "wingtail.L.0", "wingtail.R.0" },
                     toyJoints.Skip(19).OrderBy(j => j, StringComparer.Ordinal));
    }

    [Fact]
    public void CoreSplineAgreesWithTheEngine()
    {
        // S1b's flag 4: Core's RaceBody re-writes the body system's bone spline (fact 96) for the canonical maps; on every
        // composed toy row its control-point s must equal the engine's BoneSpline's, or a mapped s would land beside the
        // joint the engine draws.
        var f = ToyKit.Value;
        var worst = 0.0;
        foreach (var build in f.Kit.BuildsOf(Toy))
            foreach (var head in f.Kit.HeadsOf(Toy))
            {
                var row = f.Kit.BaseRow(Toy, build, head);
                var core = new RaceBody(row);
                var r = f.Kit.BaseRecipe(Toy, build, head);
                foreach (var bone in new[] { "spine", "arm.R", "leg.R" })
                {
                    var b = r.Bones.First(x => x.Id == bone);
                    var engine = new BodyGeometry.BoneSpline(b.Ctrl, b.Frame, b.RmfRef);
                    for (var k = 1; k <= 2; k++)
                        worst = Math.Max(worst, Math.Abs(engine.CtrlS(k) - core.CtrlS(bone, k)));
                }
            }
        _out.WriteLine($"largest CtrlS difference, Core twin against the engine's spline: {worst:0.0e0}");
        Assert.True(worst < 1e-5, $"the Core spline twin differs from the engine's by {worst}");
    }

    [Fact]
    public void FeaturePiecesBuildAndTheirKeysDecode()
    {
        var f = ToyKit.Value;
        var race = f.Catalog.Races[Toy];
        var ids = race.Features.Values.SelectMany(l => l.Options.Values).SelectMany(x => x).SelectMany(KitCatalog.Expand)
                      .Concat(race.Always).Append("test.crest.gradient").Distinct(StringComparer.Ordinal).ToArray();
        var problems = new List<string>();
        foreach (var id in ids)
        {
            var kp = f.Catalog.Pieces[id];
            // The wing mount is a strap through five seats (a yoke through three, a strut each): one t_out each, here 0.
            var seats = kp.Parts.OfType<JsonObject>().Sum(p => p["ctrl"] is JsonArray c ? c.OfType<JsonObject>().Count() : 0);
            var param = string.Join(",", Enumerable.Repeat("0.000", seats));
            var res = f.Builder.Build(Toy, "standard", "blunt", Worn(f.Catalog, id, param), muted: false);
            if (res.InvalidReason is not null) problems.Add($"{id}: invalid: {res.InvalidReason}");
            foreach (var n in res.Notices) problems.Add($"{id}: builder notice: {n}");
            for (var lod = 0; lod < 3; lod++)
            {
                var a = BodyMesher.Build(res.Recipe, f.Kit.Config, lod, Par);
                foreach (var n in a.Stats.Notices.Where(n => !Routine(n))) problems.Add($"{id} LOD{lod}: mesher notice: {n}");
                if (lod == 0 && a.IndicesCcw.Length == 0) problems.Add($"{id}: LOD0 meshed nothing");
            }
            _out.WriteLine($"{id}: {res.Recipe.EnemyId} parts {res.Recipe.Parts.Length} swatches {string.Join(",", res.Recipe.Palette.Keys)}");
        }
        foreach (var p in problems) _out.WriteLine("PROBLEM " + p);
        Assert.Empty(problems);

        // The fixed surface is the race palette's armature, baked as it is (identity, never banded, never muted).
        var mount = f.Builder.Build(Toy, "standard", "blunt", Worn(f.Catalog, "toy.mount", "0.000,0.000,0.000,0.000,0.000"), muted: true);
        Assert.Equal(new Color(0xA2 / 255f, 0x9E / 255f, 0x95 / 255f, 1f), mount.Recipe.Palette["fixed"].Srgb);

        // The two keys decode exactly: every skin- or accent-keyed vertex of the gradient crest lies on the line between
        // the keys, at a weight in [0, 1], and the line's two ends and its middle are all drawn.
        var crest = Worn(f.Catalog, "test.crest.gradient");
        var mesh = f.Assembler.MeshPiece(f.Builder, Toy, "standard", "blunt", crest, muted: false, new[] { 0 });
        var arrays = mesh.Lod(0);
        var skinKey = KeyColour(PieceBuilder.SkinKeyHex);
        var accentKey = KeyColour(PieceBuilder.AccentKeyHex);
        int keyed = 0, pureSkin = 0, pureAccent = 0, between = 0;
        var worst = 0.0;
        for (var v = 0; v < arrays.Positions.Length; v++)
        {
            var kind = (PeopleVertexKind)mesh.Kinds[0]![v];
            if (kind is not (PeopleVertexKind.Skin or PeopleVertexKind.Accent)) continue;
            keyed++;
            var c = arrays.Colors[v];
            var w = LookAssembler.FeatureKeyWeight(c);
            Assert.InRange(w, -1e-4, 1 + 1e-4);
            worst = Math.Max(worst, Math.Abs(w * skinKey.R + (1 - w) * accentKey.R - c.R));
            worst = Math.Max(worst, Math.Abs(w * skinKey.G + (1 - w) * accentKey.G - c.G));
            worst = Math.Max(worst, Math.Abs(w * skinKey.B + (1 - w) * accentKey.B - c.B));
            if (w > 1 - 1e-4) pureSkin++; else if (w < 1e-4) pureAccent++; else between++;
        }
        _out.WriteLine($"gradient crest: {keyed} keyed vertices (skin {pureSkin}, accent {pureAccent}, between {between}); worst reconstruction {worst:0.0e0}");
        Assert.True(worst < 1e-4, $"a feature vertex is off the skin-accent key line by {worst}");
        Assert.True(pureSkin > 0 && pureAccent > 0 && between > 0, "the gradient crest does not span both keys");

        // ...and assemble to the look's skin and accent tones (the toy's ramps) at the piece's slot band.
        var look = ToyLook(f, new[] { crest });
        var baseMesh = f.Assembler.MeshBase(f.Kit, Toy, "standard", "blunt", new[] { 0 });
        var assembled = f.Assembler.Assemble(look, baseMesh, new[] { mesh }, 0, out _, out var sources);
        var band = PeopleShipped.Palette.Value.ValueBands["HEAD"];
        var skin = LookColor.FromHex(race.Tones!.Skin[look.SkinTone]).ScaleValue(band);
        var accent = LookColor.FromHex(race.Tones.Accent[look.AccentTone]).ScaleValue(band);
        var off = 0.0;
        var checkedVerts = 0;
        for (var o = 0; o < assembled.Positions.Length; o++)
        {
            if (sources.Mesh[o] != 0) continue;
            var raw = arrays.Colors[sources.Vertex[o]];
            var w = Math.Clamp(LookAssembler.FeatureKeyWeight(raw), 0, 1);
            var got = assembled.Colors[o];
            off = Math.Max(off, Math.Abs(w * skin.R + (1 - w) * accent.R - got.R));
            off = Math.Max(off, Math.Abs(w * skin.G + (1 - w) * accent.G - got.G));
            off = Math.Max(off, Math.Abs(w * skin.B + (1 - w) * accent.B - got.B));
            Assert.Equal(raw.A, got.A);
            checkedVerts++;
        }
        _out.WriteLine($"assembled crest: {checkedVerts} vertices, worst tone error {off:0.0e0}");
        Assert.True(checkedVerts > 0);
        Assert.True(off < 1e-4, $"an assembled feature vertex is {off} off its skin-accent blend");
    }

    private static Color KeyColour(string hex)
    {
        var c = LookColor.FromHex(hex);
        static float B(double v) => (float)Math.Round(v * 255.0) / 255f;
        return new Color(B(c.R), B(c.G), B(c.B), 1f);
    }

    private static LookRecipe ToyLook(Fixture f, IReadOnlyList<LookPiece> pieces, string build = "standard", string head = "blunt")
        => new()
        {
            KitVersion = f.Catalog.KitVersion, Race = Toy, Build = build, Head = head, SkinTone = 1, AccentTone = 0, HairTone = 0,
            UnderlayerTint = "#4E5A6A", Muted = false, ArmSplayDeg = 6f, Pieces = pieces, Held = Array.Empty<HeldLook>(),
            Flair = Array.Empty<FlairItem>(), Mark = false, DevMarker = false, Notices = Array.Empty<string>(),
        };

    /// <summary>The fraction of a base part's LOD0 vertices lying inside a piece's MASS field (both in tiles, one bind).</summary>
    private static (double Fraction, int Count, double WorstOut) Enclosed(Fixture f, string race, string build, string head, BodyRecipe piece, string part)
    {
        var r = f.Kit.BaseRecipe(race, build, head);
        var a = BodyMesher.Build(r, f.Kit.Config, 0, Par, out var rep);
        var index = Array.FindIndex(r.Parts, p => p.Id == part);
        Assert.True(index >= 0, $"{r.EnemyId} has no part {part}");
        var field = BodyMesher.MassField(piece, f.Kit.Config, false);
        int inside = 0, n = 0;
        var worst = double.NegativeInfinity;
        for (var v = 0; v < a.Positions.Length; v++)
        {
            if (rep.VertexPart[v] != index) continue;
            n++;
            var d = field(a.Positions[v]);
            if (d < 0) inside++;
            worst = Math.Max(worst, d);
        }
        return (n == 0 ? 0 : inside / (double)n, n, worst);
    }

    [Fact]
    public void ATorsoShellCoversItsCompanion()
    {
        // D110: the toy's trapezius rides spine.2 above the torso's top, so a torso shell that copied the torso alone
        // would leave it standing proud of every tunic; with its shellWith companion the tunic shells it too.
        var f = ToyKit.Value;
        var tunic = Worn(f.Catalog, "tunic.torso");
        var toy = f.Builder.Build(Toy, "standard", "blunt", tunic, false);
        var plan = f.Builder.Build("standard", "round", tunic, false);
        Assert.Null(toy.InvalidReason);
        Assert.Empty(toy.Notices);
        LoftDef Shell(BodyRecipe r) => (LoftDef)r.Parts.First(p => p.Id == "tunic.torso.0");
        float BAt(LoftDef l, float s) => l.Prof.First(k => Math.Abs(k.S - s) < 1e-6f).B;
        // Wider by its torso: the shell is the base profile plus t, so its excess over Planoman's at the chest key (s 0.75)
        // is exactly the toy torso's (b 0.128 against 0.118).
        var wider = BAt(Shell(toy.Recipe), 0.75f) - BAt(Shell(plan.Recipe), 0.75f);
        _out.WriteLine($"tunic.torso half-width at s 0.75: toy {BAt(Shell(toy.Recipe), 0.75f):0.000000}, planoman {BAt(Shell(plan.Recipe), 0.75f):0.000000}");
        Assert.Equal(0.010, wider, 5);
        var companions = toy.Recipe.Parts.Where(p => p.Id.Contains(".with.", StringComparison.Ordinal)).Select(p => p.Id).ToArray();
        _out.WriteLine($"toy tunic companions: {string.Join(", ", companions)}");
        Assert.Equal(new[] { "tunic.torso.0.with.traps.L", "tunic.torso.0.with.traps.R" }, companions.OrderBy(x => x, StringComparer.Ordinal));
        Assert.DoesNotContain(plan.Recipe.Parts, p => p.Id.Contains(".with.", StringComparison.Ordinal));
        foreach (var side in new[] { "traps.R", "traps.L" })
        {
            var (fraction, n, worst) = Enclosed(f, Toy, "standard", "blunt", toy.Recipe, side);
            _out.WriteLine($"{side}: {n} vertices, {fraction:P1} inside the tunic, farthest out {worst:0.0000} tiles");
            Assert.True(n > 0);
            Assert.Equal(1.0, fraction);
        }

        // Its fixture: the same kit with no shellWith key - the tunic copies the torso alone and the trapezius stands out.
        var bare = Make(json => json["races"]![Toy]!["add"]!.AsArray().OfType<JsonObject>().First(p => (string?)p["id"] == "traps.R").Remove("shellWith"));
        var lone = bare.Builder.Build(Toy, "standard", "blunt", Worn(bare.Catalog, "tunic.torso"), false);
        Assert.DoesNotContain(lone.Recipe.Parts, p => p.Id.Contains(".with.", StringComparison.Ordinal));
        var (loneFraction, _, loneWorst) = Enclosed(bare, Toy, "standard", "blunt", lone.Recipe, "traps.R");
        _out.WriteLine($"fixture without shellWith: traps.R {loneFraction:P1} inside, farthest out {loneWorst:0.0000} tiles");
        Assert.True(loneFraction < 0.5, "the trapezius was enclosed by a tunic with no companion: the check cannot see a missing companion");
    }

    [Fact]
    public void ACraniumShellBuildsAndEnclosesIt()
    {
        // D110, fact 111, RV3R-23: the toy's race helmet is a shell on the cranium, a loft with its own ctrl riding head.0;
        // before S4 the builder threw on it. It builds along the cranium's own spline, rides its joint, is keyed by the
        // head (the head shape moves it), and encloses the cranium it copies.
        var f = ToyKit.Value;
        var helm = Worn(f.Catalog, "toy.band.cranium", material: "iron");
        var problems = new List<string>();
        foreach (var head in f.Kit.HeadsOf(Toy))
        {
            var res = f.Builder.Build(Toy, "standard", head, helm, false);
            Assert.True(res.InvalidReason is null, $"{head}: {res.InvalidReason}");
            Assert.Empty(res.Notices);
            Assert.True(res.HeadBuilt, "a shell on a part riding head.0 is keyed by the head");
            Assert.StartsWith($"people.piece.toy.standard.{head}.toy.band.cranium.", res.Recipe.EnemyId);
            var shell = (LoftDef)res.Recipe.Parts.Single();
            Assert.Null(shell.Bone);
            Assert.Equal("head.0", shell.Rides);
            var a = BodyMesher.Build(res.Recipe, f.Kit.Config, 0, Par);
            Assert.True(a.IndicesCcw.Length > 0, $"{head}: the cranium shell meshed nothing");
            var (fraction, n, worst) = Enclosed(f, Toy, "standard", head, res.Recipe, "cranium");
            _out.WriteLine($"{head}: cranium {n} vertices, {fraction:P1} inside the helmet, farthest out {worst:0.0000} tiles");
            if (fraction < 0.98) problems.Add($"{head}: only {fraction:P1} of the cranium inside its helmet");
        }
        // The band on the same cranium (toy.band.rim, a BD on a ctrl loft) builds too.
        var rim = f.Builder.Build(Toy, "standard", "blunt", Worn(f.Catalog, "toy.band.rim", "0.000", "iron"), false);
        Assert.Null(rim.InvalidReason);
        Assert.Empty(rim.Notices);
        Assert.Empty(problems);

        // A seat on the cranium samples the cranium's own spline: the stud stands its standoff plus its radius off the
        // cranium's surface in the seat's direction (top, turned with the toy's head by the posture, a net 2 degrees
        // forward), rides head.0 (the cranium's joint) and is keyed by the head.
        foreach (var head in f.Kit.HeadsOf(Toy))
        {
            var stud = f.Builder.Build(Toy, "standard", head, Worn(f.Catalog, "test.cranium.stud", "0.000", "iron"), false);
            Assert.True(stud.InvalidReason is null, $"{head}: {stud.InvalidReason}");
            Assert.Empty(stud.Notices);
            Assert.True(stud.HeadBuilt, "a seat on a part riding head.0 is keyed by the head");
            var blob = (BlobDef)stud.Recipe.Parts.Single();
            Assert.Equal("head.0", blob.Rides);
            var geo = f.Builder.Base(Toy, "standard", head);
            var cranium = geo.Loft("cranium");
            Assert.Null(cranium.Bone);
            var a = 2 * Math.PI / 180;
            var dir = new Vector3((float)Math.Sin(a), (float)Math.Cos(a), 0);
            var surface = geo.Surface("cranium", 0.5, dir, 0);
            var want = surface + dir * (0.004f + 0.010f);
            // Independently of the builder's own surface rule: the anchor lies on the cranium's spline section at s 0.5,
            // at the profile's radius from the spline point.
            var spline = new BodyGeometry.BoneSpline(cranium.Ctrl, cranium.Frame, cranium.Ref);
            var (ra, _) = geo.ProfileAt(cranium, 0.5);
            var fromAxis = (surface - spline.PointAt(0.5f)).Length();
            _out.WriteLine($"{head}: stud at {blob.Center}, want {want}; anchor {fromAxis:0.00000} from the cranium's axis (radius {ra:0.00000})");
            Assert.True((blob.Center - want).Length() < 2e-6f, $"{head}: the stud is {(blob.Center - want).Length()} off its seat");
            Assert.Equal(ra, fromAxis, 4);
        }

        // Its fixture: the same shell 0.012 thinner than the cranium is not an enclosure.
        var thin = Make(json => json["pieces"]!.AsArray().OfType<JsonObject>().First(p => (string?)p["id"] == "toy.band.cranium")["parts"]![0]!["t"] = -0.012);
        var inner = thin.Builder.Build(Toy, "standard", "blunt", Worn(thin.Catalog, "toy.band.cranium", material: "iron"), false);
        var (thinFraction, _, _) = Enclosed(thin, Toy, "standard", "blunt", inner.Recipe, "cranium");
        _out.WriteLine($"fixture 0.012 inside: {thinFraction:P1} of the cranium inside");
        Assert.True(thinFraction < 0.5, "a shell inside the cranium passed the enclosure check");
    }

    [Fact]
    public void TheMapsCarryAKneePadAndAPanel()
    {
        // D100 rules 1 and 2 on the toy (its knee at leg s 0.469 against the canonical 0.449; its hip at 0.48 against 0.50).
        var f = ToyKit.Value;
        var noCanon = Make(json => json.Remove("canon"));
        var knee = f.Kit.BaseRecipe(Toy, "standard", "blunt").Bones.First(b => b.Id == "leg.R").Ctrl[1];

        // A knee pad authored at the canonical knee sits on the toy's knee, where unmapped it sits 0.008 above it.
        float PadY(Fixture x) => ((BlobDef)x.Builder.Build(Toy, "standard", "blunt", Worn(x.Catalog, "test.kneepad.R", "0.000"), false).Recipe.Parts.Single()).Center.Y;
        var mapped = PadY(f);
        var unmapped = PadY(noCanon);
        _out.WriteLine($"knee pad centre y: mapped {mapped:0.0000}, unmapped {unmapped:0.0000}, toy knee {knee.Y:0.0000}");
        Assert.True(Math.Abs(mapped - knee.Y) < 0.002, $"the mapped knee pad is {mapped - knee.Y:0.0000} off the toy's knee");
        Assert.True(Math.Abs(unmapped - knee.Y) > 0.005, "the unmapped knee pad already sat on the knee: the fixture cannot show the map");

        // A robe panel authored from the canonical body's 0.52 hangs from the toy's mapped 0.50, with its mapped length
        // (H(0.52) - H(0.12) = 0.500 - 0.111; S3 measured the same heights in the placer). Built with the rest frame off
        // (the fixture kit without restLeg) so its top edge is level and reads directly.
        var flat = Make(json => { foreach (var b in json["races"]![Toy]!["builds"]!.AsObject()) ((JsonObject)b.Value!).Remove("restLeg"); });
        var flatNoCanon = Make(json =>
        {
            json.Remove("canon");
            foreach (var b in json["races"]![Toy]!["builds"]!.AsObject()) ((JsonObject)b.Value!).Remove("restLeg");
        });
        (float Top, float Length) Panel(Fixture x)
        {
            var slab = (SlabDef)x.Builder.Build(Toy, "standard", "blunt", Worn(x.Catalog, "robe.panel.F.R", "0.000,0.000", "cloth"), false).Recipe.Parts.Single();
            var top = slab.Center + slab.Rot * new Vector3(-slab.Half.X, slab.Half.Y, 0);
            return (top.Y, slab.Half.Y * 2);
        }
        var (topMapped, lengthMapped) = Panel(flat);
        var (topRaw, lengthRaw) = Panel(flatNoCanon);
        _out.WriteLine($"robe.panel.F.R top {topMapped:0.0000} length {lengthMapped:0.0000} mapped; {topRaw:0.0000} / {lengthRaw:0.0000} unmapped");
        Assert.Equal(0.500, topMapped, 3);
        Assert.Equal(0.52, topRaw, 3);
        Assert.Equal(0.40, lengthRaw, 4);
        Assert.InRange(lengthMapped, 0.385, 0.392);
    }

    [Fact]
    public void TheRestFrameHangsThePanels()
    {
        // D108: the rig's rest crouch turns the hip by restLeg.hip and the knee by restLeg.knee; a panel built in the rest
        // frame and then posed by exactly that crouch hangs at its flare from the vertical. Without the frame the crouch
        // swings it by the thigh's 14 degrees (the toy's standard restLeg: hip 14 forward 1 out, knee -28).
        var f = ToyKit.Value;
        var noRest = Make(json => { foreach (var b in json["races"]![Toy]!["builds"]!.AsObject()) ((JsonObject)b.Value!).Remove("restLeg"); });
        var rest = RaceTree.RestLeg(f.Catalog, Toy, "standard")!;
        double Tilt(Fixture x, string id, string joint)
        {
            var slab = (SlabDef)x.Builder.Build(Toy, "standard", "blunt", Worn(x.Catalog, id, "0.000,0.000", "cloth"), false).Recipe.Parts.Single();
            var up = slab.Rot * new Vector3(0, 1, 0);
            var posed = RaceTree.RestTurn(rest, joint, new KitVec(up.X, up.Y, up.Z), undo: false);
            return Math.Acos(Math.Clamp(posed.Y / posed.Length, -1, 1)) * 180 / Math.PI;
        }
        foreach (var (id, joint, flare) in new[] { ("robe.panel.F.R", "leg.R.0", 12.0), ("robe.panel.F.L", "leg.L.0", 12.0),
                                                   ("robe.panel.BS.R", "leg.R.1", 8.0), ("robe.panel.BS.L", "leg.L.1", 8.0) })
        {
            var framed = Tilt(f, id, joint);
            var unframed = Tilt(noRest, id, joint);
            _out.WriteLine($"{id}: at rest {framed:0.000} deg from vertical with the rest frame, {unframed:0.000} without (flare {flare})");
            Assert.Equal(flare, framed, 2);
            Assert.True(Math.Abs(unframed - flare) > 3, $"{id} hung at its flare without the rest frame: the fixture cannot show it");
        }
    }

    [Fact]
    public void ATrailerRootRidesThePosturedShoulder()
    {
        // D106, spec 3.1.5: the toy's plates trailer is authored in the race's unpostured hanging frame, relative to its
        // hangCtrl[0] (0, 0.925, 0.140). Its root must land on the composed shoulder (bound, carried by the posture's
        // shoulder displacement, shifted by the build's armZ) plus the hanging offset turned by the kit's 40-degree bind,
        // computed here by hand.
        var f = ToyKit.Value;
        var hang = new Vector3(0f, 0.925f, 0.140f);
        var authored = new Vector3(-0.025f, 0.940f, 0.175f);
        var a = 40 * Math.PI / 180;
        var d = authored - hang;
        var turned = new Vector3(d.X, (float)(d.Y * Math.Cos(a) + d.Z * Math.Sin(a)), (float)(-d.Y * Math.Sin(a) + d.Z * Math.Cos(a)));
        foreach (var build in f.Kit.BuildsOf(Toy))
        {
            var shoulder = f.Kit.BaseRecipe(Toy, build, "blunt").Bones.First(b => b.Id == "arm.R").Ctrl[0];
            var res = f.Builder.Build(Toy, build, "blunt", Worn(f.Catalog, "toy.trailer.plates.R"), false);
            Assert.Null(res.InvalidReason);
            var root = ((LoftDef)res.Recipe.Parts[0]).Ctrl[0];
            var want = shoulder + turned;
            _out.WriteLine($"{build}: shoulder {shoulder}, root {root}, hand-computed {want}, off {(root - want).Length():0.0e0}");
            Assert.True((root - want).Length() < 5e-6f, $"{build}: the trailer root is {(root - want).Length()} off the postured shoulder");
            // The check sees the posture: the unpostured bind alone puts the root about 0.0532 behind (S1b's red row).
            Assert.True((hang + turned - want).Length() > 0.02f, $"{build}: the posture moved the shoulder by less than the check's tolerance");
            var left = ((LoftDef)f.Builder.Build(Toy, build, "blunt", Worn(f.Catalog, "toy.trailer.plates.L"), false).Recipe.Parts[0]).Ctrl[0];
            Assert.Equal(root.X, left.X, 6);
            Assert.Equal(root.Y, left.Y, 6);
            Assert.Equal(-root.Z, left.Z, 6);
        }
    }

    [Fact]
    public void AssemblySubstitutesByJointAndKeepsFixedColours()
    {
        var f = ToyKit.Value;
        var baseMesh = f.Assembler.MeshBase(f.Kit, Toy, "standard", "blunt", new[] { 0 });
        var look = ToyLook(f, Array.Empty<LookPiece>());
        var assembled = f.Assembler.Assemble(look, baseMesh, Array.Empty<PieceMesh>(), 0, out _, out var sources);
        var raw = baseMesh.Lod(0);
        var recipe = baseMesh.Recipe;
        // The mesher's own per-vertex owner, which the kind bytes were read from.
        BodyMesher.Build(recipe, f.Kit.Config, 0, Par, out var rep);
        var palette = PeopleShipped.Palette.Value;
        var skin = LookColor.FromHex(f.Catalog.Races[Toy].Tones!.Skin[look.SkinTone]).ScaleValue(palette.ValueBands["HEAD"]);
        var skinKey = recipe.Palette["skin"].Srgb;
        int claw = 0, blade = 0, jaw = 0;
        var jawOff = 0.0;
        for (var o = 0; o < assembled.Positions.Length; o++)
        {
            var v = sources.Vertex[o];
            var part = recipe.Parts[rep.VertexPart[v]].Id;
            var kind = (PeopleVertexKind)baseMesh.Kinds[0]![v];
            if (part is "claw.R" or "claw.L" or "wing.blade.R" or "wing.blade.L")
            {
                // A fixed-swatch anatomy part keeps the colour the mesher baked, exactly.
                Assert.Equal(PeopleVertexKind.Other, kind);
                Assert.Equal(raw.Colors[v], assembled.Colors[o]);
                if (part.StartsWith("claw", StringComparison.Ordinal)) claw++; else blade++;
            }
            else if (part == "jaw")
            {
                // A part outside the 8 region ids, in a key swatch, riding jaw.0: the head's region and band.
                Assert.Equal(PeopleVertexKind.Head, kind);
                var c = raw.Colors[v];
                if (Math.Abs(c.R - skinKey.R) + Math.Abs(c.G - skinKey.G) + Math.Abs(c.B - skinKey.B) > 1e-6f) continue;
                var got = assembled.Colors[o];
                jawOff = Math.Max(jawOff, Math.Max(Math.Abs(got.R - skin.R), Math.Max(Math.Abs(got.G - skin.G), Math.Abs(got.B - skin.B))));
                jaw++;
            }
        }
        _out.WriteLine($"claw vertices {claw}, blade vertices {blade}, pure-skin jaw vertices {jaw} (worst {jawOff:0.0e0} off the head-band skin tone)");
        Assert.True(claw > 0 && blade > 0 && jaw > 0);
        Assert.True(jawOff < 1e-4, $"the toy jaw is {jawOff} off the substituted skin tone");

        // The apex leaves the wings out (D68): the wing blade rises above the head, and the nameplate stands on the head.
        var wingJoints = BodyRules.JointOrder(recipe).Select((j, i) => (j, i))
                                  .Where(x => x.j.StartsWith("wing", StringComparison.Ordinal)).Select(x => x.i).ToHashSet();
        float bodyTop = float.NegativeInfinity, allTop = float.NegativeInfinity;
        for (var o = 0; o < assembled.Positions.Length; o++)
        {
            allTop = Math.Max(allTop, assembled.Positions[o].Y);
            var best = 0;
            for (var k = 1; k < 4; k++) if (assembled.Weights[o * 4 + k] > assembled.Weights[o * 4 + best]) best = k;
            if (!wingJoints.Contains(assembled.Bones[o * 4 + best])) bodyTop = Math.Max(bodyTop, assembled.Positions[o].Y);
        }
        _out.WriteLine($"apex {assembled.Rest.ApexY:0.0000} tiles; highest vertex {allTop:0.0000}; highest wingless {bodyTop:0.0000}");
        Assert.Equal(bodyTop, assembled.Rest.ApexY);
        Assert.True(allTop > bodyTop + 0.05f, "the toy's wings do not rise over its head: the apex row cannot show the rule");
    }

    // ==================================================================================================================
    // The shipped half: the four races' data arrive with S7b and S7c
    // ==================================================================================================================

    [Fact(Skip = PeopleTestGates.RaceDataSkip)]
    public void TheTwentyFourBaseRecipesResolve()
    {
        var kit = PeopleShipped.Kit.Value;
        var planoman = BodyRules.JointOrder(kit.BaseRecipe("standard", "round"));
        var problems = new List<string>();
        var bases = 0;
        var lattices = 0;
        foreach (var race in kit.Catalog.Races.Keys)
            foreach (var build in kit.BuildsOf(race))
            {
                foreach (var head in kit.HeadsOf(race))
                {
                    CheckBase(kit, race, build, head, planoman, problems);
                    bases++;
                }
                CheckLattice(kit, race, build, problems);
                lattices++;
            }
        foreach (var p in problems) _out.WriteLine("PROBLEM " + p);
        Assert.Empty(problems);
        Assert.Equal(24, bases);
        Assert.Equal(15, lattices);
    }

    [Fact(Skip = PeopleTestGates.RaceDataSkip)]
    public void ArmGapClearsOnEveryRace()
    {
        // T31 on every race and build (D101, RV3R-24): the coded bar, the arm's join k plus one LOD1 cell of the race's
        // own lattice.
        var kit = PeopleShipped.Kit.Value;
        var failures = new List<string>();
        foreach (var race in kit.Catalog.Races.Keys)
            foreach (var build in kit.BuildsOf(race))
            {
                var r = kit.BaseRecipe(race, build, kit.LatticeHeadOf(race));
                var bar = ((LoftDef)r.Parts.First(p => p.Id == "arm.R")).JoinK + kit.Lattice(race, build).Cells[1];
                var (gap, at) = PeopleKitTests.ArmGap(r);
                _out.WriteLine($"{race}/{build}: gap {gap:0.0000} at arm s {at:0.00}, bar {bar:0.0000}");
                if (!(gap > bar)) failures.Add($"{race}/{build}: gap {gap:0.0000} under {bar:0.0000}");
            }
        Assert.Empty(failures);
    }

    [Fact(Skip = PeopleTestGates.RaceDataSkip)]
    public void StatureAndWingApexMatchTheDesign()
    {
        // S7b's rows: every race's drawn crown at the standard build (the base's highest vertex not weighted to a wing,
        // in tiles) is its stored hit.height within 0.03 tiles (D95, D98); the Solteria's arch stands at least 0.25 tiles
        // over her head apex (D94).
        var kit = PeopleShipped.Kit.Value;
        var failures = new List<string>();
        foreach (var race in kit.Catalog.Races.Keys)
        {
            var r = kit.BaseRecipe(race, "standard", kit.LatticeHeadOf(race));
            var a = BodyMesher.Build(r, kit.Config, 0, Par);
            var order = BodyRules.JointOrder(r);
            float head = float.NegativeInfinity, wing = float.NegativeInfinity;
            for (var v = 0; v < a.Positions.Length; v++)
            {
                var best = 0;
                for (var k = 1; k < 4; k++) if (a.Weights[v * 4 + k] > a.Weights[v * 4 + best]) best = k;
                var winged = order[a.Bones[v * 4 + best]].StartsWith("wing", StringComparison.Ordinal);
                if (winged) wing = Math.Max(wing, a.Positions[v].Y); else head = Math.Max(head, a.Positions[v].Y);
            }
            var hit = RaceTree.HitOf(kit.Catalog, race, "standard");
            _out.WriteLine($"{race}: crown {head:0.000} tiles (hit.height {hit.Height:0.00}); wing apex {(float.IsFinite(wing) ? wing.ToString("0.000") : "none")}");
            if (Math.Abs(head - hit.Height) > 0.03) failures.Add($"{race}: crown {head:0.000} against hit.height {hit.Height:0.00}");
            if (race == "solteria" && !(wing - head >= 0.25f)) failures.Add($"solteria: the arch stands {wing - head:0.000} over the head, under 0.25");
        }
        Assert.Empty(failures);
    }

    [Fact(Skip = PeopleTestGates.RaceDataSkip)]
    public void RolePropsFitEveryRaceOnTheShippedKit()
    {
        // Spec 3.1.12, RV3R-2: every worn prop npc-looks.json ships is replaced or taken as built on every shipped race.
        var props = PeopleShipped.Npc.Value.Presets.Values.SelectMany(p => p.Props).Where(kv => kv.Key is not ("main" or "off"))
                                 .Select(kv => kv.Value).Distinct(StringComparer.Ordinal).ToArray();
        Assert.NotEmpty(props);
        Assert.Empty(KitLints.RolePropsFitEveryRace(PeopleShipped.Catalog.Value, props));
    }
}
