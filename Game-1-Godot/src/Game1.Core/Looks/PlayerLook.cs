using Game1.Core.Data;

namespace Game1.Core.Looks;

/// <summary>What the player is doing that changes what is held: a gathering tool out ("axe" or "pickaxe", the
/// equipment slot of the tool the node requires, D50), or null.</summary>
public readonly record struct PlayerLookState(string? ToolOut);

/// <summary>
/// The local player's look (people spec 4.4): a fixed identity (D13: the player gets a fixed default head, hair
/// and skin in v1), the worn gear, what is held, the flair (players only, D51) and the always-on mark (D9). Pure:
/// the equipment and the state in, one LookRecipe out; the slots are read in a fixed order, never in the
/// equipment dictionary's order, so the same gear always gives one MeshKey (T18).
/// </summary>
public static class PlayerLook
{
    /// <summary>The worn slots in the order spec 4.4 step 2 reads them (and step 6 breaks glint ties by).</summary>
    public static readonly IReadOnlyList<string> WornSlots = new[] { "helmet", "chestplate", "gauntlets", "leggings", "boots", "accessory" };

    /// <summary>The arm splay with no chest family: the light and robe families' 6 degrees (spec 4.4 step 7).</summary>
    public const float DefaultSplayDeg = 6f;

    public static LookRecipe For(EquipmentManager eq, PlayerLookState state, LookContext ctx)
    {
        ArgumentNullException.ThrowIfNull(eq);
        ctx = ctx.AsPlayer;
        var kit = ctx.Kit;
        var player = kit.Player;
        var notices = new List<string>();

        // 1. Identity from the kit's player block (D13). The underlayer is paint on the base body (D71): it needs
        // no piece, only its tint, unmuted for a player.
        var pieces = new List<LookPiece>();
        pieces.AddRange(IdentityPieces(kit.Hair, player.Hair, "hair", ctx, notices));
        pieces.AddRange(IdentityPieces(kit.Beards, player.Beard, "beard", ctx, notices));

        // 2. Every worn slot that holds an item.
        var armorFlair = new List<(string Slot, FlairItem Item)>();
        var otherFlair = new List<FlairItem>();
        float? chestSplay = null;
        foreach (var slot in WornSlots)
        {
            if (!eq.Slots.TryGetValue(slot, out var item) || item is null) continue;
            var r = GearLook.For(item, slot, ctx);
            pieces.AddRange(r.Pieces);
            notices.AddRange(r.Notices);
            foreach (var f in r.Flair)
                if (f.Anchor == "armor") armorFlair.Add((slot, f)); else otherFlair.Add(f);
            if (slot == "chestplate" && r.Family is not ("" or "placeholder")) chestSplay = r.ArmSplayDeg;
        }

        // 3. What is held. With a tool out the tool is in the main hand and the main-hand weapon goes to its
        // holster (D50); the holstered weapon keeps its model but no flair, because flair anchors to a hand
        // (FlairItem's closed anchor set) and the hand is the tool's.
        var held = new List<HeldLook>();
        var heldFlair = new List<FlairItem>();
        var offItem = eq.Slots.GetValueOrDefault("offHand");
        var offHandEmpty = offItem is null;
        var mainItem = eq.Slots.GetValueOrDefault("mainHand");
        if (state.ToolOut is { } toolSlot)
        {
            var tool = WeaponModelLook.For(eq.Slots.GetValueOrDefault(toolSlot), "tool", offHandEmpty, ctx);
            Add(tool, held, heldFlair, notices);
            var holstered = WeaponModelLook.For(mainItem, "main", offHandEmpty, ctx);
            notices.AddRange(holstered.Notices);
            if (holstered.Held is { } h) held.Add(h with { Hand = "holster" });
        }
        else Add(WeaponModelLook.For(mainItem, "main", offHandEmpty, ctx), held, heldFlair, notices);
        Add(WeaponModelLook.For(offItem, "off", offHandEmpty, ctx), held, heldFlair, notices);

        // 4, 5 and 8 for the pieces: hide rules to a fixed point, placement parameters, the sort.
        var finished = LookOutfit.Finish(pieces, player.Build, ctx);

        // 6. Flair: armor glyphs capped across all armor (slot order, then enchantment order); of the armor glints
        // only the highest rung's survives (ties: the earlier slot), so ONE slot glints and the grade sits on the
        // item that holds it (D51).
        var flair = new List<FlairItem>();
        flair.AddRange(armorFlair.Where(a => a.Item.Kind == "glyph").Take(Math.Max(0, ctx.Gear.GlyphCaps.ArmorTotal)).Select(a => a.Item));
        var glint = armorFlair.Where(a => a.Item.Kind == "glint")
                              .Select((a, i) => (a.Item, Rung: int.Parse(a.Item.Word, System.Globalization.CultureInfo.InvariantCulture), Order: i))
                              .OrderByDescending(g => g.Rung).ThenBy(g => g.Order).Select(g => g.Item).FirstOrDefault();
        if (glint is not null) flair.Add(glint);
        flair.AddRange(armorFlair.Where(a => a.Item.Kind is not ("glyph" or "glint")).Select(a => a.Item));
        flair.AddRange(otherFlair);
        flair.AddRange(heldFlair);

        // 7. Splay, mark, mute.
        return new LookRecipe
        {
            KitVersion = kit.KitVersion,
            Build = player.Build,
            Head = player.Head,
            SkinTone = player.Skin,
            HairTone = player.HairTone,
            UnderlayerTint = player.Underlayer,
            Muted = false,
            ArmSplayDeg = chestSplay ?? DefaultSplayDeg,
            Pieces = finished,
            Held = LookOutfit.SortHeld(held),
            Flair = flair,
            Mark = true,
            DevMarker = false,
            Notices = notices,
        };
    }

    private static void Add(HeldResult r, List<HeldLook> held, List<FlairItem> flair, List<string> notices)
    {
        notices.AddRange(r.Notices);
        if (r.Held is null) return;
        held.Add(r.Held);
        flair.AddRange(r.Flair);
    }

    /// <summary>The hair or beard pieces of one identity choice (D24), each a kit piece whose colour is the look's
    /// hair tone (Material "", substituted at assembly, spec 5.5). An unknown choice is one notice and nothing:
    /// identity carries no fact, so its absence misleads no one, but the notice names the broken config.</summary>
    internal static IEnumerable<LookPiece> IdentityPieces(IReadOnlyDictionary<string, IReadOnlyList<string>> table, string choice,
                                                          string what, LookContext ctx, List<string> notices)
    {
        if (!table.TryGetValue(choice, out var ids))
        {
            notices.Add($"[looks] {what} '{choice}' is not in humanoid-kit.json {what}; none drawn");
            yield break;
        }
        foreach (var id in ids)
        {
            if (!ctx.Kit.Pieces.TryGetValue(id, out var kp))
            {
                notices.Add($"[looks] {what} '{choice}' names piece '{id}', which humanoid-kit.json does not define");
                continue;
            }
            yield return new LookPiece(id, "", kp.Layer, kp.Slot, kp.Surface, "", "");
        }
    }
}
