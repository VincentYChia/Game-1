using System.Text.Json.Nodes;
using Game1.Core.Combat;
using Game1.Core.Data;
using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// S2.MOD-4 (PLAN_DELTA rev 3, row MOD-4: "new permutations, by rows only"), the four permutations that need no new
/// JSON row at all - the system's own existing tables already reach them, or (for one) do not yet, and the gap is
/// reported rather than patched around:
/// <list type="bullet">
/// <item>a new subtype word routed by its tags (no row: IT2's existing classTags table, already shipped, already
///   proven by <see cref="ItemRouteTests.ANewSubtypeWordRoutesByTheClassWordsInItsTags"/>; this row's own fixture is a
///   second, independent example, and prints the game-path column MOD-1 asks for);</item>
/// <item>a new material row that recolours every item made from it (<see cref="AChangedMaterialRowRecoloursEveryItemMadeFromIt"/>:
///   F7's own <c>RecipeMaterialsTests.AnInventedItemReadsItsPlacedMaterialsLikeARecipe</c> already demonstrates this
///   with the shipped steel_ingot row; this test demonstrates the general rule with a fixture row instead);</item>
/// <item>a material with NO row (<see cref="AMaterialWithNoRowIsAFoundGapNotAFix"/>: the delta's own done-when text
///   ("every item made from it draws F7m's derived look with one notice, never the miss colour") does not match
///   RecipeMaterials.Material's actual rule today ("a material with no row... draws the marked 'unknown'... with one
///   notice"), found by reading the code and locked here as the CURRENT, correct behaviour - not patched around,
///   since the fix is RecipeMaterials.cs, outside this row's Files - and routed as request MOD-4-2);</item>
/// <item>an LLM-invented item's JSON, routed AND coloured from its fields and placed materials
///   (<see cref="AnInventedItemsJsonRoutesAndColoursFromItsOwnFieldsAndPlacements"/>: ties F7's placed-materials
///   colouring to IT2's own field-based routing for one synthetic item, in the generator's own placements shape,
///   systems/llm_item_generator.py's materialId/quantity pairs).</item>
/// </list>
/// </summary>
public sealed class Mod4GenericPermutationsTests(ITestOutputHelper output)
{
    private static LookContext Legacy => LookTestKit.Shipped.Value;

    private static EquipmentItem Synthetic(string id, string type, string subtype, string slot, params string[] tags)
        => new() { ItemId = id, Name = id, Tier = 3, Rarity = "rare", Slot = slot, ItemType = type, Subtype = subtype, Tags = tags.ToList() };

    private static string PathsLine(LookContext ctx) => $"GearPath={ctx.GearPath} HeldPath={ctx.HeldPath}";

    // ---- a new subtype word routed by its tags (no row) ----------------------------------------------------------

    [Fact]
    public void ANewSubtypeWordRoutesByItsTagsWithNoNewRow()
    {
        // "zweihander": a word no synonyms row, no WeaponClass word and no shieldSubtypes/toolSubtypes entry knows,
        // carrying the existing classTags word "sword" among its tags - the exact mechanism IT2's own
        // ANewSubtypeWordRoutesByTheClassWordsInItsTags proves (that row's own "cleaver"/"axe" example), on a second,
        // independent word, with the game-path column MOD-1 asks for printed alongside.
        var item = Synthetic("mod4_synthetic_zweihander", "weapon", "zweihander", "mainHand", "melee", "sword", "heavy");
        Assert.Equal((WeaponClass.Unarmed, true, false), WeaponClass.Resolve(item.ItemType, item.Subtype, item.Tags));
        var notices = new List<string>();
        var r = GearLook.Route(item, item.Slot, Legacy, notices);
        output.WriteLine($"[mod4] zweihander -> {r.Kind} {r.Family} pose {r.PoseClass} | {string.Join("; ", r.Chose)} | {PathsLine(Legacy)}");
        foreach (var n in notices) output.WriteLine("    " + n);
        Assert.Equal((ItemRoute.Drawn, "sword_1h", "unarmed"), (r.Kind, r.Family, r.PoseClass));
        Assert.Contains(r.Chose, c => c.StartsWith("tag 'sword' -> sword_1h (routes.classTags", StringComparison.Ordinal));
        Assert.Single(notices, n => n.Contains("by its tag 'sword'", StringComparison.Ordinal));
        // No row anywhere names "zweihander": the whole classTags/synonyms table is unchanged from the shipped file.
        Assert.DoesNotContain("zweihander", Legacy.Gear.Routes.Synonyms.Keys);
        Assert.DoesNotContain("zweihander", Legacy.Gear.Routes.ClassTags.Keys);
    }

    // ---- a new material row that recolours every item made from it -------------------------------------------------

    [Fact]
    public void AChangedMaterialRowRecoloursEveryItemMadeFromIt()
    {
        var (cfg, warning, notices0) = RecipeMaterialsConfig.Load(LookTestKit.Root);
        Assert.Null(warning);
        Assert.Empty(notices0);
        var materials = new MaterialDatabase();
        materials.LoadFromFiles(LookTestKit.Root);
        var recipes = new RecipeDatabase();
        recipes.LoadFromFiles(LookTestKit.Root);
        var palette = MaterialPaletteConfig.Load(LookTestKit.Root).Config;

        RecipeMaterials Reader(RecipeMaterialsConfig c) => new(recipes, materials.Materials.Values, palette, c);
        var before = Reader(cfg).For(GameEquipment.Item("iron_chestplate"));
        Assert.Equal("iron", before.Swatch);

        // ONE row changed (a fixture, "a new material row" read exactly like a shipped one: MaterialPaletteConfig's
        // own rules bind no row to any one item, so a row change recolours every item made from that material, not
        // just the one this test happens to read): iron_ingot's swatch moves from iron to mithril.
        var rows = new Dictionary<string, MaterialRow>(cfg.Rows, StringComparer.Ordinal)
        {
            ["iron_ingot"] = cfg.Rows["iron_ingot"] with { Swatch = "mithril" },
        };
        var mutated = new RecipeMaterialsConfig { Rows = rows, FieldFallback = cfg.FieldFallback, TierDefaults = cfg.TierDefaults };
        var reader = Reader(mutated);
        Assert.Empty(reader.LoadNotices);
        var after = reader.For(GameEquipment.Item("iron_chestplate"));
        output.WriteLine($"[mod4] iron_chestplate field swatch: {before.Swatch} -> {after.Swatch} (iron_ingot's row changed, no other edit)");
        Assert.Equal("mithril", after.Swatch);
        Assert.Empty(after.Notices);
        // Every OTHER item made of iron_ingot recolours too (never a per-item patch): iron_boots, a different slot.
        var boots = reader.For(GameEquipment.Item("iron_boots"));
        output.WriteLine($"[mod4] iron_boots field swatch: {boots.Swatch}");
        Assert.Equal("mithril", boots.Swatch);
    }

    // ---- a material with no row: the found gap, reported, not patched around ----------------------------------------

    /// <summary>
    /// Request MOD-4-2. PLAN_DELTA row MOD-4's done-when text: "a material with NO row (only category, tier and tags:
    /// every item made from it draws F7m's derived look with one notice, never the miss colour)". Read against
    /// <c>RecipeMaterials.Material</c> (src/Game1.Core/Looks/RecipeMaterials.cs:343-352, F7's code, outside this row's
    /// Files): a content material with no recipeMaterials row draws <c>palette.Flair.Miss</c> through the literal
    /// "unknown" swatch, with one notice saying so - never the "derived" colourway LANE-B's F7m wires through
    /// <c>MaterialPaletteConfig.ColourwayFor</c> for a DIFFERENT case entirely (an item that names a material directly,
    /// with no recipe at all). The two mechanisms never meet: RecipeMaterials' per-material-id row and
    /// MaterialPaletteConfig's per-item-material-WORD colourway are separate tables, and nothing in RecipeMaterials.cs
    /// falls back to the second when the first has no row. This is the CURRENT, correct reading of the shipped code
    /// (not a defect this row introduced and not one it should silently patch around, since the fix is RecipeMaterials.cs,
    /// outside weapon-parts-*.json/gear-looks.json/gear-outfits-*.json/material-palette.json): it is locked here so a
    /// future fix (teaching Material() to fall back through categoryRoles + colourways.derived before 'unknown') has a
    /// red case to turn green, and so this test file does not claim a capability the system does not yet have.
    /// </summary>
    [Fact]
    public void AMaterialWithNoRowIsAFoundGapNotAFix()
    {
        var (cfg, warning, notices0) = RecipeMaterialsConfig.Load(LookTestKit.Root);
        Assert.Null(warning);
        Assert.Empty(notices0);
        var materials = new MaterialDatabase();
        materials.LoadFromFiles(LookTestKit.Root);
        var recipes = new RecipeDatabase();
        recipes.LoadFromFiles(LookTestKit.Root);
        var palette = MaterialPaletteConfig.Load(LookTestKit.Root).Config;

        // A row removed for one real content material (etherion_ingot, category metal): the exact mutation
        // EveryContentMaterialIsAPaletteRow's own fixture uses, read here for MOD-4's own permutation sweep.
        var rows = cfg.Rows.Where(kv => kv.Key != "etherion_ingot").ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        var mutated = new RecipeMaterialsConfig { Rows = rows, FieldFallback = cfg.FieldFallback, TierDefaults = cfg.TierDefaults };
        var reader = new RecipeMaterials(recipes, materials.Materials.Values, palette, mutated);
        Assert.Contains(reader.LoadNotices, n => n.Contains("'etherion_ingot' has no recipeMaterials row", StringComparison.Ordinal));

        // worldtree_fishing_rod (an etherion_ingot item, the field by category rank: metal x6 against worldtree_plank's
        // wood x2) is the CURRENT reading: 'unknown', the marked miss colour, with one notice - not a derived swatch.
        // If this assertion ever starts failing, request MOD-4-2 has landed: re-read the request, update this test to
        // the new (correct) expectation, and remove the request's open flag.
        var item = GameEquipment.Item("worldtree_fishing_rod");
        var m = reader.For(item);
        output.WriteLine($"[mod4] {item.ItemId} with etherion_ingot's row removed: swatch={m.Swatch}, notices=[{string.Join(" | ", m.Notices)}]");
        Assert.Equal("unknown", m.Swatch);
        Assert.Contains(m.Notices, n => n.Contains("has no usable recipeMaterials row; drawn as 'unknown'", StringComparison.Ordinal));
        Assert.DoesNotContain(m.Notices, n => n.Contains("derived", StringComparison.Ordinal));
    }

    // ---- an LLM-invented item's JSON: routed and coloured from its fields and placements -----------------------------

    [Fact]
    public void AnInventedItemsJsonRoutesAndColoursFromItsOwnFieldsAndPlacements()
    {
        var materials = new MaterialDatabase();
        materials.LoadFromFiles(LookTestKit.Root);
        var recipes = new RecipeDatabase();
        recipes.LoadFromFiles(LookTestKit.Root);
        var palette = MaterialPaletteConfig.Load(LookTestKit.Root).Config;
        var (cfg, _, _) = RecipeMaterialsConfig.Load(LookTestKit.Root);
        var reader = new RecipeMaterials(recipes, materials.Materials.Values, palette, cfg);

        // The LLM generator's own placements shape (Game-1-modular/systems/llm_item_generator.py: a materialId/quantity
        // pair per placed grid cell, RecipeMaterialsTests' own fixture shape too): a synthetic invented warhammer, named
        // and typed as the generator's response would be (itemId, type, subtype, tags), placed with mithril_ingot (the
        // field) and wolf_pelt (the grip strap).
        var invented = new JsonObject
        {
            ["itemId"] = "invented_moonsteel_warhammer", ["name"] = "Moonsteel Warhammer",
            ["type"] = "weapon", ["subtype"] = "warhammer", ["slot"] = "mainHand",
            ["tags"] = new JsonArray("melee", "heavy"),
            ["inputs"] = new JsonArray(
                new JsonObject { ["materialId"] = "mithril_ingot", ["quantity"] = 6 },
                new JsonObject { ["materialId"] = "wolf_pelt", ["quantity"] = 2 })
        };
        var placed = invented["inputs"]!.AsArray();
        var itemId = (string)invented["itemId"]!;
        var m = reader.ForPlaced(placed, 3, itemId);
        output.WriteLine($"[mod4] {itemId} placed materials: field {m.Field.MaterialId}->{m.Swatch}" +
                         $"{(m.Top("strap") is { } s ? $" strap {s.MaterialId}->{s.Swatch}" : "")}");
        Assert.Equal("placed", m.Source);
        Assert.Empty(m.Notices);
        Assert.Equal(("mithril_ingot", "mithril"), (m.Field.MaterialId, m.Swatch));
        Assert.Equal(("wolf_pelt", "leather"), (m.Top("strap")!.MaterialId, m.Top("strap")!.Swatch));

        // The SAME item's own fields (never its id) route it through IT2's table: "warhammer" is an existing synonyms
        // word (routes.synonyms "warhammer" -> "hammer_2h"), so the invented item draws and swings as a warhammer with
        // no new row of any kind - the generator's schema reaches the SAME route table a hand-written item does.
        var item = new EquipmentItem
        {
            ItemId = itemId, Name = (string)invented["name"]!, Tier = 3, Rarity = "rare", Slot = "mainHand",
            ItemType = "weapon", Subtype = "warhammer", Tags = ["melee", "heavy"],
        };
        var notices = new List<string>();
        var route = GearLook.Route(item, item.Slot, Legacy, notices);
        output.WriteLine($"[mod4] {itemId} route: {route.Kind} {route.Family} pose {route.PoseClass} | {string.Join("; ", route.Chose)} | {PathsLine(Legacy)}");
        Assert.Equal((ItemRoute.Weapon, "hammer_2h"), (route.Kind, route.Family));
        Assert.Contains(route.Chose, c => c.Contains("warhammer", StringComparison.Ordinal) && c.Contains("hammer_2h", StringComparison.Ordinal));
        Assert.Empty(notices);
    }
}
