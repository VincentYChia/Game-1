using System.Text.Json.Nodes;
using Game1.Core.Data;
using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// The look functions on a race (people spec 4.1-4.5 revision 3 and 4.7's look-side calls; D92, D93, D102; task S3),
/// on S1a's fixture kit (fixtures/humanoid-kit-races.json: Planoman and the race "toy", with a posture, wing bones, a
/// fit with a family map, replacements, a hide rule and asBuilt, three detail layers - one drawn by climate - an
/// always-worn piece, per-build restLeg and a canon block). The shipped kit holds Planoman alone until S7b, so every
/// race behaviour is proven here; that Planoman's looks did not move is proven against the shipped kit
/// (PlayerLookTests.ThePlayerIsPlanoman, NpcLookTests.EveryNpcIsPlanomanWithoutARace, LookHashTests' typed string,
/// and S3's before-and-after dump in its records).
///
/// The mutation that turns each red:
/// - TheCanonicalTextNamesARaceOnlyForTheOtherFour: write "|race=" for Planoman too, or drop the accent field.
/// - ARacePreviewTakesTheRacesTables: read the preview's identity from kit.Player (the head, the hair), skip the
///   features or the always list, or forget restSplayAddDeg or the wing yield.
/// - TheFamilyMapDrawsTheRacesFamily: drop GearLook's fit.family step, or keep the unmapped variant index.
/// - AToyGuardMapsReplacesHidesAndKeepsItsProp: skip LookOutfit's replacement pass, evaluate the race's hide
///   rules outside the kit's fixed point (or not at all), or leave the race out of the villager keys.
/// - AReplacementIsColouredByItsSlotOrItsProp: colour every replacement with the replaced piece's material.
/// - OneVillageSharesItsClimateLayer: key the climate layer by the villager instead of the place.
/// - TheAccentFollowsAccentFrom: ignore accentFrom.
/// - TheFramesMoveThePanelsAndTheIdentityFramesDoNot: switch the height map off in the placer (a mapped top), pose
///   nothing at rest, or pose a Planoman body whose frames are the identity.
/// </summary>
public class RaceLookTests
{
    private readonly ITestOutputHelper _out;

    public RaceLookTests(ITestOutputHelper output) => _out = output;

    private const string Toy = "toy";

    private static JsonObject FixtureJson() => JsonNode.Parse(File.ReadAllText(KitCatalogTests.FixturePath("humanoid-kit-races.json")))!.AsObject();

    private static LookContext CtxOf(JsonObject kitJson)
    {
        var kit = KitCatalog.Parse(kitJson.ToJsonString());
        Assert.Empty(kit.Notices);
        return LookTestKit.Make(kit);
    }

    private static readonly Lazy<LookContext> Fixture = new(() => CtxOf(FixtureJson()));

    private static LookContext Ctx => Fixture.Value;

    private static readonly EmblemTable Emblems = EmblemTable.Build(new[] { "Korsheim", "Grimwald" }, Array.Empty<string>(), NpcLooksConfig.BuiltIn);

    private static NpcFacts Guard(string seed, string? race, string? place = null, string? climate = null)
        => new() { Id = seed, LookSeed = seed, SettlementRole = "Guard", Nation = "Korsheim", Race = race, Place = place, Climate = climate };

    private static NpcFacts Role(string settlementRole, string seed, string? race, string? place = null)
        => new() { Id = seed, LookSeed = seed, SettlementRole = settlementRole, Race = race, Place = place };

    private static IReadOnlySet<string> Ids(LookRecipe look) => look.Pieces.Select(p => p.PieceId).ToHashSet(StringComparer.Ordinal);

    private static string ParamOf(LookRecipe look, string pieceId) => look.Pieces.Single(p => p.PieceId == pieceId).Param;

    // ---- the canonical text (spec 4.1 revision 3) -------------------------------------------------------------------

    /// <summary>"|race=" after the kit version and "|accent=" after the skin, for a non-Planoman race only; the wing
    /// yield in FullText only when it is not zero. A Planoman recipe (the race defaulted or written) has neither, so
    /// its text, MeshKey and Hash are revision 2's.</summary>
    [Fact]
    public void TheCanonicalTextNamesARaceOnlyForTheOtherFour()
    {
        LookRecipe Make(string? race, int accent, float wingOut, float wingBack)
        {
            var r = new LookRecipe
            {
                KitVersion = 1, Build = "standard", Head = "blunt", SkinTone = 1, HairTone = 1, UnderlayerTint = "#4E5A6A",
                Muted = false, ArmSplayDeg = 11, Pieces = new[] { new LookPiece("toy.mount", "", 4, "BACK", "fixed", "", "0.000") },
                Held = Array.Empty<HeldLook>(), Flair = Array.Empty<FlairItem>(), Mark = true, DevMarker = false,
                Notices = Array.Empty<string>(), AccentTone = accent, WingOutDeg = wingOut, WingBackDeg = wingBack,
            };
            return race is null ? r : new LookRecipe
            {
                KitVersion = r.KitVersion, Race = race, Build = r.Build, Head = r.Head, SkinTone = r.SkinTone, HairTone = r.HairTone,
                UnderlayerTint = r.UnderlayerTint, Muted = r.Muted, ArmSplayDeg = r.ArmSplayDeg, Pieces = r.Pieces, Held = r.Held,
                Flair = r.Flair, Mark = r.Mark, DevMarker = r.DevMarker, Notices = r.Notices, AccentTone = accent,
                WingOutDeg = wingOut, WingBackDeg = wingBack,
            };
        }
        var toy = Make(Toy, 2, 8, 6);
        Assert.Equal("kit=1|race=toy|build=standard|head=blunt|skin=1|accent=2|hair=1|under=#4E5A6A|muted=0|pieces=toy.mount@##0.000",
                     toy.MeshText());
        Assert.Equal(toy.MeshText() + "|splay=11|wings=8,6|held=|flair=|mark=1|dev=0", toy.FullText());

        var defaulted = Make(null, -1, 0, 0);
        var written = Make(KitCatalog.Planoman, -1, 0, 0);
        Assert.Equal(KitCatalog.Planoman, defaulted.Race);
        Assert.Equal("kit=1|build=standard|head=blunt|skin=1|hair=1|under=#4E5A6A|muted=0|pieces=toy.mount@##0.000", defaulted.MeshText());
        Assert.Equal(defaulted.MeshText() + "|splay=11|held=|flair=|mark=1|dev=0", defaulted.FullText());
        Assert.Equal(defaulted.Hash, written.Hash);
        // The race and the accent are mesh facts: changing either changes the MeshKey; the wings only the Hash.
        Assert.NotEqual(toy.MeshKey, Make(Toy, 1, 8, 6).MeshKey);
        Assert.NotEqual(toy.MeshKey, Make("other", 2, 8, 6).MeshKey);
        Assert.Equal(toy.MeshKey, Make(Toy, 2, 0, 0).MeshKey);
        Assert.NotEqual(toy.Hash, Make(Toy, 2, 0, 0).Hash);
    }

    // ---- PlayerLook's preview (spec 4.4 revision 3, D92) ------------------------------------------------------------

    /// <summary>
    /// A preview race takes that race's tables: the standard build, its first head, the player's skin index (1)
    /// clamped to its ramp, no hair and no beard, every detail layer's default, accent 0, its always-worn piece; its
    /// arms splay by its restSplayAddDeg more (6 + 5 with no chest); its wings yield to a listed pauldron; the race's
    /// hide rule hides its ears under a helm. Planoman's preview of the same gear is the plain player look.
    /// </summary>
    [Fact]
    public void ARacePreviewTakesTheRacesTables()
    {
        var bare = PlayerLook.For(new EquipmentManager(), new PlayerLookState(null, Toy), Ctx);
        foreach (var n in bare.Notices) _out.WriteLine(n);
        Assert.Empty(bare.Notices);
        Assert.Equal((Toy, "standard", "blunt", 1, 0), (bare.Race, bare.Build, bare.Head, bare.SkinTone, bare.AccentTone));
        var ids = Ids(bare);
        Assert.DoesNotContain("hair.crop", ids);
        foreach (var id in new[] { "toy.crest.spined", "toy.trailer.plates.R", "toy.trailer.plates.L", "toy.ear.R", "toy.ear.L", "toy.mount" })
            Assert.Contains(id, ids);
        Assert.DoesNotContain("toy.crest.ridged", ids);
        Assert.Equal(11f, bare.ArmSplayDeg);
        Assert.Equal((0f, 0f), (bare.WingOutDeg, bare.WingBackDeg));
        Assert.Contains("|race=toy|", bare.MeshText());
        Assert.Contains("|accent=0|", bare.MeshText());
        Assert.True(bare.Mark);
        Assert.False(bare.Muted);
        // The fixed and skin surfaces carry no palette material: the race colours them (spec 5.2, 5.5 revision 3).
        Assert.Equal("", bare.Pieces.Single(p => p.PieceId == "toy.mount").Material);

        // A heavy chest (pauldrons: the wing yield) and a great helm (group helm: the race's rule hides the ears).
        var eq = LookTestKit.Equipped(("chestplate", LookTestKit.Item("iron_chestplate")), ("helmet", LookTestKit.Item("steel_helm")));
        var dressed = PlayerLook.For(eq, new PlayerLookState(null, Toy), Ctx);
        Assert.Contains("pauldron.R", Ids(dressed));
        Assert.Equal((8f, 6f), (dressed.WingOutDeg, dressed.WingBackDeg));
        Assert.Contains("|wings=8,6|", dressed.FullText());
        Assert.Equal(10f + 5f, dressed.ArmSplayDeg);
        Assert.DoesNotContain("toy.ear.R", Ids(dressed));
        Assert.DoesNotContain("toy.ear.L", Ids(dressed));
        Assert.Contains("toy.crest.spined", Ids(dressed));   // a name feature: no rule hides it

        var planoman = PlayerLook.For(eq, new PlayerLookState(null), Ctx);
        Assert.Equal(KitCatalog.Planoman, planoman.Race);
        Assert.DoesNotContain("|race=", planoman.MeshText());
        Assert.NotEqual(planoman.MeshKey, dressed.MeshKey);
        Assert.Equal(planoman.FullText(), PlayerLook.For(eq, new PlayerLookState(null, KitCatalog.Planoman), Ctx).FullText());
    }

    // ---- GearLook's family map (spec 4.2 revision 3) ----------------------------------------------------------------

    /// <summary>
    /// The race's fit.family draws helmet.medium as the race-only helmet.toy.band at the same step; the result's
    /// Family is the drawn family, its pieces the drawn family's steps; a slot the map does not name is drawn as built;
    /// Planoman draws the item's own family.
    /// </summary>
    [Fact]
    public void TheFamilyMapDrawsTheRacesFamily()
    {
        var helm = LookTestKit.Preview("helmet", "medium", 2, "iron");
        var onToy = GearLook.For(helm, "helmet", Ctx, Toy);
        Assert.Empty(onToy.Notices);
        Assert.Equal(("toy.band", 2, -1), (onToy.Family, onToy.Step, onToy.Variant));
        Assert.Equal(new[] { "toy.band.cranium", "toy.band.rim" }, onToy.Pieces.Select(p => p.PieceId));
        Assert.Equal("medium", onToy.Weight);   // the item's weight: the map changes how a body shows it, not what it is
        Assert.All(onToy.Pieces, p => Assert.Equal("iron", p.Material));   // baseMaterial "item"

        var onPlanoman = GearLook.For(helm, "helmet", Ctx);
        Assert.Equal("medium", onPlanoman.Family);
        Assert.Contains(onPlanoman.Pieces, p => p.PieceId == "helm.open");

        // Not mapped: a light chest is the light family on the toy too (its tunic torso is replaced later, in Finish).
        var tunic = GearLook.For(LookTestKit.Item("leather_tunic"), "chestplate", Ctx, Toy);
        Assert.Equal("light", tunic.Family);
        Assert.Equal(GearLook.For(LookTestKit.Item("leather_tunic"), "chestplate", Ctx).Pieces, tunic.Pieces);

        // A word that is no race: one notice, the gear as built.
        var stray = GearLook.For(helm, "helmet", Ctx, "elf");
        Assert.Equal("medium", stray.Family);
        Assert.Contains(stray.Notices, n => n.Contains("race 'elf'"));
    }

    // ---- NpcLook on a race (spec 4.5 revision 3, D93, D102) ---------------------------------------------------------

    /// <summary>
    /// A toy guard maps its medium helmet to the race's band, wears its replacement rings where pad.medium sits
    /// (both medium chest families carry it at step 1), hides its ears under that helm (the race's rule, at the
    /// kit's fixed point), keeps its role prop (the spear), draws its crest and trailers and its always-worn mount,
    /// and is another look than a Planoman guard of the same seed (the race is in the text, and in every variation
    /// key: the build, skin and chest family a toy guard draws differ from a Planoman guard's of the same seed for
    /// some seed, although the two races share the build weights and the ramp length). A toy resident (no helm)
    /// shows its ears. Over many seeds a toy guard has at most `variants` looks per place.
    /// </summary>
    [Fact]
    public void AToyGuardMapsReplacesHidesAndKeepsItsProp()
    {
        var keys = new HashSet<ulong>();
        var drawsDiffer = 0;
        for (var i = 0; i < 200; i++)
        {
            var seed = $"Ashford:{i}";
            var toy = NpcLook.For(Guard(seed, Toy, "Ashford"), Ctx, Emblems, false);
            var planoman = NpcLook.For(Guard(seed, null, "Ashford"), Ctx, Emblems, false);
            if (i < 3) foreach (var p in toy.Pieces) _out.WriteLine($"{seed} {p.Layer} {p.Slot,-10} {p.PieceId,-24} {p.Material,-8} '{p.Param}'");
            Assert.Empty(toy.Notices);
            var ids = Ids(toy);
            Assert.Equal(Toy, toy.Race);
            Assert.True(toy.Muted);
            Assert.Contains("toy.band.cranium", ids);
            Assert.DoesNotContain("helm.open", ids);
            Assert.Contains("helm.open", Ids(planoman));
            Assert.Contains("toy.ring.R", ids);
            Assert.Contains("toy.ring.L", ids);
            Assert.DoesNotContain("pad.medium.R", ids);
            Assert.Contains("pad.medium.R", Ids(planoman));
            // The ring restates no surface, so it is a body piece of the drawn chest family (a replacement inherits
            // slot, layer and group, never surface, spec 3.1.12): spec 4.2 step 6 colours it as that family's torso.
            var torso = toy.Pieces.Single(p => p.PieceId is "padded.torso" or "mail.torso");
            Assert.Equal(torso.Material, toy.Pieces.Single(p => p.PieceId == "toy.ring.R").Material);
            Assert.DoesNotContain("toy.ear.R", ids);
            Assert.DoesNotContain("toy.ear.L", ids);
            Assert.Contains("toy.mount", ids);
            Assert.True(ids.Contains("toy.crest.spined") ^ ids.Contains("toy.crest.ridged"));
            Assert.True(ids.Contains("toy.trailer.plates.R") ^ ids.Contains("toy.trailer.flat.R"));
            Assert.Equal(planoman.Held.Select(h => (h.Hand, h.Family, h.Material, h.PoseClass)), toy.Held.Select(h => (h.Hand, h.Family, h.Material, h.PoseClass)));
            Assert.Contains(toy.Held, h => h.Family == "spear");
            Assert.Contains("faction.tabard", ids);
            Assert.NotEqual(planoman.MeshKey, toy.MeshKey);
            Assert.StartsWith("kit=1|race=toy|", toy.MeshText());
            Assert.Equal(planoman.ArmSplayDeg + 5f, toy.ArmSplayDeg);
            keys.Add(toy.MeshKey);
            string Chest(LookRecipe l) => l.Pieces.Any(p => p.PieceId.StartsWith("padded.", StringComparison.Ordinal)) ? "padded" : "mail";
            if ((toy.Build, toy.SkinTone, Chest(toy)) != (planoman.Build, planoman.SkinTone, Chest(planoman))) drawsDiffer++;
        }
        _out.WriteLine($"seeds whose build, skin or chest family differ between the races: {drawsDiffer} of 200");
        Assert.True(drawsDiffer > 0, "the race must enter the villager's variation keys (D102)");
        _out.WriteLine($"toy guards at one place: {keys.Count} looks");
        Assert.InRange(keys.Count, 1, NpcLooksConfig.BuiltIn.Presets["guard"].Variants);

        var resident = NpcLook.For(Role("Resident", "Ashford:7", Toy, "Ashford"), Ctx, Emblems, false);
        Assert.Contains("toy.ear.R", Ids(resident));
        Assert.Contains("toy.ear.L", Ids(resident));
    }

    /// <summary>
    /// A worn prop's replacement is drawn in its own material when it names one (the fixture's headcloth: cloth),
    /// else in the prop's (the straw hat's bamboo; spec 3.1.12); a prop the race wears as built stays as built; a
    /// gear replacement is coloured by its family's rule over the slot's materials (spec 4.2 step 6): the toy harness
    /// that replaces the tunic's torso takes the light family's leather on a body surface and the item's metal on a
    /// trim surface.
    /// </summary>
    [Fact]
    public void AReplacementIsColouredByItsSlotOrItsProp()
    {
        var farmer = NpcLook.For(Role("Farmer", "f:1", Toy), Ctx, Emblems, false);
        Assert.DoesNotContain("prop.strawhat", Ids(farmer));
        Assert.Equal("cloth", farmer.Pieces.Single(p => p.PieceId == "toy.headcloth").Material);
        var keeper = NpcLook.For(Role("Keeper", "k:1", Toy), Ctx, Emblems, false);
        Assert.Contains("prop.softcap", Ids(keeper));   // asBuilt
        Assert.Contains("prop.apron", Ids(keeper));     // asBuilt
        var merchant = NpcLook.For(Role("Merchant", "m:1", Toy), Ctx, Emblems, false);
        Assert.Contains("prop.pack", Ids(merchant));    // asBuilt

        var json = FixtureJson();
        Piece(json, "toy.headcloth").Remove("material");
        var noOwn = CtxOf(json);
        Assert.Equal("bamboo", NpcLook.For(Role("Farmer", "f:1", Toy), noOwn, Emblems, false).Pieces.Single(p => p.PieceId == "toy.headcloth").Material);

        var chest = LookTestKit.Preview("chestplate", "light", 1, "iron");
        var body = PlayerLook.For(LookTestKit.Equipped(("chestplate", chest)), new PlayerLookState(null, Toy), Ctx);
        Assert.DoesNotContain("tunic.torso", Ids(body));
        var harness = body.Pieces.Single(p => p.PieceId == "toy.harness");
        Assert.Equal(("leather", "chestplate"), (harness.Material, harness.EquipSlot));
        json = FixtureJson();
        Piece(json, "toy.harness")["surface"] = "trim";
        var trim = PlayerLook.For(LookTestKit.Equipped(("chestplate", chest)), new PlayerLookState(null, Toy), CtxOf(json));
        Assert.Equal("iron", trim.Pieces.Single(p => p.PieceId == "toy.harness").Material);
    }

    private static JsonObject Piece(JsonObject kit, string id)
        => kit["pieces"]!.AsArray().OfType<JsonObject>().Single(p => (string?)p["id"] == id);

    /// <summary>
    /// D102: a detail layer with a climate map is a property of the place. Every toy villager of one place shares
    /// its trailer form whatever its seed or role; two places can differ; a known climate decides it outright
    /// (cold: plates, damp and mild: flat); a villager in no settlement keys on "world". A layer without a climate
    /// (the crest) is drawn per villager, so one place shows more than one crest.
    /// </summary>
    [Fact]
    public void OneVillageSharesItsClimateLayer()
    {
        string Trailer(LookRecipe l) => Ids(l).Contains("toy.trailer.plates.R") ? "plates" : Ids(l).Contains("toy.trailer.flat.R") ? "flat" : "none";
        var byPlace = new Dictionary<string, string>(StringComparer.Ordinal);
        var crests = new HashSet<string>();
        foreach (var place in new[] { "Ashford", "Mere", "Korvale", "Thornwick", "Brindle", "Oakhollow" })
        {
            var forms = new HashSet<string>();
            for (var i = 0; i < 24; i++)
            {
                var look = NpcLook.For(i % 2 == 0 ? Guard($"{place}:{i}", Toy, place) : Role("Resident", $"{place}:{i}", Toy, place), Ctx, Emblems, false);
                forms.Add(Trailer(look));
                crests.Add(Ids(look).Contains("toy.crest.spined") ? "spined" : "ridged");
            }
            Assert.Single(forms);
            byPlace[place] = forms.Single();
            Assert.Equal(byPlace[place], NpcLook.FeatureOption(Ctx.Kit.Races[Toy].Features["trailers"], new NpcFacts { Id = "x", LookSeed = "x", Place = place }, "unused"));
        }
        _out.WriteLine(string.Join(", ", byPlace.Select(kv => $"{kv.Key}={kv.Value}")));
        Assert.Equal(2, byPlace.Values.Distinct().Count());
        Assert.Equal(2, crests.Count);
        foreach (var (climate, form) in new[] { ("cold", "plates"), ("damp", "flat"), ("mild", "flat") })
            foreach (var place in byPlace.Keys)
                Assert.Equal(form, Trailer(NpcLook.For(Guard($"{place}:1", Toy, place, climate), Ctx, Emblems, false)));
        var nowhere = NpcLook.For(Guard("w:1", Toy), Ctx, Emblems, false);
        var world = NpcLook.For(Guard("w:2", Toy, NpcLook.NoPlace), Ctx, Emblems, false);
        Assert.Equal(Trailer(world), Trailer(nowhere));
    }

    /// <summary>D103 accentFrom: "seed" draws one accent per villager (the fixture's toy, three accents, more than one
    /// of them over a crowd); "skin" takes the accent at the skin's index; "none" is -1 and the text writes -1.</summary>
    [Fact]
    public void TheAccentFollowsAccentFrom()
    {
        var seen = new HashSet<int>();
        for (var i = 0; i < 40; i++) seen.Add(NpcLook.For(Role("Resident", $"a:{i}", Toy), Ctx, Emblems, false).AccentTone);
        Assert.Subset(new HashSet<int> { 0, 1, 2 }, seen);
        Assert.True(seen.Count > 1);

        var json = FixtureJson();
        json["races"]![Toy]!["tones"]!["accentFrom"] = "skin";
        var bySkin = CtxOf(json);
        for (var i = 0; i < 40; i++)
        {
            var look = NpcLook.For(Role("Resident", $"a:{i}", Toy), bySkin, Emblems, false);
            Assert.Equal(Math.Min(look.SkinTone, 2), look.AccentTone);
        }
        json["races"]![Toy]!["tones"]!["accentFrom"] = "none";
        var none = NpcLook.For(Role("Resident", "a:1", Toy), CtxOf(json), Emblems, false);
        Assert.Equal(-1, none.AccentTone);
        Assert.Contains("|accent=-1|", none.MeshText());
    }

    // ---- the placer's frames (spec 3.1.5, D100, D108; 4.7's look-side calls) ----------------------------------------

    /// <summary>
    /// A robe (panels from the hip and the knee) over billowing robe trousers, previewed on the toy. (1) D100's
    /// height map moves a kit panel's hinge with the toy's hip: robe.panel.BS.R hangs from body height 0.30, between
    /// the canonical knee (0.27) and hip (0.50), which the map carries onto the toy's knee (0.25) and hip (0.48), with
    /// the billow's keys carried by the bone-s map; on the fixture kit without its canon block it is placed elsewhere
    /// (0.038 against 0.048 when this was written). The front panel's own hinge moves too, by about 0.0005, under
    /// the 0.001 a Param resolves, so the row reads the back-shin panel. (2) D108's rest frame moves a front panel's
    /// hinge with the toy's crouched knee (hip 14 degrees forward, knee 28 back): without the toy's restLeg the front
    /// panel needs less room (0.000 against 0.040). (3) The identity frames give today's Param exactly: Planoman on
    /// the fixture kit (its canon matches the standard round body, its root restLeg is zero) places every piece as
    /// Planoman on the revision-2 kit, which has no frames at all.
    /// FX-2S (S7a's flag): row (3)'s reference was Planoman on the SHIPPED kit, which was the revision-2 body when S3
    /// wrote it; since S7a the shipped Planoman is the heroic G with a canon block and a rest crouch, so its back-shin
    /// panel reads 0.044 and its MeshText kit=2, and the row compared two different bodies. The reference is now the
    /// saved revision-2 kit (fixtures/humanoid-kit-rev2.json) given only the schema keys a revision-3 kit must carry
    /// (Planoman's race block, player.race, envelope.playerBuilds), so the row still asks what it asked: frames that
    /// are the identity move nothing. Its fixture: the toy's own frames (rows 1 and 2) are not the identity and do
    /// move the panels.
    /// </summary>
    [Fact]
    public void TheFramesMoveThePanelsAndTheIdentityFramesDoNot()
    {
        var robe = LookTestKit.Equipped(("chestplate", LookTestKit.Preview("chestplate", "robes", 1, "cloth")),
                                        ("leggings", LookTestKit.Preview("leggings", "robes", 3, "cloth")));
        LookRecipe On(LookContext ctx, string? race) => PlayerLook.For(robe, new PlayerLookState(null, race), ctx);

        var noCanon = FixtureJson();
        noCanon.Remove("canon");
        var noCanonCtx = CtxOf(noCanon);
        var straight = FixtureJson();
        straight.Remove("canon");
        foreach (var (_, b) in straight["races"]![Toy]!["builds"]!.AsObject()) b!.AsObject().Remove("restLeg");
        var straightCtx = CtxOf(straight);

        var mapped = On(Ctx, Toy);
        var unmapped = On(noCanonCtx, Toy);
        var upright = On(straightCtx, Toy);
        foreach (var id in new[] { "robe.panel.F.R", "robe.panel.BS.R", "robe.panel.O.R" })
            _out.WriteLine($"{id}: mapped '{ParamOf(mapped, id)}', no canon '{ParamOf(unmapped, id)}', no canon or restLeg '{ParamOf(upright, id)}'");
        double Hinge(LookRecipe l, string id) => double.Parse(ParamOf(l, id).Split(',')[1], System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(Math.Abs(Hinge(mapped, "robe.panel.BS.R") - Hinge(unmapped, "robe.panel.BS.R")) >= 0.005,
                    $"the height map must move the back-shin panel's hinge ({ParamOf(mapped, "robe.panel.BS.R")} vs {ParamOf(unmapped, "robe.panel.BS.R")})");
        Assert.True(Hinge(unmapped, "robe.panel.F.R") > Hinge(upright, "robe.panel.F.R"),
                    $"the crouched knee must push the front panel's hinge forward ({Hinge(unmapped, "robe.panel.F.R")} vs {Hinge(upright, "robe.panel.F.R")})");

        var rev2 = JsonNode.Parse(File.ReadAllText(KitCatalogTests.FixturePath("humanoid-kit-rev2.json")))!.AsObject();
        rev2["races"] = JsonNode.Parse("""{ "planoman": { "weight": 1.00, "player": true, "stature": 1.70, "gearScale": 1.00, "restSplayAddDeg": 0, "nameFeature": [] } }""");
        rev2["player"]!["race"] = KitCatalog.Planoman;
        rev2["envelope"]!["playerBuilds"] = new JsonArray("standard");
        // D95's per-build hit, which a kit with races must carry: the revision-2 body's (S1a's numbers, as the toy
        // fixture and RaceCanonTests.GKitJson type them). No look reads it.
        foreach (var (b, (r, h)) in new Dictionary<string, (double, double)> { ["slim"] = (0.38, 1.62), ["standard"] = (0.40, 1.70), ["broad"] = (0.44, 1.76) })
            rev2["builds"]![b]!["hit"] = new JsonObject { ["radius"] = r, ["height"] = h };
        var reference = On(CtxOf(rev2), null);
        foreach (var ctx in new[] { Ctx, noCanonCtx, straightCtx })
        {
            var planoman = On(ctx, null);
            Assert.Equal(reference.Pieces.Select(p => (p.PieceId, p.Param)), planoman.Pieces.Select(p => (p.PieceId, p.Param)));
            Assert.Equal(reference.MeshText(), planoman.MeshText());
        }
        Assert.Contains(reference.Pieces, p => p.PieceId == "robe.panel.F.R" && p.Param.Length > 0);
    }
}
