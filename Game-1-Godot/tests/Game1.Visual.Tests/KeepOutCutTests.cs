using System.Globalization;
using System.Text;
using Game1.Core.Looks;
using Game1.Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// W3, THE COVERAGE CUT READS THE RACE FEATURES (PLAN review4 row W3; request K1-1, routed to W3 on 2026-11-19). K1 made a
/// keep-out's target resolve to cells when it names a race feature (AssetField.KeepOutCells: the Versyn crest and trailers,
/// the talon family), and the DETAIL home took it; the coverage CUT (LayerKeepOuts.Trim, shared by LayerBuilder's fans and
/// AssetField's published edges) still compiled every target as coverage and skipped the rest, so no shell, patch or band
/// was cut at a feature. Now both homes read the one resolver.
/// <para>The gates, fixed before anything was measured (checkpoints/people/S2.W3/PROGRESS.md):
/// (1) on the Versyn with the shipped fit, over every layered asset of the toy outfits (heavy on all five slots, robes on
/// the chest and head) at T1 and T3, the cut through the resolver removes coverage on at least one asset, and the
/// coverage-grammar overload (the old home) removes none for the same feature keep-outs: the clause can fail;
/// (2) a keep-out written as a COVERAGE selector cuts exactly the same cells through both overloads (the resolver compiles
/// a selector as coverage does): equal cell lists on the hauberk's sleeve for every mode;
/// (3) no asset part loses more than 15% of its covered samples to the feature keep-outs (a band, not a target: a cut
/// past it means a mode reaches far beyond its feature, and the row reports it with a picture instead of shipping it).</para>
/// </summary>
public class KeepOutCutTests
{
    private readonly ITestOutputHelper _out;

    public KeepOutCutTests(ITestOutputHelper output) => _out = output;

    private const string People = "versyn";

    /// <summary>Gate (3)'s band, fixed before measuring.</summary>
    private const double MaxLoss = 0.15;

    private static string F(double v) => v.ToString("0.000", CultureInfo.InvariantCulture);

    private static readonly (string Slot, string Outfit)[] Outfits =
        [("chestplate", "heavy"), ("chestplate", "robes"), ("helmet", "heavy"), ("helmet", "robes"), ("gauntlets", "heavy"),
         ("leggings", "heavy"), ("boots", "heavy")];

    /// <summary>The bench catalog over the toy outfits with the shipped Versyn fit.</summary>
    private static GearLayersCatalog Shipped()
        => LayeredBench.Catalog(new Dictionary<string, string> { ["toy"] = File.ReadAllText(LayeredBench.ToyOutfits) },
                                new Dictionary<string, string> { [People] = File.ReadAllText(Path.Combine(Env.Root, "Definitions.JSON", "gear-fit-versyn.json")) });

    /// <summary>How many samples of a part's (s, theta) grid the cells hold: s every 0.01, theta every 5 degrees.</summary>
    private static int Samples(IReadOnlyList<CoverCell> cells, string part)
    {
        var n = 0;
        for (var i = 0; i <= 100; i++)
            for (var j = 0; j < 72; j++)
                if (LayerCoverage.Contains(cells, part, i / 100.0, j * 5.0)) n++;
        return n;
    }

    [Fact]
    public void TheCoverageCutReadsTheRaceFeatures()
    {
        var kit = PeopleShipped.Kit.Value;
        var c = Shipped();
        var fit = c.Config.Fit[People];
        var ctx = PeopleShipped.Context.Value.WithPaths(GearPathMode.Layered, HeldPathMode.Legacy, LayeredBench.Details.Value, c);
        var head = RaceTree.HeadsOf(kit.Catalog, People)[0];
        var geo = LayerGeometry.Base(kit, People, "standard", head);
        var canon = LayerGeometry.Canon(kit, People, "standard", head);
        var sb = new StringBuilder("[w3cut] the Versyn's coverage cut, coverage grammar alone -> the one resolver (shipped fit)\n");
        int cutAssets = 0, oldCuts = 0;
        var over = new List<string>();
        foreach (var tier in new[] { 1, 3 })
            foreach (var (slot, outfit) in Outfits)
            {
                var o = GearLayers.Compose(LayeredBench.Preview(slot, outfit, tier, "steel"), slot, outfit, tier, -1, "steel", People, ctx);
                var look = GearLayers.Resolve(new[] { o }, c.Config);
                foreach (var inst in look.Layers.Where(i => i.Kind != GearLayers.PlaceholderKind))
                {
                    var cut = false;
                    foreach (var part in inst.Cover.Select(x => x.Part).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal))
                    {
                        if (!geo.Parts.TryGetValue(part, out var def) || def is not LoftDef) continue;
                        var cells = LayerGeometry.OnPart(geo, inst.Cover.Where(x => x.Part == part));
                        var before = Samples(cells, part);
                        if (before == 0) continue;
                        var old = Samples(LayerKeepOuts.Trim(inst, part, cells, fit, c.Config, geo, canon, []), part);
                        var now = Samples(LayerKeepOuts.Trim(inst, part, cells, fit, c.Config, geo, canon, [], kit, People), part);
                        if (old < before) oldCuts++;
                        if (now == before) continue;
                        cut = true;
                        var loss = (before - now) / (double)before;
                        sb.Append($"  T{tier} {slot}.{outfit} {inst.AssetId} ({inst.Stratum}) on {part}: {before} samples, coverage grammar {old}, resolver {now}; loss {F(loss)}");
                        // Which rule takes it: each keep-out alone, with its target's cell span on this part (the reading a
                        // reviewer needs to tell a mode that reaches past its feature from a feature that is that big).
                        foreach (var k in fit.KeepOuts)
                        {
                            var one = fit with { KeepOuts = [k] };
                            var alone = Samples(LayerKeepOuts.Trim(inst, part, cells, one, c.Config, geo, canon, [], kit, People), part);
                            if (alone == before) continue;
                            var t = AssetField.KeepOutCells(k.Of, c.Config, kit, People, geo, canon, out _).Where(x => x.Part == part).ToList();
                            var span = t.Count == 0 ? "-" : $"s {F(t.Min(x => x.S0))}-{F(t.Max(x => x.S1))}";
                            sb.Append($" [{k.Of} {k.Mode}: -{F((before - alone) / (double)before)}, {t.Count} cells {span}]");
                        }
                        sb.Append('\n');
                        if (loss > MaxLoss) over.Add($"T{tier} {inst.AssetId} on {part}: loss {F(loss)}");
                    }
                    if (cut) cutAssets++;
                }
            }
        sb.Append($"  assets cut by a race feature: {cutAssets}; part cuts through the coverage grammar alone: {oldCuts}; parts over the {F(MaxLoss)} band: {over.Count}\n");
        _out.WriteLine(sb.ToString());
        Assert.True(cutAssets > 0, "the resolver cut no asset at the crest, the trailers or the talons\n" + sb);
        Assert.Equal(0, oldCuts);
        Assert.True(over.Count == 0, "a feature keep-out cut more than its band:\n" + string.Join("\n", over) + "\n" + sb);
    }

    [Fact]
    public void ACoverageSelectorCutsTheSameThroughBothOverloads()
    {
        var kit = PeopleShipped.Kit.Value;
        var geo = LayerGeometry.Base(kit, "planoman", "standard", "round");
        var canon = LayerGeometry.Canon(kit, "planoman", "standard", "round");
        var cfg = LayeredBench.Toy.Config;
        var sleeve = LayeredBench.HeavyLook(2).ByPiece("chestplate.heavy.mail.hauberk")!;
        var cells = sleeve.Cover.Where(c => c.Part == "arm.R").ToList();
        foreach (var mode in new[] { "trim", "slit", "stop", "ring", "yield" })
        {
            var fit = new RaceLayerFit("planoman", new Dictionary<string, string>(), [], null, new Dictionary<string, IdiomDress>(),
                                       [new FitKeepOut("part:arm.R:0.10-0.15@80..100", 0.0, mode, null, null)], "whole", [], [],
                                       new Dictionary<string, string>(), new Dictionary<string, string>(),
                                       new Dictionary<string, IReadOnlyDictionary<string, OutfitRow>>(), "");
            var a = LayerKeepOuts.Trim(sleeve, "arm.R", cells, fit, cfg, geo, canon, []);
            var b = LayerKeepOuts.Trim(sleeve, "arm.R", cells, fit, cfg, geo, canon, [], kit, "planoman");
            _out.WriteLine($"[w3cut] selector, mode {mode}: {a.Count} cells by the coverage grammar, {b.Count} by the resolver");
            Assert.Equal(a, b);
        }
    }
}
