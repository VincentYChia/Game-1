using System.Text.Json.Nodes;
using Game1.Core.Data;
using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// WeaponModelLook (people spec 4.3, W0e): every hand item the game ships draws the model of the class its swing
/// resolves to, with the pose family, hand, grip, material and focus typed here. A new hand item fails the
/// coverage row until it is typed, so "every shipped hand item" stays true.
///
/// The mutation that turns each red:
/// - Map the whip (or any claimed-but-unresolved word) to a nearby class: the whip row goes red (D21).
/// - Draw a main-hand shield on the right, or pose it as anything but unarmed: the iron_round_shield row (D50).
/// - Send fishing rods or the sickle through WeaponClass: they resolve unarmed and the toolSwing rows go red.
/// - Drop the "tool" hand: the gathering axes draw the battle axe, not axe_tool.
/// - Give tools a hum, or read the preview's subtype before its id: ToolsNeverHum / PreviewShieldsReadTheirId.
/// </summary>
public class WeaponModelLookTests
{
    private readonly ITestOutputHelper _out;

    public WeaponModelLookTests(ITestOutputHelper output) => _out = output;

    private static LookContext Ctx => LookTestKit.Shipped.Value;

    /// <summary>id, hand, family, PoseClass, AttachLeft, Grip, material, focus - with the off hand empty.</summary>
    // F7: Material is what each item's RECIPE says (its top field input, else the palette's fieldFallback), never its
    // id: fire_crystal_staff is its mithril, composite_longbow its ash planks, steel_pickaxe its ironwood (its recipe has
    // no steel), and the etherion of the T4 weapons draws the adamantine swatch until etherion has its own.
    public static readonly (string Id, string Hand, string Family, string Pose, bool Left, string Grip, string Material, string Focus)[] Typed =
    {
        ("iron_shortsword", "main", "sword_1h", "sword_1h", false, "hilt:-0.12", "iron", ""),
        ("steel_longsword", "main", "sword_1h", "sword_1h", false, "hilt:-0.12", "steel", ""),
        ("blood_reaver", "main", "sword_1h", "sword_1h", false, "one", "adamantine", ""),
        ("inferno_blade", "main", "sword_2h", "sword_2h", false, "hilt:-0.14", "adamantine", ""),
        ("copper_dagger", "main", "dagger", "dagger", false, "one", "copper", ""),
        ("mithril_dagger", "main", "dagger", "dagger", false, "one", "mithril", ""),
        ("steel_battleaxe", "main", "axe", "axe", false, "hilt:-0.18", "steel", ""),
        ("iron_warhammer", "main", "hammer_2h", "hammer_2h", false, "spaced:-0.20", "iron", ""),
        ("frostbite_hammer", "main", "hammer_2h", "hammer_2h", false, "spaced:-0.20", "crystal", ""),
        ("copper_spear", "main", "spear", "spear", false, "spaced:-0.45", "copper", ""),
        ("void_piercer", "main", "spear", "spear", false, "spaced:-0.45", "adamantine", ""),
        ("fire_crystal_staff", "main", "staff", "staff", false, "spaced:-0.40", "mithril", "jagged"),
        // D12: the bow is held in the LEFT hand.
        ("composite_longbow", "main", "bow", "bow", true, "bow", "wood_light", ""),
        ("pine_shortbow", "main", "bow", "bow", true, "bow", "wood_light", ""),
        // D50: a main-hand shield is drawn on the left and the right fist swings unarmed, as the sim does.
        ("iron_round_shield", "main", "buckler", "unarmed", true, "one", "iron", ""),
        // D21: the whip is claimed and unresolved, swings bare hands, and draws the marked stick.
        ("lightning_chain_whip", "main", "placeholder", "unarmed", false, "one", "adamantine", ""),
        // A main-hand tool: its own model, swung with the tool poses.
        ("bamboo_fishing_rod", "main", "fishing_rod", "toolSwing", false, "one", "copper", ""),
        ("reinforced_fishing_rod", "main", "fishing_rod", "toolSwing", false, "one", "steel", ""),
        ("mithril_fishing_rod", "main", "fishing_rod", "toolSwing", false, "one", "mithril", ""),
        ("worldtree_fishing_rod", "main", "fishing_rod", "toolSwing", false, "one", "adamantine", ""),
        ("steel_sickle", "main", "sickle", "toolSwing", false, "one", "steel", ""),
        // The gathering tools, swapped into the main hand while gathering (D50).
        ("copper_axe", "tool", "axe_tool", "tool", false, "one", "copper", ""),
        ("iron_axe", "tool", "axe_tool", "tool", false, "one", "iron", ""),
        ("steel_axe", "tool", "axe_tool", "tool", false, "one", "steel", ""),
        ("mithril_axe", "tool", "axe_tool", "tool", false, "one", "mithril", ""),
        ("copper_pickaxe", "tool", "pickaxe", "tool", false, "one", "copper", ""),
        ("iron_pickaxe", "tool", "pickaxe", "tool", false, "one", "iron", ""),
        ("steel_pickaxe", "tool", "pickaxe", "tool", false, "one", "wood_dark", ""),
        ("mithril_pickaxe", "tool", "pickaxe", "tool", false, "one", "mithril", ""),
    };

    public static IEnumerable<object[]> TypedRows => Typed.Select(t => new object[] { t.Id });

    [Theory]
    [MemberData(nameof(TypedRows))]
    public void EveryShippedHandItemDrawsItsClass(string id)
    {
        var t = Typed.Single(x => x.Id == id);
        var item = LookTestKit.Item(id);
        var r = WeaponModelLook.For(item, t.Hand, true, Ctx);
        var h = r.Held!;
        _out.WriteLine($"{id}: {h} type={item.ItemType} subtype={item.Subtype} hand={item.HandType} notices={string.Join(" | ", r.Notices)}");
        Assert.Equal(t.Family, h.Family);
        Assert.Equal(t.Pose, h.PoseClass);
        Assert.Equal(t.Left, h.AttachLeft);
        Assert.Equal(t.Grip, h.Grip);
        Assert.Equal(t.Material, h.Material);
        Assert.Equal(t.Focus, h.Focus);
        Assert.Equal("main", h.Hand);
        Assert.Equal((int)item.Tier, h.Step);
        Assert.Equal(0, h.Variant);
        // Only the whip is a miss; every other shipped hand item draws quietly.
        if (t.Family == "placeholder") Assert.NotEmpty(r.Notices); else Assert.Empty(r.Notices);
    }

    /// <summary>The coverage half: the typed table is exactly the game's hand items (every mainHand or offHand item
    /// and every gathering tool of the database the game boots), so a new hand item is a red row until typed.</summary>
    [Fact]
    public void TheTableCoversEveryShippedHandItem()
    {
        var db = GameEquipment.Booted.Value;
        var hand = db.Items.Keys.Select(db.CreateEquipmentFromId).OfType<EquipmentItem>()
                     .Where(i => i.Slot is "mainHand" or "offHand" || i.ItemType == "tool")
                     .Select(i => i.ItemId).OrderBy(s => s, StringComparer.Ordinal).ToArray();
        Assert.Equal(hand, Typed.Select(t => t.Id).OrderBy(s => s, StringComparer.Ordinal).ToArray());
    }

    /// <summary>Spec 4.3's grip rule: a versatile item takes its two-hand mode only with the off hand empty
    /// (fact 33); in the off hand an item attaches left.</summary>
    [Fact]
    public void VersatileGripNeedsAnEmptyOffHand()
    {
        var sword = LookTestKit.Item("iron_shortsword");
        Assert.Equal("hilt:-0.12", WeaponModelLook.For(sword, "main", true, Ctx).Held!.Grip);
        Assert.Equal("one", WeaponModelLook.For(sword, "main", false, Ctx).Held!.Grip);
        var off = WeaponModelLook.For(LookTestKit.Item("copper_dagger"), "off", false, Ctx).Held!;
        Assert.Equal(("off", true, "dagger"), (off.Hand, off.AttachLeft, off.Family));
        Assert.Null(WeaponModelLook.For(null, "main", true, Ctx).Held);
    }

    /// <summary>D66: offHand:@tower draws the tower, on the left, posed at its off-hand anchor; a preview naming no
    /// shield family is the placeholder.</summary>
    [Fact]
    public void PreviewShieldsReadTheirId()
    {
        var tower = WeaponModelLook.For(LookTestKit.Preview("offHand", "tower", 1, "iron", shield: true), "off", true, Ctx);
        Assert.Empty(tower.Notices);
        Assert.Equal(("tower", true, "offhand", 1, "iron"),
                     (tower.Held!.Family, tower.Held.AttachLeft, tower.Held.PoseClass, tower.Held.Step, tower.Held.Material));
        var kite = WeaponModelLook.For(LookTestKit.Preview("offHand", "kite", 3, "steel", shield: true), "off", true, Ctx);
        Assert.Equal(("kite", 3, "steel"), (kite.Held!.Family, kite.Held.Step, kite.Held.Material));
        var bad = WeaponModelLook.For(LookTestKit.Preview("offHand", "sword_1h", 1, "iron"), "off", true, Ctx);
        Assert.Equal("placeholder", bad.Held!.Family);
        Assert.NotEmpty(bad.Notices);
    }

    /// <summary>Flair on held items (players only): glyphs and the glint at the hand; the hum only on a weapon whose
    /// look is elemental; tools never hum, whatever they are tagged.</summary>
    [Fact]
    public void ToolsNeverHumWeaponsDo()
    {
        var player = Ctx.AsPlayer;
        var staff = WeaponModelLook.For(LookTestKit.Item("fire_crystal_staff"), "main", true, player);
        Assert.Contains(new FlairItem("main", "hum", "fire", 0), staff.Flair);
        Assert.Empty(WeaponModelLook.For(LookTestKit.Item("fire_crystal_staff"), "main", true, Ctx).Flair);
        Assert.DoesNotContain(WeaponModelLook.For(LookTestKit.Item("iron_shortsword"), "main", true, player).Flair, f => f.Kind == "hum");

        var fiery = new EquipmentItem
        {
            ItemId = "copper_pickaxe", Name = "x", Tier = 1, Rarity = "legendary", Slot = "pickaxe", Subtype = "pickaxe",
            ItemType = "tool", EffectTags = new JsonArray("fire"),
        };
        fiery.Enchantments.Add(LookTestKit.Enchantment("efficiency_2", "gathering_speed_multiplier"));
        var tool = WeaponModelLook.For(fiery, "tool", true, player);
        Assert.DoesNotContain(tool.Flair, f => f.Kind == "hum");
        Assert.Contains(new FlairItem("main", "glyph", "Dash", 2), tool.Flair);
        Assert.Contains(tool.Flair, f => f.Kind == "glint" && f.Word == "4" && f.Level == 0);
    }

    /// <summary>The held mesh key (spec 4.1) carries the model, never the hand, grip or pose. Typed at the shipped
    /// kitVersion, 2 since S7a (spec 3.1: the heroic G); a held item is in tiles and the same on every body (O17), so
    /// only the version field of its text moved.</summary>
    [Fact]
    public void HeldMeshKeyIsTheModel()
    {
        var a = new HeldLook("main", "sword_1h", 2, 0, "iron", "", "hilt:-0.12", false, "sword_1h");
        Assert.Equal(a.MeshKey(2, false), (a with { Hand = "holster", Grip = "one" }).MeshKey(2, false));
        Assert.NotEqual(a.MeshKey(2, false), (a with { Material = "steel" }).MeshKey(2, false));
        Assert.NotEqual(a.MeshKey(2, false), (a with { Step = 3 }).MeshKey(2, false));
        Assert.NotEqual(a.MeshKey(2, false), a.MeshKey(2, true));
        Assert.NotEqual(a.MeshKey(1, false), a.MeshKey(2, false));
        Assert.Equal(LookHash.Fnv1a64("held|kit=2|sword_1h|2|0|iron||muted=0"), a.MeshKey(2, false));
    }
}
