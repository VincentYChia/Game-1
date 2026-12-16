using Game1.Core.Data;
using Game1.Core.Looks.Modifiers;
using Xunit;
using static Game1.Core.Tests.Modifiers.ModFixture;

namespace Game1.Core.Tests.Modifiers;

/// <summary>
/// The element set (VISUAL_ASSET_SYSTEM.md 4.2; VisualRows.ResolveSet; FOLD_IN 3.4 ElementSetTests), on the SHIPPED
/// visual-rows.json: its ranks, aliases, classes and precedence are the inputs. Red on: argmax restored (riders
/// dropped); tag order deciding a tie.
/// </summary>
public class ElementSetTests
{
    private static ElementSet Set(params string[] tags) => Rows.ResolveSet(tags, 0.6, 0.15);

    [Fact]
    public void SharesComeFromRanks()
    {
        // fire (rank 1) is the primary at 1; lightning (rank 0.5) rides at 0.5 / 1 x 0.6 = 0.3, never dropped.
        var s = Set("fire", "lightning");
        Assert.Equal(new[] { "fire", "lightning" }, s.Presentation.Select(e => e.Key));
        Assert.Equal(1.0, s.Presentation[0].Share);
        Assert.True(s.Presentation[0].Primary);
        Assert.Equal(0.3, s.Presentation[1].Share, 12);
        // A rider listed first is still a rider: rank decides, not position.
        Assert.Equal("fire", Set("lightning", "fire").Primary!.Key);
    }

    [Fact]
    public void EqualRanksAreBrokenByTheDeclaredPrecedenceNeverByTagOrder()
    {
        // fire and frost are both rank 1. visual-rows.json precedence lists fire first, so fire is primary in both
        // tag orders, and the two sets are bit-equal.
        var a = Set("frost", "fire");
        var b = Set("fire", "frost");
        Assert.Equal("fire", a.Primary!.Key);
        Assert.Equal(a.Presentation.Select(e => (e.Key, BitConverter.DoubleToInt64Bits(e.Share))),
                     b.Presentation.Select(e => (e.Key, BitConverter.DoubleToInt64Bits(e.Share))));
        Assert.True(Rows.Precedence.ToList().IndexOf("fire") < Rows.Precedence.ToList().IndexOf("frost"));
        Assert.Empty(a.Notices);
    }

    [Fact]
    public void TheRiderFactorKeepsAnEqualRankRiderBelowThePrimary()
    {
        var s = Set("fire", "frost");
        Assert.Equal(0.6, s.Find("frost")!.Share, 12);
        Assert.Throws<ArgumentOutOfRangeException>(() => Rows.ResolveSet(new[] { "fire" }, 1.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Rows.ResolveSet(new[] { "fire" }, 0.0));
    }

    [Fact]
    public void AliasesResolveAndCountOnce()
    {
        var s = Set("ice", "FROST", "Ice");
        Assert.Single(s.Presentation);
        Assert.Equal("frost", s.Primary!.Key);
    }

    [Fact]
    public void DamageClassRowsAreKeptOutOfTheShares()
    {
        // [physical, fire]: bodies and gear see fire alone at share 1; effects see both, physical as a damage row.
        var s = Set("physical", "fire");
        Assert.Equal(new[] { "fire" }, s.Presentation.Select(e => e.Key));
        Assert.Equal(new[] { "physical" }, s.Damage.Select(e => e.Key));
        Assert.Equal(2, s.ForEffects.Count);
        // A plain sword looks plain: physical and slashing alone give no presentation element at all.
        var plain = Set("physical", "slashing");
        Assert.Null(plain.Primary);
        Assert.Equal(2, plain.Damage.Count());
        Assert.Equal(VisualRows.DamageClass, Rows.Canonical("crushing") is { } k && Rows.TryGet(k, out var row) ? row.Class : "");
    }

    [Fact]
    public void TheLeanGateIsAColourShareOfZero()
    {
        // air's hue (215, 235, 245) has HSV saturation 30 / 245 = 0.122, under the fixture threshold 0.15: it keeps
        // its share for shape and accretion rows but leans no palette.
        var s = Set("frost", "air");
        var air = s.Find("air")!;
        Assert.True(air.Share > 0);
        Assert.Equal(0.0, air.ColourShare);
        Assert.Equal(1.0, s.Find("frost")!.ColourShare);
        // At a threshold of 0 everything leans.
        Assert.Equal(air.Share, Rows.ResolveSet(new[] { "frost", "air" }, 0.6, 0).Find("air")!.ColourShare);
    }

    [Fact]
    public void ARowOnItsOwnThresholdDecidesAsBodyResolverLeans()
    {
        // BodyResolver.Leans: (max - min) / (float)max >= a float threshold. Every shipped row, given exactly its own
        // single-precision saturation as the threshold, leans (sat >= sat), and one float step above it does not. A
        // double quotient would put some rows on the other side (0.15 as a double is below 0.15f).
        foreach (var key in Rows.Keys)
        {
            if (!Rows.TryGet(key, out var row) || row.IsMiss) continue;
            var max = Math.Max(row.Hue.R, Math.Max(row.Hue.G, row.Hue.B));
            var min = Math.Min(row.Hue.R, Math.Min(row.Hue.G, row.Hue.B));
            if (max <= 0 || max == min) continue;
            var own = (max - min) / (float)max;
            Assert.True(Rows.ResolveSet(new[] { key }, 0.6, own).Find(key, effects: true)!.ColourShare > 0, key + " at its own threshold");
            Assert.Equal(0.0, Rows.ResolveSet(new[] { key }, 0.6, MathF.BitIncrement(own)).Find(key, effects: true)!.ColourShare);
        }
    }

    [Fact]
    public void APaleElementLeansNoPaletteWhateverTheRowsLaw()
    {
        // VAS 4.2: a pale element contributes to colour channels at share 0. The gate holds for a row of any law, not
        // only elementShare: air (under the 0.15 threshold) fires this law-one row, which densifies the mane but leaves
        // the coat's hue alone; frost, which leans, moves both.
        var c = Clean("""
            "storm.coat": { "when": { "any": [ { "element": "air" }, { "element": "frost" } ] }, "effects": [
              { "layer": "L3", "select": { "swatchClass": "saturated" }, "param": "hue", "stage": "element", "toward": { "to": "element.hue", "f": 0.35 } },
              { "layer": "L1", "select": { "design": "mane.wolf" }, "param": "density", "add": 0.2 } ] }
            """);
        var air = Resolve(c, "wolf", Facts(tags: new[] { "air" }));
        Assert.Equal(1.2, Value(air, "mane", "density"), 12);
        Assert.False(air["coat"]!.Colour!.Moved);
        var frost = Resolve(c, "wolf", Facts(tags: new[] { "frost" }));
        Assert.Equal(1.2, Value(frost, "mane", "density"), 12);
        Assert.True(frost["coat"]!.Colour!.Moved);
    }

    [Fact]
    public void ACategoricalChannelTakesItsOwnersValue()
    {
        // An element-owned channel (a motion word) takes the primary's value, in either tag order.
        Rows.TryGet("fire", out var fire);
        Assert.Equal(fire.Motion, Set("lightning", "fire").ElementOwned(r => r.Motion));
        Assert.Equal(fire.Motion, Set("fire", "lightning").ElementOwned(r => r.Motion));
        // No presentation element: null, so the template-owned default stands (recorded by the caller).
        Assert.Null(Set("physical").ElementOwned(r => r.Motion));
        Assert.Equal("blunt", Set("physical").ElementOwned(r => r.Shape, effects: true));
    }

    [Fact]
    public void UnresolvedTagsAreListedNeverGuessed()
    {
        var s = Set("frost", "glacier", "aggressive");
        Assert.Equal(new[] { "glacier", "aggressive" }, s.Unresolved);
    }

    [Fact]
    public void ResolveIsUntouched()
    {
        // The argmax every shipped reader calls keeps its own tie-break (earlier tag wins between equal ranks).
        Assert.Equal("frost", Rows.Resolve(new[] { "frost", "fire" }).Key);
        Assert.Equal("fire", Rows.Resolve(new[] { "fire", "frost" }).Key);
        Assert.Equal("fire", Rows.Resolve(new[] { "physical", "fire" }).Key);
    }
}
