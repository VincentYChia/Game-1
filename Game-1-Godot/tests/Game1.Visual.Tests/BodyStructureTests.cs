using System.Text;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// THE STRUCTURAL GUARD (spec 9.4): creature bodies are presentation, and nothing under scripts/body/ may
/// reach into the sim. The code of every file there, with // comments stripped, must not name any of the
/// seven symbols below: the runtime and hitbox systems a body could read or mutate, the kernel step it could
/// drive, the health it could write, the hit it could apply, and the effect budget it must never reserve
/// through (D27: a refused body is an invisible enemy). The PoseInput adapter lives in
/// CombatWorld.Bodies.cs, outside this directory, and only reads.
///
/// A guard that scanned nothing would pass forever, so the scan asserts it found the wave-1 files, and the
/// guard's own matcher is proven able to fail on planted sources below - the project's named defect is a
/// check that cannot fail.
/// </summary>
public class BodyStructureTests
{
    /// <summary>Spec 9.4's list, verbatim.</summary>
    internal static readonly string[] Forbidden =
    {
        "EnemyRuntime", "HitboxSystem", "SweepSystem.Step", "_hitboxes", "CurrentHealth", "ApplyEnemyHit", "VfxBudget",
    };

    /// <summary>Every file W1.0 put in scripts/body/, plus wave 0's. Later waves add files; none removes these.</summary>
    private static readonly string[] WaveOneFiles =
    {
        "BodySocket.cs", "BodyRecipe.cs", "BodyConfig.cs", "BodyGeometry.cs", "BodyMesher.cs", "BodyRig.cs",
        "BodyPose.cs", "BodyResolver.cs", "BodyFixtures.cs",
    };

    private static string BodyDir => Path.Combine(BodyTestGates.GodotRoot, "scripts", "body");

    [Fact]
    public void BodyFilesNameNoSimOrBudgetSymbol()
    {
        Assert.True(Directory.Exists(BodyDir), $"scripts/body/ not found at {BodyDir}");
        var files = Directory.GetFiles(BodyDir, "*.cs", SearchOption.AllDirectories)
                             .OrderBy(f => f, StringComparer.Ordinal).ToArray();
        var names = files.Select(Path.GetFileName).ToHashSet(StringComparer.Ordinal);
        foreach (var expected in WaveOneFiles)
            Assert.True(names.Contains(expected), $"the guard did not see {expected} under {BodyDir}; it would be guarding the wrong tree");

        var violations = Scan(files);
        Assert.True(violations.Count == 0,
            "scripts/body/ must not name sim or budget symbols (spec 9.4):\n  " + string.Join("\n  ", violations));
    }

    // Active from the wave-2 integration (API2 decision 1): BodyShaders.cs exists, and 9.4 guards its flame
    // render_mode from wave 2 on.
    [Fact]
    public void BodyFlameIsMixedUnshadowedAndWritesNoDepth()
    {
        var path = Path.Combine(BodyDir, "BodyShaders.cs");
        Assert.True(File.Exists(path), $"{path} does not exist");
        var problems = FlameRenderModeProblems(File.ReadAllText(path));
        Assert.True(problems.Count == 0, "BodyFlame (spec 3.8, D37): " + string.Join("; ", problems));
    }

    // ---- the guard can fail ---------------------------------------------------------------------------

    [Fact]
    public void GuardFlagsEveryForbiddenTokenPlantedInCode()
    {
        var dir = Directory.CreateTempSubdirectory("bodyguard_");
        try
        {
            var planted = new List<string>();
            for (var i = 0; i < Forbidden.Length; i++)
            {
                var f = Path.Combine(dir.FullName, $"Planted{i}.cs");
                File.WriteAllText(f, $"namespace X;\n// harmless comment\nclass P{i} {{ void M() {{ var v = {Forbidden[i]}; }} }}\n");
                planted.Add(f);
            }
            // One more in a subdirectory: the guard reads the whole tree, not only its top level.
            var sub = Directory.CreateDirectory(Path.Combine(dir.FullName, "nested"));
            var nested = Path.Combine(sub.FullName, "Deep.cs");
            File.WriteAllText(nested, "class D { int h = rt.CurrentHealth; }\n");

            var all = Directory.GetFiles(dir.FullName, "*.cs", SearchOption.AllDirectories);
            var violations = Scan(all);
            for (var i = 0; i < Forbidden.Length; i++)
                Assert.Contains(violations, v => v.StartsWith($"Planted{i}.cs:3:", StringComparison.Ordinal) && v.EndsWith(Forbidden[i], StringComparison.Ordinal));
            Assert.Contains(violations, v => v.StartsWith("Deep.cs:1:", StringComparison.Ordinal));
            Assert.Equal(Forbidden.Length + 1, violations.Count);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void LineCommentsAreStrippedButStringsAndCodeAreNot()
    {
        // Stripped: a // comment and a /// doc comment.
        Assert.Empty(ScanText("A.cs", "int x = 1; // VfxBudget is never reserved (D27)\n/// <see cref=\"EnemyRuntime\"/>\n"));
        // Kept: a string literal is code, and a "//" inside a string (a URL, a res:// path) is not a comment,
        // so a forbidden token after it on the same line is still seen.
        Assert.Single(ScanText("B.cs", "var s = \"_hitboxes\";\n"));
        Assert.Single(ScanText("C.cs", "var u = \"res://body\"; var h = HitboxSystem.X;\n"));
        Assert.Single(ScanText("D.cs", "var u = @\"C:\\\\x\"\"//\"\"\"; ApplyEnemyHit();\n"));
        Assert.Single(ScanText("E.cs", "var q = '\"'; var t = SweepSystem.Step(1); // tail\n"));
        // A raw string literal (how shader sources are written) keeps its content, // included.
        Assert.Single(ScanText("F.cs", "var g = \"\"\"a // b\"\"\"; var e = EnemyRuntime.Z;\n"));
        // A comment that merely mentions a symbol near real code does not hide the code before it.
        Assert.Single(ScanText("G.cs", "CurrentHealth = 0; // reset\n"));
    }

    [Fact]
    public void FlameCheckFailsWhenARenderModeFlagIsMissing()
    {
        const string good = "public static class BodyShaders {\n" +
                            "  public const string BodyFlame = \"\"\"\n" +
                            "shader_type spatial;\n" +
                            "render_mode unshaded, blend_mix, depth_draw_never, cull_disabled, shadows_disabled;\n" +
                            "\"\"\";\n}\n";
        Assert.Empty(FlameRenderModeProblems(good));
        foreach (var flag in new[] { "blend_mix", "depth_draw_never", "shadows_disabled" })
        {
            var bad = good.Replace(flag + ", ", "").Replace(", " + flag, "");
            Assert.DoesNotContain(flag, bad);
            Assert.Contains(FlameRenderModeProblems(bad), p => p.Contains(flag, StringComparison.Ordinal));
        }
        // The pre-amendment additive flame (3.8's printed blend_add) is what review dec-flame-look replaced: a source
        // that goes back to it fails twice over, for the missing blend_mix and for the additive blend itself.
        var additive = good.Replace("blend_mix", "blend_add");
        Assert.Contains(FlameRenderModeProblems(additive), p => p.Contains("lacks blend_mix", StringComparison.Ordinal));
        Assert.Contains(FlameRenderModeProblems(additive), p => p.Contains("declares blend_add", StringComparison.Ordinal));
        // A file with no BodyFlame shader at all fails rather than passing vacuously.
        Assert.NotEmpty(FlameRenderModeProblems("public static class BodyShaders { }"));
    }

    // ---- the guard ------------------------------------------------------------------------------------

    /// <summary>Every forbidden token in the //-stripped code of each file, as "file:line: token".</summary>
    internal static List<string> Scan(IEnumerable<string> files)
    {
        var violations = new List<string>();
        foreach (var f in files)
            violations.AddRange(ScanText(Path.GetFileName(f), File.ReadAllText(f)));
        return violations;
    }

    internal static List<string> ScanText(string name, string source)
    {
        var violations = new List<string>();
        var lines = source.Replace("\r\n", "\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var code = StripLineComment(lines[i]);
            foreach (var token in Forbidden)
                if (code.Contains(token, StringComparison.Ordinal))
                    violations.Add($"{name}:{i + 1}: {token}");
        }
        return violations;
    }

    /// <summary>
    /// The line with its // comment removed. Line-local on purpose: C# strings rarely span lines, and a
    /// lexer that mis-tracked one multi-line literal would otherwise mis-read every line after it. Inside a
    /// string, char literal or /* */ block on this line, "//" is text, not a comment. Regular strings honour
    /// backslash escapes, verbatim strings "" escapes, raw strings close on their own run of quotes. A
    /// multi-line block comment or raw string is read line by line as code - the lenient direction, since
    /// its inner lines are then scanned as they stand.
    /// </summary>
    internal static string StripLineComment(string line)
    {
        var i = 0;
        while (i < line.Length)
        {
            var c = line[i];
            if (c == '/' && i + 1 < line.Length && line[i + 1] == '/') return line[..i];
            if (c == '/' && i + 1 < line.Length && line[i + 1] == '*')
            {
                var end = line.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (end < 0) return line;
                i = end + 2;
                continue;
            }
            if (c == '\'')
            {
                i++;
                while (i < line.Length && line[i] != '\'') i += line[i] == '\\' ? 2 : 1;
                i++;
                continue;
            }
            if (c == '"')
            {
                var run = 0;
                while (i + run < line.Length && line[i + run] == '"') run++;
                if (run >= 3)
                {
                    var close = line.IndexOf(new string('"', run), i + run, StringComparison.Ordinal);
                    if (close < 0) return line;
                    i = close + run;
                    continue;
                }
                var verbatim = i > 0 && (line[i - 1] == '@' || (line[i - 1] == '$' && i > 1 && line[i - 2] == '@'));
                i++;
                while (i < line.Length)
                {
                    if (verbatim && line[i] == '"' && i + 1 < line.Length && line[i + 1] == '"') { i += 2; continue; }
                    if (!verbatim && line[i] == '\\') { i += 2; continue; }
                    if (line[i] == '"') break;
                    i++;
                }
                i++;
                continue;
            }
            i++;
        }
        return line;
    }

    /// <summary>
    /// The BodyFlame half of the guard (spec 3.8, D37, 9.4): the first render_mode statement after the
    /// identifier BodyFlame must declare blend_mix, depth_draw_never and shadows_disabled, and must not declare
    /// blend_add. D37 as amended by the owner (review dec-flame-look, 2026-10-01): the flame is a MIXED-blend
    /// surface with a capped emission colour, because an additive one can only brighten and washed every flame hue
    /// to cream over the pale noon ground; the rest of D37 (no shadow, no depth write) is unchanged and still
    /// guarded here. W2a owns the shader file's layout; if it names the shader differently, this locator is what
    /// it adjusts.
    /// </summary>
    internal static List<string> FlameRenderModeProblems(string source)
    {
        var problems = new List<string>();
        var code = new StringBuilder();
        foreach (var line in source.Replace("\r\n", "\n").Split('\n'))
            code.Append(StripLineComment(line)).Append('\n');
        var text = code.ToString();

        var at = text.IndexOf("BodyFlame", StringComparison.Ordinal);
        if (at < 0) { problems.Add("no BodyFlame shader source found"); return problems; }
        var rm = text.IndexOf("render_mode", at, StringComparison.Ordinal);
        if (rm < 0) { problems.Add("BodyFlame declares no render_mode"); return problems; }
        var semi = text.IndexOf(';', rm);
        var mode = semi < 0 ? text[rm..] : text[rm..semi];
        var flags = mode["render_mode".Length..].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        foreach (var required in new[] { "blend_mix", "depth_draw_never", "shadows_disabled" })
            if (!flags.Contains(required, StringComparer.Ordinal))
                problems.Add($"render_mode lacks {required} (got '{mode.Trim()}')");
        if (flags.Contains("blend_add", StringComparer.Ordinal))
            problems.Add($"render_mode declares blend_add, the pre-amendment additive flame (got '{mode.Trim()}')");
        return problems;
    }
}
