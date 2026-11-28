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
/// REVISION 4 (spec 5.12.7, API.md B5-B10; task F2e): the three DETAIL variants (PeopleDetail, PeopleDetailDither,
/// PeopleHeldDetail) are held the same way, plus what only they carry:
/// <list type="bullet">
/// <item>the lite variants' resolved text is pinned by its SHA-256 (they are held byte-identical: "the lite people variants
///   unchanged"), so the detail work can never leak into the path every LOD1/LOD2 mesh and every headless run draws;</item>
/// <item>each detail variant is composed (LitHeader, Common, PeopleUniforms, DetailUniforms, VertexBody once followed by the
///   channel lines, LitFragmentBody, its overrides, then DetailFragment) and declares the lite variants' instance uniforms in
///   the same order (PersonBody swaps a surface between them);</item>
/// <item>no TIME anywhere in the detail block (D53), no EMISSION written by it (INK never emits, C1; T57's source half) and no
///   SSS_STRENGTH (B6);</item>
/// <item>every region index is read through a FLAT varying (an interpolated one blends two record ids across a triangle);</item>
/// <item>each variant's own text reads people_detail (B10's source half);</item>
/// <item>people_detail is registered by Configure's FIRST statement, guarded by a managed flag (B8), and no variant is built
///   anywhere but BuildDetailShaders, which returns until the registration ran (RV4R-32);</item>
/// <item>every surface family has a pbr row, and every pattern word has an atlas layer, an analytic shape or is plain.</item>
/// </list>
/// Their mutations (a TIME in the block, an EMISSION write from INK, a variant built before the registration, a region
/// index through a non-flat varying) run in memory in TheDetailChecksSeeTheirMutations.
///
/// HOW IT FAILS (spec 5.11's two mutations): drop the <c>BACKLIGHT = vec3(0.0);</c> line from PeopleShaders'
/// PeopleBodyOverrides and PeopleSolidDropsTheEnemyLight turns red; change one character of the copied discard line in
/// PeopleDitherDiscard and DitherDiscardMatchesTheBody turns red. Both are also applied in memory below
/// (TheChecksSeeTheirMutations), so the checks are proven able to fail on every run.
/// </summary>
public class PeopleShaderSourceTests
{
    // FW5 (N19): the uniform-block probe prints every variant's block, line by line, as the record of the probe.
    private readonly Xunit.Abstractions.ITestOutputHelper _out;

    public PeopleShaderSourceTests(Xunit.Abstractions.ITestOutputHelper output) => _out = output;

    private static string BodyPath => Path.Combine(BodyTestGates.GodotRoot, "scripts", "body", "BodyShaders.cs");
    private static string PeoplePath => Path.Combine(BodyTestGates.GodotRoot, "scripts", "people", "godot", "PeopleShaders.cs");

    private static readonly string[] LitPeopleCodes = { "PeopleSolidCode", "PeopleDitherCode", "PeopleHeldCode" };

    /// <summary>Revision 4's detail variants (F2e): composed from the lit people codes' parts, so every check of the lit
    /// variants holds for them too.</summary>
    private static readonly string[] DetailCodes = { "PeopleDetailCode", "PeopleDetailDitherCode", "PeopleHeldDetailCode" };

    private static readonly string[] AllLitCodes = LitPeopleCodes.Concat(DetailCodes).ToArray();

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
        foreach (var code in AllLitCodes)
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
        foreach (var code in AllLitCodes)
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
        // The detail variants too (F2e): PersonBody swaps a surface between a lite and a detail material at the LOD swap,
        // and the instance values written once must land on the same names at the same indices.
        foreach (var code in AllLitCodes) Assert.Equal(solid, Instances(all[code]));
        // Each lit people code is a whole shader whose shared parts are the enemies' own.
        foreach (var code in AllLitCodes)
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

    // =================================================================================================================
    // Revision 4: the detail variants (spec 5.12.7; API.md B5-B10; task F2e)
    // =================================================================================================================

    /// <summary>The lite variants' resolved text by SHA-256: the detail work is three NEW variants and must leave these
    /// byte-identical (spec 5.12.7, F2e's done-when). FW3b re-pinned the three lit ones ONCE, on purpose (W2b's pins were
    /// a7445996..., 8ed528d0..., e092777b...): the owner's CP1 answer "polished-metal-sky" puts the ground a metal sees into
    /// the shared armour-and-weapon shader, and LOD1 and LOD2 draw the lite variants with the same per-vertex metalness the
    /// finish rewrite writes at every level (LookAssembler), so a reflection on the detail levels only would pop polished
    /// plate darker at the 20-tile swap. The one addition is the ground uniforms and people_ground in PeopleUniforms and the
    /// GroundFragment line at the end of each fragment (GroundIsLastAndMetalOnly holds them); Glyph is unchanged.
    /// FW4w re-pinned the same three ONCE more, on purpose (FW3b's pins were 7f4b14e5..., 9acc8150..., 4808bcc1...): the
    /// edge sheen (spec 16 #77, metal at night) lives in people_ground, the one function every lit variant ends with, so
    /// LOD1 and LOD2 keep the moonlit edge the detail levels draw and polished plate does not go flat at the swap. The
    /// addition is sheen_light, sheen_shape and the sheen lines of people_ground (GroundProblems holds them); Glyph is
    /// unchanged.
    /// F4 (review4 PLAN row F4, "reflection clamp in people_ground") re-pinned the same three ONCE more, on purpose (FW4w's
    /// pins were 0b0b265a..., c58a3ea9..., 27f52fbd...): the stylized reflection clamp (the owner's checkpoint-A decision 3)
    /// is a second RADIANCE line in GroundFragment, which every lit variant ends with, so LOD1 and LOD2 clamp a polished
    /// plate exactly as the detail levels do and it does not pop brighter at the 20-tile swap. The addition is refl_clamp
    /// and people_clamp in PeopleUniforms, the clamp line in GroundFragment and `float people_exempt = 0.0;` in both
    /// overrides; refl_clamp defaults to off (x 0, the early return), so a lite variant draws as before
    /// (PeopleShaderTermsTests holds the guard); Glyph is unchanged.</summary>
    private static readonly (string Code, string Sha)[] LiteShas =
    {
        ("PeopleSolidCode", "6219cc9474db3977f807e918690c1ac167b1844c84089252d3b65a0ea133b48c"),
        ("PeopleDitherCode", "34d38a98d26a4e5557d965000735310aac35ec0d174ddbcfd3f215b963e734da"),
        ("PeopleHeldCode", "331c07ced5cf0966aca68f8caa123f00c5163e27325d7555b8822040f8114810"),
        ("GlyphCode", "54cc7078980b6154ce6ea110aa8cd54d4a81370626f2fba3e6d2b9d7a3c45573"),
    };

    private static string Sha(string text)
        => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    [Fact]
    public void TheLiteVariantsAreUnchanged()
    {
        var (body, people) = Texts();
        var all = Resolve(body, people);
        var moved = LiteShas.Where(p => Sha(all[p.Code]) != p.Sha).Select(p => $"{p.Code}: sha {Sha(all[p.Code])}, frozen {p.Sha}").ToList();
        Assert.True(moved.Count == 0, "a lite people variant changed (spec 5.12.7 holds them byte-identical):\n" + string.Join("\n", moved));
    }

    /// <summary>The parts of the detail block, which carry no shared text: what the clock and emission rules read.</summary>
    private static readonly string[] DetailParts = { "DetailUniforms", "DetailVertexLines", "DetailFragment", "HeldSignUniforms", "HeldSignFragment" };

    private static List<string> CompositionProblems(IReadOnlyDictionary<string, string> all)
    {
        var problems = new List<string>();
        foreach (var code in DetailCodes)
        {
            var text = all[code];
            if (!text.StartsWith(all["LitHeader"] + all["Common"] + all["PeopleUniforms"] + all["DetailUniforms"], StringComparison.Ordinal))
                problems.Add($"{code}: does not open with LitHeader + Common + PeopleUniforms + DetailUniforms");
            if (Count(text, all["VertexBody"] + all["DetailVertexLines"]) != 1)
                problems.Add($"{code}: VertexBody followed by the channel lines does not appear exactly once");
            var overrides = code == "PeopleHeldDetailCode" ? all["PeopleHeldOverrides"] : all["PeopleBodyOverrides"];
            if (!text.Contains(all["LitFragmentBody"] + overrides + all["DetailFragment"], StringComparison.Ordinal))
                problems.Add($"{code}: the fragment is not LitFragmentBody, its overrides, then DetailFragment");
        }
        if (!all["PeopleHeldDetailCode"].Contains(all["DetailFragment"] + all["HeldSignFragment"], StringComparison.Ordinal))
            problems.Add("PeopleHeldDetailCode: the sign stamp does not follow the detail block");
        if (!all["PeopleDetailDitherCode"].Contains("void fragment() {" + BodyDiscard(all), StringComparison.Ordinal))
            problems.Add("PeopleDetailDitherCode: its discard prologue is not BodyDitherCode's at the top of its fragment()");
        return problems;
    }

    /// <summary>D53 (no clock but fx.y) and C1 (INK never emits): no TIME and no EMISSION anywhere in the detail block's own
    /// parts, and in each variant no EMISSION write after the detail block starts.</summary>
    private static List<string> ClockAndEmissionProblems(IReadOnlyDictionary<string, string> all)
    {
        var problems = new List<string>();
        var time = new System.Text.RegularExpressions.Regex(@"\bTIME\b");
        foreach (var part in DetailParts)
        {
            if (time.IsMatch(all[part])) problems.Add($"{part}: reads TIME (D53: the body's clock is fx.y, from the CPU)");
            if (all[part].Contains("EMISSION", StringComparison.Ordinal)) problems.Add($"{part}: writes EMISSION (INK never emits, C1; T57)");
            // B6: no SSS on people in v1 (a screen-space pass, +2 ms for one figure: an owner question, never a default).
            if (all[part].Contains("SSS_STRENGTH", StringComparison.Ordinal)) problems.Add($"{part}: writes SSS_STRENGTH (API.md B6: no SSS on people)");
        }
        foreach (var code in DetailCodes)
        {
            var text = all[code];
            var block = text.IndexOf(all["DetailFragment"], StringComparison.Ordinal);
            if (block >= 0 && text.IndexOf("EMISSION", block, StringComparison.Ordinal) >= 0)
                problems.Add($"{code}: EMISSION is written after the detail block starts");
        }
        return problems;
    }

    /// <summary>5.12.4: every region index the block reads (an int(...) of a varying) comes through a FLAT varying.</summary>
    private static List<string> FlatIndexProblems(IReadOnlyDictionary<string, string> all)
    {
        var problems = new List<string>();
        var reads = new System.Text.RegularExpressions.Regex(@"int\((v_\w+)");
        var names = DetailParts.SelectMany(p => reads.Matches(all[p]).Select(m => m.Groups[1].Value)).Distinct().ToList();
        if (!names.Contains("v_field") || !names.Contains("v_border"))
            problems.Add("the block no longer reads the field and border indices as int(v_field) and int(v_border)");
        foreach (var n in names)
            if (!all["DetailUniforms"].Contains($"varying flat float {n};", StringComparison.Ordinal))
                problems.Add($"{n}: read as a region index but not declared 'varying flat float {n};' (an interpolated index blends two records)");
        return problems;
    }

    /// <summary>B10's source half: each variant's OWN text declares the global and its detail block scales by it.</summary>
    private static List<string> GlobalProblems(IReadOnlyDictionary<string, string> all)
    {
        var problems = new List<string>();
        foreach (var code in DetailCodes)
        {
            var text = all[code];
            if (Count(text, "global uniform float people_detail;") != 1) problems.Add($"{code}: does not declare 'global uniform float people_detail;' once");
            var at = text.IndexOf(all["LitFragmentBody"], StringComparison.Ordinal);
            if (at < 0 || !text[at..].Contains("clamp(people_detail, 0.0, 1.0)", StringComparison.Ordinal))
                problems.Add($"{code}: its fragment does not scale the detail amplitude by people_detail");
        }
        return problems;
    }

    /// <summary>RV4R-32 and B8 on the C# text: Configure's first statement registers the global, the guard is the managed
    /// flag under Gate (never the editor-only GetList/GetType/Get), BuildDetailShaders returns until the registration
    /// ran, and no detail code is built anywhere else.</summary>
    internal static List<string> RegistrationProblems(string peopleSource)
    {
        var problems = new List<string>();
        var code = PeopleHookSourceTests.Code(peopleSource);
        var configure = PeopleHookSourceTests.MethodBody(code, "public static void Configure(");
        if (!configure.TrimStart().StartsWith("RegisterPeopleDetail();", StringComparison.Ordinal))
            problems.Add("Configure's first statement is not RegisterPeopleDetail();");
        var reg = configure.IndexOf("RegisterPeopleDetail();", StringComparison.Ordinal);
        var build = configure.IndexOf("BuildDetailShaders(", StringComparison.Ordinal);
        if (build < 0 || build < reg) problems.Add("Configure does not call BuildDetailShaders after RegisterPeopleDetail");
        var register = PeopleHookSourceTests.MethodBody(code, "private static void RegisterPeopleDetail(");
        if (!register.Contains("RenderingServer.GlobalShaderParameterAdd(PPeopleDetail", StringComparison.Ordinal)
            || !register.Contains("if (_detailRegistered", StringComparison.Ordinal) || !register.Contains("_detailRegistered = true;", StringComparison.Ordinal)
            || !register.Contains("lock (Gate)", StringComparison.Ordinal))
            problems.Add("RegisterPeopleDetail is not the managed-flag guarded GlobalShaderParameterAdd under Gate (B8)");
        foreach (var editorOnly in new[] { "GlobalShaderParameterGetList", "GlobalShaderParameterGetType", "GlobalShaderParameterGet(" })
            if (code.Contains(editorOnly, StringComparison.Ordinal)) problems.Add($"{editorOnly} is editor-only on 4.4.1 at run time (B8)");
        var builder = PeopleHookSourceTests.MethodBody(code, "private static void BuildDetailShaders(");
        var guard = builder.IndexOf("if (!_detailRegistered) return;", StringComparison.Ordinal);
        var first = builder.IndexOf("new Shader", StringComparison.Ordinal);
        if (guard < 0 || first < 0 || first < guard) problems.Add("BuildDetailShaders builds a variant before checking the registration");
        foreach (var name in DetailCodes)
        {
            var uses = new System.Text.RegularExpressions.Regex(@"(?<!const string )\b" + name + @"\b").Matches(code).Count;
            var inBuilder = new System.Text.RegularExpressions.Regex(@"\b" + name + @"\b").Matches(builder).Count;
            if (uses != inBuilder) problems.Add($"{name} is used outside BuildDetailShaders ({uses - inBuilder} times): a variant could be built before the registration");
        }
        return problems;
    }

    [Fact]
    public void TheDetailVariantsAreComposed()
    {
        var (body, people) = Texts();
        var problems = CompositionProblems(Resolve(body, people));
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void TheDetailBlockHasNoClockAndNeverEmits()
    {
        var (body, people) = Texts();
        var problems = ClockAndEmissionProblems(Resolve(body, people));
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void RegionIndicesAreFlat()
    {
        var (body, people) = Texts();
        var problems = FlatIndexProblems(Resolve(body, people));
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void EveryDetailVariantReadsTheGlobal()
    {
        var (body, people) = Texts();
        var problems = GlobalProblems(Resolve(body, people));
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void TheGlobalIsRegisteredBeforeAnyVariant()
    {
        var (_, people) = Texts();
        var problems = RegistrationProblems(people);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>Every surface family the channel writer packs (SurfaceChart.SubClasses) has a pbr row in the shipped
    /// material-palette.json, and nothing else does (a row keyed by a material, not a family, would never be read): a
    /// family with no row draws the miss in the game (RF's fix 1). Here, because SubClasses lives beside the channel
    /// writer, outside Core.</summary>
    [Fact]
    public void EverySurfaceFamilyHasAPbrRow()
    {
        var root = Game1.Core.Content.ContentPaths.TryGetContentRoot();
        Assert.False(string.IsNullOrEmpty(root), "no content root");
        var (cfg, warning, notices) = Game1.Core.Looks.MaterialPaletteConfig.Load(root);
        Assert.Null(warning);
        Assert.Empty(notices);
        Assert.Equal(Game1.Godot.SurfaceChart.SubClasses.OrderBy(x => x, StringComparer.Ordinal), cfg.Pbr.Keys.OrderBy(x => x, StringComparer.Ordinal));
    }

    /// <summary>Every field pattern and motif word draws something: an atlas layer (DetailAtlas.LayerIds), an analytic shape
    /// of the block (PeopleShaders.AnalyticShapes, read from its text) or plain; and none is both. A word with neither
    /// would be a region that silently draws nothing.</summary>
    [Fact]
    public void EveryPatternWordHasALayerOrAShape()
    {
        var (_, people) = Texts();
        var m = System.Text.RegularExpressions.Regex.Match(people, @"AnalyticShapes = \{([^}]*)\}");
        Assert.True(m.Success, "PeopleShaders.AnalyticShapes not found");
        var shapes = System.Text.RegularExpressions.Regex.Matches(m.Groups[1].Value, "\"([^\"]*)\"").Select(x => x.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        var words = Game1.Core.Looks.GearGrammar.FieldPatterns.Concat(Game1.Core.Looks.GearGrammar.Motifs).ToList();
        Assert.Equal(29, words.Count);
        var none = words.Where(w => w != "plain" && Game1.Core.Looks.DetailAtlas.LayerIndex(w) < 0 && !shapes.Contains(w)).ToList();
        Assert.True(none.Count == 0, "pattern words with no layer and no analytic shape: " + string.Join(", ", none));
        var both = words.Where(w => Game1.Core.Looks.DetailAtlas.LayerIndex(w) >= 0 && shapes.Contains(w)).ToList();
        Assert.True(both.Count == 0, "pattern words with a layer AND a shape (one table, never two): " + string.Join(", ", both));
    }

    /// <summary>JF: the region bounds wrap with their chart. pd_inside tests u, u + wrap and u - wrap for a record with a
    /// wrap (InkRegion.Wrap, the packed record's third vec4's z), and both the field and the border read it, so a record
    /// across the chart's theta seam draws on both sides of it (SurfaceChartTests' vertex half).</summary>
    private static List<string> WrapProblems(IReadOnlyDictionary<string, string> all)
    {
        var problems = new List<string>();
        var text = string.Concat(DetailParts.Select(p => all[p]));
        foreach (var call in new[] { "pd_inside(pd_r0, pd_r2.z, pd_uv)", "pd_inside(pd_b0, pd_b2.z, pd_uv)" })
            if (!text.Contains(call, StringComparison.Ordinal)) problems.Add($"the detail block does not call {call}: a region would ignore its chart's wrap");
        foreach (var shift in new[] { "uv.x + wrap", "uv.x - wrap" })
            if (!text.Contains(shift, StringComparison.Ordinal)) problems.Add($"pd_inside never tests {shift}: a record across the theta seam draws one side only");
        return problems;
    }

    [Fact]
    public void RegionBoundsWrapWithTheirChart()
    {
        var (body, people) = Texts();
        var problems = WrapProblems(Resolve(body, people));
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>The motif and pattern samples the detail block must take in the chart's OWN (u, v): the atlas field, the
    /// analytic field, the atlas band and the analytic band.</summary>
    private static readonly string[] ChartUvSamples =
    {
        "vec3(pd_uv / pd_period, pd_pr.x)", "vec2 pd_p = pd_uv / pd_period;",
        "vec3(pd_uv / max(pd_b1.w, 1e-4) * pattern_scale[pd_bpc].x, pd_bpr.x)", "vec2 pd_bp = pd_uv / max(pd_b1.w, 1e-4);",
    };

    /// <summary>
    /// FW6 (fold-in plan 5.3): what makes a joined record draw exactly as its members. InkRegions.JoinFootprints joins one
    /// piece's records of one drawing whose rectangles together are a rectangle, and that is lossless only while the
    /// fragment reads a record's bounds (the first vec4, pd_r0 and pd_b0) in pd_inside alone - a rectangle test - and
    /// samples every motif and pattern in the chart's own (u, v), never relative to the rectangle (a joined flute run
    /// would otherwise restart its pattern's phase at the run's new edge). One line per break. The held sign stamp's
    /// centre (HeldSignFragment's pd_s0) is the one other reader of a record's bounds; held items build their table
    /// through the flat InkRegions.Build, which never joins.
    /// </summary>
    private static List<string> JoinProblems(IReadOnlyDictionary<string, string> all)
    {
        var problems = new List<string>();
        var frag = all["DetailFragment"];
        foreach (var (name, decl) in new[] { ("pd_r0", "vec4 pd_r0 = ink_regions[pd_fr * 3];"), ("pd_b0", "vec4 pd_b0 = ink_regions[pd_br * 3];") })
        {
            if (Count(frag, decl) != 1)
            {
                problems.Add($"the detail fragment does not read a record's bounds as '{decl}' once");
                continue;
            }
            var reads = Count(frag, name) - 1;
            var inside = Count(frag, $"pd_inside({name},");
            if (reads != inside)
                problems.Add($"a record's bounds ({name}) are read {reads - inside} time(s) outside pd_inside: a record FW6 joined would draw differently from its members");
        }
        foreach (var sample in ChartUvSamples)
            if (!frag.Contains(sample, StringComparison.Ordinal))
                problems.Add($"the detail fragment no longer samples '{sample}' in the chart's own (u, v): a joined run would restart its pattern at its new edge");
        return problems;
    }

    [Fact]
    public void AJoinedRecordDrawsAsItsMembers()
    {
        var (body, people) = Texts();
        var lf = people.Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Empty(JoinProblems(Resolve(body, lf)));

        // A band's motif sampled relative to its rectangle: red.
        const string band = "vec2 pd_bp = pd_uv / max(pd_b1.w, 1e-4);";
        Assert.Equal(1, Count(lf, band));
        Assert.NotEmpty(JoinProblems(Resolve(body, lf.Replace(band, "vec2 pd_bp = (pd_uv - pd_b0.xz) / max(pd_b1.w, 1e-4);", StringComparison.Ordinal))));

        // A field record's bounds read outside pd_inside (its centre, as the held stamp reads its cartouche's): red.
        const string field = "        vec4 pd_r1 = ink_regions[pd_fr * 3 + 1];\n";
        Assert.Equal(1, Count(lf, field));
        Assert.NotEmpty(JoinProblems(Resolve(body, lf.Replace(field, field + "        float pd_mid = 0.5 * (pd_r0.x + pd_r0.y);\n", StringComparison.Ordinal))));
    }

    /// <summary>F2e's four mutations of spec 14.1.3.1, applied to the texts in memory; each must turn its check red.</summary>
    /// <summary>The detail variants' table sizes as tokens (FW1, review-2 notes N16 item 3 and N17): the region array and
    /// every region test name InkRegions' tokens, the sign stamp's array and clamp name the shape tokens, and no literal
    /// count of JF's (48 vec4, 16 records, 208 floats, 25 the last row) is left; one line per variant that breaks it.</summary>
    private static List<string> TableSizeProblems(IReadOnlyDictionary<string, string> all)
    {
        var problems = new List<string>();
        foreach (var code in DetailCodes)
        {
            var text = all[code];
            if (!text.Contains("uniform vec4 ink_regions[PD_INK_VEC4S];", StringComparison.Ordinal))
                problems.Add($"{code}: the region array is not sized by PD_INK_VEC4S (Game1.Core.Looks.InkRegions.MaxRecords x 3)");
            if (Count(text, "< PD_INK_RECORDS") < 2)
                problems.Add($"{code}: the field and border region tests do not both compare with PD_INK_RECORDS");
            foreach (var literal in new[] { "ink_regions[48]", "< 16)", "< 16 ", "shape_profile[208]", "clamp(s, 0, 25)" })
                if (text.Contains(literal, StringComparison.Ordinal))
                    problems.Add($"{code}: a literal table size '{literal}' is left (it can drift from the table it reads)");
            if (code == "PeopleHeldDetailCode")
            {
                if (!text.Contains("uniform vec4 shape_profile[PD_SHAPE_VEC4S];", StringComparison.Ordinal))
                    problems.Add($"{code}: the sign stamp's array is not sized by PD_SHAPE_VEC4S (two vec4 per loaded shape word)");
                if (!text.Contains("clamp(s, 0, PD_SHAPE_LAST)", StringComparison.Ordinal))
                    problems.Add($"{code}: the sign stamp's index does not clamp to PD_SHAPE_LAST (the loaded rows' last)");
            }
        }
        return problems;
    }

    /// <summary>
    /// FW1 (review-2 notes N16 item 3 and N17): the detail variants take their table sizes from the one source of each -
    /// Game1.Core.Looks.InkRegions.MaxRecords for the region array and its tests, the loaded visual-rows.json for the sign stamp - through
    /// Game1.Core.Looks.InkRegions.ComposeShader, which PeopleShaders runs at configure: so 64 records reach every region test, and a 27th
    /// shape word gets its own row (54 vec4, clamp 26) instead of wearing row 25's outline. JF's literals put back are
    /// red. Request F2b-3: the fragment draws a record's fixed surface swatch where its line is on.
    /// </summary>
    [Fact]
    public void TheDetailTablesAreSizedFromTheirSources()
    {
        var (body, people) = Texts();
        var all = Resolve(body, people);
        Assert.Empty(TableSizeProblems(all));
        foreach (var code in DetailCodes)
        {
            var text = Game1.Core.Looks.InkRegions.ComposeShader(all[code], 27);
            Assert.Contains($"uniform vec4 ink_regions[{Game1.Core.Looks.InkRegions.MaxRecords * 3}];", text, StringComparison.Ordinal);
            Assert.Equal(Count(all[code], "< PD_INK_RECORDS"), Count(text, $"< {Game1.Core.Looks.InkRegions.MaxRecords}"));
            Assert.DoesNotContain("PD_INK_", text, StringComparison.Ordinal);
            Assert.DoesNotContain("PD_SHAPE_", text, StringComparison.Ordinal);
            if (code == "PeopleHeldDetailCode")
            {
                Assert.Contains("uniform vec4 shape_profile[54];", text, StringComparison.Ordinal);
                Assert.Contains("clamp(s, 0, 26)", text, StringComparison.Ordinal);
            }
        }
        // JF's literal sizes as a fixture: red.
        var jf = Resolve(body, people.Replace("uniform vec4 ink_regions[PD_INK_VEC4S];", "uniform vec4 ink_regions[48];", StringComparison.Ordinal)
                                     .Replace("pd_fr < PD_INK_RECORDS", "pd_fr < 16", StringComparison.Ordinal)
                                     .Replace("clamp(s, 0, PD_SHAPE_LAST)", "clamp(s, 0, 25)", StringComparison.Ordinal));
        var red = TableSizeProblems(jf);
        Assert.Contains(red, p => p.Contains("PD_INK_VEC4S", StringComparison.Ordinal));
        Assert.Contains(red, p => p.Contains("PD_SHAPE_LAST", StringComparison.Ordinal));
        // F2b-3: the border pass reads the record's surface code (its fourth float of the third vec4) and draws the swatch.
        // F4 (PLAN row F4): the swatch is the look's role table's row (FW1's three fixed roles are its first rows), sized
        // by PD_ROLES (LookFinish.MaxRoles), its finish from the slot the role names.
        var detail = all["PeopleDetailCode"];
        Assert.Contains("uniform vec4 role_table[PD_ROLES];", detail, StringComparison.Ordinal);
        Assert.Contains("int pd_bs = int(pd_b2.w + 0.5);", detail, StringComparison.Ordinal);
        Assert.Contains("vec4 pd_role = role_table[clamp(pd_bs - 1, 0, PD_ROLE_LAST)];", detail, StringComparison.Ordinal);
        Assert.Contains("pd_surf = pd_role.rgb;", detail, StringComparison.Ordinal);
        Assert.Contains($"uniform vec4 role_table[{Game1.Core.Looks.LookFinish.MaxRoles}];", Game1.Core.Looks.InkRegions.ComposeShader(detail, 26), StringComparison.Ordinal);
    }

    // ---- FW5: the detail material's uniform block under Vulkan's guaranteed range (review-2 note N19) -----------------

    /// <summary>
    /// The bytes a composed shader's material uniform block takes, laid out as Godot 4.4.1 lays a ShaderMaterial's
    /// uniforms out (servers/rendering/shader_compiler.cpp, std140): every <c>uniform</c> that is not a sampler, not
    /// <c>instance</c> (the per-instance buffer) and not <c>global</c> (the global buffer), in declaration order; a
    /// scalar 4 B at 4, a vec2 8 at 8, a vec3 12 at 16, a vec4 16 at 16, a matN N x 16 at 16; an ARRAY of N elements is
    /// its element size x N rounded up to a multiple of 16 N (so a float array takes 16 B per element, the stride the
    /// detail shader's comment on shape_profile names) at alignment 16; the whole rounded up to 16. One line per uniform
    /// in <paramref name="lines"/>, so a reader can see where the bytes go. A declaration this cannot size is a throw
    /// (a silent 0 would pass the bound for free).
    /// </summary>
    private static int UniformBlockBytes(string shader, List<string>? lines = null)
    {
        var decl = new System.Text.RegularExpressions.Regex(@"^\s*(instance\s+|global\s+)?uniform\s+(\w+)\s+(\w+)\s*(\[\s*(\d+)\s*\])?", System.Text.RegularExpressions.RegexOptions.Multiline);
        var offset = 0;
        foreach (System.Text.RegularExpressions.Match m in decl.Matches(shader))
        {
            var scope = m.Groups[1].Value.Trim();
            var type = m.Groups[2].Value;
            var name = m.Groups[3].Value;
            if (scope.Length > 0 || type.StartsWith("sampler", StringComparison.Ordinal)) continue;
            var (size, align) = type switch
            {
                "float" or "int" or "uint" or "bool" => (4, 4),
                "vec2" or "ivec2" or "uvec2" or "bvec2" => (8, 8),
                "vec3" or "ivec3" or "uvec3" or "bvec3" => (12, 16),
                "vec4" or "ivec4" or "uvec4" or "bvec4" => (16, 16),
                "mat2" => (32, 16), "mat3" => (48, 16), "mat4" => (64, 16),
                _ => throw new InvalidOperationException($"uniform {type} {name}: a type this layout cannot size"),
            };
            if (m.Groups[5].Success)
            {
                var n = int.Parse(m.Groups[5].Value, System.Globalization.CultureInfo.InvariantCulture);
                size *= n;
                var stride = 16 * n;
                if (size % stride != 0) size += stride - size % stride;
                align = 16;
            }
            if (offset % align != 0) offset += align - offset % align;
            lines?.Add($"{offset,6}  {size,6}  {type} {name}{(m.Groups[5].Success ? "[" + m.Groups[5].Value + "]" : "")}");
            offset += size;
        }
        if (offset % 16 != 0) offset += 16 - offset % 16;
        return offset;
    }

    /// <summary>The detail shader text composed as ComposeShader composes it but at <paramref name="records"/> records
    /// (the probe's two candidates and the red fixture), the sign stamp at the shipped 26 words.</summary>
    private static string ComposeAt(string code, int records)
        => code.Replace(Game1.Core.Looks.InkRegions.TokInkVec4s, (records * 3).ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
               .Replace(Game1.Core.Looks.InkRegions.TokInkRecords, records.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
               .Replace(Game1.Core.Looks.InkRegions.TokInkMiss, Game1.Core.Looks.InkRegions.MissByte.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
               .Replace(Game1.Core.Looks.InkRegions.TokShapeVec4s, "52", StringComparison.Ordinal)
               .Replace(Game1.Core.Looks.InkRegions.TokShapeLast, "25", StringComparison.Ordinal)
               // F4: the pattern, role and finish tables at their one source each, as ComposeShader writes them.
               .Replace(Game1.Core.Looks.InkRegions.TokPatternLast, (Game1.Core.Looks.InkRegions.PatternCount - 1).ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
               .Replace(Game1.Core.Looks.InkRegions.TokPatterns, Game1.Core.Looks.InkRegions.PatternCount.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
               .Replace(Game1.Core.Looks.InkRegions.TokRoleLast, (Game1.Core.Looks.LookFinish.MaxRoles - 1).ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
               .Replace(Game1.Core.Looks.InkRegions.TokRoles, Game1.Core.Looks.LookFinish.MaxRoles.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
               .Replace(Game1.Core.Looks.InkRegions.TokFinishVec4s, (Game1.Core.Looks.LookFinish.MaxSlots * Game1.Core.Looks.LookFinish.Vec4sPerSlot).ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
               .Replace(Game1.Core.Looks.InkRegions.TokFinishLast, (Game1.Core.Looks.LookFinish.MaxSlots - 1).ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);

    /// <summary>
    /// FW5 (review-2 note N19 item 1, the probe; RV4R2-62): every detail variant's material uniform block, with the INK
    /// table at Game1.Core.Looks.InkRegions.MaxRecords (252) and every other uniform the variant declares (family_pbr and
    /// its three sisters, the pattern tables, the roles and tier edges, the sign stamp's two vec4 per word), stays at or
    /// under the 16,384 bytes every Vulkan device guarantees for one uniform buffer range
    /// (Game1.Core.Looks.InkRegions.GuaranteedUniformBlockBytes), laid out as Godot lays it out (UniformBlockBytes). The
    /// two candidates N19 named are both printed (252: 12,096 B of table; 192: 9,216 B), so the record of the probe is this
    /// test's output, and the largest that fits is the one MaxRecords holds. The fixture: the same variant composed with
    /// a table that overruns the bound by one vec4 is red, so the check is proven able to fail, and a later uniform added
    /// to the variants that pushes the block over turns this red on the next run instead of failing on the least device.
    /// </summary>
    [Fact]
    public void TheDetailUniformBlockFitsTheGuaranteedRange()
    {
        var (body, people) = Texts();
        var all = Resolve(body, people);
        var bound = Game1.Core.Looks.InkRegions.GuaranteedUniformBlockBytes;
        Assert.Equal(16384, bound);
        var largest = 0;
        foreach (var code in DetailCodes)
        {
            var composed = Game1.Core.Looks.InkRegions.ComposeShader(all[code], 26);
            var lines = new List<string>();
            var bytes = UniformBlockBytes(composed, lines);
            var at252 = UniformBlockBytes(ComposeAt(all[code], 252));
            var at192 = UniformBlockBytes(ComposeAt(all[code], 192));
            _out.WriteLine($"[fw5-probe] {code}: uniform block {bytes} B at MaxRecords {Game1.Core.Looks.InkRegions.MaxRecords} (252: {at252} B, 192: {at192} B; bound {bound} B)");
            foreach (var l in lines) _out.WriteLine("    " + l);
            Assert.Contains(lines, l => l.Contains($"vec4 ink_regions[{Game1.Core.Looks.InkRegions.MaxRecords * 3}]", StringComparison.Ordinal));
            Assert.True(bytes <= bound, $"{code}: the uniform block is {bytes} B, over the guaranteed {bound} B");
            Assert.True(at192 < at252 && at252 - at192 == 60 * Game1.Core.Looks.InkRegions.BytesPerRecord);
            largest = Math.Max(largest, bytes);
            // The rest of the block beside the table: the records that fit are (bound - rest) / 48, and MaxRecords is
            // the largest of N19's two candidates that does.
            var rest = bytes - Game1.Core.Looks.InkRegions.TableBytes;
            var fit = (bound - rest) / Game1.Core.Looks.InkRegions.BytesPerRecord;
            Assert.True(fit >= 252, $"{code}: only {fit} records fit beside the variant's other {rest} B; 252 does not");
            // The red fixture: one vec4 past the bound.
            var over = (bound - rest) / 16 + 1;
            var red = UniformBlockBytes(ComposeAt(all[code], 1).Replace("vec4 ink_regions[3]", $"vec4 ink_regions[{over}]", StringComparison.Ordinal));
            Assert.True(red > bound, $"{code}: the fixture at {over} vec4 reads {red} B, not over {bound}");
        }
        _out.WriteLine($"[fw5-probe] the largest detail block at MaxRecords: {largest} B of {bound} B");
        // The layout rules themselves, on a text whose answer is known by hand: a float, a vec3 (aligned 16), a float
        // array of 3 (16 per element), a vec4 array of 2, an instance and a global uniform (not in the block), a sampler.
        const string toy = "uniform float a;\nuniform vec3 b;\nuniform float c[3];\ninstance uniform vec4 d;\nglobal uniform float e;\nuniform sampler2DArray f : filter_linear;\nuniform vec4 g[2];\nuniform int h = 1;\n";
        Assert.Equal(4 + 12 + 16 + 48 + 32 + 4 + 12, UniformBlockBytes(toy));
    }

    [Fact]
    public void TheDetailChecksSeeTheirMutations()
    {
        var (body, people) = Texts();
        var lf = people.Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Empty(ClockAndEmissionProblems(Resolve(body, lf)));
        Assert.Empty(FlatIndexProblems(Resolve(body, lf)));
        Assert.Empty(RegistrationProblems(lf));
        Assert.Empty(CompositionProblems(Resolve(body, lf)));

        // 1. A TIME in the detail block.
        const string amp = "    float pd_amp = clamp(people_detail, 0.0, 1.0);\n";
        Assert.Equal(1, Count(lf, amp));
        Assert.NotEmpty(ClockAndEmissionProblems(Resolve(body, lf.Replace(amp, amp + "    float pd_t0 = TIME;\n", StringComparison.Ordinal))));

        // 2. An emissive write from INK (T57's source half).
        const string ink = "    ALBEDO *= clamp(pd_value, 0.0, 2.0);\n";
        Assert.Equal(1, Count(lf, ink));
        Assert.NotEmpty(ClockAndEmissionProblems(Resolve(body, lf.Replace(ink, ink + "    EMISSION += ALBEDO * (pd_bright - 1.0);\n", StringComparison.Ordinal))));

        // 3. A variant built before GlobalShaderParameterAdd: Configure builds one ahead of the registration...
        const string first = "        RegisterPeopleDetail();\n";
        Assert.Equal(1, Count(lf, first));
        Assert.NotEmpty(RegistrationProblems(lf.Replace(first, "        _detailShader ??= new Shader { Code = PeopleDetailCode };\n" + first, StringComparison.Ordinal)));
        // ...or the builder loses its guard.
        Assert.NotEmpty(RegistrationProblems(lf.Replace("            if (!_detailRegistered) return;\n", "", StringComparison.Ordinal)));

        // 4. A region index read through a non-flat varying.
        Assert.NotEmpty(FlatIndexProblems(Resolve(body, lf.Replace("varying flat float v_field;", "varying float v_field;", StringComparison.Ordinal))));

        // 5 (JF). The bounds test losing its wrap.
        Assert.Empty(WrapProblems(Resolve(body, lf)));
        const string wrapLine = "        if (wrap > 0.0) inu = max(inu, max(pd_inu(b, uv.x + wrap, fw.x), pd_inu(b, uv.x - wrap, fw.x)));\n";
        Assert.Equal(1, Count(lf, wrapLine));
        Assert.NotEmpty(WrapProblems(Resolve(body, lf.Replace(wrapLine, "", StringComparison.Ordinal))));
    }

    // =================================================================================================================
    // FW3b: the ground a metal sees, and the energy membrane (the owner's CP1 answers, 2026-10-16)
    // =================================================================================================================

    private static readonly string[] MembraneCodes = { "MembraneCode", "MembraneDetailCode" };

    /// <summary>The ground reflection's source rules: every lit people fragment ENDS with GroundFragment (so it reads the
    /// pixel's final normal, roughness and metallic: after the overrides, the detail block and the sign stamp), it sets
    /// RADIANCE through people_ground, whose blend is weighted by METALLIC (skin, cloth and leather keep the sky: "only
    /// people's gear and held weapons change"), and it writes no EMISSION (it is reflected light, never a glow).</summary>
    private static List<string> GroundProblems(IReadOnlyDictionary<string, string> all)
    {
        var problems = new List<string>();
        var ground = all["GroundFragment"];
        if (!ground.Contains("RADIANCE = people_ground(NORMAL, VIEW, ROUGHNESS, METALLIC, INV_VIEW_MATRIX);", StringComparison.Ordinal))
            problems.Add("GroundFragment does not set RADIANCE from people_ground with the pixel's final METALLIC");
        if (ground.Contains("EMISSION", StringComparison.Ordinal)) problems.Add("GroundFragment writes EMISSION (a reflection never glows)");
        if (!all["PeopleUniforms"].Contains("clamp(ground_strength * down * metal, 0.0, 1.0)", StringComparison.Ordinal))
            problems.Add("people_ground's blend is not weighted by the surface's metalness");
        // FW4w: the edge sheen is weighted by metalness and the fresnel edge, and with its blend at 0 the function returns
        // FW3b's vec4 exactly (so a palette without the row draws FW3b's metal).
        if (!all["PeopleUniforms"].Contains("float ws = clamp(sheen_shape.x * metal * pow(1.0 - clamp(abs(dot(n, view)), 0.0, 1.0), max(sheen_shape.y, 1.0)), 0.0, 1.0);", StringComparison.Ordinal))
            problems.Add("people_ground's edge sheen is not weighted by the surface's metalness and its fresnel edge");
        if (!all["PeopleUniforms"].Contains("if (ws <= 0.0) return vec4(ground_light, wg);", StringComparison.Ordinal))
            problems.Add("people_ground does not return FW3b's ground term exactly when the edge sheen is off");
        foreach (var code in AllLitCodes)
            if (!all[code].EndsWith(ground + "}\n", StringComparison.Ordinal))
                problems.Add($"{code}: GroundFragment is not the last statement of its fragment");
        foreach (var code in new[] { "GlyphCode", "MembraneCode", "MembraneDetailCode" })
            if (all[code].Contains("RADIANCE", StringComparison.Ordinal)) problems.Add($"{code}: sets RADIANCE (only the lit gear variants see the ground)");
        return problems;
    }

    /// <summary>The energy membrane's source rules: a transparent, two-sided, shadowless film (blend_mix, depth_draw_never,
    /// cull_disabled, shadows_disabled), with the lit variants' instance uniforms in their order (the film is surface 1 of
    /// the same GeometryInstance), no clock, the detail variant reading the part's chart (CUSTOM2.xy) and the lite one the
    /// pattern's mean, both drawing one fragment tail.</summary>
    private static List<string> MembraneProblems(IReadOnlyDictionary<string, string> all)
    {
        var problems = new List<string>();
        static string[] Instances(string code)
            => code.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("instance uniform", StringComparison.Ordinal)).ToArray();
        var solid = Instances(all["PeopleSolidCode"]);
        var time = new System.Text.RegularExpressions.Regex(@"\bTIME\b");
        foreach (var code in MembraneCodes)
        {
            var text = all[code];
            if (!text.Contains("render_mode blend_mix, depth_draw_never, cull_disabled, shadows_disabled", StringComparison.Ordinal))
                problems.Add($"{code}: not a transparent, two-sided, shadowless film");
            if (!Instances(text).SequenceEqual(solid)) problems.Add($"{code}: its instance uniforms are not the lit variants' in their order");
            if (time.IsMatch(text)) problems.Add($"{code}: reads TIME (D53)");
            if (!text.Contains(all["MembraneFragmentTail"], StringComparison.Ordinal)) problems.Add($"{code}: does not draw the shared membrane tail");
        }
        if (!all["MembraneDetailCode"].Contains("v_mchart = CUSTOM2.xy;", StringComparison.Ordinal)
            || !all["MembraneDetailCode"].Contains("float line = pm_pattern(membrane_pattern, v_mchart", StringComparison.Ordinal))
            problems.Add("MembraneDetailCode: its pattern does not ride the part's chart (CUSTOM2.xy)");
        if (all["MembraneCode"].Contains("CUSTOM2", StringComparison.Ordinal) || !all["MembraneCode"].Contains("float line = membrane_line_mean;", StringComparison.Ordinal))
            problems.Add("MembraneCode: the lite film reads a channel LOD1 and LOD2 do not carry, or draws something other than the pattern's mean");
        // FW4w: the saturation gain never passes full saturation (pm_gain capped at 1 / s, so no channel goes negative), the
        // glow is drawn from the white-hot edge colour, and the veins' own glow rides the (faded) line.
        if (!all["MembraneFragmentHead"].Contains("float pm_gain = pm_s > 0.0 ? min(membrane_saturate, 1.0 / pm_s) : 1.0;", StringComparison.Ordinal))
            problems.Add("MembraneFragmentHead: the film's saturation gain is not capped at full saturation");
        var tail = all["MembraneFragmentTail"];
        if (!tail.Contains("EMISSION = hot * glow", StringComparison.Ordinal) || !tail.Contains("+ membrane_vein_emit * line;", StringComparison.Ordinal))
            problems.Add("MembraneFragmentTail: the glow is not the edge-whitened colour with the veins' own glow");
        return problems;
    }

    /// <summary>The family look's two halves agree (FW3b): the detail block's row grain fades to 0.2734375 of its depth and
    /// LookAssembler's LOD1/LOD2 bake uses 35/128 (the mean of the trough profile cos^8, 35/128 = 0.2734375), and the block
    /// mixes the family's cavity colour by its share times the pattern's hole depth, as the bake's mean does. A drifted
    /// constant would make the coat change value at the 20-tile swap.
    ///
    /// FW3b's second pass (D188, R6: the villager muted transform after every tint): the block caps the composed look at
    /// look_sat_cap AFTER the tint and cavity mix, only where the family has a look and the piece is tiered
    /// (pd_ft.w * pd_amp), with the bake's arithmetic (ApplyLook through CapSaturation); and both halves take a villager's
    /// muted tint and cavity from the one place, PbrRow.LookHexes, so the drawn LOD0 and the baked LOD1 mute alike.</summary>
    private static List<string> FamilyLookProblems(IReadOnlyDictionary<string, string> all, string assembler)
    {
        var problems = new List<string>();
        var detail = all["DetailFragment"];
        if (!detail.Contains("pd_grain = mix(0.2734375, pd_gc * pd_gc * pd_gc * pd_gc, pd_gfade) * pd_resp.z;", StringComparison.Ordinal))
            problems.Add("DetailFragment: the row grain does not fade to its mean (0.2734375 of its depth, cos^8's)");
        if (!detail.Contains("float pd_into = clamp(pd_resp.w * pd_hole + pd_grain, 0.0, 1.0) * pd_amp;", StringComparison.Ordinal))
            problems.Add("DetailFragment: the cavity colour's share is not cavityMix x the hole depth plus the grain");
        if (!assembler.Contains("(float)row.GrainContrast * 35f / 128f", StringComparison.Ordinal))
            problems.Add("LookAssembler.FamilyLookMean: the bake's grain mean is not 35/128");
        const string Mix = "ALBEDO = mix(pd_tinted, pd_seen, pd_into);";
        const string Gate = "if (look_sat_cap < 1.0 && pd_ft.w * pd_amp > 0.0) {";
        const string Cap = "if (pd_msat > look_sat_cap) ALBEDO = srgb2lin(vec3(pd_mx) - (vec3(pd_mx) - pd_ms) * (look_sat_cap / pd_msat));";
        if (!all["DetailUniforms"].Contains("uniform float look_sat_cap = 1.0;", StringComparison.Ordinal))
            problems.Add("DetailUniforms: no look_sat_cap (1, no cap, unless a villager's material sets it)");
        var mixAt = detail.IndexOf(Mix, StringComparison.Ordinal);
        var gateAt = detail.IndexOf(Gate, StringComparison.Ordinal);
        var capAt = detail.IndexOf(Cap, StringComparison.Ordinal);
        if (gateAt < 0 || capAt < 0)
            problems.Add("DetailFragment: a villager's family look is not capped at look_sat_cap where the family has a look (D20 after the tint, D188)");
        else if (mixAt < 0 || gateAt < mixAt || capAt < gateAt)
            problems.Add("DetailFragment: the villager's cap runs before the family look's tint and cavity mix (it must run after, D188, R6)");
        if (!assembler.Contains("row.LookHexes(muted ? Muted : null)", StringComparison.Ordinal))
            problems.Add("LookAssembler.FamilyLookMean: a muted look's tint and cavity do not come from PbrRow.LookHexes with the muted rule");
        if (!assembler.Contains("CapSaturation(One(c.R, l.TintR, l.CavR), One(c.G, l.TintG, l.CavG), One(c.B, l.TintB, l.CavB), l.SatCap)", StringComparison.Ordinal))
            problems.Add("LookAssembler.ApplyLook: the bake does not cap the composed look at its SatCap");
        return problems;
    }

    /// <summary>FW3b's second pass: the detail shader's family tables for a villager's material (FamilyTints and
    /// FamilyCavities with its muted rule) take the tint and cavity from PbrRow.LookHexes, the bake's source, and a muted
    /// material is registered before its first apply (so it never draws a frame with the player's tables).</summary>
    private static List<string> MutedTableProblems(string people)
    {
        var problems = new List<string>();
        if (!people.Contains("Linear(r.LookHexes(muted).Tint)", StringComparison.Ordinal) || !people.Contains("r.LookHexes(muted).Cavity is { } hex", StringComparison.Ordinal))
            problems.Add("PeopleShaders.FamilyTints/FamilyCavities: a villager's tables do not come from PbrRow.LookHexes with the muted rule");
        var reg = people.IndexOf("if (muted is not null) _mutedOf.AddOrUpdate(m, muted);", StringComparison.Ordinal);
        var first = reg < 0 ? -1 : people.IndexOf("ApplyDetail(m);", reg, StringComparison.Ordinal);
        if (reg < 0 || first < 0 || people.LastIndexOf("var m = new ShaderMaterial { Shader = shader, ResourceName = name };", reg, StringComparison.Ordinal) < 0)
            problems.Add("PeopleShaders.NewDetailLocked: a muted material is not registered before its first apply");
        return problems;
    }

    private static string AssemblerText()
    {
        var path = Path.Combine(BodyTestGates.GodotRoot, "scripts", "people", "LookAssembler.cs");
        Assert.True(File.Exists(path), $"no LookAssembler.cs at {path}");
        return File.ReadAllText(path);
    }

    [Fact]
    public void TheFamilyLookAgreesWithItsBake()
    {
        var (body, people) = Texts();
        var asm = AssemblerText();
        var problems = FamilyLookProblems(Resolve(body, people), asm);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        // Its mutations: the shader's mean drifts, and the bake's.
        Assert.NotEmpty(FamilyLookProblems(Resolve(body, people.Replace("mix(0.2734375, pd_gc", "mix(0.25, pd_gc", StringComparison.Ordinal)), asm));
        Assert.NotEmpty(FamilyLookProblems(Resolve(body, people), asm.Replace("35f / 128f", "0.25f", StringComparison.Ordinal)));
        // FW3b's second pass: the villager's cap dropped from the shader or from the bake; the muted tables or the muted bake
        // colours taken unmuted. Each is red.
        var lf = people.Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.NotEmpty(FamilyLookProblems(Resolve(body, lf.Replace("if (pd_msat > look_sat_cap) ALBEDO", "if (pd_msat > 9.0) ALBEDO", StringComparison.Ordinal)), asm));
        Assert.NotEmpty(FamilyLookProblems(Resolve(body, people), asm.Replace(", l.SatCap)", ", 1f)", StringComparison.Ordinal)));
        Assert.Empty(MutedTableProblems(lf));
        Assert.NotEmpty(MutedTableProblems(lf.Replace("Linear(r.LookHexes(muted).Tint)", "Linear(r.Tint)", StringComparison.Ordinal)));
        Assert.NotEmpty(MutedTableProblems(lf.Replace("if (muted is not null) _mutedOf.AddOrUpdate(m, muted);", "", StringComparison.Ordinal)));
        Assert.NotEmpty(FamilyLookProblems(Resolve(body, people), asm.Replace("row.LookHexes(muted ? Muted : null)", "row.LookHexes(null)", StringComparison.Ordinal)));
    }

    [Fact]
    public void GroundIsLastAndMetalOnly()
    {
        var (body, people) = Texts();
        var problems = GroundProblems(Resolve(body, people));
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void TheMembraneIsAFilmOnTheChart()
    {
        var (body, people) = Texts();
        var problems = MembraneProblems(Resolve(body, people));
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void TheFw3bChecksSeeTheirMutations()
    {
        var (body, people) = Texts();
        var lf = people.Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Empty(GroundProblems(Resolve(body, lf)));
        Assert.Empty(MembraneProblems(Resolve(body, lf)));
        string One(string what)
        {
            Assert.Equal(1, Count(lf, what));
            return what;
        }
        // 1. The blend loses its metal weight (skin and cloth would mirror the ground).
        var weight = One("clamp(ground_strength * down * metal, 0.0, 1.0)");
        Assert.NotEmpty(GroundProblems(Resolve(body, lf.Replace(weight, "clamp(ground_strength * down, 0.0, 1.0)", StringComparison.Ordinal))));
        // 2. The ground line moves ahead of the detail block (it would read the pre-detail roughness).
        var order = One("{\" + LitFragmentBody + PeopleBodyOverrides + DetailFragment + GroundFragment + @\"}");
        Assert.NotEmpty(GroundProblems(Resolve(body, lf.Replace(order, "{\" + LitFragmentBody + PeopleBodyOverrides + GroundFragment + DetailFragment + @\"}", StringComparison.Ordinal))));
        // 3. The ground line glows.
        var line = One("    RADIANCE = people_ground(NORMAL, VIEW, ROUGHNESS, METALLIC, INV_VIEW_MATRIX);\n");
        Assert.NotEmpty(GroundProblems(Resolve(body, lf.Replace(line, line + "    EMISSION += ground_light * METALLIC;\n", StringComparison.Ordinal))));
        // 4. The film's pattern stops riding the chart.
        var chart = One("    v_mchart = CUSTOM2.xy;\n");
        Assert.NotEmpty(MembraneProblems(Resolve(body, lf.Replace(chart, "", StringComparison.Ordinal))));
        // 5. The film reads a clock.
        var head = One("    float edge = pow(1.0 - nv, max(membrane_edge_power, 1e-3));");
        Assert.NotEmpty(MembraneProblems(Resolve(body, lf.Replace(head, head + "\n    float pm_t = TIME;", StringComparison.Ordinal))));
        // 6. The film casts a shadow (shadows_disabled dropped).
        var mode = One("render_mode blend_mix, depth_draw_never, cull_disabled, shadows_disabled,");
        Assert.NotEmpty(MembraneProblems(Resolve(body, lf.Replace(mode, "render_mode blend_mix, depth_draw_never, cull_disabled,", StringComparison.Ordinal))));
    }

    /// <summary>FW4w's source rules, each red on its mutation: the edge sheen loses its metal weight (cloth would get a
    /// rim); the sheen-off early return goes (a palette without the row would no longer draw FW3b's metal); the sheen
    /// writes EMISSION (a glow, which the owner forbids at night); the film's saturation gain loses its cap; the motes'
    /// hash reads the clock.</summary>
    [Fact]
    public void TheFw4wChecksSeeTheirMutations()
    {
        var (body, people) = Texts();
        var lf = people.Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.Empty(GroundProblems(Resolve(body, lf)));
        Assert.Empty(MembraneProblems(Resolve(body, lf)));
        string One(string what)
        {
            Assert.Equal(1, Count(lf, what));
            return what;
        }
        var sheen = One("float ws = clamp(sheen_shape.x * metal * pow(");
        Assert.NotEmpty(GroundProblems(Resolve(body, lf.Replace(sheen, "float ws = clamp(sheen_shape.x * pow(", StringComparison.Ordinal))));
        var early = One("    if (ws <= 0.0) return vec4(ground_light, wg);\n");
        Assert.NotEmpty(GroundProblems(Resolve(body, lf.Replace(early, "", StringComparison.Ordinal))));
        var line = One("    RADIANCE = people_ground(NORMAL, VIEW, ROUGHNESS, METALLIC, INV_VIEW_MATRIX);\n");
        Assert.NotEmpty(GroundProblems(Resolve(body, lf.Replace(line, line + "    EMISSION += sheen_light * METALLIC;\n", StringComparison.Ordinal))));
        var cap = One("min(membrane_saturate, 1.0 / pm_s)");
        Assert.NotEmpty(MembraneProblems(Resolve(body, lf.Replace(cap, "membrane_saturate", StringComparison.Ordinal))));
        var mote = One("float mh = fract(sin(mc.x * 127.1 + mc.y * 311.7) * 43758.5453);");
        Assert.NotEmpty(MembraneProblems(Resolve(body, lf.Replace(mote, "float mh = fract(sin(mc.x * 127.1 + mc.y * 311.7 + TIME) * 43758.5453);", StringComparison.Ordinal))));
    }
}
