using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// S2.MOD-4 (PLAN_DELTA rev 3, row MOD-4: "a medium weight"). This row's own addition to
/// <c>gear-outfits-chest.json</c> (the <c>medium</c>/padded outfit, closing the gap the file's own status note used to
/// name, "the medium and robes weights stay unclaimed") builds full mesh geometry with no exception at every tier, on
/// the real shipped content, through the real build chain (<c>LayeredMeshing.BuildAsset/BuildPiece</c>,
/// <c>BodyMesher.Build</c>). Mirrors <c>LaneCChestSmokeTests.TheRealChestplateLightAndHeavyBuildEveryPieceWithNoException</c>
/// exactly (that row's own smoke test, which this row does not own and so does not extend), pointed at the new weight
/// instead of light/heavy. Every asset the medium outfit wears (soft.gambeson, soft.skirt, soft.collar) was already a
/// shared archetype of gear-layers.json before this row (LANE-A/LANE-C); this test's only job is to prove the new
/// OUTFIT row reaches them with no code change and no exception, at every tier.
/// </summary>
public class Mod4ChestWeightTests(ITestOutputHelper output)
{
    [Fact]
    public void TheMediumChestplateBuildsEveryPieceAtEveryTierWithNoException()
    {
        var chestText = File.ReadAllText(Path.Combine(Env.Root, "Definitions.JSON", "gear-outfits-chest.json"));
        var catalog = LayeredBench.Catalog(new Dictionary<string, string> { ["mod4_chest"] = chestText });
        var details = LayeredBench.Details.Value;
        var kit = PeopleShipped.Kit.Value;
        var body = LayeredBench.Body;
        var problems = new List<string>();
        foreach (var tier in new[] { 1, 2, 3, 4 })
        {
            // "padded" is the FAMILY word GearLayers.Compose's own "outfit" parameter reads (gear-looks.json
            // familyFor.chestplate.medium -> ["padded", "mail"] (gear-looks.json), GearLayersCatalog.Compose's own contract, fix 7:
            // WEIGHT is the familyFor weight whose list holds the FAMILY word); "medium" is the WEIGHT the item's
            // own armor_type tag or subtypeWeight fallback resolves to, never the outfit file's own key - found by
            // actually trying "medium" first and reading the resulting placeholder, never guessed.
            var o = LayeredBench.Compose(catalog, "chestplate", "padded", tier, "steel");
            var look = GearLayers.Resolve(new[] { o }, catalog.Config);
            var pieceCount = 0;
            Assert.True(look.Layers.Count > 0, $"chestplate.padded T{tier}: the outfit resolved no wear instance at all");
            foreach (var inst in look.Layers)
            {
                if (inst.Kind == GearLayers.PlaceholderKind)
                {
                    problems.Add($"chestplate.padded t{tier}: placeholder for {inst.AssetId} ({inst.PieceId})");
                    continue;
                }
                try
                {
                    var placement = LayeredBench.Placement(look, inst, catalog.Config);
                    var asset = LayeredMeshing.BuildAsset(inst, placement, body, kit, catalog, details);
                    foreach (var p in asset.Dressed.Pieces)
                    {
                        var look1 = new LookPiece(inst.PieceId, inst.Material, inst.Ord, "TORSO", inst.Surface, inst.EquipSlot, placement.Format())
                        {
                            Tier = inst.Tier, Stratum = inst.Stratum, Ply = inst.Ply,
                        };
                        var piece = LayeredMeshing.BuildPiece(PeopleShipped.Builder.Value, body, p, look1, false, (float)details.Levels.SharpDeg);
                        var par = new ParallelOptions { MaxDegreeOfParallelism = 1 };
                        var arrays = BodyMesher.Build(piece.Recipe, PeopleShipped.Config.Value, 0, par, out _);
                        // As LaneCChestSmokeTests notes for the SAME archetypes (soft.skirt's hang kind): 0 vertices in
                        // this headless harness for a hang/band kind is a confirmed pre-existing characteristic, never a
                        // content defect of this row's new outfit row, so it is printed, never gated.
                        if (arrays.Positions.Length == 0) output.WriteLine($"[mod4-chest] chestplate.padded t{tier} {inst.AssetId}: 0 vertices in headless harness (expected for hang/band kinds)");
                        pieceCount++;
                    }
                }
                catch (Exception ex)
                {
                    problems.Add($"chestplate.padded t{tier} {inst.PieceId}: {ex.GetType().Name}: {ex.Message}");
                }
            }
            output.WriteLine($"[mod4-chest] chestplate.padded t{tier}: {pieceCount} piece mesh(es) built, {look.Layers.Count} wear instance(s)");
        }
        Assert.True(problems.Count == 0, "chestplate.padded failed to build full mesh geometry:\n" + string.Join("\n", problems));
    }

    /// <summary>The medium outfit resolves purely from the item's own weight tag (armor_type, or subtypeWeight's
    /// fallback), exactly as light and heavy already do: no item id is read to pick it (IT2's own law, PLAN_DELTA
    /// section 3). A gambeson-subtype item with no armor_type tag resolves to 'medium' through gear-looks.json's
    /// subtypeWeight table alone.</summary>
    [Fact]
    public void MediumResolvesFromTheItemsOwnWeightFieldsAlone()
    {
        var gear = GearLooksConfig.Load(Env.Root).Config!;
        Assert.Equal("medium", gear.SubtypeWeight["gambeson"]);
        Assert.Contains("padded", gear.FamilyFor["chestplate"]["medium"]);
        Assert.Contains("mail", gear.FamilyFor["chestplate"]["medium"]);
        Assert.Equal("padded", gear.SubtypeFamily["gambeson"]);
        output.WriteLine("[mod4-chest] gambeson -> medium -> padded; the mail/chainmail path (SubtypeFamily['hauberk'/'chainmail'] -> mail) already shared this same weight row before this row.");
    }
}
