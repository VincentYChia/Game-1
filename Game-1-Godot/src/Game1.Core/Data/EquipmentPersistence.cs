using System.Text.Json;
using System.Text.Json.Nodes;

namespace Game1.Core.Data;

/// <summary>
/// The save's equipment extension (people spec section 8, D6; the economy plan's same extension, EIP:483-492,
/// :1023, :1130-1137). Every equipment entry the save writes (an equipped slot, and an inventory stack that carries
/// equipment data) gains three optional keys beside its itemId and durability:
///   "enchantments"  item.Enchantments verbatim, written only when non-empty;
///   "qualityTier"   item.Bonuses["craft_quality"] (the word), written only when it is a string;
///   "qualityScore"  item.Bonuses["craft_quality_score"] (EIP's 0-100 int), written only when it is an integer.
///
/// WHY one shared, engine-free file: two plans define this one fact for the same entries, and two key sets would
/// split the save format permanently (Appendix D, DAT-1). The names are EIP's, typed literally by
/// EquipmentPersistenceTests (T21), so a drift between the plans fails a test. Whichever of the people build (W0f)
/// and economy P0 lands first writes this file; the other reuses it. It lives in Core so the round trip is tested
/// without Godot; SaveSystem only calls it.
///
/// WHY the load appends a deep clone instead of calling ApplyEnchantment: the saved list is already the RESULT of
/// ApplyEnchantment's rules (dup check, higher-tier refusal, conflictsWith pruning, order of application). Running
/// those rules again could reorder, prune or refuse what the player had (a sharpness_2 saved before a sharpness_1
/// would refuse the second), so the list is restored exactly as it was saved.
///
/// WHY every key is optional and read by name: a save written before this extension (HEAD 42e93957) has none of
/// them and must load exactly as it did (ReadExtras is then a no-op), and a new save opened by an older build keeps
/// working because that loader reads its own keys by name and ignores the rest. The save's version is unchanged.
///
/// The gameplay consequence, stated (section 8): enchantments, and the damage and defense EquipmentItem derives
/// from them, now survive a save and load. Enchantments reach items only through the debug loadouts today, so a
/// normal session cannot see the difference; the parity trace never saves or loads.
/// </summary>
public static class EquipmentPersistence
{
    /// <summary>EIP's key for the enchantment list (each {enchantment_id, name, effect, metadata_tags?}).</summary>
    public const string EnchantmentsKey = "enchantments";

    /// <summary>EIP's key for the craft-quality word (Normal, Fine, Superior, Masterwork, Legendary).</summary>
    public const string QualityTierKey = "qualityTier";

    /// <summary>EIP's key for the economy's 0-100 craft-quality score.</summary>
    public const string QualityScoreKey = "qualityScore";

    /// <summary>
    /// The id prefix of an armor-loadout preview item (D66: "preview:&lt;slot&gt;:&lt;family&gt;:&lt;tier&gt;:&lt;material&gt;",
    /// built in code by ARMOR_LOADOUT for families no shipped item uses yet; GearLook.TryPreview takes it apart).
    /// Matched as a prefix, not parsed: ANY id that starts with it is a preview, a malformed one included, because
    /// no shipped or generated item id starts with "preview:" and a preview must never reach a save.
    /// </summary>
    public const string PreviewPrefix = "preview:";

    // The two Bonuses keys the extension carries. "craft_quality" is what CraftingScreen.StampQuality stamps and
    // ItemTooltip.Quality and GradeRung read; "craft_quality_score" is EIP's int beside it (EIP:483-484).
    private const string QualityWordBonus = "craft_quality";
    private const string QualityScoreBonus = "craft_quality_score";

    /// <summary>True for an id that starts with <see cref="PreviewPrefix"/>.</summary>
    public static bool IsPreviewId(string? itemId) =>
        itemId is not null && itemId.StartsWith(PreviewPrefix, StringComparison.Ordinal);

    /// <summary>
    /// Whether the save writes this item at all. A preview item is never written (D66, COR-42): the save writes
    /// every non-null slot (fact 83), and on load an id the database does not know is skipped, so writing one
    /// would only drop it silently a step later. Skipping it here makes a save taken under ARMOR_LOADOUT load with
    /// those slots empty, exactly as if they had never been worn.
    /// </summary>
    public static bool IsSaved(EquipmentItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return !IsPreviewId(item.ItemId);
    }

    /// <summary>
    /// The save's "equipment" block: one {itemId, durability, extras} entry per non-null slot that
    /// <see cref="IsSaved"/>, keyed by slot name, in the slot dictionary's own order (the order SaveSystem always
    /// wrote). WHY the equipped write site lives here and not in SaveSystem: it is the one site where the preview
    /// skip matters (a preview is only ever equipped), and SaveSystem is engine-bound and linked into no test, so a
    /// skip written there could be deleted with every test still green. Here T21 runs the exact code the save runs.
    /// An item with no enchantments and no quality writes exactly the two keys it wrote at 42e93957.
    /// </summary>
    public static JsonObject WriteEquipment(IEnumerable<KeyValuePair<string, EquipmentItem?>> slots)
    {
        ArgumentNullException.ThrowIfNull(slots);
        var equipment = new JsonObject();
        foreach (var (slotName, item) in slots)
        {
            if (item is null || !IsSaved(item)) continue;
            var entry = new JsonObject
            {
                ["itemId"] = item.ItemId,
                ["durability"] = item.DurabilityCurrent,
            };
            WriteExtras(item, entry);
            equipment[slotName] = entry;
        }
        return equipment;
    }

    /// <summary>
    /// Adds the extension's keys to one save entry, each only when the item carries that fact, after the keys the
    /// entry already has (so an old-shaped entry's bytes are unchanged when the item carries none of them).
    /// </summary>
    public static void WriteExtras(EquipmentItem item, JsonObject entry)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(entry);

        if (item.Enchantments.Count > 0)
        {
            // Verbatim and in order; cloned because a JsonNode has one parent, and the item keeps its own list.
            var list = new JsonArray();
            foreach (var ench in item.Enchantments) list.Add(ench.DeepClone());
            entry[EnchantmentsKey] = list;
        }

        if (item.Bonuses.TryGetPropertyValue(QualityWordBonus, out var word) && word is JsonValue wv
            && wv.GetValueKind() == JsonValueKind.String)
            entry[QualityTierKey] = wv.GetValue<string>();

        if (item.Bonuses.TryGetPropertyValue(QualityScoreBonus, out var score) && TryInteger(score, out var points))
            entry[QualityScoreKey] = points;
    }

    /// <summary>
    /// Restores the extension's keys from one save entry onto an item the loader has just rebuilt from its id
    /// (after CreateEquipmentFromId and the durability). Each key is applied only when it has the type the writer
    /// gives it; a missing key, an unknown key or a wrongly typed value changes nothing, so an entry written before
    /// the extension rebuilds the same item it always did.
    /// </summary>
    public static void ReadExtras(JsonObject entry, EquipmentItem item)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(item);

        if (entry.TryGetPropertyValue(EnchantmentsKey, out var list) && list is JsonArray array)
            foreach (var ench in array)
                if (ench is JsonObject obj)
                    item.Enchantments.Add((JsonObject)obj.DeepClone());   // never ApplyEnchantment: see the type's summary

        if (entry.TryGetPropertyValue(QualityTierKey, out var word) && word is JsonValue wv
            && wv.GetValueKind() == JsonValueKind.String)
            item.Bonuses[QualityWordBonus] = wv.GetValue<string>();

        if (entry.TryGetPropertyValue(QualityScoreKey, out var score) && TryInteger(score, out var points))
            item.Bonuses[QualityScoreBonus] = points;   // an int, as EIP's code writes it, so every reader sees one kind
    }

    /// <summary>
    /// A JSON number with a whole value that fits an int, however the node was made: parsed from save text (a
    /// JsonElement-backed value, where "82" converts to int but "82.0" only to double) or written by code
    /// (JsonValue.Create(82), which converts only to its own CLR type). Strings, booleans and fractions are not
    /// integers. The same reading as GradeRung's, which accepts a whole-valued score of either kind.
    /// </summary>
    private static bool TryInteger(JsonNode? node, out int value)
    {
        value = 0;
        if (node is not JsonValue v || v.GetValueKind() != JsonValueKind.Number) return false;
        if (v.TryGetValue<int>(out value)) return true;
        if (v.TryGetValue<long>(out var l))
        {
            if (l < int.MinValue || l > int.MaxValue) return false;
            value = (int)l;
            return true;
        }
        if (v.TryGetValue<double>(out var d) && double.IsFinite(d) && d == Math.Floor(d)
            && d >= int.MinValue && d <= int.MaxValue)
        {
            value = (int)d;
            return true;
        }
        return false;
    }
}
