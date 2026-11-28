using Game1.Core.Data;

namespace Game1.Core.Looks;

/// <summary>What the player is doing that changes what is held: a gathering tool out ("axe" or "pickaxe", the
/// equipment slot of the tool the node requires, D50), or null. Revision 3 (D92): <see cref="RacePreview"/>, a race
/// to draw the player look on, set ONLY by PeopleLab's Preview bodies (players are Planoman; the game never sets it).
/// A trailing optional member, so every caller that predates the races builds the same state as before.</summary>
public readonly record struct PlayerLookState(string? ToolOut, string? RacePreview = null);

/// <summary>
/// The local player's look (people spec 4.4): a fixed identity (D13: the player gets a fixed default head, hair
/// and skin in v1), the worn gear, what is held, the flair (players only, D51) and the always-on mark (D9). Pure:
/// the equipment and the state in, one LookRecipe out; the slots are read in a fixed order, never in the
/// equipment dictionary's order, so the same gear always gives one MeshKey (T18).
///
/// Revision 3 (S3, D92): the race is <c>RacePreview ?? kit.Player.Race</c>, and the lint makes the latter
/// Planoman. For Planoman every step is exactly the revision-2 step and the look names no race. A preview race
/// takes its identity from that race's tables (the standard build, its first head, the player's skin index clamped
/// to its ramp, no hair or beard, every detail layer's default, accent 0), wears its features and its always-worn
/// pieces, draws its gear through its fit, splays its arms by its restSplayAddDeg more, and yields its wings to
/// what its fit lists.
/// </summary>
public static class PlayerLook
{
    /// <summary>The worn slots in the order spec 4.4 step 2 reads them (and step 6 breaks glint ties by), READ FROM
    /// gear-looks.json as the build embedded it (IT2: slotCodes' order over slotMap's worn slots,
    /// <see cref="GearLook.WornSlotsOf"/>). <see cref="For"/> reads its own context's file the same way.</summary>
    public static IReadOnlyList<string> WornSlots => BuiltInWornSlots.Value;

    private static readonly Lazy<IReadOnlyList<string>> BuiltInWornSlots = new(() => GearLook.WornSlotsOf(GearLooksConfig.BuiltIn));

    /// <summary>The arm splay with no chest family: the light and robe families' 6 degrees (spec 4.4 step 7).</summary>
    public const float DefaultSplayDeg = 6f;

    /// <summary>The build a preview race is drawn at (spec 4.4 revision 3): the standard build, the player's.</summary>
    public const string PreviewBuild = "standard";

    public static LookRecipe For(EquipmentManager eq, PlayerLookState state, LookContext ctx)
    {
        ArgumentNullException.ThrowIfNull(eq);
        ctx = ctx.AsPlayer;
        var kit = ctx.Kit;
        var player = kit.Player;
        var notices = new List<string>();

        // 0. The race (D92): the preview's, else the player's own. An unknown preview word is one notice and the
        // player's race, so a PeopleLab typo shows the plain player, never a half-built body.
        var race = state.RacePreview ?? player.Race ?? KitCatalog.Planoman;
        if (!LookRace.IsValid(kit, race))
        {
            notices.Add($"[looks] preview race '{race}' is not a loaded race of humanoid-kit.json; the player look is drawn as {KitCatalog.Planoman}");
            race = KitCatalog.Planoman;
        }
        var block = LookRace.Block(kit, race);

        // 1. Identity from the kit's player block (D13), or the preview race's tables. The underlayer is paint on
        // the base body (D71): it needs no piece, only its tint, unmuted for a player.
        var build = player.Build;
        var head = player.Head;
        var skin = player.Skin;
        var accent = -1;
        var pieces = new List<LookPiece>();
        if (block is null)
        {
            pieces.AddRange(IdentityPieces(kit.Hair, player.Hair, "hair", ctx, notices));
            pieces.AddRange(IdentityPieces(kit.Beards, player.Beard, "beard", ctx, notices));
        }
        else
        {
            var builds = RaceTree.BuildsOf(kit, race);
            build = builds.ContainsKey(PreviewBuild) ? PreviewBuild : builds.Keys.First();
            head = RaceTree.HeadsOf(kit, race)[0];
            var ramp = block.Tones?.Skin ?? kit.SkinTones;
            skin = Math.Clamp(player.Skin, 0, Math.Max(0, ramp.Count - 1));
            accent = block.Tones is { AccentFrom: not "none" } t && t.Accent.Count > 0 ? 0 : -1;
            pieces.AddRange(IdentityPieces(block.Hair ?? kit.Hair, "none", "hair", ctx, notices));
            pieces.AddRange(IdentityPieces(block.Beards ?? kit.Beards, "none", "beard", ctx, notices));
            foreach (var (name, layer) in block.Features)
                if (layer.Options.TryGetValue(layer.Default, out var ids))
                    pieces.AddRange(LookRace.Pieces(ids, $"races.{race}.features.{name}.{layer.Default}", ctx, notices));
            pieces.AddRange(LookRace.Pieces(block.Always, $"races.{race}.always", ctx, notices));
        }

        // 2. Every worn slot that holds an item, through the race's fit.family map. Each slot's two materials are
        // kept for the race's replacements (LookOutfit colours them by spec 4.2 step 6).
        var armorFlair = new List<(string Slot, FlairItem Item)>();
        var otherFlair = new List<FlairItem>();
        var slotMaterials = new Dictionary<string, SlotMaterials>(StringComparer.Ordinal);
        float? chestSplay = null;
        foreach (var slot in GearLook.WornSlotsOf(ctx.Gear))
        {
            if (!eq.Slots.TryGetValue(slot, out var item) || item is null) continue;
            var r = GearLook.For(item, slot, ctx, race);
            pieces.AddRange(r.Pieces);
            notices.AddRange(r.Notices);
            foreach (var f in r.Flair)
                if (f.Anchor == "armor") armorFlair.Add((slot, f)); else otherFlair.Add(f);
            if (slot == "chestplate" && r.Family is not ("" or "placeholder")) chestSplay = r.ArmSplayDeg;
            var baseMaterial = GearLook.BaseMaterialOf(slot, r.Family, ctx) ?? r.Material;
            slotMaterials[slot] = new SlotMaterials(r.Material, baseMaterial);
        }

        // 3. What is held. With a tool out the tool is in the main hand and the main-hand weapon goes to its
        // holster (D50); the holstered weapon keeps its model but no flair, because flair anchors to a hand
        // (FlairItem's closed anchor set) and the hand is the tool's. Held items are in tiles and the same on every
        // race (O17), so the race reaches none of this. The two hands' equipment slots are slotMap's (IT2): the slot
        // whose look slot is held.main or held.off; a file that names none draws that hand empty, with a notice.
        var held = new List<HeldLook>();
        var heldFlair = new List<FlairItem>();
        var offItem = HandItem(eq, ctx, "held.off", notices);
        var offHandEmpty = offItem is null;
        var mainItem = HandItem(eq, ctx, "held.main", notices);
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

        // 4, 5 and 8 for the pieces: the race's replacements, the hide rules (the kit's and the race's) to one fixed
        // point, the placement parameters on the race's body, the sort.
        var finished = LookOutfit.Finish(pieces, race, build, ctx, head, slotMaterials);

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

        // 7. Splay (the race's restSplayAddDeg on top: the Arval's stocky arms ride the lats), the wings' yield,
        // mark, mute. Planoman adds 0 and has no wings, so its splay and text are revision 2's.
        var (wingOut, wingBack) = LookRace.WingYield(block, finished);
        return new LookRecipe
        {
            KitVersion = kit.KitVersion,
            Race = race,
            Build = build,
            Head = head,
            SkinTone = skin,
            AccentTone = accent,
            HairTone = player.HairTone,
            UnderlayerTint = player.Underlayer,
            Muted = false,
            ArmSplayDeg = (chestSplay ?? DefaultSplayDeg) + (float)(block?.RestSplayAddDeg ?? 0),
            WingOutDeg = wingOut,
            WingBackDeg = wingBack,
            Pieces = finished,
            Held = LookOutfit.SortHeld(held),
            Flair = flair,
            Mark = true,
            DevMarker = false,
            Notices = notices,
        };
    }

    /// <summary>What is equipped in the slot slotMap sends to <paramref name="lookSlot"/>, or null; a file whose slotMap
    /// names no such slot is one notice (that hand is drawn empty, never a guessed slot).</summary>
    private static EquipmentItem? HandItem(EquipmentManager eq, LookContext ctx, string lookSlot, List<string> notices)
    {
        if (GearLook.HeldSlotOf(ctx.Gear, lookSlot) is { } slot) return eq.Slots.GetValueOrDefault(slot);
        notices.Add($"[looks] gear-looks.json slotMap names no equipment slot for '{lookSlot}'; that hand is drawn empty");
        return null;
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
