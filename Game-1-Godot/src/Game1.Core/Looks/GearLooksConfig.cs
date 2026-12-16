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

/// <summary>
/// The held half of the item route table (IT2; gear-looks.json <c>routes</c>, whose <c>why</c> states the order
/// WeaponModelLook.Route reads them in). Every key is an item's own word, never an item id: <see cref="ShieldTypes"/> and
/// <see cref="ToolTypes"/> are item types; <see cref="Synonyms"/> a subtype word to a held class (it must agree with the
/// sim's WeaponClass for every word the sim swings, a test); <see cref="ClassTags"/> and <see cref="ToolTags"/> a class
/// word in an item's tags to a held class or tool family, read only for a word the sim leaves unswung.
/// </summary>
public sealed record HeldRoutes(IReadOnlyList<string> ShieldTypes, IReadOnlyList<string> ToolTypes,
                                IReadOnlyDictionary<string, string> Synonyms, IReadOnlyDictionary<string, string> ClassTags,
                                IReadOnlyDictionary<string, string> ToolTags);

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
/// names no item (IT2 retired the eight id-keyed material overrides: an item's material is its recipe's, F7, and
/// its route is its fields', the <c>routes</c> block).
///
/// THE POSTURE (D54, WIS D26). <see cref="BuiltIn"/> IS the shipped file: the build embeds it in this assembly
/// (F0, C3; Game1.Core.csproj) and BuiltIn parses that copy, so a missing or broken file degrades to exactly what
/// the file said when the game was built, and the only observable difference is the ONE warning <see cref="Load"/>
/// returns. A built-in that "improved on" the file would make a machine with a broken content root dress its people
/// differently from one without, with nothing on screen saying so; a hand-typed twin of the file made every new row
/// two edits, and a forgotten C# half turned ten tests red (the C3 probe).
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
    /// <summary>IT2's held route vocabulary (the <c>routes</c> block): item types, subtype synonyms and class words in
    /// tags, each to the held class or family that draws them.</summary>
    public required HeldRoutes Routes { get; init; }
    /// <summary>The section 2.3 surface partition, in file order.</summary>
    public required IReadOnlyList<ChannelRow> Channels { get; init; }

    /// <summary>Unknown keys, missing settings and broken rules found while parsing, one line each, in file
    /// order. Empty for the shipped file and for <see cref="BuiltIn"/>.</summary>
    public IReadOnlyList<string> Notices { get; init; } = Array.Empty<string>();

    // ---- the built-in copy -------------------------------------------------------------------------

    /// <summary>
    /// The shipped gear-looks.json AS THE BUILD EMBEDDED IT (F0, C3), parsed by <see cref="Parse(string)"/>'s own code
    /// on first use. There is no second, hand-typed table: a new row in the file (a tool subtype, a material token, a
    /// glyph) is the built-in's row too after the next build, with no C# edit. LookConfigTests holds "the embedded copy
    /// equals the file", so an assembly built before an edit to the file is red rather than silently degrading to the
    /// older values.
    ///
    /// The channel rows' WHY lives beside them in the file's "_" prose, plus two notes the file does not repeat: "eye",
    /// "shoe", "grip", "haft" and "void" are FIXED colours that carry no fact, so a viewer is never asked to read one;
    /// and the race's two identity surfaces (D103) follow hair - "accent", the race's accent tone, baked as a key and
    /// substituted by the assembler, and "fixed", the race's anatomy colour, baked from the race palette as written -
    /// so PieceBuilderTests.SurfacesBakeTheirSource never sees an albedo row nobody bakes.
    /// </summary>
    public static GearLooksConfig BuiltIn => EmbeddedCopy.Value;

    private static readonly Lazy<GearLooksConfig> EmbeddedCopy =
        new(() => LookConfigFile.ParseEmbedded(FileName, json => Parse(json, null)));

    // ---- loading -----------------------------------------------------------------------------------

    /// <summary>
    /// Loads &lt;contentRoot&gt;/Definitions.JSON/gear-looks.json. Never throws on the file read at RUN time and never
    /// returns null: a missing root, a missing file or one that will not parse gives <see cref="BuiltIn"/> (the very
    /// instance) plus one warning; otherwise the parsed file, no warning, and its notices. The file the BUILD embeds is
    /// the exception (F0, request MG-S2.F0-1): it has no built-in beneath it, so a setting missing from it throws on
    /// first use of BuiltIn, and LookConfigTests ("defaults equal the file", "zero notices") turn red before such a
    /// build ships. A JSON edit reaches the game at once; the embedded fallback follows on the next build.
    /// </summary>
    public static (GearLooksConfig Config, string? Warning, IReadOnlyList<string> Notices) Load(string? contentRoot)
        => LookConfigFile.Load(contentRoot, FileName, "gear looks", () => BuiltIn, Parse, c => c.Notices);

    /// <summary>Strict on types: throws FormatException naming the key path. Everything else is a notice on
    /// the result.</summary>
    public static GearLooksConfig Parse(string json) => Parse(json, () => BuiltIn);

    /// <summary>The one parser of the file and of its embedded copy. <paramref name="builtIn"/> is asked for only
    /// when a setting is missing; it is null while the embedded copy itself is parsed (<see cref="BuiltIn"/>), and
    /// the reader is then COMPLETE: a missing setting throws, because there is nothing beneath that copy to
    /// fall back to.</summary>
    private static GearLooksConfig Parse(string json, Func<GearLooksConfig>? builtIn)
    {
        var r = new LookConfigReader(FileName, complete: builtIn is null);
        var root = r.Root(json);
        GearLooksConfig d() => builtIn!();
        r.OnlyKnown(root, "", "slotMap", "slotCodes", "weightTags", "subtypeWeight", "familyFor", "subtypeFamily",
                    "previewDefaults", "materialTokens", "recipeInputMaterial", "rarityAliases",
                    "rungs", "glint", "flairTiming", "glyphs", "glyphMiss", "glyphCaps", "notch", "hum",
                    "accessorySubtypes", "shieldSubtypes", "toolSubtypes", "routes", "channels");

        var slotMap = r.Field(root, "slotMap", "", () => d().SlotMap, r.StrMap);
        var slotCodes = r.Field(root, "slotCodes", "", () => d().SlotCodes, r.IntMap);
        var weightTags = r.Field(root, "weightTags", "", () => d().WeightTags, r.StrList);
        var subtypeWeight = r.Field(root, "subtypeWeight", "", () => d().SubtypeWeight, r.StrMap);
        var familyFor = r.Field(root, "familyFor", "", () => d().FamilyFor, (n, p) => r.Map(n, p, (m, mp) => r.Map(m, mp, r.StrList)));
        var subtypeFamily = r.Field(root, "subtypeFamily", "", () => d().SubtypeFamily, r.StrMap);
        var preview = r.Field(root, "previewDefaults", "", () => d().PreviewDefaults, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "tier", "itemMaterial");
            return new PreviewDefaults(r.Field(o, "tier", p, () => d().PreviewDefaults.Tier, r.Int),
                                       r.Field(o, "itemMaterial", p, () => d().PreviewDefaults.ItemMaterial, r.Str));
        });
        var tokens = r.Field(root, "materialTokens", "", () => d().MaterialTokens, r.StrMap);
        var recipeInput = r.Field(root, "recipeInputMaterial", "", () => d().RecipeInputMaterial, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "ids", "suffixes");
            return new RecipeInputMaterial(r.Field(o, "ids", p, () => d().RecipeInputMaterial.Ids, r.StrMap),
                                           r.Field(o, "suffixes", p, () => d().RecipeInputMaterial.Suffixes, r.StrList));
        });
        var aliases = r.Field(root, "rarityAliases", "", () => d().RarityAliases, r.StrMap);
        var rungs = r.Field(root, "rungs", "", () => d().Rungs, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "rarity", "quality", "qualityBands");
            return new GradeRungs(
                r.Field(o, "rarity", p, () => d().Rungs.Rarity, r.IntMap),
                r.Field(o, "quality", p, () => d().Rungs.Quality, r.IntMap),
                r.Field(o, "qualityBands", p, () => d().Rungs.QualityBands, (bn, bp) => r.List(bn, bp, (e, ep) =>
                {
                    var pair = r.IntList(e, ep);
                    if (pair.Count != 2) throw r.Bad(ep, "a [points, rung] pair", e);
                    return new QualityBand(pair[0], pair[1]);
                })));
        });
        var glint = r.Field(root, "glint", "", () => d().Glint, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "minRung", "echoRung");
            return new GlintRule(r.Field(o, "minRung", p, () => d().Glint.MinRung, r.Int),
                                 r.Field(o, "echoRung", p, () => d().Glint.EchoRung, r.Int));
        });
        var timing = r.Field(root, "flairTiming", "", () => d().FlairTiming, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "glintPeriodS", "glintEchoLagS", "glintBandWidth", "humHz", "humMin");
            FlairTiming t() => d().FlairTiming;
            return new FlairTiming(r.Field(o, "glintPeriodS", p, () => t().GlintPeriodS, r.Num),
                                   r.Field(o, "glintEchoLagS", p, () => t().GlintEchoLagS, r.Num),
                                   r.Field(o, "glintBandWidth", p, () => t().GlintBandWidth, r.Num),
                                   r.Field(o, "humHz", p, () => t().HumHz, r.Num),
                                   r.Field(o, "humMin", p, () => t().HumMin, r.Num));
        });
        var glyphs = r.Field(root, "glyphs", "", () => d().Glyphs, r.StrMap);
        var glyphMiss = r.Field(root, "glyphMiss", "", () => d().GlyphMiss, r.Str);
        var caps = r.Field(root, "glyphCaps", "", () => d().GlyphCaps, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "perItem", "armorTotal");
            return new GlyphCaps(r.Field(o, "perItem", p, () => d().GlyphCaps.PerItem, r.Int),
                                 r.Field(o, "armorTotal", p, () => d().GlyphCaps.ArmorTotal, r.Int));
        });
        var notch = r.Field(root, "notch", "", () => d().Notch, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "lengthTiles", "widthTiles");
            return new NotchSize(r.Field(o, "lengthTiles", p, () => d().Notch.LengthTiles, r.Num),
                                 r.Field(o, "widthTiles", p, () => d().Notch.WidthTiles, r.Num));
        });
        var hum = r.Field(root, "hum", "", () => d().Hum, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "minRank");
            return new HumRule(r.Field(o, "minRank", p, () => d().Hum.MinRank, r.Num));
        });
        var accessory = r.Field(root, "accessorySubtypes", "", () => d().AccessorySubtypes, r.StrMap);
        var shield = r.Field(root, "shieldSubtypes", "", () => d().ShieldSubtypes, r.StrMap);
        var tool = r.Field(root, "toolSubtypes", "", () => d().ToolSubtypes, r.StrMap);
        var routes = r.Field(root, "routes", "", () => d().Routes, (n, p) =>
        {
            var o = r.Obj(n, p);
            r.OnlyKnown(o, p, "shieldTypes", "toolTypes", "synonyms", "classTags", "toolTags");
            return new HeldRoutes(r.Field(o, "shieldTypes", p, () => d().Routes.ShieldTypes, r.StrList),
                                  r.Field(o, "toolTypes", p, () => d().Routes.ToolTypes, r.StrList),
                                  r.Field(o, "synonyms", p, () => d().Routes.Synonyms, r.StrMap),
                                  r.Field(o, "classTags", p, () => d().Routes.ClassTags, r.StrMap),
                                  r.Field(o, "toolTags", p, () => d().Routes.ToolTags, r.StrMap));
        });
        var channels = r.Field(root, "channels", "", () => d().Channels, (n, p) => r.List(n, p, (e, ep) =>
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
            MaterialTokens = tokens, RecipeInputMaterial = recipeInput,
            RarityAliases = aliases, Rungs = rungs, Glint = glint, FlairTiming = timing, Glyphs = glyphs,
            GlyphMiss = glyphMiss, GlyphCaps = caps, Notch = notch, Hum = hum, AccessorySubtypes = accessory,
            ShieldSubtypes = shield, ToolSubtypes = tool, Routes = routes, Channels = channels, Notices = r.Notices.ToArray(),
        };
    }
}

/// <summary>
/// The one load posture of the four small people configs (people spec 3.0, D54, WIS D26): read
/// &lt;root&gt;/Definitions.JSON/&lt;file&gt;; on any failure, the built-in (the very instance) and ONE warning.
/// Never throws on the run-time file: these load while the game boots, where an exception would take the world down
/// instead of degrading to defaults that are, by construction, the file's own values (F0: the built-in is the shipped
/// file as the build embedded it, <see cref="Embedded"/>). That embedded copy must itself be complete: parsed with no
/// built-in beneath it, a missing setting there throws (request MG-S2.F0-1), which LookConfigTests catch at build time.
/// </summary>
internal static class LookConfigFile
{
    /// <summary>The manifest name of a file's embedded copy (Game1.Core.csproj's LogicalName, one per file).</summary>
    public static string ResourceName(string fileName) => "Game1.Core.LookConfig." + fileName;

    /// <summary>
    /// The text of &lt;file&gt;'s embedded copy, or null when this assembly carries none. WHY EMBEDDED, NOT A
    /// GENERATED C# MIRROR: the embedded bytes are the file itself, so there is no generator to drift and no second
    /// format to review; the one parser reads both, so the copy can never be parsed differently from the file.
    /// </summary>
    public static string? Embedded(string fileName)
    {
        using var stream = typeof(LookConfigFile).Assembly.GetManifestResourceStream(ResourceName(fileName));
        if (stream is null) return null;
        using var reader = new StreamReader(stream, System.Text.Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// A config's built-in: its embedded copy through <paramref name="parseComplete"/> (the config's own parser with
    /// no built-in beneath it, so a missing setting throws). This is the one place a people config can throw, and
    /// only for a defect of the BUILD - a copy missing from the assembly, or a shipped file that did not load when
    /// the game was built - which LookConfigTests' first assertions catch before any build ships: there is no older
    /// table left to degrade to, and inventing one is exactly the drift F0 removed.
    /// </summary>
    public static T ParseEmbedded<T>(string fileName, Func<string, T> parseComplete)
    {
        var text = Embedded(fileName)
                   ?? throw new InvalidOperationException(
                       $"[looks] {ResourceName(fileName)} is not embedded in Game1.Core: Game1.Core.csproj must embed " +
                       "every people config it falls back to");
        try
        {
            return parseComplete(text);
        }
        catch (FormatException e)
        {
            throw new InvalidOperationException($"[looks] the embedded copy of {fileName} does not load ({e.Message}): " +
                                                "the build shipped a broken file", e);
        }
    }

    public static (T Config, string? Warning, IReadOnlyList<string> Notices) Load<T>(
        string? contentRoot, string fileName, string what, Func<T> builtIn, Func<string, T> parse,
        Func<T, IReadOnlyList<string>> notices) where T : class
    {
        // The built-in is asked for only on the fallback path: a good file never needs it, so a parse of the file
        // never waits on (or fails with) the embedded copy.
        if (contentRoot is null)
            return (builtIn(), $"[looks] no content root: {fileName} could not be located, so the embedded copy of " +
                               $"the shipped {what} file is in use. It is that file as the game was built, so nothing " +
                               "looks different. Check GAME1_CONTENT_ROOT.", Array.Empty<string>());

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
            return (builtIn(), $"[looks] {path} is missing or would not load ({e.GetType().Name}: {e.Message}), so " +
                               $"the embedded copy of the shipped {what} file is in use. It is that file as the game " +
                               "was built, so nothing looks different - but nothing you edit in that file takes " +
                               "effect either.",
                    Array.Empty<string>());
        }
    }
}

/// <summary>
/// The strict reader of the four small people configs: a wrong JSON type throws a FormatException naming the
/// file and key path (a string where a number belongs is a broken file, not a tuning choice); an unknown key,
/// a missing setting (which takes its built-in value; in the embedded copy it throws) and a broken rule are one
/// notice each. One instance per
/// parse, so its notice list is that file's. Keyed tables keep the file's key order, so notices come out in
/// file order and nothing depends on hashing.
/// </summary>
internal sealed class LookConfigReader
{
    private readonly string _file;
    private readonly bool _complete;
    public readonly List<string> Notices = new();

    /// <param name="complete">True while a config's EMBEDDED copy is parsed (F0): that copy is the built-in, so
    /// there is nothing beneath it, and a missing setting throws instead of falling back.</param>
    public LookConfigReader(string file, bool complete = false)
    {
        _file = file;
        _complete = complete;
    }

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
    /// shipped value (the embedded copy), so a deleted line changes nothing but the notice. The built-in is a
    /// function, asked for only here, so the same parser can read the embedded copy before any built-in exists.</summary>
    public T Field<T>(JsonObject o, string key, string path, Func<T> builtIn, Func<JsonNode?, string, T> read)
    {
        var p = Join(path, key);
        if (o.TryGetPropertyValue(key, out var n)) return read(n, p);
        if (_complete)
            throw new FormatException($"{_file} {p}: missing from the embedded copy, which has no built-in beneath it");
        Notices.Add($"{p}: missing, using the built-in value");
        return builtIn();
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
