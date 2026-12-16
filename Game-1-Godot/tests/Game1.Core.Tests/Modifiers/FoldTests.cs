using Game1.Core.Looks;
using Game1.Core.Looks.Modifiers;
using Xunit;
using static Game1.Core.Tests.Modifiers.ModFixture;

namespace Game1.Core.Tests.Modifiers;

/// <summary>
/// The formula (VISUAL_ASSET_SYSTEM.md 4.3; FOLD_IN 3.4 FoldTests). Red on: the canonical sort removed (shuffled row
/// lists stop giving equal bits); a clamp per row (an excursion past the range is lost); linear hue (a toward across
/// 0 degrees goes the long way); bounds before the multipliers (the villager cap applied to the unmuted value); one
/// pooled stage (the creature palette and the stage order stop matching).
/// </summary>
public class FoldTests
{
    private static ModifierRow Row(string id, Scope scope = Scope.Global) =>
        new() { Id = id, Scopes = new[] { scope } };

    private static Contribution C(string id, OpKind op, double operand, double s = 1, double f = 0, int index = 0) =>
        new(Row(id), new Effect { Index = index, Op = op, Factor = f }, s, op, operand, "");

    [Fact]
    public void ShuffledRowListsGiveEqualBits()
    {
        // 1e16 + 1 rounds back to 1e16, so the sum of these three depends on the order it is taken in: the canonical
        // sort (scope, row ID, effect index) is the only thing that makes the bits order-free.
        var cs = new[] { C("a", OpKind.Add, 1e16), C("b", OpKind.Add, 1), C("c", OpKind.Add, -1e16), C("d", OpKind.Add, 0.1), C("e", OpKind.Add, 0.2) };
        var expected = Fold.Stage(0, cs, false, 0.75).Output;
        var perms = new[] { new[] { 0, 2, 1, 3, 4 }, new[] { 4, 3, 2, 1, 0 }, new[] { 2, 0, 4, 1, 3 }, new[] { 1, 2, 0, 4, 3 } };
        foreach (var p in perms)
            Assert.Equal(BitConverter.DoubleToInt64Bits(expected), BitConverter.DoubleToInt64Bits(Fold.Stage(0, p.Select(i => cs[i]), false, 0.75).Output));
        // And scope order outranks row ID: a domain row named "a" sorts after a global row named "z".
        var scoped = new[] { new Contribution(Row("a", Scope.Domain), new Effect { Op = OpKind.Add }, 1, OpKind.Add, -1e16, ""),
                             new Contribution(Row("z", Scope.Global), new Effect { Op = OpKind.Add }, 1, OpKind.Add, 1e16, ""),
                             new Contribution(Row("m", Scope.Tier), new Effect { Op = OpKind.Add }, 1, OpKind.Add, 1, "") };
        Assert.Equal(1.0, Fold.Stage(0, scoped, false, 0.75).Output);
    }

    [Fact]
    public void AddsAndTowardAreTakenAgainstTheStageInput()
    {
        // b = 1, add +1, toward 3 at f 0.5: pre = 1 + 1 + 0.5 (3 - 1) = 3. A running value would give 2 + 0.5 (3 - 2) = 2.5.
        var r = Fold.Stage(1, new[] { C("a", OpKind.Add, 1), C("b", OpKind.Toward, 3, f: 0.5) }, false, 0.75);
        Assert.Equal(3.0, r.Output, 12);
        // Strength scales each: s = 0.5 halves the add and the toward weight.
        var h = Fold.Stage(1, new[] { C("a", OpKind.Add, 1, s: 0.5), C("b", OpKind.Toward, 3, s: 0.5, f: 0.5) }, false, 0.75);
        Assert.Equal(1 + 0.5 + 0.25 * 2, h.Output, 12);
    }

    [Fact]
    public void TowardIsScaledToTowardMax()
    {
        // Two towards of weight 0.5 sum to 1, a full replacement; towardMax 0.75 scales the sum to 0.75 and says so.
        var r = Fold.Stage(0, new[] { C("a", OpKind.Toward, 2, f: 0.5), C("b", OpKind.Toward, 2, f: 0.5) }, false, 0.75);
        Assert.Equal(1.5, r.Output, 12);
        Assert.Contains(r.Notices, n => n.Contains("towardMax"));
    }

    [Fact]
    public void BoundsApplyAfterTheMultipliersAndCommute()
    {
        // The villager mute: 0.8 x 0.55 = 0.44 sits under the 0.45 cap, so the cap moves nothing. Bounds first would
        // give min(0.8, 0.45) x 0.55 = 0.2475.
        var cs = new[] { C("mute", OpKind.Mul, 0.55), C("mute.cap", OpKind.Cap, 0.45) };
        Assert.Equal(0.44, Fold.Stage(0.8, cs, false, 0.75).Output, 12);
        Assert.Equal(0.45, Fold.Stage(1.0, cs, false, 0.75).Output, 12);
        // Floor and cap commute (max and min, either order), and a cap that crosses a floor wins, with a notice.
        var crossing = new[] { C("f", OpKind.Floor, 0.5), C("c", OpKind.Cap, 0.45) };
        var a = Fold.Stage(0.2, crossing, false, 0.75);
        var b = Fold.Stage(0.2, crossing.Reverse(), false, 0.75);
        Assert.Equal(0.45, a.Output, 12);
        Assert.Equal(a.Output, b.Output);
        Assert.Contains(a.Notices, n => n.Contains("crossed floor"));
        // A bound at strength 0 bounds nothing.
        Assert.Equal(0.2, Fold.Stage(0.2, new[] { C("f", OpKind.Floor, 0.5, s: 0) }, false, 0.75).Output, 12);
    }

    [Fact]
    public void OneClampAtTheEnd()
    {
        // torso.emission, base 0 in [0, 1]: +1.2 then -0.5. One clamp at the end gives 0.7; a clamp per row would cut
        // the first add to 1 and give 0.5.
        var c = Clean("""
            "glow.up": { "when": { "domain": "creature" }, "effects": [ { "layer": "L2", "select": { "role": "Torso" }, "param": "emission", "add": 1.2 } ] },
            "glow.down": { "when": { "category": "beast" }, "effects": [ { "layer": "L2", "select": { "role": "Torso" }, "param": "emission", "add": -0.5 } ] }
            """);
        var r = Resolve(c, "wolf", Facts());
        Assert.Equal(0.7, Value(r, "torso", "emission"), 12);
        // And a value that ends outside its range is clamped once, and provenance says from where.
        var over = Clean("""
            "glow.up": { "when": { "domain": "creature" }, "effects": [ { "layer": "L2", "select": { "role": "Torso" }, "param": "emission", "add": 1.4 } ] }
            """);
        var r2 = Resolve(over, "wolf", Facts());
        Assert.Equal(1.0, Value(r2, "torso", "emission"));
        Assert.Contains(r2.Provenance.Notices, n => n.Contains("clamped from 1.4"));
    }

    [Fact]
    public void HueIsCircularWithThePlus180Rule()
    {
        // 350 toward 10 at f 0.5 goes +10 across 0 and wraps to 0; linear hue would give 180.
        Assert.Equal(0.0, Fold.Stage(350, new[] { C("a", OpKind.Toward, 10, f: 0.5) }, true, 0.75).Output, 9);
        // Exactly 180 degrees resolves to +180 in both directions.
        Assert.Equal(180.0, Fold.Arc(0, 180));
        Assert.Equal(180.0, Fold.Arc(180, 0));
        Assert.Equal(100.0, Fold.Stage(10, new[] { C("a", OpKind.Toward, 190, f: 0.5) }, true, 0.75).Output, 9);
        Assert.Equal(280.0, Fold.Stage(190, new[] { C("a", OpKind.Toward, 10, f: 0.5) }, true, 0.75).Output, 9);
        // An add past 360 wraps instead of clamping.
        Assert.Equal(20.0, Fold.Stage(350, new[] { C("a", OpKind.Add, 30) }, true, 0.75).Output, 9);
    }

    [Fact]
    public void FireAndFrostAtEqualShareGiveADefinedHue()
    {
        // Each toward is taken against the stage input on its own and summed: never a degenerate mean of two
        // near-opposite targets, and the same bits whichever element is listed first.
        const double b = 120, fire = 28.8, frost = 200.7;
        var expected = b + 0.35 * Fold.Arc(b, fire) + 0.35 * Fold.Arc(b, frost);
        var one = Fold.Stage(b, new[] { C("element.fire", OpKind.Toward, fire, f: 0.35), C("element.frost", OpKind.Toward, frost, f: 0.35) }, true, 0.75);
        var two = Fold.Stage(b, new[] { C("element.frost", OpKind.Toward, frost, f: 0.35), C("element.fire", OpKind.Toward, fire, f: 0.35) }, true, 0.75);
        Assert.Equal(Fold.Wrap(expected), one.Output, 9);
        Assert.Equal(BitConverter.DoubleToInt64Bits(one.Output), BitConverter.DoubleToInt64Bits(two.Output));
    }

    [Fact]
    public void CountsRoundAfterTheClamp()
    {
        // horn.ram ridges is a count (base 6): +0.5 rounds to 7 (floor(v + 0.5)), +0.49 stays 6.
        foreach (var (add, want) in new[] { (0.5, 7.0), (0.49, 6.0), (20.0, 14.0) })
        {
            var c = Clean($$"""
                "ridges": { "when": { "species": "golem" }, "effects": [ { "layer": "L1", "select": { "design": "horn.ram" }, "param": "ridges", "add": {{add.ToString(System.Globalization.CultureInfo.InvariantCulture)}} } ] }
                """);
            Assert.Equal(want, Value(Resolve(c, "golem", Facts(species: "golem")), "horn", "ridges"));
        }
    }

    [Fact]
    public void StagesFoldInTheirFixedOrder()
    {
        // Saturation 0.6: element stage x0.5, role stage +0.1. Staged: 0.6 x 0.5 + 0.1 = 0.4; one pooled stage would
        // give (0.6 + 0.1) x 0.5 = 0.35. The rows are listed role first: the schema's order wins, never the file's.
        var c = Clean("""
            "r.role": { "when": { "role": "villager" }, "effects": [ { "layer": "L3", "select": { "swatch": "body" }, "param": "saturation", "stage": "role", "add": 0.1 } ] },
            "r.elem": { "when": { "domain": "creature" }, "effects": [ { "layer": "L3", "select": { "swatch": "body" }, "param": "saturation", "stage": "element", "mul": 0.5 } ] }
            """);
        var tpl = new Dictionary<string, TemplateDecl>
        {
            ["t"] = new() { Id = "t", Components = new[] { new ComponentDecl { Name = "coat", Swatch = "body", SwatchClass = "saturated",
                Colour = new SwatchDecl(1.0, 0.4, 0.4, false, false, new[] { "material", "element", "role" }) } } },
        };
        var (set, _) = ComponentSet.Build("t", null, tpl, c);
        var r = Stack.Resolve(Facts(with: f => f with { Role = "villager" }), set, c);
        Assert.Equal(0.4, r["coat"]!.Colour!.S, 12);
    }

    [Theory]
    [InlineData("#c8a08c")] // HSV saturation 0.3
    [InlineData("#c86464")] // 0.5
    [InlineData("#c81414")] // 0.9
    [InlineData("#ff0000")] // 1.0: muted to exactly the cap, which prints a hair above it: the encode step-down
    [InlineData("#3a7bd5")]
    public void ReproducesRoleTintsMute(string hex)
    {
        // RoleTints.Mute is min(S x 0.55, 0.45) in HSV, then the 8-bit print stepping saturation down until the printed
        // colour keeps the cap. In the stack: a role-stage x0.55, a cap at the role's declared bound, the encode stage.
        var c = Clean("""
            "role.villager.mute": { "when": { "role": "villager" }, "effects": [
              { "layer": "L3", "select": { "swatch": "body" }, "param": "saturation", "stage": "role", "mul": 0.55 },
              { "layer": "L3", "select": { "swatch": "body" }, "param": "saturation", "stage": "role", "cap": { "bound": "villager.saturation" } } ] }
            """);
        var tpl = new Dictionary<string, TemplateDecl>
        {
            ["t"] = new() { Id = "t", Components = new[] { new ComponentDecl { Name = "coat", Swatch = "body", SwatchClass = "saturated",
                Colour = Swatch(hex, stages: new[] { "material", "role", "encode" }) } } },
        };
        var (set, errors) = ComponentSet.Build("t", null, tpl, c);
        Assert.Empty(errors);
        var r = Stack.Resolve(Facts(with: f => f with { Role = "villager" }), set, c);
        Assert.Equal(RoleTints.Mute(hex, new MutedRule(0.55, 0.45, 0)), r["coat"]!.Colour!.Hex);
        // A non-villager is untouched and prints its own hex: identity.
        var plain = Stack.Resolve(Facts(), set, c);
        Assert.Equal(hex.ToUpperInvariant(), plain["coat"]!.Colour!.Hex);
        Assert.True(plain.Identity);
    }

    /// <summary>
    /// The creature palette pass of BodyResolver (scripts/body/BodyResolver.cs, spec 4.3, derived routes): the element
    /// lean (a saturated swatch rotates 35% of the shortest arc toward the element hue; a near-grey swatch TAKES the
    /// element hue; both get the floor max(S, 0.5 S_element); an emissive swatch takes the element's hue and
    /// saturation), then the colour word's 0.5 sRGB lerp on the body swatch, then one hue jitter per body,
    /// StableSeed(EnemyId + ":hue").Range(-8, 8) degrees, skipped on emissive swatches. The reference below is an
    /// inline copy of that code in single precision, operand order kept; the jitter draws through Seed, which
    /// SeedTests pins to StableSeed bit for bit.
    /// </summary>
    [Fact]
    public void ReproducesTheCreaturePalettePass()
    {
        var c = Clean("""
            "element.frost.lean": { "when": { "element": "frost" }, "strength": "elementShare", "effects": [
              { "layer": "L3", "select": { "swatchClass": "saturated" }, "param": "hue", "stage": "element", "toward": { "to": "element.hue", "f": 0.35 } },
              { "layer": "L3", "select": { "swatchClass": ["neutral", "saturated"] }, "param": "saturation", "stage": "element", "floor": { "to": "element.saturation", "scale": 0.5 } } ] },
            "material.colourWord": { "when": { "domain": "creature" }, "effects": [
              { "layer": "L3", "select": { "swatch": "body" }, "param": "rgb", "stage": "word", "toward": { "to": "word.rgb", "f": 0.5 } } ] },
            "seed.hue": { "when": { "domain": "creature" }, "effects": [
              { "layer": "L3", "select": { "swatchClass": ["neutral", "saturated"] }, "param": "hue", "stage": "seed", "add": { "seed": "hue", "range": [-8, 8] } } ] }
            """);
        const string enemy = "frost_wolf_fixture";
        var copper = (R: 0xb8 / 255.0, G: 0x73 / 255.0, B: 0x33 / 255.0);
        var f = Facts(tags: new[] { "frost" }, seedKey: enemy, with: x => x with
        {
            Refs = new Dictionary<string, (double, double, double)> { ["word"] = copper },
        });
        var r = Resolve(c, "wolf", f);

        // The reference, in floats.
        var frost = (R: 100 / 255f, G: 200 / 255f, B: 255 / 255f);
        var (he, se, _) = ToHsvF(frost.R, frost.G, frost.B);
        var jitter = new Seed(enemy + ":hue").Range(-8f, 8f) / 360f;
        (float R, float G, float B) Ref(string hex, string cls, bool body)
        {
            var (r0, g0, b0) = (Convert.ToInt32(hex.Substring(1, 2), 16) / 255f, Convert.ToInt32(hex.Substring(3, 2), 16) / 255f, Convert.ToInt32(hex.Substring(5, 2), 16) / 255f);
            var (h, sat, v) = ToHsvF(r0, g0, b0);
            (float R, float G, float B) col;
            if (cls == "emissive") col = FromHsvF(he, se, v);
            else if (cls == "neutral") col = FromHsvF(he, Math.Max(sat, 0.5f * se), v);
            else
            {
                var diff = he - h;
                diff -= MathF.Round(diff);
                col = FromHsvF(h + 0.35f * diff, Math.Max(sat, 0.5f * se), v);
            }
            if (body) col = (col.R + ((float)copper.R - col.R) * 0.5f, col.G + ((float)copper.G - col.G) * 0.5f, col.B + ((float)copper.B - col.B) * 0.5f);
            if (cls == "emissive") return col;
            var (h2, s2, v2) = ToHsvF(col.R, col.G, col.B);
            return FromHsvF(h2 + jitter, s2, v2);
        }

        foreach (var (name, hex, cls, body) in new[] { ("coat", "#8a5a3c", "saturated", true), ("belly", "#8c8a88", "neutral", false), ("eyes", "#ffcc66", "emissive", false) })
        {
            var want = Ref(hex, cls, body);
            var got = r[name]!.Colour!;
            Assert.True(Math.Abs(got.R - want.R) < 2e-5 && Math.Abs(got.G - want.G) < 2e-5 && Math.Abs(got.B - want.B) < 2e-5,
                $"{name}: stack ({got.R}, {got.G}, {got.B}) vs BodyResolver ({want.R}, {want.G}, {want.B})");
        }
    }

    private static (float H, float S, float V) ToHsvF(float r, float g, float b)
    {
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var d = max - min;
        var s = max <= 0f ? 0f : d / max;
        float h = 0f;
        if (d > 0f)
        {
            if (max == r) h = (g - b) / d / 6f;
            else if (max == g) h = (2f + (b - r) / d) / 6f;
            else h = (4f + (r - g) / d) / 6f;
            h -= MathF.Floor(h);
        }
        return (h, s, max);
    }

    private static (float R, float G, float B) FromHsvF(float h, float s, float v)
    {
        h -= MathF.Floor(h);
        s = Math.Clamp(s, 0f, 1f);
        v = Math.Clamp(v, 0f, 1f);
        var h6 = h * 6f;
        var i = (int)MathF.Floor(h6) % 6;
        var f = h6 - MathF.Floor(h6);
        var p = v * (1f - s);
        var q = v * (1f - s * f);
        var t = v * (1f - s * (1f - f));
        return i switch { 0 => (v, t, p), 1 => (q, v, p), 2 => (p, v, t), 3 => (p, q, v), 4 => (t, p, v), _ => (v, p, q) };
    }
}
