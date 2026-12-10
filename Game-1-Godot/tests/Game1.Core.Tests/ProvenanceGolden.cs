using System.Globalization;
using System.Text;
using Game1.Core.Data;
using Game1.Core.Looks;

namespace Game1.Core.Tests;

/// <summary>
/// MOD-1's provenance witness (PLAN_DELTA rev 3 row MOD-1, section 4: "every shipped equipment item drawn from its
/// JSON alone, with its provenance (which field chose each route, role and row)"). Extends IT2's ItemRouteGolden
/// (fixtures/routes/shipped_looks.golden, which prints the FULL look text) with the PROVENANCE text for the same 38
/// shipped items: which field chose the route (<see cref="ItemRoute.Chose"/>, IT2), which colour role each of the
/// item's recipe inputs takes and which material wins that role (<see cref="ItemMaterials.Roles"/>, F7, read from the
/// recipe, never the item id), and the game-path column (MOD-1's own addition, the re-plan: "each item also through
/// PeopleLibrary's game path, printing whether the method reaches it, Legacy until the cut-over A7"). Every value is
/// printed from a field or from Chose/Roles, never a hash, so a diff reads as what moved: a routes.* row, a
/// categoryRoles row or a recipeMaterials row that changes what an item is made of, or reads as, changes a line here
/// and ProvenanceTests.TodaysProvenanceByteEqual names it. It was written ONCE from the tree the day MOD-1 landed.
///
/// THE GAME-PATH COLUMN. PeopleLibrary.cs (scripts/people/godot/, engine-bound, linked into no test project) builds
/// the game's one LookContext with <c>ctx.WithPaths(GearPathMode.Legacy, HeldPathMode.Legacy, ...)</c> (line ~1138,
/// "both strangler paths left Legacy... until a cut-over (AR8, WE9) makes the new path the default"). LookContext.
/// Create's own default path fields are that same Legacy/Legacy pair, so LookTestKit.Shipped (the context every look
/// test already reads) IS the game path today: this file reads the path's VALUE (Legacy/Legacy) rather than calling
/// through the engine-bound type, so the column needs no Godot reference and still answers truthfully until A7 moves
/// the default, at which point LookContext.Create's default (or PeopleLibrary's own WithPaths argument) moves with
/// it and this column moves too.
/// </summary>
internal static class ProvenanceGolden
{
    private static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>
    /// The one RecipeMaterials reader over the shipped content (F7), built the same way LookContext.Create binds its
    /// own (the shipped recipes, the content root, the shipped palette) -- kept here because LookContext itself keeps
    /// only the DERIVED output-to-swatch hints dictionary, never the full per-item role/row breakdown this golden
    /// prints (RecipeMaterials.For's ItemMaterials: Source, Field, Roles, Notices). Throws if the shipped content ever
    /// grows a binding notice (RecipeMaterialsTests already holds LoadNotices empty for it; a throw here is louder
    /// than a quietly wrong golden).
    /// </summary>
    public static readonly Lazy<RecipeMaterials> Materials = new(() =>
    {
        var (reader, notices) = RecipeMaterials.Build(LookTestKit.Recipes.Value, LookTestKit.Root, MaterialPaletteConfig.Load(LookTestKit.Root).Config);
        if (notices.Count > 0)
            throw new InvalidOperationException("[mod1] recipe materials notices on the shipped content: " + string.Join(" | ", notices));
        return reader;
    });

    /// <summary>The game path's own context today (see the file header): GearPathMode.Legacy, HeldPathMode.Legacy,
    /// exactly LookTestKit.Shipped.</summary>
    private static LookContext GamePath => LookTestKit.Shipped.Value;

    /// <summary>The worn equip slots (as ItemRouteGolden.Text and ItemRouteTests.EveryShippedEquippableRoutesFromItsFields
    /// both switch on): everything else is held (a weapon, a tool or the shield).</summary>
    private static bool IsWorn(string slot) => slot is "helmet" or "chestplate" or "gauntlets" or "leggings" or "boots" or "accessory";

    /// <summary>The item's route on one context: GearLook.Route for a worn slot, WeaponModelLook.Route (on the hand
    /// slotMap gives the slot) for a held one -- the same split ItemRouteTests.EveryShippedEquippableRoutesFromItsFields
    /// reads, so this file can never disagree with IT2's own about which function owns which item.</summary>
    private static ItemRoute RouteOf(EquipmentItem item, LookContext ctx, List<string> notices)
        => IsWorn(item.Slot) ? GearLook.Route(item, item.Slot, ctx, notices)
                             : WeaponModelLook.Route(item, ctx.Gear.SlotMap[item.Slot]["held.".Length..], ctx, notices);

    private static string MaterialLine(ItemMaterial m)
        => $"{m.MaterialId}(cat={m.Category},tier={F(m.Tier)},tags=[{string.Join(",", m.Tags)}]) swatch={m.Swatch} finish={m.Finish} tarnish={m.Tarnish} qty={F(m.Quantity)}";

    public static string Text()
    {
        var sb = new StringBuilder();
        foreach (var item in ItemRouteGolden.Shipped())
        {
            sb.Append("item ").Append(item.ItemId).Append(" type=").Append(item.ItemType).Append(" subtype=").Append(item.Subtype)
              .Append(" slot=").Append(item.Slot).Append(" tier=").Append(F(item.Tier)).Append(" tags=").Append(string.Join(",", item.Tags)).Append('\n');

            // The route's provenance (which field chose it, IT2's Chose), on both paths the shipped look reaches
            // through today (legacy, composed): the same two ItemRouteGolden's own Text() walks.
            foreach (var (path, ctx) in new[] { ("legacy", LookTestKit.Shipped.Value), ("composed", ItemRouteGolden.Composed) })
            {
                var notices = new List<string>();
                var r = RouteOf(item, ctx, notices);
                sb.Append("  route ").Append(path).Append(": ").Append(r.Kind).Append(' ').Append(r.Family)
                  .Append(r.PoseClass.Length > 0 ? " pose " + r.PoseClass : "").Append(" | ").Append(string.Join("; ", r.Chose)).Append('\n');
            }

            // The material provenance (F7's RecipeMaterials.For: the row, the field, and every colour role to its
            // winning material), read from the item's RECIPE, never from its id.
            var mats = Materials.Value.For(item);
            sb.Append("  materials source=").Append(mats.Source).Append(" field=").Append(MaterialLine(mats.Field)).Append('\n');
            foreach (var (role, mat) in mats.Roles.OrderBy(x => x.Role, StringComparer.Ordinal))
                sb.Append("    role ").Append(role).Append(": ").Append(MaterialLine(mat)).Append('\n');
            foreach (var n in mats.Notices) sb.Append("    notice ").Append(n).Append('\n');

            // The game-path column (MOD-1's own addition; see the file header): the SAME route function, read on the
            // one context PeopleLibrary builds the game's looks against today.
            {
                var notices = new List<string>();
                var r = RouteOf(item, GamePath, notices);
                sb.Append("  gamePath Legacy: ").Append(r.IsMiss ? "MISS" : "reaches").Append(' ').Append(r.Kind).Append(' ').Append(r.Family).Append('\n');
            }
        }
        return sb.ToString();
    }

    /// <summary>The committed golden, LF line endings (ItemRouteGolden.Fixture's own search-upward rule).</summary>
    public static string Fixture()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var p = Path.Combine(dir.FullName, "tests", "Game1.Core.Tests", "fixtures", "routes", "provenance.golden");
            if (File.Exists(p)) return File.ReadAllText(p).Replace("\r\n", "\n");
        }
        throw new FileNotFoundException("fixtures/routes/provenance.golden");
    }
}
