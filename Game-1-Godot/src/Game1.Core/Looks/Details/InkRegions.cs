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
    /// <see cref="MaterialPaletteConfig.FixedRoles"/> (thread 1, fur_dark 2, fur_light 3), or -1 for any other word.
    /// F4: this is the DEFAULT role table's code (<see cref="LookFinish.DefaultRoleWords"/>, the fixed roles in their
    /// order), so every record packed before F4 keeps its code.</summary>
    public static int SurfaceCode(string? fixedRole) => SurfaceCode(fixedRole, MaterialPaletteConfig.FixedRoles);

    /// <summary>
    /// F4 (PLAN row F4, the ledger's "Surface becomes an index into a per-look role table"; PROPOSAL 4.5): the surface
    /// code of a record's colour role in the LOOK's role table <paramref name="roles"/> (<see cref="LookFinish.Roles"/>'
    /// words, in order): 0 for none (null), 1 + the role's index, or -1 when the look has no such role. WHY a per-look
    /// table: FW1's three fixed swatches carried only the stitching thread and the furs; the method's paint, inlays and
    /// trims (the gold plate, the mon, a lacquer band) are INK records drawn in a look's own colour roles (base, field,
    /// accentMetal, trim, cord, ...), which differ per look, so the record carries an index into its look's table and the
    /// look's material instance carries the table (<c>role_table</c> in the detail shaders).
    /// </summary>
    public static int SurfaceCode(string? role, IReadOnlyList<string> roles)
    {
        ArgumentNullException.ThrowIfNull(roles);
        if (role is null) return 0;
        var i = GearGrammar.IndexOf(roles, role);
        return i < 0 ? -1 : i + 1;
    }

    /// <summary>F4: whether <paramref name="word"/> can name a colour role in a record's Surface: a non-empty word with no
    /// whitespace that is not an ink role (an ink role changes value only and is the record's Role, never its surface,
    /// C1). Whether the LOOK has the role is decided where the record is packed against the look's table
    /// (<see cref="Pack(IReadOnlyList{InkRegion}, IReadOnlyList{string})"/>), loudly.</summary>
    public static bool IsSurfaceRoleWord(string? word)
        => !string.IsNullOrEmpty(word) && !word.Any(char.IsWhiteSpace) && GearGrammar.IndexOf(GearGrammar.InkRoles, word) < 0;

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
        // F4: a surface names a colour role of the look's role table (any role word; FW1's three fixed roles are the
        // default table). An ink role or a blank word is refused where the record is made; a role the look lacks is
        // refused where the record is packed against the look's table.
        if (r.Surface is not null && !IsSurfaceRoleWord(r.Surface))
            throw new ArgumentException($"INK region surface '{r.Surface}' is not a colour role word (a role of the look's role table, by default {string.Join(", ", MaterialPaletteConfig.FixedRoles)}; never an ink role, spec 3.7.4)");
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
    /// above; unused records are all zero (kind 0 with zero bounds covers nothing). The surface codes are the DEFAULT
    /// role table's (the fixed roles, <see cref="LookFinish.DefaultRoleWords"/>): byte for byte what FW1 packed.</summary>
    public static float[] Pack(IReadOnlyList<InkRegion> table) => Pack(table, LookFinish.DefaultRoleWords);

    /// <summary>F4: the table packed with each record's surface code taken from the look's role table
    /// <paramref name="surfaceRoles"/> (<see cref="LookFinish.RoleWords"/>): a record naming a role the look does not
    /// carry is refused here, loudly (D21), never packed as another role's colour.</summary>
    public static float[] Pack(IReadOnlyList<InkRegion> table, IReadOnlyList<string> surfaceRoles)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(surfaceRoles);
        if (surfaceRoles.Count > LookFinish.MaxRoles)
            throw new ArgumentException($"a look's role table holds at most {LookFinish.MaxRoles} roles, not {surfaceRoles.Count}", nameof(surfaceRoles));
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
            var surface = SurfaceCode(r.Surface, surfaceRoles);
            if (surface < 0)
                throw new ArgumentException($"INK region surface '{r.Surface}' is not a role of the look's role table ({string.Join(", ", surfaceRoles)}): its colour would be another role's (D21)", nameof(table));
            f[o + OffSurface] = surface;
        }
        return f;
    }

    // ---- the detail shaders' sizes (FW1, N16 item 3 and N17) ------------------------------------------------------

    /// <summary>The tokens the detail shader sources name their table sizes by (scripts/people/godot/PeopleShaders.cs):
    /// the region array's vec4 count, the record count its region tests compare with, the over-cap index, the sign
    /// stamp's vec4 count and its last row.</summary>
    public const string TokInkVec4s = "PD_INK_VEC4S", TokInkRecords = "PD_INK_RECORDS", TokInkMiss = "PD_INK_MISS",
                        TokShapeVec4s = "PD_SHAPE_VEC4S", TokShapeLast = "PD_SHAPE_LAST";

    /// <summary>F4: the tokens of the pattern tables (one row per pattern code, <see cref="PatternCount"/>), the look's role
    /// table (<see cref="LookFinish.MaxRoles"/>) and its finish slots (<see cref="LookFinish.MaxSlots"/> x
    /// <see cref="LookFinish.Vec4sPerSlot"/> vec4). WHY tokens, as N16 put the region table's size behind one: the pattern
    /// vocabularies move to data (F3, F4b), and a 30th pattern word must reach pattern_rows and its clamp, never be read
    /// past the end of a 29-row array or clamped onto row 28's pattern.</summary>
    public const string TokPatterns = "PD_PATTERNS", TokPatternLast = "PD_PATTERN_LAST", TokRoles = "PD_ROLES",
                        TokRoleLast = "PD_ROLE_LAST", TokFinishVec4s = "PD_FINISH_VEC4S", TokFinishLast = "PD_FINISH_LAST";

    /// <summary>FL: where the detail shaders define the metal lift's hue step: <see cref="ComposeShader"/> writes
    /// <see cref="MetalLift.GlslToward"/> there, so the shader's rule is MetalLift.cs's text, the one the bake runs.</summary>
    public const string TokMetalToward = "PD_METAL_TOWARD_FN";

    /// <summary>F4: the pattern codes there are (<see cref="PatternCode"/>: the field patterns, then the motifs), the
    /// length of the detail shaders' pattern tables.</summary>
    public static int PatternCount => GearGrammar.FieldPatterns.Count + GearGrammar.Motifs.Count;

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
                       .Replace(TokShapeLast, (shapeWords - 1).ToString(inv), StringComparison.Ordinal)
                       // F4: the pattern tables, the role table and the finish slots, each from its one source.
                       .Replace(TokPatternLast, (PatternCount - 1).ToString(inv), StringComparison.Ordinal)
                       .Replace(TokPatterns, PatternCount.ToString(inv), StringComparison.Ordinal)
                       .Replace(TokRoleLast, (LookFinish.MaxRoles - 1).ToString(inv), StringComparison.Ordinal)
                       .Replace(TokRoles, LookFinish.MaxRoles.ToString(inv), StringComparison.Ordinal)
                       .Replace(TokFinishVec4s, (LookFinish.MaxSlots * LookFinish.Vec4sPerSlot).ToString(inv), StringComparison.Ordinal)
                       .Replace(TokFinishLast, (LookFinish.MaxSlots - 1).ToString(inv), StringComparison.Ordinal)
                       // FL: the metal lift's hue step, from its one source.
                       .Replace(TokMetalToward, MetalLift.GlslToward, StringComparison.Ordinal);
        foreach (var tok in new[] { TokInkVec4s, TokInkRecords, TokInkMiss, TokShapeVec4s, TokShapeLast, TokPatterns, TokPatternLast,
                                    TokRoles, TokRoleLast, TokFinishVec4s, TokFinishLast, TokMetalToward })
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

// =====================================================================================================================
// F4 (review4 PLAN row F4, "the shader terms and tables"; PROPOSAL 3.4, 3.5, 3.8 and 4.5; the owner's A3 and checkpoint-A
// decision 3): THE PER-LOOK FINISH TABLES of the detail shaders, engine-free so their layout, their identity and their
// guarantees are tested in Core, and the CPU mirrors of the terms whose numbers a test must reproduce (the element hash,
// the footprint fade). The shader side is scripts/people/godot/PeopleShaders.cs (DetailUniforms, DetailFragment).
//
// WHY TABLES PER LOOK. The method carries information by finish, colour roles and small effects, never by bulk (the owner,
// 2026-11-01: "slight variations in color, tarnish, and texture throughout will provide an aspect of realism"; "a blue-ish
// hue, a slight glimmer on the edge"). Those terms differ per look (a polished steel cuirass, oxidised mail, matte cord) and
// per tier, element and rarity (the modifier stack resolves them, F5), so the look's own material instance carries them,
// as it already carries its INK region table (spec 5.12.4: looks are few and cached, fact 172). Three tables:
//   - the ROLE TABLE (role_table): up to MaxRoles colour roles, each a linear colour and a finish slot; an INK record's
//     surface code is 1 + its role's index (InkRegions.SurfaceCode). It replaces FW1's three fixed swatches
//     (ink_surface[3] and ink_surface_finish[3]), which are now its first three rows, in their order;
//   - the FINISH SLOTS (finish_rows): up to MaxSlots resolved finishes, five vec4 each (FL added the fifth: the metal lift's
//     f0 target); slot 0 is the identity (every
//     term off) and is what every surface family draws until a look binds it. A family takes its slot through
//     family_pbr.w = 1 + slot (that component was a 0/1 "has a row" flag: 0 still draws the miss), so the binding costs
//     no new uniform;
//   - the TIER TERMS (tier_finish): per tier 1-4, the factors tier moves the finish terms by (PROPOSAL 3.5: variation
//     x1.0/0.75/0.5/0.4, tarnish down, the glimmer rungs, sparkles at T4). Tier moves finish, never bulk (VAS, the
//     owner's "tier is quality, not bulk").
// IDENTITY. LookFinish.Identity (every slot the identity, every tier factor 1, no sparkles, no film, no iridescence, phase
// 0) draws exactly what the detail shaders drew before F4: every new term is inside a branch on its own amount, and an
// amount of 0 takes no branch (PeopleShaderTermsTests holds it on the shader text).
// =====================================================================================================================

/// <summary>F4: one colour role of a look's role table: the word an INK record names in its
/// <see cref="InkRegion.Surface"/>, its colour in LINEAR light (D17: authored sRGB, converted once by whoever builds the
/// row), and the finish slot it draws with (0: the host's own finish, as FW1's swatch without a class row).</summary>
public sealed record SurfaceRole(string Word, float R, float G, float B, int Finish);

/// <summary>
/// F4: one finish slot of a look - the look's resolved finish for the surface families bound to it and for the colour
/// roles that name it. Every amount is a fraction, 0 is off, and the identity (<see cref="Identity"/>) turns every term
/// off. Packed as five vec4 (<see cref="LookFinish.PackSlots"/>):
/// <list type="number">
/// <item>(<see cref="Variation"/>, <see cref="EdgeWear"/>, <see cref="Glimmer"/>, <see cref="Clearcoat"/>);</item>
/// <item>the tarnish colour (linear) and <see cref="Tarnish"/>;</item>
/// <item>the film tint (linear; only its hue is used, its value is kept) and <see cref="Film"/>;</item>
/// <item>the INK-surface finish (<see cref="Roughness"/>, <see cref="Specular"/>, <see cref="Metallic"/>: what a role that
///   names this slot draws with, FW1's ink_surface_finish) and <see cref="MetalLift"/>;</item>
/// <item>FL: the lift's target, the metal's own reflectance (<see cref="F0R"/>, <see cref="F0G"/>, <see cref="F0B"/>, linear),
///   and a spare 0.</item>
/// </list>
/// </summary>
public sealed record FinishSlot
{
    /// <summary>variation.amount (PROPOSAL 4.5, finish kind; the base +-8% of value): each ELEMENT (a mail ring, a lame, a
    /// splint, a scale) takes its own value 1 + amount x (2h - 1), h from the element hash, so neighbours differ (A3).</summary>
    public float Variation { get; init; }
    /// <summary>wear.edge: bare metal at convex rims and cut edges (lighter, smoother), and the tarnish, film and lacquer
    /// lifted off there ("the metal still reads at worn edges, rims and fittings", PROPOSAL 3.4 item 8).</summary>
    public float EdgeWear { get; init; }
    /// <summary>glimmer.strength: the specular line along declared edges (the owner's "a slight glimmer on the edge"), and
    /// the gate of the sparkles (the tier's <see cref="TierTerms.Sparkle"/> is their density).</summary>
    public float Glimmer { get; init; }
    /// <summary>The clearcoat a lacquer adds at ANY tier (before F4 clearcoat was gated to T3-T4 and 0 on metal).</summary>
    public float Clearcoat { get; init; }
    /// <summary>The tarnish colour (linear: rust, verdigris, steel bloom) and wear.tarnish, its amount: drawn in the
    /// surface's occlusion (baked AO, the pattern's cavity, the inter-layer contact) broken by blot noise.</summary>
    public float TarnishR { get; init; }
    /// <summary>See <see cref="TarnishR"/>.</summary>
    public float TarnishG { get; init; }
    /// <summary>See <see cref="TarnishR"/>.</summary>
    public float TarnishB { get; init; }
    /// <summary>See <see cref="TarnishR"/>.</summary>
    public float Tarnish { get; init; }
    /// <summary>The film tint (linear) and film.strength: a hue moved over the surface at its own value (the owner's
    /// "blue-ish hue"), turned by <see cref="LookFinish.Iridescence"/> over the view angle.</summary>
    public float FilmR { get; init; }
    /// <summary>See <see cref="FilmR"/>.</summary>
    public float FilmG { get; init; }
    /// <summary>See <see cref="FilmR"/>.</summary>
    public float FilmB { get; init; }
    /// <summary>See <see cref="FilmR"/>.</summary>
    public float Film { get; init; }
    /// <summary>The INK-surface finish: a role naming this slot draws its colour with this roughness, specular and
    /// metallic where its record is on (FW1's ink_surface_finish: thread is matte cloth on boiled leather).</summary>
    public float Roughness { get; init; }
    /// <summary>See <see cref="Roughness"/>.</summary>
    public float Specular { get; init; }
    /// <summary>See <see cref="Roughness"/>.</summary>
    public float Metallic { get; init; }
    /// <summary>Physical metal F0 on METALLIC pixels (checkpoint A decision 3: physical steel, "but never alone": the dark
    /// base role, the clamp, the glimmer and the film go with it): the lift k = luma(f0) / luma(swatch) - 1 of the slot's
    /// material, drawn by THE ONE RULE (<see cref="Looks.MetalLift"/>): the value gain 1 + k x metallic, keeping the bake's
    /// value structure (the ply step, the ramp, the tone of each element), then the move toward <see cref="F0R"/>'s hue
    /// (FL, question 7: steel reads its own near-neutral reflectance, not its albedo's blue raised). Set it with
    /// <see cref="LiftedToward"/>, never by hand.</summary>
    public float MetalLift { get; init; }
    /// <summary>FL: the metal's own reflectance (linear rgb, the palette's <c>f0</c>) that the lift's second step moves the
    /// hue toward. All zero (a slot written before FL, or a fixture naming only a lift) keeps the value gain alone.</summary>
    public float F0R { get; init; }
    /// <summary>See <see cref="F0R"/>.</summary>
    public float F0G { get; init; }
    /// <summary>See <see cref="F0R"/>.</summary>
    public float F0B { get; init; }

    /// <summary>FL: this slot with the metal lift of a material whose albedo is <paramref name="albedoHex"/> and whose
    /// reflectance is <paramref name="f0Hex"/> (null: not bare metal, no lift), from the one rule
    /// (<see cref="Looks.MetalLift.Of"/>): the lift and its f0 target together, so no slot can carry one without the other.</summary>
    public FinishSlot LiftedToward(string albedoHex, string? f0Hex)
    {
        var (lift, r, g, b) = Looks.MetalLift.Of(albedoHex, f0Hex);
        return this with { MetalLift = lift, F0R = r, F0G = g, F0B = b };
    }

    /// <summary>Every term off: what a surface family draws until a look binds it to a slot.</summary>
    public static FinishSlot Identity { get; } = new();
}

/// <summary>F4: the factors one tier moves a slot's terms by (PROPOSAL 3.5): <paramref name="Variation"/> scales
/// variation.amount (never below <see cref="LookFinish.VariationTierFloor"/> of T1's: smaller with polish, never zero, A3);
/// <paramref name="Tarnish"/> and <paramref name="Glimmer"/> scale theirs; <paramref name="Sparkle"/> is the sparkle density
/// (the share of sparkle cells lit, gated by the slot's glimmer: T4's "line plus sparkles").</summary>
public sealed record TierTerms(float Variation = 1f, float Tarnish = 1f, float Glimmer = 1f, float Sparkle = 0f);

/// <summary>
/// F4: a look's (or a held item's) finish tables - its role table, its finish slots, the slot of each surface family, its
/// tier terms, its seed and its scales (see the section comment above). Built by the look's assembly from the item's JSON
/// through the colour model (F3) and the modifier stack (F5); <see cref="Identity"/> until then. Engine-free: the detail
/// shaders take <see cref="PackRoles"/>, <see cref="PackSlots"/>, <see cref="PackTiers"/> and <see cref="FamilyPbrW"/>.
/// </summary>
public sealed record LookFinish
{
    /// <summary>Colour roles per look (PROPOSAL 4.5: "about 16 roles"; base, field, second, cord, accentMetal, trim, tie,
    /// brocade ground and figure, mail ground and rings, plus the fixed thread and furs).</summary>
    public const int MaxRoles = 16;
    /// <summary>Finish slots per look, slot 0 the identity: a look wears a handful of distinct finishes (polished plate,
    /// mail, matte leather, cloth, a gilded trim) -- 5 named examples, well under this. Sized by the uniform block, the
    /// held variant the tight one (its own sign/shape/stamp fields leave the least room): 7 x 80 B = 560 B. FL (request,
    /// B1 a): adding the lift's f0 target as a 5th vec4 per slot (Vec4sPerSlot 4 -> 5) pushed the held variant from
    /// 16,288 B to 16,416 B, 32 B over the guaranteed 16,384 (PeopleShaderSourceTests.TheDetailUniformBlockFitsTheGuaranteedRange,
    /// the authoritative measure: it parses the composed shader text, so it catches what a hand count of the base block
    /// misses). One slot less (8 -> 7) returns 80 B, the smallest fix that keeps every slot's new vec4 (a slot still
    /// carries ANY finish a role or family names, never fewer terms per slot) rather than shrinking the f0 target or
    /// breaking the shader's one stride formula (PD_FINISH_VEC4S / (PD_FINISH_LAST + 1), InkRegionsTests's own law).</summary>
    public const int MaxSlots = 7;
    /// <summary>vec4 per finish slot (see <see cref="FinishSlot"/>): four since F4, five since FL (the lift's f0 target).
    /// The shader's stride reads it through PD_FINISH_VEC4S / (PD_FINISH_LAST + 1), never a literal.</summary>
    public const int Vec4sPerSlot = 5;
    /// <summary>Surface-family slots (CUSTOM3.g's sixteen sub-class codes: SurfaceChart.SubClasses, the spares and the
    /// marked 15), the length of <see cref="FamilySlots"/>.</summary>
    public const int Families = 16;
    /// <summary>A3, the owner's irregularity: at every tier the variation is at least this share of T1's, never zero
    /// (PROPOSAL 3.5: x1.0 / 0.75 / 0.5 / 0.4).</summary>
    public const float VariationTierFloor = 0.4f;

    /// <summary>The default role words: FW1's fixed surface roles in their order (material-palette.json <c>fixed</c>), so
    /// every record packed before F4 keeps its surface code. A look's own role table starts with them.</summary>
    public static IReadOnlyList<string> DefaultRoleWords => MaterialPaletteConfig.FixedRoles;

    /// <summary>The look's colour roles; empty means the default table (the fixed roles, which the engine fills from the
    /// palette, <see cref="WithDefaultRoles"/>). A non-empty table starts with <see cref="DefaultRoleWords"/> in order.</summary>
    public IReadOnlyList<SurfaceRole> Roles { get; init; } = [];
    /// <summary>The look's finish slots; slot 0 is <see cref="FinishSlot.Identity"/>.</summary>
    public IReadOnlyList<FinishSlot> Slots { get; init; } = [FinishSlot.Identity];
    /// <summary>Per surface family (CUSTOM3.g's sub-class code), the slot it draws its terms with.</summary>
    public IReadOnlyList<int> FamilySlots { get; init; } = new int[Families];
    /// <summary>Per tier 1-4, the tier terms.</summary>
    public IReadOnlyList<TierTerms> Tiers { get; init; } = [new(), new(), new(), new()];
    /// <summary>variation.phase (PROPOSAL 3.5: jitter kind, moved by the seed only): which elements are darker. In [0, 1).</summary>
    public float VariationPhase { get; init; }
    /// <summary>film.iridescence: how many hue turns the film makes from face-on to grazing (0: none).</summary>
    public float Iridescence { get; init; }
    /// <summary>The NOMINAL element size (tiles) of a surface with no field pattern, read only by the variation's footprint
    /// fade there: on such a surface the element is the PIECE (a lame, a splint; the S2.F4 review: a band of invented pitch
    /// stepped mid-lame), and the piece's screen size is not known to the fragment, so the fade measures the pixel against
    /// a lame's typical size instead. A per-lame index channel is request F4-3.</summary>
    public float ElementPitch { get; init; } = 0.06f;
    /// <summary>The tarnish blot noise's period (tiles).</summary>
    public float TarnishPeriod { get; init; } = 0.05f;
    /// <summary>The sparkle cell (tiles): one possible sparkle per cell.</summary>
    public float SparkleCell { get; init; } = 0.012f;
    /// <summary>The glimmer line's width (tiles) along a declared edge; the edge wear band is twice it.</summary>
    public float GlimmerWidth { get; init; } = 0.004f;

    /// <summary>Every term off: the look as the detail shaders drew it before F4.</summary>
    public static LookFinish Identity { get; } = new();

    /// <summary>The role words in table order (the default words when <see cref="Roles"/> is empty): what the look's INK
    /// table is packed against (<see cref="InkRegions.Pack(IReadOnlyList{InkRegion}, IReadOnlyList{string})"/>).</summary>
    public IReadOnlyList<string> RoleWords => Roles.Count == 0 ? DefaultRoleWords : Roles.Select(r => r.Word).ToList();

    /// <summary>Refuses a table the shader cannot draw as written (ArgumentException, D21: a wrong table is the builder's
    /// error, never a silently clamped one): too many roles or slots; a role word that is blank, an ink role or repeated;
    /// a non-empty role table not opening with the default words; a slot index out of range; slot 0 not the identity;
    /// <see cref="FamilySlots"/> or <see cref="Tiers"/> of the wrong length; a negative or non-finite number; a phase outside
    /// [0, 1); and A3's floor: every tier's variation factor positive and at least <see cref="VariationTierFloor"/> of
    /// T1's, so a polished T4 still has irregular rings, never none.</summary>
    public void Validate()
    {
        static void Finite(float x, string what)
        {
            if (!float.IsFinite(x) || x < 0f) throw new ArgumentException($"finish table: {what} is {x}, not a finite number >= 0");
        }
        if (Roles.Count > MaxRoles) throw new ArgumentException($"finish table: {Roles.Count} roles, over the {MaxRoles} a look carries");
        if (Slots.Count is < 1 or > MaxSlots) throw new ArgumentException($"finish table: {Slots.Count} slots, not 1 to {MaxSlots}");
        if (Slots[0] != FinishSlot.Identity) throw new ArgumentException("finish table: slot 0 is not the identity (every family draws it until bound)");
        if (Roles.Count > 0 && Roles.Count < DefaultRoleWords.Count)
            throw new ArgumentException($"finish table: a look's role table opens with all of {string.Join(", ", DefaultRoleWords)}");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < Roles.Count; i++)
        {
            var r = Roles[i];
            if (!InkRegions.IsSurfaceRoleWord(r.Word)) throw new ArgumentException($"finish table: role '{r.Word}' is not a colour role word");
            if (!seen.Add(r.Word)) throw new ArgumentException($"finish table: role '{r.Word}' twice");
            if (i < DefaultRoleWords.Count && r.Word != DefaultRoleWords[i])
                throw new ArgumentException($"finish table: role {i} is '{r.Word}', but a look's role table opens with {string.Join(", ", DefaultRoleWords)} (the codes every record packed by default carries)");
            Finite(r.R, $"role '{r.Word}' red"); Finite(r.G, $"role '{r.Word}' green"); Finite(r.B, $"role '{r.Word}' blue");
            if (r.Finish < 0 || r.Finish >= Slots.Count) throw new ArgumentException($"finish table: role '{r.Word}' names slot {r.Finish} of {Slots.Count}");
        }
        foreach (var s in Slots)
            foreach (var (x, what) in new[] { (s.Variation, "variation"), (s.EdgeWear, "edge wear"), (s.Glimmer, "glimmer"), (s.Clearcoat, "clearcoat"),
                                               (s.TarnishR, "tarnish red"), (s.TarnishG, "tarnish green"), (s.TarnishB, "tarnish blue"), (s.Tarnish, "tarnish"),
                                               (s.FilmR, "film red"), (s.FilmG, "film green"), (s.FilmB, "film blue"), (s.Film, "film"),
                                               (s.Roughness, "roughness"), (s.Specular, "specular"), (s.Metallic, "metallic"), (s.MetalLift, "metal lift"),
                                               (s.F0R, "lift f0 red"), (s.F0G, "lift f0 green"), (s.F0B, "lift f0 blue") })
                Finite(x, what);
        if (FamilySlots.Count != Families) throw new ArgumentException($"finish table: {FamilySlots.Count} family slots, not {Families}");
        foreach (var f in FamilySlots)
            if (f < 0 || f >= Slots.Count) throw new ArgumentException($"finish table: a family names slot {f} of {Slots.Count}");
        if (Tiers.Count != 4) throw new ArgumentException($"finish table: {Tiers.Count} tier rows, not 4 (T1-T4)");
        for (var t = 0; t < 4; t++)
        {
            var row = Tiers[t];
            Finite(row.Variation, $"T{t + 1} variation"); Finite(row.Tarnish, $"T{t + 1} tarnish");
            Finite(row.Glimmer, $"T{t + 1} glimmer"); Finite(row.Sparkle, $"T{t + 1} sparkle");
            if (row.Sparkle > 1f) throw new ArgumentException($"finish table: T{t + 1} sparkle density {row.Sparkle} is over 1 (a share of cells)");
            if (!(row.Variation > 0f) || row.Variation < VariationTierFloor * Tiers[0].Variation)
                throw new ArgumentException($"finish table: T{t + 1} variation factor {row.Variation} is under {VariationTierFloor} x T1's {Tiers[0].Variation} (A3: smaller with polish, never zero)");
        }
        if (!(VariationPhase >= 0f && VariationPhase < 1f)) throw new ArgumentException($"finish table: variation phase {VariationPhase} is not in [0, 1)");
        Finite(Iridescence, "iridescence");
        foreach (var (x, what) in new[] { (ElementPitch, "element pitch"), (TarnishPeriod, "tarnish period"), (SparkleCell, "sparkle cell"), (GlimmerWidth, "glimmer width") })
            if (!(x > 0f) || !float.IsFinite(x)) throw new ArgumentException($"finish table: {what} {x} is not a positive length");
    }

    /// <summary>The role table as <see cref="MaxRoles"/> vec4 (rgb linear, w = 1 + slot); a row past the look's roles is
    /// all zero, which the shader draws as the miss (a record pointing at no role). Empty roles pack as all zero: fill them
    /// first (<see cref="WithDefaultRoles"/>).</summary>
    public float[] PackRoles()
    {
        Validate();
        var f = new float[MaxRoles * 4];
        for (var i = 0; i < Roles.Count; i++)
        {
            var r = Roles[i];
            f[4 * i] = r.R; f[4 * i + 1] = r.G; f[4 * i + 2] = r.B; f[4 * i + 3] = 1f + r.Finish;
        }
        return f;
    }

    /// <summary>The finish slots as <see cref="MaxSlots"/> x <see cref="Vec4sPerSlot"/> vec4 in <see cref="FinishSlot"/>'s
    /// order; a slot past the look's is all zero, the identity.</summary>
    public float[] PackSlots()
    {
        Validate();
        var f = new float[MaxSlots * Vec4sPerSlot * 4];
        for (var i = 0; i < Slots.Count; i++)
        {
            var s = Slots[i];
            var o = i * Vec4sPerSlot * 4;
            f[o] = s.Variation; f[o + 1] = s.EdgeWear; f[o + 2] = s.Glimmer; f[o + 3] = s.Clearcoat;
            f[o + 4] = s.TarnishR; f[o + 5] = s.TarnishG; f[o + 6] = s.TarnishB; f[o + 7] = s.Tarnish;
            f[o + 8] = s.FilmR; f[o + 9] = s.FilmG; f[o + 10] = s.FilmB; f[o + 11] = s.Film;
            f[o + 12] = s.Roughness; f[o + 13] = s.Specular; f[o + 14] = s.Metallic; f[o + 15] = s.MetalLift;
            f[o + 16] = s.F0R; f[o + 17] = s.F0G; f[o + 18] = s.F0B;
        }
        return f;
    }

    /// <summary>The tier terms as four vec4 (variation, tarnish, glimmer, sparkle), T1 first.</summary>
    public float[] PackTiers()
    {
        Validate();
        var f = new float[16];
        for (var t = 0; t < 4; t++)
        {
            f[4 * t] = Tiers[t].Variation; f[4 * t + 1] = Tiers[t].Tarnish; f[4 * t + 2] = Tiers[t].Glimmer; f[4 * t + 3] = Tiers[t].Sparkle;
        }
        return f;
    }

    /// <summary>family_pbr's w for sub-class <paramref name="subClass"/> of a family that HAS a pbr row: 1 + its slot
    /// (the shader reads w &lt; 0.5 as the miss, so a family with no row stays the miss whatever it is bound to).</summary>
    public float FamilyPbrW(int subClass)
    {
        if (subClass < 0 || subClass >= Families) throw new ArgumentOutOfRangeException(nameof(subClass), subClass, $"a sub-class code is 0 to {Families - 1}");
        return 1f + FamilySlots[subClass];
    }

    /// <summary>
    /// This table with the default roles filled in, when it has none: <paramref name="roles"/> (the fixed roles' colours,
    /// linear, in <see cref="DefaultRoleWords"/> order), each drawn with <paramref name="finishes"/>[i] (its own class's T1
    /// finish, FW1's ink_surface_finish, or null for the host's), every such finish appended as a slot after the look's own
    /// (an equal slot is reused). When the slots run out, a role keeps the host's finish and <paramref name="notices"/> says
    /// so once per role (D21: said, never silent). A table that already has roles is returned as it is.
    /// </summary>
    public LookFinish WithDefaultRoles(IReadOnlyList<(float R, float G, float B)> roles, IReadOnlyList<FinishSlot?> finishes, out IReadOnlyList<string> notices)
    {
        ArgumentNullException.ThrowIfNull(roles);
        ArgumentNullException.ThrowIfNull(finishes);
        var said = new List<string>();
        notices = said;
        if (Roles.Count > 0) return this;
        if (roles.Count != DefaultRoleWords.Count || finishes.Count != DefaultRoleWords.Count)
            throw new ArgumentException($"the default roles are {DefaultRoleWords.Count} rows ({string.Join(", ", DefaultRoleWords)}), each with a finish or null");
        var slots = Slots.ToList();
        var rows = new List<SurfaceRole>(roles.Count);
        for (var i = 0; i < roles.Count; i++)
        {
            var slot = 0;
            // The identity is the host's finish already (slot 0); any other finish gets a slot of its own.
            if (finishes[i] is { } fin && fin != FinishSlot.Identity)
            {
                slot = slots.IndexOf(fin);
                if (slot < 0)
                {
                    if (slots.Count < MaxSlots) { slot = slots.Count; slots.Add(fin); }
                    else
                    {
                        slot = 0;
                        said.Add($"[people] finish table: no slot left for role '{DefaultRoleWords[i]}' ({MaxSlots} in use): it draws with the host's finish");
                    }
                }
            }
            rows.Add(new SurfaceRole(DefaultRoleWords[i], roles[i].R, roles[i].G, roles[i].B, slot));
        }
        return this with { Roles = rows, Slots = slots };
    }
}

/// <summary>
/// F4: the CPU MIRRORS of the detail shaders' new terms (PeopleShaders.DetailUniforms' pd_mix and pd_hash01, the element
/// cell and the footprint fade), to the bit for the integer hash, so a test can say which ring is darker, what two seeds
/// change and what a 40 px figure averages to, and hold the shader text to the same constants (PeopleShaderTermsTests),
/// as DetailAtlas mirrors the Toksvig law (SlopeVarianceOf, ToksvigRoughness).
///
/// WHY AN INTEGER HASH. The old shader hashes are fract(sin(x) * 43758.5453), whose low bits depend on the GPU's sin; a
/// variation that chose its dark rings by such a hash would choose different rings on two GPUs and could not be mirrored on
/// the CPU at all. lowbias32 (Wellons) is integer-only, so the GPU and this class agree exactly, and its avalanche keeps
/// neighbouring cells uncorrelated (A3: neighbours differ).
/// </summary>
public static class FinishTerms
{
    /// <summary>lowbias32: x ^= x >> 16; x *= 0x7feb352d; x ^= x >> 15; x *= 0x846ca68b; x ^= x >> 16 (GLSL pd_mix).</summary>
    public static uint Mix(uint x)
    {
        unchecked
        {
            x ^= x >> 16; x *= 2146121005u; x ^= x >> 15; x *= 2221713035u; x ^= x >> 16;
            return x;
        }
    }

    /// <summary>The 24-bit hash of three words in [0, 1) (GLSL pd_hash01): exactly representable in a float.</summary>
    public static float Hash01(uint a, uint b, uint c) => (Mix(a ^ Mix(b ^ Mix(c))) >> 8) / 16777216f;

    /// <summary>The cell word of an element (GLSL: uint(cell.x) ^ (uint(cell.y) * 2654435761u), the int cell's bits).</summary>
    public static uint CellWord(int cellU, int cellV) => unchecked((uint)cellU ^ ((uint)cellV * 2654435761u));

    /// <summary>The piece word: the vertex's pieceHash byte (CUSTOM1.b, unorm8), as the shader reads it back.</summary>
    public static uint PieceWord(float pieceHash01) => (uint)MathF.Floor(Math.Clamp(pieceHash01, 0f, 1f) * 255f + 0.5f);

    /// <summary>The phase word of variation.phase (GLSL: uint(variation_phase * 65536.0)).</summary>
    public static uint PhaseWord(float phase) => (uint)MathF.Floor(Math.Clamp(phase, 0f, 0.99999994f) * 65536f);

    /// <summary>One element's value factor (GLSL: 1 + amount x (2h - 1) x fade): <paramref name="amount"/> the slot's
    /// variation times the tier's factor, <paramref name="fade"/> the footprint fade of the element coordinates.</summary>
    public static float ElementValue(float pieceHash01, int cellU, int cellV, float phase, float amount, float fade = 1f)
        => 1f + amount * (2f * Hash01(PieceWord(pieceHash01), CellWord(cellU, cellV), PhaseWord(phase)) - 1f) * fade;

    /// <summary>GLSL smoothstep.</summary>
    public static float Smoothstep(float e0, float e1, float x)
    {
        var t = Math.Clamp((x - e0) / (e1 - e0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>THE FOOTPRINT FADE of every new term (the law F2e gave the analytic field patterns, PeopleShaders.cs): 1
    /// while one period of the term spans 2 pixels or more, 0 once it is a pixel or less: 1 - smoothstep(0.5, 1,
    /// footprint), the footprint in periods per pixel.</summary>
    public static float FootprintFade(float periodsPerPixel) => 1f - Smoothstep(0.5f, 1f, periodsPerPixel);

    /// <summary>THE VARIATION'S FADE (GLSL pd_vfade): an octave earlier than <see cref="FootprintFade"/>, 1 while an element
    /// spans 4 pixels or more, 0 at 2 or fewer. The variation is a hard-edged step (floor + hash), not a band-limited
    /// pattern: it aliases and crawls under motion well before one element per pixel (the S2.F4 review's finding 3).</summary>
    public static float VariationFade(float elementsPerPixel) => 1f - Smoothstep(0.25f, 0.5f, elementsPerPixel);

    /// <summary>The integral of clamp(k x, 0, 1) from 0 to <paramref name="x"/> (GLSL pd_rampint).</summary>
    public static float RampIntegral(float x, float k) => x <= 0f ? 0f : (x * k <= 1f ? 0.5f * k * x * x : x - 0.5f / k);

    /// <summary>THE TARNISH WEIGHT a tarnish blot field fades to (GLSL pd_tfar): the mean of clamp(k (s + b), 0, 1) over a
    /// blot b uniform on [0, 1], with <paramref name="s"/> = 2 (1 - AO) - 0.5 and <paramref name="k"/> the tarnish amount.
    /// The weight is clamped, so its far value must be the clamped term's mean, not the clamp of the blot's mean: on open
    /// metal (AO 1, s = -0.5) the latter is 0 and the tarnish would vanish at range (the S2.F4 review's finding 4).</summary>
    public static float TarnishFar(float s, float k) => RampIntegral(s + 1f, k) - RampIntegral(s, k);
}
