using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// F4 (review4 PLAN row F4, "the shader terms and tables"), HELD BY THE SHADER TEXT as PeopleShaderSourceTests holds the
/// rest of the people shaders: scripts/people/godot/PeopleShaders.cs is engine-bound, so its const strings are resolved
/// with BodyShaders.cs's (ShaderSourceText) and checked as text. What the row's done-when asks of the shader:
/// <list type="bullet">
/// <item>EACH NEW TERM HAS A FOOTPRINT FADE AND A TEST THAT FAILS WITHOUT IT (EveryTermFadesByItsFootprint): the variation
///   per element, the edge wear band, the glimmer line, the sparkles, the tarnish blots, the iridescent turn of the film and
///   the dot each declare a fade of the one law, 1 - smoothstep(0.5, 1, footprint) behind detail_fade_on (the variation an
///   octave earlier, 1 - smoothstep(0.25, 0.5, footprint): a hard-edged step aliases before a band-limited term does, the
///   S2.F4 review's finding 3), and multiply their amplitude by it; each mutation that drops one fade from its use is red;
///   the tarnish fades to its CLAMPED mean (finding 4);</item>
/// <item>WITH EVERY NEW ROW AT IDENTITY THE BLOCK DRAWS AS BEFORE (EveryTermIsOffAtTheIdentity): every term sits inside a
///   branch on its own table amount, which LookFinish.Identity makes zero (Core's LookFinishTests), and the clamp returns
///   its input while refl_clamp.x is 0; each mutation that drops one guard is red. The run's checking policy takes no
///   capture here (review5/PLAN_DELTA section 2), so the "captures equal today's" clause is held by this structure;</item>
/// <item>CLEARCOAT REACHES A T1 LACQUER (ClearcoatReachesATierOneLacquer): the slot's clearcoat is not gated by the tier,
///   evaluated on the two lines' own arithmetic at T1;</item>
/// <item>THE ROLE TABLE REPLACES ink_surface, THE HASH AND THE DOT ARE CORE'S, THE NEW TERMS NEVER EMIT OR READ A CLOCK
///   (TheTablesAndTheirMirrorsAgree).</item>
/// </list>
/// The uniform block under 16,384 B is PeopleShaderSourceTests.TheDetailUniformBlockFitsTheGuaranteedRange (it sizes the
/// composed variants, F4's tables included).
/// </summary>
public class PeopleShaderTermsTests
{
    private static string BodyPath => Path.Combine(BodyTestGates.GodotRoot, "scripts", "body", "BodyShaders.cs");
    private static string PeoplePath => Path.Combine(BodyTestGates.GodotRoot, "scripts", "people", "godot", "PeopleShaders.cs");
    private static string InkPath => Path.Combine(BodyTestGates.GodotRoot, "src", "Game1.Core", "Looks", "Details", "InkRegions.cs");

    private static (string Body, string People) Texts()
    {
        Assert.True(File.Exists(BodyPath), $"no BodyShaders.cs at {BodyPath}");
        Assert.True(File.Exists(PeoplePath), $"no PeopleShaders.cs at {PeoplePath}");
        return (File.ReadAllText(BodyPath), File.ReadAllText(PeoplePath).Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    private static IReadOnlyDictionary<string, string> Resolve(string body, string people) => ShaderSourceText.ResolveAll(body + "\n" + people);

    private static int Count(string text, string part)
    {
        var n = 0;
        for (var at = text.IndexOf(part, StringComparison.Ordinal); at >= 0; at = text.IndexOf(part, at + 1, StringComparison.Ordinal)) n++;
        return n;
    }

    /// <summary>Each term's fade: its declaration (the one law, behind detail_fade_on) and where the amplitude takes it.</summary>
    private static readonly (string Term, string Fade, string Use)[] Fades =
    {
        ("variation per element", "float pd_vfade = mix(1.0, 1.0 - smoothstep(0.25, 0.5, pd_efp), detail_fade_on);",
         "pd_value *= 1.0 + pd_va * (2.0 * pd_vh - 1.0) * pd_vfade;"),
        ("edge wear band", "float pd_wfade = mix(1.0, 1.0 - smoothstep(0.5, 1.0, pd_wfz / pd_ww), detail_fade_on);",
         "* step(-pd_wfz, pd_z) * pd_wfade;"),
        ("glimmer line", "float pd_glfade = mix(1.0, 1.0 - smoothstep(0.5, 1.0, pd_gfz / pd_gw), detail_fade_on);",
         "* step(-pd_gfz, pd_z) * pd_glfade, 0.0, 1.0);"),
        ("sparkles", "float pd_sfade = mix(1.0, 1.0 - smoothstep(0.5, 1.0, pd_sfw), detail_fade_on);",
         "* clamp(pd_gl, 0.0, 1.0) * pd_sfade;"),
        ("tarnish blots", "float pd_tfade = mix(1.0, 1.0 - smoothstep(0.5, 1.0, length(fwidth(pd_tp))), detail_fade_on);",
         "pd_tw = mix(pd_tfar, pd_tnear, pd_tfade) * (1.0 - pd_wear);"),
        ("iridescent film", "float pd_ifade = mix(1.0, 1.0 - smoothstep(0.5, 1.0, fwidth(pd_ip)), detail_fade_on);",
         "vec3 pd_tr = pd_hue(pd_tn, 6.2831853 * pd_ip * pd_ifade);"),
        ("dot (field)", "float pd_fade = mix(1.0, 1.0 - smoothstep(0.5, 1.0, length(fwidth(pd_p))), detail_fade_on);",
         "pd_mask = mix(0.32169908, pd_a.z, pd_fade);"),
        ("dot (band)", "float pd_bfade = mix(1.0, 1.0 - smoothstep(0.5, 1.0, length(fwidth(pd_bp))), detail_fade_on);",
         "pd_motif = mix(0.32169908, pd_bd.z, pd_bfade);"),
    };

    private static List<string> FadeProblems(IReadOnlyDictionary<string, string> all)
    {
        var problems = new List<string>();
        var frag = all["DetailFragment"];
        foreach (var (term, fade, use) in Fades)
        {
            if (Count(frag, fade) != 1) problems.Add($"{term}: its footprint fade '{fade}' is not declared once");
            if (Count(frag, use) != 1) problems.Add($"{term}: its amplitude does not take its fade ('{use}')");
        }
        return problems;
    }

    [Fact]
    public void EveryTermFadesByItsFootprint()
    {
        var (body, people) = Texts();
        Assert.Empty(FadeProblems(Resolve(body, people)));
        // Each fade dropped from its use: red, one term at a time.
        foreach (var (term, fade, use) in Fades)
        {
            var name = fade.Split(' ')[1];
            Assert.Equal(1, Count(people, use));
            var bare = use.Contains(" * " + name, StringComparison.Ordinal) ? use.Replace(" * " + name, "", StringComparison.Ordinal)
                                                                             : use.Replace(name, "1.0", StringComparison.Ordinal);
            Assert.NotEqual(use, bare);
            Assert.True(FadeProblems(Resolve(body, people.Replace(use, bare, StringComparison.Ordinal))).Count > 0, $"{term}: the check is blind to its fade being dropped");
        }
    }

    /// <summary>Each term's guard on its own amount: at the identity (LookFinish.Identity: every slot 0, tier (1, 1, 1, 0),
    /// iridescence 0, ink roughness 0, refl_clamp.x 0) none is taken, so the detail block computes exactly what it did.</summary>
    private static readonly (string Term, string Guard, string Part)[] Guards =
    {
        ("variation", "    if (pd_va > 0.0) {\n", "DetailFragment"),
        ("edge wear", "    if (pd_k0.y > 0.0) {\n", "DetailFragment"),
        ("glimmer", "    if (pd_gl > 0.0) {\n", "DetailFragment"),
        ("sparkles", "        if (pd_tt.w > 0.0) {\n", "DetailFragment"),
        ("metal lift", "    if (pd_k3.w > 0.0) ALBEDO *= ", "DetailFragment"),
        ("film", "    if (pd_fl > 0.0) {\n", "DetailFragment"),
        ("iridescence", "        if (iridescence > 0.0) {\n", "DetailFragment"),
        ("tarnish", "    if (pd_ta > 0.0) {\n", "DetailFragment"),
        ("tarnish roughness", "    if (pd_tw > 0.0) ROUGHNESS = ", "DetailFragment"),
        ("wear roughness", "    if (pd_wear > 0.0) ROUGHNESS *= ", "DetailFragment"),
        ("glimmer finish", "    if (pd_glim > 0.0 || pd_spark > 0.0) {\n", "DetailFragment"),
        ("lacquer clearcoat", "    if (pd_k0.w > 0.0) CLEARCOAT = ", "DetailFragment"),
        ("ink roughness (field)", "            if (pd_rr.w > 0.0) pd_rough *= ", "DetailFragment"),
        ("ink roughness (border)", "        if (pd_brr.w > 0.0) pd_rough *= ", "DetailFragment"),
        ("ink roughness write", "    if (pd_rough != 1.0) ROUGHNESS = ", "DetailFragment"),
        ("reflection clamp", "    if (refl_clamp.x <= 0.0) return g;\n", "PeopleUniforms"),
    };

    private static List<string> GuardProblems(IReadOnlyDictionary<string, string> all)
    {
        var problems = new List<string>();
        foreach (var (term, guard, part) in Guards)
            if (Count(all[part], guard) != 1) problems.Add($"{term}: not inside its guard '{guard.Trim()}' (at the identity it would run)");
        // The identity's own numbers, where the shader holds them: the clamp off by default in the uniform and in C#.
        if (!all["PeopleUniforms"].Contains("uniform vec4 refl_clamp = vec4(0.0, 0.55, 0.0, 1.0);", StringComparison.Ordinal))
            problems.Add("refl_clamp's default is not off (x 0) with the ground unchanged (w 1)");
        // An untiered piece takes the identity tier factors.
        if (!all["DetailFragment"].Contains("vec4 pd_tt = pd_tier >= 1 ? tier_finish[pd_tier - 1] : vec4(1.0, 1.0, 1.0, 0.0);", StringComparison.Ordinal))
            problems.Add("an untiered piece does not take the identity tier terms (1, 1, 1, 0)");
        return problems;
    }

    [Fact]
    public void EveryTermIsOffAtTheIdentity()
    {
        var (body, people) = Texts();
        Assert.Empty(GuardProblems(Resolve(body, people)));
        Assert.Contains("private static Vector4 _reflClamp = new(0f, 0.55f, 0f, 1f);", people, StringComparison.Ordinal);
        foreach (var (term, guard, _) in Guards)
        {
            Assert.Equal(1, Count(people, guard));
            var unguarded = guard.EndsWith("{\n", StringComparison.Ordinal) ? guard[..guard.IndexOf("if (", StringComparison.Ordinal)] + "{\n"
                                                                            : guard.Replace("if (", "if (true || ", StringComparison.Ordinal);
            Assert.NotEmpty(GuardProblems(Resolve(body, people.Replace(guard, unguarded, StringComparison.Ordinal))));
        }
    }

    /// <summary>The two clearcoat lines of the detail block, evaluated as the shader writes them: step 6's T3-T4 garnish
    /// and the slot's lacquer, the larger wins.</summary>
    private static float Clearcoat(int tier, float familyClearcoat, float lacquer, float wear)
    {
        var garnish = familyClearcoat * Math.Clamp(tier - 2f, 0f, 2f) * 0.5f;
        return lacquer > 0f ? Math.Max(garnish, lacquer * (1f - wear)) : garnish;
    }

    [Fact]
    public void ClearcoatReachesATierOneLacquer()
    {
        var (body, people) = Texts();
        var frag = Resolve(body, people)["DetailFragment"];
        const string garnish = "    CLEARCOAT = pd_fam.y * clamp(float(pd_tier) - 2.0, 0.0, 2.0) * 0.5 * pd_amp;\n";
        const string lacquer = "    if (pd_k0.w > 0.0) CLEARCOAT = max(CLEARCOAT, pd_k0.w * (1.0 - pd_wear) * pd_amp);\n";
        Assert.Contains(garnish + lacquer, frag, StringComparison.Ordinal);
        Assert.DoesNotContain("pd_tier", lacquer, StringComparison.Ordinal);
        // T1 lacquer on a metal (family clearcoat 0): before F4 it was 0 at T1 and T2; the slot's lacquer reaches it.
        Assert.Equal(0f, Clearcoat(1, 0.6f, 0f, 0f));
        Assert.Equal(0.5f, Clearcoat(1, 0f, 0.5f, 0f));
        Assert.Equal(0.6f, Clearcoat(4, 0.6f, 0.5f, 0f), 6);
        Assert.Equal(0.25f, Clearcoat(1, 0f, 0.5f, 0.5f), 6);
    }

    [Fact]
    public void TheTablesAndTheirMirrorsAgree()
    {
        var (body, people) = Texts();
        var all = Resolve(body, people);
        var uniforms = all["DetailUniforms"];
        var frag = all["DetailFragment"];
        // The role table replaces FW1's fixed swatches; the finish tables are sized by their tokens; the pattern tables too.
        foreach (var decl in new[] { "uniform vec4 role_table[PD_ROLES];", "uniform vec4 finish_rows[PD_FINISH_VEC4S];", "uniform vec4 tier_finish[4];",
                                     "uniform vec4 pattern_rows[PD_PATTERNS];", "uniform vec4 pattern_scale[PD_PATTERNS];" })
            Assert.Contains(decl, uniforms, StringComparison.Ordinal);
        foreach (var code in new[] { "PeopleDetailCode", "PeopleDetailDitherCode", "PeopleHeldDetailCode" })
        {
            Assert.DoesNotContain("ink_surface", all[code], StringComparison.Ordinal);
            Assert.DoesNotContain(", 0, 28)", all[code], StringComparison.Ordinal);
            Assert.DoesNotContain("[29]", all[code], StringComparison.Ordinal);
        }
        Assert.Contains("vec4 pd_role = role_table[clamp(pd_bs - 1, 0, PD_ROLE_LAST)];", frag, StringComparison.Ordinal);
        Assert.Contains("if (pd_role.w < 0.5) pd_miss = true;", frag, StringComparison.Ordinal);
        Assert.Contains("int pd_slot = clamp(int(pd_fam.w + 0.5) - 1, 0, PD_FINISH_LAST);", frag, StringComparison.Ordinal);
        // The C# side sizes its pattern tables from the vocabulary, never from a literal 29.
        Assert.DoesNotContain("new Vector4[29]", people, StringComparison.Ordinal);
        Assert.DoesNotContain("new float[29]", people, StringComparison.Ordinal);
        Assert.Contains("new Vector4[InkRegions.PatternCount]", people, StringComparison.Ordinal);

        // The integer hash: the shader's constants are Core's FinishTerms.Mix's (both files hold them), so the CPU mirror
        // chooses the same dark rings the GPU draws.
        var ink = File.ReadAllText(InkPath);
        foreach (var k in new[] { "2146121005u", "2221713035u", "2654435761u" })
        {
            Assert.Contains(k, uniforms, StringComparison.Ordinal);
            Assert.Contains(k, ink, StringComparison.Ordinal);
        }
        Assert.Contains("return float(pd_mix(a ^ pd_mix(b ^ pd_mix(c))) >> 8u) / 16777216.0;", uniforms, StringComparison.Ordinal);
        Assert.Contains("(Mix(a ^ Mix(b ^ Mix(c))) >> 8) / 16777216f", ink, StringComparison.Ordinal);
        Assert.Contains("float pd_vh = pd_hash01(uint(255.0 * v_m1.b + 0.5), pd_cell(pd_ec), uint(65536.0 * variation_phase));", frag, StringComparison.Ordinal);

        // The element (the S2.F4 review's blocker): the variation hashes the ring, scale or plate the texel is DRAWN from,
        // pd_element, the mirror of Core's DetailAtlas.OwnerOf, in the coordinates the atlas was sampled in (texels: the
        // sample's tile coordinates times Size). The mirror is held here by its text: the generators' lattice constants
        // (mail rows 16 and columns 32 with the odd row shifted 16, wire mid 11.5 and half-width 3.2, rivet head 3.6 at
        // 0.6, tilt 0.16, z 0.1 + 0.72 / 0.3 + 0.62 / the butt cut; scale radius 16 and reach 24; lamellar columns 16,
        // rows 64 and the 6 overlap) and the kinds' order (DetailAtlas.ElementKinds).
        Assert.Contains("pd_ec = pd_element(pd_ek, pd_eq, pd_eu);", frag, StringComparison.Ordinal);
        Assert.Contains("vec2 pd_eq = pd_es * 256.0;", frag, StringComparison.Ordinal);
        Assert.Equal(256, Game1.Core.Looks.DetailAtlas.Size);
        var element = uniforms[uniforms.IndexOf("vec2 pd_element(", StringComparison.Ordinal)..];
        element = element[..element.IndexOf("float pd_rampint(", StringComparison.Ordinal)];
        foreach (var k in new[] { "q.y / 16.0", "(q.x - sh) / 32.0", "float(c) * 32.0 + 16.0 + sh", "float(r) * 16.0 + 8.0", "- 11.5), 3.2)",
                                  "sqrt(jx * jx * 0.6 + dy * dy), 3.6)", "0.16 * dy / 11.5 * (odd ? 1.0 : -1.0)", "0.1 + (0.72 + tilt) * wire",
                                  "0.3 + 0.62 * head", "abs(dy) < 1.2 && wire > 0.0) z = 0.1 + 0.2 * wire", "abs(dx) > 16.0", "sqrt(256.0 - dx * dx)",
                                  "cy - 24.0", "q.y / 64.0", "top + 70.0", "(r & 1) != 0 ? 8.0 : 0.0", "(q.x - sh) / 16.0", "return floor(q / u);" })
            Assert.Contains(k, element, StringComparison.Ordinal);
        Assert.Equal(new[] { 1, 2, 3, 4 }, Game1.Core.Looks.DetailAtlas.ElementKinds.Take(4));
        Assert.Contains("if (k == 1 || k == 2) {", element, StringComparison.Ordinal);
        Assert.Contains("} else if (k == 3) {", element, StringComparison.Ordinal);
        Assert.Contains("} else if (k == 4) {", element, StringComparison.Ordinal);
        Assert.Contains("new Vector4(_layerScale[layer], DetailAtlas.ElementKinds[layer], DetailAtlas.PeriodTexels[layer].U, 0f)", people, StringComparison.Ordinal);

        // The dot: Core's DotRadius, its square, its ring width and its coverage, in the shader's own numbers.
        Assert.Equal(0.32f, Game1.Core.Looks.DetailAtlas.DotRadius);
        Assert.Equal(0.08f, Game1.Core.Looks.DetailAtlas.DotRingWidth);
        Assert.Contains("float d_in = step(r, 0.32);", uniforms, StringComparison.Ordinal);
        Assert.Contains("max(0.1024 - r * r, 0.0)", uniforms, StringComparison.Ordinal);
        Assert.Contains("abs(length(f) - 0.32) / 0.08", uniforms, StringComparison.Ordinal);
        Assert.Equal(0.32169908, Game1.Core.Looks.DetailAtlas.DotCoverage, 6);
        Assert.Contains("\"dot\"", people[people.IndexOf("AnalyticShapes = {", StringComparison.Ordinal)..], StringComparison.Ordinal);
        // The analytic shape's code is its index in AnalyticShapes: 8 is the dot.
        var shapes = System.Text.RegularExpressions.Regex.Match(people, @"AnalyticShapes = \{([^}]*)\}").Groups[1].Value
            .Split(',').Select(s => s.Trim().Trim('"')).ToList();
        Assert.Equal(8, shapes.IndexOf("dot"));
        Assert.Contains("if (shape == 8) {", uniforms, StringComparison.Ordinal);

        // The reflection clamp is the last line of every lit variant, after the ground, and exempts the glimmer.
        Assert.Contains("RADIANCE = people_clamp(RADIANCE, NORMAL, VIEW, ROUGHNESS, METALLIC, INV_VIEW_MATRIX, people_exempt);", all["GroundFragment"], StringComparison.Ordinal);
        Assert.Contains("people_exempt = max(pd_glim, pd_spark);", frag, StringComparison.Ordinal);
        foreach (var overrides in new[] { "PeopleBodyOverrides", "PeopleHeldOverrides" })
            Assert.Contains("float people_exempt = 0.0;", all[overrides], StringComparison.Ordinal);
        // Static and never emissive (C5, C1): no clock and no EMISSION in the clamp or in the new uniforms' helpers.
        var clampFn = all["PeopleUniforms"][all["PeopleUniforms"].IndexOf("vec4 people_clamp(", StringComparison.Ordinal)..];
        Assert.DoesNotMatch(@"\bTIME\b", clampFn);
        Assert.DoesNotContain("EMISSION", clampFn, StringComparison.Ordinal);
        Assert.DoesNotMatch(@"\bTIME\b", uniforms);
    }
}
