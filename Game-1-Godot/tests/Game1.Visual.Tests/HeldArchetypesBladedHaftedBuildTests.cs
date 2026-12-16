using System.Collections.Concurrent;
using System.Globalization;
using Game1.Core.Looks;
using Game1.Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// H9a (PLAN_DELTA rev 3, row H9a), the builder's half of the held archetypes of the bladed and hafted chassis (the
/// composer's half is <c>Game1.Core.Tests.HeldArchetypesBladedHaftedTests</c>). Each case prints the numbers it judges
/// against a threshold fixed before anything was measured (checkpoints/people/S2.H9a/PROGRESS.md):
/// <list type="bullet">
/// <item><see cref="EveryArchetypeBuildsAtEveryLevelWithNoNotice"/> (G3): V and LOD0-LOD2 of every class's standard
///   form at T1 and T4;</item>
/// <item><see cref="NothingOnAnArchetypeFloats"/> (G4): T63's reading over every form, T1-T4, styles 0 and 3 and both
///   grip spans, the sheath piece included;</item>
/// <item><see cref="TierIsFinishNotBulkOnEveryArchetype"/> (G6): the whole-item broadside area at T4 against T1, at most
///   1.03 times the tier's length row, at near and at eye8.</item>
/// </list>
/// </summary>
public sealed class HeldArchetypesBladedHaftedBuildTests(ITestOutputHelper output)
{
    /// <summary>The seven classes of row H9a (the composer half's list, typed again here: the two test assemblies do not
    /// reference each other).</summary>
    public static readonly string[] Classes = ["sword_2h", "dagger", "sickle", "axe", "hammer_2h", "pickaxe", "axe_tool"];

    /// <summary>A class's forms, in file order (the data's, never a list here).</summary>
    private static IEnumerable<string> FormsOf(string cls)
        => HeldBuildKit.Weapons.Parts!.Files.SelectMany(f => f.Forms).Where(f => f.Class == cls).Select(f => f.Id);

    /// <summary>The grip span the class's own items take by default: two for a two-handed class, else one.</summary>
    private static string SpanOf(string cls) => HeldBuildKit.Weapons.Parts!.ClassOf(cls)!.Hands == 2 ? HeldGrammar.GripSpanTwo : HeldGrammar.GripSpanOne;

    private static HeldKey Key(string cls, string form, int tier, int style = 0, string? span = null)
        => new(cls, form, span ?? SpanOf(cls), tier, "", "crescent", "iron", style, false);

    private static HeldMeshes Build(HeldKey k)
        => HeldBuilder.Build(HeldBuildKit.Compose(k), HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null, HeldBuildKit.Palette, HeldBuildKit.Muted);

    // ---- G3 -------------------------------------------------------------------------------------------------------

    [Fact]
    public void EveryArchetypeBuildsAtEveryLevelWithNoNotice()
    {
        var problems = new ConcurrentBag<string>();
        var lines = new ConcurrentBag<string>();
        var keys = Classes.SelectMany(c => new[] { 1, 4 }.Select(t => Key(c, HeldBuildKit.Weapons.Parts!.ClassOf(c)!.Standard, t))).ToArray();
        Parallel.ForEach(keys, HeldBuildKit.Sweep, k =>
        {
            var spec = HeldBuildKit.Compose(k);
            var m = Build(k);
            var v = HeldBuilder.BuildV(spec, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null, out var rep, HeldBuildKit.Palette, HeldBuildKit.Muted);
            var pieces = spec.Pieces.Select(p => HeldBuilder.BuildPiece(spec, p.Name, 0, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null, HeldBuildKit.Palette, HeldBuildKit.Muted)).ToArray();
            lines.Add(string.Create(CultureInfo.InvariantCulture,
                $"[h9a] G3 {k.Family}/{k.Form} T{k.Tier} {k.GripSpan}: V {v.Core.Positions.Length} LOD0 {m.Lod0.Core.Positions.Length} LOD1 {m.Lod1.Core.Positions.Length} LOD2 {m.Lod2.Core.Positions.Length} vertices, {pieces.Length} piece(s); notices compose {spec.Notices.Count}, LOD {m.Notices.Count}, V {rep.Notices.Count}, pieces {pieces.Sum(p => p.Notices.Count)}"));
            foreach (var n in spec.Notices.Concat(m.Notices).Concat(rep.Notices).Concat(pieces.SelectMany(p => p.Notices))) problems.Add($"{k.Family}/{k.Form} T{k.Tier}: {n}");
            if (v.Core.Positions.Length == 0 || m.Lod0.Core.Positions.Length == 0 || m.Lod2.Core.Positions.Length == 0) problems.Add($"{k.Family}/{k.Form} T{k.Tier}: an empty level");
        });
        foreach (var l in lines.OrderBy(x => x, StringComparer.Ordinal)) output.WriteLine(l);
        foreach (var p in problems.Distinct().OrderBy(x => x, StringComparer.Ordinal).Take(40)) output.WriteLine("  " + p);
        Assert.True(problems.IsEmpty, string.Join("\n", problems.Distinct().OrderBy(x => x, StringComparer.Ordinal).Take(40)));
    }

    // ---- G4 -------------------------------------------------------------------------------------------------------

    [Fact]
    public void NothingOnAnArchetypeFloats()
    {
        var keys = Classes.SelectMany(c => FormsOf(c).SelectMany(f => HeldGrammar.GripSpans.SelectMany(sp => new[] { 0, 3 }.SelectMany(st =>
            Enumerable.Range(1, 4).Select(t => Key(c, f, t, st, sp)))))).ToArray();
        var problems = new ConcurrentBag<string>();
        var seats = 0;
        var pieces = 0;
        Parallel.ForEach(keys, HeldBuildKit.Sweep, k =>
        {
            var spec = HeldBuildKit.Compose(k);
            var r = HeldBuilder.Seats(spec, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, "", HeldBuildKit.Palette, HeldBuildKit.Muted);
            Interlocked.Add(ref seats, r.Seats.Count);
            if (r.Seats.Count < 2) problems.Add($"{k}: only {r.Seats.Count} seats read");
            foreach (var p in r.Problems) problems.Add($"{k}: {p}");
            foreach (var p in spec.Pieces)
            {
                Interlocked.Increment(ref pieces);
                var pr = HeldBuilder.Seats(spec, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, p.Name, HeldBuildKit.Palette, HeldBuildKit.Muted);
                foreach (var x in pr.Problems) problems.Add($"{k} piece {p.Name}: {x}");
            }
        });
        output.WriteLine($"[h9a] G4 T63: {keys.Length} compositions, {seats} seats read, {pieces} piece(s), {problems.Count} problem line(s)");
        foreach (var p in problems.OrderBy(x => x, StringComparer.Ordinal).Take(40)) output.WriteLine("  " + p);
        Assert.True(problems.IsEmpty, string.Join("\n", problems.OrderBy(x => x, StringComparer.Ordinal).Take(40)));
    }

    // ---- G6 -------------------------------------------------------------------------------------------------------

    /// <summary>G6's scales, fixed before measuring: near (the sheet's 1.6-tile close view) at 400 px per tile, eye8 at
    /// 120 px per tile.</summary>
    public static readonly (string Name, double Ppt)[] Scales = [("near", 400), ("eye8", 120)];

    /// <summary>G6's cap: T4's area at most this times T1's, times the tier's length row (the length moves only by it).</summary>
    public const double AreaCap = 1.03;

    [Fact]
    public void TierIsFinishNotBulkOnEveryArchetype()
    {
        var lines = new ConcurrentBag<string>();
        var breaches = new ConcurrentBag<string>();
        var lengthGain = TierQuality.Number("length", 4, HeldBuildKit.Details) / TierQuality.Number("length", 1, HeldBuildKit.Details);
        Parallel.ForEach(Classes, HeldBuildKit.Sweep, cls =>
        {
            var std = HeldBuildKit.Weapons.Parts!.ClassOf(cls)!.Standard;
            var (m1, m4) = (Build(Key(cls, std, 1)), Build(Key(cls, std, 4)));
            foreach (var (name, ppt) in Scales)
            {
                var a1 = HeldMask.Measure(HeldMask.Open2x2(HeldMask.Raster(m1.Lod0.Core, ppt)), ppt);
                var a4 = HeldMask.Measure(HeldMask.Open2x2(HeldMask.Raster(m4.Lod0.Core, ppt)), ppt);
                var raw = a4.Area / a1.Area;
                var cap = AreaCap * lengthGain;
                lines.Add(string.Create(CultureInfo.InvariantCulture,
                    $"[h9a] G6 {cls}/{std} {name}: area T1 {a1.Area:0.00000} T4 {a4.Area:0.00000}, T4/T1 {raw:0.000} (cap {AreaCap} x length row {lengthGain:0.000} = {cap:0.000}){(raw <= cap ? "" : " BREACH")}; along {a1.Along:0.000}->{a4.Along:0.000} perp {a1.Perp:0.000}->{a4.Perp:0.000}"));
                if (!(a1.Area > 0) || raw > cap + 1e-9) breaches.Add($"{cls} {name}: {raw:0.000}");
            }
            // Reported, never gated: the T2 and T3 readings at near, so a breach can be traced to the rung that adds it.
            foreach (var t in new[] { 2, 3 })
            {
                var mt = Build(Key(cls, std, t));
                var a1 = HeldMask.Measure(HeldMask.Open2x2(HeldMask.Raster(m1.Lod0.Core, Scales[0].Ppt)), Scales[0].Ppt);
                var at = HeldMask.Measure(HeldMask.Open2x2(HeldMask.Raster(mt.Lod0.Core, Scales[0].Ppt)), Scales[0].Ppt);
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"[h9a] G6 {cls}/{std} near T{t}/T1 {at.Area / a1.Area:0.000} (reported)"));
            }
        });
        foreach (var l in lines.OrderBy(x => x, StringComparer.Ordinal)) output.WriteLine(l);
        Assert.True(breaches.IsEmpty, string.Join("\n", breaches.OrderBy(x => x, StringComparer.Ordinal)));
    }
}
