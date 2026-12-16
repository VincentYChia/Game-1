using Game1.Core.Looks;
using Game1.Godot;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// FX-7 (review5 PLAN_DELTA row FX-7; audit S1-009/S1-023): a keep-out's cut gets a finished edge (a roll or a rim)
/// like any other edge, whatever the chart's cap. Before this row, a keep-out's own rim on a non-blob part (a
/// chestplate's back over Versyn's dorsal spine, Solteria's cuirass round the wing root) was never flagged a CUT at
/// all - <c>AssetField.BoundaryEdges</c> only ever read a head shell's named <c>cut</c> params that way - so its
/// boundary, split at every convex corner of the keep-out's own irregular shape, published many small edges
/// classified by plain direction (<c>lead</c>, <c>upper</c>, <c>lower</c>) that competed with the asset's hem, collar
/// and cuffs for <see cref="SurfaceChart.MaxEdgesPerAsset"/>'s one shared budget of eight; most lost, and the chart
/// kept no distance to them (one notice named them, then they drew with no finish at all, the bug's "ragged black
/// hole"). Now a non-blob keep-out's rim is flagged a cut exactly as a head shell's is (the <c>before</c>/<c>cells</c>
/// diff in <c>AssetField.BoundaryEdges</c>, never a rule of its own: <c>DetailBuilder.ClassifyEdge</c> still decides),
/// so <c>AssetField.EdgeLines</c> caps it against its OWN, wider <see cref="SurfaceChart.MaxCutEdgesPerAsset"/> budget
/// instead of the worn pool's eight - the owner's rule ("a cut gets a finished edge like any other edge, whatever the
/// chart's cap") applied by lifting that cap for cut edges, rather than merging their fragments into one polyline.
/// </summary>
public sealed class KeepOutCutEdgesTests
{
    /// <summary>
    /// THE ACCEPTANCE GATE (G3-style, through the real path: <see cref="ShippedArmourBench"/> loads exactly the shipped
    /// gear-layers.json and outfit files PeopleLab's own <c>layers</c> set reads). Before the fix this went red on
    /// Versyn's and Solteria's chestplate.heavy (their cell's notices held a "the chart keeps ...; dropped ..." line);
    /// after it, no cell of any shipped template, at T1 or T4, on any of the five peoples, ever drops a chart edge.
    /// </summary>
    [Fact]
    public void NoShippedTemplateDropsAChartEdgeAtT1OrT4()
    {
        var (catalog, warning, loadNotices) = ShippedArmourBench.Shipped.Value;
        Assert.True(warning is null, $"the shipped layered config warned: {warning}");
        Assert.Empty(loadNotices);
        var cells = ShippedArmourBench.All(catalog);
        var dropLines = new List<string>();
        foreach (var cell in cells)
        {
            Assert.True(cell.Error is null, $"{cell.Label} did not build: {cell.ErrorText}");
            foreach (var n in cell.Notices.Distinct(StringComparer.Ordinal))
                if (n.Contains("the chart keeps", StringComparison.Ordinal))
                    dropLines.Add($"{cell.Label}: {n}");
        }
        Assert.True(dropLines.Count == 0, "a chart edge was dropped (D177, RA fix 22, FX-7):\n" + string.Join("\n", dropLines));
    }

    /// <summary>
    /// THE SCENARIO ITSELF, so the gate above is never vacuously green: Versyn's and Solteria's chestplate.heavy
    /// actually publish more "opening" (keep-out cut) edges than <see cref="SurfaceChart.MaxEdgesPerAsset"/> on at
    /// least one of T1/T4 - the exact fragmentation <c>AssetField.BoundaryEdges</c>' chaining produces round an
    /// irregular keep-out (RA fix 22's "split at every convex corner" header note) - proving the cut pool's own,
    /// wider <see cref="SurfaceChart.MaxCutEdgesPerAsset"/> budget is what is actually carrying them past the gate
    /// above, not an absence of any keep-out at all.
    /// </summary>
    [Theory]
    [InlineData("versyn")]
    [InlineData("solteria")]
    public void TheirSpineOrWingRootKeepOutFragmentsPastTheWornPoolsOwnCap(string race)
    {
        var (catalog, _, _) = ShippedArmourBench.Shipped.Value;
        var details = LayeredBench.Details.Value;
        var kit = PeopleShipped.Kit.Value;
        var worstCut = 0;
        foreach (var tier in ShippedArmourBench.Tiers)
        {
            var look = ShippedArmourBench.Compose(catalog, "chestplate", "heavy", tier, race);
            var body = new LayerBody(look.Race, look.Build, look.Head);
            foreach (var p in look.Pieces)
            {
                if (p.Source is not { } src) continue;
                var place = LayerPlacement.Parse(p.Param, out var error)
                    ?? throw new InvalidOperationException($"{p.PieceId}: its placement does not parse ({error})");
                var asset = LayeredMeshing.BuildAsset(src.Instance, place, body, kit, catalog, details);
                var cutEdges = asset.Field.Anchors.Count(a => a.Kind == GearGrammar.AnchorKind.Edge && a.EdgeClass == "opening");
                if (cutEdges > worstCut) worstCut = cutEdges;
            }
        }
        Assert.True(worstCut > SurfaceChart.MaxEdgesPerAsset,
            $"{race}'s chestplate.heavy published at most {worstCut} 'opening' edges on one asset, never more than the worn " +
            $"pool's own cap ({SurfaceChart.MaxEdgesPerAsset}); the fix's own scenario (S1-009/S1-023) is not exercised here");
    }
}
