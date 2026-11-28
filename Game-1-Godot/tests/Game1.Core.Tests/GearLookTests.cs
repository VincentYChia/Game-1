using System.Text.Json.Nodes;
using Game1.Core.Content;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Core.Vfx;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// The look context the look tests read: the six shipped people configs, the game's visual rows, weapon-fx.json,
/// the recipe hints and the village tints, built the way PeopleLibrary.Context will (LookContext.Create), plus
/// the game's own equipment database for real items. One copy, shared by the five look test files.
/// </summary>
internal static class LookTestKit
{
    public static string Root => LookConfigTests.Root;

    public static readonly Lazy<RecipeDatabase> Recipes = new(() =>
    {
        var db = new RecipeDatabase();
        db.LoadFromFiles(Root);
        // F7: the installed updates' recipes too, as the game boots them (CombatWorld, GameEquipment), so the Update-1
        // weapons read their own recipes rather than the tier default.
        UpdateLoader.LoadAll(Root, new EquipmentDatabase(), new SkillDatabase(), new MaterialDatabase(), db, new TitleDatabase());
        return db;
    });

    public static readonly Lazy<LookContext> Shipped = new(() => Make());

    public static KitCatalog Kit()
    {
        var (kit, warning, _) = KitCatalog.Load(Root);
        Assert.Null(warning);
        return kit!;
    }

    public static WeaponModelsCatalog Weapons()
    {
        var (w, warning, _) = WeaponModelsCatalog.Load(Root);
        Assert.Null(warning);
        return w!;
    }

    /// <summary>The shipped context, or one with a fixture kit or held catalog in place of the shipped file.</summary>
    public static LookContext Make(KitCatalog? kit = null, WeaponModelsCatalog? weapons = null, NpcLooksConfig? npc = null)
    {
        var (ctx, notices) = LookContext.Create(
            GearLooksConfig.Load(Root).Config, kit ?? Kit(), weapons ?? Weapons(), MaterialPaletteConfig.Load(Root).Config,
            npc ?? NpcLooksConfig.Load(Root).Config, GameEquipment.Rows.Value, WeaponFxConfig.Load(Root), Recipes.Value, Root);
        Assert.Empty(notices);
        return ctx;
    }

    public static EquipmentItem Item(string id) => GameEquipment.Item(id);

    /// <summary>A D66 preview item as W0g's loadout builds it: the id carries family, tier and material; the
    /// written fields are only what the loadout knows.</summary>
    public static EquipmentItem Preview(string slot, string family, int tier, string material, string weightTag = "", bool shield = false)
        => new()
        {
            ItemId = $"preview:{slot}:{family}:{tier}:{material}", Name = "Preview", Tier = tier, Rarity = "common", Slot = slot,
            Subtype = family, ItemType = shield ? "shield" : "armor",
            Tags = weightTag.Length > 0 ? new List<string> { weightTag } : new List<string>(),
        };

    /// <summary>A plain test item with the fields a look reads.</summary>
    public static EquipmentItem Plain(string id, string slot, string subtype, params string[] tags)
        => new() { ItemId = id, Name = id, Tier = 1, Rarity = "common", Slot = slot, Subtype = subtype, ItemType = "armor", Tags = tags.ToList() };

    public static JsonObject Enchantment(string id, string type)
        => new() { ["enchantment_id"] = id, ["name"] = id, ["effect"] = new JsonObject { ["type"] = type, ["value"] = 0.1 } };

    public static EquipmentManager Equipped(params (string Slot, EquipmentItem Item)[] items)
    {
        var eq = new EquipmentManager();
        foreach (var (slot, item) in items) eq.Slots[slot] = item;
        return eq;
    }
}

/// <summary>
/// GearLook (people spec 4.2, W0e): the shipped armor maps as section 3.1.9 says, previews read their id first
/// (D66), misses are visible (T20), durability changes nothing (D13), one grade ladder with quality first (D4,
/// D58), and the recipe hints (D56).
///
/// The mutation that turns each red:
/// - Section 3.1.9's typed rows: read the item's material for a body surface (a leather tunic stays leather, an
///   iron boot's shaft is leather), or drop the step-3 tier rule: a typed row goes red.
/// - Previews: read the preview's tags or subtype before its id: "@mail" draws padded or the placeholder.
/// - T20: return a plausible family for an unknown subtype, a plausible glyph for an unknown effect type, or a
///   real material for an unnamed one: MissesAreVisible goes red.
/// - Durability: key anything on DurabilityCurrent: DurabilityChangesNothing goes red.
/// - Grade: read rarity before craft quality: GradeIsOneLadderQualityFirst goes red.
/// </summary>
public class GearLookTests
{
    private readonly ITestOutputHelper _out;

    public GearLookTests(ITestOutputHelper output) => _out = output;

    private static LookContext Ctx => LookTestKit.Shipped.Value;

    private static string[] Typed(params string[] pieceAtMaterial) => pieceAtMaterial.OrderBy(s => s, StringComparer.Ordinal).ToArray();

    private static string[] Got(GearLookResult r)
        => r.Pieces.Select(p => $"{p.PieceId}@{p.Material}").OrderBy(s => s, StringComparer.Ordinal).ToArray();

    // Section 3.1.9, typed: item, slot, family, weight, step, material and every piece with its material.
    public static IEnumerable<object[]> ShippedArmor => new[]
    {
        new object[] { "iron_chestplate", "chestplate", "heavy", "heavy", 2, "iron", Typed(
            "plate.torso@iron", "plate.breast@iron", "plate.ridge@iron", "arming.sleeve.R@cloth_padded",
            "arming.sleeve.L@cloth_padded", "pauldron.R@iron", "pauldron.L@iron", "pauldron.lame.R@iron",
            "pauldron.lame.L@iron", "plate.fauld@iron", "plate.gorget@iron") },
        new object[] { "steel_helm", "helmet", "heavy", "heavy", 2, "steel", Typed(
            "helm.great@steel", "helm.great.slit@steel", "helm.great.rim@steel") },
        new object[] { "steel_leggings", "leggings", "heavy", "heavy", 2, "steel", Typed(
            "cuisse.R@steel", "cuisse.L@steel", "greave.R@steel", "greave.L@steel", "poleyn.R@steel", "poleyn.L@steel",
            "tasset.R@steel", "tasset.L@steel", "cuisse.rim.R@steel", "cuisse.rim.L@steel") },
        // Leather boots with iron toe caps (D18): the body is the family's leather, the trim the item's iron.
        new object[] { "iron_boots", "boots", "light", "light", 1, "iron", Typed(
            "boot.R@leather", "boot.L@leather", "boot.shaft.R@leather", "boot.shaft.L@leather",
            "boot.toecap.R@iron", "boot.toecap.L@iron") },
        // Leather gloves and bracers with iron knuckle studs.
        new object[] { "iron_studded_gauntlets", "gauntlets", "light", "light", 1, "iron", Typed(
            "glove.R@leather", "glove.L@leather", "bracer.light.R@leather", "bracer.light.L@leather",
            "glove.studs.R@iron", "glove.studs.L@iron") },
    };

    [Theory]
    [MemberData(nameof(ShippedArmor))]
    public void ShippedArmorMapsAsTyped(string id, string slot, string family, string weight, int step, string material, string[] pieces)
    {
        var r = GearLook.For(LookTestKit.Item(id), slot, Ctx);
        Assert.Empty(r.Notices);
        Assert.Equal(family, r.Family);
        Assert.Equal(weight, r.Weight);
        Assert.Equal(step, r.Step);
        Assert.Equal(material, r.Material);
        Assert.Equal(pieces, Got(r));
        Assert.All(r.Pieces, p => Assert.Equal(slot, p.EquipSlot));
        Assert.All(r.Pieces, p => Assert.Equal("", p.Param));
    }

    /// <summary>The leather tunic: light, step 1, leather, its variant by hash among no pad, a right pad and a left
    /// pad, and at most one pad whatever the hash (one pad, never two: two pads are medium's read).</summary>
    [Fact]
    public void LeatherTunicIsALightTunicWithAtMostOnePad()
    {
        var r = GearLook.For(LookTestKit.Item("leather_tunic"), "chestplate", Ctx);
        Assert.Empty(r.Notices);
        Assert.Equal(("light", "light", 1, "leather"), (r.Family, r.Weight, r.Step, r.Material));
        Assert.Equal(LookHash.Pick("leather_tunic:chestplate:variant", 3), r.Variant);
        var basePieces = new[]
        {
            "tunic.torso@leather", "tunic.sleeve.R@leather", "tunic.sleeve.L@leather", "tunic.belt@leather",
            "tunic.hem.F.R@leather", "tunic.hem.F.L@leather", "tunic.hem.O.R@leather", "tunic.hem.O.L@leather",
        };
        var pad = r.Variant switch { 1 => new[] { "pad.light.R@leather" }, 2 => new[] { "pad.light.L@leather" }, _ => Array.Empty<string>() };
        Assert.Equal(Typed(basePieces.Concat(pad).ToArray()), Got(r));
        Assert.Equal(6f, r.ArmSplayDeg);
        _out.WriteLine($"leather_tunic variant {r.Variant}");
    }

    [Fact]
    public void PreviewsReadTheirIdFirst()
    {
        // ARMOR_LOADOUT=chestplate:@mail/3/steel: mail (never padded, the other medium family), steel, step 3, quietly.
        var mail = GearLook.For(LookTestKit.Preview("chestplate", "mail", 3, "steel", "medium"), "chestplate", Ctx);
        Assert.Empty(mail.Notices);
        Assert.Equal(("mail", "medium", 3, "steel"), (mail.Family, mail.Weight, mail.Step, mail.Material));
        Assert.Contains(mail.Pieces, p => p.PieceId == "mail.tier.60.R");   // step 3's flared second tier
        Assert.DoesNotContain(mail.Pieces, p => p.PieceId.StartsWith("padded.", StringComparison.Ordinal));

        // @padded: the same weight, the other family, whatever the hash of its id would have chosen.
        var padded = GearLook.For(LookTestKit.Preview("chestplate", "padded", 1, "cloth_padded", "medium"), "chestplate", Ctx);
        Assert.Empty(padded.Notices);
        Assert.Equal(("padded", "medium", 1), (padded.Family, padded.Weight, padded.Step));
        Assert.Contains(padded.Pieces, p => p.PieceId == "padded.torso");

        // A preview of a family the slot does not have is the marked placeholder, not a guess.
        var wrong = GearLook.For(LookTestKit.Preview("helmet", "mail", 1, "iron"), "helmet", Ctx);
        Assert.Equal("placeholder", wrong.Family);
        Assert.Equal(new[] { "placeholder.helmet" }, wrong.Pieces.Select(p => p.PieceId));
        Assert.NotEmpty(wrong.Notices);
    }

    /// <summary>T20: every miss is drawn marked and logged; an absence (an empty slot) is drawn as nothing and says
    /// nothing (D21).</summary>
    [Fact]
    public void MissesAreVisible()
    {
        var player = Ctx.AsPlayer;

        // An unknown armor subtype with no weight tag: the placeholder band on its slot.
        var unknown = GearLook.For(LookTestKit.Plain("zz_mystery", "chestplate", "mystery"), "chestplate", Ctx);
        Assert.Equal(new[] { "placeholder.chestplate" }, unknown.Pieces.Select(p => p.PieceId));
        Assert.Equal("unknown", unknown.Pieces[0].Material);
        Assert.NotEmpty(unknown.Notices);

        // F7: an item with no recipe is its tier's default material (tier 1: iron_ingot, drawn iron), with one notice.
        var noMaterial = GearLook.For(LookTestKit.Plain("zzz_tunic", "chestplate", "tunic", "light"), "chestplate", Ctx);
        Assert.Equal("light", noMaterial.Family);
        Assert.Equal("iron", noMaterial.Material);
        Assert.Single(noMaterial.Notices, n => n.Contains("has no recipe"));

        // An unknown enchantment effect type: the miss glyph (Tongue), never a borrowed glyph.
        var tunic = LookTestKit.Item("leather_tunic");
        tunic.Enchantments.Add(LookTestKit.Enchantment("made_up_2", "made_up_type"));
        var glyphed = GearLook.For(tunic, "chestplate", player);
        Assert.Contains(new FlairItem("armor", "glyph", "Tongue", 2), glyphed.Flair);
        Assert.Equal("Tongue", Ctx.Gear.GlyphMiss);
        Assert.Contains(glyphed.Notices, n => n.Contains("made_up_type"));

        // An unknown accessory subtype: the wrist placeholder.
        var acc = new EquipmentItem
        {
            ItemId = "copper_anklet", Name = "x", Tier = 1, Rarity = "common", Slot = "accessory", Subtype = "anklet",
            ItemType = "accessory",
        };
        var accLook = GearLook.For(acc, "accessory", Ctx);
        Assert.Equal(new[] { "placeholder.wrist" }, accLook.Pieces.Select(p => p.PieceId));
        Assert.NotEmpty(accLook.Notices);

        // The whip swings bare hands and draws the held placeholder stick - not a sword, not nothing.
        var whip = WeaponModelLook.For(LookTestKit.Item("lightning_chain_whip"), "main", true, Ctx);
        Assert.Equal("placeholder", whip.Held!.Family);
        Assert.Equal("unarmed", whip.Held.PoseClass);
        Assert.NotEmpty(whip.Notices);

        // A staff whose element shape word has no focus: the marked focus, never a plain orb. Fixture: the shipped
        // held catalog with fire's shape word (jagged) deleted.
        var json = LookConfigTests.ShippedJson(WeaponModelsCatalog.FileName);
        json["focus"]!["shapes"]!.AsObject().Remove("jagged");
        var noJagged = LookTestKit.Make(weapons: WeaponModelsCatalog.Parse(json.ToJsonString()));
        var staff = WeaponModelLook.For(LookTestKit.Item("fire_crystal_staff"), "main", true, noJagged);
        Assert.Equal("miss", staff.Held!.Focus);
        Assert.Contains(staff.Notices, n => n.Contains("jagged"));
        var shippedStaff = WeaponModelLook.For(LookTestKit.Item("fire_crystal_staff"), "main", true, Ctx);
        Assert.Equal("jagged", shippedStaff.Held!.Focus);

        // An empty slot: nothing, and no notice.
        var bare = PlayerLook.For(new EquipmentManager(), new PlayerLookState(null), Ctx);
        Assert.Empty(bare.Notices);
        Assert.Empty(bare.Held);
        Assert.Equal(new[] { "hair.crop" }, bare.Pieces.Select(p => p.PieceId));
    }

    /// <summary>D13: durability shows nothing in v1, so a worn-out item looks exactly like a new one.</summary>
    [Fact]
    public void DurabilityChangesNothing()
    {
        foreach (var (id, slot) in new[] { ("iron_chestplate", "chestplate"), ("leather_tunic", "chestplate"), ("steel_helm", "helmet") })
        {
            var fresh = LookTestKit.Item(id);
            var broken = LookTestKit.Item(id);
            broken.DurabilityCurrent = 0;
            var a = GearLook.For(fresh, slot, Ctx.AsPlayer);
            var b = GearLook.For(broken, slot, Ctx.AsPlayer);
            Assert.Equal(a.Pieces, b.Pieces);
            Assert.Equal(a.Flair, b.Flair);
            Assert.Equal((a.Family, a.Step, a.Variant, a.Material), (b.Family, b.Step, b.Variant, b.Material));

            var la = PlayerLook.For(LookTestKit.Equipped((slot, fresh)), new PlayerLookState(null), Ctx);
            var lb = PlayerLook.For(LookTestKit.Equipped((slot, broken)), new PlayerLookState(null), Ctx);
            Assert.Equal(la.FullText(), lb.FullText());
        }
    }

    /// <summary>D4, D58: one ladder, quality first (the word, else the economy's score), else rarity through the
    /// aliases; an edge glint from rung 3 on the armor slot that holds the rung.</summary>
    [Fact]
    public void GradeIsOneLadderQualityFirst()
    {
        var gear = Ctx.Gear;
        var item = LookTestKit.Item("steel_helm");                          // uncommon: rung 1
        Assert.Equal((1, "rarity"), GradeRung.For(item, gear));
        item.Bonuses["craft_quality"] = "Masterwork";                       // the word wins over rarity
        Assert.Equal((3, "quality"), GradeRung.For(item, gear));
        item.Bonuses["craft_quality_score"] = 95;                           // and over the score
        Assert.Equal((3, "quality"), GradeRung.For(item, gear));
        item.Bonuses.Remove("craft_quality");
        Assert.Equal((4, "qualityScore"), GradeRung.For(item, gear));       // the score, written as an int by code
        foreach (var (points, rung) in new[] { (0, 0), (24, 0), (25, 1), (49, 1), (50, 2), (74, 2), (75, 3), (89, 3), (90, 4), (100, 4) })
            Assert.Equal(rung, GradeRung.FromQualityPoints(points, gear));

        var mythical = LookTestKit.Item("steel_helm");
        var alias = new EquipmentItem { ItemId = "x_helm", Name = "x", Tier = 1, Rarity = "mythical", Slot = "helmet" };
        Assert.Equal((4, "rarity"), GradeRung.For(alias, gear));            // mythical -> mythic -> min(5, 4)
        var odd = new EquipmentItem { ItemId = "x_helm", Name = "x", Tier = 1, Rarity = "Shiny", Slot = "helmet" };
        var notices = new List<string>();
        Assert.Equal((0, "rarity"), GradeRung.For(odd, gear, notices));
        Assert.Single(notices);

        // The glint: rung 3 or more, anchored on the armor slot's code; never below.
        mythical.Bonuses["craft_quality"] = "Superior";
        Assert.DoesNotContain(GearLook.For(mythical, "helmet", Ctx.AsPlayer).Flair, f => f.Kind == "glint");
        mythical.Bonuses["craft_quality"] = "Legendary";
        Assert.Contains(new FlairItem("armor", "glint", "4", gear.SlotCodes["helmet"]), GearLook.For(mythical, "helmet", Ctx.AsPlayer).Flair);
        // Villagers and the plain context get no flair at all (D51).
        Assert.Empty(GearLook.For(mythical, "helmet", Ctx).Flair);
    }

    /// <summary>Glyphs: one per enchantment, its family's silhouette, its level as notches, at most perItem.</summary>
    [Fact]
    public void GlyphsAreOnePerEnchantmentWithNotches()
    {
        var item = LookTestKit.Item("iron_chestplate");
        item.Enchantments.Add(LookTestKit.Enchantment("protection_3", "damage_reduction"));
        item.Enchantments.Add(LookTestKit.Enchantment("thorns", "reflect_damage"));
        var r = GearLook.For(item, "chestplate", Ctx.AsPlayer);
        Assert.Equal(new[] { new FlairItem("armor", "glyph", "Hoop", 3), new FlairItem("armor", "glyph", "Shard", 1) },
                     r.Flair.Where(f => f.Kind == "glyph"));
        for (var i = 0; i < 10; i++) item.Enchantments.Add(LookTestKit.Enchantment($"sharpness_{i}", "damage_multiplier"));
        Assert.Equal(Ctx.Gear.GlyphCaps.PerItem, GearLook.For(item, "chestplate", Ctx.AsPlayer).Flair.Count(f => f.Kind == "glyph"));
    }

    /// <summary>The accessories: their piece, the item's material, and (players) a hum for an elemental tag.</summary>
    [Fact]
    public void AccessoriesWearTheirPieceAndHum()
    {
        var ring = GearLook.For(LookTestKit.Item("copper_fire_ring"), "accessory", Ctx.AsPlayer);
        Assert.Empty(ring.Notices);
        Assert.Equal(new[] { "acc.ring@copper" }, Got(ring));
        Assert.Contains(new FlairItem("accessory", "hum", "fire", 0), ring.Flair);
        var amulet = GearLook.For(LookTestKit.Item("iron_water_amulet"), "accessory", Ctx.AsPlayer);
        Assert.Equal(new[] { "acc.amulet@iron" }, Got(amulet));
        var bracelet = GearLook.For(LookTestKit.Item("steel_lightning_bracelet"), "accessory", Ctx.AsPlayer);
        Assert.Equal(new[] { "acc.bracelet@steel" }, Got(bracelet));
    }

    /// <summary>D56's recipe route: the material the recipe uses most, ties to the ordinal-smallest word, the
    /// ordinal-first recipe of an output winning.</summary>
    [Fact]
    public void MaterialHintsFollowTheRecipe()
    {
        static Recipe R(string id, string output, params (string Mat, int Qty)[] inputs)
        {
            var arr = new JsonArray();
            foreach (var (m, q) in inputs) arr.Add(new JsonObject { ["materialId"] = m, ["quantity"] = q });
            return new Recipe { RecipeId = id, OutputId = output, OutputQty = 1, StationType = "smithing", StationTier = 1, Inputs = arr };
        }
        var db = new RecipeDatabase();
        foreach (var r in new[]
                 {
                     R("b_two", "plank_sword", ("iron_ingot", 2), ("oak_plank", 3)),       // wood 3 > iron 2
                     R("a_one", "tie_sword", ("steel_ingot", 2), ("copper_ingot", 2)),     // a tie: copper < steel
                     R("z_late", "plank_sword", ("iron_ingot", 9)),                        // a second recipe: ignored
                     R("c_hide", "pelt_cap", ("wolf_pelt", 1), ("unknown_gem", 5)),        // ids map; a gem says nothing
                 })
            db.Recipes[r.RecipeId] = r;
        var hints = MaterialHints.FromRecipes(db, Ctx.Gear);
        Assert.Equal("wood_light", hints["plank_sword"]);
        Assert.Equal("copper", hints["tie_sword"]);
        Assert.Equal("leather", hints["pelt_cap"]);

        // The shipped recipes: every hint is a palette material.
        var shipped = Ctx.MaterialHints;
        Assert.NotEmpty(shipped);
        Assert.All(shipped.Values, m => Assert.True(Ctx.Palette.Materials.ContainsKey(m), m));
    }
}
