using Game1.Core.Content;

namespace Game1.Visual.Tests;

/// <summary>
/// The switches every creature-body test agrees on (spec 9.1 "Gating", spec 10).
///
/// LibrarySkip exists because xunit 2.8.1 has no runtime skip: a [LIB] test that needs wave-5 data and simply
/// returned early would report a pass it never earned. An attribute skip is listed as skipped instead. W5a
/// sets this constant to null at the wave-5 gate - its one C# edit - and every [LIB] test runs from then on.
/// </summary>
public static class BodyTestGates
{
    /// <summary>[Fact(Skip = BodyTestGates.LibrarySkip)] on every [LIB] case (spec 9.1).</summary>
    public const string? LibrarySkip = null;

    /// <summary>
    /// [Fact(Skip = BodyTestGates.ProbeSkip)] on exactly the two seam-AO pins of spec 9.1 (golem_stone and the
    /// wolf_grey probe), and nothing else. The wave-1 gate found the pin's "open >= 0.93" failing on both bodies
    /// (0.863, 0.853) while junction AO passed; spec 11 criterion 2 judges seam hiding at the GolemProbe (end of
    /// wave 3) from rendered BodyLab sheets, with two rounds of mesher.ao / mesher.fillet data tuning before
    /// "seam hiding is falsified: report". The facts that agent needs are in the calib-W1 checkpoint's
    /// E2_ANALYSIS.md. The pins keep their assertions word for word: the skip parks the verdict, it does not
    /// weaken the metric. The GolemProbe (spec 11 criterion 2) set it to null: both pins are verdicts again, and
    /// their result is recorded in that gate's report, including when they fail.
    /// </summary>
    public const string? ProbeSkip = null;

    /// <summary>The trait name every [GATE] case carries: [Trait(BodyTestGates.Trait, BodyTestGates.Gate)].
    /// A [GATE] test needs a sibling wave-1 task's implementation, so the parallel sandboxes filter it out
    /// (--filter "Body!=Gate") and the wave-1 gate runs it (spec 10 rules).</summary>
    public const string Trait = "Body";

    /// <summary>The trait value that marks a [GATE] case.</summary>
    public const string Gate = "Gate";

    private static readonly Lazy<string> Root = new(FindGodotRoot);

    /// <summary>
    /// The Game-1-Godot directory: the first directory above the test assembly that holds both
    /// Game1.Godot.csproj and project.godot, else &lt;content root&gt;/../Game-1-Godot. The fallback is for
    /// the writers' sandboxes, which live outside the repo and point GAME1_CONTENT_ROOT (honoured by
    /// ContentPaths.TryGetContentRoot) at a content tree beside their copy of the Godot project. Throws with
    /// both places it looked rather than returning a guess, so a structural test can never pass by scanning
    /// an empty or unrelated directory.
    /// </summary>
    public static string GodotRoot => Root.Value;

    private static bool IsGodotRoot(string dir)
        => File.Exists(Path.Combine(dir, "Game1.Godot.csproj")) && File.Exists(Path.Combine(dir, "project.godot"));

    private static string FindGodotRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (IsGodotRoot(dir.FullName)) return dir.FullName;

        var content = ContentPaths.TryGetContentRoot();
        if (content is not null)
        {
            var beside = Path.GetFullPath(Path.Combine(content, "..", "Game-1-Godot"));
            if (IsGodotRoot(beside)) return beside;
        }

        throw new DirectoryNotFoundException(
            $"no Game-1-Godot directory (Game1.Godot.csproj + project.godot) above {AppContext.BaseDirectory}" +
            (content is null
                ? " and no content root (set GAME1_CONTENT_ROOT)"
                : $" nor beside the content root {content}"));
    }
}
