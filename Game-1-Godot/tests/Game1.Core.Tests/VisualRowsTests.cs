using System.Text.Json;
using System.Text.Json.Nodes;
using Game1.Core.Content;
using Game1.Core.Data;
using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// M0 — the cheap measurement that gates the expensive build.
///
/// The claim under test is "the rows are the product": a row per enum value over a closed vocabulary
/// buys a semantic's visuals at zero per-instance cost. That claim is only true if the rows actually
/// cover what SHIPPED CONTENT carries — not what the tag dictionary advertises. An earlier analysis
/// derived from the dictionary instead of the data and produced a domain of unfounded claims.
/// </summary>
public class VisualRowsTests
{
    private static VisualRows Load()
    {
        var root = ContentPaths.TryGetContentRoot();
        Assert.NotNull(root);
        var rows = new VisualRows();
        rows.Load(root!);
        Assert.True(rows.Loaded, "visual-rows.json must load from the content root");
        return rows;
    }

    /// <summary>Every tag value found under the given keys anywhere in a JSON tree.</summary>
    private static void Collect(JsonNode? node, HashSet<string> keys, List<string> into)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (var (k, v) in o)
                {
                    if (keys.Contains(k))
                    {
                        if (v is JsonValue jv && jv.TryGetValue<string>(out var s)) into.Add(s);
                        else if (v is JsonArray arr)
                            foreach (var e in arr)
                                if (e is JsonValue ev && ev.TryGetValue<string>(out var es)) into.Add(es);
                    }
                    Collect(v, keys, into);
                }
                break;
            case JsonArray a:
                foreach (var e in a) Collect(e, keys, into);
                break;
        }
    }

    private static List<string> TagsFrom(string relativeDir, string pattern, params string[] keyNames)
    {
        var root = ContentPaths.TryGetContentRoot()!;
        var dir = Path.Combine(root, relativeDir);
        var found = new List<string>();
        if (!Directory.Exists(dir)) return found;
        var keys = new HashSet<string>(keyNames, StringComparer.Ordinal);
        foreach (var f in Directory.GetFiles(dir, pattern))
        {
            JsonNode? parsed;
            try { parsed = JsonNode.Parse(File.ReadAllText(f)); }
            catch (JsonException) { continue; }
            Collect(parsed, keys, found);
        }
        return found;
    }

    // ---- the coverage measurement ---------------------------------------------------------------

    [Fact]
    public void EveryCanonicalDamageTypeHasARow()
    {
        // The closed vocabulary, taken from tag-definitions.JSON's own damage_type category.
        var rows = Load();
        string[] canonical =
        {
            "physical", "slashing", "piercing", "crushing", "fire", "frost", "lightning",
            "poison", "holy", "shadow", "arcane", "chaos", "energy",
        };
        var missing = canonical.Where(t => rows.Canonical(t) is null).ToList();
        Assert.True(missing.Count == 0, "damage types with no visual row: " + string.Join(", ", missing));
    }

    [Fact]
    public void ShippedItemEffectTagsResolveDespiteInconsistentCasing()
    {
        // Real content ships `Physical`, `SLASHING`, `Single`, `BURN`. A case-sensitive lookup drops
        // every one of them to a fallback colour — silently, which is the worst kind.
        var rows = Load();
        foreach (var t in new[] { "Physical", "SLASHING", "physical", "FIRE", "Fire" })
            Assert.False(rows.Resolve(new[] { t }).IsMiss, $"'{t}' must resolve regardless of casing");
    }

    [Fact]
    public void ElementAliasesUsedByShippedContentResolveToOneCanonicalRow()
    {
        // `ice` and `frost` both ship; canonical is `frost`. They must be the SAME row, or frost
        // items and ice items quietly render as two different elements.
        var rows = Load();
        Assert.Equal("frost", rows.Canonical("ice"));
        Assert.Equal("frost", rows.Canonical("frost"));
        Assert.Equal(rows.Resolve(new[] { "ice" }).Hue, rows.Resolve(new[] { "frost" }).Hue);
        Assert.Equal("arcane", rows.Canonical("magical"));
    }

    [Fact]
    public void ValuesThatShipButAppearInNoPaletteAreCovered()
    {
        // `water` and `void` appear in shipped content while being absent from both colour tables.
        var rows = Load();
        foreach (var t in new[] { "water", "void" })
            Assert.False(rows.Resolve(new[] { t }).IsMiss, $"'{t}' ships in content and needs a row");
    }

    [Fact]
    public void ShippedContentCoverageIsMeasuredAndReported()
    {
        // The honest version of "the rows cover the game": walk real files, resolve every elemental
        // tag, and require that the ones we claim to cover actually resolve.
        var rows = Load();
        var tags = new List<string>();
        tags.AddRange(TagsFrom("items.JSON", "*.JSON", "effectTags", "element"));
        tags.AddRange(TagsFrom("Definitions.JSON", "hostiles*.JSON", "effectTags", "element", "damageType"));
        Assert.NotEmpty(tags);

        // Only the elemental/damage vocabulary is a visual row; geometry, triggers and target
        // filters are gameplay-only by design and must NOT be forced into the colour lane.
        var canonical = new HashSet<string>(new[]
        {
            "physical", "slashing", "piercing", "crushing", "fire", "frost", "ice", "lightning",
            "poison", "holy", "shadow", "arcane", "chaos", "energy", "water", "void", "heal",
            "healing", "shield", "magic", "magical", "dark", "light", "elemental", "frozen", "barrier",
        }, StringComparer.OrdinalIgnoreCase);

        var elemental = tags.Where(t => canonical.Contains(t)).ToList();
        Assert.NotEmpty(elemental);

        var unresolved = elemental.Where(t => rows.Canonical(t) is null).Distinct().ToList();
        Assert.True(unresolved.Count == 0,
            "elemental tags in shipped content with no row: " + string.Join(", ", unresolved));
    }

    // ---- resolution semantics -------------------------------------------------------------------

    [Fact]
    public void ResolveIsArgmaxNotFirstTagWins()
    {
        // The shipped bug: a [physical, fire] weapon rendered PHYSICAL WHITE because the loop
        // returned the first key it recognised. Fire is a full-rank body; physical is not.
        var rows = Load();
        var winner = rows.Resolve(new[] { "physical", "fire" });
        Assert.Equal("fire", winner.Key);
    }

    [Fact]
    public void RidersTintButNeverWinAsTheBody()
    {
        // 'fire with chaos' must stay chaotic-orange, never pink: chaos and lightning are riders.
        var rows = Load();
        Assert.Equal("fire", rows.Resolve(new[] { "fire", "chaos" }).Key);
        Assert.Equal("fire", rows.Resolve(new[] { "chaos", "fire" }).Key);
        Assert.Equal("frost", rows.Resolve(new[] { "lightning", "frost" }).Key);
    }

    [Fact]
    public void EarlierTagsWinAmongEqualRanks()
    {
        var rows = Load();
        Assert.Equal("fire", rows.Resolve(new[] { "fire", "poison" }).Key);
        Assert.Equal("poison", rows.Resolve(new[] { "poison", "fire" }).Key);
    }

    [Fact]
    public void ResolutionIsDeterministic()
    {
        var rows = Load();
        var tagset = new[] { "chaos", "fire", "lightning", "shadow" };
        var first = rows.Resolve(tagset).Key;
        for (var i = 0; i < 10; i++) Assert.Equal(first, rows.Resolve(tagset).Key);
    }

    // ---- a miss must be visible ------------------------------------------------------------------

    [Fact]
    public void UnknownTagsRenderAMarkedFailureNotAPlausibleDefault()
    {
        // Silent defaulting is exactly what let a mis-keyed hue table survive in shipped code. A
        // runtime-invented tag (the LLM pipeline produces these) must be obvious in a screenshot.
        var rows = Load();
        var miss = rows.Resolve(new[] { "unobtainium_quantum_flux" });
        Assert.True(miss.IsMiss);
        Assert.Equal((255, 0, 255), miss.Hue);
        Assert.Equal(new[] { "unobtainium_quantum_flux" }, rows.Unresolved(new[] { "fire", "unobtainium_quantum_flux" }));
    }

    [Fact]
    public void GameplayOnlyTagsDoNotHijackTheColourLane()
    {
        // geometry / trigger / target tags have no visual row by design; a set of only those is a
        // miss rather than an accidental colour.
        var rows = Load();
        Assert.True(rows.Resolve(new[] { "single", "on_hit", "self" }).IsMiss);
    }

    // ---- every semantic carries two channels -----------------------------------------------------

    [Fact]
    public void EveryRowCarriesANonHueChannel()
    {
        // Hue alone fails for colourblind players and on dark backgrounds; it also cannot separate
        // the physical subtypes, which deliberately share a colour.
        var rows = Load();
        foreach (var key in rows.Keys)
        {
            Assert.True(rows.TryGet(key, out var row));
            Assert.False(string.IsNullOrWhiteSpace(row.Shape), $"{key} has no shape channel");
            Assert.False(string.IsNullOrWhiteSpace(row.Motion), $"{key} has no motion channel");
            Assert.False(string.IsNullOrWhiteSpace(row.Archetype), $"{key} has no archetype");
        }
    }

    [Fact]
    public void PhysicalSubtypesShareAHueButAreDistinguishableByShape()
    {
        var rows = Load();
        var shapes = new[] { "physical", "slashing", "piercing", "crushing" }
            .Select(k => { rows.TryGet(k, out var r); return r.Shape; }).ToList();
        Assert.Equal(shapes.Count, shapes.Distinct().Count());
    }

    [Fact]
    public void GreenSemanticsAreSeparatedByMotionNotColourAlone()
    {
        // regen and poison are both green; direction is what tells them apart.
        var rows = Load();
        rows.TryGet("heal", out var heal);
        rows.TryGet("poison", out var poison);
        Assert.NotEqual(heal.Motion, poison.Motion);
    }
}
