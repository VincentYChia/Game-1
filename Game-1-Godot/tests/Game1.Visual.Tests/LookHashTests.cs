using System.Text;
using Game1.Core.Content;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Core.Vfx;
using Game1.Godot;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// T18's Core half (people spec 10.1, 11.2; W0e): the look hash is the body system's hash, one look's canonical
/// text is the typed string spec 4.1's grammar gives, and a look never depends on the order the equipment
/// dictionary enumerates its slots. It lives here, not in Game1.Core.Tests, because only this project links the
/// engine-side BodyRecipe.Fnv1a64 the look hash must equal.
///
/// The mutation that turns each red: change LookHash.Fnv1a64's prime, offset or unit width (8-bit bytes instead of
/// 16-bit units: the non-ASCII strings differ); reorder MeshText's fields or format a float with the culture; let
/// PlayerLook walk eq.Slots in dictionary order (the reversed manager gives another key).
/// </summary>
public class LookHashTests
{
    private static string Root => ContentPaths.TryGetContentRoot()
                                  ?? throw new InvalidOperationException("Game-1-modular content root not found");

    private static readonly Lazy<LookContext> Ctx = new(() =>
    {
        var root = Root;
        var rows = new VisualRows();
        rows.Load(root);
        var recipes = new RecipeDatabase();
        recipes.LoadFromFiles(root);
        var (ctx, notices) = LookContext.Create(
            GearLooksConfig.Load(root).Config, KitCatalog.Load(root).Config!, WeaponModelsCatalog.Load(root).Config!,
            MaterialPaletteConfig.Load(root).Config, NpcLooksConfig.Load(root).Config, rows, WeaponFxConfig.Load(root),
            recipes, root);
        Assert.Empty(notices);
        return ctx;
    });

    private static readonly Lazy<EquipmentDatabase> Equipment = new(() =>
    {
        var root = Root;
        var db = new EquipmentDatabase();
        foreach (var f in new[] { "items-tools-1.JSON", "items-smithing-2.JSON" })
        {
            var p = Path.Combine(root, "items.JSON", f);
            if (File.Exists(p)) db.LoadFromFile(p);
        }
        UpdateLoader.LoadAll(root, db, new SkillDatabase(), new MaterialDatabase(), new RecipeDatabase(), new TitleDatabase());
        return db;
    });

    private static EquipmentItem Item(string id) => Equipment.Value.CreateEquipmentFromId(id)!;

    /// <summary>200 strings over ASCII, Latin-1, CJK and astral code points (surrogate pairs), from a fixed seed:
    /// a unit-width or byte-order slip changes most of them.</summary>
    private static IEnumerable<string> Strings()
    {
        var rng = new Random(20261004);
        yield return "";
        yield return "a";
        yield return "foobar";
        for (var i = 0; i < 197; i++)
        {
            var sb = new StringBuilder();
            var n = rng.Next(0, 41);
            for (var k = 0; k < n; k++)
            {
                switch (rng.Next(4))
                {
                    case 0: sb.Append((char)rng.Next(0x20, 0x7F)); break;
                    case 1: sb.Append((char)rng.Next(0xA0, 0x100)); break;
                    case 2: sb.Append((char)rng.Next(0x4E00, 0x9FFF)); break;
                    default: sb.Append(char.ConvertFromUtf32(rng.Next(0x1F300, 0x1FAFF))); break;
                }
            }
            yield return sb.ToString();
        }
    }

    [Fact]
    public void LookHashIsTheBodyHash()
    {
        var strings = Strings().ToArray();
        Assert.Equal(200, strings.Length);
        foreach (var s in strings) Assert.Equal(BodyRecipe.Fnv1a64(s), LookHash.Fnv1a64(s));
        // The published FNV-1a 64 vectors.
        Assert.Equal(0xcbf29ce484222325UL, LookHash.Fnv1a64(""));
        Assert.Equal(0xaf63dc4c8601ec8cUL, LookHash.Fnv1a64("a"));
        Assert.Equal(0x85944171f73967e8UL, LookHash.Fnv1a64("foobar"));
        // Hash01 is the top 24 bits over 2^24: in [0, 1) and exact.
        foreach (var s in strings)
        {
            var u = LookHash.Hash01(s);
            Assert.InRange(u, 0.0, 1.0 - 1.0 / 16777216.0);
            Assert.Equal((double)(LookHash.Fnv1a64(s) >> 40), u * 16777216.0);
        }
    }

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
        Assert.Equal(mesh + "|splay=6|held=main:sword_1h:1:0:iron::hilt:-0.12:0:sword_1h|flair=|mark=1|dev=0", look.FullText());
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
