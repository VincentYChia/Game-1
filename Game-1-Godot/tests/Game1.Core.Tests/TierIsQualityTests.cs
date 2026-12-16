using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Xunit;
using static Game1.Core.Tests.GearLayersTests;

namespace Game1.Core.Tests;

/// <summary>
/// T48 (a), the lint half: tier is quality, never bulk (PEOPLE_AND_GEAR_BUILD_SPEC revision 4, 3.7.8, 3.8.11, 3.8.15,
/// 11.4.1; R3b; D120; the owner: "a fancy knife ... more elaborate, sharper, more polished", never larger; task AR1a).
/// Across steps 2-4 no thickness source of a worn asset may change, a step never stacks a second tier of a hang under
/// the same hanger, a step-added asset takes its archetype's thickness, and an added drape stands at 0.002 no thicker
/// than deltaMin (GearLayersLint.TierIsQuality). The sampled half (the outermost t_eff over each step-1 region, the
/// contour bracket (b) and (c)) needs the composer and the captures (AR4h flags, AR7b gates).
///
/// HOW EACH CAN FAIL (spec 11.4.1's named mutations, each a case): a delta grown 0.010 at step 3; an added standoff tier at
/// step 3 (revision 4's first mail.skirt.tier); a tier relief bump (the hauberk's elbow +0.028 at step 3); and two of this
/// lint's own: a step-added band typed thicker, a step-added drape standing off 0.010. The toy figure (3.8.9's recipe,
/// whose only step-3 change is a coverage choice, the sleeve lengthened) is clean, so the lint is no blanket refusal.
/// </summary>
public class TierIsQualityTests
{
    [Fact]
    public void TheToyFigureAddsQualityNotBulk()
    {
        using var toy = LayerToy.Load();
        Assert.Empty(GearLayersLint.TierIsQuality(toy.Config));
        Assert.Empty(toy.Notices);
    }

    [Fact]
    public void ADeltaGrownAtStepThreeIsRed()
        => AssertNotice(f => Outfit(f, "chestplate", "heavy")["steps"]!["3"]!["set"]!["rigid.cuirass"] = J("""{ "delta": 0.022 }"""),
                        "steps.3.set.rigid.cuirass.delta: a thickness source changes with tier");

    [Fact]
    public void ATierReliefBumpIsRed()
        => AssertNotice(f => Outfit(f, "chestplate", "heavy")["steps"]!["3"]!["set"]!["mail.hauberk"]!["relief"] =
                                 J("""{ "arm.X": { "bump": [[0.40, 0], [0.46, 0.028], [0.52, 0]] } }"""),
                        "steps.3.set.mail.hauberk.relief: a thickness source changes with tier");

    [Fact]
    public void AnAddedStandoffTierIsRed()
        => AssertNotice(f => Outfit(f, "chestplate", "heavy")["steps"]!["3"]!["add"] =
                                 J("""{ "a": [ { "asset": "mail.skirt", "hanger": "trim.belt:edge.lower", "sides": [0, 180], "length": 0.16 } ] }""")["a"]!.DeepClone(),
                        "a second mail tier hung from trim.belt:edge.lower over mail.skirt");

    [Fact]
    public void AStepAddedAssetKeepsItsArchetypesThickness()
        => AssertNotice(f => Outfit(f, "chestplate", "heavy")["steps"]!["2"]!["add"]![0]!["d"] = 0.030,
                        "a step-added asset takes its archetype's thickness");

    [Fact]
    public void AnAddedDrapeLiesFlat()
        => AssertNotice(f => Outfit(f, "chestplate", "robes")["steps"] = J("""{ "4": { "add": [ { "asset": "over.stole", "standoff": 0.010 } ] } }"""),
                        "an added drape stands at 0.002");
}
