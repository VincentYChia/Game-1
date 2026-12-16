using System.Collections.Concurrent;
using System.Globalization;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// S2.MOD-4, the BUILDER half of <see cref="Game1.Core.Tests.HeldArchetypesMod4Tests"/> (the composer half, which also
/// carries the full "why" of these three rows, and of the fourth, unwired row bands.cross): kite and tower (board,
/// live, routed from gear-looks.json's existing shieldSubtypes) and the rapier (bladed, LATENT - request MOD-4-1 -
/// built here by its form id directly, as the composer half does, never through an item). Mirrors
/// <see cref="HeldArchetypesPoleLimbedBoardBuildTests"/>'s own pattern exactly: no new fixture machinery, thresholds
/// already fixed by that row (<see cref="AreaCap"/>, the broadside read) are reused unchanged.
/// </summary>
public sealed class HeldArchetypesMod4BuildTests(ITestOutputHelper output)
{
    private static HeldKey Key(string cls, string form, int tier, int style = 0)
        => new(cls, form, HeldGrammar.GripSpanOne, tier, "", "", "iron", style, false);

    private static HeldMeshes Build(HeldKey k)
        => HeldBuilder.Build(HeldBuildKit.Compose(k), HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null, HeldBuildKit.Palette, HeldBuildKit.Muted);

    /// <summary>The three archetypes with their standard form id (the rapier's own form IS its standard; kite/tower's
    /// standard is their own form id, set by this row in weapon-parts-board.json).</summary>
    public static readonly (string Class, string Form)[] Archetypes = [("sword_1h", "rapier"), ("kite", "kite"), ("tower", "tower")];

    // ---- G3: every level, no notice ----------------------------------------------------------------------------------

    [Fact]
    public void EveryArchetypeBuildsAtEveryLevelWithNoNotice()
    {
        var problems = new ConcurrentBag<string>();
        var lines = new ConcurrentBag<string>();
        var keys = Archetypes.SelectMany(c => new[] { 1, 4 }.Select(t => Key(c.Class, c.Form, t))).ToArray();
        Parallel.ForEach(keys, HeldBuildKit.Sweep, k =>
        {
            var spec = HeldBuildKit.Compose(k);
            var m = Build(k);
            var v = HeldBuilder.BuildV(spec, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null, out var rep, HeldBuildKit.Palette, HeldBuildKit.Muted);
            lines.Add(string.Create(CultureInfo.InvariantCulture,
                $"[mod4] G3 {k.Family}/{k.Form} T{k.Tier}: V {v.Core.Positions.Length} LOD0 {m.Lod0.Core.Positions.Length} LOD1 {m.Lod1.Core.Positions.Length} LOD2 {m.Lod2.Core.Positions.Length} vertices; notices compose {spec.Notices.Count}, LOD {m.Notices.Count}, V {rep.Notices.Count}"));
            foreach (var n in spec.Notices.Concat(m.Notices).Concat(rep.Notices)) problems.Add($"{k.Family}/{k.Form} T{k.Tier}: {n}");
            if (v.Core.Positions.Length == 0 || m.Lod0.Core.Positions.Length == 0 || m.Lod2.Core.Positions.Length == 0) problems.Add($"{k.Family}/{k.Form} T{k.Tier}: an empty level");
        });
        foreach (var l in lines.OrderBy(x => x, StringComparer.Ordinal)) output.WriteLine(l);
        foreach (var p in problems.Distinct()) output.WriteLine("  " + p);
        Assert.True(problems.IsEmpty, string.Join("\n", problems.Distinct()));
    }

    // ---- G4: nothing floats ------------------------------------------------------------------------------------------

    [Fact]
    public void NothingOnAnArchetypeFloats()
    {
        var keys = Archetypes.SelectMany(c => Enumerable.Range(1, 4).Select(t => Key(c.Class, c.Form, t))).ToArray();
        var problems = new ConcurrentBag<string>();
        var seats = 0;
        Parallel.ForEach(keys, HeldBuildKit.Sweep, k =>
        {
            var spec = HeldBuildKit.Compose(k);
            var r = HeldBuilder.Seats(spec, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, "", HeldBuildKit.Palette, HeldBuildKit.Muted);
            Interlocked.Add(ref seats, r.Seats.Count);
            if (r.Seats.Count < 1) problems.Add($"{k}: only {r.Seats.Count} seats read");
            foreach (var p in r.Problems) problems.Add($"{k}: {p}");
        });
        output.WriteLine($"[mod4] G4 T63: {keys.Length} compositions, {seats} seats read, {problems.Count} problem line(s)");
        foreach (var p in problems.OrderBy(x => x, StringComparer.Ordinal)) output.WriteLine("  " + p);
        Assert.True(problems.IsEmpty, string.Join("\n", problems.OrderBy(x => x, StringComparer.Ordinal)));
    }

    // ---- G6: tier is finish, not bulk --------------------------------------------------------------------------------

    private static float At(Vector3 p, int axis) => axis switch { 0 => p.X, 1 => p.Y, _ => p.Z };

    public static (int U, int V) Broadside(BodyArrays a)
    {
        var ext = new double[3];
        for (var axis = 0; axis < 3; axis++)
            ext[axis] = a.Positions.Max(p => At(p, axis)) - a.Positions.Min(p => At(p, axis));
        var order = Enumerable.Range(0, 3).OrderByDescending(i => ext[i]).ThenBy(i => i).ToArray();
        return (order[0], order[1]);
    }

    public static bool[,] Raster(BodyArrays a, double ppt, int u, int v, (double U0, double U1, double V0, double V1) f)
        => HeldArchetypesPoleLimbedBoardBuildTests.Raster(a, ppt, u, v, f);

    private static (double U0, double U1, double V0, double V1) Frame(int u, int v, double ppt, params BodyArrays[] meshes)
    {
        var all = meshes.SelectMany(a => a.Positions).ToArray();
        var pad = 4 / ppt;
        return (all.Min(p => At(p, u)) - pad, all.Max(p => At(p, u)) + pad, all.Min(p => At(p, v)) - pad, all.Max(p => At(p, v)) + pad);
    }

    /// <summary>The cap is H9a/H9b's own (1.03): neither the rapier (no business end change beyond sword_1h's own, a
    /// bladed chassis that DOES scale with its length row - its factor 1.04 is a one-time form constant, not a
    /// tier-driven grow) nor kite/tower (board, no business end at all) introduce a new scaling rule.</summary>
    public const double AreaCap = HeldArchetypesPoleLimbedBoardBuildTests.AreaCap;

    [Fact]
    public void TierIsFinishNotBulkOnEveryArchetype()
    {
        var lines = new ConcurrentBag<string>();
        var breaches = new ConcurrentBag<string>();
        var lengthGain = TierQuality.Number("length", 4, HeldBuildKit.Details) / TierQuality.Number("length", 1, HeldBuildKit.Details);
        Parallel.ForEach(Archetypes, HeldBuildKit.Sweep, c =>
        {
            var scales = HeldBuildKit.Weapons.Chassis[HeldBuildKit.Weapons.Parts!.ClassOf(c.Class)!.Chassis].BusinessEnd is not null;
            var cap = AreaCap * (scales ? lengthGain : 1.0);
            var m1 = Build(Key(c.Class, c.Form, 1)).Lod0.Core;
            var (u, v) = Broadside(m1);
            var m4 = Build(Key(c.Class, c.Form, 4)).Lod0.Core;
            const double ppt = 120; // eye8, H9a/H9b's own scale
            var f = Frame(u, v, ppt, m1, m4);
            var k1 = HeldMask.Open2x2(Raster(m1, ppt, u, v, f));
            var k4 = HeldMask.Open2x2(Raster(m4, ppt, u, v, f));
            var a1 = HeldMask.Measure(k1, ppt);
            var a4 = HeldMask.Measure(k4, ppt);
            var raw = a4.Area / a1.Area;
            lines.Add(string.Create(CultureInfo.InvariantCulture,
                $"[mod4] G6 {c.Class}/{c.Form} eye8 plane {"XYZ"[u]}{"XYZ"[v]}: area T1 {a1.Area:0.00000} T4 {a4.Area:0.00000}, T4/T1 {raw:0.000} (cap {AreaCap} x {(scales ? $"length row {lengthGain:0.000}" : "no business end 1")} = {cap:0.000}){(raw <= cap ? "" : " BREACH")}"));
            if (!(a1.Area > 0) || raw > cap + 1e-9) breaches.Add(string.Create(CultureInfo.InvariantCulture, $"{c.Class}/{c.Form}: {raw:0.000} against {cap:0.000}"));
        });
        foreach (var l in lines.OrderBy(x => x, StringComparer.Ordinal)) output.WriteLine(l);
        Assert.True(breaches.IsEmpty, string.Join("\n", breaches.OrderBy(x => x, StringComparer.Ordinal)));
    }
}
