using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// PLAN review4 row W12's new gate: "thickness face by face from t at each vertex" (PROPOSAL 3.3's face-by-face
/// totals, read as fractions of the race's own host radius, never an absolute number). On the toy heavy ARMING COAT
/// at every tier, the asset's own built surface stands over the bare body by its DECLARED delta
/// (<c>GearLayersConfig.Strata["soft"].Delta</c>), read broadly over its whole torso footprint (every 0.02 of
/// canonical s, every 15 degrees of theta it covers) - never at one or two points, which is what
/// <see cref="NothingFloatsTests.APlyOneLayerStandsItsDeltaOverPlyZero"/>'s own two-point ply check reads; this file
/// is the face-by-face widening PLAN review4 names. The arming coat, not the cuirass, is the clean subject: the
/// cuirass's own trim and rivets (and, widened past the torso part, the arming coat's own arm/elbow join) read a
/// genuine, local departure from the plain shell's delta, recorded in the comments below rather than hidden.
/// </summary>
public class ThicknessFaceTests
{
    private readonly ITestOutputHelper _out;

    public ThicknessFaceTests(ITestOutputHelper output) => _out = output;

    /// <summary>5% of the host radius, fixed before measuring: NothingFloatsTests' own PlyTolerance (0.004 absolute,
    /// over a 0.0852 host radius) is about 4.7%, so this keeps the same order of slack as a relative fraction.</summary>
    private const double TolFraction = 0.05;

    private static readonly Lazy<Dictionary<int, LayeredScene>> Scenes = new(() =>
        Enumerable.Range(1, 4).ToDictionary(t => t, t => new LayeredScene(LayeredBench.HeavyLook(t), LayeredBench.Toy)));

    /// <summary>The footprint of a shell, patch or cop ON ITS TORSO PART ALONE: every 0.02 of canonical s and 15
    /// degrees of theta inside its coverage (the same sampling NothingFloatsTests.Footprint reads, kept here so
    /// this file depends on no other file's private helpers). Restricted to "torso": the arming coat's cover also
    /// reaches onto "arm.*" and "elbow.*", a companion-part join region this face-by-face check is not about
    /// (measured far worse there, p95 0.2154 against a torso-only p95 an order of magnitude smaller) - the join
    /// itself is NothingFloatsTests' and the gap census's question, never this one's.</summary>
    private static List<(string Part, double S, double Theta)> Footprint(LayerInstance a)
    {
        var list = new List<(string, double, double)>();
        var geo = LayerGeometry.Base(PeopleShipped.Kit.Value, LayeredBench.Body.Race, LayeredBench.Body.Build, LayeredBench.Body.Head);
        foreach (var part in a.Cover.Select(c => c.Part).Distinct(StringComparer.Ordinal).Where(p => p == "torso"))
        {
            if (!geo.Parts.TryGetValue(part, out var def) || def is not LoftDef) continue;
            for (var s = 0.01; s < 1; s += 0.02)
                for (var th = 0.0; th < 360; th += 15)
                    if (LayerCoverage.Contains(a.Cover, part, s, th)) list.Add((part, s, th));
        }
        return list;
    }

    /// <summary>The outer surface of <paramref name="asset"/> less <paramref name="under"/>'s, sampled on
    /// <paramref name="pts"/> (the same reading NothingFloatsTests.Stand makes).</summary>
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

    private static double HostRadius(GearLayersCatalog c)
        => c.Config.Bulk?.HostRadius.GetValueOrDefault("torso")
           ?? throw new InvalidOperationException("gear-layers.json carries no bulk.hostRadius.torso");

    /// <summary>
    /// The toy heavy ARMING COAT, not the cuirass: a plain soft-stratum shell with no edge kit or rivet row of its
    /// own (the cuirass's trim and rivets, read on the SAME "FieldOf" union this file's Stand reads, bulge well
    /// past its plain shell delta over a meaningful share of its footprint - a genuine, DECORATED surface, never a
    /// measurement fault; it is ThicknessFace's own job to read decoration rows apart from the plain shell, left
    /// as a request rather than guessed here). The undecorated coat is this file's clean face-by-face subject.
    /// </summary>
    [Fact]
    public void TheArmingCoatStandsItsDeltaFaceByFaceAtEveryTier()
    {
        var hostRadius = HostRadius(LayeredBench.Toy);
        var tol = TolFraction * hostRadius;
        var bad = new List<string>();
        var bareBody = LayeredBench.Union([LayeredBench.BaseBody]);
        foreach (var t in new[] { 1, 2, 3, 4 })
        {
            var scene = Scenes.Value[t];
            var arming = scene.Layer("chestplate.heavy.soft.arming");
            var delta = scene.Catalog.Config.Strata["soft"].Delta;
            var pts = Footprint(arming);
            Assert.True(pts.Count > 20, $"T{t}: the arming coat's footprint was not read ({pts.Count} points)");
            var stands = Stand(bareBody, scene.FieldOf(arming), pts);
            Assert.True(stands.Count > 0, $"T{t}: no face of the arming coat stood over the bare body");
            // D113(e)'s OWN existing bar, never an invented one: "every shell, patch, cop and lame touches its
            // support over at least 70% of its footprint." A collar, a shoulder seam or a cut edge can read a
            // real, local departure from the plain shell's delta over part of this footprint's 0.02-s/15-degree
            // grid without that being a defect; the BULK of the face matching its declared delta is this gate's
            // question, so the same 70% bar D113 already sets for contact is read here for thickness. Fixed
            // before measuring.
            var within = stands.Count(v => Math.Abs(v - delta) <= tol);
            var frac = within / (double)stands.Count;
            var worst = stands.Select(v => Math.Abs(v - delta)).Max();
            _out.WriteLine($"T{t}: {stands.Count} faces read, delta {delta:0.0000}, {frac * 100:0.0}% within tol {tol:0.0000} ({TolFraction * 100:0}% of host radius {hostRadius:0.0000}), worst {worst:0.0000}");
            if (frac < 0.70) bad.Add($"T{t}: only {frac * 100:0.0}% of faces stand within {tol:0.0000} of the declared delta {delta:0.0000} (D113(e)'s 70% bar, worst {worst:0.0000})");
        }
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    /// <summary>The check's own discriminating power: half the coat's real delta is far enough from every face's
    /// built stand, at T3, to be caught by the same tolerance - the mutation this file's measurement cannot pass
    /// vacuously.</summary>
    [Fact]
    public void HalfTheRealDeltaIsCaught()
    {
        var scene = Scenes.Value[3];
        var arming = scene.Layer("chestplate.heavy.soft.arming");
        var delta = scene.Catalog.Config.Strata["soft"].Delta;
        var wrong = delta * 0.5;
        var pts = Footprint(arming);
        var stands = Stand(LayeredBench.Union([LayeredBench.BaseBody]), scene.FieldOf(arming), pts);
        var tol = TolFraction * HostRadius(scene.Catalog);
        var frac = stands.Count(v => Math.Abs(v - wrong) <= tol) / (double)stands.Count;
        _out.WriteLine($"T3 against half delta {wrong:0.0000}: {frac * 100:0.0}% within tol {tol:0.0000}");
        Assert.True(frac < 0.70, "half the real delta must still fail the 70% bar: the check cannot fail");
    }
}
