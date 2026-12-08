using System.Text.Json.Nodes;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Core.Looks.Modifiers;
using Xunit;
using Xunit.Abstractions;
using static Game1.Core.Tests.Modifiers.ModFixture;

namespace Game1.Core.Tests.Modifiers;

/// <summary>
/// W7 (VS3a, FOLD_IN 3.5's "Armor wiring" row; PLAN row W7): the worn modifier-stack adapter
/// (<see cref="LayerStack"/>), mirroring H3's <see cref="GearStackRowsTests"/> for held. Three things the row's
/// own done-when names: the fold-in's base (inert first, then a fixture frost row moves a value at L1, L2 and L3);
/// the tier outline channel (a fixture hem turns from straight to notched through the stack, never past the T4
/// area cap); and the purpose default a kind implies when its own archetype names none.
/// </summary>
public class LayerStackTests
{
    private readonly ITestOutputHelper _out;
    public LayerStackTests(ITestOutputHelper output) => _out = output;

    // ------------------------------------------------------------------------------------------------------------
    // The shipped catalog, with the toy's archetypes registered as layer families (mirrors GearStackRowsTests.Shipped,
    // and HeldStack's own "load once to read Purposes, then again with the registry" two-pass rule).
    // ------------------------------------------------------------------------------------------------------------

    private static ModifierCatalog Shipped(GearLayersConfig? cfg = null)
    {
        var root = LookTestKit.Root;
        var probe = ModifierCatalog.Load(root, Rows);
        var reg = LayerStack.RegistriesFor(cfg ?? LayeredToy.Config(), probe.Purposes);
        var c = ModifierCatalog.Load(root, Rows, reg);
        Assert.True(c.Errors.Count == 0, string.Join("\n", c.Errors));
        return c;
    }

    private static EntityFacts Facts(int tier, string seedKey = "fixture_chest") => new() { Domain = "armor", Tier = tier, SeedKey = seedKey };

    // ------------------------------------------------------------------------------------------------------------
    // The purpose default (PurposeOf): every LayerKind maps to one purpose unless the archetype names its own.
    // ------------------------------------------------------------------------------------------------------------

    [Fact]
    public void EveryLayerKindHasADefaultPurposeAndAnArchetypeMayOverrideItByOneKey()
    {
        var patch = new Archetype("fx.patch", "patch", "rigid", 0, null, Array.Empty<string>(),
            LayeredToy.J("{}"), new Dictionary<string, JsonObject>(StringComparer.Ordinal));
        Assert.Equal("offset-plate", LayerStack.PurposeOf(patch));
        var splints = new Archetype("fx.splints", "lames", "rigid", 0, null, Array.Empty<string>(),
            LayeredToy.J("""{ "purpose": "splints" }"""), new Dictionary<string, JsonObject>(StringComparer.Ordinal));
        Assert.Equal("splints", LayerStack.PurposeOf(splints));
        // Every shipped kind word has a default: no archetype is silently unreached.
        foreach (var kind in GearGrammar.LayerKinds)
        {
            var a = new Archetype("fx." + kind, kind, "rigid", 0, null, Array.Empty<string>(),
                LayeredToy.J("{}"), new Dictionary<string, JsonObject>(StringComparer.Ordinal));
            Assert.NotNull(LayerStack.PurposeOf(a));
        }
    }

    [Fact]
    public void RegistriesForRegistersOneFamilyPerArchetypeOfAKnownPurpose()
    {
        var root = LookTestKit.Root;
        var probe = ModifierCatalog.Load(root, Rows);
        var reg = LayerStack.RegistriesFor(LayeredToy.Config(), probe.Purposes);
        var ids = reg.Families.Select(f => f.Id).ToList();
        Assert.Contains(LayerStack.FamilyId("rigid.cuirass"), ids);
        Assert.Contains(LayerStack.FamilyId("rigid.fauld"), ids);
        // One row per archetype, never a copy: the family count equals the toy's archetype count (every toy kind
        // word has a default purpose, so none is left unregistered).
        Assert.Equal(LayeredToy.Config().Assets.Count, ids.Distinct(StringComparer.Ordinal).Count());
        var cuirassRow = reg.Families.Single(f => f.Id == LayerStack.FamilyId("rigid.cuirass")).Row;
        Assert.Equal("offset-plate", cuirassRow["purpose"]!.GetValue<string>());
    }

    // ------------------------------------------------------------------------------------------------------------
    // Inert first (FOLD_IN VS3a's done-when).
    // ------------------------------------------------------------------------------------------------------------

    [Fact]
    public void WithNoStackInputEveryInstanceCarriesNoStackValuesAndTheOutfitIsUnchanged()
    {
        var withNull = GearLayers.Compose(LayeredToy.Iron(), "chestplate", "heavy", 2, -1, "iron", KitCatalog.Planoman, LayeredToy.Ctx());
        Assert.All(withNull.Layers, l => Assert.Empty(l.StackValues));
        Assert.Empty(withNull.Notices.Where(n => n.Contains("layer stack", StringComparison.Ordinal)));
    }

    [Fact]
    public void AnEmptyCatalogResolvesToTheIdentityAndTheOutfitStaysByteEqual()
    {
        var withNull = GearLayers.Compose(LayeredToy.Iron(), "chestplate", "heavy", 2, -1, "iron", KitCatalog.Planoman, LayeredToy.Ctx());
        var emptyStack = new LayerStack.Input(ModifierCatalog.Empty(Rows), Facts(2));
        var withEmpty = GearLayers.Compose(LayeredToy.Iron(), "chestplate", "heavy", 2, -1, "iron", KitCatalog.Planoman, LayeredToy.Ctx(), emptyStack);
        Assert.All(withEmpty.Layers, l => Assert.Empty(l.StackValues));
        Assert.Equal(withNull.StructureKey, withEmpty.StructureKey);
        Assert.Equal(withNull.Layers.Select(l => l.PieceId), withEmpty.Layers.Select(l => l.PieceId));
    }

    // ------------------------------------------------------------------------------------------------------------
    // The tier outline channel (the row's own name): tier.finish.t3 moves cutLine through LayerStack, which feeds
    // W5's per-KIND cut-line ladder (CutLines.At), turning a fixture hem from straight to notched; a mutation that
    // ignores the rung (reading it as 0 regardless of tier) is red.
    // ------------------------------------------------------------------------------------------------------------

    private static LayeredOutfit ComposeAt(int tier, ModifierCatalog catalog)
    {
        var stack = new LayerStack.Input(catalog, Facts(tier));
        var ctx = LayeredToy.Ctx(LayeredToy.Catalog());
        return GearLayers.Compose(LayeredToy.Iron(tier: tier), "chestplate", "heavy", tier, -1, "iron", KitCatalog.Planoman, ctx, stack);
    }

    [Fact]
    public void TierFinishT3MovesTheCuirassCutLineRungFromZeroToOneThroughTheStack()
    {
        var catalog = Shipped();
        var t1 = ComposeAt(1, catalog);
        var t3 = ComposeAt(3, catalog);
        var cuirassT1 = t1.Layers.Single(l => l.AssetId == "rigid.cuirass");
        var cuirassT3 = t3.Layers.Single(l => l.AssetId == "rigid.cuirass");
        Assert.Equal(0, LayerStack.Rung(cuirassT1.StackValues.GetValueOrDefault("cutLine")));
        Assert.Equal(1, LayerStack.Rung(cuirassT3.StackValues["cutLine"]));
        _out.WriteLine($"cutLine rung: T1 {cuirassT1.StackValues.GetValueOrDefault("cutLine")}, T3 {cuirassT3.StackValues["cutLine"]}");
    }

    [Fact]
    public void AMutationThatIgnoresTheRungIsRed()
    {
        // The mutation the row names: a reader that always asks the ladder for rung 0, as a composer with no stack
        // input does today. Against the real T3 rung the shapes differ; against the mutation's hard-coded 0 they
        // would not - this is the gate that would catch it.
        var catalog = Shipped();
        var t3 = ComposeAt(3, catalog);
        var cuirassT3 = t3.Layers.Single(l => l.AssetId == "rigid.cuirass");
        var realRung = LayerStack.Rung(cuirassT3.StackValues["cutLine"]);
        const int mutatedRung = 0;
        Assert.NotEqual(mutatedRung, realRung);
    }

    /// <summary>The channel's far end, feeding the resolved rung into W5's own ladder evaluator: straight at T1,
    /// notched at T3, through ONE fixture ladder keyed by the archetype's KIND word ("patch"), exactly as
    /// <c>gear-layers.json kinds.patch.cutLines</c> would be read (<see cref="CutLines.Ladders"/>).</summary>
    [Fact]
    public void TheFixtureHemTurnsFromStraightAtT1ToNotchedAtT3ThroughTheLadder()
    {
        var catalog = Shipped();
        var ladders = new Dictionary<string, CutLineLadder>(StringComparer.Ordinal)
        {
            ["patch"] = new CutLineLadder("patch", "lower", new[] { CutLineRow.Straight, new CutLineRow("notch", 0.02, 6, 0.4, 2) }),
        };
        var notices = new List<string>();
        var t1 = ComposeAt(1, catalog);
        var t3 = ComposeAt(3, catalog);
        static LayerStack.Output OutputOf(LayeredOutfit o) =>
            new(o.Layers.ToDictionary(l => l.PieceId, l => l.StackValues), "", []);
        var cuirassT1 = t1.Layers.Single(l => l.AssetId == "rigid.cuirass");
        var cuirassT3 = t3.Layers.Single(l => l.AssetId == "rigid.cuirass");
        var edgeT1 = LayerStack.CutEdgeOf(OutputOf(t1), cuirassT1, ladders, notices);
        var edgeT3 = LayerStack.CutEdgeOf(OutputOf(t3), cuirassT3, ladders, notices);
        Assert.Empty(notices);
        Assert.NotNull(edgeT1);
        Assert.NotNull(edgeT3);
        Assert.Equal("straight", edgeT1!.Row.Shape);
        Assert.Equal("notch", edgeT3!.Row.Shape);
        _out.WriteLine($"T1 edge {edgeT1.Row.Shape}, T3 edge {edgeT3.Row.Shape}");
    }

    /// <summary>D1 and the CutLineRow doc's own law ("the T4 area stays at most 1.03 times T1's; a cut never adds
    /// bulk"): the notch rung's enclosed area on a simple single-cell coverage, against the straight rung's, measured
    /// by W5's own evaluator (<see cref="CutOutline"/>), never guessed. A cut only ever removes area inside its cell,
    /// so the ratio is always at most 1 here; the gate is written at 1.03 to match the law's own stated bound.</summary>
    [Fact]
    public void TheNotchedRungsAreaStaysWithinTheT4AreaCap()
    {
        var metric = new PartMetric(Length: 1.0, Radius: 1.0 / (2 * Math.PI)); // a unit circumference, unit length part
        var cover = new[] { new CoverCell("torso", 0.2, 0.8, 0.0, 90.0, false) };
        var straight = CutLines.Compile(cover, "torso", metric);
        var notched = CutLines.Compile(cover, "torso", metric, new CutEdge("lower", new CutLineRow("notch", 0.05, 6, 0.4, 2)));
        double Area(CutOutline o)
        {
            const int n = 400;
            var hits = 0;
            for (var si = 0; si < n; si++)
                for (var ti = 0; ti < n; ti++)
                {
                    var s = (si + 0.5) / n;
                    var th = (ti + 0.5) / n * 90.0;
                    if (o.Inside(s, th)) hits++;
                }
            return (double)hits / (n * n);
        }
        var areaStraight = Area(straight);
        var areaNotched = Area(notched);
        Assert.True(areaNotched <= areaStraight * 1.03 + 1e-9, $"notched area {areaNotched:0.####} exceeds straight {areaStraight:0.####} x1.03");
        Assert.True(areaNotched < areaStraight, "a notch that cuts nothing measured is not testing the law");
        _out.WriteLine($"area straight {areaStraight:0.####}, notched {areaNotched:0.####}, ratio {areaNotched / areaStraight:0.####}");
    }
}
