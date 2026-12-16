using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Game1.Core.Data;

namespace Game1.Core.Looks;

/// <summary>What one worn item becomes (people spec 4.2). <see cref="Pieces"/> carry Param "" here: placement
/// depends on the whole outfit, which only PlayerLook and NpcLook see (spec 5.4).</summary>
public sealed record GearLookResult(IReadOnlyList<LookPiece> Pieces, string Family, string Weight, int Step,
                                    int Variant, string Material, float ArmSplayDeg,
                                    IReadOnlyList<FlairItem> Flair, IReadOnlyList<string> Notices)
{
    /// <summary>Revision 4 (spec 4.8, AR1b): true when the pieces are a LAYERED outfit (GearPath Layered and the slot's
    /// outfit found), false on the revision-3 path. Init-only, so every positional construction is unchanged.</summary>
    public bool Layered { get; init; }

    /// <summary>The layered outfit's seed-free structure key (D126, <see cref="ArmorSentence.Key"/>), "" on the
    /// revision-3 path.</summary>
    public string StructureKey { get; init; } = "";
}

/// <summary>
/// Where an equipment item's fields send it (IT2, the item route table): <see cref="Kind"/> is one of the constants
/// below, <see cref="Family"/> what draws it (an armor family, an accessory piece id, a held family, or "placeholder"
/// for the loud miss), <see cref="PoseClass"/> the held pose class ("" for worn) and <see cref="Chose"/> one line per
/// step naming the FIELD that chose it (slot, armor_type tag, subtype, type or a class word in its tags) and the
/// gear-looks.json table that read it. Pure data, so a route sheet is the provenance the plan asks for.
/// </summary>
public sealed record ItemRoute(string Kind, string Family, string PoseClass)
{
    public const string Armor = "armor";
    public const string Accessory = "accessory";
    public const string Shield = "shield";
    public const string Tool = "tool";
    public const string ToolSwing = "toolSwing";
    public const string Weapon = "weapon";
    /// <summary>A word the sim leaves unswung, DRAWN by its fields (a synonyms row or a class word in its tags) and
    /// swung bare-handed.</summary>
    public const string Drawn = "drawn";
    /// <summary>The loud miss: the marked placeholder, with a notice naming the field.</summary>
    public const string Miss = "miss";
    /// <summary>A slot slotMap does not list: nothing is drawn (with a notice).</summary>
    public const string None = "none";

    public IReadOnlyList<string> Chose { get; init; } = Array.Empty<string>();

    public bool IsMiss => Kind == Miss;
}

/// <summary>
/// An armor or accessory item to look entries (people spec 4.2, D56-D58, D66). Pure: the item and the context
/// in, the result out, notices returned and never logged (spec 4.6). Shape comes from the family, the tier step
/// and the variant; colour from the material only (D18); flair from enchantments and grade, players only (D51).
/// Durability is read nowhere (D13: it shows nothing in v1).
/// </summary>
public static class GearLook
{
    /// <summary>
    /// The armor slots families are keyed by (spec 3.1.7), in PlayerLook's slot order, READ FROM gear-looks.json as the
    /// build embedded it (IT2; PLAN 2.6 "slot lists in code"): <see cref="ArmorSlotsOf"/> of
    /// <see cref="GearLooksConfig.BuiltIn"/>. The callers that hold no look context (the layered config's parser, the
    /// placer's slot order, NpcLook's preset walk) read this one list; a look function with a context reads
    /// <see cref="ArmorSlotsOf"/> of its own <c>ctx.Gear</c>, so a slot added to the file is an armor slot of the game
    /// at once and of the built-in after the next build.
    /// </summary>
    public static IReadOnlyList<string> ArmorSlots => BuiltInArmorSlots.Value;

    private static readonly Lazy<IReadOnlyList<string>> BuiltInArmorSlots = new(() => ArmorSlotsOf(GearLooksConfig.BuiltIn));

    /// <summary>
    /// The worn equipment slots in their read order (spec 4.4 step 2, which step 6 breaks glint ties by): every slotCodes
    /// slot whose slotMap look slot is not a held one (<c>held.*</c>), by its code (the codes are distinct: the config's
    /// own lint), then by name. gear-looks.json writes helmet 1, chestplate 2, gauntlets 3, leggings 4, boots 5,
    /// accessory 6, so the order is today's literal list exactly (ItemRouteTests).
    /// </summary>
    public static IReadOnlyList<string> WornSlotsOf(GearLooksConfig gear)
    {
        ArgumentNullException.ThrowIfNull(gear);
        return gear.SlotCodes.Where(kv => gear.SlotMap.TryGetValue(kv.Key, out var look) && !look.StartsWith("held.", StringComparison.Ordinal))
                   .OrderBy(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key).ToArray();
    }

    /// <summary>The armor slots: the worn slots whose look slot is a familyFor key (the accessory slot has no family
    /// table; it draws accessorySubtypes' pieces).</summary>
    public static IReadOnlyList<string> ArmorSlotsOf(GearLooksConfig gear)
        => WornSlotsOf(gear).Where(s => gear.FamilyFor.ContainsKey(gear.SlotMap[s])).ToArray();

    /// <summary>The equipment slot a held look slot (<c>held.main</c>, <c>held.off</c>) is equipped in, read from
    /// slotMap (the first slot naming it, in file order), or null when slotMap names none.</summary>
    public static string? HeldSlotOf(GearLooksConfig gear, string lookSlot)
    {
        ArgumentNullException.ThrowIfNull(gear);
        foreach (var (slot, look) in gear.SlotMap)
            if (look == lookSlot) return slot;
        return null;
    }

    /// <summary>The "placeholder.&lt;slot&gt;" band an armor item with no family draws (D21, spec 5.2), and
    /// "placeholder.wrist" for an accessory with no piece. The piece builder makes it; the kit holds no such id.</summary>
    public static string PlaceholderId(string equipSlot) => equipSlot == "accessory" ? "placeholder.wrist" : "placeholder." + equipSlot;

    /// <summary>
    /// Spec 4.2, and revision 3 (S3): <paramref name="race"/> is the wearer's race. After step 2 chooses the family
    /// (step 0 for a preview), the race's fit.family map, when it names "&lt;slot&gt;.&lt;family&gt;", draws another
    /// family of the same slot in its place, at the same step and variant index (<see cref="MapFamily"/>), so a Versyn
    /// draws a heavy chest as the war-kilt and a Nerrus a heavy helmet as the visor (spec 3.1.12, D97, D104). The
    /// result's Family is the DRAWN family; its Weight stays the item's, because the weight is what the item is (its
    /// tag, D57), and the map changes only how that body shows it. Planoman has no fit, so every Planoman result is
    /// byte-equal to before. The race's fit.replace and fit.hide act in LookOutfit.Finish, which sees the whole outfit.
    /// An unknown race is one notice and wears the families as built.
    /// </summary>
    public static GearLookResult For(EquipmentItem item, string equipSlot, LookContext ctx, string race = KitCatalog.Planoman)
    {
        ArgumentNullException.ThrowIfNull(item);
        var notices = new List<string>();
        var fit = FitOf(race, ctx, notices);
        if (!ctx.Gear.SlotMap.ContainsKey(equipSlot))
        {
            notices.Add($"[looks] {item.ItemId} is equipped in '{equipSlot}', which gear-looks.json slotMap does not list; it draws nothing");
            return Empty(notices);
        }
        // The look slot is slotMap's word for the equipment slot (IT2): "accessory" takes accessorySubtypes' pieces (or,
        // on the layered path, a jewellery family of gear-layers.json props, row IT6); an armor slot is one whose look
        // slot has a familyFor table; anything else is held.
        if (ctx.Gear.SlotMap[equipSlot] == ItemRoute.Accessory) return Accessory(item, race, ctx, notices);
        if (!ArmorSlotsOf(ctx.Gear).Contains(equipSlot))
        {
            notices.Add($"[looks] {item.ItemId} in '{equipSlot}' is a held slot; GearLook draws armor and accessories only");
            return Empty(notices);
        }

        string weight;
        string familyName;
        int step;
        int variant;
        string material;
        KitFamily? family;

        if (TryPreview(item.ItemId, out _, out var pFamily, out var pTier, out var pMaterial))
        {
            // Step 0 (D66): a preview names its family, tier and material outright. Read before every other rule,
            // because a preview item's tags and subtype are only what the loadout wrote, and a two-family weight
            // read through them could draw padded for "@mail" (COR-12).
            var w = ctx.Gear.FamilyFor.TryGetValue(equipSlot, out var byWeight)
                ? byWeight.Where(kv => kv.Value.Contains(pFamily)).Select(kv => kv.Key).FirstOrDefault()
                : null;
            if (w is null || !TryFamily(ctx, equipSlot, pFamily, out family))
            {
                notices.Add($"[looks] preview {item.ItemId}: '{pFamily}' is not a {equipSlot} family; drawn as the placeholder");
                return Placeholder(equipSlot, w ?? "", notices);
            }
            weight = w;
            familyName = pFamily;
            step = StepOf(pTier, item.ItemId, notices);
            // Steps 1-5 are skipped for a preview, the variant among them: a preview shows the family's plain form.
            variant = -1;
            material = PaletteKey(pMaterial, item.ItemId, ctx, notices);
        }
        else
        {
            // Steps 1-2: the weight and the family, from the item's fields (the worn half of the route table, IT2).
            if (WornFamily(item, equipSlot, ctx, notices, null, out weight, out familyName, out family) is { } miss) return miss;

            // Steps 3-5: the tier step, the variant, the material.
            step = StepOf(item.Tier, item.ItemId, notices);
            variant = LookHash.Pick(item.ItemId + ":" + equipSlot + ":variant", family!.VariantsAt(step).Count);
            material = MaterialOf(item, ctx, notices);
        }

        // Revision 4 (spec 4.8, 14.1.2.7; D157): with GearPath Layered and the layered config loaded, a slot whose family
        // (after the people's layered family map) has an outfit composes it; every other slot falls through to the
        // revision-3 path below, unchanged. Nothing here runs on Legacy, so every legacy result is byte-equal.
        if (ctx.GearPath == GearPathMode.Layered && ctx.Layers is GearLayersCatalog layers
            && LayeredOutfitId(equipSlot, familyName, race, layers) is { } outfitId)
            return LayeredResult(item, equipSlot, outfitId, weight, step,
                                 TryPreview(item.ItemId, out _, out _, out _, out _) ? null : item.ItemId + ":" + equipSlot + ":variant",
                                 material, race, layers, ctx, notices);

        // Revision 3: the race's family map, after the family, step and variant are chosen as for anyone, so the
        // item's own draw (its hash keys) is the same on every race and only the drawn family differs.
        if (fit is not null)
        {
            if (MapFamily(fit, equipSlot, family!, step, variant, race, ctx, notices, item.ItemId) is not { } drawn)
                return Placeholder(equipSlot, weight, notices);
            (family, variant) = drawn;
            familyName = family.Name;
        }

        var pieces = Expand(family!, step, variant, material, equipSlot, ctx, notices);
        var splay = equipSlot == "chestplate" ? (float)family!.ArmSplayDeg : 0f;
        var flair = ctx.IsPlayer ? ItemFlair(item, equipSlot, "armor", ctx, notices) : new List<FlairItem>();
        return new GearLookResult(pieces, familyName, weight, step, variant, material, splay, flair, notices);
    }

    /// <summary>
    /// Spec 4.2 steps 1-2, the worn half of the item route table (IT2): the weight is the item's own armor_type tag
    /// (gear-looks.json weightTags, the first of its tags that is one); else its subtype's default (subtypeWeight), with
    /// a notice (D57); then the family is familyFor[slot][weight], the subtype's named family when the list holds it
    /// (subtypeFamily). Null when a family is found; else the slot's placeholder result, its notice already added. The
    /// optional <paramref name="chose"/> collects the field behind each step for <see cref="Route"/>.
    /// </summary>
    private static GearLookResult? WornFamily(EquipmentItem item, string equipSlot, LookContext ctx, List<string> notices,
                                              List<string>? chose, out string weight, out string familyName, out KitFamily? family)
    {
        familyName = "";
        family = null;
        var tagged = item.Tags.FirstOrDefault(t => ctx.Gear.WeightTags.Contains(t));
        if (tagged is not null)
        {
            weight = tagged;
            chose?.Add($"tag '{tagged}' -> weight {weight} (weightTags)");
        }
        else if (ctx.Gear.SubtypeWeight.TryGetValue(item.Subtype, out var byDefault))
        {
            weight = byDefault;
            chose?.Add($"subtype '{item.Subtype}' -> weight {weight} (subtypeWeight; no armor_type tag)");
            notices.Add($"[looks] {item.ItemId} has no armor-weight tag; using the {item.Subtype} default {weight}");
        }
        else
        {
            weight = "";
            chose?.Add($"no armor_type tag among [{string.Join(", ", item.Tags)}] and subtype '{item.Subtype}' has no subtypeWeight row");
            notices.Add($"[looks] {item.ItemId} has no armor-weight tag and its subtype '{item.Subtype}' has no default weight; drawn as the placeholder");
            return Placeholder(equipSlot, "", notices);
        }

        if (!ctx.Gear.FamilyFor.TryGetValue(equipSlot, out var weights) || !weights.TryGetValue(weight, out var list) || list.Count == 0)
        {
            notices.Add($"[looks] {item.ItemId}: no {equipSlot} family has weight '{weight}'; drawn as the placeholder");
            return Placeholder(equipSlot, weight, notices);
        }
        var named = ctx.Gear.SubtypeFamily.TryGetValue(item.Subtype, out var n) ? n : null;
        familyName = FamilyOf(list, named, item.ItemId + ":family");
        chose?.Add(named is not null && list.Contains(named)
            ? $"subtype '{item.Subtype}' -> family {familyName} (subtypeFamily, within familyFor.{equipSlot}.{weight})"
            : $"familyFor.{equipSlot}.{weight} -> {familyName}");
        if (!TryFamily(ctx, equipSlot, familyName, out family))
        {
            notices.Add($"[looks] {item.ItemId}: the {equipSlot} family '{familyName}' is missing or invalid in humanoid-kit.json; drawn as the placeholder");
            return Placeholder(equipSlot, weight, notices);
        }
        return null;
    }

    /// <summary>
    /// THE ITEM ROUTE (IT2): where an equipment item equipped in <paramref name="equipSlot"/> (its own slot field, as
    /// the equipment database maps it) is sent by its fields alone. slotMap names the look slot; a held one
    /// (<c>held.main</c>, <c>held.off</c>, <c>held.tool</c>) goes to <see cref="WeaponModelLook.Route"/> in that hand; the
    /// accessory slot to its accessorySubtypes piece; an armor slot to its weight and family (<see cref="WornFamily"/>).
    /// The notices are exactly the look functions' own. A D66 preview id is a loadout's statement, not an item, and is
    /// not routed here (the look functions read it first, step 0).
    /// </summary>
    public static ItemRoute Route(EquipmentItem item, string equipSlot, LookContext ctx, List<string> notices)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(ctx);
        var chose = new List<string>();
        if (!ctx.Gear.SlotMap.TryGetValue(equipSlot, out var look))
        {
            notices.Add($"[looks] {item.ItemId} is equipped in '{equipSlot}', which gear-looks.json slotMap does not list; it draws nothing");
            return new ItemRoute(ItemRoute.None, "", "") { Chose = new[] { $"slot '{equipSlot}': no slotMap row" } };
        }
        chose.Add($"slot '{equipSlot}' -> {look} (slotMap)");
        if (look.StartsWith("held.", StringComparison.Ordinal))
        {
            var held = WeaponModelLook.Route(item, look["held.".Length..], ctx, notices);
            return held with { Chose = chose.Concat(held.Chose).ToArray() };
        }
        if (look == ItemRoute.Accessory)
        {
            if (ctx.Gear.AccessorySubtypes.TryGetValue(item.Subtype, out var pieceId) && ctx.Kit.Pieces.ContainsKey(pieceId))
            {
                chose.Add($"subtype '{item.Subtype}' -> {pieceId} (accessorySubtypes)");
                return new ItemRoute(ItemRoute.Accessory, pieceId, "") { Chose = chose };
            }
            chose.Add($"subtype '{item.Subtype}': no accessorySubtypes piece");
            notices.Add($"[looks] {item.ItemId}: accessory subtype '{item.Subtype}' has no piece; drawn as the placeholder");
            return new ItemRoute(ItemRoute.Miss, "placeholder", "") { Chose = chose };
        }
        if (!ArmorSlotsOf(ctx.Gear).Contains(equipSlot))
        {
            notices.Add($"[looks] {item.ItemId} in '{equipSlot}' is a held slot; GearLook draws armor and accessories only");
            return new ItemRoute(ItemRoute.None, "", "") { Chose = chose };
        }
        var miss = WornFamily(item, equipSlot, ctx, notices, chose, out _, out var familyName, out _);
        return miss is null
            ? new ItemRoute(ItemRoute.Armor, familyName, "") { Chose = chose }
            : new ItemRoute(ItemRoute.Miss, "placeholder", "") { Chose = chose };
    }

    /// <summary>
    /// The layered outfit a slot's family draws for a race (spec 4.8): the people's layered <c>family</c> map
    /// (<c>"&lt;slot&gt;.&lt;family&gt;"</c> to another family or a race-only outfit; not read with fits off), then the
    /// outfit of that id in the shared files or the people's own; null when there is none (the slot then runs the
    /// revision-3 path, spec 14.1.2.7).
    /// </summary>
    internal static string? LayeredOutfitId(string equipSlot, string family, string race, GearLayersCatalog layers)
    {
        var cfg = layers.Config;
        var fit = layers.FitsOff ? null : cfg.Fit.GetValueOrDefault(race);
        var id = family;
        if (fit is not null && fit.Family.TryGetValue($"{equipSlot}.{family}", out var to))
            id = to.StartsWith(equipSlot + ".", StringComparison.Ordinal) ? to[(equipSlot.Length + 1)..] : to;
        if (cfg.Outfits.TryGetValue(equipSlot, out var shared) && shared.ContainsKey(id)) return id;
        if (fit is not null && fit.Outfits.TryGetValue(equipSlot, out var own) && own.ContainsKey(id)) return id;
        return null;
    }

    /// <summary>
    /// One slot's layered result (spec 4.8): the outfit composed at the step, with its variant chosen among those whose
    /// minStep the step reaches by <paramref name="variantKey"/>'s hash (the item's own key, as the revision-3 variant
    /// is; a villager's preset key; null for a preview, which shows the plain form);
    /// one <see cref="LookPiece"/> per layer instance with piece id <c>&lt;slot&gt;.&lt;outfit&gt;.&lt;assetId&gt;</c>,
    /// its tier, stratum and ply, and its <see cref="LookPiece.Source"/> (LookOutfit resolves the whole look from it); a
    /// MISS draws the slot's marked placeholder band (D21). Flair is the item's, players only, as on the revision-3 path.
    /// </summary>
    internal static GearLookResult LayeredResult(EquipmentItem item, string equipSlot, string outfitId, string weight, int step,
                                                 string? variantKey, string material, string race, GearLayersCatalog layers,
                                                 LookContext ctx, List<string> notices)
    {
        var row = layers.Config.Outfits.TryGetValue(equipSlot, out var shared) && shared.TryGetValue(outfitId, out var r) ? r
                : layers.Config.Fit.TryGetValue(race, out var fit) && fit.Outfits.TryGetValue(equipSlot, out var own) ? own[outfitId] : null;
        var variant = -1;
        if (row is not null && variantKey is not null)
        {
            var eligible = Enumerable.Range(0, row.Variants.Count).Where(i => row.Variants[i].MinStep <= step).ToList();
            var pick = LookHash.Pick(variantKey, eligible.Count);
            variant = pick < 0 ? -1 : eligible[pick];
        }
        var o = GearLayers.Compose(item, equipSlot, outfitId, step, variant, material, race, ctx);
        notices.AddRange(o.Notices);
        var pieces = new List<LookPiece>();
        foreach (var inst in o.Layers)
        {
            if (inst.Kind == GearLayers.PlaceholderKind)
            {
                if (!pieces.Any(p => p.PieceId == PlaceholderId(equipSlot))) pieces.Add(PlaceholderPiece(equipSlot));
                continue;
            }
            var visual = inst.Params["slot"] is JsonValue sv && sv.TryGetValue<string>(out var vs) ? vs
                       : KitCatalog.DefaultSlot.TryGetValue(equipSlot, out var ds) ? ds : "TORSO";
            pieces.Add(new LookPiece(inst.PieceId, inst.Material, inst.Ord, visual, inst.Surface, equipSlot, "")
            {
                Tier = inst.Tier, Stratum = inst.Stratum, Ply = inst.Ply, Source = new LayerSource(o, inst, null),
            });
        }
        var splay = equipSlot == "chestplate" ? ChestSplay(row, outfitId, o.Layers, layers.Config, notices) : 0f;
        var flair = ctx.IsPlayer ? ItemFlair(item, equipSlot, "armor", ctx, notices) : new List<FlairItem>();
        return new GearLookResult(pieces, outfitId, weight, step, o.Variant, material, splay, flair, notices)
        {
            Layered = true,
            StructureKey = o.StructureKey,
        };
    }

    /// <summary>
    /// A layered chest outfit's arm splay (row FX-5; audit S3-034; widened by row FX-6, NOTES N-S2-61, the owner's
    /// "outline can be bulkier... be tasteful about it"): the LARGER of its own <c>armSplayDeg</c> (a heavier chest
    /// stands thicker off the torso, so the arms rest further out: the shipped rows write the legacy kit's 6 light, 8.5
    /// padded and 12.5 heavy) and the splay that clears its widest hanging piece at the hand (<see cref="ClearingSplayDeg"/>),
    /// bounded by the data ceiling (<see cref="LayeringRow.ArmSplayCeilingDeg"/>, the plan's own 16 degrees: "never an
    /// A-pose"). WHY NEVER 0: PlayerLook takes a chest's splay as written (a 0 is not null), so the old <c>?? 0</c>
    /// pinned every layered chest's arms at 0 degrees, closer to the torso than no chest at all, with the hands inside
    /// the reach of the fauld, the tassets and the skirt. An outfit with no splay (a row the shipped files never ship:
    /// ChestArmSplayTests pins every shipped chest) is said here, naming it, and its arms stand at the unclad figure's
    /// splay (<see cref="PlayerLook.DefaultSplayDeg"/>), the one value that is never a pose the chest chose: a named
    /// default (fix guideline G4), never a silent one. WHERE THE CEILING BINDS (the clearing angle itself is over it): the
    /// arms stand at the ceiling and a notice names the outfit, so a residual crossing is said, never hidden (G4); the
    /// hang's own narrowing at the hand's height is a further row (request, row FX-6).
    /// </summary>
    private static float ChestSplay(OutfitRow? row, string outfitId, IReadOnlyList<LayerInstance> layers, GearLayersConfig cfg, List<string> notices)
    {
        float weight;
        if (row?.ArmSplayDeg is { } s) weight = (float)s;
        else
        {
            notices.Add(string.Create(CultureInfo.InvariantCulture,
                $"[layers] chestplate.{outfitId}: no armSplayDeg, so the arms stand at the unclad splay {PlayerLook.DefaultSplayDeg:0.###}, not by the chest's weight (row FX-5, G4)"));
            weight = PlayerLook.DefaultSplayDeg;
        }
        var ceiling = (float)cfg.Layering.ArmSplayCeilingDeg;
        var margin = (float)cfg.Layering.ArmSplayClearMarginDeg;
        if (ClearingSplayDeg(layers, cfg) is not { } clear) return weight;
        var wanted = clear + margin;
        if (wanted <= weight) return weight;
        if (wanted > ceiling)
            notices.Add(string.Create(CultureInfo.InvariantCulture,
                $"[layers] chestplate.{outfitId}: the splay that clears its widest hanging piece ({wanted:0.###}) is over the {ceiling:0.###} ceiling (row FX-6, G4); the arms stand at the ceiling and the piece may still cross at the hand"));
        return Math.Min(wanted, ceiling);
    }

    /// <summary>
    /// Row FX-6: the splay at which the arm's own fist (<see cref="EnvelopeEstimate.Hand"/>'s model, the generic body
    /// every other data-level splay lint reads, <see cref="EnvelopeBody.Revision2"/>, never a per-race mesh) clears the
    /// farthest reach of the outfit's widest hanging piece (<see cref="EnvelopeEstimate.Panel"/>'s model, the same one the
    /// legacy kit's own tasset-hem width gate reads), at the side nearest the hand's own azimuth (90 degrees from the
    /// front, the body's lateral side, where the arm hangs at rest). Null when the outfit hangs nothing, or every hanging
    /// piece already clears at splay 0. A hanging piece's own geometry is read at the side nearest 90 among its <c>sides</c>
    /// (the one the panel and the hand's lateral reach are both measured against); a piece whose reach cannot be cleared
    /// by any splay up to 90 degrees (an asin argument over 1) is read as needing 90, so the ceiling always binds it and
    /// the caller's notice fires, never a silent NaN.
    /// </summary>
    private static float? ClearingSplayDeg(IReadOnlyList<LayerInstance> layers, GearLayersConfig cfg)
    {
        var body = EnvelopeBody.Revision2;
        var torsoR = cfg.Bulk?.HostRadius.GetValueOrDefault("torso", 0.0852) ?? 0.0852;
        float? worst = null;
        foreach (var inst in layers)
        {
            if (inst.Kind != "hang") continue;
            foreach (var mirrorOf in MirroredSides(inst.Params))
            {
                var standoff = ParamByAngle(inst.Params, "standoff", mirrorOf) ?? 0;
                var thick = ParamByAngle(inst.Params, "thick", mirrorOf) ?? 0;
                var length = ParamByAngle(inst.Params, "length", mirrorOf) ?? 0;
                var flareDeg = ParamByAngle(inst.Params, "flare", mirrorOf) ?? 0;
                var halfWidth = (ParamByAngle(inst.Params, "width", mirrorOf) ?? 0) / 2;
                var reach = EnvelopeEstimate.Panel(body, 1.0, 0.0, torsoR, 0.0, standoff, thick, length, flareDeg, halfWidth, mirrorOf);
                var rEnd = body.HandLateralR;
                var reachAtZero = Math.Sqrt(body.HandForward * body.HandForward + body.ShoulderZ * body.ShoulderZ) + rEnd;
                if (reach <= reachAtZero) continue;
                var z = Math.Sqrt((reach - rEnd) * (reach - rEnd) - body.HandForward * body.HandForward);
                var sinTheta = Math.Clamp((z - body.ShoulderZ) / body.HandDrop, 0, 1);
                var deg = (float)(Math.Asin(sinTheta) * 180.0 / Math.PI);
                if (worst is null || deg > worst) worst = deg;
            }
        }
        return worst;
    }

    /// <summary>A hang's <c>sides</c> entries, each mirrored to its 0-180 reading (<see cref="ClearingSplayDeg"/>'s own
    /// convention: 0 front, 90 the body's lateral side, 180 back), deduplicated. EVERY side is read, not only the one
    /// nearest the hand's own azimuth: a panel's widest reach may sit at a diagonal side (the light skirt's own
    /// standoff outlier at 45, request FX-5-3), and the hand's exact rest azimuth is the rig's own, not this estimate's
    /// to assume. Empty for a hang with no <c>sides</c> array (G4 already refuses that at build, the builder's own
    /// notice; this reader never throws on it).</summary>
    private static IEnumerable<double> MirroredSides(JsonObject p)
    {
        if (p["sides"] is not JsonArray arr) yield break;
        var seen = new HashSet<double>();
        foreach (var n in arr)
            if (n is JsonValue v && v.TryGetValue<double>(out var side))
            {
                var m = side > 180 ? 360 - side : side;
                if (seen.Add(m)) yield return m;
            }
    }

    /// <summary>A hang param's value at an angle (<c>FormBuilder.ByAngle</c>'s own rule, re-read here in Core: a scalar
    /// as written, or a map of angle to value, linearly interpolated, clamped at its ends): kept in Core, never a
    /// dependency on the Godot-side builder, so <see cref="ClearingSplayDeg"/> stays a pure function of the resolved
    /// instance params <see cref="GearLayers.Compose"/> already carries.</summary>
    private static double? ParamByAngle(JsonObject p, string key, double angle)
    {
        if (!p.TryGetPropertyValue(key, out var n) || n is null) return null;
        if (n is JsonValue sv && sv.TryGetValue<double>(out var scalar)) return scalar;
        if (n is not JsonObject o) return null;
        var keys = new List<(double A, double V)>();
        foreach (var (k, vn) in o)
            if (double.TryParse(k, NumberStyles.Float, CultureInfo.InvariantCulture, out var a) && vn is JsonValue vv && vv.TryGetValue<double>(out var v))
                keys.Add((a, v));
        keys.Sort((x, y) => x.A.CompareTo(y.A));
        if (keys.Count == 0) return null;
        if (angle <= keys[0].A) return keys[0].V;
        for (var i = 1; i < keys.Count; i++)
            if (angle <= keys[i].A)
                return keys[i - 1].V + (keys[i].V - keys[i - 1].V) * (angle - keys[i - 1].A) / Math.Max(1e-9, keys[i].A - keys[i - 1].A);
        return keys[^1].V;
    }

    /// <summary>
    /// The item a villager's preset slot stands for when it is composed as a layered outfit (spec 3.5, 4.8): D66's preview
    /// id <c>preview:&lt;slot&gt;:&lt;family&gt;:&lt;step&gt;:&lt;material&gt;</c>, so the composer reads its weight from
    /// the family (a preset has no armor tag) and no itemId token can choose a tag row (a preset has no item to speak).
    /// </summary>
    internal static EquipmentItem PresetItem(string equipSlot, string family, int step, string material)
        => new()
        {
            ItemId = string.Create(CultureInfo.InvariantCulture, $"preview:{equipSlot}:{family}:{step}:{material}"),
            Name = family, Tier = step, Rarity = "", Slot = equipSlot,
        };

    /// <summary>
    /// The base material of a slot's family (review 2, RV4R2-22): what the revision-3 kit family's <c>baseMaterial</c>
    /// says, or, on the layered path (<see cref="GearPathMode.Layered"/> with the layered config loaded), the outfit's of
    /// that id when the gear-outfits files have one; null when neither knows the family. ONE lookup for PlayerLook's slot
    /// materials and the armor loadout's preview material. PlayerLook passes its context, so AR8's cut-over moves it by
    /// changing this function alone; the armor loadout (CombatWorld.Armor) calls the kit-only overload AFTER refusing a
    /// family the kit lacks, so at the cut-over it must also pass the layered catalog and drop that kit-family gate
    /// (recorded for AR8 in AR1b's appendix). Byte-equal on the legacy kit: there it is exactly
    /// <c>kit.Families[slot][family].BaseMaterial</c>.
    /// </summary>
    public static string? BaseMaterialOf(string equipSlot, string family, LookContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return BaseMaterialOf(equipSlot, family, ctx.Kit, ctx.GearPath == GearPathMode.Layered ? ctx.Layers : null);
    }

    /// <summary><see cref="BaseMaterialOf(string, string, LookContext)"/> for a caller that holds the configs and no look
    /// context (the armor loadout, which runs before any context exists): the kit, and the layered config only when the
    /// caller runs the layered path.</summary>
    public static string? BaseMaterialOf(string equipSlot, string family, KitCatalog? kit, IGearLayers? layered = null)
    {
        if (layered is GearLayersCatalog c && c.Config.Outfits.TryGetValue(equipSlot, out var bySlot) && bySlot.TryGetValue(family, out var o))
            return o.BaseMaterial;
        return kit is not null && kit.Families.TryGetValue(equipSlot, out var fams) && fams.TryGetValue(family, out var f) ? f.BaseMaterial : null;
    }

    /// <summary>
    /// The item's material (D56 as F7 replaces it, PLAN_DELTA rev 3 section 3: "the recipe inputs ... the colour roles";
    /// "never read an item id for a look"): a preview's own material (D66: a preview id IS its loadout's statement of
    /// family, tier and material, never an item); else the recipe route, the look context's material hints, which hold
    /// each recipe output's main colour (the top input of the field role, else of the palette's fieldFallback, by
    /// RecipeMaterials); else the item has no recipe (or none whose inputs take a colour role), and it is drawn in its
    /// tier's default material with ONE notice.
    /// The id-keyed override map and the itemId's first token are gone: a look never reads a material out of an id (a
    /// grep test in RecipeMaterialsTests holds it), so composite_longbow is its planks and fire_crystal_staff its
    /// mithril because their recipes say so. An invented item would colour by what it was made of once its recipe reaches
    /// the context's hints; today the game's context is built at load and never sees an injected invention, so an
    /// invention takes this tier default (request F7-2). The tier default is read from the palette as the build embedded
    /// it (RecipeMaterialsConfig.BuiltIn: Game1.Core.csproj embeds the file itself, so this is the file as built; RecipeMaterialsTests.TheBlockReadsStrictly holds the two equal) because
    /// the look context carries no recipe-materials block of its own yet (request F7-1); a tierDefaults edited after the
    /// build reaches RecipeMaterials.For, which reads the loaded file, but not this route until the context carries the
    /// block. A word that is not a palette key is "unknown" (marked, D21) with a notice.
    /// </summary>
    public static string MaterialOf(EquipmentItem item, LookContext ctx, ICollection<string>? notices = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        var id = item.ItemId;
        if (TryPreview(id, out _, out _, out _, out var pm)) return PaletteKey(pm, id, ctx, notices);
        // The recipe join: a recipe's outputId is the item's id, the content's only link from an item to what it is
        // made of. The hint is keyed by that join, never by a row written for one item.
        if (ctx.MaterialHints.TryGetValue(id, out var hint)) return PaletteKey(hint, id, ctx, notices);
        var (step, fallback, swatch) = RecipeMaterials.TierDefault(RecipeMaterialsConfig.BuiltIn, ctx.Palette, item.Tier);
        notices?.Add($"[looks] {id} has no recipe (or none of its inputs takes a colour role); drawn in its tier " +
                     $"{step.ToString(CultureInfo.InvariantCulture)} default material '{fallback}'");
        return PaletteKey(swatch, id, ctx, notices);
    }

    /// <summary>
    /// D66's preview id, "preview:&lt;slot&gt;:&lt;family&gt;:&lt;tier&gt;:&lt;material&gt;", taken apart. False for any other id,
    /// and for a preview id that does not have exactly those five fields with a whole tier (it is then an ordinary
    /// item whose id no route names, so it draws the marked placeholder, never a guess).
    /// </summary>
    public static bool TryPreview(string itemId, out string slot, out string family, out int tier, out string material)
    {
        slot = family = material = "";
        tier = 0;
        if (itemId is null || !itemId.StartsWith("preview:", StringComparison.Ordinal)) return false;
        var f = itemId.Split(':');
        if (f.Length != 5 || !int.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out tier)) return false;
        (slot, family, material) = (f[1], f[2], f[4]);
        return true;
    }

    /// <summary>
    /// Section 4.2 step 6, the ONE expansion of a family into pieces, shared by GearLook and NpcLook: the kit's
    /// steps, replacements and variant (KitCatalog.PiecesFor), each piece's material being its fixed material when
    /// it has one, else the item's material on a trim or hum surface, else the family's base material (the item's
    /// when the base is "item"). Material never changes a piece's id or shape (D18): it is only the colour key.
    /// </summary>
    internal static List<LookPiece> Expand(KitFamily family, int step, int variant, string itemMaterial, string equipSlot,
                                           LookContext ctx, List<string> notices)
    {
        var pieces = new List<LookPiece>();
        foreach (var id in ctx.Kit.PiecesFor(family, step, variant))
        {
            if (!ctx.Kit.Pieces.TryGetValue(id, out var kp))
            {
                notices.Add($"[looks] {equipSlot} family '{family.Name}' names piece '{id}', which humanoid-kit.json does not define");
                continue;
            }
            if (kp.InvalidReason is not null)
                notices.Add($"[looks] piece '{id}' is invalid ({kp.InvalidReason}); it draws the marked placeholder");
            var material = kp.Material
                           ?? (kp.Surface is "trim" or "hum" ? itemMaterial
                               : family.BaseMaterial == "item" ? itemMaterial : family.BaseMaterial);
            pieces.Add(new LookPiece(id, material, kp.Layer, kp.Slot, kp.Surface, equipSlot, ""));
        }
        return pieces;
    }

    /// <summary>The fit of a race other than Planoman, or null (Planoman wears every family as built, spec 3.1.12).
    /// A race the kit does not hold, or refused, is one notice and no fit: the look functions resolve the race before
    /// they get here, so only a direct caller with a stray word reaches the notice.</summary>
    internal static KitRaceFit? FitOf(string race, LookContext ctx, List<string> notices)
    {
        if (race == KitCatalog.Planoman) return null;
        if (LookRace.Block(ctx.Kit, race) is { } r) return r.Fit;
        notices.Add($"[looks] race '{race}' is not a loaded race of humanoid-kit.json; its gear is drawn as built");
        return null;
    }

    /// <summary>
    /// Spec 3.1.12 fit.family, the ONE reading shared by GearLook and NpcLook: when the race's map names
    /// "&lt;slot&gt;.&lt;family&gt;", the target family (same slot; possibly a race-only family, which only that
    /// race may wear) is drawn instead, at the same step, with the same variant index taken modulo the target's
    /// variant count at that step (-1 stays -1: "no variant" maps to no variant; a target with none at that step is
    /// -1). Not mapped: the family and variant unchanged. A target that is missing, invalid, of another slot or
    /// owned by another race is one notice and null (the caller draws the marked placeholder, D21); the race lints
    /// refuse such a kit, so this is a guard, never a path a shipped kit takes.
    /// </summary>
    internal static (KitFamily Family, int Variant)? MapFamily(KitRaceFit fit, string equipSlot, KitFamily family, int step,
                                                               int variant, string race, LookContext ctx, List<string> notices,
                                                               string who)
    {
        if (!fit.Family.TryGetValue($"{equipSlot}.{family.Name}", out var to)) return (family, variant);
        var target = KitLints.FamilyOf(ctx.Kit, to);
        if (target is null || target.InvalidReason is not null || target.EquipSlot != equipSlot
            || target.Races.Count > 0 && !target.Races.Contains(race, StringComparer.Ordinal))
        {
            notices.Add($"[looks] {who}: race '{race}' draws {equipSlot}.{family.Name} as '{to}', which is not a {equipSlot} family it may wear; drawn as the placeholder");
            return null;
        }
        var count = target.VariantsAt(step).Count;
        return (target, variant < 0 || count == 0 ? -1 : variant % count);
    }

    /// <summary>Spec 4.2 step 2's choice within a weight: the subtype's named family when it is in the list, else
    /// the only member, else the member the hash of <paramref name="hashKey"/> picks.</summary>
    internal static string FamilyOf(IReadOnlyList<string> list, string? named, string hashKey)
    {
        if (named is not null && list.Contains(named)) return named;
        if (list.Count == 1) return list[0];
        return list[LookHash.Pick(hashKey, list.Count)];
    }

    /// <summary>Spec 4.2 step 3: a whole tier 1..4 is its step; anything else is clamp(floor(tier), 1, 4) plus a
    /// notice (a fractional or out-of-range tier is drawn at the nearest real step, never scaled, D17).</summary>
    internal static int StepOf(double tier, string itemId, List<string> notices)
    {
        if (double.IsFinite(tier) && tier == Math.Floor(tier) && tier >= 1 && tier <= 4) return (int)tier;
        var step = double.IsFinite(tier) ? (int)Math.Clamp(Math.Floor(tier), 1, 4) : 1;
        notices.Add($"[looks] {itemId} has tier {tier.ToString(CultureInfo.InvariantCulture)}, not a whole tier 1..4; drawn at step {step}");
        return step;
    }

    /// <summary>
    /// The per-item flair of D51, anchored at <paramref name="anchor"/>: a glyph per enchantment (its effect type's
    /// DecorGlyphs silhouette, the miss glyph plus a notice for a type with no row; its level as notches, the
    /// integer after the enchantment id's last "_", else 1), at most glyphCaps.perItem; then the grade glint when
    /// the rung reaches glint.minRung, its Level the equipment slot's glint code (0 for a slot with none).
    /// </summary>
    internal static List<FlairItem> ItemFlair(EquipmentItem item, string equipSlot, string anchor, LookContext ctx, List<string> notices)
    {
        var flair = new List<FlairItem>();
        foreach (var ench in item.Enchantments.Take(Math.Max(0, ctx.Gear.GlyphCaps.PerItem)))
        {
            var effect = ench.TryGetPropertyValue("effect", out var en) && en is JsonObject eo ? eo : null;
            var type = Str(effect, "type");
            var id = Str(ench, "enchantment_id");
            if (!ctx.Gear.Glyphs.TryGetValue(type, out var glyph))
            {
                glyph = ctx.Gear.GlyphMiss;
                notices.Add($"[looks] {item.ItemId}: enchantment '{id}' has effect type '{type}', which has no glyph; drawn as the miss glyph {glyph}");
            }
            flair.Add(new FlairItem(anchor, "glyph", glyph, LevelOf(id)));
        }
        var (rung, _) = GradeRung.For(item, ctx.Gear, notices);
        if (rung >= ctx.Gear.Glint.MinRung)
            flair.Add(new FlairItem(anchor, "glint", rung.ToString(CultureInfo.InvariantCulture),
                                    ctx.Gear.SlotCodes.TryGetValue(equipSlot, out var code) ? code : 0));
        return flair;
    }

    /// <summary>A glyph's notches: the integer after the enchantment id's last "_" when it is all digits, else 1.</summary>
    internal static int LevelOf(string enchantmentId)
    {
        var cut = enchantmentId.LastIndexOf('_');
        if (cut < 0 || cut == enchantmentId.Length - 1) return 1;
        var tail = enchantmentId[(cut + 1)..];
        return tail.All(char.IsAsciiDigit) && int.TryParse(tail, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 1;
    }

    /// <summary>
    /// Row IT6 (PLAN review4 4; PLAN_DELTA 2-3): on the layered path, an accessory whose subtype names a jewellery
    /// family (gear-layers.json <c>props.accessory.&lt;subtype&gt;</c>: ring, amulet, bracelet) draws that family's
    /// ribbon band (and, where the family carries one, its setting gem) through <see cref="GearLayers.ComposeWorn"/>,
    /// the one builder of props and straps (NpcLook.LayeredWorn's pattern, D21: never half a prop, so a family that
    /// fails to compose falls through to the revision-3 kit piece below, one notice naming it). Legacy, or a subtype
    /// the props map does not name, is the kit piece untouched, so every legacy accessory stays byte-equal.
    /// </summary>
    private static GearLookResult Accessory(EquipmentItem item, string race, LookContext ctx, List<string> notices)
    {
        var material = MaterialOf(item, ctx, notices);
        if (ctx.GearPath == GearPathMode.Layered && ctx.Layers is GearLayersCatalog layers
            && layers.Config.Props.TryGetValue("accessory." + item.Subtype, out var archetypeId))
        {
            var tier = StepOf(item.Tier, item.ItemId, notices);
            var instance = GearLayers.ComposeWorn(archetypeId, "prop", material, tier, race, null, ctx);
            if (instance.Kind != GearLayers.PlaceholderKind)
            {
                var outfit = new LayeredOutfit("accessory", item.Subtype, "", tier, -1, material, race,
                                               new[] { instance }, "", Array.Empty<string>());
                outfit = outfit with { StructureKey = ArmorSentence.Key(outfit) };
                var jewel = new LookPiece(instance.PieceId, instance.Material, instance.Ord,
                                          instance.Params["slot"] is JsonValue sv && sv.TryGetValue<string>(out var vs) ? vs : "WRIST",
                                          instance.Surface, "accessory", "")
                {
                    Tier = instance.Tier, Stratum = instance.Stratum, Ply = instance.Ply, Source = new LayerSource(outfit, instance, null),
                };
                var jflair = new List<FlairItem>();
                if (ctx.IsPlayer)
                {
                    var jrow = ctx.Rows.Resolve(item.Tags);
                    if (!jrow.IsMiss && jrow.Rank >= ctx.Gear.Hum.MinRank) jflair.Add(new FlairItem("accessory", "hum", jrow.Key, 0));
                    jflair.AddRange(ItemFlair(item, "accessory", "accessory", ctx, notices));
                }
                return new GearLookResult(new[] { jewel }, archetypeId, "", 0, -1, material, 0f, jflair, notices)
                {
                    Layered = true,
                    StructureKey = outfit.StructureKey,
                };
            }
            notices.Add($"[looks] {item.ItemId}: accessory subtype '{item.Subtype}' maps to '{archetypeId}', which does not compose as a weightless worn asset; drawn as the kit piece");
        }

        LookPiece piece;
        if (ctx.Gear.AccessorySubtypes.TryGetValue(item.Subtype, out var pieceId) && ctx.Kit.Pieces.TryGetValue(pieceId, out var kp))
            piece = new LookPiece(pieceId, kp.Material ?? material, kp.Layer, kp.Slot, kp.Surface, "accessory", "");
        else
        {
            notices.Add($"[looks] {item.ItemId}: accessory subtype '{item.Subtype}' has no piece; drawn as the placeholder");
            piece = PlaceholderPiece("accessory");
        }

        var flair = new List<FlairItem>();
        if (ctx.IsPlayer)
        {
            var row = ctx.Rows.Resolve(item.Tags);
            if (!row.IsMiss && row.Rank >= ctx.Gear.Hum.MinRank) flair.Add(new FlairItem("accessory", "hum", row.Key, 0));
            flair.AddRange(ItemFlair(item, "accessory", "accessory", ctx, notices));
        }
        return new GearLookResult(new[] { piece }, "", "", 0, -1, material, 0f, flair, notices);
    }

    private static GearLookResult Empty(List<string> notices)
        => new(Array.Empty<LookPiece>(), "", "", 0, -1, "", 0f, Array.Empty<FlairItem>(), notices);

    private static GearLookResult Placeholder(string equipSlot, string weight, List<string> notices)
        => new(new[] { PlaceholderPiece(equipSlot) }, "placeholder", weight, 0, -1, "unknown", 0f, Array.Empty<FlairItem>(), notices);

    /// <summary>The marked band (spec 5.2): layer 3 like any band, on the slot's default visual slot (WRIST for
    /// the accessory placeholder), in the marked material.</summary>
    internal static LookPiece PlaceholderPiece(string equipSlot)
        => new(PlaceholderId(equipSlot), "unknown", 3,
               equipSlot == "accessory" ? "WRIST" : KitCatalog.DefaultSlot.TryGetValue(equipSlot, out var s) ? s : "TORSO",
               "body", equipSlot, "");

    private static bool TryFamily(LookContext ctx, string equipSlot, string name, out KitFamily? family)
    {
        family = ctx.Kit.Families.TryGetValue(equipSlot, out var fams) && fams.TryGetValue(name, out var f) && f.InvalidReason is null ? f : null;
        return family is not null;
    }

    private static string PaletteKey(string material, string itemId, LookContext ctx, ICollection<string>? notices)
    {
        if (ctx.Palette.Materials.ContainsKey(material)) return material;
        notices?.Add($"[looks] {itemId}: material '{material}' is not a material-palette.json key; drawn as 'unknown'");
        return "unknown";
    }

    private static string Str(JsonObject? o, string key)
        => o is not null && o.TryGetPropertyValue(key, out var n) && n is JsonValue v && v.GetValueKind() == JsonValueKind.String
            ? v.GetValue<string>() : "";
}
