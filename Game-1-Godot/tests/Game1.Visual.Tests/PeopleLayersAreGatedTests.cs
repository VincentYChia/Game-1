using System.Text.RegularExpressions;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// THE STRUCTURAL GUARD ON THE PEOPLE LAYERS (PEOPLE_AND_GEAR_BUILD_SPEC 5.7, 11.3 PeopleLayersAreGated; task W1b).
///
/// The people layers live in BodyPose.People.cs and reach the enemy solver, BodyPose.cs, only through call sites
/// that carry the marker comment "// people-layer". The enemy pose golden (T17) proves no enemy moved for the
/// script it runs; this guard proves, from the source text, why none can move for any input: every people path is
/// behind a null check enemies never pass. It reads both files as text and asserts:
///   1. every BodyPose.cs line marked "// people-layer" is a gate line (an "if (input.People is { } x)" condition,
///      or its "t.In.People" spelling inside a tick stage, where the input is the tick's copy), or lies inside the
///      block or single statement such a gate opens, or is PoseInput's one field declaration
///      "public PeopleInput? People;" (the seam itself; it executes nothing);
///   2. every BodyPose.cs line whose code (comments stripped) names an identifier that starts with "People"
///      (PeopleInput, the People field, a People* layer) or calls any method BodyPose.People.cs declares on the
///      solver is marked; so with 1, every such reference sits behind a gate;
///   3. the field declaration exists exactly once, and there is at least one gate.
/// Comments are stripped before names are looked for, so prose about people needs no marker; string and char
/// literals are skipped when looking for the "//" that starts a comment.
///
/// HOW IT FAILS (its named mutation, section 11.3): an unmarked people-layer call added outside the guard, e.g.
/// "PeopleRestSplay(t.In.People!);" as its own line in ComposeJoints, breaks rule 2. TheGuardSeesALeak runs that
/// mutation and a marked call outside any gate (rule 1) on an in-memory copy every run, so the guard is shown to be
/// able to fail without editing the file.
/// </summary>
public class PeopleLayersAreGatedTests
{
    private readonly ITestOutputHelper _out;
    public PeopleLayersAreGatedTests(ITestOutputHelper output) => _out = output;

    private static string BodyDir => Path.Combine(BodyTestGates.GodotRoot, "scripts", "body");
    private static string SolverText => File.ReadAllText(Path.Combine(BodyDir, "BodyPose.cs"));
    private static string PeopleText => File.ReadAllText(Path.Combine(BodyDir, "BodyPose.People.cs"));

    private static readonly Regex Marker = new(@"^\s*people-layer\b", RegexOptions.Compiled);
    private static readonly Regex Gate = new(@"\bif\s*\(\s*(?:input|t\.In)\.People\s+is\s+\{\s*\}\s+\w+", RegexOptions.Compiled);
    private static readonly Regex Field = new(@"^\s*public\s+PeopleInput\?\s+People\s*;\s*$", RegexOptions.Compiled);
    private static readonly Regex PeopleName = new(@"\bPeople\w*\b", RegexOptions.Compiled);

    // A method declaration in the solver's people partial: modifiers, a return type, the name, an open paren.
    private static readonly Regex Declaration = new(
        @"^\s*(?:(?:private|internal|public|protected|static|readonly)\s+)+[\w<>\[\],\.\?\(\) ]+?\s+(\w+)\s*\(",
        RegexOptions.Compiled | RegexOptions.Multiline);

    /// <summary>A source line split into its code and its comment (the text after the first "//" outside a
    /// literal; "/* */" spans inside the line are dropped from the code).</summary>
    internal static (string Code, string Comment) Split(string line)
    {
        var code = new System.Text.StringBuilder();
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '"')
            {
                var start = i;
                for (i++; i < line.Length && line[i] != '"'; i++) if (line[i] == '\\') i++;
                code.Append(line, start, Math.Min(i + 1, line.Length) - start);
                continue;
            }
            if (c == '\'')
            {
                var start = i;
                for (i++; i < line.Length && line[i] != '\''; i++) if (line[i] == '\\') i++;
                code.Append(line, start, Math.Min(i + 1, line.Length) - start);
                continue;
            }
            if (c == '/' && i + 1 < line.Length && line[i + 1] == '/') return (code.ToString(), line[(i + 2)..]);
            if (c == '/' && i + 1 < line.Length && line[i + 1] == '*')
            {
                var end = line.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (end < 0) return (code.ToString(), line[(i + 2)..]);
                i = end + 1;
                continue;
            }
            code.Append(c);
        }
        return (code.ToString(), "");
    }

    /// <summary>The methods BodyPose.People.cs declares on the solver (everything after its "partial class
    /// BodyPoseSolver" line): the layers and the views, any of which BodyPose.cs may reach only from a marked line.</summary>
    internal static HashSet<string> PeopleMethods(string peopleSource)
    {
        var at = peopleSource.IndexOf("partial class BodyPoseSolver", StringComparison.Ordinal);
        Assert.True(at >= 0, "BodyPose.People.cs declares no partial class BodyPoseSolver");
        var body = string.Join("\n", peopleSource[at..].Replace("\r\n", "\n").Split('\n').Select(l => Split(l).Code));
        return Declaration.Matches(body).Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Every rule broken in <paramref name="solverSource"/>, as "line N: why: text". Empty when gated.</summary>
    internal static List<string> Problems(string solverSource, IReadOnlySet<string> peopleMethods, out int marked, out int gates)
    {
        var lines = solverSource.Replace("\r\n", "\n").Split('\n');
        var split = lines.Select(Split).ToArray();
        var allowed = new bool[lines.Length];
        var problems = new List<string>();
        gates = 0;
        var fields = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            if (Field.IsMatch(split[i].Code)) { fields++; allowed[i] = true; }
            var g = Gate.Match(split[i].Code);
            if (!g.Success) continue;
            gates++;
            allowed[i] = true;
            foreach (var j in GatedLines(split, i, g.Index)) allowed[j] = true;
        }
        if (fields != 1) problems.Add($"PoseInput.People is declared {fields} times (want exactly one \"public PeopleInput? People;\")");
        if (gates == 0) problems.Add("no \"if (input.People is { } p)\" gate at all");

        var calls = peopleMethods.Count == 0 ? null
                  : new Regex(@"\b(?:" + string.Join("|", peopleMethods.Select(Regex.Escape)) + @")\s*\(", RegexOptions.Compiled);
        marked = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            var (code, comment) = split[i];
            var isMarked = Marker.IsMatch(comment);
            if (isMarked)
            {
                marked++;
                if (!allowed[i]) problems.Add($"line {i + 1}: marked people-layer but outside every People gate: {lines[i].Trim()}");
            }
            var names = PeopleName.IsMatch(code) || (calls?.IsMatch(code) ?? false);
            if (names && !isMarked) problems.Add($"line {i + 1}: reaches the people layers without the people-layer marker: {lines[i].Trim()}");
        }
        return problems;
    }

    /// <summary>The lines a gate's if governs: its block from the "{" to the matching "}", or its single statement
    /// through the first ";" at depth 0. The condition's own parenthesis is matched first, so "&amp;&amp;" clauses
    /// and calls in it are part of the gate line.</summary>
    private static IEnumerable<int> GatedLines((string Code, string Comment)[] split, int line, int at)
    {
        var code = split[line].Code;
        var open = code.IndexOf('(', at);
        var depth = 0;
        var i = line; var k = open;
        // The condition: from "if (" to its matching ")".
        while (i < split.Length)
        {
            var c = split[i].Code;
            for (; k < c.Length; k++)
            {
                if (c[k] == '(') depth++;
                else if (c[k] == ')' && --depth == 0) { k++; goto body; }
            }
            yield return i;
            i++; k = 0;
        }
        yield break;
    body:
        // The governed statement: a block, or one statement to its ";".
        var braces = 0; var parens = 0; var started = false; var isBlock = false;
        while (i < split.Length)
        {
            var c = split[i].Code;
            for (; k < c.Length; k++)
            {
                var ch = c[k];
                if (!started)
                {
                    if (char.IsWhiteSpace(ch)) continue;
                    started = true;
                    isBlock = ch == '{';
                }
                if (ch == '{') braces++;
                else if (ch == '}') { braces--; if (isBlock && braces == 0) { yield return i; yield break; } }
                else if (ch == '(') parens++;
                else if (ch == ')') parens--;
                else if (ch == ';' && !isBlock && braces == 0 && parens == 0) { yield return i; yield break; }
            }
            yield return i;
            i++; k = 0;
        }
    }

    [Fact]
    public void PeopleLayersAreGated()
    {
        var methods = PeopleMethods(PeopleText);
        Assert.Contains("PeopleRestSplay", methods);
        Assert.Contains("PeoplePost", methods);
        var problems = Problems(SolverText, methods, out var marked, out var gates);
        _out.WriteLine($"BodyPose.cs: {marked} marked lines, {gates} gates; BodyPose.People.cs declares {methods.Count} solver methods");
        Assert.True(problems.Count == 0, "the people layers leak into the enemy solver:\n" + string.Join("\n", problems));
        // Spec 5.7's points in the tick, each reached: Face, the gait (latch, cap, lift, lead, swing, lean), the rest
        // composition and the post-attack layers. Fewer gates than that means a layer lost its call site.
        Assert.True(gates >= 10, $"only {gates} people gates in BodyPose.cs");
    }

    /// <summary>The guard can fail: on an in-memory copy of BodyPose.cs, its named mutation (an unmarked people
    /// call added outside the guard) and a marked call outside every gate are each reported, and the copy as it
    /// stands is not.</summary>
    [Fact]
    public void TheGuardSeesALeak()
    {
        var methods = PeopleMethods(PeopleText);
        var src = SolverText.Replace("\r\n", "\n");
        Assert.Empty(Problems(src, methods, out _, out _));
        const string anchor = "        GaitJoints(t);\n";
        Assert.Contains(anchor, src);

        var unmarked = src.Replace(anchor, "        PeopleRestSplay(t.In.People!);\n" + anchor);
        var a = Problems(unmarked, methods, out _, out _);
        Assert.Contains(a, p => p.Contains("without the people-layer marker", StringComparison.Ordinal));

        var markedOutside = src.Replace(anchor, "        PeopleRestSplay(t.In.People!);   // people-layer\n" + anchor);
        var b = Problems(markedOutside, methods, out _, out _);
        Assert.Contains(b, p => p.Contains("outside every People gate", StringComparison.Ordinal));

        var aliased = src.Replace(anchor, "        var who = t.In.People;\n" + anchor);
        Assert.Contains(Problems(aliased, methods, out _, out _), p => p.Contains("without the people-layer marker", StringComparison.Ordinal));
        _out.WriteLine($"unmarked call: {a.Count} problem(s); marked call outside a gate: {b.Count}");
    }
}
