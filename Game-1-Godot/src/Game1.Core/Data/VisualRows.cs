using System.Text.Json.Nodes;

namespace Game1.Core.Data;

/// <summary>One semantic's complete visual identity. Hue is never the only channel.</summary>
public sealed class VisualRow
{
    public string Key = "";
    public (int R, int G, int B) Hue;
    /// <summary>Non-hue identity channel: survives desaturation, colourblindness, and dark-on-dark.
    /// Also the only thing that can separate slashing / piercing / crushing, which share a hue by design.</summary>
    public string Shape = "";
    /// <summary>Direction signature — the second channel. Resolves green-regen (up) vs green-poison (down).</summary>
    public string Motion = "";
    /// <summary>pressure / deliberate / structure / volatile — seeds axis defaults before per-tag modulators.</summary>
    public string Archetype = "";
    /// <summary>The decorator this theme accretes by default.</summary>
    public string Sibling = "";
    /// <summary>Argmax weight. Riders sit below 1.0 so they tint but never win as the body.</summary>
    public double Rank = 1.0;

    /// <summary>
    /// "presentation" or "damage" (VISUAL_ASSET_SYSTEM.md 4.2, VS1). Only presentation rows enter a body's or a
    /// piece of gear's element set (<see cref="VisualRows.ResolveSet"/>); damage rows (physical and its three
    /// subtypes) reach effects only, so a plain sword or a plain wolf looks plain. A row that declares nothing is
    /// presentation, the class every row had before the field existed; <see cref="VisualRows.Resolve"/> never reads
    /// it, so the argmax every shipped reader calls is unchanged.
    /// </summary>
    public string Class = VisualRows.PresentationClass;

    /// <summary>True for the marked-failure row, so callers can assert on it in tests.</summary>
    public bool IsMiss;
}

/// <summary>
/// What a shape WORD means geometrically, in numbers the renderers can draw.
///
/// Three separate hardcoded C# tables used to interpret the same words — SkillGrammar's silhouette,
/// ImpactBurst's rim, SweptAttack's blade profile — and they drifted: eight of the 26 words the rows
/// actually ship (cracked, drag, drooped, droplet, missing, rounded, starburst, tendril) were in NONE
/// of them, so six statuses and the MISS row had a loud hue and no silhouette at all. That is the
/// hue-is-the-only-channel failure this whole table exists to end, reintroduced one layer down.
///
/// Two conventions are baked into the numbers, not into any one consumer:
///   • <see cref="Facets"/> 0 means SMOOTH. A consumer that needs a concrete ring resolution
///     substitutes its own smooth default rather than drawing a 0-gon.
///   • <see cref="Serration"/> is on the impact-rim scale (0 to 0.35). A swept blade edge reads at
///     roughly a third of it — the sweep table used 0.055 where the burst used 0.15 — so the sweep
///     consumer scales this value instead of reading it raw.
/// </summary>
public sealed class ShapeProfile
{
    public string Name = "";
    /// <summary>Ring resolution / segment count. 0 = smooth.</summary>
    public int Facets;
    /// <summary>Rim wave amplitude. 0 = clean.</summary>
    public float Ripple;
    public int RippleFreq;
    /// <summary>How many spurs an impact throws.</summary>
    public int Streaks;
    /// <summary>How ragged a rim or edge is.</summary>
    public float Serration;

    /// <summary>
    /// How ragged the same word is on a SWEPT BLADE EDGE, authored separately from
    /// <see cref="Serration"/> rather than derived from it.
    ///
    /// The first cut of this block folded the sweep renderer's table into the impact renderer's and
    /// reconciled the two with one guessed multiplier. That changed ten of the eighteen words that
    /// already worked, and one of them changed in KIND: `crescent` was authored at exactly zero so
    /// the classic slash reads as a clean edge, and a multiplier cannot turn a non-zero burst rim
    /// into a zero blade edge. Two authored columns can say what one column and a factor cannot.
    /// </summary>
    public float EdgeSerration;
    /// <summary>How many ribs a swept blade draws.</summary>
    public int Ribs;
    /// <summary>How wide the swept front is. 1.0 is neutral.</summary>
    public float FrontWidth = 1f;

    /// <summary>True when this is the answer to an UNKNOWN word, not a profile the file authored.
    /// It carries the deliberately-wrong `missing` numbers so an unhandled shape is visible on
    /// screen instead of blending in as a plausible default.</summary>
    public bool IsFallback;
}

/// <summary>
/// THE ROWS ARE THE PRODUCT. A row per enum value over a closed vocabulary buys every visual that
/// semantic ever needs, at zero per-instance cost — which is what lets content scale without art
/// scaling with it. The grammar downstream is only the delivery mechanism.
///
/// This replaces three divergent, case-sensitive, first-tag-wins colour lookups. Measured against
/// shipped content before it was written:
///   • `Physical`, `SLASHING`, `Single`, `BURN` appear in item effectTags — a case-sensitive lookup
///     drops all of them to a generic fallback.
///   • `ice` and `frost` both ship (canonical is `frost`), and `water` ships while appearing in no
///     palette at all.
///   • first-tag-wins made a [physical, fire] weapon render white.
///
/// Resolution is ARGMAX, not first match: each candidate scores rank × position weight, so tag order
/// biases but never dictates, and riders (lightning / chaos / energy) can tint without hijacking the
/// body. Deterministic: ties break toward the earliest tag.
/// </summary>
public sealed class VisualRows
{
    private readonly Dictionary<string, VisualRow> _rows = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _aliases = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ShapeProfile> _shapes = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _precedence = new();

    /// <summary>The two row classes (VAS 4.2). Every other word in a row's `class` loads as presentation and is
    /// listed in <see cref="ClassNotices"/>: a typo must not silently move an element into the damage family.</summary>
    public const string PresentationClass = "presentation";
    public const string DamageClass = "damage";

    public bool Loaded { get; private set; }

    /// <summary>The file's `precedence` list, canonical keys in declared order (VS1). It breaks equal ranks in
    /// <see cref="ResolveSet"/>; <see cref="Resolve"/> keeps its own tag-position tie-break, untouched.</summary>
    public IReadOnlyList<string> Precedence => _precedence;

    /// <summary>One line per row whose `class` is neither word, and per precedence entry that names no row.</summary>
    public IReadOnlyList<string> ClassNotices => _classNotices;
    private readonly List<string> _classNotices = new();

    /// <summary>False when the file carried no `shapes` section and the built-in defaults are in
    /// use — the same signal <see cref="Loaded"/> gives for a rows file that would not parse.</summary>
    public bool ShapesLoaded { get; private set; }

    public VisualRow Miss { get; private set; } = new()
    {
        Key = "MISS", Hue = (255, 0, 255), Shape = "missing", Motion = "none",
        Archetype = "volatile", Sibling = "none", Rank = 0, IsMiss = true,
    };

    /// <summary>The answer for a shape word no one authored. Same numbers as the `missing` entry,
    /// flagged — so it reads as broken on screen AND a test can catch it, which the three switch
    /// statements this replaces could do neither of.</summary>
    private ShapeProfile _shapeFallback = BuiltInMissingShape();

    public IReadOnlyCollection<string> Keys => _rows.Keys;

    /// <summary>
    /// The keys of the `elements` block alone, in declared order (P0-3). <see cref="Keys"/> mixes elements and
    /// statuses in one table (StatusAura resolves both through one lookup), so it cannot say which words are
    /// ELEMENTS. The modifier stack's `when.element: "any"` reads this list, filtered to the presentation class, so a
    /// new element is one row here and reaches every `any` row with no other edit, while a status ("burn") never
    /// counts as an element and the damage family never fires a presentation row.
    /// </summary>
    public IReadOnlyList<string> ElementKeys => _elementKeys;
    private readonly List<string> _elementKeys = new();

    public IReadOnlyDictionary<string, ShapeProfile> Shapes => _shapes;

    public void Load(string contentRoot)
    {
        var path = Path.Combine(contentRoot, "Definitions.JSON", "visual-rows.json");
        try
        {
            var root = JsonNode.Parse(File.ReadAllText(path))!.AsObject();

            if (root.TryGetPropertyValue("aliases", out var al) && al is JsonObject aliases)
                foreach (var (k, v) in aliases)
                    if (v is JsonValue av && av.TryGetValue<string>(out var target))
                        _aliases[k] = target;

            // Elements and statuses share one lookup: StatusAura resolves a status id through the
            // same Resolve() an element goes through, so they must live in the same table.
            //
            // Elements are loaded first and WIN any shared key. `poison` and `shield` are both a
            // damage type and a status; they are one visual identity, and the element row carries the
            // body rank. Letting statuses overwrite them silently demoted poison from a body to a
            // rider, which changed what a [poison, fire] weapon resolves to.
            foreach (var block in new[] { "elements", "statuses" })
                if (root.TryGetPropertyValue(block, out var el) && el is JsonObject rows)
                    foreach (var (k, v) in rows)
                        if (v is JsonObject o && !_rows.ContainsKey(k))
                        {
                            _rows[k] = ParseRow(k, o);
                            if (block == "elements") _elementKeys.Add(k);
                            if (_rows[k].Class is not (PresentationClass or DamageClass))
                            {
                                _classNotices.Add($"row '{k}' has class '{_rows[k].Class}', which is neither '{PresentationClass}' nor '{DamageClass}'; it loads as {PresentationClass}");
                                _rows[k].Class = PresentationClass;
                            }
                        }

            if (root.TryGetPropertyValue("miss", out var m) && m is JsonObject mo)
            {
                var miss = ParseRow("MISS", mo);
                miss.IsMiss = true;
                Miss = miss;
            }

            // Shape geometry. `_note` is documentation for the next person and is not an entry.
            if (root.TryGetPropertyValue("shapes", out var sh) && sh is JsonObject shapes)
                foreach (var (k, v) in shapes)
                    if (v is JsonObject o && !k.StartsWith('_'))
                        _shapes[k] = ParseShape(k, o);

            // The element precedence (VS1). Read after the rows so each entry is canonicalised through the same
            // aliases and lookup a tag goes through, and an entry that names no row is reported, never kept.
            if (root.TryGetPropertyValue("precedence", out var pr) && pr is JsonArray order)
                foreach (var e in order)
                {
                    var word = e is JsonValue ev && ev.TryGetValue<string>(out var w) ? w : null;
                    var key = word is null ? null : Canonical(word);
                    if (key is null) _classNotices.Add($"precedence entry '{e?.ToJsonString()}' names no row");
                    else if (!_precedence.Contains(key, StringComparer.OrdinalIgnoreCase)) _precedence.Add(key);
                }

            Loaded = _rows.Count > 0;
            ShapesLoaded = _shapes.Count > 0;
        }
        catch
        {
            Loaded = false;
        }

        // An older file with no `shapes` section must degrade, not crash: seed enough to draw with
        // and leave ShapesLoaded false, exactly as an unparseable rows file leaves Loaded false while
        // Miss stays usable.
        if (_shapes.Count == 0) SeedBuiltInShapes();

        // The fallback always carries whatever `missing` actually says, so tuning the deliberately
        // wrong look in one place tunes it for unknown words too.
        if (_shapes.TryGetValue("missing", out var authored))
            _shapeFallback = new ShapeProfile
            {
                Name = authored.Name,
                Facets = authored.Facets,
                Ripple = authored.Ripple,
                RippleFreq = authored.RippleFreq,
                Streaks = authored.Streaks,
                Serration = authored.Serration,
                EdgeSerration = authored.EdgeSerration,
                Ribs = authored.Ribs,
                FrontWidth = authored.FrontWidth,
                IsFallback = true,
            };
    }

    private static VisualRow ParseRow(string key, JsonObject o)
    {
        (int, int, int) hue = (255, 0, 255);
        if (o.TryGetPropertyValue("hue", out var h) && h is JsonArray a && a.Count >= 3)
            hue = ((int)a[0]!.GetValue<double>(), (int)a[1]!.GetValue<double>(), (int)a[2]!.GetValue<double>());

        static string S(JsonObject src, string k) =>
            src.TryGetPropertyValue(k, out var v) && v is JsonValue jv && jv.TryGetValue<string>(out var s) ? s : "";

        var rank = 1.0;
        if (o.TryGetPropertyValue("rank", out var r) && r is JsonValue rv && rv.TryGetValue<double>(out var rd))
            rank = rd;

        return new VisualRow
        {
            Key = key,
            Hue = hue,
            Shape = S(o, "shape"),
            Motion = S(o, "motion"),
            Archetype = S(o, "archetype"),
            Sibling = S(o, "sibling"),
            Rank = rank,
            Class = o.ContainsKey("class") ? S(o, "class") : PresentationClass,
        };
    }

    private static ShapeProfile ParseShape(string name, JsonObject o)
    {
        static double N(JsonObject src, string k, double fallback) =>
            src.TryGetPropertyValue(k, out var v) && v is JsonValue jv && jv.TryGetValue<double>(out var d)
                ? d : fallback;

        return new ShapeProfile
        {
            Name = name,
            Facets = (int)N(o, "facets", 0),
            Ripple = (float)N(o, "ripple", 0),
            RippleFreq = (int)N(o, "rippleFreq", 0),
            Streaks = (int)N(o, "streaks", 0),
            Serration = (float)N(o, "serration", 0),
            EdgeSerration = (float)N(o, "edgeSerration", 0),
            Ribs = (int)N(o, "ribs", 0),
            FrontWidth = (float)N(o, "frontWidth", 1.0),
        };
    }

    /// <summary>The smooth default and the marked failure — the two a renderer cannot do without.
    /// Deliberately not the whole vocabulary: a file with no `shapes` section SHOULD look wrong
    /// rather than quietly approximate 26 words from code.</summary>
    private void SeedBuiltInShapes()
    {
        _shapes["rounded"] = new ShapeProfile { Name = "rounded", Streaks = 3, Ribs = 3, FrontWidth = 1f };

        // `missing` is a word the rows really use, so the entry itself is authored, not a fallback.
        // Only the answer to an UNKNOWN word carries the flag.
        var missing = BuiltInMissingShape();
        missing.IsFallback = false;
        _shapes["missing"] = missing;
    }

    private static ShapeProfile BuiltInMissingShape() => new()
    {
        Name = "missing", Facets = 3, Ripple = 0.30f, RippleFreq = 7, Streaks = 9,
        Serration = 0.35f, EdgeSerration = 0.12f, Ribs = 9, FrontWidth = 2.2f, IsFallback = true,
    };

    /// <summary>
    /// The geometry for a shape word. An unknown word returns the `missing` numbers marked
    /// <see cref="ShapeProfile.IsFallback"/> — never a plausible default, for the same reason
    /// <see cref="Resolve"/> returns a magenta row rather than guessing a colour. The three switch
    /// statements this replaces each fell through to something reasonable-looking, which is why
    /// eight shipped words went unnoticed for as long as they did.
    /// </summary>
    public ShapeProfile ShapeFor(string? shape)
    {
        if (string.IsNullOrWhiteSpace(shape)) return _shapeFallback;
        return _shapes.TryGetValue(shape.Trim(), out var p) ? p : _shapeFallback;
    }

    /// <summary>Canonical key for a tag: case-insensitive, alias-resolved. Null if there is no row.</summary>
    public string? Canonical(string tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        var t = tag.Trim();
        if (_aliases.TryGetValue(t, out var aliased)) t = aliased;
        return _rows.TryGetValue(t, out var row) ? row.Key : null;
    }

    public bool TryGet(string tag, out VisualRow row)
    {
        var key = Canonical(tag);
        if (key is not null) return _rows.TryGetValue(key, out row!);
        row = Miss;
        return false;
    }

    /// <summary>
    /// The winning row for a tag set. Earlier tags weigh more (4/3/2/1, the documented precedence)
    /// but a rider can never outrank a body, so order biases without dictating. Returns the marked
    /// failure row when nothing matches — a miss must be VISIBLE, never a plausible default.
    /// </summary>
    public VisualRow Resolve(IEnumerable<string>? tags)
    {
        if (tags is null) return Miss;

        VisualRow? best = null;
        var bestRank = double.NegativeInfinity;
        var bestWeight = double.NegativeInfinity;
        var i = 0;

        foreach (var tag in tags)
        {
            // Position biases WITHIN a rank; it must never cross ranks. Multiplying rank by position
            // looked reasonable and was wrong: a rank-0.5 rider at index 0 scored 2.0 while a
            // rank-1.0 body at index 3 scored 1.0, so riders hijacked the body on any tag list longer
            // than three — and `physical` first still beat a real element, which is the precise bug
            // this table was built to kill. Rank is lexicographically dominant now.
            var weight = i switch { 0 => 4.0, 1 => 3.0, 2 => 2.0, _ => 1.0 };
            i++;
            if (!TryGet(tag, out var row) || row.IsMiss) continue;

            if (row.Rank > bestRank || (row.Rank == bestRank && weight > bestWeight))
            {
                bestRank = row.Rank;
                bestWeight = weight;
                best = row;
            }
        }

        return best ?? Miss;
    }

    /// <summary>
    /// THE ELEMENT SET (VISUAL_ASSET_SYSTEM.md 4.2; FOLD_IN 3.1 EntityFacts; VS1). <see cref="Resolve"/> keeps ONE
    /// winner and drops every rider, breaking ties by tag position; the modifier stack needs every element with a
    /// share, because a rider must contribute (a frost wolf with a lightning rider shows both, frost first) and
    /// because tag order is an accident of authoring, never a design. Resolve stays exactly as it is: every
    /// shipped reader calls it, and the stack is the only caller of this method.
    ///
    /// The law, for the rows of one class set:
    ///   * each tag goes through <see cref="Canonical"/> (case, aliases: ice is frost), and a row counts once
    ///     however many tags name it (the stack's dedup rule: a frost tag and a Frost name word are one frost);
    ///   * the primary is the highest rank; equal ranks are broken by the file's `precedence` list, and a row
    ///     the list does not name sorts after every listed row by its key (ordinal), with a notice: still never
    ///     by tag order, so a reordered tag list gives bit-equal shares;
    ///   * the primary's share is 1; a rider's is (its rank / the primary's rank) x <paramref name="riderFactor"/>,
    ///     a global factor below 1 (visual-modifiers.json `riderFactor`), so a rider never equals the primary
    ///     even at equal rank;
    ///   * the LEAN GATE: an element whose own hue has HSV saturation below <paramref name="leanMinSaturation"/>
    ///     (today's BodyResolver.Leans predicate over the 0..255 channels, creature-bodies.json
    ///     shading.leanMinSaturation, passed in by the caller so the number keeps its one home) keeps its share
    ///     for every other channel but has colour share 0: a near-white row cannot lean a palette, yet its
    ///     shape and accretion rows still fire.
    ///
    /// <see cref="ElementSet.Presentation"/> applies the law to presentation rows only, the set bodies and gear
    /// read; <see cref="ElementSet.ForEffects"/> applies it to every row, damage rows included, the set effects
    /// read (VS10). An unresolved tag is listed, never guessed. Deterministic: no RNG, no clock, no tag order.
    /// </summary>
    public ElementSet ResolveSet(IEnumerable<string>? tags, double riderFactor, double leanMinSaturation = 0)
    {
        if (!(riderFactor > 0 && riderFactor < 1))
            throw new ArgumentOutOfRangeException(nameof(riderFactor), riderFactor,
                "the rider factor must lie in (0, 1): at 1 a rider would equal the primary, at 0 it would be dropped (VAS 4.2)");

        var seen = new List<VisualRow>();
        var unresolved = new List<string>();
        if (tags is not null)
            foreach (var tag in tags)
            {
                if (string.IsNullOrWhiteSpace(tag)) continue;
                if (!TryGet(tag, out var row) || row.IsMiss) { unresolved.Add(tag); continue; }
                if (!seen.Any(r => ReferenceEquals(r, row))) seen.Add(row);
            }

        var notices = new List<string>();
        foreach (var r in seen)
            if (IndexOf(r.Key) < 0)
                notices.Add($"element '{r.Key}' is not in visual-rows.json precedence; an equal-rank tie with it is broken by name");

        return new ElementSet(
            Law(seen.Where(r => r.Class == PresentationClass), riderFactor, leanMinSaturation),
            Law(seen, riderFactor, leanMinSaturation),
            unresolved, notices);
    }

    private int IndexOf(string key)
    {
        for (var i = 0; i < _precedence.Count; i++)
            if (string.Equals(_precedence[i], key, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    private IReadOnlyList<ElementShare> Law(IEnumerable<VisualRow> rows, double riderFactor, double leanMinSaturation)
    {
        // Rank first (descending), then the declared precedence, then the key for an undeclared row: a total
        // order that never consults the tag list.
        var ordered = rows
            .OrderByDescending(r => r.Rank)
            .ThenBy(r => IndexOf(r.Key) is var i && i >= 0 ? i : int.MaxValue)
            .ThenBy(r => r.Key, StringComparer.Ordinal)
            .ToList();
        var list = new List<ElementShare>(ordered.Count);
        for (var i = 0; i < ordered.Count; i++)
        {
            var r = ordered[i];
            var share = i == 0 ? 1.0 : r.Rank / ordered[0].Rank * riderFactor;
            var colour = Saturation(r) < (float)leanMinSaturation ? 0.0 : share;
            list.Add(new ElementShare(r.Key, r, share, colour, i == 0));
        }
        return list;
    }

    /// <summary>HSV saturation over the 0..255 channels, (max - min) / max and 0 for black, in SINGLE precision
    /// against a single-precision threshold: exactly BodyResolver.Leans' arithmetic, `(max - min) / (float)max >=
    /// cfg.Shading.LeanMinSaturation` with a float config value. A double quotient could fall on the other side of
    /// the threshold than the float one does (0.15 as a double is below 0.15f), so a row sitting on the threshold
    /// would lean in one place and not the other (ElementSetTests holds every shipped row at its own threshold).</summary>
    internal static float Saturation(VisualRow row)
    {
        var max = Math.Max(row.Hue.R, Math.Max(row.Hue.G, row.Hue.B));
        var min = Math.Min(row.Hue.R, Math.Min(row.Hue.G, row.Hue.B));
        return max <= 0 ? 0f : (max - min) / (float)max;
    }

    /// <summary>Every tag in the set that has no row — the build-time coverage check reads this.</summary>
    public List<string> Unresolved(IEnumerable<string>? tags)
    {
        var missing = new List<string>();
        if (tags is null) return missing;
        foreach (var t in tags)
            if (Canonical(t) is null && !string.IsNullOrWhiteSpace(t))
                missing.Add(t);
        return missing;
    }
}

/// <summary>One element of an <see cref="ElementSet"/> with its share (VAS 4.2). <see cref="Share"/> is the strength
/// an `elementShare` row fires at; <see cref="ColourShare"/> is the same number, or 0 when the lean gate closes the
/// element's colour channels (its hue is too pale to lean a palette).</summary>
public sealed record ElementShare(string Key, VisualRow Row, double Share, double ColourShare, bool Primary);

/// <summary>
/// Every element an entity carries, each with its share (<see cref="VisualRows.ResolveSet"/>). Presentation is the
/// set bodies and gear read (damage rows left out, so they never take a share); ForEffects is the set effects read.
/// Both are ordered primary first, then by the law's order, which is the canonical order provenance prints.
/// </summary>
public sealed class ElementSet
{
    public static readonly ElementSet Empty = new(Array.Empty<ElementShare>(), Array.Empty<ElementShare>(),
                                                  Array.Empty<string>(), Array.Empty<string>());

    public ElementSet(IReadOnlyList<ElementShare> presentation, IReadOnlyList<ElementShare> forEffects,
                      IReadOnlyList<string> unresolved, IReadOnlyList<string> notices)
    {
        Presentation = presentation;
        ForEffects = forEffects;
        Unresolved = unresolved;
        Notices = notices;
    }

    public IReadOnlyList<ElementShare> Presentation { get; }
    public IReadOnlyList<ElementShare> ForEffects { get; }

    /// <summary>The tags that resolved to no row, in input order (each is an unclassified token for provenance).</summary>
    public IReadOnlyList<string> Unresolved { get; }

    /// <summary>A row the precedence list does not name; empty for the shipped file (ShippedStackTests.VisualRowsPrecedenceNamesEveryRowOnceAndEveryRowHasAClass).</summary>
    public IReadOnlyList<string> Notices { get; }

    /// <summary>The presentation primary, or null when the entity has no presentation element.</summary>
    public ElementShare? Primary => Presentation.Count > 0 ? Presentation[0] : null;

    /// <summary>The damage-class members of the effect set (VAS 4.2: "kept apart for effects").</summary>
    public IEnumerable<ElementShare> Damage => ForEffects.Where(e => e.Row.Class == VisualRows.DamageClass);

    /// <summary>The share of <paramref name="key"/> in the set a domain reads (<paramref name="effects"/>: the
    /// effect set), or null when the element is absent.</summary>
    public ElementShare? Find(string key, bool effects = false)
    {
        foreach (var e in effects ? ForEffects : Presentation)
            if (string.Equals(e.Key, key, StringComparison.OrdinalIgnoreCase)) return e;
        return null;
    }

    /// <summary>
    /// An ELEMENT-OWNED categorical channel (VAS 4.3 "Categorical channels"): a motion word, a shape word, an
    /// archetype. It takes the primary's value, never a blend and never the first tag's, and null when there is
    /// no primary (the caller's template-owned default then stands, recorded by the caller).
    /// </summary>
    public string? ElementOwned(Func<VisualRow, string> channel, bool effects = false)
    {
        var list = effects ? ForEffects : Presentation;
        return list.Count == 0 ? null : channel(list[0].Row);
    }
}
