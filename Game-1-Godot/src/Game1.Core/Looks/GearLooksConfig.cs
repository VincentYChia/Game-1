using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Game1.Core.Data;
using Game1.Core.Vfx;

namespace Game1.Core.Looks;

// gear-looks.json, parsed (people spec 3.2), plus the two small pieces every one of the four small people
// configs shares: the load posture (LookConfigFile) and the strict reader (LookConfigReader). They live in
// this file because it is the first of the four; the other three call them, so a change of posture is made
// once and can never drift between the files.

/// <summary>D66's defaults for an ARMOR_LOADOUT preview item: the tier when none is written, and the
/// material a family whose baseMaterial is "item" takes when none is written.</summary>
public sealed record PreviewDefaults(int Tier, string ItemMaterial);

/// <summary>D56's recipe-input route: a materialId maps through <see cref="Ids"/>, else by stripping the first
/// matching suffix and reading the rest as a materialTokens token.</summary>
public sealed record RecipeInputMaterial(IReadOnlyDictionary<string, string> Ids, IReadOnlyList<string> Suffixes);

/// <summary>One row of rungs.qualityBands: the economy's 0-100 quality score at or above
/// <see cref="Points"/> is <see cref="Rung"/> (D58; the last row whose threshold is met wins).</summary>
public sealed record QualityBand(int Points, int Rung);

/// <summary>D58: rarity words and craft-quality words to the one grade ladder (0-4), and the score bands.
/// <see cref="Rarity"/> carries exactly <see cref="Vfx.Rarity.Words"/>; <see cref="Quality"/> exactly
/// weapon-fx.json grades.quality's words (LookConfigTests.RungWordsAreTheOneVocabulary).</summary>
public sealed record GradeRungs(IReadOnlyDictionary<string, int> Rarity, IReadOnlyDictionary<string, int> Quality,
                                IReadOnlyList<QualityBand> QualityBands);

/// <summary>D4: the edge glint shows from <see cref="MinRung"/>, its echo from <see cref="EchoRung"/>.</summary>
public sealed record GlintRule(int MinRung, int EchoRung);

/// <summary>D53: every flair frequency, read by the shader as uniforms so T25 can lint them (nothing above
/// 3 Hz). Seconds and hertz; <see cref="HumMin"/> is the hum's lowest brightness as a fraction.</summary>
public sealed record FlairTiming(double GlintPeriodS, double GlintEchoLagS, double GlintBandWidth, double HumHz,
                                 double HumMin);

/// <summary>At most <see cref="PerItem"/> glyphs on one item and <see cref="ArmorTotal"/> across all armor.</summary>
public sealed record GlyphCaps(int PerItem, int ArmorTotal);

/// <summary>A level notch: a plain bar, which is no DecorGlyphs.Glyph, so it cannot read as a second
/// enchantment (D51). Tiles.</summary>
public sealed record NotchSize(double LengthTiles, double WidthTiles);

/// <summary>A weapon hums only when its look's winning visual row has rank at least <see cref="MinRank"/>.</summary>
public sealed record HumRule(double MinRank);

/// <summary>
/// One row of the section 2.3 surface partition (the T14 table). <see cref="Facts"/> is empty for a fixed
/// colour that carries no fact; <see cref="Partner"/> names the row that carries the same fact without hue,
/// as "&lt;surface&gt;.&lt;channel&gt;", or is null; <see cref="Reserved"/> marks a fact that does not exist yet
/// (team), which R2 exempts from the partner rule until it goes live. <see cref="Source"/> is what the code
/// bakes on the surface, which PieceBuilderTests.SurfacesBakeTheirSource ties to the code.
/// </summary>
public sealed record ChannelRow(string Surface, string Channel, IReadOnlyList<string> Facts, string? Partner,
                                string Source, bool Reserved);

/// <summary>
/// gear-looks.json: how an equipped item becomes look entries (people spec 3.2). Read by GearLook,
/// WeaponModelLook, GradeRung and MaterialHints (W0e) and by the armor loadout (W0g); it carries no stat and
/// names no item but the eight material overrides, which are presentation (D56).
///
/// THE POSTURE (D54, WIS D26). <see cref="BuiltIn"/> is IDENTICAL to the shipped file - LookConfigTests holds
/// them field for field - so a missing or broken file degrades to exactly what the file would have said, and
/// the only observable difference is the ONE warning <see cref="Load"/> returns. A built-in that "improved on"
/// the file would make a machine with a broken content root dress its people differently from one without,
/// with nothing on screen saying so.
///
/// STRICT ON TYPES, NOTICES FOR EVERYTHING ELSE. <see cref="Parse"/> throws a FormatException naming the key
/// path when a value has the wrong JSON type, and Load turns that into the built-in plus the warning. An
/// unknown key, a missing setting (which takes its built-in value) and a value that breaks one of the rules
/// below are one notice each, and the shipped file has none (a test). Keys named metadata or why, and any key
/// starting with an underscore, are prose at every level and are never read (section 3.0).
/// </summary>
public sealed class GearLooksConfig
{
    public const string FileName = "gear-looks.json";

    /// <summary>Equipment slot to look slot. An item equipped in a slot not listed draws nothing.</summary>
    public required IReadOnlyDictionary<string, string> SlotMap { get; init; }
    /// <summary>The armor glint's slot code baked into each armor piece's vertices (section 5.5).</summary>
    public required IReadOnlyDictionary<string, int> SlotCodes { get; init; }
    /// <summary>The armor-weight words; the first of an item's Tags that is one of these wins.</summary>
    public required IReadOnlyList<string> WeightTags { get; init; }
    /// <summary>D57's fallback weight by subtype, for an item with no weight tag.</summary>
    public required IReadOnlyDictionary<string, string> SubtypeWeight { get; init; }
    /// <summary>Armor slot, then weight, to the family list; a list of two is chosen by hash (section 4.2).</summary>
    public required IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>> FamilyFor { get; init; }
    /// <summary>A subtype that names its family outright (gambeson padded, hauberk and chainmail mail).</summary>
    public required IReadOnlyDictionary<string, string> SubtypeFamily { get; init; }
    public required PreviewDefaults PreviewDefaults { get; init; }
    /// <summary>D56 step 2: itemId to material, consulted before the itemId's token.</summary>
    public required IReadOnlyDictionary<string, string> MaterialOverrides { get; init; }
    /// <summary>D56 step 3: an itemId's text before its first underscore, to a material.</summary>
    public required IReadOnlyDictionary<string, string> MaterialTokens { get; init; }
    public required RecipeInputMaterial RecipeInputMaterial { get; init; }
    /// <summary>Other rarity spellings to a Rarity.Words word (D58).</summary>
    public required IReadOnlyDictionary<string, string> RarityAliases { get; init; }
    public required GradeRungs Rungs { get; init; }
    public required GlintRule Glint { get; init; }
    public required FlairTiming FlairTiming { get; init; }
    /// <summary>Enchantment effect.type to a DecorGlyphs.Glyph name: one glyph per family, all distinct.</summary>
    public required IReadOnlyDictionary<string, string> Glyphs { get; init; }
    /// <summary>The glyph held back for an unknown effect type, drawn in the MISS hue (D21).</summary>
    public required string GlyphMiss { get; init; }
    public required GlyphCaps GlyphCaps { get; init; }
    public required NotchSize Notch { get; init; }
    public required HumRule Hum { get; init; }
    /// <summary>Subtype to the accessory piece, shield family or tool family; a subtype not listed draws the
    /// marked placeholder (D21).</summary>
    public required IReadOnlyDictionary<string, string> AccessorySubtypes { get; init; }
    public required IReadOnlyDictionary<string, string> ShieldSubtypes { get; init; }
    public required IReadOnlyDictionary<string, string> ToolSubtypes { get; init; }
    /// <summary>The section 2.3 surface partition, in file order.</summary>
    public required IReadOnlyList<ChannelRow> Channels { get; init; }

    /// <summary>Unknown keys, missing settings and broken rules found while parsing, one line each, in file
    /// order. Empty for the shipped file and for <see cref="BuiltIn"/>.</summary>
    public IReadOnlyList<string> Notices { get; init; } = Array.Empty<string>();

    // ---- the built-in copy -------------------------------------------------------------------------

    /// <summary>Identical to the shipped gear-looks.json (LookConfigTests.GearLooksDefaultsEqualTheFile).
    /// Edit both or neither.</summary>
    public static GearLooksConfig BuiltIn { get; } = MakeBuiltIn();

    private static Dictionary<string, string> Map(params (string Key, string Value)[] rows)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (k, v) in rows) d[k] = v;
        return d;
    }

    private static GearLooksConfig MakeBuiltIn()
    {
        IReadOnlyDictionary<string, IReadOnlyList<string>> Weights(string robes, string light, string[] medium, string heavy)
            => new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
            {
                ["robes"] = new[] { robes }, ["light"] = new[] { light }, ["medium"] = medium, ["heavy"] = new[] { heavy },
            };

        return new GearLooksConfig
        {
            SlotMap = Map(("helmet", "helmet"), ("chestplate", "chestplate"), ("leggings", "leggings"),
                          ("boots", "boots"), ("gauntlets", "gauntlets"), ("accessory", "accessory"),
                          ("mainHand", "held.main"), ("offHand", "held.off"), ("axe", "held.tool"),
                          ("pickaxe", "held.tool")),
            SlotCodes = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["helmet"] = 1, ["chestplate"] = 2, ["gauntlets"] = 3, ["leggings"] = 4, ["boots"] = 5, ["accessory"] = 6,
            },
            WeightTags = new[] { "robes", "light", "medium", "heavy" },
            SubtypeWeight = Map(("robe", "robes"), ("hood", "robes"), ("shoes", "robes"), ("tunic", "light"),
                                ("cap", "light"), ("trousers", "light"), ("boots", "light"), ("gloves", "light"),
                                ("gauntlets", "light"), ("bracers", "light"), ("gambeson", "medium"),
                                ("hauberk", "medium"), ("chainmail", "medium"), ("helmet", "medium"),
                                ("leggings", "medium"), ("chestplate", "heavy"), ("breastplate", "heavy"),
                                ("helm", "heavy"), ("greaves", "heavy"), ("sabatons", "heavy")),
            FamilyFor = new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<string>>>(StringComparer.Ordinal)
            {
                // padded and mail are two families with their own signatures, so either still reads as medium.
                ["chestplate"] = Weights("robes", "light", new[] { "padded", "mail" }, "heavy"),
                ["helmet"] = Weights("robes", "light", new[] { "medium" }, "heavy"),
                ["gauntlets"] = Weights("robes", "light", new[] { "medium" }, "heavy"),
                ["leggings"] = Weights("robes", "light", new[] { "medium" }, "heavy"),
                ["boots"] = Weights("robes", "light", new[] { "medium" }, "heavy"),
            },
            SubtypeFamily = Map(("gambeson", "padded"), ("hauberk", "mail"), ("chainmail", "mail")),
            PreviewDefaults = new PreviewDefaults(1, "iron"),
            MaterialOverrides = Map(("composite_longbow", "wood_dark"), ("fire_crystal_staff", "wood_dark"),
                                    ("inferno_blade", "steel"), ("void_piercer", "steel"),
                                    ("frostbite_hammer", "iron"), ("blood_reaver", "steel"),
                                    ("lightning_chain_whip", "leather"), ("reinforced_fishing_rod", "wood_light")),
            MaterialTokens = Map(("copper", "copper"), ("bronze", "bronze"), ("tin", "iron"), ("iron", "iron"),
                                 ("steel", "steel"), ("mithril", "mithril"), ("adamantine", "adamantine"),
                                 ("orichalcum", "bronze"), ("leather", "leather"), ("hide", "hide"),
                                 ("cloth", "cloth"), ("linen", "cloth"), ("wool", "cloth"), ("silk", "cloth"),
                                 ("pine", "wood_light"), ("oak", "wood_light"), ("ash", "wood_light"),
                                 ("birch", "wood_light"), ("maple", "wood_light"), ("bamboo", "bamboo"),
                                 ("ironwood", "wood_dark"), ("ebony", "wood_dark"), ("worldtree", "wood_dark"),
                                 ("bone", "bone"), ("crystal", "crystal")),
            RecipeInputMaterial = new RecipeInputMaterial(
                Map(("wolf_pelt", "leather"), ("beetle_carapace", "chitin"), ("slime_gel", "cloth"), ("dire_fang", "bone")),
                new[] { "_ingot", "_plank", "_scales" }),
            RarityAliases = Map(("mythical", "mythic"), ("unique", "mythic")),
            Rungs = new GradeRungs(
                new Dictionary<string, int>(StringComparer.Ordinal)
                {
                    ["common"] = 0, ["uncommon"] = 1, ["rare"] = 2, ["epic"] = 3, ["legendary"] = 4, ["mythic"] = 4,
                },
                new Dictionary<string, int>(StringComparer.Ordinal)
                {
                    ["Normal"] = 0, ["Fine"] = 1, ["Superior"] = 2, ["Masterwork"] = 3, ["Legendary"] = 4,
                },
                new[] { new QualityBand(0, 0), new QualityBand(25, 1), new QualityBand(50, 2), new QualityBand(75, 3),
                        new QualityBand(90, 4) }),
            Glint = new GlintRule(3, 4),
            FlairTiming = new FlairTiming(2.4, 0.3, 0.10, 0.6, 0.75),
            Glyphs = Map(("damage_multiplier", "Chevron"), ("durability_multiplier", "Plate"),
                         ("damage_over_time", "Teardrop"), ("slow", "Flake"), ("chain_damage", "Zigzag"),
                         ("damage_reduction", "Hoop"), ("reflect_damage", "Shard"),
                         ("gathering_speed_multiplier", "Dash"), ("bonus_yield_chance", "Star"),
                         ("harvest_original_form", "Strand"), ("movement_speed_multiplier", "Comma"),
                         ("health_regeneration", "Petal"), ("weight_multiplier", "Puff"),
                         ("durability_regeneration", "Curl"), ("soulbound", "Orb"), ("knockback", "Fork"),
                         ("lifesteal", "Clot")),
            GlyphMiss = "Tongue",
            GlyphCaps = new GlyphCaps(6, 4),
            Notch = new NotchSize(0.012, 0.003),
            Hum = new HumRule(0.5),
            AccessorySubtypes = Map(("ring", "acc.ring"), ("amulet", "acc.amulet"), ("bracelet", "acc.bracelet")),
            ShieldSubtypes = Map(("buckler", "buckler"), ("shield", "buckler"), ("kite_shield", "kite"),
                                 ("tower_shield", "tower")),
            ToolSubtypes = Map(("pickaxe", "pickaxe"), ("axe", "axe_tool"), ("axe_tool", "axe_tool"),
                               ("sickle", "sickle"), ("fishing_rod", "fishing_rod")),
            // Section 2.3, one row per (surface, channel). "eye", "shoe", "grip", "haft" and "void" are fixed
            // colours: they carry no fact, so a viewer can never be asked to read one. Revision 3: the race joins the
            // facts geometry carries (D99: stature, posture, name feature), and section 2.3's two identity surfaces a
            // race brings (D103) follow hair: "accent", the race's accent tone, which the piece builder bakes as a key
            // and the assembler substitutes, and "fixed", a race's anatomy colour, which the piece builder bakes from
            // the race palette as written. S3 typed them and held them back until S4 baked both (FX-2S ships them), so
            // PieceBuilderTests.SurfacesBakeTheirSource never saw an albedo row nobody bakes.
            Channels = new[]
            {
                Row("skin", "albedo", new[] { "identity" }, null, "skinTone"),
                Row("hair", "albedo", new[] { "identity" }, null, "hairTone"),
                Row("accent", "albedo", new[] { "identity" }, null, "accentTone"),
                Row("fixed", "albedo", new[] { "identity" }, null, "racePalette"),
                Row("eye", "albedo", Array.Empty<string>(), null, "baseRow"),
                Row("under", "albedo", new[] { "role" }, "geometry.shape", "roleTint"),
                Row("shoe", "albedo", Array.Empty<string>(), null, "palette.leather"),
                Row("body", "albedo", new[] { "material" }, null, "familyOrPiece"),
                Row("trim", "albedo", new[] { "material" }, null, "item"),
                Row("hum", "albedo", new[] { "material" }, null, "item"),
                Row("hum", "emissive", new[] { "element" }, "geometry.shape", "weaponLook"),
                Row("grip", "albedo", Array.Empty<string>(), null, "weaponModels"),
                Row("haft", "albedo", Array.Empty<string>(), null, "weaponModels"),
                Row("void", "albedo", Array.Empty<string>(), null, "palette.void"),
                Row("tabard", "albedo", new[] { "faction" }, "emblem.shape", "emblemTable"),
                Row("emblem", "albedo", new[] { "faction" }, "emblem.shape", "emblemTable"),
                Row("emblem", "shape", new[] { "faction" }, null, "emblemTable"),
                Row("glyph", "emissiveShape", new[] { "enchantment" }, null, "gearLooks.glyphs"),
                Row("glint", "emissiveBand", new[] { "grade" }, null, "gradeRung"),
                Row("mark", "rimPresence", new[] { "player" }, null, "player"),
                Row("mark", "rimHue", new[] { "team" }, null, "team", reserved: true),
                Row("nameplate", "text", new[] { "who" }, null, "name"),
                Row("geometry", "shape", new[] { "weight", "class", "tier", "coverage", "role", "build", "identity", "race" },
                    null, "kit"),
                // Revision 4 (section 2.5.1, D121, D142, C1; F2a): the four rows the shared detail library brings. The
                // finish is ONE row on the pseudo-surface "gear" (body, trim, grip and haft, worn and held: the hum is a
                // region of these), because one law writes every one of them - gear-details.json finish x the surface's
                // shading class, lerped by tier - and four rows claiming one law would be four places to disagree. INK
                // is a VALUE channel ("albedoValue", never hue: it is not in ChannelLint.HueChannels, so the material's
                // albedo row stays the only hue a gear surface has) and a normal; the held sign is shape. ChannelLint
                // holds the new laws: ink never emits, flair never darkens, the finish is tier and the glint is grade.
                Row("gear", "finish", new[] { "tier" }, "geometry.shape", "gearDetails.finish"),
                Row("ink", "albedoValue", new[] { "tier" }, "geometry.shape", "gearDetails.inkRoles"),
                Row("ink", "normal", Array.Empty<string>(), null, "gearDetails.patterns"),
                Row("sign", "shape", new[] { "element" }, null, "visualRows.shape"),
            },
        };
    }

    private static ChannelRow Row(string surface, string channel, string[] facts, string? partner, string source,
                                  bool reserved = false)
        => new(surface, channel, facts, partner, source, reserved);

    // ---- loading -----------------------------------------------------------------------------------

    /// <summary>
    /// Loads &lt;contentRoot&gt;/Definitions.JSON/gear-looks.json. Never throws and never returns null: a
    /// missing root, a missing file or one that will not parse gives <see cref="BuiltIn"/> (the very instance)
    /// plus one warning; otherwise the parsed file, no warning, and its notices.
    /// </summary>
    public static (GearLooksConfig Config, string? Warning, IReadOnlyList<string> Notices) Load(string? contentRoot)
        => LookConfigFile.Load(contentRoot, FileName, "gear looks", BuiltIn, Parse, c => c.Notices);

    /// <summary>Strict on types: throws FormatException naming the key path. Everything else is a notice on
    /// the result.</summary>
    public static GearLooksConfig Parse(string json)
    {
        var r = new LookConfigReader(FileName);
        var root = r.Root(json);
        var d = BuiltIn;
        r.OnlyKnown(root, "", "slotMap", "slotCodes", "weightTags", "subtypeWeight", "familyFor", "subtypeFamily",
                    "previewDefaults", "materialOverrides", "materialTokens", "recipeInputMaterial", "rarityAliases",
                    "rungs", "glint", "flairTiming", "glyphs", "glyphMiss", "glyphCaps", "notch", "hum",
                    "accessorySubtypes", "shieldSubtypes", "toolSubtypes", "channels");

        var slotMap = r.Field(root, "slotMap", "", d.SlotMap, r.StrMap);
        var slotCodes = r.Field(root, "slotCodes", "", d.SlotCodes, r.IntMap);
        var weightTags = r.Field(root, "weightTags", "", d.WeightTags, r.StrList);
        var subtypeWeight = r.Field(root, "subtypeWeight", "", d.SubtypeWeight, r.StrMap);
        var familyFor = r.Field(root, "familyFor", "", d.FamilyFor, (n, p) => r.Map(n, p, (m, mp) => r.Map(m, mp, r.StrList)));
        var subtypeFamily = r.Field(root, "subtypeFamily", "", d.SubtypeFamily, r.StrMap);
        var preview = r.Field(root, "previewDefaults", "", d.PreviewDefaults, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "tier", "itemMaterial");
            return new PreviewDefaults(r.Field(o, "tier", p, d.PreviewDefaults.Tier, r.Int),
                                       r.Field(o, "itemMaterial", p, d.PreviewDefaults.ItemMaterial, r.Str));
        });
        var overrides = r.Field(root, "materialOverrides", "", d.MaterialOverrides, r.StrMap);
        var tokens = r.Field(root, "materialTokens", "", d.MaterialTokens, r.StrMap);
        var recipeInput = r.Field(root, "recipeInputMaterial", "", d.RecipeInputMaterial, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "ids", "suffixes");
            return new RecipeInputMaterial(r.Field(o, "ids", p, d.RecipeInputMaterial.Ids, r.StrMap),
                                           r.Field(o, "suffixes", p, d.RecipeInputMaterial.Suffixes, r.StrList));
        });
        var aliases = r.Field(root, "rarityAliases", "", d.RarityAliases, r.StrMap);
        var rungs = r.Field(root, "rungs", "", d.Rungs, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "rarity", "quality", "qualityBands");
            return new GradeRungs(
                r.Field(o, "rarity", p, d.Rungs.Rarity, r.IntMap),
                r.Field(o, "quality", p, d.Rungs.Quality, r.IntMap),
                r.Field(o, "qualityBands", p, d.Rungs.QualityBands, (bn, bp) => r.List(bn, bp, (e, ep) =>
                {
                    var pair = r.IntList(e, ep);
                    if (pair.Count != 2) throw r.Bad(ep, "a [points, rung] pair", e);
                    return new QualityBand(pair[0], pair[1]);
                })));
        });
        var glint = r.Field(root, "glint", "", d.Glint, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "minRung", "echoRung");
            return new GlintRule(r.Field(o, "minRung", p, d.Glint.MinRung, r.Int),
                                 r.Field(o, "echoRung", p, d.Glint.EchoRung, r.Int));
        });
        var timing = r.Field(root, "flairTiming", "", d.FlairTiming, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "glintPeriodS", "glintEchoLagS", "glintBandWidth", "humHz", "humMin");
            var t = d.FlairTiming;
            return new FlairTiming(r.Field(o, "glintPeriodS", p, t.GlintPeriodS, r.Num),
                                   r.Field(o, "glintEchoLagS", p, t.GlintEchoLagS, r.Num),
                                   r.Field(o, "glintBandWidth", p, t.GlintBandWidth, r.Num),
                                   r.Field(o, "humHz", p, t.HumHz, r.Num),
                                   r.Field(o, "humMin", p, t.HumMin, r.Num));
        });
        var glyphs = r.Field(root, "glyphs", "", d.Glyphs, r.StrMap);
        var glyphMiss = r.Field(root, "glyphMiss", "", d.GlyphMiss, r.Str);
        var caps = r.Field(root, "glyphCaps", "", d.GlyphCaps, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "perItem", "armorTotal");
            return new GlyphCaps(r.Field(o, "perItem", p, d.GlyphCaps.PerItem, r.Int),
                                 r.Field(o, "armorTotal", p, d.GlyphCaps.ArmorTotal, r.Int));
        });
        var notch = r.Field(root, "notch", "", d.Notch, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "lengthTiles", "widthTiles");
            return new NotchSize(r.Field(o, "lengthTiles", p, d.Notch.LengthTiles, r.Num),
                                 r.Field(o, "widthTiles", p, d.Notch.WidthTiles, r.Num));
        });
        var hum = r.Field(root, "hum", "", d.Hum, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "minRank");
            return new HumRule(r.Field(o, "minRank", p, d.Hum.MinRank, r.Num));
        });
        var accessory = r.Field(root, "accessorySubtypes", "", d.AccessorySubtypes, r.StrMap);
        var shield = r.Field(root, "shieldSubtypes", "", d.ShieldSubtypes, r.StrMap);
        var tool = r.Field(root, "toolSubtypes", "", d.ToolSubtypes, r.StrMap);
        var channels = r.Field(root, "channels", "", d.Channels, (n, p) => r.List(n, p, (e, ep) =>
        {
            var o = r.Obj(e, ep);
            r.OnlyKnown(o, ep, "surface", "channel", "facts", "partner", "source", "reserved");
            // A channel row is one fact's claim on one surface: half a row cannot be linted, so every field
            // but the optional reserved flag is required, and a missing one is a broken file, not a default.
            return new ChannelRow(r.Str(r.Required(o, "surface", ep), ep + ".surface"),
                                  r.Str(r.Required(o, "channel", ep), ep + ".channel"),
                                  r.StrList(r.Required(o, "facts", ep), ep + ".facts"),
                                  r.NullableStr(r.RequiredKey(o, "partner", ep), ep + ".partner"),
                                  r.Str(r.Required(o, "source", ep), ep + ".source"),
                                  o.TryGetPropertyValue("reserved", out var rs) && r.Bool(rs, ep + ".reserved"));
        }));

        // ---- the rules a value of the right type can still break (one notice each) ----

        // D58: the rarity rungs are THE rarity vocabulary, each rung min(Rank, 4). A word missing here would
        // ladder as an unknown (rung 0 plus a notice per item); an extra word could never be asked for.
        foreach (var word in Rarity.Words.Where(w => !rungs.Rarity.ContainsKey(w)))
            r.Notice($"rungs.rarity.{word}: missing, so an item of this Rarity.Words word ladders as rung 0");
        foreach (var (word, rung) in rungs.Rarity)
        {
            if (!Rarity.Words.Contains(word))
                r.Notice($"rungs.rarity.{word}: not a Rarity.Words word, so no item can ask for it");
            else if (rung != Math.Min(Rarity.Rank(word), 4))
                r.Notice($"rungs.rarity.{word}: rung {rung} is not min(Rarity.Rank, 4) = {Math.Min(Rarity.Rank(word), 4)}");
        }
        // FromQualityPoints takes the LAST band whose threshold is met, so the thresholds must rise from 0 or a
        // later, lower row would overrule a higher one and a score below the first would have no rung at all.
        for (var i = 0; i < rungs.QualityBands.Count; i++)
        {
            var b = rungs.QualityBands[i];
            if (i == 0 ? b.Points != 0 : b.Points <= rungs.QualityBands[i - 1].Points)
                r.Notice($"rungs.qualityBands[{i}]: thresholds must start at 0 and rise ({b.Points})");
        }
        // D51: one glyph per enchantment family, so a glyph must name exactly one family, and the miss glyph
        // must be none of them or a miss would read as a real enchantment.
        foreach (var dup in glyphs.GroupBy(kv => kv.Value, StringComparer.Ordinal).Where(g => g.Count() > 1))
            r.Notice($"glyphs: {dup.Key} is used by {string.Join(", ", dup.Select(kv => kv.Key))}, so they cannot be told apart");
        if (glyphs.Values.Contains(glyphMiss, StringComparer.Ordinal))
            r.Notice($"glyphMiss: {glyphMiss} is also an enchantment's glyph, so a miss would read as that enchantment");
        // The slot code picks which armor piece glints (section 5.5): two slots on one code would glint together.
        foreach (var dup in slotCodes.GroupBy(kv => kv.Value).Where(g => g.Count() > 1))
            r.Notice($"slotCodes: code {dup.Key} is shared by {string.Join(", ", dup.Select(kv => kv.Key))}");
        if (glint.EchoRung < glint.MinRung)
            r.Notice($"glint.echoRung: {glint.EchoRung} is below minRung {glint.MinRung}, so an echo would show with no glint");

        return new GearLooksConfig
        {
            SlotMap = slotMap, SlotCodes = slotCodes, WeightTags = weightTags, SubtypeWeight = subtypeWeight,
            FamilyFor = familyFor, SubtypeFamily = subtypeFamily, PreviewDefaults = preview,
            MaterialOverrides = overrides, MaterialTokens = tokens, RecipeInputMaterial = recipeInput,
            RarityAliases = aliases, Rungs = rungs, Glint = glint, FlairTiming = timing, Glyphs = glyphs,
            GlyphMiss = glyphMiss, GlyphCaps = caps, Notch = notch, Hum = hum, AccessorySubtypes = accessory,
            ShieldSubtypes = shield, ToolSubtypes = tool, Channels = channels, Notices = r.Notices.ToArray(),
        };
    }
}

/// <summary>
/// The one load posture of the four small people configs (people spec 3.0, D54, WIS D26): read
/// &lt;root&gt;/Definitions.JSON/&lt;file&gt;; on any failure, the built-in (the very instance) and ONE warning.
/// Never throws: these load while the game boots, where an exception would take the world down instead of
/// degrading to defaults that are, by test, the file's own values.
/// </summary>
internal static class LookConfigFile
{
    public static (T Config, string? Warning, IReadOnlyList<string> Notices) Load<T>(
        string? contentRoot, string fileName, string what, T builtIn, Func<string, T> parse,
        Func<T, IReadOnlyList<string>> notices) where T : class
    {
        if (contentRoot is null)
            return (builtIn, $"[looks] no content root: {fileName} could not be located, so the built-in {what} " +
                             "defaults are in use. They are identical to the shipped file, so nothing looks " +
                             "different. Check GAME1_CONTENT_ROOT.", Array.Empty<string>());

        var path = Path.Combine(contentRoot, "Definitions.JSON", fileName);
        try
        {
            var cfg = parse(File.ReadAllText(path));
            return (cfg, null, notices(cfg));
        }
        catch (Exception e)
        {
            // The notices of a file that failed are about a file that is not in use, so none are returned:
            // the warning is the whole story.
            return (builtIn, $"[looks] {path} is missing or would not load ({e.GetType().Name}: {e.Message}), so " +
                             $"the built-in {what} defaults are in use. They are identical to the shipped file, so " +
                             "nothing looks different - but nothing you edit in that file takes effect either.",
                    Array.Empty<string>());
        }
    }
}

/// <summary>
/// The strict reader of the four small people configs: a wrong JSON type throws a FormatException naming the
/// file and key path (a string where a number belongs is a broken file, not a tuning choice); an unknown key,
/// a missing setting (which takes its built-in value) and a broken rule are one notice each. One instance per
/// parse, so its notice list is that file's. Keyed tables keep the file's key order, so notices come out in
/// file order and nothing depends on hashing.
/// </summary>
internal sealed class LookConfigReader
{
    private readonly string _file;
    public readonly List<string> Notices = new();

    public LookConfigReader(string file) => _file = file;

    /// <summary>Prose keys, silent at every level (section 3.0): metadata, why, and anything starting with
    /// an underscore. A prose key that warned on every boot would teach everyone to ignore the notice channel,
    /// which is the channel a real typo needs.</summary>
    public static bool IsProse(string key) => key is "metadata" or "why" || key.StartsWith('_');

    public static string Join(string path, string key) => path.Length == 0 ? key : path + "." + key;

    public void Notice(string text) => Notices.Add(text);

    public JsonObject Root(string json)
    {
        JsonNode? parsed;
        try
        {
            parsed = JsonNode.Parse(json);
        }
        catch (JsonException e)
        {
            throw new FormatException($"{_file} (root): not valid JSON: {e.Message}", e);
        }
        return Obj(parsed, "(root)");
    }

    public void OnlyKnown(JsonObject o, string path, params string[] known)
    {
        foreach (var (key, _) in o)
            if (!IsProse(key) && Array.IndexOf(known, key) < 0)
                Notices.Add($"{Join(path, key)}: unknown key, ignored");
    }

    /// <summary>A setting: read when present, else its built-in value and one notice. The built-in is the
    /// shipped value, so a deleted line changes nothing but the notice.</summary>
    public T Field<T>(JsonObject o, string key, string path, T builtIn, Func<JsonNode?, string, T> read)
    {
        var p = Join(path, key);
        if (o.TryGetPropertyValue(key, out var n)) return read(n, p);
        Notices.Add($"{p}: missing, using the built-in value");
        return builtIn;
    }

    /// <summary>A key a row cannot do without (its value may be null): absent throws.</summary>
    public JsonNode? RequiredKey(JsonObject o, string key, string path)
        => o.TryGetPropertyValue(key, out var n)
            ? n
            : throw new FormatException($"{_file} {Join(path, key)}: missing (a row must be complete)");

    /// <summary>A key a row cannot do without, never null.</summary>
    public JsonNode Required(JsonObject o, string key, string path)
        => RequiredKey(o, key, path) ?? throw Bad(Join(path, key), "a value", null);

    /// <summary>The non-prose entries of an object, in file order.</summary>
    public IEnumerable<(string Key, JsonNode? Value)> Entries(JsonObject o)
    {
        foreach (var (k, v) in o)
            if (!IsProse(k)) yield return (k, v);
    }

    public JsonObject Obj(JsonNode? n, string path) => n as JsonObject ?? throw Bad(path, "an object", n);

    public JsonArray Arr(JsonNode? n, string path) => n as JsonArray ?? throw Bad(path, "an array", n);

    public bool Bool(JsonNode? n, string path)
        => n is JsonValue v && v.GetValueKind() is JsonValueKind.True or JsonValueKind.False
            ? v.GetValue<bool>()
            : throw Bad(path, "true or false", n);

    public string Str(JsonNode? n, string path)
        => n is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : throw Bad(path, "a string", n);

    public string? NullableStr(JsonNode? n, string path) => n is null ? null : Str(n, path);

    public double Num(JsonNode? n, string path)
        => n is JsonValue v && v.GetValueKind() == JsonValueKind.Number && J.AsNum(v) is { } d && double.IsFinite(d)
            ? d
            : throw Bad(path, "a number", n);

    public int Int(JsonNode? n, string path)
    {
        var d = Num(n, path);
        if (d != Math.Floor(d) || d < int.MinValue || d > int.MaxValue) throw Bad(path, "a whole number", n);
        return (int)d;
    }

    /// <summary>"#RRGGBB", six hex digits. A malformed colour is a broken file, like a wrong type: there is no
    /// nearest legal colour to clamp it to.</summary>
    public string Hex(JsonNode? n, string path)
    {
        var s = Str(n, path);
        if (s.Length != 7 || s[0] != '#' || !s.Skip(1).All(Uri.IsHexDigit)) throw Bad(path, "a \"#RRGGBB\" colour", n);
        return s;
    }

    public List<T> List<T>(JsonNode? n, string path, Func<JsonNode?, string, T> read)
    {
        var a = Arr(n, path);
        var list = new List<T>(a.Count);
        for (var i = 0; i < a.Count; i++) list.Add(read(a[i], $"{path}[{i}]"));
        return list;
    }

    public IReadOnlyList<string> StrList(JsonNode? n, string path) => List(n, path, Str);

    public IReadOnlyList<int> IntList(JsonNode? n, string path) => List(n, path, Int);

    /// <summary>A keyed table (ordinal keys, file order, prose keys skipped).</summary>
    public IReadOnlyDictionary<string, T> Map<T>(JsonNode? n, string path, Func<JsonNode?, string, T> read)
    {
        var d = new Dictionary<string, T>(StringComparer.Ordinal);
        foreach (var (k, v) in Entries(Obj(n, path))) d[k] = read(v, Join(path, k));
        return d;
    }

    public IReadOnlyDictionary<string, string> StrMap(JsonNode? n, string path) => Map(n, path, Str);

    public IReadOnlyDictionary<string, int> IntMap(JsonNode? n, string path) => Map(n, path, Int);

    public IReadOnlyDictionary<string, double> NumMap(JsonNode? n, string path) => Map(n, path, Num);

    public FormatException Bad(string path, string expected, JsonNode? got)
    {
        var kind = got is null ? "null" : got is JsonObject ? "an object" : got is JsonArray ? "an array"
                 : got.GetValueKind().ToString().ToLowerInvariant();
        return new FormatException($"{_file} {path}: expected {expected}, got {kind}");
    }

    /// <summary>A number formatted for a notice: invariant culture, so a notice reads the same everywhere.</summary>
    public static string F(double v) => v.ToString(CultureInfo.InvariantCulture);
}
