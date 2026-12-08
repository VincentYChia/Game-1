using System.Text.Json.Nodes;
using Game1.Core.Content;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Core.Looks.Modifiers;
using Xunit;
using Xunit.Abstractions;
using static Game1.Core.Tests.Modifiers.ModFixture;

namespace Game1.Core.Tests.Modifiers;

/// <summary>
/// The item's own fields as the stack's facts (PLAN_DELTA section 3), for F5's fixtures. F9 moved the actual reading
/// (the element and status rules, the weight and grade facts) into <see cref="Game1.Core.Looks.ItemFacts"/>, the one
/// adapter H3's HeldStack and W7's future LayerStack (FOLD_IN 3.5) also read: this class is now that adapter's
/// reference CALLER for F5's fixtures, never a second reading of the fields.
/// </summary>
internal static class ItemFields
{
    // F9: this class no longer reads the tag library or collects element/status words itself; it is the reference
    // CALLER of Game1.Core.Looks.ItemFacts (the audit's "a third item-facts adapter" that this row closes before W7
    // can add a worn one). Read and InLibrary are kept so F5's fixtures keep their call sites.
    private static ItemFacts.Library? _library;

    private static ItemFacts.Library Library()
    {
        if (_library is { } l) return l;
        var root = ContentPaths.TryGetContentRoot()!;
        return _library = new ItemFacts.Library(Game1.Core.Tags.TagRegistry.LoadFrom(root));
    }

    public static bool InLibrary(string word) => Library().Knows(word);

    /// <summary>The facts of one item in one domain, and the adapter's notices, read through <see cref="ItemFacts.Of"/>.</summary>
    public static (EntityFacts Facts, List<string> Notices, List<string> ElementWords) Read(JsonObject item, string domain, ModifierCatalog c,
                                                                                            VisualRows? rows = null, string? role = null)
    {
        var (facts, notices) = ItemFacts.Of(domain, ItemFacts.FieldsOf(item), Library(), rows ?? Rows, c, role);
        return (facts, notices.ToList(), facts.Tokens.Select(t => t.Token).ToList());
    }
}

/// <summary>
/// F5 (PLAN review4 row F5, as PLAN_DELTA rev 3 amends it): the stack rows for gear, read from the item's fields. The
/// shipped catalog (every visual-modifiers*.json) is resolved on three fixture items standing for the three item
/// domains a strike or a wearer reaches: a worn chest (armor), a held sword (held) and a turret (placed), plus a ring
/// for the set stone. Each fixture template uses the shared colour roles as its swatch words (API decision 28), so
/// what is judged is the rows, never a fixture number. The fixture items are JSON with the game's field names
/// (type, subtype, tier, rarity, effectTags, attributes, metadata.tags), synthetic, never a shipped item.
///
/// Text gates (fixed before measuring): an element's film strength is exactly 0.25 on the hard roles, a status
/// word's is exactly 0.15 on the edge and tips; frost polishes the hard roles by x0.85; rarity moves no parameter
/// outside glimmer.strength and glimmer.sparkleDensity (0 others), and no colour; the drill's overlay differs from the
/// shipped visual-rows.json in exactly one element row and one precedence entry.
/// </summary>
public class GearStackRowsTests
{
    private readonly ITestOutputHelper _out;
    public GearStackRowsTests(ITestOutputHelper output) => _out = output;

    private static string Root => ContentPaths.TryGetContentRoot()!;

    /// <summary>The word the new-element drill adds. The plan names `radiant`, but the tag library already makes
    /// radiant an alias of holy (tag-definitions.JSON holy.aliases), so a `radiant` row would contradict the JSON
    /// that is the source of truth; the drill uses a word in neither file (request F5-3).</summary>
    internal const string DrillWord = "aurora";

    // ------------------------------------------------------------------------------------------------------------
    // The fixtures.
    // ------------------------------------------------------------------------------------------------------------

    private static Dictionary<string, TemplateDecl> Templates() => new(StringComparer.Ordinal)
    {
        // A worn chest: the base suit, the plate (field), a shoulder lame (second), fittings and a laced edge.
        ["fx.chest"] = new TemplateDecl
        {
            Id = "fx.chest",
            Hosts = new[] { "collar", "edge", "hem" },
            Components = new[]
            {
                new ComponentDecl { Name = "suit", Purpose = "suit", Swatch = "base", SwatchClass = "neutral", Colour = Swatch("#1c1a1d", neutral: true) },
                new ComponentDecl { Name = "plate", Purpose = "offset-plate", Swatch = "field", SwatchClass = "neutral", Colour = Swatch("#8a8d91", neutral: true) },
                new ComponentDecl { Name = "lame", Purpose = "lames", Swatch = "second", SwatchClass = "neutral", Colour = Swatch("#5d6064", neutral: true) },
                new ComponentDecl { Name = "fittings", Swatch = "accentMetal", SwatchClass = "saturated", Colour = Swatch("#c9a227") },
                new ComponentDecl { Name = "lacing", Swatch = "cord", SwatchClass = "saturated", Colour = Swatch("#6b1d1d") },
            },
        },
        // A held sword: the blade's body (field), its bevelled edge (field, on the edge host), a guard and a grip.
        ["fx.sword"] = new TemplateDecl
        {
            Id = "fx.sword",
            Hosts = new[] { "edge", "tip", "guard", "grip", "pommel" },
            Components = new[]
            {
                new ComponentDecl { Name = "blade", Purpose = "blade", Swatch = "field", SwatchClass = "neutral", Colour = Swatch("#9a9ea3", neutral: true) },
                new ComponentDecl { Name = "edge", Swatch = "field", SwatchClass = "neutral", Colour = Swatch("#c4c8cc", neutral: true), Hosts = new[] { "edge", "tip" } },
                new ComponentDecl { Name = "guard", Purpose = "guard", Swatch = "accentMetal", SwatchClass = "saturated", Colour = Swatch("#b08a3a") },
                new ComponentDecl { Name = "grip", Swatch = "cord", SwatchClass = "saturated", Colour = Swatch("#4a2c1c") },
                new ComponentDecl { Name = "pommel", Purpose = "end-cap", Swatch = "accentMetal", SwatchClass = "saturated", Colour = Swatch("#b08a3a") },
            },
        },
        // A placed turret: its housing (field), a side plate (second), spikes on its tips and a glowing core.
        ["fx.turret"] = new TemplateDecl
        {
            Id = "fx.turret",
            Hosts = new[] { "tip", "base", "crown" },
            Components = new[]
            {
                new ComponentDecl { Name = "housing", Swatch = "field", SwatchClass = "neutral", Colour = Swatch("#6e7175", neutral: true) },
                new ComponentDecl { Name = "plate", Swatch = "second", SwatchClass = "neutral", Colour = Swatch("#4f5256", neutral: true) },
                new ComponentDecl { Name = "spikes", Swatch = "field", SwatchClass = "neutral", Colour = Swatch("#8c9095", neutral: true), Hosts = new[] { "tip" } },
                new ComponentDecl { Name = "core", Swatch = "emitter", SwatchClass = "emissive", Colour = Swatch("#e0d8c8", emissive: true) },
            },
        },
        // A ring: its setting (accentMetal) and a set stone (gem).
        ["fx.ring"] = new TemplateDecl
        {
            Id = "fx.ring",
            Hosts = new[] { "crown" },
            Components = new[]
            {
                new ComponentDecl { Name = "setting", Swatch = "accentMetal", SwatchClass = "saturated", Colour = Swatch("#c9a227") },
                new ComponentDecl { Name = "stone", Swatch = "gem", SwatchClass = "saturated", Colour = Swatch("#a01c2c") },
            },
        },
    };

    private static readonly Dictionary<string, (string Domain, string Template)> Worlds = new(StringComparer.Ordinal)
    {
        ["armor"] = ("armor", "fx.chest"), ["held"] = ("held", "fx.sword"), ["placed"] = ("placed", "fx.turret"),
    };

    /// <summary>A synthetic item JSON with the game's field names.</summary>
    private static JsonObject Item(string id, string type, int tier = 2, string rarity = "common", string[]? effectTags = null,
                                   string[]? tags = null, string[]? attributeElements = null)
    {
        var o = new JsonObject
        {
            ["itemId"] = id, ["category"] = type == "turret" ? "device" : "equipment", ["type"] = type, ["tier"] = tier, ["rarity"] = rarity,
            ["metadata"] = new JsonObject { ["narrative"] = "never read", ["tags"] = new JsonArray((tags ?? Array.Empty<string>()).Select(t => (JsonNode)t).ToArray()) },
        };
        if (effectTags is not null) o["effectTags"] = new JsonArray(effectTags.Select(t => (JsonNode)t).ToArray());
        if (attributeElements is not null)
            o["attributes"] = new JsonArray(attributeElements.Select(e => (JsonNode)new JsonObject { ["type"] = "damage", ["element"] = e, ["value"] = 5 }).ToArray());
        return o;
    }

    private static ModifierCatalog Shipped(VisualRows? rows = null, params ModifierSource[] extra)
    {
        var c = ModifierCatalog.Parse(File.ReadAllText(Path.Combine(Root, "Definitions.JSON", ModifierCatalog.DesignsFile)),
            ShippedSources().Concat(extra), rows ?? Rows, null);
        Assert.True(c.Errors.Count == 0, string.Join("\n", c.Errors));
        return c;
    }

    private static IEnumerable<ModifierSource> ShippedSources() =>
        Directory.GetFiles(Path.Combine(Root, "Definitions.JSON"), ModifierCatalog.ModifiersGlob)
                 .OrderBy(p => Path.GetFileName(p), StringComparer.Ordinal)
                 .Select(p => new ModifierSource(p, File.ReadAllText(p)));

    private sealed record Look(Resolution R, EntityFacts Facts, List<string> Notices);

    private static Look Resolve(ModifierCatalog c, string template, string domain, JsonObject item, VisualRows? rows = null, string? role = null)
    {
        var (set, errors) = ComponentSet.Build(template, null, Templates(), c);
        Assert.True(errors.Count == 0, string.Join("\n", errors));
        var (facts, notices, _) = ItemFields.Read(item, domain, c, rows, role);
        var r = Stack.Resolve(facts, set, c);
        Assert.True(r.Provenance.Notices.Count == 0, string.Join("\n", r.Provenance.Notices));
        return new Look(r, facts, notices);
    }

    private static double Hue((int R, int G, int B) rgb) => new LookColor(rgb.R / 255.0, rgb.G / 255.0, rgb.B / 255.0).ToHsv().H;

    /// <summary>The circular distance between two hues in the unit ToHsv returns (a full turn is 360 or 1).</summary>
    private static double Arc(double a, double b, double turn)
    {
        var d = Math.Abs(a - b) % turn;
        return Math.Min(d, turn - d);
    }

    // ------------------------------------------------------------------------------------------------------------
    // The rows and their files.
    // ------------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheProposalRowsArePresentAndEachDomainFileHoldsOnlyItsOwn()
    {
        var c = Shipped();
        // PROPOSAL 3.5 / 4.6's first rows, plus F5's: rarity on glimmer, the emitter and the status words.
        foreach (var id in new[] { "tier.finish.t2", "tier.finish.t3", "tier.finish.t4", "tier.inlay", "element.film", "element.frost.gloss",
                                   "seed.variation", "role.villager.mute", "weight.heavy", "weight.light", "armor.thin",
                                   "grade.glimmer", "element.emitter", "status.mark" })
            Assert.True(c.Rows.ContainsKey(id), $"row '{id}' is missing");
        Assert.Empty(c.Notices);
        // The armor thinness row lives in the armor domain's file, and every row of a domain file pins that domain.
        Assert.EndsWith("visual-modifiers-armor.json", c.Rows["armor.thin"].Source.Replace('\\', '/'));
        var files = ShippedSources().Select(s => Path.GetFileName(s.Path)).ToList();
        Assert.Contains("visual-modifiers-held.json", files);
        Assert.Contains("visual-modifiers-armor.json", files);
        Assert.True(DomainFileViolations(c).Count == 0, string.Join("\n", DomainFileViolations(c)));
        _out.WriteLine($"rows {c.Rows.Count}: " + string.Join(", ", c.Rows.Keys.OrderBy(k => k, StringComparer.Ordinal)));
    }

    /// <summary>Every row of a domain file (visual-modifiers-armor.json, visual-modifiers-held.json) that does not pin
    /// exactly that domain: a row there that reached the other item domains would be a whole-item row filed where
    /// nobody looks for one.</summary>
    private static List<string> DomainFileViolations(ModifierCatalog c)
    {
        var bad = new List<string>();
        foreach (var row in c.Rows.Values)
        {
            var file = Path.GetFileName(row.Source);
            if (file is not ("visual-modifiers-armor.json" or "visual-modifiers-held.json")) continue;
            var domain = file["visual-modifiers-".Length..^".json".Length];
            if (!row.Scopes.Contains(Scope.Domain) || !PinnedDomains(row.When).SequenceEqual(new[] { domain }))
                bad.Add($"{row.Id} in {file} pins [{string.Join(", ", PinnedDomains(row.When))}]");
        }
        return bad;
    }

    /// <summary>The domain-file check can fail: the shipped held file is empty, so the check above is vacuous there.
    /// A row pinning the whole `item` group, placed in memory in the held file and in the armor file, is named by it,
    /// and the same row pinning the file's own domain is not (review rv-S2.F5, minor 7).</summary>
    [Fact]
    public void ARowInADomainFileThatPinsTheWholeItemGroupIsNamed()
    {
        static ModifierSource In(string file, string id, string domain) => new($"Definitions.JSON/{file}", $$"""
        { "rows": { "{{id}}": { "why": "a probe", "when": { "domain": "{{domain}}" },
          "effects": [ { "layer": "L3", "select": { "host": [ "edge" ] }, "param": "film.strength", "add": 0.01 } ] } } }
        """);
        var wrong = Shipped(null, In("visual-modifiers-held.json", "probe.held.item", "item"), In("visual-modifiers-armor.json", "probe.armor.item", "item"));
        // `item` resolves to the item group's domains (armor, held, placed...), so the line prints that list: what is held
        // is which rows are named, each with its own file.
        var named = DomainFileViolations(wrong).OrderBy(x => x, StringComparer.Ordinal).ToList();
        Assert.Equal(new[] { "probe.armor.item in visual-modifiers-armor.json", "probe.held.item in visual-modifiers-held.json" },
                     named.Select(x => x[..x.IndexOf(" pins ", StringComparison.Ordinal)]));
        _out.WriteLine("named: " + string.Join("; ", named));
        var right = Shipped(null, In("visual-modifiers-held.json", "probe.held.held", "held"), In("visual-modifiers-armor.json", "probe.armor.armor", "armor"));
        Assert.Empty(DomainFileViolations(right));
    }

    /// <summary>The domain words a row's `when` pins at its top or under `all` (API decision 29's reading).</summary>
    private static IEnumerable<string> PinnedDomains(When w) => w switch
    {
        When.AllOf all => all.Parts.SelectMany(PinnedDomains),
        When.Fact { Key: "domain" } f => f.Values,
        _ => Enumerable.Empty<string>(),
    };

    [Fact]
    public void ATierRowOnBulkAndAGradeRowOnStructureStayLoadErrors()
    {
        var bad = new ModifierSource("Definitions.JSON/visual-modifiers-test.json", """
        { "rows": {
          "t.bulk": { "when": { "domain": "item" }, "strength": "tierQ", "effects": [ { "layer": "L1", "select": { "purpose": "offset-plate" }, "param": "step", "mul": 1.1 } ] },
          "g.structure": { "when": { "grade": { "gte": 3 } }, "effects": [ { "layer": "L1", "select": { "purpose": "cascade" }, "param": "elements", "add": 1 } ] }
        } }
        """);
        var c = ModifierCatalog.Parse(File.ReadAllText(Path.Combine(Root, "Definitions.JSON", ModifierCatalog.DesignsFile)),
            ShippedSources().Append(bad), Rows, null);
        Assert.Contains("tier may not modify bulk", Refused(c, "t.bulk").Message);
        Assert.Contains("grade may not modify structure", Refused(c, "g.structure").Message);
    }

    // ------------------------------------------------------------------------------------------------------------
    // Element from the item's fields.
    // ------------------------------------------------------------------------------------------------------------

    [Fact]
    public void AFrostItemMovesItsFilmAtL3OnAnArmorAHeldAndAPlacedFixture()
    {
        var c = Shipped();
        var frostHue = Hue(Rows.TryGet("frost", out var fr) ? fr.Hue : default);
        // Frost reaches each through a different field: a metadata tag on the chest, an effect tag on the sword, an
        // attribute on the turret; `ice` is the tag library's alias of frost on two of them.
        var items = new Dictionary<string, JsonObject>
        {
            ["armor"] = Item("fx_frost_chest", "armor", tags: new[] { "armor", "chest", "ice" }),
            ["held"] = Item("fx_frost_sword", "weapon", effectTags: new[] { "physical", "ice", "single" }),
            ["placed"] = Item("fx_frost_turret", "turret", attributeElements: new[] { "frost" }),
        };
        foreach (var (key, (domain, template)) in Worlds)
        {
            var plainItem = items[key].DeepClone().AsObject();
            plainItem.Remove("effectTags"); plainItem.Remove("attributes"); plainItem["metadata"]!["tags"] = new JsonArray();
            var plain = Resolve(c, template, domain, plainItem);
            var frost = Resolve(c, template, domain, items[key]);
            var field = key switch { "armor" => "plate", "held" => "blade", _ => "housing" };
            Assert.Contains(frost.R.Provenance.Fired, f => f.StartsWith("element.film "));
            var strength = Value(frost.R, field, "film.strength");
            var tint = Value(frost.R, field, "film.tint");
            var rough = Value(frost.R, field, "finish.roughness") / Value(plain.R, field, "finish.roughness");
            _out.WriteLine($"{domain,-6} {field,-8} film.strength {strength:0.####} film.tint {Value(plain.R, field, "film.tint"):0.##} -> {tint:0.##} roughness x{rough:0.####}");
            Assert.Equal(0.25, strength, 9);
            Assert.Equal(0.85, rough, 9);
            var turn = frostHue > 1.0 || Value(plain.R, field, "film.tint") > 1.0 ? 360.0 : 1.0;
            Assert.True(Arc(tint, frostHue, turn) < Arc(Value(plain.R, field, "film.tint"), frostHue, turn), $"{domain}: the film did not lean toward frost");
            Assert.Empty(frost.Notices);
        }
    }

    [Fact]
    public void AnItemWithOnlyAFireAttributeGetsTheFireFilm()
    {
        var c = Shipped();
        // No effect tag, no class tag, no element word anywhere but attributes[].element.
        var fire = Item("fx_attr_fire", "weapon", attributeElements: new[] { "fire" });
        var none = Item("fx_attr_none", "weapon");
        var a = Resolve(c, "fx.sword", "held", fire);
        var b = Resolve(c, "fx.sword", "held", none);
        Assert.Equal("fire", a.Facts.Elements.Primary?.Key);
        Assert.Contains("element.film", a.R.Provenance.Dependencies.Rows);
        Assert.Equal(0.25, Value(a.R, "blade", "film.strength"), 9);
        Assert.Equal(0.0, Value(b.R, "blade", "film.strength"));
        Assert.NotEqual(Value(b.R, "blade", "film.tint"), Value(a.R, "blade", "film.tint"));
        // The accent metal leans a little toward fire; the turret's core takes the fire hue (element.emitter).
        Assert.True(a.R["guard"]!.Colour!.Moved);
        var core = Resolve(c, "fx.turret", "placed", Item("fx_attr_fire_turret", "turret", attributeElements: new[] { "fire" }));
        var coreNone = Resolve(c, "fx.turret", "placed", Item("fx_attr_none_turret", "turret"));
        var fireHue = Hue(Rows.TryGet("fire", out var fr) ? fr.Hue : default);
        var turn = fireHue > 1.0 ? 360.0 : 1.0;
        Assert.True(core.R["core"]!.Colour!.Moved);
        Assert.False(coreNone.R["core"]!.Colour!.Moved);
        Assert.True(Arc(core.R["core"]!.Colour!.H, fireHue, turn) < Arc(coreNone.R["core"]!.Colour!.H, fireHue, turn));
        _out.WriteLine($"attribute fire: blade film.strength {Value(a.R, "blade", "film.strength")}, core hue {coreNone.R["core"]!.Colour!.H:0.###} -> {core.R["core"]!.Colour!.H:0.###} (fire {fireHue:0.###})");
    }

    [Fact]
    public void AnElementOutsideTheTagLibraryPrintsANoticeAndGetsNone()
    {
        var c = Shipped();
        Assert.False(ItemFields.InLibrary(DrillWord));
        Assert.Null(Rows.Canonical(DrillWord));
        var odd = Item("fx_attr", "weapon", attributeElements: new[] { DrillWord });
        var plain = Item("fx_attr", "weapon");
        var a = Resolve(c, "fx.sword", "held", odd);
        var b = Resolve(c, "fx.sword", "held", plain);
        // The adapter's notice, and the stack's own record of a token that moved nothing.
        Assert.Equal(new[] { $"[looks] fx_attr: attributes[].element word '{DrillWord}' is outside the tag library and has no row in visual-rows.json: it moves nothing" }, a.Notices);
        Assert.Contains(DrillWord, a.Facts.Elements.Unresolved);
        var lines = a.R.Provenance.Lines();
        Assert.Contains($"token '{DrillWord}' unclassified", lines);
        Assert.Contains($"moved nothing: '{DrillWord}'", lines);
        // And none: no element row fired, and the look is the plain item's, value for value.
        Assert.DoesNotContain("element.film", a.R.Provenance.Dependencies.Rows);
        Assert.Equal(b.R.CanonicalText, a.R.CanonicalText);
        foreach (var n in a.Notices) _out.WriteLine("notice " + n);
    }

    [Fact]
    public void AWeightWordIsNeverReadAsAnElementAlthoughTheTagLibraryListsItAsAnAlias()
    {
        // `light` is both an armor_type and an alias of holy in tag-definitions.JSON, and visual-rows.json carries the
        // alias too. Section 3 reads it as worn weight: the reader takes a category member as that category.
        var c = Shipped();
        var tunic = Item("fx_light_tunic", "armor", tags: new[] { "armor", "chest", "light" });
        var look = Resolve(c, "fx.chest", "armor", tunic);
        Assert.Equal("light", look.Facts.Weight);
        Assert.Null(look.Facts.Elements.Primary);
        // The hazard, measured: the raw tag list through ResolveSet would make the light tunic holy.
        Assert.Equal("holy", Rows.ResolveSet(new[] { "armor", "chest", "light" }, c.RiderFactor, 0.15).Primary?.Key);
    }

    // ------------------------------------------------------------------------------------------------------------
    // The new-element drill (PLAN F5; P0-3-3 item 2; API decision 32).
    // ------------------------------------------------------------------------------------------------------------

    /// <summary>The shipped visual-rows.json with ONE element row (class presentation, a hue) and its place in the
    /// same file's precedence list, and nothing else; loaded from a copy beside the test binaries.</summary>
    private static (VisualRows Rows, JsonObject Shipped, JsonObject Drill) DrillRows()
    {
        var shipped = JsonNode.Parse(File.ReadAllText(Path.Combine(Root, "Definitions.JSON", "visual-rows.json")))!.AsObject();
        var drill = shipped.DeepClone().AsObject();
        if (!drill["elements"]!.AsObject().ContainsKey(DrillWord))
        {
            drill["elements"]![DrillWord] = JsonNode.Parse("""{ "hue": [ 120, 255, 200 ], "shape": "radiant", "motion": "up", "archetype": "structure", "sibling": "glow", "rank": 1.0, "class": "presentation" }""");
            var order = drill["precedence"]!.AsArray();
            order.Insert(order.Select(x => x!.GetValue<string>()).ToList().IndexOf("earth") + 1, DrillWord);
        }
        var dir = Path.Combine(AppContext.BaseDirectory, "f5-drill", "Definitions.JSON");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "visual-rows.json"), drill.ToJsonString());
        var rows = new VisualRows();
        rows.Load(Path.GetDirectoryName(dir)!);
        Assert.True(rows.Loaded);
        return (rows, shipped, drill);
    }

    [Fact]
    public void ANewElementIsOneRowInVisualRowsAndMovesTheFilmOnArmorHeldAndPlaced()
    {
        var (rows, shipped, drill) = DrillRows();
        // The edit is the row and its precedence entry, and nothing else of the file.
        var back = drill.DeepClone().AsObject();
        if (!shipped["elements"]!.AsObject().ContainsKey(DrillWord))
        {
            back["elements"]!.AsObject().Remove(DrillWord);
            var order = back["precedence"]!.AsArray();
            order.RemoveAt(order.Select(x => x!.GetValue<string>()).ToList().IndexOf(DrillWord));
        }
        Assert.True(JsonNode.DeepEquals(shipped, back), "the drill changed more of visual-rows.json than one row and its precedence entry");
        Assert.Empty(rows.ClassNotices);
        Assert.Equal(rows.Keys.OrderBy(k => k, StringComparer.Ordinal), rows.Precedence.OrderBy(k => k, StringComparer.Ordinal));

        // The same modifier files, the drill's vocabulary: `any` now names the word, and its film moves on all three.
        var c = Shipped(rows);
        Assert.Contains(DrillWord, c.AnyElement);
        var drillHue = Hue(rows.TryGet(DrillWord, out var dr) ? dr.Hue : default);
        foreach (var (key, (domain, template)) in Worlds)
        {
            var item = Item("fx_drill_" + key, key == "placed" ? "turret" : key == "held" ? "weapon" : "armor", attributeElements: new[] { DrillWord });
            var before = Resolve(Shipped(), template, domain, item);
            var after = Resolve(c, template, domain, item, rows);
            var field = key switch { "armor" => "plate", "held" => "blade", _ => "housing" };
            Assert.Equal(0.0, Value(before.R, field, "film.strength"));
            Assert.Equal(0.25, Value(after.R, field, "film.strength"), 9);
            var turn = drillHue > 1.0 || Value(after.R, field, "film.tint") > 1.0 ? 360.0 : 1.0;
            Assert.True(Arc(Value(after.R, field, "film.tint"), drillHue, turn) < Arc(Value(before.R, field, "film.tint"), drillHue, turn));
            Assert.Empty(after.Notices);
            _out.WriteLine($"drill {domain,-6} film.strength {Value(before.R, field, "film.strength")} -> {Value(after.R, field, "film.strength")}, tint {Value(before.R, field, "film.tint"):0.##} -> {Value(after.R, field, "film.tint"):0.##}");
        }
    }

    [Fact]
    public void AMisspeltElementInARowIsALoadErrorWithTheDrillRowAsWithout()
    {
        var (rows, _, _) = DrillRows();
        var typo = new ModifierSource("Definitions.JSON/visual-modifiers-test.json", """
        { "rows": { "t.typo": { "when": { "domain": "item", "element": "auorra" }, "strength": "elementShare",
                                "effects": [ { "layer": "L3", "select": { "swatch": "field" }, "param": "film.strength", "add": 0.1 } ] } } }
        """);
        foreach (var vocab in new[] { Rows, rows })
        {
            var c = ModifierCatalog.Parse(File.ReadAllText(Path.Combine(Root, "Definitions.JSON", ModifierCatalog.DesignsFile)),
                ShippedSources().Append(typo), vocab, null);
            Refused(c, "t.typo");
        }
    }

    // ------------------------------------------------------------------------------------------------------------
    // Status words as effect rows.
    // ------------------------------------------------------------------------------------------------------------

    [Fact]
    public void AStatusWordIsASmallEffectOnTheStrikingEdgeTipsAndEmitter()
    {
        var c = Shipped();
        // A bleed blade (physical, single, bleed, lifesteal): no presentation element, so no element film; the status
        // word marks the edge at 0.15, leans it toward the bleed hue, and leaves the blade's body and every base
        // colour alone. lifesteal is a tag-library word with no visual row: a notice, and it moves nothing.
        var reaver = Item("fx_bleed_blade", "weapon", effectTags: new[] { "physical", "single", "bleed", "lifesteal" });
        var plain = Item("fx_plain_blade", "weapon", effectTags: new[] { "physical", "single" });
        var a = Resolve(c, "fx.sword", "held", reaver);
        var b = Resolve(c, "fx.sword", "held", plain);
        Assert.Contains("status.mark", a.R.Provenance.Dependencies.Rows);
        Assert.DoesNotContain("element.film", a.R.Provenance.Dependencies.Rows);
        Assert.Equal(0.15, Value(a.R, "edge", "film.strength"), 9);
        Assert.Equal(0.0, Value(a.R, "blade", "film.strength"));
        var bleedHue = Hue(Rows.TryGet("bleed", out var bl) ? bl.Hue : default);
        var turn = bleedHue > 1.0 || Value(a.R, "edge", "film.tint") > 1.0 ? 360.0 : 1.0;
        Assert.True(Arc(Value(a.R, "edge", "film.tint"), bleedHue, turn) < Arc(Value(b.R, "edge", "film.tint"), bleedHue, turn));
        foreach (var comp in new[] { "blade", "edge", "guard", "grip", "pommel" })
            Assert.False(a.R[comp]!.Colour!.Moved, $"a status word moved the base colour of {comp}");
        Assert.Equal(new[] { "[looks] fx_bleed_blade: effectTags word 'lifesteal' is a status of the tag library with no row in visual-rows.json: it moves nothing" }, a.Notices);

        // A placed spike trap with bleed marks its tips and leans no housing; a frost mine's slow (a status with no
        // element beside it) leans its glowing core toward the status hue.
        var trap = Resolve(c, "fx.turret", "placed", Item("fx_bleed_trap", "turret", effectTags: new[] { "physical", "piercing", "circle", "bleed" }));
        Assert.Equal(0.15, Value(trap.R, "spikes", "film.strength"), 9);
        Assert.Equal(0.0, Value(trap.R, "housing", "film.strength"));
        var snare = Resolve(c, "fx.turret", "placed", Item("fx_snare", "turret", effectTags: new[] { "circle", "root" }));
        var bare = Resolve(c, "fx.turret", "placed", Item("fx_snare", "turret", effectTags: new[] { "circle" }));
        Assert.True(snare.R["core"]!.Colour!.Moved);
        Assert.False(bare.R["core"]!.Colour!.Moved);
        // A status beside an element rides on it: a fire turret that burns looks exactly like the fire turret (its
        // fire film and core already say it), so no film is leaned twice past towardMax.
        var fire = Resolve(c, "fx.turret", "placed", Item("fx_turret", "turret", effectTags: new[] { "fire", "cone" }));
        var burn = Resolve(c, "fx.turret", "placed", Item("fx_turret", "turret", effectTags: new[] { "fire", "cone", "burn" }));
        Assert.DoesNotContain("status.mark", burn.R.Provenance.Dependencies.Rows);
        Assert.Equal(fire.R.CanonicalText, burn.R.CanonicalText);
        Assert.Equal(new[] { "[looks] fx_turret: effectTags word 'burn' is a status beside the element 'fire': status.mark stands aside, so it shows nothing of its own" }, burn.Notices);
        // The same guard beside a DIFFERENT element: a frost blade that bleeds shows no bleed (the frost blade's look
        // exactly), and the adapter names the bleed it hid, so the case is visible to MOD-2's element sweep (F5-5).
        var frost = Resolve(c, "fx.sword", "held", Item("fx_frost_blade", "weapon", effectTags: new[] { "ice", "single" }));
        var frostBleed = Resolve(c, "fx.sword", "held", Item("fx_frost_blade", "weapon", effectTags: new[] { "ice", "single", "bleed" }));
        Assert.DoesNotContain("status.mark", frostBleed.R.Provenance.Dependencies.Rows);
        Assert.Equal(frost.R.CanonicalText, frostBleed.R.CanonicalText);
        Assert.Empty(frost.Notices);
        Assert.Single(frostBleed.Notices);
        Assert.StartsWith("[looks] fx_frost_blade: effectTags word 'bleed' is a status beside the element '", frostBleed.Notices[0]);
        _out.WriteLine("frost+bleed notice: " + frostBleed.Notices[0]);
        _out.WriteLine($"bleed edge film.strength {Value(a.R, "edge", "film.strength")}; trap spikes {Value(trap.R, "spikes", "film.strength")}; " +
                       $"root core hue {bare.R["core"]!.Colour!.H:0.###} -> {snare.R["core"]!.Colour!.H:0.###}; fire+burn turret == fire turret");
    }

    // ------------------------------------------------------------------------------------------------------------
    // Rarity moves glimmer only.
    // ------------------------------------------------------------------------------------------------------------

    private static readonly string[] Glimmer = { "glimmer.strength", "glimmer.sparkleDensity" };

    [Fact]
    public void RarityMovesGlimmerOnly()
    {
        var c = Shipped();
        foreach (var (key, (domain, template)) in Worlds.Append(new("ring", ("armor", "fx.ring"))))
            foreach (var tier in new[] { 1, 4 })
            {
                var common = Resolve(c, template, domain, Item("fx_rarity", "weapon", tier, "common", effectTags: new[] { "fire" }));
                foreach (var rarity in new[] { "uncommon", "rare", "epic", "legendary" })
                {
                    var r = Resolve(c, template, domain, Item("fx_rarity", "weapon", tier, rarity, effectTags: new[] { "fire" }));
                    var moved = new List<string>();
                    foreach (var comp in common.R.Components)
                    {
                        var other = r.R[comp.Name]!;
                        foreach (var (p, v) in comp.Values)
                            if (!other.Values[p].Equals(v)) moved.Add(comp.Name + "." + p);
                        Assert.Equal(comp.Presence, other.Presence);
                        Assert.Equal(comp.Colour, other.Colour);
                    }
                    var outside = moved.Where(m => !Glimmer.Any(g => m.EndsWith("." + g, StringComparison.Ordinal))).ToList();
                    Assert.True(outside.Count == 0, $"{key} T{tier} {rarity} moved {string.Join(", ", outside)}");
                    Assert.NotEmpty(moved);
                    if (rarity == "legendary")
                        _out.WriteLine($"{key,-6} T{tier} legendary moved {moved.Count} (outside glimmer {outside.Count}): {string.Join(", ", moved)}");
                }
            }
        // Tier stays the carrier: a common T4 out-glimmers a legendary T1.
        var t4 = Resolve(c, "fx.sword", "held", Item("fx_rarity", "weapon", 4, "common"));
        var t1 = Resolve(c, "fx.sword", "held", Item("fx_rarity", "weapon", 1, "legendary"));
        Assert.True(Value(t4.R, "blade", "glimmer.strength") > Value(t1.R, "blade", "glimmer.strength"));
        _out.WriteLine($"blade glimmer.strength: T4 common {Value(t4.R, "blade", "glimmer.strength"):0.###}, T1 legendary {Value(t1.R, "blade", "glimmer.strength"):0.###}");
    }

    // ------------------------------------------------------------------------------------------------------------
    // The six item colour roles in the seed and the mute (request P0-3-3 item 1; API decision 30).
    // ------------------------------------------------------------------------------------------------------------

    /// <summary>A test-only row that puts animated sparkle on the set stone, so the villager mute's cap has work.</summary>
    private static readonly ModifierSource Sparkle = new("Definitions.JSON/visual-modifiers-test.json", """
        { "rows": { "t.sparkle": { "when": { "domain": "item" }, "effects": [ { "layer": "L3", "select": { "swatch": "gem" }, "param": "glimmer.sparkleFlair", "add": 0.5 } ] } } }
        """);

    /// <summary>The shipped sources with the six item roles taken out of the seed's and the mute's lists again.</summary>
    private static IEnumerable<ModifierSource> WithoutTheSixRoles()
    {
        var six = new[] { "glass", "liquid", "gem", "emitter", "stone", "plaque" };
        foreach (var s in ShippedSources())
        {
            if (Path.GetFileName(s.Path) != "visual-modifiers.json") { yield return s; continue; }
            var d = JsonNode.Parse(s.Text)!.AsObject();
            void Strip(JsonNode? list)
            {
                var a = list!.AsArray();
                foreach (var x in a.Where(x => six.Contains(x!.GetValue<string>())).ToList()) a.Remove(x);
            }
            Strip(d["rows"]!["seed.variation"]!["when"]!["has"]!["swatch"]);
            Strip(d["rows"]!["seed.variation"]!["effects"]![0]!["select"]!["swatch"]);
            foreach (var e in d["rows"]!["role.villager.mute"]!["effects"]!.AsArray())
                if (e!["param"]!.GetValue<string>() == "glimmer.sparkleFlair") Strip(e["select"]!["swatch"]);
            yield return s with { Text = d.ToJsonString() };
        }
    }

    [Fact]
    public void ASetStoneTakesTheSeedPhaseAndLosesItsSparkleOnAVillager()
    {
        var designs = File.ReadAllText(Path.Combine(Root, "Definitions.JSON", ModifierCatalog.DesignsFile));
        var with = ModifierCatalog.Parse(designs, ShippedSources().Append(Sparkle), Rows, null);
        var without = ModifierCatalog.Parse(designs, WithoutTheSixRoles().Append(Sparkle), Rows, null);
        Assert.True(with.Errors.Count == 0 && without.Errors.Count == 0, string.Join("\n", with.Errors.Concat(without.Errors)));
        var ring = Item("fx_ring", "accessory", 3, "rare");
        var phase = Seed.Range("fx_ring:variation", 0f, 1f);
        Assert.NotEqual(0.0, (double)phase);

        var player = Resolve(with, "fx.ring", "armor", ring);
        var villager = Resolve(with, "fx.ring", "armor", ring, role: "villager");
        Assert.Equal(phase, Value(player.R, "stone", "variation.phase"), 6);
        Assert.Equal(Value(player.R, "setting", "variation.phase"), Value(player.R, "stone", "variation.phase"));
        Assert.Equal(0.5, Value(player.R, "stone", "glimmer.sparkleFlair"), 9);
        Assert.Equal(0.0, Value(villager.R, "stone", "glimmer.sparkleFlair"));

        // Red without the roles: the same fixture keeps no phase on its stone, and a villager's stone still sparkles.
        var oldPlayer = Resolve(without, "fx.ring", "armor", ring);
        var oldVillager = Resolve(without, "fx.ring", "armor", ring, role: "villager");
        Assert.Equal(0.0, Value(oldPlayer.R, "stone", "variation.phase"));
        Assert.Equal(0.5, Value(oldVillager.R, "stone", "glimmer.sparkleFlair"), 9);
        _out.WriteLine($"stone phase {Value(player.R, "stone", "variation.phase"):0.######} (without the roles {Value(oldPlayer.R, "stone", "variation.phase")}); " +
                       $"villager sparkleFlair {Value(villager.R, "stone", "glimmer.sparkleFlair")} (without {Value(oldVillager.R, "stone", "glimmer.sparkleFlair")})");
    }

    [Fact]
    public void NoRowReadsAnItemIdOrTheNarrative()
    {
        // The JSON fields decide the look (PLAN_DELTA section 3): two items that differ only in their id and their
        // narrative resolve to the same canonical text apart from the seed's phase, which hashes the identity.
        var c = Shipped();
        var a = Item("fx_one", "weapon", 3, "rare", effectTags: new[] { "fire", "burn" });
        var b = Item("fx_two", "weapon", 3, "rare", effectTags: new[] { "fire", "burn" });
        b["metadata"]!["narrative"] = "a different story";
        var ra = Resolve(c, "fx.sword", "held", a);
        var rb = Resolve(c, "fx.sword", "held", b);
        foreach (var comp in ra.R.Components)
            foreach (var (p, v) in comp.Values)
                if (p != "variation.phase") Assert.Equal(v, rb.R[comp.Name]!.Values[p]);
        // No shipped row file names an item id or the narrative field anywhere (the `when` keys are a closed list,
        // so this guards the selectors, the why texts and any future key alike).
        foreach (var s in ShippedSources())
            foreach (var word in new[] { "itemId", "narrative", "iron_", "steel_", "_sword", "_chestplate" })
                Assert.False(s.Text.Contains(word, StringComparison.Ordinal), $"{Path.GetFileName(s.Path)} names '{word}'");
    }
}
