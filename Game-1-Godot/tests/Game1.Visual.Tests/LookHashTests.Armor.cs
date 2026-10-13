using Game1.Core.Data;
using Game1.Core.Looks;
using Xunit;

namespace Game1.Visual.Tests;

// The worn cases of LookHashTests (people spec 14.1.2.5, D180; split out by F1b with every case unchanged): the armor
// track's cut-over (AR8) re-types what these two cases pin about worn gear (the helm's pieces and the chest splay in the
// typed text; the armor glyphs and glint in the slot-order case), and owns only this file. The held token of the typed
// text lives in LookHashTests.Held.cs, which the weapons track's cut-over (WE9) re-types, so the two cut-overs never
// write one file and J2's base check cannot refuse them. The fixtures and helpers (Ctx, Item) stay in LookHashTests.cs.
public partial class LookHashTests
{
    /// <summary>Spec 4.1's grammar, typed by hand for a player in the shipped steel helm with the iron shortsword:
    /// the helm's three pieces (its trim and the void slit in the item's steel, hair hidden), sorted; a versatile
    /// sword held on the hilt with the off hand empty; no flair (common and uncommon are below rung 3; physical does
    /// not hum); the mark on; no chest, so the 6-degree splay. kit=2 since S7a (the heroic G and the canonical frame
    /// changed what a piece's numbers mean, spec 3.1); the rest of the text is revision 2's, as D102 promises for
    /// Planoman (no race= and no accent= field).</summary>
    [Fact]
    public void OneLooksCanonicalTextIsTyped()
    {
        var eq = new EquipmentManager();
        eq.Slots["helmet"] = Item("steel_helm");
        eq.Slots["mainHand"] = Item("iron_shortsword");
        var look = PlayerLook.For(eq, new PlayerLookState(null), Ctx.Value);
        const string mesh = "kit=2|build=standard|head=round|skin=1|hair=1|under=#4E5A6A|muted=0"
                          + "|pieces=helm.great@steel#helmet#,helm.great.rim@steel#helmet#,helm.great.slit@steel#helmet#";
        Assert.Equal(mesh, look.MeshText());
        Assert.Equal(mesh + "|splay=6|" + IronShortswordHeld + "|flair=|mark=1|dev=0", look.FullText());
        Assert.Equal(LookHash.Fnv1a64(mesh), look.MeshKey);
        Assert.Equal(LookHash.Fnv1a64(look.FullText()), look.Hash);
    }

    /// <summary>The same gear in an equipment manager whose slots enumerate in the opposite order gives one look.</summary>
    [Fact]
    public void SlotOrderDoesNotMatter()
    {
        var gear = new (string Slot, string Id)[]
        {
            ("mainHand", "fire_crystal_staff"), ("helmet", "steel_helm"), ("chestplate", "iron_chestplate"),
            ("leggings", "steel_leggings"), ("boots", "iron_boots"), ("gauntlets", "iron_studded_gauntlets"),
            ("accessory", "copper_fire_ring"), ("axe", "copper_axe"), ("pickaxe", "copper_pickaxe"),
        };
        // Five enchanted armor pieces against an armor glyph cap of four, and two Masterwork pieces tied for the
        // one glint: which glyphs survive and which slot glints are decided by the SLOT order (spec 4.4 step 6), so a
        // look that walked the dictionary instead would differ between these two managers.
        EquipmentItem Dressed(string slot, string id)
        {
            var item = Item(id);
            if (slot is "helmet" or "chestplate" or "leggings" or "boots" or "gauntlets")
                item.Enchantments.Add(new System.Text.Json.Nodes.JsonObject
                {
                    ["enchantment_id"] = $"{slot}_1", ["name"] = slot,
                    ["effect"] = new System.Text.Json.Nodes.JsonObject { ["type"] = slot == "helmet" ? "reflect_damage" : "damage_reduction" },
                });
            if (slot is "helmet" or "boots") item.Bonuses["craft_quality"] = "Masterwork";
            return item;
        }
        var forward = new EquipmentManager();
        foreach (var (slot, id) in gear) forward.Slots[slot] = Dressed(slot, id);
        var backward = new EquipmentManager();
        var names = backward.Slots.Keys.ToArray();
        backward.Slots.Clear();
        foreach (var slot in names.Reverse()) backward.Slots[slot] = null;
        foreach (var (slot, id) in gear.Reverse()) backward.Slots[slot] = Dressed(slot, id);
        Assert.NotEqual(forward.Slots.Keys, backward.Slots.Keys);

        foreach (var state in new[] { new PlayerLookState(null), new PlayerLookState("axe") })
        {
            var a = PlayerLook.For(forward, state, Ctx.Value);
            var b = PlayerLook.For(backward, state, Ctx.Value);
            Assert.Equal(a.MeshKey, b.MeshKey);
            Assert.Equal(a.FullText(), b.FullText());
            Assert.Equal(4, a.Flair.Count(f => f.Kind == "glyph"));
            Assert.Single(a.Flair.Where(f => f.Kind == "glint" && f.Anchor == "armor"));
        }
    }
}
