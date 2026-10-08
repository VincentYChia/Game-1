using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// THE PEOPLE SHADERS, HELD BY THEIR TEXT (PEOPLE_AND_GEAR_BUILD_SPEC 5.11, task W2b).
///
/// scripts/people/godot/PeopleShaders.cs is engine-bound and linked into no test project, so this reads it AS TEXT, together
/// with scripts/body/BodyShaders.cs whose constants it composes from (LitHeader, Common, VertexBody, LitFragmentBody), and
/// resolves every `const string` through ShaderSourceText, exactly as ShaderSourceUnchanged reads the enemy shaders (section
/// 10.5). What it asserts, each a sentence of spec 5.11:
/// <list type="bullet">
/// <item>PeopleSolid and PeopleHeld set <c>BACKLIGHT = vec3(0.0)</c> AFTER the shared LitFragmentBody (which back-lights from
///   CUSTOM0.a, the people glint slot code), and so does PeopleDither;</item>
/// <item>their EMISSION assignment after it has no <c>v_m0.r * emit_max</c> term (CUSTOM0.r is the hum mask for people), the
///   hum term is multiplied by <c>hum.a</c> (a hum part with hum.a = 0 emits nothing) and the mark term by <c>mark_light</c>;</item>
/// <item>every people vertex() contains VertexBody's text exactly once (composed, never copied), and PeopleSolid's is
///   VertexPlain's text exactly;</item>
/// <item>PeopleDither's discard prologue equals BodyDitherCode's byte for byte (the one deliberate copy, fact 72);</item>
/// <item>every lit people variant declares the same instance uniforms in the same order (Godot numbers them by declaration
///   order; a body whose surface swaps between Solid and Dither must find each at one index);</item>
/// <item>the five BodyShaders constants PeopleShaders reuses are declared internal (W2b's one edit there).</item>
/// </list>
///
/// HOW IT FAILS (spec 5.11's two mutations): drop the <c>BACKLIGHT = vec3(0.0);</c> line from PeopleShaders'
/// PeopleBodyOverrides and PeopleSolidDropsTheEnemyLight turns red; change one character of the copied discard line in
/// PeopleDitherDiscard and DitherDiscardMatchesTheBody turns red. Both are also applied in memory below
/// (TheChecksSeeTheirMutations), so the checks are proven able to fail on every run.
/// </summary>
public class PeopleShaderSourceTests
{
    private static string BodyPath => Path.Combine(BodyTestGates.GodotRoot, "scripts", "body", "BodyShaders.cs");
    private static string PeoplePath => Path.Combine(BodyTestGates.GodotRoot, "scripts", "people", "godot", "PeopleShaders.cs");

    private static readonly string[] LitPeopleCodes = { "PeopleSolidCode", "PeopleDitherCode", "PeopleHeldCode" };

    private static (string Body, string People) Texts()
    {
        Assert.True(File.Exists(BodyPath), $"no BodyShaders.cs at {BodyPath}");
        Assert.True(File.Exists(PeoplePath), $"no PeopleShaders.cs at {PeoplePath}");
        return (File.ReadAllText(BodyPath), File.ReadAllText(PeoplePath));
    }

    /// <summary>Every const string of both files, resolved together: PeopleShaders names BodyShaders' constants unqualified
    /// (it imports them with `using static`), so the two files are one namespace of constants to the resolver.</summary>
    private static IReadOnlyDictionary<string, string> Resolve(string body, string people)
        => ShaderSourceText.ResolveAll(body + "\n" + people);

    // ---- the checks, as functions of the two texts, so the mutations can be run against them in memory ----------------

    /// <summary>The fragment text after the shared LitFragmentBody, which is where the people overrides must sit.</summary>
    private static string AfterShared(IReadOnlyDictionary<string, string> all, string code)
    {
        var text = all[code];
        var shared = all["LitFragmentBody"];
        var at = text.IndexOf(shared, StringComparison.Ordinal);
        Assert.True(at >= 0, $"{code} does not contain LitFragmentBody's text: it must be composed from it (spec 5.11)");
        return text[(at + shared.Length)..];
    }

    private static List<string> BacklightProblems(IReadOnlyDictionary<string, string> all)
    {
        var problems = new List<string>();
        foreach (var code in LitPeopleCodes)
            if (!AfterShared(all, code).Contains("BACKLIGHT = vec3(0.0);", StringComparison.Ordinal))
                problems.Add($"{code}: no 'BACKLIGHT = vec3(0.0);' after LitFragmentBody, so CUSTOM0.a (the glint slot code) back-lights the body");
        return problems;
    }

    /// <summary>The EMISSION assignment after the shared body: from "EMISSION =" to its semicolon.</summary>
    private static string Emission(IReadOnlyDictionary<string, string> all, string code)
    {
        var tail = AfterShared(all, code);
        var at = tail.IndexOf("EMISSION =", StringComparison.Ordinal);
        Assert.True(at >= 0, $"{code} reassigns no EMISSION after LitFragmentBody (spec 5.11)");
        var end = tail.IndexOf(';', at);
        return tail[at..end];
    }

    private static List<string> EmissionProblems(IReadOnlyDictionary<string, string> all)
    {
        var problems = new List<string>();
        foreach (var code in LitPeopleCodes)
        {
            var e = Emission(all, code);
            if (e.Contains("v_m0.r * emit_max", StringComparison.Ordinal))
                problems.Add($"{code}: EMISSION keeps the enemy term v_m0.r * emit_max (CUSTOM0.r is the hum mask for people)");
            if (!e.Contains("hum.rgb * step(0.5, v_m0.r) * hum.a", StringComparison.Ordinal))
                problems.Add($"{code}: the hum term is not multiplied by hum.a");
            if (!e.Contains("mark.rgb * mark.a * mark_light", StringComparison.Ordinal))
                problems.Add($"{code}: the mark term is not multiplied by mark_light");
            if (!e.Contains("flash.rgb * flash.a + rim.rgb * rim.a * fres", StringComparison.Ordinal))
                problems.Add($"{code}: EMISSION lost the shared flash and status-rim terms");
        }
        return problems;
    }

    /// <summary>BodyDitherCode's discard prologue: everything between its "void fragment() {" and LitFragmentBody.</summary>
    private static string BodyDiscard(IReadOnlyDictionary<string, string> all)
    {
        var dither = all["BodyDitherCode"];
        var open = dither.IndexOf("void fragment() {", StringComparison.Ordinal);
        var shared = dither.IndexOf(all["LitFragmentBody"], StringComparison.Ordinal);
        Assert.True(open >= 0 && shared > open, "BodyDitherCode no longer reads 'void fragment() {' + discard + LitFragmentBody");
        var prologue = dither[(open + "void fragment() {".Length)..shared];
        Assert.Contains("discard;", prologue, StringComparison.Ordinal);
        return prologue;
    }

    private static List<string> DiscardProblems(IReadOnlyDictionary<string, string> all)
    {
        var problems = new List<string>();
        var prologue = BodyDiscard(all);
        var people = all["PeopleDitherCode"];
        if (!people.Contains("void fragment() {" + prologue, StringComparison.Ordinal))
            problems.Add("PeopleDither's discard prologue is not BodyDitherCode's, byte for byte, at the top of its fragment()");
        return problems;
    }

    private static int Count(string text, string part)
    {
        var n = 0;
        for (var at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + 1, StringComparison.Ordinal)) n++;
        return n;
    }

    // ---- the facts --------------------------------------------------------------------------------------------------

    [Fact]
    public void PeopleSolidDropsTheEnemyLight()
    {
        var (body, people) = Texts();
        var problems = BacklightProblems(Resolve(body, people));
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void EmissionIsThePeopleTermsOnly()
    {
        var (body, people) = Texts();
        var problems = EmissionProblems(Resolve(body, people));
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void DitherDiscardMatchesTheBody()
    {
        var (body, people) = Texts();
        var problems = DiscardProblems(Resolve(body, people));
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void EveryVertexIsComposedFromTheBodyOnce()
    {
        var (body, people) = Texts();
        var all = Resolve(body, people);
        var vertexBody = all["VertexBody"];
        foreach (var code in LitPeopleCodes)
        {
            Assert.Equal(1, Count(all[code], "void vertex()"));
            Assert.True(Count(all[code], vertexBody) == 1, $"{code}: VertexBody's text appears {Count(all[code], vertexBody)} times, want exactly once");
        }
        // Spec 5.11: PeopleSolid and PeopleHeld add no people line, so their vertex() IS VertexPlain's text.
        Assert.Contains(all["VertexPlain"], all["PeopleSolidCode"], StringComparison.Ordinal);
        Assert.Contains(all["VertexPlain"], all["PeopleHeldCode"], StringComparison.Ordinal);
        // PeopleDither writes VERTEX_MODEL first, as BodyDitherCode does.
        Assert.Contains("VERTEX_MODEL = VERTEX;" + vertexBody, all["PeopleDitherCode"], StringComparison.Ordinal);
    }

    [Fact]
    public void TheLitVariantsDeclareOneUniformOrder()
    {
        var (body, people) = Texts();
        var all = Resolve(body, people);
        static string[] Instances(string code)
            => code.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("instance uniform", StringComparison.Ordinal)).ToArray();
        var solid = Instances(all["PeopleSolidCode"]);
        // Common's five, then the people's: nine of Godot's sixteen (spec 5.8 plus span, PeopleShaders' comment).
        Assert.Equal(new[] { "lean", "flash", "rim", "state", "fx", "mark", "hum", "glint", "span" },
                     solid.Select(l => l.Split(' ')[3]).ToArray());
        foreach (var code in LitPeopleCodes) Assert.Equal(solid, Instances(all[code]));
        // Each lit people code is a whole shader whose shared parts are the enemies' own.
        foreach (var code in LitPeopleCodes)
        {
            Assert.StartsWith(all["LitHeader"], all[code], StringComparison.Ordinal);
            Assert.Contains(all["Common"], all[code], StringComparison.Ordinal);
            Assert.Contains("void fragment() {", all[code], StringComparison.Ordinal);
            Assert.DoesNotContain("\r", all[code], StringComparison.Ordinal);
        }
        Assert.Contains("unshaded", all["GlyphCode"], StringComparison.Ordinal);
    }

    [Fact]
    public void TheReusedBodyConstantsAreInternal()
    {
        var (body, _) = Texts();
        foreach (var name in new[] { "LitHeader", "Common", "VertexBody", "VertexPlain", "LitFragmentBody" })
            Assert.Contains($"internal const string {name} = ", body, StringComparison.Ordinal);
    }

    /// <summary>Spec 5.11's two mutations, applied to the texts in memory: each must make its check report the defect, so the
    /// checks above can fail on every run, not only when someone remembers to mutate the file.</summary>
    [Fact]
    public void TheChecksSeeTheirMutations()
    {
        var (body, people) = Texts();
        const string backlight = "    BACKLIGHT = vec3(0.0);\n";
        var lf = people.Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Contains(backlight, lf, StringComparison.Ordinal);
        var noBacklight = lf.Replace(backlight, "", StringComparison.Ordinal);
        Assert.NotEmpty(BacklightProblems(Resolve(body, noBacklight)));

        const string discardLine = "if (h < max(state.z * (0.5 + 0.5 * v_m1.b), state.w)) discard;";
        Assert.Equal(1, Count(lf, discardLine));
        var oneChar = lf.Replace(discardLine, discardLine.Replace("0.5 + 0.5", "0.5 + 0.6", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.NotEmpty(DiscardProblems(Resolve(body, oneChar)));

        // And the emission check sees the enemy term put back.
        var enemyEmission = lf.Replace("EMISSION = flash.rgb", "EMISSION = base * v_m0.r * emit_max * fx.x + flash.rgb", StringComparison.Ordinal);
        Assert.NotEmpty(EmissionProblems(Resolve(body, enemyEmission)));
    }
}
