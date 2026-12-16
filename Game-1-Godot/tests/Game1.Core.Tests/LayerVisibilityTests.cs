using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// T58, derived visibility (AR1b; spec 3.8.7, 3.8.18.3; D116): coverage, grown by layering.hideGrow, hides what the
/// strata and plies above it cover; the slot rules resolve one stratum's cross-slot overlaps ("hems come from the
/// chest"); only the SEMANTIC rules are written by hand (a hood over hair, a cowl worn up over the same cowl worn down);
/// and the answer is order-free (T26). Each case states the mutation that turns it red.
/// </summary>
public class LayerVisibilityTests
{
    private static GearLayersConfig Cfg => LayeredToy.Catalog().Config;

    /// <summary>An instance of the toy's arming coat moved to another slot, stratum, ply or coverage: the algebra reads
    /// nothing else, so a hand-built look tests it exactly.</summary>
    private static LayerInstance As(string pieceId, string slot, string stratum, int ord, int ply, params string[] cover)
    {
        var arming = LayeredToy.Compose("mail", 1).Layers.Single(l => l.AssetId == "soft.arming");
        var cells = LayerCoverage.Compile(cover, Cfg, out var errors);
        Assert.Empty(errors);
        return arming with { PieceId = pieceId, AssetId = pieceId, EquipSlot = slot, Stratum = stratum, Ord = ord, Ply = ply, Cover = cells };
    }

    /// <summary>The chest's hem over the leggings' hip piece: inside the chest's coverage, the leggings' piece is hidden;
    /// one that reaches past it stays, under the chest, which is raised one ply over it (C-1). Mutation: the slot
    /// precedence emptied (both stay, at one ply, sharing a cover cell, T44's C-6 break).</summary>
    [Fact]
    public void TheChestsHemHidesTheLeggingsHipPieceInsideIt()
    {
        var chest = As("chest.arming", "chestplate", "soft", 2, 0, "torso");
        var hip = As("legs.fauld", "leggings", "soft", 2, 0, "hips:0.00-0.12");
        var hose = As("legs.hose", "leggings", "soft", 2, 0, "hips:0.00-0.12", "part:leg.R:0.00-0.88");
        var resolved = StrataPlacer.ResolveSlots(new[] { hip, chest, hose });
        Assert.DoesNotContain(resolved, l => l.PieceId == "legs.fauld");
        Assert.Equal(0, resolved.Single(l => l.PieceId == "legs.hose").Ply);
        Assert.Equal(1, resolved.Single(l => l.PieceId == "chest.arming").Ply);
        var look = GearLayers.Resolve(new[] { Outfit("chestplate", chest), Outfit("leggings", hip, hose) }, Cfg);
        Assert.Contains("legs.fauld", look.Hidden);
        // Across strata nothing is resolved: an over-stratum chest piece never hides a soft leggings piece by slot.
        Assert.Equal(3, StrataPlacer.ResolveSlots(new[] { hip, chest with { Stratum = "over", Ord = 5 }, hose }).Count);
    }

    private static LayeredOutfit Outfit(string slot, params LayerInstance[] layers)
        => new(slot, "toy", "medium", 1, -1, "iron", "planoman", layers, "", Array.Empty<string>());

    /// <summary>The layered tabard (D183) hides the chest-front asset its coverage covers, with D116's growth: a plate whose
    /// edge sits one degree past the tabard's is still hidden (the growth is 3 degrees), never left as a sliver poking out.
    /// Mutation: the growth margin 0 (the plate is emitted).</summary>
    [Fact]
    public void TheTabardHidesTheChestFrontAssetItsGrownCoverageCovers()
    {
        var tabard = As("worn.prop.over.tabard", "worn", "over", 5, 1, "part:torso:0.00-0.93@-40..40", "part:torso:0.00-0.93@140..220");
        var plate = As("chest.plate", "chestplate", "rigid", 4, 0, "part:torso:0.30-0.60@-41..-30");
        var side = As("chest.side", "chestplate", "rigid", 4, 0, "flank.R");
        Assert.Equal(new[] { "chest.plate" }, StrataPlacer.Hidden(new[] { tabard, plate, side }, Cfg).ToArray());
        var noGrowth = LayeredToy.Catalog(layering: LayeringRow.Defaults with { HideGrow = new HideGrowRow(0, 0) }).Config;
        Assert.Empty(StrataPlacer.Hidden(new[] { tabard, plate, side }, noGrowth));
    }

    /// <summary>Robe panels over shin pieces: a hang hides the shin piece its STATED coverage covers (a hang's footprint
    /// is the builder's geometry, so the coverage it hides by is written on its row or entry). Mutation: the panel's
    /// cover dropped (the shin piece is emitted).</summary>
    [Fact]
    public void RobePanelsHideTheShinPieceTheyCover()
    {
        var panels = As("chest.robes.over.panels", "chestplate", "over", 5, 0, "part:leg.R:0.40-0.95", "part:leg.L:0.40-0.95");
        var shin = As("legs.shin.R", "leggings", "soft", 2, 0, "shin.R");
        Assert.Contains("legs.shin.R", StrataPlacer.Hidden(new[] { panels, shin }, Cfg));
        Assert.DoesNotContain("legs.shin.R", StrataPlacer.Hidden(new[] { panels with { Cover = Array.Empty<CoverCell>() }, shin }, Cfg));
    }

    /// <summary>The retired hand rule (group:shoulder over group:mantle) no longer applies: a gugel worn over pauldron
    /// lames shows, because a lower stratum never hides a higher one and no written rule names it.</summary>
    [Fact]
    public void TheGugelShowsOverThePauldronLames()
    {
        var hood = LayeredToy.Compose("robes", 3, slot: "helmet", material: "cloth");
        var plate = LayeredToy.Compose("heavy", 3);
        var look = LayeredToy.Look(hood, plate);
        Assert.Contains(look.Layers, l => l.AssetId == "over.gugel");
        Assert.Contains(look.Layers, l => l.AssetId == "lames.shoulder.R");
    }

    /// <summary>The semantic rules: a hood worn up hides hair; a cowl worn down (group null) hides none; a robed figure
    /// in a hood wears exactly ONE cowl, the one worn up, at every chest step 3-4 and hood step 1-4. Mutation: the
    /// <c>asset:over.cowl@up</c> rule deleted (two cowls drawn).</summary>
    [Fact]
    public void ARobedFigureInAHoodWearsOneCowlAndOnlyTheHoodHidesHair()
    {
        var cfg = Cfg;
        for (var chestStep = 3; chestStep <= 4; chestStep++)
            for (var hoodStep = 1; hoodStep <= 4; hoodStep++)
            {
                var robes = LayeredToy.Compose("robes", chestStep, material: "cloth");
                Assert.Contains(robes.Layers, l => l.AssetId == "over.cowl" && l.State == "down");
                var look = LayeredToy.Look(robes, LayeredToy.Compose("robes", hoodStep, slot: "helmet", material: "cloth"));
                var cowl = Assert.Single(look.Layers, l => l.AssetId == "over.cowl");
                Assert.Equal("up", cowl.State);
                Assert.Equal("helmet", cowl.EquipSlot);
                Assert.Contains("group:hair.top", StrataPlacer.SemanticKitTargets(look, cfg));
            }
        var down = LayeredToy.Look(LayeredToy.Compose("robes", 3, material: "cloth"));
        Assert.Equal("down", Assert.Single(down.Layers, l => l.AssetId == "over.cowl").State);
        Assert.Empty(StrataPlacer.SemanticKitTargets(down, cfg));

        // Shown to fail: without the state rule both cowls are drawn.
        var noRule = new GearLayersConfig
        {
            LayersVersion = cfg.LayersVersion, Strata = cfg.Strata, Layering = cfg.Layering, Regions = cfg.Regions, Groups = cfg.Groups,
            Kinds = cfg.Kinds, Assets = cfg.Assets, Outfits = cfg.Outfits, Fit = cfg.Fit,
            Hide = cfg.Hide.Where(r => !r.Hider.StartsWith("asset:over.cowl", StringComparison.Ordinal)).ToList(),
            Budgets = cfg.Budgets, Props = cfg.Props, HolsterWear = cfg.HolsterWear, Files = cfg.Files,
        };
        var two = GearLayers.Resolve(new[] { LayeredToy.Compose("robes", 3, material: "cloth"),
                                             LayeredToy.Compose("robes", 1, slot: "helmet", material: "cloth") }, noRule);
        Assert.Equal(2, two.Layers.Count(l => l.AssetId == "over.cowl"));
    }

    /// <summary>
    /// The physical stack keeps a layer hidden because something COVERS it (D116; the hauberk still stands on a covered
    /// arming coat, TheStackGrowsFromBelowAcrossStrataAndPlies) and leaves out a layer a semantic rule ALONE hid: nothing
    /// is over it, it is not drawn, so a seat or theta key standing on it would float on an invisible surface. A fixture
    /// rule (the robe hides the hose; no shipped rule says so) hides the toy hose with nothing above the legs: t_out on
    /// the shin is then bare skin, and without the rule it is the hose. Mutation: Stack's rule-only check deleted (the
    /// shin keeps the invisible hose's 0.014).
    /// </summary>
    [Fact]
    public void ALayerARuleAloneHidesIsNotInThePhysicalStack()
    {
        var cfg = Cfg;
        var robes = LayeredToy.Compose("robes", 1, material: "cloth");
        var hose = LayeredToy.Compose("light", 1, slot: "leggings", material: "cloth");
        var plain = GearLayers.Resolve(new[] { robes, hose }, cfg);
        Assert.Contains(plain.Layers, l => l.AssetId == "soft.hose.R");
        var worn = StrataPlacer.TOut(plain, "leg.R", 0.6, 0, StrataPlacer.AllStrata, 0);
        Assert.True(worn > 0.010, $"the hose stands on the shin: {worn}");

        var ruled = Copy(cfg, cfg.Hide.Append(new KitHideRule("asset:over.robe", new[] { "asset:soft.hose.X" }, null)).ToList());
        var look = GearLayers.Resolve(new[] { robes, hose }, ruled);
        Assert.Contains("leggings.light.soft.hose.R", look.Hidden);
        Assert.Equal(0, StrataPlacer.TOut(look, "leg.R", 0.6, 0, StrataPlacer.AllStrata, 0));
        // The robe the rule hides nothing under is untouched: the torso still stands on it.
        Assert.Equal(StrataPlacer.TOut(plain, "torso", 0.5, 0, StrataPlacer.AllStrata, 0),
                     StrataPlacer.TOut(look, "torso", 0.5, 0, StrataPlacer.AllStrata, 0));
    }

    private static GearLayersConfig Copy(GearLayersConfig cfg, IReadOnlyList<KitHideRule> hide) => new()
    {
        LayersVersion = cfg.LayersVersion, Strata = cfg.Strata, Layering = cfg.Layering, Regions = cfg.Regions, Groups = cfg.Groups,
        Kinds = cfg.Kinds, Assets = cfg.Assets, Outfits = cfg.Outfits, Fit = cfg.Fit, Hide = hide, Budgets = cfg.Budgets,
        Props = cfg.Props, HolsterWear = cfg.HolsterWear, Files = cfg.Files,
    };

    /// <summary>T26: the answer is a function of the layers, never of their order.</summary>
    [Fact]
    public void VisibilityIsOrderFree()
    {
        var outfits = new[]
        {
            LayeredToy.Compose("heavy", 3), LayeredToy.Compose("robes", 2, slot: "helmet", material: "cloth"),
            LayeredToy.Compose("light", 1, slot: "leggings", material: "cloth"),
        };
        var a = GearLayers.Resolve(outfits, Cfg);
        var b = GearLayers.Resolve(outfits.Reverse(), Cfg);
        Assert.Equal(a.Layers.Select(l => l.PieceId + "@" + l.Ply), b.Layers.Select(l => l.PieceId + "@" + l.Ply));
        Assert.Equal(a.Hidden.OrderBy(x => x, StringComparer.Ordinal), b.Hidden.OrderBy(x => x, StringComparer.Ordinal));
        var all = outfits.SelectMany(o => o.Layers).ToList();
        var shuffled = all.OrderBy(l => LookHash.Fnv1a64(l.PieceId)).ToList();
        Assert.Equal(StrataPlacer.Hidden(all, Cfg).OrderBy(x => x, StringComparer.Ordinal),
                     StrataPlacer.Hidden(shuffled, Cfg).OrderBy(x => x, StringComparer.Ordinal));
    }
}
