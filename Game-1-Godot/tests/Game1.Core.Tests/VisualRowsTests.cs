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
    public void EveryStatusTheFactoryCanBuildHasARow()
    {
        // THE test that would have blocked the status aura. StatusAura resolves a status id directly,
        // so a missing row is a magenta ring on a live enemy — 15 of these 17 were missing when the
        // aura shipped. This is the closed vocabulary from the StatusEffect factory switch.
        var rows = Load();
        string[] statusIds =
        {
            "burn", "bleed", "poison", "freeze", "slow", "stun", "root", "shock", "regeneration",
            "shield", "haste", "empower", "fortify", "phase", "invisible", "weaken", "vulnerable",
        };
        var missing = statusIds.Where(t => rows.Resolve(new[] { t }).IsMiss).ToList();
        Assert.True(missing.Count == 0, "status ids with no visual row: " + string.Join(", ", missing));
    }

    [Fact]
    public void StatusAliasesUsedByTheEffectSystemResolve()
    {
        var rows = Load();
        Assert.Equal("slow", rows.Canonical("chill"));
        Assert.Equal("regeneration", rows.Canonical("regen"));
        Assert.Equal("haste", rows.Canonical("quicken"));
    }

    [Fact]
    public void ShippedContentCoverageIsMeasuredHonestly()
    {
        // The previous version of this test filtered the scanned tags down to a hand-written set that
        // was itself a subset of the row table, then asserted none of the survivors were unresolved —
        // empty by construction, so it could never fail. Measure the real rate instead, over the keys
        // the RUNTIME consumes, and report it.
        var rows = Load();
        var lists = new List<List<string>>();
        foreach (var (dir, pattern) in new[]
                 { ("items.JSON", "*.JSON"), ("Definitions.JSON", "hostiles*.JSON"), ("Skills", "*.JSON") })
            foreach (var t in TagsFrom(dir, pattern, "effectTags", "combatTags", "element", "damageType"))
                lists.Add(new List<string> { t });

        Assert.NotEmpty(lists);
        var hit = lists.Count(l => !rows.Resolve(l).IsMiss);
        var rate = hit / (double)lists.Count;

        // A floor, not a tautology: if coverage of the elemental/status vocabulary regresses, this
        // fails. Non-visual tags (geometry, triggers, targets) legitimately have no row, which is why
        // the floor is well below 1.
        Assert.True(rate >= 0.30,
            $"row coverage of shipped tag values fell to {rate:P1} ({hit}/{lists.Count})");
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
    public void RidersNeverWinAtAnyPosition()
    {
        // The bug this pins: rank was multiplied by a position weight, so a rank-0.5 rider at index 0
        // scored 2.0 while a rank-1.0 body at index 3 scored 1.0 — riders hijacked the body on every
        // tag list longer than three, which is most real content.
        var rows = Load();
        foreach (var rider in new[] { "lightning", "chaos", "energy" })
            foreach (var body in new[] { "fire", "frost", "poison", "shadow", "arcane" })
                for (var pad = 0; pad < 5; pad++)
                {
                    var tags = new List<string> { rider };
                    for (var i = 0; i < pad; i++) tags.Add("single");   // non-visual filler
                    tags.Add(body);
                    Assert.Equal(body, rows.Resolve(tags).Key);
                }
    }

    [Fact]
    public void PhysicalNeverBeatsARealElementAtAnyPosition()
    {
        var rows = Load();
        foreach (var body in new[] { "fire", "frost", "holy", "shadow" })
            for (var pad = 0; pad < 5; pad++)
            {
                var tags = new List<string> { "physical" };
                for (var i = 0; i < pad; i++) tags.Add("on_hit");
                tags.Add(body);
                Assert.Equal(body, rows.Resolve(tags).Key);
            }
    }

    [Fact]
    public void CategoryWordsDoNotActAsElements()
    {
        // `elemental` was aliased to arcane, which made a generic category word a full-rank body that
        // outranked real elements on shipped content like ["damage","lightning","chain","elemental"].
        var rows = Load();
        Assert.Equal("lightning", rows.Resolve(new[] { "lightning", "elemental" }).Key);
        Assert.Equal("lightning", rows.Resolve(new[] { "elemental", "lightning" }).Key);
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

    // ---- the shape channel is only a channel if every word means something ------------------------

    /// <summary>Every `shape` string the file authors, read from the file rather than from the rows
    /// table — statuses that share a key with an element (poison, shield) never reach
    /// <see cref="VisualRows.Keys"/>, and a test built on Keys would not see their words at all.</summary>
    private static List<string> ShapeWordsInTheFile()
    {
        var root = ContentPaths.TryGetContentRoot()!;
        var file = Path.Combine(root, "Definitions.JSON", "visual-rows.json");
        var found = new List<string>();
        Collect(JsonNode.Parse(File.ReadAllText(file)), new HashSet<string>(new[] { "shape" }, StringComparer.Ordinal), found);
        return found;
    }

    [Fact]
    public void EveryShapeWordAnyRowUsesHasAProfile()
    {
        // THE test, and the reason the defect existed. The shape word is the only non-hue identity
        // channel, and three hardcoded C# tables interpreted it independently: eight of the 26 shipped
        // words (cracked, drag, drooped, droplet, missing, rounded, starburst, tendril) were in none
        // of them and fell through to a generic default, so bleed, slow, stun, root, weaken,
        // vulnerable and the MISS row had hue and nothing else. Nothing failed; it just looked flat.
        //
        // This fails the moment a row gains a shape word with no profile — which is the whole point.
        var rows = Load();
        var words = ShapeWordsInTheFile();
        Assert.NotEmpty(words);

        var unprofiled = words.Distinct(StringComparer.OrdinalIgnoreCase)
                              .Where(w => rows.ShapeFor(w).IsFallback).ToList();
        Assert.True(unprofiled.Count == 0,
            "shape words used by a row with no profile: " + string.Join(", ", unprofiled));
    }

    [Fact]
    public void TheMissRowsOwnShapeIsProfiledToo()
    {
        // A MISS is meant to be unmissable in a screenshot. It was loud in hue and silent in shape.
        var rows = Load();
        Assert.False(rows.ShapeFor(rows.Miss.Shape).IsFallback, "the MISS row's shape needs a profile");
    }

    [Fact]
    public void AnUnknownShapeWordIsMarkedNotQuietlyDefaulted()
    {
        // The guard above can only fail if this passes: an unhandled word must be flagged, and it
        // must carry the deliberately-wrong numbers so it shows up on screen as well as in a test.
        var rows = Load();
        var unknown = rows.ShapeFor("splorched");
        Assert.True(unknown.IsFallback);
        Assert.Equal(rows.ShapeFor("missing").Facets, unknown.Facets);
        Assert.Equal(rows.ShapeFor("missing").Serration, unknown.Serration);
        Assert.True(rows.ShapeFor("").IsFallback);
    }

    [Fact]
    public void ShapeProfilesAreLoadedFromTheFileNotFromBuiltInDefaults()
    {
        var rows = Load();
        Assert.True(rows.ShapesLoaded, "visual-rows.json must carry a shapes section");
        Assert.True(rows.Shapes.Count >= 26, $"only {rows.Shapes.Count} shape profiles parsed");
        Assert.False(rows.ShapeFor("JAGGED").IsFallback);   // case-insensitive, like every other lookup
    }

    [Fact]
    public void TheEightWordsThatHadNoSilhouetteNowReadAsThemselves()
    {
        // Values, not just presence: a profile that parsed as all-zeroes would pass the coverage test
        // above while still drawing nothing. Each of these is asserted against the word it names.
        var rows = Load();
        foreach (var w in new[] { "cracked", "drag", "drooped", "droplet", "starburst", "tendril" })
            Assert.True(rows.ShapeFor(w).Facets > 0 || rows.ShapeFor(w).Ripple > 0f,
                $"'{w}' has no silhouette of its own");

        Assert.True(rows.ShapeFor("starburst").Streaks > rows.ShapeFor("drag").Streaks);   // spurs vs smear
        Assert.True(rows.ShapeFor("drag").FrontWidth > rows.ShapeFor("tendril").FrontWidth); // wide vs thin
        Assert.True(rows.ShapeFor("cracked").Serration > rows.ShapeFor("droplet").Serration); // ragged vs smooth
        Assert.Equal(0, rows.ShapeFor("rounded").Facets);                                   // 0 == smooth
    }

    [Fact]
    public void TheMissingProfileIsDeliberatelyWrongLooking()
    {
        // It is the one profile that must NOT be plausible: a 3-facet shard with the worst serration
        // in the table, so a shape nobody handled is obvious rather than merely unremarkable.
        var rows = Load();
        var missing = rows.ShapeFor("missing");
        Assert.True(missing.Facets <= 3);
        foreach (var other in rows.Shapes.Values)
            if (!string.Equals(other.Name, "missing", StringComparison.OrdinalIgnoreCase))
                Assert.True(missing.Serration > other.Serration,
                    $"'{other.Name}' is as ragged as the marked failure");
    }

    [Fact]
    public void ShapesThatShareAWordShareAProfile()
    {
        // burn and fire both say "jagged". One word, one geometry — that is the entire reason this
        // lives in the file instead of in three switch statements.
        var rows = Load();
        Assert.Same(rows.ShapeFor("jagged"), rows.ShapeFor("jagged"));
        rows.TryGet("fire", out var fire);
        rows.TryGet("burn", out var burn);
        Assert.Same(rows.ShapeFor(fire.Shape), rows.ShapeFor(burn.Shape));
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
