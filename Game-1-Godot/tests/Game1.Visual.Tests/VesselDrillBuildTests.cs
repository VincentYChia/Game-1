using System.Collections.Concurrent;
using System.Globalization;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// IT8d (PLAN row IT8d, the lab drill: a mana potion): the vessel chassis through the real held builder, judged by text
/// gates whose thresholds were fixed before anything was measured (checkpoints/people/S2.IT8d/PROGRESS.md). The
/// composer's half (no notice, the form by subtype word, the roles in the colourway) is
/// <c>Game1.Core.Tests.VesselDrillTests</c>.
/// <list type="bullet">
/// <item><see cref="TheVesselBuildsAtEveryLevelWithNoNotice"/> (G3): V and LOD0-LOD2 at T1 and T4 of both forms;</item>
/// <item><see cref="NothingOnTheVesselFloats"/> (G4): every seat of every composition overlaps its host;</item>
/// <item><see cref="TierIsFinishNotBulkOnTheVessel"/> (G5): the T4 silhouette within 1.03 of T1's (PLAN 6's lint) at
///   near and eye8 in BOTH side planes (XY and XZ: a body of revolution has no broadside of its own, and the nameplate's
///   relief shows only in XZ), the larger gated, and the axial length within 1.03, with a fixture that must fail;</item>
/// <item><see cref="EveryVesselSurfaceBakesItsRole"/> (G6, the builder's half): every part's surface word resolves to a
///   colour role of the derived colourway, with no notice, and a word with no role is red (its fixture);</item>
/// <item><see cref="T4IsNotT3OnTheVessel"/> (G6b): T3 and T4 compose the same parts (the outline is fixed), so T4's
///   difference is its finish: every finished surface's bytes differ between the two tiers (tier is quality);</item>
/// <item><see cref="EveryVesselSurfaceHasAFamily"/> (G8, S2.IT8d-fix): every surface word has a surface family, because
///   the people detail shader draws a vertex of no family in the miss magenta (PeopleShaders pd_fam.w) and nothing else
///   says so; the first look found the swatch-sourced cord drawn that way (request IT8d-5).</item>
/// </list>
/// The gates the logs show green are shown able to fail by their own fixtures: G5 and G6 here; G4's seat reader by
/// <c>HeldSeatTests.NoPartFloatsIsRedOnTheGripGap</c> and <c>NoPartFloatsIsRedOnAMovedGuard</c>; the colourway's notices by
/// <c>Game1.Core.Tests.ColourModelTests.EachColourLintIsRedOnItsFixture</c> and <c>ARoleReadPassesOnOnlyItsOwnNotices</c>;
/// G1's lint by <c>Game1.Core.Tests.WeaponPartsConfigTests.EachLawIsRedOnItsFixture</c> and
/// <c>AnOrphanFileAndABrokenFileRefuseOnlyTheGrammar</c>.
/// </summary>
public sealed class VesselDrillBuildTests(ITestOutputHelper output)
{
    public const string Class = "flask";
    public const string Material = "crystal";
    public static readonly string[] Forms = ["flask", "phial"];

    private static HeldKey Key(string form, int tier, int style = 0, string span = HeldGrammar.GripSpanOne)
        => new(Class, form, span, tier, "", "crescent", Material, style, false);

    private static HeldMeshes Build(HeldKey k)
        => HeldBuilder.Build(HeldBuildKit.Compose(k), HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null, HeldBuildKit.Palette, HeldBuildKit.Muted);

    // ---- G3 -------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheVesselBuildsAtEveryLevelWithNoNotice()
    {
        var problems = new ConcurrentBag<string>();
        var lines = new ConcurrentBag<string>();
        var keys = Forms.SelectMany(f => new[] { 1, 4 }.Select(t => Key(f, t))).ToArray();
        Parallel.ForEach(keys, HeldBuildKit.Sweep, k =>
        {
            var spec = HeldBuildKit.Compose(k);
            var m = Build(k);
            var v = HeldBuilder.BuildV(spec, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null, out var rep, HeldBuildKit.Palette, HeldBuildKit.Muted);
            lines.Add(string.Create(CultureInfo.InvariantCulture,
                $"[it8d] G3 {k.Form} T{k.Tier}: V {v.Core.Positions.Length} LOD0 {m.Lod0.Core.Positions.Length} LOD1 {m.Lod1.Core.Positions.Length} LOD2 {m.Lod2.Core.Positions.Length} vertices; notices compose {spec.Notices.Count}, LOD {m.Notices.Count}, V {rep.Notices.Count}"));
            foreach (var n in spec.Notices.Concat(m.Notices).Concat(rep.Notices)) problems.Add($"{k.Form} T{k.Tier}: {n}");
            if (v.Core.Positions.Length == 0 || m.Lod0.Core.Positions.Length == 0 || m.Lod1.Core.Positions.Length == 0 || m.Lod2.Core.Positions.Length == 0)
                problems.Add($"{k.Form} T{k.Tier}: an empty level");
        });
        foreach (var l in lines.OrderBy(x => x, StringComparer.Ordinal)) output.WriteLine(l);
        foreach (var p in problems.Distinct().OrderBy(x => x, StringComparer.Ordinal).Take(40)) output.WriteLine("  " + p);
        Assert.True(problems.IsEmpty, string.Join("\n", problems.Distinct().OrderBy(x => x, StringComparer.Ordinal).Take(40)));
    }

    // ---- G4 -------------------------------------------------------------------------------------------------------

    [Fact]
    public void NothingOnTheVesselFloats()
    {
        var keys = Forms.SelectMany(f => HeldGrammar.GripSpans.SelectMany(sp => new[] { 0, 3 }.SelectMany(st =>
            Enumerable.Range(1, 4).Select(t => Key(f, t, st, sp))))).ToArray();
        var problems = new ConcurrentBag<string>();
        var seats = 0;
        var worst = new ConcurrentDictionary<string, (float Overlap, float Declared, float Depth)>(StringComparer.Ordinal);
        Parallel.ForEach(keys, HeldBuildKit.Sweep, k =>
        {
            var spec = HeldBuildKit.Compose(k);
            var r = HeldBuilder.Seats(spec, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, "", HeldBuildKit.Palette, HeldBuildKit.Muted);
            Interlocked.Add(ref seats, r.Seats.Count);
            // Every placed kind but the root (the liquid, on the fist) is a seat: T1 has three (glass, cork, cord).
            var expected = spec.Parts.Select(p => p.Slot).Distinct(StringComparer.Ordinal).Count() - 1;
            if (r.Seats.Count < expected) problems.Add($"{k}: only {r.Seats.Count} of {expected} seats read");
            foreach (var p in r.Problems) problems.Add($"{k}: {p}");
            foreach (var s in r.Seats)
                worst.AddOrUpdate(k.Form + " " + s.Kind, (s.Overlap, s.Declared, s.Depth), (_, w) => s.Depth < w.Depth ? (s.Overlap, s.Declared, s.Depth) : w);
        });
        output.WriteLine($"[it8d] G4: {keys.Length} compositions, {seats} seats read, {problems.Count} problem line(s)");
        foreach (var (name, w) in worst.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[it8d] G4 shallowest seat {name}: overlap {w.Overlap:0.0000} (declared {w.Declared:0.0000}), depth {w.Depth:0.0000}"));
        foreach (var p in problems.OrderBy(x => x, StringComparer.Ordinal).Take(40)) output.WriteLine("  " + p);
        Assert.True(problems.IsEmpty, string.Join("\n", problems.OrderBy(x => x, StringComparer.Ordinal).Take(40)));
    }

    // ---- G5 -------------------------------------------------------------------------------------------------------

    /// <summary>PLAN 6's lint: the T4 silhouette area at most 1.03 times T1's, for every item class. The vessel has no
    /// business end, so no length law lifts the cap.</summary>
    public const double AreaCap = 1.03;

    /// <summary>The axial length cap (the same 1.03: tier never lengthens a vessel past its seat slack).</summary>
    public const double LengthCap = 1.03;

    private static float At(Vector3 p, int axis) => axis switch { 0 => p.X, 1 => p.Y, _ => p.Z };

    private static (double U0, double U1, double V0, double V1) Frame(int u, int v, double ppt, params BodyArrays[] meshes)
    {
        var all = meshes.SelectMany(a => a.Positions).ToArray();
        var pad = 4 / ppt;
        return (all.Min(p => At(p, u)) - pad, all.Max(p => At(p, u)) + pad, all.Min(p => At(p, v)) - pad, all.Max(p => At(p, v)) + pad);
    }

    private static double Ratio(BodyArrays m1, BodyArrays mt, int u, int v, double ppt)
    {
        var f = Frame(u, v, ppt, m1, mt);
        var a1 = HeldMask.Measure(HeldMask.Open2x2(HeldArchetypesPoleLimbedBoardBuildTests.Raster(m1, ppt, u, v, f)), ppt).Area;
        var at = HeldMask.Measure(HeldMask.Open2x2(HeldArchetypesPoleLimbedBoardBuildTests.Raster(mt, ppt, u, v, f)), ppt).Area;
        return a1 > 0 ? at / a1 : double.PositiveInfinity;
    }

    private static double Length(BodyArrays m) => m.Positions.Max(p => p.X) - m.Positions.Min(p => p.X);

    /// <summary>The two side planes of the vessel: X is the bottle's axis, Y and Z its two widths. The shared Broadside
    /// picks one by a tie-break of near-equal extents (the flask XY, the phial XZ), so both are measured here and the
    /// larger ratio is the gated one.</summary>
    private static readonly (int U, int V)[] Planes = [(0, 1), (0, 2)];

    [Fact]
    public void TierIsFinishNotBulkOnTheVessel()
    {
        var breaches = new List<string>();
        foreach (var form in Forms)
        {
            var m1 = Build(Key(form, 1)).Lod0.Core;
            foreach (var t in new[] { 2, 3, 4 })
            {
                var mt = Build(Key(form, t)).Lod0.Core;
                var len = Length(mt) / Length(m1);
                foreach (var (name, ppt) in HeldArchetypesPoleLimbedBoardBuildTests.Scales)
                {
                    var rs = Planes.Select(pl => Ratio(m1, mt, pl.U, pl.V, ppt)).ToArray();
                    var r = rs.Max();
                    var gated = t == 4;
                    output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                        $"[it8d] G5 {form} {name}: T{t}/T1 area XY {rs[0]:0.000} XZ {rs[1]:0.000}, larger {r:0.000}{(gated ? $" (cap {AreaCap})" : " (reported)")}{(gated && r > AreaCap + 1e-9 ? " BREACH" : "")}"));
                    if (gated && r > AreaCap + 1e-9) breaches.Add(string.Create(CultureInfo.InvariantCulture, $"{form} {name} area {r:0.000} against {AreaCap}"));
                }
                output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"[it8d] G5 {form} T{t}/T1 axial length {len:0.0000} ({Length(m1):0.0000} -> {Length(mt):0.0000} tiles){(t == 4 ? $" (cap {LengthCap})" : " (reported)")}"));
                if (t == 4 && len > LengthCap + 1e-9) breaches.Add(string.Create(CultureInfo.InvariantCulture, $"{form} length {len:0.0000} against {LengthCap}"));
            }
        }
        // Must fail, in each plane: the flask's T1 scaled 1.10 across its widths (bulk, not finish).
        var flask = Build(Key("flask", 1)).Lod0.Core;
        var fat = new BodyArrays
        {
            Positions = flask.Positions.Select(p => new Vector3(p.X, p.Y * 1.1f, p.Z * 1.1f)).ToArray(),
            IndicesCcw = flask.IndicesCcw, Stats = flask.Stats, Rest = flask.Rest,
        };
        foreach (var (u, v) in Planes)
        {
            var fr = Ratio(flask, fat, u, v, 120);
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[it8d] G5 fixture (the flask scaled 1.10 across) plane {"XYZ"[u]}{"XYZ"[v]}: {fr:0.000}"));
            Assert.True(fr > AreaCap);
        }
        Assert.True(breaches.Count == 0, string.Join("\n", breaches));
    }

    // ---- G6 (the builder's half) -------------------------------------------------------------------------------------

    /// <summary>The G6 check for one surface word: a problem line when the word resolves to no colour, and one per
    /// colourway notice.</summary>
    private static List<string> SurfaceProblems(string label, string word, HeldSpec spec, out string read)
    {
        var (role, fixedWord, notices) = HeldBuilder.RoleColourOf(word, spec, HeldBuildKit.Palette);
        read = $"{(role is null ? fixedWord ?? "(unresolved)" : role.Role + " from " + role.Source)}, {notices.Count} notice(s)";
        var list = new List<string>();
        if (role is null && fixedWord is null) list.Add($"{label}: surface '{word}' resolves to no colour");
        list.AddRange(notices.Select(n => $"{label}: surface '{word}': {n}"));
        return list;
    }

    [Fact]
    public void EveryVesselSurfaceBakesItsRole()
    {
        var problems = new List<string>();
        foreach (var form in Forms)
            foreach (var t in new[] { 1, 2, 3, 4 })
            {
                var spec = HeldBuildKit.Compose(Key(form, t));
                foreach (var word in spec.Parts.Select(p => (string?)p.Part["swatch"] ?? "").Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal))
                {
                    problems.AddRange(SurfaceProblems($"{form} T{t}", word, spec, out var read));
                    if (t == 3) output.WriteLine($"[it8d] G6 {form} T{t} surface '{word}': {read}");
                }
            }
        // Must fail: a surface word that is neither a surfaceRoles word nor a colour role gives a problem line.
        var fixture = SurfaceProblems("fixture", "it8dNoSuchRole", HeldBuildKit.Compose(Key("flask", 1)), out var fixtureRead);
        output.WriteLine($"[it8d] G6 fixture surface 'it8dNoSuchRole': {fixtureRead}; {fixture.Count} problem line(s)");
        Assert.NotEmpty(fixture);
        foreach (var p in problems) output.WriteLine("  " + p);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    // ---- G6b: T4 is not T3 -----------------------------------------------------------------------------------------

    /// <summary>A finish channel's byte, as the builder writes it (BodyMesher.Unorm8's rule: clamp, round half up).</summary>
    private static int Byte(float x) => float.IsNaN(x) ? 0 : Math.Clamp((int)MathF.Floor(Math.Clamp(x, 0f, 1f) * 255f + 0.5f), 0, 255);

    /// <summary>
    /// T3 and T4 place the same fittings inside the same outline, so the tier's quality must show in the finish
    /// (FinishRow.For of each surface's material class and family at the drawn tier: the bytes HeldBuilder.ChannelPart
    /// writes). Every surface whose role resolves to a palette material with a finish row is printed at both tiers and
    /// must differ in at least one byte; a swatch-sourced surface has no material and keeps its meshed
    /// finish, so it is reported only.
    /// </summary>
    [Fact]
    public void T4IsNotT3OnTheVessel()
    {
        var problems = new List<string>();
        var details = HeldBuildKit.Details;
        var palette = HeldBuildKit.Palette;
        foreach (var form in Forms)
        {
            var s3 = HeldBuildKit.Compose(Key(form, 3));
            var s4 = HeldBuildKit.Compose(Key(form, 4));
            var words3 = s3.Parts.Select(p => (string?)p.Part["swatch"] ?? "").Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToList();
            var words4 = s4.Parts.Select(p => (string?)p.Part["swatch"] ?? "").Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToList();
            output.WriteLine($"[it8d] G6b {form}: T3 surfaces {string.Join(" ", words3)}; T4 surfaces {string.Join(" ", words4)}");
            var finished = 0;
            foreach (var word in words3.Intersect(words4, StringComparer.Ordinal))
            {
                (int R, int S, int M)? FinishAt(HeldSpec spec)
                {
                    if (HeldBuilder.MaterialOfRole(word, spec, palette) is not { } mat || !palette.Materials.TryGetValue(mat, out var m)
                        || !details.Finish.ContainsKey(m.Mat)) return null;
                    var family = details.ByMaterial.TryGetValue(mat, out var f) && f.Length > 0 ? f : null;
                    var (r, sp, mt) = FinishRow.For(m.Mat, HeldBuilder.DrawnTier(spec.Key), details, family);
                    return (Byte(r), Byte(sp), Byte(mt));
                }
                var (a, b) = (FinishAt(s3), FinishAt(s4));
                if (a is null || b is null)
                {
                    output.WriteLine($"[it8d] G6b {form} surface '{word}': no finish row (swatch-sourced or fixed; reported)");
                    continue;
                }
                finished++;
                var differs = a.Value != b.Value;
                output.WriteLine($"[it8d] G6b {form} surface '{word}': T3 rough/spec/metal {a.Value.R}/{a.Value.S}/{a.Value.M}, T4 {b.Value.R}/{b.Value.S}/{b.Value.M}{(differs ? "" : " SAME")}");
                if (!differs) problems.Add($"{form} surface '{word}': T3 and T4 bake the same finish");
            }
            if (finished == 0) problems.Add($"{form}: no surface has a finish row, so T4 cannot differ from T3");
        }
        foreach (var p in problems) output.WriteLine("  " + p);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    // ---- G8: no surface draws the detail shader's miss ----------------------------------------------------------------

    /// <summary>
    /// The family a surface word's vertices carry (HeldBuilder.FamilyOfKey: the material its role takes, through
    /// gear-details.json byMaterial). A word with no family reaches the people detail shader as family 0, which draws the
    /// marked miss colour (material-palette.json flair.miss) with no notice from the builder. Every vessel surface but the
    /// opening's void must have one. The fixture: the swatch-sourced <c>cord</c> role has none.
    /// </summary>
    [Fact]
    public void EveryVesselSurfaceHasAFamily()
    {
        var problems = new List<string>();
        foreach (var form in Forms)
            foreach (var t in new[] { 1, 2, 3, 4 })
            {
                var spec = HeldBuildKit.Compose(Key(form, t));
                foreach (var word in spec.Parts.Select(p => (string?)p.Part["swatch"] ?? "").Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal))
                {
                    var family = HeldBuilder.FamilyOfKey(word, spec, HeldBuildKit.Palette, HeldBuildKit.Details);
                    if (t == 2) output.WriteLine($"[it8d] G8 {form} T{t} surface '{word}': family '{family}'");
                    if (family.Length == 0 && word != "void") problems.Add($"{form} T{t}: surface '{word}' has no surface family (the shader's miss)");
                }
            }
        var fixture = HeldBuilder.FamilyOfKey("cord", HeldBuildKit.Compose(Key("flask", 1)), HeldBuildKit.Palette, HeldBuildKit.Details);
        output.WriteLine($"[it8d] G8 fixture surface 'cord': family '{fixture}' (must be empty)");
        Assert.Equal("", fixture);
        output.WriteLine($"[it8d] G8: {problems.Count} problem line(s)");
        foreach (var p in problems) output.WriteLine("  " + p);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }
}
