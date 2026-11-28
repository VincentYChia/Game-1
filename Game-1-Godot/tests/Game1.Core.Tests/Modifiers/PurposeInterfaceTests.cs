using System.Text.Json.Nodes;
using Game1.Core.Looks.Modifiers;
using Xunit;
using static Game1.Core.Tests.Modifiers.ModFixture;

namespace Game1.Core.Tests.Modifiers;

/// <summary>
/// Purpose interfaces (VISUAL_ASSET_SYSTEM.md 3.3, 4.4 item 5; FOLD_IN 3.4 PurposeInterfaceTests). Red on: an
/// interface gap that switches off a global row (one family's missing mapping must refuse that family, not the row).
/// </summary>
public class PurposeInterfaceTests
{
    private const string Sharpen = """
        "tier.sharpen.horns": { "when": { "tier": { "gte": 2 } }, "strength": "tierQ", "effects": [
          { "layer": "L1", "select": { "purpose": "horn" }, "param": "tipSharpness", "mul": 1.3 } ] }
        """;

    [Fact]
    public void APurposeRowReachesEveryFamilyThroughItsInterface()
    {
        // "Tier sharpens every horn", written once: the swept horn maps tipSharpness to its own parameter; the ram
        // horn maps it to 1 / taper, so the multiplier reaches taper as its reciprocal.
        var c = Clean(Sharpen);
        var wolf = Resolve(c, "wolf", Facts(tier: 4, with: f => f with { Descriptors = new[] { "horned" } }));
        var golem = Resolve(c, "golem", Facts(category: "construct", species: "golem", tier: 4));
        Assert.Equal(0.18 / 1.3, Value(golem, "horn", "taper"), 12);
        Assert.Contains(golem.Provenance.Values, v => v.Param == "taper" && v.Steps.Any(s => s.Contains("inverted interface")));
        // The wolf's horn is off at base presence, so its values are not folded; draw it and the row reaches it.
        var drawn = Clean(Sharpen + """, "horned": { "when": { "descriptor": "horned" }, "effects": [ { "layer": "L2", "select": { "design": "horn.swept" }, "param": "presence", "add": 1 } ] }""");
        Assert.Equal(1.3, Value(Resolve(drawn, "wolf", Facts(tier: 4, with: f => f with { Descriptors = new[] { "horned" } })), "horn", "tipSharpness"), 12);
        Assert.False(wolf["horn"]!.Drawn);
    }

    [Fact]
    public void AnAddThroughAnInvertedMappingIsRefusedForThatComponentOnly()
    {
        var c = Clean("""
            "sharp.add": { "when": { "tier": { "gte": 2 } }, "effects": [
              { "layer": "L1", "select": { "purpose": "horn" }, "param": "tipSharpness", "add": 0.2 } ] }
            """);
        var golem = Resolve(c, "golem", Facts(category: "construct", species: "golem", tier: 3));
        Assert.Equal(0.18, Value(golem, "horn", "taper"));
        Assert.Contains(golem.Provenance.Refusals, s => s.Contains("1/taper") && s.Contains("no exact image"));
    }

    [Fact]
    public void APurposeRowOnANonInterfaceParameterIsRefused()
    {
        var c = Catalog("""
            "bad": { "effects": [ { "layer": "L1", "select": { "purpose": "horn" }, "param": "ridges", "add": 1 } ] }
            """);
        Assert.Contains("not an interface parameter of purpose 'horn'", Refused(c, "bad").Message);
        // By design the same parameter is fine: a design row may name the family's private parameters.
        Clean(""" "ok": { "effects": [ { "layer": "L1", "select": { "design": "horn.ram" }, "param": "ridges", "add": 1 } ] } """);
    }

    [Fact]
    public void AFamilyThatLeavesAnInterfaceParameterUnmappedIsRefusedAloneAndTheGlobalRowStillReachesTheRest()
    {
        var designs = JsonNode.Parse(Designs)!.AsObject();
        // The swept horn forgets curl: the swept family is refused, the ram family and the global row are not.
        designs["families"]!["horn.swept"]!["implements"]!.AsObject().Remove("curl");
        var main = new ModifierSource("Definitions.JSON/visual-modifiers.json", "{" + Settings + "\"rows\": {" + Sharpen + "} }");
        var c = ModifierCatalog.Parse(designs.ToJsonString(), new[] { main }, Rows, Registries());
        Assert.Contains(c.Errors, e => e.Subject == "families.horn.swept" && e.Message.Contains("'curl'"));
        Assert.True(c.Rows.ContainsKey("tier.sharpen.horns"));
        Assert.True(c.Families.ContainsKey("horn.ram"));
        var (set, _) = ComponentSet.Build("golem", null, Templates(), c);
        Assert.Equal(0.18 / 1.3, Value(Stack.Resolve(Facts(category: "construct", species: "golem", tier: 4), set, c), "horn", "taper"), 12);
    }

    [Fact]
    public void AVersionChangeNeedsItsMigration()
    {
        var designs = JsonNode.Parse(Designs)!.AsObject();
        var ram = designs["families"]!["horn.ram"]!.AsObject();
        ram["version"] = 2;
        var refused = ModifierCatalog.Parse(designs.ToJsonString(), Array.Empty<ModifierSource>(), Rows, Registries());
        Assert.Contains(refused.Errors, e => e.Subject == "families.horn.ram" && e.Message.Contains("no migration from version 1"));
        Assert.False(refused.Families.ContainsKey("horn.ram"));
        // With the map from version 1 (the old name `spiral` became `curl`) it loads, and the dependency ID carries
        // the version, so every recipe that used the family records which design it was built from.
        ram["migrations"] = JsonNode.Parse("""{ "1": { "spiral": "curl" } }""");
        var ok = ModifierCatalog.Parse(designs.ToJsonString(), Array.Empty<ModifierSource>(), Rows, Registries());
        Assert.Empty(ok.Errors);
        Assert.Equal("horn.ram@2", ok.Families["horn.ram"].DependencyId);
        // The map CARRIES rows across the change: a row that names the old `spiral` loads as a curl row (with a review
        // notice) and moves curl; a parameter the map removed (`flutes` -> null) refuses its row, never guesses a home.
        ram["migrations"] = JsonNode.Parse("""{ "1": { "spiral": "curl", "flutes": null } }""");
        var rows = """
            "old.spiral": { "when": { "tier": 4 }, "effects": [ { "layer": "L1", "select": { "design": "horn.ram" }, "param": "spiral", "add": 30 } ] },
            "old.flutes": { "when": { "tier": 4 }, "effects": [ { "layer": "L1", "select": { "design": "horn.ram" }, "param": "flutes", "add": 1 } ] }
            """;
        var carried = ModifierCatalog.Parse(designs.ToJsonString(), new[] { new ModifierSource("Definitions.JSON/visual-modifiers.json", "{" + Settings + "\"rows\": {" + rows + "} }") }, Rows, Registries());
        Assert.Equal("curl", carried.Rows["old.spiral"].Effects[0].Param);
        Assert.Contains(carried.Notices, n => n.Contains("'spiral' carried to 'curl'"));
        Assert.Contains(carried.Errors, e => e.Subject == "old.flutes" && e.Message.Contains("removed from design 'horn.ram'"));
        Assert.False(carried.Rows.ContainsKey("old.flutes"));
        var (golemSet, _) = ComponentSet.Build("golem", null, Templates(), carried);
        Assert.Equal(330.0, Value(Stack.Resolve(Facts(category: "construct", species: "golem", tier: 4), golemSet, carried), "horn", "curl"), 12);
        // A map that names an undeclared parameter is refused too.
        ram["migrations"] = JsonNode.Parse("""{ "1": { "spiral": "twist" } }""");
        Assert.Contains(ModifierCatalog.Parse(designs.ToJsonString(), Array.Empty<ModifierSource>(), Rows, Registries()).Errors,
                        e => e.Message.Contains("not a declared parameter"));
    }
}
