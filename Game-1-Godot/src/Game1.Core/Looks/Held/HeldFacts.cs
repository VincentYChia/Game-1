using System.Text.Json.Nodes;
using Game1.Core.Data;
using Game1.Core.Looks.Modifiers;
using Game1.Core.Tags;

namespace Game1.Core.Looks;

/// <summary>
/// The HELD domain's reading of <see cref="ItemFacts"/> (H3; request F5-2, whose reference reader is F5's test-side
/// <c>ItemFields</c>; PLAN_DELTA 3: "the JSON is the source of truth"). F9 moved the actual reading (the element and
/// status rules, the weight and grade facts, the notice wording) into the domain-free <see cref="ItemFacts"/>, so
/// W7's future worn adapter (LayerStack) and the test-side fixture reader share it rather than copying it a third
/// time (the audit's "worn and held keep two copies ... W7's LayerStack would be the third"); this file is kept as
/// the held-only name every held call site already uses (<see cref="Domain"/>, <see cref="Library"/>,
/// <see cref="FieldsOf(JsonObject)"/>, <see cref="Of"/>), with the held fact rules documented on
/// <see cref="ItemFacts"/> itself.
/// </summary>
public static class HeldFacts
{
    /// <summary>The domain word the held facts carry (visual-designs.json domains.words).</summary>
    public const string Domain = "held";

    /// <summary>The fields of a raw item record. See <see cref="ItemFacts.FieldsOf(JsonObject)"/>.</summary>
    public static ItemFacts.Fields FieldsOf(JsonObject item) => ItemFacts.FieldsOf(item);

    /// <summary>The fields of a loaded equipment item. See <see cref="ItemFacts.FieldsOf(EquipmentItem)"/>.</summary>
    public static ItemFacts.Fields FieldsOf(EquipmentItem item) => ItemFacts.FieldsOf(item);

    /// <summary>The tag library's element, status and weight words. See <see cref="ItemFacts.Library"/>.</summary>
    public sealed class Library(TagRegistry tags) : ItemFacts.Library(tags);

    /// <summary>The facts of one held item and the adapter's notices, at <see cref="Domain"/>. See <see cref="ItemFacts.Of"/>.</summary>
    public static (EntityFacts Facts, IReadOnlyList<string> Notices) Of(ItemFacts.Fields item, Library library, VisualRows rows, ModifierCatalog catalog,
                                                                     string? role = null)
        => ItemFacts.Of(Domain, item, library, rows, catalog, role);
}
