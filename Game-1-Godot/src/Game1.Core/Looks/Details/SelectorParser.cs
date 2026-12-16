using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Game1.Core.Looks;

/// <summary>
/// D172: the ONE call shape of trim kits, idioms, held chassis details, tag rows and children (spec 3.7.3), as parsed.
/// Four call dialects could not be linted (RV4R-3, RV4R-41); one shape can, so every place that dresses gear writes
/// this and nothing else:
/// <code>
/// { "m": &lt;module id&gt;, "variant": &lt;word&gt; | { "&lt;tier&gt;": &lt;word&gt;, ... }, "host": Host?, "at": Selector,
///   "from": &lt;tier&gt;?, "params": { ...; a value may be a tier rung { "&lt;tier&gt;": v } }, "children": [ModuleCall]? }
/// </code>
/// </summary>
/// <param name="Module">The module kind (<see cref="GearGrammar.ModuleKinds"/>).</param>
/// <param name="Variant">A fixed variant word, or null when <paramref name="VariantByTier"/> carries a variant rung.</param>
/// <param name="VariantByTier">A variant rung (<c>{ "2": "flat", "3": "round", "4": "roped" }</c>: a module changes form
/// only by a rung inside its own call, spec 3.8.10), or null.</param>
/// <param name="Host">The host it names (<see cref="GearGrammar.HostKinds"/>, value), or null for "the host the call is
/// placed on" (a trim kit's edge, a parent module).</param>
/// <param name="At">The selector as written, or "" when the call binds where its kit or parent places it.</param>
/// <param name="FromTier">The first tier it applies at (1 when not written).</param>
/// <param name="Params">The call's own params as written; a value may itself be a tier rung.</param>
public sealed record ModuleCall(string Module, string? Variant, IReadOnlyDictionary<int, string>? VariantByTier,
                                (string Kind, string Value)? Host, string At, int FromTier, JsonObject Params)
{
    /// <summary>The calls bound to this module's own published anchors (spec 3.7.3 item 6: a lame stack's roll on each
    /// <c>edge.lower.k</c>, its rivets on each <c>point.end.k</c>), depth at most <see cref="GearGrammar.MaxChildDepth"/>.
    /// An init-only addition to spec 4.8's positional record, so the positional signature there is unchanged.</summary>
    public IReadOnlyList<ModuleCall> Children { get; init; } = [];

    /// <summary>
    /// The variant word this call draws at <paramref name="tier"/>: its fixed word, or its rung's entry at the highest
    /// rung tier at or below <paramref name="tier"/> (a rung <c>{ "2": "flat", "3": "round" }</c> is flat at T2 and
    /// round from T3: a form changes by its own rung, never by a second call, spec 3.8.10). Null when the rung has no
    /// entry that low, which the parser refuses for any tier from <see cref="FromTier"/> on.
    /// </summary>
    public string? VariantAt(int tier)
    {
        if (Variant is not null) return Variant;
        if (VariantByTier is null) return null;
        string? word = null;
        for (var t = GearGrammar.MinTier; t <= tier && t <= GearGrammar.MaxTier; t++)
            if (VariantByTier.TryGetValue(t, out var w)) word = w;
        return word;
    }

    /// <summary>
    /// This call resolved for one host at one tier (spec 4.8's DetailCall): null when the call has not entered yet
    /// (<see cref="FromTier"/> above <paramref name="tier"/>: the tier law's prefix, Q1); otherwise its variant read
    /// from the rung, every param that is a tier rung read the same way (a rung with no entry at or below the tier
    /// leaves that param out, as an absent key), its selector <see cref="At"/> or, when the call names none,
    /// <paramref name="placedAt"/> (the edge or ring its kit or parent places it on), and its children resolved at the
    /// same tier, recursively, onto the same host (DetailCall.Children). Pure: the same call and tier give equal output.
    /// </summary>
    public DetailCall? ResolveAt(int tier, string hostId, string placedAt)
    {
        if (tier is < GearGrammar.MinTier or > GearGrammar.MaxTier)
            throw new ArgumentOutOfRangeException(nameof(tier), tier, "a gear tier is 1-4 (people spec 3.7.8)");
        if (FromTier > tier) return null;
        var variant = VariantAt(tier)
                      ?? throw new InvalidOperationException($"call '{Module}': its variant rung has no word at T{tier}");
        var resolved = new JsonObject();
        foreach (var (key, value) in Params)
        {
            if (SelectorParser.IsTierRung(value, out var rung))
            {
                JsonNode? at = null;
                var found = false;
                for (var t = GearGrammar.MinTier; t <= tier; t++)
                    if (rung!.TryGetValue(t, out var v)) { at = v; found = true; }
                if (found) resolved[key] = at?.DeepClone();
            }
            else resolved[key] = value?.DeepClone();
        }
        var children = new List<DetailCall>();
        foreach (var child in Children)
            if (child.ResolveAt(tier, hostId, child.At) is { } c) children.Add(c);
        return new DetailCall(Module, variant, hostId, At.Length > 0 ? At : placedAt, FromTier, resolved) { Children = children };
    }
}

/// <summary>
/// A call resolved for one host and one tier (spec 4.8): its variant word chosen from the rung, its params' tier rungs
/// read, bound to one host and one selector. The module's size block is NOT merged in here: DetailBuilder picks
/// <c>params.worn</c> or <c>params.held</c> by its host (D173), so a call can never read the other block by accident.
/// </summary>
public sealed record DetailCall(string Module, string Variant, string HostId, string Selector, int FromTier, JsonObject Params)
{
    /// <summary>
    /// The resolved children of this call (spec 3.7.3 item 6): <see cref="ModuleCall.Children"/> resolved at the same
    /// tier, recursively, by whoever resolved this call (IdiomResolver.For, the composers, the chassis and tag rows),
    /// with a child whose <see cref="FromTier"/> is above the tier left out exactly as a root call would be. Each child
    /// carries its parent's <see cref="HostId"/>, and its <see cref="Selector"/> names an anchor the PARENT MODULE
    /// publishes (an <c>a.segment</c>'s <c>seam.meridian.k</c> for its seam rivets, a roll's own edges for the stitch
    /// row beside it), never one of the host's: DetailBuilder (engine side) binds it to each placed parent instance's
    /// <c>ModuleInstance.Published</c> anchors, at most <see cref="GearGrammar.MaxChildDepth"/> deep, counted in the
    /// parent's budget.
    ///
    /// WHY ON THE RESOLVED CALL. The call grammar has <c>children</c> and the parsed ModuleCall keeps them, but
    /// DetailBuilder.Build takes only resolved calls; without this the children were lost between the two, and the
    /// builder (F2b) could not place an a.segment's seam rivets or a roll's stitch row without editing a frozen
    /// signature. An init-only addition beside spec 4.8's positional record, like ModuleCall.Children: every positional
    /// use of the record compiles unchanged, and a leaf call has the empty list.
    /// </summary>
    public IReadOnlyList<DetailCall> Children { get; init; } = [];
}

/// <summary>
/// A coverage selector of the layered armor (spec 3.8.1; RV4R-35: one grammar, parsed here): <c>&lt;region&gt;</c> or
/// <c>&lt;group&gt;</c> (<c>.X</c> authored right and mirrored, <c>.*</c> both sides), with an optional sub-span
/// <c>:&lt;s0&gt;-&lt;s1&gt;</c> in canonical s and an optional sub-arc <c>@&lt;th0&gt;..&lt;th1&gt;</c> in degrees; or
/// <c>part:&lt;part&gt;:&lt;s0&gt;-&lt;s1&gt;[@&lt;th0&gt;..&lt;th1&gt;]</c>, a span of one base part that may cross regions.
/// Whether the name exists and the span lies inside its region is LayerCoverage.Compile's check (armor, T91); this
/// record is only the parsed form.
/// </summary>
/// <param name="Name">The region, group or (when <paramref name="IsPart"/>) base part, without its side suffix.</param>
/// <param name="IsPart">True for the <c>part:</c> form.</param>
/// <param name="Side"><c>X</c>, <c>*</c>, <c>L</c> or <c>R</c> as written, or null for an unsided name.</param>
/// <param name="Span">The canonical s sub-span, or null for the whole region.</param>
/// <param name="Arc">The theta sub-arc in degrees, or null for the whole arc.</param>
public sealed record CoverSelector(string Name, bool IsPart, string? Side, (double S0, double S1)? Span, (double Th0, double Th1)? Arc);

/// <summary>
/// The one selector and call grammar (spec 3.7.3 for module calls, 3.8.1 for coverage). Foundation-owned; F2a fills
/// it. Every error is RETURNED with its text (never thrown, never logged), so the loaders turn each into one load
/// error naming its file and path (T54, T91, D21).
///
/// WHY ONE PARSER FOR EVERY DIALECT. The effect maker's lesson (MVT section 18) is that a vocabulary read in two places
/// drifts in two directions; the gear grammar is read by the shared library's loader (F2a), the armor loaders (AR1a),
/// the held grammar (WE1) and the detail builder (F2b). So the words a selector may hold are GearGrammar's, the shape a
/// call may take is <see cref="ParseCall"/>'s, and which published anchor a selector binds is <see cref="Bind"/>'s,
/// once each: a track that needs another reading files a request instead of writing a second parser.
/// </summary>
public static class SelectorParser
{
    /// <summary>The index <see cref="ParseAt"/> returns for a <c>.last</c> segment (<c>edge.lower.last</c>): real
    /// indices are 0 or more, so the two never collide.</summary>
    public const int Last = -1;

    /// <summary>The keys a ModuleCall may carry (spec 3.7.3), in the order the spec prints them. Any other key, prose
    /// aside, is a call in another shape (T-D1).</summary>
    public static readonly IReadOnlyList<string> CallKeys = ["m", "variant", "host", "at", "from", "params", "children"];

    /// <summary>The words that may follow an EDGE selector's class (review-2 note N8): a held rim's <c>.inner</c> and
    /// <c>.outer</c> faces, written as <c>[.&lt;k&gt;]</c> suffixes of the class exactly as <c>edge.lower.2</c>'s index
    /// is, never as classes of their own.</summary>
    public static readonly IReadOnlyList<string> EdgeSuffixes = ["inner", "outer"];

    /// <summary>
    /// Parses one ModuleCall object (D172). Null with <paramref name="error"/> set for a call in any other shape: an
    /// unknown key, a missing <c>m</c>, a variant that is neither a word nor a tier rung, a host of another kind, a
    /// <c>from</c> outside 1-4, children nested deeper than <see cref="GearGrammar.MaxChildDepth"/>. Whether the module,
    /// the variant word and the anchor exist is the library's check at load (they need the rows), not the parser's.
    /// </summary>
    public static ModuleCall? ParseCall(JsonObject call, out string? error) => ParseCall(call, 0, out error);

    private static ModuleCall? ParseCall(JsonObject call, int depth, out string? error)
    {
        error = null;
        foreach (var (key, _) in call)
            if (!IsProse(key) && GearGrammar.IndexOf(CallKeys, key) < 0)
                return Fail($"unknown key '{key}': a ModuleCall carries only {string.Join(", ", CallKeys)} (D172)", out error);

        if (!call.TryGetPropertyValue("m", out var mNode) || !TryWord(mNode, out var module))
            return Fail("'m' (the module id) is missing or not a word", out error);

        // The variant: a word, or a rung { "<tier>": word } - never absent, because a module with no form is no module.
        string? variant = null;
        IReadOnlyDictionary<int, string>? byTier = null;
        if (!call.TryGetPropertyValue("variant", out var vNode) || vNode is null)
            return Fail($"call '{module}': 'variant' is missing (a word, or a rung {{ \"<tier>\": word }})", out error);
        if (vNode is JsonObject vo)
        {
            var rung = new Dictionary<int, string>();
            foreach (var (k, v) in vo)
            {
                if (IsProse(k)) continue;
                if (!TryTier(k, out var t))
                    return Fail($"call '{module}': variant rung key '{k}' is not a tier 1-4", out error);
                if (!TryWord(v, out var w))
                    return Fail($"call '{module}': variant rung T{t} is not a word", out error);
                rung[t] = w;
            }
            if (rung.Count == 0) return Fail($"call '{module}': the variant rung is empty", out error);
            byTier = rung;
        }
        else if (TryWord(vNode, out var word)) variant = word;
        else return Fail($"call '{module}': 'variant' is neither a word nor a tier rung", out error);

        (string Kind, string Value)? host = null;
        if (call.TryGetPropertyValue("host", out var hNode))
        {
            if (hNode is not JsonObject ho)
                return Fail($"call '{module}': 'host' is not an object {{ \"<asset|stratum|kind|material>\": word }}", out error);
            var entries = ho.Where(kv => !IsProse(kv.Key)).ToList();
            if (entries.Count != 1 || GearGrammar.IndexOf(GearGrammar.HostKinds, entries[0].Key) < 0
                || !TryWord(entries[0].Value, out var hv))
                return Fail($"call '{module}': 'host' must name exactly one of {string.Join(", ", GearGrammar.HostKinds)} " +
                            "with a word", out error);
            host = (entries[0].Key, hv);
        }

        var at = "";
        if (call.TryGetPropertyValue("at", out var aNode))
        {
            if (!TryWord(aNode, out at)) return Fail($"call '{module}': 'at' is not a selector string", out error);
            if (ParseAt(at, out var atError) is null) return Fail($"call '{module}': at '{at}': {atError}", out error);
        }

        var from = GearGrammar.MinTier;
        if (call.TryGetPropertyValue("from", out var fNode))
        {
            if (!TryInt(fNode, out from) || from is < GearGrammar.MinTier or > GearGrammar.MaxTier)
                return Fail($"call '{module}': 'from' is not a tier 1-4", out error);
        }
        // A rung that starts after the call's first tier would leave that tier with no form: refused here, so
        // VariantAt is total over every tier the call is drawn at.
        if (byTier is not null && byTier.Keys.Min() > from)
            return Fail($"call '{module}': its variant rung starts at T{byTier.Keys.Min()}, after its from T{from}", out error);

        var parameters = new JsonObject();
        if (call.TryGetPropertyValue("params", out var pNode))
        {
            if (pNode is not JsonObject po) return Fail($"call '{module}': 'params' is not an object", out error);
            foreach (var (k, v) in po)
            {
                if (IsProse(k)) continue;
                // D173: the size block is the HOST's choice, made by DetailBuilder from PlacedForm.Block; a call that
                // names one could read the other host's numbers (a held rivet at a worn pitch), so it is refused.
                if (GearGrammar.IndexOf(GearGrammar.SizeBlockWords, k) >= 0)
                    return Fail($"call '{module}': params.{k}: a call never names a size block; the host picks it (D173)", out error);
                if (v is JsonObject po2)
                {
                    // A param rung { "<tier>": v }: every key a tier, every entry a plain value. Half a rung (tier keys
                    // beside other keys) or a rung of rungs has no single reading at a tier, so it is another shape.
                    var keys = po2.Where(kv => !IsProse(kv.Key)).ToList();
                    var tiers = keys.Count(kv => TryTier(kv.Key, out _));
                    if (tiers > 0 && tiers < keys.Count)
                        return Fail($"call '{module}': params.{k} mixes tier keys with other keys (a rung is {{ \"<tier>\": v }} only)", out error);
                    if (tiers > 0 && keys.Any(kv => kv.Value is JsonObject))
                        return Fail($"call '{module}': params.{k}: a rung entry is a value, not another rung", out error);
                }
                parameters[k] = v?.DeepClone();
            }
        }

        var children = new List<ModuleCall>();
        if (call.TryGetPropertyValue("children", out var cNode))
        {
            if (cNode is not JsonArray ca) return Fail($"call '{module}': 'children' is not an array of calls", out error);
            if (depth + 1 > GearGrammar.MaxChildDepth)
                return Fail($"call '{module}': children nest deeper than {GearGrammar.MaxChildDepth} (spec 3.7.3 item 6)", out error);
            for (var i = 0; i < ca.Count; i++)
            {
                if (ca[i] is not JsonObject co) return Fail($"call '{module}': children[{i}] is not a call object", out error);
                if (ParseCall(co, depth + 1, out var childError) is not { } child)
                    return Fail($"call '{module}': children[{i}]: {childError}", out error);
                children.Add(child);
            }
        }

        return new ModuleCall(module, variant, byTier, host, at, from, parameters) { Children = children };
    }

    /// <summary>
    /// Parses a module selector (spec 3.7.3): <c>&lt;kind&gt;.&lt;name&gt;[.&lt;index&gt; | .last][.&lt;side&gt;]
    /// ["[" u0..u1 "," v0..v1 "]"]</c>, where kind is one of <see cref="GearGrammar.AnchorWords"/>, name may be dotted
    /// (<c>edge.blade.L</c>, <c>ring.arm.X.s0.18</c>), side is L, R or * and the window bounds the chart.
    /// <c>.last</c> returns <see cref="Last"/> as the index. Null with <paramref name="error"/> set otherwise.
    ///
    /// THE READING, in order. (1) An optional window in brackets at the end. (2) The rest split on dots, where a
    /// station written <c>s&lt;digits&gt;.&lt;digits&gt;</c> (<c>s0.18</c>, a ring's canonical s) is ONE segment, never
    /// an index 18. (3) The first segment is the anchor kind. (4) A last segment L, R or * is the side. (5) Then a last
    /// segment of digits, or <c>last</c>, is the index. (6) What remains is the name: for an EDGE its first segment is
    /// one of the thirteen classes (review-2 note N8: <c>rim</c> and <c>cartouche</c> are held classes, so
    /// <c>edge.rim.inner</c> parses), optionally followed by <c>inner</c> or <c>outer</c>; any other edge word is an
    /// error, because an edge the classes cannot name is an edge no kit can dress.
    /// </summary>
    public static (string Kind, string Name, int? Index, string? Side, (double U0, double U1, double V0, double V1)? Window)?
        ParseAt(string at, out string? error)
    {
        error = null;
        if (string.IsNullOrEmpty(at)) { error = "an empty selector"; return null; }
        var body = at;
        (double, double, double, double)? window = null;
        var bracket = at.IndexOf('[');
        if (bracket >= 0)
        {
            if (!at.EndsWith(']')) { error = $"'{at}': a window is written [u0..u1,v0..v1] at the end"; return null; }
            var inside = at[(bracket + 1)..^1].Split(',');
            if (inside.Length != 2 || !TryRange(inside[0], out var u0, out var u1) || !TryRange(inside[1], out var v0, out var v1))
            {
                error = $"'{at}': the window is not [u0..u1,v0..v1] with u0 < u1 and v0 < v1";
                return null;
            }
            window = (u0, u1, v0, v1);
            body = at[..bracket];
        }

        var segments = Segments(body);
        if (segments is null || segments.Count < 2)
        {
            error = $"'{at}': a selector is <kind>.<name>[.<index>|.last][.<side>] (spec 3.7.3)";
            return null;
        }
        var kind = segments[0];
        if (GearGrammar.AnchorOf(kind) is null)
        {
            error = $"'{at}': '{kind}' is not an anchor kind ({string.Join(", ", GearGrammar.AnchorWords)})";
            return null;
        }
        var rest = segments.Skip(1).ToList();
        string? side = null;
        if (rest.Count >= 2 && GearGrammar.IndexOf(GearGrammar.SideWords, rest[^1]) >= 0)
        {
            side = rest[^1];
            rest.RemoveAt(rest.Count - 1);
        }
        int? index = null;
        if (rest.Count >= 2 && (rest[^1] == "last" || rest[^1].All(char.IsAsciiDigit)))
        {
            index = rest[^1] == "last" ? Last : int.Parse(rest[^1], NumberStyles.None, CultureInfo.InvariantCulture);
            rest.RemoveAt(rest.Count - 1);
        }
        if (rest.Contains("*"))
        {
            error = $"'{at}': '*' may only close a selector (the side)";
            return null;
        }
        if (kind == "edge")
        {
            if (GearGrammar.IndexOf(GearGrammar.EdgeClasses, rest[0]) < 0)
            {
                error = $"'{at}': '{rest[0]}' is not one of the {GearGrammar.EdgeClasses.Count} edge classes " +
                        $"({string.Join(", ", GearGrammar.EdgeClasses)})";
                return null;
            }
            if (rest.Count > 2 || rest.Count == 2 && GearGrammar.IndexOf(EdgeSuffixes, rest[1]) < 0)
            {
                error = $"'{at}': after the edge class only .inner or .outer may follow (review-2 note N8)";
                return null;
            }
        }
        return (kind, string.Join('.', rest), index, side, window);
    }

    /// <summary>
    /// Parses a coverage selector (spec 3.8.1) into a <see cref="CoverSelector"/>. Null with <paramref name="error"/>
    /// set for any other form (T91 compiles every selector the spec prints). An addition beside spec 4.8's two methods:
    /// RV4R-35 puts the coverage grammar in this parser, and LayerCoverage.Compile (armor) is its caller.
    /// </summary>
    public static CoverSelector? ParseCover(string selector, out string? error)
    {
        error = null;
        if (string.IsNullOrEmpty(selector) || selector.Any(char.IsWhiteSpace))
        {
            error = $"'{selector}': a coverage selector is <region|group>[:s0-s1][@th0..th1] or part:<part>:s0-s1[@th0..th1]";
            return null;
        }
        var isPart = selector.StartsWith("part:", StringComparison.Ordinal);
        var rest = isPart ? selector[5..] : selector;

        (double, double)? arc = null;
        var atSign = rest.IndexOf('@');
        if (atSign >= 0)
        {
            if (!TryRange(rest[(atSign + 1)..], out var t0, out var t1))
            {
                error = $"'{selector}': the arc is @th0..th1 in degrees with th0 < th1";
                return null;
            }
            arc = (t0, t1);
            rest = rest[..atSign];
        }
        (double, double)? span = null;
        var colon = rest.IndexOf(':');
        if (colon >= 0)
        {
            var dash = rest.IndexOf('-', colon + 1);
            if (dash < 0 || !TryNum(rest[(colon + 1)..dash], out var s0) || !TryNum(rest[(dash + 1)..], out var s1)
                || s0 < 0 || s1 > 1 || s0 >= s1)
            {
                error = $"'{selector}': the span is :s0-s1 in canonical s, 0 <= s0 < s1 <= 1";
                return null;
            }
            span = (s0, s1);
            rest = rest[..colon];
        }
        if (isPart && span is null)
        {
            error = $"'{selector}': a part: selector names its span (part:<part>:s0-s1)";
            return null;
        }
        var segments = rest.Split('.');
        if (segments.Any(s => s.Length == 0 || !s.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '*')))
        {
            error = $"'{selector}': '{rest}' is not a dotted region, group or part name";
            return null;
        }
        string? side = null;
        var names = segments.ToList();
        if (names.Count >= 2 && names[^1] is "X" or "*" or "L" or "R")
        {
            side = names[^1];
            names.RemoveAt(names.Count - 1);
        }
        if (names.Any(s => s.Contains('*')))
        {
            error = $"'{selector}': '*' may only close the name (both sides)";
            return null;
        }
        return new CoverSelector(string.Join('.', names), isPart, side, span, arc);
    }

    // ---- binding (T-D1) ------------------------------------------------------------------------------------------

    /// <summary>
    /// The published anchors a selector binds (spec 3.7.3; T-D1), in the order given, or null with
    /// <paramref name="error"/> set when the selector or a published name does not parse. The rule, one for every
    /// caller (the shared lint, AR1a's per-kind bind lint, WE1's, and the detail builder):
    /// <list type="bullet">
    /// <item>the anchor kind and the name are equal (ordinal; the name includes an edge's <c>.inner</c>/<c>.outer</c>);</item>
    /// <item>an index binds that index only; <c>.last</c> binds a published <c>.last</c>, or else the highest published
    ///   index of that name and side; no index binds every index (and an unindexed anchor);</item>
    /// <item>side L or R binds that side only; <c>*</c> binds L, R and an unsided anchor (a mirrored pair, or the one
    ///   anchor on the centre line); NO side binds only an unsided anchor, so <c>point.end</c> against a stack that
    ///   publishes <c>point.end.2.L</c> and <c>.R</c> binds nothing and is an error where it is used: a forgotten
    ///   <c>.*</c> is loud, never half the pair (D21);</item>
    /// <item>a window narrows where on the anchor a module goes, never whether it binds.</item>
    /// </list>
    /// An EMPTY result is a selector that binds nothing on this host: a load-time error where the host is known.
    /// </summary>
    public static IReadOnlyList<string>? Bind(string selector, IEnumerable<string> published, out string? error)
    {
        if (ParseAt(selector, out error) is not { } want) return null;
        var parsed = new List<(string Name, (string Kind, string Name, int? Index, string? Side, (double, double, double, double)? Window) P)>();
        foreach (var name in published)
        {
            if (ParseAt(name, out var pubError) is not { } p)
            {
                error = $"published anchor '{name}': {pubError}";
                return null;
            }
            parsed.Add((name, p));
        }
        bool SideBinds(string? pubSide) => want.Side switch
        {
            null => pubSide is null,
            "*" => true,
            _ => pubSide == want.Side,
        };
        var candidates = parsed.Where(x => x.P.Kind == want.Kind && x.P.Name == want.Name && SideBinds(x.P.Side)).ToList();
        if (want.Index is null) return candidates.Select(x => x.Name).ToList();
        if (want.Index != Last) return candidates.Where(x => x.P.Index == want.Index).Select(x => x.Name).ToList();
        var literal = candidates.Where(x => x.P.Index == Last).ToList();
        if (literal.Count > 0) return literal.Select(x => x.Name).ToList();
        var numbered = candidates.Where(x => x.P.Index is >= 0).ToList();
        if (numbered.Count == 0) return [];
        var max = numbered.Max(x => x.P.Index!.Value);
        return numbered.Where(x => x.P.Index == max).Select(x => x.Name).ToList();
    }

    // ---- helpers shared with the loader --------------------------------------------------------------------------

    /// <summary>Prose keys, silent at every level of every gear file (spec 3.8.19.1): <c>metadata</c>, <c>why</c> and
    /// anything starting with an underscore.</summary>
    public static bool IsProse(string key) => key is "metadata" or "why" || key.StartsWith('_');

    /// <summary>
    /// A params value that is a TIER RUNG (spec 3.7.3: "a value may be a tier rung { "&lt;tier&gt;": v }"): an object
    /// whose every non-prose key is a tier 1-4, with at least one. <paramref name="rung"/> maps each tier to its value.
    /// </summary>
    public static bool IsTierRung(JsonNode? value, out IReadOnlyDictionary<int, JsonNode?>? rung)
    {
        rung = null;
        if (value is not JsonObject o) return false;
        var map = new Dictionary<int, JsonNode?>();
        foreach (var (k, v) in o)
        {
            if (IsProse(k)) continue;
            if (!TryTier(k, out var t)) return false;
            map[t] = v;
        }
        if (map.Count == 0) return false;
        rung = map;
        return true;
    }

    /// <summary>A tier written as a key: exactly one digit 1-4.</summary>
    public static bool TryTier(string key, out int tier)
    {
        tier = 0;
        if (key.Length != 1 || key[0] < '1' || key[0] > '4') return false;
        tier = key[0] - '0';
        return true;
    }

    /// <summary>The dot segments of a selector body, with a station <c>s&lt;digits&gt;.&lt;digits&gt;</c> kept as one
    /// segment; null when a segment is empty or holds a character no anchor name uses.</summary>
    private static List<string>? Segments(string body)
    {
        var raw = body.Split('.');
        var outList = new List<string>(raw.Length);
        for (var i = 0; i < raw.Length; i++)
        {
            var s = raw[i];
            if (s.Length == 0) return null;
            if (s.Length >= 2 && s[0] == 's' && s.Skip(1).All(char.IsAsciiDigit) && i + 1 < raw.Length
                && raw[i + 1].Length > 0 && raw[i + 1].All(char.IsAsciiDigit))
            {
                outList.Add(s + "." + raw[i + 1]);
                i++;
                continue;
            }
            if (!s.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '+' or '-' or '*')) return null;
            if (s.Contains('*') && s != "*") return null;
            outList.Add(s);
        }
        return outList;
    }

    private static bool TryRange(string text, out double a, out double b)
    {
        a = b = 0;
        var dots = text.IndexOf("..", StringComparison.Ordinal);
        return dots > 0 && TryNum(text[..dots], out a) && TryNum(text[(dots + 2)..], out b) && a < b;
    }

    private static bool TryNum(string text, out double v)
        => double.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out v)
           && double.IsFinite(v);

    private static bool TryWord(JsonNode? node, out string word)
    {
        word = "";
        if (node is not JsonValue v || v.GetValueKind() != JsonValueKind.String) return false;
        word = v.GetValue<string>();
        return word.Length > 0;
    }

    private static bool TryInt(JsonNode? node, out int value)
    {
        value = 0;
        if (node is not JsonValue v || v.GetValueKind() != JsonValueKind.Number || !v.TryGetValue<double>(out var d)
            || d != Math.Floor(d) || d < int.MinValue || d > int.MaxValue) return false;
        value = (int)d;
        return true;
    }

    private static ModuleCall? Fail(string text, out string? error)
    {
        error = text;
        return null;
    }
}
