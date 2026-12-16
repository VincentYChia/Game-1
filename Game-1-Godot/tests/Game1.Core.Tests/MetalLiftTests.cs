using System.Text.RegularExpressions;
using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// FL (PLAN_DELTA rev 3 row FL; checkpoint B's B1 (a); the owner's question 7): THE ONE METAL LIFT, toward each metal's own
/// f0. Its done-when, clause by clause:
/// <list type="bullet">
/// <item>"a law over every metal in the palette, fixed BEFORE measuring: the lifted colour's hue stays within 20 degrees of
///   the metal's f0 hue and its chroma is at most the larger of f0's chroma and the base colour's chroma"
///   (<see cref="TheLawHoldsOverEveryPaletteMetal"/>; the law is red on F4's gain-only rule, so it can fail), and "steel's
///   #3E5566 no longer lifts to a saturated #91C1E4" (<see cref="SteelNoLongerLiftsToSaturatedBlue"/>);</item>
/// <item>"one lift function, called by the shader rule, BakeShare and FinishSlot; a grep test fails on a second lift"
///   (<see cref="TheShaderReadsTheOneRule"/>, <see cref="NoSecondLiftInTheGamesSource"/>, which is red on each of the three
///   copies FL removed).</item>
/// </list>
/// The law as fixed in checkpoints/people/S2.FL/PROGRESS.md before the first measurement: CIELAB (D65) of the UNCLAMPED
/// linear result; every palette material with an f0; every metallic m that a palette finish row gives a metal (raw or
/// polished, above 0) and 1; every value-structure shade s of the base colour in {0.5, 0.75, 1, 1.25} (linear multiples:
/// the ply steps and element tones the lift must keep); hue within 20 degrees of f0's whenever both the lifted colour and
/// f0 have C* at least 1 (under it a colour reads neutral and its hue angle is noise); C* at most the larger of f0's and
/// the lifted shade's own, plus 0.5 (8-bit rounding of the palette hexes).
/// </summary>
public sealed class MetalLiftTests(ITestOutputHelper output)
{
    private const double HueBound = 20.0, NeutralC = 1.0, ChromaSlack = 0.5;
    private static readonly double[] Shades = [0.5, 0.75, 1.0, 1.25];

    private static MaterialPaletteConfig Shipped => MaterialPaletteConfig.Load(LookConfigTests.Root).Config;

    private static double Lin(double u) => u <= 0.04045 ? u / 12.92 : Math.Pow((u + 0.055) / 1.055, 2.4);
    private static double Gam(double u) => u <= 0.0031308 ? 12.92 * u : 1.055 * Math.Pow(u, 1 / 2.4) - 0.055;
    private static (double R, double G, double B) LinOf(string hex) { var c = LookColor.FromHex(hex); return (Lin(c.R), Lin(c.G), Lin(c.B)); }

    /// <summary>CIELAB L*, C*, h of a LINEAR colour, unclamped (a lifted channel past 1 is measured, not hidden).</summary>
    private static (double L, double C, double H) Lch((double R, double G, double B) c)
    {
        var x = (0.4124564 * c.R + 0.3575761 * c.G + 0.1804375 * c.B) / 0.95047;
        var y = 0.2126729 * c.R + 0.7151522 * c.G + 0.0721750 * c.B;
        var z = (0.0193339 * c.R + 0.1191920 * c.G + 0.9503041 * c.B) / 1.08883;
        static double F(double t) => t > 216.0 / 24389 ? Math.Cbrt(t) : (24389.0 / 27 * t + 16) / 116;
        var (fx, fy, fz) = (F(x), F(y), F(z));
        double a = 500 * (fx - fy), b = 200 * (fy - fz);
        return (116 * fy - 16, Math.Sqrt(a * a + b * b), (Math.Atan2(b, a) * 180 / Math.PI + 360) % 360);
    }

    private static double Arc(double a, double b) { var d = Math.Abs(a - b) % 360; return Math.Min(d, 360 - d); }

    private static string Hex((double R, double G, double B) c) => new LookColor(Gam(Math.Clamp(c.R, 0, 1)), Gam(Math.Clamp(c.G, 0, 1)), Gam(Math.Clamp(c.B, 0, 1))).ToHex();

    /// <summary>The metallic values the law runs at: every one a palette finish row gives (raw or polished, above 0), and 1.</summary>
    private static double[] Metallics(MaterialPaletteConfig p)
        => p.Finishes.Values.SelectMany(f => new[] { (double)f.Raw.Metal, f.Polished.Metal }).Append(1.0).Where(m => m > 0)
            .Select(m => Math.Round(m, 6)).Distinct().Order().ToArray();

    /// <summary>The law's violations of one rule over every palette metal (each printed), or none. <paramref name="towardF0"/>
    /// false is F4's gain-only rule (the target withheld), the fixture the law must be red on.</summary>
    private List<string> LawProblems(MaterialPaletteConfig p, bool towardF0, bool print)
    {
        var problems = new List<string>();
        foreach (var (id, sw) in p.Materials.Where(kv => kv.Value.F0 is not null).OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            var (lift, fr, fg, fb) = MetalLift.Of(sw.Hex, sw.F0);
            if (!towardF0) (fr, fg, fb) = (0f, 0f, 0f);
            var f0 = Lch(LinOf(sw.F0!));
            var a0 = LinOf(sw.Hex);
            foreach (var m in Metallics(p))
                foreach (var s in Shades)
                {
                    var a = (a0.R * s, a0.G * s, a0.B * s);
                    var o = MetalLift.Apply(a.Item1, a.Item2, a.Item3, lift, (float)m, fr, fg, fb);
                    var (l, c, h) = Lch(o);
                    var ca = Lch(a).C;
                    var bound = Math.Max(f0.C, ca);
                    var hueJudged = c >= NeutralC && f0.C >= NeutralC;
                    var arc = Arc(h, f0.H);
                    var bad = (hueJudged && arc > HueBound ? "hue " : "") + (c > bound + ChromaSlack ? "chroma" : "");
                    if (print && (s == 1.0 || bad.Length > 0))
                        output.WriteLine(FormattableString.Invariant(
                            $"[fl-law] {(towardF0 ? "toward" : "gain-only")} {id} m {m:0.##} s {s:0.##}: {sw.Hex} -> {Hex(o)} L* {l:0.0} C* {c:0.00} h {h:0.0}; f0 {sw.F0} C* {f0.C:0.00} h {f0.H:0.0}; arc {(hueJudged ? arc.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) : "n/a (neutral)")} (<= {HueBound}); C* bound {bound:0.00}+{ChromaSlack} {(bad.Length == 0 ? "PASS" : "FAIL " + bad)}"));
                    if (bad.Length > 0) problems.Add($"{id} m {m} s {s}: {bad.Trim()}");
                }
        }
        return problems;
    }

    [Fact]
    public void TheLawHoldsOverEveryPaletteMetal()
    {
        var p = Shipped;
        var metals = p.Materials.Count(kv => kv.Value.F0 is not null);
        Assert.True(metals >= 1, "the palette has no metal with an f0: the law would hold over nothing");
        var problems = LawProblems(p, towardF0: true, print: true);
        output.WriteLine($"[fl-law] toward f0: {metals} metals x {Metallics(p).Length} metallic x {Shades.Length} shades, {problems.Count} violations");
        Assert.Empty(problems);
        // The law can fail: F4's gain-only rule (no target) breaks it, on steel among others.
        var old = LawProblems(p, towardF0: false, print: false);
        output.WriteLine($"[fl-law] gain-only (F4's rule, the red fixture): {old.Count} violations, e.g. {string.Join("; ", old.Take(3))}");
        Assert.Contains(old, x => x.StartsWith("steel ", StringComparison.Ordinal));
    }

    [Fact]
    public void SteelNoLongerLiftsToSaturatedBlue()
    {
        var steel = Shipped.Materials["steel"];
        var (lift, fr, fg, fb) = MetalLift.Of(steel.Hex, steel.F0);
        var a = LinOf(steel.Hex);
        // Question 7's case: a T1 steel blade, METALLIC its finish row's metal at T1 as the held bake writes it (one byte).
        var details = GearDetailsConfig.Load(LookConfigTests.Root).Config!;
        var fam = details.ByMaterial.TryGetValue("steel", out var f) && f.Length > 0 ? f : null;
        var metal = (float)(Math.Round(FinishRow.For(steel.Mat, 1, details, fam).Metal * 255.0) / 255.0);
        var now = MetalLift.Apply(a.R, a.G, a.B, lift, metal, fr, fg, fb);
        var gainOnly = MetalLift.Apply(a.R, a.G, a.B, lift, metal, 0f, 0f, 0f);
        var (ln, cn, hn) = Lch(now);
        var (lo, co, _) = Lch(gainOnly);
        output.WriteLine(FormattableString.Invariant($"[fl-steel] {steel.Hex} (f0 {steel.F0}), lift {lift:0.###}, T1 metallic {metal:0.###}: gain-only {Hex(gainOnly)} L* {lo:0.0} C* {co:0.00}; toward f0 {Hex(now)} L* {ln:0.0} C* {cn:0.00} h {hn:0.0}"));
        // F4's rule reproduces question 7's number (within one 8-bit level per channel: the bake's own rounding); FL's
        // does not, at the same value.
        static int Off(string x, string y) => Enumerable.Range(0, 3).Max(i => Math.Abs(Convert.ToInt32(x.Substring(1 + 2 * i, 2), 16) - Convert.ToInt32(y.Substring(1 + 2 * i, 2), 16)));
        Assert.True(Off(Hex(gainOnly), "#91C1E4") <= 1, $"F4's rule gives {Hex(gainOnly)}, not question 7's #91C1E4: the case is not the one measured");
        Assert.True(Off(Hex(now), "#91C1E4") > 8, $"the lift still gives {Hex(now)}");
        Assert.Equal(lo, ln, 2);
        Assert.True(cn < co, $"toward f0 is no less saturated than the gain alone ({cn} >= {co})");
    }

    /// <summary>The value is F4's (the gain), the structure is kept, and every no-lift case is the identity.</summary>
    [Fact]
    public void TheLiftKeepsTheValueStructure()
    {
        var p = Shipped;
        foreach (var (id, sw) in p.Materials.Where(kv => kv.Value.F0 is not null))
        {
            var (lift, fr, fg, fb) = MetalLift.Of(sw.Hex, sw.F0);
            Assert.True(lift > 0f, $"{id}: no lift");
            var a0 = LinOf(sw.Hex);
            foreach (var m in new[] { 0.6f, 1f })
                foreach (var s in Shades)
                {
                    var (r, g, b) = MetalLift.Apply(a0.R * s, a0.G * s, a0.B * s, lift, m, fr, fg, fb);
                    var want = MetalLift.Luma(a0.R * s, a0.G * s, a0.B * s) * (1 + (double)lift * m);
                    Assert.True(Math.Abs(MetalLift.Luma(r, g, b) / want - 1) < 1e-6, $"{id} m {m} s {s}: the lift moved the value off the gain's");
                }
            // At full metal the material's own swatch lands on its f0's luminance (the physical value).
            var full = MetalLift.Apply(a0.R, a0.G, a0.B, lift, 1f, fr, fg, fb);
            Assert.Equal(LookColor.FromHex(sw.F0!).LinearLuminance, MetalLift.Luma(full.R, full.G, full.B), 5);
        }
        // Identities: no f0, no lift, no metal; a target with no luminance keeps the gain alone (a slot written before FL).
        Assert.Equal((0f, 0f, 0f, 0f), MetalLift.Of("#3E5566", null));
        Assert.Equal((0f, 0f, 0f, 0f), MetalLift.Of("#C4C7CA", "#3E5566"));
        Assert.Equal((0.1, 0.2, 0.3), MetalLift.Apply(0.1, 0.2, 0.3, 0f, 1f, 0.5f, 0.5f, 0.5f));
        Assert.Equal((0.1, 0.2, 0.3), MetalLift.Apply(0.1, 0.2, 0.3, 2f, 0f, 0.5f, 0.5f, 0.5f));
        var g2 = MetalLift.Apply(0.1, 0.2, 0.3, 2f, 1f, 0f, 0f, 0f);
        Assert.Equal(0.3, g2.R, 12); Assert.Equal(0.6, g2.G, 12); Assert.Equal(0.9, g2.B, 12);
    }

    // ---- one rule, everywhere --------------------------------------------------------------------------------------

    private static readonly Lazy<string> GodotRoot = new(() =>
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Game1.Godot.csproj")) && File.Exists(Path.Combine(d.FullName, "project.godot")))
                return d.FullName;
        throw new InvalidOperationException("the Game-1-Godot root (Game1.Godot.csproj + project.godot) was not found above " + AppContext.BaseDirectory);
    });

    private static string Read(params string[] rel) => File.ReadAllText(Path.Combine([GodotRoot.Value, .. rel])).Replace("\r\n", "\n", StringComparison.Ordinal);

    private static int Count(string text, string part)
    {
        var n = 0;
        for (var at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + 1, StringComparison.Ordinal)) n++;
        return n;
    }

    /// <summary>The detail shader's lift is MetalLift.cs's: its two lines appear once each, its hue step is the token
    /// ComposeShader fills with <see cref="MetalLift.GlslToward"/>, and no other ALBEDO gain is written.</summary>
    [Fact]
    public void TheShaderReadsTheOneRule()
    {
        var shader = Read("scripts", "people", "godot", "PeopleShaders.cs");
        Assert.Equal(1, Count(shader, MetalLift.GlslGainLine + "\n"));
        Assert.Equal(1, Count(shader, MetalLift.GlslTowardLine + "\n"));
        Assert.Equal(1, Count(shader, "\n" + InkRegions.TokMetalToward + "\n"));
        Assert.DoesNotContain("vec3 pd_metal_toward(", shader, StringComparison.Ordinal);
        var composed = InkRegions.ComposeShader("// head\n" + InkRegions.TokMetalToward + "\nvoid fragment() {}\n", 1);
        Assert.Contains(MetalLift.GlslToward, composed, StringComparison.Ordinal);
        Assert.DoesNotContain(InkRegions.TokMetalToward, composed, StringComparison.Ordinal);
    }

    /// <summary>
    /// The patterns of a SECOND lift, each the shape of one of the copies FL removed: a luminance ratio less one assigned to
    /// a lift (PeopleLab's board), a ratio less one returned (HeldBuilder.PhysicalLift), one plus a lift times something
    /// (BakeShare's gain), and an ALBEDO gain in GLSL (the shader's line, allowed once in PeopleShaders.cs as
    /// <see cref="MetalLift.GlslGainLine"/>). Comments are stripped first (the rule's own prose names the formula).
    /// </summary>
    private static readonly (string Name, Regex Pattern)[] SecondLift =
    [
        ("a lift assigned a ratio less one", new Regex(@"(?i)\b\w*lift\w*\s*=\s*[^;\n]*/[^;\n]*-\s*1(?:\.0)?[fd]?\b")),
        ("a ratio less one", new Regex(@"\b\w+\s*/\s*\w+\s*-\s*1(?:\.0)?[fd]?\s*\)")),
        ("one plus a lift times", new Regex(@"(?i)\b1(?:\.0)?[fd]?\s*\+\s*[\w.]*lift\w*\s*\*")),
        ("an ALBEDO gain", new Regex(@"ALBEDO\s*\*=\s*1\.0\s*\+")),
    ];

    private static List<string> SecondLiftProblems(IEnumerable<(string Path, string Text)> files)
    {
        var problems = new List<string>();
        foreach (var (path, text) in files)
        {
            var norm = path.Replace('\\', '/');
            if (norm.EndsWith("/Looks/Details/MetalLift.cs", StringComparison.Ordinal)) continue;
            var code = Regex.Replace(text, @"//[^\n]*", "");
            var isShader = norm.EndsWith("/people/godot/PeopleShaders.cs", StringComparison.Ordinal);
            if (isShader) code = code.Replace(MetalLift.GlslGainLine.TrimStart(), "", StringComparison.Ordinal);
            foreach (var (name, re) in SecondLift)
                foreach (Match m in re.Matches(code))
                    problems.Add($"{norm}: {name}: '{m.Value}'");
        }
        return problems;
    }

    private static IEnumerable<(string Path, string Text)> GameSource()
        => new[] { "scripts", "src" }.SelectMany(d => Directory.EnumerateFiles(Path.Combine(GodotRoot.Value, d), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(f => (Path.GetRelativePath(GodotRoot.Value, f), File.ReadAllText(f).Replace("\r\n", "\n", StringComparison.Ordinal)));

    [Fact]
    public void NoSecondLiftInTheGamesSource()
    {
        var files = GameSource().ToList();
        Assert.Contains(files, f => f.Path.Replace('\\', '/').EndsWith("Looks/Details/MetalLift.cs", StringComparison.Ordinal));
        var problems = SecondLiftProblems(files);
        output.WriteLine($"[fl-grep] {files.Count} source files under scripts/ and src/: {problems.Count} second lifts");
        foreach (var p in problems) output.WriteLine("[fl-grep] " + p);
        Assert.Empty(problems);
        // Red on each copy FL removed, put back into a file of the game, and on a second shader gain line.
        var copies = new[]
        {
            ("scripts/tools/PeopleLab.Details.cs", "            lift = Math.Max(0f, L(f) / Math.Max(L(a), 1e-4f) - 1f);\n"),
            ("scripts/people/HeldBuilder.cs", "        return a > 1e-6 && f > a ? (float)(f / a - 1.0) : 0f;\n"),
            ("scripts/people/HeldBuilder.cs", "        var gain = 1.0 + share.MetalLift * Math.Clamp(metallic, 0f, 1f);\n"),
            ("scripts/people/godot/PeopleShaders.cs", "    if (pd_k3.w > 0.0) ALBEDO *= 1.0 + pd_k3.w * clamp(METALLIC, 0.0, 1.0) * pd_amp;\n"),
        };
        foreach (var (target, copy) in copies)
        {
            var planted = files.Select(f => f.Path.Replace('\\', '/') == target ? (f.Path, f.Text + copy) : f).ToList();
            Assert.Contains(planted, f => f.Path.Replace('\\', '/') == target);
            Assert.True(SecondLiftProblems(planted).Count > 0, $"the grep is blind to '{copy.Trim()}' in {target}");
        }
    }
}
