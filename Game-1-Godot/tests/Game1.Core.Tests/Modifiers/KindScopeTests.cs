using Game1.Core.Looks.Modifiers;
using Xunit;
using static Game1.Core.Tests.Modifiers.ModFixture;

namespace Game1.Core.Tests.Modifiers;

/// <summary>
/// What may modify what (VISUAL_ASSET_SYSTEM.md 4.6; FOLD_IN 3.4 KindScopeTests): the owner's standing rules enforced
/// by structure. Red on: the kind check removed.
/// </summary>
public class KindScopeTests
{
    private static string Row(string id, string when, string select, string param, string op) =>
        $$""" "{{id}}": { "when": {{when}}, "effects": [ { "layer": "L1", "select": {{select}}, "param": "{{param}}", {{op}} } ] } """;

    [Fact]
    public void TierOnBulkIsALoadError()
    {
        // "Tier is quality, not bulk": a tier row may sharpen, densify and polish, never thicken.
        var c = Catalog(Row("tier.girth", """{ "tier": { "gte": 2 } }""", """{ "design": "mane.wolf" }""", "girth", "\"mul\": 1.1"));
        Assert.Contains("tier may not modify bulk", Refused(c, "tier.girth").Message);
        // tierQ strength on the same bulk parameter is still a tier row by its key... and a law alone makes no scope:
        // a global tierQ row on bulk is refused as global, which may not touch bulk either.
        var g = Catalog(""" "q.girth": { "strength": "tierQ", "effects": [ { "layer": "L1", "select": { "design": "mane.wolf" }, "param": "girth", "mul": 1.1 } ] } """);
        Assert.Contains("may not modify bulk", Refused(g, "q.girth").Message);
    }

    [Fact]
    public void GradeOrRoleOnShapeBulkOrStructureIsALoadError()
    {
        var c = Catalog(
            Row("grade.shape", """{ "grade": { "gte": 3 } }""", """{ "design": "horn.swept" }""", "length", "\"mul\": 1.1") + "," +
            Row("role.bulk", """{ "role": "villager" }""", """{ "design": "mane.wolf" }""", "girth", "\"mul\": 0.9") + "," +
            Row("role.structure", """{ "role": "villager" }""", """{ "design": "horn.swept" }""", "presence", "\"mul\": 0") + "," +
            Row("grade.structure", """{ "grade": 4 }""", """{ "design": "guard.quillon" }""", "presence", "\"add\": 1"));
        Assert.Contains("grade may not modify shape", Refused(c, "grade.shape").Message);
        Assert.Contains("may not modify bulk", Refused(c, "role.bulk").Message);
        Assert.Contains("role may not modify structure", Refused(c, "role.structure").Message);
        Assert.Contains("grade may not modify structure", Refused(c, "grade.structure").Message);
    }

    [Fact]
    public void AGradeRowOnFlairLoads()
    {
        // The glint from rung 3 (and the villager's flair x0) act here, on close-rung decoration.
        var c = Clean(Row("grade.glint", """{ "grade": { "gte": 3 } }""", """{ "design": "glint.edge" }""", "presence", "\"add\": 1") + "," +
                      Row("grade.glint.strength", """{ "grade": { "gte": 3 } }""", """{ "design": "glint.edge" }""", "strength", "\"mul\": 1.4") + "," +
                      Row("role.flair", """{ "role": "villager" }""", """{ "design": "glint.edge" }""", "presence", "\"mul\": 0"));
        var r = Resolve(c, "sword", Facts("held", "sword", "sword", with: f => f with { GradeRung = 3, GradeProgress = 0.75 }));
        Assert.True(r["glint"]!.Drawn);
        Assert.Equal(0.7, r["glint"]!.Values["strength"], 12);
        var villager = Resolve(c, "sword", Facts("held", "sword", "sword", with: f => f with { GradeRung = 3, Role = "villager" }));
        Assert.False(villager["glint"]!.Drawn);
    }

    [Fact]
    public void AnyPresentationRowOnHitBearingIsALoadError()
    {
        // Hit numbers derive from the template and the build (R13): element, material, tier, grade, role, descriptor,
        // status and state may not move stature. The build may.
        foreach (var (id, when) in new[] { ("e", """{ "element": "frost" }"""), ("m", """{ "material": "iron" }"""), ("t", """{ "tier": 4 }"""),
                                           ("d", """{ "descriptor": "broad" }"""), ("s", """{ "status": "burn" }""") })
        {
            var c = Catalog(Row(id, when, """{ "role": "Torso" }""", "stature", "\"mul\": 1.05"));
            Assert.Contains("hit-bearing", Refused(c, id).Message);
        }
        Clean(Row("b", """{ "build": "broad" }""", """{ "role": "Torso" }""", "stature", "\"mul\": 1.05"));
        // Armor weight shares the build's scope (it may move bulk), but it is not the body's build: a heavy outfit
        // never changes what a strike reaches, alone or beside a build key.
        foreach (var (id, when) in new[] { ("w", """{ "weight": "heavy" }"""), ("bw", """{ "build": "broad", "weight": "heavy" }""") })
            Assert.Contains("armor weight may not modify a hit-bearing parameter", Refused(Catalog(Row(id, when, """{ "role": "Torso" }""", "stature", "\"mul\": 1.05")), id).Message);
        Clean(Row("wb", """{ "weight": "heavy" }""", """{ "role": "Torso" }""", "girth", "\"mul\": 1.05"));
    }

    [Fact]
    public void TierOnTheStructureOfAFarNonRungComponentIsRefused()
    {
        // The wolf's horn reads far and is not a rung: a tier ladder may not draw it (refused per component, in the
        // fold, because only the template knows `rung`). The sword's quillon IS a rung: the same law draws it.
        var c = Clean(Row("ladder.horn", """{ "tier": { "gte": 3 } }""", """{ "design": "horn.swept" }""", "presence", "\"add\": 1") + "," +
                      Row("ladder.quillon", """{ "tier": { "gte": 3 } }""", """{ "design": "guard.quillon" }""", "presence", "\"add\": 2"));
        var wolf = Resolve(c, "wolf", Facts(tier: 4));
        Assert.False(wolf["horn"]!.Drawn);
        Assert.Contains(wolf.Provenance.Refusals, s => s.StartsWith("ladder.horn#0 on horn") && s.Contains("not a rung"));
        Assert.True(Resolve(c, "sword", Facts("held", "sword", "sword", tier: 4))["quillon"]!.Drawn);
    }

    [Fact]
    public void ADescriptorMovesBulkOnlyThroughAPhysiqueWord()
    {
        var c = Catalog(Row("lean", """{ "descriptor": "lean" }""", """{ "design": "mane.wolf" }""", "girth", "\"mul\": 0.9") + "," +
                        Row("broad", """{ "descriptor": "broad" }""", """{ "design": "mane.wolf" }""", "girth", "\"mul\": 1.2"));
        Assert.Contains("physique", Refused(c, "lean").Message);
        Assert.True(c.Rows.ContainsKey("broad"));
    }

    [Fact]
    public void RuntimeScopesReachOnlyEmissionOverlayAndPose()
    {
        var c = Catalog(Row("burn.colour", """{ "status": "burn" }""", """{ "swatch": "body" }""", "hue", "\"stage\": \"element\", \"add\": 10") + "," +
                        Row("burn.shape", """{ "status": "burn" }""", """{ "design": "horn.swept" }""", "length", "\"mul\": 1.1") + "," +
                        Row("burn.glow", """{ "status": "burn" }""", """{ "role": "Torso" }""", "emission", "\"add\": 0.3") + "," +
                        Row("stun.droop", """{ "status": "stun" }""", """{ "role": "Torso" }""", "droop", "\"add\": 0.2"));
        Assert.Contains("runtime", Refused(c, "burn.colour").Message);
        Assert.Contains("runtime", Refused(c, "burn.shape").Message);
        Assert.True(c.Rows.ContainsKey("burn.glow"));
        Assert.True(c.Rows.ContainsKey("stun.droop"));
    }

    [Fact]
    public void TheSeedTouchesShapeOnlyInsideItsJitterRange()
    {
        var c = Catalog(Row("seed.length", """{ "domain": "creature" }""", """{ "design": "horn.swept" }""", "length", "\"add\": { \"seed\": \"len\", \"range\": [-0.1, 0.1] }"));
        Assert.Contains("jitter range", Refused(c, "seed.length").Message);
        Assert.Equal(Scope.Seed, Clean(Row("seed.hue", """{ "domain": "creature" }""", """{ "swatch": "body" }""", "hue",
            "\"stage\": \"seed\", \"add\": { \"seed\": \"hue\", \"range\": [-8, 8] }")).Rows["seed.hue"].SortScope);
    }
}
