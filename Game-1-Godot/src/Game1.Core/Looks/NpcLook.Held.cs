namespace Game1.Core.Looks;

/// <summary>
/// The HELD half of a villager's look (people spec 4.5 step 5; review 2, RV4R2-11; fact 178): the preset's held
/// classes and its held props. The other half of <see cref="NpcLook"/> (the race, the role, identity, worn gear, worn
/// props and the emblem) is NpcLook.cs.
///
/// WHY A FILE OF ITS OWN. NpcLook composes a villager's look without calling either look function (fact 178), so each
/// revision-4 cut-over has to re-route its half of NpcLook itself: the armor track sends a preset's slots through
/// GearLayers.Compose (AR1b, AR8) and the weapons track sends its held classes and props through the held grammar
/// (WE1, WE9). In one file those two tracks would edit one file in parallel sandboxes, and the second merge would be
/// refused by the base check (spec 14.1.2.2) - or worse, hand-merged. So F2a split the class, moving code and nothing
/// else: the weapons track owns this file, the armor track the other, and neither ever writes the other's.
///
/// BYTE-EQUAL BY CONSTRUCTION. These bodies are the ones that sat in NpcLook.cs, unchanged; the props loop stays one
/// loop in NpcLook.cs (key order) and calls <see cref="IsHeldProp"/> and <see cref="HeldProp"/>, so every held and worn
/// prop, and every notice, comes out in the order it always did. NpcLookTests run unedited and [peoplehash] is unchanged.
/// </summary>
public static partial class NpcLook
{
    /// <summary>The preset's held classes, one per hand in ordinal hand order, each through <see cref="HeldClass"/>
    /// with its variation key <c>key("held:" + hand)</c> (the race in front for a non-Planoman race, revision 3).</summary>
    private static List<HeldLook> HeldClasses(RolePreset preset, Func<string, string> key, string role, LookContext ctx,
                                              List<string> notices)
    {
        var held = new List<HeldLook>();
        foreach (var (hand, h) in preset.Held.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            held.Add(HeldClass(hand, h, key("held:" + hand), role, ctx, notices));
        return held;
    }

    /// <summary>Whether a preset prop's place is a hand (<c>main</c> or <c>off</c>): a held prop, drawn as a held item;
    /// any other place (BACK, HEAD, TORSO) is a worn prop, NpcLook.cs's.</summary>
    private static bool IsHeldProp(string where) => where is "main" or "off";

    /// <summary>A held prop (a lantern, a ledger): weapon-models.json's <c>props</c> row in its own material (DAT-11),
    /// gripped in one hand and attached left in the off hand, pose class <c>prop</c>; a prop that is not a valid row
    /// is the placeholder in <c>unknown</c>, pose class <c>unarmed</c>, and one notice (D21: misses loud).</summary>
    private static HeldLook HeldProp(string where, string propId, string role, LookContext ctx, List<string> notices)
    {
        if (ctx.Weapons.Props.TryGetValue(propId, out var prop) && prop.InvalidReason is null)
            return new HeldLook(where, propId, 1, 0, prop.Material, "", "one", where == "off", "prop");
        notices.Add($"[looks] role '{role}': held prop '{propId}' is not in weapon-models.json props; drawn as the placeholder");
        return new HeldLook(where, "placeholder", 1, 0, "unknown", "", "one", where == "off", "unarmed");
    }

    /// <summary>A preset's held class (no item: the preset names family, step and material). Its variant is drawn
    /// under <paramref name="variantKey"/>, the villager's "{role}:{v}:held:{hand}" (the race in front for a
    /// non-Planoman race, as every variation key is, revision 3).</summary>
    private static HeldLook HeldClass(string hand, PresetHeld h, string variantKey, string role, LookContext ctx, List<string> notices)
    {
        var family = h.Class;
        if (!ctx.Weapons.Families.TryGetValue(family, out var hf) || hf.InvalidReason is not null)
        {
            notices.Add($"[looks] role '{role}': held class '{family}' has no model in weapon-models.json; drawn as the placeholder");
            return new HeldLook(hand, "placeholder", 1, 0, "unknown", "", "one", hand == "off", "unarmed");
        }
        var step = Math.Clamp(h.Step, 1, 4);
        var variant = LookHash.Pick(variantKey, Math.Max(1, ctx.Weapons.VariantCount(family, step)));
        var material = ctx.Palette.Materials.ContainsKey(h.Material) ? h.Material : "unknown";
        if (material == "unknown" && h.Material != "unknown")
            notices.Add($"[looks] role '{role}': held material '{h.Material}' is not a palette key; drawn as 'unknown'");
        // No item: the grip follows the class's default hands (a villager holds a spear in both, a sword in one).
        var grip = WeaponModelLook.GripOf("default", family, hand != "off", ctx);
        return new HeldLook(hand, family, step, variant, material, "", grip, family == "bow" || hand == "off", family);
    }
}
