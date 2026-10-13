using Game1.Core.Data;
using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// PlayerLook (people spec 4.4, W0e) and the outfit steps it shares with NpcLook (hide rules, placement
/// parameters, the sort; spec 3.1.8, 5.4).
///
/// The mutation that turns each red:
/// - PlayerIdentityIsFixed: draw any identity field from the gear or a hash (D13: the player's head, hair and skin
///   are fixed in v1).
/// - ToolOutHolstersTheWeapon: leave the weapon in the hand while a tool is out, or drop it instead of holstering.
/// - OneSlotGlints: keep every armor glint, or break the tie toward the later slot.
/// - The placement rows: read t_out from the wrong layer (a band seeing its own layer), drop a layer-2 shell's
///   t_under, or skip the panel's sampling below its top: the typed Param values go red.
/// - Revision 3 (S3, D92): ThePlayerIsPlanoman: draw the player on any race but kit.Player.Race without a preview,
///   or write the race into a Planoman look's canonical text: red. The race previews on a fixture kit are
///   RaceLookTests'.
/// </summary>
public class PlayerLookTests
{
    private readonly ITestOutputHelper _out;

    public PlayerLookTests(ITestOutputHelper output) => _out = output;

    private static LookContext Ctx => LookTestKit.Shipped.Value;

    private static LookRecipe Look(params (string Slot, EquipmentItem Item)[] items)
        => PlayerLook.For(LookTestKit.Equipped(items), new PlayerLookState(null), Ctx);

    private static string ParamOf(LookRecipe look, string pieceId) => look.Pieces.Single(p => p.PieceId == pieceId).Param;

    /// <summary>D13: a fixed default identity, unmuted, with the mark, whatever is worn.</summary>
    [Fact]
    public void PlayerIdentityIsFixed()
    {
        var kit = Ctx.Kit;
        var looks = new[]
        {
            Look(),
            Look(("chestplate", LookTestKit.Item("iron_chestplate")), ("helmet", LookTestKit.Item("steel_helm"))),
            Look(("chestplate", LookTestKit.Item("leather_tunic")), ("mainHand", LookTestKit.Item("composite_longbow"))),
        };
        foreach (var l in looks)
        {
            Assert.Equal(("standard", "round", 1, 1, "#4E5A6A"), (l.Build, l.Head, l.SkinTone, l.HairTone, l.UnderlayerTint));
            Assert.Equal((kit.Player.Build, kit.Player.Head, kit.Player.Skin, kit.Player.HairTone, kit.Player.Underlayer),
                         (l.Build, l.Head, l.SkinTone, l.HairTone, l.UnderlayerTint));
            Assert.False(l.Muted);
            Assert.True(l.Mark);
            Assert.False(l.DevMarker);
            Assert.Equal(kit.KitVersion, l.KitVersion);
        }
        // The hair is the player's crop, until a helm hides it (helm hides hair.top, spec 3.1.8).
        Assert.Contains(looks[0].Pieces, p => p.PieceId == "hair.crop" && p.Material == "");
        Assert.DoesNotContain(looks[1].Pieces, p => p.PieceId == "hair.crop");
        Assert.Equal(6f, looks[0].ArmSplayDeg);    // no chest: 6 degrees
        // The heavy chest's splay. Revision 4 (F1a, re-typing W2c's tuning, D162): W2c's splay ladder is
        // 6 / 6 / 8.5 / 10.5 / 12.5 (robes, light, padded, mail, heavy), so armour weight outruns build (T11); the
        // legacy kit keeps it until AR8, and a heavy chest that stops reading the kit's splay is red.
        Assert.Equal(12.5f, looks[1].ArmSplayDeg);
    }

    /// <summary>
    /// D92: the player is Planoman. With no preview the look's race is kit.Player.Race (the lint makes it planoman),
    /// no accent and no wing yield, and its canonical text names neither, so its MeshKey is revision 2's (spec 4.1);
    /// a preview of "planoman" is the very same look. A preview of a word that names no race (never a race's id, so
    /// the row holds when S7b ships the other four) is one notice and the plain player look.
    /// </summary>
    [Fact]
    public void ThePlayerIsPlanoman()
    {
        var eq = LookTestKit.Equipped(("chestplate", LookTestKit.Item("iron_chestplate")), ("helmet", LookTestKit.Item("steel_helm")));
        var plain = PlayerLook.For(eq, new PlayerLookState(null), Ctx);
        Assert.Equal(KitCatalog.Planoman, Ctx.Kit.Player.Race);
        Assert.Equal((KitCatalog.Planoman, -1, 0f, 0f), (plain.Race, plain.AccentTone, plain.WingOutDeg, plain.WingBackDeg));
        Assert.StartsWith($"kit={Ctx.Kit.KitVersion}|build=standard|head=round|skin=1|hair=1|", plain.MeshText());
        Assert.DoesNotContain("|wings=", plain.FullText());
        var preview = PlayerLook.For(eq, new PlayerLookState(null, KitCatalog.Planoman), Ctx);
        Assert.Equal(plain.FullText(), preview.FullText());
        Assert.Empty(preview.Notices);

        var stray = PlayerLook.For(eq, new PlayerLookState(null, "elf"), Ctx);
        Assert.Equal(plain.MeshKey, stray.MeshKey);
        Assert.Contains("[looks] preview race 'elf' is not a loaded race of humanoid-kit.json; the player look is drawn as planoman", stray.Notices);
    }

    /// <summary>D50: with a tool out, the tool is in the main hand and the weapon is in its holster; without, the
    /// weapon is in the hand and nothing is holstered; tools not in use are never drawn.</summary>
    [Fact]
    public void ToolOutHolstersTheWeapon()
    {
        var eq = LookTestKit.Equipped(("mainHand", LookTestKit.Item("iron_shortsword")), ("axe", LookTestKit.Item("copper_axe")),
                                      ("pickaxe", LookTestKit.Item("copper_pickaxe")));
        var idle = PlayerLook.For(eq, new PlayerLookState(null), Ctx);
        Assert.Equal(new[] { ("main", "sword_1h") }, idle.Held.Select(h => (h.Hand, h.Family)));

        var chopping = PlayerLook.For(eq, new PlayerLookState("axe"), Ctx);
        Assert.Equal(new[] { ("main", "axe_tool", "tool"), ("holster", "sword_1h", "sword_1h") },
                     chopping.Held.Select(h => (h.Hand, h.Family, h.PoseClass)));
        var mining = PlayerLook.For(eq, new PlayerLookState("pickaxe"), Ctx);
        Assert.Equal(new[] { ("main", "pickaxe"), ("holster", "sword_1h") }, mining.Held.Select(h => (h.Hand, h.Family)));

        // The worn mesh is the same whatever is held: held items are separate nodes (D30).
        Assert.Equal(idle.MeshKey, chopping.MeshKey);
        Assert.NotEqual(idle.Hash, chopping.Hash);
    }

    /// <summary>Spec 4.4 step 6: armor glyphs capped across all armor; one armor glint, the highest rung's, ties to
    /// the earlier slot in helmet, chestplate, gauntlets, leggings, boots order.</summary>
    [Fact]
    public void OneSlotGlints()
    {
        EquipmentItem Graded(string id, string quality)
        {
            var i = LookTestKit.Item(id);
            i.Bonuses["craft_quality"] = quality;
            return i;
        }
        var codes = Ctx.Gear.SlotCodes;
        var l = Look(("helmet", Graded("steel_helm", "Masterwork")), ("chestplate", Graded("iron_chestplate", "Legendary")),
                     ("boots", Graded("iron_boots", "Legendary")));
        Assert.Equal(new[] { new FlairItem("armor", "glint", "4", codes["chestplate"]) }, l.Flair.Where(f => f.Kind == "glint"));
        var tie = Look(("boots", Graded("iron_boots", "Masterwork")), ("helmet", Graded("steel_helm", "Masterwork")));
        Assert.Equal(new[] { new FlairItem("armor", "glint", "3", codes["helmet"]) }, tie.Flair.Where(f => f.Kind == "glint"));

        var chest = LookTestKit.Item("iron_chestplate");
        var helm = LookTestKit.Item("steel_helm");
        for (var k = 0; k < 3; k++)
        {
            chest.Enchantments.Add(LookTestKit.Enchantment($"protection_{k + 1}", "damage_reduction"));
            helm.Enchantments.Add(LookTestKit.Enchantment($"thorns_{k + 1}", "reflect_damage"));
        }
        var glyphs = Look(("chestplate", chest), ("helmet", helm)).Flair.Where(f => f.Kind == "glyph").ToArray();
        Assert.Equal(Ctx.Gear.GlyphCaps.ArmorTotal, glyphs.Length);
        // Slot order (helmet first), then enchantment order.
        Assert.Equal(new[] { "Shard", "Shard", "Shard", "Hoop" }, glyphs.Select(g => g.Word));
    }

    /// <summary>The full shipped set: every slot quiet, the hide rules and the sort applied.</summary>
    [Fact]
    public void TheShippedSetIsQuietAndSorted()
    {
        var l = Look(("helmet", LookTestKit.Item("steel_helm")), ("chestplate", LookTestKit.Item("iron_chestplate")),
                     ("gauntlets", LookTestKit.Item("iron_studded_gauntlets")), ("leggings", LookTestKit.Item("steel_leggings")),
                     ("boots", LookTestKit.Item("iron_boots")), ("accessory", LookTestKit.Item("copper_fire_ring")),
                     ("mainHand", LookTestKit.Item("iron_shortsword")));
        foreach (var p in l.Pieces) _out.WriteLine($"{p.Layer} {p.Slot,-10} {p.PieceId,-22} {p.Material,-12} {p.EquipSlot,-10} '{p.Param}'");
        Assert.Empty(l.Notices);
        var order = Ctx.Kit.VisualSlots;
        var sorted = l.Pieces.OrderBy(p => p.Layer).ThenBy(p => order.ToList().IndexOf(p.Slot))
                             .ThenBy(p => p.PieceId, StringComparer.Ordinal).ToArray();
        Assert.Equal(sorted, l.Pieces);
        // The heavy chest's fauld band stays (no group); the plate tassets of the legs are hidden by no chest hem
        // here (the chest plate's hem at step 2 is the fauld, a band), so they show.
        Assert.Contains(l.Pieces, p => p.PieceId == "plate.fauld");
        Assert.Contains(l.Pieces, p => p.PieceId == "tasset.R");
        Assert.DoesNotContain(l.Pieces, p => p.PieceId == "hair.crop");
        _out.WriteLine(l.FullText());
    }

    /// <summary>Spec 5.4's placement parameters, typed from the kit's own numbers: a pad seated on a sleeve takes
    /// the sleeve's t; a band stands on the shell under its s; a layer-2 shell knows the layer-1 shell it covers;
    /// a hem panel follows its host panel.</summary>
    [Fact]
    public void PlacementParametersReadWhatIsUnder()
    {
        var padded = Look(("chestplate", LookTestKit.Preview("chestplate", "padded", 1, "cloth_padded")));
        Assert.Equal("0.022", ParamOf(padded, "pad.medium.R"));      // padded.sleeve t 0.022 at arm s 0
        Assert.Equal("0.030", ParamOf(padded, "padded.rib.1"));      // padded.torso at s 0.20: 0.028 + 0.006 x 0.4
        Assert.Equal("0.033", ParamOf(padded, "padded.rib.3"));      // at s 0.60: 0.034 - 0.004 x 0.2 = 0.0332
        Assert.Equal("", ParamOf(padded, "padded.torso"));           // a layer-1 shell depends on nothing

        // A boot shaft (layer 2, leg s 0.80-1.0) over light trousers (layer 1, s 0-0.88, t 0.014), and without.
        var booted = Look(("boots", LookTestKit.Item("iron_boots")),
                          ("leggings", LookTestKit.Preview("leggings", "light", 1, "leather")));
        Assert.Equal("0.014", ParamOf(booted, "boot.shaft.R"));
        Assert.Equal("0.000", ParamOf(Look(("boots", LookTestKit.Item("iron_boots"))), "boot.shaft.R"));

        // A band over a raised layer-2 shell sees the raised t: the light boots' band at leg s 0.84 stands on the
        // shaft, whose t is max(0.014, 0.014 + tMin) = 0.028 over the trousers.
        var banded = Look(("boots", LookTestKit.Preview("boots", "light", 2, "leather")),
                          ("leggings", LookTestKit.Preview("leggings", "light", 1, "leather")));
        Assert.Equal("0.028", ParamOf(banded, "boot.band.R"));

        // A hem follows its panel: the robe's back hem carries exactly the back panel's two values.
        var robe = Look(("chestplate", LookTestKit.Preview("chestplate", "robes", 2, "cloth")));
        Assert.Equal(ParamOf(robe, "robe.panel.B.R"), ParamOf(robe, "robe.panelhem.B.R"));
        Assert.Equal(2, ParamOf(robe, "robe.panel.B.R").Split(',').Length);
    }

    /// <summary>D72/D89 (O10C-3): a panel clears every present leg shell at every height it spans. The robe's back
    /// shin panel over the robe trousers' billow (a bulge peaking at leg s 0.55) moves its hinge out; over the plain
    /// step-1 trousers, which only narrow downward, it does not. The hinge never goes below zero.
    /// Revision 3 (FX-2S, re-typing S7a's flag): the placer now clears the leg posed in its rest crouch (D108), whose
    /// bent knee pushes the calf out under the back-shin panel, so the BARE heroic leg already asks the hinge for 0.009
    /// (the revision-2 body, standing straight, asked 0: the 8-degree flare covered the trousers there). "The plain
    /// trousers do not move it" is therefore read against the panel worn over the bare leg: a shell adds its thickness
    /// at the top to t, and only its growth below the top to the hinge, which for the loose trousers (t 0.014 at the
    /// hip to 0.020 at s 0.9) is about 0.002 under this 0.18-long panel (measured: bare 0.007, plain 0.009). The billow
    /// is the fixture that turns the comparison red: it moves the hinge 0.045 past the bare leg's.</summary>
    [Fact]
    public void PanelsClearABulgeBelowTheirTop()
    {
        var bare = Look(("chestplate", LookTestKit.Preview("chestplate", "robes", 1, "cloth")));
        var plain = Look(("chestplate", LookTestKit.Preview("chestplate", "robes", 1, "cloth")),
                         ("leggings", LookTestKit.Preview("leggings", "robes", 1, "cloth")));
        var billow = Look(("chestplate", LookTestKit.Preview("chestplate", "robes", 1, "cloth")),
                          ("leggings", LookTestKit.Preview("leggings", "robes", 3, "cloth")));
        var pb = ParamOf(bare, "robe.panel.BS.R").Split(',').Select(double.Parse).ToArray();
        var p0 = ParamOf(plain, "robe.panel.BS.R").Split(',').Select(double.Parse).ToArray();
        var p1 = ParamOf(billow, "robe.panel.BS.R").Split(',').Select(double.Parse).ToArray();
        _out.WriteLine($"bare BS {ParamOf(bare, "robe.panel.BS.R")}, plain BS {ParamOf(plain, "robe.panel.BS.R")}, billow BS {ParamOf(billow, "robe.panel.BS.R")}");
        foreach (var id in new[] { "robe.panel.F.R", "robe.panel.O.R", "robe.panel.B.R" })
            _out.WriteLine($"{id}: bare {ParamOf(bare, id)} plain {ParamOf(plain, id)} billow {ParamOf(billow, id)}");
        Assert.InRange(p0[1] - pb[1], -1e-9, 0.003);
        Assert.True(p1[1] - pb[1] > 0.010, $"the billow's hinge offset {p1[1]} should clear a bulge of about 0.05 past the bare leg's {pb[1]}");
        Assert.All(billow.Pieces.Where(p => p.PieceId.StartsWith("robe.panel", StringComparison.Ordinal)),
                   p => Assert.True(p.Param.Split(',').Select(double.Parse).All(v => v >= 0), p.PieceId));
        Assert.Equal(p0, p0.Select(v => Math.Round(v, 3)).ToArray());
    }
}
