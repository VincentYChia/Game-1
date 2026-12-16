using System.Text.Json.Nodes;

namespace Game1.Core.Looks.Modifiers;

/// <summary>
/// Which components an effect reaches (VISUAL_ASSET_SYSTEM.md 4.4). The keys are a closed list and every key is a
/// MEANING: purpose, design, body role, region, stratum, slot, part kind, template-local component name, host word,
/// swatch role and swatch class. There is no ID key (R8: target by meaning, never by part, bone, archetype or entity
/// ID); the two ID keys `part` and `bone` exist only for migration rows (VAS 4.14), which only test fixtures may hold.
///
/// A selector is STRICT: an unknown key is a load error, and so is a value that names nothing in any registry (a
/// stale name or a typo is refused, never silently "no host"). "No host" is reserved for a value that exists but is
/// absent on this entity (a frost row aimed at manes on a beetle), which provenance records. A list value matches any
/// of its members; several keys must all match.
/// </summary>
public sealed record Selector(IReadOnlyDictionary<string, IReadOnlyList<string>> Terms)
{
    public static readonly Selector Empty = new(new Dictionary<string, IReadOnlyList<string>>());

    public static readonly IReadOnlyList<string> Keys = new[]
        { "purpose", "design", "role", "region", "stratum", "slot", "kind", "component", "host", "swatch", "swatchClass" };

    /// <summary>The ID keys a migration row alone may use (VAS 4.14 item 1).</summary>
    public static readonly IReadOnlyList<string> MigrationKeys = new[] { "part", "bone" };

    /// <summary>The swatch classes the palette publishes (VAS 4.4 item 1; FOLD_IN 3.2).</summary>
    public static readonly IReadOnlyList<string> SwatchClasses = new[] { "neutral", "saturated", "emissive" };

    public bool UsesIdKey => Terms.Keys.Any(k => MigrationKeys.Contains(k));

    /// <summary>True when every term matches the component.</summary>
    public bool Matches(ComponentDecl c)
    {
        foreach (var (key, values) in Terms)
        {
            var ok = key switch
            {
                "host" => c.Hosts.Any(h => values.Contains(h, StringComparer.Ordinal)),
                "part" or "bone" => c.Ids.Any(h => values.Contains(h, StringComparer.Ordinal)),
                _ => Field(c, key) is { } f && values.Contains(f, StringComparer.Ordinal),
            };
            if (!ok) return false;
        }
        return true;
    }

    private static string? Field(ComponentDecl c, string key) => key switch
    {
        "purpose" => c.Purpose,
        "design" => c.Design,
        "role" => c.Role,
        "region" => c.Region,
        "stratum" => c.Stratum,
        "slot" => c.Slot,
        "kind" => c.Kind,
        "component" => c.Name,
        "swatch" => c.Swatch,
        "swatchClass" => c.SwatchClass,
        _ => null,
    };

    /// <summary>The selector as provenance prints it, keys in the closed list's order.</summary>
    public override string ToString() =>
        "{" + string.Join(" ", Terms.OrderBy(t => Order(t.Key)).Select(t => t.Key + ":" + string.Join("|", t.Value))) + "}";

    private static int Order(string k)
    {
        for (var i = 0; i < Keys.Count; i++) if (Keys[i] == k) return i;
        return Keys.Count + (k == "part" ? 0 : 1);
    }

    /// <summary>
    /// Parses a selector object. <paramref name="exists"/> answers whether a (key, value) names something in any
    /// registry (the catalog's purposes, designs and hosts, the domain loaders' roles, regions, strata, slots, kinds,
    /// components and swatches, and the closed swatch classes). An ID key is accepted only when
    /// <paramref name="migration"/>; an empty selector is refused (an effect must say what it reaches).
    /// </summary>
    public static Selector? Parse(JsonNode? node, Func<string, string, bool> exists, bool migration, out string? error)
    {
        error = null;
        if (node is not JsonObject o || o.Count == 0) { error = "select is not a non-empty object"; return null; }
        var terms = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var (k, v) in o)
        {
            var isId = MigrationKeys.Contains(k);
            if (!Keys.Contains(k) && !isId) { error = $"unknown selector key '{k}' (VAS 4.4: {string.Join(", ", Keys)})"; return null; }
            if (isId && !migration) { error = $"selector key '{k}' targets by ID, which only a migration row may do (R8, VAS 4.14)"; return null; }
            var words = When.Words(v);
            if (words is null || words.Count == 0) { error = $"select.{k} is not a word or a non-empty list of words"; return null; }
            if (!isId)
                foreach (var w in words)
                    if (!exists(k, w)) { error = $"select.{k} '{w}' names nothing in any registry (VAS 4.4 item 2)"; return null; }
            terms[k] = words;
        }
        return new Selector(terms);
    }
}
