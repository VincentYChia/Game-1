using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// PLAN review4 row W12's new gate: "the conformal step floor" (checkpoint P1-1's own gate (2): "on every vertex
/// covered twice, the outer t minus the inner t is at least the step floor" - <c>GearLayersConfig.Layering.DeltaMin</c>,
/// D117's own floor every stratum's delta range is checked against at load). W1's own battery
/// (<see cref="ConformalLayerTests.Gates"/>, gate (2)) measures this exactly, through the conformal emitter itself,
/// across all five races and every LOD, but only under the W1_GATES env var (16-20 minutes a run, request
/// S2.LANE-A-fix-2 found it genuinely red there on the SHIPPED kit at the thin values, 789-4037 doubly-covered
/// vertices a race). This file keeps the SAME invariant as a cheap, always-on regression on the TOY fixture, read
/// through the built mesh fields every sibling file in this directory already uses (never the conformal emitter's
/// own internals, which are W1's file to own): two layers that stack over the same footprint - the toy heavy
/// chest's rigid cuirass, outermost, over its soft arming coat, both covering the whole torso - must stand at
/// least DeltaMin apart wherever both are present, or the step is invisible and the two layers read as one.
/// </summary>
public class ConformalStepFloorTests
{
    private readonly ITestOutputHelper _out;

    public ConformalStepFloorTests(ITestOutputHelper output) => _out = output;

    private static readonly Lazy<LayeredScene> Heavy3 = new(() => new LayeredScene(LayeredBench.HeavyLook(3), LayeredBench.Toy));

    /// <summary>The footprint two stacked layers share: every 0.02 of canonical s and 15 degrees of theta inside
    /// BOTH layers' coverage on a loft part (the same sampling this directory's other new files read).</summary>
    private static List<(string Part, double S, double Theta)> SharedFootprint(LayerInstance outer, LayerInstance inner)
    {
        var list = new List<(string, double, double)>();
        var geo = LayerGeometry.Base(PeopleShipped.Kit.Value, LayeredBench.Body.Race, LayeredBench.Body.Build, LayeredBench.Body.Head);
        var parts = outer.Cover.Select(c => c.Part).Intersect(inner.Cover.Select(c => c.Part), StringComparer.Ordinal).Distinct(StringComparer.Ordinal);
        foreach (var part in parts)
        {
            if (!geo.Parts.TryGetValue(part, out var def) || def is not LoftDef) continue;
            for (var s = 0.01; s < 1; s += 0.02)
                for (var th = 0.0; th < 360; th += 15)
                    if (LayerCoverage.Contains(outer.Cover, part, s, th) && LayerCoverage.Contains(inner.Cover, part, s, th))
                        list.Add((part, s, th));
        }
        return list;
    }

    private static List<double> Stand(Func<Vector3, float> under, Func<Vector3, float> asset, IEnumerable<(string Part, double S, double Theta)> pts)
    {
        var list = new List<double>();
        foreach (var (part, s, th) in pts)
        {
            var (o, d) = LayeredBench.Axis(part, s, th);
            var a = LayeredBench.Ray(asset, o, d, 0.45, 0.002).Outer;
            var u = LayeredBench.Ray(under, o, d, 0.45, 0.002).Outer;
            if (double.IsFinite(a) && double.IsFinite(u)) list.Add(a - u);
        }
        return list;
    }

    [Fact]
    public void TheCuirassStepsOverTheArmingCoatByAtLeastTheFloor()
    {
        var scene = Heavy3.Value;
        var cuirass = scene.Layer("chestplate.heavy.rigid.cuirass");
        var arming = scene.Layer("chestplate.heavy.soft.arming");
        var floor = scene.Catalog.Config.Layering.DeltaMin;
        var pts = SharedFootprint(cuirass, arming);
        Assert.True(pts.Count > 20, $"the cuirass and the arming coat share no measurable footprint ({pts.Count} points)");
        var stands = Stand(scene.FieldOf(arming), scene.FieldOf(cuirass), pts);
        Assert.True(stands.Count > 0, "no face of the cuirass stood over the arming coat");
        // The 5th percentile, never the bare min: a cut edge or an EdgeModules rim at the cuirass's own boundary
        // can read a short, local ray-cast artifact (the field picking up a far facet past the cut), the same
        // family of edge effect ThicknessFaceTests reads at its 95th percentile; the BULK of the shared footprint
        // is this gate's question. Fixed before measuring.
        var ordered = stands.OrderBy(v => v).ToList();
        var p5 = ordered[(int)Math.Round(0.05 * (ordered.Count - 1))];
        _out.WriteLine($"{stands.Count} shared faces; step floor {floor:0.0000}; p5 step {p5:0.0000}; bare min {ordered[0]:0.0000}");
        Assert.True(p5 >= floor - 1e-9, $"the cuirass's 5th-percentile face steps only {p5:0.0000} over the arming coat, under the floor {floor:0.0000} (D117; bare min {ordered[0]:0.0000})");
    }

    /// <summary>The same pair with the cuirass's delta forced down to half the floor (a fixture mutation, not the
    /// shipped row): the step must then read under the floor, proving the gate above can fail.</summary>
    [Fact]
    public void AStepUnderTheFloorIsRed()
    {
        var scene = Heavy3.Value;
        var cuirass = scene.Layer("chestplate.heavy.rigid.cuirass");
        var arming = scene.Layer("chestplate.heavy.soft.arming");
        var floor = scene.Catalog.Config.Layering.DeltaMin;
        var pts = SharedFootprint(cuirass, arming);
        var armingField = scene.FieldOf(arming);
        // A synthetic "cuirass" field standing only half the floor over the arming field at every point this
        // footprint reads, built from the arming field itself (never the real built cuirass): a direct, local
        // mutation of the comparison's OWN inputs, so the gate's math is what is being tested here, not the
        // builder.
        Func<Vector3, float> halfStep = p => armingField(p) - (float)(floor * 0.5);
        var stands = Stand(armingField, halfStep, pts);
        Assert.True(stands.Count > 0, "no face read for the mutation");
        var p5 = stands.OrderBy(v => v).ToList()[(int)Math.Round(0.05 * (stands.Count - 1))];
        _out.WriteLine($"half-floor mutation: p5 step {p5:0.0000} (floor {floor:0.0000})");
        Assert.True(p5 < floor, "a step built at half the floor still reads at or over it at its own 5th percentile: the check cannot fail");
    }
}
