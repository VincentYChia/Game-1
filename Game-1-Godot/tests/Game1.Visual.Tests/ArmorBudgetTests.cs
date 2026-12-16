using System.Globalization;
using System.Reflection;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// T52, budgets and arbitration (D129, spec 3.7.7, 13.1, 13.2, 11.4.1; AR2b on the toy, AR7 on the shipped kit), and
/// T101's look half (D176, notes N16 and N19). FIDELITY FIRST (D187): every share is printed against its target and
/// former gate and is red only under budgets.mode "enforce" (read through DetailBudgets.ResolveMode, PEOPLE_BUDGETS
/// overriding); what stays red in EITHER mode is what keeps detail - no SIL step-down, no cap met by dropping a bracket
/// or a signature, no field record lost from the INK table, and no look that needs an ornament step.
/// A report-only case can still fail: it is red when its number is missing, unparseable or not the recount of a fixture
/// of known size.
/// Mutations (scratchpad/w13/appendixA/AR2b.md): the report mode applying its steps (D1); a bracket counted against its
/// kind's lookCap (D2); a DETAIL vertex charged as a shell (C4); an ornament step passing (B3). Built in: JF's truncation
/// stood in as the table builder (T101's fixture).
/// </summary>
public class ArmorBudgetTests
{
    private readonly ITestOutputHelper _out;

    public ArmorBudgetTests(ITestOutputHelper output) => _out = output;

    private static GearDetailsConfig Lib => DetailFixture.Lib.Value;

    private const string Slab = "fix.plate.slab";

    /// <summary>The mode the tests act on: the shipped file's budgets.mode, unless PEOPLE_BUDGETS names a mode (spec 13.2).</summary>
    private static string Mode => DetailBudgets.ResolveMode(Lib.Budgets.Mode, System.Environment.GetEnvironmentVariable("PEOPLE_BUDGETS")).Mode;

    /// <summary>The plate slab at T4 dressed as DetailBuilderTests.DegradeStepsDownNeverDeletes dresses it (edge.metal on
    /// its lower edge and both leads, a stud grid over its face) plus the plate idiom's bracket, a cusp profile on the
    /// lower edge (spec 3.8.10's plate sil3).</summary>
    private static LookAssembler.DetailHost DressedSlab(bool withBracket = true)
    {
        var host = DetailFixture.Host(Slab, 4);
        var calls = new List<DetailCall>();
        foreach (var edge in new[] { "edge.lower", "edge.lead.0", "edge.lead.1" })
            calls.AddRange(DetailFixture.Kit(Lib, "edge.metal", 4, Slab, edge));
        calls.Add(DetailFixture.Call(Slab, "rivet", "stud", "face.outer"));
        var brackets = new List<DetailCall>();
        if (withBracket)
        {
            var cusp = DetailFixture.Call(Slab, "edgeProfile", "cusp", "edge.lower");
            calls.Add(cusp);
            brackets.Add(cusp);
        }
        return new LookAssembler.DetailHost(host, calls, brackets);
    }

    private static int Number(IEnumerable<string> lines, string row)
    {
        var line = Assert.Single(lines, l => l.StartsWith(row + " ", StringComparison.Ordinal));
        var word = line[(row.Length + 1)..].Split(' ')[0];
        Assert.True(int.TryParse(word, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n), $"'{line}': its number is unparseable");
        return n;
    }

    private static readonly LookShare Huge = new([1_000_000, 1_000_000, 1_000_000], [1_000_000, 1_000_000, 1_000_000], [1_000_000, 1_000_000, 1_000_000]);

    [Fact]
    public void ReportPrintsEveryStepItWouldTakeAndEnforceTakesThem()
    {
        // W9 (request W9-2 item 2): the degrade ladder steps RELIEF, and the dressed slab's rivets and rolls paint since
        // W9; on their relief form (DetailFixture.ReliefLib) the ladder has something to step.
        var Lib = DetailFixture.ReliefLib.Value;
        var host = DressedSlab();
        var free = LookAssembler.Arbitrate([host], Huge, Lib, DetailBudgets.Report);
        foreach (var l in free.Lines) _out.WriteLine(l);
        var relief0 = Number(free.Lines, "[peoplebudget] details LOD0 relief");
        var sil0 = Number(free.Lines, "[peoplebudget] details LOD0 sil");
        // The independent recount: every instance at its LOD0 depth times its row's per-instance estimate and units.
        var asWritten = DetailBuilder.Build(host.Host, host.Calls, Lib, null);
        int r = 0, s = 0;
        foreach (var i in asWritten.Instances)
        {
            var cell = i.Ladder[2];
            var per = Lib.Modules[i.Module].Budget.Lod0 * Math.Max(1, i.Units);
            if (cell.Contains("sil")) s += per;
            else if (cell.Contains("relief") || cell.Contains("crease")) r += per;
        }
        Assert.Equal(r, relief0);
        Assert.Equal(s, sil0);
        Assert.False(free.Applied);
        Assert.Empty(free.DetailLost);

        // A share 2,000 LOD0 vertices short of the dressed slab's relief: the ladder runs.
        var tight = new LookShare([9500, 3000, 1150], [relief0 - 2000, 1_000_000, 1_000_000], [sil0, 1_000_000, 1_000_000]);
        var report = LookAssembler.Arbitrate([host], tight, Lib, DetailBudgets.Report);
        foreach (var l in report.Lines) _out.WriteLine("report: " + l);
        Assert.False(report.Applied);
        Assert.Contains(report.Lines, l => l.StartsWith("[details] would degrade ", StringComparison.Ordinal) && l.EndsWith("(report: not applied)", StringComparison.Ordinal));
        Assert.DoesNotContain(report.Lines, l => l.StartsWith("[details] degraded ", StringComparison.Ordinal));
        Assert.Equal(asWritten.Vertices, report.Outs[0].Vertices);   // nothing applied: the ladder as written
        Assert.Empty(report.DetailLost);
        Assert.False(report.Fails(DetailBudgets.Report));

        var enforce = LookAssembler.Arbitrate([host], tight, Lib, DetailBudgets.Enforce);
        foreach (var l in enforce.Lines) _out.WriteLine("enforce: " + l);
        Assert.True(enforce.Applied);
        var steps = enforce.Lines.Where(l => l.StartsWith("[details] degraded ", StringComparison.Ordinal)).ToList();
        Assert.Equal(report.Lines.Count(l => l.StartsWith("[details] would degrade ", StringComparison.Ordinal)), steps.Count);
        Assert.True(enforce.Outs[0].Vertices.Lod0 < asWritten.Vertices.Lod0);
        Assert.Empty(enforce.DetailLost);   // no SIL stepped down, the cusp bracket still drawn
        _out.WriteLine($"mode in force: {Mode}");
    }

    [Fact]
    public void ALookStillOverPrintsItsOverGateAndIsRedOnlyUnderEnforce()
    {
        // W9 (request W9-2 item 2): the degrade ladder steps RELIEF, and the dressed slab's rivets and rolls paint since
        // W9; on their relief form (DetailFixture.ReliefLib) the ladder has something to step.
        var Lib = DetailFixture.ReliefLib.Value;
        var host = DressedSlab();
        var free = LookAssembler.Arbitrate([host], Huge, Lib, DetailBudgets.Report);
        var sil0 = Number(free.Lines, "[peoplebudget] details LOD0 sil");
        var hopeless = new LookShare([9500, 3000, 1150], [1, 1, 1], [sil0, 1_000_000, 1_000_000]);
        foreach (var mode in DetailBudgets.Modes)
        {
            var a = LookAssembler.Arbitrate([host], hopeless, Lib, mode);
            var over = Assert.Single(a.Lines, l => l.StartsWith("[peoplebudget] details LOD0 after-ladder ", StringComparison.Ordinal));
            _out.WriteLine($"{mode}: {over}");
            Assert.EndsWith("over-target over-gate", over);
            Assert.True(a.OverGate);
            Assert.Empty(a.DetailLost);
            Assert.Equal(mode == DetailBudgets.Enforce, a.Fails(mode));
        }
    }

    [Fact]
    public void ASilOverflowPrintsTheToysTypedCount()
    {
        // A toy whose SIL alone overflows: a comb crest (SIL at every level, spec 3.7.5's crest row) on the slab's three
        // edges. SIL never steps, so the overflow is printed at the toy's own count: 3 combs x the crest row's 101 at
        // LOD0 (47 at LOD1 and LOD2): 303 against a share of 100. Red only under enforce; never a detail lost.
        var host = DetailFixture.Host(Slab, 4);
        var combs = new[] { "edge.lower", "edge.lead.0", "edge.lead.1" }.Select(e => DetailFixture.Call(Slab, "crest", "comb", e)).ToList();
        var toy = new LookAssembler.DetailHost(host, combs, combs);
        var share = new LookShare([9500, 3000, 1150], [3000, 500, 0], [100, 100, 100]);
        var a = LookAssembler.Arbitrate([toy], share, Lib, DetailBudgets.Report);
        foreach (var l in a.Lines) _out.WriteLine(l);
        var built = DetailBuilder.Build(host, combs, Lib, null);
        Assert.Equal(3, built.Instances.Count(i => i.Module == "crest"));
        Assert.Equal(3 * Lib.Modules["crest"].Budget.Lod0, Number(a.Lines, "[peoplebudget] details LOD0 sil"));
        Assert.Equal(303, Number(a.Lines, "[peoplebudget] details LOD0 sil"));
        Assert.Equal(141, Number(a.Lines, "[peoplebudget] details LOD1 sil"));
        Assert.EndsWith("over-gate", Assert.Single(a.Lines, l => l.StartsWith("[peoplebudget] details LOD0 sil ", StringComparison.Ordinal)));
        Assert.True(a.OverGate);
        Assert.Empty(a.DetailLost);
        Assert.False(a.Fails(DetailBudgets.Report));
        Assert.True(LookAssembler.Arbitrate([toy], share, Lib, DetailBudgets.Enforce).Fails(DetailBudgets.Enforce));
    }

    [Fact]
    public void ABracketNeverCountsAgainstItsCapAndDroppingOneIsRed()
    {
        var host = DressedSlab();
        var a = LookAssembler.Arbitrate([host], Huge, Lib, DetailBudgets.Report);
        var cap = Assert.Single(a.Lines, l => l.StartsWith("[peoplebudget] lookCap edgeProfile ", StringComparison.Ordinal));
        _out.WriteLine(cap);
        Assert.Equal("[peoplebudget] lookCap edgeProfile 0 cap=" + Lib.Modules["edgeProfile"].Budget.LookCap + " brackets=1 (never capped)", cap);
        var brackets = LookAssembler.BracketInstances(host, Lib);
        Assert.Single(brackets);
        Assert.Empty(LookAssembler.BracketsKept(brackets, a.Outs[0]));
        // The fixture "cap met by dropping the toy's cusp bracket" (T52, review 2b): the same host drawn without its
        // bracket call is a detail lost, red in either mode.
        var dropped = DetailBuilder.Build(host.Host, host.Calls.Where(c => !host.Brackets.Contains(c)).ToList(), Lib, null);
        var lost = LookAssembler.BracketsKept(brackets, dropped);
        foreach (var l in lost) _out.WriteLine(l);
        Assert.Single(lost);
        Assert.Contains("is missing", lost[0], StringComparison.Ordinal);
        // The kit's own placements are counted against their caps (report-only lines).
        Assert.Contains(a.Lines, l => l.StartsWith("[peoplebudget] lookCap rivet ", StringComparison.Ordinal) && l.Contains(" brackets=0 ", StringComparison.Ordinal));
    }

    /// <summary>
    /// Spec 13.1's SIL share, re-sized from AR1a's SignatureBudget (review 2b, RV4R2-51): the T4 bracket and signature
    /// cost on the heaviest outfit of every slot (the toy head-to-toe heavy figure until the shipped outfit files exist),
    /// per level, rounded up to the next 100, with the shells' share giving the difference at an equal total. Typed here
    /// from the measurement (the numbers below are SignatureBudget's on the shipped library over the toy figure); the
    /// file's share (gear-layers.json budgets.lookShare.sil, AR1a's and the data slot's file) is printed against it, a
    /// flag only (D187).
    /// </summary>
    [Fact]
    public void TheSilShareIsTypedFromTheSignatureBudget()
    {
        var catalog = LayeredLooks.Catalog();
        var cfg = catalog.Config;
        var figure = cfg.Outfits.Values.SelectMany(o => o.Where(kv => kv.Key == "heavy").Select(kv => (kv.Value, "heavy"))).ToList();
        Assert.Equal(5, figure.Count);   // chest, helmet, gauntlets, leggings, boots
        var lines = GearLayersLint.SignatureBudget(cfg, LayeredLooks.Details.Value, figure);
        foreach (var l in lines.Where(l => l.StartsWith("[signature] figure", StringComparison.Ordinal))) _out.WriteLine(l);
        var t4 = Assert.Single(lines, l => l.StartsWith("[signature] figure T4 total ", StringComparison.Ordinal));
        var sil = t4.Split(" sil=")[1].Split(' ')[0].Split('/').Select(x => int.Parse(x, CultureInfo.InvariantCulture)).ToArray();
        var typed = sil.Select(v => (v + 99) / 100 * 100).ToArray();
        var file = (cfg.Budgets ?? LayerBudgets.Defaults).LookShare;
        _out.WriteLine($"SignatureBudget T4 sil per level {string.Join("/", sil)}: the SIL share re-sized {string.Join("/", typed)}");
        for (var l = 0; l < 3; l++)
        {
            var total = file.Shells[l] + file.Sil[l];
            var (line, _, over) = LookAssembler.BudgetLine($"[peoplebudget] silShare LOD{l} measured-bracket", sil[l], file.Sil[l], file.Sil[l]);
            _out.WriteLine($"{line} (re-sized share {typed[l]}, shells {total - typed[l]} at the equal total {total})");
            if (Mode == DetailBudgets.Enforce) Assert.False(over, line);
        }
        Assert.Equal(TypedSilShare, typed);
    }

    /// <summary>
    /// The SIL share typed from SignatureBudget's T4 figure total (see <see cref="TheSilShareIsTypedFromTheSignatureBudget"/>):
    /// 22,527 / 9,341 / 9,341 placed bracket and signature vertices on the toy heavy head to toe (an UPPER estimate:
    /// exposure ignored), rounded up to 22,600 / 9,400 / 9,400. A FLAG FOR THE OWNER (spec 3.7.7's third lever): the
    /// shells' share cannot give the difference at an equal total (the whole look's LOD0 budget is 14,000, the file's SIL
    /// share 1,500), so neither a cheaper instance nor the shells' share closes it; it is a total re-set at CP1 or GA, on
    /// SC-AR3's measured count of the real heavy figure, never a bracket removed (D187: printed, not cut).
    /// </summary>
    private static readonly int[] TypedSilShare = [22600, 9400, 9400];

    // ---- T101's look half (D176, N16, N19) ---------------------------------------------------------------------------

    /// <summary>
    /// The toy head-to-toe figure's surfaces as the layered builder writes them (AssetField, review 2b: ONE full-chart
    /// field record per drawing, InkRegions.FieldEverywhere): every worn asset of the five heavy outfits at T4 asks for its
    /// stratum's surface pattern at its tier (the library's surface ladder), so equal drawings on different pieces merge.
    /// </summary>
    private static List<InkRegion> FigureFields(int tier)
    {
        var catalog = LayeredLooks.Catalog();
        var lib = LayeredLooks.Details.Value;
        var pieces = LayeredLooks.Finished(catalog, ("chestplate", "heavy", tier), ("helmet", "heavy", tier), ("gauntlets", "heavy", tier),
                                           ("leggings", "heavy", tier), ("boots", "heavy", tier));
        var look = pieces.First(p => p.Source is not null).Source!.Look!;
        var wanted = new List<InkRegion>();
        foreach (var inst in look.Layers)
        {
            var family = inst.Stratum == "mail" ? "mail" : lib.ByMaterial.GetValueOrDefault(inst.Material);
            if (family is null || !lib.Surfaces.TryGetValue(family, out var ladder) || ladder.Count < tier) continue;
            var pattern = ladder[tier - 1];
            if (pattern == "plain" || !lib.Patterns.TryGetValue(pattern, out var row) || GearGrammar.IndexOf(GearGrammar.FieldPatterns, pattern) < 0) continue;
            wanted.Add(InkRegions.FieldEverywhere(pattern, "ink.mid", (float)row.Period, (float)row.Contrast));
        }
        return wanted;
    }

    [Fact]
    public void TheInkTableKeepsEveryFieldRecordOfTheToyFigure()
    {
        foreach (var tier in new[] { 3, 4 })
        {
            var fields = FigureFields(tier);
            Assert.NotEmpty(fields);
            var report = LookAssembler.InkTable(fields, InkRegions.MaxRecords, "0");
            _out.WriteLine(report.Line($"toy figure T{tier}"));
            Assert.Equal(fields.Distinct().Count(), report.FieldDrawings);
            Assert.Equal(report.FieldDrawings, report.Records);   // one record per drawing: equal drawings merged
            Assert.Empty(report.LostFields);
            Assert.False(report.Fails);
        }
    }

    [Fact]
    public void JFsTruncationAndANeededOrnamentStepAreRed()
    {
        // JF's truncation restored as a fixture (T101, review 2b): the table kept the first records in wanted order and
        // pointed every later one at no record, so a figure whose ornaments came first lost the boots' surface.
        var fields = FigureFields(4);
        // Ornament FIELDS of one drawing (a rope diaper over a span each): over the cap they step to bands and merge, so the
        // table fits only by stepping ornament - the look N19 calls a layout failure.
        var ornaments = Enumerable.Range(0, InkRegions.MaxRecords).Select(i =>
            new InkRegion(i * 0.01f, i * 0.01f + 0.005f, 0f, 1f, "field", "rope", "ink.dark", 0.01f, 0.4f, 0f)).ToList();
        var wanted = ornaments.Concat(fields).ToList();
        LookAssembler.InkTableBuilder jf = (w, cap) =>
        {
            var table = w.Distinct().Take(cap).ToList();
            var map = w.Select(r => table.IndexOf(r)).ToArray();
            return (table, 0, false, map);
        };
        var truncated = LookAssembler.InkTable(wanted, InkRegions.MaxRecords, "0", jf);
        _out.WriteLine(truncated.Line("JF's truncation"));
        Assert.NotEmpty(truncated.LostFields);
        Assert.True(truncated.Fails);

        // The shipped builder keeps every field (they come first), and the ornaments it must step make the look red: a
        // look whose table would need an ornament step is a layout failure (N19), never a silent step.
        var shipped = LookAssembler.InkTable(wanted, InkRegions.MaxRecords, "0");
        _out.WriteLine(shipped.Line("the same records, shipped builder"));
        Assert.Empty(shipped.LostFields);
        Assert.True(shipped.Steps > 0);
        Assert.False(shipped.Over);
        Assert.True(shipped.Fails);

        // And with room for every record, nothing steps and the look is green.
        var room = LookAssembler.InkTable(ornaments.Take(InkRegions.MaxRecords - fields.Distinct().Count()).Concat(fields).ToList(), InkRegions.MaxRecords, "0");
        _out.WriteLine(room.Line("ornaments that fit"));
        Assert.False(room.Fails);
    }

    // ---- the look's shares at assembly (spec 13.1) ---------------------------------------------------------------------

    [Fact]
    public void TheSharesCountEveryKeptVertexOnce()
    {
        var asm = LayeredLooks.Assembler();
        var bm = LayeredLooks.Base(asm, levelH: false, 0);
        var cuirass = LayeredLooks.Finished(LayeredLooks.Catalog(), ("chestplate", "heavy", 3)).Single(p => p.Source?.Instance.AssetId == "rigid.cuirass");
        var recipe = LayeredLooks.StandIn("plate.ridge");
        var plate = asm.MeshLayered(cuirass, recipe, false, lods: [0]);
        var topo = plate.TopologyOf("0")!;
        // Every DETAIL part of the stand-in described as SIL (a fixture builder's description), so the split is visible.
        var detailIds = Enumerable.Range(topo.MassVertexCount, plate.Lod(0).Positions.Length - topo.MassVertexCount)
                                  .Select(v => recipe.Parts[topo.VertexPart[v]].Id).Distinct().ToList();
        var sil = new DetailPartShare("crest", [["sil"], ["sil"], ["sil"], ["sil"], ["sil"]], true);
        var described = asm.MeshLayered(cuirass, LayeredLooks.StandIn("plate.ridge"), false,
                                        new LayeredPieceInfo { DetailParts = detailIds.ToDictionary(id => id, _ => sil, StringComparer.Ordinal) }, [0]);
        var look = LayeredLooks.Look([cuirass]);
        foreach (var (mesh, name) in new[] { (plate, "undescribed"), (described, "described SIL") })
        {
            var c = asm.CountShares(look, bm, [mesh], "0");
            var a = asm.Assemble(look, bm, [mesh], 0, out _, out var src);
            _out.WriteLine($"{name}: shells {c.Shells} relief {c.Relief} sil {c.Sil} body {c.Body} legacy {c.Legacy} of {a.Positions.Length}");
            Assert.Equal(a.Positions.Length, c.Total);
            Assert.Equal(src.Mesh.Count(m => m < 0), c.Body);
            Assert.Equal(Enumerable.Range(0, src.Mesh.Length).Count(o => src.Mesh[o] == 0 && src.Vertex[o] < topo.MassVertexCount), c.Shells);
            var detail = Enumerable.Range(0, src.Mesh.Length).Count(o => src.Mesh[o] == 0 && src.Vertex[o] >= topo.MassVertexCount);
            Assert.Equal(detail, name == "undescribed" ? c.Relief : c.Sil);
            foreach (var (line, _) in asm.ShareReport(look, [c])) _out.WriteLine(line);
            Assert.Equal(3, asm.ShareReport(look, [c]).Count);
            Assert.Contains(asm.ShareReport(look, [c]), x => x.Line.Contains($" LOD0 shells {c.Shells} target=9500 gate=9500", StringComparison.Ordinal));
        }
    }

    // ---- the integration half (Armor=Gate; SC-AR2 runs it on AR2a's forms) ------------------------------------------

    /// <summary>
    /// T101's look half on the REAL toy head-to-toe figure at T4 (Armor=Gate: the layer builder is AR2a's, reached by name
    /// through its LayeredBench): every asset's own INK records from the Foundation's detail builder on its published
    /// field, gathered in look order; the table keeps every field record at InkRegions.MaxRecords and needs no ornament
    /// step, or the case is red (N19: widen the table at FW5, or ask the owner with these numbers).
    /// </summary>
    [Fact]
    [Trait(ArmorTestGates.Trait, ArmorTestGates.Gate)]
    public void TheToyFiguresRealRecordsFitTheTable()
    {
        var bench = typeof(ArmorBudgetTests).Assembly.GetType("Game1.Visual.Tests.LayeredBench")
                    ?? throw new InvalidOperationException("AR2a's LayeredBench is not in this build; this Armor=Gate case runs at SC-AR2");
        var build = bench.GetMethod("Build", BindingFlags.Public | BindingFlags.Static)!;
        var catalog = LayeredLooks.Catalog();
        var lib = LayeredLooks.Details.Value;
        var kit = PeopleShipped.Kit.Value;
        var body = new LayerBody(KitCatalog.Planoman, LayeredLooks.Build, "round");
        var pieces = LayeredLooks.Finished(catalog, ("chestplate", "heavy", 4), ("helmet", "heavy", 4), ("gauntlets", "heavy", 4),
                                           ("leggings", "heavy", 4), ("boots", "heavy", 4));
        var look = pieces.First(p => p.Source is not null).Source!.Look!;
        var wanted = new List<InkRegion>();
        foreach (var p in pieces.Where(p => p.Source is not null))
        {
            var inst = p.Source!.Instance;
            // Request W0-1: read the asset's INK records through the one chain (LayeredMeshing.BuildAsset, row W0),
            // not a second, hand-rolled DetailBuilder.Build call with its own family rule and keep-outs. The bench's
            // own placement (the same one it just built the asset at) is reused by reflection, as Field and Seat were
            // read before this fix; BuildAsset itself needs no reflection (it is shipped runtime, not test-only).
            var built = build.Invoke(null, [look, inst, catalog, null, null])!;
            var placement = (LayerPlacement)built.GetType().GetProperty("Placement")!.GetValue(built)!;
            var asset = LayeredMeshing.BuildAsset(inst, placement, body, kit, catalog, lib);
            wanted.AddRange(asset.Own.Ink);
        }
        var report = LookAssembler.InkTable(wanted, InkRegions.MaxRecords, "0");
        _out.WriteLine(report.Line("toy head-to-toe heavy T4 (real records)"));
        Assert.Empty(report.LostFields);
        Assert.False(report.Fails, report.Line("toy figure") + ": the table would need an ornament step (N19: widen it at FW5)");
    }
}
