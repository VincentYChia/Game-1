using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// A3 (PLAN_DELTA LANE-A's "From W8" clause, "tier is quality, not bulk"): the T3/T4 waist stands no wider than T1's
/// (today 9.6% wider) and the mail skirt keeps its T1 hang (0.24, today 0.28) unless a row asks for more.
/// <para>N-S2-38 (review2/NOTES.md, 2026-12-08 00:50): three prior passes searched for a measurement oracle by
/// filename keyword ("waist", EnvelopeTests.cs/EnvelopeEstimateTests.cs) and found none, but none of them checked
/// what the row's OWN owned test files already build and measure. There is nothing to invent: the waist row below
/// composes <see cref="WeightLadderTests.Widths"/>'s own "waist" key (added by this same request, in that owned
/// file -- the method was already measuring the hip/shoulder/chest lines the same way; "waist" was the one line
/// missing). The skirt row builds the SAME piece LayeredBench and LookAssembler build everywhere else
/// (LayeredLooks.Finished -> LayeredBench.Build -> BodyMesher.Build -> CpuSkin.Apply, the identical chain
/// WeightLadderTests.Widths already runs) and reads its own posed mesh's vertical extent directly -- the panel's
/// actual drawn length, not the "length" JSON literal, so a tier-scaled input upstream of that literal (the hinge
/// push, the stack the hang clears) would still be caught here even though it never touches the literal itself.</para>
/// <para>THIS IS A GATE, NOT A GUESS: both rows ASSERT the PLAN_DELTA rule (T3/T4 no wider / no longer than T1) and
/// print today's numbers beside it. A genuinely later row's "a row asks for more" escape clause is for THAT row to
/// claim with its own recorded reason, never for this gate to wave through silently -- so a red here is reported as
/// red, with the measured numbers, rather than loosened to match whatever the build currently does.</para>
/// </summary>
public class A3TierParityTests
{
    private readonly ITestOutputHelper _out;

    public A3TierParityTests(ITestOutputHelper output) => _out = output;

    /// <summary>A3's first clause: the toy heavy outfit's waist half-width at T3 and T4 stands no wider than T1's
    /// (today 9.6% wider, PLAN_DELTA's own figure). A small (1e-6) tolerance only, since this is a tier-ordering rule,
    /// not a target band -- any measured growth is the defect, however small.</summary>
    [Fact]
    public void TheWaistStandsNoWiderAtT3OrT4ThanT1()
    {
        var catalog = LayeredBench.Toy;
        var t1 = WeightLadderTests.Widths(catalog, "chestplate", "heavy", 1)["waist"];
        _out.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"waist half-width: T1 {t1:0.0000}"));
        foreach (var tier in new[] { 3, 4 })
        {
            var w = WeightLadderTests.Widths(catalog, "chestplate", "heavy", tier)["waist"];
            var pct = (w / t1 - 1) * 100;
            _out.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"waist half-width: T{tier} {w:0.0000}  ({(pct >= 0 ? "+" : "")}{pct:0.0}% vs T1)"));
            Assert.True(w <= t1 + 1e-6,
                $"T{tier}'s waist ({w:0.0000}) stands {pct:0.0}% wider than T1's ({t1:0.0000}): tier is adding bulk, not quality (A3)");
        }
    }

    /// <summary>A3's second clause: the mail skirt's own built vertical extent stays at T1's length at T3 and T4
    /// (today 0.28 against a 0.24 literal and T1 build). A 0.004-tile tolerance (the builder's own minimum thickness
    /// floor elsewhere in this file's family, LayerBuilder.Hang's <c>Math.Max(thick, 0.004)</c>) absorbs mesh-edge
    /// rounding without masking a real, PLAN_DELTA-sized (0.04 tile) regression.</summary>
    [Fact]
    public void TheMailSkirtKeepsItsT1Hang()
    {
        var t1 = SkirtHang(1);
        _out.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"mail.skirt hang: T1 {t1:0.0000} (literal 0.24)"));
        foreach (var tier in new[] { 3, 4 })
        {
            var h = SkirtHang(tier);
            var d = h - t1;
            _out.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"mail.skirt hang: T{tier} {h:0.0000}  ({(d >= 0 ? "+" : "")}{d:0.0000} tiles vs T1)"));
            Assert.True(h <= t1 + 0.004,
                $"T{tier}'s mail.skirt hang ({h:0.0000}) stands longer than T1's ({t1:0.0000}) with no row recording a reason (A3)");
        }
    }

    /// <summary>The mail.skirt piece's own built vertical extent (its posed mesh's top Y minus bottom Y, tiles): the
    /// panel as the mesher actually draws it, through the same chain <see cref="WeightLadderTests.Widths"/> runs for
    /// every other slot (LayeredLooks.Finished -&gt; LayeredBench.Build -&gt; BodyMesher.Build -&gt; CpuSkin.Apply),
    /// isolated to the one piece by its LayerInstance.AssetId rather than merged into the outfit's combined mesh.</summary>
    private static double SkirtHang(int step)
    {
        var catalog = LayeredBench.Toy;
        var world = PeopleWorld.Shipped.Value;
        var cfg = PeopleShipped.Config.Value;
        var par = new ParallelOptions { MaxDegreeOfParallelism = 4 };
        var body = LayeredBench.Body;
        var pose = world.Rest(body.Race, body.Build, body.Head, (float)PlayerLook.DefaultSplayDeg, 0f, 0f, 0f);
        var finished = LayeredLooks.Finished(catalog, ("chestplate", "heavy", step));
        var piece = finished.FirstOrDefault(p => p.Source?.Instance.AssetId == "mail.skirt");
        Assert.True(piece is not null, $"T{step}: the toy heavy outfit built no mail.skirt piece to measure (A3's own fixture moved under it)");
        var place = LayerPlacement.Parse(piece!.Param, out var error) ?? throw new InvalidOperationException($"mail.skirt: {error}");
        var built = LayeredBench.Build(piece.Source!.Look!, piece.Source.Instance, catalog, place);
        var ys = built.Pieces.Select(r => BodyMesher.Build(r.Recipe, cfg, 0, par, out _))
                              .SelectMany(a => CpuSkin.Apply(a, pose.Skin).P)
                              .Select(v => (double)v.Y).ToList();
        Assert.True(ys.Count > 0, $"T{step}: mail.skirt drew no vertex to measure");
        return ys.Max() - ys.Min();
    }
}
