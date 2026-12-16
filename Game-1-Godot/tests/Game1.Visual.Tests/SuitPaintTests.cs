using System.Globalization;
using System.Text.Json.Nodes;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

// ROW W3 (second-pass PLAN review4, "The paint kind and the base suit"; request W3-1, served by the supplement of review2
// note N-S2-7): the done-when as TEXT GATES (PLAN_DELTA section 2). Every threshold was fixed before anything was measured
// (checkpoints/people/S2.W3-fix/PROGRESS.md, "GATES FIXED BEFORE MEASURING"):
//   G0 the loader: a paint row loads; a paint row with a thickness key, a part list, or in a stratum that is its geometry
//      is a load error; layering.gapSurface must be a surfaceRoles word; patternPeriod is a paint row's alone;
//   G1 a suit row adds 0 vertices and 0 to every stack: BuildForms makes no piece and no form, and TOut and TClear at every
//      station of every other asset are equal bit for bit with and without it (a control, the same row read as a patch,
//      moves them);
//   G2 the suit shows in every gap of the toy chest: every base vertex that survives the masks and that the suit holds is
//      the suit's colour, at LOD0, LOD1 and LOD-H (a control, the same assembly without the paint, shows none);
//   G3 a cut under two cells shows the suit, not magenta (request AR2a-1): on the toy heavy figure every shell with gap
//      paint draws no miss vertex and some suit vertices at LOD1 and LOD2, and no notice names the request;
//   G4 the suit paints none of each people's keep-out cells (on the rules that apply to its stratum), on all five peoples
//      (a control, the fits off, paints some on the Versyn); that the cell set is non-empty on every people that has a
//      feature is D0's (review2 N-S2-7: Planoman's empty set is correct; the other three fits are D0's rows);
//   G5 a brocade reads at eye8: the heavy suit's pattern is a full-chart field record of the brocade motif whose period at
//      eye8 is at least depthsByPx.inkFullPeriodPx at every tier, and the lighter suits carry none.
// The toy outfits wear no suit (AR1a's file predates the paint kind), so each case adds ONE wear row, { "asset":
// "under.suit" }, to the toy chest's heavy and robes outfits: the suit is the shipped gear-layers.json archetype, never a
// fixture copy.
public class SuitPaintTests
{
    private readonly ITestOutputHelper _out;
    public SuitPaintTests(ITestOutputHelper o) => _out = o;

    // ---- the thresholds (fixed before measuring) ----------------------------------------------------------------------
    /// <summary>G2: a painted vertex's colour within this of the paint's (float sRGB; the assembly copies it exactly).</summary>
    private const float ColourEps = 1e-6f;
    /// <summary>G5: eye8 as PeopleLab draws it: a 1080 px square viewport, vertical FOV 58.72 degrees, 8 tiles away.</summary>
    private const double EyePx = 1080, EyeVfovDeg = 58.72, EyeTiles = 8;

    private static readonly string[] AllRaces = ["planoman", "arval", "nerrus", "solteria", "versyn"];
    private const string SuitId = "under.suit";
    private static readonly (string Slot, string Weight)[] Chest = [("chestplate", "heavy")];

    private static string F(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);

    /// <summary>The toy outfits with the suit worn by the chest's heavy and robes outfits (one wear row each).</summary>
    internal static string ToyWithSuit()
    {
        var toy = JsonNode.Parse(File.ReadAllText(LayeredBench.ToyOutfits))!.AsObject();
        foreach (var weight in new[] { "heavy", "robes" })
            ((JsonArray)toy["outfits"]!["chestplate"]![weight]!["wear"]!).Insert(0, new JsonObject { ["asset"] = SuitId });
        return toy.ToJsonString();
    }

    /// <summary>The bench catalog over the shipped gear-layers.json, every shipped fit, and the toy outfits with or without
    /// the suit.</summary>
    private static GearLayersCatalog Catalog(bool suit)
    {
        var fits = AllRaces.Where(r => r != KitCatalog.Planoman)
                           .ToDictionary(r => r, r => File.ReadAllText(Path.Combine(Env.Root, "Definitions.JSON", $"{GearLayersConfig.FitPrefix}{r}.json")));
        return LayeredBench.Catalog(new Dictionary<string, string> { ["toy"] = suit ? ToyWithSuit() : File.ReadAllText(LayeredBench.ToyOutfits) }, fits);
    }

    private sealed class Scene
    {
        public required GearLayersCatalog Layers { get; init; }
        public required LookAssembler Asm { get; init; }
        public required LookContext Ctx { get; init; }

        public static Scene Of(GearLayersCatalog layers)
        {
            var details = LayeredBench.Details.Value;
            var ctx = PeopleShipped.Context.Value.WithPaths(GearPathMode.Layered, HeldPathMode.Legacy, details, layers);
            var asm = new LookAssembler(PeopleShipped.Catalog.Value, PeopleShipped.Config.Value, PeopleShipped.Palette.Value,
                                        PeopleShipped.Npc.Value.Muted, ctx.Gear.SlotCodes, new ParallelOptions { MaxDegreeOfParallelism = 4 })
            { Details = details, Layers = layers.Config };
            return new Scene { Layers = layers, Asm = asm, Ctx = ctx };
        }

        /// <summary>A player look in the given slots' outfits at a tier (ConformalLayerTests.Setup.Look's preview items).</summary>
        public LookRecipe Look(string race, (string Slot, string Weight)[] slots, int tier = 1)
        {
            var eq = new EquipmentManager();
            foreach (var (slot, outfit) in slots)
                eq.Slots[slot] = new EquipmentItem
                {
                    ItemId = $"preview:{slot}:{outfit}:{tier}:steel", Name = "Preview", Tier = tier, Rarity = "common", Slot = slot, Defense = 0,
                    ItemType = "armor", Subtype = outfit, Tags = new List<string>(),
                };
            return PlayerLook.For(eq, new PlayerLookState(null, race), Ctx);
        }
    }

    // =================================================================================================================
    // G0: the loader
    // =================================================================================================================

    /// <summary>The shipped gear-layers.json with <paramref name="edit"/> applied, loaded on its own: the warning (a load
    /// error's message) or null.</summary>
    private static string? LoadWarning(Action<JsonObject> edit)
    {
        var layers = JsonNode.Parse(File.ReadAllText(Path.Combine(Env.Root, "Definitions.JSON", GearLayersConfig.LayersFile)))!.AsObject();
        edit(layers);
        var root = Path.Combine(Path.GetTempPath(), "w3-paint-" + Guid.NewGuid().ToString("N"));
        var defs = Path.Combine(root, "Definitions.JSON");
        Directory.CreateDirectory(defs);
        try
        {
            File.WriteAllText(Path.Combine(defs, GearLayersConfig.LayersFile), layers.ToJsonString());
            var (config, warning, notices) = GearLayersConfig.Load(root);
            return config is null ? warning ?? "(no config)" : warning ?? (notices.Count > 0 ? string.Join("; ", notices) : null);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void G0_APaintRowLoadsAndAThicknessOnItIsALoadError()
    {
        Assert.Null(LoadWarning(_ => { }));
        var cases = new (string What, Action<JsonObject> Edit)[]
        {
            ("delta on the paint row", l => l["assets"]!["under.suit"]!["delta"] = 0.004),
            ("crown in a weight row", l => l["assets"]!["under.suit"]!["byWeight"]!["heavy"]!["crown"] = 0.01),
            ("deltaKeys on the paint row", l => l["assets"]!["under.suit"]!["deltaKeys"] = new JsonObject { ["torso"] = new JsonArray(new JsonArray(0, 0.01)) }),
            ("children on the paint row", l => l["assets"]!["under.suit"]!["children"] = new JsonArray()),
            ("a paint in rigid", l => l["assets"]!["under.suit"]!["stratum"] = "rigid"),
            ("rigid admitting paint", l => ((JsonArray)l["strata"]!["rigid"]!["kinds"]!).Add("paint")),
            ("a gap surface no palette row names", l => l["layering"]!["gapSurface"] = "nosuchsurface"),
            ("a pattern period on a shell", l => l["assets"]!["soft.arming"]!["patternPeriod"] = 0.1),
            ("a motif pattern on a shell", l => l["assets"]!["soft.arming"]!["pattern"] = "brocade"),
        };
        foreach (var (what, edit) in cases)
        {
            var w = LoadWarning(edit);
            _out.WriteLine($"[G0] {what}: {w ?? "(loaded)"}");
            Assert.True(w is not null, $"{what} loaded without a word");
        }
    }

    // =================================================================================================================
    // G1: zero vertices, zero to every stack
    // =================================================================================================================

    [Fact]
    public void G1_ASuitRowAddsNoVertexAndNothingToAnyStack()
    {
        var withSuit = Scene.Of(Catalog(suit: true));
        var without = Scene.Of(Catalog(suit: false));
        var look = withSuit.Look(KitCatalog.Planoman, Chest).Layered!;
        var bare = without.Look(KitCatalog.Planoman, Chest).Layered!;
        var suit = look.Layers.Single(l => l.AssetId == SuitId);
        Assert.Equal(GearGrammar.PaintKind, suit.Kind);
        Assert.Equal("suit", suit.Surface);
        // Through the one layered meshing chain (LayeredMeshing, row W0), as every drawing path builds an asset.
        var built = LayeredBench.Build(look, suit, withSuit.Layers);
        _out.WriteLine($"[G1] {suit.PieceId}: {built.Forms.Pieces.Count} pieces, {built.Forms.Pieces.Sum(p => p.Forms.Count)} forms, {built.Pieces.Sum(p => p.Recipe.Parts.Length)} parts built");
        Assert.Empty(built.Forms.Pieces);
        Assert.Empty(built.Pieces);
        Assert.Equal(bare.Layers.Select(l => l.PieceId), look.Layers.Where(l => !StrataPlacer.IsPaint(l)).Select(l => l.PieceId));
        var cfg = withSuit.Layers.Config;
        int Differ(LayeredLook a, LayeredLook b, out int samples)
        {
            var n = 0;
            var count = 0;
            foreach (var inst in b.Layers)
                foreach (var (part, s) in StrataPlacer.Stations(inst, cfg))
                    for (var th = 0; th < 360; th += 10)
                    {
                        count++;
                        if (StrataPlacer.TOut(a, part, s, th, inst.Ord, inst.Ply) != StrataPlacer.TOut(b, part, s, th, inst.Ord, inst.Ply)
                            || StrataPlacer.TClear(a, part, s, th, inst.Ord, inst.Ply) != StrataPlacer.TClear(b, part, s, th, inst.Ord, inst.Ply)
                            || StrataPlacer.TOut(a, part, s, th, StrataPlacer.AllStrata, 0) != StrataPlacer.TOut(b, part, s, th, StrataPlacer.AllStrata, 0))
                            n++;
                    }
            samples = count;
            return n;
        }
        var differ = Differ(look, bare, out var samples);
        // The control: the same coverage read as a 0.006 patch in the worn stratum (a layer WITH thickness) must move them.
        var patch = suit with { Kind = "patch", Stratum = "worn", Ord = GearGrammar.StratumOrd("worn"), Profile = suit.Profile with { Delta = 0.006 } };
        var asPatch = new LayeredLook(look.Outfits, look.Layers.Select(l => ReferenceEquals(l, suit) ? patch : l).ToList(), look.Hidden);
        var control = Differ(asPatch, bare, out _);
        _out.WriteLine($"[G1] stack samples over {bare.Layers.Count} assets: {samples}; differing with the suit: {differ} (gate 0); control (the suit read as a 0.006 patch): {control} (must be > 0)");
        Assert.Equal(0, differ);
        Assert.True(control > 0, "the control did not move the stack: the gate cannot fail");
    }

    // =================================================================================================================
    // G2: the suit shows in every gap of the toy chest
    // =================================================================================================================

    [Fact]
    public void G2_TheSuitShowsInEveryGapOfTheToyChest()
    {
        var s = Scene.Of(Catalog(suit: true));
        var kit = PeopleShipped.Kit.Value;
        var look = s.Look(KitCatalog.Planoman, Chest);
        var bm = s.Asm.MeshBase(kit, look.Race, look.Build, look.Head, [0, 1]);
        var details = LayeredBench.Details.Value;
        var h = LevelVariant.For(GearGrammar.DetailLevel.LodH, details.Levels);
        s.Asm.MeshLevel(bm, "h", kit.BaseRecipe(look.Race, look.Build, look.Head, h));
        var notices = new List<string>();
        var meshes = LayeredMeshing.MeshesOf(look, s.Asm, PeopleShipped.Builder.Value, kit, s.Layers, details, h, notices, out _);
        var conformal = s.Asm.Conformal(look, bm, meshes, kit, s.Layers, notices);
        var paint = s.Asm.SuitPaintOf(look, bm, kit, s.Layers, notices);
        Assert.NotNull(paint);
        foreach (var n in paint!.Notices) _out.WriteLine("[G2] notice: " + n);
        Assert.Single(paint.Paints);
        foreach (var li in new[] { 0, 1, 3 })
        {
            var (shown, wrong, byRegion) = Shown(s.Asm, look, bm, conformal, li, paint, paint);
            var (ctlShown, _, _) = Shown(s.Asm, look, bm, conformal, li, null, paint);
            _out.WriteLine($"[G2] L{PeopleMesh.LevelLetters[li]}: base vertices the suit holds {paint.Painted(li)}; surviving the masks {shown}, not the suit's colour {wrong} (gate 0); control without the paint: {ctlShown} suit-coloured (must be 0)");
            foreach (var (region, (n, bad)) in byRegion.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                _out.WriteLine($"[G2]   {region}: {n} shown, {bad} not the suit");
            Assert.True(shown > 0, $"no surviving base vertex is painted at level {PeopleMesh.LevelLetters[li]}");
            Assert.Equal(0, wrong);
            Assert.Equal(0, ctlShown);
        }
    }

    /// <summary>
    /// G2b (the finding of 2026-11-27: the conformal surface took its colour from the formed piece's nearest vertex that was
    /// not the MISS paint, and the gap paint is the suit now): no conformal piece mesh of the toy heavy chest, gauntlets and
    /// leggings (the cuisses and rerebraces are routed patches with narrow cuts) carries its formed piece's gap-swatch colour
    /// at LOD1 or LOD2. A conformal surface is cut exactly, so a near-black rim beside the painted opening would be paint
    /// leaking onto plate.
    /// </summary>
    [Fact]
    public void G2b_NoConformalSurfaceInheritsTheGapPaint()
    {
        var s = Scene.Of(Catalog(suit: true));
        var kit = PeopleShipped.Kit.Value;
        var look = s.Look(KitCatalog.Planoman, [("chestplate", "heavy"), ("gauntlets", "heavy"), ("leggings", "heavy")]);
        var bm = s.Asm.MeshBase(kit, look.Race, look.Build, look.Head, [0, 1, 2]);
        var notices = new List<string>();
        var meshes = LayeredMeshing.MeshesOf(look, s.Asm, PeopleShipped.Builder.Value, kit, s.Layers, LayeredBench.Details.Value, null, notices, out _);
        var conformal = s.Asm.Conformal(look, bm, meshes, kit, s.Layers, notices).Where(m => m.Layered?.Conformal is not null).ToList();
        var gapWord = s.Layers.Config.Layering.GapSurface;
        static int B8(double x) => Math.Clamp((int)Math.Round(x * 255), 0, 255);
        var withGap = 0;
        var leaked = 0;
        foreach (var m in conformal)
            foreach (var li in new[] { 1, 2 })
            {
                if (!m.LevelRecipe(li).Palette.TryGetValue(gapWord, out var sw)) continue;
                withGap++;
                var g = sw.Srgb;
                var n = m.LevelArrays(li).Colors.Count(c => B8(c.R) == B8(g.R) && B8(c.G) == B8(g.G) && B8(c.B) == B8(g.B));
                if (n > 0) _out.WriteLine($"[G2b] {m.Piece.PieceId} LOD{li}: {n} conformal vertices in the gap swatch's colour");
                leaked += n;
            }
        _out.WriteLine($"[G2b] conformal piece levels whose formed recipe carries gap paint: {withGap}; their vertices in the gap colour: {leaked} (gate 0)");
        Assert.True(withGap > 0, "no routed piece carries gap paint: the case reads nothing");
        Assert.Equal(0, leaked);
    }

    /// <summary>The surviving base vertices the paint holds at level <paramref name="li"/> in an assembly with
    /// <paramref name="drawWith"/> (null: none): how many are the suit's colour (with no paint drawn) or are shown at all
    /// (with it), how many are not the suit's colour, and both per base region.</summary>
    private static (int Shown, int Wrong, Dictionary<string, (int N, int Bad)> ByRegion) Shown(LookAssembler asm, LookRecipe look, BaseMesh bm,
        IReadOnlyList<PieceMesh> pieces, int li, SuitPaint? drawWith, SuitPaint paint)
    {
        var a = asm.Assemble(look, bm, pieces, li, drawWith, out _, out var src);
        var kinds = bm.LevelKinds(li);
        var bands = bm.LevelBands(li);
        int shown = 0, wrong = 0;
        var by = new Dictionary<string, (int N, int Bad)>(StringComparer.Ordinal);
        for (var o = 0; o < a.Positions.Length; o++)
        {
            if (src.Mesh[o] != -1) continue;
            var v = src.Vertex[o];
            var p = paint.PaintAt(li, v);
            if (p < 0) continue;
            var want = paint.ColourOf(p, bands[v]);
            var c = a.Colors[o];
            var same = Math.Abs(c.R - want.R) <= ColourEps && Math.Abs(c.G - want.G) <= ColourEps && Math.Abs(c.B - want.B) <= ColourEps;
            var region = ((PeopleVertexKind)kinds[v]).ToString();
            if (drawWith is null)
            {
                if (same) shown++;
                continue;
            }
            shown++;
            if (!same) wrong++;
            var (n, bad) = by.GetValueOrDefault(region);
            by[region] = (n + 1, bad + (same ? 0 : 1));
        }
        return (shown, wrong, by);
    }

    // =================================================================================================================
    // G3: a cut under two cells shows the suit, not magenta (request AR2a-1)
    // =================================================================================================================

    [Fact]
    public void G3_ANarrowCutShowsTheSuitNotTheMissOnTheToyHeavyFigure()
    {
        var look = LayeredBench.HeavyLook(2);
        var gap = LayeredBench.Toy.Config.Layering.GapSurface;
        var miss = LookColor.FromHex(PeopleShipped.Palette.Value.Flair.Miss);
        bool Near(Color c, double r, double g, double b) => Math.Abs(c.R - r) < 0.02 && Math.Abs(c.G - g) < 0.02 && Math.Abs(c.B - b) < 0.02;
        var painted = 0;
        var missAtGaps = 0;
        var missElsewhere = 0;
        var ar2a1 = 0;
        foreach (var inst in look.Layers.Where(l => !StrataPlacer.IsPaint(l) && l.Kind != GearLayers.PlaceholderKind))
        {
            var b = LayeredBench.Build(look, inst, LayeredBench.Toy);
            ar2a1 += b.Notices.Count(n => n.Contains("request AR2a-1", StringComparison.Ordinal));
            foreach (var pr in b.Pieces)
            {
                var recipe = pr.Recipe;
                var hasGap = recipe.Palette.TryGetValue(gap, out var gs);
                foreach (var lod in new[] { 1, 2 })
                {
                    var a = BodyMesher.Build(recipe, PeopleShipped.Config.Value, lod, new ParallelOptions { MaxDegreeOfParallelism = 4 }, out _);
                    var m = a.Colors.Count(c => Near(c, miss.R, miss.G, miss.B));
                    if (!hasGap)
                    {
                        missElsewhere += m;
                        continue;
                    }
                    var k = gs!.Srgb;
                    var suitN = a.Colors.Count(c => Near(c, k.R, k.G, k.B));
                    var id = recipe.EnemyId.Split(';')[0];
                    _out.WriteLine($"[G3] {id} LOD{lod}: suit {suitN}, miss {m}");
                    missAtGaps += m;
                    if (suitN > 0) painted++;
                    else _out.WriteLine($"[G3]   {id} LOD{lod} carries gap paint whose region no vertex of this level lands in (a region narrower than the level's cell: the cut is painted, and nothing is the miss)");
                }
            }
        }
        _out.WriteLine($"[G3] gap-painted piece levels drawing the suit: {painted} (must be > 0); miss vertices on them: {missAtGaps} (gate 0); 'request AR2a-1' notices: {ar2a1} (gate 0); miss vertices on pieces with no gap paint (not gated, other rows' classes): {missElsewhere}");
        Assert.True(painted > 0, "no narrow cut is painted in the suit");
        Assert.Equal(0, missAtGaps);
        Assert.Equal(0, ar2a1);
    }

    // =================================================================================================================
    // G4: the suit keeps off each people's keep-outs
    // =================================================================================================================

    [Fact]
    public void G4_TheSuitPaintsNoneOfAPeoplesKeepOutCells()
    {
        var withFits = Scene.Of(Catalog(suit: true));
        var kit = PeopleShipped.Kit.Value;
        var failures = new List<string>();
        var controlOnVersyn = -1;
        foreach (var race in AllRaces)
        {
            var look = withFits.Look(race, Chest);
            var bm = withFits.Asm.MeshBase(kit, look.Race, look.Build, look.Head, [0]);
            var notices = new List<string>();
            var paint = withFits.Asm.SuitPaintOf(look, bm, kit, withFits.Layers, notices)!;
            var suit = paint.Paints[0];
            var geo = LayerGeometry.Base(kit, look.Race, look.Build, look.Head);
            var canon = LayerGeometry.Canon(kit, look.Race, look.Build, look.Head);
            var fit = withFits.Layers.Config.Fit.GetValueOrDefault(race);
            var applying = new List<CoverCell>();
            var all = new List<CoverCell>();
            foreach (var k in fit?.KeepOuts ?? [])
            {
                var cells = AssetField.KeepOutCells(k.Of, withFits.Layers.Config, kit, race, geo, canon, out _);
                all.AddRange(cells);
                if (k.Strata is not { Count: > 0 } strata || strata.Contains(suit.Stratum, StringComparer.Ordinal)) applying.AddRange(cells);
            }
            var topo = bm.TopologyOf("0")!;
            var recipe = bm.LevelRecipe(0);
            var arrays = bm.LevelArrays(0);
            int InCells(SuitPaint p, List<CoverCell> cells)
            {
                var n = 0;
                for (var v = 0; v < arrays.Positions.Length; v++)
                {
                    if (p.PaintAt(0, v) < 0) continue;
                    var rs = ConformalBase.ReadingsOf(kit, race, geo, canon, recipe, topo.VertexPart[v], topo.VertexSecond[v], arrays.Positions[v] / recipe.Unit);
                    if (rs.Any(r => LayerCoverage.Contains(cells, r.Part, r.S, r.Theta))) n++;
                }
                return n;
            }
            var bad = InCells(paint, applying);
            var anyRule = InCells(paint, all);
            _out.WriteLine($"[G4] {race}: keep-out cells {all.Count} ({applying.Count} on rules for stratum {suit.Stratum}); painted base vertices {paint.Painted(0)}; in an applying keep-out cell {bad} (gate 0); in any keep-out cell {anyRule} (reported: a rule whose strata leave out 'under' lets the suit pass)");
            if (bad != 0)
            {
                failures.Add($"{race}: {bad}");
                // The diagnostic of a red reading: each offending vertex's readings, so the part a keep-out missed is named
                // (S2.W3-fix after merge 074: a companion's own reading, request W2-1 item 3, carried the paint past a cut).
                var shown = 0;
                for (var v = 0; v < arrays.Positions.Length && shown < 8; v++)
                {
                    if (paint.PaintAt(0, v) < 0) continue;
                    var rs = ConformalBase.ReadingsOf(kit, race, geo, canon, recipe, topo.VertexPart[v], topo.VertexSecond[v], arrays.Positions[v] / recipe.Unit);
                    if (!rs.Any(r => LayerCoverage.Contains(applying, r.Part, r.S, r.Theta))) continue;
                    shown++;
                    _out.WriteLine($"[G4]   {race} v{v}: " + string.Join("; ", rs.Select(r =>
                        $"{r.Part} s {r.S:0.###} theta {r.Theta:0.#}{(LayerCoverage.Contains(applying, r.Part, r.S, r.Theta) ? " IN A KEEP-OUT" : "")}{(LayerCoverage.Contains(paint.Covers[0], r.Part, r.S, r.Theta) ? " in the trimmed cover" : "")}")));
                }
            }
            if (race == "versyn")
            {
                var off = Scene.Of(withFits.Layers.WithoutFits());
                var offPaint = off.Asm.SuitPaintOf(off.Look(race, Chest), bm, kit, off.Layers, notices)!;
                controlOnVersyn = InCells(offPaint, applying);
                _out.WriteLine($"[G4] control, the Versyn with the fits off: {controlOnVersyn} painted base vertices in its keep-out cells (must be > 0)");
            }
        }
        _out.WriteLine("[G4] a non-empty keep-out set on every people that has a feature: routed to D0 (N-S2-7); Planoman's empty set is correct");
        Assert.True(failures.Count == 0, "the suit paints keep-out cells: " + string.Join(", ", failures));
        Assert.True(controlOnVersyn > 0, "the control did not paint a keep-out cell: the gate cannot fail");
    }

    // =================================================================================================================
    // G5: the brocade reads at eye8
    // =================================================================================================================

    [Fact]
    public void G5_TheHeavySuitsBrocadeDrawsInFullAtEyeEight()
    {
        var s = Scene.Of(Catalog(suit: true));
        var details = LayeredBench.Details.Value;
        var full = details.Depths.InkFullPeriodPx;
        var pxPerTile = EyePx / (2 * EyeTiles * Math.Tan(EyeVfovDeg / 2 * Math.PI / 180));
        var unit = LayeredBench.BaseBody.Unit;
        var bad = new List<string>();
        for (var tier = 1; tier <= 4; tier++)
        {
            var suit = s.Look(KitCatalog.Planoman, Chest, tier).Layered!.Layers.Single(l => l.AssetId == SuitId);
            var notices = new List<string>();
            var r = AssetField.PaintRecord(suit, details, notices);
            Assert.Empty(notices);
            Assert.NotNull(r);
            Assert.Equal("field", r!.Kind);
            Assert.Equal("brocade", r.PatternOrMotif);
            Assert.True(InkRegions.IsEverywhere(r));
            var px = r.Period * unit * pxPerTile;
            _out.WriteLine($"[G5] T{tier}: brocade period {F(r.Period)} plan = {F(r.Period * unit)} tiles = {px:0.00} px at eye8 ({pxPerTile:0.0} px/tile); inkFullPeriodPx {F(full)}; role {r.Role}, contrast {F(r.Contrast)}");
            if (px < full) bad.Add($"T{tier} {px:0.00} px");
        }
        var robes = s.Look(KitCatalog.Planoman, [("chestplate", "robes")]).Layered!.Layers.Single(l => l.AssetId == SuitId);
        Assert.Null(AssetField.PaintRecord(robes, details, new List<string>()));
        _out.WriteLine("[G5] the robes suit: no pattern, no record. Drawing the record on the body's chart with brocade.ground and brocade.figure bound: routed (request W3-3, W11)");
        Assert.True(bad.Count == 0, "the brocade does not draw in full at eye8: " + string.Join(", ", bad));
    }
}
