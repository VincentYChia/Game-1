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
/// <see cref="MaxEdgesPerAsset"/> of the nine other worn and declared classes, PLUS at most
/// <see cref="MaxCutEdgesPerAsset"/> of a keep-out's own cut (FX-7: its own budget, so an irregular keep-out's dozens of
/// split fragments - Versyn's dorsal spine, Solteria's wing root - never starve the hem, the collar or the cuffs of
/// their own eight, and are themselves finished up to their own, wider budget), cached WITH the piece, never uploaded
/// - taken from the COVERAGE where the edge carries
/// it (<see cref="EdgeLine.Cover"/>, W5: the cut-line evaluator's exact signed distance, so a scalloped hem's trim follows
/// its scallop), else from its polyline; its seam weight; its region indices; and, on
/// blobs and slabs at the detail levels, its bind-space position and normal, so biplanar patterns never swim when a
/// joint bends. Exposure is NOT here (D177): <see cref="ExposedZ"/> picks the nearest exposed edge at assembly, so a
/// helmet swap re-meshes no chest shell (T99).
/// </summary>
public static class SurfaceChart
{
    /// <summary>CUSTOM2's upload format (D168): <c>RGBA_FLOAT</c> on V, LOD-H and LOD-V (half would put ~1 mm of chart
    /// step, 2 px, on your own forearm), <c>RGBA_HALF</c> on LOD0 (drawn from 6 tiles out, where half is ample).</summary>
    public enum ChannelPrecision { Float, Half }

    /// <summary>The most published edges of the nine other worn and declared classes one asset keeps distances to
    /// (spec 5.12.4); a keep-out's own cut (class <c>opening</c>) is bounded separately, by
    /// <see cref="MaxCutEdgesPerAsset"/>.</summary>
    public const int MaxEdgesPerAsset = 8;
    /// <summary>FX-7 (audit S1-009/S1-023): the most CUT edges (class <c>opening</c>) one asset keeps distances to, its
    /// own budget beside <see cref="MaxEdgesPerAsset"/>'s pool of the other nine - so a keep-out whose own rim
    /// <c>AssetField.BoundaryEdges</c> necessarily splits at every convex corner of its irregular shape (a spine, a wing
    /// root) never starves, and is never itself starved by, the hem/collar/cuffs/armholes/leads it shares the asset
    /// with. MEASURED, not guessed (KeepOutCutEdgesTests.NoShippedTemplateDropsAChartEdgeAtT1OrT4 through the real
    /// ShippedArmourBench path): Versyn's dorsal-spine keep-out, shared by every chest weight because it is the RACE's
    /// own K2 keep-out, publishes up to 53 "opening" fragments on one asset (chestplate.heavy's mail.hauberk) - a first
    /// try at 32 (four times the worn pool) still dropped and failed the gate, which is exactly G4's point: the cap is
    /// never asserted from a guess, it is measured against the worst shipped shape and the gate stays red until it
    /// covers it. 64 - eight times the worn pool, comfortable headroom over the measured 53 - while the per-vertex
    /// distance pass it costs is still paid once at build time, never uploaded (the class doc above). The owner's rule
    /// the row answers: "a cut gets a finished edge like any other edge, whatever the chart's cap" - so the cap for a
    /// cut is lifted here, by this one widened budget, rather than merging its fragments into one polyline at
    /// publication.</summary>
    public const int MaxCutEdgesPerAsset = 64;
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
    /// The 4-bit SUB-CLASS of CUSTOM3.g: the SURFACE FAMILY of the vertex's asset or part, its index in this CLOSED
    /// list (RF's review of the Foundation API, API.md section 9 item 10). A family not in it packs as
    /// <see cref="MarkedSubClass"/> and the shader draws it as the miss (D21), so a new family can never silently
    /// borrow another's response.
    ///
    /// WHY THE FAMILY AND NOT THE SHADING CLASS. The finish (roughness, specular, metal) is already per vertex in
    /// CUSTOM0.g/b and CUSTOM1.a, rewritten per (shading class, tier) at assembly (spec 5.12.6), so a shading-class
    /// byte would tell the shader nothing it lacks. What it cannot otherwise know is the material RESPONSE the finish
    /// bytes have no room for: the cloth sheen (RIM, RIM_TINT; "per vertex instead of one per body", 5.12.7), the
    /// clearcoat, the anisotropy along the grain, the convexity response (polished on metal, frayed on cloth) and the
    /// mid-range carrier of a pattern whose rings the footprint fade has removed (FP's probe 5). The five shading
    /// classes merge exactly the surfaces that response separates: cloth, cloth_padded, hide, wood, bamboo and bone are
    /// all <c>matte</c>, while 5.12.7 gives linen sheen 0.25, wool 0.40, the gambeson 0.20 and wood none.
    ///
    /// THE LIST: the eleven surface families of gear-details.json's <c>surfaces</c>, in that file's order (byMaterial's
    /// eight, plus mail, wool and fur, which an asset reaches by its own surface or pattern, never through a material),
    /// then <c>skin</c>, the composed body's own surface. Twelve used, 12-14 spare (a new family is a row here, in
    /// <c>surfaces</c> and in the pbr table, never a re-layout), 15 marked. F2a's lint holds every key of
    /// <c>surfaces</c> and every value of <c>byMaterial</c> to this list, as it holds the atlas flags to
    /// DetailAtlas.LayerIds; F2e keys material-palette.json's <c>pbr</c> rows by these words.
    ///
    /// FW3b: <c>membrane</c> (code 12, the first spare), the energy membrane's surface ROLE (the owner's Solteria answer,
    /// 2026-10-16). A part on the anatomy swatch word <c>membrane</c> (LookAssembler.AnatomyFamilies) reads this family;
    /// its film is drawn on the look's film surface by the membrane material (material-palette.json <c>membranes</c>),
    /// so it needs no <c>surfaces</c> ladder, and its pbr row is the no-response one. Appended, never inserted: every
    /// earlier code keeps its number, so no packed byte of a shipped look moves.
    /// </summary>
    public static readonly IReadOnlyList<string> SubClasses =
        ["metal", "mail", "leather", "cloth", "quilted", "wool", "fur", "wood", "horn", "crystal", "bare", "skin", "membrane"];

    /// <summary>The marked sub-class: a surface family that is not in <see cref="SubClasses"/>, drawn as the miss.</summary>
    public const int MarkedSubClass = 15;

    /// <summary>The sub-class code of a surface family (0-11), or <see cref="MarkedSubClass"/> for any other word.</summary>
    public static int SubClassOf(string surfaceFamily)
    {
        var i = GearGrammar.IndexOf(SubClasses, surfaceFamily);
        return i < 0 ? MarkedSubClass : i;
    }

    /// <summary>CUSTOM3.g bit 6: set on a TIERED piece (a layered or composed piece, <c>LookPiece.Tier</c> 1-4), clear
    /// on an untiered one (every legacy piece, <c>Tier = 0</c>, until AR8 and WE9 retire the legacy paths).</summary>
    public const int TieredBit = 1 << 6;

    /// <summary>
    /// CUSTOM3.g, the frozen bit layout (D168; F1c's tiered flag, then RF's 4-bit family, both spent from D168's three
    /// reserved bits): bits 0-3 the sub-class (0-15); bits 4-5 the tier minus 1 (T1-T4 as 0-3); bit 6
    /// <see cref="TieredBit"/>; bit 7 reserved and zero. <paramref name="tier"/> 0 is an UNTIERED piece and packs as
    /// the sub-class alone (tier bits 0, bit 6 clear); tiers 1-4 pack their tier bits and set bit 6.
    ///
    /// WHY A FLAG AND NOT "TIER 0 PACKS AS T1". Every legacy piece is Tier 0 until AR8, yet legacy looks DO get
    /// channels: the game's LOD0 and LOD-H detail material (F2e), JF's <c>people --channels</c> lines, probe 7's re-run.
    /// The writer (F2d) and the shader reader (F2e) are built in parallel, so they must agree on that byte now. Packing
    /// Tier 0 as T1 would hand every legacy piece T1's tier-driven <c>ink.edge</c> and finish row, a polish the legacy
    /// path never had and that F2d's "legacy assembles byte-equal" rule (no finish rewrite on Tier 0) forbids on the
    /// mesh side; the shader would then disagree with the mesh. With the flag, the shader reads bit 6 clear as "no tier
    /// read here": no tier-driven ink.edge, no tier finish, the piece's own CUSTOM0/CUSTOM1 finish as written. A byte of
    /// all zeros is therefore an untiered metal piece, never a T1 one.
    ///
    /// Out-of-range input throws: a packed byte that wrapped would draw another family's response without a word.
    /// </summary>
    public static byte PackSubClassTier(int subClass, int tier)
    {
        if (subClass is < 0 or > 15) throw new ArgumentOutOfRangeException(nameof(subClass), subClass, "a sub-class is 4 bits");
        if (tier == 0) return (byte)subClass;
        if (tier is < GearGrammar.MinTier or > GearGrammar.MaxTier)
            throw new ArgumentOutOfRangeException(nameof(tier), tier, "a gear tier is 1-4, or 0 for an untiered piece (people spec 3.7.8)");
        return (byte)(subClass | ((tier - 1) << 4) | TieredBit);
    }

    /// <summary>
    /// The inverse of <see cref="PackSubClassTier"/>, for the tests and for the shader's mirror of it (F2e writes the
    /// same three reads in GLSL): the sub-class, and the tier (0 when bit 6 is clear). A byte no packer can make
    /// throws - the reserved bit 7 set, or tier bits on an untiered byte - so a writer that drifted from the layout
    /// is caught at its first round trip instead of drawing a silent wrong finish.
    /// </summary>
    public static (int SubClass, int Tier) UnpackSubClassTier(byte packed)
    {
        if ((packed & 0x80) != 0) throw new ArgumentOutOfRangeException(nameof(packed), packed, "CUSTOM3.g bit 7 is reserved and zero");
        var sub = packed & 0x0F;
        var tierBits = (packed >> 4) & 0x03;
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
    public sealed record EdgeLine(string Name, string EdgeClass, IReadOnlyList<Vector3> Points)
    {
        /// <summary>
        /// W5 (PLAN rev 2 section 2.2, the SurfaceChart row: "its edge distance comes from coverage"): the coverage this
        /// edge bounds, with the cut-line its family's ladder chose. Where set, every vertex on <see cref="CoverEdge.Part"/>
        /// takes its distance from <see cref="CutOutline.SignedDistance"/> in the part's own metric (its charted length and
        /// mean circumference, tiles), so the trim, the glint band and the inset border drawn from CUSTOM2.z follow a
        /// scallop or a notch exactly, where a polyline sampled on the cell grid would draw the straight cell edge; a
        /// vertex on another part keeps the polyline. Init-only beside the frozen positional shape (as
        /// <see cref="PieceChart.WrapU"/>), so no publisher that does not cut changes.
        /// </summary>
        public CoverEdge? Cover { get; init; }
    }

    /// <summary>A coverage edge for the chart (W5): the coverage's canonical cells, the part the edge lies on, and the
    /// cut-line on it (null: the cells' straight edges). The vertex's canonical (s, theta) is its chart position
    /// (<see cref="AxisParam"/>, <see cref="Theta01"/>): the publisher hands cells already carried to the body it meshed.</summary>
    public sealed record CoverEdge(IReadOnlyList<CoverCell> Cells, string Part, CutEdge? Cut);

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
                                    float[] Uv2, float[] Tangent, IReadOnlyList<string> EdgeNames, float[] EdgeDistances)
    {
        /// <summary>
        /// Per vertex, the u length over which its part's chart wraps once round the section (N x basePeriod, or the
        /// mean circumference where the asset has no field period), 0 on an open part (a membrane). F2d's addition
        /// beside the frozen positional shape (init-only, so no construction elsewhere changes): the theta-seam split
        /// at assembly (<see cref="SplitSeam"/>) reads it to know, for a triangle whose u spans more than half of it,
        /// that the span is the wrap and not the surface. Never uploaded.
        /// </summary>
        public float[] WrapU { get; init; } = [];
    }

    /// <summary>The seam band in plan units: a MASS vertex whose two nearest parts' distances differ by less than this
    /// fades its pattern toward the mean (CUSTOM3.a below 255). LOD0's cell (0.0221 plan, fact 120), held fixed at every
    /// level, so a seam fades over the same width on LOD-H and LOD0 and does not pop at the 6-tile swap.</summary>
    public const float SeamBandPlan = 0.0221f;

    /// <summary>cos(15 degrees): on LOD0 a blob's or slab's latitude-longitude chart fades its pattern to the mean where
    /// |local x| (the sine of the latitude about the part's own axis) is above this, within <see cref="PoleFadeDeg"/>
    /// of either pole. Written as its value so no cosine is evaluated at run time.</summary>
    public const float PoleFadeSine = 0.9659258f;

    /// <summary>The convexity that saturates CUSTOM3.b, in plan units^-1 (curvature in PLAN space, so one plate reads one
    /// byte on every race whatever its tiles-per-plan Unit): what <see cref="ConvexityByte"/>'s fixed step reads on a
    /// sphere of radius 0.016 plan (two LOD-H cells). That sphere's true mean-curvature sum is 2 / 0.016 = 125, but the
    /// step (0.008 plan) is half its radius, so the 7-point stencil under-reads it: 2 / R x 0.944 at a point on a
    /// stencil axis (118.03), up to 2 / R x 1.12 between the axes. The saturation is that least reading, rounded down, so
    /// EVERY point of the 0.016 sphere is a full byte (LookAssemblerTests.ConvexitySaturatesInPlanSpaceOnEveryRace).
    /// Anything tighter (a rolled hem, a shell's cut edge, a rivet's rim) is a full fake bevel; a 0.03 dome reads about
    /// 0.56 of it; a limb (2 / 0.25 = 8) reads within nine steps of flat, which is what a fake bevel should do there.</summary>
    public const float ConvexitySaturationPerPlan = 118f;

    /// <summary>
    /// CUSTOM3.b at one MASS vertex (spec 5.12.4): the mean curvature of the piece's own field, by the 7-point Laplacian
    /// at ONE FIXED STEP of <see cref="ConvexityStepPlan"/> plan at every level (6 extra field evaluations), normalised by
    /// the gradient length the same six give - so a pseudo-distance (a blob's superellipsoid field, whose gradient is not
    /// 1) gives the byte an exact distance gives at the same curvature, and LOD-H and LOD0 agree at coincident points
    /// whatever their cells (T98). 128 is flat, above convex. <paramref name="fieldTiles"/> takes and returns tiles (the
    /// people mesh's Field), <paramref name="unit"/> is tiles per plan unit.
    /// </summary>
    public static byte ConvexityByte(Func<Vector3, float> fieldTiles, Vector3 pTiles, float unit)
    {
        ArgumentNullException.ThrowIfNull(fieldTiles);
        var h = ConvexityStepPlan * unit;
        double F(float dx, float dy, float dz) => fieldTiles(pTiles + new Vector3(dx, dy, dz));
        var f0 = F(0, 0, 0);
        double xp = F(h, 0, 0), xm = F(-h, 0, 0), yp = F(0, h, 0), ym = F(0, -h, 0), zp = F(0, 0, h), zm = F(0, 0, -h);
        var lap = (xp + xm + yp + ym + zp + zm - 6 * f0) / ((double)h * h);
        double gx = (xp - xm) / (2.0 * h), gy = (yp - ym) / (2.0 * h), gz = (zp - zm) / (2.0 * h);
        var g = Math.Sqrt(gx * gx + gy * gy + gz * gz);
        if (!(g > 1e-9) || !double.IsFinite(lap)) return FlatConvexity;
        return ConvexityFromCurvature(lap / g, unit);
    }

    /// <summary>
    /// CUSTOM3.b at one DETAIL vertex: the same mean-curvature sum measured on the emitted mesh, as twice the mean over
    /// its one-ring of (n_v - n_u) . (p_v - p_u) / |p_v - p_u|^2 (on a sphere of radius R every term is 1 / R, so a DETAIL
    /// boss and a MASS dome of one radius give one byte). A crease's split normals share a face, so a creased edge reads
    /// flat here: its bevel is geometry (the crease-loop emitter), not this byte.
    /// </summary>
    public static byte DetailConvexityByte(Vector3 p, Vector3 n, IEnumerable<(Vector3 P, Vector3 N)> ring, float unit)
    {
        ArgumentNullException.ThrowIfNull(ring);
        double sum = 0;
        var count = 0;
        foreach (var (q, m) in ring)
        {
            var dp = p - q;
            var l2 = (double)dp.LengthSquared();
            if (!(l2 > 1e-18)) continue;
            sum += (n - m).Dot(dp) / l2;
            count++;
        }
        return count == 0 ? FlatConvexity : ConvexityFromCurvature(2 * sum / count, unit);
    }

    /// <summary>A mean-curvature sum in tiles^-1 as the CUSTOM3.b byte: per plan unit, over
    /// <see cref="ConvexitySaturationPerPlan"/>, clamped to -1..1, mapped round 128. Curvature is an inverse length, so a
    /// sum in tiles^-1 becomes plan units^-1 by MULTIPLYING by the Unit (tiles per plan unit): a sphere of radius r plan
    /// is r x Unit tiles, its sum 2 / (r x Unit) tiles^-1, and x Unit gives back 2 / r. Dividing instead would make the
    /// byte scale as 1 / Unit^2, so the same plate would read a weaker bevel on a larger race.</summary>
    public static byte ConvexityFromCurvature(double perTile, float unit)
    {
        var c = Math.Clamp(perTile * unit / ConvexitySaturationPerPlan, -1.0, 1.0);
        return (byte)Math.Clamp(128 + (int)Math.Floor(127 * c + 0.5), 1, 255);
    }

    /// <summary>Bins along a part's own axis for its length, circumference and tangent estimates (spec 5.12.3): the
    /// centroid of each bin's vertices traces the part's spine, so its polyline length is the part's length and the
    /// mean distance of a bin's vertices from its centroid is the section's radius. Sixteen bins resolve a forearm's
    /// taper and a torso's waist without one bin ever holding a single ring.</summary>
    public const int AxisBins = 16;

    /// <summary>N = round(mean circumference / basePeriod), at least 1: the one repeat count of an (asset, part)
    /// (spec 5.12.3, RV4R-25).</summary>
    public static int RepeatCount(double meanCircumference, double basePeriod)
    {
        if (!(basePeriod > 0) || !(meanCircumference > 0)) return 1;
        return Math.Max(1, (int)Math.Floor(meanCircumference / basePeriod + 0.5));
    }

    /// <summary>The u length one wrap of a part spans: N x basePeriod (so the field pattern meets itself exactly at the
    /// seam), or the mean circumference itself where the asset has no field period (a plain or legacy surface: u is
    /// then the true arc length round the section). 0 for an open part (mean circumference 0).</summary>
    public static double WrapOf(ChartPart part)
    {
        ArgumentNullException.ThrowIfNull(part);
        if (!(part.MeanCircumference > 0)) return 0;
        return part.BasePeriod > 0 ? RepeatCount(part.MeanCircumference, part.BasePeriod) * part.BasePeriod : part.MeanCircumference;
    }

    /// <summary>
    /// The chart of one meshed piece at one level (<paramref name="cell"/> its cell in tiles): u, v, the tangent, the
    /// per-edge distances, the seam weight, the region indices into the look's <paramref name="table"/>, the sub-class
    /// of <paramref name="surfaceFamily"/> (<see cref="SubClassOf"/>) and <paramref name="tier"/> (0 for an untiered
    /// legacy piece, packed with <see cref="TieredBit"/> clear), and on blobs and slabs the bind channels.
    /// The tangent's sign (w) is constant over a part, and is the sign of the part's chart handedness (a mirrored
    /// <c>.L</c> part takes the mirrored sign): a w that flips inside a part draws a seam in every normal-perturbing
    /// pattern, because the binormal flips (FP's probe 1).
    /// Convexity is left flat here; LookAssembler's post-pass writes it (spec 5.12.4). Pure and thread-count invariant.
    /// </summary>
    public static PieceChart Build(BodyArrays arrays, MeshSide side, IReadOnlyList<ChartPart> parts, IReadOnlyList<EdgeLine> edges,
                                   IReadOnlyList<InkRegion> table, GearGrammar.DetailLevel level, float cell,
                                   string surfaceFamily, int tier)
    {
        ArgumentNullException.ThrowIfNull(arrays);
        ArgumentNullException.ThrowIfNull(side);
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentNullException.ThrowIfNull(edges);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(surfaceFamily);
        var precision = PrecisionOf(level)
            ?? throw new ArgumentException($"level {level} carries no people channels (spec 5.12.4: only V, LOD-H, LOD-V and LOD0)", nameof(level));
        var n = arrays.Positions.Length;
        if (side.PartLocal.Count != n || side.VertexPart.Length != n || side.VertexSecond.Length != n
            || side.VertexD1.Length != n || side.VertexD2.Length != n)
            throw new ArgumentException($"the mesh side has {side.PartLocal.Count} part-local coordinates for {n} vertices; it must be the same mesh", nameof(side));
        // FX-7: the two pools AssetField.EdgeLines caps independently, checked independently here too, so a caller that
        // bypasses it (or a future one) is told exactly which pool it overran, never a single blended number that could
        // pass by starving the other. A plain loop, not a LINQ call: this file takes no System.Linq using.
        var cutEdgeCount = 0;
        foreach (var e in edges)
            if (e.EdgeClass == "opening") cutEdgeCount++;
        var wornEdgeCount = edges.Count - cutEdgeCount;
        if (wornEdgeCount > MaxEdgesPerAsset)
            throw new ArgumentException($"{wornEdgeCount} published edges outside a keep-out's cut; an asset keeps distances to at most {MaxEdgesPerAsset} of those (spec 5.12.4, FX-7)", nameof(edges));
        if (cutEdgeCount > MaxCutEdgesPerAsset)
            throw new ArgumentException($"{cutEdgeCount} published cut edges (class 'opening'); an asset keeps distances to at most {MaxCutEdgesPerAsset} of those (spec 5.12.4, FX-7)", nameof(edges));
        if (!(cell > 0f)) throw new ArgumentOutOfRangeException(nameof(cell), cell, "the level's cell is positive (tiles)");
        if (table.Count >= InkRegions.NoRegionByte)
            throw new ArgumentException($"{table.Count} INK records on one piece; a region index is a byte below {InkRegions.NoRegionByte}", nameof(table));

        var byIndex = new Dictionary<int, ChartPart>();
        foreach (var p in parts)
            if (!byIndex.TryAdd(p.PartIndex, p))
                throw new ArgumentException($"part index {p.PartIndex} ({p.PartId}) is charted twice", nameof(parts));

        var bind = CarriesBind(level);
        var lod0 = level == GearGrammar.DetailLevel.Lod0;
        var c2 = new byte[n * Stride * (precision == ChannelPrecision.Float ? 4 : 2)];
        var c3 = new byte[n * Stride];
        var uv = bind ? new float[n * 2] : [];
        var uv2 = bind ? new float[n * 2] : [];
        var tangent = new float[n * Stride];
        var wrap = new float[n];
        var us = new double[n];
        var vs = new double[n];
        var g = PackSubClassTier(SubClassOf(surfaceFamily), tier);
        var farZ = EdgeClampCells * cell;

        // u, v, the wrap, the region indices, the seam weight and the bind channels: each a function of its own vertex.
        for (var v = 0; v < n; v++)
        {
            var pi = side.VertexPart[v];
            if (!byIndex.TryGetValue(pi, out var part))
                throw new ArgumentException($"vertex {v} belongs to part {pi}, which the chart was not given (a chart is never guessed)", nameof(parts));
            var l = side.PartLocal[v];
            var t = AxisParam(l);
            var w = WrapOf(part);
            us[v] = w > 0 ? Theta01(l) * w : OpenU(l) * Math.Max(part.Length, 0);
            vs[v] = t * Math.Max(part.Length, 0);
            wrap[v] = (float)w;

            // The region indices (D176; JF). A vertex names the first record that COVERS it, and failing that the first
            // whose bounds grown by RegionReachCells cells reach it: the index is read through a flat varying, so it must
            // be on every triangle a record's drawing touches, while the drawing itself is cut from the interpolated
            // (u, v) and z (spec 5.12.4). With only covered vertices indexed, a band narrower than a triangle (a seam
            // band, a stitch row, an inset border line) drew only where a provoking vertex happened to fall inside it -
            // a broken strip - and an exact index always wins over a reached one, so two neighbouring regions keep their
            // own vertices. u is tested modulo the record's wrap (InkRegion.Wrap): a record across theta 0 reaches the
            // vertices on both sides of the chart's seam.
            //
            // FW1 (review-2 note N16 item 2): a vertex has ONE field slot, so a full-chart surface record
            // (InkRegions.FieldEverywhere: the mail rings, the quilting, what the layer IS) would shadow every bounded
            // ornament field on its piece if it were taken in table order. A bounded field record wins wherever it reaches
            // (exact, then within reach, as before), and the full-chart record fills only the vertices no bounded field
            // reaches: an ornament field keeps its region and the surface pattern fills the rest, whatever order the
            // emitters wrote them in. With no full-chart record in the table this is the pass JF wrote, record for record.
            var field = (byte)InkRegions.NoRegionByte;
            var border = InkRegions.NoRegionFloat;
            var everywhere = -1;
            for (var pass = 0; pass < 2 && (field == InkRegions.NoRegionByte || border < 0); pass++)
            {
                var grow = pass == 0 ? 0.0 : RegionReachCells * cell;
                for (var r = 0; r < table.Count; r++)
                {
                    var rec = table[r];
                    if (!Reaches(rec, us[v], vs[v], grow)) continue;
                    if (rec.Kind == "field")
                    {
                        if (InkRegions.IsEverywhere(rec)) { if (everywhere < 0) everywhere = r; }
                        else if (field == InkRegions.NoRegionByte) field = (byte)r;
                    }
                    else if (border < 0) border = r;
                }
            }
            if (field == InkRegions.NoRegionByte && everywhere >= 0) field = (byte)everywhere;

            var seam = SeamWeight(side, v);
            if (lod0 && part.BindSpace) seam = Math.Min(seam, PoleWeight(l));

            WriteC2(c2, precision, v, (float)us[v], (float)vs[v], farZ, border);
            c3[v * 4] = field;
            c3[v * 4 + 1] = g;
            c3[v * 4 + 2] = FlatConvexity;
            c3[v * 4 + 3] = BodyMesher.Unorm8(seam);
            if (bind && part.BindSpace)
            {
                var pos = arrays.Positions[v];
                uv[v * 2] = pos.X;
                uv[v * 2 + 1] = pos.Y;
                uv2[v * 2] = pos.Z;
                uv2[v * 2 + 1] = PackOctahedral(arrays.Normals[v]);
            }
        }

        // The grain (the along-bone direction in the surface plane) and its handedness, per part.
        WriteTangents(arrays, side, byIndex, us, wrap, tangent);

        // The signed distance of every vertex to every published edge, vertex-major, cached with the piece. A coverage
        // edge (W5) is compiled once per edge on its part's metric and answers for the vertices on that part.
        var names = new string[edges.Count];
        for (var e = 0; e < edges.Count; e++) names[e] = edges[e].Name;
        var outlines = new CutOutline?[edges.Count];
        for (var e = 0; e < edges.Count; e++)
        {
            if (edges[e].Cover is not { } ce) continue;
            var host = parts.FirstOrDefault(p => string.Equals(p.PartId, ce.Part, StringComparison.Ordinal))
                ?? throw new ArgumentException($"edge '{edges[e].Name}' bounds coverage on '{ce.Part}', which this piece does not chart", nameof(edges));
            if (!(host.Length > 0) || !(host.MeanCircumference > 0))
                throw new ArgumentException($"edge '{edges[e].Name}': part '{ce.Part}' has no length or circumference to measure its coverage in", nameof(edges));
            outlines[e] = CutLines.Compile(ce.Cells, ce.Part, new PartMetric(host.Length, host.MeanCircumference / (2 * Math.PI)), ce.Cut);
        }
        var dist = new float[n * edges.Count];
        for (var v = 0; v < n; v++)
        {
            var onPart = byIndex.GetValueOrDefault(side.VertexPart[v])?.PartId;
            for (var e = 0; e < edges.Count; e++)
                dist[v * edges.Count + e] = outlines[e] is { } o && string.Equals(onPart, o.Part, StringComparison.Ordinal)
                    ? (float)o.SignedDistance(AxisParam(side.PartLocal[v]), Theta01(side.PartLocal[v]) * 360.0)
                    : SignedEdgeDistance(arrays.Positions[v], arrays.Normals[v], edges[e].Points);
        }

        return new PieceChart(n, precision, c2, c3, uv, uv2, tangent, names, dist) { WrapU = wrap };
    }

    /// <summary>How far, in cells of the level, a record's bounds reach for its index (JF): a triangle of the level has
    /// sides of at most about the cell and a diagonal of about 1.4 cells, so every vertex of a triangle that a record's
    /// drawing touches lies within 1.5 cells of its bounds and carries the index.</summary>
    public const double RegionReachCells = 1.5;

    /// <summary>Whether (u, v) lies within <paramref name="grow"/> tiles of <paramref name="rec"/>'s bounds, u tested at
    /// u, u + wrap and u - wrap when the record has a wrap (JF): the vertex test the shader's pd_inside mirrors.</summary>
    public static bool Reaches(InkRegion rec, double u, double v, double grow)
    {
        ArgumentNullException.ThrowIfNull(rec);
        if (v < rec.V0 - grow || v > rec.V1 + grow) return false;
        bool In(double x) => x >= rec.U0 - grow && x <= rec.U1 + grow;
        return In(u) || (rec.Wrap > 0 && (In(u + rec.Wrap) || In(u - rec.Wrap)));
    }

    /// <summary>The part's own axis parameter in [0, 1]: (local x + 1) / 2. A loft's local x is 2s - 1, so this is its
    /// arc fraction s; a blob's, slab's and facet's is its normalised local x, the axis their latitude is measured
    /// from; a membrane's is 2s - 1 along its spars. One expression for every kind, so no kind can be charted by a
    /// different rule.</summary>
    public static double AxisParam(BodyGeometry.PartLocal l) => Math.Clamp((l.L.X + 1.0) * 0.5, 0.0, 1.0);

    /// <summary>The angle round the part's axis as a fraction of a turn, [0, 1): atan2(local z, local y), measured from
    /// the section's N axis (theta 0, spec 3.2) toward B. A loft's local y and z are the section's normalised axes, so
    /// this is the eccentric angle of its ellipse, which spaces a pattern evenly round any section; a blob's and slab's
    /// are its normalised local y and z about its x axis. A mirrored part's negated local z runs it the other way, which
    /// is the handedness the tangent's w carries (rule R1).</summary>
    public static double Theta01(BodyGeometry.PartLocal l)
    {
        double y = l.L.Y, z = l.L.Z;
        if (y == 0 && z == 0) return 0;
        var a = Math.Atan2(z, y) / (2 * Math.PI);
        return a < 0 ? a + 1 : a;
    }

    /// <summary>An open part's u parameter in [0, 1] (a membrane's local y, 2v - 1, across its sheet).</summary>
    private static double OpenU(BodyGeometry.PartLocal l) => Math.Clamp((l.L.Y + 1.0) * 0.5, 0.0, 1.0);

    /// <summary>The seam weight (spec 5.12.3): 1 inside a part, falling to 0 where the vertex's two nearest MASS parts
    /// are equally near (d1 = d2, the boundary of a shell and its shellWith companion, a fillet), over
    /// <see cref="SeamBandPlan"/>. A DETAIL vertex (one part, d1 NaN) and a MASS vertex with no second part are 1.</summary>
    public static float SeamWeight(MeshSide side, int v)
    {
        ArgumentNullException.ThrowIfNull(side);
        if (v >= side.MassVertexCount || side.VertexSecond[v] < 0) return 1f;
        var d1 = side.VertexD1[v];
        var d2 = side.VertexD2[v];
        if (!float.IsFinite(d1) || !float.IsFinite(d2)) return 1f;
        return Math.Clamp(Math.Abs(d2 - d1) / SeamBandPlan, 0f, 1f);
    }

    /// <summary>The pole fade of a blob's or slab's LOD0 chart: 1 below 75 degrees of latitude, falling linearly to 0 at
    /// the pole (the spangenhelm's point, the crown, the end of the hand), where every longitude meets.</summary>
    public static float PoleWeight(BodyGeometry.PartLocal l)
    {
        var s = Math.Abs(l.L.X);
        if (s <= PoleFadeSine) return 1f;
        return Math.Clamp((1f - s) / (1f - PoleFadeSine), 0f, 1f);
    }

    private static void WriteC2(byte[] c2, ChannelPrecision precision, int v, float u, float vv, float z, float w)
    {
        if (precision == ChannelPrecision.Float)
        {
            var o = v * 16;
            BitConverter.TryWriteBytes(c2.AsSpan(o, 4), u);
            BitConverter.TryWriteBytes(c2.AsSpan(o + 4, 4), vv);
            BitConverter.TryWriteBytes(c2.AsSpan(o + 8, 4), z);
            BitConverter.TryWriteBytes(c2.AsSpan(o + 12, 4), w);
        }
        else
        {
            var o = v * 8;
            BitConverter.TryWriteBytes(c2.AsSpan(o, 2), BitConverter.HalfToUInt16Bits((Half)u));
            BitConverter.TryWriteBytes(c2.AsSpan(o + 2, 2), BitConverter.HalfToUInt16Bits((Half)vv));
            BitConverter.TryWriteBytes(c2.AsSpan(o + 4, 2), BitConverter.HalfToUInt16Bits((Half)z));
            BitConverter.TryWriteBytes(c2.AsSpan(o + 6, 2), BitConverter.HalfToUInt16Bits((Half)w));
        }
    }

    /// <summary>CUSTOM2 component <paramref name="c"/> (0 u, 1 v, 2 z, 3 w) of vertex <paramref name="v"/>, read back from
    /// its upload bytes in either precision: the tests' and the assembler's one reader.</summary>
    public static float ReadC2(byte[] c2, ChannelPrecision precision, int v, int c)
    {
        ArgumentNullException.ThrowIfNull(c2);
        return precision == ChannelPrecision.Float
            ? BitConverter.ToSingle(c2, v * 16 + c * 4)
            : (float)BitConverter.UInt16BitsToHalf(BitConverter.ToUInt16(c2, v * 8 + c * 2));
    }

    /// <summary>Writes CUSTOM2 component <paramref name="c"/> of vertex <paramref name="v"/> in either precision.</summary>
    public static void WriteC2(byte[] c2, ChannelPrecision precision, int v, int c, float value)
    {
        ArgumentNullException.ThrowIfNull(c2);
        if (precision == ChannelPrecision.Float) BitConverter.TryWriteBytes(c2.AsSpan(v * 16 + c * 4, 4), value);
        else BitConverter.TryWriteBytes(c2.AsSpan(v * 8 + c * 2, 2), BitConverter.HalfToUInt16Bits((Half)value));
    }

    /// <summary>
    /// The grain and its sign (spec 5.12.3; rule R1). Per part: the vertices are binned along the part's own axis
    /// (<see cref="AxisBins"/>), each bin's centroid traced, and a vertex's grain is the centroid path's direction at its
    /// axis parameter, projected into the plane of its normal (the along-bone direction in the surface: the brushing of
    /// plate, the run of quilting, the frame ANISOTROPY_FLOW needs). Where that projection vanishes (a blob's pole looks
    /// straight down its axis) the grain is the normal crossed with the part's axis turned a quarter, a fixed choice
    /// that never depends on the vertex order. The sign w is ONE per part: the sign of the area-weighted agreement
    /// between cross(N, T) (Godot's binormal for w = +1) and the chart's own u direction over the part's triangles that
    /// do not straddle the theta seam; a mirrored .L part, whose u runs the other way, takes the other sign.
    /// </summary>
    private static void WriteTangents(BodyArrays arrays, MeshSide side, Dictionary<int, ChartPart> parts, double[] us,
                                      float[] wrap, float[] tangent)
    {
        var n = arrays.Positions.Length;
        var axis = AxisTraces(arrays, side, parts.Keys);
        for (var v = 0; v < n; v++)
        {
            var dir = axis[side.VertexPart[v]].DirectionAt(AxisParam(side.PartLocal[v]));
            var nrm = arrays.Normals[v];
            var t = dir - nrm * dir.Dot(nrm);
            if (t.LengthSquared() < 1e-12f)
            {
                var side2 = Math.Abs(nrm.X) < 0.9f ? new Vector3(1, 0, 0) : new Vector3(0, 0, 1);
                t = nrm.Cross(side2);
            }
            t = t.Normalized();
            tangent[v * 4] = t.X;
            tangent[v * 4 + 1] = t.Y;
            tangent[v * 4 + 2] = t.Z;
        }

        var agree = new Dictionary<int, double>();
        void Tri(int a, int b, int c)
        {
            var part = side.VertexPart[a];
            if (side.VertexPart[b] != part || side.VertexPart[c] != part) return;
            var w = wrap[a];
            if (w > 0 && Math.Max(us[a], Math.Max(us[b], us[c])) - Math.Min(us[a], Math.Min(us[b], us[c])) > w * 0.5) return;
            var dpdu = DpDu(arrays.Positions[a], arrays.Positions[b], arrays.Positions[c], us[a], us[b], us[c],
                            AxisParam(side.PartLocal[a]), AxisParam(side.PartLocal[b]), AxisParam(side.PartLocal[c]));
            if (dpdu is not { } du) return;
            var nrm = (arrays.Normals[a] + arrays.Normals[b] + arrays.Normals[c]).Normalized();
            var t = new Vector3(tangent[a * 4], tangent[a * 4 + 1], tangent[a * 4 + 2]);
            var e1 = arrays.Positions[b] - arrays.Positions[a];
            var e2 = arrays.Positions[c] - arrays.Positions[a];
            var area = e1.Cross(e2).Length();
            agree[part] = agree.GetValueOrDefault(part) + Math.Sign(nrm.Cross(t).Dot(du)) * (double)area;
        }
        for (var i = 0; i + 2 < arrays.IndicesCcw.Length; i += 3) Tri(arrays.IndicesCcw[i], arrays.IndicesCcw[i + 1], arrays.IndicesCcw[i + 2]);
        for (var i = 0; i + 2 < arrays.FlameIndicesCcw.Length; i += 3) Tri(arrays.FlameIndicesCcw[i], arrays.FlameIndicesCcw[i + 1], arrays.FlameIndicesCcw[i + 2]);
        for (var v = 0; v < n; v++)
            tangent[v * 4 + 3] = agree.GetValueOrDefault(side.VertexPart[v]) < 0 ? -1f : 1f;
    }

    /// <summary>The chart's dP/du over one triangle (the standard tangent-space solve with v the axis parameter), or
    /// null for a triangle degenerate in the chart.</summary>
    private static Vector3? DpDu(Vector3 p0, Vector3 p1, Vector3 p2, double u0, double u1, double u2, double v0, double v1, double v2)
    {
        double du1 = u1 - u0, du2 = u2 - u0, dv1 = v1 - v0, dv2 = v2 - v0;
        var det = du1 * dv2 - du2 * dv1;
        if (Math.Abs(det) < 1e-12) return null;
        var e1 = p1 - p0;
        var e2 = p2 - p0;
        return (e1 * (float)dv2 - e2 * (float)dv1) * (float)(1.0 / det);
    }

    /// <summary>One part's axis as the polyline of its bins' centroids, with each bin's mean radius about it and the
    /// mean axis parameter of the vertices that fell in it.</summary>
    public sealed class AxisTrace
    {
        internal AxisTrace(Vector3[] centroids, double[] radius, bool[] filled, double[] meanT, int[] count)
        {
            Centroids = centroids;
            Radius = radius;
            Filled = filled;
            MeanT = meanT;
            Count = count;
        }

        /// <summary>The vertices in each bin.</summary>
        public int[] Count { get; }

        /// <summary>
        /// The bins that hold a WHOLE section (JF), in order: every filled bin but the first and the last (they hold the
        /// part's caps, or the half-ring where a Surface-Nets lattice plane grazes an end), and none with fewer than half
        /// the median filled bin's vertices or a radius under three quarters of the median (a ring the lattice cut one
        /// sided, whose centroid sits off the axis). JF's probe of a flat-capped tube at LOD0 found such a bin 0.06
        /// tiles off the axis: the centroid polyline zigzagged and read the tube 45% long, and the cap bins pulled the
        /// circumference 10% short, so LOD0 and LOD-H charted one part at different scales. Fewer than two whole bins
        /// (a small blob, a DETAIL part) keep every filled bin, as before.
        /// </summary>
        public int[] WholeBins()
        {
            var idx = Enumerable.Range(0, AxisBins).Where(b => Filled[b]).ToArray();
            if (idx.Length < 4) return idx;
            var inner = idx[1..^1];
            var counts = inner.Select(b => Count[b]).OrderBy(x => x).ToArray();
            var radii = inner.Select(b => Radius[b]).OrderBy(x => x).ToArray();
            var medN = counts[counts.Length / 2];
            var medR = radii[radii.Length / 2];
            var whole = inner.Where(b => 2 * Count[b] >= medN && 4 * Radius[b] >= 3 * medR).ToArray();
            return whole.Length >= 2 ? whole : idx;
        }

        /// <summary>The centroid of each of the <see cref="AxisBins"/> bins (meaningful where <see cref="Filled"/>).</summary>
        public Vector3[] Centroids { get; }
        /// <summary>The mean distance of each bin's vertices from its centroid.</summary>
        public double[] Radius { get; }
        public bool[] Filled { get; }
        /// <summary>The mean axis parameter of each bin's vertices: where along [0, 1] its centroid really sits.</summary>
        public double[] MeanT { get; }

        /// <summary>The axis length: the centroid polyline's length over the span of axis parameter its first and last
        /// filled bins' centroids actually sit at (their <see cref="MeanT"/>), so a dense Surface-Nets part (centroids
        /// near the bin centres) and a sparse loft (a centroid exactly on each ring) both measure their true length; an
        /// estimate from the bin count alone would read a 13-ring loft 7% long.</summary>
        public double Length
        {
            get
            {
                var idx = WholeBins();
                if (idx.Length < 2) return idx.Length == 1 ? 2 * Radius[idx[0]] : 0;
                double len = 0;
                for (var i = 1; i < idx.Length; i++) len += (Centroids[idx[i]] - Centroids[idx[i - 1]]).Length();
                var span = MeanT[idx[^1]] - MeanT[idx[0]];
                return span > 1e-9 ? len / span : len * AxisBins / (idx[^1] - idx[0]);
            }
        }

        /// <summary>The mean circumference: 2 pi times the mean radius of the whole-section bins (<see cref="WholeBins"/>).</summary>
        public double MeanCircumference
        {
            get
            {
                double sum = 0;
                var count = 0;
                foreach (var b in WholeBins()) { sum += Radius[b]; count++; }
                return count == 0 ? 0 : 2 * Math.PI * sum / count;
            }
        }

        /// <summary>The axis direction at axis parameter <paramref name="t"/> (central difference over the nearest
        /// filled bins), or zero where the part has a single bin.</summary>
        public Vector3 DirectionAt(double t)
        {
            var b = Math.Clamp((int)Math.Floor(t * AxisBins), 0, AxisBins - 1);
            int lo = b, hi = b;
            for (var k = b - 1; k >= 0; k--) if (Filled[k]) { lo = k; break; }
            for (var k = b + 1; k < AxisBins; k++) if (Filled[k]) { hi = k; break; }
            if (lo == hi) return Vector3.Zero;
            var d = Centroids[hi] - Centroids[lo];
            return d.LengthSquared() > 0 ? d.Normalized() : Vector3.Zero;
        }
    }

    /// <summary>The axis trace of every listed part, from the vertices that belong to it (positions in the piece frame).
    /// Sums run in vertex order, so the result is a pure function of the mesh.</summary>
    public static Dictionary<int, AxisTrace> AxisTraces(BodyArrays arrays, MeshSide side, IEnumerable<int> partIndices)
    {
        ArgumentNullException.ThrowIfNull(arrays);
        ArgumentNullException.ThrowIfNull(side);
        var result = new Dictionary<int, AxisTrace>();
        var want = partIndices.ToHashSet();
        var sums = new Dictionary<int, (Vector3[] C, int[] N, double[] T)>();
        foreach (var p in want) sums[p] = (new Vector3[AxisBins], new int[AxisBins], new double[AxisBins]);
        var n = arrays.Positions.Length;
        var bins = new int[n];
        for (var v = 0; v < n; v++)
        {
            var p = side.VertexPart[v];
            if (!sums.TryGetValue(p, out var s)) { bins[v] = -1; continue; }
            var t = AxisParam(side.PartLocal[v]);
            var b = Math.Clamp((int)Math.Floor(t * AxisBins), 0, AxisBins - 1);
            bins[v] = b;
            s.C[b] += arrays.Positions[v];
            s.N[b]++;
            s.T[b] += t;
        }
        var centroids = new Dictionary<int, Vector3[]>();
        foreach (var (p, s) in sums)
        {
            var c = new Vector3[AxisBins];
            for (var b = 0; b < AxisBins; b++) c[b] = s.N[b] > 0 ? s.C[b] / s.N[b] : Vector3.Zero;
            centroids[p] = c;
        }
        var radius = new Dictionary<int, double[]>();
        foreach (var p in want) radius[p] = new double[AxisBins];
        for (var v = 0; v < n; v++)
        {
            if (bins[v] < 0) continue;
            var p = side.VertexPart[v];
            radius[p][bins[v]] += (arrays.Positions[v] - centroids[p][bins[v]]).Length();
        }
        foreach (var (p, s) in sums)
        {
            var filled = new bool[AxisBins];
            var meanT = new double[AxisBins];
            for (var b = 0; b < AxisBins; b++)
            {
                filled[b] = s.N[b] > 0;
                if (!filled[b]) continue;
                radius[p][b] /= s.N[b];
                meanT[b] = s.T[b] / s.N[b];
            }
            result[p] = new AxisTrace(centroids[p], radius[p], filled, meanT, (int[])s.N.Clone());
        }
        return result;
    }

    /// <summary>
    /// The signed distance (tiles) from a vertex to one published edge polyline: positive on the asset's face, negative
    /// past the edge. THE ORIENTATION RULE (the publisher's half, F2b and the armor and held builders): an EDGE polyline
    /// runs with the asset's face on its LEFT seen from outside, i.e. on the side of cross(N, T) for the surface normal
    /// N and the edge direction T. A point beyond either end of an open polyline is measured to that end and keeps the
    /// sign of the side it lies on, so the zero set continues straight past the end instead of folding.
    /// </summary>
    public static float SignedEdgeDistance(Vector3 p, Vector3 normal, IReadOnlyList<Vector3> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count == 0) return float.PositiveInfinity;
        if (points.Count == 1) return (p - points[0]).Length();
        var best = float.PositiveInfinity;
        var sign = 1f;
        for (var i = 0; i + 1 < points.Count; i++)
        {
            var a = points[i];
            var b = points[i + 1];
            var ab = b - a;
            var len2 = ab.LengthSquared();
            var t = len2 > 0 ? Math.Clamp((p - a).Dot(ab) / len2, 0f, 1f) : 0f;
            var q = a + ab * t;
            var d = (p - q).Length();
            if (d >= best) continue;
            best = d;
            var dir = len2 > 0 ? ab / MathF.Sqrt(len2) : Vector3.Zero;
            sign = normal.Cross(dir).Dot(p - q) >= 0 ? 1f : -1f;
        }
        return sign * best;
    }

    /// <summary>
    /// CUSTOM2.z for one look (D177): per vertex, the signed distance to the nearest edge of <paramref name="chart"/>
    /// whose name is in <paramref name="exposed"/> (Core's coverage algebra decided which), clamped to
    /// +-<see cref="EdgeClampCells"/> x <paramref name="cell"/>, and +4 cells where none is exposed. Signed and clamped,
    /// so it crosses zero inside a triangle on a Surface-Nets cut and the 0.004-wide glint band and an inset border keep
    /// their width along an armhole at LOD0 (T98). A new array: the cached chart is never written.
    /// </summary>
    public static float[] ExposedZ(PieceChart chart, IReadOnlySet<string> exposed, float cell)
    {
        ArgumentNullException.ThrowIfNull(chart);
        ArgumentNullException.ThrowIfNull(exposed);
        if (!(cell > 0f)) throw new ArgumentOutOfRangeException(nameof(cell), cell, "the level's cell is positive (tiles)");
        var limit = EdgeClampCells * cell;
        var e = chart.EdgeNames.Count;
        var use = new List<int>();
        for (var i = 0; i < e; i++)
            if (exposed.Contains(chart.EdgeNames[i])) use.Add(i);
        var z = new float[chart.VertexCount];
        for (var v = 0; v < z.Length; v++)
        {
            var best = float.PositiveInfinity;
            var signed = limit;
            foreach (var i in use)
            {
                var d = chart.EdgeDistances[v * e + i];
                if (Math.Abs(d) < best) { best = Math.Abs(d); signed = d; }
            }
            z[v] = Math.Clamp(signed, -limit, limit);
        }
        return z;
    }

    /// <summary>
    /// The theta-seam split (spec 5.12.3), at assembly, engine-free and deterministic: every triangle whose u values span
    /// more than half of their part's wrap (<see cref="PieceChart.WrapU"/>) crosses the seam where theta wraps from a
    /// full turn back to 0, and would interpolate the whole chart backwards across one triangle; each such triangle's
    /// vertices on the low side are replaced by copies whose u is one wrap higher (one copy per vertex, shared by every
    /// triangle that needs it), so every triangle interpolates u inside one turn. Because the repeat count N is one
    /// integer per (asset, part), u + wrap draws exactly the pattern u draws, and the seam is invisible.
    /// The triangle count and order are kept (masks address triangles), only indices change; the copies are appended
    /// after every original vertex, so the original vertices keep their indices. <paramref name="source"/>[o] is the
    /// original vertex of output vertex o. Returns the inputs themselves when no triangle crosses.
    ///
    /// FW5w (request AR2b-1, 2026-10-18): A VERTEX EVERY ONE OF WHOSE CORNERS IS RE-POINTED IS MOVED, NOT COPIED. When
    /// every triangle (solid or flame) that uses a low-side vertex crosses the seam, a copy would leave the original
    /// referenced by nothing: an orphan that draws nothing but is uploaded and counted in every printed vertex number
    /// (AR2b measured one on the bare Planoman base at LOD-H, 9,936 vertices of which 9,935 drawn, so an independent
    /// recount disagreed with the printed count, D187). Such a vertex instead takes the one-wrap-higher u itself, in
    /// place: it keeps its index and every other channel, and the split appends copies only for vertices a kept corner
    /// still reads at their own u. So every output vertex is referenced by a triangle whenever every input vertex was.
    ///
    /// F8 (requests AR2b-1 and FW5-3, 2026-11-15): THE HIGH SIDE IS PUBLISHED, NOT INFERRED FROM <c>Source</c>. A moved
    /// vertex keeps its index (<c>Source[v] == v</c>) and yet carries u one wrap up, so "a seam copy is Source[v] != v"
    /// is no longer the rule for "u may lie in [wrap, 2 wrap]": WE's chart checker (T78) read it that way and went red
    /// on the faceted T3 pommel the first time the move met track b. <c>HighSide</c>[o] is true exactly for the output
    /// vertices the split raised one wrap, copied or moved, and is the one rule every consumer of the split reads.
    /// </summary>
    public static (BodyArrays Arrays, byte[] Custom2, byte[] Custom3, float[] Uv, float[] Uv2, float[] Tangent, float[] WrapU, int[] Source, bool[] HighSide)
        SplitSeam(BodyArrays arrays, ChannelPrecision precision, byte[] custom2, byte[] custom3, float[] uv, float[] uv2,
                  float[] tangent, float[] wrapU)
    {
        ArgumentNullException.ThrowIfNull(arrays);
        var n = arrays.Positions.Length;
        // Pass 1: which corners cross. A corner is RE-POINTED when its triangle spans more than half its part's wrap and
        // the corner's vertex is on the low side; every other corner KEEPS its vertex at its own u.
        bool[] Crossing(int[] idx)
        {
            var re = new bool[idx.Length];
            for (var t = 0; t + 2 < idx.Length; t += 3)
            {
                var w = wrapU[idx[t]];
                if (!(w > 0) || wrapU[idx[t + 1]] != w || wrapU[idx[t + 2]] != w) continue;
                float u0 = ReadC2(custom2, precision, idx[t], 0), u1 = ReadC2(custom2, precision, idx[t + 1], 0), u2 = ReadC2(custom2, precision, idx[t + 2], 0);
                if (Math.Max(u0, Math.Max(u1, u2)) - Math.Min(u0, Math.Min(u1, u2)) <= w * 0.5f) continue;
                for (var k = 0; k < 3; k++)
                    re[t + k] = ReadC2(custom2, precision, idx[t + k], 0) < w * 0.5f;
            }
            return re;
        }
        var reSolid = Crossing(arrays.IndicesCcw);
        var reFlame = Crossing(arrays.FlameIndicesCcw);
        var kept = new bool[n];
        for (var i = 0; i < reSolid.Length; i++) if (!reSolid[i]) kept[arrays.IndicesCcw[i]] = true;
        for (var i = 0; i < reFlame.Length; i++) if (!reFlame[i]) kept[arrays.FlameIndicesCcw[i]] = true;

        // Pass 2: the target of each re-pointed vertex, in first-use order (deterministic): itself, moved, when no kept
        // corner reads it (AR2b-1: a copy would orphan it); else one copy appended after every original vertex.
        var copies = new Dictionary<int, int>();
        var extra = new List<int>();
        var moved = new List<int>();
        int[] Fix(int[] idx, bool[] re)
        {
            var o = (int[])idx.Clone();
            for (var i = 0; i < o.Length; i++)
            {
                if (!re[i]) continue;
                var v = o[i];
                if (!copies.TryGetValue(v, out var c))
                {
                    if (kept[v]) { c = n + extra.Count; extra.Add(v); }
                    else { c = v; moved.Add(v); }
                    copies[v] = c;
                }
                o[i] = c;
            }
            return o;
        }
        var solid = Fix(arrays.IndicesCcw, reSolid);
        var flame = Fix(arrays.FlameIndicesCcw, reFlame);
        if (extra.Count == 0 && moved.Count == 0)
            return (arrays, custom2, custom3, uv, uv2, tangent, wrapU, Enumerable.Range(0, n).ToArray(), new bool[n]);

        var total = n + extra.Count;
        var source = new int[total];
        for (var v = 0; v < n; v++) source[v] = v;
        for (var i = 0; i < extra.Count; i++) source[n + i] = extra[i];
        // The published high side: every appended copy, and every moved original (the two ways u went one wrap up).
        var high = new bool[total];
        for (var i = n; i < total; i++) high[i] = true;
        foreach (var v in moved) high[v] = true;

        T[] Grow<T>(T[] a, int per) where T : struct
        {
            if (a.Length == 0) return a;
            var r = new T[total * per];
            Array.Copy(a, r, n * per);
            for (var i = 0; i < extra.Count; i++) Array.Copy(a, extra[i] * per, r, (n + i) * per, per);
            return r;
        }
        var c2Per = precision == ChannelPrecision.Float ? 16 : 8;
        var c2 = Grow(custom2, c2Per);
        for (var i = 0; i < extra.Count; i++)
            WriteC2(c2, precision, n + i, 0, ReadC2(custom2, precision, extra[i], 0) + wrapU[extra[i]]);
        foreach (var v in moved)
            WriteC2(c2, precision, v, 0, ReadC2(custom2, precision, v, 0) + wrapU[v]);
        var split = new BodyArrays
        {
            Positions = Grow(arrays.Positions, 1),
            Normals = Grow(arrays.Normals, 1),
            Colors = Grow(arrays.Colors, 1),
            Custom0 = Grow(arrays.Custom0, 4),
            Custom1 = Grow(arrays.Custom1, 4),
            Bones = Grow(arrays.Bones, 4),
            Weights = Grow(arrays.Weights, 4),
            IndicesCcw = solid,
            FlameIndicesCcw = flame,
            Version = arrays.Version,
            Stats = arrays.Stats with { Verts = total },
            Rest = arrays.Rest,
        };
        return (split, c2, Grow(custom3, 4), Grow(uv, 2), Grow(uv2, 2), Grow(tangent, 4), Grow(wrapU, 1), source, high);
    }

    /// <summary>The octahedral bind normal as one float (D177): its two octahedral coordinates as unorm15 values a (x)
    /// and b (y), placed by <see cref="PackFinite30"/>. The shader unpacks it in vertex() with floatBitsToUint and the
    /// same three masks, never through an interpolated varying.</summary>
    public static float PackOctahedral(Vector3 unitNormal)
    {
        // The octahedral map: project onto |x| + |y| + |z| = 1, fold the lower half over the diagonals, then quantise
        // each coordinate from [-1, 1] to unorm15. A zero or non-finite normal is a mesher defect, and packs as +z rather
        // than throwing inside an assembly; the round-trip test pins every finite unit normal.
        var x = (double)unitNormal.X;
        var y = (double)unitNormal.Y;
        var z = (double)unitNormal.Z;
        var s = Math.Abs(x) + Math.Abs(y) + Math.Abs(z);
        if (!(s > 0) || !double.IsFinite(s)) { x = 0; y = 0; z = 1; s = 1; }
        x /= s;
        y /= s;
        z /= s;
        if (z < 0)
        {
            var fx = (1 - Math.Abs(y)) * (x >= 0 ? 1 : -1);
            var fy = (1 - Math.Abs(x)) * (y >= 0 ? 1 : -1);
            x = fx;
            y = fy;
        }
        static int Q(double c) => Math.Clamp((int)Math.Floor((c * 0.5 + 0.5) * Unorm15Max + 0.5), 0, Unorm15Max);
        return PackFinite30(Q(x), Q(y));
    }

    /// <summary>The inverse of <see cref="PackOctahedral"/> (through <see cref="UnpackFinite30"/>), for F2d's round-trip
    /// tests and as the C# twin of F2e's GLSL unpack.</summary>
    public static Vector3 UnpackOctahedral(float packed)
    {
        var (a, b) = UnpackFinite30(packed);
        var x = a / (double)Unorm15Max * 2 - 1;
        var y = b / (double)Unorm15Max * 2 - 1;
        var z = 1 - Math.Abs(x) - Math.Abs(y);
        if (z < 0)
        {
            var fx = (1 - Math.Abs(y)) * (x >= 0 ? 1 : -1);
            var fy = (1 - Math.Abs(x)) * (y >= 0 ? 1 : -1);
            x = fx;
            y = fy;
        }
        var len = Math.Sqrt(x * x + y * y + z * z);
        return new Vector3((float)(x / len), (float)(y / len), (float)(z / len));
    }

    /// <summary>The largest unorm15 value <see cref="PackFinite30"/> takes.</summary>
    public const int Unorm15Max = 0x7FFF;

    /// <summary>
    /// Two 15-bit values in ONE FINITE NORMAL float, the frozen bit layout of UV2.y (RF's review, API.md section 9 item
    /// 12): with d = a &lt;&lt; 15 | b (30 bits), float bits 0-22 hold d's bits 0-22, bit 23 is 1, bits 24-29 hold d's
    /// bits 23-28, bit 30 is 0 and bit 31 holds d's bit 29. The exponent field (bits 23-30) is therefore odd and at most
    /// 127: never all ones (no infinity, no NaN) and never zero (no denormal, no zero), whatever a and b are.
    ///
    /// WHY NOT TWO UNORM16 HALVES. Bit-casting two 16-bit halves can form every float class: a NaN whose payload one
    /// driver keeps and another canonicalises, a denormal that a flush-to-zero fetch turns into 0. FP's probe 1 read all
    /// 79 hostile patterns back bit-exact - on one GPU vendor. A normal that silently arrives wrong on another vendor's
    /// card is a pattern that swims at a joint with no notice: the characteristic bug of this codebase (a silent
    /// plausible default). Fifteen bits per octahedral coordinate is an angular step under 0.01 degree, invisible, so
    /// the safe layout costs nothing and needs no boot self-test.
    /// Out-of-range input throws.
    /// </summary>
    public static float PackFinite30(int a, int b)
    {
        if (a is < 0 or > Unorm15Max) throw new ArgumentOutOfRangeException(nameof(a), a, "a unorm15 value is 0-32767");
        if (b is < 0 or > Unorm15Max) throw new ArgumentOutOfRangeException(nameof(b), b, "a unorm15 value is 0-32767");
        var d = ((uint)a << 15) | (uint)b;
        var bits = (d & 0x007F_FFFFu) | 0x0080_0000u | (((d >> 23) & 0x3Fu) << 24) | (((d >> 29) & 1u) << 31);
        return BitConverter.UInt32BitsToSingle(bits);
    }

    /// <summary>The inverse of <see cref="PackFinite30"/>. A float no packer can make (bit 23 clear or bit 30 set)
    /// throws, so a writer that drifted from the layout is caught at its first round trip.</summary>
    public static (int A, int B) UnpackFinite30(float packed)
    {
        var bits = BitConverter.SingleToUInt32Bits(packed);
        if ((bits & 0x0080_0000u) == 0 || (bits & 0x4000_0000u) != 0)
            throw new ArgumentOutOfRangeException(nameof(packed), bits, "not a PackFinite30 float: bit 23 must be 1 and bit 30 0");
        var d = (bits & 0x007F_FFFFu) | (((bits >> 24) & 0x3Fu) << 23) | ((bits >> 31) << 29);
        return ((int)(d >> 15), (int)(d & Unorm15Max));
    }
}
