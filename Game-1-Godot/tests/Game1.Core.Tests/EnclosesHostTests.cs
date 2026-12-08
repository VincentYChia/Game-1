using System.Text.Json.Nodes;
using Game1.Core.Data;
using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// W7 (VS3a; requests AR3-1, AR/data-1, F2-1(b)): the derived host word <c>encloses</c>, ported to
/// <see cref="StrataPlacer.HostMatches"/> (Core), mirroring the engine-side reading
/// (<c>AssetField.PeopleField.Encloses</c>) the idiom's bracket and surface binding cannot call directly (Core never
/// references Godot). <see cref="GearGrammar.HostKinds"/> now carries <c>encloses</c>, so the SHIPPED
/// <c>gear-details.armor.json</c> plate idiom's two new rows (one strap, one rivet, both hosted by
/// <c>{ "encloses": "limb" }</c>, in place of what would otherwise be eight asset-hosted copies) load and compose.
///
/// <see cref="AFixtureLimbTubeGetsTheShippedGenericRows"/> judges the REAL shipped content; the other two judge the
/// mechanism itself against a toy idiom with one call built directly in C#, so the rule (a limb tube, never the
/// torso) is pinned independently of which exact modules the shipped rows end up naming.
/// </summary>
public class EnclosesHostTests
{
    private readonly ITestOutputHelper _out;
    public EnclosesHostTests(ITestOutputHelper output) => _out = output;

    private static JsonObject J(string json) => (JsonObject)JsonNode.Parse(json)!;

    /// <summary>A limb-enclosing fixture archetype (a full tube round the thigh), with no row of its own anywhere.</summary>
    private const string FixtureId = "fx.cuisse.X";
    private const string CrossModule = "strap";

    private static (GearLayersConfig Cfg, GearDetailsConfig Details) Fixture(string slot = "leggings", string outfitId = "heavy")
    {
        var cfg = LayeredToy.Config();
        var fixtureArchetype = new Archetype(FixtureId, "patch", "rigid", 0, null,
            new[] { "part:leg.X:0.30-0.60" }, J("""{ "delta": 0.012, "material": "item" }"""),
            new Dictionary<string, JsonObject>(StringComparer.Ordinal));
        var assets = new Dictionary<string, Archetype>(cfg.Assets, StringComparer.Ordinal) { [FixtureId] = fixtureArchetype };
        var outfits = new Dictionary<string, IReadOnlyDictionary<string, OutfitRow>>(cfg.Outfits, StringComparer.Ordinal)
        {
            [slot] = new Dictionary<string, OutfitRow>(StringComparer.Ordinal)
            {
                [outfitId] = new OutfitRow(slot, outfitId, "item", null, "plate", null,
                    new[] { LayeredToy.W(FixtureId) }, new Dictionary<int, OutfitStep>(), Array.Empty<OutfitVariant>(),
                    new Dictionary<string, IReadOnlyDictionary<int, string>>(StringComparer.Ordinal), "fixture"),
            },
        }; // cfg.Outfits is copied first (above), so chestplate/helmet/... outfits the toy already has survive.
        var fixtureCfg = new GearLayersConfig
        {
            LayersVersion = cfg.LayersVersion, Strata = cfg.Strata, Layering = cfg.Layering, Regions = cfg.Regions,
            Groups = cfg.Groups, Kinds = cfg.Kinds, Assets = assets, Outfits = outfits, Fit = cfg.Fit, Hide = cfg.Hide,
            Budgets = cfg.Budgets, Props = cfg.Props, HolsterWear = cfg.HolsterWear, Files = cfg.Files, Bulk = cfg.Bulk,
        };

        // The toy's own "plate" idiom, with ONE call built DIRECTLY in C# (request W7-1: AR3-1's generic strap, not
        // yet expressible as JSON content): host (encloses, limb), never an asset id, so it reaches ANY limb tube -
        // this fixture included, which the idiom names nowhere.
        var toyLib = LayeredToy.Library.Value;
        var plate = toyLib.Idioms["plate"];
        var enclosesCall = new ModuleCall(CrossModule, "buckle.square", null, ("encloses", "limb"), "face.outer", 1, new JsonObject());
        var plateWithEnclosesRow = plate with { Surface = plate.Surface.Append(enclosesCall).ToList() };
        var idioms = new Dictionary<string, IdiomRow>(toyLib.Idioms, StringComparer.Ordinal) { ["plate"] = plateWithEnclosesRow };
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

    private static LayeredOutfit Compose(string slot = "leggings", string outfitId = "heavy", int tier = 2)
    {
        var (cfg, details) = Fixture(slot, outfitId);
        var (catalog, created) = GearLayersCatalog.Create(cfg, LookTestKit.Kit(), details);
        Assert.Empty(created.Where(n => n.Contains(outfitId, StringComparison.Ordinal) || n.Contains(FixtureId, StringComparison.Ordinal)));
        var ctx = LookTestKit.Shipped.Value.WithPaths(GearPathMode.Layered, HeldPathMode.Legacy, details, catalog);
        var item = LayeredToy.Iron(slot, outfitId, tier, "iron");
        return GearLayers.Compose(item, slot, outfitId, tier, -1, "iron", KitCatalog.Planoman, ctx);
    }

    /// <summary>A limb-enclosing fixture archetype with no idiom row of its own gets the SHIPPED plate idiom's real
    /// strap and rivet rows (request AR3-1's own fold, now that GearGrammar.HostKinds opens "encloses").</summary>
    [Fact]
    public void AFixtureLimbTubeGetsTheShippedGenericRows()
    {
        var cfg = LayeredToy.Config();
        var fixtureArchetype = new Archetype(FixtureId, "patch", "rigid", 0, null,
            new[] { "part:leg.X:0.30-0.60" }, J("""{ "delta": 0.012, "material": "item" }"""),
            new Dictionary<string, JsonObject>(StringComparer.Ordinal));
        var assets = new Dictionary<string, Archetype>(cfg.Assets, StringComparer.Ordinal) { [FixtureId] = fixtureArchetype };
        var outfits = new Dictionary<string, IReadOnlyDictionary<string, OutfitRow>>(cfg.Outfits, StringComparer.Ordinal)
        {
            ["leggings"] = new Dictionary<string, OutfitRow>(StringComparer.Ordinal)
            {
                ["heavy"] = new OutfitRow("leggings", "heavy", "item", null, "plate", null,
                    new[] { LayeredToy.W(FixtureId) }, new Dictionary<int, OutfitStep>(), Array.Empty<OutfitVariant>(),
                    new Dictionary<string, IReadOnlyDictionary<int, string>>(StringComparer.Ordinal), "fixture"),
            },
        };
        var fixtureCfg = new GearLayersConfig
        {
            LayersVersion = cfg.LayersVersion, Strata = cfg.Strata, Layering = cfg.Layering, Regions = cfg.Regions,
            Groups = cfg.Groups, Kinds = cfg.Kinds, Assets = assets, Outfits = outfits, Fit = cfg.Fit, Hide = cfg.Hide,
            Budgets = cfg.Budgets, Props = cfg.Props, HolsterWear = cfg.HolsterWear, Files = cfg.Files, Bulk = cfg.Bulk,
        };
        var root = LookTestKit.Root;
        var (shipped, warning, _) = GearDetailsConfig.Load(root);
        Assert.Null(warning);
        var (catalog, created) = GearLayersCatalog.Create(fixtureCfg, LookTestKit.Kit(), shipped);
        // The toy's small archetype set under the FULL shipped library: every OTHER idiom (helmet, etc.) names
        // archetypes this fixture config does not carry, which is a mismatch of the fixture, not of the row under
        // test; only a notice naming this fixture's own outfit or archetype would be its own defect.
        Assert.Empty(created.Where(n => n.Contains("heavy", StringComparison.Ordinal) && n.Contains(FixtureId, StringComparison.Ordinal)));
        var ctx = LookTestKit.Shipped.Value.WithPaths(GearPathMode.Layered, HeldPathMode.Legacy, shipped, catalog);
        var item = LayeredToy.Iron("leggings", "heavy", 2, "iron");
        var outfit = GearLayers.Compose(item, "leggings", "heavy", 2, -1, "iron", KitCatalog.Planoman, ctx);
        _out.WriteLine("notices: " + string.Join("\n", outfit.Notices));
        var fixtureLayers = outfit.Layers.Where(l => GearLayers.BaseOf(l.AssetId) == FixtureId).ToList();
        Assert.Equal(2, fixtureLayers.Count);
        foreach (var fixtureLayer in fixtureLayers)
        {
            var modules = fixtureLayer.Details.Select(d => d.Module).OrderBy(m => m, StringComparer.Ordinal).ToList();
            _out.WriteLine($"{fixtureLayer.AssetId} details: " + string.Join(", ", modules));
            Assert.Contains("strap", modules);
            Assert.Contains("rivet", modules);
        }
    }

    [Fact]
    public void AFixtureLimbTubeWithNoRowOfItsOwnGetsTheGenericCall()
    {
        var outfit = Compose();
        _out.WriteLine("layers: " + string.Join(", ", outfit.Layers.Select(l => l.PieceId + " (" + l.AssetId + ")")));
        _out.WriteLine("notices: " + string.Join("\n", outfit.Notices));
        var fixtureLayers = outfit.Layers.Where(l => GearLayers.BaseOf(l.AssetId) == FixtureId).ToList();
        Assert.Equal(2, fixtureLayers.Count); // .R and .L, the sided archetype's two instances
        foreach (var fixtureLayer in fixtureLayers)
        {
            var modules = fixtureLayer.Details.Select(d => d.Module).OrderBy(m => m, StringComparer.Ordinal).ToList();
            _out.WriteLine($"{fixtureLayer.AssetId} details: " + string.Join(", ", modules));
            Assert.Contains(CrossModule, modules);
        }
        // No MISS and no unknown-archetype notice: the generic call reached a piece the idiom names nowhere, cleanly.
        Assert.Empty(outfit.Notices.Where(n => n.Contains("D186", StringComparison.Ordinal) || n.Contains("no archetype", StringComparison.Ordinal)));
    }

    /// <summary>The same idiom's new row on the cuirass (the torso, never a limb) never fires: the generic row never
    /// over-reaches to a plate it was not written for.</summary>
    [Fact]
    public void TheTorsoCuirassNeverGetsTheLimbRowEither()
    {
        var (cfg, details) = Fixture();
        var (catalog, created) = GearLayersCatalog.Create(cfg, LookTestKit.Kit(), details);
        Assert.Empty(created.Where(n => n.Contains("chestplate", StringComparison.Ordinal) && n.Contains("cuirass", StringComparison.Ordinal)));
        var ctx = LookTestKit.Shipped.Value.WithPaths(GearPathMode.Layered, HeldPathMode.Legacy, details, catalog);
        var outfit = GearLayers.Compose(LayeredToy.Iron(tier: 2), "chestplate", "heavy", 2, -1, "iron", KitCatalog.Planoman, ctx);
        var cuirass = outfit.Layers.Single(l => l.AssetId == "rigid.cuirass");
        var modules = cuirass.Details.Select(d => d.Module).ToList();
        Assert.DoesNotContain(CrossModule, modules);
        _out.WriteLine("cuirass details: " + string.Join(", ", modules));
    }
}
