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
                               string Role, float Period, float Contrast, float Inset);

/// <summary>
/// The INK region table and its packed layout (D176; people spec 5.12.4 "The INK region table"). Foundation-owned:
/// F1c froze the layout and the signatures, F2d fills <see cref="Build"/> and <see cref="Pack"/>, F2e uploads the
/// packed floats as a per-instance uniform array on the look's own material instance (looks are few and cached, fact
/// 172) and on each held item's, which also carries its sign's shape index and its cartouche (part, s0, s1, R) as
/// separate uniforms.
///
/// THE LAYOUT (frozen): <see cref="MaxRecords"/> records of <see cref="FloatsPerRecord"/> floats (48 bytes), record i
/// at floats [12 i, 12 i + 12): u0, u1, v0, v1, kind code, pattern code, role code, period, contrast, inset, then two
/// zeros reserved for a later field (so adding one never moves a record). Codes are indices into closed vocabularies
/// (<see cref="KindCode"/>, <see cref="PatternCode"/>, <see cref="RoleCode"/>), so the shader switches on small integers
/// and a word never crosses into GPU memory. A vertex with no region carries <see cref="NoRegionByte"/> in CUSTOM3.r and
/// <see cref="NoRegionFloat"/> in CUSTOM2.w: values outside 0-15, so "no region" never aliases record 0.
/// </summary>
public static class InkRegions
{
    /// <summary>Records per look (D176's 4-bit index; <c>budgets.inkRegionsPerLook</c> is 16 and may not exceed this).</summary>
    public const int MaxRecords = 16;
    /// <summary>Floats per packed record: ten used, two reserved.</summary>
    public const int FloatsPerRecord = 12;
    /// <summary>Bytes per packed record (spec 5.12.4: 16 x 48 B per look).</summary>
    public const int BytesPerRecord = FloatsPerRecord * sizeof(float);

    /// <summary>The field-region index of a vertex that is in no region (CUSTOM3.r).</summary>
    public const byte NoRegionByte = 255;
    /// <summary>The border-region index of a vertex that is in no border (CUSTOM2.w).</summary>
    public const float NoRegionFloat = -1f;

    /// <summary>Offsets of a packed record's floats.</summary>
    public const int OffU0 = 0, OffU1 = 1, OffV0 = 2, OffV1 = 3, OffKind = 4, OffPattern = 5, OffRole = 6,
                     OffPeriod = 7, OffContrast = 8, OffInset = 9;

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
        => throw new NotImplementedException("InkRegions.Build is F2d's (people spec 14.1.3.1); F1c froze its signature");

    /// <summary>The table packed into <see cref="MaxRecords"/> x <see cref="FloatsPerRecord"/> floats in the layout
    /// above; unused records are all zero (kind 0 with zero bounds covers nothing).</summary>
    public static float[] Pack(IReadOnlyList<InkRegion> table)
        => throw new NotImplementedException("InkRegions.Pack is F2d's (people spec 14.1.3.1); F1c froze its signature");
}
