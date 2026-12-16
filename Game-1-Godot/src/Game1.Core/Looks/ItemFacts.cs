using System.Text.Json.Nodes;
using Game1.Core.Data;
using Game1.Core.Looks.Modifiers;
using Game1.Core.Tags;

namespace Game1.Core.Looks;

/// <summary>
/// F9 ("One SurfaceColour resolver and one ItemFacts adapter, before W7"; audit MOD-A, 2026-11-28): one item's own
/// JSON FIELDS folded into one <see cref="EntityFacts"/>, for ANY domain (PLAN_DELTA section 3: "the JSON is the
/// source of truth"). H3's held path read this with <c>domain</c> fixed at "held" (through <see cref="HeldFacts"/>,
/// which keeps its held-only doc, its <see cref="HeldFacts.Fields"/>-shaped call sites and its <c>Domain</c> word,
/// and now forwards here); F5's fixtures (the test-side <c>ItemFields</c> of GearStackRowsTests) read it domain by
/// domain for armor, held and placed alike; W7's future worn modifier-stack adapter (LayerStack) reads it with
/// "worn", so a third hand-copy of this reading never exists (the row's own title: "before W7"). The rules, each
/// closing one silent failure:
/// <list type="number">
/// <item>The element words are every <c>attributes[].element</c> (that field always means an element), plus every
///   word of <c>effectTags</c> and <c>metadata.tags</c> that the TAG LIBRARY (tag-definitions.JSON) classes as
///   <c>damage_type</c>, <c>status_debuff</c>, <c>status_buff</c> or <c>special</c>, by name or by alias: so an item
///   whose only element is <c>attributes[].element: fire</c> still gets the fire film.</item>
/// <item>A word that is a MEMBER of another category is that category, never an alias: <c>light</c> is an
///   <c>armor_type</c> member and also listed in holy's aliases, so reading tags raw made every light item holy.</item>
/// <item>The words go to <see cref="VisualRows.ResolveSet"/> and to <see cref="EntityFacts.Tokens"/>, so the stack's
///   provenance names an unclassified token; the adapter adds the notice only it can write, naming the FIELD
///   (the stack cannot know that <c>attributes[].element</c> always means an element).</item>
/// <item>A status word beside a DIFFERENT presentation element shows nothing of its own (status.mark stands aside,
///   request F5-5); the adapter says so, so the case is never silent.</item>
/// <item>The other facts: <c>tier</c>; <c>rarity</c> through <see cref="ModifierCatalog.GradeOf"/>; the
///   <see cref="WeightCategory"/> word of <c>metadata.tags</c> as <see cref="EntityFacts.Weight"/> (read from the
///   TAG LIBRARY, never a hand list, so a weight word the library adds is a weight here with no code change: the
///   SAME rule <see cref="Game1.Core.Looks.Layers.GearLayersConfig"/>'s <c>byWeight</c> lint now reads it by); the
///   item id as <see cref="EntityFacts.SeedKey"/> ONLY (the sanctioned jitter of A3: it moves
///   <c>variation.phase</c>, never which look an item gets); the domain word as declared;
///   <c>metadata.narrative</c> never read.</item>
/// </list>
/// Pure, given the tag library, the visual rows and the catalog.
/// </summary>
public static class ItemFacts
{
    private static readonly string[] ElementCategories = ["damage_type"];
    private static readonly string[] StatusCategories = ["status_debuff", "status_buff", "special"];

    /// <summary>The tag-library category whose members are the weight words (review minor 7).</summary>
    public const string WeightCategory = "armor_type";

    /// <summary>The fields the facts are read from, by their JSON names (an <see cref="EquipmentItem"/> or a raw item
    /// record fills them the same way, so a hand-written and an LLM-invented item resolve through one chain).</summary>
    public sealed record Fields(string ItemId, int? Tier, string? Rarity, IReadOnlyList<string> AttributeElements,
                                IReadOnlyList<string> EffectTags, IReadOnlyList<string> MetadataTags);

    /// <summary>The fields of a raw item record (<c>itemId</c>, <c>tier</c>, <c>rarity</c>, <c>attributes[].element</c>,
    /// <c>effectTags</c>, <c>metadata.tags</c>).</summary>
    public static Fields FieldsOf(JsonObject item)
    {
        ArgumentNullException.ThrowIfNull(item);
        static IReadOnlyList<string> Strs(JsonNode? n) => n is JsonArray a
            ? a.Where(x => x is JsonValue v && v.TryGetValue<string>(out _)).Select(x => x!.GetValue<string>()).ToArray() : [];
        var attrs = item["attributes"] is JsonArray aa
            ? aa.Select(a => a?["element"] is JsonValue ev && ev.TryGetValue<string>(out var e) ? e : null).OfType<string>().ToArray() : [];
        // F9: tries int first (a hand-built fixture's JsonValue, boxed as the C# literal's own type, which a plain
        // TryGetValue<double> does not widen to) then double (a parsed JsON number, whose JsonElement backing reads
        // as either), so a fixture item built with object-initializer ints and a parsed shipped item both read tier.
        int? tier = item["tier"] is JsonValue tv
            ? (tv.TryGetValue<int>(out var ti) ? ti : tv.TryGetValue<double>(out var td) ? (int)td : null)
            : null;
        return new Fields(item["itemId"]?.GetValue<string>() ?? "", tier, item["rarity"]?.GetValue<string>(), attrs,
                          Strs(item["effectTags"]), Strs(item["metadata"]?["tags"]));
    }

    /// <summary>The fields of a loaded equipment item. The loader keeps no <c>attributes</c> block today, so its element
    /// list is empty here (request H3-2 asks the data row that owns EquipmentItem to keep it); the tag and effect-tag
    /// words are the item's.</summary>
    public static Fields FieldsOf(EquipmentItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var effect = item.EffectTags is JsonArray ea
            ? ea.Where(x => x is JsonValue v && v.TryGetValue<string>(out _)).Select(x => x!.GetValue<string>()).ToArray() : [];
        return new Fields(item.ItemId, (int)item.Tier, item.Rarity, [], effect, item.Tags);
    }

    /// <summary>The tag library's element and status words (word or alias to its category), every category MEMBER
    /// (a member is never read as another word's alias, rule 2) and the <see cref="WeightCategory"/> members.</summary>
    public class Library
    {
        private readonly Dictionary<string, string> _word = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _members = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _weights = new(StringComparer.OrdinalIgnoreCase);

        public Library(TagRegistry tags)
        {
            ArgumentNullException.ThrowIfNull(tags);
            foreach (var (_, list) in tags.Categories.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                foreach (var w in list) _members.Add(w);
            if (tags.Categories.TryGetValue(WeightCategory, out var weights))
                foreach (var w in weights) _weights.Add(w);
            foreach (var cat in ElementCategories.Concat(StatusCategories))
                if (tags.Categories.TryGetValue(cat, out var words))
                    foreach (var name in words)
                    {
                        _word[name] = cat;
                        if (tags.Definitions.TryGetValue(name, out var def))
                            foreach (var alias in def.Aliases)
                                if (!_members.Contains(alias)) _word.TryAdd(alias, cat);
                    }
        }

        /// <summary>"element", "status" or null (not an element or a status word).</summary>
        public string? ClassOf(string word) => _word.TryGetValue(word, out var cat) ? (ElementCategories.Contains(cat) ? "element" : "status") : null;

        /// <summary>Whether the library knows the word at all (as a member of any category, or an element or status
        /// word or alias).</summary>
        public bool Knows(string word) => _members.Contains(word) || _word.ContainsKey(word);

        /// <summary>Whether the word is a member of the library's <see cref="WeightCategory"/> (a weight word).</summary>
        public bool IsWeight(string word) => _weights.Contains(word);

        /// <summary>The library's weight words, in the tag file's own order (<see cref="Game1.Core.Looks.Layers.GearLayersConfig"/>'s
        /// <c>byWeight</c> lint reads them from here too, F9, so the one vocabulary never drifts in two files).</summary>
        public IReadOnlyList<string> WeightWords(TagRegistry tags) => tags.Categories.TryGetValue(WeightCategory, out var w) ? w : [];
    }

    /// <summary>The facts of one item in one <paramref name="domain"/>, and the adapter's notices (each prefixed
    /// <c>[looks] &lt;itemId&gt;:</c>).</summary>
    public static (EntityFacts Facts, IReadOnlyList<string> Notices) Of(string domain, Fields item, Library library, VisualRows rows,
                                                                         ModifierCatalog catalog, string? role = null)
    {
        ArgumentNullException.ThrowIfNull(domain);
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(catalog);
        var notices = new List<string>();
        var words = new List<(string Word, string Field)>();
        foreach (var e in item.AttributeElements) words.Add((e, "attributes[].element"));
        foreach (var w in item.EffectTags) if (library.ClassOf(w) is not null) words.Add((w, "effectTags"));
        foreach (var w in item.MetadataTags) if (library.ClassOf(w) is not null) words.Add((w, "metadata.tags"));

        var elementWords = new List<string>();
        foreach (var (w, field) in words)
        {
            if (elementWords.Contains(w, StringComparer.OrdinalIgnoreCase)) continue;
            elementWords.Add(w);
            if (rows.Canonical(w) is not null) continue;
            notices.Add(library.Knows(w)
                ? $"[looks] {item.ItemId}: {field} word '{w}' is a {library.ClassOf(w) ?? "word"} of the tag library with no row in visual-rows.json: it moves nothing"
                : $"[looks] {item.ItemId}: {field} word '{w}' is outside the tag library and has no row in visual-rows.json: it moves nothing");
        }
        var presentation = elementWords.Select(w => rows.Canonical(w)).FirstOrDefault(k => k is not null && catalog.AnyElement.Contains(k));
        if (presentation is not null)
            foreach (var (w, field) in words.DistinctBy(x => x.Word, StringComparer.OrdinalIgnoreCase))
                if (library.ClassOf(w) == "status" && rows.Canonical(w) is { } k && !catalog.AnyElement.Contains(k))
                    notices.Add($"[looks] {item.ItemId}: {field} word '{w}' is a status beside the element '{presentation}': status.mark stands aside, so it shows nothing of its own");

        var weight = item.MetadataTags.FirstOrDefault(library.IsWeight);
        var (rung, progress, _) = catalog.GradeOf(item.Rarity, null, out var unknownGrade);
        if (unknownGrade is not null) notices.Add($"[looks] {item.ItemId}: rarity '{unknownGrade}' is not a grade word: no glimmer");

        var facts = new EntityFacts
        {
            Domain = domain,
            Tier = item.Tier,
            GradeRung = rung,
            GradeProgress = progress,
            Weight = weight,
            Role = role,
            Elements = rows.ResolveSet(elementWords, catalog.RiderFactor, 0.15),
            Tokens = elementWords.Select(w => new TokenClass(w, null, null)).ToList(),
            SeedKey = item.ItemId,
        };
        return (facts, notices);
    }
}
