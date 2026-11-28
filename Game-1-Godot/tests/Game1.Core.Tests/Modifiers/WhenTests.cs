using Game1.Core.Looks.Modifiers;
using Xunit;
using static Game1.Core.Tests.Modifiers.ModFixture;

namespace Game1.Core.Tests.Modifiers;

/// <summary>
/// The `when` grammar (VISUAL_ASSET_SYSTEM.md 4.11; FOLD_IN 3.4 WhenTests). Red on: a descendant missed (a species
/// row stops reaching a derived template); `has` read after the fold (a component a row brings in starts satisfying
/// `has` and the gate cycles).
/// </summary>
public class WhenTests
{
    private const string DensityAdd = """[ { "layer": "L1", "select": { "design": "mane.wolf" }, "param": "density", "add": 0.5 } ]""";

    private static bool Fires(string when, EntityFacts f, string template = "wolf")
    {
        var c = Clean($$""" "probe": { "when": {{when}}, "effects": {{DensityAdd}} } """);
        return Resolve(c, template, f).Provenance.Fired.Any(s => s.StartsWith("probe "));
    }

    [Fact]
    public void ASpeciesKeyMatchesItsDescendantsUnlessExact()
    {
        // The wolf derives from beast: a beast row reaches it, the exact form does not.
        Assert.True(Fires("""{ "species": "beast" }""", Facts()));
        Assert.False(Fires("""{ "species": { "exact": "beast" } }""", Facts()));
        Assert.True(Fires("""{ "species": { "exact": "wolf" } }""", Facts()));
        Assert.True(Fires("""{ "type": ["sword", "beast"] }""", Facts()));
    }

    [Fact]
    public void AllAnyAndNotCombine()
    {
        var f = Facts(tier: 3, tags: new[] { "frost" });
        Assert.True(Fires("""{ "all": [ { "category": "beast" }, { "element": "frost" } ] }""", f));
        Assert.False(Fires("""{ "all": [ { "category": "beast" }, { "element": "fire" } ] }""", f));
        Assert.True(Fires("""{ "any": [ { "category": "insect" }, { "element": "ice" } ] }""", f)); // ice is frost
        Assert.False(Fires("""{ "not": { "element": "frost" } }""", f));
        Assert.True(Fires("""{ "category": "beast", "not": { "role": "villager" } }""", f)); // a bare object is all
    }

    [Fact]
    public void TierAndGradeCompare()
    {
        var f = Facts(tier: 3, with: x => x with { GradeRung = 2, GradeProgress = 0.5 });
        Assert.True(Fires("""{ "tier": { "gte": 3 } }""", f));
        Assert.False(Fires("""{ "tier": { "gt": 3 } }""", f));
        Assert.True(Fires("""{ "tier": { "gte": 2, "lt": 4 } }""", f));
        Assert.True(Fires("""{ "tier": 3 }""", f));
        Assert.True(Fires("""{ "grade": { "lte": 2 } }""", f));
        Assert.False(Fires("""{ "grade": { "eq": 3 } }""", f));
        Assert.False(Fires("""{ "tier": 1 }""", Facts(tier: null)));
    }

    [Fact]
    public void HasReadsTheDeclaredComponentsBeforeTheFold()
    {
        // The wolf declares its horn at presence 0. Row "a" brings the horn up; row "b" is gated on `has` a horn.
        // `has` reads base presence, so "b" does not fire even though the fold draws the horn: no cycle is possible.
        var c = Clean("""
            "a.horn": { "when": { "category": "beast" }, "effects": [ { "layer": "L2", "select": { "design": "horn.swept" }, "param": "presence", "add": 1 } ] },
            "b.horned": { "when": { "has": { "purpose": "horn" } }, "effects": [ { "layer": "L1", "select": { "design": "mane.wolf" }, "param": "density", "add": 0.5 } ] },
            "c.maned": { "when": { "has": { "purpose": "mane" } }, "effects": [ { "layer": "L1", "select": { "design": "mane.wolf" }, "param": "density", "add": 0.25 } ] }
            """);
        var r = Resolve(c, "wolf", Facts());
        Assert.True(r["horn"]!.Drawn);
        Assert.Equal(1.25, Value(r, "mane", "density"), 12);
        Assert.DoesNotContain(r.Provenance.Fired, s => s.StartsWith("b.horned"));
    }

    [Fact]
    public void ACompoundRowIsSortedAtItsLatestScopeAndLimitedToTheIntersection()
    {
        var c = Clean("""
            "pair": { "when": { "category": "beast", "element": "frost" }, "strength": "elementShare", "effects": [
              { "layer": "L1", "select": { "design": "mane.wolf" }, "param": "density", "add": 0.1 } ] }
            """);
        var row = c.Rows["pair"];
        Assert.True(row.IsCompound);
        Assert.Equal(Scope.Element, row.SortScope);
        Assert.Equal("compound(categoryxelement)", row.ScopeText);
        // Category alone may move bulk? No (VAS 4.6). Element may. Their pair may not: the intersection.
        var refused = Catalog("""
            "pair.bulk": { "when": { "category": "beast", "element": "frost" }, "strength": "elementShare", "effects": [
              { "layer": "L1", "select": { "design": "mane.wolf" }, "param": "girth", "mul": 1.1 } ] },
            "elem.bulk": { "when": { "element": "frost" }, "strength": "elementShare", "effects": [
              { "layer": "L1", "select": { "design": "mane.wolf" }, "param": "girth", "mul": 1.1 } ] }
            """);
        Assert.Contains("may not modify bulk", Refused(refused, "pair.bulk").Message);
        Assert.True(refused.Rows.ContainsKey("elem.bulk"));
    }

    [Fact]
    public void AnUnknownFactKeyIsALoadError()
    {
        var c = Catalog(""" "bad": { "when": { "colour": "red" }, "effects": [ { "layer": "L1", "select": { "design": "mane.wolf" }, "param": "density", "add": 1 } ] } """);
        Assert.Contains("unknown fact key 'colour'", Refused(c, "bad").Message);
    }
}

/// <summary>
/// Supersession (VAS 4.12, 4.5 item 1; FOLD_IN 3.4 SupersedeTests). Red on: a veto used in place of supersession (the
/// superseded row's component, brought in by a third row as well, would vanish for every contributor).
/// </summary>
public class SupersedeTests
{
    private const string Rows = """
        "element.frost.accretion": { "when": { "element": "frost" }, "strength": "elementShare", "effects": [
          { "layer": "L2", "select": { "design": "crystal.accretion" }, "param": "presence", "add": 1 } ] },
        "beast.frost.mane": { "when": { "element": "frost", "category": "beast", "has": { "purpose": "mane" } },
          "strength": "elementShare", "supersedes": ["element.frost.accretion"], "effects": [
          { "layer": "L2", "select": { "design": "rime.tips" }, "param": "presence", "add": 1 } ] }
        """;

    [Fact]
    public void ASupersedingRowRemovesTheNamedRowOnlyForTheEntitiesItMatches()
    {
        var c = Clean(Rows);
        // A frost wolf has a mane: the pair replaces the accretion with rime on the mane's tips.
        var wolf = Resolve(c, "wolf", Facts(tags: new[] { "frost" }));
        Assert.Empty(wolf.Instances("crystal.accretion"));
        Assert.True(wolf["rime.tips@tip"]!.Drawn);
        Assert.Contains("element.frost.accretion superseded by beast.frost.mane", wolf.Provenance.Superseded);
        // A frost golem has no mane: the pair does not match it, so the accretion stands for it.
        var golem = Resolve(c, "golem", Facts(category: "construct", species: "golem", tags: new[] { "frost" }));
        Assert.True(golem["crystal.accretion@dorsal"]!.Drawn);
        Assert.Empty(golem.Instances("rime.tips"));
        Assert.Empty(golem.Provenance.Superseded);
    }

    [Fact]
    public void AComponentBroughtByAThirdRowStays()
    {
        // Supersession removes ROWS, never components: a third row that also brings the accretion still brings it.
        var c = Clean(Rows + """
            , "ability.frostbite": { "when": { "ability": "frostbite" }, "effects": [
              { "layer": "L2", "select": { "design": "crystal.accretion" }, "param": "presence", "add": 1 } ] }
            """);
        var wolf = Resolve(c, "wolf", Facts(tags: new[] { "frost" }, with: f => f with { Abilities = new[] { "frostbite" } }));
        Assert.Equal(3, wolf.Instances("crystal.accretion").Count);
        Assert.All(wolf.Instances("crystal.accretion"), a => Assert.True(a.Drawn && a.Presence == 1.0));
        Assert.True(wolf["rime.tips@tip"]!.Drawn);
    }

    [Fact]
    public void ACycleOrAnUnknownRowIsALoadError()
    {
        var c = Catalog("""
            "a": { "supersedes": ["b"], "effects": [ { "layer": "L1", "select": { "design": "mane.wolf" }, "param": "density", "add": 1 } ] },
            "b": { "supersedes": ["a"], "effects": [ { "layer": "L1", "select": { "design": "mane.wolf" }, "param": "density", "add": 1 } ] },
            "c": { "supersedes": ["nowhere"], "effects": [ { "layer": "L1", "select": { "design": "mane.wolf" }, "param": "density", "add": 1 } ] },
            "d": { "effects": [ { "layer": "L1", "select": { "design": "mane.wolf" }, "param": "density", "add": 1 } ] }
            """);
        Assert.Contains("cycle", Refused(c, "a").Message);
        Assert.Contains("cycle", Refused(c, "b").Message);
        Assert.Contains("unknown row 'nowhere'", Refused(c, "c").Message);
        Assert.True(c.Rows.ContainsKey("d"));
    }
}
