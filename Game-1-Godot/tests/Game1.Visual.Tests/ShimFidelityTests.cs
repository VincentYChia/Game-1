using System.Text.RegularExpressions;
using Game1.Godot;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// The two declarations this suite could not link, held honest against the files they stand in for.
///
/// Every source under test is LINKED, never copied, so a test can never drift from the code it
/// covers. Two names broke that rule: SkillVfx.ColorFor lives in a file whose class is a Node3D, and
/// DeliveryKind lives beside one. Both had to be restated in Shims.cs - and a hand-copied
/// declaration is a lie waiting to happen, agreeing with the source on the day it is written and
/// diverging silently forever after. So neither is trusted: these tests read the REAL files and fail
/// if the shim has drifted. That is the difference between a shim and a fork.
/// </summary>
public class ShimFidelityTests
{
    private static string ScriptsDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "scripts", "tools")))
            dir = dir.Parent;
        Assert.True(dir is not null, $"could not find the Godot scripts directory above {AppContext.BaseDirectory}");
        return Path.Combine(dir!.FullName, "scripts");
    }

    /// <summary>
    /// The shim reproduces exactly one member of SkillVfx, because that is all the Assembler calls.
    /// If the real ColorFor stops being a one-line delegation to VisualTheme, the colour every test
    /// here sees is no longer the colour the game draws.
    /// </summary>
    [Fact]
    public void TheColourShimStillMatchesTheRealDelegation()
    {
        var src = File.ReadAllText(Path.Combine(ScriptsDir(), "SkillVfx.cs"));
        Assert.Contains("public static Color ColorFor(IEnumerable<string> tags) => VisualTheme.ColorFor(tags);",
            src, StringComparison.Ordinal);

        // And the shim really is what the linked assembler calls.
        Assert.Equal(VisualTheme.ColorFor(new[] { "fire" }), SkillVfx.ColorFor(new[] { "fire" }));
    }

    /// <summary>
    /// The MEMBER LIST is the contract, not the file. A delivery kind added to the real enum and not
    /// to the shim would leave this suite testing a grammar the game does not have - passing, while
    /// covering a smaller world than the one that ships.
    /// </summary>
    [Fact]
    public void TheDeliveryKindShimCarriesEveryRealMember()
    {
        var src = File.ReadAllText(Path.Combine(ScriptsDir(), "SkillDelivery.cs"));
        var body = Regex.Match(src, @"enum\s+DeliveryKind\s*\{(?<body>[^}]*)\}", RegexOptions.Singleline);
        Assert.True(body.Success, "could not find the DeliveryKind enum in SkillDelivery.cs");

        var real = Regex.Matches(Regex.Replace(body.Groups["body"].Value, @"///.*", ""), @"\b([A-Z][A-Za-z]*)\b")
            .Select(m => m.Value).Distinct().ToList();
        var shimmed = Enum.GetNames<DeliveryKind>();

        Assert.True(real.Count > 0, "parsed no members out of the real enum; the regex has gone stale");
        foreach (var name in real)
            Assert.Contains(name, shimmed);
        foreach (var name in shimmed)
            Assert.Contains(name, real);
    }

    /// <summary>
    /// The linked sources are the real ones. A future edit that "fixes" a build error by copying a
    /// file into this project instead of linking it would silence every test here, so the compile
    /// items are checked to be relative links out of the scripts tree.
    /// </summary>
    [Fact]
    public void EverySourceUnderTestIsLinkedNotCopied()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !string.Equals(dir.Name, "Game1.Visual.Tests", StringComparison.OrdinalIgnoreCase))
            dir = dir.Parent;
        Assert.True(dir is not null, "could not find the test project directory");

        var csproj = File.ReadAllText(Path.Combine(dir!.FullName, "Game1.Visual.Tests.csproj"));
        foreach (var file in new[] { "Scaffold.cs", "VisualSpec.cs", "AnchorField.cs", "SkillGrammar.cs", "VisualTheme.cs" })
        {
            var linked = Regex.IsMatch(csproj, $@"Compile\s+Include=""\.\.\\\.\.\\scripts\\[^""]*{Regex.Escape(file)}""");
            Assert.True(linked, $"{file} is not linked out of the scripts tree by this project");
        }

        Assert.False(File.Exists(Path.Combine(dir.FullName, "Scaffold.cs")),
            "there is a local copy of Scaffold.cs in the test project: the tests would be covering the copy, " +
            "not the code that ships");
    }
}
