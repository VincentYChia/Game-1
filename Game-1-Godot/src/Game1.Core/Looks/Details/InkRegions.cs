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

    /// <summary>
    /// FW1 (request F2b-3; spec 3.7.4): the FIXED SURFACE ROLE whose albedo the record's pattern draws in where it is on
    /// (<c>thread</c>, <c>fur_dark</c> or <c>fur_light</c>, material-palette.json <c>fixed</c>), or null for a value-only
    /// record (every record before FW1). WHY: edge.leather's contrast stitching from T3 is the fixed <c>thread</c> swatch,
    /// a HUE, and a record's role code covers only the seven ink roles, which change value only; so the stitch row drew
    /// in the stitch holes' ink.dark and the thread's colour never reached the leather. The record keeps its ink role (the
    /// value the row's off-part keeps, and what a villager's muted read falls back to) and carries this beside it, packed
    /// at float 11 (the last reserved float, <see cref="InkRegions.OffSurface"/>) as 1 + the role's index in
    /// <see cref="MaterialPaletteConfig.FixedRoles"/>, 0 for none, so every record packed before FW1 reads 0 and draws as
    /// before. An init member, so every positional record is unchanged.
    /// </summary>
    public string? Surface { get; init; }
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
/// (JF: the first of the two floats reserved "for a later field", so no record moved), then the surface code (FW1,
/// request F2b-3: the last reserved float, 0 for none). Codes are indices into closed vocabularies
/// (<see cref="KindCode"/>, <see cref="PatternCode"/>, <see cref="RoleCode"/>, <see cref="SurfaceCode"/>), so the shader
/// switches on small integers and a word never crosses into GPU memory. A vertex with no region carries
/// <see cref="NoRegionByte"/> in CUSTOM3.r and <see cref="NoRegionFloat"/> in CUSTOM2.w, and a vertex whose record did
/// not fit the table carries <see cref="MissByte"/> and <see cref="MissFloat"/> (drawn in the marked colour, D21): values
/// outside 0 to MaxRecords - 1, so neither ever aliases a record.
///
/// FW1 (review-2 note N16; RV4R2-50): THE TABLE IS 64 RECORDS, AND A FIELD PATTERN IS NEVER DROPPED. A head-to-toe
/// layered figure wants a field-pattern record per (asset, part chart) - about 20-26 of them (the mail rings, the
/// quilting, the grain, the planish: what each layer IS) - before any ornament, and JF's 16 kept only the first 16, so
/// the legs and boots, last in look order, lost their mail with only a notice. Now a field pattern is written once per
/// DRAWING over its whole chart (<see cref="FieldEverywhere"/>: sentinel bounds, wrap 0), so equal drawings on different
/// pieces are exact duplicates and merge into one record (about one per material family); field-pattern records go
/// first in the table and never step; only ornament steps down (spec 3.7.7 step 6); and the index is a byte (CUSTOM3.r)
/// and a float (CUSTOM2.w), so the records cost nothing at the vertex and only their packed floats on the GPU.
///
/// FW5 (review-2 note N19; RV4R2-62): THE TABLE IS 252 RECORDS, RAISED TOWARD ITS BYTE INDEX. FW1's 64 could not hold a
/// layered heavy figure's ornament: AR1a-fix measured the toy heavy at 104 records at T3 and 171 at T4, so on CP1's
/// pictures the rivets, engraved borders and mail rings over the cap drew the marked MISS colour or a stepped ornament -
/// a layout constant deciding what a T4 look may wear. The byte index admits 254 records (0-253; 254 is the miss, 255
/// no region), and the only cost of more is the detail material's uniform block, which Vulkan guarantees to 16,384
/// bytes (maxUniformBufferRange): at 252 records the table is 12,096 B, and PeopleShaderSourceTests computes every detail
/// variant's whole block (std140, as Godot lays a material's uniforms out) under that bound, so the number is probed on
/// every run, never assumed. A look whose table would need an ornament step is now a LAYOUT FAILURE the tests and the
/// step closes report (<see cref="LayoutFailures"/>, D176, spec 13.2); the runtime keeps FW1's posture, a step printed
/// and an over-cap record drawn in the miss colour, never a truncation. A look whose exact table is past 252 joins each
/// piece's footprints when its caller passes the pieces (FW6, below), and only past that is the owner's question (N19's
/// 16-bit index).
///
/// FW6 (fold-in plan 5.3; note N19): A HEAVY T4 FIGURE FITS BY JOINING EACH PIECE'S FOOTPRINTS, NOT BY A WIDER TABLE.
/// Track a's real toy heavy T4 wants 724 records, 453 distinct, and at 252 it stepped 226 ornament records. They are
/// not 453 drawings: they are 26 (kind, motif, role, period, contrast, inset, wrap, surface), almost all of them a
/// ridge's flute or medial lines, one band record per flute, each flute's band overlapping its neighbours'. One record
/// per distinct drawing with its bounds dropped would be 26 records, but a band and a bounded field are CUT by their
/// bounds in the shader (pd_inside, so a band stays pixel-exact along its edge, T98): a drawing alone cannot say where
/// it stops. What is lossless is to join, ON ONE PIECE, records of one drawing whose rectangles together ARE a
/// rectangle (they overlap or abut along a shared side, or one holds the other): the joined record draws exactly the
/// union its members asked for, and the motif is sampled in the chart's own (u, v), never relative to the rectangle,
/// so the pattern runs on unbroken. Across two pieces the same join would spill one mesh's ink onto the other (a
/// record's rectangle is read in each mesh's own chart), so it is never made there; equal records on two pieces (a
/// left and a right) are still one record, as before. On the real heavy T4 this gives 84 records, all of them its own
/// kind, inside the 252 the byte index and the 16,384 B uniform block already hold (FW5's probe and size check stand
/// unchanged), so the second option (per-piece tables, which would need 700 records on the GPU or a material per
/// piece) and the owner's 16-bit question are not needed. The join needs the piece boundaries, which only the caller
/// knows: <see cref="Build(IReadOnlyList{InkRegion}, IReadOnlyList{int}, int, out int[])"/> and
/// <see cref="LayoutFailures(IReadOnlyList{InkRegion}, IReadOnlyList{int}, int)"/> take each piece's record count;
/// the flat overloads keep FW5's behaviour exactly.
/// </summary>
public static class InkRegions
{
    /// <summary>Records per look (D176 as FW1 and FW5 amend it: the index is a byte, so the table is sized by its GPU
    /// cost, 252 x 48 B = 12,096 B of the material's uniform block, which stays under Vulkan's guaranteed 16,384 B with
    /// every other uniform the detail variants carry - the one check that can move this number;
    /// <c>budgets.inkRegionsPerLook</c> is 252 and may not exceed this, and this may never exceed
    /// <see cref="MissByte"/> - 1). The detail shaders size their region array and their region tests from this number
    /// (<see cref="ComposeShader"/>), never from a literal.</summary>
    public const int MaxRecords = 252;
    /// <summary>Floats per packed record: all twelve used (the wrap since JF, the surface code since FW1).</summary>
    public const int FloatsPerRecord = 12;
    /// <summary>Bytes per packed record (spec 5.12.4: <see cref="MaxRecords"/> x 48 B per look).</summary>
    public const int BytesPerRecord = FloatsPerRecord * sizeof(float);

    /// <summary>FW5 (N19): the bytes the whole packed table takes in a detail material's uniform block (every element of
    /// a vec4 array is 16 B, so the packed floats and the block agree): 252 x 48 = 12,096.</summary>
    public const int TableBytes = MaxRecords * BytesPerRecord;

    /// <summary>FW5 (N19): the uniform block size every Vulkan device guarantees (maxUniformBufferRange, 16,384 B). A
    /// detail material's block - the table and every other uniform the variant declares - stays at or under it, so the
    /// people draw on the least device the engine runs on, not only on the build machine (PeopleShaderSourceTests).</summary>
    public const int GuaranteedUniformBlockBytes = 16384;

    /// <summary>The field-region index of a vertex that is in no region (CUSTOM3.r).</summary>
    public const byte NoRegionByte = 255;
    /// <summary>The border-region index of a vertex that is in no border (CUSTOM2.w).</summary>
    public const float NoRegionFloat = -1f;

    /// <summary>FW1 (N16 item 4): the field-region index of a vertex whose record is over the look's cap (an ornament
    /// record the steps could not fit). The detail shader draws it in the marked colour (D21), and the assembler says each
    /// such record once: a visible miss, never a vertex silently pointing at no record.</summary>
    public const byte MissByte = 254;

    /// <summary>FW1 (N16 item 4): the border-region index of a vertex whose border record is over the cap (see
    /// <see cref="MissByte"/>).</summary>
    public const float MissFloat = -2f;

    /// <summary>FW1 (N16): the bound a full-chart field record writes on every side (<see cref="FieldEverywhere"/>), in
    /// chart tiles: far past any chart (a look is under 2 tiles tall), so every vertex is inside it; the vertex test and
    /// the shader's pd_inside read any record at or past half of it as "everywhere" and never do arithmetic at its edge
    /// (at 1e6 a float has no room for a fwidth, so a smoothstep there would be 0/0).</summary>
    public const float EverywhereBound = 1e6f;

    /// <summary>Offsets of a packed record's floats.</summary>
    public const int OffU0 = 0, OffU1 = 1, OffV0 = 2, OffV1 = 3, OffKind = 4, OffPattern = 5, OffRole = 6,
                     OffPeriod = 7, OffContrast = 8, OffInset = 9, OffWrap = 10, OffSurface = 11;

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

    /// <summary>FW1 (F2b-3): the surface code of a record's fixed surface role: 0 for none (null), 1 + its index in
    /// <see cref="MaterialPaletteConfig.FixedRoles"/> (thread 1, fur_dark 2, fur_light 3), or -1 for any other word.</summary>
    public static int SurfaceCode(string? fixedRole)
    {
        if (fixedRole is null) return 0;
        var i = GearGrammar.IndexOf(MaterialPaletteConfig.FixedRoles, fixedRole);
        return i < 0 ? -1 : i + 1;
    }

    /// <summary>
    /// FW1 (review-2 note N16 item 1): THE full-chart field record of one surface drawing - <paramref name="pattern"/> (a
    /// field pattern, never a motif) in <paramref name="role"/> at <paramref name="period"/> and
    /// <paramref name="contrast"/> - with the sentinel bounds (<see cref="EverywhereBound"/>) and wrap 0. The one helper
    /// the armor and held emitters call for what a layer IS (AR2a's surfaces, WE2a's blanks): two pieces that ask for the
    /// same drawing ask for the same record, so the table merges them into one (exact duplicates, Build's step 1) and a
    /// whole figure carries about one surface record per material family. Where a bounded field (an ornament field, a
    /// diaper face) reaches a vertex, that record wins the vertex's one field slot; this one fills the rest
    /// (SurfaceChart's vertex pass), whatever order the emitters wrote them in.
    /// </summary>
    public static InkRegion FieldEverywhere(string pattern, string role, float period, float contrast)
    {
        if (GearGrammar.IndexOf(GearGrammar.FieldPatterns, pattern) < 0)
            throw new ArgumentException($"'{pattern}' is not a field pattern (spec 3.7.6): a full-chart record is what a surface IS, never an ornament motif", nameof(pattern));
        var r = new InkRegion(-EverywhereBound, EverywhereBound, -EverywhereBound, EverywhereBound, GearGrammar.InkRegionKinds[2],
                              pattern, role, period, contrast, 0f);
        Validate(r);
        return r;
    }

    /// <summary>Whether a record is a full-chart one (<see cref="FieldEverywhere"/>): every bound at or past half the
    /// sentinel.</summary>
    public static bool IsEverywhere(InkRegion r)
    {
        ArgumentNullException.ThrowIfNull(r);
        const float half = EverywhereBound / 2;
        return r.U0 <= -half && r.U1 >= half && r.V0 <= -half && r.V1 >= half;
    }

    /// <summary>Whether a record draws a FIELD PATTERN as a field (what a surface is: never steps, never dropped, first in
    /// the table), as against ornament (a motif) or a line pattern drawn as a band or border (a stitch row).</summary>
    public static bool IsFieldPattern(InkRegion r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return r.Kind == GearGrammar.InkRegionKinds[2] && GearGrammar.IndexOf(GearGrammar.FieldPatterns, r.PatternOrMotif) >= 0;
    }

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
    /// THE ORDER (FW1, N16 item 4): every field-pattern record (<see cref="IsFieldPattern"/>) first, in wanted order, then
    /// every other record in wanted order, so the surfaces always hold the first slots and only ornament can be over.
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
            throw new ArgumentOutOfRangeException(nameof(cap), cap, $"an INK region table holds at most {MaxRecords} records (D176 as FW1 and FW5 amend it: {MaxRecords} x 48 B per look)");
        var input = wanted.ToList();
        var table = new List<InkRegion>(input.Count);
        map = new int[input.Count];
        foreach (var r in input) Validate(r);
        // The surfaces first (FW1, N16): a stable two-pass order, field patterns then the rest, so a figure's surface
        // records hold the first slots whatever order its pieces came in; within each pass the wanted order stands.
        var order = Enumerable.Range(0, input.Count).Where(i => IsFieldPattern(input[i]))
                              .Concat(Enumerable.Range(0, input.Count).Where(i => !IsFieldPattern(input[i])));
        // Step 1: exact duplicates are one record.
        foreach (var i in order)
        {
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
        if (SurfaceCode(r.Surface) < 0) throw new ArgumentException($"INK region surface '{r.Surface}' is not a fixed surface role ({string.Join(", ", MaterialPaletteConfig.FixedRoles)}; spec 3.7.4)");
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
           && a.Contrast == b.Contrast && a.Inset == b.Inset && a.Wrap == b.Wrap && a.Surface == b.Surface;

    private static InkRegion Union(InkRegion a, InkRegion b)
        => a with { U0 = Math.Min(a.U0, b.U0), U1 = Math.Max(a.U1, b.U1), V0 = Math.Min(a.V0, b.V0), V1 = Math.Max(a.V1, b.V1) };

    /// <summary>
    /// FW5 (review-2 note N19 item 3): what a look's table would LOSE at <paramref name="cap"/>, one line each - every
    /// ornament step <see cref="Build(IEnumerable{InkRegion}, int, out int[])"/> would take (a stepped drawing is a
    /// drawing the look no longer wears as designed) and, when the steps still do not fit, the records over the cap (the
    /// marked miss). Empty when every wanted record keeps its own kind. WHY a separate reader and not a flag on Build:
    /// Build is the runtime's, and the runtime keeps FW1's posture (step, print, never truncate); the tests of a look
    /// (T101's look half) and the step closes read THIS and fail on any line, so a look that would need a step is a red
    /// layout failure (D176, spec 13.2) and the cap is widened or the owner is asked with the numbers - never a silent
    /// ornament step on a shipped look. A pure function of the wanted list and the cap.
    /// </summary>
    public static IReadOnlyList<string> LayoutFailures(IEnumerable<InkRegion> wanted, int cap)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        var input = wanted.ToList();
        var (table, degraded, over) = Build(input, cap, out _);
        var lines = new List<string>(degraded.Count + 1);
        foreach (var step in degraded) lines.Add($"layout: {step} (a step the look's design did not ask for)");
        if (over)
            lines.Add($"layout: the table wants {table.Count} records after every step, over the cap of {cap} (the records past it draw the marked miss)");
        return lines;
    }

    // ---- FW6: each piece's footprints joined, so a heavy T4 figure fits with no step (fold-in plan 5.3; note N19) ----

    /// <summary>
    /// FW6: the look's table from records gathered piece by piece - <paramref name="pieceCounts"/>[k] is how many of
    /// <paramref name="wanted"/>'s records came from piece k, in order (the base and each drawn mesh, as the assembly
    /// concatenates them), and they sum to the whole list. When the records' distinct count fits
    /// <paramref name="cap"/>, this is exactly <see cref="Build(IEnumerable{InkRegion}, int, out int[])"/>: the same table,
    /// map and lines, so every look that fits today keeps its table byte for byte (its people hash and any record a
    /// held sign stamp is centred on). Over the cap, each piece's footprints are joined first
    /// (<see cref="JoinFootprints"/>: lossless, never printed as a step, because nothing the look asked for is drawn
    /// differently), and only what is still over steps by FW1's law. <paramref name="map"/>[i] is the table index that
    /// draws wanted record i, as in the flat overload: a joined member points at its joined record, whose rectangle
    /// holds its own. Deterministic: a pure function of the list, the counts and the cap.
    /// </summary>
    public static (IReadOnlyList<InkRegion> Table, IReadOnlyList<string> Degraded, bool Over) Build(
        IReadOnlyList<InkRegion> wanted, IReadOnlyList<int> pieceCounts, int cap, out int[] map)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        CheckPieces(wanted, pieceCounts);
        if (cap is < 0 or > MaxRecords)
            throw new ArgumentOutOfRangeException(nameof(cap), cap, $"an INK region table holds at most {MaxRecords} records (D176 as FW1 and FW5 amend it: {MaxRecords} x 48 B per look)");
        // A look that fits as it is keeps FW5's table exactly: the join is for a look the steps would otherwise touch.
        if (wanted.Distinct().Count() <= cap) return Build(wanted, cap, out map);
        var (joined, joinMap) = JoinFootprints(wanted, pieceCounts);
        var result = Build(joined, cap, out var tableMap);
        map = new int[wanted.Count];
        for (var i = 0; i < map.Length; i++) map[i] = tableMap[joinMap[i]];
        return result;
    }

    /// <summary>FW6: <see cref="LayoutFailures(IEnumerable{InkRegion}, int)"/> for records gathered piece by piece (see
    /// <see cref="Build(IReadOnlyList{InkRegion}, IReadOnlyList{int}, int, out int[])"/>): a look whose footprints, joined
    /// on each piece, still need an ornament step or are still over the cap is the red layout failure; a look the join
    /// alone fits has no line.</summary>
    public static IReadOnlyList<string> LayoutFailures(IReadOnlyList<InkRegion> wanted, IReadOnlyList<int> pieceCounts, int cap)
    {
        var (table, degraded, over) = Build(wanted, pieceCounts, cap, out _);
        var lines = new List<string>(degraded.Count + 1);
        foreach (var step in degraded) lines.Add($"layout: {step} (a step the look's design did not ask for)");
        if (over)
            lines.Add($"layout: the table wants {table.Count} records after joining each piece's footprints and every step, over the cap of {cap} (the records past it draw the marked miss)");
        return lines;
    }

    /// <summary>
    /// FW6: every piece's records with its FOOTPRINTS JOINED - the records of one drawing (kind, motif, role, period,
    /// contrast, inset, wrap, surface: all but the bounds) on one piece whose rectangles together are a rectangle become
    /// that one rectangle, and the joining is repeated until no two of a drawing on a piece can join. Two rectangles join
    /// when they share their v bounds and their u spans overlap or abut, when they share their u bounds and their v spans
    /// overlap or abut, or when one holds the other: in each case the union of the two is exactly the rectangle that
    /// bounds them, so the joined record draws the very pixels its members asked for (the shader's pd_inside is a
    /// rectangle, and its motif is sampled in the chart's own u and v, never from the rectangle). Nothing else joins:
    /// <list type="bullet">
    /// <item>a field pattern (<see cref="IsFieldPattern"/>: what a surface IS) is already one full-chart record per
    ///   drawing and must draw as itself (N16), so it is never touched;</item>
    /// <item>records on two pieces never join (each mesh reads a rectangle in its own chart, so a rectangle grown by
    ///   another piece's record would draw that piece's ink here); equal records on two pieces are merged by the
    ///   table's own exact-duplicate step afterwards, as before;</item>
    /// <item>the rectangles are compared as written, in the builder's unwrapped frame: two that meet only across a
    ///   chart's theta seam stay two records, never a union taken modulo one turn;</item>
    /// <item>exact duplicates on one piece are one record first (the table's step 1, applied per piece).</item>
    /// </list>
    /// Returns the joined list, in the order of each joined record's earliest member (so the wanted order, the look's
    /// priority order for any later step, is kept), and for each wanted record the index of the joined record that
    /// holds it. Deterministic: in each piece the earliest record absorbs every later one it can join, the scan repeats
    /// until nothing joins, and floats are compared exactly (records from one emitter run carry identical bounds).
    /// </summary>
    public static (IReadOnlyList<InkRegion> Joined, int[] Map) JoinFootprints(IReadOnlyList<InkRegion> wanted, IReadOnlyList<int> pieceCounts)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        CheckPieces(wanted, pieceCounts);
        foreach (var r in wanted) Validate(r);
        var joined = new List<InkRegion>(wanted.Count);
        var map = new int[wanted.Count];
        var start = 0;
        foreach (var count in pieceCounts)
        {
            // One piece: its distinct records in first-seen order, and where each of its wanted records went.
            var local = new List<InkRegion>();
            var localOf = new int[count];
            for (var k = 0; k < count; k++)
            {
                var at = local.IndexOf(wanted[start + k]);
                if (at < 0) { at = local.Count; local.Add(wanted[start + k]); }
                localOf[k] = at;
            }
            // Join to a fixed point: slot j's record moves into slot i (i < j) and slot j then points at i.
            var home = Enumerable.Range(0, local.Count).ToArray();
            for (var changed = true; changed;)
            {
                changed = false;
                for (var i = 0; i < local.Count; i++)
                {
                    if (home[i] != i || IsFieldPattern(local[i])) continue;
                    for (var j = i + 1; j < local.Count; j++)
                    {
                        if (home[j] != j || !SameDrawing(local[i], local[j]) || !JoinsExactly(local[i], local[j])) continue;
                        local[i] = Union(local[i], local[j]);
                        home[j] = i;
                        changed = true;
                    }
                }
            }
            // A slot points at the slot that absorbed it, which may itself have been absorbed later: follow to the root.
            int Root(int s) { while (home[s] != s) s = home[s]; return s; }
            var outAt = new int[local.Count];
            for (var s = 0; s < local.Count; s++)
            {
                if (home[s] != s) continue;
                outAt[s] = joined.Count;
                joined.Add(local[s]);
            }
            for (var k = 0; k < count; k++) map[start + k] = outAt[Root(localOf[k])];
            start += count;
        }
        return (joined, map);
    }

    /// <summary>FW6: whether the union of two rectangles is itself the rectangle that bounds them (see
    /// <see cref="JoinFootprints"/>): a shared v span with overlapping or abutting u spans, a shared u span with
    /// overlapping or abutting v spans, or one holding the other.</summary>
    public static bool JoinsExactly(InkRegion a, InkRegion b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        if (a.V0 == b.V0 && a.V1 == b.V1 && Math.Max(a.U0, b.U0) <= Math.Min(a.U1, b.U1)) return true;
        if (a.U0 == b.U0 && a.U1 == b.U1 && Math.Max(a.V0, b.V0) <= Math.Min(a.V1, b.V1)) return true;
        bool Holds(InkRegion o, InkRegion i) => o.U0 <= i.U0 && o.U1 >= i.U1 && o.V0 <= i.V0 && o.V1 >= i.V1;
        return Holds(a, b) || Holds(b, a);
    }

    private static void CheckPieces(IReadOnlyList<InkRegion> wanted, IReadOnlyList<int> pieceCounts)
    {
        ArgumentNullException.ThrowIfNull(pieceCounts);
        var sum = 0L;
        foreach (var c in pieceCounts)
        {
            if (c < 0) throw new ArgumentOutOfRangeException(nameof(pieceCounts), c, "a piece contributes zero or more records");
            sum += c;
        }
        if (sum != wanted.Count)
            throw new ArgumentException($"the pieces' record counts sum to {sum}, but {wanted.Count} records are wanted: every record belongs to exactly one piece", nameof(pieceCounts));
    }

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
            f[o + OffSurface] = SurfaceCode(r.Surface);
        }
        return f;
    }

    // ---- the detail shaders' sizes (FW1, N16 item 3 and N17) ------------------------------------------------------

    /// <summary>The tokens the detail shader sources name their table sizes by (scripts/people/godot/PeopleShaders.cs):
    /// the region array's vec4 count, the record count its region tests compare with, the over-cap index, the sign
    /// stamp's vec4 count and its last row.</summary>
    public const string TokInkVec4s = "PD_INK_VEC4S", TokInkRecords = "PD_INK_RECORDS", TokInkMiss = "PD_INK_MISS",
                        TokShapeVec4s = "PD_SHAPE_VEC4S", TokShapeLast = "PD_SHAPE_LAST";

    /// <summary>
    /// FW1 (review-2 notes N16 item 3 and N17): the detail shader text with its table sizes written in from the ONE
    /// source of each: the region array is <see cref="MaxRecords"/> x 3 vec4 (756 since FW5) and every region test compares with
    /// <see cref="MaxRecords"/> (JF's literal 48 and 16 are gone, so a table and its shader can never disagree); the
    /// over-cap index is <see cref="MissByte"/>; the sign stamp's array is two vec4 per shape word of the LOADED
    /// visual-rows.json (<see cref="SignStamp.Table"/>) and its index clamps to the last of them. PeopleShaders composes
    /// every detail variant through this at configure, and PeopleShaderSourceTests composes the same text the same way,
    /// so the sizes the GPU sees are tested, not assumed. A token left in the output is a throw: a shader with a bare
    /// token would not compile, and the miss is said where it is made.
    /// </summary>
    public static string ComposeShader(string code, int shapeWords)
    {
        ArgumentNullException.ThrowIfNull(code);
        if (shapeWords < 1) throw new ArgumentOutOfRangeException(nameof(shapeWords), shapeWords, "the sign stamp needs at least the missing row");
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var text = code.Replace(TokInkVec4s, (MaxRecords * FloatsPerRecord / 4).ToString(inv), StringComparison.Ordinal)
                       .Replace(TokInkRecords, MaxRecords.ToString(inv), StringComparison.Ordinal)
                       .Replace(TokInkMiss, MissByte.ToString(inv), StringComparison.Ordinal)
                       .Replace(TokShapeVec4s, (SignStamp.FloatsPerWord / 4 * shapeWords).ToString(inv), StringComparison.Ordinal)
                       .Replace(TokShapeLast, (shapeWords - 1).ToString(inv), StringComparison.Ordinal);
        foreach (var tok in new[] { TokInkVec4s, TokInkRecords, TokInkMiss, TokShapeVec4s, TokShapeLast })
            if (text.Contains(tok, StringComparison.Ordinal))
                throw new InvalidOperationException($"the composed shader still names {tok}");
        return text;
    }
}

/// <summary>
/// THE SIGN STAMP'S TABLE (FW1; review-2 note N17, RV4R2-56; spec 3.9.9.1, D136): every shape word of the loaded
/// visual-rows.json as eight floats (facets, ripple, rippleFreq, streaks, serration, edgeSerration, ribs, frontWidth), in
/// the file's order, and the MISS row found by its word. Engine-free, so the packing the GPU receives is tested.
///
/// WHY. F2e's array held exactly 26 rows, and visual-rows.json has exactly 26 words with <c>missing</c> last. A 27th word
/// (a data addition to the effect maker) indexed 26, which the shader clamped to 25: the new word silently wore another
/// word's sign, and a word inserted before <c>missing</c> pushed the MISS row out of the array, so a miss drew a real
/// word's outline (D21's deliberate wrongness lost). Now the array is as long as the rows, the shader clamps to the last
/// row the rows have, and a word with no row resolves to <c>missing</c>'s row by its WORD, wherever it sits in the file.
/// </summary>
public static class SignStamp
{
    /// <summary>Floats per shape word (two vec4 in the shader's array).</summary>
    public const int FloatsPerWord = 8;

    /// <summary>The MISS row's word (VisualRows' fallback shape; D136): a sign word with no row draws its outline.</summary>
    public const string MissWord = "missing";

    /// <summary>The words in file order, the packed table (<see cref="FloatsPerWord"/> per word) and the MISS row's index
    /// (-1 when the rows carry no <see cref="MissWord"/>, which <see cref="RowOf"/> then reports as a miss with no row).</summary>
    public static (IReadOnlyList<string> Words, float[] Profile, int MissRow) Table(Game1.Core.Data.VisualRows rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var words = rows.Shapes.Keys.ToList();
        var p = new float[words.Count * FloatsPerWord];
        for (var i = 0; i < words.Count; i++)
        {
            var s = rows.Shapes[words[i]];
            var o = i * FloatsPerWord;
            p[o] = s.Facets; p[o + 1] = s.Ripple; p[o + 2] = s.RippleFreq; p[o + 3] = s.Streaks;
            p[o + 4] = s.Serration; p[o + 5] = s.EdgeSerration; p[o + 6] = s.Ribs; p[o + 7] = s.FrontWidth;
        }
        var miss = words.FindIndex(w => string.Equals(w, MissWord, StringComparison.OrdinalIgnoreCase));
        return (words, p, miss);
    }

    /// <summary>The row of a sign word (case-insensitive, as the effect maker reads its words), -1 for no sign (""), and
    /// for a word with no row the MISS row with <paramref name="miss"/> set, so the caller says it once (D21).</summary>
    public static int RowOf(IReadOnlyList<string> words, int missRow, string? word, out bool miss)
    {
        ArgumentNullException.ThrowIfNull(words);
        miss = false;
        if (string.IsNullOrEmpty(word)) return -1;
        for (var i = 0; i < words.Count; i++)
            if (string.Equals(words[i], word, StringComparison.OrdinalIgnoreCase)) return i;
        miss = true;
        return missRow;
    }
}
