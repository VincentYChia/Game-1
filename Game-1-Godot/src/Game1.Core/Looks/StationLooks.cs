using System.Globalization;
using System.Text.Json.Nodes;
using Game1.Core.Data;

namespace Game1.Core.Looks;

// THE STATION-LOOK TABLE (IT7, PLAN row IT7; PLAN_DELTA rev 3 section 3). The crafting stations were billboards: a box
// core and four icon quads, coloured from a C# dictionary per discipline, sized and collided by 1.1 + 0.12 x tier
// (WorldBootstrap, before IT7). That wrote tier as BULK and as COLLISION, which the method forbids, and it had no
// geometry system to evolve. A station is now a TEMPLATE on the held grammar's placed chassis (weapon-models.json
// chassis.station, weapon-parts-station.json), chosen by its content record's FIELDS through this table, drawn through
// the shared composer and builder, coloured by the colour roles of its recipe's materials, with tier as finish inside a
// footprint that is the template's alone.
//
// WHY A TABLE AND NOT A SWITCH. Every word that picks a template, the frame that stands it in the world, its footprint
// and the starter placements are rows of station-looks.json, so a new station (the loom drill) is rows: a class row
// and its kinds in weapon-parts-station.json, a route word, a footprint and a placement column here. What stays code is
// only the reading order of the fields and the right-hand rule of the frame.
//
// ONE ITEM-ID READ. The recipe join (the look context's material hints, keyed by a recipe's outputId) is the content's
// only link from a station to what it is made of, exactly as GearLook.MaterialOf reads it; no row is keyed on an id,
// no id is split into words, and no tag is added.
//
// DETERMINISM. Every table keeps its file order; a definition is chosen by ordinal id among the records whose fields
// match; nothing reads a clock or an RNG.

/// <summary>A template's footprint in tiles: <see cref="Width"/> along the frame's side axis (the world's X),
/// <see cref="Depth"/> along its front axis (the world's Z), <see cref="Height"/> along its up axis. It is the outline
/// every tier's composition stays inside and the station's collision box; it has no tier input.</summary>
public sealed record StationFootprint(double Width, double Depth, double Height);

/// <summary>
/// The placed frame (station-looks.json <c>frame</c>): which item-frame axis (0 x, 1 y, 2 z) of the composed station is
/// the world's up (<see cref="Up"/>) and which its front, the world's +Z (<see cref="Front"/>); the third, the side, is
/// the world's X with the sign the right-hand rule gives (<see cref="SideSign"/>), so the station is turned, never
/// mirrored. <see cref="GroundClear"/> lifts the plinth off the terrain mesh; <see cref="LabelGap"/> is the label's
/// height above the footprint's top.
/// </summary>
public sealed record StationFrame(string Chassis, int Up, int Front, double GroundClear, double LabelGap)
{
    /// <summary>The item axis that becomes the world's X.</summary>
    public int Side => 3 - Up - Front;

    /// <summary>+1 or -1: the world X the side axis maps to, chosen so the frame's matrix has determinant +1. The
    /// matrix is the permutation (side to X, up to Y, front to Z) with the side column signed; a permutation matrix's
    /// determinant is its parity, so the sign IS the parity.</summary>
    public int SideSign
    {
        get
        {
            var p = new int[3];
            p[Side] = 0;
            p[Up] = 1;
            p[Front] = 2;
            var inversions = 0;
            for (var i = 0; i < 3; i++)
                for (var j = i + 1; j < 3; j++)
                    if (p[i] > p[j]) inversions++;
            return inversions % 2 == 0 ? 1 : -1;
        }
    }

    /// <summary>The world image of item axis <paramref name="itemAxis"/> as (world axis, sign): up is (Y, +1), front
    /// (Z, +1), side (X, <see cref="SideSign"/>). The columns of the world basis, in item-axis order.</summary>
    public (int WorldAxis, int Sign) WorldOf(int itemAxis)
        => itemAxis == Up ? (1, 1) : itemAxis == Front ? (2, 1) : (0, SideSign);
}

/// <summary>One placement column: the station type (the crafting screen's station word, the content record's
/// <c>type</c>) at tile <see cref="X"/>.</summary>
public sealed record StationColumn(string Type, double X);

/// <summary>One placed station: its type and tier at tile (<see cref="X"/>, <see cref="Z"/>).</summary>
public sealed record StationPlacement(string Type, int Tier, double X, double Z);

/// <summary>
/// station-looks.json, parsed STRICTLY: a wrong type, a missing key, an unknown key or a broken rule throws a
/// <see cref="FormatException"/> naming the path, which <see cref="Load"/> turns into ONE warning (the table is refused
/// whole; a half-read footprint is a plausible wrong collision box, D21). Its cross-file defects (a route to no
/// template, a template with no class row) are <see cref="Lint"/>'s.
/// </summary>
public sealed class StationLooksConfig
{
    public const string FileName = "station-looks.json";

    /// <summary>The marked box a station is drawn as when its look cannot be resolved (no table, no template, no
    /// definition): one tile on each side, the loud miss's size, a constant of the reader so no station guesses one.</summary>
    public static readonly StationFootprint MissFootprint = new(1.0, 1.0, 1.0);

    /// <summary>The item-frame axis words of the frame block.</summary>
    public static readonly IReadOnlyList<string> AxisWords = ["x", "y", "z"];

    public required StationFrame Frame { get; init; }
    public required string Category { get; init; }
    public required IReadOnlyDictionary<string, string> Subtypes { get; init; }
    public required IReadOnlyDictionary<string, string> Types { get; init; }
    public required IReadOnlyDictionary<string, string> Tags { get; init; }
    /// <summary>Template (a class of the frame's chassis) to its footprint, in file order.</summary>
    public required IReadOnlyList<(string Template, StationFootprint Footprint)> Templates { get; init; }
    public required IReadOnlyList<int> Tiers { get; init; }
    public required double RowFirst { get; init; }
    public required double RowStep { get; init; }
    public required IReadOnlyList<StationColumn> Columns { get; init; }

    /// <summary>The template's footprint, or null when the table has no such template.</summary>
    public StationFootprint? FootprintOf(string template)
    {
        foreach (var (t, f) in Templates)
            if (t == template) return f;
        return null;
    }

    /// <summary>Every placement, column by column in file order, each column's tiers in file order: tier k of a column
    /// stands on row <see cref="RowFirst"/> + (k - first tier) x <see cref="RowStep"/>.</summary>
    public IReadOnlyList<StationPlacement> Placements()
    {
        var list = new List<StationPlacement>();
        var first = Tiers.Count > 0 ? Tiers[0] : 1;
        foreach (var c in Columns)
            foreach (var t in Tiers)
                list.Add(new StationPlacement(c.Type, t, c.X, RowFirst + (t - first) * RowStep));
        return list;
    }

    /// <summary>The table from &lt;contentRoot&gt;/Definitions.JSON, or null and ONE warning (no root, no file, or a
    /// file this reader refuses). Never throws.</summary>
    public static (StationLooksConfig? Config, string? Warning) Load(string? contentRoot)
    {
        if (contentRoot is null)
            return (null, $"[looks] no content root: {FileName} could not be located, so every station is drawn as a marked box. Check GAME1_CONTENT_ROOT.");
        var path = Path.Combine(contentRoot, "Definitions.JSON", FileName);
        try
        {
            return (Parse(File.ReadAllText(path)), null);
        }
        catch (Exception e) when (e is FormatException or IOException or UnauthorizedAccessException)
        {
            return (null, $"[looks] {path} is missing or would not load ({e.GetType().Name}: {e.Message}), so every station is drawn as a marked box");
        }
    }

    /// <summary>Parses the table; throws <see cref="FormatException"/> naming the path on any defect.</summary>
    public static StationLooksConfig Parse(string json)
    {
        var r = new LookConfigReader(FileName);
        var root = r.Root(json);
        Strict(root, "", "frame", "routes", "templates", "placements");

        var fo = r.Obj(r.Required(root, "frame", ""), "frame");
        Strict(fo, "frame", "chassis", "up", "front", "groundClear", "labelGap");
        int Axis(string key)
        {
            var w = r.Str(r.Required(fo, key, "frame"), "frame." + key);
            var i = AxisWords.ToList().IndexOf(w);
            return i >= 0 ? i : throw new FormatException($"{FileName} frame.{key}: '{w}' is not an item-frame axis ({string.Join(", ", AxisWords)})");
        }
        var up = Axis("up");
        var front = Axis("front");
        if (up == front) throw new FormatException($"{FileName} frame: up and front are both '{AxisWords[up]}' (two different axes)");
        var frame = new StationFrame(r.Str(r.Required(fo, "chassis", "frame"), "frame.chassis"), up, front,
                                     NonNegative(r.Num(r.Required(fo, "groundClear", "frame"), "frame.groundClear"), "frame.groundClear"),
                                     NonNegative(r.Num(r.Required(fo, "labelGap", "frame"), "frame.labelGap"), "frame.labelGap"));

        var ro = r.Obj(r.Required(root, "routes", ""), "routes");
        Strict(ro, "routes", "category", "subtypes", "types", "tags");
        var category = r.Str(r.Required(ro, "category", "routes"), "routes.category");

        var to = r.Obj(r.Required(root, "templates", ""), "templates");
        var templates = new List<(string, StationFootprint)>();
        foreach (var (id, n) in r.Entries(to))
        {
            var p = "templates." + id;
            var t = r.Obj(n, p);
            // Strict: a tier-keyed footprint (or any other key) is refused, so the collision box can only be the
            // template's (the row's "collision box equal across tiers" is a property of the schema).
            Strict(t, p, "footprint");
            var f = r.Obj(r.Required(t, "footprint", p), p + ".footprint");
            Strict(f, p + ".footprint", "width", "depth", "height");
            templates.Add((id, new StationFootprint(Positive(r.Num(r.Required(f, "width", p + ".footprint"), p + ".footprint.width"), p + ".footprint.width"),
                                                    Positive(r.Num(r.Required(f, "depth", p + ".footprint"), p + ".footprint.depth"), p + ".footprint.depth"),
                                                    Positive(r.Num(r.Required(f, "height", p + ".footprint"), p + ".footprint.height"), p + ".footprint.height"))));
        }

        var po = r.Obj(r.Required(root, "placements", ""), "placements");
        Strict(po, "placements", "tiers", "rows", "columns");
        var tiers = r.IntList(r.Required(po, "tiers", "placements"), "placements.tiers");
        foreach (var t in tiers)
            if (t < GearGrammar.MinTier || t > GearGrammar.MaxTier)
                throw new FormatException($"{FileName} placements.tiers: {t} is not a tier ({GearGrammar.MinTier}-{GearGrammar.MaxTier})");
        var rows = r.Obj(r.Required(po, "rows", "placements"), "placements.rows");
        Strict(rows, "placements.rows", "first", "step");
        var columns = new List<StationColumn>();
        var ca = r.Arr(r.Required(po, "columns", "placements"), "placements.columns");
        for (var i = 0; i < ca.Count; i++)
        {
            var p = $"placements.columns[{i}]";
            var c = r.Obj(ca[i], p);
            Strict(c, p, "type", "x");
            columns.Add(new StationColumn(r.Str(r.Required(c, "type", p), p + ".type"), r.Num(r.Required(c, "x", p), p + ".x")));
        }
        return new StationLooksConfig
        {
            Frame = frame, Category = category,
            Subtypes = Words(ro, "subtypes", r), Types = Words(ro, "types", r), Tags = Words(ro, "tags", r),
            Templates = templates, Tiers = tiers,
            RowFirst = r.Num(r.Required(rows, "first", "placements.rows"), "placements.rows.first"),
            RowStep = r.Num(r.Required(rows, "step", "placements.rows"), "placements.rows.step"),
            Columns = columns,
        };
    }

    /// <summary>
    /// The table against the held grammar (empty on the shipped files): the frame's chassis is a chassis row; every
    /// template is a class of it; every route word names a template; every placement column's type is routed by the
    /// type table. A defect here costs exactly the stations it names (each is drawn marked), so it is a lint, run by the
    /// tests and printed once by the world, not a refusal of the table.
    /// </summary>
    public IReadOnlyList<string> Lint(WeaponModelsCatalog weapons)
    {
        ArgumentNullException.ThrowIfNull(weapons);
        var e = new List<string>();
        if (!weapons.Chassis.ContainsKey(Frame.Chassis))
            e.Add($"{FileName} frame.chassis: '{Frame.Chassis}' is not a chassis row of {WeaponModelsCatalog.FileName}");
        foreach (var (t, _) in Templates)
            if (weapons.Parts?.ClassOf(t) is not { } cls)
                e.Add($"{FileName} templates.{t}: no class row '{t}' in {WeaponPartsConfig.FilePrefix}{Frame.Chassis}{WeaponPartsConfig.FileSuffix}");
            else if (cls.Chassis != Frame.Chassis)
                e.Add($"{FileName} templates.{t}: class '{t}' is on chassis '{cls.Chassis}', not the placed frame's '{Frame.Chassis}'");
        foreach (var (table, map) in new[] { ("subtypes", Subtypes), ("types", Types), ("tags", Tags) })
            foreach (var (word, t) in map)
                if (FootprintOf(t) is null)
                    e.Add($"{FileName} routes.{table}.{word}: '{t}' is not a template");
        foreach (var c in Columns)
            if (!Types.ContainsKey(c.Type))
                e.Add($"{FileName} placements: column type '{c.Type}' has no routes.types row");
        return e;
    }

    private static IReadOnlyDictionary<string, string> Words(JsonObject o, string key, LookConfigReader r)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (word, n) in r.Entries(r.Obj(r.Required(o, key, "routes"), "routes." + key)))
            map[word] = r.Str(n, $"routes.{key}.{word}");
        return map;
    }

    private static double Positive(double v, string path)
        => v > 0 && double.IsFinite(v) ? v : throw new FormatException($"{FileName} {path}: {v.ToString(CultureInfo.InvariantCulture)} (a positive size)");

    private static double NonNegative(double v, string path)
        => v >= 0 && double.IsFinite(v) ? v : throw new FormatException($"{FileName} {path}: {v.ToString(CultureInfo.InvariantCulture)} (0 or more)");

    private static void Strict(JsonObject o, string path, params string[] known)
    {
        foreach (var (k, _) in o)
            if (!LookConfigReader.IsProse(k) && Array.IndexOf(known, k) < 0)
                throw new FormatException($"{FileName} {LookConfigReader.Join(path, k)}: an unknown key (the table is strict; known: {string.Join(", ", known)})");
    }
}

/// <summary>
/// The fields of a station's content record that the route reads (PLAN_DELTA rev 3 section 3): category, type,
/// subtype, tier, rarity and metadata.tags. <see cref="Id"/> is carried for the notices and the recipe join only.
/// </summary>
public sealed record StationFields(string Id, string Category, string Type, string Subtype, int Tier, string Rarity, IReadOnlyList<string> Tags)
{
    /// <summary>A loaded station record (MaterialDatabase keeps the stations: they are placeable stackables).</summary>
    public static StationFields Of(MaterialDefinition m)
    {
        ArgumentNullException.ThrowIfNull(m);
        var tags = m.Tags is JsonArray a ? a.OfType<JsonValue>().Select(v => v.TryGetValue<string>(out var s) ? s : null).OfType<string>().ToArray() : [];
        return new StationFields(m.MaterialId, m.Category, m.ItemType, m.ItemSubtype, (int)Math.Floor(m.Tier), m.Rarity, tags);
    }
}

/// <summary>
/// A station's resolved look: its <see cref="Template"/> (null for the loud miss), the field that chose it
/// (<see cref="Route"/>, e.g. <c>subtype forge</c>), the held key it composes from (null for a miss), its footprint
/// (the template's, or <see cref="StationLooksConfig.MissFootprint"/>) and its notices, each prefixed
/// <c>[looks] &lt;id&gt;:</c>.
/// </summary>
public sealed record StationLook(string? Template, string Route, HeldKey? Key, StationFootprint Footprint, IReadOnlyList<string> Notices);

/// <summary>The station route (IT7): definition by fields, template by fields, key by template, tier and recipe.</summary>
public static class StationLooks
{
    /// <summary>
    /// The content record a placement stands for: the station records (<see cref="StationLooksConfig.Category"/>) whose
    /// <c>type</c> is the placement's type and whose tier is its tier. More than one: the ordinal-first id, and a
    /// notice (the content says the same station twice). None: null, and a notice; the world then draws the placement's
    /// type route at its tier default.
    /// </summary>
    public static StationFields? Definition(StationLooksConfig cfg, IEnumerable<MaterialDefinition> materials, StationPlacement at,
                                            ICollection<string> notices)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        ArgumentNullException.ThrowIfNull(materials);
        ArgumentNullException.ThrowIfNull(at);
        ArgumentNullException.ThrowIfNull(notices);
        var hits = materials.Where(m => m.Category == cfg.Category && m.ItemType == at.Type && (int)Math.Floor(m.Tier) == at.Tier)
                            .OrderBy(m => m.MaterialId, StringComparer.Ordinal).ToList();
        if (hits.Count == 0)
        {
            notices.Add(string.Create(CultureInfo.InvariantCulture,
                $"[looks] station {at.Type} T{at.Tier}: no content record of category '{cfg.Category}', type '{at.Type}' and tier {at.Tier}; drawn from its type's route at the tier default"));
            return null;
        }
        if (hits.Count > 1)
            notices.Add(string.Create(CultureInfo.InvariantCulture,
                $"[looks] station {at.Type} T{at.Tier}: {hits.Count} content records match ({string.Join(", ", hits.Select(h => h.MaterialId))}); the ordinal first is drawn"));
        return StationFields.Of(hits[0]);
    }

    /// <summary>
    /// The template a record's fields route to, in the table's reading order: the subtype word, then the type word, then
    /// each metadata tag in the record's order. Null template: the loud miss (no word maps). A record of another
    /// category is a miss too: the table routes stations only.
    /// </summary>
    public static (string? Template, string Route) Route(StationFields f, StationLooksConfig cfg)
    {
        ArgumentNullException.ThrowIfNull(f);
        ArgumentNullException.ThrowIfNull(cfg);
        if (f.Category != cfg.Category) return (null, $"category '{f.Category}' is not '{cfg.Category}'");
        if (f.Subtype.Length > 0 && cfg.Subtypes.TryGetValue(f.Subtype, out var bySub)) return (bySub, "subtype " + f.Subtype);
        if (f.Type.Length > 0 && cfg.Types.TryGetValue(f.Type, out var byType)) return (byType, "type " + f.Type);
        foreach (var tag in f.Tags)
            if (cfg.Tags.TryGetValue(tag, out var byTag)) return (byTag, "tag " + tag);
        return (null, $"no route for subtype '{f.Subtype}', type '{f.Type}' or tags [{string.Join(", ", f.Tags)}]");
    }

    /// <summary>
    /// A station's look from its fields (<paramref name="f"/>; null when the placement has no content record, then
    /// <paramref name="at"/>'s type routes it at the tier default). The template's form is the one whose words hold the
    /// subtype, else the class's standard form; the material is the recipe join's main colour (the look context's
    /// material hints, GearLook.MaterialOf's route), else the tier default with one notice; a hint that is not a palette
    /// key is 'unknown' (marked, D21) with a notice.
    /// </summary>
    public static StationLook For(StationFields? f, StationPlacement at, StationLooksConfig cfg, WeaponModelsCatalog weapons,
                                  IReadOnlyDictionary<string, string> materialHints, MaterialPaletteConfig palette)
    {
        ArgumentNullException.ThrowIfNull(at);
        ArgumentNullException.ThrowIfNull(cfg);
        ArgumentNullException.ThrowIfNull(weapons);
        ArgumentNullException.ThrowIfNull(materialHints);
        ArgumentNullException.ThrowIfNull(palette);
        var who = f?.Id ?? string.Create(CultureInfo.InvariantCulture, $"station {at.Type} T{at.Tier}");
        var notices = new List<string>();
        var (template, route) = f is not null ? Route(f, cfg)
            : cfg.Types.TryGetValue(at.Type, out var byType) ? (byType, "placement type " + at.Type) : ((string?)null, $"no routes.types row for placement type '{at.Type}'");
        if (template is null)
        {
            notices.Add($"[looks] {who}: {route}; drawn as the marked box");
            return new StationLook(null, route, null, StationLooksConfig.MissFootprint, notices);
        }
        var footprint = cfg.FootprintOf(template);
        var cls = weapons.Parts?.ClassOf(template);
        if (footprint is null || cls is null || !weapons.GrammarAvailable)
        {
            notices.Add(footprint is null ? $"[looks] {who}: {route} names template '{template}', which has no footprint row; drawn as the marked box"
                : !weapons.GrammarAvailable ? $"[looks] {who}: the held grammar is unavailable ({weapons.GrammarWarning}); drawn as the marked box"
                : $"[looks] {who}: template '{template}' has no class row in {WeaponPartsConfig.FilePrefix}{cfg.Frame.Chassis}{WeaponPartsConfig.FileSuffix}; drawn as the marked box");
            return new StationLook(null, route, null, footprint ?? StationLooksConfig.MissFootprint, notices);
        }
        var form = (f is not null && f.Subtype.Length > 0 ? weapons.Parts!.FormOf(template, f.Subtype) : null)?.Id ?? cls.Standard;
        var tier = Math.Clamp(f?.Tier ?? at.Tier, GearGrammar.MinTier, GearGrammar.MaxTier);
        string material;
        if (f is not null && materialHints.TryGetValue(f.Id, out var hint)) material = hint;
        else
        {
            var (step, fallback, swatch) = RecipeMaterials.TierDefault(RecipeMaterialsConfig.BuiltIn, palette, tier);
            notices.Add(string.Create(CultureInfo.InvariantCulture,
                $"[looks] {who} has no recipe (or none of its inputs takes a colour role); drawn in its tier {step} default material '{fallback}'"));
            material = swatch;
        }
        if (!palette.Materials.ContainsKey(material))
        {
            notices.Add($"[looks] {who}: material '{material}' is not a material-palette.json key; drawn 'unknown' (marked)");
            material = "unknown";
        }
        var key = new HeldKey(template, form, HeldGrammar.GripSpanOne, tier, "", "", material, 0, false);
        return new StationLook(template, route, key, footprint, notices);
    }
}
