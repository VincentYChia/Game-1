using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Game1.Core.Looks;

// COVERAGE (PEOPLE_AND_GEAR_BUILD_SPEC revision 4, sections 3.8.1 and 4.8; D112, RV4R-35).
//
// Every placed layer's coverage is a list of selectors in ONE grammar (parsed by the Foundation's
// SelectorParser.ParseCover), compiled here against the region table of gear-layers.json into cells on the CANONICAL
// body (D100). Cells are data, never geometry: the coverage algebra (StrataPlacer) and derived visibility (D116) run on
// them in Core, and the builders (LayerBuilder, AssetField) carry them to each people's own body through the canonical
// maps. AR0 froze the record and the signatures; AR1b fills them, and T91 compiles every selector the spec prints
// (AR1a).
//
// ONE BOUNDARY CONVENTION (AR1b). A cell is HALF-OPEN in both coordinates, [S0, S1) x [Th0, Th1), except where its s end
// is the end of its part (S1 >= 1, or a blob's open "apex"): there it is closed, so the last station of a sleeve that
// runs to the wrist is covered. That is the convention T44's tiling needs (a point on the shared boundary of two tiles
// belongs to exactly one of them: s 0.55 is the chest's, not the belly's), and Contains, Inside and Overlaps all read it,
// so membership, containment and overlap can never disagree about a boundary point.
//
// INFINITE BLOB ENDS (AR1b). A blob region's y end may be a landmark word (`apex`, `bottom`), which the region table
// keeps as a word (RegionBound). A cell carries it as +/- infinity: no height can be mistaken for it, every comparison
// is still exact, and the cell's text prints the word back.

/// <summary>
/// One cell of coverage on the canonical body (spec 4.8): a part's s span and theta arc, or a blob's y band and phi arc.
/// </summary>
/// <param name="Part">The side-resolved base part or blob id (<c>arm.R</c>, <c>head</c>).</param>
/// <param name="S0">The span's start: canonical s on a part, y on a blob (negative infinity for a blob's <c>bottom</c>).</param>
/// <param name="S1">The span's end (positive infinity for a blob's <c>apex</c>).</param>
/// <param name="Th0">The arc's start in degrees (theta round the bone, phi round the blob); a limb's theta is already
/// mirrored for <c>.L</c> (spec 3.8.1), so a cell needs no side flag.</param>
/// <param name="Th1">The arc's end; spans past 360 are kept as written (<c>[225, 405]</c>). A full turn is [0, 360).</param>
/// <param name="Blob">True for a blob cell.</param>
public sealed record CoverCell(string Part, double S0, double S1, double Th0, double Th1, bool Blob);

/// <summary>The coverage compiler and its membership test (spec 4.8). Pure; errors are returned, never thrown (T91).</summary>
public static class LayerCoverage
{
    /// <summary>
    /// Compiles coverage selectors (spec 3.8.1: <c>&lt;region|group&gt;[:&lt;s0&gt;-&lt;s1&gt;][@&lt;th0&gt;..&lt;th1&gt;]</c>,
    /// <c>.X</c> mirrored and <c>.*</c> both sides, or <c>part:&lt;part&gt;:&lt;s0&gt;-&lt;s1&gt;[@...]</c>) into cells,
    /// each sub-span and sub-arc clipped to its region. Every error - another form, a name that matches nothing, a span
    /// reaching outside its region or group - is one string in <paramref name="errors"/> naming the selector, and the
    /// selector contributes no cell. The cells come out in selector order, then region order, so equal inputs give equal
    /// cells. Here <c>.X</c> is "authored right and mirrored": both sides. A SIDED asset (a <c>.X</c> archetype's
    /// <c>.R</c> or <c>.L</c> instance) reads its own <c>.X</c> as its own side, through the composer's internal
    /// overload, so the right spaulder never covers the left shoulder.
    /// </summary>
    public static IReadOnlyList<CoverCell> Compile(IEnumerable<string> selectors, GearLayersConfig cfg, out IReadOnlyList<string> errors)
        => Compile(selectors, cfg, null, out errors);

    /// <summary>
    /// <see cref="Compile(IEnumerable{string}, GearLayersConfig, out IReadOnlyList{string})"/> for an asset of one
    /// <paramref name="side"/> (<c>R</c> or <c>L</c>; null for an unsided asset): a <c>.X</c> in a selector names that
    /// side only (spec 3.8.19.2: a sided archetype is authored right and mirrored, so its own <c>shoulderCap.X</c> is the
    /// shoulder of the instance it is), while <c>.*</c> still names both.
    /// </summary>
    internal static IReadOnlyList<CoverCell> Compile(IEnumerable<string> selectors, GearLayersConfig cfg, string? side,
                                                     out IReadOnlyList<string> errors)
    {
        ArgumentNullException.ThrowIfNull(selectors);
        ArgumentNullException.ThrowIfNull(cfg);
        var cells = new List<CoverCell>();
        var errs = new List<string>();
        foreach (var selector in selectors)
        {
            var parsed = SelectorParser.ParseCover(selector, out var parseError);
            if (parsed is null)
            {
                errs.Add(parseError ?? $"'{selector}': not a coverage selector");
                continue;
            }
            var mine = new List<CoverCell>();
            var error = parsed.IsPart ? PartCells(parsed, selector, cfg, side, mine) : RegionCells(parsed, selector, cfg, side, mine);
            if (error is not null)
            {
                // One error per selector, and none of its cells: a half-compiled selector would cover a plausible part of
                // what the author meant, the silent default the build refuses (D21).
                errs.Add(error);
                continue;
            }
            foreach (var c in mine)
                if (!cells.Contains(c)) cells.Add(c);
        }
        errors = errs;
        return cells;
    }

    /// <summary>
    /// Whether a canonical point (part, s, theta) - a blob's (y, phi) - lies inside a compiled coverage. The boundary
    /// convention (half-open, closed at a part's end; see the file header) is the one T44's no-overlap tiling uses, so a
    /// point on a shared boundary belongs to exactly one tile.
    /// </summary>
    public static bool Contains(IReadOnlyList<CoverCell> cover, string part, double s, double thetaDeg)
    {
        ArgumentNullException.ThrowIfNull(cover);
        foreach (var c in cover)
            if (string.Equals(c.Part, part, StringComparison.Ordinal) && CoverAlgebra.CellContains(c, s, thetaDeg))
                return true;
        return false;
    }

    /// <summary>A coverage's canonical text (cells sorted, three decimals, a blob's open ends as their words): the one
    /// spelling the structure key, the sentence and the tests read.</summary>
    public static string Text(IReadOnlyList<CoverCell> cover)
    {
        ArgumentNullException.ThrowIfNull(cover);
        return CoverAlgebra.Text(cover);
    }

    // ---- the two selector forms ------------------------------------------------------------------------------------

    /// <summary>The sides a parsed selector names: an unsided name is itself (""), <c>.X</c> is the asset's own side (both
    /// for an unsided asset), <c>.*</c> both, <c>.R</c> and <c>.L</c> themselves.</summary>
    private static IReadOnlyList<string> SidesOf(string? written, string? assetSide) => written switch
    {
        null => [""],
        "X" => assetSide is null ? ["R", "L"] : [assetSide],
        "*" => ["R", "L"],
        _ => [written],
    };

    private static string Sided(string name, string side) => side.Length == 0 ? name : name + "." + side;

    /// <summary><c>part:&lt;part&gt;:s0-s1[@arc]</c>: one cell per side on a base part some region lives on (a blob takes
    /// no s span, so a blob host is an error: its regions are y bands, never canonical s).</summary>
    private static string? PartCells(CoverSelector sel, string selector, GearLayersConfig cfg, string? side, List<CoverCell> into)
    {
        var (s0, s1) = sel.Span!.Value;
        var arc = sel.Arc ?? CoverAlgebra.FullArc;
        foreach (var sd in SidesOf(sel.Side, side))
        {
            var host = Sided(sel.Name, sd);
            var blob = HostKind(host, cfg);
            if (blob is null)
                return $"'{selector}': '{host}' is no base part a region of {GearLayersConfig.LayersFile} lives on";
            if (blob.Value)
                return $"'{selector}': '{host}' is a blob, whose regions are y bands; part: takes a part's canonical s";
            into.Add(new CoverCell(host, s0, s1, arc.Th0, arc.Th1, false));
        }
        return null;
    }

    /// <summary>A region or group name, with its optional sub-span and sub-arc, as cells: every member region clipped to
    /// the sub-span and sub-arc, plus each whole region's companions (D110: the deltoid with the shoulder cap).</summary>
    private static string? RegionCells(CoverSelector sel, string selector, GearLayersConfig cfg, string? side, List<CoverCell> into)
    {
        foreach (var sd in SidesOf(sel.Side, side))
        {
            var regions = new List<RegionRow>();
            var id = Sided(sel.Name, sd);
            if (cfg.Regions.TryGetValue(id, out var region)) regions.Add(region);
            else if (GroupKey(sel.Name, sd, cfg) is { } groupKey)
            {
                foreach (var member in cfg.Groups[groupKey])
                {
                    var m = SelectorParser.ParseCover(member, out _);
                    if (m is null || m.IsPart || m.Span is not null || m.Arc is not null)
                        return $"'{selector}': group '{groupKey}' member '{member}' is not a plain region name";
                    foreach (var ms in SidesOf(m.Side, sd.Length == 0 ? null : sd))
                    {
                        if (!cfg.Regions.TryGetValue(Sided(m.Name, ms), out var r))
                            return $"'{selector}': group '{groupKey}' names '{Sided(m.Name, ms)}', which is no region";
                        if (!regions.Contains(r)) regions.Add(r);
                    }
                }
            }
            else return $"'{selector}': '{id}' is no region or group of {GearLayersConfig.LayersFile}";

            if (sel.Span is { } span)
            {
                if (regions.Any(r => r.Blob))
                    return $"'{selector}': a blob region takes no s span (its y band is the region's own)";
                var lo = regions.Min(r => r.Lo.Value);
                var hi = regions.Max(r => r.Hi.Value);
                if (span.S0 < lo - CoverAlgebra.Eps || span.S1 > hi + CoverAlgebra.Eps)
                    return string.Create(CultureInfo.InvariantCulture,
                        $"'{selector}': the span {span.S0}-{span.S1} reaches outside '{id}' ({lo}-{hi})");
            }
            var added = 0;
            foreach (var r in regions)
            {
                var (y0, y1) = Bounds(r);
                var s0 = y0;
                var s1 = y1;
                if (sel.Span is { } sp)
                {
                    s0 = Math.Max(s0, sp.S0);
                    s1 = Math.Min(s1, sp.S1);
                    if (s1 - s0 <= CoverAlgebra.Eps) continue;
                }
                var regionArc = r.Arc is { } a ? (Th0: a.A0, Th1: a.A1) : CoverAlgebra.FullArc;
                var arcs = new List<(double Th0, double Th1)> { regionArc };
                if (sel.Arc is { } want)
                {
                    // A sub-arc of ONE region must lie inside it; a group's sub-arc is clipped to each member, and only a
                    // sub-arc that meets no member at all is an error (it would add nothing, silently).
                    if (regions.Count == 1 && !CoverAlgebra.ArcInside(want, regionArc))
                        return string.Create(CultureInfo.InvariantCulture,
                            $"'{selector}': the arc {want.Th0}..{want.Th1} reaches outside '{r.Id}' ({regionArc.Th0}..{regionArc.Th1})");
                    arcs = CoverAlgebra.ArcIntersect(regionArc, want).ToList();
                }
                foreach (var arc in arcs)
                {
                    into.Add(new CoverCell(r.Host, s0, s1, arc.Th0, arc.Th1, r.Blob));
                    added++;
                }
                if (sel.Span is null && sel.Arc is null)
                    foreach (var w in r.With)
                    {
                        var host = Resolve(w.Host, r.Id);
                        var (c0, c1) = w.Span ?? (w.Blob ? (double.NegativeInfinity, double.PositiveInfinity) : (0.0, 1.0));
                        var (a0, a1) = w.Arc ?? CoverAlgebra.FullArc;
                        into.Add(new CoverCell(host, c0, c1, a0, a1, w.Blob));
                    }
            }
            if (added == 0)
                return $"'{selector}': the sub-span or sub-arc meets none of '{id}''s regions";
        }
        return null;
    }

    /// <summary>The group a name and side read (<c>elbow</c> with side R is the group written <c>elbow.X</c>; an unsided
    /// name is the group of that name), or null.</summary>
    private static string? GroupKey(string name, string side, GearLayersConfig cfg)
    {
        if (side.Length == 0) return cfg.Groups.ContainsKey(name) ? name : null;
        foreach (var key in new[] { name + ".X", name + "." + side })
            if (cfg.Groups.ContainsKey(key)) return key;
        return null;
    }

    /// <summary>A region's span: its s ends, or its y ends with a landmark word read as an open end (see the header).</summary>
    internal static (double Lo, double Hi) Bounds(RegionRow r)
        => (r.Lo.Landmark is not null ? double.NegativeInfinity : r.Lo.Value,
            r.Hi.Landmark is not null ? double.PositiveInfinity : r.Hi.Value);

    /// <summary>A companion's host with the region's side resolved, so a <c>deltoid.X</c> left mirrored in the table is
    /// still the right side's deltoid on <c>shoulderCap.R</c>.</summary>
    private static string Resolve(string host, string regionId)
    {
        if (!host.EndsWith(".X", StringComparison.Ordinal)) return host;
        var side = regionId.EndsWith(".L", StringComparison.Ordinal) ? "L" : "R";
        return host[..^1] + side;
    }

    /// <summary>Whether <paramref name="host"/> is a part (false) or a blob (true) some region or companion lives on; null
    /// when no region names it.</summary>
    internal static bool? HostKind(string host, GearLayersConfig cfg)
    {
        foreach (var r in cfg.Regions.Values.OrderBy(r => r.Id, StringComparer.Ordinal))
        {
            if (string.Equals(r.Host, host, StringComparison.Ordinal)) return r.Blob;
            foreach (var w in r.With)
                if (string.Equals(Resolve(w.Host, r.Id), host, StringComparison.Ordinal)) return w.Blob;
        }
        return null;
    }
}

/// <summary>
/// The coverage algebra on cells (AR1b): membership, overlap, containment in a (grown) union, subtraction, centres and the
/// canonical text. Pure and exact: containment is decided on the critical coordinates of the cells involved (every cell
/// end and every grown end), so it needs no sampling step to tune and two runs, two orders or two threads give one
/// answer (T26, T53).
/// </summary>
internal static class CoverAlgebra
{
    /// <summary>The tolerance for "the same coordinate": far below a mesher cell (0.004 at LOD-V), far above rounding.</summary>
    public const double Eps = 1e-9;

    /// <summary>A whole turn, [0, 360).</summary>
    public static readonly (double Th0, double Th1) FullArc = (0, 360);

    public static bool IsFull((double Th0, double Th1) arc) => arc.Th1 - arc.Th0 >= 360 - Eps;

    private static double Mod360(double a)
    {
        var m = a % 360.0;
        return m < 0 ? m + 360.0 : m;
    }

    /// <summary>Theta inside a half-open arc, modulo a turn.</summary>
    public static bool ArcContains((double Th0, double Th1) arc, double theta)
    {
        if (IsFull(arc)) return true;
        var t = arc.Th0 + Mod360(theta - arc.Th0);
        return t < arc.Th1 - Eps || Math.Abs(t - arc.Th0) <= Eps;
    }

    /// <summary>The cell's s (or y) membership, half-open and closed at the part's end (see LayerCoverage's header).</summary>
    public static bool SpanContains(double s0, double s1, double s)
    {
        if (s < s0 - Eps) return false;
        if (s < s1 - Eps) return true;
        // Closed at a part's end (s1 = 1) and at a blob's open apex (infinity); open elsewhere.
        return (s1 >= 1 - Eps || double.IsPositiveInfinity(s1)) && s <= s1 + Eps;
    }

    public static bool CellContains(CoverCell c, double s, double theta)
        => SpanContains(c.S0, c.S1, s) && ArcContains((c.Th0, c.Th1), theta);

    /// <summary>Whether arc <paramref name="inner"/> lies inside arc <paramref name="outer"/>, modulo a turn.</summary>
    public static bool ArcInside((double Th0, double Th1) inner, (double Th0, double Th1) outer)
    {
        if (IsFull(outer)) return true;
        if (IsFull(inner)) return false;
        var start = outer.Th0 + Mod360(inner.Th0 - outer.Th0);
        if (start > outer.Th0 + Eps && start - 360 >= outer.Th0 - Eps) start -= 360;
        return start >= outer.Th0 - Eps && start + (inner.Th1 - inner.Th0) <= outer.Th1 + Eps;
    }

    /// <summary>The intersection of two arcs, modulo a turn: zero, one or two arcs, each written in <paramref name="a"/>'s
    /// frame (so a region's [225, 405] clipped by @-40..40 stays [320, 400]).</summary>
    public static IEnumerable<(double Th0, double Th1)> ArcIntersect((double Th0, double Th1) a, (double Th0, double Th1) b)
    {
        if (IsFull(b)) { yield return a; yield break; }
        if (IsFull(a)) { yield return b; yield break; }
        // b shifted into a's frame by whole turns; at most two copies of b can meet a (each arc is under a turn).
        var shift = a.Th0 + Mod360(b.Th0 - a.Th0) - b.Th0;
        foreach (var k in new[] { shift - 360, shift })
        {
            var lo = Math.Max(a.Th0, b.Th0 + k);
            var hi = Math.Min(a.Th1, b.Th1 + k);
            if (hi - lo > Eps) yield return (lo, hi);
        }
    }

    /// <summary>Whether two coverages share an area (not only a boundary): two cells on one part whose spans and arcs
    /// overlap with positive length.</summary>
    public static bool Overlaps(IReadOnlyList<CoverCell> a, IReadOnlyList<CoverCell> b)
    {
        foreach (var x in a)
            foreach (var y in b)
            {
                if (!string.Equals(x.Part, y.Part, StringComparison.Ordinal)) continue;
                if (Math.Min(x.S1, y.S1) - Math.Max(x.S0, y.S0) <= Eps) continue;
                if (ArcIntersect((x.Th0, x.Th1), (y.Th0, y.Th1)).Any()) return true;
            }
        return false;
    }

    /// <summary>
    /// Whether every point of <paramref name="inner"/> lies in the union of <paramref name="outer"/>, each outer cell
    /// grown by <paramref name="growS"/> in s and <paramref name="growTh"/> degrees in theta (D116's growth; 0 for plain
    /// containment). Exact for unions of rectangles: the inner cell is cut at every outer end that falls inside it, and the
    /// centre of every resulting sub-rectangle must be covered. An empty inner coverage is NOT inside anything: a strap or a
    /// drape with no cells can never be hidden by coverage (a vacuous "inside" would hide every one of them).
    /// </summary>
    public static bool Inside(IReadOnlyList<CoverCell> inner, IReadOnlyList<CoverCell> outer, double growS, double growTh)
    {
        if (inner.Count == 0) return false;
        foreach (var c in inner)
        {
            var mine = outer.Where(o => string.Equals(o.Part, c.Part, StringComparison.Ordinal))
                            .Select(o => Grow(o, growS, growTh)).ToList();
            if (mine.Count == 0) return false;
            // The cell's own ends, finite for the midpoints (an open blob end is cut 1 plan unit out: no head is that big).
            var lo = Finite(c.S0, -1);
            var hi = Finite(c.S1, +1);
            var ss = new SortedSet<double> { lo, hi };
            foreach (var o in mine)
                foreach (var v in new[] { o.S0, o.S1 })
                    if (v > lo + Eps && v < hi - Eps) ss.Add(v);
            var ts = new SortedSet<double> { c.Th0, c.Th1 };
            foreach (var o in mine)
            {
                if (IsFull((o.Th0, o.Th1))) continue;
                foreach (var v in new[] { o.Th0, o.Th1 })
                {
                    // Each outer end, moved by whole turns into the inner cell's frame.
                    var t = c.Th0 + Mod360(v - c.Th0);
                    if (t > c.Th0 + Eps && t < c.Th1 - Eps) ts.Add(t);
                }
            }
            var sl = ss.ToList();
            var tl = ts.ToList();
            for (var i = 0; i + 1 < sl.Count; i++)
                for (var j = 0; j + 1 < tl.Count; j++)
                {
                    var sm = (sl[i] + sl[i + 1]) / 2;
                    var tm = (tl[j] + tl[j + 1]) / 2;
                    if (!mine.Any(o => CellContains(o, sm, tm))) return false;
                }
        }
        return true;
    }

    private static double Finite(double v, double sign) => double.IsInfinity(v) ? sign * 1.0 : v;

    /// <summary>A cell grown by (gs, gth): its span widened at both ends (a part's span stays within 0-1), its arc widened
    /// at both ends (a grown arc of a turn or more is the full turn).</summary>
    public static CoverCell Grow(CoverCell c, double gs, double gth)
    {
        if (gs <= 0 && gth <= 0) return c;
        var s0 = c.S0 - gs;
        var s1 = c.S1 + gs;
        if (!c.Blob) { s0 = Math.Max(0, s0); s1 = Math.Min(1, s1); }
        var (t0, t1) = IsFull((c.Th0, c.Th1)) ? FullArc : (c.Th0 - gth, c.Th1 + gth);
        if (t1 - t0 >= 360) (t0, t1) = FullArc;
        return c with { S0 = s0, S1 = s1, Th0 = t0, Th1 = t1 };
    }

    /// <summary>
    /// <paramref name="a"/> minus <paramref name="b"/> (K3's substitution: the part of a stratum's coverage a people
    /// forbids or substitutes): each cell of a cut by each cell of b into at most four rectangles (the strips below and
    /// above b's span, and the arcs beside b's arc within it), in a fixed order, so the result is a function of the inputs.
    /// </summary>
    public static IReadOnlyList<CoverCell> Subtract(IReadOnlyList<CoverCell> a, IReadOnlyList<CoverCell> b)
    {
        var current = a.ToList();
        foreach (var y in b)
        {
            var next = new List<CoverCell>();
            foreach (var x in current)
            {
                if (!string.Equals(x.Part, y.Part, StringComparison.Ordinal)) { next.Add(x); continue; }
                var s0 = Math.Max(x.S0, y.S0);
                var s1 = Math.Min(x.S1, y.S1);
                var arcs = ArcIntersect((x.Th0, x.Th1), (y.Th0, y.Th1)).ToList();
                if (s1 - s0 <= Eps || arcs.Count == 0) { next.Add(x); continue; }
                if (s0 - x.S0 > Eps) next.Add(x with { S1 = s0 });
                if (x.S1 - s1 > Eps) next.Add(x with { S0 = s1 });
                // Within the overlapping span: x's arc minus the intersecting arcs, in x's frame, low to high.
                var at = x.Th0;
                foreach (var (i0, i1) in arcs.OrderBy(t => t.Th0))
                {
                    if (i0 - at > Eps) next.Add(x with { S0 = s0, S1 = s1, Th0 = at, Th1 = i0 });
                    at = Math.Max(at, i1);
                }
                if (x.Th1 - at > Eps) next.Add(x with { S0 = s0, S1 = s1, Th0 = at, Th1 = x.Th1 });
            }
            current = next;
        }
        return current;
    }

    /// <summary>The centre of a coverage on one part: the middle of the cells' s range and of their arc range (in the first
    /// cell's frame), or null when no cell lies on the part. A cop's dome peaks here (spec 3.8.3: "peaking at the
    /// region's landmark": the landmark of a shoulder cap, an elbow or a knee lies at its region's middle).</summary>
    public static (double S, double Theta)? Centre(IReadOnlyList<CoverCell> cover, string part)
    {
        var on = cover.Where(c => string.Equals(c.Part, part, StringComparison.Ordinal)).ToList();
        if (on.Count == 0) return null;
        var s0 = on.Min(c => Finite(c.S0, -1));
        var s1 = on.Max(c => Finite(c.S1, +1));
        var t0 = on[0].Th0;
        var t1 = on[0].Th1;
        foreach (var c in on.Skip(1))
        {
            var start = t0 + Mod360(c.Th0 - t0);
            t1 = Math.Max(t1, start + (c.Th1 - c.Th0));
        }
        return ((s0 + s1) / 2, IsFull((t0, t1)) ? 0 : (t0 + t1) / 2);
    }

    /// <summary>The parts a coverage lies on, in ordinal order.</summary>
    public static IReadOnlyList<string> Parts(IReadOnlyList<CoverCell> cover)
        => cover.Select(c => c.Part).Distinct(StringComparer.Ordinal).OrderBy(p => p, StringComparer.Ordinal).ToList();

    /// <summary>
    /// A coverage's canonical text: its cells sorted (part, s0, s1, th0, th1), each <c>part:s0-s1@th0..th1</c> at three
    /// decimals with a blob's open ends written as their landmark words, joined by spaces. The structure key and the
    /// instance hash read it, so one coverage has one text whatever order its selectors were written in.
    /// </summary>
    public static string Text(IReadOnlyList<CoverCell> cover)
    {
        static string N(double v) => double.IsPositiveInfinity(v) ? "apex"
                                   : double.IsNegativeInfinity(v) ? "bottom"
                                   : LookOutfit.P(v);
        var sb = new StringBuilder();
        foreach (var c in cover.OrderBy(c => c.Part, StringComparer.Ordinal).ThenBy(c => c.S0).ThenBy(c => c.S1)
                               .ThenBy(c => c.Th0).ThenBy(c => c.Th1))
        {
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(c.Part).Append(':').Append(N(c.S0)).Append('-').Append(N(c.S1));
            if (!IsFull((c.Th0, c.Th1))) sb.Append('@').Append(N(c.Th0)).Append("..").Append(N(c.Th1));
        }
        return sb.ToString();
    }
}

// ==== W5: CUT-LINES, THE PER-FAMILY CUT-LINE LADDER, THE SIGNED-DISTANCE EVALUATOR AND THE FACE RULES ===================
//
// WHY (PLAN rev 2 section 2.1, the LayerCoverage row; PROPOSAL rev 2 section 3.2 step 3 and the face table of 3.3). The
// method reads design and tier from OUTLINE, never from bulk: a scalloped hem, a tulip knee plate, a crescent throat guard,
// a notched lame. Until now a coverage edge was the straight side of a rectangle of cells, so every plate outline was a
// rectangle (the "bubble letter" the owner ruled out), and the stack's cutLine rung (VS1b's tier.finish.t3 and t4 rows,
// visual-modifiers.json) had nothing to index. Three pieces, all data-driven, all pure and deterministic:
//   1. CUT-LINE ROWS (CutLineRow): a shape word from a closed list of profile generators (each one function of the phase
//      along a lobe) with RELATIVE sizes - depth in host radii, lobes per full turn of the host - so one row reads the same
//      on a slim Solteria forearm and a broad Planoman chest (PROPOSAL 3.3: every size is a fraction of its host).
//   2. THE LADDER PER DESIGN FAMILY (CutLineLadder): a family row lists its rungs, plainest first, and the stack's cutLine
//      param is the rung. The worn design families are the kinds rows of gear-layers.json until W2 and W8b split them into
//      family rows; GearLayersConfig keeps a kind row as written, so the ladder lives in the row it belongs to and moves
//      with it. A rung past the ladder's end is a notice and draws the top rung: loud, never a silent plain hem (D21).
//   3. THE EVALUATOR (CutOutline): the PROFILED boundary of a coverage on one part, compiled once, answering membership,
//      the signed distance in the caller's units, the outline and its length. A mesh cut (W1's ConformalLayer), a chart's
//      edge distance (SurfaceChart.EdgeLine.Cover) and every gate read this one boundary, so they cannot disagree about
//      where an edge is. The distance is exact to the outline's sampling (SamplesPerLobe points per lobe, far below a
//      pixel), not a first-order estimate, so a trim drawn as a band of it keeps its width round a cusp. The lobes are
//      laid per RUN, never per cell (review rv-S2.W5 finding 3): a hem crossing belly, both flanks and the lower back is
//      four cells of the region table but ONE design line, so its pitch, phase and depth come from the joined run. Laid
//      per cell, the table's split would force a cusp at every cell join, vary the pitch, and step the hem where two
//      cells clamped the depth differently - an outline decided by bookkeeping, not by the design.
// FACE RULES (CoverFaces) are the row's other half: an inward face carries the suit or mail only, as a COVERAGE rule
// (PROPOSAL 3.3: "a theta row on the coverage, not a per-outfit override"), with each carried stratum's step on the face
// scaled relatively, never set to an absolute number.

/// <summary>
/// One cut-line row (PROPOSAL 3.2 step 3): a profile generator and its relative sizes. Read from a family ladder's rungs.
/// </summary>
/// <param name="Shape">One of <see cref="CutLines.Shapes"/>: straight, scallop (round lobes, sharp cusps), tulip
/// (pointed tips, round valleys), crescent (one concave sweep per lobe), notch (a V in each lobe's middle), stepped
/// (terraces from each lobe's middle to its ends).</param>
/// <param name="Depth">How far the cut reaches into the layer at its deepest, in HOST RADII (0 for straight). The cut only
/// ever removes area inside its cell: a cut never adds bulk (PLAN W7 and D1's own rule, unchanged). The T4-over-T1 area
/// bound this cut counts against is now BY WEIGHT (row FX-6; NOTES N-S2-61, the owner's "outline can be bulkier... be
/// tasteful about it"): light and padded stay at the plan's original 1.03 ("tier is quality, never bulk"), and heavy
/// alone may stand at a tasteful 1.20 (<see cref="LayeringRow.TierAreaCap"/>, read by <c>people_sheet.py</c>'s
/// per-weight silhouette check); a cut's own job here is unchanged either way, since it only ever removes.</param>
/// <param name="Count">Lobes per FULL TURN of the host. The lobes are laid along each RUN of the edge (its joined exposed
/// stretch at one s, across every cell it crosses; see <see cref="CutOutline"/>): a run spanning a smaller arc lays
/// round(count x arc / 360) lobes, at least one, so a lobe always ends where its run does and the pitch is even along it.</param>
/// <param name="Width">A notch's opening as a fraction of its lobe, (0, 1].</param>
/// <param name="Steps">A stepped profile's terraces per lobe side, at least 1.</param>
public sealed record CutLineRow(string Shape, double Depth, double Count, double Width, int Steps)
{
    /// <summary>The plainest outline: the cell's own straight edge.</summary>
    public static readonly CutLineRow Straight = new("straight", 0, 1, 0.5, 2);

    /// <summary>True when the row leaves the edge where the cell ends.</summary>
    public bool IsStraight => Shape == "straight" || Depth <= 0;

    /// <summary>
    /// The cut at phase <paramref name="u"/> of a lobe (any real; read modulo 1) as a fraction of <see cref="Depth"/>: 0
    /// leaves the edge where the cell ends, 1 is the deepest. Every shape agrees with itself at u = 0 and u = 1, so a
    /// lobed edge has no step between lobes and its outline closes round a full turn.
    /// </summary>
    public double Fraction(double u)
    {
        u -= Math.Floor(u);
        var x = Math.Abs(2 * u - 1);   // 1 at the lobe's ends, 0 at its middle
        return Shape switch
        {
            "scallop" => 1 - Math.Sin(Math.PI * u),
            "tulip" => 1 - (1 - x) * (1 - x),
            "crescent" => 1 - x * x,
            "notch" => Math.Abs(u - 0.5) < Width / 2 ? 1 - Math.Abs(u - 0.5) / (Width / 2) : 0,
            "stepped" => Math.Min(1, Math.Floor(x * Steps + 1e-9) / Steps),
            _ => 0,
        };
    }
}

/// <summary>A design family's cut-line ladder: the edge its rungs cut and the rungs, plainest first.</summary>
/// <param name="Family">The family row it was read from (a kinds row of gear-layers.json).</param>
/// <param name="Edge">One of <see cref="CutLines.Edges"/>.</param>
/// <param name="Rungs">At least one row; rung 0 is the family's plainest outline.</param>
public sealed record CutLineLadder(string Family, string Edge, IReadOnlyList<CutLineRow> Rungs);

/// <summary>A cut-line on one edge of a coverage: the canonical edge word and the row its rung chose.</summary>
public sealed record CutEdge(string Edge, CutLineRow Row);

/// <summary>
/// A part's metric for the evaluator, in the units the answer is wanted in: the length one unit of canonical s spans on
/// the part (its length along the bone; for a blob, whose "s" is already a height y in plan units, the units per plan
/// unit) and its mean section radius (circumference / 2 pi). Tiles in, tiles out; plan in, plan out.
/// </summary>
public readonly record struct PartMetric(double Length, double Radius);

/// <summary>
/// The cut-line vocabulary, the ladder reader and the evaluator's compiler (W5; see the section header above). Pure:
/// errors are notices, never exceptions, and equal inputs give equal bits.
/// </summary>
public static class CutLines
{
    /// <summary>The profile generators (PROPOSAL 3.2 step 3's list), a closed vocabulary: a new SHAPE is a new generator
    /// (code); a new DESIGN of an existing shape (another depth, count, width or step count) is a row.</summary>
    public static readonly IReadOnlyList<string> Shapes = ["straight", "scallop", "tulip", "crescent", "notch", "stepped"];

    /// <summary>The edge words a ladder cuts: the canonical body's lower and upper boundary of a coverage on a part
    /// (<see cref="LowerIsLowS"/>): the hem and the top of a coat, the rim of a cop, the lower edge of a lame or a helm.</summary>
    public static readonly IReadOnlyList<string> Edges = ["lower", "upper"];

    /// <summary>The ladder's key in a family row.</summary>
    public const string Key = "cutLines";

    /// <summary>Outline points per lobe: a 0.087-plan lobe is sampled every 0.0018 plan, a sagitta of about 1e-5 plan at
    /// the scallop's tightest curvature, three orders of magnitude under a pixel at eye8.</summary>
    public const int SamplesPerLobe = 48;

    /// <summary>A straight side is sampled at most this many degrees apart, so a full-turn side is short segments and the
    /// distance's wrap (the nearest copy of the point round the turn) is decided per short segment.</summary>
    internal const double SideStepDeg = 15;

    /// <summary>The deepest cut a row may ask for, in host radii (a cut through a whole radius is no longer an outline).</summary>
    public const double MaxDepth = 1.0;

    /// <summary>The outward step of the exposure probe, in canonical units: far above CoverAlgebra.Eps (1e-9, so the
    /// half-open convention never claims the probe for the cell itself), far below any cell (the thinnest band is 0.02).</summary>
    internal const double Probe = 1e-7;

    /// <summary>
    /// The canonical body's direction of s on a part (spec 3.8.1): on the torso, the neck, the traps and every blob (whose
    /// s is the height y) s rises toward the head, so the LOWER edge is the low-s end; on a limb (<c>arm.*</c>,
    /// <c>leg.*</c>) s runs from the root to the tip, which at rest hangs below it, so the lower edge is the high-s end.
    /// One rule, so a sleeve's cuff and a coat's hem are both "lower".
    /// </summary>
    public static bool LowerIsLowS(string part)
    {
        ArgumentNullException.ThrowIfNull(part);
        return !(part.StartsWith("arm.", StringComparison.Ordinal) || part.StartsWith("leg.", StringComparison.Ordinal));
    }

    /// <summary>Every family's ladder (the <c>cutLines</c> key of each kinds row of gear-layers.json, in family order),
    /// with one notice per broken ladder (it is then left out, so its family draws straight and says so at every rung
    /// above 0 through <see cref="At"/>).</summary>
    public static IReadOnlyDictionary<string, CutLineLadder> Ladders(GearLayersConfig cfg, out IReadOnlyList<string> notices)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        var list = new List<string>();
        var map = new Dictionary<string, CutLineLadder>(StringComparer.Ordinal);
        foreach (var (family, row) in cfg.Kinds.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            if (row[Key] is { } node && ReadLadder(family, node, list) is { } ladder)
                map[family] = ladder;
        notices = list;
        return map;
    }

    /// <summary>
    /// One family's ladder, <c>{ "edge": "lower", "rungs": [ row, ... ] }</c>. A broken rung invalidates the whole ladder
    /// (one notice): dropping only that rung would shift every rung above it and hand T4 the design T3 asked for.
    /// </summary>
    public static CutLineLadder? ReadLadder(string family, JsonNode node, List<string> notices)
    {
        ArgumentNullException.ThrowIfNull(family);
        ArgumentNullException.ThrowIfNull(notices);
        var p = $"{GearLayersConfig.LayersFile} kinds.{family}.{Key}";
        if (node is not JsonObject o)
        {
            notices.Add($"{p}: expected {{ \"edge\": ..., \"rungs\": [...] }}, so the ladder is ignored");
            return null;
        }
        foreach (var (k, _) in o)
            if (!LookConfigReader.IsProse(k) && k is not ("edge" or "rungs"))
                notices.Add($"{p}.{k}: unknown key, ignored");
        var edge = Str(o["edge"]);
        if (edge is null || !Edges.Contains(edge))
        {
            notices.Add($"{p}.edge: \"{edge}\" is not an edge word ({string.Join(", ", Edges)}), so the ladder is ignored");
            return null;
        }
        if (o["rungs"] is not JsonArray arr || arr.Count == 0)
        {
            notices.Add($"{p}.rungs: expected a non-empty list of cut-line rows, so the ladder is ignored");
            return null;
        }
        var rungs = new List<CutLineRow>();
        for (var i = 0; i < arr.Count; i++)
        {
            if (ReadRow($"{p}.rungs[{i}]", arr[i], notices) is not { } row)
            {
                notices.Add($"{p}: rung {i.ToString(CultureInfo.InvariantCulture)} is broken, so the whole ladder is ignored (a dropped rung would shift every rung above it)");
                return null;
            }
            rungs.Add(row);
        }
        return new CutLineLadder(family, edge, rungs);
    }

    /// <summary>
    /// One cut-line row, <c>{ "shape": "scallop", "depth": 0.25, "count": 7 }</c> (<c>width</c> for a notch, <c>steps</c>
    /// for a stepped edge). Straight takes no size. Every other shape needs a depth in (0, <see cref="MaxDepth"/>] and a
    /// count above 0; a size out of range is a notice and the row is null, never a clamped guess.
    /// </summary>
    public static CutLineRow? ReadRow(string where, JsonNode? node, List<string> notices)
    {
        ArgumentNullException.ThrowIfNull(notices);
        if (node is not JsonObject o)
        {
            notices.Add($"{where}: expected a cut-line row object");
            return null;
        }
        foreach (var (k, _) in o)
            if (!LookConfigReader.IsProse(k) && k is not ("shape" or "depth" or "count" or "width" or "steps"))
                notices.Add($"{where}.{k}: unknown key, ignored");
        var shape = Str(o["shape"]);
        if (shape is null || !Shapes.Contains(shape))
        {
            notices.Add($"{where}.shape: \"{shape}\" is not a cut-line shape ({string.Join(", ", Shapes)})");
            return null;
        }
        if (shape == "straight")
        {
            if (o["depth"] is not null || o["count"] is not null)
                notices.Add($"{where}: a straight edge takes no depth or count, ignored");
            return CutLineRow.Straight;
        }
        var depth = Num(o["depth"]);
        var count = Num(o["count"]);
        var width = o["width"] is null ? 0.5 : Num(o["width"]);
        var steps = o["steps"] is null ? 2 : Num(o["steps"]);
        string? bad = null;
        if (depth is not { } d || !(d > 0) || d > MaxDepth) bad = $"depth {Text(depth)} is not in (0, {Text(MaxDepth)}] host radii";
        else if (count is not { } c || !(c > 0)) bad = $"count {Text(count)} is not a positive number of lobes per turn";
        else if (width is not { } w || !(w > 0) || w > 1) bad = $"width {Text(width)} is not in (0, 1]";
        else if (steps is not { } st || st < 1 || st != Math.Floor(st)) bad = $"steps {Text(steps)} is not a whole number at least 1";
        if (bad is not null)
        {
            notices.Add($"{where}: {bad}");
            return null;
        }
        if (shape != "notch" && o["width"] is not null) notices.Add($"{where}.width: only a notch reads a width, ignored");
        if (shape != "stepped" && o["steps"] is not null) notices.Add($"{where}.steps: only a stepped edge reads steps, ignored");
        return new CutLineRow(shape, depth!.Value, count!.Value, width!.Value, (int)steps!.Value);
    }

    /// <summary>
    /// The cut a family's ladder gives at <paramref name="rung"/> (the stack's cutLine param, VS1b's interface: 0 the
    /// plainest, each rung sharper or more elaborate). A rung past the ladder's end - or above 0 on a family with no
    /// ladder - is one notice and draws the ladder's top rung (straight with no ladder): the tier asked for more outline
    /// than the family declares, which the designer must see, and the figure still shows the most the family has. A
    /// negative rung is a notice and draws rung 0. Null only for a family with no ladder (a plain edge).
    /// </summary>
    public static CutEdge? At(IReadOnlyDictionary<string, CutLineLadder> ladders, string family, int rung, List<string> notices)
    {
        ArgumentNullException.ThrowIfNull(ladders);
        ArgumentNullException.ThrowIfNull(family);
        ArgumentNullException.ThrowIfNull(notices);
        var r = rung.ToString(CultureInfo.InvariantCulture);
        if (!ladders.TryGetValue(family, out var ladder))
        {
            if (rung != 0)
                notices.Add($"[layers] family '{family}' has no {Key} ladder, but its cutLine rung is {r}; it draws straight");
            return null;
        }
        if (rung < 0)
        {
            notices.Add($"[layers] family '{family}': cutLine rung {r} is below its ladder; rung 0 drawn");
            rung = 0;
        }
        if (rung >= ladder.Rungs.Count)
        {
            notices.Add($"[layers] family '{family}': cutLine rung {r} is past its {Key} ladder's end ({ladder.Rungs.Count.ToString(CultureInfo.InvariantCulture)} rungs); its top rung drawn");
            rung = ladder.Rungs.Count - 1;
        }
        return new CutEdge(ladder.Edge, ladder.Rungs[rung]);
    }

    /// <summary>The evaluator for one part of a coverage, compiled once (see <see cref="CutOutline"/>).</summary>
    public static CutOutline Compile(IReadOnlyList<CoverCell> cover, string part, PartMetric metric, CutEdge? cut = null)
        => new(cover, part, metric, cut);

    /// <summary>The signed distance (positive inside) from a canonical point to the profiled boundary of
    /// <paramref name="cover"/> on <paramref name="part"/>, in <paramref name="metric"/>'s units. The one-off form of
    /// <see cref="CutOutline.SignedDistance"/>; compile once to evaluate many points.</summary>
    public static double SignedDistance(IReadOnlyList<CoverCell> cover, string part, double s, double thetaDeg, PartMetric metric,
                                        CutEdge? cut = null)
        => Compile(cover, part, metric, cut).SignedDistance(s, thetaDeg);

    internal static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    internal static double? Num(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) && double.IsFinite(d) ? d : null;

    private static string Text(double? v) => v is { } d ? d.ToString("0.####", CultureInfo.InvariantCulture) : "(missing)";
}

/// <summary>
/// THE EVALUATOR (W5): the boundary of a coverage on one part, its <see cref="CutEdge"/> applied, as polylines in the
/// part's metric (x = theta in radians x radius, y = s x length). A side of a cell is boundary where the point just
/// outside it lies in no cell of the coverage (two tiles of one coverage share no edge); the side the cut names
/// (<see cref="CutLines.LowerIsLowS"/>) is moved INTO its cell by the row's profile wherever it is boundary, and that
/// cell's theta sides start where the profile leaves them, so the outline is closed. Membership, the signed distance, the
/// outline and its length all read these polylines, so a mesh cut, a chart and a gate see one edge.
///
/// RUNS. The exposed pieces of the cut side are joined into RUNS: maximal chains of pieces at one s whose theta ends meet
/// (modulo a turn), whichever cells they came from. A run is one design line and takes ONE profile: its lobe count from
/// its total arc, its phase from its start, and one depth, the row's depth clamped to half the span of the shortest cell
/// it crosses (so the profile never crosses any of its cells' other side; the clamp is a <see cref="Notices"/> line,
/// because on a short band it can make two tier rungs read alike). A run that closes round the turn has no start, so its
/// phase is anchored at theta 0, the canonical front centre: a closed hem is the same outline however the region table
/// splits it, and is mirror-symmetric about the front, since every profile is symmetric within its lobe. An open run lays
/// a whole number of lobes from end to end, so it is symmetric about its own middle and a left and a right run mirror.
/// Two pieces at different s never join: the step between them is a real corner of the design, drawn as a theta side.
/// </summary>
public sealed class CutOutline
{
    private readonly List<CoverCell> _on;
    private readonly PartMetric _m;
    private readonly CutEdge? _cut;
    private readonly bool _lowS;
    private readonly List<List<(double S, double Th)>> _lines = [];
    private readonly List<(double Ax, double Ay, double Bx, double By)> _segs = [];
    private readonly double _turn;
    private readonly List<Run> _runs = [];
    private readonly List<RunPiece> _pieces = [];
    private readonly List<string> _notices = [];

    /// <summary>One run of the cut side (see the class summary): its s, its start and total arc in degrees, whether it
    /// closes round the turn, its whole lobe count and its one depth in canonical s.</summary>
    private readonly record struct Run(double Sv, double Start, double Arc, bool Closed, int Lobes, double DepthS);

    /// <summary>One exposed piece of a cell's cut side: its s, its theta from <see cref="T0"/> (in [0, 360)) to
    /// <see cref="T1"/> = T0 + its length, half the span of the cell it came from, and the run it belongs to.</summary>
    private sealed record RunPiece(double Sv, double T0, double T1, double HalfSpan)
    {
        public int Run { get; set; } = -1;
    }

    internal CutOutline(IReadOnlyList<CoverCell> cover, string part, PartMetric metric, CutEdge? cut)
    {
        ArgumentNullException.ThrowIfNull(cover);
        ArgumentNullException.ThrowIfNull(part);
        if (!(metric.Length > 0) || !(metric.Radius > 0))
            throw new ArgumentOutOfRangeException(nameof(metric), metric, "a part's length and radius are positive");
        Part = part;
        _m = metric;
        _cut = cut is { Row.IsStraight: false } ? cut : null;
        _lowS = CutLines.LowerIsLowS(part);
        _on = cover.Where(c => string.Equals(c.Part, part, StringComparison.Ordinal)).ToList();
        _turn = 2 * Math.PI * metric.Radius;
        if (_cut is not null) BuildRuns();
        foreach (var c in _on) AddCell(c);
        // The cut side, one polyline per run, sampled SamplesPerLobe points per lobe from the run's start; a closed run's
        // line runs from theta 0 to 360, so its two ends are one point.
        for (var r = 0; r < _runs.Count; r++)
        {
            var run = _runs[r];
            var n = run.Lobes * CutLines.SamplesPerLobe;
            var line = new List<(double S, double Th)>(n + 1);
            for (var k = 0; k <= n; k++)
            {
                var th = run.Start + run.Arc * k / n;
                line.Add((Profiled(run, th), th));
            }
            _lines.Add(line);
        }
        foreach (var line in _lines)
            for (var i = 0; i + 1 < line.Count; i++)
            {
                var (ax, ay) = Xy(line[i]);
                var (bx, by) = Xy(line[i + 1]);
                _segs.Add((ax, ay, bx, by));
            }
    }

    /// <summary>The part the outline lies on.</summary>
    public string Part { get; }

    /// <summary>What the compile had to settle and the designer must see: one line per run whose depth was clamped by
    /// the shortest cell it crosses (the outline is still drawn, at the clamped depth). Empty when the row drew as
    /// written.</summary>
    public IReadOnlyList<string> Notices => _notices;

    /// <summary>The boundary as polylines in canonical (s, theta degrees); theta runs on continuously along a line (a
    /// full-turn hem runs from its cell's start to start + 360).</summary>
    public IReadOnlyList<IReadOnlyList<(double S, double Th)>> Lines => _lines;

    /// <summary>The boundary's total length in the metric's units.</summary>
    public double Length => _segs.Sum(g => Math.Sqrt((g.Bx - g.Ax) * (g.Bx - g.Ax) + (g.By - g.Ay) * (g.By - g.Ay)));

    /// <summary>Whether a canonical point lies inside the PROFILED coverage: inside a cell by the half-open convention
    /// (<see cref="CoverAlgebra.CellContains"/>) and, where that cell's cut side is boundary, on the layer's side of the
    /// profile.</summary>
    public bool Inside(double s, double thetaDeg)
    {
        foreach (var c in _on)
        {
            if (!CoverAlgebra.CellContains(c, s, thetaDeg)) continue;
            if (_cut is not null && CutSideValue(c) is { } sv && Exposed(sv, thetaDeg, Outward(c)))
            {
                var edge = ProfiledAt(sv, thetaDeg);
                if (CutAtLowS(c) ? s < edge : s > edge) continue;
            }
            return true;
        }
        return false;
    }

    /// <summary>
    /// The signed distance from a canonical point to the boundary, in the metric's units: positive inside
    /// (<see cref="Inside"/>), negative outside, to the nearest copy of the point round the turn. Negative infinity when
    /// the coverage holds no cell on the part (no edge, nothing covered); positive infinity when it covers the whole part
    /// with no boundary at all.
    /// </summary>
    public double SignedDistance(double s, double thetaDeg)
    {
        if (_segs.Count == 0) return _on.Count == 0 ? double.NegativeInfinity : double.PositiveInfinity;
        var (px, py) = Xy((s, thetaDeg));
        var best = double.PositiveInfinity;
        foreach (var (ax, ay, bx, by) in _segs)
        {
            // The nearest copy of the point round the turn, decided per segment (every segment spans under half a turn).
            var mx = (ax + bx) / 2;
            var qx = px - _turn * Math.Round((px - mx) / _turn);
            var dx = bx - ax;
            var dy = by - ay;
            var len2 = dx * dx + dy * dy;
            var t = len2 > 0 ? Math.Clamp(((qx - ax) * dx + (py - ay) * dy) / len2, 0, 1) : 0;
            var ex = ax + dx * t - qx;
            var ey = ay + dy * t - py;
            var d2 = ex * ex + ey * ey;
            if (d2 < best) best = d2;
        }
        var d = Math.Sqrt(best);
        return Inside(s, thetaDeg) ? d : -d;
    }

    // ---- building the outline ----------------------------------------------------------------------------------------

    private (double X, double Y) Xy((double S, double Th) p) => (p.Th * Math.PI / 180 * _m.Radius, Finite(p.S) * _m.Length);

    /// <summary>A blob's open end (apex, bottom) as 1 plan unit out, CoverAlgebra's own convention: no head is that big.</summary>
    private static double Finite(double v) => double.IsPositiveInfinity(v) ? 1 : double.IsNegativeInfinity(v) ? -1 : v;

    private static (double Th0, double Th1) ArcOf(CoverCell c)
        => CoverAlgebra.IsFull((c.Th0, c.Th1)) ? (c.Th0, c.Th0 + 360) : (c.Th0, c.Th1);

    /// <summary>Whether the cut lies on a cell's low-s side (lower on a torso-like part, upper on a limb).</summary>
    private bool CutAtLowS(CoverCell c) => (_cut!.Edge == "lower") == _lowS;

    /// <summary>The finite s of the cell's cut side, or null where that side is an open blob end.</summary>
    private double? CutSideValue(CoverCell c)
    {
        var v = CutAtLowS(c) ? c.S0 : c.S1;
        return double.IsFinite(v) ? v : null;
    }

    /// <summary>The outward probe's s offset of the cell's cut side: below the low side, above the high one.</summary>
    private double Outward(CoverCell c) => CutAtLowS(c) ? -CutLines.Probe : CutLines.Probe;

    /// <summary>Whether the side at s = <paramref name="sv"/> is boundary at theta: the point just outside it lies in no
    /// cell of the coverage on the part.</summary>
    private bool Exposed(double sv, double thetaDeg, double outward)
        => !_on.Any(o => CoverAlgebra.CellContains(o, sv + outward, thetaDeg));

    /// <summary>Two angles equal modulo a turn, to the algebra's epsilon.</summary>
    private static bool SameAngle(double a, double b) => Math.Abs(Mod360(a - b + 180) - 180) <= CoverAlgebra.Eps;

    /// <summary>
    /// The runs of the cut side (see the class summary). Every exposed piece of every cell's cut side is collected (cut at
    /// every cell's theta ends, so each piece's exposure is one fact), the same piece from two overlapping cells is kept
    /// once with the shorter cell's half span, and the pieces are chained: a piece's successor is the piece at the same s
    /// that starts where it ends, modulo a turn. Chains with a first piece are open runs (in order of their first piece,
    /// sorted by s then theta, so equal inputs give equal bits); what remains are cycles, the runs closed round the turn.
    /// </summary>
    private void BuildRuns()
    {
        var thetaEnds = _on.SelectMany(o => new[] { o.Th0, o.Th1 }).ToList();
        foreach (var c in _on)
        {
            if (CutSideValue(c) is not { } sv) continue;
            var (a0, a1) = ArcOf(c);
            var half = (Finite(c.S1) - Finite(c.S0)) / 2;
            foreach (var (t0, t1) in Pieces(a0, a1, thetaEnds, wrap: true))
            {
                if (!Exposed(sv, Mod360((t0 + t1) / 2), Outward(c))) continue;
                var n0 = Mod360(t0);
                var len = t1 - t0;
                var same = _pieces.FindIndex(p => Math.Abs(p.Sv - sv) <= CoverAlgebra.Eps && SameAngle(p.T0, n0)
                                                  && Math.Abs(p.T1 - p.T0 - len) <= CoverAlgebra.Eps);
                if (same >= 0)
                {
                    if (half < _pieces[same].HalfSpan) _pieces[same] = _pieces[same] with { HalfSpan = half };
                    continue;
                }
                _pieces.Add(new RunPiece(sv, n0, n0 + len, half));
            }
        }
        _pieces.Sort((a, b) => a.Sv != b.Sv ? a.Sv.CompareTo(b.Sv) : a.T0.CompareTo(b.T0));

        var next = new int[_pieces.Count];
        var hasPrev = new bool[_pieces.Count];
        for (var i = 0; i < _pieces.Count; i++)
        {
            next[i] = -1;
            for (var j = 0; j < _pieces.Count; j++)
                if (j != i && Math.Abs(_pieces[i].Sv - _pieces[j].Sv) <= CoverAlgebra.Eps && SameAngle(_pieces[i].T1, _pieces[j].T0))
                {
                    next[i] = j;
                    hasPrev[j] = true;
                    break;
                }
        }
        var want = _cut!.Row.Depth * _m.Radius / _m.Length;
        void Chain(int first, bool cycle)
        {
            var members = new List<int>();
            for (var i = first; i >= 0 && _pieces[i].Run < 0; i = next[i])
            {
                _pieces[i].Run = _runs.Count;
                members.Add(i);
            }
            // A run is closed only when its chain comes back to its first piece; a remainder that meets an earlier run
            // instead (only overlapping cells could make one) stays open, so it never claims a turn it does not span.
            var closed = cycle && next[members[^1]] == first;
            var arc = members.Sum(i => _pieces[i].T1 - _pieces[i].T0);
            var p0 = _pieces[first];
            var lobes = Math.Max(1, (int)Math.Round(_cut.Row.Count * arc / 360.0, MidpointRounding.AwayFromZero));
            var depth = Math.Min(want, members.Min(i => _pieces[i].HalfSpan));
            var run = new Run(p0.Sv, closed ? 0 : p0.T0, arc, closed, lobes, depth);
            if (depth < want - CoverAlgebra.Eps)
                _notices.Add(string.Create(CultureInfo.InvariantCulture,
                    $"[layers] cut-line '{_cut.Row.Shape}' on '{Part}' ({_cut.Edge} edge at s {p0.Sv:0.####}, theta {run.Start:0.##}..{run.Start + arc:0.##}): depth {want:0.####} s clamped to {depth:0.####}, half the span of the shortest cell it crosses, so its rungs may read alike there"));
            _runs.Add(run);
        }
        for (var i = 0; i < _pieces.Count; i++)
            if (!hasPrev[i] && _pieces[i].Run < 0) Chain(i, cycle: false);
        for (var i = 0; i < _pieces.Count; i++)
            if (_pieces[i].Run < 0) Chain(i, cycle: true);
    }

    /// <summary>The profiled s of a run at theta: the run's s moved into its cells by depth x the row's fraction at the
    /// lobe phase, measured from the run's start over its whole arc (one formula for open and closed runs: a theta inside
    /// an open run is at most its arc past its start).</summary>
    private double Profiled(Run run, double thetaDeg)
    {
        var d = Mod360(thetaDeg - run.Start);
        // A theta a rounding step outside an open run's ends (ProfiledAt admits its pieces' ends to 1e-9) reads the
        // nearer end, never the far side of the turn.
        if (!run.Closed && d > run.Arc) d = d > (run.Arc + 360) / 2 ? 0 : run.Arc;
        var dv = run.DepthS * _cut!.Row.Fraction(d / run.Arc * run.Lobes);
        return (_cut.Edge == "lower") == _lowS ? run.Sv + dv : run.Sv - dv;
    }

    /// <summary>The profiled s of the cut side at s = <paramref name="sv"/> and theta: the run whose piece holds theta
    /// (ends included: two pieces of one run agree where they meet, and two runs at one s never meet, or they would be
    /// one), else <paramref name="sv"/> itself (no exposed cut side there).</summary>
    private double ProfiledAt(double sv, double thetaDeg)
    {
        foreach (var p in _pieces)
            if (Math.Abs(p.Sv - sv) <= CoverAlgebra.Eps && Mod360(thetaDeg - p.T0 + 1e-9) <= p.T1 - p.T0 + 2e-9)
                return Profiled(_runs[p.Run], thetaDeg);
        return sv;
    }

    private static double Mod360(double a)
    {
        var m = a % 360.0;
        return m < 0 ? m + 360.0 : m;
    }

    private void AddCell(CoverCell c)
    {
        var (a0, a1) = ArcOf(c);
        // The two s sides (an open blob end is no side: nothing lies past it).
        foreach (var low in new[] { true, false })
        {
            var sv = low ? c.S0 : c.S1;
            if (!double.IsFinite(sv)) continue;
            var outward = low ? -CutLines.Probe : CutLines.Probe;
            var cutHere = _cut is not null && CutAtLowS(c) == low;
            foreach (var (t0, t1) in Pieces(a0, a1, _on.SelectMany(o => new[] { o.Th0, o.Th1 }), wrap: true))
            {
                if (!Exposed(sv, Mod360((t0 + t1) / 2), outward)) continue;
                // The cut side's exposed pieces are drawn by their RUN (the constructor), never per cell.
                if (cutHere) continue;
                var line = new List<(double S, double Th)>();
                var n = Math.Max(1, (int)Math.Ceiling((t1 - t0) / CutLines.SideStepDeg - 1e-9));
                for (var k = 0; k <= n; k++) line.Add((sv, t0 + (t1 - t0) * k / n));
                _lines.Add(line);
            }
        }
        // The two theta sides of an arc cell, from where the profile leaves them at the cut end.
        if (CoverAlgebra.IsFull((c.Th0, c.Th1))) return;
        foreach (var (th, outward) in new[] { (c.Th0, -1.0), (c.Th1, 1.0) })
        {
            var probeTh = Mod360(th + outward * 1e-6);
            foreach (var (s0, s1) in Pieces(Finite(c.S0), Finite(c.S1), _on.SelectMany(o => new[] { Finite(o.S0), Finite(o.S1) }), wrap: false))
            {
                if (_on.Any(o => CoverAlgebra.CellContains(o, (s0 + s1) / 2, probeTh))) continue;
                var lo = s0;
                var hi = s1;
                // Where the cut side is boundary at this corner, the theta side runs from the profiled corner, not the
                // cell's end, so the outline closes and no stub of it stands in the cut-away area.
                var inside = Mod360(th - outward * 1e-6);
                if (_cut is not null && CutSideValue(c) is { } sv && Exposed(sv, inside, Outward(c)))
                {
                    var edge = ProfiledAt(sv, inside);
                    if (CutAtLowS(c)) lo = Math.Max(lo, Math.Min(edge, hi));
                    else hi = Math.Min(hi, Math.Max(edge, lo));
                }
                if (hi - lo <= CoverAlgebra.Eps) continue;
                _lines.Add([(lo, th), (hi, th)]);
            }
        }
    }

    /// <summary>
    /// [lo, hi] cut at every one of <paramref name="cuts"/> that falls strictly inside it (theta values moved by whole
    /// turns into the interval's frame when <paramref name="wrap"/>), as consecutive pieces: the sub-sides whose exposure
    /// is one fact each, because another cell can only begin or end at one of its own ends.
    /// </summary>
    private static IEnumerable<(double A, double B)> Pieces(double lo, double hi, IEnumerable<double> cuts, bool wrap)
    {
        var at = new SortedSet<double> { lo, hi };
        foreach (var v in cuts)
        {
            if (!double.IsFinite(v)) continue;
            var x = wrap ? lo + Mod360(v - lo) : v;
            if (x > lo + CoverAlgebra.Eps && x < hi - CoverAlgebra.Eps) at.Add(x);
        }
        var list = at.ToList();
        for (var i = 0; i + 1 < list.Count; i++) yield return (list[i], list[i + 1]);
    }
}

/// <summary>
/// One inward-face rule (PROPOSAL rev 2 section 3.3, "Totals, face by face"): the cells of a face the armor leaves open,
/// the strata that may still cover it, and the face's total over the skin.
/// </summary>
/// <param name="Id">The rule's name (<c>armpit</c>, <c>innerThigh</c>).</param>
/// <param name="At">The coverage selectors of the face, as written.</param>
/// <param name="Carry">The strata the face carries, each with the RELATIVE scale of its step on the face (the suit at 1;
/// mail at its face step). Every other stratum leaves the face uncovered.</param>
/// <param name="Max">The face's total over the skin, plan units at the standard build: the gate number of PROPOSAL 3.3's
/// face table that the carried steps must meet. A gate, never a thickness any layer is set to.</param>
/// <param name="Cells">The face's compiled cells.</param>
public sealed record FaceRule(string Id, IReadOnlyList<string> At, IReadOnlyDictionary<string, double> Carry, double Max,
                              IReadOnlyList<CoverCell> Cells);

/// <summary>
/// THE FACE RULES (W5): an inward face carries the suit or mail only (PROPOSAL 3.3). A layer of a stratum the face does
/// not carry loses the face's cells from its coverage (the do's armpit cut-out, the haidate as a front apron); a layer of
/// a carried stratum keeps them, its step there scaled by the rule (relative, like every modifier: never an absolute
/// thickness). Applied as a coverage transform on the composed layers, so the stack, the masks and every gate that reads
/// coverage see the open face with no rule of its own.
/// </summary>
public static class CoverFaces
{
    /// <summary>The face rows' key (a block of gear-layers.json beside <c>regions</c>; request S2.W5-1 admits it).</summary>
    public const string Key = "faces";

    /// <summary>
    /// The face rows, <c>{ "&lt;id&gt;": { "at": [selectors], "carry": { "&lt;stratum&gt;": scale }, "max": total } }</c>.
    /// A row whose selectors do not compile, that names a stratum the table lacks, gives a scale outside (0, 1] or a
    /// negative total, or overlaps an earlier face, is one notice and left out (a point under two faces would carry two
    /// rules). The rows come out in id order.
    /// </summary>
    public static IReadOnlyList<FaceRule> Read(JsonNode? block, GearLayersConfig cfg, out IReadOnlyList<string> notices)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        var list = new List<string>();
        var rules = new List<FaceRule>();
        notices = list;
        if (block is null) return rules;
        var p0 = $"{GearLayersConfig.LayersFile} {Key}";
        if (block is not JsonObject o)
        {
            list.Add($"{p0}: expected an object of face rows, ignored");
            return rules;
        }
        foreach (var (id, node) in o.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (LookConfigReader.IsProse(id)) continue;
            var p = $"{p0}.{id}";
            if (node is not JsonObject row)
            {
                list.Add($"{p}: expected a face row object, ignored");
                continue;
            }
            foreach (var (k, _) in row)
                if (!LookConfigReader.IsProse(k) && k is not ("at" or "carry" or "max"))
                    list.Add($"{p}.{k}: unknown key, ignored");
            var at = row["at"] is JsonArray a ? a.Select(CutLines.Str).ToList() : null;
            if (at is null || at.Count == 0 || at.Any(x => x is null))
            {
                list.Add($"{p}.at: expected a non-empty list of coverage selectors, so the face is ignored");
                continue;
            }
            var selectors = at.Select(x => x!).ToList();
            var cells = LayerCoverage.Compile(selectors, cfg, out var errors);
            if (errors.Count > 0)
            {
                list.Add($"{p}.at: {string.Join("; ", errors)}, so the face is ignored");
                continue;
            }
            var carry = new Dictionary<string, double>(StringComparer.Ordinal);
            string? bad = null;
            if (row["carry"] is not JsonObject co) bad = "carry: expected { \"<stratum>\": scale }";
            else
                foreach (var (stratum, sn) in co)
                {
                    if (LookConfigReader.IsProse(stratum)) continue;
                    if (!cfg.Strata.ContainsKey(stratum)) bad ??= $"carry.{stratum}: no such stratum";
                    else if (CutLines.Num(sn) is not { } k || !(k > 0) || k > 1) bad ??= $"carry.{stratum}: the scale is not in (0, 1]";
                    else carry[stratum] = k;
                }
            var max = CutLines.Num(row["max"]);
            if (bad is null && (max is not { } m || m < 0)) bad = "max: expected a total at least 0";
            if (bad is null && rules.FirstOrDefault(r => CoverAlgebra.Overlaps(r.Cells, cells)) is { } other)
                bad = $"its cells overlap face '{other.Id}'";
            if (bad is not null)
            {
                list.Add($"{p}: {bad}, so the face is ignored");
                continue;
            }
            rules.Add(new FaceRule(id, selectors, carry, max!.Value, cells));
        }
        return rules;
    }

    /// <summary>The face rule a canonical point lies on, or null off every face.</summary>
    public static FaceRule? At(IReadOnlyList<FaceRule> faces, string part, double s, double thetaDeg)
    {
        ArgumentNullException.ThrowIfNull(faces);
        return faces.FirstOrDefault(f => LayerCoverage.Contains(f.Cells, part, s, thetaDeg));
    }

    /// <summary>A coverage of a layer of <paramref name="stratum"/> with every face that does not carry the stratum taken
    /// out (<see cref="CoverAlgebra.Subtract"/>, exact on cells).</summary>
    public static IReadOnlyList<CoverCell> Cut(IReadOnlyList<CoverCell> cover, string stratum, IReadOnlyList<FaceRule> faces)
    {
        ArgumentNullException.ThrowIfNull(cover);
        ArgumentNullException.ThrowIfNull(faces);
        var current = cover;
        foreach (var f in faces)
            if (!f.Carry.ContainsKey(stratum)) current = CoverAlgebra.Subtract(current, f.Cells);
        return current;
    }

    /// <summary>
    /// The face rules applied to composed layers, in their order: a layer of a stratum a face does not carry loses the
    /// face (<see cref="Cut"/>); a layer of a carried stratum whose scale is under 1 is SPLIT where it meets the face into
    /// the layer off the face and one face piece (piece id <c>&lt;piece&gt;.face.&lt;id&gt;</c>) that covers the face with
    /// every thickness of its profile scaled - the mail gusset under the arm - so the one thickness formula
    /// (StrataPlacer.TEff) stands it at the face step with no rule of its own. A layer with no cells (a hang, a strap) and
    /// the miss placeholder are kept as they are.
    /// </summary>
    public static IReadOnlyList<LayerInstance> Apply(IReadOnlyList<LayerInstance> layers, IReadOnlyList<FaceRule> faces)
    {
        ArgumentNullException.ThrowIfNull(layers);
        ArgumentNullException.ThrowIfNull(faces);
        var output = new List<LayerInstance>();
        foreach (var l in layers)
        {
            if (l.Cover.Count == 0 || l.Kind == GearLayers.PlaceholderKind)
            {
                output.Add(l);
                continue;
            }
            var rest = Cut(l.Cover, l.Stratum, faces);
            var pieces = new List<LayerInstance>();
            foreach (var f in faces)
            {
                if (!f.Carry.TryGetValue(l.Stratum, out var k) || k >= 1) continue;
                var on = CoverAlgebra.Subtract(rest, CoverAlgebra.Subtract(rest, f.Cells));
                if (on.Count == 0) continue;
                rest = CoverAlgebra.Subtract(rest, f.Cells);
                pieces.Add(l with { PieceId = $"{l.PieceId}.face.{f.Id}", Cover = on, Delta = l.Delta * k, Profile = Scaled(l.Profile, k) });
            }
            output.Add(l with { Cover = rest });
            output.AddRange(pieces);
        }
        return output;
    }

    /// <summary>Every thickness of a profile times <paramref name="k"/> (the scalar, its keys, its relief, its shape, its
    /// crown, a band's d and a bucket's offsets): the relative step a face carries.</summary>
    private static LayerProfile Scaled(LayerProfile p, double k)
        => new(p.Delta * k,
               p.DeltaKeys.ToDictionary(kv => kv.Key,
                   kv => (IReadOnlyList<(double S, double Delta)>)kv.Value.Select(x => (x.S, x.Delta * k)).ToList(), StringComparer.Ordinal),
               p.Relief.ToDictionary(kv => kv.Key,
                   kv => (IReadOnlyDictionary<string, IReadOnlyList<(double S, double Dt)>>)kv.Value.ToDictionary(
                       r => r.Key, r => (IReadOnlyList<(double S, double Dt)>)r.Value.Select(x => (x.S, x.Dt * k)).ToList(), StringComparer.Ordinal),
                   StringComparer.Ordinal),
               p.Shape.Select(x => (x.S, x.T * k)).ToList(), p.Crown * k, p.CrownAt, p.BandD * k,
               p.Size is { } z ? (z.R, z.Dx * k, z.Dy * k, z.Dz * k) : null);
}
