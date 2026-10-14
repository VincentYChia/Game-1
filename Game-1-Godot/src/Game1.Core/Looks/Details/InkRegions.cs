namespace Game1.Core.Looks;

/// <summary>
/// D176: one record of a look's (or a held item's) INK region table. A vertex carries only an INDEX into the table
/// (the field region in CUSTOM3.r, the border region in CUSTOM2.w, both read through a <c>flat</c> varying); the record
/// holds what the vertex has no room for: the chart bounds, the kind, the pattern or motif, the ink role, the period,
/// the contrast and the inset. Band edges are drawn from the interpolated chart (u, v) and the signed edge distance z,
/// never from the index, so a band stays pixel-exact along a cut edge (spec 5.12.4, T98).
/// </summary>
/// <param name="U0">The chart u bounds (tiles, spec 5.12.3).</param>
/// <param name="U1">See <paramref name="U0"/>.</param>
/// <param name="V0">The chart v bounds (tiles along the bone); a band is <c>smoothstep(v0 - fw, v0 + fw, v)</c>.</param>
/// <param name="V1">See <paramref name="V0"/>.</param>
/// <param name="Kind"><c>border</c>, <c>band</c> or <c>field</c> (<see cref="GearGrammar.InkRegionKinds"/>).</param>
/// <param name="PatternOrMotif">A field pattern (<see cref="GearGrammar.FieldPatterns"/>) or a motif
/// (<see cref="GearGrammar.Motifs"/>).</param>
/// <param name="Role">An ink role (<see cref="GearGrammar.InkRoles"/>): value only, never a hue, never emission (C1).</param>
/// <param name="Period">Tiles per repeat at this record's density.</param>
/// <param name="Contrast">The pattern's amplitude (mean-preserving: it averages to the base value).</param>
/// <param name="Inset">A border's distance from its edge along the surface (the z it is drawn round).</param>
public sealed record InkRegion(float U0, float U1, float V0, float V1, string Kind, string PatternOrMotif,
                               string Role, float Period, float Contrast, float Inset)
{
    /// <summary>
    /// The u of one full turn of the record's chart (tiles; the chart's wrap, SurfaceChart.WrapOf), or 0 on an open
    /// chart. JF: the chart's u runs 0 to the wrap and starts again at theta 0 (the back centre of a Planoman torso), and
    /// a record whose span crosses that seam is written in the builder's unwrapped frame (u0 below 0, or u1 past one
    /// turn); with its wrap the vertex test and the shader test u, u + wrap and u - wrap, so a seam band, a lacing row or
    /// a back strap's stitching is drawn on both sides of the seam instead of losing one half. An init member, not a
    /// positional one, so every existing record (and every record on an open chart) reads 0 and draws as before.
    /// </summary>
    public float Wrap { get; init; }
}

/// <summary>
/// The INK region table and its packed layout (D176; people spec 5.12.4 "The INK region table"). Foundation-owned:
/// F1c froze the layout and the signatures, F2d fills <see cref="Build"/> and <see cref="Pack"/>, F2e uploads the
/// packed floats as a per-instance uniform array on the look's own material instance (looks are few and cached, fact
/// 172) and on each held item's, which also carries its sign's shape index and its cartouche (part, s0, s1, R) as
/// separate uniforms.
///
/// THE LAYOUT (frozen): <see cref="MaxRecords"/> records of <see cref="FloatsPerRecord"/> floats (48 bytes), record i
/// at floats [12 i, 12 i + 12): u0, u1, v0, v1, kind code, pattern code, role code, period, contrast, inset, the wrap
/// (JF: the first of the two floats reserved "for a later field", so no record moved), then one zero reserved. Codes
/// are indices into closed vocabularies
/// (<see cref="KindCode"/>, <see cref="PatternCode"/>, <see cref="RoleCode"/>), so the shader switches on small integers
/// and a word never crosses into GPU memory. A vertex with no region carries <see cref="NoRegionByte"/> in CUSTOM3.r and
/// <see cref="NoRegionFloat"/> in CUSTOM2.w: values outside 0-15, so "no region" never aliases record 0.
/// </summary>
public static class InkRegions
{
    /// <summary>Records per look (D176's 4-bit index; <c>budgets.inkRegionsPerLook</c> is 16 and may not exceed this).</summary>
    public const int MaxRecords = 16;
    /// <summary>Floats per packed record: eleven used (the wrap since JF), one reserved.</summary>
    public const int FloatsPerRecord = 12;
    /// <summary>Bytes per packed record (spec 5.12.4: 16 x 48 B per look).</summary>
    public const int BytesPerRecord = FloatsPerRecord * sizeof(float);

    /// <summary>The field-region index of a vertex that is in no region (CUSTOM3.r).</summary>
    public const byte NoRegionByte = 255;
    /// <summary>The border-region index of a vertex that is in no border (CUSTOM2.w).</summary>
    public const float NoRegionFloat = -1f;

    /// <summary>Offsets of a packed record's floats.</summary>
    public const int OffU0 = 0, OffU1 = 1, OffV0 = 2, OffV1 = 3, OffKind = 4, OffPattern = 5, OffRole = 6,
                     OffPeriod = 7, OffContrast = 8, OffInset = 9, OffWrap = 10;

    /// <summary>The kind code: the index in <see cref="GearGrammar.InkRegionKinds"/> (border 0, band 1, field 2), or -1.</summary>
    public static int KindCode(string kind) => GearGrammar.IndexOf(GearGrammar.InkRegionKinds, kind);

    /// <summary>The pattern code: a field pattern's index in <see cref="GearGrammar.FieldPatterns"/> (0-16), or a motif's
    /// index in <see cref="GearGrammar.Motifs"/> plus 17 (17-28); -1 for any other word. One code space, because a band
    /// draws a motif and a field draws a pattern through the same record field.</summary>
    public static int PatternCode(string patternOrMotif)
    {
        var p = GearGrammar.IndexOf(GearGrammar.FieldPatterns, patternOrMotif);
        if (p >= 0) return p;
        var m = GearGrammar.IndexOf(GearGrammar.Motifs, patternOrMotif);
        return m < 0 ? -1 : GearGrammar.FieldPatterns.Count + m;
    }

    /// <summary>The role code: the index in <see cref="GearGrammar.InkRoles"/> (0-6), or -1.</summary>
    public static int RoleCode(string inkRole) => GearGrammar.IndexOf(GearGrammar.InkRoles, inkRole);

    /// <summary>
    /// The look's table from every record it wants, in a deterministic order (the wanted order, duplicates merged), at
    /// most <paramref name="cap"/> records (<c>budgets.inkRegionsPerLook</c>, never above <see cref="MaxRecords"/>).
    /// Over the cap, ornament records step down field to band to border (spec 3.7.7 step 6) until the table fits, and
    /// each step is returned as one <c>[details] degraded &lt;module&gt;@&lt;anchor&gt; &lt;from&gt;-&gt;&lt;to&gt;</c>
    /// line (T101): degrade, never delete; a table still over is the caller's gate failure (T52), never a silent drop.
    /// </summary>
    public static (IReadOnlyList<InkRegion> Table, IReadOnlyList<string> Degraded) Build(IEnumerable<InkRegion> wanted, int cap)
    {
        var (table, degraded, _) = Build(wanted, cap, out _);
        return (table, degraded);
    }

    /// <summary>
    /// <see cref="Build(IEnumerable{InkRegion}, int)"/>, also saying where each wanted record went: <paramref name="map"/>[i]
    /// is the index in the table of the record that now draws wanted record i (itself, its merged copy or its stepped
    /// copy). So a piece's own region indices (SurfaceChart's, into the piece's records) are re-pointed into the look's
    /// table exactly, and "every vertex's region index names a record" (T101) holds by construction: no wanted record is
    /// ever without a home. <c>Over</c> is true when the table is still longer than <paramref name="cap"/> after every
    /// step (the caller's T52 gate failure; the table is returned whole, never truncated).
    ///
    /// THE STEPS, in order, each step printed as one line:
    /// <list type="number">
    /// <item>Exact duplicates merge silently (the same record wanted twice is one record: two pieces of one look asking
    ///   for one rope band are one band).</item>
    /// <item>While over the cap, the LAST ornament field record (a record whose pattern is a motif; field patterns are
    ///   what a surface IS, never ornament, and never step) steps down to a band; when no ornament field is left, the last
    ///   ornament band steps down to a border. The last first, because the wanted order is the look's priority order (the
    ///   pieces in look order, each piece's records in its emitter's order), so the least important ornament yields first.
    ///   After each step the stepped record merges into another record of the same kind, motif, role, period, contrast
    ///   and inset (their chart bounds united), which is what makes a step free a slot: two field diapers stepped to bands
    ///   of one motif draw as one band record.</item>
    /// <item>When no ornament field or band is left, ornament borders that draw alike (one motif, role, period, contrast
    ///   and inset) merge into one record over their united bounds, the last into the earliest, one printed line each
    ///   (<c>border-&gt;merged</c>): a border is drawn round its edge at z = inset, so one record of pearls serves every rim
    ///   that wanted pearls. That is a degrade too - the rims now share one record - but nothing stops drawing.</item>
    /// <item>When nothing can step or merge further, the table is over: <c>Over</c> is true and no record is dropped.</item>
    /// </list>
    /// A merged record takes the UNION of its sources' chart bounds, whether or not they overlap, and every vertex that
    /// pointed at either source points at it. The bounds are compared across meshes (the base and each piece have their
    /// own part charts, concatenated into one wanted list), so after a merge a band can draw over the united v-range on
    /// every mesh that uses it, wider than its own piece asked for. That is the price of freeing a slot without dropping
    /// a drawing, and it is never silent: each merge prints its <c>[details] degraded</c> line. An emitter that wants a
    /// record kept exact (AR2b's armor trims, WE2a's held ornament) places it EARLY in the wanted list, because the
    /// steps take the last ornament first, AND gives it a drawing no later record shares (its own period, contrast or
    /// inset), because a merge widens the earlier record it lands in as well as the later one.
    /// Deterministic: a pure function of the wanted list's order and contents.
    /// </summary>
    public static (IReadOnlyList<InkRegion> Table, IReadOnlyList<string> Degraded, bool Over) Build(
        IEnumerable<InkRegion> wanted, int cap, out int[] map)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        if (cap is < 0 or > MaxRecords)
            throw new ArgumentOutOfRangeException(nameof(cap), cap, $"an INK region table holds at most {MaxRecords} records (D176's 4-bit index)");
        var input = wanted.ToList();
        var table = new List<InkRegion>(input.Count);
        map = new int[input.Count];
        // Step 1: exact duplicates are one record.
        for (var i = 0; i < input.Count; i++)
        {
            Validate(input[i]);
            var at = table.IndexOf(input[i]);
            if (at < 0) { at = table.Count; table.Add(input[i]); }
            map[i] = at;
        }
        var degraded = new List<string>();
        // Step 2: ornament steps down, last first, merging after each step.
        while (table.Count > cap)
        {
            var victim = LastOrnament(table, "field");
            if (victim < 0) victim = LastOrnament(table, "band");
            if (victim < 0)
            {
                if (!MergeLastBorder(table, map, degraded)) break;
                continue;
            }
            var r = table[victim];
            var to = r.Kind == "field" ? "band" : "border";
            degraded.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"[details] degraded engrave.{r.PatternOrMotif}@[{r.U0:0.###}..{r.U1:0.###},{r.V0:0.###}..{r.V1:0.###}] {r.Kind}->{to}"));
            var stepped = r with { Kind = to };
            table[victim] = stepped;
            var into = -1;
            for (var j = 0; j < table.Count; j++)
                if (j != victim && SameDrawing(table[j], stepped)) { into = j; break; }
            if (into < 0) continue;
            var keep = Math.Min(into, victim);
            var gone = Math.Max(into, victim);
            table[keep] = Union(table[into], stepped);
            table.RemoveAt(gone);
            for (var i = 0; i < map.Length; i++)
            {
                if (map[i] == gone) map[i] = keep;
                else if (map[i] > gone) map[i]--;
            }
        }
        return (table, degraded, table.Count > cap);
    }

    /// <summary>A record whose words are not in the closed vocabularies is refused where it is made, never packed as a
    /// code the shader would read as another pattern (a miss is loud, D21).</summary>
    private static void Validate(InkRegion r)
    {
        ArgumentNullException.ThrowIfNull(r);
        if (KindCode(r.Kind) < 0) throw new ArgumentException($"INK region kind '{r.Kind}' is not one of {string.Join(", ", GearGrammar.InkRegionKinds)} (D176)");
        if (PatternCode(r.PatternOrMotif) < 0) throw new ArgumentException($"INK region pattern '{r.PatternOrMotif}' is neither a field pattern nor a motif (spec 3.7.6)");
        if (RoleCode(r.Role) < 0) throw new ArgumentException($"INK region role '{r.Role}' is not an ink role (spec 3.7.4)");
        if (!(r.Wrap >= 0f) || float.IsInfinity(r.Wrap)) throw new ArgumentException($"INK region wrap {r.Wrap} is not a chart's turn (0 on an open chart, else positive tiles)");
    }

    /// <summary>Step 3: the last ornament border that draws like an earlier one merges into it. False when none does.</summary>
    private static bool MergeLastBorder(List<InkRegion> table, int[] map, List<string> degraded)
    {
        for (var i = table.Count - 1; i > 0; i--)
        {
            var r = table[i];
            if (r.Kind != "border" || GearGrammar.IndexOf(GearGrammar.Motifs, r.PatternOrMotif) < 0) continue;
            for (var j = 0; j < i; j++)
            {
                if (!SameDrawing(table[j], r)) continue;
                degraded.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"[details] degraded engrave.{r.PatternOrMotif}@[{r.U0:0.###}..{r.U1:0.###},{r.V0:0.###}..{r.V1:0.###}] border->merged"));
                table[j] = Union(table[j], r);
                table.RemoveAt(i);
                for (var k = 0; k < map.Length; k++)
                {
                    if (map[k] == i) map[k] = j;
                    else if (map[k] > i) map[k]--;
                }
                return true;
            }
        }
        return false;
    }

    private static int LastOrnament(List<InkRegion> table, string kind)
    {
        for (var i = table.Count - 1; i >= 0; i--)
            if (table[i].Kind == kind && GearGrammar.IndexOf(GearGrammar.Motifs, table[i].PatternOrMotif) >= 0) return i;
        return -1;
    }

    // Two records on charts of different wraps never merge (JF): their u frames differ, so a union of their bounds would
    // be drawn modulo only one of them.
    private static bool SameDrawing(InkRegion a, InkRegion b)
        => a.Kind == b.Kind && a.PatternOrMotif == b.PatternOrMotif && a.Role == b.Role && a.Period == b.Period
           && a.Contrast == b.Contrast && a.Inset == b.Inset && a.Wrap == b.Wrap;

    private static InkRegion Union(InkRegion a, InkRegion b)
        => a with { U0 = Math.Min(a.U0, b.U0), U1 = Math.Max(a.U1, b.U1), V0 = Math.Min(a.V0, b.V0), V1 = Math.Max(a.V1, b.V1) };

    /// <summary>The table packed into <see cref="MaxRecords"/> x <see cref="FloatsPerRecord"/> floats in the layout
    /// above; unused records are all zero (kind 0 with zero bounds covers nothing).</summary>
    public static float[] Pack(IReadOnlyList<InkRegion> table)
    {
        ArgumentNullException.ThrowIfNull(table);
        if (table.Count > MaxRecords)
            throw new ArgumentException($"an INK region table of {table.Count} records does not fit the {MaxRecords} a look carries (T52); degrade it first (Build)", nameof(table));
        var f = new float[MaxRecords * FloatsPerRecord];
        for (var i = 0; i < table.Count; i++)
        {
            var r = table[i];
            Validate(r);
            var o = i * FloatsPerRecord;
            f[o + OffU0] = r.U0;
            f[o + OffU1] = r.U1;
            f[o + OffV0] = r.V0;
            f[o + OffV1] = r.V1;
            f[o + OffKind] = KindCode(r.Kind);
            f[o + OffPattern] = PatternCode(r.PatternOrMotif);
            f[o + OffRole] = RoleCode(r.Role);
            f[o + OffPeriod] = r.Period;
            f[o + OffContrast] = r.Contrast;
            f[o + OffInset] = r.Inset;
            f[o + OffWrap] = r.Wrap;
        }
        return f;
    }
}
