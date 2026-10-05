using System.Text.Json;
using System.Text.Json.Nodes;
using Game1.Core.Data;
using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// T21, the save extension (people spec section 8, D6, D66; the economy plan's same extension, EIP:483-492,
/// :1130-1137). Enchantments (order, ids, effects), the craft-quality word and the economy's quality score survive a
/// write and a read under EIP's key names, typed here literally; an entry with none of them reads to the item it
/// always did; unknown keys and wrongly typed values are ignored; an equipped preview item is never written.
///
/// Real items and real enchantments: the game's equipment database (GameEquipment) and the shipped enchanting
/// recipes (LookTestKit.Recipes), applied through ApplyEnchantment the way the debug loadout applies them.
///
/// Mutations that turn it red (each run once, recorded in the W0f records):
/// - ReadExtras re-applies each saved enchantment through ApplyEnchantment instead of appending a clone (it refuses
///   the saved sharpness_1 after sharpness_2, and prunes by conflictsWith): TheSavedListIsRestoredVerbatim.
/// - A renamed key (EquipmentPersistence.QualityScoreKey = "quality_score"): KeysAreTheEconomyPlansNames.
/// - A save that writes the preview id (the IsSaved check dropped from WriteEquipment): AnEquippedPreviewIsNotWritten.
/// - WriteExtras writes an empty "enchantments" array for a plain item: APlainEquipmentBlockIsTheOldBytes.
/// - ReadExtras writes a default craft_quality when the key is absent: AnEntryWithNoneOfTheKeysReadsToTodaysItem.
/// </summary>
public class EquipmentPersistenceTests
{
    private static EquipmentItem Item(string id) => GameEquipment.Item(id);

    /// <summary>The shipped enchanting recipe for an enchantment id, as CombatWorld.Weapons finds it.</summary>
    private static Recipe Enchanting(string enchId)
        => LookTestKit.Recipes.Value.Recipes.Values.First(r => r.IsEnchantment && r.OutputId == enchId);

    private static void Apply(EquipmentItem item, string enchId, IReadOnlyList<string>? tags = null)
    {
        var r = Enchanting(enchId);
        var (ok, reason) = item.ApplyEnchantment(enchId, r.EnchantmentName, (JsonObject)r.Effect.DeepClone(), tags);
        Assert.True(ok, $"{enchId} on {item.ItemId}: {reason}");
    }

    /// <summary>An enchantment object exactly as ApplyEnchantment builds it, placed without its rules.</summary>
    private static JsonObject Raw(string enchId)
    {
        var r = Enchanting(enchId);
        return new JsonObject
        {
            ["enchantment_id"] = enchId,
            ["name"] = r.EnchantmentName,
            ["effect"] = r.Effect.DeepClone(),
        };
    }

    /// <summary>What the save writes, as text (SaveSystem writes indented), parsed back the way the loader parses it.</summary>
    private static JsonObject ThroughText(JsonObject block)
        => JsonNode.Parse(block.ToJsonString(new JsonSerializerOptions { WriteIndented = true }))!.AsObject();

    /// <summary>The loader's per-entry rebuild for an equipped slot (SaveSystem.Load): the item from its id, the
    /// durability, then the extension. <paramref name="extras"/> false is the 42e93957 path, which had no extension.</summary>
    private static EquipmentItem Rebuild(JsonObject entry, bool extras = true)
    {
        var item = Item(entry["itemId"]!.GetValue<string>());
        item.DurabilityCurrent = entry["durability"] is JsonValue d && d.TryGetValue<double>(out var v) ? v : 100;
        if (extras) EquipmentPersistence.ReadExtras(entry, item);
        return item;
    }

    private static string Parity(EquipmentItem item) => item.ToParityNode().ToJsonString();

    private static Dictionary<string, EquipmentItem?> Slots(params (string Slot, EquipmentItem Item)[] worn)
    {
        var slots = new EquipmentManager().Slots;
        foreach (var (slot, item) in worn) slots[slot] = item;
        return slots;
    }

    /// <summary>Section 8's example entry, typed literally: the key names, their order after the old keys, and
    /// their values. This is the line that fails if this plan and EIP drift apart.</summary>
    [Fact]
    public void KeysAreTheEconomyPlansNames()
    {
        var sword = Item("iron_shortsword");
        sword.DurabilityCurrent = 92.0;
        sword.Enchantments.Add(new JsonObject
        {
            ["enchantment_id"] = "fire_aspect",
            ["name"] = "Fire Aspect",
            ["effect"] = new JsonObject { ["type"] = "damage_over_time", ["element"] = "fire" },
        });
        sword.Bonuses["craft_quality"] = "Masterwork";
        sword.Bonuses["craft_quality_score"] = 82;

        var entry = EquipmentPersistence.WriteEquipment(Slots(("mainHand", sword)))["mainHand"]!.AsObject();

        const string Section8 = """
            { "itemId": "iron_shortsword", "durability": 92.0,
              "enchantments": [ { "enchantment_id": "fire_aspect", "name": "Fire Aspect", "effect": { "type": "damage_over_time", "element": "fire" } } ],
              "qualityTier": "Masterwork", "qualityScore": 82 }
            """;
        Assert.Empty(JsonTreeComparer.Diff(JsonNode.Parse(Section8), entry));
        Assert.Equal(new[] { "itemId", "durability", "enchantments", "qualityTier", "qualityScore" },
                     entry.Select(kv => kv.Key).ToArray());
        Assert.True(entry["qualityScore"] is JsonValue s && s.TryGetValue<int>(out var points) && points == 82);
    }

    /// <summary>Real enchantments (two families, one with metadata tags), the word and the score, through text and
    /// back onto a fresh item: the parity node (bonuses and enchantments included) and the damage the enchantments
    /// add are what they were. The same round trip for an inventory stack's entry.</summary>
    [Fact]
    public void EnchantmentsQualityAndScoreSurviveASaveAndLoad()
    {
        var sword = Item("iron_shortsword");
        sword.DurabilityCurrent = 187.5;
        Apply(sword, "fire_aspect");
        Apply(sword, "sharpness_2", new[] { "weapon", "damage", "advanced" });
        sword.Bonuses["craft_quality"] = "Superior";
        sword.Bonuses["craft_quality_score"] = 62;
        var helm = Item("steel_helm");
        Apply(helm, "protection_1");
        helm.Bonuses["craft_quality"] = "Fine";       // a word with no score: crafted before the economy's score

        var block = ThroughText(EquipmentPersistence.WriteEquipment(Slots(("mainHand", sword), ("helmet", helm))));
        var sword2 = Rebuild(block["mainHand"]!.AsObject());
        var helm2 = Rebuild(block["helmet"]!.AsObject());

        Assert.Equal(Parity(sword), Parity(sword2));
        Assert.Equal(Parity(helm), Parity(helm2));
        Assert.Equal(new[] { "fire_aspect", "sharpness_2" },
                     sword2.Enchantments.Select(e => e["enchantment_id"]!.GetValue<string>()).ToArray());
        Assert.Equal(sword.GetActualDamage(), sword2.GetActualDamage());       // the enchantment's derived damage survives
        Assert.NotEqual(Item("iron_shortsword").GetActualDamage(), sword2.GetActualDamage());
        Assert.Equal(helm.GetDefenseWithEnchantments(), helm2.GetDefenseWithEnchantments());
        Assert.True(sword2.Bonuses["craft_quality_score"] is JsonValue s && s.TryGetValue<int>(out var p) && p == 62);
        Assert.False(helm2.Bonuses.ContainsKey("craft_quality_score"));
        Assert.False(block["helmet"]!.AsObject().ContainsKey("qualityScore"));

        // An inventory stack's entry: SaveSystem writes slot/itemId/qty/rarity/durability, then the same extras.
        var stackEntry = new JsonObject
        {
            ["slot"] = 4, ["itemId"] = sword.ItemId, ["qty"] = 1, ["rarity"] = sword.Rarity,
            ["durability"] = sword.DurabilityCurrent,
        };
        EquipmentPersistence.WriteExtras(sword, stackEntry);
        Assert.Equal(Parity(sword), Parity(Rebuild(ThroughText(stackEntry))));
    }

    /// <summary>The saved list is ApplyEnchantment's RESULT, so it is restored as saved. This list (sharpness_2,
    /// then fire_aspect, then sharpness_1, which sharpness_2's conflictsWith names) cannot be rebuilt through
    /// ApplyEnchantment: the first block below proves it, so the round trip can tell the two loaders apart.</summary>
    [Fact]
    public void TheSavedListIsRestoredVerbatim()
    {
        var ids = new[] { "sharpness_2", "fire_aspect", "sharpness_1" };

        var reapplied = Item("iron_shortsword");
        foreach (var id in ids)
            reapplied.ApplyEnchantment(id, Enchanting(id).EnchantmentName, (JsonObject)Enchanting(id).Effect.DeepClone());
        Assert.NotEqual(ids, reapplied.Enchantments.Select(e => e["enchantment_id"]!.GetValue<string>()).ToArray());

        var sword = Item("iron_shortsword");
        foreach (var id in ids) sword.Enchantments.Add(Raw(id));
        var back = Rebuild(ThroughText(EquipmentPersistence.WriteEquipment(Slots(("mainHand", sword))))["mainHand"]!.AsObject());

        Assert.Equal(ids, back.Enchantments.Select(e => e["enchantment_id"]!.GetValue<string>()).ToArray());
        Assert.Equal(Parity(sword), Parity(back));
    }

    /// <summary>
    /// A save written at 42e93957 loads with no change. The fixture is that build's format (SaveSystem.Save wrote
    /// {itemId, durability} per equipped slot and {slot, itemId, qty, rarity, durability} per equipment stack); its
    /// axe and pickaxe entries are copied from a real save of that format (user://game1_save_1.json, 2026-09-05; SaveSystem.cs is unchanged from e5298e23 to 42e93957). Every equipment entry rebuilds,
    /// with the extension's reader, to exactly the item the 42e93957 loader built.
    /// </summary>
    [Fact]
    public void AnEntryWithNoneOfTheKeysReadsToTodaysItem()
    {
        const string Old = """
            {
              "inventory": [
                { "slot": 0, "itemId": "iron_shortsword", "qty": 1, "rarity": "common", "durability": 250 },
                { "slot": 3, "itemId": "iron_chestplate", "qty": 1, "rarity": "common", "durability": 12.5 }
              ],
              "equipment": {
                "mainHand": { "itemId": "iron_shortsword", "durability": 92.5 },
                "helmet": { "itemId": "steel_helm", "durability": 500 },
                "axe": { "itemId": "copper_axe", "durability": 500 },
                "pickaxe": { "itemId": "copper_pickaxe", "durability": 500 }
              }
            }
            """;
        var root = JsonNode.Parse(Old)!.AsObject();
        var entries = root["equipment"]!.AsObject().Select(kv => kv.Value!.AsObject())
            .Concat(root["inventory"]!.AsArray().Select(n => n!.AsObject())).ToList();
        Assert.Equal(6, entries.Count);
        foreach (var entry in entries)
        {
            var today = Rebuild(entry, extras: false);
            var withExtras = Rebuild(entry);
            Assert.Equal(Parity(today), Parity(withExtras));
            Assert.Empty(withExtras.Enchantments);
            Assert.False(withExtras.Bonuses.ContainsKey("craft_quality"));
            Assert.False(withExtras.Bonuses.ContainsKey("craft_quality_score"));
        }
    }

    /// <summary>An outfit with no enchantment and no quality writes the bytes 42e93957's writer wrote (its loop,
    /// typed here), so a plain save is unchanged and the extension costs nothing until an item carries a fact.</summary>
    [Fact]
    public void APlainEquipmentBlockIsTheOldBytes()
    {
        var sword = Item("iron_shortsword");
        sword.DurabilityCurrent = 92.5;
        var slots = Slots(("mainHand", sword), ("helmet", Item("steel_helm")), ("chestplate", Item("iron_chestplate")),
                          ("axe", Item("copper_axe")), ("pickaxe", Item("copper_pickaxe")));

        var old = new JsonObject();
        foreach (var (slotName, item) in slots)
            if (item is not null)
                old[slotName] = new JsonObject { ["itemId"] = item.ItemId, ["durability"] = item.DurabilityCurrent };

        var indented = new JsonSerializerOptions { WriteIndented = true };
        Assert.Equal(old.ToJsonString(indented), EquipmentPersistence.WriteEquipment(slots).ToJsonString(indented));
    }

    /// <summary>Only the three keys, each only with the type the writer gives it: other keys (a misspelt key, the
    /// economy's own root keys) and wrongly typed values change nothing; inside a real list, non-objects are skipped.</summary>
    [Fact]
    public void UnknownKeysAndWrongTypesAreIgnored()
    {
        var entry = JsonNode.Parse("""
            { "itemId": "iron_shortsword", "durability": 50,
              "enchantment": [ { "enchantment_id": "fire_aspect", "name": "Fire Aspect", "effect": {} } ],
              "quality_score": 90, "qualityGrade": "Legendary", "economy": { "v": 1 },
              "qualityTier": 3, "qualityScore": "82" }
            """)!.AsObject();
        var item = Rebuild(entry);
        Assert.Equal(Parity(Rebuild(entry, extras: false)), Parity(item));

        foreach (var badScore in new[] { "82.5", "true", "null", "[82]" })
        {
            var e = JsonNode.Parse($$"""{ "itemId": "iron_shortsword", "durability": 50, "qualityScore": {{badScore}} }""")!.AsObject();
            Assert.False(Rebuild(e).Bonuses.ContainsKey("craft_quality_score"), badScore);
        }
        var whole = JsonNode.Parse("""{ "itemId": "iron_shortsword", "durability": 50, "qualityScore": 82.0 }""")!.AsObject();
        Assert.True(Rebuild(whole).Bonuses["craft_quality_score"] is JsonValue w && w.TryGetValue<int>(out var p) && p == 82);

        var notAList = JsonNode.Parse("""{ "itemId": "iron_shortsword", "durability": 50, "enchantments": "fire_aspect" }""")!.AsObject();
        Assert.Empty(Rebuild(notAList).Enchantments);

        var mixed = JsonNode.Parse("""
            { "itemId": "iron_shortsword", "durability": 50,
              "enchantments": [ 1, "fire_aspect", null, { "enchantment_id": "fire_aspect", "name": "Fire Aspect", "effect": { "type": "damage_over_time" } } ] }
            """)!.AsObject();
        Assert.Equal(new[] { "fire_aspect" }, Rebuild(mixed).Enchantments.Select(e => e["enchantment_id"]!.GetValue<string>()).ToArray());
    }

    /// <summary>The writer's three conditions: an empty list, a quality that is not a string and a score that is
    /// not a whole number are not written; a whole-valued score of either kind (code int, parsed 82.0) is written as
    /// an int.</summary>
    [Fact]
    public void OnlyWhatIsSetIsWritten()
    {
        var item = Item("iron_shortsword");
        item.Bonuses["craft_quality"] = 3;
        item.Bonuses["craft_quality_score"] = 82.5;
        var entry = new JsonObject();
        EquipmentPersistence.WriteExtras(item, entry);
        Assert.Empty(entry);

        item.Bonuses["craft_quality_score"] = JsonNode.Parse("82.0");
        EquipmentPersistence.WriteExtras(item, entry);
        Assert.Equal(new[] { "qualityScore" }, entry.Select(kv => kv.Key).ToArray());
        Assert.Equal("82", entry["qualityScore"]!.ToJsonString());
    }

    /// <summary>D66: an equipped "preview:" item (ARMOR_LOADOUT's code-built item, built here with D66's fields)
    /// is not written, so the slot loads empty; a malformed preview id is not written either; the real item worn
    /// beside it is; an id with "preview" anywhere but its start is an ordinary item.</summary>
    [Fact]
    public void AnEquippedPreviewIsNotWritten()
    {
        var preview = new EquipmentItem
        {
            ItemId = "preview:chestplate:mail:3:steel", Name = "Mail (preview)", Tier = 3, Rarity = "common",
            Slot = "chestplate", Subtype = "mail", ItemType = "armor", Tags = new List<string> { "medium" },
        };
        var malformed = new EquipmentItem { ItemId = "preview:boots", Name = "x", Tier = 1, Rarity = "common", Slot = "boots" };
        var helm = Item("steel_helm");

        var block = EquipmentPersistence.WriteEquipment(Slots(("chestplate", preview), ("boots", malformed), ("helmet", helm)));

        Assert.Equal(new[] { "helmet" }, block.Select(kv => kv.Key).ToArray());
        Assert.DoesNotContain("preview:", block.ToJsonString());
        Assert.False(EquipmentPersistence.IsSaved(preview));
        Assert.False(EquipmentPersistence.IsSaved(malformed));
        Assert.True(EquipmentPersistence.IsSaved(helm));
        Assert.True(EquipmentPersistence.IsPreviewId("preview:offHand:tower:1:iron"));
        Assert.False(EquipmentPersistence.IsPreviewId("previewer_blade"));
        Assert.False(EquipmentPersistence.IsPreviewId("iron_preview:x"));
        Assert.False(EquipmentPersistence.IsPreviewId(null));
    }
}
