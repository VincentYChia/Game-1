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
        if (ctx.HeldPath == HeldPathMode.Composed && ComposableFor(propId, ctx) is { } why && why.Length == 0
            && ctx.Weapons.Parts!.PropOf(propId) is { } row)
        {
            // The composed prop (spec 3.9.7.4, 3.9.7.6; WE1): configuration, never an item, so it names its own hand and
            // material (DAT-11) and composes at step 1 with no traits, no sign and style 0, muted (a villager's).
            var p = new HeldLook(where, propId, 1, 0, row.Material, "", "one", where == "off", "prop")
            {
                Grammar = ctx.Weapons.GrammarVersion, Form = "", GripSpan = HeldGrammar.GripSpanOne, Traits = "", Sign = "",
            };
            return WithCanon(p, ctx, notices);
        }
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
        // H3: a class with no legacy model composes on the composed path from its class row (WeaponModelLook.Drawable);
        // a legacy row that is invalid still refuses, because the legacy path would draw it.
        var legacyRow = ctx.Weapons.Families.TryGetValue(family, out var hf) ? hf : null;
        if (legacyRow is { InvalidReason: not null } || (legacyRow is null && !WeaponModelLook.Drawable(family, ctx)))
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
        var look = new HeldLook(hand, family, step, variant, material, "", grip, family == "bow" || hand == "off", family);
        if (ctx.HeldPath != HeldPathMode.Composed) return look;
        var why = ComposableFor(family, ctx);
        if (why is null) return look;
        if (why.Length > 0)
        {
            notices.Add($"[looks] role '{role}': {why}; held class '{family}' drawn with the legacy model");
            return look;
        }
        // The composed preset (spec 4.9.1, D152; RV4R2-11): a preset has no item, so its form is the class's standard
        // form, its grip span the class's default hands, no traits, no sign (fact 150), style 0, muted.
        var cls = ctx.Weapons.Parts!.ClassOf(family)!;
        var two = hand != "off" && cls.Hands == 2;
        var composedGrip = WeaponModelLook.ComposedGrip(two, cls, ctx.Weapons.Parts);
        var composed = look with
        {
            // The attach side is the class row's (H3), never a family word.
            AttachLeft = cls.Attach == "off" || hand == "off",
            Variant = 0, Grip = composedGrip, Grammar = ctx.Weapons.GrammarVersion, Form = cls.Standard,
            GripSpan = HeldGrammar.GripSpanOf("default", cls.Hands), Traits = "", Sign = "",
        };
        return WithCanon(composed, ctx, notices);
    }

    /// <summary>
    /// Whether a held family composes on the grammar path (WE1, behind HeldPath): null when the grammar has no row for it
    /// yet (the legacy model, silently: the strangler's ordinary case for a family a later task types), "" when it
    /// composes, else why it cannot (the grammar refused, no detail library), which the caller prints once.
    /// </summary>
    private static string? ComposableFor(string family, LookContext ctx)
    {
        var w = ctx.Weapons;
        if (!w.GrammarAvailable) return $"the composed held path is unavailable ({w.GrammarWarning ?? "no held grammar"})";
        if (ctx.Details is null) return "the composed held path needs the detail library in the look context";
        return w.Parts!.ClassOf(family) is not null || w.Parts.PropOf(family) is not null ? "" : null;
    }

    /// <summary>The composed look with its canonical text's hash (HeldLook.Canon), composed muted (a villager's).</summary>
    private static HeldLook WithCanon(HeldLook look, LookContext ctx, List<string> notices)
    {
        var spec = HeldGrammar.Compose(HeldGrammar.KeyOf(look, muted: true), ctx.Weapons, ctx.Details!, ctx.Rows, ctx.Palette);
        notices.AddRange(spec.Notices);
        return look with { Canon = LookHash.Fnv1a64(spec.CanonicalText).ToString("x16", System.Globalization.CultureInfo.InvariantCulture) };
    }
}
