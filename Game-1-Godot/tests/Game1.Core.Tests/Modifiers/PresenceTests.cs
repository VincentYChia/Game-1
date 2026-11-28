using Game1.Core.Looks.Modifiers;
using Xunit;
using static Game1.Core.Tests.Modifiers.ModFixture;

namespace Game1.Core.Tests.Modifiers;

/// <summary>
/// Presence (VISUAL_ASSET_SYSTEM.md 4.3 "Presence", "Exclusive groups"; 4.4 item 4; FOLD_IN 3.4 PresenceTests). Red
/// on: a last-writer-wins presence (the veto stops beating an add); an undeclared design silently dropped (a presence
/// add on a design the template lacks brings nothing in); a per-species family spread to another body; one instance
/// for every host word (a host row can no longer act on one attachment).
/// </summary>
public class PresenceTests
{
    [Fact]
    public void TheZeroMultiplierVetoBeatsAnyAdd()
    {
        // The wolf's horn is declared at presence 0 (available but off). +2 would draw it; x0 is the veto, and
        // (0 + 2) x 0 = 0 whatever order the rows load in. "hornless" is written exactly this way.
        foreach (var (first, second) in new[] { ("a.add", "b.veto"), ("b.add", "a.veto") })
        {
            var c = Clean($$"""
                "{{first}}": { "when": { "category": "beast" }, "effects": [ { "layer": "L2", "select": { "design": "horn.swept" }, "param": "presence", "add": 2 } ] },
                "{{second}}": { "when": { "descriptor": "hornless" }, "effects": [ { "layer": "L2", "select": { "design": "horn.swept" }, "param": "presence", "mul": 0 } ] }
                """);
            var r = Resolve(c, "wolf", Facts(with: f => f with { Descriptors = new[] { "hornless" } }));
            Assert.Equal(0.0, r["horn"]!.Presence);
            Assert.False(r["horn"]!.Drawn);
            Assert.Contains(r.Provenance.Presence, p => p.StartsWith("horn") && p.Contains("veto"));
            // Without the descriptor the add stands.
            Assert.True(Resolve(c, "wolf", Facts())["horn"]!.Drawn);
        }
    }

    [Fact]
    public void ExclusiveGroupsDrawTheHighestPresenceAndTiesGoToDeclaredOrder()
    {
        var c = Clean("""
            "quillons": { "when": { "tier": { "gte": 3 } }, "effects": [ { "layer": "L2", "select": { "design": "guard.quillon" }, "param": "presence", "add": 2 } ] },
            "tie": { "when": { "tier": 2 }, "effects": [ { "layer": "L2", "select": { "design": "guard.quillon" }, "param": "presence", "add": 1 } ] }
            """);
        var t3 = Resolve(c, "sword", Facts("held", "sword", "sword", tier: 3));
        Assert.True(t3["quillon"]!.Drawn);
        Assert.False(t3["bar"]!.Drawn);
        // Tier 2: bar 1 and quillon 1 tie; the bar is declared first and wins.
        var t2 = Resolve(c, "sword", Facts("held", "sword", "sword", tier: 2));
        Assert.True(t2["bar"]!.Drawn);
        Assert.False(t2["quillon"]!.Drawn);
        Assert.Contains(t2.Provenance.Presence, p => p.StartsWith("group guardSlot") && p.Contains("bar=1") && p.Contains("quillon=1"));
        // Tier 1: the base decision, nothing moved.
        Assert.True(Resolve(c, "sword", Facts("held", "sword", "sword", tier: 1)).Identity);
    }

    [Fact]
    public void ARequiredEmptySlotIsALoudMiss()
    {
        var c = Clean("""
            "no.guard": { "when": { "descriptor": "guardless" }, "effects": [ { "layer": "L2", "select": { "purpose": "guard" }, "param": "presence", "mul": 0 } ] }
            """);
        var r = Resolve(c, "sword", Facts("held", "sword", "sword", with: f => f with { Descriptors = new[] { "guardless" } }));
        Assert.Contains(r.Misses, m => m.Contains("guardSlot"));
        Assert.False(r["bar"]!.Drawn);
    }

    [Fact]
    public void APresenceAddOnAnUndeclaredDesignBringsItInOnItsHostWords()
    {
        var c = Clean("""
            "element.frost.accretion": { "when": { "element": "frost" }, "strength": "elementShare", "effects": [
              { "layer": "L2", "select": { "design": "crystal.accretion" }, "param": "presence", "add": 1 } ] }
            """);
        // A wolf publishes dorsal, collar, crown and tip; the family consumes dorsal, guard, tip and collar: one
        // instance per host word both name, in the family's order.
        var wolf = Resolve(c, "wolf", Facts(tags: new[] { "frost" }));
        var acc = wolf.Instances("crystal.accretion");
        Assert.Equal(new[] { "crystal.accretion@dorsal", "crystal.accretion@tip", "crystal.accretion@collar" }, acc.Select(a => a.Name));
        Assert.Equal(new[] { "dorsal", "tip", "collar" }, acc.Select(a => a.Attachments.Single().Host));
        Assert.All(acc, a =>
        {
            Assert.True(a.Instantiated && a.Drawn);
            Assert.Equal(1.0, a.Presence);
            Assert.Equal(1.0, a.Values["density"]); // its own family's base
        });
        Assert.Contains(wolf.Provenance.Instantiated, s => s == "crystal.accretion by element.frost.accretion on dorsal, tip, collar");
        // The same row lands a sword's guard and tip, with nothing declared on the sword.
        var sword = Resolve(c, "sword", Facts("held", "sword", "sword", tags: new[] { "frost" }));
        Assert.Equal(new[] { "guard", "tip" }, sword.Instances("crystal.accretion").Select(a => a.Attachments.Single().Host));
        // No frost, nothing brought in.
        Assert.Empty(Resolve(c, "wolf", Facts()).Instances("crystal.accretion"));
        Assert.False(wolf.Identity);
        Assert.Contains("+crystal.accretion@dorsal|+crystal.accretion@tip|+crystal.accretion@collar|", wolf.CanonicalText);
    }

    [Fact]
    public void AHostRowAdjustsOrVetoesOneInstanceOnly()
    {
        // VAS 4.4 item 4: a template adjusts or vetoes a brought-in instance by relative rows. Per host word: no
        // crystal on the wolf's tail tip, a denser dorsal line, the collar untouched.
        var c = Clean("""
            "element.frost.accretion": { "when": { "element": "frost" }, "strength": "elementShare", "effects": [
              { "layer": "L2", "select": { "design": "crystal.accretion" }, "param": "presence", "add": 1 } ] },
            "wolf.crystal.tip": { "when": { "species": "wolf" }, "effects": [
              { "layer": "L2", "select": { "design": "crystal.accretion", "host": "tip" }, "param": "presence", "mul": 0 },
              { "layer": "L1", "select": { "design": "crystal.accretion", "host": "dorsal" }, "param": "density", "mul": 1.5 } ] }
            """);
        var wolf = Resolve(c, "wolf", Facts(tags: new[] { "frost" }));
        Assert.False(wolf["crystal.accretion@tip"]!.Drawn);
        Assert.Contains(wolf.Provenance.Presence, p => p.StartsWith("crystal.accretion@tip") && p.Contains("veto"));
        Assert.True(wolf["crystal.accretion@dorsal"]!.Drawn);
        Assert.Equal(1.5, Value(wolf, "crystal.accretion@dorsal", "density"), 12);
        Assert.True(wolf["crystal.accretion@collar"]!.Drawn);
        Assert.Equal(1.0, Value(wolf, "crystal.accretion@collar", "density"), 12);
    }

    [Fact]
    public void APerSpeciesFamilyNeverArrivesOnAnotherBody()
    {
        // R4, VAS 3.4 item 1: a family owned by the golem consumes the dorsal host word, which the wolf publishes too.
        // A global presence add must not spread it to the wolf; on the golem (its owner) it arrives as designed.
        const string growth = """
             "golem.growth": { "purpose": "ornament", "generator": "gen:growth", "owner": ["golem"], "version": 1, "read": "mid",
              "params": { "size": { "base": 1.0, "range": [0.2, 3], "unit": "ratio", "kind": "detail" } },
              "consumes": { "hosts": ["dorsal"] } },
            """;
        var designs = Designs.Replace("\"glint.edge\": {", growth + "\"glint.edge\": {");
        var rows = """ "grow": { "effects": [ { "layer": "L2", "select": { "design": "golem.growth" }, "param": "presence", "add": 1 } ] } """;
        var c = ModifierCatalog.Parse(designs, new[] { new ModifierSource("Definitions.JSON/visual-modifiers.json", "{" + Settings + "\"rows\": {" + rows + "} }") }, Rows, Registries());
        Assert.True(c.Errors.Count == 0, string.Join("\n", c.Errors));
        var wolf = Resolve(c, "wolf", Facts());
        Assert.Empty(wolf.Instances("golem.growth"));
        Assert.Contains(wolf.Provenance.Refusals, s => s.StartsWith("grow#0: 'golem.growth' belongs to golem"));
        Assert.True(wolf.Identity);
        var golem = Resolve(c, "golem", Facts(category: "construct", species: "golem"));
        Assert.True(golem["golem.growth@dorsal"]!.Drawn);
        Assert.Empty(golem.Provenance.Refusals);
    }

    [Fact]
    public void APurposeAddWithNoFamilyUsesTheFallbackAndFlagsIt()
    {
        var c = Clean("""
            "frost.growth": { "when": { "element": "frost" }, "strength": "elementShare", "effects": [
              { "layer": "L2", "select": { "purpose": "accretion" }, "param": "presence", "add": 1 },
              { "layer": "L2", "select": { "purpose": "crest" }, "param": "presence", "add": 1 } ] }
            """);
        var golem = Resolve(c, "golem", Facts(category: "construct", species: "golem", tags: new[] { "frost" }));
        var acc = Assert.Single(golem.Instances("crystal.accretion"));
        Assert.True(acc.Fallback && acc.Drawn);
        Assert.Equal("dorsal", acc.Attachments.Single().Host);
        Assert.Contains(golem.Provenance.Fallbacks, s => s.StartsWith("crystal.accretion for purpose accretion"));
        // crest has no family on the golem and no fallback: "no host", nothing drawn, nothing guessed.
        Assert.Contains(golem.Provenance.NoHost, s => s.Contains("purpose 'crest' has no family"));
        Assert.DoesNotContain(golem.Components, x => x.Purpose == "crest");
    }

    [Fact]
    public void AnAmountThatScalesWithPresenceIsMultipliedByIt()
    {
        var c = Clean("""
            "mane.full": { "when": { "permutation": "wolf.dire" }, "effects": [ { "layer": "L2", "select": { "design": "mane.wolf" }, "param": "presence", "add": 1 } ] }
            """);
        var dire = Resolve(c, "wolf", Facts(with: f => f with { Permutation = "wolf.dire" }), "wolf.dire");
        Assert.Equal(2.0, dire["mane"]!.Presence);
        Assert.Equal(26.0, dire["mane"]!.Values["strands"]);
        Assert.Equal(13.0, Resolve(c, "wolf", Facts())["mane"]!.Values["strands"]);
    }
}

/// <summary>
/// Deduplication (VAS 4.3 "Deduplication"; FOLD_IN 3.4 DedupTests): a row contributes at most once per entity, at its
/// LARGEST trigger strength, never the sum. Red on: strengths summed.
/// </summary>
public class DedupTests
{
    [Fact]
    public void ARowFiresOnceAtItsLargestTriggerStrength()
    {
        var c = Clean("""
            "storm": { "when": { "any": [ { "element": "frost" }, { "element": "lightning" } ] }, "strength": "elementShare", "effects": [
              { "layer": "L1", "select": { "design": "mane.wolf" }, "param": "density", "add": 0.2 } ] }
            """);
        // frost is the primary (share 1), lightning a rider (0.5 / 1 x 0.6 = 0.3): the row fires once at 1.
        var r = Resolve(c, "wolf", Facts(tags: new[] { "frost", "lightning" }));
        Assert.Equal(1.2, Value(r, "mane", "density"), 12);
        Assert.Contains(r.Provenance.Fired, s => s.StartsWith("storm") && s.Contains("elementShare 1"));
        // A lightning rider alone under a fire primary: the row fires at the rider's share.
        var rider = Resolve(c, "wolf", Facts(tags: new[] { "fire", "lightning" }));
        Assert.Equal(1.0 + 0.2 * 0.3, Value(rider, "mane", "density"), 12);
    }

    [Fact]
    public void ATagAndItsAliasAreOneTrigger()
    {
        // "frost" and "ice" resolve to one frost: one element in the set, one firing, never two.
        var c = Clean("""
            "frost.mane": { "when": { "element": "frost" }, "strength": "elementShare", "effects": [
              { "layer": "L1", "select": { "design": "mane.wolf" }, "param": "density", "add": 0.2 } ] }
            """);
        var f = Facts(tags: new[] { "frost", "ice", "Frost" });
        Assert.Single(f.Elements.Presentation);
        Assert.Equal(1.2, Value(Resolve(c, "wolf", f), "mane", "density"), 12);
    }
}
