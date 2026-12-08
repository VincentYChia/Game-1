using System.Text.Json.Nodes;
using Game1.Core.Data;
using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// W7 (VS3a; request AR3-7): "a bracket call whose host lives in another slot binds in the outfit that wears it and
/// is silent in the others; it is a MISS only when the whole figure lacks the host." A bracket or signature call is
/// resolved within its own outfit first (unchanged; <see cref="StrataPlacer.BindBracket"/>'s own tests cover that),
/// and a call that names a host but binds nothing there is carried as <see cref="LayeredOutfit.Pending"/> for
/// <see cref="GearLayers.Resolve"/>'s whole-figure retry.
/// </summary>
public class PendingBracketTests
{
    private readonly ITestOutputHelper _out;
    public PendingBracketTests(ITestOutputHelper output) => _out = output;

    private static JsonObject J(string json) => (JsonObject)JsonNode.Parse(json)!;

    private const string LegArchetype = "fx.legplate.X";
    private const string CrossHostModule = "crest";

    /// <summary>The toy config with one more archetype worn by leggings, and the TOY's own detail library (never the
    /// shipped one: its plate idiom names many asset hosts the toy's small archetype set does not carry, which would
    /// be its own, unrelated misses) with the plate idiom's sig4 given ONE more call: hosted by this leggings-only
    /// archetype, so it CANNOT bind within the chest outfit alone.</summary>
    private static (GearLayersConfig Cfg, GearDetailsConfig Details) Fixture()
    {
        var cfg = LayeredToy.Config();
        var legArchetype = new Archetype(LegArchetype, "patch", "rigid", 0, null, new[] { "part:leg.X:0.30-0.60" },
            J("""{ "delta": 0.012, "material": "item" }"""), new Dictionary<string, JsonObject>(StringComparer.Ordinal));
        var assets = new Dictionary<string, Archetype>(cfg.Assets, StringComparer.Ordinal) { [LegArchetype] = legArchetype };
        var outfits = new Dictionary<string, IReadOnlyDictionary<string, OutfitRow>>(cfg.Outfits, StringComparer.Ordinal)
        {
            ["leggings"] = new Dictionary<string, OutfitRow>(StringComparer.Ordinal)
            {
                // A DIFFERENT idiom from the chest's, deliberately: cloth's surface/sil3/sig4 are all empty
                // (LayeredToy.Library), so fx.legplate.X carries NO detail at all from its own outfit's bind - the
                // crest below can only ever reach it through the cross-slot retry, never through a local one that
                // happens to share the chest's idiom.
                ["heavy"] = new OutfitRow("leggings", "heavy", "item", null, "cloth", null,
                    new[] { LayeredToy.W(LegArchetype) }, new Dictionary<int, OutfitStep>(), Array.Empty<OutfitVariant>(),
                    new Dictionary<string, IReadOnlyDictionary<int, string>>(StringComparer.Ordinal), "fixture"),
            },
        };
        var fixtureCfg = new GearLayersConfig
        {
            LayersVersion = cfg.LayersVersion, Strata = cfg.Strata, Layering = cfg.Layering, Regions = cfg.Regions,
            Groups = cfg.Groups, Kinds = cfg.Kinds, Assets = assets, Outfits = outfits, Fit = cfg.Fit, Hide = cfg.Hide,
            Budgets = cfg.Budgets, Props = cfg.Props, HolsterWear = cfg.HolsterWear, Files = cfg.Files, Bulk = cfg.Bulk,
        };

        var toyLib = LayeredToy.Library.Value;
        var plate = toyLib.Idioms["plate"];
        var crossCall = new IdiomEntry(new ModuleCall(CrossHostModule, "wing", null, ("asset", LegArchetype), "point.apex", 1, new JsonObject()), null);
        var plateWithCrossSlotCall = plate with { Sig4 = plate.Sig4.Append(crossCall).ToList() };
        var idioms = new Dictionary<string, IdiomRow>(toyLib.Idioms, StringComparer.Ordinal) { ["plate"] = plateWithCrossSlotCall };
        var details = new GearDetailsConfig
        {
            DetailVersion = toyLib.DetailVersion, Depths = toyLib.Depths, Tiers = toyLib.Tiers, Finish = toyLib.Finish,
            InkRoles = toyLib.InkRoles, ByMaterial = toyLib.ByMaterial, Surfaces = toyLib.Surfaces, Patterns = toyLib.Patterns,
            Motifs = toyLib.Motifs, Modules = toyLib.Modules, TrimKits = toyLib.TrimKits, KeepOuts = toyLib.KeepOuts,
            Levels = toyLib.Levels, Budgets = toyLib.Budgets, Idioms = idioms, TagDetails = toyLib.TagDetails,
            HeldBudgets = toyLib.HeldBudgets, Notices = toyLib.Notices,
        };
        return (fixtureCfg, details);
    }

    private static (LayeredOutfit Chest, LayeredOutfit Legs, LookContext Ctx) ComposeBoth(int step = 4)
    {
        var (cfg, details) = Fixture();
        var (catalog, created) = GearLayersCatalog.Create(cfg, LookTestKit.Kit(), details);
        Assert.Empty(created.Where(n => n.Contains("fixture", StringComparison.Ordinal) || n.Contains(LegArchetype, StringComparison.Ordinal)));
        var ctx = LookTestKit.Shipped.Value.WithPaths(GearPathMode.Layered, HeldPathMode.Legacy, details, catalog);
        var chest = GearLayers.Compose(LayeredToy.Iron(tier: step), "chestplate", "heavy", step, -1, "iron", KitCatalog.Planoman, ctx);
        var legs = GearLayers.Compose(LayeredToy.Iron("leggings", "heavy", step, "iron"), "leggings", "heavy", step, -1, "iron", KitCatalog.Planoman, ctx);
        return (chest, legs, ctx);
    }

    [Fact]
    public void AloneTheChestOutfitMissesTheCrossSlotCall()
    {
        var (chest, _, _) = ComposeBoth();
        Assert.Contains(chest.Notices, n => n.Contains("binds no asset (D186: a miss)", StringComparison.Ordinal));
        Assert.Single(chest.Pending);
        _out.WriteLine("chest alone, pending: " + chest.Pending[0].MissLine);
    }

    [Fact]
    public void ResolveWithNoDetailsLeavesTheMissExactlyAsBefore()
    {
        // The default (no details, every pre-existing caller): the whole-figure retry never runs, and the look is
        // exactly the per-outfit composition already was - the row's own byte-equal guarantee for every other
        // caller. The leg plate wears a DIFFERENT idiom (cloth, empty), so it carries no crest of its own either:
        // without the retry, nothing anywhere has the chest's call.
        var (chest, legs, _) = ComposeBoth();
        var look = GearLayers.Resolve(new[] { chest, legs }, LayeredToy.Config());
        var chestOut = look.Outfits.Single(o => o.Slot == "chestplate");
        Assert.Equal(chest.Notices, chestOut.Notices);
        Assert.Contains(chestOut.Notices, n => n.Contains("binds no asset (D186: a miss)", StringComparison.Ordinal));
        Assert.DoesNotContain(look.Layers.Single(l => GearLayers.BaseOf(l.AssetId) == LegArchetype && l.PieceId.EndsWith(".R", StringComparison.Ordinal)).Details,
            d => d.Module == CrossHostModule);
    }

    [Fact]
    public void ResolveWithDetailsBindsTheCallOnTheLegOutfitAndRetractsTheChestsMiss()
    {
        var (chest, legs, ctx) = ComposeBoth();
        var look = GearLayers.Resolve(new[] { chest, legs }, LayeredToy.Config(), ctx.Details);
        var chestOut = look.Outfits.Single(o => o.Slot == "chestplate");
        var legsOut = look.Outfits.Single(o => o.Slot == "leggings");
        // Silent in the outfit that named the call: the miss line is gone, and no other notice took its place.
        Assert.DoesNotContain(chestOut.Notices, n => n.Contains("binds no asset (D186: a miss)", StringComparison.Ordinal));
        _out.WriteLine("chest notices after resolve: " + string.Join("\n", chestOut.Notices));
        // Bound in the outfit that wears the host: the leg plate's own layer (both sides) carries the call's detail.
        var legLayers = legsOut.Layers.Where(l => GearLayers.BaseOf(l.AssetId) == LegArchetype).ToList();
        Assert.Equal(2, legLayers.Count);
        foreach (var l in legLayers)
        {
            _out.WriteLine($"{l.AssetId} details: " + string.Join(", ", l.Details.Select(d => d.Module)));
            Assert.Contains(l.Details, d => d.Module == CrossHostModule);
        }
        // The final look's own layer list carries the same bound detail (ByPiece, the one consumer every engine
        // reader takes; LayeredLook never builds a second list).
        var finalLeg = look.Layers.First(l => GearLayers.BaseOf(l.AssetId) == LegArchetype);
        Assert.Contains(finalLeg.Details, d => d.Module == CrossHostModule);
    }

    /// <summary>D186's own rule still holds when NO slot anywhere has the host: the miss stands, never silently
    /// dropped (the row's "a MISS only when the whole figure lacks the host").</summary>
    [Fact]
    public void WithNoLegsWornAtAllTheMissStandsEvenAfterResolve()
    {
        var (chest, _, ctx) = ComposeBoth();
        var look = GearLayers.Resolve(new[] { chest }, LayeredToy.Config(), ctx.Details);
        var chestOut = look.Outfits.Single();
        Assert.Contains(chestOut.Notices, n => n.Contains("binds no asset (D186: a miss)", StringComparison.Ordinal));
    }
}
