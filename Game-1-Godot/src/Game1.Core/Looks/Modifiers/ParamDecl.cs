using System.Globalization;
using System.Text.Json.Nodes;

namespace Game1.Core.Looks.Modifiers;

/// <summary>
/// What a parameter IS, which decides which scopes may move it (VISUAL_ASSET_SYSTEM.md 4.6). The kinds enforce the
/// owner's standing rules by structure rather than by review: tier may not touch bulk ("tier is quality, not bulk"),
/// grade and role may not touch shape or silhouette, presentation may not touch what the hit numbers read (R13), and
/// runtime scopes reach only what no geometry rebuild depends on. <see cref="KindRules"/> holds the table.
/// </summary>
public enum ParamKind { Shape, Bulk, HitBearing, Structure, Flair, Detail, Colour, Finish, Emission, Overlay, Pose, Jitter }

/// <summary>
/// The closed unit list (FOLD_IN 3.1, VAS R3). Every unit below the root is NORMALISED (a fraction of the host, a
/// bone, the slot box; degrees; a count; a ratio; a weight; a colour channel), which is what lets one family's part
/// fit every body. <see cref="Plan"/> is the one absolute unit, allowed only on a root template's skeleton: a plan
/// unit on an L1 family parameter or on a derived template is a load error (VAS 4.8).
/// </summary>
public enum ParamUnit { HostRadius, HostLength, BoneLength, SlotBox, Degrees, Count, Ratio, Weight, Channel, Plan }

/// <summary>
/// One named, typed, ranged number (VAS 4.1 "Parameter"; FOLD_IN 3.1 ParamDecl.cs). A design family, a template or a
/// swatch owns it; only its owner supplies its <see cref="Base"/> (VAS 4.3 "the one base"), except a
/// <see cref="PerTemplate"/> parameter, which has no family base and is supplied once by the template that places
/// the component.
/// </summary>
public sealed record ParamDecl
{
    public string Name { get; init; } = "";

    /// <summary>The one base. Null exactly when <see cref="PerTemplate"/> (the template supplies it).</summary>
    public double? Base { get; init; }

    /// <summary>The hard range: the ONE clamp, applied after the last stage (VAS 4.3 item 6). A circular parameter
    /// wraps into it instead of clamping.</summary>
    public double Lo { get; init; }
    public double Hi { get; init; }

    /// <summary>The optional soft range: leaving it is a review notice, never an error (VAS 4.5 item 4).</summary>
    public (double Lo, double Hi)? Soft { get; init; }

    public ParamUnit Unit { get; init; }
    public ParamKind Kind { get; init; }

    /// <summary>The channel's ordered stages (VAS 4.3 "Fold stages"). One stage, <see cref="MainStage"/>, for most
    /// parameters; colour channels take an ordered subset of <see cref="ColourStages"/>.</summary>
    public IReadOnlyList<string> Stages { get; init; } = new[] { MainStage };

    /// <summary>Rounded after the clamp as floor(v + 0.5) (VAS 4.3 item 8). A count unit is always integer.</summary>
    public bool Integer { get; init; }

    /// <summary>Wraps instead of clamping (hue).</summary>
    public bool Circular { get; init; }

    /// <summary>This amount (a count, a coverage) is multiplied by the component's resolved presence (VAS 4.3).</summary>
    public bool ScalesWithPresence { get; init; }

    public bool PerTemplate { get; init; }

    /// <summary>More contributing rows than this is a review notice (VAS 4.5 item 4). Null: no limit declared.</summary>
    public int? ReviewLimit { get; init; }

    /// <summary>The seed's declared jitter range on this parameter (VAS 4.6: shape may take the seed only within
    /// its jitter range). Null: the seed may not touch a shape or jitter parameter at all.</summary>
    public (double Lo, double Hi)? Jitter { get; init; }

    public const string MainStage = "main";

    /// <summary>
    /// The colour channels' fixed stage order (VAS 4.3), today's palette order: the base swatch, the element lean in
    /// HSV, the colour or material word as an sRGB blend, the role mute in HSV, the seed's hue jitter, and the 8-bit
    /// print. A single pooled fold cannot reproduce either the creature palette (sequential lean, blend, jitter) or
    /// the villager cap (applied after its multiplier), which is why stages exist at all.
    /// </summary>
    public static readonly IReadOnlyList<string> ColourStages = new[] { "material", "element", "word", "role", "seed", "encode" };

    /// <summary>The space each colour stage folds in. The schema fixes it; a row never does.</summary>
    public static bool IsSrgbStage(string stage) => stage is "word" or "encode";

    /// <summary>The built-in colour channels every swatch carries. hue, saturation and value fold in the HSV
    /// stages; rgb (all three sRGB channels at once) folds in the sRGB stages.</summary>
    public static readonly IReadOnlyList<string> HsvChannels = new[] { "hue", "saturation", "value" };
    public const string RgbChannel = "rgb";

    public static bool IsColourChannel(string name) => name is "hue" or "saturation" or "value" or RgbChannel;

    /// <summary>The declaration of a built-in colour channel on a swatch with the given stages.</summary>
    public static ParamDecl Colour(string channel, IReadOnlyList<string> stages) => channel switch
    {
        "hue" => new ParamDecl { Name = "hue", Lo = 0, Hi = 360, Unit = ParamUnit.Degrees, Kind = ParamKind.Colour, Circular = true, Stages = stages },
        _ => new ParamDecl { Name = channel, Lo = 0, Hi = 1, Unit = ParamUnit.Channel, Kind = ParamKind.Colour, Stages = stages },
    };

    /// <summary>The presence parameter every component carries (VAS 4.3 "Presence"). Its base is the template's (or
    /// 0 for a design a presence add brought in); its kind is structure, or flair for close-reading decoration.</summary>
    public static ParamDecl Presence(double basePresence, ParamKind kind) => new()
    {
        Name = PresenceName, Base = basePresence, Lo = 0, Hi = PresenceMax, Unit = ParamUnit.Weight, Kind = kind,
    };

    public const string PresenceName = "presence";

    /// <summary>The presence clamp's top. Presence only says "drawn when above 0" and orders exclusive candidates,
    /// so the top only bounds a runaway stack of adds; 8 is far above any ladder the audits found (at most 4 rungs).</summary>
    public const double PresenceMax = 8;

    private static readonly Dictionary<string, ParamUnit> UnitWords = new(StringComparer.Ordinal)
    {
        ["hostRadius"] = ParamUnit.HostRadius, ["hostLength"] = ParamUnit.HostLength, ["boneLength"] = ParamUnit.BoneLength,
        ["slotBox"] = ParamUnit.SlotBox, ["degrees"] = ParamUnit.Degrees, ["count"] = ParamUnit.Count,
        ["ratio"] = ParamUnit.Ratio, ["weight"] = ParamUnit.Weight, ["channel"] = ParamUnit.Channel, ["plan"] = ParamUnit.Plan,
    };

    private static readonly Dictionary<string, ParamKind> KindWords = new(StringComparer.Ordinal)
    {
        ["shape"] = ParamKind.Shape, ["bulk"] = ParamKind.Bulk, ["hitBearing"] = ParamKind.HitBearing,
        ["structure"] = ParamKind.Structure, ["flair"] = ParamKind.Flair, ["detail"] = ParamKind.Detail,
        ["colour"] = ParamKind.Colour, ["finish"] = ParamKind.Finish, ["emission"] = ParamKind.Emission,
        ["overlay"] = ParamKind.Overlay, ["pose"] = ParamKind.Pose, ["jitter"] = ParamKind.Jitter,
    };

    public static bool TryUnit(string? word, out ParamUnit unit) { unit = default; return word is not null && UnitWords.TryGetValue(word, out unit); }
    public static bool TryKind(string? word, out ParamKind kind) { kind = default; return word is not null && KindWords.TryGetValue(word, out kind); }
    public static string Word(ParamKind k) => KindWords.First(kv => kv.Value == k).Key;
    public static string Word(ParamUnit u) => UnitWords.First(kv => kv.Value == u).Key;

    private static readonly HashSet<string> Keys = new(StringComparer.Ordinal)
    {
        "base", "range", "soft", "unit", "kind", "stages", "integer", "circular", "scalesWithPresence", "perTemplate",
        "reviewLimit", "jitter", "meaning",
    };

    /// <summary>
    /// Parses one parameter row. Strict (VAS 4.8): an unknown key, a missing unit or kind, a base outside its own
    /// range, a base on a perTemplate parameter or none on another, or an unknown or out-of-order stage is an error,
    /// returned as text; the caller refuses the whole owning family or template, never the grammar.
    /// </summary>
    public static ParamDecl? Parse(string name, JsonNode? node, out string? error)
    {
        error = null;
        if (node is not JsonObject o) { error = $"parameter '{name}' is not an object"; return null; }
        foreach (var (k, _) in o)
            if (!Keys.Contains(k) && !k.StartsWith('_')) { error = $"parameter '{name}' has unknown key '{k}'"; return null; }
        if (name == PresenceName) { error = "'presence' is every component's built-in weight and cannot be redeclared"; return null; }
        if (IsColourChannel(name)) { error = $"'{name}' is a built-in colour channel and cannot be redeclared"; return null; }

        if (!TryUnit(Str(o, "unit"), out var unit)) { error = $"parameter '{name}' has no known unit ('{Str(o, "unit")}')"; return null; }
        if (!TryKind(Str(o, "kind"), out var kind)) { error = $"parameter '{name}' has no known kind ('{Str(o, "kind")}')"; return null; }

        var perTemplate = Bool(o, "perTemplate");
        double? b = o.TryGetPropertyValue("base", out var bn) ? Num(bn) : null;
        if (o.ContainsKey("base") && b is null) { error = $"parameter '{name}' base is not a number"; return null; }
        if (perTemplate && b is not null) { error = $"parameter '{name}' is perTemplate and may not carry a family base"; return null; }

        double lo, hi;
        if (o.TryGetPropertyValue("range", out var rn))
        {
            if (!Pair(rn, out lo, out hi) || lo > hi) { error = $"parameter '{name}' range is not [lo, hi]"; return null; }
        }
        else if (unit == ParamUnit.Degrees && Bool(o, "circular")) { lo = 0; hi = 360; }
        else { error = $"parameter '{name}' has no range (every parameter is ranged, VAS 4.1)"; return null; }

        if (!perTemplate && b is null) { error = $"parameter '{name}' has no base and is not perTemplate"; return null; }
        if (b is { } bv && (bv < lo || bv > hi)) { error = $"parameter '{name}' base {Fmt(bv)} lies outside its range [{Fmt(lo)}, {Fmt(hi)}]"; return null; }

        (double, double)? soft = null;
        if (o.TryGetPropertyValue("soft", out var sn))
        {
            if (!Pair(sn, out var slo, out var shi) || slo > shi) { error = $"parameter '{name}' soft is not [lo, hi]"; return null; }
            soft = (slo, shi);
        }
        (double, double)? jitter = null;
        if (o.TryGetPropertyValue("jitter", out var jn))
        {
            if (!Pair(jn, out var jlo, out var jhi) || jlo > jhi) { error = $"parameter '{name}' jitter is not [lo, hi]"; return null; }
            jitter = (jlo, jhi);
        }

        var stages = new List<string>();
        if (o.TryGetPropertyValue("stages", out var stn))
        {
            if (stn is not JsonArray sa || sa.Count == 0) { error = $"parameter '{name}' stages is not a non-empty list"; return null; }
            foreach (var s in sa)
            {
                var w = s is JsonValue sv && sv.TryGetValue<string>(out var ws) ? ws : null;
                if (w is null) { error = $"parameter '{name}' has a stage that is not a word"; return null; }
                stages.Add(w);
            }
            if (!StagesValid(stages, out var why)) { error = $"parameter '{name}': {why}"; return null; }
        }
        else stages.Add(MainStage);

        int? limit = null;
        if (o.TryGetPropertyValue("reviewLimit", out var ln))
        {
            var l = Num(ln);
            if (l is null || l < 1 || l != Math.Floor(l.Value)) { error = $"parameter '{name}' reviewLimit is not a positive integer"; return null; }
            limit = (int)l.Value;
        }

        return new ParamDecl
        {
            Name = name, Base = b, Lo = lo, Hi = hi, Soft = soft, Unit = unit, Kind = kind, Stages = stages,
            Integer = unit == ParamUnit.Count || Bool(o, "integer"), Circular = Bool(o, "circular"),
            ScalesWithPresence = Bool(o, "scalesWithPresence"), PerTemplate = perTemplate, ReviewLimit = limit, Jitter = jitter,
        };
    }

    /// <summary>A stage list is either the single main stage or an ordered, duplicate-free subset of the colour
    /// stages: the schema fixes the order, so a list that reorders them is refused (VAS 4.3).</summary>
    public static bool StagesValid(IReadOnlyList<string> stages, out string why)
    {
        why = "";
        if (stages.Count == 1 && stages[0] == MainStage) return true;
        var last = -1;
        foreach (var s in stages)
        {
            var i = IndexOfStage(s);
            if (i < 0) { why = $"unknown stage '{s}' (the stages are '{MainStage}' or an ordered subset of {string.Join(", ", ColourStages)})"; return false; }
            if (i <= last) { why = $"stage '{s}' is out of the schema's order or repeated"; return false; }
            last = i;
        }
        return true;
    }

    public static int IndexOfStage(string s)
    {
        for (var i = 0; i < ColourStages.Count; i++) if (ColourStages[i] == s) return i;
        return -1;
    }

    internal static string? Str(JsonObject o, string k) =>
        o.TryGetPropertyValue(k, out var v) && v is JsonValue jv && jv.TryGetValue<string>(out var s) ? s : null;

    internal static bool Bool(JsonObject o, string k) =>
        o.TryGetPropertyValue(k, out var v) && v is JsonValue jv && jv.TryGetValue<bool>(out var b) && b;

    internal static double? Num(JsonNode? n)
    {
        if (n is not JsonValue v || v.GetValueKind() != System.Text.Json.JsonValueKind.Number) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l)) return l;
        if (v.TryGetValue<decimal>(out var m)) return (double)m;
        return null;
    }

    internal static bool Pair(JsonNode? n, out double lo, out double hi)
    {
        lo = hi = 0;
        if (n is not JsonArray a || a.Count != 2) return false;
        var x = Num(a[0]); var y = Num(a[1]);
        if (x is null || y is null) return false;
        lo = x.Value; hi = y.Value;
        return true;
    }

    internal static string Fmt(double v) => v.ToString("0.#####", CultureInfo.InvariantCulture);
}
