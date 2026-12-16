using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// D0, EACH PEOPLE'S KEEP-OUT RULES, FINAL (PLAN review4 row D0; requests W1-2 and W3-2 item 2, routed by review2 N-S2-7 and
/// N-S2-8; checkpoint A's "the crest stop rule for every layer"). The four shipped fits (<c>gear-fit-*.json</c>) say what
/// each people's anatomy keeps armour off, once, as rules over the race's own features (spec 3.8.16, K2), never as a
/// piece map or a per-outfit row; Planoman has no feature and no file, so its empty set is the correct answer.
/// <para>The gates, fixed before anything was measured (checkpoints/people/S2.D0/PROGRESS.md):
/// (G1) every people whose kit names a name feature ships a fit with at least one keep-out, and EVERY keep-out resolves
/// (AssetField.KeepOutCells, K1's one resolver, the call the detail builder and the coverage cut both read) to more than 0
/// cells with no reason, counts printed per host; Planoman has no fit and an empty set; (G1m) the same predicate over each
/// fit with its keep-outs emptied is red, so the gate can fail;
/// (G2) the shipped gear files load with 0 warnings and 0 notices naming a fit file or a keep-out;
/// (G3) zero per-outfit race rows: every fit's outfits, family and details maps are empty, and no keep-out names a
/// <c>piece:</c> target (a piece's volume is not coverage, so it resolves to no cell and the cut says so per asset);
/// (G4, only with D0_GATES set, because it meshes the toy figure on five peoples three times) the toy figure, heavy in all five
/// slots at T3 and the robes chest and helmet at T1, builds on every people with 0 notices naming a keep-out, a fit or a
/// miss and with no more notices than the same build with every fit emptied (the rules add no notice), and on every
/// feature people its assets carry more than 0 feature keep-outs.</para>
/// <para>WHY THE TOY FIGURE STANDS FOR DRILL 1: the plan's D0 names "Drill 1 builds on all five peoples", and the delta
/// (review5 PLAN_DELTA section 5) removed Drill 1 (the samurai chest was the owner's worked example, not content). The
/// shipped outfit files are scaffolds until the worn archetype rows (AW-*), so AR1a's toy figure is the one layered
/// figure there is (ConformalLayerTests.Setup builds the same one), and the archetype rows re-run these gates on their own
/// outfits (G5).</para>
/// <para>D0c (review5 row D0c: D0's keep-out CODE, reviewed as a system row; D0 keeps the data). The code's gates read
/// FIXTURE rules (<see cref="FixtureRules"/>, D0's rows laid over the shipped fit files), so they hold before and after
/// D0's data lands and never move when the data does; G2 and G3, and G1's shipped half, read the shipped files. Added:
/// the load lint follows a wing part up its parent chain (request D0-4); every heavy piece fits the INK table under A1's
/// one-pad snap, with the snap's added area printed per rule (request D0-5); the merge hands the builder only whole
/// cells, never a hair-thin band (D0c's profile of the slow Solteria and Versyn builds); G4 times the heavy build against
/// its base log and builds each figure on one thread as well as eight.</para>
/// </summary>
public class RaceKeepOutsTests
{
    private readonly ITestOutputHelper _out;

    public RaceKeepOutsTests(ITestOutputHelper output) => _out = output;

    private static readonly string[] AllRaces = ["planoman", "arval", "nerrus", "solteria", "versyn"];

    private static string FitPath(string race) => Path.Combine(Env.Root, "Definitions.JSON", $"{GearLayersConfig.FitPrefix}{race}.json");

    /// <summary>Every shipped fit file's text, by race (Planoman has none).</summary>
    private static Dictionary<string, string> ShippedFits()
        => AllRaces.Where(r => File.Exists(FitPath(r))).ToDictionary(r => r, r => File.ReadAllText(FitPath(r)), StringComparer.Ordinal);

    /// <summary>A fit's text with its keep-outs emptied (G1m's and G4's mutation: everything else in the file kept).</summary>
    private static string WithoutKeepOuts(string fit)
    {
        var o = JsonNode.Parse(fit)!.AsObject();
        o["fit"]!.AsObject().Remove("keepOuts");
        return o.ToJsonString();
    }

    /// <summary>The races whose kit row names a name feature (D99): the peoples a keep-out set must protect.</summary>
    private static List<string> FeatureRaces()
    {
        var kit = JsonNode.Parse(File.ReadAllText(Path.Combine(Env.Root, "Definitions.JSON", "humanoid-kit.json")))!["races"]!.AsObject();
        return AllRaces.Where(r => kit[r]?["nameFeature"] is JsonArray a && a.Count > 0).ToList();
    }

    private static (PieceBuilder.BaseGeometry Geo, CanonMap Canon) Body(PeopleKit kit, string race)
    {
        var cat = PeopleShipped.Catalog.Value;
        var build = RaceTree.BuildsOf(cat, race).Keys.First();
        var head = RaceTree.HeadsOf(cat, race)[0];
        return (LayerGeometry.Base(kit, race, build, head), LayerGeometry.Canon(kit, race, build, head));
    }

    /// <summary>
    /// G1's predicate over one catalog: per people, the rules, the cells of each (per host) and the reason any is empty.
    /// Returns the breaches (empty when green). <paramref name="everyFeature"/> also asks that every people with a name
    /// feature carries at least one rule (the fixture's promise; the shipped files reach it when D0's data lands, and
    /// until then a feature people with no shipped rule is printed, not failed).
    /// </summary>
    private List<string> CellGate(GearLayersCatalog c, StringBuilder log, string label, bool everyFeature)
    {
        var red = new List<string>();
        var kit = PeopleShipped.Kit.Value;
        var features = FeatureRaces();
        foreach (var race in AllRaces)
        {
            var fit = c.Config.Fit.GetValueOrDefault(race);
            if (!features.Contains(race))
            {
                log.Append($"[d0cells] {label} {race}: no name feature; {(fit is null ? "no fit" : $"a fit with {fit.KeepOuts.Count} rules")}; an empty set is correct\n");
                if (fit is { KeepOuts.Count: > 0 }) red.Add($"{race}: a people with no feature carries keep-outs");
                continue;
            }
            if (fit is null || fit.KeepOuts.Count == 0)
            {
                log.Append($"[d0cells] {label} {race}: {(fit is null ? "NO FIT" : "0 rules")} => {(everyFeature ? "FAIL" : "printed (no rule shipped yet: D0's data)")}\n");
                if (everyFeature) red.Add($"{race}: no keep-out rule");
                continue;
            }
            var (geo, canon) = Body(kit, race);
            var total = 0;
            foreach (var k in fit.KeepOuts)
            {
                var cells = AssetField.KeepOutCells(k.Of, c.Config, kit, race, geo, canon, out var why);
                total += cells.Count;
                var hosts = string.Join(", ", cells.GroupBy(x => x.Part, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key} {g.Count()}"));
                var strata = k.Strata is { Count: > 0 } s ? string.Join("/", s) : "all";
                log.Append($"[d0cells] {label} {race}: '{k.Of}' ({k.Mode}, pad {k.Pad.ToString("0.000", CultureInfo.InvariantCulture)}, strata {strata}) -> {cells.Count} cells [{hosts}]{(why is null ? "" : " why: " + why)}\n");
                if (cells.Count == 0 || why is not null) red.Add($"{race}: '{k.Of}' holds {cells.Count} cells ({why})");
            }
            log.Append($"[d0cells] {label} {race}: {fit.KeepOuts.Count} rules, {total} cells => {(total > 0 ? "PASS" : "FAIL")}\n");
            if (total == 0) red.Add($"{race}: the keep-out set is empty");
        }
        return red;
    }

    // ---- (G1) every people's keep-outs hold cells, and the gate can fail -------------------------------------------------

    [Fact]
    public void EveryPeoplesKeepOutsHoldCells()
    {
        var log = new StringBuilder();
        var toy = new Dictionary<string, string> { ["toy"] = File.ReadAllText(LayeredBench.ToyOutfits) };
        // The fixture rules: every feature people carries rules and every rule resolves (the code's half).
        var fixture = FixtureFits();
        var red = CellGate(LayeredBench.Catalog(toy, fixture), log, "fixture", everyFeature: true);
        // The shipped files: every rule they carry resolves (a feature people with none is printed until D0's data lands).
        var shipped = CellGate(LayeredBench.Catalog(toy, ShippedFits()), log, "shipped", everyFeature: false);
        // G1m: every fixture fit with its keep-outs emptied must be red on EVERY feature people, or the gate reads nothing.
        var emptied = fixture.ToDictionary(kv => kv.Key, kv => WithoutKeepOuts(kv.Value), StringComparer.Ordinal);
        var mutRed = CellGate(LayeredBench.Catalog(toy, emptied), log, "emptied", everyFeature: true);
        var features = FeatureRaces();
        log.Append($"[d0cells] mutation (keep-outs emptied): {mutRed.Count} breaches over {features.Count} feature peoples => {(mutRed.Count >= features.Count ? "RED (as it must be)" : "NOT caught")}\n");
        _out.WriteLine(log.ToString());
        Assert.True(red.Count == 0, string.Join("\n", red));
        Assert.True(shipped.Count == 0, string.Join("\n", shipped));
        Assert.True(mutRed.Count >= features.Count, "the emptied-fits mutation was not caught on every feature people");
        Assert.Equal(["arval", "nerrus", "solteria", "versyn"], features);
        Assert.False(File.Exists(FitPath("planoman")));
    }

    // ---- (G1w) D0-2: a wing part resolves through its joint's parent chain ------------------------------------------

    /// <summary>
    /// D0-2 (review2 N-S2-17 (3); gates fixed before measuring): the two wing targets spec 3.8.16 names,
    /// <c>part:wing.blade.*</c> and <c>part:wingroot.membrane.*</c>, resolve on the Solteria to more than 0 cells with no
    /// reason, although no region rides a wing joint (the resolver walks wing.R.1 -> wing.R.0 -> spine.2, and a membrane's
    /// spars are its stations); the skeleton walk itself reads the kit's bone rows on both sides. Where the cells lie is
    /// printed per host with the torso's share. ERRATUM (S2.D0 t5, measured): the first form of this gate also asked that
    /// every cell lie on the torso, and the blade's one root station reads on the trapezius (traps.L/R, the torso's
    /// shellWith companions: 2 cells) while the root vane's lie on the torso (68 of 70); that clause belongs to the rows,
    /// which wait on request D0-4 (the load lint judges a part by its own joint, and a bench refuses its notice), so it is
    /// carried there with its number, never loosened here. The windows, the veil and the tail membranes are printed, never
    /// gated (the spec names no row for them). D0c: the walk is Core's (GearLayersLint.ParentJoint and RiddenJoint, request
    /// D0-4), the one the load lint reads too.
    /// </summary>
    [Fact]
    public void TheWingRootsResolveThroughTheirParentJoint()
    {
        var cat = PeopleShipped.Catalog.Value;
        Assert.Equal("wing.R.0", GearLayersLint.ParentJoint(cat, "solteria", "wing.R.1"));
        Assert.Equal("spine.2", GearLayersLint.ParentJoint(cat, "solteria", "wing.R.0"));
        Assert.Equal("spine.2", GearLayersLint.ParentJoint(cat, "solteria", "wing.L.0"));
        Assert.Equal("wing.L.1", GearLayersLint.ParentJoint(cat, "solteria", "wingtail.L.0"));
        Assert.Equal("spine.2", GearLayersLint.ParentJoint(cat, "planoman", "arm.L.0"));
        Assert.Equal("arm.R.1", GearLayersLint.ParentJoint(cat, "planoman", "arm.R.2"));
        Assert.Null(GearLayersLint.ParentJoint(cat, "planoman", "spine.0"));
        Assert.Null(GearLayersLint.ParentJoint(cat, "planoman", "wing.R.0"));
        var kit = PeopleShipped.Kit.Value;
        var c = LayeredBench.Catalog(new Dictionary<string, string> { ["toy"] = File.ReadAllText(LayeredBench.ToyOutfits) }, FixtureFits());
        var (geo, canon) = Body(kit, "solteria");
        var red = new List<string>();
        foreach (var (of, gated) in new[] { ("part:wing.blade.*", true), ("part:wingroot.membrane.*", true), ("part:wingtail.membrane.*", false),
                                            ("part:wing.tail.*", false), ("part:wing.membrane.*", false), ("group:windows", false), ("group:veil", false) })
        {
            var cells = AssetField.KeepOutCells(of, c.Config, kit, "solteria", geo, canon, out var why);
            var hosts = string.Join(", ", cells.GroupBy(x => x.Part, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal)
                                               .Select(g => $"{g.Key} {g.Count()} s {g.Min(x => x.S0).ToString("0.000", CultureInfo.InvariantCulture)}..{g.Max(x => x.S1).ToString("0.000", CultureInfo.InvariantCulture)}"));
            _out.WriteLine($"[d0wing] solteria '{of}' ({(gated ? "gated" : "printed")}) -> {cells.Count} cells, {cells.Count(x => x.Part == "torso")} on the torso [{hosts}]{(why is null ? "" : " why: " + why)}");
            if (gated && (cells.Count == 0 || why is not null))
                red.Add($"'{of}': {cells.Count} cells, hosts [{hosts}] ({why})");
        }
        Assert.True(red.Count == 0, string.Join("\n", red));
    }

    // ---- (D0-4) the load lint follows a part's joint up its parent chain ----------------------------------------------

    /// <summary>The two Solteria wing targets spec 3.8.16 names (review2 N-S2-17 (3)): this test's fixture rows; shipping
    /// them is D0's data.</summary>
    private static readonly string[] WingRows = ["part:wing.blade.*", "part:wingroot.membrane.*"];

    /// <summary>
    /// Request D0-4 (gates fixed before measuring, checkpoints/people/S2.D0c/PROGRESS.md): the Solteria fit with the two
    /// wing rows (pad 0.010, trim, rigid and over, as N-S2-17 (3) wrote them) loads with no notice naming a fit or a
    /// keep-out, from the loader or from GearLayersCatalog.Create, because the lint reads the resolver's own walk
    /// (GearLayersLint.RiddenJoint: a part whose own joint no region rides is judged by the first ridden joint up its
    /// parent chain, wing.R.1 -> wing.R.0 -> spine.2). Over a kit in which the wing bone hangs from nothing, the whole
    /// chain rides no region and each row is still exactly one notice naming it and its file, so the lint can fail.
    /// </summary>
    [Fact]
    public void TheLintJudgesAWingPartThroughItsParentChain()
    {
        var cat = PeopleShipped.Catalog.Value;
        var fit = JsonNode.Parse(FixtureFits()["solteria"])!.AsObject();
        var keepOuts = fit["fit"]!["keepOuts"]!.AsArray();
        foreach (var of in WingRows)
            keepOuts.Add(JsonNode.Parse($$"""{ "of": "{{of}}", "pad": 0.010, "mode": "trim", "strata": ["rigid", "over"] }"""));
        var root = Path.Combine(Path.GetTempPath(), "d0c-lint-" + Guid.NewGuid().ToString("N"));
        var defs = Path.Combine(root, "Definitions.JSON");
        Directory.CreateDirectory(defs);
        try
        {
            File.Copy(Path.Combine(Env.Root, "Definitions.JSON", GearLayersConfig.LayersFile), Path.Combine(defs, GearLayersConfig.LayersFile));
            File.WriteAllText(Path.Combine(defs, $"{GearLayersConfig.FitPrefix}solteria.json"), fit.ToJsonString());
            var (config, warning, loaded) = GearLayersConfig.Load(root);
            Assert.True(config is not null && warning is null, warning);
            var all = loaded.Concat(GearLayersCatalog.Create(config!, cat, LayeredBench.Details.Value).Notices).ToList();
            var ours = all.Where(n => n.Contains(GearLayersConfig.FitPrefix, StringComparison.Ordinal) || n.Contains("keep-out", StringComparison.OrdinalIgnoreCase)).ToList();
            _out.WriteLine($"[d0clint] solteria fit + {string.Join(", ", WingRows)}: {all.Count} notices in all, {ours.Count} naming a fit or a keep-out");
            foreach (var n in ours) _out.WriteLine("  " + n);
            Assert.Empty(ours);
            foreach (var joint in new[] { "wing.R.1", "wing.L.1", "wing.R.0" })
                Assert.Equal("spine.2", GearLayersLint.RiddenJoint(config!, cat, "solteria", joint));
            Assert.Null(GearLayersLint.RiddenJoint(config!, cat, "solteria", ""));

            // The mutation: the wing bone hangs from nothing, so no joint of the wing's chain rides a region.
            var kit = JsonNode.Parse(File.ReadAllText(Path.Combine(Env.Root, "Definitions.JSON", "humanoid-kit.json")))!.AsObject();
            var wing = kit["races"]!["solteria"]!["addBones"]!.AsArray().OfType<JsonObject>().Single(b => (string?)b["id"] == "wing.R");
            wing.Remove("parent");
            wing.Remove("parentJoint");
            var orphan = KitCatalog.Parse(kit.ToJsonString());
            Assert.Null(GearLayersLint.RiddenJoint(config!, orphan, "solteria", "wing.R.1"));
            var red = GearLayersLint.KeepOutTargets(config!, orphan);
            foreach (var n in red) _out.WriteLine($"[d0clint] orphan wing: {n}");
            foreach (var of in WingRows)
                Assert.Single(red, n => n.Contains($"'{of}'", StringComparison.Ordinal) && n.Contains($"{GearLayersConfig.FitPrefix}solteria.json", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // ---- (G2) the shipped files load clean --------------------------------------------------------------------------

    [Fact]
    public void TheShippedFitsLoadWithNoNotice()
    {
        var (config, warning, notices) = GearLayersConfig.Load(Env.Root);
        Assert.True(config is not null, warning);
        var all = notices.Concat(GearLayersCatalog.Create(config!, PeopleShipped.Catalog.Value, LayeredBench.Details.Value).Notices).ToList();
        var ours = all.Where(n => n.Contains(GearLayersConfig.FitPrefix, StringComparison.Ordinal) || n.Contains("keep-out", StringComparison.OrdinalIgnoreCase)).ToList();
        _out.WriteLine($"[d0load] warning {(warning ?? "none")}; {all.Count} notices in all, {ours.Count} naming a fit or a keep-out");
        foreach (var n in ours) _out.WriteLine("  " + n);
        Assert.Null(warning);
        Assert.Empty(ours);
        foreach (var race in AllRaces.Where(r => File.Exists(FitPath(r))))
            Assert.True(config!.Fit.ContainsKey(race), $"{race}: the shipped fit did not load");
    }

    // ---- (G3) zero per-outfit race rows -----------------------------------------------------------------------------

    [Fact]
    public void NoFitCarriesAPerOutfitRow()
    {
        var (config, warning, _) = GearLayersConfig.Load(Env.Root);
        Assert.True(config is not null, warning);
        var red = new List<string>();
        foreach (var (race, fit) in config!.Fit.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            _out.WriteLine($"[d0rows] {race}: outfits {fit.Outfits.Count}, family {fit.Family.Count}, details {fit.Details.Count}, keep-outs {fit.KeepOuts.Count} ({string.Join(", ", fit.KeepOuts.Select(k => k.Of))})");
            if (fit.Outfits.Count > 0) red.Add($"{race}: {fit.Outfits.Count} race-only outfits");
            if (fit.Family.Count > 0) red.Add($"{race}: {fit.Family.Count} family-map rows");
            if (fit.Details.Count > 0) red.Add($"{race}: {fit.Details.Count} detail swaps");
            foreach (var k in fit.KeepOuts.Where(k => k.Of.StartsWith("piece:", StringComparison.Ordinal))) red.Add($"{race}: '{k.Of}' names a piece");
        }
        Assert.True(red.Count == 0, string.Join("\n", red));
    }

    // ---- CT-7: the keep-out cells on the SHIPPED templates (a report, never a gate) ----------------------------------

    /// <summary>Whether a keep-out cell lies under a coverage: any of its samples (s at a quarter, half and three quarters
    /// of its span, theta every 15 degrees or less across its arc, both ends just inside) is inside the cells. A cell is
    /// a rectangle in (s, theta), so a sparse grid of its own interior is the honest reading; its centre alone would miss a
    /// cut that leaves one corner of a wide cell covered.</summary>
    private static bool Covered(IReadOnlyList<CoverCell> coverage, CoverCell cell)
    {
        var s0 = Math.Max(0, cell.S0);
        var s1 = Math.Min(1, cell.S1);
        var th0 = cell.Th0;
        var th1 = cell.Th1 < cell.Th0 ? cell.Th1 + 360 : cell.Th1;
        var steps = Math.Max(2, (int)Math.Ceiling((th1 - th0) / 15));
        foreach (var f in new[] { 0.25, 0.5, 0.75 })
            for (var k = 0; k <= steps; k++)
            {
                var th = th0 + (th1 - th0) * Math.Clamp(k / (double)steps, 0.02, 0.98);
                if (LayerCoverage.Contains(coverage, cell.Part, s0 + (s1 - s0) * f, LayerBuilder.Wrap(th))) return true;
            }
        return false;
    }

    /// <summary>
    /// One cell's keep-out report: a line per layered piece the look draws. For each of the people's keep-out rules that
    /// applies to the piece (its strata), the rule's own cells (AssetField.KeepOutCells, the resolver G1 counts, the call
    /// the builder's cut and the detail skip both read) on the piece's loft parts, how many of them its composed coverage
    /// lies over, and how many its coverage still lies over AFTER the cut the game makes for it. A <c>yield</c> rule cuts
    /// nothing by design (the shell yields round the feature), so its cells stay covered and are counted apart; a
    /// <c>piece:</c> target is the assembler's keep-out, never a coverage cell.
    /// <para>THE CUT IS READ FROM THE PIECE'S ROUTE, NEVER RECOMPUTED FOR EVERY KIND (review rv-S2.CT-7, its major finding):
    /// <see cref="ShippedArmourBench.CutOf"/> says whether the game cuts this piece (the conformal path's LoftShell, the
    /// paint suit under assembly) by its kinds row. Only then is "after" the trim (LayerKeepOuts.Trim with the kit and the
    /// people, every rule at once, as LayerBuilder cuts); a piece on a route no builder cuts (a lame stack, a hang, a strap)
    /// keeps its composed coverage, so its "after" IS its "before", the line says why, and a non-zero count goes on the
    /// still list like any other. A piece whose coverage lies on no loft part (a head shell on the head blob) is NOT READ
    /// here (LayerKeepOuts.Trim and this count read loft cells only) and says so, never a "0 covered" it did not measure.</para>
    /// <para><paramref name="trimFitOff"/> is the negative control's switch only: the rules are still resolved from the
    /// people's fit, but the trim is handed no fit (the catalog's fits off, LayerKeepOuts.Trim's own null case), so a cut
    /// piece shows what its coverage would leave over the feature.</para>
    /// </summary>
    private static (string Text, int Pieces, int Read, List<string> StillCovered) KeepOutReport(ShippedArmourBench.Cell cell, GearLayersCatalog catalog,
                                                                                               bool trimFitOff = false)
    {
        var sb = new StringBuilder();
        if (cell.Error is not null)
        {
            sb.Append($"[ct7keep] {cell.Label}: not built: {cell.ErrorText}\n");
            sb.Append(ShippedArmourBench.NoticeLines(cell, "ct7keep"));
            return (sb.ToString(), 0, 0, []);
        }
        var look = cell.Look!;
        var kit = PeopleShipped.Kit.Value;
        var cfg = catalog.Config;
        var fit = catalog.FitsOff ? null : cfg.Fit.GetValueOrDefault(look.Race);
        var geo = LayerGeometry.Base(kit, look.Race, look.Build, look.Head);
        var canon = LayerGeometry.Canon(kit, look.Race, look.Build, look.Head);
        var pieces = look.Pieces.Where(p => p.Source is not null).Select(p => p.Source!.Instance).ToList();
        sb.Append($"[ct7keep] {cell.Label}: built on {look.Race}.{look.Build}.{look.Head}; {pieces.Count} layered pieces drawn; " +
                  $"{(fit is null ? "no fit" : $"a fit with {fit.KeepOuts.Count} keep-outs")}; {cell.Notices.Count} chain notices" +
                  $"{(trimFitOff ? "; NEGATIVE CONTROL: the trim is handed no fit" : "")}\n");
        sb.Append(ShippedArmourBench.NoticeLines(cell, "ct7keep"));
        var still = new List<string>();
        var read = 0;
        foreach (var a in pieces)
        {
            var head = $"[ct7keep]   {cell.Label} {a.PieceId} ({a.Kind}, {a.Stratum})";
            var loft = a.Cover.Select(c => c.Part).Distinct(StringComparer.Ordinal)
                        .Where(p => geo.Parts.TryGetValue(p, out var def) && def is LoftDef).OrderBy(p => p, StringComparer.Ordinal).ToList();
            if (loft.Count == 0)
            {
                var parts = a.Cover.Select(c => c.Part).Distinct(StringComparer.Ordinal).OrderBy(p => p, StringComparer.Ordinal).ToList();
                sb.Append($"{head}: not read: no loft part (its coverage lies on {(parts.Count == 0 ? "no part" : string.Join(", ", parts))}; " +
                          "the keep-out cut and this count read loft cells only)\n");
                continue;
            }
            read++;
            if (fit is null || fit.KeepOuts.Count == 0)
            {
                sb.Append($"{head}: 0 keep-out cells (the {look.Race} has no keep-out rule)\n");
                continue;
            }
            var rules = fit.KeepOuts.Where(k => k.Strata is not { Count: > 0 } s || s.Contains(a.Stratum, StringComparer.Ordinal)).ToList();
            var (cut, why) = ShippedArmourBench.CutOf(a, cfg);
            var before = new Dictionary<string, List<CoverCell>>(StringComparer.Ordinal);
            var after = new Dictionary<string, List<CoverCell>>(StringComparer.Ordinal);
            foreach (var part in loft)
            {
                before[part] = LayerGeometry.OnPart(geo, a.Cover.Where(c => c.Part == part));
                after[part] = cut ? LayerKeepOuts.Trim(a, part, before[part], trimFitOff ? null : fit, cfg, geo, canon, [], kit, look.Race) : before[part];
            }
            int total = 0, under = 0, left = 0, yielded = 0;
            var perRule = new List<string>();
            foreach (var k in rules)
            {
                if (k.Of.StartsWith("piece:", StringComparison.Ordinal))
                {
                    perRule.Add($"{k.Of} {k.Mode}: a piece target (the assembler's keep-out)");
                    continue;
                }
                var cells = AssetField.KeepOutCells(k.Of, cfg, kit, look.Race, geo, canon, out _).Where(c => before.ContainsKey(c.Part)).ToList();
                var b = cells.Count(c => Covered(before[c.Part], c));
                var n = cells.Count(c => Covered(after[c.Part], c));
                total += cells.Count;
                under += b;
                if (k.Mode == "yield") yielded += n; else left += n;
                if (cells.Count > 0) perRule.Add($"{k.Of} {k.Mode}: {cells.Count}/{b}/{n}");
            }
            sb.Append($"{head}: {rules.Count} rules apply; {total} keep-out cells on its loft parts, {under} under its coverage before the cut, " +
                      $"{left} covered after it{(yielded > 0 ? $" (+{yielded} under yield rules, kept by design)" : "")} ({(cut ? "cut by " : "NOT CUT: ")}{why})" +
                      $"{(perRule.Count == 0 ? "" : " [cells/before/after: " + string.Join("; ", perRule) + "]")}\n");
            if (left > 0) still.Add($"{cell.Label} {a.PieceId}: {left} keep-out cells covered after the cut{(cut ? "" : $" ({why})")}");
        }
        return (sb.ToString(), pieces.Count, read, still);
    }

    /// <summary>
    /// CT-7 (review5 PLAN_DELTA row CT-7; audit review6 S1-004): THE KEEP-OUT CELL CHECK ON THE SHIPPED ARMOUR. G1 above reads
    /// the rules (each people's keep-outs hold cells) and the toy figure's cases build the toy outfits; this one runs the same
    /// resolver (AssetField.KeepOutCells, with the shipped fits) against every claimed template of the shipped
    /// <c>gear-outfits-*.json</c> files, loaded as the lab's <c>layers</c> set loads them (<see cref="ShippedArmourBench"/>),
    /// worn alone at T1 and T4 on all five peoples, and prints one line per drawn layered piece: the keep-out cells on its
    /// parts, how many its coverage lies over, and how many it still covers after the builder's cut.
    /// <para>IT REPORTS, IT DOES NOT GATE (the row's contract): a template the lab's chain cannot build prints "not built" with
    /// the exception (today chestplate.light and chestplate.padded, audit S1-002), and a piece that still covers a keep-out
    /// cell prints the count. The case passes when every buildable cell is measured; it carries the armour gate trait, which
    /// the default suite filters (<c>Armor!=Gate</c>). <c>CT7_REPORT</c> names a folder for the text.</para>
    /// </summary>
    [Fact]
    [Trait(ArmorTestGates.Trait, ArmorTestGates.Gate)]
    public void EveryShippedTemplatesPiecesReportTheirKeepOutCells()
    {
        var (catalog, warning, loadNotices) = ShippedArmourBench.Shipped.Value;
        var templates = ShippedArmourBench.Templates(catalog);
        var sb = new StringBuilder();
        sb.Append($"[ct7keep] the shipped layered catalog: warning {warning ?? "none"}; {loadNotices.Count} load and lint notices; fits for " +
                  $"{string.Join(", ", catalog.Config.Fit.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key} ({kv.Value.KeepOuts.Count} rules)"))}\n");
        foreach (var n in loadNotices) sb.Append("  [ct7load] ").Append(n).Append('\n');
        sb.Append($"[ct7keep] {templates.Count} claimed templates x tiers {string.Join("/", ShippedArmourBench.Tiers.Select(t => "T" + t))} x peoples " +
                  $"{string.Join("/", ShippedArmourBench.Peoples)}\n");
        var cells = ShippedArmourBench.All(catalog);
        var reports = new (string Text, int Pieces, int Read, List<string> Still)[cells.Count];
        Parallel.For(0, cells.Count, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i => reports[i] = KeepOutReport(cells[i], catalog));
        var empty = new List<string>();
        for (var i = 0; i < cells.Count; i++)
        {
            sb.Append(reports[i].Text);
            if (cells[i].Error is null && reports[i].Pieces == 0) empty.Add(cells[i].Label);
        }
        var built = cells.Count(x => x.Error is null);
        var still = reports.SelectMany(r => r.Still).ToList();
        var unread = ShippedArmourBench.Unread(cells, reports.Select(r => r.Read).ToList());
        sb.Append($"[ct7keep] summary: {cells.Count} cells, {built} built, {cells.Count - built} not built " +
                  $"({string.Join(", ", cells.Where(x => x.Error is not null).GroupBy(x => $"{x.Slot}.{x.Outfit}").Select(g => $"{g.Key} x{g.Count()}"))}); " +
                  $"{reports.Sum(r => r.Pieces)} layered pieces drawn, {reports.Sum(r => r.Read)} read (a loft part); " +
                  $"built templates with 0 pieces read: {(unread.Count == 0 ? "none" : string.Join(", ", unread))}; " +
                  $"{still.Count} still cover a keep-out cell after the cut\n");
        foreach (var s in still) sb.Append("  [ct7still] ").Append(s).Append('\n');
        var text = sb.ToString();
        _out.WriteLine(text);
        ShippedArmourBench.Save("ct7_keepouts.txt", text);
        Assert.Equal(templates.Count * ShippedArmourBench.Tiers.Length * ShippedArmourBench.Peoples.Length, cells.Count);
        Assert.True(templates.Count > 0, "the shipped outfit files claim no template: the report would measure nothing");
        Assert.True(built > 0, "no shipped template built on any people: the report measured nothing");
        Assert.True(empty.Count == 0, "a built cell drew no layered piece, so the report measured nothing there: " + string.Join(", ", empty));
    }

    /// <summary>
    /// THE KEEP-OUT REPORT'S NEGATIVE CONTROL (review rv-S2.CT-7: its "covered after the cut" was never shown able to be
    /// non-zero). The first shipped cell, in report order at T1 on a people whose fit has keep-out rules, is reported twice
    /// by the SAME report: once as the game cuts it, and once with the trim handed no fit (the catalog's fits off,
    /// LayerKeepOuts.Trim's own null case; the rules still resolved from the fit). With the cut off, a piece the game cuts
    /// must leave keep-out cells covered after it, so the still list must grow: were "after" hardwired to zero, or read the
    /// wrong coverage, both readings would agree and this case is red. The cell is found by the data (the first one whose
    /// uncut reading leaves a cell covered), never named by a template or an item.
    /// </summary>
    [Fact]
    [Trait(ArmorTestGates.Trait, ArmorTestGates.Gate)]
    public void TheShippedKeepOutReportReadsACellTheCutWouldLeaveCovered()
    {
        var (catalog, _, _) = ShippedArmourBench.Shipped.Value;
        var peoples = ShippedArmourBench.Peoples.Where(r => catalog.Config.Fit.GetValueOrDefault(r) is { KeepOuts.Count: > 0 }).ToList();
        Assert.True(peoples.Count > 0, "no people's fit carries a keep-out rule: the control has nothing to cut");
        foreach (var (slot, outfit) in ShippedArmourBench.Templates(catalog))
            foreach (var race in peoples)
            {
                var cell = ShippedArmourBench.Build(catalog, slot, outfit, ShippedArmourBench.Tiers[0], race);
                if (cell.Error is not null) continue;
                var off = KeepOutReport(cell, catalog, trimFitOff: true);
                if (off.StillCovered.Count == 0) continue;
                var on = KeepOutReport(cell, catalog);
                _out.WriteLine(off.Text);
                _out.WriteLine($"[ct7keepctl] {cell.Label}: the trim handed no fit leaves {off.StillCovered.Count} pieces covering keep-out cells; " +
                               $"the game's cut leaves {on.StillCovered.Count}");
                foreach (var s in off.StillCovered) _out.WriteLine("  [ct7keepctl] off: " + s);
                foreach (var s in on.StillCovered) _out.WriteLine("  [ct7keepctl] on: " + s);
                Assert.True(off.StillCovered.Count > on.StillCovered.Count,
                            $"{cell.Label}: the cut changed nothing the report reads ({off.StillCovered.Count} uncut, {on.StillCovered.Count} cut)");
                return;
            }
        Assert.Fail("no shipped cell's coverage lies over a keep-out cell with the cut off: the control found nothing to read");
    }

    // ---- (G4) the toy figure builds on every people -----------------------------------------------------------------

    private static readonly (string Slot, string Outfit, int Tier)[] Heavy =
        [("chestplate", "heavy", 3), ("helmet", "heavy", 3), ("gauntlets", "heavy", 3), ("leggings", "heavy", 3), ("boots", "heavy", 3)];

    private static readonly (string Slot, string Outfit, int Tier)[] Robes = [("chestplate", "robes", 1), ("helmet", "robes", 1)];

    private sealed record Figure(int Notices, List<string> Ours, int FeatureKeepOuts, int Instances, int Assets, Dictionary<string, int> ByHost,
                                 List<(string Asset, int Ink)> InkByAsset, string InstanceDigest, string InkDigest, List<string> All);

    /// <summary>A short SHA-256 of lines, in order (the before/after byte check of D0-3).</summary>
    private static string Digest(IEnumerable<string> lines)
        => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", lines))))[..16];

    /// <summary>One figure on one people, over the toy outfits and the given fits: LayeredMeshing.MeshesOf at LOD-H (the
    /// builder, the details with their keep-outs, the edge kits), its notices, the feature keep-outs its assets carry and
    /// the detail instances it places.</summary>
    /// <summary>The figure's look on one people over the toy outfits and the given fits, and the catalog it read.</summary>
    private static (LookRecipe Look, GearLayersCatalog Layers, LookContext Ctx) LookOf(string race, (string Slot, string Outfit, int Tier)[] slots,
                                                                                    IReadOnlyDictionary<string, string> fits)
    {
        var layers = LayeredBench.Catalog(new Dictionary<string, string> { ["toy"] = File.ReadAllText(LayeredBench.ToyOutfits) }, fits);
        var ctx = LayeredBench.Ctx(layers);
        var eq = new EquipmentManager();
        foreach (var (slot, outfit, tier) in slots)
        {
            var material = layers.Config.Outfits.TryGetValue(slot, out var rows) && rows.TryGetValue(outfit, out var row) && row.BaseMaterial != "item" ? row.BaseMaterial : "steel";
            eq.Slots[slot] = LayeredBench.Preview(slot, outfit, tier, material);
        }
        return (PlayerLook.For(eq, new PlayerLookState(null, race), ctx), layers, ctx);
    }

    private static Figure Build(string race, (string Slot, string Outfit, int Tier)[] slots, IReadOnlyDictionary<string, string> fits, int threads = 8)
    {
        var details = LayeredBench.Details.Value;
        var (look, layers, ctx) = LookOf(race, slots, fits);
        var par = new ParallelOptions { MaxDegreeOfParallelism = threads };
        var asm = new LookAssembler(PeopleShipped.Catalog.Value, PeopleShipped.Config.Value, PeopleShipped.Palette.Value,
                                    PeopleShipped.Npc.Value.Muted, ctx.Gear.SlotCodes, par) { Details = details, Layers = layers.Config };
        var kit = PeopleShipped.Kit.Value;
        var notices = new List<string>();
        var instances = 0;
        var byHost = new Dictionary<string, int>(StringComparer.Ordinal);
        // D0-3: each layered asset's INK records, the table every one of its pieces is handed (SurfaceChart.Build refuses
        // 255 or more), in look-piece order (MeshesOf calls the tally once per layered piece, in that order), and the
        // instances and records as text for the before/after digests.
        var assetIds = look.Pieces.Where(p => p.Source is not null).Select(p => $"{p.EquipSlot}:{p.PieceId}").ToList();
        var inkByAsset = new List<(string Asset, int Ink)>();
        var instLines = new List<string>();
        var inkLines = new List<string>();
        var h = LevelVariant.For(GearGrammar.DetailLevel.LodH, details.Levels);
        LayeredMeshing.MeshesOf(look, asm, PeopleShipped.Builder.Value, kit, layers, details, h, notices, out var assets,
                                (records, inst) =>
                                {
                                    Interlocked.Add(ref instances, inst.Count);
                                    lock (byHost)
                                    {
                                        foreach (var g in inst.GroupBy(i => i.HostId, StringComparer.Ordinal))
                                            byHost[g.Key] = byHost.GetValueOrDefault(g.Key) + g.Count();
                                        var id = inkByAsset.Count < assetIds.Count ? assetIds[inkByAsset.Count] : $"asset{inkByAsset.Count}";
                                        inkByAsset.Add((id, records.Count));
                                        foreach (var i in inst)
                                            instLines.Add(string.Create(CultureInfo.InvariantCulture, $"{id}|{i.Module}|{i.Variant}|{i.HostId}|{i.Anchor}|{i.Index}|{i.Parent}|{i.P.X:R},{i.P.Y:R},{i.P.Z:R}|{i.Size:R}|{i.Role}|{i.Lods}"));
                                        foreach (var r in records) inkLines.Add(id + "|" + r);
                                    }
                                });
        var body = new LayerBody(look.Race, look.Build, look.Head);
        var fit = layers.Config.Fit.GetValueOrDefault(race);
        var feature = look.Layered!.Layers.Sum(l => AssetField.KeepOuts(fit, l, body, kit, layers).Count(k => k.Reason.StartsWith("feature.", StringComparison.Ordinal)));
        // The notices a fit's rules can raise: a keep-out that holds no cell or names a piece (AssetField.KeepOuts,
        // LayerKeepOuts.Trim), anything naming a fit file, and D186's miss ("binds no asset (D186: a miss)"). ERRATUM
        // (measured, threshold unchanged): the first run matched the bare word "miss", which also caught D175's "painted in
        // the miss swatch" and C-3's "misses the body", notices of the cut and the tent walls that are equal with every fit
        // emptied and appear on Planoman, who has no fit (w19/d0/g4/g4_run1_broadmatcher.log); the no-new-notice half below
        // still counts every notice.
        var ours = notices.Where(n => n.Contains("keep-out", StringComparison.OrdinalIgnoreCase) || n.Contains(GearLayersConfig.FitPrefix, StringComparison.Ordinal)
                                      || n.Contains("D186", StringComparison.Ordinal)).Distinct().ToList();
        return new Figure(notices.Count, ours, feature, instances, assets, byHost, inkByAsset, Digest(instLines), Digest(inkLines), notices);
    }

    [Fact]
    public void TheToyFigureBuildsOnEveryPeople()
    {
        var outDir = System.Environment.GetEnvironmentVariable("D0_GATES");
        if (string.IsNullOrEmpty(outDir)) return;
        Directory.CreateDirectory(outDir);
        var fits = FixtureFits();
        var emptied = fits.ToDictionary(kv => kv.Key, kv => WithoutKeepOuts(kv.Value), StringComparer.Ordinal);
        var features = FeatureRaces();
        var log = new StringBuilder("==== (G4) the toy figure on every people: shipped fits against every fit's keep-outs emptied\n");
        var red = new List<string>();
        // D0-3's gates (review2 N-S2-17 (2), fixed before measuring), read against a baseline log (D0_BASE: this test's g4.log
        // from the tree before the merge, K1's one keep-out per cell): (a) no people's keep-out skips fall (skips = the
        // instances the emptied fits place minus the shipped fits' instances); (b) a people with no fit gives equal bytes
        // (the instance and INK digests); and, with or without a baseline, (c) every asset of lineup's four named pieces
        // (the arval, nerrus and versyn heavy helmet assets, the versyn heavy chest assets) carries fewer than 252 INK
        // records, every asset's count printed.
        var baseLines = System.Environment.GetEnvironmentVariable("D0_BASE") is { Length: > 0 } bp && File.Exists(bp) ? File.ReadAllLines(bp) : null;
        string? BaseLine(string prefix) => baseLines?.FirstOrDefault(l => l.StartsWith(prefix, StringComparison.Ordinal));
        static int Num(string line, string after) => int.Parse(System.Text.RegularExpressions.Regex.Match(line[(line.IndexOf(after, StringComparison.Ordinal) + after.Length)..], @"-?\d+").Value, CultureInfo.InvariantCulture);
        foreach (var (name, slots) in new[] { ("heavy T3", Heavy), ("robes T1", Robes) })
            foreach (var race in AllRaces)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var a = Build(race, slots, fits);
                var b = Build(race, slots, emptied);
                var seconds = sw.Elapsed.TotalSeconds;
                log.Append($"[d0build] {name} {race}: {a.Assets} assets; notices {a.Notices} (emptied {b.Notices}); keep-out/fit/miss notices {a.Ours.Count}; " +
                           $"feature keep-outs {a.FeatureKeepOuts} (emptied {b.FeatureKeepOuts}); detail instances {a.Instances} (emptied {b.Instances}); {seconds:0.0} s\n");
                // D0c (T, fixed before measuring): the heavy build (the shipped-rule and emptied builds together, as the
                // base log timed them) takes at most TimeRatio times the base's, on every people. The fixture rules are
                // the base run's rules, so only the code moves the time.
                const double TimeRatio = 1.25;
                if (name == "heavy T3" && BaseLine($"[d0build] {name} {race}: ") is { } bt)
                {
                    var was = double.Parse(System.Text.RegularExpressions.Regex.Match(bt, @"([0-9.]+) s$").Groups[1].Value, CultureInfo.InvariantCulture);
                    log.Append(string.Create(CultureInfo.InvariantCulture, $"[d0ctime] {name} {race}: {seconds:0.0} s against the base's {was:0.0} s = x{seconds / was:0.00} (gate x{TimeRatio:0.00})\n"));
                    if (seconds > TimeRatio * was) red.Add(string.Create(CultureInfo.InvariantCulture, $"{name} {race}: the build took {seconds:0.0} s, more than {TimeRatio:0.00} x the base's {was:0.0} s"));
                }
                // D0c (P): the same figure built on one thread gives the same bytes as on eight.
                var one = Build(race, slots, fits, threads: 1);
                log.Append($"[d0cthreads] {name} {race}: 8 threads inst {a.InstanceDigest} ink {a.InkDigest}; 1 thread inst {one.InstanceDigest} ink {one.InkDigest}\n");
                if (one.InstanceDigest != a.InstanceDigest || one.InkDigest != a.InkDigest)
                    red.Add($"{name} {race}: one thread and eight give different bytes");

                foreach (var n in a.Ours) log.Append("  ").Append(n).Append('\n');
                // The notices the rules add (reported; the count is gated below): each line the shipped build says more
                // often than the emptied one, so an added notice is read, not only counted.
                foreach (var g in a.All.GroupBy(n => n, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
                    if (g.Count() > b.All.Count(n => n == g.Key)) log.Append($"  [d0added] {g.Count() - b.All.Count(n => n == g.Key)}x {g.Key}\n");
                var skips = b.Instances - a.Instances;
                log.Append($"[d0skips] {name} {race}: {skips}\n");
                log.Append($"[d0digest] {name} {race}: inst {a.InstanceDigest} ink {a.InkDigest}\n");
                log.Append($"[d0ink] {name} {race}: max {(a.InkByAsset.Count == 0 ? 0 : a.InkByAsset.Max(x => x.Ink))}; ")
                   .Append(string.Join(", ", a.InkByAsset.Select(x => $"{x.Asset} {x.Ink}"))).Append('\n');
                if (BaseLine($"[d0skips] {name} {race}: ") is { } bs && skips < Num(bs, $"{race}: "))
                    red.Add($"{name} {race}: keep-out skips fell from {Num(bs, $"{race}: ")} to {skips} (an instance escapes a keep-out)");
                if (!File.Exists(FitPath(race)) && BaseLine($"[d0digest] {name} {race}: ") is { } bd && bd != $"[d0digest] {name} {race}: inst {a.InstanceDigest} ink {a.InkDigest}")
                    red.Add($"{name} {race}: no fit, but the bytes moved ({bd} -> inst {a.InstanceDigest} ink {a.InkDigest})");
                var named = name == "heavy T3" && race is "arval" or "nerrus" or "versyn";
                foreach (var (asset, ink) in a.InkByAsset.Where(x => named && (x.Asset.StartsWith("helmet:", StringComparison.Ordinal) || (race == "versyn" && x.Asset.StartsWith("chestplate:", StringComparison.Ordinal)))))
                    if (ink >= InkRegions.MaxRecords) red.Add($"{name} {race}: {asset} carries {ink} INK records, not under {InkRegions.MaxRecords}");
                // Where the keep-outs take detail (reported, never gated): each host that places fewer instances with the
                // rules than without, largest loss first, so a rule that keeps far more than its feature off is seen.
                foreach (var (host, lost) in b.ByHost.Select(kv => (kv.Key, kv.Value - a.ByHost.GetValueOrDefault(kv.Key))).Where(x => x.Item2 != 0)
                                                     .OrderByDescending(x => x.Item2).ThenBy(x => x.Key, StringComparer.Ordinal).Take(12))
                    log.Append($"  [d0lost] {host}: {lost} of {b.ByHost[host]}\n");
                if (a.Ours.Count > 0) red.Add($"{name} {race}: {a.Ours.Count} keep-out, fit or miss notices");
                if (a.Notices > b.Notices) red.Add($"{name} {race}: the rules add {a.Notices - b.Notices} notices");
                if (features.Contains(race) && a.FeatureKeepOuts == 0) red.Add($"{name} {race}: no asset carries a feature keep-out");
                File.WriteAllText(Path.Combine(outDir, "g4.log"), log.ToString());
            }
        log.Append("==== verdict: ").Append(red.Count == 0 ? "GREEN" : "RED").Append('\n');
        foreach (var r in red) log.Append("  ").Append(r).Append('\n');
        File.WriteAllText(Path.Combine(outDir, "g4.log"), log.ToString());
        _out.WriteLine(log.ToString());
        Assert.True(red.Count == 0, string.Join("\n", red));
    }

    // ---- the probe: candidate targets, printed (D0_PROBE), never a gate -----------------------------------------------

    /// <summary>Prints the cells each candidate target of D0_PROBE ("race=target;race=target...") resolves to, so a rule is
    /// written from where the feature lies. Reports only.</summary>
    [Fact]
    public void Probe()
    {
        var spec = System.Environment.GetEnvironmentVariable("D0_PROBE");
        if (string.IsNullOrEmpty(spec)) return;
        var c = LayeredBench.Catalog(new Dictionary<string, string> { ["toy"] = File.ReadAllText(LayeredBench.ToyOutfits) }, ShippedFits());
        var kit = PeopleShipped.Kit.Value;
        foreach (var pair in spec.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var (race, of) = (pair.Split('=')[0], pair.Split('=')[1]);
            var (geo, canon) = Body(kit, race);
            var cells = AssetField.KeepOutCells(of, c.Config, kit, race, geo, canon, out var why);
            var hosts = string.Join(", ", cells.GroupBy(x => x.Part, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal)
                                           .Select(g => $"{g.Key} {g.Count()} s {g.Min(x => x.S0).ToString("0.00", CultureInfo.InvariantCulture)}..{g.Max(x => x.S1).ToString("0.00", CultureInfo.InvariantCulture)}" +
                                                        $" th {g.Min(x => x.Th0).ToString("0", CultureInfo.InvariantCulture)}..{g.Max(x => x.Th1).ToString("0", CultureInfo.InvariantCulture)}"));
            _out.WriteLine($"[d0probe] {race} '{of}' -> {cells.Count} cells [{hosts}]{(why is null ? "" : " why: " + why)}");
        }
    }
    // ---- (A1) every heavy piece fits the INK table, and what the snap adds ---------------------------------------------

    /// <summary>
    /// THE FIXTURE RULES D0c's CODE GATES READ: D0's keep-out rows as S2.D0 wrote them (2026-11-28, sandbox d0), one array
    /// per people, laid over the shipped fit files' keepOuts (<see cref="FixtureFits"/>), so the code's gates neither wait
    /// on the data nor move when it does (D0 lands the same rows as data after this row: review5 section 7's order).
    /// Versyn's rows are K1's, as shipped.
    /// </summary>
    private static readonly Dictionary<string, string> FixtureRules = new(StringComparer.Ordinal)
    {
        ["arval"] = """[{ "of": "group:ridge", "pad": 0.006, "mode": "slit" }, { "of": "group:ears", "pad": 0.004, "mode": "ring" }]""",
        ["nerrus"] = """[{ "of": "group:nerrus.crown", "pad": 0.006, "mode": "stop" }, { "of": "part:fin.*", "pad": 0.004, "mode": "ring" }, """ +
                     """{ "of": "part:toe.*", "pad": 0.003, "mode": "trim" }, { "of": "part:nail.*", "pad": 0.003, "mode": "trim" }]""",
        ["solteria"] = """[{ "of": "group:ears", "pad": 0.004, "mode": "ring" }, { "of": "part:toe.*", "pad": 0.003, "mode": "trim" }]""",
        ["versyn"] = """[{ "of": "group:crest", "pad": 0.010, "mode": "slit", "strata": ["soft", "over"] }, """ +
                     """{ "of": "group:crest", "pad": 0.010, "mode": "stop", "strata": ["rigid", "mail", "trim"] }, """ +
                     """{ "of": "group:trailers", "pad": 0.006, "mode": "ring" }, { "of": "part:talon.*", "pad": 0.004, "mode": "stop" }, """ +
                     """{ "of": "part:thumbtalon.*", "pad": 0.004, "mode": "stop" }, { "of": "part:toetalon.*", "pad": 0.004, "mode": "stop" }, """ +
                     """{ "of": "part:heelspur.*", "pad": 0.004, "mode": "stop" }]""",
    };

    /// <summary>The shipped fit files with their keepOuts replaced by <see cref="FixtureRules"/> (everything else kept).</summary>
    private static Dictionary<string, string> FixtureFits()
        => ShippedFits().ToDictionary(kv => kv.Key, kv =>
        {
            var o = JsonNode.Parse(kv.Value)!.AsObject();
            o["fit"]!.AsObject()["keepOuts"] = JsonNode.Parse(FixtureRules[kv.Key]);
            return o.ToJsonString();
        }, StringComparer.Ordinal);

    private static bool IsFeature(DetailBuilder.KeepOut k) => k.Reason.StartsWith("feature.", StringComparison.Ordinal);

    /// <summary>A keep-out's theta span moved by whole turns to start in [0, 360) (a whole turn: 0..360), as the merge reads it.</summary>
    private static (double T0, double T1) Turned(DetailBuilder.KeepOut k)
    {
        if (k.Theta1 - k.Theta0 >= 360) return (0, 360);
        var turns = Math.Floor(k.Theta0 / 360.0);
        return (k.Theta0 - turns * 360, k.Theta1 - turns * 360);
    }

    /// <summary>
    /// D0c (gate M, fixed on first measurement RED): does the arc <paramref name="outer"/> hold the arc
    /// <paramref name="inner"/> WHOLE, on the circle (never by raw coordinate comparison alone)? <see cref="Turned"/>
    /// folds each side to start in [0, 360) independently, which is right for comparing two cells against each other but
    /// wrong for a MERGED rectangle: two ~253-degree feature cells that together ring the whole head with no gap can
    /// join (MergeKeepOuts.Join's same-S, overlapping-theta branch) into one rectangle whose raw span is MORE than 360
    /// (e.g. 143.18 to 576.8: the two cells' true union is exactly 360, but Min/Max on their independently-folded bounds
    /// overshoots it) — a second, wider kind of "full" than the one Keep() and Turned() special-case at exactly 360. Both
    /// are the builder's own convention (DetailBuilder reads any span >= 360 - 1e-9 as the whole section), so this reads
    /// it the same way: a rectangle whose own span already reads as full holds everything; otherwise <paramref
    /// name="inner"/>'s start is moved by whole turns to land within one turn of <paramref name="outer"/>'s own start (not
    /// a fixed [0, 360)), and it is held only if, from there, it does not run past <paramref name="outer"/>'s end.
    /// </summary>
    private static bool ArcContains(DetailBuilder.KeepOut outer, DetailBuilder.KeepOut inner)
    {
        // The tolerance every check below shares: both sides are FLOATs that reached this point through independent
        // fold/snap/Lo-Hi paths (one may be a raw pass-through, the other folded by +/-360*turns and cast through a
        // double computation), so even a genuinely equal boundary carries float ULP noise at this magnitude (~400
        // degrees: 2^-23 relative = ~5e-5), compounded once more by the subtraction below (also float, since both
        // operands are KeepOut's float fields). 1e-6 (a double-precision tolerance) is an order of magnitude too
        // tight for that and rejected boundary-exact cells as breaches; 1e-3 degrees is generous against the ~5e-5
        // noise floor while still far below any real gap a true breach would show (every fixture gap here is whole
        // pads, degrees wide).
        const double eps = 1e-3;
        var outerSpan = outer.Theta1 - outer.Theta0;
        if (outerSpan >= 360 - eps) return true;
        var innerSpan = inner.Theta1 - inner.Theta0;
        if (innerSpan > outerSpan + eps) return false;
        // inner's start, moved by whole turns to land within one turn of outer's own start (not a fixed [0, 360)):
        // the true value is always an exact multiple of 360 away from some reduction of inner.Theta0, so Floor's
        // choice of turn count can itself land a hair past a multiple-of-360 boundary; re-fold once more against
        // 360 itself catches the one case Floor's own rounding can flip.
        double d = inner.Theta0 - outer.Theta0;
        d -= Math.Floor(d / 360.0) * 360.0;
        if (d > 360 - eps) d -= 360;
        return d + innerSpan <= outerSpan + eps;
    }

    /// <summary>The area (s times degrees) of the union of <paramref name="rects"/> on one part, read modulo one turn:
    /// bands between consecutive s edges, the theta spans crossing each joined on the circle.</summary>
    private static double UnionArea(IReadOnlyList<DetailBuilder.KeepOut> rects)
    {
        var edges = rects.SelectMany(r => new[] { (double)r.S0, r.S1 }).Distinct().OrderBy(x => x).ToList();
        var area = 0.0;
        for (var i = 0; i + 1 < edges.Count; i++)
        {
            var (lo, hi) = (edges[i], edges[i + 1]);
            var spans = new List<(double A, double B)>();
            foreach (var r in rects.Where(r => r.S0 <= lo && r.S1 >= hi))
            {
                var (t0, t1) = Turned(r);
                if (t1 - t0 >= 360) spans.Add((0, 360));
                else if (t1 > 360) { spans.Add((t0, 360)); spans.Add((0, t1 - 360)); }
                else spans.Add((t0, t1));
            }
            var len = 0.0;
            var (a, b) = (double.NaN, double.NaN);
            foreach (var (s0, s1) in spans.OrderBy(x => x.A))
            {
                if (double.IsNaN(a) || s0 > b) { if (!double.IsNaN(a)) len += b - a; (a, b) = (s0, s1); }
                else b = Math.Max(b, s1);
            }
            if (!double.IsNaN(a)) len += b - a;
            area += (hi - lo) * len;
        }
        return area;
    }

    /// <summary>
    /// A1 (the owner's call of 2026-11-28 on request D0-5; gates fixed before measuring, checkpoints/people/S2.D0c/PROGRESS.md):
    /// every layered asset of the heavy figure at T3 on every people, over the fixture rules, carries fewer than
    /// <see cref="InkRegions.MaxRecords"/> INK records (LayeredMeshing.BuildAsset and InkOf: the table each of its pieces is
    /// handed, which SurfaceChart.Build refuses past the table, the lab's count per S2.D0 t11), every count printed; and
    /// the snap's added area per rule is printed (the handed keep-outs' union against the cells' own union, per asset part,
    /// summed per people and rule), never below 1: the snap only ever keeps more off, one pad at most. The mutation that
    /// skips the snap (AssetField.MergeStep 0) makes the Nerrus and Versyn greathelms red (D0c's PROGRESS, recorded).
    /// </summary>
    [Fact]
    public void EveryHeavyPieceFitsTheInkTable()
    {
        var kit = PeopleShipped.Kit.Value;
        var details = LayeredBench.Details.Value;
        var fits = FixtureFits();
        var red = new List<string>();
        foreach (var race in AllRaces)
        {
            var (look, layers, _) = LookOf(race, Heavy, fits);
            var body = new LayerBody(look.Race, look.Build, look.Head);
            var fit = layers.Config.Fit.GetValueOrDefault(race);
            var counts = new List<string>();
            var areas = new SortedDictionary<string, (double Cells, double Handed)>(StringComparer.Ordinal);
            foreach (var p in look.Pieces.Where(p => p.Source is not null))
            {
                var place = LayerPlacement.Parse(p.Param, out var error) ?? throw new InvalidOperationException($"{p.PieceId}: {error}");
                var a = LayeredMeshing.BuildAsset(p.Source!.Instance, place, body, kit, layers, details);
                var exposed = StrataPlacer.ExposedEdges(a.Instance, look.Layered!, AssetField.Traces(a.Field));
                var (ink, _) = LayeredMeshing.InkOf(a, exposed, details);
                counts.Add($"{p.EquipSlot}:{p.PieceId} {ink.Count}");
                if (ink.Count >= InkRegions.MaxRecords) red.Add($"{race} {p.EquipSlot}:{p.PieceId}: {ink.Count} INK records, not under {InkRegions.MaxRecords}");
                var cells = AssetField.KeepOuts(fit, a.Instance, body, kit, layers, null, -1).Where(IsFeature).ToList();
                var handed = a.KeepOuts.Where(IsFeature).ToList();
                foreach (var g in cells.GroupBy(k => (k.Reason, k.Part)))
                {
                    var exact = UnionArea(g.ToList());
                    var snapped = UnionArea(handed.Where(k => k.Reason == g.Key.Reason && k.Part == g.Key.Part).ToList());
                    var was = areas.GetValueOrDefault(g.Key.Reason);
                    areas[g.Key.Reason] = (was.Cells + exact, was.Handed + snapped);
                    if (snapped < exact * (1 - 1e-6)) red.Add($"{race} {p.PieceId}: '{g.Key.Reason}' on {g.Key.Part} keeps {snapped:0.00000} off against its cells' {exact:0.00000}");
                }
            }
            _out.WriteLine($"[d0cink] heavy T3 {race}: max {counts.Select(c => int.Parse(c[(c.LastIndexOf(' ') + 1)..], CultureInfo.InvariantCulture)).DefaultIfEmpty(0).Max()}; {string.Join(", ", counts)}");
            foreach (var (reason, (exact, snapped)) in areas)
                _out.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[d0carea] heavy T3 {race} {reason}: cells {exact:0.0000}, handed {snapped:0.0000} (s x deg) = x{snapped / Math.Max(1e-12, exact):0.000} (the snap's added area, MergeStep {AssetField.MergeStep})"));
        }
        _out.WriteLine($"[d0cink] verdict: {(red.Count == 0 ? "GREEN" : "RED")}");
        foreach (var r in red) _out.WriteLine("  " + r);
        Assert.True(red.Count == 0, string.Join("\n", red));
    }

    // ---- (M) the merge hands only whole cells ---------------------------------------------------------------------------

    /// <summary>
    /// THE MERGE RULE (D0c's profile; gates fixed before measuring): AssetField.MergeKeepOuts hands the builder only
    /// rectangles that are unions of whole (snapped) cells. (1) Two cells a hair apart in s (0.1003 against 0.1000, 0.10
    /// tall) merge to rectangles no less than 0.10 tall: D0's banding cut a 0.0003-tall band between them, and the
    /// builder re-samples a line at a quarter of the thinnest keep-out it meets (DetailBuilder.KeepOutStep). (2) A snap
    /// grows a cell outward to its grid, never inward. (3) Over every asset of the heavy figure at T3 on every feature
    /// people, exact and at A1's step: every cell is held whole by one handed rectangle, never more rectangles than cells,
    /// and no rectangle thinner in s or in theta than the thinnest cell of its rule and part; counts printed.
    /// </summary>
    [Fact]
    public void TheMergeHandsOnlyWholeCells()
    {
        var a = new DetailBuilder.KeepOut("feature.fixture", "torso", 0.1000f, 0.2000f, 10f, 30f);
        var b = new DetailBuilder.KeepOut("feature.fixture", "torso", 0.1003f, 0.2003f, 20f, 40f);
        var hair = AssetField.MergeKeepOuts([a, b], 0, 0);
        _out.WriteLine($"[d0cmerge] two cells a hair apart -> {hair.Count} rectangles, thinnest {hair.Min(k => k.S1 - k.S0).ToString("0.0000", CultureInfo.InvariantCulture)} in s");
        Assert.All(hair, k => Assert.True(k.S1 - k.S0 >= 0.1f - 1e-6f, $"a {k.S1 - k.S0} tall rectangle from 0.1 tall cells"));
        Assert.True(hair.Count <= 2);
        var snapped = Assert.Single(AssetField.MergeKeepOuts([a with { S0 = 0.1101f, S1 = 0.1899f, Theta0 = 11f, Theta1 = 29f }, a with { S0 = 0.1200f, S1 = 0.1800f }], 0.05, 10));
        // Grown outward to the grid (0.05 in s, 10 degrees), never inward; a bound the float cast would narrow is one float out.
        foreach (var (got, want) in new[] { (snapped.S0, 0.10), (snapped.S1, 0.20), (snapped.Theta0, 10.0), (snapped.Theta1, 30.0) })
            Assert.True(Math.Abs(got - want) < 1e-6, $"{got} is not the grid line {want}");
        Assert.True(snapped.S0 <= 0.10 && snapped.S1 >= 0.20);
        Assert.Equal(2, AssetField.MergeKeepOuts([a, a with { S0 = 0.5f, S1 = 0.6f }], 0, 0).Count);

        var kit = PeopleShipped.Kit.Value;
        var red = new List<string>();
        foreach (var race in FeatureRaces())
        {
            var (look, layers, _) = LookOf(race, Heavy, FixtureFits());
            var body = new LayerBody(look.Race, look.Build, look.Head);
            var fit = layers.Config.Fit.GetValueOrDefault(race);
            foreach (var step in new[] { 0.0, AssetField.MergeStep })
            {
                int cellCount = 0, rectCount = 0;
                foreach (var l in look.Layered!.Layers)
                {
                    var cells = AssetField.KeepOuts(fit, l, body, kit, layers, null, -1).Where(IsFeature).ToList();
                    var rects = AssetField.KeepOuts(fit, l, body, kit, layers, null, step).Where(IsFeature).ToList();
                    foreach (var g in cells.GroupBy(k => (k.Reason, k.Part)))
                    {
                        var mine = rects.Where(k => k.Reason == g.Key.Reason && k.Part == g.Key.Part).ToList();
                        cellCount += g.Count();
                        rectCount += mine.Count;
                        var at = $"{race} {l.PieceId} '{g.Key.Reason}' on {g.Key.Part} at step {step}";
                        if (mine.Count > g.Count()) red.Add($"{at}: {mine.Count} rectangles from {g.Count()} cells");
                        if (mine.Count == 0) { red.Add($"{at}: no rectangle"); continue; }
                        if (mine.Min(k => k.S1 - k.S0) < g.Min(k => k.S1 - k.S0)) red.Add($"{at}: a rectangle {mine.Min(k => k.S1 - k.S0)} tall from cells at least {g.Min(k => k.S1 - k.S0)}");
                        if (mine.Min(k => k.Theta1 - k.Theta0) < g.Min(k => Math.Min(360f, k.Theta1 - k.Theta0))) red.Add($"{at}: a rectangle {mine.Min(k => k.Theta1 - k.Theta0)} deg wide from cells at least {g.Min(k => k.Theta1 - k.Theta0)}");
                        foreach (var c in g)
                            if (!mine.Any(r => r.S0 <= c.S0 && c.S1 <= r.S1 && ArcContains(r, c)))
                                red.Add($"{at}: the cell s {c.S0}..{c.S1} th {c.Theta0}..{c.Theta1} is held by no one rectangle");
                    }
                }
                _out.WriteLine($"[d0cmerge] heavy T3 {race} step {step.ToString("0.0", CultureInfo.InvariantCulture)}: {cellCount} feature cells -> {rectCount} rectangles");
            }
        }
        foreach (var r in red.Take(20)) _out.WriteLine("  " + r);
        Assert.True(red.Count == 0, $"{red.Count} breaches:\n" + string.Join("\n", red.Take(20)));
    }

    /// <summary>
    /// Q3 (the owner's QUESTIONS 6 (b), 2026-11-28; review2 N-S2-24 (2)): a <c>stop</c> ends the coverage short of a feature
    /// only WITHIN THE FEATURE'S OWN ARC PLUS ITS PAD, from the feature to the end of the span it lies toward. On the hauberk's
    /// sleeve (Planoman, so no race feature joins in), a stop written as a coverage selector on a 20-degree arc must remove
    /// every sample inside that arc on the feature's side and leave every sample outside the arc as it was; the same stop on
    /// a whole section (no arc) still removes the section all round, so a feature that rings a part reads as before. Samples
    /// within one grid step of an edge are not judged (a cell's edge is half-open). Read through both Trim overloads: the
    /// selector cuts the same through the coverage grammar and the resolver (W3's gate 2).
    /// </summary>
    [Fact]
    public void AStopCutsOnlyWithinTheFeaturesArc()
    {
        var kit = PeopleShipped.Kit.Value;
        var geo = LayerGeometry.Base(kit, "planoman", "standard", "round");
        var canon = LayerGeometry.Canon(kit, "planoman", "standard", "round");
        var cfg = LayeredBench.Toy.Config;
        var sleeve = LayeredBench.HeavyLook(2).ByPiece("chestplate.heavy.mail.hauberk")!;
        var cells = sleeve.Cover.Where(c => c.Part == "arm.R").ToList();
        static RaceLayerFit Fit(string of) => new("planoman", new Dictionary<string, string>(), [], null, new Dictionary<string, IdiomDress>(),
                                                  [new FitKeepOut(of, 0.0, "stop", null, null)], "whole", [], [],
                                                  new Dictionary<string, string>(), new Dictionary<string, string>(),
                                                  new Dictionary<string, IReadOnlyDictionary<string, OutfitRow>>(), "");
        var spanLo = cells.Where(c => double.IsFinite(c.S0)).Min(c => c.S0);
        var spanHi = cells.Where(c => double.IsFinite(c.S1)).Max(c => c.S1);
        const double f0 = 0.20, f1 = 0.25, a0 = 80, a1 = 100;
        var towardEnd = (f0 + f1) / 2 > (spanLo + spanHi) / 2;
        foreach (var overload in new[] { "coverage", "resolver" })
        {
            var arc = Fit($"part:arm.R:{f0.ToString("0.00", CultureInfo.InvariantCulture)}-{f1.ToString("0.00", CultureInfo.InvariantCulture)}@{a0}..{a1}");
            var ring = Fit($"part:arm.R:{f0.ToString("0.00", CultureInfo.InvariantCulture)}-{f1.ToString("0.00", CultureInfo.InvariantCulture)}");
            List<CoverCell> Cut(RaceLayerFit f) => overload == "coverage"
                ? LayerKeepOuts.Trim(sleeve, "arm.R", cells, f, cfg, geo, canon, [])
                : LayerKeepOuts.Trim(sleeve, "arm.R", cells, f, cfg, geo, canon, [], kit, "planoman");
            var byArc = Cut(arc);
            var byRing = Cut(ring);
            int insideCut = 0, insideKept = 0, outsideChanged = 0, outside = 0, ringKept = 0, ringJudged = 0;
            for (var i = 0; i <= 100; i++)
                for (var j = 0; j < 72; j++)
                {
                    double sv = i / 100.0, th = j * 5.0;
                    if (!LayerCoverage.Contains(cells, "arm.R", sv, th)) continue;
                    var behind = towardEnd ? sv > f0 + 0.011 : sv < f1 - 0.011;
                    var inArc = th > a0 + 1 && th < a1 - 1;
                    var outArc = th < a0 - 1 || th > a1 + 1;
                    var now = LayerCoverage.Contains(byArc, "arm.R", sv, th);
                    if (inArc && behind) { if (now) insideKept++; else insideCut++; }
                    if (outArc) { outside++; if (!now) outsideChanged++; }
                    if (behind) { ringJudged++; if (LayerCoverage.Contains(byRing, "arm.R", sv, th)) ringKept++; }
                }
            _out.WriteLine($"[d0stop] {overload}: span s {spanLo.ToString("0.000", CultureInfo.InvariantCulture)}..{spanHi.ToString("0.000", CultureInfo.InvariantCulture)}, feature s {f0}-{f1} toward {(towardEnd ? "the far end" : "the near end")}; " +
                           $"arc {a0}..{a1}: behind-and-inside cut {insideCut}, kept {insideKept}; outside the arc {outside} samples, changed {outsideChanged}; " +
                           $"whole-section stop: behind {ringJudged}, kept {ringKept}");
            Assert.True(insideCut > 0, $"{overload}: the stop removed nothing behind the feature inside its arc");
            Assert.Equal(0, insideKept);
            Assert.True(outside > 0, $"{overload}: no sample outside the arc to judge");
            Assert.Equal(0, outsideChanged);
            Assert.True(ringJudged > 0);
            Assert.Equal(0, ringKept);
        }
    }
}
