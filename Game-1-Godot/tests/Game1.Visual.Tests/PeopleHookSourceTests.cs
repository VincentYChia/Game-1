using System.Text.RegularExpressions;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// THE FOUNDATION'S HOOKS, HELD BY THEIR TEXT (people spec 5.8, 14.1.2.5; review 2, RV4R2-13 and RV4R2-18; task F2e).
///
/// WHY. <c>PersonBody.cs</c> and <c>PeopleLab.cs</c> are the Foundation's and frozen for both tracks (spec 14.1.2.4), yet the
/// weapons track must attach, re-LOD, re-cell and pose its held nodes on every body (WE5, in <c>PersonBody.Held.cs</c>) and
/// both tracks must dress PeopleLab's figures (AR4h's layered gear through <c>ComposeWorn</c>, WE2h's held items through
/// <c>ComposeHeld</c>). F2e gave each moment a partial method, declared once and called once at its site; until a track
/// implements one, C# deletes the call, so the body and the lab behave exactly as before. A hook whose call is lost (a
/// refactor that drops <c>OnPosed(input.Dt);</c>) compiles, runs and silently never reaches the track's code; only a check
/// of the text sees it. Both files are engine-bound and linked into no test project, so this reads them AS TEXT, comments
/// stripped, and asserts for each hook: one declaration (<c>partial void Name(</c> ending in <c>;</c>), exactly one call,
/// and that call inside the method the spec names (and, where order matters, after or before its anchor line).
///
/// HOW IT FAILS: delete any one call (for example <c>OnLodChanged(_lod);</c> from SwapLod, or <c>ComposeHeld(f, ctx, held);</c>
/// from ComposeLook) and its case turns red; <see cref="TheChecksSeeTheirMutations"/> applies one mutation per hook in
/// memory on every run, so the checks are proven able to fail.
/// </summary>
public class PeopleHookSourceTests
{
    private static string PersonBodyPath => Path.Combine(BodyTestGates.GodotRoot, "scripts", "people", "godot", "PersonBody.cs");
    private static string LabPath => Path.Combine(BodyTestGates.GodotRoot, "scripts", "tools", "PeopleLab.cs");
    private static string LabArmorPath => Path.Combine(BodyTestGates.GodotRoot, "scripts", "tools", "PeopleLab.Armor.cs");

    /// <summary>One hook: its name, the method its single call must sit in, and an anchor the call must follow (or, when
    /// <see cref="Before"/>, precede) inside that method; null when the position inside the method does not matter.</summary>
    public sealed record Hook(string Name, string Method, string? Anchor, bool Before = false);

    /// <summary>PersonBody's five (spec 5.8): at the end of Attach (after the look is pinned), after every LOD swap in
    /// SwapLod, when the cell changes in ApplyCell, after the bones are written in Tick, and before a look's nodes are freed
    /// in TrySwapPending.</summary>
    public static readonly Hook[] BodyHooks =
    {
        new("OnLookAttached", "private void Attach(", "Pin(asset.MeshKey);"),
        new("OnLodChanged", "private bool SwapLod(", "_lodNotified = now;"),
        new("OnCellChanged", "private void ApplyCell(", "_cell = frame.Cell;"),
        new("OnPosed", "public void Tick(", "WriteBones(solver);"),
        new("OnDetached", "private void TrySwapPending(", "_skeleton?.QueueFree();", Before: true),
    };

    /// <summary>PeopleLab's two figure hooks (spec 14.1.2.5): both in ComposeLook, after the figure's context took its own
    /// paths (WithPaths), the worn hook before the held one, and both before the pieces are finished.</summary>
    public static readonly Hook[] LabHooks =
    {
        new("ComposeWorn", "private LookRecipe ComposeLook(", "CoreLookSteps.Finish(", Before: true),
        new("ComposeHeld", "private LookRecipe ComposeLook(", "CoreLookSteps.Finish(", Before: true),
    };

    /// <summary>The code with every comment removed (line comments and /// docs; the files use no block comments), so a
    /// hook named in prose never counts as a call.</summary>
    internal static string Code(string text)
        => string.Join("\n", text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Select(StripLineComment));

    private static string StripLineComment(string line)
    {
        var inString = false;
        for (var i = 0; i < line.Length - 1; i++)
        {
            if (line[i] == '"' && (i == 0 || line[i - 1] != '\\')) inString = !inString;
            if (!inString && line[i] == '/' && line[i + 1] == '/') return line[..i];
        }
        return line;
    }

    /// <summary>The body of the method whose signature starts with <paramref name="signature"/>: from its opening brace to the
    /// matching close, by brace counting (the code has no braces inside strings at these sites). Empty when absent.</summary>
    internal static string MethodBody(string code, string signature)
    {
        var at = code.IndexOf(signature, StringComparison.Ordinal);
        if (at < 0) return "";
        var open = code.IndexOf('{', at);
        if (open < 0) return "";
        var depth = 0;
        for (var i = open; i < code.Length; i++)
        {
            if (code[i] == '{') depth++;
            else if (code[i] == '}' && --depth == 0) return code[(open + 1)..i];
        }
        return "";
    }

    /// <summary>Every problem with one hook in <paramref name="code"/> (comments stripped); empty is green.</summary>
    internal static List<string> Problems(string code, Hook h)
    {
        var problems = new List<string>();
        var decl = new Regex(@"\bpartial\s+void\s+" + Regex.Escape(h.Name) + @"\s*\([^)]*\)\s*;");
        var declarations = decl.Matches(code).Count;
        if (declarations != 1) problems.Add($"{h.Name}: declared {declarations} times (want one 'partial void {h.Name}(...);')");
        var withoutDecl = decl.Replace(code, "");
        var call = new Regex(@"(?<![\w.])" + Regex.Escape(h.Name) + @"\s*\(");
        var calls = call.Matches(withoutDecl).Count;
        if (calls != 1) problems.Add($"{h.Name}: called {calls} times (want exactly one call site)");
        var body = MethodBody(code, h.Method);
        if (body.Length == 0) { problems.Add($"{h.Name}: no method '{h.Method}' to hold its call"); return problems; }
        var site = call.Match(body);
        if (!site.Success) { problems.Add($"{h.Name}: its call is not inside '{h.Method}...'"); return problems; }
        if (h.Anchor is { } anchor)
        {
            var a = body.IndexOf(anchor, StringComparison.Ordinal);
            if (a < 0) problems.Add($"{h.Name}: '{h.Method}...' no longer has its anchor '{anchor}'");
            else if (h.Before ? site.Index > a : site.Index < a)
                problems.Add($"{h.Name}: its call must come {(h.Before ? "before" : "after")} '{anchor}' in '{h.Method}...'");
        }
        return problems;
    }

    private static string Read(string path)
    {
        Assert.True(File.Exists(path), $"no {Path.GetFileName(path)} at {path}");
        return File.ReadAllText(path);
    }

    public static IEnumerable<object[]> BodyCases() => BodyHooks.Select(h => new object[] { h.Name });
    public static IEnumerable<object[]> LabCases() => LabHooks.Select(h => new object[] { h.Name });

    [Theory]
    [MemberData(nameof(BodyCases))]
    public void EachPersonBodyHookIsDeclaredAndCalledOnceAtItsSite(string name)
    {
        var problems = Problems(Code(Read(PersonBodyPath)), BodyHooks.Single(h => h.Name == name));
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Theory]
    [MemberData(nameof(LabCases))]
    public void EachFigureHookIsDeclaredAndCalledOnceInComposeLook(string name)
    {
        var problems = Problems(Code(Read(LabPath)), LabHooks.Single(h => h.Name == name));
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>The figure hooks' contract around the calls (spec 14.1.2.5): every figure composes on its OWN paths
    /// (ctx.WithPaths from its GearPath and HeldPath, Details and Layers carried), RaceFig carries the four new members,
    /// the worn hook runs before the held one, the held list reaches the look, and today's worn-family loop lives in the
    /// armor partial (ComposeLook no longer reads f.Worn itself), so the moved loop is the only one.</summary>
    [Fact]
    public void TheFigureHooksComposeOnTheFiguresOwnPaths()
    {
        var lab = Code(Read(LabPath));
        var compose = MethodBody(lab, "private LookRecipe ComposeLook(");
        Assert.Contains("_ctx!.WithPaths(f.GearPath, f.HeldPath, _ctx.Details, _ctx.Layers)", compose, StringComparison.Ordinal);
        Assert.True(compose.IndexOf("ComposeWorn(", StringComparison.Ordinal) < compose.IndexOf("ComposeHeld(", StringComparison.Ordinal),
                    "ComposeWorn must run before ComposeHeld");
        Assert.Contains("Held = held.Count == 0 ? Array.Empty<HeldLook>() : held.ToArray()", compose, StringComparison.Ordinal);
        Assert.DoesNotContain("f.Worn", compose, StringComparison.Ordinal);
        foreach (var member in new[] { "string? GearSpec = null", "string? HeldSpec = null",
                                       "GearPathMode GearPath = GearPathMode.Legacy", "HeldPathMode HeldPath = HeldPathMode.Legacy" })
            Assert.Contains(member, lab, StringComparison.Ordinal);
        var armor = Code(Read(LabArmorPath));
        var worn = MethodBody(armor, "partial void ComposeWorn(");
        Assert.Contains("f.Worn is not { } worn", worn, StringComparison.Ordinal);
        Assert.Contains("pieces.AddRange(gear.Pieces);", worn, StringComparison.Ordinal);
        Assert.Contains("chestSplay = gear.ChestSplay;", worn, StringComparison.Ordinal);
    }

    /// <summary>A set may carry its own stage builder (the details set's synthetic mesh), and the capture run calls it.</summary>
    [Fact]
    public void ASetsOwnStageIsCalledByTheCaptureRun()
    {
        var lab = Code(Read(LabPath));
        Assert.Contains("public Func<Task<IReadOnlyList<string>>>? Stage { get; init; }", lab, StringComparison.Ordinal);
        Assert.Matches(new Regex(@"if \(set\.Stage is not \{ \} stage\) continue;"), lab);
        Assert.Matches(new Regex(@"errors = await stage\(\);"), lab);
    }

    /// <summary>One mutation per hook, in memory: the call deleted (each case must go red), and for the anchored hooks the
    /// call moved to the wrong side of its anchor.</summary>
    [Fact]
    public void TheChecksSeeTheirMutations()
    {
        var body = Code(Read(PersonBodyPath));
        var lab = Code(Read(LabPath));
        foreach (var (code, hooks) in new[] { (body, BodyHooks), (lab, LabHooks) })
            foreach (var h in hooks)
            {
                Assert.Empty(Problems(code, h));
                var call = new Regex(@"(?<![\w.])(?<!void\s)" + Regex.Escape(h.Name) + @"\s*\([^;]*\);");
                var decl = new Regex(@"\bpartial\s+void\s+" + Regex.Escape(h.Name) + @"\s*\([^)]*\)\s*;");
                // Delete the call (the declaration is masked first so the regex cannot take it).
                var masked = decl.Replace(code, "@@DECL@@");
                Assert.Single(call.Matches(masked));
                var mutated = call.Replace(masked, "", 1).Replace("@@DECL@@", decl.Match(code).Value, StringComparison.Ordinal);
                Assert.NotEmpty(Problems(mutated, h));
                // A second call anywhere else is red too (one call site, never two).
                Assert.NotEmpty(Problems(code + "\nvoid Extra() { " + h.Name + "(default!); }\n", h));
            }
        // The poser hook moved before the bones are written: red.
        var early = body.Replace("WriteBones(solver);", "@@W@@", StringComparison.Ordinal)
                        .Replace("OnPosed(input.Dt);", "", StringComparison.Ordinal)
                        .Replace("@@W@@", "OnPosed(input.Dt);\n            WriteBones(solver);", StringComparison.Ordinal);
        Assert.NotEmpty(Problems(early, BodyHooks.Single(h => h.Name == "OnPosed")));
    }
}
