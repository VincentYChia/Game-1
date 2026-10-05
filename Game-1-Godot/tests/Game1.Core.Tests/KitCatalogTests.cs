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
        Assert.Equal(1, kit!.KitVersion);
    }

    [Fact]
    public void EveryFamilyHasStepsOneToFour()
    {
        var kit = Shipped;
        // Spec 3.1.7: five chest families (padded and mail are both medium), four of every other slot.
        Assert.Equal(new[] { "chestplate", "helmet", "gauntlets", "leggings", "boots" }, kit.Families.Keys);
        Assert.Equal(new[] { "robes", "light", "padded", "mail", "heavy" }, kit.Families["chestplate"].Keys);
        foreach (var slot in new[] { "helmet", "gauntlets", "leggings", "boots" })
            Assert.Equal(new[] { "robes", "light", "medium", "heavy" }, kit.Families[slot].Keys);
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
}
