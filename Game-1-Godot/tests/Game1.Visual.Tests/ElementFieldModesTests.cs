using Game1.Core.Looks;
using Game1.Godot;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// ROW W8b (PLAN review4 section 4, row W8b; PROPOSAL rev 2 3.2 step 3; VS1b's "splints" and "tiles" purposes): the
/// element field's missing modes - the AROUND axis (a forearm of n tube splints, laid around the host along its own
/// axis, with slots) and the APRON seat (a thigh apron of bowed tiles) - built from two new content rows alone over
/// the shared echo path (<c>GearGrammar.ElementAxes</c>, <c>ElementSections</c>; <c>LayerBuilder.PathSeats</c>'s
/// third echo seat). The two new asset rows are <c>gear-layers.json</c>'s <c>rigid.splint.forearm.X</c> (kind
/// <c>lames</c>, <c>axis: around</c>) and <c>rigid.apron.thigh.X</c> (kind <c>lames</c>, <c>seat: apron</c>); this
/// file wears them through a SELF-CONTAINED outfit fixture (never the shipped gear-outfits files, which this row
/// does not own), exactly as <see cref="LayeredBench.Catalog"/> is built for.
/// </summary>
public class ElementFieldModesTests
{
    /// <summary>A minimal outfit fixture wearing only the two new rows, on the slots their host parts already
    /// belong to (gauntlets wears the forearm today - rigid.bracer.X, lames.hand.X; leggings wears the thigh today -
    /// rigid.cuisse.X), so composing them needs no new slot or fit machinery.</summary>
    // "heavy" (not an invented outfit word): the slot composer looks up a RACE-ONLY outfit word in the race's own
    // gear-fit-<race>.json, never in a shared gear-outfits file (StrataPlacer.FindOutfit); "heavy" is a recognised
    // WEIGHT FAMILY of both slots (gear-looks.json FamilyFor), so it resolves here instead, in this fixture's own
    // shared file, exactly as gear-outfits-toy.json's "heavy" rows do.
    private const string Outfits = "{ \"metadata\": { \"fixture\": \"row W8b: a self-contained outfit wearing only the element field's two new rows\" }, \"outfits\": { " +
        "\"gauntlets\": { \"heavy\": { \"baseMaterial\": \"item\", \"idiom\": \"plate\", " +
        "\"wear\": [ { \"asset\": \"rigid.splint.forearm.X\" } ] } }, " +
        "\"leggings\": { \"heavy\": { \"baseMaterial\": \"item\", \"idiom\": \"plate\", " +
        "\"wear\": [ { \"asset\": \"rigid.apron.thigh.X\" } ] } } } }";

    private static GearLayersCatalog Catalog => LayeredBench.Catalog(new Dictionary<string, string> { ["w8b"] = Outfits });

    private static LayeredLook Look(GearLayersCatalog c, string slot, string outfit, string race = KitCatalog.Planoman, int tier = 1)
        => GearLayers.Resolve([LayeredBench.Compose(c, slot, outfit, tier, "iron", race)], c.Config);

    // ---- the around axis: a forearm of n tube splints ----------------------------------------------------------

    [Theory]
    [InlineData("planoman")]
    [InlineData("arval")]
    [InlineData("nerrus")]
    [InlineData("solteria")]
    [InlineData("versyn")]
    public void TheForearmSplintsBuildOnEveryPeopleWithNoNotice(string race)
    {
        var c = Catalog;
        var kit = PeopleShipped.Kit.Value;
        var details = LayeredBench.Details.Value;
        var head = race == KitCatalog.Planoman ? LayeredBench.Body.Head : RaceTree.HeadsOf(kit.Catalog, race)[0];
        var look = Look(c, "gauntlets", "heavy", race);
        var inst = look.Layers.First(l => l.AssetId.StartsWith("rigid.splint.forearm", StringComparison.Ordinal));
        var a = LayeredMeshing.BuildAsset(inst, LayeredBench.Placement(look, inst, c.Config), new LayerBody(race, "standard", head), kit, c, details);
        Assert.Empty(a.Forms.Notices);
        Assert.Empty(a.FieldNotices);
        // The count law's n1 = 6 at tier 1 (D120): six splints, each its own fusion group (a Fan complement each,
        // never one plate); the formula LayerBuilder.RingField uses, read here too so a future count-law retune
        // does not make this fragile.
        Assert.Equal(TierQuality.Count(6, 1, details), a.Forms.Pieces.Count);
    }

    /// <summary>
    /// THE MUTATION GATE (row W8b's done-when: "a mutation that ignores the axis row (laying the splints down s as
    /// today) is red"): every splint's own form spans the field's WHOLE height [0.52, 1.00], never a height band.
    /// Had <c>LayerBuilder.Lames</c>'s "around" branch been dropped (so the row fell through to the down-axis
    /// loop), six SHORT bands would stack instead, each a fraction of [0.52, 1.00] - every S0/S1 check below is red
    /// against that shape.
    /// </summary>
    [Fact]
    public void TheAroundAxisSpansTheWholeFieldNotAHeightBand()
    {
        var c = Catalog;
        var look = Look(c, "gauntlets", "heavy");
        var inst = look.Layers.First(l => l.AssetId.StartsWith("rigid.splint.forearm", StringComparison.Ordinal));
        var built = LayeredBench.Build(look, inst, c);
        Assert.Empty(built.Notices);
        var shells = built.Forms.Pieces.SelectMany(p => p.Forms).Where(f => f.Kind == KitFormKind.Shell).ToList();
        Assert.NotEmpty(shells);
        foreach (var s in shells)
        {
            Assert.Equal(0.52, s.S0, 3);
            Assert.Equal(1.00, s.S1, 3);
        }
        // THE SLOT, NO GEOMETRY OF ITS OWN (done-when: "the slots read as the suit beneath... coverage or INK, no
        // geometry"): RingField/RingElement never call GapPaint or add a form for the gap between neighbours - the
        // only forms the field itself built are the splints (Shell) and the standard Fan complement that opens their
        // gaps (Cut); any other kind present (Part) is the plate idiom's own rivet row on the seam, exactly what
        // every other "item" plate asset already carries, not something this row added for the slot.
        var ownKinds = built.Forms.Pieces.SelectMany(p => p.Forms).Where(f => !f.Id.Contains(".seam.", StringComparison.Ordinal))
                                         .Select(f => f.Kind).Distinct().ToList();
        Assert.True(ownKinds.All(k => k is KitFormKind.Shell or KitFormKind.Cut), $"unexpected form kinds built by the field itself: {string.Join(",", ownKinds)}");
    }

    // ---- the apron seat: a thigh apron of bowed tiles ----------------------------------------------------------

    [Theory]
    [InlineData("planoman")]
    [InlineData("arval")]
    [InlineData("nerrus")]
    [InlineData("solteria")]
    [InlineData("versyn")]
    public void TheThighApronBuildsOnEveryPeopleWithNoNotice(string race)
    {
        var c = Catalog;
        var kit = PeopleShipped.Kit.Value;
        var details = LayeredBench.Details.Value;
        var head = race == KitCatalog.Planoman ? LayeredBench.Body.Head : RaceTree.HeadsOf(kit.Catalog, race)[0];
        var look = Look(c, "leggings", "heavy", race);
        var inst = look.Layers.First(l => l.AssetId.StartsWith("rigid.apron.thigh", StringComparison.Ordinal));
        var a = LayeredMeshing.BuildAsset(inst, LayeredBench.Placement(look, inst, c.Config), new LayerBody(race, "standard", head), kit, c, details);
        Assert.Empty(a.Forms.Notices);
        Assert.Empty(a.FieldNotices);
        // n1 = 3 rows (the tier count law), cols = 5 (not tier-scaled, PLAN review4 2.1): the field's own grid.
        Assert.Equal(TierQuality.Count(3, 1, details) * 5, a.Forms.Pieces.Count);
    }

    /// <summary>The apron is a GRID (rows x columns), never one shell nor a down-axis stack: as many distinct
    /// S0/S1 row bands as the row count, each holding exactly the column count's tiles.</summary>
    [Fact]
    public void TheApronIsARowsByColumnsGrid()
    {
        var c = Catalog;
        var details = LayeredBench.Details.Value;
        var look = Look(c, "leggings", "heavy");
        var inst = look.Layers.First(l => l.AssetId.StartsWith("rigid.apron.thigh", StringComparison.Ordinal));
        var built = LayeredBench.Build(look, inst, c);
        Assert.Empty(built.Notices);
        var shells = built.Forms.Pieces.SelectMany(p => p.Forms).Where(f => f.Kind == KitFormKind.Shell).ToList();
        var rows = TierQuality.Count(3, 1, details);
        Assert.Equal(rows * 5, shells.Count);
        var rowBands = shells.Select(s => (Math.Round(s.S0, 3), Math.Round(s.S1, 3))).Distinct().Count();
        Assert.Equal(rows, rowBands);
        foreach (var grp in shells.GroupBy(s => (Math.Round(s.S0, 3), Math.Round(s.S1, 3))))
            Assert.Equal(5, grp.Count());
    }

    // ---- the closed vocabularies --------------------------------------------------------------------------------

    [Fact]
    public void TheElementFieldWordsAreClosed()
    {
        Assert.Equal(new[] { "down", "around" }, GearGrammar.ElementAxes);
        Assert.Equal(new[] { "bowed", "tube", "flat" }, GearGrammar.ElementSections);
    }

    /// <summary>No new kind word (row W8b's own evidence, PLAN review4 2.1: "Each kind word becomes a row naming
    /// one of the existing paths"): the ten layer kinds are unmoved, and the apron seat is reached through
    /// <c>lames</c> alone.</summary>
    [Fact]
    public void NoNewKindWordWasAdded()
    {
        Assert.Equal(10, GearGrammar.LayerKinds.Count);
        Assert.Contains("apron", LayerBuilder.PathSeats["echo"]);
    }
}
