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
            // 3-7. The item route table (IT2): every step reads the item's own fields through gear-looks.json's routes,
            // never its id (Route says which field chose what).
            var route = Route(item, hand, ctx, notices);
            family = route.Family;
            poseClass = route.PoseClass;
            // A tool says no element (brief 5.1): the tool hand always, and anything swung with the tool poses.
            isTool = hand == "tool" || route.PoseClass is "tool" or "toolSwing";
            // A shield in the main hand (the shipped iron_round_shield, fact 52) is still drawn on the left while the
            // right fist swings unarmed, which is what the sim swings (D50).
            shieldInMain = route.Kind == ItemRoute.Shield && family != "placeholder" && drawnHand == "main";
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
        if (ctx.HeldPath == HeldPathMode.Composed)
            heldLook = Composed(item, heldLook, offHandEmpty, shieldInMain, look, row, ctx, notices);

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

    /// <summary>
    /// THE HELD ROUTE (IT2; PLAN_DELTA rev 3 section 3, "the JSON is the source of truth"): which held family draws an
    /// item in <paramref name="hand"/>, and the pose class it is swung with, from the item's fields alone (its type,
    /// subtype and tags; the hand is its slot's, through slotMap) and gear-looks.json's tables, never its id. The order
    /// is the routes block's <c>why</c>, kept here because it is the one place the two halves of a held item meet:
    /// <list type="number">
    /// <item>a shield (a type in routes.shieldTypes, or a subtype in shieldSubtypes) takes its shieldSubtypes family,
    /// held "offhand" in the off hand and "unarmed" in the main hand;</item>
    /// <item>in the tool hand (D50), a gathering tool takes its toolSubtypes family, else the first of its tags in
    /// routes.toolTags (a notice: the subtype is a word no row knows);</item>
    /// <item>a weapon takes the class its swing has (WeaponClass, the one resolver, fact 31), so the model is the swing's
    /// own class and can never disagree with it; routes.synonyms must say the same (a disagreement is a notice and the
    /// sim's class is drawn, because a model that lies about its swing is the worse failure);</item>
    /// <item>a main-hand tool (a rod, a sickle) its toolSubtypes family, swung with the tool poses;</item>
    /// <item>a word the sim leaves unswung is DRAWN by its fields and still swung bare-handed (pose "unarmed", or the
    /// tool poses for a toolTypes item; D181's posture): its subtype's synonyms row, else the first of its tags in
    /// routes.classTags (routes.toolTags for a toolTypes item), each one notice that names the field;</item>
    /// <item>anything left, and a route row naming a family nothing can draw, is the marked placeholder with a notice
    /// (D21): the whip is that loud miss, never a plausible stick-shaped guess.</item>
    /// </list>
    /// <see cref="ItemRoute.Chose"/> lists the field that chose each step, so a route sheet reads as provenance. Every
    /// notice of today's 38 shipped equippables is unchanged (ItemRouteTests holds them byte-equal). A drawn family with
    /// no hold row in weapon-models.json is one notice (request H3-1): HoldFor would hold it at a zero orientation.
    /// </summary>
    public static ItemRoute Route(EquipmentItem item, string hand, LookContext ctx, List<string> notices)
    {
        ArgumentNullException.ThrowIfNull(item);
        var chose = new List<string>();
        var route = RouteSteps(item, hand, ctx.Gear.Routes, ctx, chose, notices);
        if (route.Family != "placeholder" && !ctx.Weapons.Hold.ContainsKey(ctx.Weapons.HoldRowFor(route.Family)))
            notices.Add($"[looks] {item.ItemId}: held family '{route.Family}' has no hold row '{ctx.Weapons.HoldRowFor(route.Family)}' " +
                        "in weapon-models.json; it is held at a zero orientation");
        return route with { Chose = chose };
    }

    private static ItemRoute RouteSteps(EquipmentItem item, string hand, HeldRoutes routes, LookContext ctx, List<string> chose,
                                        List<string> notices)
    {
        var drawnHand = hand == "off" ? "off" : "main";
        var shieldByType = routes.ShieldTypes.Contains(item.ItemType, StringComparer.Ordinal);
        if (shieldByType || ctx.Gear.ShieldSubtypes.ContainsKey(item.Subtype))
        {
            // 1. A shield.
            chose.Add(shieldByType ? $"type '{item.ItemType}' is a shield (routes.shieldTypes)" : $"subtype '{item.Subtype}' is a shield (shieldSubtypes)");
            var family = ctx.Gear.ShieldSubtypes.TryGetValue(item.Subtype, out var sf) && IsShield(sf, ctx)
                ? sf : Placeholder(item, $"shield subtype '{item.Subtype}' has no shield family", notices);
            if (family != "placeholder") chose.Add($"subtype '{item.Subtype}' -> {family} (shieldSubtypes)");
            return new ItemRoute(family == "placeholder" ? ItemRoute.Miss : ItemRoute.Shield, family,
                                 drawnHand == "off" && family != "placeholder" ? "offhand" : "unarmed");
        }
        if (hand == "tool")
        {
            // 2. A gathering tool, swapped in while gathering (D50).
            chose.Add("hand 'tool' (a gathering slot: slotMap held.tool)");
            if (ctx.Gear.ToolSubtypes.TryGetValue(item.Subtype, out var tf) && Drawable(tf, ctx))
            {
                chose.Add($"subtype '{item.Subtype}' -> {tf} (toolSubtypes)");
                return new ItemRoute(ItemRoute.Tool, tf, "tool");
            }
            if (ByTag(item, ctx.Gear.Routes.ToolTags, "routes.toolTags", ctx, chose, notices) is { } tagged)
                return tagged == "placeholder" ? new ItemRoute(ItemRoute.Miss, tagged, "unarmed") : new ItemRoute(ItemRoute.Tool, tagged, "tool");
            return new ItemRoute(ItemRoute.Miss, Placeholder(item, $"tool subtype '{item.Subtype}' has no tool family", notices), "unarmed");
        }

        var (cls, claimed, resolved) = WeaponClass.Resolve(item.ItemType, item.Subtype, item.Tags);
        var word = WordOf(item);
        var synonym = routes.Synonyms.TryGetValue(word, out var sy) ? sy : null;
        if (claimed && resolved && cls != WeaponClass.Unarmed)
        {
            // 3. A weapon: its model is its swing's class.
            if (synonym == cls) chose.Add($"subtype '{word}' -> {cls} (routes.synonyms; the sim swings {cls})");
            else
            {
                chose.Add($"subtype '{word}' -> {cls} (the sim's WeaponClass)");
                notices.Add($"[looks] {item.ItemId}: gear-looks.json routes.synonyms {(synonym is null ? $"has no row for '{word}'" : $"draws '{word}' as '{synonym}'")}, " +
                            $"but the sim swings it as '{cls}'; drawn as '{cls}' (a model never disagrees with its swing)");
            }
            var family = Drawable(cls, ctx) ? cls
                : Placeholder(item, $"weapon class '{cls}' has no model in weapon-models.json and no class row in weapon-parts-*.json", notices);
            return new ItemRoute(family == "placeholder" ? ItemRoute.Miss : ItemRoute.Weapon, family, family == "placeholder" ? "unarmed" : cls);
        }
        if (ctx.Gear.ToolSubtypes.TryGetValue(item.Subtype, out var mt) && Drawable(mt, ctx))
        {
            // 4. A main-hand tool (a fishing rod, a sickle): its own model, swung with the tool poses. The sim still
            // swings it bare-handed and its rig is the magenta miss (WIS O11); the model is honest.
            chose.Add($"subtype '{item.Subtype}' -> {mt} (toolSubtypes; a main-hand tool)");
            return new ItemRoute(ItemRoute.ToolSwing, mt, "toolSwing");
        }
        // 5. A word the sim leaves unswung, drawn by the item's fields and swung bare-handed.
        var isToolType = routes.ToolTypes.Contains(item.ItemType, StringComparer.Ordinal);
        var drawnPose = isToolType ? "toolSwing" : "unarmed";
        if (synonym is not null)
        {
            chose.Add($"subtype '{word}' -> {synonym} (routes.synonyms; a word the sim does not swing)");
            if (!Drawable(synonym, ctx))
                return new ItemRoute(ItemRoute.Miss, Placeholder(item, $"routes.synonyms names '{synonym}' for '{word}', which has no model in weapon-models.json and no class row in weapon-parts-*.json", notices), "unarmed");
            notices.Add($"[looks] {item.ItemId}: subtype '{word}' is a routes.synonyms word the sim does not swing; drawn as '{synonym}' and swung bare-handed");
            return new ItemRoute(ItemRoute.Drawn, synonym, drawnPose);
        }
        if (ByTag(item, isToolType ? routes.ToolTags : routes.ClassTags, isToolType ? "routes.toolTags" : "routes.classTags", ctx, chose, notices) is { } byTag)
            return byTag == "placeholder" ? new ItemRoute(ItemRoute.Miss, byTag, "unarmed") : new ItemRoute(ItemRoute.Drawn, byTag, drawnPose);
        // 6. Claimed and unresolved, or nothing anyone can draw: the marked stick, swung bare-handed.
        chose.Add($"subtype '{item.Subtype}': no synonyms or toolSubtypes row, and no class word among its tags [{string.Join(", ", item.Tags)}]");
        return new ItemRoute(ItemRoute.Miss, Placeholder(item, $"'{item.Subtype}' resolves to no weapon class, shield or tool", notices), "unarmed");
    }

    /// <summary>The word a route keys on: the subtype, or the type when there is no subtype, cased and trimmed as the sim
    /// cases them (WeaponClass's Normalise), so the drawn word is the swung word.</summary>
    private static string WordOf(EquipmentItem item)
    {
        var sub = (item.Subtype ?? "").Trim().ToLowerInvariant();
        return sub.Length > 0 ? sub : (item.ItemType ?? "").Trim().ToLowerInvariant();
    }

    /// <summary>The first of the item's tags, in its own order, that <paramref name="table"/> names (null when none
    /// does): its family when that family can be drawn, else the marked placeholder with a notice (a class word naming a
    /// class nothing draws is the loud miss). A tag route is one notice: the subtype is a word no row knows.</summary>
    private static string? ByTag(EquipmentItem item, IReadOnlyDictionary<string, string> table, string tableName, LookContext ctx,
                                 List<string> chose, List<string> notices)
    {
        foreach (var tag in item.Tags)
        {
            if (!table.TryGetValue(tag, out var fam)) continue;
            chose.Add($"tag '{tag}' -> {fam} ({tableName}; subtype '{item.Subtype}' has no row)");
            if (!Drawable(fam, ctx))
                return Placeholder(item, $"its tag '{tag}' names class '{fam}' ({tableName}), which has no model in weapon-models.json and no class row in weapon-parts-*.json", notices);
            notices.Add($"[looks] {item.ItemId}: subtype '{item.Subtype}' has no route row; drawn as '{fam}' by its tag '{tag}' ({tableName}) and swung bare-handed");
            return fam;
        }
        return null;
    }

    /// <summary>
    /// The grammar path (people spec 4.9.1; D151, D157; WE1): steps 1-7 above have resolved the family and the pose class,
    /// and with <c>ctx.HeldPath</c> Composed, a family with a class row on a loaded chassis is composed from the chassis
    /// files: <c>Form</c> the subtype word's form row (else the class's standard form, with a notice); a word combat leaves
    /// unmapped takes its form row's PRESENTATION class (D181: the whip), its pose class staying <c>unarmed</c> so combat
    /// is unchanged; <c>GripSpan</c> by <see cref="HeldGrammar.GripSpanOf"/> (a hand tag outside the grammar's words is
    /// one notice, RW fix 22); <c>Traits</c> the item's tags with a trait row; <c>Sign</c> D136's word ("" for an empty
    /// look, "miss" and a notice for the MISS row); <c>Variant</c> the style, <c>LookHash.Pick(itemId + ":held",
    /// styles)</c>; <c>Focus</c> ""; <c>Grip</c> today's rule with D141's spacing (x = -spacing). Every input is a field
    /// this function already read. A family with no class row, an unavailable grammar or a context with no detail
    /// library keeps the legacy look and says so once (the strangler's posture: loud, never a broken item).
    /// </summary>
    private static HeldLook Composed(EquipmentItem item, HeldLook legacy, bool offHandEmpty, bool shieldInMain, IReadOnlyList<string> look,
                                     VisualRow row, LookContext ctx, List<string> notices)
    {
        var w = ctx.Weapons;
        if (!w.GrammarAvailable)
        {
            notices.Add($"[looks] {item.ItemId}: the composed held path is unavailable ({w.GrammarWarning ?? "weapon-models.json carries no held grammar"}); drawn with the legacy model");
            return legacy;
        }
        if (ctx.Details is null)
        {
            notices.Add($"[looks] {item.ItemId}: the composed held path needs the detail library in the look context; drawn with the legacy model");
            return legacy;
        }
        var parts = w.Parts!;
        var family = legacy.Family;
        var pose = legacy.PoseClass;
        HeldFormRow? form = null;
        if (family == "placeholder" && parts.PresentationFormOf(item.Subtype) is { } pf)
        {
            // D181: a word combat leaves unmapped (lightning_chain_whip) is drawn by its presentation class and swung
            // bare-handed: PoseClass stays unarmed, so the sim, the rig and the poses never see it.
            family = pf.Class;
            form = pf;
            pose = "unarmed";
        }
        if (parts.ClassOf(family) is not { } cls)
        {
            notices.Add($"[looks] {item.ItemId}: held family '{family}' has no class row in weapon-parts-*.json yet; drawn with the legacy model");
            return legacy;
        }
        form ??= parts.FormOf(cls.Id, item.Subtype);
        if (form is null)
        {
            notices.Add($"[looks] {item.ItemId}: subtype '{item.Subtype}' has no form row of class {cls.Id}; composed as its standard form '{cls.Standard}'");
            form = parts.FormById(cls.Id, cls.Standard)!;
        }
        if (!HeldGrammar.HandTags.Contains(item.HandType))
            notices.Add($"[looks] {item.ItemId}: hand tag '{item.HandType}' is not one of {string.Join(", ", HeldGrammar.HandTags)}; held as one fist");
        var span = HeldGrammar.GripSpanOf(item.HandType, cls.Hands);
        var traits = HeldGrammar.TraitsOf(item.Tags, parts.TraitTagsOf(cls.Chassis));
        var sign = "";
        if (look.Count > 0)
        {
            sign = row.IsMiss ? HeldGrammar.MissSign : row.Shape;
            if (row.IsMiss) notices.Add($"[looks] {item.ItemId}: damage row '{row.Key}' has no shape; drawn as the marked sign");
        }
        var style = LookHash.Pick(item.ItemId + ":held", cls.Styles);
        // The grip word: today's rule (two fists only with the off hand free for a versatile item), the spacing D141's.
        var two = item.HandType == "2H" || (item.HandType == "versatile" && offHandEmpty) || (item.HandType == "default" && cls.Hands == 2);
        var grip = ComposedGrip(two, cls, parts);
        var composed = legacy with
        {
            Family = family, Variant = style, Focus = "", Grip = grip, PoseClass = pose,
            // The attach side is the class row's (H3): "off" rides the left hand (the bow, D12), as does every off-hand
            // item and a shield in the main hand (D50); no family word decides it on the composed path.
            AttachLeft = cls.Attach == "off" || legacy.Hand == "off" || shieldInMain,
            Grammar = w.GrammarVersion, Form = form.Id, GripSpan = span, Traits = traits, Sign = sign,
        };
        var spec = HeldGrammar.Compose(HeldGrammar.KeyOf(composed, !ctx.IsPlayer), w, ctx.Details, ctx.Rows, ctx.Palette);
        notices.AddRange(spec.Notices.Select(n => n.Replace($"[looks] {family}:", $"[looks] {item.ItemId}:")));
        return composed with { Canon = LookHash.Fnv1a64(spec.CanonicalText).ToString("x16", System.Globalization.CultureInfo.InvariantCulture) };
    }

    /// <summary>
    /// Whether a family can be drawn (H3: the legacy-family gate goes): a legacy model row in weapon-models.json, or, on
    /// the composed path with an available grammar, a class row in weapon-parts-*.json, so a class authored only as rows
    /// composes instead of drawing the placeholder. On the legacy path only the legacy table answers (its bytes never
    /// move).
    /// </summary>
    public static bool Drawable(string family, LookContext ctx)
        => ctx.Weapons.Families.ContainsKey(family)
           || (ctx.HeldPath == HeldPathMode.Composed && ctx.Weapons.GrammarAvailable && ctx.Weapons.Parts!.ClassOf(family) is not null);

    /// <summary>The composed grip word (H3: the mode is the class row's, its meaning the shared hold-mode row's): "one"
    /// when the item is held in one fist or its class has no two-hand row; the bare mode word for a mode with no axis
    /// grip (the bow); else the mode word with its off grip at x = -spacing (<c>hilt:-0.10</c>), the file's own spelling.
    /// </summary>
    public static string ComposedGrip(bool two, HeldClassRow cls, WeaponPartsConfig parts)
        => !two || cls.TwoHand is null ? "one"
           : parts.HoldModeOf(cls.TwoHand.Mode) is { OffGripOnAxis: false } ? cls.TwoHand.Mode
           : $"{cls.TwoHand.Mode}:{(-cls.TwoHand.Spacing).ToString("0.00##", System.Globalization.CultureInfo.InvariantCulture)}";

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
