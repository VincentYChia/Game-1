using System.Reflection;
using System.Runtime.CompilerServices;
using Game1.Core.Content;
using Game1.Core.Looks;
using Game1.Core.Looks.Modifiers;
using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// LookContext's two copies carry every member (people spec 4.8, 14.1.2.7; review-2 note N6). A context is copied in
/// two places: <see cref="LookContext.AsPlayer"/> (flair on) and <see cref="LookContext.WithPaths"/> (a set, test or
/// headless mode choosing the layered or composed path). Both copy member by member, so a member added later and
/// forgotten in one copy would quietly fall back to its default - a Layered lab set drawing its player on the legacy
/// kit, or a composed context losing its detail library - and nothing else would notice until a picture looked wrong.
///
/// The test reflects over EVERY public instance property with an init accessor, so a new member is covered the day it
/// is added, and it builds its source context with a non-default value in every member it checks, so a dropped copy
/// can never pass by comparing a default with a default.
/// </summary>
public class LookContextTests
{
    /// <summary>A stand-in for the armor track's GearLayersConfig (AR0): the Foundation seam, nothing more.</summary>
    private sealed class FixtureLayers : IGearLayers
    {
        public string? StratumIdiom(string stratum, string materialFamily, string kind) => null;
    }

    /// <summary>A detail library with every required member set and nothing in it: a distinct, non-null instance.</summary>
    private static GearDetailsConfig FixtureDetails() => new()
    {
        DetailVersion = 1,
        Depths = new DepthThresholds(2.0, 1.5, 3.0, 6.0, 0.032),
        Tiers = new Dictionary<string, TierRow>(StringComparer.Ordinal),
        Finish = new Dictionary<string, FinishClassRow>(StringComparer.Ordinal),
        InkRoles = new InkRoleTable(new Dictionary<string, double>(StringComparer.Ordinal), "tiers.edgeHighlight", 0.45, []),
        ByMaterial = new Dictionary<string, string>(StringComparer.Ordinal),
        Surfaces = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal),
        Patterns = new Dictionary<string, PatternRow>(StringComparer.Ordinal),
        Motifs = GearGrammar.Motifs,
        Modules = new Dictionary<string, ModuleRow>(StringComparer.Ordinal),
        TrimKits = new Dictionary<string, TrimKit>(StringComparer.Ordinal),
        KeepOuts = new KeepOutRows([], 0.010),
        Levels = new DetailLevels(6, 2, 4, 8, 7, 0.5),
        Budgets = new DetailBudgets(2, 16),
        Idioms = new Dictionary<string, IdiomRow>(StringComparer.Ordinal),
        TagDetails = [],
        HeldBudgets = null,
        Notices = [],
    };

    /// <summary>A modifier catalog that is a distinct, non-null instance (VS2m): the stack's empty catalog over the
    /// shipped visual rows, so a copy that dropped <see cref="LookContext.Mods"/> is a null, and one that reloaded it is
    /// another instance, both caught by <see cref="Same"/>.</summary>
    private static ModifierCatalog FixtureMods() => ModifierCatalog.Empty(LookTestKit.Shipped.Value.Rows);

    /// <summary>Every public instance property a copy must carry: those with an init accessor.</summary>
    private static IReadOnlyList<PropertyInfo> InitMembers() => typeof(LookContext)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => p.SetMethod is { } set
                    && set.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit)))
        .OrderBy(p => p.Name, StringComparer.Ordinal)
        .ToList();

    /// <summary>Reference identity for configs (a copy shares them, never rebuilds them), value equality for enums
    /// and booleans.</summary>
    private static bool Same(object? a, object? b)
        => a is null || a.GetType().IsValueType ? Equals(a, b) : ReferenceEquals(a, b);

    [Fact]
    public void TheReflectionSeesTheRevisionFourMembers()
    {
        // Guard against a vacuous test: if the accessor filter matched nothing, the two copy tests would pass on an
        // empty list.
        var names = InitMembers().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var n in new[] { "Gear", "Kit", "Weapons", "Palette", "Npc", "Rows", "WeaponFx", "MaterialHints",
                                  "RoleTints", "IsPlayer", "GearPath", "HeldPath", "Details", "Layers", "Mods" })
            Assert.Contains(n, names);
    }

    [Fact]
    public void AsPlayerCarriesEveryMember()
    {
        var details = FixtureDetails();
        var layers = new FixtureLayers();
        var source = LookTestKit.Shipped.Value.WithPaths(GearPathMode.Layered, HeldPathMode.Composed, details, layers)
                                .WithMods(FixtureMods());
        Assert.False(source.IsPlayer);
        var player = source.AsPlayer;
        Assert.NotSame(source, player);
        foreach (var p in InitMembers())
        {
            var want = p.Name == nameof(LookContext.IsPlayer) ? true : p.GetValue(source);
            Assert.True(want is not null, $"the source context leaves {p.Name} null, so its copy cannot be checked");
            Assert.True(Same(want, p.GetValue(player)), $"AsPlayer does not carry {p.Name}");
        }
    }

    [Fact]
    public void WithPathsCarriesEveryMemberButTheFourItSets()
    {
        // The source is a PLAYER context on the new paths, so IsPlayer (true) and the four switched members all differ
        // from their defaults and from the values WithPaths is asked for below.
        var source = LookTestKit.Shipped.Value
            .WithPaths(GearPathMode.Layered, HeldPathMode.Composed, FixtureDetails(), new FixtureLayers())
            .WithMods(FixtureMods()).AsPlayer;
        Assert.True(source.IsPlayer);
        var details = FixtureDetails();
        var layers = new FixtureLayers();
        var copy = source.WithPaths(GearPathMode.Legacy, HeldPathMode.Legacy, details, layers);
        var set = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            [nameof(LookContext.GearPath)] = GearPathMode.Legacy,
            [nameof(LookContext.HeldPath)] = HeldPathMode.Legacy,
            [nameof(LookContext.Details)] = details,
            [nameof(LookContext.Layers)] = layers,
        };
        foreach (var p in InitMembers())
        {
            var want = set.TryGetValue(p.Name, out var v) ? v : p.GetValue(source);
            Assert.True(want is not null, $"the source context leaves {p.Name} null, so its copy cannot be checked");
            Assert.True(Same(want, p.GetValue(copy)), $"WithPaths does not carry {p.Name}");
        }
        // The copy builds its own player copy; it never hands out the source's (which runs the other paths).
        Assert.Same(copy, copy.AsPlayer);
    }

    [Fact]
    public void WithModsCarriesEveryMemberButTheCatalog()
    {
        // VS2m: the catalog's own copy method. The source is a player context on the new paths with one catalog, so
        // every member differs from its default; the copy takes a SECOND catalog and must carry everything else.
        var source = LookTestKit.Shipped.Value
            .WithPaths(GearPathMode.Layered, HeldPathMode.Composed, FixtureDetails(), new FixtureLayers())
            .WithMods(FixtureMods()).AsPlayer;
        var other = FixtureMods();
        Assert.NotSame(source.Mods, other);
        var copy = source.WithMods(other);
        foreach (var p in InitMembers())
        {
            var want = p.Name == nameof(LookContext.Mods) ? other : p.GetValue(source);
            Assert.True(want is not null, $"the source context leaves {p.Name} null, so its copy cannot be checked");
            Assert.True(Same(want, p.GetValue(copy)), $"WithMods does not carry {p.Name}");
        }
        Assert.Same(copy, copy.AsPlayer);
        // And null clears it: the copy method sets the catalog, whatever the source held.
        Assert.Null(source.WithMods(null).Mods);
    }

    [Fact]
    public void TheContextBuiltTheLibrarysWayCarriesTheShippedCatalogToItsPlayerCopy()
    {
        // VS2m's done-when, on the engine-free half of PeopleLibrary.Context (Open: LookContext.Create, WithPaths at
        // Legacy with the detail library, then WithMods over LoadMods(root, the context's rows); the engine half is the
        // cache self-test's mods=loaded word): the context and its AsPlayer copy carry the SAME shipped catalog, which
        // loads with no error and no notice, so the game prints nothing new.
        var root = ContentPaths.TryGetContentRoot()!;
        var created = LookTestKit.Shipped.Value;
        var (mods, notices) = LookContext.LoadMods(root, created.Rows);
        Assert.NotNull(mods);
        Assert.True(notices.Count == 0, string.Join(" | ", notices));
        Assert.NotEmpty(mods!.Rows);                       // the shipped rows (VS1b's first rows), not an empty stand-in
        Assert.Same(created.Rows, mods.VisualRows);        // one element vocabulary for the looks and the stack
        var ctx = created.WithPaths(GearPathMode.Legacy, HeldPathMode.Legacy, FixtureDetails(), null).WithMods(mods);
        Assert.Same(mods, ctx.Mods);
        Assert.Same(mods, ctx.AsPlayer.Mods);
        // A set's copy (PeopleLab's WithPaths per figure) carries it on, and so does that copy's own player copy.
        var set = ctx.WithPaths(GearPathMode.Layered, HeldPathMode.Composed, ctx.Details, ctx.Layers);
        Assert.Same(mods, set.Mods);
        Assert.Same(mods, set.AsPlayer.Mods);
        // No content root (a fixture context): no catalog and no notice, never a guess.
        var (none, quiet) = LookContext.LoadMods(null, created.Rows);
        Assert.Null(none);
        Assert.Empty(quiet);
    }

    [Fact]
    public void ABrokenModifierFileIsANoticeAndTheCatalogStillLoads()
    {
        // LoadMods never throws and never drops the catalog: a root whose visual-designs.json is missing and whose one
        // modifier file is not JSON gives the loader's errors back as "[mods]" lines, and a catalog is still carried.
        var dir = Directory.CreateTempSubdirectory("lookmods_");
        try
        {
            var defs = Directory.CreateDirectory(Path.Combine(dir.FullName, "Definitions.JSON"));
            File.WriteAllText(Path.Combine(defs.FullName, ModifierCatalog.ModifiersFile), "{ not json");
            var (mods, notices) = LookContext.LoadMods(dir.FullName, LookTestKit.Shipped.Value.Rows);
            Assert.NotNull(mods);
            Assert.NotEmpty(notices);
            Assert.All(notices, n => Assert.StartsWith("[mods] ", n));
            Assert.Contains(notices, n => n.Contains(ModifierCatalog.DesignsFile, StringComparison.Ordinal));
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public void TheSwitchesDefaultToLegacy()
    {
        // D157: the game, every built test and the legacy [peoplehash] lines run the revision-3 paths until AR8 / WE9.
        var ctx = LookTestKit.Shipped.Value;
        Assert.Equal(GearPathMode.Legacy, ctx.GearPath);
        Assert.Equal(HeldPathMode.Legacy, ctx.HeldPath);
        Assert.Null(ctx.Details);
        Assert.Null(ctx.Layers);
        Assert.Null(ctx.Mods);   // VS2m: a fixture context loads no catalog; only PeopleLibrary.Context (and a test) sets one
    }
}
