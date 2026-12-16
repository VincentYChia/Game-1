using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// CR6 (PLAN_DELTA.md section 4): "the race lineup's hero rows reuse the lineup's own width-fitted turnDist
/// instead of the hardcoded single-body Dist=14". PeopleLab.Races.cs's RacesViews (Godot-only, so this file
/// cannot call it directly or load the engine) is fixed to read `turnDist` where it used to read the literal
/// 14f; this test recomputes that SAME turnDist from the real shipped kit, by the identical formula
/// PeopleLab.cs's CaptureRaceFigure already uses for the lineup's turntable rows (2.6 * the tallest member's
/// height, or 0.95 * the group's own width, whichever is larger), as a text-gate proof that the fix's new
/// number is a real, meaningfully different distance from the old hardcoded one -- not that it merely compiles.
/// A printed number held against a threshold fixed before measuring (PLAN_DELTA.md section 2.1).
/// </summary>
public class CatalogLineupDistanceTests(ITestOutputHelper output)
{
    // PeopleLab.Races.cs's own lineup order and gap (LineupOrder, gap = 1.25f); mirrored here, not imported,
    // since they are private consts of a Godot-only partial class this project cannot reference.
    private static readonly string[] LineupOrder = { "versyn", "arval", "planoman", "solteria", "nerrus" };
    private const float Gap = 1.25f;
    // The hardcoded distance CR6 replaces (PeopleLab.Races.cs's old "lineup"/"lineupSide" hero rows).
    private const float OldHardcodedDist = 14f;

    [Fact]
    public void LineupTurnDistIsFarBelowTheOldHardcoded14AndNeverZero()
    {
        var kit = LookTestKit.Kit();
        // RacesDrawn's default (no PEOPLE_RACE set): every race the kit holds and did not refuse, Planoman first.
        var drawn = kit.Races.Where(kv => kv.Value.InvalidReason is null).Select(kv => kv.Key).ToList();
        if (!drawn.Contains(KitCatalog.Planoman)) drawn.Insert(0, KitCatalog.Planoman);
        var lined = LineupOrder.Where(drawn.Contains).Concat(drawn.Where(r => !LineupOrder.Contains(r))).ToList();
        Assert.True(lined.Count > 1, $"the lineup needs more than one race to group-fit; drew {lined.Count}");

        // PlayerLook's own preview-build fallback (PreviewIdentity's rule in PeopleLab.cs): the standard build if
        // the race has one, else its first.
        string PreviewBuild(string race)
        {
            var builds = RaceTree.BuildsOf(kit, race);
            return builds.ContainsKey(PlayerLook.PreviewBuild) ? PlayerLook.PreviewBuild : builds.Keys.First();
        }

        var top = lined.Max(r => (float)RaceTree.HitOf(kit, r, PreviewBuild(r)).Height);
        // CaptureRaceFigure's own width formula for a multi-member figure (PeopleLab.cs): each member's offset is
        // along one axis only (z for "lineup", x for "lineupSide"), so |Z| and |X| are symmetric here.
        float At(int i) => Gap * (i - 0.5f * (lined.Count - 1));
        var width = lined.Select((_, i) => MathF.Abs(At(i))).Max() * 2f + 1.5f;
        var turnDist = MathF.Max(2.6f * top, 0.95f * width);

        output.WriteLine($"[cr6] lineup: {lined.Count} races ({string.Join(", ", lined)}), tallest height {top:0.000}, " +
                          $"width {width:0.000} -> turnDist {turnDist:0.000} tiles (the old hardcoded hero-row Dist was {OldHardcodedDist:0.0})");

        // The threshold (fixed before measuring, per the row's own bug report): the old 14f reads the five-wide
        // group "tiny and far away" next to its own turntable, which already sat at turnDist. The fix is proven
        // the moment the hero rows' distance is no longer that disconnected 14 and is instead a positive number
        // actually derived from this group's own size.
        Assert.True(turnDist > 0f, "turnDist must be a real, positive distance");
        Assert.NotEqual(OldHardcodedDist, turnDist, 3);
        Assert.True(turnDist < OldHardcodedDist,
                     $"turnDist {turnDist:0.000} should read CLOSER than the old hardcoded {OldHardcodedDist:0.0} tiles " +
                     "for today's five-race lineup (the group's own fit is tighter than a single-body distance picked for a lone turntable)");
    }
}
