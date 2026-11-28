using Game1.Core.Looks.Modifiers;
using Xunit;
using static Game1.Core.Tests.Modifiers.ModFixture;

namespace Game1.Core.Tests.Modifiers;

/// <summary>
/// Every value explains itself, and every token is classified or listed (VISUAL_ASSET_SYSTEM.md R9, 4.7; FOLD_IN 3.4
/// ProvenanceTests). Red on: a dropped token.
/// </summary>
public class ProvenanceTests
{
    internal const string Rows = """
        "element.frost.accretion": { "when": { "element": "frost" }, "strength": "elementShare", "effects": [
          { "layer": "L2", "select": { "design": "crystal.accretion" }, "param": "presence", "add": 1 } ] },
        "element.frost.mane": { "when": { "element": "frost" }, "strength": "elementShare", "effects": [
          { "layer": "L1", "select": { "purpose": "mane" }, "param": "density", "mul": 1.2 } ] },
        "tier.dense": { "when": { "tier": { "gte": 2 } }, "strength": "tierQ", "effects": [
          { "layer": "L1", "select": { "purpose": "accretion" }, "param": "density", "add": 0.3 } ] },
        "beast.lightning": { "when": { "category": "beast", "element": "lightning" }, "strength": "elementShare", "effects": [
          { "layer": "L1", "select": { "design": "mane.wolf" }, "param": "density", "add": 0.5 } ] }
        """;

    /// <summary>A "Glacier Wolf": category beast, tier 4, tags [wolf, frost, rare, aggressive, glacier], typed by the
    /// adapter as far as it knows (the template noun), classified by the stack for the rest.</summary>
    internal static EntityFacts GlacierWolf() => Facts(tier: 4, tags: new[] { "frost" }, seedKey: "glacier_wolf", with: f => f with
    {
        GradeRung = 2, GradeProgress = 0.5,
        Tokens = new[]
        {
            new TokenClass("wolf", "template", null), new TokenClass("frost", null, null), new TokenClass("rare", null, null),
            new TokenClass("aggressive", null, null), new TokenClass("glacier", null, null),
        },
    });

    [Fact]
    public void TheSentenceOfATypedFixtureEntity()
    {
        var c = Clean(Rows);
        var r = Resolve(c, "wolf", GlacierWolf());
        var expected = new[]
        {
            "template wolf",
            "fired element.frost.accretion [element] elementShare 1 on element:frost",
            "fired element.frost.mane [element] elementShare 1 on element:frost",
            "fired tier.dense [tier] tierQ 1 on tier",
            "presence crystal.accretion@dorsal 0 -> 1",
            "presence crystal.accretion@tip 0 -> 1",
            "presence crystal.accretion@collar 0 -> 1",
            "brought in crystal.accretion by element.frost.accretion on dorsal, tip, collar",
            "token 'wolf' template",
            "token 'frost' element -> element:frost",
            "token 'rare' grade -> grade",
            "token 'aggressive' ignored",
            "token 'glacier' unclassified",
            "moved nothing: 'rare', 'aggressive', 'glacier'",
            "crystal.accretion@dorsal.presence = 1  [base 0 (crystal.accretion); +1 element element.frost.accretion#0 (elementShare 1)]",
            "crystal.accretion@tip.presence = 1  [base 0 (crystal.accretion); +1 element element.frost.accretion#0 (elementShare 1)]",
            "crystal.accretion@collar.presence = 1  [base 0 (crystal.accretion); +1 element element.frost.accretion#0 (elementShare 1)]",
            "belly.colour  [swatch under base h 201.29032 s 0.02857 v 0.54902, hue inherited from frost; -> h 201.29032 s 0.02857 v 0.54902]",
            "eyes.colour  [swatch glow base h 201.29032 s 0.60784 v 1, hue inherited from frost, saturation inherited from frost; -> h 201.29032 s 0.60784 v 1]",
            "mane.density = 1.2  [base 1 (mane.wolf); x1.2 element element.frost.mane#0 (elementShare 1)]",
            "crystal.accretion@dorsal.density = 1.3  [base 1 (crystal.accretion); +0.3 tier tier.dense#0 (tierQ 1)]",
            "crystal.accretion@tip.density = 1.3  [base 1 (crystal.accretion); +0.3 tier tier.dense#0 (tierQ 1)]",
            "crystal.accretion@collar.density = 1.3  [base 1 (crystal.accretion); +0.3 tier tier.dense#0 (tierQ 1)]",
            "depends on families=crystal.accretion@1,horn.swept@1,mane.wolf@1|templates=beast,wolf|combinations=|rows=element.frost.accretion,element.frost.mane,tier.dense",
        };
        Assert.Equal(string.Join("\n", expected), string.Join("\n", r.Provenance.Lines()));
    }

    [Fact]
    public void EveryTokenIsClassifiedOrListed()
    {
        var r = Resolve(Clean(Rows), "wolf", GlacierWolf());
        var input = GlacierWolf().Tokens.Select(t => t.Token).ToList();
        Assert.Equal(input, r.Provenance.Tokens.Select(t => t.Token));
        Assert.All(r.Provenance.Tokens, t => Assert.False(string.IsNullOrEmpty(t.Class)));
        // Every token either moved something (a template noun picked the template; frost fired two rows) or is
        // listed as having moved nothing.
        foreach (var t in r.Provenance.Tokens)
            Assert.True(t.Class == "template" || t.Token == "frost" || r.Provenance.Unused.Contains(t.Token), t.Token);
        // A frost token on a catalog with no frost row moved nothing, and says so.
        var none = Resolve(Clean(""" "tier.dense": { "when": { "tier": { "gte": 2 } }, "strength": "tierQ", "effects": [ { "layer": "L1", "select": { "purpose": "accretion" }, "param": "density", "add": 0.3 } ] } """), "wolf", GlacierWolf());
        Assert.Contains("frost", none.Provenance.Unused);
    }

    [Fact]
    public void NoHostAndRefusalsAreRecorded()
    {
        var c = Clean("""
            "frost.horns": { "when": { "element": "frost" }, "strength": "elementShare", "effects": [
              { "layer": "L1", "select": { "purpose": "horn" }, "param": "length", "mul": 1.1 } ] }
            """);
        // A sword has no horn: the effect reached nothing, and the sentence says so instead of staying silent.
        var r = Resolve(c, "sword", Facts("held", "sword", "sword", tags: new[] { "frost" }));
        Assert.Contains(r.Provenance.NoHost, s => s.StartsWith("frost.horns#0 {purpose:horn} .length"));
        Assert.True(r.Identity);
    }

    [Fact]
    public void TheDependencyIndexInvertsTheRecords()
    {
        var c = Clean(Rows);
        var index = new DependencyIndex();
        index.Add("glacier_wolf", Resolve(c, "wolf", GlacierWolf()).Provenance.Dependencies);
        index.Add("plain_wolf", Resolve(c, "wolf", Facts()).Provenance.Dependencies);
        index.Add("golem", Resolve(c, "golem", Facts(category: "construct", species: "golem", tags: new[] { "frost" })).Provenance.Dependencies);
        Assert.Equal(new[] { "glacier_wolf", "golem" }, index.UsersOf("row:element.frost.accretion"));
        Assert.Equal(new[] { "glacier_wolf", "plain_wolf" }, index.UsersOf("family:mane.wolf@1"));
        Assert.Equal(new[] { "golem" }, index.UsersOf("template:golem"));
    }
}
