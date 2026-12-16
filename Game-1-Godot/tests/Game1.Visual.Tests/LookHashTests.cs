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
///
/// SPLIT BY OWNER (people spec 14.1.2.5, D180; F1b): this file keeps the shared fixtures and helpers and the hash case,
/// and is frozen after F1; the worn cases are in LookHashTests.Armor.cs (re-typed by AR8) and the held token of the
/// typed text in LookHashTests.Held.cs (re-typed by WE9), so the two cut-overs never write one file.
/// </summary>
public partial class LookHashTests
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
}
