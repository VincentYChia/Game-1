using Game1.Core.Looks;
using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// F9 ("One SurfaceColour resolver ... before W7"; audit MOD-A): <see cref="SurfaceColour.Resolve"/> is the single
/// place a surface word is read against material-palette.json's <c>surfaceRoles</c> and <c>roles</c> tables. Before
/// this row, HeldBuilder.RoleColourOf and PieceBuilder.RoleSurfaceColour (and, found while writing this row,
/// LookAssembler.PaintColour's paint-surface read) each held their own copy, each with its own small rule
/// difference: a law over every palette role (PLAN_DELTA row F9's done-when) needs ONE function all three now call.
/// </summary>
public class SurfaceColourTests
{
    private static MaterialPaletteConfig Shipped => MaterialPaletteConfig.Load(LookConfigTests.Root).Config!;

    [Fact]
    public void ASurfaceRolesWordResolvesItsColourRole()
    {
        var p = Shipped;
        var r = SurfaceColour.Resolve("body", "iron", p);
        Assert.Null(r.Fixed);
        Assert.NotNull(r.Role);
        Assert.Equal("field", r.Role!.Role);
        Assert.Equal(p.Materials["iron"].Hex, r.Role.Albedo);

        var trim = SurfaceColour.Resolve("trim", "iron", p);
        Assert.Equal("trim", trim.Role!.Role);
        // The role's own value step (trimValue) is already in the albedo (PieceBuilder no longer scales it a second
        // time, F9): the role's read is darker than the plain material, by exactly the palette's trimValue factor.
        Assert.NotEqual(p.Materials["iron"].Hex, trim.Role.Albedo);
    }

    [Fact]
    public void HumAliasesTheFirstSurfaceRoleWordFromTHIsPaletteNeverABuiltInOne()
    {
        var p = Shipped;
        var hum = SurfaceColour.Resolve("hum", "steel", p);
        var first = SurfaceColour.Resolve(p.SurfaceRoleWords[0], "steel", p);
        Assert.Equal(first.Role?.Albedo, hum.Role?.Albedo);
        Assert.Equal(first.Role?.Role, hum.Role?.Role);
    }

    [Fact]
    public void AFixedWordResolvesWithNoRoleAndTheRoleResolutionNeverTouchesTheMaterial()
    {
        var p = Shipped;
        // "void" and the fixed table (thread, the furs) carry an identity colour: Fixed is set, Role stays null, and
        // the result is the same whatever material the item is made of (the resolver never reads the colourway for
        // a fixed word).
        foreach (var word in new[] { "void" }.Concat(MaterialPaletteConfig.FixedRoles))
        {
            var r1 = SurfaceColour.Resolve(word, "iron", p);
            var r2 = SurfaceColour.Resolve(word, "mithril", p);
            Assert.Null(r1.Role);
            Assert.Null(r2.Role);
            Assert.NotNull(r1.Fixed);
            Assert.Equal(r1.Fixed, r2.Fixed);
            Assert.Empty(r1.Notices);
        }
    }

    [Fact]
    public void AColourRoleNamedDirectlyResolvesEvenWithNoSurfaceRolesWord()
    {
        var p = Shipped;
        // accentMetal is a roles.json entry but no surfaceRoles word (a part or a class slot may name it directly,
        // PROPOSAL 3.4 item 3): the resolver reads it as its own role, not the generic miss.
        Assert.False(p.SurfaceRoles.ContainsKey("accentMetal"));
        Assert.True(p.Roles.ContainsKey("accentMetal"));
        var r = SurfaceColour.Resolve("accentMetal", "iron", p);
        Assert.Null(r.Fixed);
        Assert.NotNull(r.Role);
        Assert.Equal("accentMetal", r.Role!.Role);
    }

    [Fact]
    public void AWordThatIsNeitherARoleWordNorASurfaceRolesEntryResolvesToNone()
    {
        var p = Shipped;
        var r = SurfaceColour.Resolve("felted", "iron", p);
        Assert.Null(r.Fixed);
        Assert.Null(r.Role);
        Assert.Empty(r.Notices);
    }

    [Fact]
    public void TheSameWordAndMaterialColourTheSameEveryTimeItIsResolved()
    {
        // Pure: no caching surprises, no hidden state (PLAN_DELTA section 3's "never reads an item id" extends to
        // "never reads anything but its own three arguments").
        var p = Shipped;
        foreach (var word in p.SurfaceRoleWords.Concat(new[] { "accentMetal", "spike" }))
            foreach (var material in new[] { "iron", "steel", "mithril", "leather" })
            {
                var a = SurfaceColour.Resolve(word, material, p);
                var b = SurfaceColour.Resolve(word, material, p);
                Assert.Equal(a.Fixed, b.Fixed);
                Assert.Equal(a.Role?.Albedo, b.Role?.Albedo);
                Assert.Equal(a.Role?.Role, b.Role?.Role);
            }
    }

    // ---- the one resolver, enforced by source text ---------------------------------------------------------------

    private static readonly Lazy<string> GodotRoot = new(() =>
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Game1.Godot.csproj")) && File.Exists(Path.Combine(d.FullName, "project.godot")))
                return d.FullName;
        throw new InvalidOperationException("the Game-1-Godot root (Game1.Godot.csproj + project.godot) was not found above " +
                                            AppContext.BaseDirectory);
    });

    /// <summary>Every <c>.cs</c> file under <c>src/</c> and <c>scripts/</c> (build output excluded), by its path
    /// relative to the Godot root with forward slashes.</summary>
    private static IEnumerable<(string Path, string Text)> SourceFiles()
    {
        foreach (var sub in new[] { "src", "scripts" })
            foreach (var f in Directory.EnumerateFiles(Path.Combine(GodotRoot.Value, sub), "*.cs", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(GodotRoot.Value, f).Replace('\\', '/');
                if (rel.Contains("/bin/") || rel.Contains("/obj/")) continue;
                yield return (rel, File.ReadAllText(f));
            }
    }

    [Fact]
    public void NoSecondWordToRoleMapReadsSurfaceRolesForAColour()
    {
        // The defining operation of the role resolution (as opposed to GearGrammar.GlintMask's or
        // StrataPlacer's/DetailBuilder's plain "is this the field role" checks, which read no colour): a
        // `SurfaceRoles.TryGetValue` whose OWN few lines then branch on the resolved row's `.Colour` or `.Fixed` to
        // bake a hex. Outside SurfaceColour.cs itself, no file may hold this operation again (checked near each
        // call, not merely co-occurring anywhere in a large file, so GearGrammar.GlintMask's unrelated `.Colour` use
        // elsewhere in the same file is not a false hit); a caller reads the colour through SurfaceColour.Resolve.
        const int window = 4;
        var hits = new List<string>();
        foreach (var (path, text) in SourceFiles())
        {
            if (path == "src/Game1.Core/Looks/SurfaceColour.cs") continue;
            var lines = text.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (!lines[i].Contains("SurfaceRoles.TryGetValue", StringComparison.Ordinal)) continue;
                var near = string.Join('\n', lines.Skip(i).Take(window));
                if (near.Contains(".Colour", StringComparison.Ordinal) || near.Contains(".Fixed", StringComparison.Ordinal))
                    hits.Add($"{path}:{i + 1}");
            }
        }
        Assert.True(hits.Count == 0, "a second surfaceRoles-to-colour map outside SurfaceColour.cs: " + string.Join(", ", hits));
    }
}
