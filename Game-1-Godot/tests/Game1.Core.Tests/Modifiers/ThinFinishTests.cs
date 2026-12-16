using System.Text.Json.Nodes;
using Game1.Core.Content;
using Game1.Core.Looks.Modifiers;
using Xunit;
using static Game1.Core.Tests.Modifiers.ModFixture;

namespace Game1.Core.Tests.Modifiers;

/// <summary>
/// The fixture world of VS1b (the thin-and-finished method, PROPOSAL 3.5 and 4.6): ModFixture's designs plus a small
/// surface (finish, film and the variation pair) and two colour roles, and a settings block that may carry bans. The
/// shipped declarations and rows are judged apart, by <see cref="ShippedThinFinishTests"/>.
/// </summary>
internal static class SurfaceFixture
{
    public const string Surface = """
    {
      "finish.roughness": { "base": 1.0, "range": [0.05, 3.0], "unit": "ratio", "kind": "finish" },
      "film.tint": { "base": 210.0, "unit": "degrees", "kind": "colour", "circular": true },
      "film.strength": { "base": 0.0, "range": [0.0, 1.0], "unit": "ratio", "kind": "colour" },
      "variation.amount": { "base": 0.08, "range": [0.01, 0.3], "unit": "ratio", "kind": "finish" },
      "variation.phase": { "base": 0.0, "range": [0.0, 1.0], "unit": "ratio", "kind": "jitter", "jitter": [0.0, 1.0] }
    }
    """;

    /// <summary>The item bans of the shipped file, restated here so the grammar is tested on fixture rows.</summary>
    public const string ItemBans = """
      "items.element.bulk": { "domains": ["armor", "held"], "by": ["element"], "kinds": ["bulk"], "why": "fixture" },
      "items.tier.baseColour": { "domains": ["armor", "held"], "by": ["tier", "grade"], "params": ["hue", "saturation", "value", "rgb"], "why": "fixture" },
      "items.weight.colour": { "domains": ["armor", "held"], "by": ["weight"], "kinds": ["colour"], "why": "fixture" },
      "items.seed.phaseOnly": { "domains": ["armor", "held"], "by": ["seed"], "kinds": ["shape", "bulk", "hitBearing", "structure", "flair", "detail", "colour", "finish", "emission", "overlay", "pose"], "why": "fixture" }
    """;

    public static string Designs(Action<JsonObject>? edit = null, bool surface = true)
    {
        var d = JsonNode.Parse(ModFixture.Designs)!.AsObject();
        if (surface)
        {
            d["colourRoles"] = new JsonObject { ["field"] = "the main plate", ["accentMetal"] = "fittings" };
            d["surface"] = JsonNode.Parse(Surface);
        }
        edit?.Invoke(d);
        return d.ToJsonString();
    }

    public static ModifierCatalog Catalog(string rows, string bans = "", Action<JsonObject>? edit = null, bool surface = true,
                                          Registries? registries = null)
    {
        var text = "{" + Settings + (bans.Length > 0 ? "\"bans\": {" + bans + "}," : "") + "\"rows\": {" + rows + "} }";
        return ModifierCatalog.Parse(Designs(edit, surface), new[] { new ModifierSource("Definitions.JSON/visual-modifiers.json", text) },
            ModFixture.Rows, registries ?? ModFixture.Registries());
    }

    public static ModifierCatalog Clean(string rows, string bans = "", Action<JsonObject>? edit = null)
    {
        var c = Catalog(rows, bans, edit);
        Assert.True(c.Errors.Count == 0, "unexpected load errors:\n" + string.Join("\n", c.Errors));
        return c;
    }

    public static string Row(string id, string when, string select, string param, string op) =>
        $$""" "{{id}}": { "when": {{when}}, "effects": [ { "layer": "L3", "select": {{select}}, "param": "{{param}}", {{op}} } ] } """;
}

/// <summary>
/// The SURFACE (VS1b; PROPOSAL 4.6): finish, film and variation declared once and carried by every component with a
/// swatch, so one row reaches every item through any selector; the colour roles as swatch words; a colour-kind scalar
/// leaning toward an element's hue; and the one domain row allowed on bulk. Red on: the surface lookup removed; the
/// redeclaration lints removed; colour roles not accepted as swatch words; a colour reference refused on a colour
/// scalar; domain refused on bulk.
/// </summary>
public class SurfaceTests
{
    [Fact]
    public void ASurfaceParameterReachesEverySwatchAndNothingElse()
    {
        var c = SurfaceFixture.Clean(
            SurfaceFixture.Row("polish", """{ "domain": "creature" }""", """{ "swatch": "body" }""", "finish.roughness", "\"mul\": 0.5") + "," +
            SurfaceFixture.Row("polish.mane", """{ "domain": "creature" }""", """{ "design": "mane.wolf" }""", "finish.roughness", "\"mul\": 0.5"));
        var r = Resolve(c, "wolf", Facts());
        Assert.Equal(0.5, Value(r, "coat", "finish.roughness"), 12);
        // Every swatch carries the whole surface at its one base; a component with no swatch carries none of it.
        foreach (var comp in new[] { "belly", "eyes" })
        {
            Assert.Equal(1.0, Value(r, comp, "finish.roughness"));
            Assert.Equal(0.08, Value(r, comp, "variation.amount"));
        }
        foreach (var comp in new[] { "torso", "mane" })
            Assert.False(r[comp]!.Values.ContainsKey("finish.roughness"), $"{comp} has no swatch and must carry no surface");
        // A design selector names WHICH components; the mane has no swatch, so the effect is a "no host" line.
        Assert.Contains(r.Provenance.NoHost, s => s.StartsWith("polish.mane#0"));
        // The surface's bases never break identity: the same catalog with no row firing is identity.
        Assert.True(Resolve(c, "wolf", Facts(domain: "effect")).Identity);
        Assert.Equal("coat;finish.roughness=0.5|", r.CanonicalText);
    }

    [Fact]
    public void ARedeclaredSurfaceNameIsRefusedAlone()
    {
        // A family, a purpose interface, a domain registry with another kind, and a template handle may not declare a
        // surface name: a second base would shadow the shared one. Each is refused alone; the rest stands.
        var c = SurfaceFixture.Catalog("", edit: d =>
        {
            d["families"]!["mane.wolf"]!["params"]!["finish.roughness"] = JsonNode.Parse("""{ "base": 1, "range": [0, 2], "unit": "ratio", "kind": "finish" }""");
            d["purposes"]!["ear"] = JsonNode.Parse("""{ "definition": "an ear", "interface": { "film.strength": { "unit": "ratio", "kind": "colour", "meaning": "x" } } }""");
        }, registries: Registries().With(r => r.Params["film.tint"] = ParamKind.Finish));
        Assert.Contains(c.Errors, e => e.Subject == "families.mane.wolf" && e.Message.Contains("surface parameter"));
        Assert.Contains(c.Errors, e => e.Subject == "purposes.ear" && e.Message.Contains("surface parameter"));
        Assert.Contains(c.Errors, e => e.Subject == "film.tint" && e.Message.Contains("surface declares it colour"));
        Assert.False(c.Families.ContainsKey("mane.wolf"));
        Assert.True(c.Families.ContainsKey("horn.swept"));
        Assert.False(c.Purposes.ContainsKey("ear"));

        var ok = SurfaceFixture.Clean("");
        var t = Templates();
        t["lamp"] = new TemplateDecl { Id = "lamp", Components = new[] { new ComponentDecl { Name = "shade", Swatch = "body",
            Params = new Dictionary<string, ParamDecl> { ["finish.roughness"] = new() { Name = "finish.roughness", Base = 1, Lo = 0, Hi = 2, Unit = ParamUnit.Ratio, Kind = ParamKind.Finish } } } } };
        var (_, errors) = ComponentSet.Build("lamp", null, t, ok);
        Assert.Contains(errors, e => e.Message.Contains("surface parameter"));
    }

    [Fact]
    public void AColourRoleIsASwatchWord()
    {
        var row = SurfaceFixture.Row("r", """{ "tier": 4 }""", """{ "swatch": "accentMetal" }""", "film.strength", "\"add\": 0.3");
        Assert.True(SurfaceFixture.Clean(row).Rows.ContainsKey("r"));
        var none = SurfaceFixture.Catalog(row, surface: false);
        Assert.Contains("names nothing in any registry", Refused(none, "r").Message);
    }

    [Fact]
    public void AColourKindScalarTakesTheColourReferenceItsUnitNames()
    {
        // "Frost leans every film toward its own hue": a toward from data on a circular colour scalar, the arc the
        // short way; a hue reference on a finish ratio, and a saturation reference on a hue, do not fit.
        var c = SurfaceFixture.Catalog(
            SurfaceFixture.Row("lean", """{ "element": "frost" }""", """{ "swatch": "body" }""", "film.tint", "\"toward\": { \"to\": \"element.hue\", \"f\": 0.5 }") + "," +
            SurfaceFixture.Row("bad.finish", """{ "element": "frost" }""", """{ "swatch": "body" }""", "finish.roughness", "\"toward\": { \"to\": \"element.hue\", \"f\": 0.5 }") + "," +
            SurfaceFixture.Row("bad.channel", """{ "element": "frost" }""", """{ "swatch": "body" }""", "film.tint", "\"toward\": { \"to\": \"element.saturation\", \"f\": 0.5 }"));
        Assert.Contains("does not fit", Refused(c, "bad.finish").Message);
        Assert.Contains("does not fit", Refused(c, "bad.channel").Message);
        var frostHue = Rows.ResolveSet(new[] { "frost" }, 0.6, 0.15).Primary!.Row.Hue;
        var (h, _, _) = new Game1.Core.Looks.LookColor(frostHue.R / 255.0, frostHue.G / 255.0, frostHue.B / 255.0).ToHsv();
        var r = Resolve(c, "wolf", Facts(tags: new[] { "frost" }));
        Assert.Equal(210 + 0.5 * Fold.Arc(210, h), Value(r, "coat", "film.tint"), 9);
    }

    [Fact]
    public void TheDomainScopeMayMoveBulkAndTierStillMayNot()
    {
        // The one armor-domain thinness row of PROPOSAL 3.3 is a domain row on bulk; the house-style scope cannot tell
        // one item's tier, grade or wearer from another's, so "tier is quality, not bulk" stands beside it.
        var c = SurfaceFixture.Catalog(
            KindRow("dom", """{ "domain": "creature" }""", "\"mul\": 0.8") + "," +
            KindRow("cat", """{ "category": "beast" }""", "\"mul\": 0.8") + "," +
            KindRow("tier", """{ "domain": "creature", "tier": 4 }""", "\"mul\": 0.8"));
        Assert.True(c.Rows.ContainsKey("dom"));
        Assert.Contains("category may not modify bulk", Refused(c, "cat").Message);
        Assert.Contains("tier may not modify bulk", Refused(c, "tier").Message);
        Assert.Equal(0.8, Value(Resolve(c, "wolf", Facts()), "mane", "girth"), 12);

        static string KindRow(string id, string when, string op) =>
            $$""" "{{id}}": { "when": {{when}}, "effects": [ { "layer": "L1", "select": { "design": "mane.wolf" }, "param": "girth", {{op}} } ] } """;
    }
}

/// <summary>
/// The domain bans (VS1b; PROPOSAL 3.5's "never" column as data): inside the item domains, element never moves bulk,
/// tier and grade never a base colour, weight never colour, the seed only variation.phase. A row that pins its domain
/// is refused at load; any other row is refused per entity in the fold, so one frost row still thickens a beast's mane.
/// Red on: the fold-time check removed; the load-time check removed; the pin read wrongly; a law's scope not caught.
/// </summary>
public class KindBanTests
{
    private static string Bulk(string id, string when) =>
        $$""" "{{id}}": { "when": {{when}}, "effects": [ { "layer": "L1", "select": { "design": "mane.wolf" }, "param": "girth", "mul": 1.2 } ] } """;

    [Fact]
    public void AnElementNeverThickensAnItemButStillThickensABeast()
    {
        var c = SurfaceFixture.Catalog(Bulk("frost.pinned", """{ "domain": "armor", "element": "frost" }""") + "," +
                                       Bulk("frost.any", """{ "all": [ { "domain": ["armor", "held"] }, { "element": "frost" } ] }""") + "," +
                                       Bulk("frost", """{ "element": "frost" }"""), SurfaceFixture.ItemBans);
        Assert.Contains("ban 'items.element.bulk'", Refused(c, "frost.pinned").Message);
        Assert.Contains("ban 'items.element.bulk'", Refused(c, "frost.any").Message);
        // Unpinned: it loads, thickens the beast and is refused on the same template worn as armor.
        Assert.True(c.Rows.ContainsKey("frost"));
        Assert.Equal(1.2, Value(Resolve(c, "wolf", Facts(tags: new[] { "frost" })), "mane", "girth"), 12);
        var armor = Resolve(c, "wolf", Facts(domain: "armor", tags: new[] { "frost" }));
        Assert.Equal(1.0, Value(armor, "mane", "girth"));
        Assert.Contains(armor.Provenance.Refusals, s => s.StartsWith("frost#0 on mane") && s.Contains("items.element.bulk"));
        // A domain test under `any` pins nothing: refused per entity, never at load.
        var any = SurfaceFixture.Clean(Bulk("frost.or", """{ "any": [ { "domain": "armor" }, { "domain": "held" } ], "element": "frost" }"""), SurfaceFixture.ItemBans);
        Assert.True(any.Rows.ContainsKey("frost.or"));
    }

    [Fact]
    public void TierAndGradeNeverChangeAnItemsBaseColourEvenThroughTheirLaws()
    {
        // atTier:2 makes the row a tier row although its `when` names no tier (decision 9.4): it is caught. Tier on the
        // film's strength is finish and film, which A2 gives tier: it loads.
        var c = SurfaceFixture.Catalog(
            SurfaceFixture.Row("t.sat", """{ "domain": "held" }""", """{ "swatch": "body" }""", "saturation", "\"stage\": \"role\", \"mul\": 0.9").Replace("\"effects\"", "\"strength\": \"atTier:2\", \"effects\"") + "," +
            SurfaceFixture.Row("g.hue", """{ "domain": ["armor", "held"], "grade": 4 }""", """{ "swatch": "body" }""", "hue", "\"stage\": \"element\", \"add\": 10") + "," +
            SurfaceFixture.Row("t.film", """{ "domain": "held" }""", """{ "swatch": "body" }""", "film.strength", "\"add\": 0.3").Replace("\"effects\"", "\"strength\": \"atTier:2\", \"effects\""),
            SurfaceFixture.ItemBans);
        Assert.Contains("ban 'items.tier.baseColour'", Refused(c, "t.sat").Message);
        Assert.Contains("ban 'items.tier.baseColour'", Refused(c, "g.hue").Message);
        Assert.True(c.Rows.ContainsKey("t.film"));
    }

    [Fact]
    public void TheSeedVariesAnItemOnlyThroughThePhaseAndWeightNeverColours()
    {
        var c = SurfaceFixture.Clean(
            SurfaceFixture.Row("seed.hue", """{ "has": { "swatch": "body" } }""", """{ "swatch": "body" }""", "hue", "\"stage\": \"seed\", \"add\": { \"seed\": \"hue\", \"range\": [-8, 8] }") + "," +
            SurfaceFixture.Row("seed.phase", """{ "has": { "swatch": "body" } }""", """{ "swatch": "body" }""", "variation.phase", "\"add\": { \"seed\": \"variation\", \"range\": [0, 1] }") + "," +
            SurfaceFixture.Row("heavy.sat", """{ "weight": "heavy" }""", """{ "swatch": "body" }""", "saturation", "\"stage\": \"role\", \"mul\": 0.5"),
            SurfaceFixture.ItemBans);
        var beast = Resolve(c, "wolf", Facts(with: f => f with { Weight = "heavy" }));
        var item = Resolve(c, "wolf", Facts(domain: "held", with: f => f with { Weight = "heavy" }));
        Assert.True(beast["coat"]!.Colour!.Moved);
        Assert.False(item["coat"]!.Colour!.Moved);
        Assert.Contains(item.Provenance.Refusals, s => s.StartsWith("seed.hue#0 on coat") && s.Contains("items.seed.phaseOnly"));
        Assert.Contains(item.Provenance.Refusals, s => s.StartsWith("heavy.sat#0 on coat") && s.Contains("items.weight.colour"));
        var phase = Seed.Range("fixture_wolf:variation", 0f, 1f);
        Assert.Equal(phase, Value(item, "coat", "variation.phase"), 6);
        Assert.Equal(Value(beast, "coat", "variation.phase"), Value(item, "coat", "variation.phase"));
    }

    [Fact]
    public void AMalformedBanIsRefusedAloneAndNeverBansNothingSilently()
    {
        var c = SurfaceFixture.Catalog("", """
            "bad.domain": { "domains": ["armour"], "by": ["element"], "kinds": ["bulk"], "why": "x" },
            "bad.by": { "domains": ["armor"], "by": ["colour"], "kinds": ["bulk"], "why": "x" },
            "bad.nothing": { "domains": ["armor"], "by": ["tier"], "why": "x" },
            "bad.kind": { "domains": ["armor"], "by": ["tier"], "kinds": ["thickness"], "why": "x" },
            "bad.why": { "domains": ["armor"], "by": ["tier"], "kinds": ["bulk"] },
            "good": { "domains": "armor", "by": "seed", "params": ["hue"], "why": "x" }
            """);
        foreach (var bad in new[] { "domain", "by", "nothing", "kind", "why" })
            Assert.Contains(c.Errors, e => e.Subject == "bans.bad." + bad);
        Assert.Equal(new[] { "good" }, c.Bans.Keys);
        // Bans live in visual-modifiers.json alone (R14), like every other setting.
        var stray = ModifierCatalog.Parse(SurfaceFixture.Designs(), new[]
        {
            new ModifierSource("Definitions.JSON/visual-modifiers.json", "{" + Settings + "\"rows\": {} }"),
            new ModifierSource("Definitions.JSON/visual-modifiers-armor.json", """{ "bans": {}, "rows": {} }"""),
        }, Rows, Registries());
        Assert.Contains(stray.Errors, e => e.Subject == "bans" && e.Message.Contains("alone"));
    }
}

/// <summary>
/// The SHIPPED declarations and first rows of VS1b (PROPOSAL 3.5, 4.6, 8.1 A1-A4): the new parameters carry exactly
/// the kinds of PROPOSAL 4.6's table, so the kind rules hold on them as typed load errors (tier on a bulk step, grade on
/// a structure count) while a tier row on variation.amount is accepted; and the first rows act on an item through
/// finish, film and small effects, never through bulk or base colour, and never on a creature. Red on: a declared kind
/// changed (bulk, structure, finish), the domain-bulk rule, the surface, the colour-scalar reference.
/// </summary>
public class ShippedThinFinishTests
{
    private static string Root => ContentPaths.TryGetContentRoot()!;

    private static IEnumerable<ModifierSource> ShippedModifiers() =>
        Directory.GetFiles(Path.Combine(Root, "Definitions.JSON"), ModifierCatalog.ModifiersGlob)
                 .OrderBy(p => Path.GetFileName(p), StringComparer.Ordinal)
                 .Select(p => new ModifierSource(p, File.ReadAllText(p)));

    /// <summary>The shipped designs and modifier files, plus one extra rows file, plus the test's domain families.</summary>
    private static ModifierCatalog Shipped(string extraRows = "", Registries? registries = null) =>
        ModifierCatalog.Parse(File.ReadAllText(Path.Combine(Root, "Definitions.JSON", ModifierCatalog.DesignsFile)),
            ShippedModifiers().Append(new ModifierSource("Definitions.JSON/visual-modifiers-test.json", "{ \"rows\": {" + extraRows + "} }")),
            Rows, registries);

    private static string PurposeRow(string id, string when, string purpose, string param, string op) =>
        $$""" "{{id}}": { "when": {{when}}, "effects": [ { "layer": "L1", "select": { "purpose": "{{purpose}}" }, "param": "{{param}}", {{op}} } ] } """;

    [Fact]
    public void TheNewParametersCarryTheKindsOfProposal46()
    {
        var c = Shipped();
        Assert.True(c.Errors.Count == 0, string.Join("\n", c.Errors));
        var surface = new Dictionary<string, ParamKind>
        {
            ["finish.roughness"] = ParamKind.Finish, ["finish.clearcoat"] = ParamKind.Finish, ["finish.f0Lean"] = ParamKind.Finish,
            ["film.tint"] = ParamKind.Colour, ["film.strength"] = ParamKind.Colour, ["film.iridescence"] = ParamKind.Colour,
            ["glimmer.width"] = ParamKind.Finish, ["glimmer.strength"] = ParamKind.Finish, ["glimmer.sparkleDensity"] = ParamKind.Finish,
            ["glimmer.sparkleFlair"] = ParamKind.Flair, ["wear.tarnish"] = ParamKind.Finish, ["wear.edge"] = ParamKind.Finish,
            ["variation.amount"] = ParamKind.Finish, ["variation.phase"] = ParamKind.Jitter, ["plyStep"] = ParamKind.Colour,
        };
        Assert.Equal(surface.Keys.OrderBy(k => k, StringComparer.Ordinal), c.Surface.Keys.OrderBy(k => k, StringComparer.Ordinal));
        foreach (var (name, kind) in surface) Assert.True(c.Surface[name].Kind == kind, $"surface {name} is {c.Surface[name].Kind}, the table says {kind}");
        // A3: the variation amount can shrink with tier but never reach zero.
        Assert.True(c.Surface["variation.amount"].Lo > 0);

        var iface = new Dictionary<string, ParamKind>
        {
            ["step"] = ParamKind.Bulk, ["crown"] = ParamKind.Bulk, ["standoff"] = ParamKind.Bulk, ["flare"] = ParamKind.Bulk,
            ["length"] = ParamKind.Bulk, ["cutLine"] = ParamKind.Shape, ["bevel"] = ParamKind.Shape, ["taper"] = ParamKind.Shape,
            ["terminal"] = ParamKind.Shape, ["elements"] = ParamKind.Structure, ["density"] = ParamKind.Detail,
        };
        var armor = new[] { "suit", "offset-plate", "cop", "lames", "splints", "cascade", "tiles", "band", "strap", "drape", "head-shell", "plaque", "connector" };
        foreach (var p in armor.Concat(new[] { "guard", "end-cap", "blade" }))
        {
            Assert.True(c.Purposes.ContainsKey(p), $"purpose '{p}' is missing");
            foreach (var (name, ip) in c.Purposes[p].Interface)
                Assert.True(iface.TryGetValue(name, out var k) && k == ip.Kind, $"{p}.{name} is {ip.Kind}");
        }
        Assert.Empty(c.Purposes["suit"].Interface);
        Assert.Empty(c.Purposes["plaque"].Interface);
        Assert.Equal(new[] { "accentMetal", "base", "brocade.figure", "brocade.ground", "cord", "emitter", "field", "gem", "glass", "liquid",
                             "mail.ground", "mail.rings", "plaque", "second", "stone", "tie", "trim" },
                     c.ColourRoles.Keys.OrderBy(k => k, StringComparer.Ordinal));
    }

    [Fact]
    public void TierOnABulkStepOrFlareIsATypedLoadError()
    {
        var c = Shipped(PurposeRow("t.step", """{ "tier": { "gte": 2 } }""", "offset-plate", "step", "\"mul\": 1.1") + "," +
                        PurposeRow("t.flare", """{ "domain": "armor" }""", "cascade", "flare", "\"mul\": 1.1").Replace("\"effects\"", "\"strength\": \"tierQ\", \"effects\""));
        Assert.Equal(ParamKind.Bulk, c.Purposes["offset-plate"].Interface["step"].Kind);
        Assert.Contains("tier may not modify bulk", Refused(c, "t.step").Message);
        Assert.Contains("tier may not modify bulk", Refused(c, "t.flare").Message);
    }

    [Fact]
    public void GradeOnAStructureCountIsATypedLoadError()
    {
        var c = Shipped(PurposeRow("g.lames", """{ "grade": { "gte": 3 } }""", "cascade", "elements", "\"add\": 1") + "," +
                        PurposeRow("r.lames", """{ "role": "villager" }""", "lames", "elements", "\"add\": -1"));
        Assert.Equal(ParamKind.Structure, c.Purposes["cascade"].Interface["elements"].Kind);
        Assert.Contains("grade may not modify structure", Refused(c, "g.lames").Message);
        Assert.Contains("role may not modify structure", Refused(c, "r.lames").Message);
    }

    [Fact]
    public void ATierRowOnVariationAmountIsAcceptedAndOnThePhaseIsNot()
    {
        // The split of PROPOSAL 3.5: the amount is finish (tier scales it), the phase is jitter (the seed alone).
        var row = """ "t.amount": { "when": { "tier": { "gte": 2 } }, "effects": [ { "layer": "L3", "select": { "swatch": "field" }, "param": "variation.amount", "mul": 0.5 } ] }, """ +
                  """ "t.phase": { "when": { "tier": { "gte": 2 } }, "effects": [ { "layer": "L3", "select": { "swatch": "field" }, "param": "variation.phase", "add": 0.25 } ] } """;
        var c = Shipped(row);
        Assert.Equal(ParamKind.Finish, c.Surface["variation.amount"].Kind);
        Assert.True(c.Rows.ContainsKey("t.amount"), string.Join("\n", c.Errors));
        Assert.Contains("only the seed may modify a jitter parameter", Refused(c, "t.phase").Message);
    }

    // ----------------------------------------------------------------------------------------------------------------
    // The first rows on a test item: a chest with a plate, a cascade, an inlay, fittings, a lacing band and a suit.
    // ----------------------------------------------------------------------------------------------------------------

    private static Registries ChestFamilies()
    {
        var r = new Registries();
        void F(string id, string json) => r.Families.Add(("test", id, JsonNode.Parse(json)!));
        F("plate.test", """
            { "purpose": "offset-plate", "owner": ["chest"], "read": "far", "params": {
                "step": { "base": 0.04, "range": [0, 0.2], "unit": "hostRadius", "kind": "bulk" },
                "crown": { "base": 0.0, "range": [0, 0.5], "unit": "hostRadius", "kind": "bulk" },
                "cutLine": { "base": 0, "range": [0, 4], "unit": "count", "kind": "shape" },
                "bevel": { "base": 1.0, "range": [0.05, 2], "unit": "ratio", "kind": "shape" } },
              "implements": { "step": "step", "crown": "crown", "cutLine": "cutLine", "bevel": "bevel" } }
            """);
        F("cascade.test", """
            { "purpose": "cascade", "owner": ["chest"], "read": "mid", "params": {
                "step": { "base": 0.05, "range": [0, 0.2], "unit": "hostRadius", "kind": "bulk" },
                "standoff": { "base": 0.04, "range": [0, 0.3], "unit": "hostRadius", "kind": "bulk" },
                "flare": { "base": 20, "range": [0, 60], "unit": "degrees", "kind": "bulk" },
                "length": { "base": 0.5, "range": [0.1, 1.5], "unit": "hostLength", "kind": "bulk" },
                "elements": { "base": 5, "range": [1, 9], "unit": "count", "kind": "structure" },
                "cutLine": { "base": 0, "range": [0, 4], "unit": "count", "kind": "shape" },
                "bevel": { "base": 1.0, "range": [0.05, 2], "unit": "ratio", "kind": "shape" } },
              "implements": { "step": "step", "standoff": "standoff", "flare": "flare", "length": "length", "elements": "elements",
                              "cutLine": "cutLine", "bevel": "bevel" } }
            """);
        F("plaque.test", """{ "purpose": "plaque", "owner": ["chest"], "read": "close", "params": {} }""");
        return r;
    }

    private static Dictionary<string, TemplateDecl> Chest() => new(StringComparer.Ordinal)
    {
        ["chest"] = new TemplateDecl
        {
            Id = "chest",
            Hosts = new[] { "collar", "shoulder", "hem", "edge" },
            Components = new[]
            {
                new ComponentDecl { Name = "suit", Purpose = "suit", Swatch = "base", SwatchClass = "neutral", Colour = Swatch("#1c1a1d", neutral: true) },
                new ComponentDecl { Name = "do", Design = "plate.test", Swatch = "field", SwatchClass = "neutral", Colour = Swatch("#8a8d91", neutral: true) },
                new ComponentDecl { Name = "sode", Design = "cascade.test", Swatch = "second", SwatchClass = "neutral", Colour = Swatch("#5d6064", neutral: true) },
                new ComponentDecl { Name = "mon", Design = "plaque.test", Swatch = "accentMetal", SwatchClass = "saturated", Colour = Swatch("#c9a227"), BasePresence = 0 },
                new ComponentDecl { Name = "fittings", Swatch = "accentMetal", SwatchClass = "saturated", Colour = Swatch("#c9a227") },
                new ComponentDecl { Name = "lacing", Swatch = "cord", SwatchClass = "saturated", Colour = Swatch("#6b1d1d") },
            },
        },
    };

    private static (ModifierCatalog Catalog, ComponentSet Set) ChestWorld()
    {
        var c = ModifierCatalog.Load(Root, Rows, ChestFamilies());
        Assert.True(c.Errors.Count == 0, string.Join("\n", c.Errors));
        var (set, errors) = ComponentSet.Build("chest", null, Chest(), c);
        Assert.True(errors.Count == 0, string.Join("\n", errors));
        return (c, set);
    }

    private static Resolution Wear(int tier, string[]? tags = null, string? weight = "medium", string? role = null, string seed = "samurai_chest",
                                   string domain = "armor")
    {
        var (c, set) = ChestWorld();
        return Stack.Resolve(Facts(domain, "chest", "chest", tier, tags, seed, f => f with { Weight = weight, Role = role }), set, c);
    }

    [Fact]
    public void TierActsOnFinishShapeAndTheInlayNeverOnBulkOrBaseColour()
    {
        var t1 = Wear(1);
        var t4 = Wear(4);
        // Finish, PROPOSAL 3.5's ladder on a 0.6 material: roughness x0.2, tarnish to 0.05/0.6, variation x0.4 of T1,
        // a glimmer line with sparkles; the temper film on the fittings.
        Assert.Equal(0.2, Value(t4, "do", "finish.roughness"), 5);
        Assert.Equal(0.05 / 0.6, Value(t4, "do", "wear.tarnish"), 5);
        Assert.Equal(0.08 * 0.4, Value(t4, "do", "variation.amount"), 5);
        Assert.Equal(0.8, Value(t4, "do", "glimmer.strength"), 9);
        Assert.Equal(0.5, Value(t4, "do", "glimmer.sparkleDensity"), 9);
        Assert.Equal(0.35, Value(t4, "fittings", "film.strength"), 9);
        Assert.Equal(0.0, Value(t4, "do", "film.strength"));
        // Shape: bevels to a third of their own, two rungs up the cut-line ladder.
        Assert.Equal(1.0 / 3.0, Value(t4, "do", "bevel"), 5);
        Assert.Equal(2, Value(t4, "do", "cutLine"));
        // The inlay is drawn from T3 (a close family, so tier may move its presence).
        Assert.False(t1["mon"]!.Drawn);
        Assert.False(Wear(2)["mon"]!.Drawn);
        Assert.True(Wear(3)["mon"]!.Drawn);
        // Never bulk, never base colour, never the element count: every one is equal at T1 and T4.
        foreach (var (comp, p) in new[] { ("do", "step"), ("do", "crown"), ("sode", "step"), ("sode", "flare"), ("sode", "length"), ("sode", "elements") })
            Assert.Equal(Value(t1, comp, p), Value(t4, comp, p));
        foreach (var comp in new[] { "suit", "do", "sode", "fittings", "lacing" })
            Assert.False(t4[comp]!.Colour!.Moved, $"tier moved the base colour of {comp}");
        // The base suit is cloth: tier narrows its variation but never polishes it.
        Assert.Equal(1.0, Value(t4, "suit", "finish.roughness"));
        Assert.Equal(0.08 * 0.4, Value(t4, "suit", "variation.amount"), 5);
    }

    [Fact]
    public void WeightActsOnBulkAndFlareAndTheThinnessKnobScalesEveryStep()
    {
        var medium = Wear(2);
        var heavy = Wear(2, weight: "heavy");
        var light = Wear(2, weight: "light");
        // W6t set the shipped armor.thin mul to 0.35 (soft/rigid land at 4-7%/4-6% of the torso radius): every
        // weight-moved step here carries that same factor, since the families' own bases are unchanged.
        Assert.Equal(0.04 * 0.35, Value(medium, "do", "step"), 12);
        Assert.Equal(0.04 * 1.25 * 0.35, Value(heavy, "do", "step"), 12);
        Assert.Equal(20 * 1.3, Value(heavy, "sode", "flare"), 9);
        Assert.Equal(0.5 * 1.15, Value(heavy, "sode", "length"), 9);
        Assert.Equal(0.04 * 0.8 * 0.35, Value(light, "do", "step"), 12);
        Assert.Equal(20 * 0.7, Value(light, "sode", "flare"), 9);
        // Weight never colours and never touches finish.
        foreach (var comp in new[] { "do", "fittings", "lacing" })
        {
            Assert.False(heavy[comp]!.Colour!.Moved);
            Assert.Equal(Value(medium, comp, "finish.roughness"), Value(heavy, comp, "finish.roughness"));
        }
        // The armor.thin row is the one knob: it reaches every step-bearing purpose of the armor domain.
        var (cat, _) = ChestWorld();
        var thin = cat.Rows["armor.thin"];
        Assert.Equal(new[] { Scope.Domain }, thin.Scopes);
        Assert.Equal(11, thin.Effects.Single().Select.Terms["purpose"].Count);
    }

    [Fact]
    public void AnElementLeansTheFilmAndTheAccentNeverTheBulk()
    {
        var plain = Wear(2);
        var frost = Wear(2, new[] { "frost" });
        Assert.NotEqual(Value(plain, "do", "film.tint"), Value(frost, "do", "film.tint"));
        Assert.Equal(0.25, Value(frost, "do", "film.strength"), 9);
        Assert.Equal(Value(plain, "do", "finish.roughness") * 0.85, Value(frost, "do", "finish.roughness"), 9);
        Assert.True(frost["fittings"]!.Colour!.Moved);
        Assert.NotEqual(plain["fittings"]!.Colour!.H, frost["fittings"]!.Colour!.H);
        foreach (var (comp, p) in new[] { ("do", "step"), ("sode", "flare") })
            Assert.Equal(Value(plain, comp, p), Value(frost, comp, p));
        // A pale element leans no film (the lean gate holds for a colour-kind scalar).
        var air = Wear(2, new[] { "air" });
        Assert.Equal(Value(plain, "do", "film.tint"), Value(air, "do", "film.tint"));
        Assert.Equal(0.0, Value(air, "do", "film.strength"));
    }

    [Fact]
    public void AVillagerIsMutedAndTheSeedPicksThePhase()
    {
        var villager = Wear(4, role: "villager");
        foreach (var comp in new[] { "fittings", "lacing" })
        {
            Assert.True(villager[comp]!.Colour!.Moved);
            Assert.True(villager[comp]!.Colour!.S <= 0.45 + 1e-12, $"{comp} saturation {villager[comp]!.Colour!.S}");
        }
        // The phase: the seed's own draw, the same on every role of one item, different for another item.
        var a = Value(villager, "do", "variation.phase");
        Assert.Equal(Seed.Range("samurai_chest:variation", 0f, 1f), a, 6);
        Assert.Equal(a, Value(villager, "lacing", "variation.phase"));
        Assert.NotEqual(a, Value(Wear(4, seed: "another_chest"), "do", "variation.phase"));
    }

    [Fact]
    public void TheShippedRowsMoveNoCreatureAndNoUntieredUnelementedItemBeyondItsSeed()
    {
        // Every item row pins an item domain, or (the seed) the shared colour roles, which no creature wears: the
        // beast of the fixture, at T4 with frost, heavy and villager, stays identity.
        var (c, _) = ChestWorld();
        var (beast, errors) = ComponentSet.Build("beast", null, Templates(), c);
        Assert.Empty(errors);
        var r = Stack.Resolve(Facts(tier: 4, tags: new[] { "frost", "fire" }, with: f => f with { Role = "villager", Weight = "heavy", GradeRung = 4, GradeProgress = 1 }), beast, c);
        Assert.True(r.Identity, r.CanonicalText);
        // A T1 medium item with no element moves its phase (the seed, the one thing every item has) and its step
        // (W6t: armor.thin's shipped 0.35 mul is no longer the identity 1, so every armor purpose's step legitimately
        // moves off its family base, as the row's own "why" always intended -- never bulk, never base colour, never
        // anything else at a bare T1).
        var t1 = Wear(1);
        Assert.Equal(new[] { "variation.phase", "step" }, t1.Components.SelectMany(x => x.Values.Where(kv => !kv.Value.Equals(x.Bases[kv.Key])).Select(kv => kv.Key)).Distinct());
    }

    // ----------------------------------------------------------------------------------------------------------------
    // P0-3: the item domain group and the open element list.
    // ----------------------------------------------------------------------------------------------------------------

    /// <summary>The presentation elements element.film listed by name before P0-3, in that order. Fourteen since
    /// S2.MOD-F (2026-12-09, N-S2-5): `void` unified into `chaos` (visual-rows.json `elements`/`aliases`), dropping
    /// the list from the historical fifteen; renamed with it (grep-verified: both the field and the test method
    /// below are referenced only inside this one file).</summary>
    internal static readonly string[] Fourteen =
        { "fire", "frost", "lightning", "poison", "holy", "shadow", "arcane", "chaos", "energy", "water", "earth", "air", "heal", "shield" };

    [Fact]
    public void TheShippedDomainsAreDataAndTheItemGroupIsEveryItemDomain()
    {
        var c = Shipped();
        Assert.True(c.Errors.Count == 0, string.Join("\n", c.Errors));
        Assert.Equal(new[] { "armor", "creature", "effect", "held", "person", "placed", "stock", "vessel" },
                     c.Domains.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(new[] { "armor", "held", "placed", "vessel", "stock" }, c.DomainGroups["item"]);
        // Every item ban binds the whole group; the first rows that named armor and held now name it (PinnedDomains
        // reads the expanded words, so a tier row on bulk is still refused at load on every item domain).
        foreach (var (name, ban) in c.Bans) Assert.True(ban.Domains.SequenceEqual(c.DomainGroups["item"]), $"ban {name}: {string.Join(", ", ban.Domains)}");
        Assert.Contains("tier may not modify bulk", Refused(Shipped(PurposeRow("t.item", """{ "domain": "item", "tier": 4 }""", "offset-plate", "step", "\"mul\": 1.1")), "t.item").Message);
    }

    [Fact]
    public void AShippedItemRowBindsAPlacedFixture()
    {
        // The chest standing as a placed fixture (a station, a chest in the world): tier polishes it exactly as it
        // polishes the worn chest, and an element leans its film, because the rows name `item`. The creature beast
        // stays identity (TheShippedRowsMoveNoCreatureAndNoUntieredUnelementedItemBeyondItsSeed).
        var armor = Wear(4);
        var placed = Wear(4, domain: "placed");
        Assert.Equal(0.2, Value(placed, "do", "finish.roughness"), 5);
        Assert.Equal(Value(armor, "do", "glimmer.strength"), Value(placed, "do", "glimmer.strength"));
        Assert.True(placed["mon"]!.Drawn);
        Assert.Equal(0.25, Value(Wear(2, new[] { "frost" }, domain: "placed"), "do", "film.strength"), 9);
        // A domain outside the group is not an item: the same tier and element move nothing but the seed's phase.
        var person = Wear(4, new[] { "frost" }, domain: "person");
        Assert.Equal(new[] { "variation.phase" }, person.Components.SelectMany(x => x.Values.Where(kv => !kv.Value.Equals(x.Bases[kv.Key])).Select(kv => kv.Key)).Distinct());
    }

    /// <summary>The shipped catalog with element.film's `when` replaced by <paramref name="when"/>.</summary>
    private static ModifierCatalog ShippedFilm(string when)
    {
        var sources = ShippedModifiers().Select(s =>
        {
            if (Path.GetFileName(s.Path) != "visual-modifiers-elements.json") return s;
            var d = JsonNode.Parse(s.Text)!.AsObject();
            d["rows"]!["element.film"]!["when"] = JsonNode.Parse(when);
            return s with { Text = d.ToJsonString() };
        });
        var c = ModifierCatalog.Parse(File.ReadAllText(Path.Combine(Root, "Definitions.JSON", ModifierCatalog.DesignsFile)), sources, Rows, ChestFamilies());
        Assert.True(c.Errors.Count == 0, string.Join("\n", c.Errors));
        return c;
    }

    private static Resolution On(ModifierCatalog c, string domain, params string[] tags)
    {
        var (set, errors) = ComponentSet.Build("chest", null, Chest(), c);
        Assert.Empty(errors);
        return Stack.Resolve(Facts(domain, "chest", "chest", 2, tags, "samurai_chest", f => f with { Weight = "medium" }), set, c);
    }

    [Fact]
    public void ElementFilmOnAnyIsByteEqualToTheFourteenNamesItReplaced()
    {
        // Before: the row as VS1b shipped it (armor and held, originally fifteen names, fourteen since S2.MOD-F's
        // void/chaos unification). After: `item` and `any`. On every one of the fourteen elements, and on a rider
        // pair, the worn and held chest resolve to the same canonical text, hash and provenance sentence; the
        // placed chest equals the fourteen names on `item`. `any` changes no look.
        var names = string.Join(", ", Fourteen.Select(e => "\"" + e + "\""));
        var before = ShippedFilm("""{ "domain": ["armor", "held"], "element": [""" + names + "] }");
        var listed = ShippedFilm("""{ "domain": "item", "element": [""" + names + "] }");
        var (after, _) = ChestWorld();
        Assert.Equal(Fourteen, after.AnyElement);
        var moved = 0;
        foreach (var tags in Fourteen.Select(e => new[] { e }).Append(new[] { "frost", "lightning" }).Append(new[] { "physical", "fire" }))
        {
            foreach (var (domain, reference) in new[] { ("armor", before), ("held", before), ("placed", listed) })
            {
                var a = On(reference, domain, tags);
                var b = On(after, domain, tags);
                var what = $"{domain} [{string.Join(", ", tags)}]";
                Assert.True(a.CanonicalText == b.CanonicalText, what + "\n" + a.CanonicalText + "\n" + b.CanonicalText);
                Assert.Equal(a.Hash, b.Hash);
                Assert.True(a.Provenance.ToString() == b.Provenance.ToString(), what);
            }
            if (Value(On(after, "armor", tags), "do", "film.strength") > 0) moved++;
        }
        // Not vacuous: every fixture but the pale elements (the lean gate holds air and holy) moved the film.
        Assert.True(moved >= 12, $"only {moved} element fixtures moved the film");
    }

    [Fact]
    public void TheDamageFamilyNeverFiresElementFilm()
    {
        // physical is the substrate nearly every weapon carries and slashing its subtype: neither is an identity, so
        // `any` (presentation elements only) never names them, on any item domain.
        var (c, _) = ChestWorld();
        Assert.DoesNotContain("physical", c.AnyElement);
        Assert.DoesNotContain("slashing", c.AnyElement);
        foreach (var domain in new[] { "armor", "held", "placed" })
            foreach (var tags in new[] { new[] { "physical" }, new[] { "slashing" }, new[] { "physical", "slashing" } })
            {
                var r = On(c, domain, tags);
                Assert.DoesNotContain("element.film", r.Provenance.Dependencies.Rows);
                Assert.Equal(0.0, Value(r, "do", "film.strength"));
                Assert.Equal(Value(On(c, domain), "do", "film.tint"), Value(r, "do", "film.tint"));
            }
    }
}

/// <summary>
/// The domain vocabulary as data (P0-3): domains and groups are declared in visual-designs.json, a row or a ban may
/// name a group, which stands for its members, and a word that is neither is a load error. Red on: the group not
/// expanded; an undeclared domain word accepted; a bad group accepted; the entity's own domain left unchecked
/// (rv-VS1b F1); the code-known `effect` word not required (rv-VS1b F6).
/// </summary>
public class ItemDomainTests
{
    private static string Polish(string id, string when) =>
        SurfaceFixture.Row(id, when, """{ "swatch": "body" }""", "finish.roughness", "\"mul\": 0.5");

    [Fact]
    public void ARowOnTheItemGroupBindsEveryItemDomainAndNoOther()
    {
        var c = SurfaceFixture.Clean(Polish("polish.item", """{ "domain": "item" }"""));
        foreach (var d in new[] { "armor", "held", "placed", "vessel", "stock" })
            Assert.Equal(0.5, Value(Resolve(c, "wolf", Facts(domain: d)), "coat", "finish.roughness"), 12);
        foreach (var d in new[] { "creature", "person", "effect" })
            Assert.True(Resolve(c, "wolf", Facts(domain: d)).Identity, d);
        // A group pins its members: a ban written on the group refuses a pinned row on the group at load.
        var banned = SurfaceFixture.Catalog(
            """ "frost.item": { "when": { "domain": "item", "element": "frost" }, "effects": [ { "layer": "L1", "select": { "design": "mane.wolf" }, "param": "girth", "mul": 1.2 } ] } """,
            """ "items.element.bulk": { "domains": "item", "by": ["element"], "kinds": ["bulk"], "why": "fixture" } """);
        Assert.Contains("ban 'items.element.bulk'", Refused(banned, "frost.item").Message);
        Assert.Equal(new[] { "armor", "held", "placed", "vessel", "stock" }, banned.Bans["items.element.bulk"].Domains);
    }

    [Fact]
    public void AMisspeltDomainOrGroupIsALoadError()
    {
        var c = SurfaceFixture.Catalog(Polish("r.group", """{ "domain": "itme" }""") + "," +
                                       Polish("r.word", """{ "domain": ["armor", "armour"] }""") + "," +
                                       Polish("r.nested", """{ "all": [ { "domain": "items" }, { "tier": 2 } ] }"""),
                                       """ "b.group": { "domains": "itme", "by": ["element"], "kinds": ["bulk"], "why": "x" } """);
        foreach (var id in new[] { "r.group", "r.word", "r.nested" })
            Assert.Contains("is neither a domain nor a domain group", Refused(c, id).Message);
        Assert.Contains(c.Errors, e => e.Subject == "bans.b.group" && e.Message.Contains("neither a domain nor a domain group"));
        Assert.Empty(c.Bans);
    }

    [Fact]
    public void ABadGroupIsRefusedAloneAndTheVocabularyIsRequired()
    {
        var c = SurfaceFixture.Catalog("", edit: d =>
        {
            var g = d["domains"]!["groups"]!.AsObject();
            g["misspelt"] = new JsonArray("armor", "armour");
            g["creature"] = new JsonArray("armor");
            g["twice"] = new JsonArray("held", "held");
            g["nest"] = new JsonArray("item");
            g["empty"] = new JsonArray();
        });
        foreach (var bad in new[] { "misspelt", "creature", "twice", "nest", "empty" })
            Assert.Contains(c.Errors, e => e.Subject == "domains.groups." + bad);
        Assert.Equal(new[] { "item" }, c.DomainGroups.Keys);
        var none = SurfaceFixture.Catalog(Polish("polish.armor", """{ "domain": "armor" }"""), edit: d => d.Remove("domains"));
        Assert.Contains(none.Errors, e => e.Subject == "domains" && e.Message.StartsWith("missing"));
        Assert.Contains("is neither a domain nor a domain group", Refused(none, "polish.armor").Message);
    }

    [Fact]
    public void AnEntityDomainOutsideTheVocabularyIsSaid()
    {
        // The rows load clean, so the only voice an adapter's wrong domain has is the entity's provenance: the group
        // word (rows hold only its expanded members), an undeclared word and no word each get no item row, silently
        // plausible, unless the stack says so. A declared word says nothing, and nothing hashed moves either way.
        var c = SurfaceFixture.Clean(Polish("polish.item", """{ "domain": "item" }"""));
        static string? DomainNotice(Resolution r) => r.Provenance.Notices.SingleOrDefault(n => n.StartsWith("entity "));
        foreach (var (word, expect) in new[] { ("item", "is a domain group, not a domain"), ("armour", "is not a domain word"),
                                               ("weapon", "is not a domain word"), ("", "entity has no domain") })
        {
            var r = Resolve(c, "wolf", Facts(domain: word));
            Assert.True(r.Identity, word);
            Assert.Contains(expect, DomainNotice(r) ?? "(no notice)");
            Assert.Contains("notice " + DomainNotice(r), r.Provenance.Lines());
        }
        foreach (var d in c.Domains.Keys)
            Assert.Null(DomainNotice(Resolve(c, "wolf", Facts(domain: d))));
        Assert.Equal(Resolve(c, "wolf", Facts(domain: "creature")).CanonicalText, Resolve(c, "wolf", Facts(domain: "armour")).CanonicalText);
    }

    [Fact]
    public void TheEffectDomainMustBeDeclared()
    {
        // The code reads one domain word, `effect`, to keep the damage rows in an effect's element set; dropping it
        // from the data is a load error naming the word, not effects that quietly lose their damage rows.
        Assert.Equal("effect", ModifierCatalog.EffectDomain);
        Assert.Contains(ModifierCatalog.EffectDomain, SurfaceFixture.Clean("").Domains.Keys);
        var c = SurfaceFixture.Catalog("", edit: d => d["domains"]!["words"]!.AsObject().Remove("effect"));
        Assert.Contains(c.Errors, e => e.Subject == "domains.words" && e.Message.Contains("lacks 'effect'"));
        var missing = SurfaceFixture.Catalog("", edit: d => d["domains"]!.AsObject().Remove("words"));
        Assert.Single(missing.Errors, e => e.Subject == "domains.words");
    }
}

/// <summary>
/// The open element list (P0-3): `when.element: "any"` names every element of visual-rows.json whose class is
/// presentation, so a new element is one row there; the damage family never fires it, even on an effect, whose
/// element set keeps the damage rows; and a misspelt element is still a load error. Red on: the class filter removed;
/// an unresolved element word passed through.
/// </summary>
public class OpenElementTests
{
    private static string Polish(string id, string when) =>
        SurfaceFixture.Row(id, when, """{ "swatch": "body" }""", "finish.roughness", "\"mul\": 0.5").Replace("\"effects\"", "\"strength\": \"elementShare\", \"effects\"");

    [Fact]
    public void AnyIsEveryPresentationElementNeverAStatusOrTheDamageFamily()
    {
        var c = SurfaceFixture.Clean(Polish("any", """{ "element": "any" }"""));
        Assert.Equal(ShippedThinFinishTests.Fourteen, c.AnyElement);
        Assert.Equal(c.AnyElement, ((When.Fact)c.Rows["any"].When).Values);
        foreach (var w in new[] { "physical", "slashing", "piercing", "crushing", "burn", "freeze", "bleed" })
            Assert.DoesNotContain(w, c.AnyElement);
    }

    [Fact]
    public void TheDamageFamilyNeverFiresAnyEvenOnAnEffect()
    {
        var c = SurfaceFixture.Clean(Polish("any", """{ "element": "any" }""") + "," + Polish("named", """{ "element": "physical" }"""));
        foreach (var tags in new[] { new[] { "physical" }, new[] { "slashing" }, new[] { "physical", "slashing" } })
            foreach (var d in new[] { "effect", "held", "creature" })
            {
                var r = Resolve(c, "wolf", Facts(domain: d, tags: tags));
                Assert.DoesNotContain("any", r.Provenance.Dependencies.Rows);
            }
        // The control: an effect's element set does carry physical (a row naming it fires there), and a presentation
        // element beside it fires `any`.
        Assert.Contains("named", Resolve(c, "wolf", Facts(domain: "effect", tags: new[] { "physical" })).Provenance.Dependencies.Rows);
        Assert.Contains("any", Resolve(c, "wolf", Facts(domain: "effect", tags: new[] { "physical", "fire" })).Provenance.Dependencies.Rows);
    }

    [Fact]
    public void AMisspeltElementIsStillALoadError()
    {
        var c = SurfaceFixture.Catalog(Polish("typo", """{ "element": "frots" }""") + "," +
                                       Polish("mixed", """{ "element": ["any", "fire"] }""") + "," +
                                       Polish("cased", """{ "element": "Any" }""") + "," +
                                       Polish("alias", """{ "element": "ice" }"""));
        Assert.Contains("does not resolve through visual-rows.json", Refused(c, "typo").Message);
        Assert.Contains("stands alone", Refused(c, "mixed").Message);
        Assert.Contains("does not resolve through visual-rows.json", Refused(c, "cased").Message);
        Assert.Equal(new[] { "frost" }, ((When.Fact)c.Rows["alias"].When).Values);
    }
}

internal static class RegistriesExtensions
{
    public static Registries With(this Registries r, Action<Registries> edit) { edit(r); return r; }
}
