using Game1.Core.Looks;
using Godot;

namespace Game1.Godot;

// Engine-free (PEOPLE_AND_GEAR_BUILD_SPEC 5.12.3-5.12.4; D168, D176, D177): Godot math types only, no GD.* call, no
// Node, no clock, no RNG. Linked into both visual test projects by the scripts/people/*.cs wildcard. A Foundation file
// beside LookAssembler (RV4-R12): F1c froze the channel layout and the signatures, F2d fills the bodies on F2c's
// MeshReport.PartLocal array.

/// <summary>
/// THE SURFACE CHART (spec 5.12.3; D168, D177): per vertex, where it sits on its part's surface and what INK draws
/// there. From the mesher's part-local coordinates (F2c's non-hashed <c>MeshReport.PartLocal</c>) each vertex gets
/// <c>v = S x part length</c> and <c>u = theta / 2pi x N x basePeriod</c>, with ONE repeat count N per (asset, part)
/// (<see cref="RepeatCount"/>), so mail rows wrap exactly at every ring and the period stretches smoothly with the
/// section instead of tearing along a contour; its tangent; its distance to each published EDGE of its asset (at most
/// <see cref="MaxEdgesPerAsset"/>, cached WITH the piece, never uploaded); its seam weight; its region indices; and, on
/// blobs and slabs at the detail levels, its bind-space position and normal, so biplanar patterns never swim when a
/// joint bends. Exposure is NOT here (D177): <see cref="ExposedZ"/> picks the nearest exposed edge at assembly, so a
/// helmet swap re-meshes no chest shell (T99).
/// </summary>
public static class SurfaceChart
{
    /// <summary>CUSTOM2's upload format (D168): <c>RGBA_FLOAT</c> on V, LOD-H and LOD-V (half would put ~1 mm of chart
    /// step, 2 px, on your own forearm), <c>RGBA_HALF</c> on LOD0 (drawn from 6 tiles out, where half is ample).</summary>
    public enum ChannelPrecision { Float, Half }

    /// <summary>The most published edges one asset keeps distances to (spec 5.12.4).</summary>
    public const int MaxEdgesPerAsset = 8;
    /// <summary>z is clamped to +-this many cells of its level, and is +this many cells where no edge is near.</summary>
    public const float EdgeClampCells = 4f;
    /// <summary>The convexity post-pass's one fixed field step at every level (plan units), so LOD-H and LOD0 agree
    /// within a byte at coincident points and the fake bevel does not pop at the 6-tile swap (T98).</summary>
    public const float ConvexityStepPlan = 0.008f;
    /// <summary>CUSTOM3.b of a flat surface (0.5 in unorm8; above is convex, below concave).</summary>
    public const byte FlatConvexity = 128;
    /// <summary>On LOD0 a blob's latitude-longitude chart fades its pattern to the mean within this many degrees of
    /// each pole (the spangenhelm's point, the crown, the ends of the hand).</summary>
    public const float PoleFadeDeg = 15f;
    /// <summary>Channel components per vertex in <see cref="PieceChart"/> and <see cref="PeopleArrays"/>: CUSTOM2 has 4
    /// (floats, or halves on LOD0), CUSTOM3 4 bytes, TANGENT 4 floats; UV and UV2 have 2 floats each.</summary>
    public const int Stride = 4;

    /// <summary>
    /// The 3-bit material sub-class of CUSTOM3.g: the shading class's index in this CLOSED list (the five classes the
    /// <c>finish</c> rows key). A class not in it packs as 7, the marked sub-class, and the shader draws it as the
    /// miss (D21), so a sixth class can never silently borrow another's response.
    /// </summary>
    public static readonly IReadOnlyList<string> SubClasses = ["metal", "vinyl", "matte", "gloss", "crystal"];

    /// <summary>The sub-class code of a shading class (0-4), or 7 for any other (the marked sub-class).</summary>
    public static int SubClassOf(string shadingClass)
    {
        var i = GearGrammar.IndexOf(SubClasses, shadingClass);
        return i < 0 ? 7 : i;
    }

    /// <summary>CUSTOM3.g bit 5: set on a TIERED piece (a layered or composed piece, <c>LookPiece.Tier</c> 1-4), clear
    /// on an untiered one (every legacy piece, <c>Tier = 0</c>, until AR8 and WE9 retire the legacy paths).</summary>
    public const int TieredBit = 1 << 5;

    /// <summary>
    /// CUSTOM3.g, the frozen bit layout (D168, with one of its three reserved bits spent by F1c's second pass): bits
    /// 0-2 the sub-class (0-7); bits 3-4 the tier minus 1 (T1-T4 as 0-3); bit 5 <see cref="TieredBit"/>; bits 6-7
    /// reserved and zero. <paramref name="tier"/> 0 is an UNTIERED piece and packs as the sub-class alone (tier bits
    /// 0, bit 5 clear); tiers 1-4 pack their tier bits and set bit 5.
    ///
    /// WHY A FLAG AND NOT "TIER 0 PACKS AS T1". Every legacy piece is Tier 0 until AR8, yet legacy looks DO get
    /// channels: the game's LOD0 and LOD-H detail material (F2e), JF's <c>people --channels</c> lines, probe 7's re-run.
    /// The writer (F2d) and the shader reader (F2e) are built in parallel, so they must agree on that byte now. Packing
    /// Tier 0 as T1 would hand every legacy piece T1's tier-driven <c>ink.edge</c> and finish row, a polish the legacy
    /// path never had and that F2d's "legacy assembles byte-equal" rule (no finish rewrite on Tier 0) forbids on the
    /// mesh side; the shader would then disagree with the mesh. With the flag, the shader reads bit 5 clear as "no tier
    /// read here": no tier-driven ink.edge, no tier finish, the piece's own CUSTOM0/CUSTOM1 finish as written. A byte of
    /// all zeros is therefore an untiered metal piece, never a T1 one.
    ///
    /// Out-of-range input throws: a packed byte that wrapped would draw another class's finish without a word.
    /// </summary>
    public static byte PackSubClassTier(int subClass, int tier)
    {
        if (subClass is < 0 or > 7) throw new ArgumentOutOfRangeException(nameof(subClass), subClass, "a sub-class is 3 bits");
        if (tier == 0) return (byte)subClass;
        if (tier is < GearGrammar.MinTier or > GearGrammar.MaxTier)
            throw new ArgumentOutOfRangeException(nameof(tier), tier, "a gear tier is 1-4, or 0 for an untiered piece (people spec 3.7.8)");
        return (byte)(subClass | ((tier - 1) << 3) | TieredBit);
    }

    /// <summary>
    /// The inverse of <see cref="PackSubClassTier"/>, for the tests and for the shader's mirror of it (F2e writes the
    /// same three reads in GLSL): the sub-class, and the tier (0 when bit 5 is clear). A byte no packer can make
    /// throws - a reserved bit 6 or 7 set, or tier bits on an untiered byte - so a writer that drifted from the layout
    /// is caught at its first round trip instead of drawing a silent wrong finish.
    /// </summary>
    public static (int SubClass, int Tier) UnpackSubClassTier(byte packed)
    {
        if ((packed & 0xC0) != 0) throw new ArgumentOutOfRangeException(nameof(packed), packed, "CUSTOM3.g bits 6-7 are reserved and zero");
        var sub = packed & 0x07;
        var tierBits = (packed >> 3) & 0x03;
        if ((packed & TieredBit) == 0)
        {
            if (tierBits != 0) throw new ArgumentOutOfRangeException(nameof(packed), packed, "an untiered CUSTOM3.g has tier bits 0");
            return (sub, 0);
        }
        return (sub, tierBits + 1);
    }

    /// <summary>The CUSTOM2 format of a level, or null for LOD1 and LOD2, which carry no people channels.</summary>
    public static ChannelPrecision? PrecisionOf(GearGrammar.DetailLevel level) => level switch
    {
        GearGrammar.DetailLevel.V or GearGrammar.DetailLevel.LodH or GearGrammar.DetailLevel.LodV => ChannelPrecision.Float,
        GearGrammar.DetailLevel.Lod0 => ChannelPrecision.Half,
        _ => null,
    };

    /// <summary>Whether a level carries the bind channels in UV and UV2 (D177: V, LOD-H and LOD-V only).</summary>
    public static bool CarriesBind(GearGrammar.DetailLevel level)
        => level is GearGrammar.DetailLevel.V or GearGrammar.DetailLevel.LodH or GearGrammar.DetailLevel.LodV;

    /// <summary>
    /// The mesher's side of one meshed piece the chart reads (all from F2c's MeshReport, by vertex): the part-local
    /// coordinates, the dominant and second part (the seam weight is 1 inside a part and 0 where d1 = d2), the two
    /// distances, and where the DETAIL vertices start. Arrays, not the internal MeshReport, so the chart is testable on
    /// a synthetic fixture (F2d's done-when) and depends on F2c's API, never its code.
    /// </summary>
    public sealed record MeshSide(IReadOnlyList<BodyGeometry.PartLocal> PartLocal, int[] VertexPart, int[] VertexSecond,
                                  float[] VertexD1, float[] VertexD2, int MassVertexCount);

    /// <summary>
    /// One part of the piece as the chart needs it: its index in the recipe's parts, its id, the asset it belongs to,
    /// its length along the bone (tiles), its mean circumference and its asset's field-pattern base period (tiles; every
    /// other period on the asset is an integer ratio of it, T54), and whether it is a blob or slab (bind-space biplanar)
    /// rather than a loft.
    /// </summary>
    public sealed record ChartPart(int PartIndex, string PartId, string AssetId, double Length, double MeanCircumference,
                                   double BasePeriod, bool BindSpace);

    /// <summary>One published EDGE of the piece's asset (spec 3.8.4) as a polyline in the piece's frame, with its full
    /// name (<c>edge.lower.2</c>) and class; the chart keeps each vertex's signed distance to it.</summary>
    public sealed record EdgeLine(string Name, string EdgeClass, IReadOnlyList<Vector3> Points);

    /// <summary>
    /// A piece's chart, cached with the piece: the side arrays in <see cref="PeopleArrays"/>' upload layout (so assembly
    /// concatenates pieces and never re-packs: one carrier, review-2 note N7) with z set to +<see cref="EdgeClampCells"/>
    /// cells (no edge exposed yet); the names of its published edges (at most <see cref="MaxEdgesPerAsset"/>, in the
    /// asset's order); and the per-vertex signed distance to each (vertex-major, <c>EdgeNames.Count</c> per vertex), the
    /// side array <see cref="ExposedZ"/> reads at assembly and that is never uploaded.
    /// </summary>
    /// <param name="VertexCount">The piece's vertex count at this level.</param>
    /// <param name="Precision">The format <paramref name="Custom2"/> is packed in.</param>
    /// <param name="Custom2">u, v, z, w per vertex (16 B as floats, 8 B as halves).</param>
    /// <param name="Custom3">r field region, g <see cref="PackSubClassTier"/>, b convexity (<see cref="FlatConvexity"/>
    /// until LookAssembler's post-pass), a seam weight (255 inside a part, 0 where two parts meet).</param>
    /// <param name="Uv">The bind-space x, y on blob- and slab-hosted vertices at the detail levels; empty on LOD0.</param>
    /// <param name="Uv2">The bind-space z and the octahedral bind normal; empty on LOD0.</param>
    /// <param name="Tangent">The grain direction and its sign, xyzw per vertex.</param>
    public sealed record PieceChart(int VertexCount, ChannelPrecision Precision, byte[] Custom2, byte[] Custom3, float[] Uv,
                                    float[] Uv2, float[] Tangent, IReadOnlyList<string> EdgeNames, float[] EdgeDistances);

    /// <summary>N = round(mean circumference / basePeriod), at least 1: the one repeat count of an (asset, part)
    /// (spec 5.12.3, RV4R-25).</summary>
    public static int RepeatCount(double meanCircumference, double basePeriod)
        => throw new NotImplementedException("SurfaceChart.RepeatCount is F2d's (people spec 14.1.3.1); F1c froze its signature");

    /// <summary>
    /// The chart of one meshed piece at one level (<paramref name="cell"/> its cell in tiles): u, v, the tangent, the
    /// per-edge distances, the seam weight, the region indices into the look's <paramref name="table"/>, the sub-class
    /// and tier of <paramref name="shadingClass"/> at <paramref name="tier"/> (0 for an untiered legacy piece, packed
    /// with <see cref="TieredBit"/> clear), and on blobs and slabs the bind channels.
    /// Convexity is left flat here; LookAssembler's post-pass writes it (spec 5.12.4). Pure and thread-count invariant.
    /// </summary>
    public static PieceChart Build(BodyArrays arrays, MeshSide side, IReadOnlyList<ChartPart> parts, IReadOnlyList<EdgeLine> edges,
                                   IReadOnlyList<InkRegion> table, GearGrammar.DetailLevel level, float cell,
                                   string shadingClass, int tier)
        => throw new NotImplementedException("SurfaceChart.Build is F2d's (people spec 14.1.3.1); F1c froze its signature");

    /// <summary>
    /// CUSTOM2.z for one look (D177): per vertex, the signed distance to the nearest edge of <paramref name="chart"/>
    /// whose name is in <paramref name="exposed"/> (Core's coverage algebra decided which), clamped to
    /// +-<see cref="EdgeClampCells"/> x <paramref name="cell"/>, and +4 cells where none is exposed. Signed and clamped,
    /// so it crosses zero inside a triangle on a Surface-Nets cut and the 0.004-wide glint band and an inset border keep
    /// their width along an armhole at LOD0 (T98). A new array: the cached chart is never written.
    /// </summary>
    public static float[] ExposedZ(PieceChart chart, IReadOnlySet<string> exposed, float cell)
        => throw new NotImplementedException("SurfaceChart.ExposedZ is F2d's (people spec 14.1.3.1); F1c froze its signature");

    /// <summary>The octahedral bind normal as one float: two unorm16 halves (D177), bit-cast. The shader unpacks it with
    /// floatBitsToUint.</summary>
    public static float PackOctahedral(Vector3 unitNormal)
        => throw new NotImplementedException("SurfaceChart.PackOctahedral is F2d's (people spec 14.1.3.1); F1c froze its signature");
}
