using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// humanoid-kit.json (people spec 3.1, D54 strict; W0d): the catalog, its D84 resolution and its lints, on the
/// shipped kit and on fixtures made from it by one edit each. Every lint is shown green on the shipped file and
/// red on its fixture, so none of them can pass by being unable to fail.
///
/// What these hold, and the mutation that turns each red:
/// - The shipped kit loads with zero notices (add an unknown key, or break any rule below in the file: red).
/// - Every family has steps 1-4, every referenced piece exists exactly once and every piece's slot resolves
///   (delete a piece a family names, or define one twice: red).
/// - The slot lints (D84): a SHOULDERS piece is in group shoulder (fixture: a lame with no group), shoulders and
///   chest hems belong to a chestplate family, a replacement inherits slot, layer and group but never material or
///   surface (make SlotOf ignore the replacement: the typed inheritance rows go red).
/// - The layering lints (D72, D80): t &gt;= tMin, t &gt;= k/4 + 0.004 across a base join, d &gt;= bandMin, and a
///   step-added seated part's standoff plus depth &gt;= visibleStep (fixtures: a 0.010 shell, revision 0's 0.006
///   hemband, a leg shell under its join's bulge, a flush seated plate).
/// - No borrowing (T14's signature half): fixtures, a light variant that adds padded's second pad, and a heavy
///   step-2 variant with the great pauldron.
/// - Cuts carve a MASS form (fixture: a piece that is only a cut).
/// - BindIsTheRotatedHang (fixture: revision 0's hanging arm) and TonesAreQuiet (fixture: a 0.50 tone).
/// - A piece id defined twice is an error: both definitions invalid, one notice (T19's strict half).
/// - A missing or broken file is ONE warning and no kit (capsule mode, D61); nothing throws.
///
/// Revision 3 (S1a, T42's catalog rows; spec 3.1.10, 3.1.12): the species-tree schema and its lints, on the shipped
/// kit (Planoman alone, every root number as revision 2 left it) and on fixtures/humanoid-kit-races.json, a toy race
/// carrying every key the spec names, which loads with zero notices so every lint is shown green on a real race too.
/// Each lint is then broken once on that fixture and must be seen: a renamed (removed) torso, a re-jointed bone, an
/// orphan added bone, a bind that is not the turned hang, a tone at 0.50 (green on a rich race, red there at 0.51), a
/// rich race no richer than Planoman, a feature piece owned by another race, two player races, a hum surface on a race
/// piece, a fit naming a missing family, a non-key part with a join, a name-feature part without lod2, an any-of set
/// both of whose members an outside hide rule removes (and the visor-style set whose member hides the other, green),
/// a worn prop neither replaced nor asBuilt, a playerBuilds entry naming no build, a build with no hit, and weights
/// summing to 0.9. fixtures/humanoid-kit-rev2.json and rev2-base-rows.json are S1b's inputs, captured before S1a's
/// edit: their content hashes are typed here, so neither can drift from what was captured.
///
/// S7a (the heroic G) re-typed the shipped half: kitVersion 2, and ShippedKitCarriesTheSchemaAndG (S1a's "no number
/// moved", which S7a's own edit moves on purpose) pins G, the canon block, every build's restLeg and measured hit
/// height, and every other root table as revision 2 left it.
/// </summary>
public class KitCatalogTests
{
    private readonly ITestOutputHelper _out;

    public KitCatalogTests(ITestOutputHelper output) => _out = output;

    private static KitCatalog Shipped
    {
        get
        {
            var (kit, warning, _) = KitCatalog.Load(LookConfigTests.Root);
            Assert.Null(warning);
            return kit!;
        }
    }

    private static JsonObject ShippedJson => LookConfigTests.ShippedJson(KitCatalog.FileName);

    /// <summary>The shipped kit with one edit, parsed.</summary>
    private static KitCatalog Fixture(Action<JsonObject> edit)
    {
        var json = ShippedJson;
        edit(json);
        return KitCatalog.Parse(json.ToJsonString());
    }

    private static JsonObject Piece(JsonObject kit, string id)
        => kit["pieces"]!.AsArray().OfType<JsonObject>().Single(p => (string?)p["id"] == id);

    private static JsonObject Family(JsonObject kit, string slot, string name) => kit["families"]![slot]![name]!.AsObject();

    private void AssertNoticeLike(KitCatalog kit, string fragment)
    {
        foreach (var n in kit.Notices) _out.WriteLine(n);
        Assert.Contains(kit.Notices, n => n.Contains(fragment, StringComparison.Ordinal));
    }

    // ---- the shipped kit ------------------------------------------------------------------------------

    [Fact]
    public void ShippedKitLoadsWithNoNotices()
    {
        var (kit, warning, notices) = KitCatalog.Load(LookConfigTests.Root);
        foreach (var n in notices) _out.WriteLine(n);
        Assert.Null(warning);
        Assert.NotNull(kit);
        Assert.Empty(notices);
        // kitVersion 2 since S7a (spec 3.1, D100): the heroic G is the base and the canonical frame maps every piece onto
        // it, so a piece's numbers mean something else than at version 1 and every cached revision-2 mesh is refused once.
        Assert.Equal(2, kit!.KitVersion);
    }

    /// <summary>
    /// Spec 3.1.7's family table, and every family's steps 1-4. Revision 3 (S7c, spec 3.1.12) added the race-only
    /// families (a `races` list: the Versyn's wrap, strap, brow plate, shin wraps, guards and anklets, the Nerrus's hood,
    /// circlet, guards and visor) into the same slot dictionaries, so the typed key rows compare the families NO race
    /// owns (every Planoman and every item's own family, still exactly 3.1.7's) and the race-only ones are listed apart;
    /// the step rows run on EVERY family, race-only ones included, because D17's "tier carries structure" holds for a
    /// Versyn's wrap as for a helmet (FX2-2S's re-type). Fixtures that turn it red: a race-only family left without a
    /// `races` list (the 3.1.7 row gains a key), a race-only family that loses its step 4, or one whose step 2 repeats
    /// step 1.
    /// </summary>
    [Fact]
    public void EveryFamilyHasStepsOneToFour()
    {
        var kit = Shipped;
        static string[] Common(IReadOnlyDictionary<string, KitFamily> fams) => fams.Where(kv => kv.Value.Races.Count == 0).Select(kv => kv.Key).ToArray();
        // Spec 3.1.7: five chest families (padded and mail are both medium), four of every other slot.
        Assert.Equal(new[] { "chestplate", "helmet", "gauntlets", "leggings", "boots" }, kit.Families.Keys);
        Assert.Equal(new[] { "robes", "light", "padded", "mail", "heavy" }, Common(kit.Families["chestplate"]));
        foreach (var slot in new[] { "helmet", "gauntlets", "leggings", "boots" })
            Assert.Equal(new[] { "robes", "light", "medium", "heavy" }, Common(kit.Families[slot]));
        // Spec 3.1.12: the ten race-only families, each owned by its one race.
        var raceOnly = kit.Families.SelectMany(kv => kv.Value.Where(f => f.Value.Races.Count > 0)
                                         .Select(f => $"{kv.Key}.{f.Key}:{string.Join("+", f.Value.Races)}")).ToArray();
        Assert.Equal(new[] { "helmet.versyn.wrap:versyn", "helmet.versyn.strap:versyn", "helmet.versyn.browplate:versyn",
                             "helmet.nerrus.hooddown:nerrus", "helmet.nerrus.circlet:nerrus", "helmet.nerrus.guards:nerrus",
                             "helmet.nerrus.visor:nerrus", "leggings.versyn.wraps:versyn", "leggings.versyn.guards:versyn",
                             "boots.versyn.anklets:versyn" }, raceOnly);
        foreach (var f in kit.Families.Values.SelectMany(x => x.Values))
        {
            Assert.Null(f.InvalidReason);
            Assert.Equal(new[] { 1, 2, 3, 4 }, f.Steps.Keys.OrderBy(k => k));
            // Tier carries structure (D17): every step changes the piece set.
            for (var k = 2; k <= 4; k++)
                Assert.False(kit.PiecesFor(f, k - 1, -1).SequenceEqual(kit.PiecesFor(f, k, -1)), $"{f.EquipSlot}.{f.Name} step {k}");
        }
    }

    [Fact]
    public void EveryReferencedPieceExistsOnce()
    {
        var kit = Shipped;
        var json = ShippedJson;
        var authored = json["pieces"]!.AsArray().OfType<JsonObject>().Where(p => p.ContainsKey("id")).Select(p => (string)p["id"]!).ToArray();
        Assert.Equal(authored.Length, authored.Distinct().Count());
        foreach (var f in kit.Families.Values.SelectMany(x => x.Values))
            for (var step = 1; step <= 4; step++)
            {
                var variants = f.VariantsAt(step);
                var indices = variants.Count == 0 ? new[] { -1 } : Enumerable.Range(0, variants.Count).ToArray();
                foreach (var v in indices)
                    foreach (var id in kit.PiecesFor(f, step, v))
                        Assert.True(kit.Pieces.TryGetValue(id, out var p) && p.InvalidReason is null, $"{f.EquipSlot}.{f.Name} step {step} v{v}: {id}");
            }
        foreach (var id in kit.Hair.Values.Concat(kit.Beards.Values).SelectMany(x => x)) Assert.True(kit.Pieces.ContainsKey(id), id);
        // The pieces the look functions name by formula exist: the tabard, its flaps and an emblem per shape.
        foreach (var id in new[] { "faction.tabard", "faction.tabard.flap.R", "faction.tabard.flap.L", "prop.pack", "prop.strawhat",
                                   "prop.apron", "prop.apron.flap.L", "prop.softcap", "acc.amulet", "acc.bracelet", "acc.ring" })
            Assert.True(kit.Pieces.ContainsKey(id), id);
        foreach (var shape in new[] { "circle", "triangle", "square", "diamond", "star", "cross", "crescent", "chevron" })
        {
            Assert.True(kit.Pieces.ContainsKey($"faction.emblem.{shape}"), shape);
            Assert.True(kit.Pieces.ContainsKey($"faction.emblem.{shape}.back"), shape + ".back");
        }
    }

    [Fact]
    public void EveryPieceSlotResolves()
    {
        var kit = Shipped;
        foreach (var p in kit.Pieces.Values)
        {
            Assert.Null(p.InvalidReason);
            Assert.Contains(p.Slot, KitCatalog.SlotOrder);
        }
        _out.WriteLine($"{kit.Pieces.Count} pieces resolved");
    }

    // ---- D84: slots, inheritance, exemption -------------------------------------------------------------

    [Theory]
    // A replacement inherits slot, layer and group from what it replaces (spec 3.1.7, D84) ...
    [InlineData("pauldron.great.R", "SHOULDERS", 4, "shoulder", "body")]
    [InlineData("couter.great.L", "FOREARMS", 4, "gauntlets", "trim")]
    [InlineData("trousers.billow.R", "LEGS", 1, null, "body")]
    [InlineData("legs.padded.puff.L", "LEGS", 1, null, "body")]
    [InlineData("boot.cuff.great.R", "FEET", 4, null, "trim")]
    // ... unless its row restates them: the plate sleeve restates UPPER_ARMS, the tassets their groups and layer.
    [InlineData("plate.sleeve.R", "UPPER_ARMS", 1, null, "body")]
    [InlineData("plate.tasset.F.L", "WAIST", 4, "hem.front", "body")]
    [InlineData("poleyn.broad.R", "LEGS", 4, "shin", "trim")]
    // The table defaults: a gauntlets piece on the hand blob is HANDS, on the forearm FOREARMS.
    [InlineData("glove.studs.R", "HANDS", 4, "gauntlets", "trim")]
    [InlineData("knuckle.ridge.L", "HANDS", 4, "gauntlets", "trim")]
    [InlineData("vambrace.R", "FOREARMS", 4, "gauntlets", "body")]
    [InlineData("tunic.hemband", "TORSO", 3, null, "trim")]
    [InlineData("hood.peak", "HEAD", 4, null, "body")]
    [InlineData("sabaton.wing.L", "FEET", 4, null, "body")]
    public void SlotsResolveByD84(string id, string slot, int layer, string? group, string surface)
    {
        var p = Shipped.Pieces[id];
        Assert.Equal(slot, p.Slot);
        Assert.Equal(layer, p.Layer);
        Assert.Equal(group, p.Group);
        Assert.Equal(surface, p.Surface);
    }

    [Fact]
    public void AReplacementNeverInheritsMaterialOrSurface()
    {
        var kit = Shipped;
        // The arming sleeve is always cloth_padded (D18); the plate sleeve that replaces it is the item's metal.
        Assert.Equal("cloth_padded", kit.Pieces["arming.sleeve.R"].Material);
        Assert.Null(kit.Pieces["plate.sleeve.R"].Material);
        // The couter is trim and the great couter restates trim; the fauld band is body and the tassets body.
        Assert.Equal("body", kit.Pieces["plate.fauld"].Surface);
        Assert.Equal(3, kit.Pieces["plate.fauld"].Layer);
        Assert.Equal(4, kit.Pieces["plate.tasset.O.R"].Layer);
    }

    [Fact]
    public void ASlotLintSeesAGrouplessLame()
    {
        Assert.Empty(Shipped.Notices);
        // T13's fixture, refused here so it can never be counted as body by accident: a lame with no group.
        var kit = Fixture(j => Piece(j, "pauldron.lame.X").Remove("group"));
        AssertNoticeLike(kit, "pieces[pauldron.lame.R]: a SHOULDERS piece must be in hide group shoulder");
    }

    [Fact]
    public void ASlotThatDoesNotResolveIsInvalid()
    {
        // A piece outside every family with no slot written has nothing to resolve from (D84).
        var kit = Fixture(j => Piece(j, "acc.ring").Remove("slot"));
        AssertNoticeLike(kit, "pieces[acc.ring]: invalid: its visual slot does not resolve");
        Assert.NotNull(kit.Pieces["acc.ring"].InvalidReason);
    }

    [Fact]
    public void ShouldersAndChestHemsComeFromTheChest()
    {
        // Smaller call 5: a leggings piece put in a chest hem's group is refused.
        var kit = Fixture(j => Piece(j, "fauld.X")["group"] = "hem.front");
        AssertNoticeLike(kit, "chest hems (hem.front) belong to a chestplate family");
    }

    [Fact]
    public void ExemptionIsBySlotNeverByGroup()
    {
        var kit = Shipped;
        Assert.True(kit.IsExempt(kit.Pieces["pauldron.great.R"]));      // SHOULDERS
        Assert.True(kit.IsExempt(kit.Pieces["pauldron.lame.L"]));
        Assert.True(kit.IsExempt(kit.Pieces["acc.bracelet"]));          // WRIST
        Assert.True(kit.IsExempt(kit.Pieces["acc.ring"]));              // FINGER
        Assert.True(kit.IsExempt(kit.Pieces["vambrace.R"]));            // the gauntlets equipment slot
        Assert.True(kit.IsExempt(kit.Pieces["wraps.bell.L"]));
        Assert.False(kit.IsExempt(kit.Pieces["plate.torso"]));
        Assert.False(kit.IsExempt(kit.Pieces["robe.mantle"]));          // group mantle, TORSO: not exempt
        Assert.False(kit.IsExempt(kit.Pieces["robe.mantle.bell.R"]));
        Assert.False(kit.IsExempt(kit.Pieces["acc.amulet"]));           // NECK
        Assert.False(kit.IsExempt(kit.Pieces["mail.tippet.R"]));        // UPPER_ARMS
        Assert.True(kit.Pieces["faction.tabard"].VillagerOnly);
        Assert.True(kit.Pieces["prop.pack"].VillagerOnly);
        Assert.False(kit.Pieces["plate.torso"].VillagerOnly);
    }

    [Fact]
    public void FirstPersonCellsFollowTheSlot()
    {
        var kit = Shipped;
        Assert.True(kit.Pieces["robe.sleeve.R"].FirstPerson);          // UPPER_ARMS shows (D37)
        Assert.True(kit.Pieces["gauntlet.block.L"].FirstPerson);
        Assert.False(kit.Pieces["pauldron.R"].FirstPerson);             // SHOULDERS hides
        Assert.False(kit.Pieces["robe.mantle.bell.R"].FirstPerson);     // TORSO hides
        Assert.False(kit.Pieces["padded.puff.R"].FirstPerson);          // UPPER_ARMS, overridden to hide (O10C-6)
        Assert.False(kit.Pieces["mail.tippet.L"].FirstPerson);
    }

    // ---- the families -------------------------------------------------------------------------------

    [Fact]
    public void PiecesForAppliesStepsReplacementsAndVariants()
    {
        var kit = Shipped;
        var heavy = kit.Families["chestplate"]["heavy"];
        var t2 = kit.PiecesFor(heavy, 2, 0);
        Assert.Contains("arming.sleeve.R", t2);
        Assert.Contains("plate.fauld", t2);
        Assert.Contains("plate.gorget", t2);
        var t3 = kit.PiecesFor(heavy, 3, 0);
        Assert.DoesNotContain("arming.sleeve.R", t3);
        Assert.Contains("plate.sleeve.R", t3);
        Assert.Contains("plate.sleeve.L", t3);
        Assert.DoesNotContain("plate.fauld", t3);
        Assert.Contains("plate.tasset.F.L", t3);
        Assert.Contains("plate.tasset.O.R", t3);
        // Step 4's v1 (minStep 4): one great pauldron, on the left; the right keeps the step-3 pauldron and lames.
        Assert.Equal(new[] { "v0" }, kit.Families["chestplate"]["heavy"].VariantsAt(3).Select(v => v.Id));
        Assert.Equal(new[] { "v0", "v1" }, heavy.VariantsAt(4).Select(v => v.Id));
        var v1 = kit.PiecesFor(heavy, 4, 1);
        Assert.Contains("pauldron.great.L", v1);
        Assert.Contains("pauldron.haute.L", v1);
        Assert.DoesNotContain("pauldron.great.R", v1);
        Assert.DoesNotContain("pauldron.haute.R", v1);
        Assert.Contains("pauldron.R", v1);
        Assert.Contains("pauldron.lame2.R", v1);
        // Robes leggings: the billow REPLACES the loose trousers at step 3 (nothing rigid is added under a robe).
        var robes = kit.Families["leggings"]["robes"];
        Assert.Contains("trousers.loose.R", kit.PiecesFor(robes, 2, -1));
        Assert.DoesNotContain("trousers.loose.R", kit.PiecesFor(robes, 3, -1));
        Assert.Contains("trousers.billow.L", kit.PiecesFor(robes, 3, -1));
        // Light chest: one pad, never two (D82).
        var light = kit.Families["chestplate"]["light"];
        Assert.Equal(3, light.VariantsAt(1).Count);
        Assert.Contains("pad.light.L", kit.PiecesFor(light, 1, 2));
        Assert.DoesNotContain("pad.light.R", kit.PiecesFor(light, 1, 2));
        Assert.DoesNotContain(kit.PiecesFor(light, 1, 0), id => id.StartsWith("pad.", StringComparison.Ordinal));
        Assert.Equal(kit.PiecesFor(light, 4, 1).Distinct().Count(), kit.PiecesFor(light, 4, 1).Count);
    }

    [Fact]
    public void NoBorrowing()
    {
        Assert.Empty(Shipped.Notices);
        // T14's fixtures: a light variant that adds a second pad (padded's signature) ...
        var light = Fixture(j => Family(j, "chestplate", "light")["variants"]![1]!["add"]!.AsArray().Add("pad.medium.double.R"));
        AssertNoticeLike(light, "the signature of chestplate.padded");
        // ... and a heavy step-2 variant with the great pauldron (a step-4 piece claimed at step 2).
        var heavy = Fixture(j => Family(j, "chestplate", "heavy")["variants"]!.AsArray()
            .Add(new JsonObject { ["id"] = "v2", ["add"] = new JsonArray("pauldron.great.R"), ["remove"] = new JsonArray(), ["minStep"] = 2 }));
        AssertNoticeLike(heavy, "variants.v2: adds 'pauldron.great.R', a step-4 piece, from step 2");
    }

    [Fact]
    public void AStepThatAddsNothingIsSeen()
    {
        var kit = Fixture(j => Family(j, "boots", "heavy")["steps"]!["2"] = new JsonArray());
        AssertNoticeLike(kit, "families.boots.heavy: step 2 adds and replaces nothing");
    }

    // ---- the layering lints -------------------------------------------------------------------------

    [Fact]
    public void AThinShellIsSeen()
    {
        var kit = Fixture(j => Piece(j, "tunic.torso")["parts"]![0]!["t"] = 0.010);
        AssertNoticeLike(kit, "pieces[tunic.torso]: shell on torso is 0.01 thick at s 0, under tMin 0.014");
    }

    [Fact]
    public void AShellUnderAJoinsBulgeIsSeen()
    {
        // t >= k/4 + 0.004 across a base join: the leg's join to the torso has k 0.04 (needs 0.014). tMin is
        // lowered in the fixture so only the join rule can see a 0.012 trouser.
        var kit = Fixture(j =>
        {
            j["layering"]!["tMin"] = 0.010;
            Piece(j, "trousers.X")["parts"]![0]!["t"] = 0.012;
        });
        AssertNoticeLike(kit, "pieces[trousers.X]: shell on leg.X is 0.012 thick where it crosses a join of k 0.04 at s 0, under k/4 + 0.004 = 0.014");
        Assert.DoesNotContain(kit.Notices, n => n.Contains("under tMin", StringComparison.Ordinal));
    }

    [Fact]
    public void Revision0sHembandIsSeen()
    {
        // T4's fixture: revision 0's tunic.hemband stood 0.006 proud, under bandMin.
        var kit = Fixture(j => Piece(j, "tunic.hemband")["parts"]![0]!["d"] = 0.006);
        AssertNoticeLike(kit, "pieces[tunic.hemband]: band on torso stands 0.006 proud, under bandMin 0.015");
    }

    [Fact]
    public void AFlushSeatedStepPieceIsSeen()
    {
        // A step-added seated plate that stands 0.002 + 2 x 0.004 = 0.010 off the chest, under visibleStep 0.015.
        var kit = Fixture(j =>
        {
            var part = Piece(j, "mail.breast")["parts"]![0]!.AsObject();
            part["place"]!["standoff"] = 0.002;
            part["half"] = new JsonArray(0.004, 0.075, 0.085);
        });
        AssertNoticeLike(kit, "pieces[mail.breast]: stands 0.01 proud of its seat");
    }

    [Fact]
    public void SeatedProudReadsTheSeatDirection()
    {
        var kit = Shipped;
        double Proud(string id, int part = 0)
        {
            var f = kit.Pieces[id].Forms[part];
            return KitLints.SeatedProud(f, f.Place!)!.Value;
        }
        Assert.Equal(0.004 + 0.024, Proud("mail.breast"), 6);                     // slab, front: 2 x half.x
        Assert.Equal(0.006 + 2 * 0.034, Proud("pad.medium.R"), 6);                // step-2 pad
        Assert.Equal(0.004 + 0.020, Proud("wraps.tassel.R"), 6);                  // outer: 2 x half.z
        Assert.Equal(0.016 + 0.016, Proud("bracer.studs.L"), 6);                  // a stud: r + its tip (r)
        Assert.Equal(0.004 + 0.044 + 0.030, Proud("poleyn.wing.R"), 6);           // halfDepth written, then half.x
    }

    [Fact]
    public void TwoLayerOneShellsOnOneSpanAreSeen()
    {
        // A second layer-1 torso shell in the robes family.
        var kit = Fixture(j => Family(j, "chestplate", "robes")["steps"]!["2"]!.AsArray().Add("tunic.torso"));
        AssertNoticeLike(kit, "layer-1 shells robe.torso and tunic.torso share a span of torso");
    }

    // ---- cuts, ids, hide rules ----------------------------------------------------------------------

    [Fact]
    public void ACutWithNothingToCarveIsSeen()
    {
        Assert.Empty(Shipped.Notices);
        // The cut pieces of this kit each carve their one shell or blob (fact 71): hair.crop, hood.deep, cap.soft,
        // helm.open and prop.softcap. A piece that is only a cut has nothing MASS to carve.
        var kit = Fixture(j => Piece(j, "cap.soft")["parts"]!.AsArray().RemoveAt(0));
        AssertNoticeLike(kit, "pieces[cap.soft]: a cut has no MASS form to carve");
        var named = Fixture(j => Piece(j, "helm.open")["parts"]![1]!["in"] = "nothing");
        AssertNoticeLike(named, "('nothing' is not one)");
    }

    [Fact]
    public void APieceDefinedTwiceIsAnError()
    {
        // T19's strict half: both definitions are invalid and the error is one notice.
        var kit = Fixture(j => j["pieces"]!.AsArray().Add(JsonNode.Parse("""{ "id": "helm.nasal", "layer": 4, "surface": "body", "parts": [ { "kind": "slab", "place": { "anchor": "head" }, "half": [0.01, 0.01, 0.01] } ] }""")));
        Assert.Single(kit.Notices, n => n.Contains("'helm.nasal' is defined 2 times", StringComparison.Ordinal));
        Assert.NotNull(kit.Pieces["helm.nasal"].InvalidReason);
        // A one-sided definition of a mirrored pair's side collides too.
        var side = Fixture(j => j["pieces"]!.AsArray().Add(JsonNode.Parse("""{ "id": "glove.R", "layer": 2, "surface": "body", "parts": [ { "form": "shell", "base": "hand.R", "t": 0.014 } ] }""")));
        AssertNoticeLike(side, "'glove.R' is defined 2 times");
    }

    [Fact]
    public void AnEntryMissingARequiredKeyIsInvalidNotFatal()
    {
        var kit = Fixture(j => Piece(j, "helm.comb").Remove("parts"));
        AssertNoticeLike(kit, "(helm.comb): invalid");      // the notice names the entry
        Assert.NotNull(kit.Pieces["helm.comb"].InvalidReason);
        Assert.Null(kit.Pieces["helm.great"].InvalidReason);   // the rest of the kit still loads
        var fam = Fixture(j => Family(j, "boots", "light").Remove("weight"));
        Assert.NotNull(fam.Families["boots"]["light"].InvalidReason);
        AssertNoticeLike(fam, "families.boots.light: invalid");
    }

    [Fact]
    public void HideRulesReachAFixedPointInAnyOrder()
    {
        var kit = Shipped;
        var present = new[] { "helm.great", "helm.great.slit", "hair.crop", "hair.tail", "beard.full", "robe.panel.F.R", "poleyn.R",
                              "greave.flare.L", "tasset.R", "faction.tabard", "padded.lacing", "hood.mantle", "robe.mantle", "pauldron.R" };
        var a = kit.HiddenAmong(present);
        var b = kit.HiddenAmong(present.Reverse());
        Assert.Equal(a.OrderBy(x => x), b.OrderBy(x => x));
        foreach (var hidden in new[] { "hair.crop", "hair.tail", "beard.full", "poleyn.R", "greave.flare.L", "tasset.R", "padded.lacing",
                                       "robe.mantle", "hood.mantle" })
            Assert.Contains(hidden, a);
        Assert.DoesNotContain("helm.great", a);
        Assert.DoesNotContain("faction.tabard", a);
        Assert.DoesNotContain("pauldron.R", a);
        // A hidden hider hides nothing: the tabard hides the tunic's front hem, so the hem no longer hides the
        // leggings' fauld, which shows.
        Assert.Equal(new[] { "tunic.hem.F.R" }, kit.HiddenAmong(new[] { "faction.tabard", "tunic.hem.F.R", "fauld.R" }).ToArray());
        Assert.Equal(new[] { "fauld.R" }, kit.HiddenAmong(new[] { "tunic.hem.F.R", "fauld.R" }).ToArray());
        Assert.Empty(kit.HiddenAmong(new[] { "hair.crop", "robe.torso" }));
    }

    [Fact]
    public void AHideRuleCycleIsRefused()
    {
        Assert.All(Shipped.HideRules, r => Assert.Null(r.InvalidReason));
        var kit = Fixture(j => j["hideRules"]!.AsArray().Add(JsonNode.Parse("""{ "hider": "group:hair.top", "hides": ["group:cap"] }""")));
        AssertNoticeLike(kit, "a cycle");
        var named = Fixture(j => j["hideRules"]!.AsArray().Add(JsonNode.Parse("""{ "hider": "group:nobody", "hides": ["group:cap"] }""")));
        AssertNoticeLike(named, "'group:nobody' names no piece");
    }

    // ---- the bind and the tones ---------------------------------------------------------------------

    [Fact]
    public void BindIsTheRotatedHang()
    {
        var kit = Shipped;
        Assert.Empty(KitLints.BindIsTheRotatedHang(kit));
        // Revision 0's hanging arm (the base controls equal to hangCtrl, no A-pose) must fail.
        var base0 = kit.BaseCopy();
        var arm = base0["bones"]!.AsArray().OfType<JsonObject>().Single(b => (string?)b["id"] == "arm.R");
        arm["ctrl"] = new JsonArray(kit.HangCtrl.Select(c => (JsonNode)new JsonArray(c.X, c.Y, c.Z)).ToArray());
        var lines = KitLints.BindIsTheRotatedHang(base0, kit.HangCtrl, kit.BindSplayDeg);
        foreach (var l in lines) _out.WriteLine(l);
        Assert.Equal(3, lines.Count);     // every control but the shoulder pivot itself
        // ... and so must a splay in the wrong direction.
        Assert.NotEmpty(KitLints.BindIsTheRotatedHang(kit.BaseCopy(), kit.HangCtrl, -kit.BindSplayDeg));
    }

    [Fact]
    public void TonesAreQuiet()
    {
        var kit = Shipped;
        Assert.Empty(KitLints.TonesAreQuiet(kit));
        foreach (var t in kit.SkinTones.Concat(kit.HairTones))
            _out.WriteLine($"{t} s={LookColor.FromHex(t).ToHsv().S:0.000}");
        // T9's fixture tone, saturation 0.50, must fail.
        Assert.Single(KitLints.TonesAreQuiet(new[] { "#A07C60", "#B36060" }, kit.HairTones));
    }

    // ---- the file posture ---------------------------------------------------------------------------

    [Fact]
    public void AMissingOrBrokenFileIsOneWarningAndNoKit()
    {
        var (a, wa, na) = KitCatalog.Load(null);
        Assert.Null(a);
        Assert.NotNull(wa);
        Assert.Empty(na);
        var dir = Directory.CreateTempSubdirectory("kit-test");
        try
        {
            var (b, wb, _) = KitCatalog.Load(dir.FullName);                          // no Definitions.JSON
            Assert.Null(b);
            Assert.Contains("capsules", wb);
            Directory.CreateDirectory(Path.Combine(dir.FullName, "Definitions.JSON"));
            var path = Path.Combine(dir.FullName, "Definitions.JSON", KitCatalog.FileName);
            File.WriteAllText(path, "{ not json");
            var (c, wc, _) = KitCatalog.Load(dir.FullName);
            Assert.Null(c);
            Assert.NotNull(wc);
            var noBase = ShippedJson;
            noBase.Remove("base");                                                    // a top-level block is required
            File.WriteAllText(path, noBase.ToJsonString());
            var (d, wd, _) = KitCatalog.Load(dir.FullName);
            Assert.Null(d);
            Assert.Contains("base", wd);
            var wrongType = ShippedJson;
            wrongType["layering"] = "thin";                                           // a block of the wrong type
            File.WriteAllText(path, wrongType.ToJsonString());
            Assert.Null(KitCatalog.Load(dir.FullName).Config);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public void AnUnknownKeyIsOneNoticeAndProseIsSilent()
    {
        var kit = Fixture(j =>
        {
            Piece(j, "helm.comb")["colour"] = "red";
            Piece(j, "helm.comb")["_why"] = "prose";
            j["layering"]!["why"] = "prose";
        });
        Assert.Single(kit.Notices);
        AssertNoticeLike(kit, "colour: unknown key, ignored");
    }

    [Fact]
    public void KitExprEvaluatesTheSpecsNotation()
    {
        var r = new KitVec(0.090, 0.098, 0.084);
        Assert.True(KitExpr.TryEvaluate("R.x+0.016", r, out var a, out _));
        Assert.Equal(0.106, a, 9);
        Assert.True(KitExpr.TryEvaluate("(R.y+0.007)*sin(-40)", r, out var b, out _));
        Assert.Equal(0.105 * Math.Sin(-40 * Math.PI / 180), b, 9);
        Assert.True(KitExpr.TryEvaluate("-R.x-0.012", r, out var c, out _));
        Assert.Equal(-0.102, c, 9);
        Assert.False(KitExpr.TryEvaluate("R.x+", r, out _, out _));
        Assert.False(KitExpr.TryEvaluate("R.w", r, out _, out _));
        // R is only defined on a named anchor: anywhere else it is an error, never a silent zero.
        Assert.False(KitExpr.TryEvaluate("R.x", null, out _, out var err));
        Assert.Contains("named anchor", err);
        var kit = Fixture(j => Piece(j, "mail.breast")["parts"]![0]!["half"] = new JsonArray("R.x", 0.075, 0.085));
        AssertNoticeLike(kit, "(mail.breast): invalid");
    }

    [Fact]
    public void EveryMaterialIsAPaletteKey()
    {
        // Cross-file (spec 3.4): a fixed piece material or a family base material that is not a material-palette.json
        // key would bake the unknown swatch on every look that wears it.
        var palette = MaterialPaletteConfig.Load(LookConfigTests.Root).Config;
        var kit = Shipped;
        foreach (var p in kit.Pieces.Values.Where(p => p.Material is not null))
            Assert.True(palette.Materials.ContainsKey(p.Material!), $"{p.Id}: {p.Material}");
        foreach (var f in kit.Families.Values.SelectMany(x => x.Values).Where(f => f.BaseMaterial != "item"))
            Assert.True(palette.Materials.ContainsKey(f.BaseMaterial), $"{f.EquipSlot}.{f.Name}: {f.BaseMaterial}");
    }

    // ---- revision 3: the species tree (S1a; spec 3.1.10-3.1.12, T42's catalog rows) ---------------------------

    /// <summary>tests/Game1.Core.Tests/fixtures/&lt;name&gt;, found by walking up from the test binary (the fixtures
    /// are source files, never copied to the output).</summary>
    internal static string FixturePath(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "tests", "Game1.Core.Tests", "fixtures", name);
            if (File.Exists(candidate)) return candidate;
            candidate = Path.Combine(dir.FullName, "fixtures", name);
            if (File.Exists(candidate) && dir.Name == "Game1.Core.Tests") return candidate;
            dir = dir.Parent;
        }
        throw new FileNotFoundException($"fixtures/{name} not found above {AppContext.BaseDirectory}");
    }

    private static JsonObject RaceJson => JsonNode.Parse(File.ReadAllText(FixturePath("humanoid-kit-races.json")))!.AsObject();

    /// <summary>The toy-race fixture kit with one edit, parsed.</summary>
    private static KitCatalog Races(Action<JsonObject>? edit = null)
    {
        var json = RaceJson;
        edit?.Invoke(json);
        return KitCatalog.Parse(json.ToJsonString());
    }

    private static JsonObject Toy(JsonObject kit) => kit["races"]!["toy"]!.AsObject();

    private static JsonObject AddPart(JsonObject kit, string id)
        => Toy(kit)["add"]!.AsArray().OfType<JsonObject>().Single(p => (string?)p["id"] == id);

    private void AssertNoNotices(KitCatalog kit)
    {
        foreach (var n in kit.Notices) _out.WriteLine(n);
        Assert.Empty(kit.Notices);
    }

    /// <summary>A file's content hash with line endings normalised to LF, so a checkout that converts them (git
    /// autocrlf) still compares the bytes that were captured.</summary>
    private static string ContentSha(string path)
        => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal)))).ToLowerInvariant();

    [Fact]
    public void SavedRevision2FixturesAreUnchanged()
    {
        // S1b proves Planoman inert against these two (spec 14, S1a's row): the shipped kit as W2d left it
        // (SHA-256 f5c165af..., the 2S-0 baseline's input) and the nine rows PeopleKit.BaseRow returned on it,
        // captured by a throwaway run before S1a's edit. An edit to either would let the proof compare against the
        // wrong thing, so their hashes are typed.
        Assert.Equal("f5c165af5086e7bdc9a4d17e53d84997cbc223181edfbec585c18859c9113c83", ContentSha(FixturePath("humanoid-kit-rev2.json")));
        Assert.Equal("9bdbe02ccfbc4988e268f89f763176b3093cb297b6f755622bc1a9e28d2c4246", ContentSha(FixturePath("rev2-base-rows.json")));
        var rows = JsonNode.Parse(File.ReadAllText(FixturePath("rev2-base-rows.json")))!.AsObject();
        Assert.Equal(new[] { "slim.round", "slim.long", "slim.square", "standard.round", "standard.long", "standard.square",
                             "broad.round", "broad.long", "broad.square" }, rows.Select(kv => kv.Key));
    }

    /// <summary>
    /// The shipped kit's revision-3 schema (S1a) and S7a's heroic body. S1a wrote this case as "no number moved"; S7a
    /// moves the base body on purpose (spec 14: the task that moves a typed number re-types it), so the case now pins
    /// both halves of what S7a was allowed to do and nothing more: base, arms and heads are spec 3.1.1a's and 3.1.2's G
    /// (typed in RaceCanonTests, compared token for token through the parser), canon holds S1b's measured landmarks of
    /// the revision-2 body to nine decimals, every root build carries its measured restLeg and hit (the radius as
    /// before, the height the drawn crown at rest), kitVersion is 2; and every OTHER root table, the pieces and the
    /// envelope still equal the saved revision-2 kit's ("no family re-design and no tuning", S7a's row). Mutations: a
    /// tuned number in a family (the pieces' keys stay, but a moved build or tone, or a changed envelope, is red); G's
    /// arm bound at 40 (the arms row); a four-decimal canon (the boneS row).
    /// FX2-2S re-typed the race half once S7b and S7c had shipped the other four peoples (their blocks are pinned by
    /// RaceCanonTests and RaceBaseTests): the races are the five in the lore's order with spec 3.1.10's weights, Planoman
    /// at 0.40 and the only player, and the pieces compared with revision 2's are those no race owns (S7b's feature and
    /// always pieces and S7c's garments carry a `race` owner and are the races' own). Fixtures that turn it red:
    /// Planoman's weight back at 1.00 (with another race's lowered so the sum lint stays quiet), a race-owned piece
    /// stripped of its owner, a new piece no race owns.
    /// </summary>
    [Fact]
    public void ShippedKitCarriesTheSchemaAndG()
    {
        var kit = Shipped;
        // Spec 3.1.10 (S7b): the five peoples in the lore's order, Planoman 0.40 and the four others' shares, summing to
        // 1 (S1a shipped Planoman alone at 1.00 so the sum lint held from the first step), and Planoman the one player;
        // player.race, envelope.playerBuilds.
        Assert.Equal(new[] { "planoman", "versyn", "arval", "nerrus", "solteria" }, kit.Races.Keys);
        Assert.Equal(new[] { 0.40, 0.20, 0.20, 0.10, 0.10 }, kit.Races.Values.Select(r => r.Weight));
        Assert.All(kit.Races.Values, r => Assert.Null(r.InvalidReason));
        Assert.Equal(new[] { "planoman" }, kit.Races.Where(kv => kv.Value.Player).Select(kv => kv.Key));
        var p = kit.Races["planoman"];
        Assert.Null(p.InvalidReason);
        Assert.Equal(0.40, p.Weight);
        Assert.True(p.Player);
        Assert.Equal(1.70, p.Stature);
        Assert.Equal(1.00, p.GearScale);
        Assert.Equal(0, p.RestSplayAddDeg);
        Assert.Empty(p.NameFeature);
        Assert.Null(p.Builds);                 // Planoman's builds are the root builds (D90)
        Assert.Null(p.Fit);
        Assert.Equal("planoman", kit.Player.Race);
        Assert.Equal(new[] { "standard" }, kit.Envelope.PlayerBuilds);
        // D95 per build: the radius as S1a stored it (the measured bare reach of G at the heavy splay keeps slim 0.38
        // and broad 0.44, the standard pinned at 0.40) and the height S7a measured, the drawn crown at rest (the round
        // head, the solver's rest crouch lowering the body, S7a's records): 1.5993, 1.6790, 1.7402 tiles.
        Assert.Equal(new KitHit(0.38, 1.60, null, null), kit.Builds["slim"].Hit);
        Assert.Equal(new KitHit(0.40, 1.68, null, null), kit.Builds["standard"].Hit);
        Assert.Equal(new KitHit(0.44, 1.74, null, null), kit.Builds["broad"].Hit);
        // D108: the rig's rest crouch, measured by S7a in RaceTree.RestTurn's convention (the same on every build: the
        // crouch is a fixed fraction of the leg, and legZ only shifts it).
        Assert.All(kit.Builds.Values, b => Assert.Equal(new KitRestLeg(8.89, 4.07, -17.68, -8.42), b.RestLeg));
        // D100: S1b's landmarks of the revision-2 body, to nine decimals (spec 3.1.5 typed four; the identity rule's
        // 1e-6 needs the measurement itself).
        var canon = kit.Canon!;
        Assert.Equal((0.349604960, 0.700099282), canon.BoneS["spine"]);
        Assert.Equal((0.449956664, 0.875573678), canon.BoneS["arm"]);
        Assert.Equal((0.448493060, 0.851471715), canon.BoneS["leg"]);
        Assert.Equal(new[] { 0.065, 0.27, 0.50, 0.64, 0.78, 0.90, 1.15175 }, KitCanon.HeightKeys.Select(k => canon.Heights[k]));
        Assert.Equal(new KitVec(0.090, 0.098, 0.084), canon.Radii["head"]);
        Assert.Equal(new KitVec(0.042, 0.040, 0.036), canon.Radii["hand"]);
        Assert.Equal(new KitVec(0.065, 0.026, 0.034), canon.Radii["foot"]);
        // D110: the trapezius is shelled with the torso and the deltoid cap with the arm, both sides.
        Assert.Equal(new Dictionary<string, string> { ["traps.R"] = "torso", ["traps.L"] = "torso", ["deltoid.R"] = "arm.R", ["deltoid.L"] = "arm.L" },
                     kit.ShellWith.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToDictionary(kv => kv.Key, kv => kv.Value));

        // G (D90, D91): base, arms and heads are spec 3.1.1a's and 3.1.2's revision-3 blocks, typed in RaceCanonTests
        // from the spec and compared after one trip through the same parser; kitVersion 2 (spec 3.1).
        var g = RaceCanonTests.Parse(RaceCanonTests.GKitJson());
        Assert.Equal(g.Base.ToJsonString(), kit.Base.ToJsonString());
        Assert.Equal(2, kit.KitVersion);
        // The bind is 45 degrees (FX-2S, departing from D101's 55, which clamped the third-person bow draw).
        Assert.Equal(45.0, kit.BindSplayDeg);
        Assert.Equal(g.HangCtrl, kit.HangCtrl);
        Assert.Equal(g.Heads, kit.Heads);

        // Every other root table is revision 2's (S7a: no family re-design and no tuning), but for one tuned key.
        // Revision 4 (F1a, re-typing W2c's tuning, D162): W2c narrowed the arm spread of the two outer builds, slim
        // 0.97 -> 0.98 and broad 1.03 -> 1.02, so armour weight outruns build at every height (T11, min ratio 2.29;
        // scratchpad/w13/appendixA/W2c.md). The legacy kit stays as W2c left it until AR8, so armZ is typed here and the
        // fit, legZ, limb and weight keep revision 2's: a build moving any other key, or armZ moving again, is red.
        var rev2 = KitCatalog.Parse(File.ReadAllText(FixturePath("humanoid-kit-rev2.json")));
        var tunedArmZ = new Dictionary<string, double> { ["slim"] = 0.98, ["standard"] = 1.00, ["broad"] = 1.02 };
        Assert.Equal(rev2.Builds.Keys.OrderBy(k => k, StringComparer.Ordinal), tunedArmZ.Keys.OrderBy(k => k, StringComparer.Ordinal));
        foreach (var (b, build) in rev2.Builds)
            Assert.Equal((build.Fit, tunedArmZ[b], build.LegZ, build.Limb, build.Weight),
                         (kit.Builds[b].Fit, kit.Builds[b].ArmZ, kit.Builds[b].LegZ, kit.Builds[b].Limb, kit.Builds[b].Weight));
        Assert.Equal(rev2.SkinTones, kit.SkinTones);
        Assert.Equal(rev2.HairTones, kit.HairTones);
        Assert.Equal(rev2.Player with { Race = "planoman" }, kit.Player);
        Assert.Equal(rev2.Motion.Run, kit.Motion.Run);
        // The pieces no race owns are revision 2's, in its order; every piece added since carries its race (S7b, S7c).
        Assert.Equal(rev2.Pieces.Keys, kit.Pieces.Where(kv => kv.Value.Race is null).Select(kv => kv.Key));
        Assert.All(kit.Pieces.Values.Where(q => q.Race is not null), q => Assert.Contains(q.Race!, kit.Races.Keys));
        Assert.Equal((rev2.Envelope.HitRadius, rev2.Envelope.Epsilon, rev2.Envelope.Significant, rev2.Envelope.ExemptCap, rev2.Envelope.Scope),
                     (kit.Envelope.HitRadius, kit.Envelope.Epsilon, kit.Envelope.Significant, kit.Envelope.ExemptCap, kit.Envelope.Scope));
        Assert.Equal(rev2.Envelope.ExemptVisualSlots, kit.Envelope.ExemptVisualSlots);
        Assert.Equal(rev2.Envelope.ExemptEquipSlots, kit.Envelope.ExemptEquipSlots);
    }

    [Fact]
    public void ARevision2KitStillLoadsAndSaysWhatItLacks()
    {
        // S1b composes the saved revision-2 kit through this catalog (EmptyDeltaIsTheRoot), so a kit with no races,
        // no player.race and no playerBuilds must still LOAD; the race lints say what a shipped kit would lack.
        var kit = KitCatalog.Parse(File.ReadAllText(FixturePath("humanoid-kit-rev2.json")));
        foreach (var n in kit.Notices) _out.WriteLine(n);
        Assert.Empty(kit.Races);
        Assert.Null(kit.Player.Race);
        Assert.Null(kit.Envelope.PlayerBuilds);
        Assert.Equal(4, kit.Notices.Count);
        AssertNoticeLike(kit, "races: missing");
        AssertNoticeLike(kit, "exactly one race is marked player (D92), not 0");
        AssertNoticeLike(kit, "player.race: missing");
        AssertNoticeLike(kit, "envelope.playerBuilds: missing");
    }

    [Fact]
    public void TheToyRaceFixtureLoadsWithNoNoticesAndReadsEveryKey()
    {
        var kit = Races();
        AssertNoNotices(kit);
        Assert.Equal(new[] { "planoman", "toy" }, kit.Races.Keys);
        Assert.Equal(1.0, kit.Races.Values.Sum(r => r.Weight), 9);
        var toy = kit.Races["toy"];
        Assert.Null(toy.InvalidReason);
        Assert.False(toy.Player);
        Assert.Equal((1.62, 1.10, 5.0), (toy.Stature!.Value, toy.GearScale, toy.RestSplayAddDeg));
        Assert.Equal(new[] { "group:toy.crest" }, toy.NameFeature[0]);
        Assert.Equal(new[] { "part:wing.blade.R" }, toy.NameFeature[1]);
        Assert.Equal(new[] { "toy.mount" }, toy.Always);
        Assert.Equal(new KitSwatch("#A29E95", "metal", null), toy.Palette["armature"]);
        Assert.Equal(new KitPosture(0.62, 10, 16, -24), toy.Posture);
        Assert.Equal(new KitVec(0, 0.925, 0.140), toy.HangCtrl![0]);
        Assert.Equal(7, toy.Add.Count);
        Assert.Equal(new[] { "wing.R", "wingtail.R" }, toy.AddBones.OfType<JsonObject>().Select(b => (string)b["id"]!));
        Assert.Equal(new KitHit(0.40, 1.57, 1.68, 0.94), toy.Builds!["standard"].Hit);
        Assert.Equal(new KitRestLeg(14, 1, -28, 0), toy.Builds["standard"].RestLeg);
        Assert.Equal(new KitHit(0.44, 1.62, null, null), toy.Builds["broad"].Hit);
        Assert.Equal(0.6, toy.Heads!["blunt"].Weight);
        Assert.Equal("[[0.070,1.040,0],[0.140,1.032,0]]", toy.Heads["blunt"].Parts!["muzzle"]!["ctrl"]!.ToJsonString());
        Assert.Equal(new KitVec(0.072, 0.090, 0.068), toy.Heads["long"].Radii);
        Assert.Equal(("seed", false), (toy.Tones!.AccentFrom, toy.Tones.Rich));
        Assert.Equal(3, toy.Tones.Accent.Count);
        Assert.Equal(new[] { "crest", "trailers", "ears" }, toy.Features.Keys);
        Assert.Equal("plates", toy.Features["trailers"].Climate!["cold"]);
        Assert.Empty(toy.Features["ears"].Options["none"]);
        Assert.Equal(new KitWingSpread(0, 30, true), toy.Motion.Wings["wingtail.X.0"]);
        Assert.Equal(new KitWingSpread(75, 18, false), toy.Motion.Wings["wing.X.0"]);
        Assert.Equal((1.10, 0.90, 6.0), (toy.Motion.StrideScale, toy.Motion.ArmSwingScale, toy.Motion.RunLeanAddDeg));
        var fit = toy.Fit!;
        Assert.Equal("helmet.toy.band", fit.Family["helmet.medium"]);
        Assert.Equal(new[] { "toy.ring.X" }, fit.Replace["pad.medium.X"]);
        Assert.Equal(new[] { "prop.pack", "prop.apron", "prop.softcap" }, fit.AsBuilt);
        Assert.Equal("hip", fit.Holster["back"]);
        Assert.Equal(new KitWingYield(fit.WingYield!.Pieces, 8, 6), fit.WingYield);
        Assert.Single(fit.Hide);
        Assert.Null(fit.Hide[0].InvalidReason);
        // shellWith on an added part, both sides (D110); the root builds' restLeg (zeros) and the canon block.
        Assert.Equal("torso", toy.ShellWith["traps.R"]);
        Assert.Equal("torso", toy.ShellWith["traps.L"]);
        Assert.Equal(new KitRestLeg(0, 0, 0, 0), kit.Builds["standard"].RestLeg);
        Assert.Equal((0.449956664, 0.875573678), kit.Canon!.BoneS["arm"]);
        Assert.Equal(1.15175, kit.Canon.Heights["crown"]);
        Assert.Equal(new KitVec(0.090, 0.098, 0.084), kit.Canon.Radii["head"]);
        // Owners: race pieces carry their race; the race-only family its races; a garment that replaces a piece in the
        // fit inherits what it replaces (D84): the ring is a SHOULDERS, layer-4 piece in group shoulder, of the chest.
        Assert.Equal("toy", kit.Pieces["toy.crest.spined"].Race);
        Assert.Null(kit.Pieces["helm.nasal"].Race);
        Assert.Equal("armature", kit.Pieces["toy.mount"].Swatch);
        Assert.Equal("accent", kit.Pieces["toy.crest.ridged"].Surface);
        Assert.Equal(new[] { "toy" }, kit.Families["helmet"]["toy.band"].Races);
        Assert.Empty(kit.Families["helmet"]["medium"].Races);
        var ring = kit.Pieces["toy.ring.L"];
        Assert.Equal(("SHOULDERS", 4, "shoulder", "chestplate"), (ring.Slot, ring.Layer, ring.Group, ring.EquipSlot));
        Assert.Equal(("HEAD", "cap"), (kit.Pieces["toy.headcloth"].Slot, kit.Pieces["toy.headcloth"].Group));
        Assert.Equal(("TORSO", 1), (kit.Pieces["toy.harness"].Slot, kit.Pieces["toy.harness"].Layer));
    }

    // ---- the lints, each red on its fixture (T42) ------------------------------------------------------

    [Fact]
    public void ARaceKeepsGsTopologyAndRegionIds()
    {
        // A renamed torso (removed, which is how a race would lose it).
        var renamed = Races(j => Toy(j)["remove"] = new JsonArray("torso"));
        AssertNoticeLike(renamed, "races.toy.remove: 'torso' is one of the 8 region parts");
        AssertNoticeLike(renamed, "races.toy: the body has no 'torso'");
        // ... and on G itself: a base whose torso is renamed leaves Planoman without it.
        var g = Fixture(j => j["base"]!["parts"]!.AsArray().OfType<JsonObject>().Single(p => (string?)p["id"] == "torso")["id"] = "chest");
        AssertNoticeLike(g, "races.planoman: the body has no 'torso'");
        // set re-joints a bone; an added bone hangs from nothing; set names a part G does not have; an added part
        // reuses G's id.
        AssertNoticeLike(Races(j => Toy(j)["set"]!["bones"]!["spine"]!["joints"] = new JsonArray(0, 1)),
                         "races.toy.set.bones.spine.joints: a race keeps G's 19 joints in order");
        AssertNoticeLike(Races(j => Toy(j)["addBones"]![1]!["parent"] = "tail"), "its parent 'tail' is not a bone of G or an earlier added bone");
        AssertNoticeLike(Races(j => Toy(j)["set"]!["parts"]!["wing"] = new JsonObject()), "races.toy.set.parts: 'wing' is not a part of G");
        AssertNoticeLike(Races(j => AddPart(j, "jaw")["id"] = "head"), "races.toy.add: 'head' is already a part of the body");
    }

    [Fact]
    public void ARaceKeepsTheKeyHexesAndBakesNonKeyColoursAsUnjoinedDetail()
    {
        // A key swatch's hex moved (the assembler solves the keys by hex, fact 92).
        AssertNoticeLike(Races(j => Toy(j)["palette"]!["skin"]!["hex"] = "#B34D4E"), "races.toy.palette.skin: a race may change a key swatch's mat, never its hex");
        // A non-key part with a join (T42's fixture), and one that is not DETAIL.
        AssertNoticeLike(Races(j => AddPart(j, "claw.R")["join"] = new JsonObject { ["part"] = "hand.R", ["k"] = 0.01 }),
                         "races.toy: part 'claw.R' in swatch 'claw' must be fuse detail with no join");
        AssertNoticeLike(Races(j => AddPart(j, "wing.blade.R").Remove("fuse")), "part 'wing.blade.R' in swatch 'armature' must be fuse detail");
    }

    [Fact]
    public void EveryRacesBindIsTheTurnedHang()
    {
        var kit = Races();
        // A race that writes its arm controls must write its hang turned by the root's bind: the hanging controls
        // themselves (revision 0's mistake) are red, and the correctly turned ones green.
        var hang = kit.Races["toy"].HangCtrl!;
        var a = kit.BindSplayDeg * Math.PI / 180.0;
        JsonArray Ctrl(bool turned) => new(hang.Select(h =>
        {
            var d = h - hang[0];
            var c = turned ? hang[0] + new KitVec(d.X, d.Y * Math.Cos(a) + d.Z * Math.Sin(a), -d.Y * Math.Sin(a) + d.Z * Math.Cos(a)) : h;
            return (JsonNode)new JsonArray(c.X, c.Y, c.Z);
        }).ToArray());
        AssertNoticeLike(Races(j => Toy(j)["set"]!["bones"]!["arm.R"] = new JsonObject { ["ctrl"] = Ctrl(false) }),
                         "races.toy.set: base.bones[arm.R].ctrl[1]");
        AssertNoNotices(Races(j => Toy(j)["set"]!["bones"]!["arm.R"] = new JsonObject { ["ctrl"] = Ctrl(true) }));
    }

    [Fact]
    public void RaceTonesAreQuietAndARichRaceIsRicher()
    {
        // The cap: 0.43, or 0.50 on a rich race (D103). #A05050 is exactly 0.50; #A34F4F is 0.515.
        Assert.Equal(0.50, LookColor.FromHex("#A05050").ToHsv().S, 9);
        var at50 = new[] { "#A05050" };
        Assert.Single(KitLints.RaceTonesAreQuiet(new KitRaceTones(at50, Array.Empty<string>(), "none", false), "t"));
        Assert.Empty(KitLints.RaceTonesAreQuiet(new KitRaceTones(at50, Array.Empty<string>(), "none", true), "t"));
        Assert.Single(KitLints.RaceTonesAreQuiet(new KitRaceTones(new[] { "#A34F4F" }, Array.Empty<string>(), "none", true), "t"));
        Assert.Single(KitLints.RaceTonesAreQuiet(new KitRaceTones(Array.Empty<string>(), new[] { "#A34F4F" }, "skin", true), "t"));
        // The same tone at 0.50 through the parser: red on the toy, green once the toy is rich.
        AssertNoticeLike(Races(j => Toy(j)["tones"]!["skin"]![0] = "#A05050"), "races.toy.tones.skin[0]: #A05050 has saturation 0.500, above 0.43");

        // Richer than Planoman (D103's rule that can fail): the spec's Arval ramp is green; a copy that falls back to
        // Planoman's own tone at one index is red on both halves there; index 0 (the pale end) is held to saturation
        // only, so a less red pale end stays green.
        var planoman = Shipped.SkinTones;
        var arval = new[] { "#A17D56", "#97664E", "#825742", "#684335", "#442C23" };
        Assert.Empty(KitLints.RicherThanPlanoman(arval, planoman, "t"));
        var flat = arval.ToArray();
        flat[3] = planoman[3];
        var lines = KitLints.RicherThanPlanoman(flat, planoman, "t");
        foreach (var l in lines) _out.WriteLine(l);
        Assert.Equal(2, lines.Count);
        Assert.Contains(lines, l => l.StartsWith("t[3]: ", StringComparison.Ordinal) && l.Contains("saturation"));
        Assert.Contains(lines, l => l.StartsWith("t[3]: ", StringComparison.Ordinal) && l.Contains("redder"));
        // Through the parser: a rich toy with the Arval ramp loads clean; with one index Planoman's, it is seen.
        AssertNoNotices(Races(j => { Toy(j)["tones"]!["rich"] = true; Toy(j)["tones"]!["skin"] = new JsonArray(arval.Select(t => (JsonNode)t).ToArray()); }));
        AssertNoticeLike(Races(j => { Toy(j)["tones"]!["rich"] = true; Toy(j)["tones"]!["skin"] = new JsonArray(flat.Select(t => (JsonNode)t).ToArray()); }),
                         "races.toy.tones.skin[3]");
        // An anatomy swatch over 0.43, and an emitting race swatch (no race glow in v1, D96).
        AssertNoticeLike(Races(j => Toy(j)["palette"]!["claw"]!["hex"] = "#A05050"), "races.toy.palette.claw: #A05050 has saturation 0.500, above 0.43");
        AssertNoticeLike(Races(j => Toy(j)["palette"]!["armature"]!["emit"] = 0.5), "races.toy.palette.armature: emit 0.5: no race glow");
    }

    [Fact]
    public void FeaturePiecesBelongToTheirRaceAndLayersAreDistributions()
    {
        // A feature piece owned by another race (T42's fixture): a second race takes the toy's ears.
        var other = Races(j =>
        {
            j["races"]!["planoman"]!["weight"] = 0.50;
            j["races"]!["other"] = new JsonObject { ["weight"] = 0.10, ["builds"] = Toy(j)["builds"]!.DeepClone() };
            Piece(j, "toy.ear.X")["race"] = "other";
        });
        AssertNoticeLike(other, "races.toy.features.ears.options.swept: 'toy.ear.X' is not owned by toy");
        // A fourth option, weights that do not sum to 1, a default that is no option, a climate onto nothing.
        var four = Races(j =>
        {
            var o = Toy(j)["features"]!["crest"]!["options"]!.AsObject();
            o["a"] = new JsonArray();
            o["b"] = new JsonArray();
        });
        AssertNoticeLike(four, "races.toy.features.crest.options: 4 options; a detail layer has one to three");
        AssertNoticeLike(Races(j => Toy(j)["features"]!["crest"]!["weights"]!["spined"] = 0.5), "races.toy.features.crest.weights: they sum to 0.9, not 1");
        AssertNoticeLike(Races(j => Toy(j)["features"]!["crest"]!["default"] = "frilled"), "races.toy.features.crest.default: 'frilled' is not an option");
        AssertNoticeLike(Races(j => Toy(j)["features"]!["trailers"]!["climate"]!["mild"] = "plumes"), "races.toy.features.trailers.climate.mild: 'plumes' is not an option");
        // always names the race's own pieces; a general family may not carry a race piece.
        AssertNoticeLike(Races(j => Toy(j)["always"] = new JsonArray("helm.nasal")), "races.toy.always: 'helm.nasal' is not owned by toy");
        AssertNoticeLike(Races(j => Family(j, "helmet", "medium")["steps"]!["3"]!.AsArray().Add("toy.band.fin")),
                         "families.helmet.medium: 'toy.band.fin' belongs to race toy");
    }

    [Fact]
    public void ExactlyOnePlayerRaceAndItIsPlanoman()
    {
        var two = Races(j => Toy(j)["player"] = true);
        AssertNoticeLike(two, "races: exactly one race is marked player (D92), not 2 (planoman, toy)");
        AssertNoticeLike(two, "races.toy.player: players are Planoman only");
        AssertNoticeLike(Fixture(j => j["player"]!["race"] = "toy"), "player.race: 'toy' must be planoman");
        AssertNoticeLike(Fixture(j => j["player"]!.AsObject().Remove("race")), "player.race: missing");
        var moved = Fixture(j => { j["races"]!["planoman"]!["player"] = false; });
        AssertNoticeLike(moved, "not 0");
    }

    [Fact]
    public void NoRacePieceHumsAndAFixedPieceBakesItsRacesSwatch()
    {
        AssertNoticeLike(Races(j => Piece(j, "toy.ear.X")["surface"] = "hum"), "pieces[toy.ear.X]: a race piece has no hum surface");
        AssertNoticeLike(Races(j => Piece(j, "toy.mount")["swatch"] = "gilt"), "pieces[toy.mount]: swatch 'gilt' is not in race toy's palette");
        AssertNoticeLike(Races(j => { Piece(j, "toy.ear.X").Remove("race"); Piece(j, "toy.ear.X")["surface"] = "fixed"; Piece(j, "toy.ear.X")["swatch"] = "claw"; }),
                         "pieces[toy.ear.X]: a fixed piece bakes a swatch of its race's palette, so it names its race");
        // The grammar: a fixed piece names its swatch; nothing else may.
        AssertNoticeLike(Races(j => Piece(j, "toy.mount").Remove("swatch")), "(toy.mount): invalid");
        AssertNoticeLike(Races(j => Piece(j, "toy.ear.X")["swatch"] = "claw"), "only a fixed piece names a swatch");
        // A race piece is read against its race's body: a shell on the cranium is a known part there, and nowhere else.
        AssertNoticeLike(Races(j => Piece(j, "toy.band.cranium").Remove("race")), "'cranium' is not a base part");
        AssertNoticeLike(Races(j => Piece(j, "toy.ear.X")["race"] = "elf"), "'elf' is not a race of this kit");
        AssertNoticeLike(Races(j => Piece(j, "toy.ear.X")["parts"]![0]!["rides"] = "wing.R.7"), "'wing.R.7' is not a joint of the base body");
    }

    [Fact]
    public void AFitNamesRealFamiliesAndPieces()
    {
        AssertNoticeLike(Races(j => Toy(j)["fit"]!["family"]!["helmet.nope"] = "helmet.toy.band"), "races.toy.fit.family: 'helmet.nope' is not a family");
        AssertNoticeLike(Races(j => Toy(j)["fit"]!["family"]!["helmet.medium"] = "boots.light"), "'boots.light' is a boots family; a race draws a family as another of the same slot");
        AssertNoticeLike(Races(j => Toy(j)["fit"]!["replace"]!["nothing.X"] = "toy.ring.X"), "races.toy.fit.replace: 'nothing.X' is not a piece");
        AssertNoticeLike(Races(j => Toy(j)["fit"]!["asBuilt"]!.AsArray().Add("prop.strawhat")), "races.toy.fit.asBuilt: 'prop.strawhat' is also replaced");
        AssertNoticeLike(Races(j => Toy(j)["fit"]!["hide"]![0]!["hides"] = new JsonArray("group:nobody")), "races.toy.fit.hide[0] (group:helm): invalid: 'group:nobody' names no piece");
        // A race hide rule that closes a loop with a kit rule is refused like a kit cycle.
        AssertNoticeLike(Races(j => Toy(j)["fit"]!["hide"]!.AsArray().Add(JsonNode.Parse("""{ "hider": "group:hair.top", "hides": ["group:cap"] }"""))), "a cycle");
        // A race-only family may be drawn only by its races.
        var other = Races(j =>
        {
            j["races"]!["planoman"]!["weight"] = 0.50;
            j["races"]!["other"] = new JsonObject { ["weight"] = 0.10, ["builds"] = Toy(j)["builds"]!.DeepClone(),
                                                    ["fit"] = JsonNode.Parse("""{ "family": { "helmet.light": "helmet.toy.band" } }""") };
        });
        AssertNoticeLike(other, "races.other.fit.family.helmet.light: 'helmet.toy.band' may be worn by toy alone");
    }

    [Fact]
    public void RaceFitKeepsEveryStep()
    {
        Assert.Empty(KitLints.RaceFitKeepsEveryStep(Races()));
        // Replacing the race-only family's step-2 piece by nothing empties that step on the toy (D17).
        var kit = Races(j => Toy(j)["fit"]!["replace"]!["toy.band.rim"] = null);
        AssertNoticeLike(kit, "races.toy.fit: helmet.medium (drawn as helmet.toy.band) step 2 adds or replaces nothing on toy");
    }

    [Fact]
    public void NameFeaturesSurviveEveryLodAndEveryOutfit()
    {
        // D109: every part of every member carries lod2 (T42's fixture: a name-feature part without it).
        AssertNoticeLike(Races(j => Piece(j, "toy.crest.spined")["parts"]![1]!.AsObject().Remove("lod2")),
                         "races.toy.nameFeature[0]: 'toy.crest.spined' part 1 has no \"lod2\": true");
        AssertNoticeLike(Races(j => AddPart(j, "wing.blade.R").Remove("lod2")), "races.toy.nameFeature[1]: part 'wing.blade.R' has no \"lod2\": true");
        // An empty set, and a member that names nothing.
        AssertNoticeLike(Races(j => Toy(j)["nameFeature"]!.AsArray().Add(new JsonArray())), "races.toy.nameFeature[2]: an any-of set names at least one group or part");
        AssertNoticeLike(Races(j => Toy(j)["nameFeature"]![0] = new JsonArray("group:toy.horns")), "'group:toy.horns' names no group of toy's pieces");

        // NameFeatureNeverHidden over any-of sets (T42's fixtures; spec 3.1.12): an outside hide rule that removes
        // both members of a set is red ...
        var both = Races(j =>
        {
            Toy(j)["nameFeature"]![0] = new JsonArray("group:toy.crest", "group:toy.ears");
            Piece(j, "toy.ear.X")["parts"]![0]!["lod2"] = true;
            Toy(j)["fit"]!["hide"] = JsonNode.Parse("""[ { "hider": "group:helm", "hides": ["group:toy.crest", "group:toy.ears"] } ]""");
        });
        AssertNoticeLike(both, "races.toy.nameFeature[0] [group:toy.crest, group:toy.ears]: some look can leave every member hidden or absent");
        // ... while a member that hides the other keeps the set alive (the Nerrus visor over its crown, D105): green.
        AssertNoNotices(Races(j =>
        {
            Toy(j)["nameFeature"]![0] = new JsonArray("group:toy.crest", "group:toy.ears");
            Piece(j, "toy.ear.X")["parts"]![0]!["lod2"] = true;      // a member now, so it survives LOD2 too (D109)
            Toy(j)["fit"]!["hide"] = JsonNode.Parse("""[ { "hider": "group:toy.ears", "hides": ["group:toy.crest"] } ]""");
        }));
        // A replacement that takes a member away is the same failure, and so is a layer with an option that draws none.
        AssertNoticeLike(Races(j => Toy(j)["fit"]!["replace"]!["toy.crest.ridged"] = null), "races.toy.nameFeature[0] [group:toy.crest]");
        AssertNoticeLike(Races(j => Toy(j)["features"]!["crest"]!["options"]!["spined"] = new JsonArray()), "races.toy.nameFeature[0] [group:toy.crest]");
    }

    [Fact]
    public void RolePropsFitEveryRace()
    {
        // The worn props of npc-looks.json's role presets today (the farmer's straw hat, the merchant's pack, the
        // keeper's apron and soft cap); S3 reads them from the file. Every race but Planoman decides each.
        var worn = new[] { "prop.strawhat", "prop.pack", "prop.apron", "prop.softcap" };
        Assert.Empty(KitLints.RolePropsFitEveryRace(Races(), worn));
        Assert.Empty(KitLints.RolePropsFitEveryRace(Shipped, worn));      // S7c: every other race decides every prop
        var lines = KitLints.RolePropsFitEveryRace(Races(j => Toy(j)["fit"]!["asBuilt"]!.AsArray().RemoveAt(1)), worn);
        Assert.Equal(new[] { "races.toy.fit: worn prop 'prop.apron' is neither replaced nor asBuilt; decide it on this race before it ships (spec 3.1.12)" }, lines);
    }

    [Fact]
    public void PlayerBuildsHitsAndWeights()
    {
        AssertNoticeLike(Fixture(j => j["envelope"]!["playerBuilds"] = new JsonArray("standard", "huge")), "envelope.playerBuilds: 'huge' is not a build");
        AssertNoticeLike(Fixture(j => j["envelope"]!.AsObject().Remove("playerBuilds")), "envelope.playerBuilds: missing");
        // A build with no hit: one of the toy's, and one of the root builds (Planoman's).
        AssertNoticeLike(Races(j => Toy(j)["builds"]!["slim"]!.AsObject().Remove("hit")), "races.toy.builds.slim.hit: missing");
        AssertNoticeLike(Fixture(j => j["builds"]!["broad"]!.AsObject().Remove("hit")), "builds.broad.hit: missing");
        AssertNoticeLike(Races(j => Toy(j).Remove("builds")), "races.toy.builds: missing: a race other than Planoman restates its builds");
        // Weights summing to 0.9 (T42's fixture), and a stature that is not the standard fit x 1.152 (D98).
        AssertNoticeLike(Races(j => Toy(j)["weight"] = 0.30), "races: the weights present sum to 0.9, not 1");
        AssertNoticeLike(Races(j => Toy(j)["stature"] = 1.70), "races.toy.stature: 1.7 is not builds.standard.fit x 1.152");
        // A hit is a positive size: a zero radius is a broken entry, not a stored number.
        AssertNoticeLike(Races(j => Toy(j)["builds"]!["slim"]!["hit"]!["radius"] = 0), "races.toy: invalid");
    }

    [Fact]
    public void ShellWithAndWingJointsNameTheBody()
    {
        AssertNoticeLike(Races(j => AddPart(j, "traps.R")["shellWith"] = "cape"), "races.toy: part 'traps.R' is shelled with 'cape', which is not a part of the body");
        AssertNoticeLike(Races(j => Toy(j)["motion"]!["wings"]!["spread"]!["tail.X.0"] = JsonNode.Parse("""{ "outDeg": 0, "backDeg": 0 }""")),
                         "races.toy.motion.wings.spread: 'tail.X.0' is not a joint of toy's body");
        AssertNoticeLike(Races(j => Toy(j)["heads"]!["blunt"]!["parts"]!["snout"] = new JsonObject()), "races.toy.heads.blunt.parts: 'snout' is not a part of toy's body");
    }

    [Fact]
    public void TheCanonBlockIsStrict()
    {
        // D100: a canonical map with a missing or disordered landmark has nowhere to send what was authored there, so
        // the block fails the whole file (one warning, capsule mode) like any broken top-level block.
        var dir = Directory.CreateTempSubdirectory("kit-canon");
        try
        {
            Directory.CreateDirectory(Path.Combine(dir.FullName, "Definitions.JSON"));
            var path = Path.Combine(dir.FullName, "Definitions.JSON", KitCatalog.FileName);
            var missing = RaceJson;
            missing["canon"]!["heights"]!.AsObject().Remove("knee");
            File.WriteAllText(path, missing.ToJsonString());
            var (a, wa, _) = KitCatalog.Load(dir.FullName);
            Assert.Null(a);
            Assert.Contains("canon.heights", wa);
            var disordered = RaceJson;
            disordered["canon"]!["heights"]!["knee"] = 0.05;
            File.WriteAllText(path, disordered.ToJsonString());
            Assert.Contains("climb", KitCatalog.Load(dir.FullName).Warning);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public void ABrokenRaceIsOneNoticeNotADeadKit()
    {
        var kit = Races(j => Toy(j)["tones"]!["accentFrom"] = "moon");
        AssertNoticeLike(kit, "races.toy: invalid");
        Assert.NotNull(kit.Races["toy"].InvalidReason);
        Assert.Null(kit.Races["planoman"].InvalidReason);
        Assert.NotEmpty(kit.Pieces);
    }
}
