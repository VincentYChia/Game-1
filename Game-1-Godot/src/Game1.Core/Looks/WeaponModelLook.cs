using Game1.Core.Combat;
using Game1.Core.Data;
using Game1.Core.Vfx;

namespace Game1.Core.Looks;

/// <summary>A held item's look (people spec 4.3): the model to draw (null: nothing in that hand), its flair and
/// the notices. Returned, never logged (spec 4.6).</summary>
public sealed record HeldResult(HeldLook? Held, IReadOnlyList<FlairItem> Flair, IReadOnlyList<string> Notices);

/// <summary>
/// A held item to its model (people spec 4.3, D11, D12, D50, D66). The family comes from what the SIM already
/// resolved - WeaponClass, the one resolver of weapon class (fact 31) - so the drawn model is the swing's own
/// class and can never disagree with it; a claimed-but-unresolved weapon (the whip) swings bare hands and draws
/// the marked placeholder stick (D21), never a plausible sword. Pure; notices returned.
/// </summary>
public static class WeaponModelLook
{
    /// <param name="hand">"main" | "off" | "tool" (a gathering tool swapped into the main hand, D50).</param>
    /// <param name="offHandEmpty">Whether the off hand is empty: a versatile item takes its two-hand grip only then
    /// (fact 33).</param>
    public static HeldResult For(EquipmentItem? item, string hand, bool offHandEmpty, LookContext ctx)
    {
        // 1. Nothing held: no model. Unarmed is the gloves or gauntlets (spec 3.3), which the worn look draws.
        if (item is null) return new HeldResult(null, Array.Empty<FlairItem>(), Array.Empty<string>());

        var notices = new List<string>();
        var drawnHand = hand == "off" ? "off" : "main";
        var isTool = false;
        var shieldInMain = false;
        string family;
        string poseClass;
        int step;

        if (GearLook.TryPreview(item.ItemId, out _, out var pFamily, out var pTier, out _))
        {
            // 2. A preview names its shield family outright (D66), before any rule reads its written fields.
            family = IsShield(pFamily, ctx) ? pFamily : Placeholder(item, $"'{pFamily}' is not a shield family", notices);
            shieldInMain = family != "placeholder" && drawnHand == "main";
            poseClass = family == "placeholder" ? "unarmed" : drawnHand == "off" ? "offhand" : "unarmed";
            step = GearLook.StepOf(pTier, item.ItemId, notices);
        }
        else
        {
            if (item.ItemType == "shield" || ctx.Gear.ShieldSubtypes.ContainsKey(item.Subtype))
            {
                // 3. A shield. In the main hand (the shipped iron_round_shield, fact 52) it is still drawn on the left
                // while the right fist swings unarmed, which is what the sim swings (D50).
                family = ctx.Gear.ShieldSubtypes.TryGetValue(item.Subtype, out var sf) && IsShield(sf, ctx)
                    ? sf : Placeholder(item, $"shield subtype '{item.Subtype}' has no shield family", notices);
                shieldInMain = family != "placeholder" && drawnHand == "main";
                poseClass = drawnHand == "off" && family != "placeholder" ? "offhand" : "unarmed";
            }
            else if (hand == "tool")
            {
                // 4. A gathering tool, swapped in while gathering (D50).
                isTool = true;
                family = ctx.Gear.ToolSubtypes.TryGetValue(item.Subtype, out var tf) && ctx.Weapons.Families.ContainsKey(tf)
                    ? tf : Placeholder(item, $"tool subtype '{item.Subtype}' has no tool family", notices);
                poseClass = family == "placeholder" ? "unarmed" : "tool";
            }
            else
            {
                var (cls, claimed, resolved) = WeaponClass.Resolve(item.ItemType, item.Subtype, item.Tags);
                if (claimed && resolved && cls != WeaponClass.Unarmed)
                {
                    // 5. A weapon: its model is its swing's class.
                    family = ctx.Weapons.Families.ContainsKey(cls) ? cls
                        : Placeholder(item, $"weapon class '{cls}' has no model in weapon-models.json", notices);
                    poseClass = family == "placeholder" ? "unarmed" : cls;
                }
                else if (ctx.Gear.ToolSubtypes.TryGetValue(item.Subtype, out var mt) && ctx.Weapons.Families.ContainsKey(mt))
                {
                    // 6. A main-hand tool (a fishing rod, a sickle): its own model, swung with the tool poses. The
                    // sim still swings it bare-handed and its rig is the magenta miss (WIS O11); the model is honest.
                    isTool = true;
                    family = mt;
                    poseClass = "toolSwing";
                }
                else
                {
                    // 7. Claimed and unresolved, or nothing anyone can draw: the marked stick, swung bare-handed.
                    family = Placeholder(item, $"'{item.Subtype}' resolves to no weapon class, shield or tool", notices);
                    poseClass = "unarmed";
                }
            }
            step = GearLook.StepOf(item.Tier, item.ItemId, notices);
        }

        var variant = LookHash.Pick(item.ItemId + ":held", Math.Max(1, ctx.Weapons.VariantCount(family, step)));
        var material = GearLook.MaterialOf(item, ctx, notices);

        // The swing's own look (fact 34): what the hum and the staff focus show, so they say the element the swing
        // ornaments say.
        var (look, _, lookNotices) = WeaponLook.For(PlayerStrikes.DamageTags(item), item.Enchantments, ctx.WeaponFx);
        notices.AddRange(lookNotices);
        var row = ctx.Rows.Resolve(look);
        var elemental = !row.IsMiss && row.Rank >= ctx.Gear.Hum.MinRank;

        var focus = "";
        if (ctx.Weapons.Families.TryGetValue(family, out var held) && held.HasFocus && elemental)
        {
            if (ctx.Weapons.HasFocus(row.Shape)) focus = row.Shape;
            else
            {
                focus = "miss";
                notices.Add($"[looks] {item.ItemId}: element shape '{row.Shape}' ({row.Key}) has no staff focus; drawn as the marked focus");
            }
        }

        var grip = GripOf(item.HandType, family, offHandEmpty, ctx);
        var attachLeft = family == "bow" || drawnHand == "off" || shieldInMain;
        var heldLook = new HeldLook(drawnHand, family, step, variant, material, focus, grip, attachLeft, poseClass);

        var flair = new List<FlairItem>();
        if (ctx.IsPlayer)
        {
            flair.AddRange(GearLook.ItemFlair(item, drawnHand == "off" ? "offHand" : "mainHand", drawnHand, ctx, notices));
            // Tools take glyphs and the glint but never a hum (brief 5.1, critic correction 4): a tool has no
            // element to say.
            if (!isTool && elemental) flair.Add(new FlairItem(drawnHand, "hum", row.Key, 0));
        }
        return new HeldResult(heldLook, flair, notices);
    }

    /// <summary>Spec 4.3's grip: the class's two-hand mode when the item is 2H, or versatile with the off hand
    /// empty, or "default" with a two-handed default; else one hand. A family with no two-hand mode is held in
    /// one hand whatever its tag.</summary>
    public static string GripOf(string handType, string family, bool offHandEmpty, LookContext ctx)
    {
        var two = handType == "2H"
                  || (handType == "versatile" && offHandEmpty)
                  || (handType == "default" && ctx.Weapons.DefaultHands(family) == 2);
        if (!two || !ctx.Weapons.TwoHand.TryGetValue(family, out var mode)) return "one";
        // The file's own spelling ("spaced:-0.20"), two decimals at least, so the grip word in a look key reads
        // exactly as weapon-models.json writes it.
        return mode.Mode == "bow" ? "bow" : $"{mode.Mode}:{mode.X.ToString("0.00##", System.Globalization.CultureInfo.InvariantCulture)}";
    }

    private static bool IsShield(string family, LookContext ctx)
        => ctx.Weapons.Families.TryGetValue(family, out var f) && f.Kind == HeldKind.Shield;

    private static string Placeholder(EquipmentItem item, string why, List<string> notices)
    {
        notices.Add($"[looks] {item.ItemId}: {why}; drawn as the marked placeholder");
        return "placeholder";
    }
}
