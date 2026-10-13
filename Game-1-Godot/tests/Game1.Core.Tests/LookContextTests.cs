using System.Reflection;
using System.Runtime.CompilerServices;
using Game1.Core.Looks;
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
                                  "RoleTints", "IsPlayer", "GearPath", "HeldPath", "Details", "Layers" })
            Assert.Contains(n, names);
    }

    [Fact]
    public void AsPlayerCarriesEveryMember()
    {
        var details = FixtureDetails();
        var layers = new FixtureLayers();
        var source = LookTestKit.Shipped.Value.WithPaths(GearPathMode.Layered, HeldPathMode.Composed, details, layers);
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
            .WithPaths(GearPathMode.Layered, HeldPathMode.Composed, FixtureDetails(), new FixtureLayers()).AsPlayer;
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
    public void TheSwitchesDefaultToLegacy()
    {
        // D157: the game, every built test and the legacy [peoplehash] lines run the revision-3 paths until AR8 / WE9.
        var ctx = LookTestKit.Shipped.Value;
        Assert.Equal(GearPathMode.Legacy, ctx.GearPath);
        Assert.Equal(HeldPathMode.Legacy, ctx.HeldPath);
        Assert.Null(ctx.Details);
        Assert.Null(ctx.Layers);
    }
}
