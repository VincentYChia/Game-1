using Game1.Core.Looks;
using Game1.Godot;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// CR5-fix (independent review of S2.CR5, findings 1 and 2): WornFinishBuilder.BuildWornFinish, the method CR5 wired
/// into PersonBody.cs's DetailMaterialFor so a worn mesh stops reading LookFinish.Identity.
/// <list type="bullet">
/// <item>FINDING 1 (BLOCKER): the first build bound EVERY surface family in <see cref="LookFinish.FamilySlots"/> to the
///   gear slot, including `skin` and `membrane` - neither of which is gear (gear-details.json's own `surfaces` table
///   lists exactly the eleven in <see cref="WornFinishBuilder.GearSurfaceFamilies"/>, never skin or membrane). A look
///   with a tiered piece must bind the gear families and leave skin and membrane (and the two spares, and the marked
///   code) at the identity (TheGearFamiliesCarryTheSlotSkinAndMembraneDoNot).</item>
/// <item>FINDING 2 (minor): this method had no automated coverage; its only prior check was a one-off scratch console
///   app. This fixture re-proves, as permanent tests, the same per-tier numbers that scratch run printed
///   (TheTierCurveMatchesProposal35, ASteelPieceLiftsTowardItsOwnReflectance, ANonMetalPieceCarriesNoLift) and the two
///   null-preserving paths (ALookWithNoPaletteIsUnaffected, ALookWithNoTieredPieceIsUnaffected).</item>
/// </list>
/// </summary>
public class WornFinishBuilderTests
{
    private static MaterialPaletteConfig Palette => HeldBuildKit.Palette;

    /// <summary>A minimal, otherwise-legacy look wearing one piece of <paramref name="material"/> at
    /// <paramref name="tier"/> (0: untiered, the legacy case).</summary>
    private static LookRecipe RecipeWithPiece(int tier, string material) => new()
    {
        KitVersion = 1, Build = "standard", Head = "round", SkinTone = 0, HairTone = 0,
        UnderlayerTint = "#808080", Muted = false, ArmSplayDeg = 0f,
        Pieces = [new LookPiece("plate.torso", material, 1, "TORSO", "metal", "chest", "") { Tier = tier }],
        Held = [], Flair = [], Mark = false, DevMarker = false, Notices = [],
    };

    [Fact]
    public void ALookWithNoPaletteIsUnaffected()
        => Assert.Null(WornFinishBuilder.BuildWornFinish(RecipeWithPiece(3, "steel"), null));

    [Fact]
    public void ALookWithNoTieredPieceIsUnaffected()
        // Tier 0: every legacy kit piece, until AR8 retires the legacy path (LookPiece.Tier's own doc).
        => Assert.Null(WornFinishBuilder.BuildWornFinish(RecipeWithPiece(0, "steel"), Palette));

    /// <summary>FINDING 1, the blocker: every gear family carries the look's one non-identity slot, and skin, membrane,
    /// both spare codes and the marked code all keep slot 0 (the identity) - the regression the independent review
    /// asked for, so this cannot silently come back.</summary>
    [Fact]
    public void TheGearFamiliesCarryTheSlotSkinAndMembraneDoNot()
    {
        var finish = WornFinishBuilder.BuildWornFinish(RecipeWithPiece(2, "steel"), Palette);
        Assert.NotNull(finish);
        finish!.Validate();
        Assert.Equal(LookFinish.Families, finish.FamilySlots.Count);

        foreach (var family in WornFinishBuilder.GearSurfaceFamilies)
            Assert.Equal(1, finish.FamilySlots[SurfaceChart.SubClassOf(family)]);

        Assert.Equal(0, finish.FamilySlots[SurfaceChart.SubClassOf("skin")]);
        Assert.Equal(0, finish.FamilySlots[SurfaceChart.SubClassOf("membrane")]);
        // The two spare codes (13, 14) and the marked one (15, SurfaceChart.MarkedSubClass) name no family at all, so
        // every family word still maps onto GearSurfaceFamilies or skin/membrane; walking every code directly closes
        // that gap without hand-picking indices.
        for (var code = 0; code < LookFinish.Families; code++)
        {
            var isGear = Array.Exists(WornFinishBuilder.GearSurfaceFamilies, f => SurfaceChart.SubClassOf(f) == code);
            var isBody = code == SurfaceChart.SubClassOf("skin") || code == SurfaceChart.SubClassOf("membrane");
            Assert.Equal(isGear ? 1 : 0, finish.FamilySlots[code]);
            Assert.True(isGear || isBody || finish.FamilySlots[code] == 0);
        }
    }

    /// <summary>FINDING 2: the per-tier numbers PROPOSAL 3.5 documents, reproduced as a permanent fixture (the scratch
    /// console app's own printed figures, now checked in).</summary>
    [Theory]
    [InlineData(1, 0.08f, 0.6f, 0f, 0f)]
    [InlineData(2, 0.06f, 0.35f, 0.2f, 0f)]
    [InlineData(3, 0.04f, 0.15f, 0.6f, 0f)]
    [InlineData(4, 0.032f, 0.05f, 0.8f, 0.5f)]
    public void TheTierCurveMatchesProposal35(int tier, float variation, float tarnish, float glimmer, float sparkle)
    {
        var finish = WornFinishBuilder.BuildWornFinish(RecipeWithPiece(tier, "leather"), Palette);
        Assert.NotNull(finish);
        var slot = finish!.Slots[1];
        var row = finish.Tiers[tier - 1];
        Assert.Equal(variation, slot.Variation * row.Variation, 3);
        Assert.Equal(tarnish, slot.Tarnish * row.Tarnish, 3);
        Assert.Equal(glimmer, slot.Glimmer * row.Glimmer, 3);
        Assert.Equal(sparkle, row.Sparkle, 3);
        // A3's own floor, restated on the live object rather than assumed: T4's variation factor never drops below
        // VariationTierFloor of T1's.
        Assert.True(finish.Tiers[3].Variation >= LookFinish.VariationTierFloor * finish.Tiers[0].Variation);
    }

    [Fact]
    public void ASteelPieceLiftsTowardItsOwnReflectance()
    {
        var finish = WornFinishBuilder.BuildWornFinish(RecipeWithPiece(4, "steel"), Palette);
        Assert.NotNull(finish);
        var slot = finish!.Slots[1];
        Assert.True(slot.MetalLift != 0f);
        // Steel's own f0 (#C4C7CA), in linear light - never a generic hue for every metal alike.
        var (r, g, b) = (0.552f, 0.571f, 0.591f);
        Assert.Equal(r, slot.F0R, 2);
        Assert.Equal(g, slot.F0G, 2);
        Assert.Equal(b, slot.F0B, 2);
    }

    [Fact]
    public void ANonMetalPieceCarriesNoLift()
    {
        var finish = WornFinishBuilder.BuildWornFinish(RecipeWithPiece(3, "leather"), Palette);
        Assert.NotNull(finish);
        var slot = finish!.Slots[1];
        Assert.Equal(0f, slot.MetalLift);
        Assert.Equal((0f, 0f, 0f), (slot.F0R, slot.F0G, slot.F0B));
    }
}
