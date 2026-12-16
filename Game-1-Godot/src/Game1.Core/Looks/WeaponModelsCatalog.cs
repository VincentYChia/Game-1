using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Game1.Core.Looks;

// weapon-models.json, parsed (people spec 3.3): the strict loader (CBS D20, spec D54) and the catalog of held
// models (the ten weapon classes' grammar, the shields, the tools, the arrow, the villager props, the placeholder
// and the staff focus by element shape word), with the grip frame, two-hand modes, holsters and holds. Like the
// kit, geometry stays JSON: each part is a CBS species part the engine-side HeldBuilder parses with the body
// system's own part parser; the catalog reads only what its lints and the look functions need.

public enum HeldKind { Weapon, Shield, Tool }

/// <summary>
/// One held family (a weapon class, a shield or a tool) with its four structure steps (D17, D89). Parts are by
/// id in file order; Steps hold the part ids each step ADDS and Replaces the per-step old -> new ids, exactly as
/// humanoid-kit.json's families do. Use <see cref="WeaponModelsCatalog.PartsAt"/> for the resolved list.
/// </summary>
public sealed class HeldFamily
{
    public required string Name { get; init; }
    public required HeldKind Kind { get; init; }
    public required IReadOnlyDictionary<string, JsonObject> Parts { get; init; }
    public required IReadOnlyDictionary<int, IReadOnlyList<string>> Steps { get; init; }
    public required IReadOnlyDictionary<int, IReadOnlyList<(string Old, IReadOnlyList<string> New)>> Replaces { get; init; }
    public required IReadOnlyList<string> Signature { get; init; }
    /// <summary>The staff: its model adds the focus by element shape word at <see cref="FocusTable.Center"/>.</summary>
    public bool HasFocus { get; init; }
    /// <summary>Set when the family is broken (a missing key, a part defined twice): it draws the placeholder (D21).</summary>
    public string? InvalidReason { get; init; }
}

/// <summary>A held villager prop (VNC 2.24): configuration, never an item, so it names its own material (DAT-11).</summary>
public sealed record HeldProp(string Id, string Hand, string Material, JsonArray Parts, string? InvalidReason);

/// <summary>D86: the item's orientation outside the active window, in the body's facing frame (pitch up from
/// horizontal, yaw outward), degrees.</summary>
public sealed record HoldRow(double Pitch, double Yaw);

/// <summary>D32: the grip point relative to the HAND socket in the wrist joint's frame, and the fixed angle between
/// the forearm and the item's +X with the wrist straight. Never depends on the glove.</summary>
public sealed record GripFrame(KitVec Offset, double PitchDeg);

/// <summary>A two-hand mode (fact 33): "hilt" or "spaced" put the off hand on the item's axis at X; "bow" is D12's grip.</summary>
public sealed record TwoHandGrip(string Mode, double X);

/// <summary>A holster point (D50): a joint plus an offset and Euler degrees, in the body's joint space.</summary>
public sealed record HolsterPoint(string Joint, KitVec Offset, KitVec Rot);

public sealed record HolsterTable(IReadOnlyList<string> Hip, IReadOnlyList<string> Back, HolsterPoint HipAt, HolsterPoint BackAt);

/// <summary>D11: each class's length (its step-1 extent along its axis), the axis (+Y for the bow's limb span),
/// the tolerance, the main ladder and the ratio each main step must reach.</summary>
public sealed record LengthLadder(IReadOnlyDictionary<string, double> Lengths, IReadOnlyDictionary<string, string> Axis,
                                  double Tolerance, IReadOnlyList<string> Main, double MinStepRatio)
{
    public string AxisOf(string family) => Axis.TryGetValue(family, out var a) ? a : "x";
}

/// <summary>The staff's focus (spec 3.3): parts per element shape word, written relative to <see cref="Center"/>;
/// <see cref="Miss"/> is the marked placeholder focus a word with no entry draws (D21).</summary>
public sealed record FocusTable(KitVec Center, IReadOnlyDictionary<string, JsonArray> Shapes, JsonArray Miss);

/// <summary>
/// weapon-models.json (people spec 3.3). STRICT, like the kit (CBS D20): no built-in copy; a file that will not
/// load is one warning and the people are unavailable (capsule mode, D61); a broken family or prop is one notice
/// and draws the placeholder.
/// </summary>
public sealed class WeaponModelsCatalog
{
    public const string FileName = "weapon-models.json";

    /// <summary>The surfaces a held part may carry (spec 3.3); "miss" and "missDark" belong to the placeholder and
    /// the placeholder focus only.</summary>
    public static readonly IReadOnlyList<string> HeldSurfaces = new[] { "body", "hum", "grip", "haft", "trim", "void" };

    public required LengthLadder Ladder { get; init; }
    /// <summary>Every held family by word: the weapon classes, then the shields, then the tools, in file order.</summary>
    public required IReadOnlyDictionary<string, HeldFamily> Families { get; init; }
    public required FocusTable Focus { get; init; }
    public required string ArrowMaterial { get; init; }
    public required JsonArray Arrow { get; init; }
    public required IReadOnlyDictionary<string, HeldProp> Props { get; init; }
    public required JsonArray Placeholder { get; init; }
    public required GripFrame Grip { get; init; }
    public required IReadOnlyDictionary<string, TwoHandGrip> TwoHand { get; init; }
    public required IReadOnlyDictionary<string, int> DefaultHandsMap { get; init; }
    public required HolsterTable Holster { get; init; }
    public required IReadOnlyDictionary<string, HoldRow> Hold { get; init; }
    public required IReadOnlyDictionary<string, HoldRow> HoldVillager { get; init; }
    /// <summary>The piece cells of held items per LOD (PieceCells, D27).</summary>
    public required IReadOnlyList<double> Cells { get; init; }
    public IReadOnlyList<string> Notices { get; internal set; } = Array.Empty<string>();

    // ---- v2: the held grammar's blocks (people spec 3.9.12.1; D132, D148; WE1) ---------------------------------------
    //
    // Read beside the legacy blocks and used ONLY on the composed path (LookContext.HeldPath = Composed, D157): every
    // legacy member above is parsed exactly as before, and a v2 block that is absent or refused leaves the legacy
    // catalog, its notices and every legacy key untouched. A refused grammar is ONE warning in GrammarWarning, never a
    // notice of the legacy catalog and never a load failure of the people (capsule mode is for a broken legacy file).

    /// <summary><c>grammarVersion</c> (D148): 0 when the file has no v2 blocks, else the version every composed held key
    /// carries (<see cref="HeldLook.Grammar"/>), so a grammar change re-meshes and a legacy key never moves.</summary>
    public int GrammarVersion { get; init; }

    /// <summary>The chassis rows by id, for lookup only (D132: data rows). Iterate <see cref="ChassisRows"/>.</summary>
    public IReadOnlyDictionary<string, ChassisRow> Chassis { get; init; } = new Dictionary<string, ChassisRow>(StringComparer.Ordinal);

    /// <summary>The chassis rows in file order (RW fix 21: a dictionary promises no order).</summary>
    public IReadOnlyList<ChassisRow> ChassisRows { get; init; } = [];

    /// <summary><c>cellsV</c>: the V level's recipe switches (D144, D175), or null without v2.</summary>
    public HeldCellsV? CellsV { get; init; }

    /// <summary><c>hand</c>: the fist's width and margin along a grip (D141), or null without v2.</summary>
    public HeldHand? Hand { get; init; }

    /// <summary><c>signs.missStamp</c>: the shape word the MISS row's stamp is drawn from (D21), "" without v2.</summary>
    public string MissStamp { get; init; } = "";

    /// <summary>The <c>weapon-parts-*.json</c> rows (<see cref="WeaponPartsConfig"/>), or null when they were not loaded
    /// (<see cref="Parse(string)"/> alone reads no content root) or refused.</summary>
    public WeaponPartsConfig? Parts { get; init; }

    /// <summary>
    /// Why the composed path is unavailable, or null when it is available: a v2 block that would not parse, a tier
    /// constant written into the file (ONE LAW PER AXIS: the tier and finish rows are gear-details.json's), a parts file
    /// that would not load, or the grammar's cross-checks (<see cref="HeldGrammar.LintGrammar"/>). The composed look path
    /// prints it once per item and draws the legacy model, so a refused grammar is loud and never a broken sword.
    /// </summary>
    public string? GrammarWarning { get; internal set; }

    /// <summary>Whether items can be composed: v2 present, the parts loaded and nothing refused.</summary>
    public bool GrammarAvailable => GrammarVersion > 0 && Parts is not null && GrammarWarning is null;

    /// <summary>Held models have no variants in v1: a family is one model per step, variant 0. Section 4.3's
    /// floor(Hash01 x VariantCount) then always picks it, and a later variant only grows this number.</summary>
    public int VariantCount(string family, int step) => 1;

    /// <summary>Two hands when the class's default says so (section 4.3: HandType "default").</summary>
    public int DefaultHands(string family)
        => DefaultHandsMap.TryGetValue(family, out var n) ? n : DefaultHandsMap.TryGetValue("*", out var d) ? d : 1;

    public bool HasFocus(string shapeWord) => Focus.Shapes.ContainsKey(shapeWord);

    /// <summary>The shape words with no focus entry: EveryElementShapeHasAFocus asserts this is empty for every
    /// visual-rows.json row with rank at least hum.minRank, so a new element draws the marked focus, never a
    /// plausible orb (D21).</summary>
    public IReadOnlyList<string> MissingFocusWords(IEnumerable<string> shapeWords)
        => shapeWords.Distinct(StringComparer.Ordinal).Where(w => !Focus.Shapes.ContainsKey(w)).OrderBy(w => w, StringComparer.Ordinal).ToArray();

    /// <summary>
    /// The hold row a held family reads (D86, spec 3.3): a weapon class its own word, every shield "shield", every
    /// tool "tool", every held prop "prop". The placeholder (the whip, an unknown shield or tool) is held as a
    /// tool: a stick at a tool's angle, which the magenta bands already mark as a miss.
    /// </summary>
    public string HoldRowFor(string family)
    {
        if (Families.TryGetValue(family, out var f))
            return f.Kind switch { HeldKind.Shield => "shield", HeldKind.Tool => "tool", _ => family };
        if (family.StartsWith("prop.", StringComparison.Ordinal)) return "prop";
        return family == "placeholder" ? "tool" : family;
    }

    /// <summary>The orientation outside the active window; a villager's row overrides (D86), and a family with no
    /// row is impossible on a loaded file (the hold lint).</summary>
    public HoldRow HoldFor(string family, bool villager)
    {
        var row = HoldRowFor(family);
        if (villager && HoldVillager.TryGetValue(row, out var v)) return v;
        return Hold.TryGetValue(row, out var h) ? h : new HoldRow(0, 0);
    }

    /// <summary>The family's part ids at a step: steps 1..step in order, each step's replacements first, then its
    /// additions (the kit's rule, section 4.2 step 6).</summary>
    public IReadOnlyList<string> PartsAt(string family, int step)
    {
        if (!Families.TryGetValue(family, out var f)) return Array.Empty<string>();
        return PartsAt(f, step);
    }

    public static IReadOnlyList<string> PartsAt(HeldFamily f, int step)
    {
        var list = new List<string>();
        for (var k = 1; k <= Math.Clamp(step, 1, 4); k++)
        {
            if (f.Replaces.TryGetValue(k, out var reps))
                foreach (var (old, news) in reps)
                {
                    var at = list.IndexOf(old);
                    if (at < 0) continue;
                    list.RemoveAt(at);
                    list.InsertRange(Math.Min(at, list.Count), news.Where(n => !list.Contains(n)));
                }
            if (f.Steps.TryGetValue(k, out var adds))
                foreach (var id in adds)
                    if (!list.Contains(id)) list.Add(id);
        }
        return list;
    }

    public static (WeaponModelsCatalog? Config, string? Warning, IReadOnlyList<string> Notices) Load(string? contentRoot)
    {
        if (contentRoot is null)
            return (null, $"[looks] no content root: {FileName} could not be located, so the held models are unavailable " +
                          "and people are drawn as capsules. Check GAME1_CONTENT_ROOT.", Array.Empty<string>());
        var path = Path.Combine(contentRoot, "Definitions.JSON", FileName);
        try
        {
            // The v2 rows live in their own glob (weapon-parts-*.json, one file per chassis): a refused parts family
            // refuses the composed path only (its warning becomes GrammarWarning), never the legacy catalog.
            var (parts, partsWarning, _) = WeaponPartsConfig.Load(contentRoot);
            var cat = Parse(File.ReadAllText(path), parts, partsWarning);
            return (cat, null, cat.Notices);
        }
        catch (Exception e)
        {
            return (null, $"[looks] {path} is missing or would not load ({e.GetType().Name}: {e.Message}), so the held " +
                          "models are unavailable and people are drawn as capsules (it has no built-in copy, CBS D20).",
                    Array.Empty<string>());
        }
    }

    public static WeaponModelsCatalog Parse(string json) => new HeldParser(json).Run(null, null);

    /// <summary>
    /// The catalog with the held grammar's rows (WE1): the legacy blocks parsed exactly as <see cref="Parse(string)"/>
    /// does, then the v2 blocks, the <paramref name="parts"/> rows and the grammar's cross-checks
    /// (<see cref="HeldGrammar.LintGrammar"/>). <paramref name="partsWarning"/> is the parts loader's warning, carried into
    /// <see cref="GrammarWarning"/>. Tests pass fixture parts here.
    /// </summary>
    public static WeaponModelsCatalog Parse(string json, WeaponPartsConfig? parts, string? partsWarning = null)
        => new HeldParser(json).Run(parts, partsWarning);
}

internal sealed class HeldParser
{
    private readonly LookConfigReader _r = new(WeaponModelsCatalog.FileName);
    private readonly string _json;

    public HeldParser(string json) => _json = json;

    private void Notice(string text) => _r.Notice(text);

    public WeaponModelsCatalog Run(WeaponPartsConfig? parts, string? partsWarning)
    {
        var root = _r.Root(_json);
        _r.OnlyKnown(root, "", "ladder", "weapons", "focus", "shields", "tools", "arrow", "props", "placeholder", "grip",
                     "twoHand", "defaultHands", "holster", "hold", "holdVillager", "cells",
                     "grammarVersion", "cellsV", "hand", "chassis", "signs");
        JsonObject Obj(string k) => _r.Obj(_r.Required(root, k, ""), k);

        var ladder = ReadLadder(Obj("ladder"));
        var families = new Dictionary<string, HeldFamily>(StringComparer.Ordinal);
        foreach (var (block, kind) in new[] { ("weapons", HeldKind.Weapon), ("shields", HeldKind.Shield), ("tools", HeldKind.Tool) })
            foreach (var (name, n) in _r.Entries(Obj(block)))
            {
                if (families.ContainsKey(name))
                {
                    Notice($"{block}.{name}: the family word is already used, so this one is ignored (a word names one model)");
                    continue;
                }
                families[name] = ReadFamily(name, kind, _r.Obj(n, $"{block}.{name}"), $"{block}.{name}");
            }

        var focus = ReadFocus(Obj("focus"));
        var arrowO = Obj("arrow");
        _r.OnlyKnown(arrowO, "arrow", "material", "parts");
        var arrowMat = _r.Str(_r.Required(arrowO, "material", "arrow"), "arrow.material");
        var arrow = Parts(_r.Required(arrowO, "parts", "arrow"), "arrow.parts", allowMiss: false, tool: false);

        var props = new Dictionary<string, HeldProp>(StringComparer.Ordinal);
        foreach (var (id, n) in _r.Entries(Obj("props")))
        {
            var p = $"props.{id}";
            try
            {
                var o = _r.Obj(n, p);
                _r.OnlyKnown(o, p, "hand", "material", "parts");
                var hand = _r.Str(_r.Required(o, "hand", p), p + ".hand");
                if (hand is not ("main" or "off")) throw new FormatException($"{p}.hand: '{hand}' is not main|off");
                if (!id.StartsWith("prop.", StringComparison.Ordinal)) throw new FormatException($"{p}: a prop id starts with 'prop.'");
                props[id] = new HeldProp(id, hand, _r.Str(_r.Required(o, "material", p), p + ".material"),
                                         Parts(_r.Required(o, "parts", p), p + ".parts", allowMiss: false, tool: false), null);
            }
            catch (FormatException e)
            {
                Notice($"{p}: invalid: {e.Message}");
                props[id] = new HeldProp(id, "main", "unknown", new JsonArray(), e.Message);
            }
        }

        var phO = Obj("placeholder");
        _r.OnlyKnown(phO, "placeholder", "parts");
        var placeholder = Parts(_r.Required(phO, "parts", "placeholder"), "placeholder.parts", allowMiss: true, tool: false);

        var gripO = Obj("grip");
        _r.OnlyKnown(gripO, "grip", "offset", "pitchDeg");
        var grip = new GripFrame(Vec(_r.Required(gripO, "offset", "grip"), "grip.offset"),
                                 _r.Num(_r.Required(gripO, "pitchDeg", "grip"), "grip.pitchDeg"));

        var twoHand = _r.Map(Obj("twoHand"), "twoHand", (n, p) => TwoHand(_r.Str(n, p), p));
        var defaultHands = _r.IntMap(Obj("defaultHands"), "defaultHands");
        var holster = ReadHolster(Obj("holster"));
        HoldRow Row(JsonNode? n, string p)
        {
            var o = _r.Obj(n, p);
            _r.OnlyKnown(o, p, "pitch", "yaw");
            return new HoldRow(_r.Num(_r.Required(o, "pitch", p), p + ".pitch"), _r.Num(_r.Required(o, "yaw", p), p + ".yaw"));
        }
        var hold = _r.Map(Obj("hold"), "hold", Row);
        var holdVillager = _r.Map(Obj("holdVillager"), "holdVillager", Row);
        var cells = _r.List(_r.Required(root, "cells", ""), "cells", _r.Num);

        // v2 (WE1), read by its own parser so a refused grammar never adds a notice to the legacy catalog.
        var (v2, grammarWarning) = HeldV2Parser.Read(root, partsWarning);
        var cat = new WeaponModelsCatalog
        {
            Ladder = ladder, Families = families, Focus = focus, ArrowMaterial = arrowMat, Arrow = arrow, Props = props,
            Placeholder = placeholder, Grip = grip, TwoHand = twoHand, DefaultHandsMap = defaultHands, Holster = holster,
            Hold = hold, HoldVillager = holdVillager, Cells = cells,
            GrammarVersion = v2?.Version ?? 0,
            Chassis = v2?.ById ?? new Dictionary<string, ChassisRow>(StringComparer.Ordinal),
            ChassisRows = v2?.Rows ?? [], CellsV = v2?.CellsV, Hand = v2?.Hand, MissStamp = v2?.MissStamp ?? "",
            Parts = v2 is null ? null : parts, GrammarWarning = grammarWarning,
        };
        Lint(cat);
        cat.Notices = _r.Notices.ToArray();
        // The grammar's cross-checks need the whole catalog (the chassis rows AND the parts rows), so they run last and
        // only when everything parsed; any error refuses the composed path, every error listed in the one warning.
        if (cat.GrammarVersion > 0 && cat.Parts is not null && cat.GrammarWarning is null)
        {
            var errors = HeldGrammar.LintGrammar(cat);
            if (errors.Count > 0)
                cat.GrammarWarning = $"[looks] the held grammar is refused ({errors.Count} error(s)); items are drawn with the legacy models:\n  "
                                     + string.Join("\n  ", errors);
        }
        return cat;
    }

    private KitVec Vec(JsonNode? n, string path)
    {
        var a = _r.Arr(n, path);
        if (a.Count != 3) throw _r.Bad(path, "an [x, y, z] triple", n);
        return new KitVec(KitExpr.Eval(a[0], path + "[0]", null), KitExpr.Eval(a[1], path + "[1]", null), KitExpr.Eval(a[2], path + "[2]", null));
    }

    private LengthLadder ReadLadder(JsonObject o)
    {
        _r.OnlyKnown(o, "ladder", "lengths", "axis", "tolerance", "main", "minStepRatio");
        var axis = _r.StrMap(_r.Required(o, "axis", "ladder"), "ladder.axis");
        foreach (var (k, v) in axis.Where(kv => kv.Value is not ("x" or "y")))
            Notice($"ladder.axis.{k}: '{v}' is not x|y");
        return new LengthLadder(_r.NumMap(_r.Required(o, "lengths", "ladder"), "ladder.lengths"), axis,
                                _r.Num(_r.Required(o, "tolerance", "ladder"), "ladder.tolerance"),
                                _r.StrList(_r.Required(o, "main", "ladder"), "ladder.main"),
                                _r.Num(_r.Required(o, "minStepRatio", "ladder"), "ladder.minStepRatio"));
    }

    private HeldFamily ReadFamily(string name, HeldKind kind, JsonObject o, string path)
    {
        try
        {
            _r.OnlyKnown(o, path, "parts", "steps", "replaces", "signature", "focus");
            var arr = Parts(_r.Required(o, "parts", path), path + ".parts", allowMiss: false, tool: kind == HeldKind.Tool);
            var parts = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
            var dups = new List<string>();
            foreach (var p in arr.OfType<JsonObject>())
            {
                var id = (string)p["id"]!;
                if (!parts.TryAdd(id, p)) dups.Add(id);
            }
            // A part defined twice would make "which one" a file-order question: the family is invalid, as the
            // kit's duplicate piece is (spec 3.0).
            if (dups.Count > 0) throw new FormatException($"{path}.parts: '{string.Join("', '", dups.Distinct())}' defined more than once");
            var steps = new Dictionary<int, IReadOnlyList<string>>();
            foreach (var (k, v) in _r.Entries(_r.Obj(_r.Required(o, "steps", path), path + ".steps")))
            {
                if (k is not ("1" or "2" or "3" or "4")) throw new FormatException($"{path}.steps.{k}: steps are 1-4");
                steps[int.Parse(k, CultureInfo.InvariantCulture)] = _r.StrList(v, $"{path}.steps.{k}");
            }
            var replaces = new Dictionary<int, IReadOnlyList<(string, IReadOnlyList<string>)>>();
            foreach (var (k, v) in _r.Entries(_r.Obj(_r.Required(o, "replaces", path), path + ".replaces")))
            {
                if (k is not ("2" or "3" or "4")) throw new FormatException($"{path}.replaces.{k}: replacements happen at steps 2-4");
                var list = new List<(string, IReadOnlyList<string>)>();
                foreach (var (old, nn) in _r.Entries(_r.Obj(v, $"{path}.replaces.{k}")))
                    list.Add((old, nn is JsonArray ? _r.StrList(nn, $"{path}.replaces.{k}.{old}") : new[] { _r.Str(nn, $"{path}.replaces.{k}.{old}") }));
                replaces[int.Parse(k, CultureInfo.InvariantCulture)] = list;
            }
            var focus = o.TryGetPropertyValue("focus", out var fn) && _r.Bool(fn, path + ".focus");
            return new HeldFamily
            {
                Name = name, Kind = kind, Parts = parts, Steps = steps, Replaces = replaces,
                Signature = _r.StrList(_r.Required(o, "signature", path), path + ".signature"), HasFocus = focus,
            };
        }
        catch (FormatException e)
        {
            Notice($"{path}: invalid: {e.Message}");
            return new HeldFamily
            {
                Name = name, Kind = kind, Parts = new Dictionary<string, JsonObject>(), Steps = new Dictionary<int, IReadOnlyList<string>>(),
                Replaces = new Dictionary<int, IReadOnlyList<(string, IReadOnlyList<string>)>>(), Signature = Array.Empty<string>(),
                InvalidReason = e.Message,
            };
        }
    }

    private FocusTable ReadFocus(JsonObject o)
    {
        _r.OnlyKnown(o, "focus", "center", "shapes", "miss");
        var shapes = new Dictionary<string, JsonArray>(StringComparer.Ordinal);
        foreach (var (word, n) in _r.Entries(_r.Obj(_r.Required(o, "shapes", "focus"), "focus.shapes")))
        {
            try
            {
                shapes[word] = Parts(n, $"focus.shapes.{word}", allowMiss: false, tool: false);
            }
            catch (FormatException e)
            {
                // A broken focus is a missing focus: the word draws the marked focus (D21) and says why.
                Notice($"focus.shapes.{word}: invalid: {e.Message}");
            }
        }
        return new FocusTable(Vec(_r.Required(o, "center", "focus"), "focus.center"), shapes,
                              Parts(_r.Required(o, "miss", "focus"), "focus.miss", allowMiss: true, tool: false));
    }

    /// <summary>A two-hand mode string (spec 3.3): "hilt:&lt;x&gt;", "spaced:&lt;x&gt;" or "bow".</summary>
    private static TwoHandGrip TwoHand(string s, string path)
    {
        if (s == "bow") return new TwoHandGrip("bow", 0);
        var colon = s.IndexOf(':');
        if (colon > 0 && s[..colon] is "hilt" or "spaced"
            && double.TryParse(s[(colon + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var x))
            return new TwoHandGrip(s[..colon], x);
        throw new FormatException($"{WeaponModelsCatalog.FileName} {path}: '{s}' is not hilt:<x>, spaced:<x> or bow");
    }

    private HolsterTable ReadHolster(JsonObject o)
    {
        _r.OnlyKnown(o, "holster", "hip", "back", "hipAt", "backAt");
        return new HolsterTable(_r.StrList(_r.Required(o, "hip", "holster"), "holster.hip"),
                                _r.StrList(_r.Required(o, "back", "holster"), "holster.back"),
                                HolsterAt(_r.Str(_r.Required(o, "hipAt", "holster"), "holster.hipAt"), "holster.hipAt"),
                                HolsterAt(_r.Str(_r.Required(o, "backAt", "holster"), "holster.backAt"), "holster.backAt"));
    }

    /// <summary>"&lt;joint&gt;+(x,y,z) rot=(a,b,c)", the spec's own notation for a point in joint space.</summary>
    private static HolsterPoint HolsterAt(string s, string path)
    {
        FormatException Bad() => new($"{WeaponModelsCatalog.FileName} {path}: '{s}' is not <joint>+(x,y,z) rot=(a,b,c)");
        var plus = s.IndexOf("+(", StringComparison.Ordinal);
        var rot = s.IndexOf(" rot=(", StringComparison.Ordinal);
        if (plus <= 0 || rot < plus || !s.EndsWith(')')) throw Bad();
        KitVec Triple(string t)
        {
            var parts = t.Split(',');
            if (parts.Length != 3) throw Bad();
            var v = parts.Select(p => double.TryParse(p.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : double.NaN).ToArray();
            if (v.Any(double.IsNaN)) throw Bad();
            return new KitVec(v[0], v[1], v[2]);
        }
        var offText = s[(plus + 2)..rot];
        if (!offText.EndsWith(')')) throw Bad();
        return new HolsterPoint(s[..plus], Triple(offText[..^1]), Triple(s[(rot + 6)..^1]));
    }

    private static readonly string[] SpeciesKeys =
    {
        "id", "kind", "gen", "swatch", "material", "regions", "fuse", "op", "join", "ctrl", "prof", "sag", "caps", "superN",
        "flare", "frame", "ref", "center", "radii", "e", "rot", "half", "bevel", "taper", "sides", "radius", "halfDepth", "tip",
        "jitter", "spars", "thickness", "scallop", "count", "anchor", "lateral", "dir", "dirTo", "fanZ", "spreadDeg", "len",
        "bump", "falloff", "flat",
    };

    /// <summary>
    /// A held part list: every part a CBS species part with an id (a held recipe has no bones, so every part rides
    /// the root, and the builder sets it), a size, a centre where its kind has one, a held surface, and components
    /// that evaluate (no R: a held item is in tiles on every build). Tools never hum (section 4.3).
    /// </summary>
    private JsonArray Parts(JsonNode? n, string path, bool allowMiss, bool tool)
    {
        var arr = _r.Arr(n, path);
        if (arr.Count == 0) throw new FormatException($"{path}: at least one part");
        for (var i = 0; i < arr.Count; i++)
        {
            var p = $"{path}[{i}]";
            var o = _r.Obj(arr[i], p);
            _r.OnlyKnown(o, p, SpeciesKeys);
            _r.Str(_r.Required(o, "id", p), p + ".id");
            var kind = o.TryGetPropertyValue("kind", out var kn) ? _r.Str(kn, p + ".kind")
                     : o.TryGetPropertyValue("gen", out var gn) ? "gen:" + _r.Str(gn, p + ".gen")
                     : throw new FormatException($"{p}: a part names a kind (or a gen)");
            var sw = _r.Str(_r.Required(o, "swatch", p), p + ".swatch");
            if (!WeaponModelsCatalog.HeldSurfaces.Contains(sw) && !(allowMiss && sw is "miss" or "missDark"))
                throw new FormatException($"{p}.swatch: '{sw}' is not a held surface ({string.Join("|", WeaponModelsCatalog.HeldSurfaces)})");
            if (tool && sw == "hum") throw new FormatException($"{p}.swatch: tools never hum (section 4.3)");
            string? need = kind switch
            {
                "loft" => o.ContainsKey("ctrl") && o.ContainsKey("prof") ? null : "ctrl and prof",
                "blob" => o.ContainsKey("center") && o.ContainsKey("radii") ? null : "center and radii",
                "slab" => o.ContainsKey("center") && o.ContainsKey("half") ? null : "center and half",
                "facet" => o.ContainsKey("center") && o.ContainsKey("radius") ? null : "center and radius",
                "membrane" => o.ContainsKey("spars") && o.ContainsKey("thickness") ? null : "spars and thickness",
                "gen:clump" => new[] { "count", "anchor", "dir", "len", "radius" }.All(o.ContainsKey) ? null : "count, anchor, dir, len and radius",
                _ => throw new FormatException($"{p}.kind: '{kind}' is not loft|blob|slab|facet|membrane|clump"),
            };
            if (need is not null) throw new FormatException($"{p}: a {kind} needs {need}");
            foreach (var key in new[] { "center", "radii", "half", "rot", "dir" })
                if (o.TryGetPropertyValue(key, out var v)) Vec(v, $"{p}.{key}");
            foreach (var key in new[] { "ctrl", "anchor" })
                if (o.TryGetPropertyValue(key, out var v))
                {
                    var pts = _r.Arr(v, $"{p}.{key}");
                    for (var j = 0; j < pts.Count; j++) Vec(pts[j], $"{p}.{key}[{j}]");
                }
            if (o.TryGetPropertyValue("spars", out var sp))
            {
                var spars = _r.Arr(sp, p + ".spars");
                for (var j = 0; j < spars.Count; j++)
                {
                    var s = _r.Arr(spars[j], $"{p}.spars[{j}]");
                    for (var k = 0; k < s.Count; k++) Vec(s[k], $"{p}.spars[{j}][{k}]");
                }
            }
        }
        return arr;
    }

    // ---- lints --------------------------------------------------------------------------------------------

    private void Lint(WeaponModelsCatalog c)
    {
        foreach (var f in c.Families.Values.Where(f => f.InvalidReason is null))
        {
            var path = $"{f.Kind.ToString().ToLowerInvariant()}s.{f.Name}";
            for (var k = 1; k <= 4; k++)
                if (!f.Steps.ContainsKey(k)) Notice($"{path}.steps: step {k} is missing (every held family has steps 1-4)");
            var referenced = f.Steps.Values.SelectMany(x => x)
                .Concat(f.Replaces.Values.SelectMany(r => r.SelectMany(x => x.New.Prepend(x.Old)))).Concat(f.Signature).ToArray();
            foreach (var id in referenced.Distinct().Where(id => !f.Parts.ContainsKey(id)))
                Notice($"{path}: '{id}' is not one of its parts");
            // A part no step adds is dead weight in the file and, worse, a part someone tuned that no model shows.
            foreach (var id in f.Parts.Keys.Where(id => !referenced.Contains(id)))
                Notice($"{path}.parts: '{id}' is never added by a step or a replacement");
            for (var k = 2; k <= 4; k++)
                if (WeaponModelsCatalog.PartsAt(f, k - 1).SequenceEqual(WeaponModelsCatalog.PartsAt(f, k)))
                    Notice($"{path}: step {k} adds and replaces nothing (tier carries structure, D17)");
            foreach (var (k, reps) in f.Replaces)
            {
                var prior = WeaponModelsCatalog.PartsAt(f, k - 1);
                foreach (var (old, _) in reps.Where(r => !prior.Contains(r.Old)))
                    Notice($"{path}.replaces.{k}: '{old}' is not present before step {k}");
            }
            var final = WeaponModelsCatalog.PartsAt(f, 4);
            foreach (var s in f.Signature.Where(s => !final.Contains(s)))
                Notice($"{path}.signature: '{s}' is not on the step-4 model");
        }

        // D86: a hold row for every held family; a family with no row is a load error (spec 3.3).
        var held = c.Families.Keys.Concat(c.Props.Keys).Append("placeholder");
        foreach (var fam in held.Where(f => !c.Hold.ContainsKey(c.HoldRowFor(f))))
            Notice($"hold: no row '{c.HoldRowFor(fam)}' for the held family {fam}");
        foreach (var k in c.HoldVillager.Keys.Where(k => !c.Hold.ContainsKey(k)))
            Notice($"holdVillager.{k}: overrides a hold row that does not exist");

        var weapons = c.Families.Values.Where(f => f.Kind == HeldKind.Weapon).Select(f => f.Name).ToArray();
        foreach (var k in c.TwoHand.Keys.Where(k => !weapons.Contains(k)))
            Notice($"twoHand.{k}: not a weapon class");
        foreach (var (k, n) in c.DefaultHandsMap)
        {
            if (k != "*" && !weapons.Contains(k)) Notice($"defaultHands.{k}: not a weapon class");
            if (n is not (1 or 2)) Notice($"defaultHands.{k}: {n} hands");
        }
        if (!c.DefaultHandsMap.ContainsKey("*")) Notice("defaultHands: no '*' row for the classes not listed");
        // D50: every modelled class holsters exactly once, at the hip or on the back.
        foreach (var w in weapons)
        {
            var places = (c.Holster.Hip.Contains(w) ? 1 : 0) + (c.Holster.Back.Contains(w) ? 1 : 0);
            if (places != 1) Notice($"holster: {w} is in {places} holster lists (one: hip or back)");
        }
        foreach (var w in c.Holster.Hip.Concat(c.Holster.Back).Where(w => !weapons.Contains(w)))
            Notice($"holster: '{w}' is not a weapon class");

        // D11: a length for every class, and each main step at least minStepRatio times the last.
        foreach (var w in weapons.Where(w => !c.Ladder.Lengths.ContainsKey(w)))
            Notice($"ladder.lengths: no length for {w}");
        for (var i = 1; i < c.Ladder.Main.Count; i++)
        {
            if (!c.Ladder.Lengths.TryGetValue(c.Ladder.Main[i - 1], out var a) || !c.Ladder.Lengths.TryGetValue(c.Ladder.Main[i], out var b))
            {
                Notice($"ladder.main: {c.Ladder.Main[i - 1]} or {c.Ladder.Main[i]} has no length");
                continue;
            }
            if (b < a * c.Ladder.MinStepRatio - 1e-9)
                Notice($"ladder.main: {c.Ladder.Main[i]} ({LookConfigReader.F(b)}) is under {LookConfigReader.F(c.Ladder.MinStepRatio)} x {c.Ladder.Main[i - 1]} ({LookConfigReader.F(a)})");
        }
        if (c.Cells.Count != 3 || c.Cells.Any(x => x <= 0) || c.Cells[1] <= c.Cells[0] || c.Cells[2] <= c.Cells[1])
            Notice("cells: three positive cells, coarser at each LOD");
        foreach (var f in c.Families.Values.Where(f => f.HasFocus && f.Kind != HeldKind.Weapon))
            Notice($"{f.Name}: only a weapon carries a focus");
    }
}

/// <summary>
/// The v2 blocks of weapon-models.json (people spec 3.9.12.1; WE1): <c>grammarVersion</c>, <c>cellsV</c>, <c>hand</c>,
/// <c>chassis</c> and <c>signs</c>, parsed STRICTLY with a reader of their own, so a refused grammar costs the composed
/// path and nothing else (the legacy catalog, its notices and every legacy key are the HeldParser's, untouched).
///
/// ONE LAW PER AXIS (spec 14.1.5 WE1's done-when): the tier numbers of held items are the shared library's
/// (<c>gear-details.json</c> <c>tiers</c> and <c>finish</c>, read through TierQuality and FinishRow), so a tier block or
/// a tier-axis key written here, at the top or inside a chassis row, is a LOAD ERROR of the grammar: a second constant on
/// an axis is the bug the one table exists to prevent (VTL:230), and a notice would let it ship.
/// </summary>
internal static class HeldV2Parser
{
    internal sealed record V2(int Version, IReadOnlyList<ChassisRow> Rows, IReadOnlyDictionary<string, ChassisRow> ById,
                              HeldCellsV CellsV, HeldHand Hand, string MissStamp);

    /// <summary>The keys a chassis row may carry (spec 3.9.12.1, RW fixes 5, 10, 17, WE1's <c>root</c>).</summary>
    internal static readonly string[] ChassisKeys =
    [
        "stations", "slots", "mountOrder", "layers", "root", "businessEnd", "signBounds", "subOf", "hum", "display",
        "cartouche", "ornament", "edge", "ladder", "details", "firstPerson", "special",
    ];

    /// <summary>Words that would put a tier constant in this file: the seven tier axes and the two shared tier blocks.</summary>
    internal static bool IsTierWord(string key) => key is "tiers" or "finish" || GearGrammar.QNumber(key) > 0;

    public static (V2? Blocks, string? Warning) Read(JsonObject root, string? partsWarning)
    {
        if (!root.ContainsKey("grammarVersion") && !root.ContainsKey("chassis")) return (null, null);
        var file = WeaponModelsCatalog.FileName;
        try
        {
            foreach (var (key, _) in root)
                if (IsTierWord(key))
                    throw new FormatException($"{file} {key}: a tier constant in {file} (one law per axis: the tier and finish rows are gear-details.json's, read through TierQuality and FinishRow)");
            var r = new LookConfigReader(file);
            var version = r.Int(r.Required(root, "grammarVersion", ""), "grammarVersion");
            if (version < 1) throw new FormatException($"{file} grammarVersion: {version} (1 or more; 0 means no grammar)");
            var cv = r.Obj(r.Required(root, "cellsV", ""), "cellsV");
            Strict(cv, "cellsV", "cell", "ringMax", "ringSnap", "creaseDeg");
            var cellsV = new HeldCellsV(r.Num(r.Required(cv, "cell", "cellsV"), "cellsV.cell"), r.Int(r.Required(cv, "ringMax", "cellsV"), "cellsV.ringMax"),
                                        r.Int(r.Required(cv, "ringSnap", "cellsV"), "cellsV.ringSnap"), r.Num(r.Required(cv, "creaseDeg", "cellsV"), "cellsV.creaseDeg"));
            if (cellsV.Cell <= 0 || cellsV.RingMax < 3 || cellsV.RingSnap < 1 || cellsV.CreaseDeg <= 0)
                throw new FormatException($"{file} cellsV: a positive cell and crease angle, a ring cap of at least 3 and a snap of at least 1");
            var ho = r.Obj(r.Required(root, "hand", ""), "hand");
            Strict(ho, "hand", "width", "margin");
            var hand = new HeldHand(r.Num(r.Required(ho, "width", "hand"), "hand.width"), r.Num(r.Required(ho, "margin", "hand"), "hand.margin"));
            if (hand.Width <= 0 || hand.Margin < 0) throw new FormatException($"{file} hand: a positive width and a margin of 0 or more");
            var so = r.Obj(r.Required(root, "signs", ""), "signs");
            Strict(so, "signs", "missStamp");
            var missStamp = r.Str(r.Required(so, "missStamp", "signs"), "signs.missStamp");

            var rows = new List<ChassisRow>();
            var byId = new Dictionary<string, ChassisRow>(StringComparer.Ordinal);
            foreach (var (id, n) in r.Entries(r.Obj(r.Required(root, "chassis", ""), "chassis")))
            {
                var row = ReadChassis(id, r.Obj(n, "chassis." + id), "chassis." + id, r);
                rows.Add(row);
                byId[id] = row;
            }
            if (rows.Count == 0) throw new FormatException($"{file} chassis: no chassis row");
            var v2 = new V2(version, rows, byId, cellsV, hand, missStamp);
            // A parts family that would not load refuses the composed path with its own warning; no parts at all
            // (Parse(json) alone) is not a refusal, only an unavailable grammar (GrammarAvailable is false).
            return (v2, partsWarning);
        }
        catch (FormatException e)
        {
            return (null, $"[looks] the held grammar's blocks of {file} would not load ({e.Message}), so items are drawn with the legacy models");
        }
    }

    private static ChassisRow ReadChassis(string id, JsonObject o, string p, LookConfigReader r)
    {
        // The chassis's own 'ornament' block (its regions) is a region table, not the ornament tier rung: only a key the
        // row does not know AND that names a tier axis or block is the second law this refuses.
        foreach (var (key, _) in o)
            if (IsTierWord(key) && Array.IndexOf(ChassisKeys, key) < 0)
                throw new FormatException($"{WeaponModelsCatalog.FileName} {p}.{key}: a tier constant in a chassis row (one law per axis: the tier rows are gear-details.json's)");
        Strict(o, p, ChassisKeys);
        if (!WeaponPartsConfig.IsWord(id, allowDot: false)) throw new FormatException($"{WeaponModelsCatalog.FileName} {p}: '{id}' is not a chassis word");
        IReadOnlyList<string> Words(string key, bool required = true)
        {
            if (!o.TryGetPropertyValue(key, out var n)) return required ? throw new FormatException($"{WeaponModelsCatalog.FileName} {p}.{key}: missing (a chassis row is well formed, T77)") : [];
            return r.StrList(n, $"{p}.{key}");
        }
        var stations = Words("stations");
        var slots = Words("slots");
        var mountOrder = Words("mountOrder");
        var layerOf = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (layer, ln) in r.Entries(r.Obj(r.Required(o, "layers", p), p + ".layers")))
        {
            if (!HeldGrammar.SlotLayers.Contains(layer))
                throw new FormatException($"{WeaponModelsCatalog.FileName} {p}.layers.{layer}: not a slot layer ({string.Join(", ", HeldGrammar.SlotLayers)}; finish and flair are stages, never a slot's home)");
            foreach (var slot in r.StrList(ln, $"{p}.layers.{layer}"))
                if (!layerOf.TryAdd(slot, layer))
                    throw new FormatException($"{WeaponModelsCatalog.FileName} {p}.layers: slot '{slot}' is in two layers");
        }
        var ro = r.Obj(r.Required(o, "root", p), p + ".root");
        Strict(ro, p + ".root", "anchor", "x");
        var rootX = r.Required(ro, "x", p + ".root");
        var atHand = rootX is JsonValue xv && xv.GetValueKind() == JsonValueKind.String;
        if (atHand && r.Str(rootX, p + ".root.x") != "hand")
            throw new FormatException($"{WeaponModelsCatalog.FileName} {p}.root.x: 'hand' or a number of tiles");
        var root = new HeldRoot(r.Str(r.Required(ro, "anchor", p + ".root"), p + ".root.anchor"), atHand, atHand ? 0 : r.Num(rootX, p + ".root.x"));

        HeldRegion? Region(string key)
        {
            if (!o.TryGetPropertyValue(key, out var n) || n is null) return null;
            var ko = r.Obj(n, $"{p}.{key}");
            Strict(ko, $"{p}.{key}", "part", "face", "s");
            var (s0, s1) = Span(ko, $"{p}.{key}", r);
            return new HeldRegion(r.Str(r.Required(ko, "part", $"{p}.{key}"), $"{p}.{key}.part"),
                                  ko.TryGetPropertyValue("face", out var f) ? r.Str(f, $"{p}.{key}.face") : null, s0, s1);
        }
        var co = r.Obj(r.Required(o, "cartouche", p), p + ".cartouche");
        Strict(co, p + ".cartouche", "part", "face", "s", "R");
        var (c0, c1) = Span(co, p + ".cartouche", r);
        var cartouche = new HeldCartouche(r.Str(r.Required(co, "part", p + ".cartouche"), p + ".cartouche.part"),
                                          co.TryGetPropertyValue("face", out var cf) ? r.Str(cf, p + ".cartouche.face") : null,
                                          c0, c1, r.Num(r.Required(co, "R", p + ".cartouche"), p + ".cartouche.R"));
        HeldOrnament? ornament = null;
        if (o.TryGetPropertyValue("ornament", out var on) && on is not null)
        {
            var oo = r.Obj(on, p + ".ornament");
            // No borderInset (WE1-fix): the border's inset and period are the shared engrave row's params.held (T54, one
            // key per fact), read by the composer; a chassis that re-typed them could disagree with the row armor reads.
            Strict(oo, p + ".ornament", "border", "borderMotif", "borderRole", "band", "field");
            (HeldRegion? Region, IReadOnlyList<string> Motifs, string Role) Zone(string key)
            {
                if (!oo.TryGetPropertyValue(key, out var zn) || zn is null) return (null, [], "");
                var zo = r.Obj(zn, $"{p}.ornament.{key}");
                Strict(zo, $"{p}.ornament.{key}", "part", "face", "s", "motifs", "role");
                var (z0, z1) = Span(zo, $"{p}.ornament.{key}", r);
                var motifs = r.StrList(r.Required(zo, "motifs", $"{p}.ornament.{key}"), $"{p}.ornament.{key}.motifs");
                foreach (var m in motifs)
                    if (GearGrammar.MotifFamilyOf(m) is null)
                        throw new FormatException($"{WeaponModelsCatalog.FileName} {p}.ornament.{key}.motifs: '{m}' is not one of the 12 motifs");
                var role = r.Str(r.Required(zo, "role", $"{p}.ornament.{key}"), $"{p}.ornament.{key}.role");
                return (new HeldRegion(r.Str(r.Required(zo, "part", $"{p}.ornament.{key}"), $"{p}.ornament.{key}.part"),
                                       zo.TryGetPropertyValue("face", out var zf) ? r.Str(zf, $"{p}.ornament.{key}.face") : null, z0, z1),
                        motifs, role);
            }
            var band = Zone("band");
            var field = Zone("field");
            var borderMotif = oo.TryGetPropertyValue("borderMotif", out var bm) ? r.Str(bm, p + ".ornament.borderMotif") : "line";
            if (GearGrammar.MotifFamilyOf(borderMotif) is null)
                throw new FormatException($"{WeaponModelsCatalog.FileName} {p}.ornament.borderMotif: '{borderMotif}' is not one of the 12 motifs");
            ornament = new HeldOrnament(r.Str(r.Required(oo, "border", p + ".ornament"), p + ".ornament.border"), band.Region, field.Region)
            {
                BorderMotif = borderMotif,
                BorderRole = oo.TryGetPropertyValue("borderRole", out var br) ? r.Str(br, p + ".ornament.borderRole") : "ink.mid",
                BandMotifs = band.Motifs, BandRole = band.Role, FieldMotifs = field.Motifs, FieldRole = field.Role,
            };
        }
        var ladder = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var (slot, ln) in r.Entries(r.Obj(r.Required(o, "ladder", p), p + ".ladder")))
        {
            var cells = r.StrList(ln, $"{p}.ladder.{slot}");
            if (cells.Count != GearGrammar.MaxTier)
                throw new FormatException($"{WeaponModelsCatalog.FileName} {p}.ladder.{slot}: four cells, one per tier (T1-T4)");
            foreach (var c in cells)
                if (c != HeldGrammar.SignatureRung && !WeaponPartsConfig.IsWord(c))
                    throw new FormatException($"{WeaponModelsCatalog.FileName} {p}.ladder.{slot}: '{c}' is not a kind word or {HeldGrammar.SignatureRung}");
            ladder[slot] = cells;
        }
        var details = new List<HeldBinding>();
        var da = r.Arr(r.Required(o, "details", p), p + ".details");
        for (var i = 0; i < da.Count; i++)
            details.Add(WeaponPartsConfig.ParseBinding(WeaponModelsCatalog.FileName, r.Obj(da[i], $"{p}.details[{i}]"), $"{p}.details[{i}]", r));
        var fo = r.Obj(r.Required(o, "firstPerson", p), p + ".firstPerson");
        Strict(fo, p + ".firstPerson", "show", "hide");
        var firstPerson = new HeldFirstPerson(r.StrList(r.Required(fo, "show", p + ".firstPerson"), p + ".firstPerson.show"),
                                              r.StrList(r.Required(fo, "hide", p + ".firstPerson"), p + ".firstPerson.hide"));
        HeldBusinessEnd? businessEnd = null;
        if (o.TryGetPropertyValue("businessEnd", out var ben) && ben is not null)
        {
            var bo = r.Obj(ben, p + ".businessEnd");
            Strict(bo, p + ".businessEnd", "fromStation", "slots");
            businessEnd = new HeldBusinessEnd(r.Str(r.Required(bo, "fromStation", p + ".businessEnd"), p + ".businessEnd.fromStation"),
                                              r.StrList(r.Required(bo, "slots", p + ".businessEnd"), p + ".businessEnd.slots"));
        }
        HeldSignBounds? signBounds = null;
        if (o.TryGetPropertyValue("signBounds", out var sbn) && sbn is not null)
        {
            var sb = r.Obj(sbn, p + ".signBounds");
            Strict(sb, p + ".signBounds", "depth", "elong", "inner", "maxPerWord");
            (double, double) Pair(string k)
            {
                var a = r.Arr(r.Required(sb, k, p + ".signBounds"), $"{p}.signBounds.{k}");
                if (a.Count != 2) throw r.Bad($"{p}.signBounds.{k}", "[min, max]", a);
                return (r.Num(a[0], $"{p}.signBounds.{k}[0]"), r.Num(a[1], $"{p}.signBounds.{k}[1]"));
            }
            signBounds = new HeldSignBounds(Pair("depth"), Pair("elong"), Pair("inner"), r.Int(r.Required(sb, "maxPerWord", p + ".signBounds"), p + ".signBounds.maxPerWord"));
        }
        return new ChassisRow(id, stations, slots, mountOrder, layerOf, Region("hum"), Region("display"), cartouche, ornament,
                              Region("edge"), ladder, details, firstPerson)
        {
            BusinessEnd = businessEnd,
            SignBounds = signBounds,
            SubOf = o.TryGetPropertyValue("subOf", out var sub) ? r.Str(sub, p + ".subOf") : null,
            Root = root,
            Special = o.TryGetPropertyValue("special", out var spn) ? r.StrList(spn, p + ".special") : [],
        };
    }

    private static (double S0, double S1) Span(JsonObject o, string p, LookConfigReader r)
    {
        var a = r.Arr(r.Required(o, "s", p), p + ".s");
        if (a.Count != 2) throw r.Bad(p + ".s", "[s0, s1]", a);
        var s0 = r.Num(a[0], p + ".s[0]");
        var s1 = r.Num(a[1], p + ".s[1]");
        if (s0 < 0 || s1 > 1 || s1 <= s0) throw new FormatException($"{WeaponModelsCatalog.FileName} {p}.s: 0 <= s0 < s1 <= 1 (part-local)");
        return (s0, s1);
    }

    private static void Strict(JsonObject o, string p, params string[] known)
    {
        foreach (var (k, _) in o)
            if (!LookConfigReader.IsProse(k) && Array.IndexOf(known, k) < 0)
                throw new FormatException($"{WeaponModelsCatalog.FileName} {LookConfigReader.Join(p, k)}: an unknown key in the held grammar's blocks (they are strict; known: {string.Join(", ", known)})");
    }
}
