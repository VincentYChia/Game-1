using System.Text.Json.Nodes;
using Game1.Core.Data;
using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// ROW IT6, ACCESSORIES AS JEWELLERY FAMILIES (PLAN review4 section 4 row IT6; PLAN_DELTA sections 2-3 hold for it).
/// gear-layers.json's <c>props</c> now carries <c>accessory.ring</c>, <c>accessory.amulet</c> and
/// <c>accessory.bracelet</c>, each a thin ribbon band (the drape kind) closed in a ring of seats round its host word's
/// own part and s (visual-designs.json hosts._roots.body: finger = the hand's own equator, cuff = arm s 0.85-1.00,
/// collar = neck s 0-0.2); GearLook.Accessory reads the map on the layered path and composes it through
/// <see cref="GearLayers.ComposeWorn"/>, falling back to the revision-3 kit piece (D21) when the subtype names no
/// family or the family fails to compose.
///
/// DONE WHEN (PLAN's words): ring, amulet and bracelet draw from families on every people
/// (<see cref="RingAmuletAndBraceletDrawFromFamiliesOnEveryPeople"/>); the circlet drill passes as rows, with
/// <c>git diff -- '*.cs'</c> empty (<see cref="TheCircletDrillPassesAsRowsAlone"/>: a circlet is added to a SCRATCH copy
/// of the shipped gear-layers.json as one more props entry and one more asset, in the SAME shape as the three shipped
/// families, and composes on every people with no change to any .cs file - gear-looks.json's accessorySubtypes is not
/// this row's to touch, so no real circlet subtype or item exists yet, as PLAN_DELTA 3's "never key a row on one item"
/// already keeps true of ring, amulet and bracelet too).
/// </summary>
public class AccessoryJewelFamilyTests(ITestOutputHelper output)
{
    private static readonly string[] Races = ["planoman", "arval", "nerrus", "solteria", "versyn"];

    private static string Root => LookConfigTests.Root;

    private static GearDetailsConfig Details(string root) => GearDetailsConfig.Load(root).Config!;

    /// <summary>The shipped context with the real (post-IT6) gear-layers.json loaded as a <see cref="GearLayersCatalog"/>
    /// on the layered path, from a content root (the real tree by default, or a scratch copy for the circlet drill).</summary>
    private static LookContext LayeredCtx(string root)
    {
        var layers = GearLayersConfig.Load(root).Config!;
        var kit = KitCatalog.Load(root).Config!;
        var details = Details(root);
        var looks = GearLooksConfig.Load(root).Config;
        var (catalog, notices) = GearLayersCatalog.Create(layers, kit, details, looks);
        Assert.Empty(notices);
        return LookTestKit.Make(kit).WithPaths(GearPathMode.Layered, HeldPathMode.Legacy, details, catalog);
    }

    private static EquipmentItem Accessory(string subtype) => LookTestKit.Plain($"test:{subtype}", "accessory", subtype);

    /// <summary>Each family's own visual slot (review finding, fix pass S2.IT6-fix): the ring seats at the finger, the
    /// amulet at the neck, the bracelet at the wrist - gear-layers.json's archetype now declares "slot" on jewel.ring
    /// and jewel.amulet (jewel.bracelet's omission already defaulted correctly to WRIST), so GearLook.Accessory's
    /// <c>instance.Params["slot"]</c> read (GearLook.cs) carries the right visual slot per family instead of always
    /// falling through to its hardcoded "WRIST" default.</summary>
    private static readonly Dictionary<string, string> ExpectedSlot = new(StringComparer.Ordinal)
    {
        ["ring"] = "FINGER", ["amulet"] = "NECK", ["bracelet"] = "WRIST",
    };

    [Fact]
    public void RingAmuletAndBraceletDrawFromFamiliesOnEveryPeople()
    {
        var ctx = LayeredCtx(Root);
        foreach (var subtype in new[] { "ring", "amulet", "bracelet" })
        {
            var item = Accessory(subtype);
            foreach (var race in Races)
            {
                var result = GearLook.For(item, "accessory", ctx, race);
                output.WriteLine($"[it6] {subtype} on {race}: family={result.Family} pieces={result.Pieces.Count} " +
                                 $"piece0={(result.Pieces.Count > 0 ? result.Pieces[0].PieceId : "(none)")} slot={(result.Pieces.Count > 0 ? result.Pieces[0].Slot : "(none)")} " +
                                 $"notices={string.Join(" | ", result.Notices)}");
                Assert.Equal("jewel." + subtype, result.Family);
                Assert.Single(result.Pieces);
                Assert.DoesNotContain("placeholder", result.Pieces[0].PieceId, StringComparison.Ordinal);
                Assert.InRange(result.Pieces[0].Tier, 1, 4);
                Assert.Equal(ExpectedSlot[subtype], result.Pieces[0].Slot);
                Assert.DoesNotContain(result.Notices, n => n.Contains("drawn as the placeholder", StringComparison.Ordinal)
                                                         || n.Contains("drawn as the kit piece", StringComparison.Ordinal));
            }
        }
    }

    /// <summary>Legacy (GearPath Legacy, the default LookContext) is untouched: an accessory still draws the revision-3
    /// kit piece exactly as before IT6, so no legacy accessory look moves a byte.</summary>
    [Fact]
    public void LegacyAccessoriesAreUntouched()
    {
        var ctx = LookTestKit.Shipped.Value;
        Assert.Equal(GearPathMode.Legacy, ctx.GearPath);
        foreach (var subtype in new[] { "ring", "amulet", "bracelet" })
        {
            var result = GearLook.For(Accessory(subtype), "accessory", ctx, KitCatalog.Planoman);
            Assert.Single(result.Pieces);
            Assert.Equal("acc." + subtype, result.Pieces[0].PieceId);
            Assert.Equal(0, result.Pieces[0].Tier);
            Assert.Equal("", result.Pieces[0].Stratum);
        }
    }

    /// <summary>A subtype the props map does not name (and the kit holds no piece for either) still falls through to the
    /// placeholder, on the layered path exactly as on legacy: the new dispatch changes nothing for what it does not
    /// name.</summary>
    [Fact]
    public void AnUnmappedSubtypeStillDrawsThePlaceholder()
    {
        var ctx = LayeredCtx(Root);
        var result = GearLook.For(Accessory("unknown-subtype"), "accessory", ctx, KitCatalog.Planoman);
        Assert.Single(result.Pieces);
        Assert.Equal(GearLook.PlaceholderId("accessory"), result.Pieces[0].PieceId);
        Assert.Contains(result.Notices, n => n.Contains("has no piece", StringComparison.Ordinal));
    }

    // ---- the circlet drill (PLAN's second done-when clause) ----------------------------------------------------------

    /// <summary>A scratch content root: the shipped Definitions.JSON, with gear-layers.json's text replaced by
    /// <paramref name="layersText"/> (never written to the real tree).</summary>
    private static string Scratch(string layersText)
    {
        var dir = Directory.CreateTempSubdirectory("it6_circlet_").FullName;
        var defs = Directory.CreateDirectory(Path.Combine(dir, "Definitions.JSON")).FullName;
        foreach (var file in Directory.GetFiles(Path.Combine(Root, "Definitions.JSON")))
            File.Copy(file, Path.Combine(defs, Path.GetFileName(file)));
        File.WriteAllText(Path.Combine(defs, GearLayersConfig.LayersFile), layersText);
        return dir;
    }

    /// <summary>The shipped gear-layers.json text, with ONE more props entry and ONE more asset added by a JsonNode
    /// edit (never by hand-splicing text), in exactly the ring/amulet/bracelet families' own shape: a closed ring of
    /// drape seats round the <c>head</c> blob's own equator (the circlet's host word is <c>brow</c>; PLAN_DELTA 3: the
    /// JSON decides a look, so the drill adds fields a family already uses, never a new kind, a new path or a new tag).
    /// </summary>
    private static string ShippedPlusCirclet()
    {
        var root = (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(Root, "Definitions.JSON", GearLayersConfig.LayersFile)))!;
        var assets = (JsonObject)root["assets"]!;
        var seats = new JsonArray();
        foreach (var theta in new[] { 0, 45, 90, 135, 180, 225, 270, 315, 360 })
            seats.Add(new JsonObject { ["part"] = "head", ["s"] = 0, ["theta"] = theta });
        assets["jewel.circlet"] = new JsonObject
        {
            // Row W6's convention (the same one the three shipped jewel.* assets use): standoff is <f>r of the
            // archetype's own "host" word in bulk.hostRadius (GearLayersConfig.RowKeys), never a plan-unit literal
            // (RelativeBulkTests.NoAbsoluteThicknessLiteralIsLeft holds the shipped file to none; this drill's scratch
            // copy follows the same rule on principle, though its own file is not that test's target). width is not a
            // RowKeys key (a ribbon kind's width is a gearScale extent, kinds.drape's own default is a plain number
            // too), so it stays plain.
            ["kind"] = "drape", ["stratum"] = "over", ["host"] = "head", ["cover"] = new JsonArray("head"),
            ["width"] = 0.012, ["standoff"] = "0.02r", ["seats"] = seats,
            ["children"] = new JsonArray(new JsonObject { ["m"] = "setting", ["variant"] = "cabochon", ["at"] = "point.brow" }),
        };
        ((JsonObject)root["props"]!)["accessory.circlet"] = "jewel.circlet";
        return root.ToJsonString();
    }

    /// <summary>Before the drill's two rows exist, <c>jewel.circlet</c> is not an archetype the catalog has: composing
    /// it is the stand-in MISS (D21), never a silent skip, on the unmodified shipped file.</summary>
    [Fact]
    public void BeforeTheDrillCircletIsNotAnArchetype()
    {
        var layers = GearLayersConfig.Load(Root).Config!;
        Assert.DoesNotContain("jewel.circlet", layers.Assets.Keys);
    }

    /// <summary>THE DRILL: with the shipped file plus the one props entry and the one asset above - rows only, no .cs
    /// touched to make this pass - a circlet composes a real (non-placeholder) ribbon band on every people.</summary>
    [Fact]
    public void TheCircletDrillPassesAsRowsAlone()
    {
        var scratchRoot = Scratch(ShippedPlusCirclet());
        try
        {
            var layers = GearLayersConfig.Load(scratchRoot).Config!;
            Assert.Contains("jewel.circlet", layers.Assets.Keys);
            var kit = KitCatalog.Load(scratchRoot).Config!;
            var details = Details(scratchRoot);
            var looks = GearLooksConfig.Load(scratchRoot).Config;
            var (catalog, notices) = GearLayersCatalog.Create(layers, kit, details, looks);
            Assert.Empty(notices);
            var ctx = LookTestKit.Make(kit).WithPaths(GearPathMode.Layered, HeldPathMode.Legacy, details, catalog);
            foreach (var race in Races)
            {
                var instance = GearLayers.ComposeWorn("jewel.circlet", "prop", "gold", 2, race, null, ctx);
                output.WriteLine($"[it6] circlet on {race}: kind={instance.Kind} pieceId={instance.PieceId} cover={instance.Cover.Count}");
                Assert.NotEqual(GearLayers.PlaceholderKind, instance.Kind);
            }
        }
        finally
        {
            Directory.Delete(scratchRoot, recursive: true);
        }
    }
}
