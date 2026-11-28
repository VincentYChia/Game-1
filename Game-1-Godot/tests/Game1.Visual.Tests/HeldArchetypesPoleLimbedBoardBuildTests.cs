using System.Collections.Concurrent;
using System.Globalization;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// H9b (PLAN_DELTA rev 3, row H9b), the builder's half of the held archetypes of the pole, limbed and board chassis (the
/// composer's half is <c>Game1.Core.Tests.HeldArchetypesPoleLimbedBoardTests</c>). Each case prints the numbers it
/// judges against a threshold fixed before anything was measured (checkpoints/people/S2.H9b/PROGRESS.md):
/// <list type="bullet">
/// <item><see cref="EveryArchetypeBuildsAtEveryLevelWithNoNotice"/> (G3): V and LOD0-LOD2 of every class's standard
///   form at T1 and T4;</item>
/// <item><see cref="NothingOnAnArchetypeFloats"/> (G4): T63's reading over every form, T1-T4, styles 0 and 3 and both
///   grip spans;</item>
/// <item><see cref="TierIsFinishNotBulkOnEveryArchetype"/> (G6): the whole-item area on the item's BROADSIDE plane at T4
///   against T1, at near and at eye8.</item>
/// <item><see cref="EveryArchetypeKeepsTheLadderAndItsOwnLength"/> (G8): T6's own rules (WeaponModelsTests, H4's numbers,
///   fixed before this row) on the five classes alone, outside T6's gate, which stays red by design on the carrier cap.</item>
/// </list>
/// </summary>
public sealed class HeldArchetypesPoleLimbedBoardBuildTests(ITestOutputHelper output)
{
    /// <summary>The five classes of row H9b (the composer half's list, typed again here: the two test assemblies do not
    /// reference each other).</summary>
    public static readonly string[] Classes = ["spear", "staff", "fishing_rod", "bow", "buckler"];

    /// <summary>A class's forms, in file order (the data's, never a list here).</summary>
    private static IEnumerable<string> FormsOf(string cls)
        => HeldBuildKit.Weapons.Parts!.Files.SelectMany(f => f.Forms).Where(f => f.Class == cls).Select(f => f.Id);

    /// <summary>The grip span the class's own items take by default: two for a two-handed class, else one.</summary>
    private static string SpanOf(string cls) => HeldBuildKit.Weapons.Parts!.ClassOf(cls)!.Hands == 2 ? HeldGrammar.GripSpanTwo : HeldGrammar.GripSpanOne;

    private static HeldKey Key(string cls, string form, int tier, int style = 0, string? span = null)
        => new(cls, form, span ?? SpanOf(cls), tier, "", "crescent", "iron", style, false);

    private static HeldMeshes Build(HeldKey k)
        => HeldBuilder.Build(HeldBuildKit.Compose(k), HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null, HeldBuildKit.Palette, HeldBuildKit.Muted);

    /// <summary>The composer notices request H9b-1 routes (a slot the form names 'none' whose chassis ladder brings a kind
    /// to a class with no box: nothing is drawn, one notice), which the composer half counts and gates on its own; every
    /// other notice is a G3 breach.</summary>
    private static bool IsH9b1(string notice) => notice.Contains("but the class has no box for it; nothing drawn", StringComparison.Ordinal);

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
            var compose = spec.Notices.Where(n => !IsH9b1(n)).ToList();
            lines.Add(string.Create(CultureInfo.InvariantCulture,
                $"[h9b] G3 {k.Family}/{k.Form} T{k.Tier} {k.GripSpan}: V {v.Core.Positions.Length} LOD0 {m.Lod0.Core.Positions.Length} LOD1 {m.Lod1.Core.Positions.Length} LOD2 {m.Lod2.Core.Positions.Length} vertices, {pieces.Length} piece(s); notices compose {compose.Count} (+{spec.Notices.Count - compose.Count} of H9b-1), LOD {m.Notices.Count}, V {rep.Notices.Count}, pieces {pieces.Sum(p => p.Notices.Count)}"));
            foreach (var n in compose.Concat(m.Notices).Concat(rep.Notices).Concat(pieces.SelectMany(p => p.Notices))) problems.Add($"{k.Family}/{k.Form} T{k.Tier}: {n}");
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
        var worst = new ConcurrentDictionary<string, (float Overlap, float Declared, float Depth)>(StringComparer.Ordinal);
        Parallel.ForEach(keys, HeldBuildKit.Sweep, k =>
        {
            var spec = HeldBuildKit.Compose(k);
            var r = HeldBuilder.Seats(spec, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, "", HeldBuildKit.Palette, HeldBuildKit.Muted);
            Interlocked.Add(ref seats, r.Seats.Count);
            if (r.Seats.Count < 1) problems.Add($"{k}: only {r.Seats.Count} seats read");
            foreach (var p in r.Problems) problems.Add($"{k}: {p}");
            foreach (var s in r.Seats)
            {
                var name = k.Family + " " + s.Kind[(s.Kind.IndexOf(' ') + 1)..].Split('.')[0] + "." + s.Kind.Split('.')[1];
                worst.AddOrUpdate(name, (s.Overlap, s.Declared, s.Depth), (_, w) => s.Depth < w.Depth ? (s.Overlap, s.Declared, s.Depth) : w);
            }
            foreach (var p in spec.Pieces)
            {
                Interlocked.Increment(ref pieces);
                var pr = HeldBuilder.Seats(spec, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, p.Name, HeldBuildKit.Palette, HeldBuildKit.Muted);
                foreach (var x in pr.Problems) problems.Add($"{k} piece {p.Name}: {x}");
            }
        });
        output.WriteLine($"[h9b] G4 T63: {keys.Length} compositions, {seats} seats read, {pieces} piece(s), {problems.Count} problem line(s)");
        foreach (var (name, w) in worst.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[h9b] G4 shallowest seat {name}: overlap {w.Overlap:0.0000} (declared {w.Declared:0.0000}), depth {w.Depth:0.0000}"));
        foreach (var p in problems.OrderBy(x => x, StringComparer.Ordinal).Take(40)) output.WriteLine("  " + p);
        Assert.True(problems.IsEmpty, string.Join("\n", problems.OrderBy(x => x, StringComparer.Ordinal).Take(40)));
    }

    // ---- G6 -------------------------------------------------------------------------------------------------------

    /// <summary>G6's scales, fixed before measuring: near at 400 px per tile, eye8 at 120 px per tile (H9a's).</summary>
    public static readonly (string Name, double Ppt)[] Scales = [("near", 400), ("eye8", 120)];

    /// <summary>G6's cap: T4's area at most this times T1's, times the tier's length row on a chassis with a business end
    /// (the length moves only by it), and this alone on one without (the board never scales).</summary>
    public const double AreaCap = 1.03;

    private static float At(Vector3 p, int axis) => axis switch { 0 => p.X, 1 => p.Y, _ => p.Z };

    /// <summary>
    /// The item's BROADSIDE plane, read from its T1 mesh, never named per class: the two item-frame axes of its largest
    /// extents (a pole's length and its point's width, a bow's span and its depth, a shield's face), the first the
    /// longer. The shared HeldMask frame is the blade broadside (x along the item, z across) and clips a spear's butt
    /// and draws a bow and a shield edge-on, so this gate projects on the plane the item itself presents.
    /// </summary>
    public static (int U, int V) Broadside(BodyArrays a)
    {
        var ext = new double[3];
        for (var axis = 0; axis < 3; axis++)
            ext[axis] = a.Positions.Max(p => At(p, axis)) - a.Positions.Min(p => At(p, axis));
        var order = Enumerable.Range(0, 3).OrderByDescending(i => ext[i]).ThenBy(i => i).ToArray();
        return (order[0], order[1]);
    }

    /// <summary>The filled mask of a mesh projected on the plane (u, v), on a frame common to both meshes compared
    /// (the union of their bounds plus 4 px), at <paramref name="ppt"/> pixels per tile: pixel centres inside a
    /// projected triangle (HeldMask.Raster's rule, on any plane).</summary>
    public static bool[,] Raster(BodyArrays a, double ppt, int u, int v, (double U0, double U1, double V0, double V1) f)
    {
        var w = (int)Math.Ceiling((f.U1 - f.U0) * ppt);
        var h = (int)Math.Ceiling((f.V1 - f.V0) * ppt);
        var m = new bool[w, h];
        var p = a.Positions;
        var ix = a.IndicesCcw;
        for (var t = 0; t + 2 < ix.Length; t += 3)
        {
            var (ax, az) = (At(p[ix[t]], u), At(p[ix[t]], v));
            var (bx, bz) = (At(p[ix[t + 1]], u), At(p[ix[t + 1]], v));
            var (cx, cz) = (At(p[ix[t + 2]], u), At(p[ix[t + 2]], v));
            var area = (bx - ax) * (cz - az) - (cx - ax) * (bz - az);
            if (Math.Abs(area) < 1e-14) continue;
            var i0 = Math.Max(0, (int)Math.Floor((Math.Min(ax, Math.Min(bx, cx)) - f.U0) * ppt - 0.5));
            var i1 = Math.Min(w - 1, (int)Math.Ceiling((Math.Max(ax, Math.Max(bx, cx)) - f.U0) * ppt - 0.5));
            var j0 = Math.Max(0, (int)Math.Floor((Math.Min(az, Math.Min(bz, cz)) - f.V0) * ppt - 0.5));
            var j1 = Math.Min(h - 1, (int)Math.Ceiling((Math.Max(az, Math.Max(bz, cz)) - f.V0) * ppt - 0.5));
            for (var i = i0; i <= i1; i++)
                for (var j = j0; j <= j1; j++)
                {
                    if (m[i, j]) continue;
                    var x = f.U0 + (i + 0.5) / ppt;
                    var z = f.V0 + (j + 0.5) / ppt;
                    var w0 = (bx - x) * (cz - z) - (cx - x) * (bz - z);
                    var w1 = (cx - x) * (az - z) - (ax - x) * (cz - z);
                    var w2 = (ax - x) * (bz - z) - (bx - x) * (az - z);
                    if ((w0 >= 0 && w1 >= 0 && w2 >= 0) || (w0 <= 0 && w1 <= 0 && w2 <= 0)) m[i, j] = true;
                }
        }
        return m;
    }

    /// <summary>The area difference of two masks of one frame per tenth of its first axis (tiles squared).</summary>
    private static double[] Bins(bool[,] a, bool[,] b, double ppt)
    {
        var (w, h) = (a.GetLength(0), a.GetLength(1));
        var bins = new double[10];
        for (var i = 0; i < w; i++)
            for (var j = 0; j < h; j++)
                bins[Math.Min(9, i * 10 / w)] += ((a[i, j] ? 1 : 0) - (b[i, j] ? 1 : 0)) / (ppt * ppt);
        return bins;
    }

    private static (double U0, double U1, double V0, double V1) Frame(int u, int v, double ppt, params BodyArrays[] meshes)
    {
        var all = meshes.SelectMany(a => a.Positions).ToArray();
        var pad = 4 / ppt;
        return (all.Min(p => At(p, u)) - pad, all.Max(p => At(p, u)) + pad, all.Min(p => At(p, v)) - pad, all.Max(p => At(p, v)) + pad);
    }

    [Fact]
    public void TierIsFinishNotBulkOnEveryArchetype()
    {
        var lines = new ConcurrentBag<string>();
        var breaches = new ConcurrentBag<string>();
        var lengthGain = TierQuality.Number("length", 4, HeldBuildKit.Details) / TierQuality.Number("length", 1, HeldBuildKit.Details);
        Parallel.ForEach(Classes, HeldBuildKit.Sweep, cls =>
        {
            var row = HeldBuildKit.Weapons.Parts!.ClassOf(cls)!;
            var std = row.Standard;
            var scales = HeldBuildKit.Weapons.Chassis[row.Chassis].BusinessEnd is not null;
            var cap = AreaCap * (scales ? lengthGain : 1.0);
            var m1 = Build(Key(cls, std, 1)).Lod0.Core;
            var (u, v) = Broadside(m1);
            foreach (var t in new[] { 4, 2, 3 })
            {
                var mt = Build(Key(cls, std, t)).Lod0.Core;
                foreach (var (name, ppt) in t == 4 ? Scales : Scales[..1])
                {
                    var f = Frame(u, v, ppt, m1, mt);
                    var k1 = HeldMask.Open2x2(Raster(m1, ppt, u, v, f));
                    var kt = HeldMask.Open2x2(Raster(mt, ppt, u, v, f));
                    var a1 = HeldMask.Measure(k1, ppt);
                    var at = HeldMask.Measure(kt, ppt);
                    // Reported, never gated: WHERE the area moves, the change per tenth of the frame along the plane's
                    // first axis (tiles squared), so a breach names the part that adds it.
                    if (t == 4) lines.Add(string.Create(CultureInfo.InvariantCulture,
                        $"[h9b] G6 {cls}/{std} {name} T4-T1 by tenth of {"XYZ"[u]} from {f.U0:0.00}: {string.Join(" ", Bins(kt, k1, ppt).Select(b => b.ToString("+0.0000;-0.0000;0", CultureInfo.InvariantCulture)))}"));
                    var raw = at.Area / a1.Area;
                    if (t != 4)
                    {
                        // Reported, never gated: T2 and T3 at near, so a breach can be traced to the rung that adds it.
                        lines.Add(string.Create(CultureInfo.InvariantCulture, $"[h9b] G6 {cls}/{std} near T{t}/T1 {raw:0.000} (reported)"));
                        continue;
                    }
                    lines.Add(string.Create(CultureInfo.InvariantCulture,
                        $"[h9b] G6 {cls}/{std} {name} plane {"XYZ"[u]}{"XYZ"[v]}: area T1 {a1.Area:0.00000} T4 {at.Area:0.00000}, T4/T1 {raw:0.000} (cap {AreaCap} x {(scales ? $"length row {lengthGain:0.000}" : "no business end 1")} = {cap:0.000}){(raw <= cap ? "" : " BREACH")}; along {a1.Along:0.000}->{at.Along:0.000} perp {a1.Perp:0.000}->{at.Perp:0.000}"));
                    if (!(a1.Area > 0) || raw > cap + 1e-9) breaches.Add(string.Create(CultureInfo.InvariantCulture, $"{cls} {name}: {raw:0.000} against {cap:0.000}"));
                }
            }
        });
        foreach (var l in lines.OrderBy(x => x, StringComparer.Ordinal)) output.WriteLine(l);
        Assert.True(breaches.IsEmpty, string.Join("\n", breaches.OrderBy(x => x, StringComparer.Ordinal)));

        // Must fail: the same gate on a mesh whose T4 is T1 scaled up 1.10 on the plane (bulk, not finish).
        var bow = Build(Key("bow", "bow", 1)).Lod0.Core;
        var (bu, bv) = Broadside(bow);
        var fat = new BodyArrays { Positions = bow.Positions.Select(p => new Vector3(p.X * (bu == 0 || bv == 0 ? 1.1f : 1f), p.Y * (bu == 1 || bv == 1 ? 1.1f : 1f), p.Z * (bu == 2 || bv == 2 ? 1.1f : 1f))).ToArray(), IndicesCcw = bow.IndicesCcw, Stats = bow.Stats, Rest = bow.Rest };
        var ff = Frame(bu, bv, 120, bow, fat);
        var r = HeldMask.Measure(HeldMask.Open2x2(Raster(fat, 120, bu, bv, ff)), 120).Area / HeldMask.Measure(HeldMask.Open2x2(Raster(bow, 120, bu, bv, ff)), 120).Area;
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[h9b] G6 fixture (the bow scaled 1.10 on its plane): {r:0.000}"));
        Assert.True(r > AreaCap * lengthGain);
    }

    // ---- G8 -------------------------------------------------------------------------------------------------------

    /// <summary>T6's key (WeaponModelsTests.Built): style 0, no sign, steel; the material changes no length.</summary>
    private static BodyArrays BuiltT6(string cls, string form, string grip, int tier)
        => HeldBuilder.Build(HeldGrammar.Compose(new HeldKey(cls, form, grip, tier, "", "", "steel", 0, false), HeldBuildKit.Weapons, HeldBuildKit.Details, Env.Rows, HeldBuildKit.Palette),
                             HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null, HeldBuildKit.Palette, HeldBuildKit.Muted).Lod0.Core;

    /// <summary>T6's first grip span of a class (WeaponModelsTests.GripsOf, private there): two for a two-hand class,
    /// else one (a versatile class's first is one).</summary>
    private static string FirstGripOf(HeldClassRow cls) => cls.Hands == 2 ? HeldGrammar.GripSpanTwo : HeldGrammar.GripSpanOne;

    /// <summary>
    /// G8: T6's rules on this row's five classes, read by T6's own code (<see cref="WeaponModelsTests.MeasureOf"/>,
    /// <see cref="WeaponModelsTests.Problems"/>, <see cref="WeaponModelsTests.OwnLengthProblems"/>) with T6's numbers (H4's,
    /// fixed before this row; none chosen here): each class's T1 length within 3% of its ladder entry; every pair of
    /// classes at least 30% apart in length, width or head mass; the spear the longest melee class; every form within 3%
    /// of its factor; each class's own T2-T4 length at most length[t] + 0.003 of its T1 (tier lengthens the business end
    /// only). T6 itself stays red by design (the carrier cap, request H4-6) and gated, so without this case a T2 kind
    /// reaching past its T1 extent would never be read on these classes. T6's lines about classes this row does not own
    /// (a ladder class with no row yet: H9a's) and its "a class with no ladder entry" (the buckler and the rod: T6's
    /// ladder names nine weapon classes, request H9b-5) are not this row's and are printed, never judged.
    /// </summary>
    [Fact]
    public void EveryArchetypeKeepsTheLadderAndItsOwnLength()
    {
        var parts = HeldBuildKit.Weapons.Parts!;
        var measures = new ConcurrentBag<WeaponModelsTests.Measure>();
        var forms = new ConcurrentBag<(string, string, double, double)>();
        var standard = new ConcurrentBag<WeaponModelsTests.Composition>();
        Parallel.ForEach(Classes, HeldBuildKit.Sweep, c =>
        {
            var cls = parts.ClassOf(c)!;
            var alongY = cls.Chassis == "limbed";
            var grip = FirstGripOf(cls);
            measures.Add(WeaponModelsTests.MeasureOf(c, BuiltT6(c, cls.Standard, HeldGrammar.GripSpanOne, 1), alongY));
            foreach (var f in parts.Files.SelectMany(x => x.Forms).Where(f => f.Class == c && f.Id != cls.Standard))
                forms.Add((c, f.Id, f.Factor, WeaponModelsTests.MeasureOf(c, BuiltT6(c, f.Id, HeldGrammar.GripSpanOne, 1), alongY).Length));
            for (var t = 1; t <= 4; t++)
                standard.Add(new WeaponModelsTests.Composition(c, cls.Standard, grip, t, WeaponModelsTests.MeasureOf(c, BuiltT6(c, cls.Standard, grip, t), alongY).Length));
        });
        foreach (var m in measures.OrderBy(m => m.Class, StringComparer.Ordinal))
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[h9b] G8 {m.Class}: length {m.Length:0.000} width {m.Width:0.000} head {m.HeadMass:0.000}"));
        foreach (var c in standard.OrderBy(c => c.Class, StringComparer.Ordinal).ThenBy(c => c.Tier))
        {
            var t1 = standard.First(x => x.Class == c.Class && x.Tier == 1).Length;
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"[h9b] G8 own length {c.Class}/{c.Form} grip {c.Grip} T{c.Tier}: {c.Length:0.000} (x{c.Length / t1:0.0000}; length[{c.Tier}] {TierQuality.Number("length", c.Tier, HeldBuildKit.Details):0.00} + {WeaponModelsTests.OwnLengthSlack})"));
        }
        static bool NotThisRows(string l) => l.Contains("no class row composes", StringComparison.Ordinal) || l.Contains("a class with no ladder entry", StringComparison.Ordinal);
        var all = WeaponModelsTests.Problems(measures.ToList(), forms.ToList())
            .Concat(WeaponModelsTests.OwnLengthProblems(standard.ToList(), t => TierQuality.Number("length", t, HeldBuildKit.Details))).ToList();
        foreach (var l in all.Where(NotThisRows)) output.WriteLine("[h9b] G8 not this row's (printed): " + l);
        var problems = all.Where(l => !NotThisRows(l)).ToList();
        foreach (var l in problems) output.WriteLine("[h9b] G8 " + l);
        output.WriteLine($"[h9b] G8: {measures.Count} classes, {forms.Count} forms, {standard.Count} tier lengths, {problems.Count} problem line(s)");

        // Must fail: the spear's T4 grown 1.10 x its T1 (a kind reaching past its T1 extent) breaks the own-length rule.
        var spear = standard.First(c => c.Class == "spear" && c.Tier == 1);
        Assert.NotEmpty(WeaponModelsTests.OwnLengthProblems([spear, spear with { Tier = 4, Length = spear.Length * 1.10 }], t => TierQuality.Number("length", t, HeldBuildKit.Details)));
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }
}
