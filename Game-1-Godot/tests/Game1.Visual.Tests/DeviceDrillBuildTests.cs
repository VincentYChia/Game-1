using System.Collections.Concurrent;
using System.Globalization;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// IT9d (PLAN row IT9d), the lab drill: a frost turret T3, the builder's half (the composer's half, with the drill item's
/// fields and the frost film, is <c>Game1.Core.Tests.DeviceDrillTests</c>). The turret class (weapon-parts-device.json)
/// on the placed device chassis, built through the shared HeldBuilder at every tier in the drill item's material (the
/// synthetic record has no recipe, so its T3 tier default, as the composer half resolves it). The text gates, each with
/// a threshold fixed in checkpoints/people/S2.IT9d/PROGRESS.md before it was measured:
/// <list type="bullet">
/// <item>D6 <see cref="TheTurretBuildsAtEveryLevelWithNoNotice"/>: V and LOD0-LOD2 at T1-T4, no notice, no empty level;</item>
/// <item>D6 <see cref="NothingOnTheTurretFloats"/>: T63's seat reading at T1-T4, no problem line;</item>
/// <item>D6 <see cref="EveryTurretSurfaceHasAFamily"/>: every surface word has a surface family (a familyless vertex is the
///   people detail shader's miss magenta, which no builder notice reports: IT7-5, IT8d's G8);</item>
/// <item>D3 <see cref="EveryTierStaysInsideTheFootprint"/>: every tier's LOD0 bounds inside the footprint the class row
///   declares (the base box in plan, the class length in height) plus <see cref="FootprintTolerance"/>, and T4's plan
///   bounds equal T1's within it;</item>
/// <item>D3 <see cref="TierIsFinishNotBulkOnTheTurret"/>: the front and side silhouettes at 120 px per tile, T4 at most
///   <see cref="AreaCap"/> times T1.</item>
/// </list>
/// The level reading, the seat reader, the footprint and the area gates are shown able to fail by their own fixtures here
/// (a doctored composition each); the surface-family gate's red side is its familyless 'base' fixture; the colourway's role
/// sources by <c>Game1.Core.Tests.ColourModelTests</c>.
/// </summary>
public sealed class DeviceDrillBuildTests(ITestOutputHelper output)
{
    public const string Class = "turret";
    public const string Form = "projectile";

    /// <summary>The placed frame's item axes (weapon-models.json chassis.device, IT7's frame): up, side and front.</summary>
    private const int Up = 0, Side = 1, Front = 2;

    /// <summary>D3's tolerance (fixed before measuring; IT7's S5): half the LOD0 cell of weapon-models.json (0.010 tiles).</summary>
    public const double FootprintTolerance = 0.005;

    /// <summary>D3's area cap (fixed before measuring; the held archetypes' and the stations' own).</summary>
    public const double AreaCap = 1.03;

    /// <summary>D3's scale (fixed before measuring): eye8's 120 px per tile.</summary>
    public const double Ppt = 120;

    /// <summary>The drill item's material: its T3 tier default (it has no recipe).</summary>
    private static string Material => RecipeMaterials.TierDefault(RecipeMaterialsConfig.BuiltIn, HeldBuildKit.Palette, 3).Swatch;

    private static HeldKey Key(int tier) => new(Class, Form, HeldGrammar.GripSpanOne, tier, "", "", Material, 0, false);

    private static HeldMeshes Build(HeldSpec spec)
        => HeldBuilder.Build(spec, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null, HeldBuildKit.Palette, HeldBuildKit.Muted);

    private static float At(Vector3 p, int axis) => axis switch { 0 => p.X, 1 => p.Y, _ => p.Z };

    /// <summary>The footprint the class row declares: half its base box's T (side) and W (front), and its length (up).</summary>
    private static (double HalfSide, double HalfFront, double Height) Footprint()
    {
        var cls = HeldBuildKit.Weapons.Parts!.ClassOf(Class)!;
        var b = cls.Boxes["base"];
        return (b.T / 2, b.W / 2, cls.Length);
    }

    // ---- D6: the levels -------------------------------------------------------------------------------------------

    [Fact]
    public void TheTurretBuildsAtEveryLevelWithNoNotice()
    {
        var problems = new ConcurrentBag<string>();
        var lines = new ConcurrentBag<string>();
        Parallel.ForEach(Enumerable.Range(1, 4), HeldBuildKit.Sweep, t =>
        {
            var (line, found) = LevelReading(HeldBuildKit.Compose(Key(t)), $"T{t}");
            lines.Add(line);
            foreach (var p in found) problems.Add(p);
        });
        foreach (var l in lines.OrderBy(x => x, StringComparer.Ordinal)) output.WriteLine(l);
        foreach (var p in problems.OrderBy(x => x, StringComparer.Ordinal)) output.WriteLine("  " + p);
        Assert.True(problems.IsEmpty, string.Join("\n", problems.OrderBy(x => x, StringComparer.Ordinal)));
        // The reading can fail: the T3 composition with every part taken away has nothing to mesh, which the builder
        // refuses and the reading names (a level it could not build counts as a problem, never as a crash or a pass).
        var spec3 = HeldBuildKit.Compose(Key(3));
        var (_, red) = LevelReading(spec3 with { Parts = [] }, "mutated T3");
        foreach (var p in red) output.WriteLine("  mutated: " + p);
        Assert.Contains(red, p => p.Contains("the builder refused", StringComparison.Ordinal) || p.Contains("an empty level", StringComparison.Ordinal));
    }

    /// <summary>D6's reading of one composition: V and LOD0-LOD2 built through the shared HeldBuilder, one summary line, and
    /// a problem for every compose, LOD or V notice, for any empty level, and for a composition the builder refuses.</summary>
    private static (string Line, List<string> Problems) LevelReading(HeldSpec spec, string label)
    {
        var problems = new List<string>();
        HeldMeshes m;
        try { m = Build(spec); }
        catch (InvalidOperationException e)
        {
            problems.Add($"{label}: the builder refused: {e.Message}");
            return ($"[it9d] D6 {Class}/{Form} {label} ({Material}): not built", problems);
        }
        var v = HeldBuilder.BuildV(spec, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null, out var rep, HeldBuildKit.Palette, HeldBuildKit.Muted);
        var line = string.Create(CultureInfo.InvariantCulture,
            $"[it9d] D6 {Class}/{Form} {label} ({Material}): V {v.Core.Positions.Length} LOD0 {m.Lod0.Core.Positions.Length} LOD1 {m.Lod1.Core.Positions.Length} LOD2 {m.Lod2.Core.Positions.Length} vertices, {m.Regions.Count} INK records; notices compose {spec.Notices.Count}, LOD {m.Notices.Count}, V {rep.Notices.Count}");
        foreach (var n in spec.Notices.Concat(m.Notices).Concat(rep.Notices)) problems.Add($"{label}: {n}");
        if (v.Core.Positions.Length == 0 || m.Lod0.Core.Positions.Length == 0 || m.Lod1.Core.Positions.Length == 0 || m.Lod2.Core.Positions.Length == 0)
            problems.Add($"{label}: an empty level");
        return (line, problems);
    }

    // ---- D6: nothing floats ----------------------------------------------------------------------------------------

    [Fact]
    public void NothingOnTheTurretFloats()
    {
        var problems = new List<string>();
        var seats = 0;
        for (var t = 1; t <= 4; t++)
        {
            var spec = HeldBuildKit.Compose(Key(t));
            var r = HeldBuilder.Seats(spec, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, "", HeldBuildKit.Palette, HeldBuildKit.Muted);
            seats += r.Seats.Count;
            // Every placed kind but the root is seated on an anchor: the seat count is the kinds placed less the root.
            var kinds = spec.Parts.Select(p => p.Slot).Distinct(StringComparer.Ordinal).Count() - 1;
            if (r.Seats.Count != kinds) problems.Add($"T{t}: {r.Seats.Count} seats read for {kinds} seated kinds");
            foreach (var s in r.Seats) output.WriteLine($"  T{t} {s.Line}");
            problems.AddRange(r.Problems.Select(p => $"T{t}: {p}"));
        }
        output.WriteLine($"[it9d] D6 T63: {Class} T1-T4, {seats} seats read, {problems.Count} problem line(s)");
        foreach (var p in problems) output.WriteLine("  " + p);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        // The reader can fail: the T3 head lifted a third of a tile off its crown floats.
        var spec3 = HeldBuildKit.Compose(Key(3));
        var lifted = spec3 with { Parts = spec3.Parts.Select(p => p.Slot != "head" ? p : p with { Part = Lift(p.Part, 0.33) }).ToList() };
        var red = HeldBuilder.Seats(lifted, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, "", HeldBuildKit.Palette, HeldBuildKit.Muted);
        foreach (var p in red.Problems) output.WriteLine("  mutated: " + p);
        Assert.NotEmpty(red.Problems);
    }

    /// <summary>A copy of a placed part moved <paramref name="dx"/> tiles up the item axis (its centre and its control
    /// points), the seat reader's fixture.</summary>
    private static System.Text.Json.Nodes.JsonObject Lift(System.Text.Json.Nodes.JsonObject part, double dx)
    {
        var o = (System.Text.Json.Nodes.JsonObject)part.DeepClone();
        static System.Text.Json.Nodes.JsonArray Moved(System.Text.Json.Nodes.JsonNode n, double d)
        {
            var a = n.AsArray();
            return new System.Text.Json.Nodes.JsonArray(a[0]!.GetValue<double>() + d, a[1]!.GetValue<double>(), a[2]!.GetValue<double>());
        }
        if (o["center"] is { } c) o["center"] = Moved(c, dx);
        if (o["ctrl"] is System.Text.Json.Nodes.JsonArray ctrl) o["ctrl"] = new System.Text.Json.Nodes.JsonArray(ctrl.Select(p => (System.Text.Json.Nodes.JsonNode)Moved(p!, dx)).ToArray());
        return o;
    }

    // ---- D6: no surface draws the detail shader's miss ---------------------------------------------------------------

    [Fact]
    public void EveryTurretSurfaceHasAFamily()
    {
        var problems = new List<string>();
        for (var t = 1; t <= 4; t++)
        {
            var spec = HeldBuildKit.Compose(Key(t));
            foreach (var word in spec.Parts.Select(p => (string?)p.Part["swatch"] ?? "").Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal))
            {
                var family = HeldBuilder.FamilyOfKey(word, spec, HeldBuildKit.Palette, HeldBuildKit.Details);
                if (t == 4) output.WriteLine($"[it9d] D6 T{t} surface '{word}': family '{family}'");
                if (family.Length == 0) problems.Add($"T{t}: surface '{word}' has no surface family (the shader's miss)");
            }
        }
        // The check can fail: the ground role base, a swatch with no surface family (request IT7-5).
        var fixture = HeldBuilder.FamilyOfKey("base", HeldBuildKit.Compose(Key(1)), HeldBuildKit.Palette, HeldBuildKit.Details);
        output.WriteLine($"[it9d] D6 fixture surface 'base': family '{fixture}' (must be empty); {problems.Count} problem line(s)");
        Assert.Equal("", fixture);
        foreach (var p in problems) output.WriteLine("  " + p);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    // ---- D3: the fixed footprint -------------------------------------------------------------------------------------

    [Fact]
    public void EveryTierStaysInsideTheFootprint()
    {
        var bounds = new ConcurrentDictionary<int, (double[] Min, double[] Max)>();
        Parallel.ForEach(Enumerable.Range(1, 4), HeldBuildKit.Sweep, t => bounds[t] = Bounds(Build(HeldBuildKit.Compose(Key(t)))));
        var problems = new List<string>();
        for (var t = 1; t <= 4; t++) problems.AddRange(FootprintProblems($"T{t}", bounds[t], bounds[1]));
        foreach (var p in problems) output.WriteLine("  " + p);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        // The check can fail: the T4 head pushed a fifth of a tile forward (its barrel past the base plate's front edge)
        // leaves the footprint and T1's plan.
        var spec4 = HeldBuildKit.Compose(Key(4));
        var pushed = spec4 with { Parts = spec4.Parts.Select(p => p.Slot != "head" ? p : p with { Part = Push(p.Part, 0.20) }).ToList() };
        var red = FootprintProblems("mutated T4", Bounds(Build(pushed)), bounds[1]);
        foreach (var l in red) output.WriteLine("  mutated: " + l);
        Assert.Contains(red, l => l.Contains("differ from T1's", StringComparison.Ordinal));
    }

    private static (double[] Min, double[] Max) Bounds(HeldMeshes m)
    {
        var p = m.Lod0.Core.Positions;
        var mn = new double[3];
        var mx = new double[3];
        for (var a = 0; a < 3; a++)
        {
            mn[a] = p.Min(q => At(q, a));
            mx[a] = p.Max(q => At(q, a));
        }
        return (mn, mx);
    }

    private List<string> FootprintProblems(string what, (double[] Min, double[] Max) b, (double[] Min, double[] Max) b1)
    {
        var (hs, hf, h) = Footprint();
        var problems = new List<string>();
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"[it9d] D3 {what}: up {b.Min[Up]:0.0000}..{b.Max[Up]:0.0000} of {h:0.00}; side {b.Min[Side]:0.0000}..{b.Max[Side]:0.0000} of +-{hs:0.000}; front {b.Min[Front]:0.0000}..{b.Max[Front]:0.0000} of +-{hf:0.000}"));
        if (b.Min[Up] < -FootprintTolerance || b.Max[Up] > h + FootprintTolerance) problems.Add(string.Create(CultureInfo.InvariantCulture, $"{what}: up {b.Min[Up]:0.0000}..{b.Max[Up]:0.0000} outside 0..{h}"));
        foreach (var (a, half) in new[] { (Side, hs), (Front, hf) })
        {
            if (b.Min[a] < -half - FootprintTolerance || b.Max[a] > half + FootprintTolerance)
                problems.Add(string.Create(CultureInfo.InvariantCulture, $"{what}: axis {"xyz"[a]} {b.Min[a]:0.0000}..{b.Max[a]:0.0000} outside +-{half:0.000}"));
            if (Math.Abs(b.Min[a] - b1.Min[a]) > FootprintTolerance || Math.Abs(b.Max[a] - b1.Max[a]) > FootprintTolerance)
                problems.Add(string.Create(CultureInfo.InvariantCulture,
                    $"{what}: plan bounds on {"xyz"[a]} {b.Min[a]:0.0000}..{b.Max[a]:0.0000} differ from T1's {b1.Min[a]:0.0000}..{b1.Max[a]:0.0000}"));
        }
        return problems;
    }

    /// <summary>A copy of a placed part moved <paramref name="dz"/> tiles toward the front, the footprint gate's fixture.</summary>
    private static System.Text.Json.Nodes.JsonObject Push(System.Text.Json.Nodes.JsonObject part, double dz)
    {
        var o = (System.Text.Json.Nodes.JsonObject)part.DeepClone();
        static System.Text.Json.Nodes.JsonArray Moved(System.Text.Json.Nodes.JsonNode n, double d)
        {
            var a = n.AsArray();
            return new System.Text.Json.Nodes.JsonArray(a[0]!.GetValue<double>(), a[1]!.GetValue<double>(), a[2]!.GetValue<double>() + d);
        }
        if (o["center"] is { } c) o["center"] = Moved(c, dz);
        if (o["ctrl"] is System.Text.Json.Nodes.JsonArray ctrl) o["ctrl"] = new System.Text.Json.Nodes.JsonArray(ctrl.Select(p => (System.Text.Json.Nodes.JsonNode)Moved(p!, dz)).ToArray());
        return o;
    }

    // ---- D3: tier is finish, not bulk --------------------------------------------------------------------------------

    [Fact]
    public void TierIsFinishNotBulkOnTheTurret()
    {
        var m1 = Build(HeldBuildKit.Compose(Key(1))).Lod0.Core;
        var m4 = Build(HeldBuildKit.Compose(Key(4))).Lod0.Core;
        var problems = new List<string>();
        foreach (var (view, u) in new[] { ("front", Side), ("side", Front) })
        {
            var ratio = AreaRatio(m1, m4, u, out var a1, out var a4);
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[it9d] D3 {Class} {view}: T1 {a1:0.0000} T4 {a4:0.0000} tiles^2, ratio {ratio:0.0000} (cap {AreaCap})"));
            if (ratio > AreaCap) problems.Add(string.Create(CultureInfo.InvariantCulture, $"{view}: T4/T1 area {ratio:0.0000} over {AreaCap}"));
        }
        foreach (var p in problems) output.WriteLine("  " + p);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        // The gate can fail: T1 against itself scaled 1.10 about the ground point reads past the cap.
        var scaled = new BodyArrays { Positions = m1.Positions.Select(p => p * 1.10f).ToArray(), IndicesCcw = m1.IndicesCcw, FlameIndicesCcw = m1.FlameIndicesCcw, Stats = m1.Stats, Rest = m1.Rest };
        var redRatio = AreaRatio(m1, scaled, Side, out _, out _);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  mutated: T1 x1.10 front ratio {redRatio:0.0000}"));
        Assert.True(redRatio > AreaCap);
    }

    private static double AreaRatio(BodyArrays m1, BodyArrays m4, int u, out double a1, out double a4)
    {
        var all = m1.Positions.Concat(m4.Positions).ToArray();
        var pad = 4 / Ppt;
        var f = (all.Min(p => At(p, u)) - pad, all.Max(p => At(p, u)) + pad, all.Min(p => At(p, Up)) - pad, all.Max(p => At(p, Up)) + pad);
        a1 = HeldMask.Measure(HeldMask.Open2x2(HeldArchetypesPoleLimbedBoardBuildTests.Raster(m1, Ppt, u, Up, f)), Ppt).Area;
        a4 = HeldMask.Measure(HeldMask.Open2x2(HeldArchetypesPoleLimbedBoardBuildTests.Raster(m4, Ppt, u, Up, f)), Ppt).Area;
        return a4 / a1;
    }
}
