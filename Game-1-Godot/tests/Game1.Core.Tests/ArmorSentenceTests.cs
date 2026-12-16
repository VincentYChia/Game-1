using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// T53's Core half (AR1b; spec 3.8.9, 4.8; D126): one outfit gives one canonical text, one structure key and one sentence
/// across compositions and threads; the key does not move when only the item id (the seed) or the material changes; the
/// weight classes differ by key at every step; adjacent steps differ by key; and the armor-dump sentence is typed. The
/// mutations that turn each red: a Dictionary iteration in the composer (the thread case), the item id or the material
/// written into the key (the seed and material cases), the tier written into the key (the adjacent-steps case would then
/// pass for the wrong reason: so the case also types WHAT differs).
/// </summary>
public class ArmorSentenceTests(ITestOutputHelper output)
{
    [Fact]
    public void OneOutfitIsOneTextAcrossCompositionsAndThreads()
    {
        var first = ArmorSentence.KeyText(LayeredToy.Compose("heavy", 3));
        var texts = new string[16];
        Parallel.For(0, texts.Length, new ParallelOptions { MaxDegreeOfParallelism = 8 },
                     i => texts[i] = ArmorSentence.KeyText(LayeredToy.Compose("heavy", 3)));
        Assert.All(texts, t => Assert.Equal(first, t));
    }

    [Fact]
    public void TheKeyDoesNotMoveWithTheSeedOrTheMaterial()
    {
        var a = LayeredToy.Compose("heavy", 2, item: LookTestKit.Plain("iron_chest_of_ana", "chestplate", "chestplate", "heavy"));
        var b = LayeredToy.Compose("heavy", 2, item: LookTestKit.Plain("iron_chest_of_bel", "chestplate", "chestplate", "heavy"));
        var steel = LayeredToy.Compose("heavy", 2, material: "steel");
        Assert.Equal(a.StructureKey, b.StructureKey);
        Assert.Equal(a.StructureKey, steel.StructureKey);
        Assert.NotEqual(a.Material, steel.Material);
        // A tag row is structure (a module on a host), so an item that speaks one has another key.
        var tagged = LayeredToy.Compose("heavy", 2, item: LookTestKit.Plain("iron_reinforced_chest", "chestplate", "chestplate", "heavy"));
        Assert.NotEqual(a.StructureKey, tagged.StructureKey);
    }

    [Fact]
    public void TheWeightClassesDifferByKeyAtEveryStep()
    {
        for (var step = 1; step <= 4; step++)
        {
            var keys = new[] { "robes", "padded", "mail", "heavy" }
                .Select(o => LayeredToy.Compose(o, step, material: o == "robes" ? "cloth" : "iron").StructureKey).ToList();
            Assert.Equal(keys.Count, keys.Distinct().Count());
        }
    }

    [Fact]
    public void AdjacentStepsDifferByKeyAndByWhatTheyBuild()
    {
        var texts = Enumerable.Range(1, 4).Select(s => ArmorSentence.KeyText(LayeredToy.Compose("heavy", s, variant: 0))).ToList();
        for (var s = 1; s < 4; s++)
        {
            Assert.NotEqual(texts[s - 1], texts[s]);
            // What differs is a layer's structure, never a written step number (the key carries none).
            Assert.DoesNotContain("T" + s, texts[s - 1]);
        }
    }

    [Fact]
    public void TheToyHeavyChestsSentenceIsTyped()
    {
        var o = LayeredToy.Compose("heavy", 2);
        var look = LayeredToy.Look(o);
        var sentence = ArmorSentence.Sentence(o, look, LayeredToy.Catalog().Config, LayeredToy.Library.Value, "standard");
        output.WriteLine(sentence);
        Assert.All(sentence, c => Assert.True(c < 128, "the sentence is ASCII"));
        Assert.Equal(Expected.Replace("<key>", o.StructureKey), sentence);
    }

    /// <summary>The toy heavy chest at T2, typed (spec 3.8.9's block over the toy's rows): the arming coat shows at the
    /// elbows, the hauberk at the armholes, gorget, hips and shoulder caps, the open line names the mail in the armholes
    /// and the fauld at the waist; three fauld lames and two shoulder lames by the count law at T2.</summary>
    private const string Expected = """
chestplate.heavy T2 iron race=planoman build=standard v- key=<key>
  soft  p0 arming           cover=armpit.*,axilla.*,back.lower,back.upper,belly,chest,elbow.out.*,elbow.pit.*,flank.*,hips,shoulderCap.*,upperArm.*,waist  d=0.016  cloth_padded  idiom=padded  field=quilt.diamond  edges(hem,cuff,collar)=roll.flat+stitch.row  shows=elbow.out.*,elbow.pit.*
  mail  p0 hauberk          cover=armpit.*,axilla.*,back.lower,back.upper,belly,chest,flank.*,gorget,hips,shoulderCap.*,upperArm.*,waist  d=0.010  iron  idiom=mail  field=mail.riveted  edges(hem,cuff)=roll.flat+stitch.row  shows=armpit.*,axilla.*,gorget,hips,shoulderCap.*
  mail  p1 skirt            hang=trim.belt:edge.lower  len=0.140  sides=0,45,90,135,180  iron  idiom=mail  field=mail.riveted  edges(hem,cuff)=roll.flat+stitch.row
  rigid p0 cuirass          cover=back.lower,back.upper,belly,chest,flank.*  d=0.012  iron  idiom=plate  field=metal.ground  edges(hem,lower,collar,armhole)=roll.flat  ridge.medial@face.outer
  rigid p0 fauld            lames x3 span=torso:0.180-0.400  hanger=rigid.cuirass:edge.hem  iron  idiom=plate  field=metal.ground  edges(hem,lower,collar,armhole)=roll.flat
  rigid p1 lames.shoulder.X lames x2 span=arm.X:0.200-0.350@-70.000..200.000  hanger=cop.shoulder.X:edge.lower  iron  idiom=plate  field=metal.ground  edges(hem,lower,collar,armhole)=roll.flat
  trim  p0 band             neck s=0.100 w=0.200 d=0.016  iron  idiom=plate  field=metal.ground  edges(hem,lower,collar,armhole)=roll.flat
  open   armpit.L(hauberk) armpit.R(hauberk) axilla.L(hauberk) axilla.R(hauberk) elbow.pit.L(arming) elbow.pit.R(arming) waist(fauld)
""";
}
