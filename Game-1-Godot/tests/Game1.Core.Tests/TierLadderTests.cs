using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Xunit;
using static Game1.Core.Tests.GearLayersTests;

namespace Game1.Core.Tests;

/// <summary>
/// T49, the Core half: density and elaboration per tier (PEOPLE_AND_GEAR_BUILD_SPEC revision 4, 3.7.8, 3.8.10, 11.4.1;
/// D120; task AR1a; the Visual half, placed pitches and pixels, is AR2a's). For every idiom and every edge class it
/// dresses, the kit's module multiset at tier t is contained in tier t+1's and strictly larger from T1 to T2 and from
/// T2 to T3 (the kit prefix law); the count law, the density row, the jitter row and the finish rows climb with tier.
///
/// HOW EACH CAN FAIL (the named mutations, each a case): 3.8.19.3's literal <c>a.edge.quilted</c> (its T3 only turns the
/// T2 stitch to thread, a change of form and no addition: red, which is why AR1a's kit adds the inner thread row at T3,
/// a spec erratum); a kit whose roll enters at T3 instead of T2 (T2 adds nothing to T1); a finish class whose polished
/// roughness is above its raw one.
/// </summary>
public class TierLadderTests
{
    private static GearDetailsConfig Shipped => GearDetailsConfig.Load(LookConfigTests.Root).Config!;

    [Fact]
    public void EveryIdiomsKitsClimbStrictlyToTierThree()
    {
        var details = Shipped;
        Assert.Empty(GearLayersLint.KitLadder(details));
        var kits = GearLayersLint.KitsOfIdioms(details).ToList();
        Assert.Equal(["a.edge.cloth", "a.edge.mail", "a.edge.quilted", "a.edge.robe", "edge.leather", "edge.metal", "edge.metal.lower"],
                     kits.Select(k => k.Id));
        foreach (var (id, kit) in kits)
            for (var t = GearGrammar.MinTier; t < GearGrammar.MaxTier; t++)
            {
                // Containment: every module of tier t is still there at t+1 (a form may change only by its own rung).
                var at = GearLayersLint.KitAt(kit, t).Select(w => w.Split('.')[0]).ToList();
                var next = GearLayersLint.KitAt(kit, t + 1).Select(w => w.Split('.')[0]).ToList();
                foreach (var m in at.Distinct()) Assert.True(next.Count(x => x == m) >= at.Count(x => x == m), $"{id}: T{t + 1} drops a {m}");
            }
        Assert.Equal(["roll.round", "stitch.row", "stitch.row"], GearLayersLint.KitAt(details.TrimKits["a.edge.quilted"], 3));
    }

    [Fact]
    public void TheLiteralQuiltedKitIsRed()
        => AssertNotice(f => f[GearDetailsConfig.ArmorFileName]["trimKits"]!["a.edge.quilted"]!["calls"]!.AsArray().RemoveAt(2),
                        "trimKits.a.edge.quilted: its tier-3 kit adds no module to tier 2's");

    [Fact]
    public void AKitWhoseRollEntersLateIsRed()
        => AssertNotice(f => f[GearDetailsConfig.ArmorFileName]["trimKits"]!["a.edge.cloth"]!["calls"]![0]!["from"] = 3,
                        "trimKits.a.edge.cloth: its tier-2 kit adds no module to tier 1's");

    /// <summary>The density and precision axes and the count law, typed for every tier (D120): the count of an echo
    /// (a lame stack's n1 = 2) never falls and rises from T1 to T4; the pitch is pitch1 over the density; jitter falls.</summary>
    [Fact]
    public void TheCountLawAndTheDensityClimb()
    {
        var details = Shipped;
        var counts = Enumerable.Range(1, 4).Select(t => TierQuality.Count(2, t, details)).ToList();
        Assert.Equal(counts.Order(), counts);
        Assert.True(counts[3] > counts[0], $"the count law adds lames with tier ({string.Join(", ", counts)})");
        for (var t = 1; t <= 4; t++)
            Assert.Equal(0.030 / TierQuality.Number(TierQuality.DensityRow, t, details), TierQuality.Pitch(0.030, t, details), 9);
        var density = Enumerable.Range(1, 4).Select(t => TierQuality.Number(TierQuality.DensityRow, t, details)).ToList();
        Assert.True(density.Zip(density.Skip(1)).All(p => p.Second > p.First), "density rises with every tier");
        var jitter = Enumerable.Range(1, 4).Select(t => TierQuality.Number("jitter", t, details)).ToList();
        Assert.True(jitter.Zip(jitter.Skip(1)).All(p => p.Second <= p.First) && jitter[3] < jitter[0], "jitter falls with tier");
    }

    /// <summary>Polished: for every finish class, roughness never rises and specular never falls with tier (spec 3.9.11.3,
    /// the shared row), and T4 is strictly more polished than T1 - smoother, or with a brighter lobe, or both; a class
    /// whose polished roughness is above its raw one is red. FW1's law (FinishRow's header): matte KEEPS its roughness
    /// (cloth does not polish; its tier is its weave and ornament) and gains specular, so "strictly smoother" is not
    /// asked of every class, only "never rougher, never duller, and more polished overall".</summary>
    [Fact]
    public void FinishPolishesWithTier()
    {
        var details = Shipped;
        Assert.Empty(FinishLadder(details));
        var classes = details.Finish.Keys.ToList();
        Assert.Contains("metal", classes);
        var broken = new GearDetailsConfig
        {
            DetailVersion = details.DetailVersion, Depths = details.Depths, Tiers = details.Tiers, InkRoles = details.InkRoles,
            ByMaterial = details.ByMaterial, Surfaces = details.Surfaces, Patterns = details.Patterns, Motifs = details.Motifs,
            Modules = details.Modules, TrimKits = details.TrimKits, KeepOuts = details.KeepOuts, Levels = details.Levels,
            Budgets = details.Budgets, Idioms = details.Idioms, TagDetails = details.TagDetails, HeldBudgets = details.HeldBudgets,
            Notices = details.Notices,
            Finish = details.Finish.ToDictionary(kv => kv.Key,
                kv => kv.Key == "matte" ? kv.Value with { Polished = kv.Value.Polished with { Rough = kv.Value.Raw.Rough + 0.05f } } : kv.Value),
        };
        Assert.Contains(FinishLadder(broken), l => l.StartsWith("matte", StringComparison.Ordinal));
    }

    private static List<string> FinishLadder(GearDetailsConfig details)
    {
        var lines = new List<string>();
        foreach (var cls in details.Finish.Keys.Order(StringComparer.Ordinal))
        {
            var rows = Enumerable.Range(1, 4).Select(t => FinishRow.For(cls, t, details)).ToList();
            for (var t = 1; t < 4; t++)
                if (rows[t].Rough > rows[t - 1].Rough || rows[t].Spec < rows[t - 1].Spec)
                    lines.Add($"{cls}: T{t + 1} is rougher or duller than T{t}");
            if (!(rows[3].Rough < rows[0].Rough || rows[3].Spec > rows[0].Spec))
                lines.Add($"{cls}: T4 is not more polished than T1");
        }
        return lines;
    }
}
