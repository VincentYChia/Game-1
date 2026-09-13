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

    /// <summary>True for the marked-failure row, so callers can assert on it in tests.</summary>
    public bool IsMiss;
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

    public bool Loaded { get; private set; }
    public VisualRow Miss { get; private set; } = new()
    {
        Key = "MISS", Hue = (255, 0, 255), Shape = "missing", Motion = "none",
        Archetype = "volatile", Sibling = "none", Rank = 0, IsMiss = true,
    };

    public IReadOnlyCollection<string> Keys => _rows.Keys;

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
                            _rows[k] = ParseRow(k, o);

            if (root.TryGetPropertyValue("miss", out var m) && m is JsonObject mo)
            {
                var miss = ParseRow("MISS", mo);
                miss.IsMiss = true;
                Miss = miss;
            }

            Loaded = _rows.Count > 0;
        }
        catch
        {
            Loaded = false;
        }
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
        };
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
