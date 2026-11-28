using System.Globalization;
using System.Text;
using Game1.Core.Data;
using Game1.Core.Looks;

namespace Game1.Core.Tests;

/// <summary>
/// IT2's byte-equal witness: the text of every look today's 38 shipped equippables make, on every path that draws them
/// (the revision-3 kit and the layered outfits for the worn slots on all five peoples; the legacy models and the composed
/// grammar for the held hands, with the off hand empty and full; the whole player look with each item equipped, tool out
/// and not). It was written ONCE from the tree before IT2 moved the routing into gear-looks.json
/// (fixtures/routes/shipped_looks.golden), so a route row that sends any shipped item anywhere new, or reorders a slot,
/// changes a line and ItemRouteTests.TodaysEquippablesLookByteEqual names it. Every value is printed from a field, never
/// a hash of an object graph, so a diff reads as what moved.
/// </summary>
internal static class ItemRouteGolden
{
    private static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>The shipped layered catalog as the people library builds it (PeopleConfigs.Load): the gear-layers files,
    /// the kit, the detail library and gear-looks.json.</summary>
    public static readonly Lazy<LookContext> Layered = new(() =>
    {
        var root = LookTestKit.Root;
        var shipped = LookTestKit.Shipped.Value;
        var (cfg, _, _) = GearLayersConfig.Load(root);
        var (catalog, _) = GearLayersCatalog.Create(cfg!, shipped.Kit, HeldKit.Details.Value, shipped.Gear);
        return shipped.WithPaths(GearPathMode.Layered, HeldPathMode.Legacy, HeldKit.Details.Value, catalog);
    });

    public static LookContext Composed => HeldKit.Context(HeldKit.Weapons.Value, player: false);

    /// <summary>Every shipped equipment item the game can equip, by id (the booted database: items-tools-1,
    /// items-smithing-2 and the installed updates).</summary>
    public static IEnumerable<EquipmentItem> Shipped()
        => GameEquipment.Booted.Value.Items.Keys.OrderBy(x => x, StringComparer.Ordinal).Select(GameEquipment.Item);

    public static string Text()
    {
        var sb = new StringBuilder();
        var races = LookTestKit.Shipped.Value.Kit.Races.Keys.Prepend(KitCatalog.Planoman).Distinct(StringComparer.Ordinal)
                               .OrderBy(r => r, StringComparer.Ordinal).ToArray();
        foreach (var item in Shipped())
        {
            sb.Append("item ").Append(item.ItemId).Append(" type=").Append(item.ItemType).Append(" subtype=").Append(item.Subtype)
              .Append(" slot=").Append(item.Slot).Append(" hand=").Append(item.HandType).Append(" tier=").Append(F(item.Tier))
              .Append(" tags=").Append(string.Join(",", item.Tags)).Append('\n');
            if (item.Slot is "helmet" or "chestplate" or "gauntlets" or "leggings" or "boots" or "accessory")
            {
                foreach (var (path, ctx) in new[] { ("legacy", LookTestKit.Shipped.Value), ("layered", Layered.Value) })
                    foreach (var race in races)
                        foreach (var player in new[] { false, true })
                            sb.Append("  worn ").Append(path).Append(' ').Append(race).Append(player ? " player" : "").Append(": ")
                              .Append(Worn(GearLook.For(item, item.Slot, player ? ctx.AsPlayer : ctx, race))).Append('\n');
            }
            else
            {
                var hands = item.Slot is "mainHand" or "offHand" ? new[] { "main", "off" } : new[] { "tool" };
                foreach (var (path, ctx) in new[] { ("legacy", LookTestKit.Shipped.Value), ("composed", Composed) })
                    foreach (var hand in hands)
                        foreach (var empty in new[] { true, false })
                            foreach (var player in new[] { false, true })
                                sb.Append("  held ").Append(path).Append(' ').Append(hand).Append(empty ? " offEmpty" : " offFull")
                                  .Append(player ? " player" : "").Append(": ")
                                  .Append(Held(WeaponModelLook.For(item, hand, empty, player ? ctx.AsPlayer : ctx))).Append('\n');
            }
            // The whole player look with the item in its own slot (a tool out when it is a gathering tool): PlayerLook's
            // slot order and held order reach this text.
            foreach (var (path, ctx) in new[] { ("legacy", LookTestKit.Shipped.Value), ("layered+composed",
                         Layered.Value.WithPaths(GearPathMode.Layered, HeldPathMode.Composed, HeldKit.Details.Value, Layered.Value.Layers)) })
            {
                var eq = LookTestKit.Equipped((item.Slot, item));
                var state = item.Slot is "axe" or "pickaxe" ? new PlayerLookState(item.Slot) : new PlayerLookState(null);
                var recipe = PlayerLook.For(eq, state, ctx);
                sb.Append("  player ").Append(path).Append(": ").Append(recipe.FullText()).Append('\n');
                foreach (var n in recipe.Notices) sb.Append("    notice ").Append(n).Append('\n');
            }
        }
        return sb.ToString();
    }

    private static string Worn(GearLookResult r)
    {
        var sb = new StringBuilder();
        sb.Append("family=").Append(r.Family).Append(" weight=").Append(r.Weight).Append(" step=").Append(r.Step)
          .Append(" variant=").Append(r.Variant).Append(" material=").Append(r.Material).Append(" splay=").Append(F(r.ArmSplayDeg))
          .Append(" layered=").Append(r.Layered).Append(" structure=").Append(r.StructureKey);
        sb.Append(" pieces=[").Append(string.Join(";", r.Pieces.Select(p =>
            $"{p.PieceId}@{p.Material}/{p.Layer}/{p.Slot}/{p.Surface}/{p.EquipSlot}/{p.Param}/t{p.Tier}/s{p.Stratum}/p{p.Ply}"))).Append(']');
        sb.Append(" flair=[").Append(string.Join(";", r.Flair.Select(f => $"{f.Anchor}:{f.Kind}:{f.Word}:{f.Level}"))).Append(']');
        sb.Append(" notices=[").Append(string.Join(" | ", r.Notices)).Append(']');
        return sb.ToString();
    }

    private static string Held(HeldResult r)
    {
        var sb = new StringBuilder();
        sb.Append(r.Held is null ? "none" : r.Held.ToString());
        sb.Append(" flair=[").Append(string.Join(";", r.Flair.Select(f => $"{f.Anchor}:{f.Kind}:{f.Word}:{f.Level}"))).Append(']');
        sb.Append(" notices=[").Append(string.Join(" | ", r.Notices)).Append(']');
        return sb.ToString();
    }

    /// <summary>The committed golden, LF line endings.</summary>
    public static string Fixture()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var p = Path.Combine(dir.FullName, "tests", "Game1.Core.Tests", "fixtures", "routes", "shipped_looks.golden");
            if (File.Exists(p)) return File.ReadAllText(p).Replace("\r\n", "\n");
        }
        throw new FileNotFoundException("fixtures/routes/shipped_looks.golden");
    }
}
