namespace Game1.Core.Looks;

/// <summary>
/// The detail atlas (people spec 5.12.5): the SURFACE twin of visual-rows.json - one closed vocabulary of pattern tiles,
/// generated in Core, uploaded once as a Texture2DArray (PeopleAtlas, F2e), sampled by the people detail shader in
/// part-surface coordinates. Foundation-owned: F1c froze the layer ids and the signatures, F2d writes the generators.
///
/// WHY GENERATED AND NOT AUTHORED. Each texel is a pure function of (layer, x, y) from integer hashes and IEEE-exact
/// operations only (+, -, x, /, sqrt; no MathF.Sin, Pow or Exp), and the mips are made here too, averaging the
/// gradient channels as vectors and keeping their shrinking length as variance (Toksvig) for the shader's specular
/// anti-aliasing. So the bytes are equal on every machine, thread count and process, and a golden hash per layer turns
/// red when one generator constant moves (F2d's done-when). Why textures at all: there is no MSAA or TAA, so
/// high-frequency detail aliases unless it is filtered, and a mip chain is the cheapest filter there is; anything
/// band-limited (stripes, band edges, stitch rows, the line motifs) stays analytic in the shader instead.
///
/// THE TEXEL (frozen): RGBA8. R and G the height gradient in surface-gradient form (signed, 128 = flat, tangent-free,
/// so it works in part space and biplanar); B cavity and height (ring holes, quilting seams, engraving grooves); A a
/// material mask (a rivet head; leather against thread). Uncompressed: VRAM compression would put a platform encoder
/// on the byte path.
///
/// F2d's reading of the texel (the generator side of the contract F2e's shader mirrors):
/// <list type="bullet">
/// <item>B is the HEIGHT h of the surface, 255 the top and 0 the deepest cavity (a mail ring's hole, the floor of a
///   quilting seam, the bottom of an engraved line). A cavity is low B; the shader darkens albedo and ambient by it and
///   raises roughness there, always relative to the layer's own 1x1 mip (R3: the modulation is centred on it, so the
///   albedo mean is preserved by construction).</item>
/// <item>R and G are dh/du and dh/dv (u along the texel x, v along the texel y; v is the grain, along the bone) as the
///   tile SLOPE s, normalised per layer so the steepest texel of the layer reads |s| = 1 (127 from 128). The physical
///   slope the shader perturbs the normal by is <c>contrast x s</c> (the pattern row's contrast), so a T1 mail ring and a
///   faint T3 brushed streak share one encoding and differ only by their row.</item>
/// <item>A is the material mask: 255 on the pattern's own material (a ring's wire, a strand, a carved line's fill),
///   0 on what lies under or between it (a ring's hole, the gap of a weave).</item>
/// </list>
///
/// THE MIPS are box means of mip 0 over each 2^k block, in integers with round-half-up, computed straight from mip 0
/// (never mip from mip), so every mip is the exact rounded mean of the texels it covers and the 1x1 mip IS the layer's
/// mean: R3's centring holds at every level, not only to within a rounding cascade. The R and G channels average as
/// vectors (their bytes are 128 + 127 s), so where slopes cancel the stored gradient shortens; that lost length is the
/// slope variance the filtering removed (Toksvig), turned into roughness through <see cref="SlopeVarianceOf"/> and
/// <see cref="ToksvigRoughness"/>, the one law the shader's fade and the LOD1 bake share.
/// </summary>
public static class DetailAtlas
{
    /// <summary>The atlas generator version: the argument of <see cref="Build"/>, folded into the people cache key
    /// through <see cref="Hash"/> (F2f), so a generator change can never be served a stale cached atlas.</summary>
    public const int Version = 1;
    /// <summary>Each layer is <see cref="Size"/> x <see cref="Size"/> texels at mip 0.</summary>
    public const int Size = 256;
    /// <summary>The most layers the atlas may hold (spec 5.12.5: 24 x 256^2 x 4 B x 4/3 = 8.4 MB of VRAM).</summary>
    public const int MaxLayers = 24;
    /// <summary>A full mip chain of a 256 layer: 256, 128, ..., 1.</summary>
    public const int MipLevels = 9;
    /// <summary>The bytes of one layer with its full chain, mips concatenated from mip 0 (the layout
    /// <c>Image.CreateFromData(w, h, true, Rgba8, bytes)</c> reads): 4 x (4^9 - 1) / 3 = 349,524.</summary>
    public const int BytesPerLayer = 349_524;

    /// <summary>
    /// The layer ids in layer order, CLOSED (spec 5.12.5): every field pattern with <c>atlas: true</c> in
    /// gear-details.json (the four mail patterns, leather grain, the cloth and felt weaves, fur strands, the three
    /// metal finishes, wood grain) and the eight cellular ornament motifs. The <c>atlas</c> flags in the file must agree
    /// with this list (F2a's lint); <c>plain</c>, the quilting patterns, <c>stitch.row</c> and the line motifs
    /// (<c>line</c>, <c>doubleLine</c>, <c>hatch</c>, <c>fan</c>) are analytic and have no layer. 21 of 24 layers: three
    /// spare, so one new cellular pattern is a row and a generator, never a re-layout.
    /// </summary>
    public static readonly IReadOnlyList<string> LayerIds =
    [
        "mail.riveted", "mail.butted", "mail.scale", "mail.lamellar",
        "leather.grain", "cloth.plain", "cloth.twill", "wool.felt", "fur.strand",
        "metal.planished", "metal.ground", "metal.brushed", "wood.grain",
        "pearl", "rope", "runningScroll", "interlace", "meander", "diaper", "foliate", "damask",
    ];

    /// <summary>
    /// Each layer's CELL in texels, (along u, along v), in <see cref="LayerIds"/> order: what ONE period of the pattern
    /// row (<c>patterns.&lt;id&gt;.period</c>, or a motif record's period) spans in the tile along u - a mail ring's
    /// pitch along its row, a weave's thread pair, a planishing dimple, a bead - and the cell's height along v (a staggered
    /// pattern's two rows), so the shader samples <c>u / period x PeriodTexels.U / Size</c>. Every number is a power of
    /// two (R3, FP's probe 2: a period that does not divide 256 shows a tile seam, and only a power of two keeps dividing
    /// the mip's size at every level down to 1). Every generator wraps its cells by the tile, so the tile itself is
    /// seamless whatever a cell's jitter; the strictly periodic layers are also invariant under their own translation
    /// (tested, <c>EveryLayerPeriodDividesEveryMip</c> and <c>StrictLayersRepeatByTheirCell</c>).
    /// </summary>
    public static readonly IReadOnlyList<(int U, int V)> PeriodTexels =
    [
        (32, 32), (32, 32), (32, 32), (16, 128),
        (16, 16), (32, 32), (64, 64), (16, 16), (8, 64),
        (32, 32), (2, 64), (2, 128), (32, 64),
        (32, 32), (16, 32), (32, 32), (32, 32), (32, 32), (32, 32), (32, 32), (64, 64),
    ];

    /// <summary>The layer index of a pattern or motif id, or -1 for an analytic one (or an unknown word).</summary>
    public static int LayerIndex(string id) => GearGrammar.IndexOf(LayerIds, id);

    /// <summary>The byte offset of mip <paramref name="mip"/> inside a layer (mip 0 at 0).</summary>
    public static int MipOffset(int mip)
    {
        if (mip is < 0 or >= MipLevels) throw new ArgumentOutOfRangeException(nameof(mip), mip, "a layer has mips 0-8");
        var off = 0;
        for (var k = 0; k < mip; k++) off += 4 * (Size >> k) * (Size >> k);
        return off;
    }

    /// <summary>
    /// The atlas: one byte array per <see cref="LayerIds"/> entry, each <see cref="BytesPerLayer"/> long (mip 0 first).
    /// Pure and deterministic: a function of <paramref name="version"/> alone (F2d: under 150 ms on a worker, or disk-
    /// cached by its hash). An unknown version throws.
    /// </summary>
    public static byte[][] Build(int version) => Build(version, new ParallelOptions());

    /// <summary>As <see cref="Build(int)"/> on the given parallelism: the layers are independent, so the thread count
    /// changes how fast the atlas is made and never one byte of it (the test builds it on 1 and on 8 threads).</summary>
    public static byte[][] Build(int version, ParallelOptions par)
    {
        if (version != Version)
            throw new ArgumentOutOfRangeException(nameof(version), version, $"the detail atlas generators are version {Version}");
        ArgumentNullException.ThrowIfNull(par);
        var layers = new byte[LayerIds.Count][];
        Parallel.For(0, layers.Length, par, i => layers[i] = BuildLayer(i));
        return layers;
    }

    /// <summary>
    /// The current generators' atlas (<see cref="Version"/>), built ONCE per process on first use and shared (JF; the
    /// reviews of F2e and F2f found three separate builds per process): the people cache key's hash (PeopleLibrary), the
    /// GPU texture (PeopleAtlas, PeopleShaders) and the LOD1/LOD2 tail bake (LookAssembler) all read this one array, so
    /// spec 13.1's "the detail atlas, once" holds and a session pays one build (65-150 ms, F2d's timing) and holds one
    /// copy. The arrays are shared: no reader writes into them. Thread-safe; a failed build is re-thrown to every reader
    /// (each then turns its own path off, loudly, as before).
    /// </summary>
    public static byte[][] Current => CurrentLayers.Value;

    private static readonly Lazy<byte[][]> CurrentLayers = new(() => Build(Version), LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>The atlas hash the people cache key folds in (spec 5.12.9; F2f): FNV-1a 64 over the layers in order,
    /// each preceded by its length, the PeopleCacheKey convention.</summary>
    public static ulong Hash(byte[][] layers)
    {
        ArgumentNullException.ThrowIfNull(layers);
        var h = FnvOffset;
        foreach (var layer in layers)
        {
            ArgumentNullException.ThrowIfNull(layer);
            h = Fnv(h, BitConverter.GetBytes(layer.Length));
            h = Fnv(h, layer);
        }
        return h;
    }

    /// <summary>One layer's own hash (FNV-1a 64 over its bytes): the per-layer golden the tests type, so a moved
    /// generator constant names its layer.</summary>
    public static ulong LayerHash(byte[] layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        return Fnv(FnvOffset, layer);
    }

    private const ulong FnvOffset = 14695981039346656037UL;

    private static ulong Fnv(ulong h, ReadOnlySpan<byte> bytes)
    {
        foreach (var b in bytes)
        {
            h ^= b;
            h *= 1099511628211UL;
        }
        return h;
    }

    // ---- the filtered response: one law for the fade, the mips and the LOD1 bake (RF's review) -----------------
    //
    // WHY THESE THREE MEMBERS. Spec 3.7.2 and 5.12 say every pattern is MEAN-PRESERVING and that "the roughness its mip
    // tail implies is what LOD1 bakes, so the LOD0 -> LOD1 swap at 20 tiles changes nothing visible", but no API member
    // computed that roughness and no task baked it. FP's probe 5 then showed what an unshared law costs: its footprint
    // fade returned the faded ring slopes as an ad-hoc roughness constant and read 10-20 luma brighter than the unfaded
    // mail at range, and from 8 tiles the fade leaves no ring at all, so the mid-range "this is mail" must ride a
    // carrier that survives filtering: the cavity tone and the Toksvig roughness of the filtered pattern. Three users
    // need that one number in parallel - F2e's DetailFragment (the analytic fade and the atlas mip variance, in GLSL),
    // F2d's assembly (the LOD1 and LOD2 bake, in C#) and the details sheet that checks the swap - so the law is written
    // once, here, and F2e's shader mirrors these exact expressions (as it mirrors SurfaceChart's unpacks).

    /// <summary>What a field pattern converges to where its period is under a pixel (the 1x1 mip of an atlas layer, or
    /// the analytic mean): the ambient <paramref name="Occlusion"/> its cavities imply (1 = none) and the
    /// <paramref name="SlopeVariance"/> its averaged normal has lost (Toksvig). Its albedo value modulation is 1 by
    /// construction (the mean-preserving rule), so it has no value field.</summary>
    public readonly record struct TailResponse(float Occlusion, float SlopeVariance);

    /// <summary>
    /// The mean square slope of an ANALYTIC pattern's unit profile (F2e's quilting seams, stitch rows, band edges and
    /// line motifs, drawn at slope amplitude 1 before the row's contrast): a unit-amplitude periodic profile whose slope
    /// swings between -1 and 1 has a mean square slope of 1/2 (the sinusoid's), the figure the analytic fade's removed
    /// energy is measured against. F2e's analytic profiles keep their slope amplitude at 1 so this stays their law.
    /// </summary>
    public const float AnalyticSlopeEnergy = 0.5f;

    /// <summary>
    /// The mean cavity of an ANALYTIC pattern's unit profile: a groove that occupies half its period at half depth on
    /// average darkens the ambient by a quarter of its contrast. So an analytic row's tail occlusion is
    /// <c>1 - contrast x AnalyticCavity</c>: a quilted gambeson (contrast 0.25) keeps 0.94 of its ambient at range.
    /// </summary>
    public const float AnalyticCavity = 0.25f;

    /// <summary>
    /// The tail of one field pattern (F2d): for an atlas layer (<see cref="PatternRow.Atlas"/>), read from its 1x1 mip in
    /// <paramref name="layers"/> - B as the occlusion, the shortened RG gradient through <see cref="SlopeVarianceOf"/>;
    /// for an analytic pattern, from the row's contrast by the analytic mean the shader's fade removes. <c>plain</c> is
    /// (1, 0). F2d's assembly bakes it at LOD1 and LOD2 on a piece with Tier above 0 (CUSTOM0.g through
    /// <see cref="ToksvigRoughness"/>, COLOR.a by min); a legacy piece is never touched, so the legacy bytes hold.
    ///
    /// The numbers, in the texel reading of the class summary: with s the mip-0 tile slope (|s| at most 1) and c the
    /// row's contrast, the physical slope is c s, so the slope energy is c^2 E|s|^2, and the 1x1 mip keeps only the
    /// averaged slope; the averaged length L = |mean s| / sqrt(E|s|^2) (a periodic tile averages to almost 0) gives the
    /// lost fraction <see cref="SlopeVarianceOf"/>(L). The occlusion is <c>1 - c (1 - B1/255)</c>: B1, the 1x1 mip's
    /// height, is the layer's mean height, and a pattern at contrast c deepens its cavities in proportion.
    /// An id that is neither an atlas layer nor analytic, or an atlas row with no layer, throws: a tail is never guessed.
    /// </summary>
    public static TailResponse TailOf(PatternRow row, byte[][] layers)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(layers);
        var c = (float)row.Contrast;
        if (row.Id == "plain" || c == 0f) return new TailResponse(1f, 0f);
        if (!row.Atlas)
        {
            if (LayerIndex(row.Id) >= 0)
                throw new ArgumentException($"pattern {row.Id} has an atlas layer but its row says atlas: false (F2a's lint holds the flags to DetailAtlas.LayerIds)", nameof(row));
            return new TailResponse(1f - c * AnalyticCavity, c * c * AnalyticSlopeEnergy * SlopeVarianceOf(0f));
        }
        var i = LayerIndex(row.Id);
        if (i < 0) throw new ArgumentException($"pattern {row.Id} says atlas: true but the atlas has no such layer", nameof(row));
        if (i >= layers.Length || layers[i] is not { Length: BytesPerLayer } layer)
            throw new ArgumentException($"the atlas handed in has no full layer {i} ({row.Id})", nameof(layers));
        var (energy, _, _) = SlopeEnergy(layer);
        var tail = MipOffset(MipLevels - 1);
        var mx = (layer[tail] - 128) / 127.0;
        var my = (layer[tail + 1] - 128) / 127.0;
        var averaged = energy > 0 ? (float)Math.Min(1.0, Math.Sqrt((mx * mx + my * my) / energy)) : 1f;
        var occlusion = 1f - c * (1f - layer[tail + 2] / 255f);
        return new TailResponse(occlusion, c * c * (float)energy * SlopeVarianceOf(averaged));
    }

    /// <summary>A layer's mip-0 slope energy E|s|^2 and its mean slope, in tile slope units (|s| at most 1).</summary>
    public static (double Energy, double MeanX, double MeanY) SlopeEnergy(byte[] layer)
    {
        ArgumentNullException.ThrowIfNull(layer);
        double e = 0, sx = 0, sy = 0;
        const int n = Size * Size;
        for (var t = 0; t < n; t++)
        {
            var x = (layer[4 * t] - 128) / 127.0;
            var y = (layer[4 * t + 1] - 128) / 127.0;
            e += x * x + y * y;
            sx += x;
            sy += y;
        }
        return (e / n, sx / n, sy / n);
    }

    /// <summary>The slope variance an averaged surface-gradient length implies (Toksvig: a gradient that cancels
    /// under filtering keeps its lost energy as variance). <paramref name="averagedLength"/> is the length of the
    /// filtered RG gradient over its unfiltered length, 0-1. F2d writes the expression; F2e's shader mirrors it.
    ///
    /// THE EXPRESSION: <c>1 - L^2</c>, the FRACTION of the slope energy the filtering removed. Energy splits exactly into
    /// the squared mean and the variance (E|s|^2 = |E s|^2 + Var s), so a footprint whose averaged gradient keeps a
    /// length L of its unfiltered RMS length has lost 1 - L^2 of its energy to variance: 0 for an unfiltered texel, 1
    /// where the slopes cancel completely (a whole tile of rings). Multiply by the unfiltered energy (c^2 E|s|^2) for the
    /// absolute variance <see cref="ToksvigRoughness"/> takes. L outside 0-1 is clamped (a rounding of the bytes).</summary>
    public static float SlopeVarianceOf(float averagedLength)
    {
        var l = Math.Clamp(averagedLength, 0f, 1f);
        return 1f - l * l;
    }

    /// <summary>
    /// THE one Toksvig law (F2d writes it; F2e's DetailFragment mirrors it in GLSL): the perceptual roughness a surface of
    /// <paramref name="roughness"/> shows when <paramref name="slopeVariance"/> of its normal detail has been filtered
    /// away. Every user goes through it: the footprint fade of an analytic term (the faded amplitude's variance), an
    /// atlas sample (its mip's <see cref="SlopeVarianceOf"/>) and the LOD1/LOD2 bake (<see cref="TailOf"/>), so a mail
    /// shell reads the same roughness through the fade, at 20 tiles on LOD0 and on LOD1. Monotone, 0 variance returns
    /// <paramref name="roughness"/> unchanged, and the result never exceeds 1.
    ///
    /// THE EXPRESSION: with alpha = roughness^2 (the GGX width the lit model uses), the filtered width is
    /// <c>sqrt(alpha^2 + variance)</c> - a microfacet distribution of slope variance alpha^2 convolved with the lost
    /// slopes adds the two variances - and the result is its square root back in perceptual roughness:
    /// <c>min(1, sqrt(sqrt(r^4 + variance)))</c>. Two square roots, no Pow, so the C# bake and the GLSL fade agree to the
    /// last bit the GPU keeps. A negative or zero variance, or a NaN, returns the input untouched (nothing was filtered).
    /// </summary>
    public static float ToksvigRoughness(float roughness, float slopeVariance)
    {
        if (!(slopeVariance > 0f)) return roughness;
        var a = roughness * roughness;
        var filtered = MathF.Sqrt(MathF.Sqrt(a * a + slopeVariance));
        return Math.Min(1f, Math.Max(roughness, filtered));
    }

    // =================================================================================================================
    // The generators
    // =================================================================================================================
    //
    // Every generator is (x, y) in texel units, sampled at texel centres, to (h, m): the height in [0, 1] (1 the top,
    // 0 the deepest cavity) and the material mask in [0, 1]. They use doubles and only +, -, x, /, sqrt, Abs, Floor,
    // Min and Max (each correctly rounded or exact in IEEE 754), integer hashes for every per-cell variation, and wrap
    // every cell index by the layer's repeat, so the tile is seamless and a function of the generator constants alone.
    // Each one is drawn to be READ: a ring's hole is a true cavity, a scale's lower edge stands off its neighbour, a
    // weave's top thread dips at its crossing; a sheet of these at eye4 should say what the surface is with no colour
    // at all (the owner's "communicative").

    private delegate (double H, double M) Generator(double x, double y);

    private static readonly Generator[] Generators =
    [
        (x, y) => Mail(x, y, riveted: true),
        (x, y) => Mail(x, y, riveted: false),
        Scale, Lamellar,
        LeatherGrain, (x, y) => Weave(x, y, twill: false), (x, y) => Weave(x, y, twill: true), WoolFelt, FurStrand,
        Planished, (x, y) => Streaks(x, y, 2, 64, 0x9E37u, 0.08), (x, y) => Streaks(x, y, 2, 128, 0x7F4Au, 0.03), WoodGrain,
        Pearl, Rope, RunningScroll, Interlace, Meander, Diaper, Foliate, Damask,
    ];

    private static byte[] BuildLayer(int index)
    {
        var gen = Generators[index];
        const int n = Size;
        var h = new double[n * n];
        var m = new double[n * n];
        for (var y = 0; y < n; y++)
            for (var x = 0; x < n; x++)
            {
                var (hh, mm) = gen(x + 0.5, y + 0.5);
                h[y * n + x] = Clamp01(hh);
                m[y * n + x] = Clamp01(mm);
            }

        // The slope by central differences on the periodic grid, normalised so the layer's steepest texel is |s| = 1.
        var gx = new double[n * n];
        var gy = new double[n * n];
        var max = 0.0;
        for (var y = 0; y < n; y++)
            for (var x = 0; x < n; x++)
            {
                var dx = (h[y * n + ((x + 1) & (n - 1))] - h[y * n + ((x + n - 1) & (n - 1))]) * 0.5;
                var dy = (h[((y + 1) & (n - 1)) * n + x] - h[((y + n - 1) & (n - 1)) * n + x]) * 0.5;
                gx[y * n + x] = dx;
                gy[y * n + x] = dy;
                max = Math.Max(max, Math.Sqrt(dx * dx + dy * dy));
            }
        var inv = max > 0 ? 1.0 / max : 0.0;

        var bytes = new byte[BytesPerLayer];
        for (var t = 0; t < n * n; t++)
        {
            bytes[4 * t] = Signed(gx[t] * inv);
            bytes[4 * t + 1] = Signed(gy[t] * inv);
            bytes[4 * t + 2] = Unsigned(h[t]);
            bytes[4 * t + 3] = Unsigned(m[t]);
        }

        // Every mip straight from mip 0: the exact rounded box mean of the 2^k x 2^k texels it covers.
        for (var k = 1; k < MipLevels; k++)
        {
            var size = n >> k;
            var block = 1 << k;
            var area = block * block;
            var off = MipOffset(k);
            for (var j = 0; j < size; j++)
                for (var i = 0; i < size; i++)
                    for (var c = 0; c < 4; c++)
                    {
                        var sum = 0;
                        for (var yy = j * block; yy < (j + 1) * block; yy++)
                            for (var xx = i * block; xx < (i + 1) * block; xx++)
                                sum += bytes[4 * (yy * n + xx) + c];
                        bytes[off + 4 * (j * size + i) + c] = (byte)((sum + area / 2) / area);
                    }
        }
        return bytes;
    }

    private static byte Signed(double s) => (byte)Math.Clamp(128 + (int)Math.Floor(127.0 * s + 0.5), 1, 255);
    private static byte Unsigned(double v) => (byte)Math.Clamp((int)Math.Floor(255.0 * v + 0.5), 0, 255);
    private static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;

    // ---- shared helpers ---------------------------------------------------------------------------------------------

    /// <summary>A 32-bit integer mix (the lowbias32 finaliser): every per-cell variation is a pure function of the
    /// cell's wrapped index and the layer's own salt, never of a clock or an RNG.</summary>
    private static uint Mix(uint a, uint b, uint salt)
    {
        var x = a * 0x9E3779B1u ^ b * 0x85EBCA77u ^ salt * 0xC2B2AE3Du;
        x ^= x >> 16;
        x *= 0x7FEB352Du;
        x ^= x >> 15;
        x *= 0x846CA68Bu;
        x ^= x >> 16;
        return x;
    }

    /// <summary>A hash as a double in [0, 1), exact (a 32-bit integer over 2^32).</summary>
    private static double U01(uint a, uint b, uint salt) => Mix(a, b, salt) / 4294967296.0;

    /// <summary>An index wrapped into [0, count).</summary>
    private static int Wrap(int i, int count) => ((i % count) + count) % count;

    /// <summary>The signed offset of <paramref name="d"/> from the nearest multiple of <paramref name="period"/>.</summary>
    private static double Periodic(double d, double period) => d - period * Math.Floor(d / period + 0.5);

    /// <summary>A round wire's height across its width: 1 on its axis, 0 at its edge (a circle's profile).</summary>
    private static double Tube(double d, double r)
    {
        if (!(r > 0)) return 0;
        var t = d / r;
        return t >= 1 ? 0 : Math.Sqrt(1 - t * t);
    }

    private static double Smooth(double t)
    {
        t = Clamp01(t);
        return t * t * (3 - 2 * t);
    }

    /// <summary>The distance from (px, py) to the segment (ax, ay)-(bx, by).</summary>
    private static double SegmentDistance(double px, double py, double ax, double ay, double bx, double by)
    {
        double vx = bx - ax, vy = by - ay, wx = px - ax, wy = py - ay;
        var len2 = vx * vx + vy * vy;
        var t = len2 > 0 ? Clamp01((wx * vx + wy * vy) / len2) : 0;
        double dx = wx - t * vx, dy = wy - t * vy;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>Periodic value noise on a lattice of <paramref name="cellsX"/> x <paramref name="cellsY"/> cells over
    /// the tile, smoothstep-interpolated (a polynomial, not a cosine), each lattice value an integer hash.</summary>
    private static double ValueNoise(double x, double y, int cellsX, int cellsY, uint salt)
    {
        var fx = x * cellsX / Size;
        var fy = y * cellsY / Size;
        var ix = (int)Math.Floor(fx);
        var iy = (int)Math.Floor(fy);
        var tx = Smooth(fx - ix);
        var ty = Smooth(fy - iy);
        double V(int i, int j) => U01((uint)Wrap(i, cellsX), (uint)Wrap(j, cellsY), salt);
        var a = V(ix, iy) + (V(ix + 1, iy) - V(ix, iy)) * tx;
        var b = V(ix, iy + 1) + (V(ix + 1, iy + 1) - V(ix, iy + 1)) * tx;
        return a + (b - a) * ty;
    }

    /// <summary>Worley distances F1 and F2 to jittered feature points, one per cell of a periodic
    /// <paramref name="cells"/> x <paramref name="cells"/> grid (cell = Size / cells texels).</summary>
    private static (double F1, double F2) Worley(double x, double y, int cells, double jitter, uint salt)
    {
        var cell = (double)Size / cells;
        var ix = (int)Math.Floor(x / cell);
        var iy = (int)Math.Floor(y / cell);
        double f1 = double.MaxValue, f2 = double.MaxValue;
        for (var j = iy - 1; j <= iy + 1; j++)
            for (var i = ix - 1; i <= ix + 1; i++)
            {
                uint wi = (uint)Wrap(i, cells), wj = (uint)Wrap(j, cells);
                var px = (i + 0.5 + jitter * (U01(wi, wj, salt) - 0.5)) * cell;
                var py = (j + 0.5 + jitter * (U01(wi, wj, salt + 1) - 0.5)) * cell;
                double dx = x - px, dy = y - py;
                var d = Math.Sqrt(dx * dx + dy * dy);
                if (d < f1) { f2 = f1; f1 = d; }
                else if (d < f2) f2 = d;
            }
        return (f1, f2);
    }

    // ---- the field patterns -----------------------------------------------------------------------------------------

    /// <summary>
    /// European 4-in-1 mail: rings in rows 16 texels apart, 32 apart along a row, every other row offset by half, so
    /// each ring passes through four neighbours. Each ring is a round wire (mid radius 11.5, half-width 3.2) whose
    /// height falls to the cavity at the wire's edge (no step, so the hole's rim is a smooth roll, not a cut facet),
    /// tilted with its row (even rows lean up, odd rows down, as the links hang), so at every crossing one ring rides over
    /// the other and the weave reads as linked, not as stacked washers. The ring closes on its right-hand side, along the
    /// row, where no neighbour crosses it, so the closure is always seen: RIVETED (T2+) it carries a flattened rivet head
    /// standing proud of the wire (a bright point on every ring, the riveted read at eye4); BUTTED (T1) it is an open
    /// joint, a cut across the wire. The holes are true cavities (h 0, mask 0): the dark under the mail shows through.
    /// </summary>
    private static (double, double) Mail(double x, double y, bool riveted)
    {
        const double rowStep = 16, colStep = 32, mid = 11.5, half = 3.2;
        var row = (int)Math.Floor(y / rowStep);
        var best = 0.0;
        var mask = 0.0;
        for (var r = row - 2; r <= row + 2; r++)
        {
            var cy = r * rowStep + rowStep / 2;
            var shift = (r & 1) == 0 ? 0 : colStep / 2;
            var col = (int)Math.Floor((x - shift) / colStep);
            for (var c = col - 1; c <= col + 1; c++)
            {
                var cx = c * colStep + colStep / 2 + shift;
                double dx = x - cx, dy = y - cy;
                var d = Math.Sqrt(dx * dx + dy * dy);
                var wire = Tube(Math.Abs(d - mid), half);
                var jx = dx - mid;                                          // offset from the closure at (mid, 0)
                var head = riveted ? Tube(Math.Sqrt(jx * jx * 0.6 + dy * dy), 3.6) : 0;
                if (wire <= 0 && head <= 0) continue;
                var tilt = 0.16 * dy / mid * ((r & 1) == 0 ? -1 : 1);
                var z = wire > 0 ? 0.1 + (0.72 + tilt) * wire : 0;
                if (riveted) z = Math.Max(z, 0.3 + 0.62 * head);
                else if (dx > 0 && Math.Abs(dy) < 1.2 && wire > 0) z = 0.1 + 0.2 * wire;   // the butt joint's cut
                if (z > best) { best = z; mask = Math.Max(wire, head) > 0.2 ? 1 : Math.Max(wire, head) / 0.2; }
            }
        }
        return (best, mask);
    }

    /// <summary>
    /// Scale armour: rounded scales in rows 16 apart (32 across, alternate rows offset by half), each hung from its top so
    /// the row ABOVE overlaps the row below. A scale is domed across its width and stands off toward its lower edge,
    /// which is bevelled and casts a groove on the scale beneath; the grooves under the lower edges are the cavity.
    /// </summary>
    private static (double, double) Scale(double x, double y)
    {
        const double rowStep = 16, colStep = 32, radius = 16, reach = 24;
        var row = (int)Math.Floor(y / rowStep);
        for (var r = row - 2; r <= row + 2; r++)   // upper rows first: the first scale that holds the texel is on top
        {
            var cy = r * rowStep;
            var shift = (r & 1) == 0 ? 0 : colStep / 2;
            var col = (int)Math.Floor((x - shift) / colStep);
            for (var c = col; c <= col + 1; c++)
            {
                var cx = c * colStep + shift;
                var dx = x - cx;
                if (Math.Abs(dx) > radius) continue;
                var bottom = cy + Math.Sqrt(radius * radius - dx * dx);
                if (y > bottom || y < cy - reach) continue;
                var edge = bottom - y;                                   // distance up from the lower edge
                var dome = 1 - 0.3 * (dx / radius) * (dx / radius);
                var stand = (y - (cy - reach)) / (reach + radius);       // rises toward its lower edge
                var bevel = edge < 2.5 ? 0.55 + 0.45 * (edge / 2.5) : 1.0;
                return ((0.35 + 0.5 * stand) * dome * bevel + 0.08, 1.0);
            }
        }
        return (0.05, 0.0);
    }

    /// <summary>
    /// Lamellar: narrow plates 14 texels wide in columns 16 apart and rows 64 tall, each row overlapping the next by six
    /// texels (the upper on top), alternate rows offset by half a plate. Each plate is domed across its width and
    /// bevelled at its foot; the gaps between plates are the cavity, and each plate carries two lacing holes near its
    /// head and foot with the lace cord running across between the plates (mask one half: cord, not plate).
    /// </summary>
    private static (double, double) Lamellar(double x, double y)
    {
        const double colStep = 16, rowStep = 64, halfW = 7, overlap = 6;
        var row = (int)Math.Floor(y / rowStep);
        for (var r = row - 1; r <= row; r++)                         // the upper row covers the overlap
        {
            var top = r * rowStep;
            var foot = top + rowStep + overlap;
            if (y < top || y > foot) continue;
            var shift = (r & 1) == 0 ? 0 : colStep / 2;
            var dx = Periodic(x - shift - colStep / 2, colStep);
            var lace = Math.Abs(y - (top + 10)) < 1.3 || Math.Abs(y - (foot - 10)) < 1.3;
            if (Math.Abs(dx) > halfW) return lace ? (0.62, 0.5) : (0.12, 0.0);
            foreach (var hy in new[] { top + 10, foot - 10 })
                foreach (var hx in new[] { -3.0, 3.0 })
                {
                    double ex = dx - hx, ey = y - hy;
                    if (ex * ex + ey * ey < 1.6 * 1.6) return (0.0, 0.0);
                }
            var dome = Tube(Math.Abs(dx), halfW + 0.5);
            var bevel = foot - y < 3 ? (foot - y) / 3 : 1.0;
            return (0.35 + 0.6 * dome * (0.55 + 0.45 * bevel), 1.0);
        }
        return (0.12, 0.0);
    }

    /// <summary>Leather grain: a cellular crease network (Worley F2 - F1, 16 cells across, so the creases are the cell
    /// borders) with fine pores on a finer grid; full leather, mask 1.</summary>
    private static (double, double) LeatherGrain(double x, double y)
    {
        var (f1, f2) = Worley(x, y, 16, 0.85, 0x3141u);
        var crease = Smooth((f2 - f1) / 4.0);
        var (p1, _) = Worley(x, y, 32, 0.9, 0x2718u);
        var pore = p1 < 1.15 ? 0.35 * (1 - p1 / 1.15) : 0;
        return (0.45 + 0.55 * crease - pore, 1.0);
    }

    /// <summary>
    /// A weave: warp threads along v and weft along u, 16 texels apart, each a round thread 7 texels in half-width. In
    /// a plain weave the top thread alternates every crossing; in a 2/2 twill every two, shifted one per row, so the
    /// floats line up on the diagonal. The top thread arches over its crossing (highest at the centre of its float) and
    /// the one beneath shows only at its sides; the gap between threads is the cavity.
    /// </summary>
    private static (double, double) Weave(double x, double y, bool twill)
    {
        const double step = 16, half = 7;
        var i = (int)Math.Floor(x / step);
        var j = (int)Math.Floor(y / step);
        var dx = x - (i * step + step / 2);
        var dy = y - (j * step + step / 2);
        var warpOnTop = twill ? Wrap(i + j, 4) < 2 : ((i + j) & 1) == 0;
        var warp = Tube(Math.Abs(dx), half);
        var weft = Tube(Math.Abs(dy), half);
        double arch(double along) => 0.8 + 0.2 * Tube(Math.Abs(along), step / 2 + 0.01);
        double z, mask;
        if (warpOnTop)
        {
            z = warp > 0 ? 0.35 + 0.65 * warp * arch(dy) : 0.3 * weft;
            mask = warp > 0 ? 1 : weft;
        }
        else
        {
            z = weft > 0 ? 0.35 + 0.65 * weft * arch(dx) : 0.3 * warp;
            mask = weft > 0 ? 1 : warp;
        }
        return (z, mask);
    }

    /// <summary>Felt: matted fibres, three octaves of periodic value noise (16, 32 and 64 cells), soft and isotropic,
    /// with no structure a weave would have.</summary>
    private static (double, double) WoolFelt(double x, double y)
    {
        var n = 0.5 * ValueNoise(x, y, 16, 16, 0x51u) + 0.3 * ValueNoise(x, y, 32, 32, 0x52u) + 0.2 * ValueNoise(x, y, 64, 64, 0x53u);
        return (0.2 + 0.8 * n, 1.0);
    }

    /// <summary>
    /// Fur: strands along v, one column every 8 texels (jittered by a hash), each strand 64 texels long with its own
    /// phase, tapering from root to tip in width and height; overlapping neighbours, the tallest wins. Between strands
    /// the cavity (mask 0). The grain is v, so the tangent (along the bone) is the strand direction F2e's anisotropy reads.
    /// </summary>
    private static (double, double) FurStrand(double x, double y)
    {
        const double step = 8, length = 64;
        var col = (int)Math.Floor(x / step);
        var best = 0.08;
        var mask = 0.0;
        for (var c = col - 1; c <= col + 1; c++)
        {
            var wc = (uint)Wrap(c, Size / (int)step);
            var cx = c * step + step / 2 + 3.0 * (U01(wc, 0, 0x6Fu) - 0.5);
            var phase = Math.Floor(U01(wc, 1, 0x6Fu) * length);
            var t = (y - phase) / length;
            t -= Math.Floor(t);                                    // 0 at the root, 1 at the tip
            var w = 3.2 * (1 - 0.65 * t);
            var s = Tube(Math.Abs(x - cx), w);
            if (s <= 0) continue;
            var z = 0.25 + 0.7 * s * (1 - 0.35 * t);
            if (z > best) { best = z; mask = 1; }
        }
        return (best, mask);
    }

    /// <summary>Planished metal: overlapping shallow hammer dimples, one per cell of an 8 x 8 grid with jittered centres
    /// and radii 14-18; where dimples meet, the sharp ridges between them catch the light. Full metal, mask 1.</summary>
    private static (double, double) Planished(double x, double y)
    {
        const int cells = 8;
        const double cell = (double)Size / cells;
        var ix = (int)Math.Floor(x / cell);
        var iy = (int)Math.Floor(y / cell);
        var deepest = 0.0;
        for (var j = iy - 1; j <= iy + 1; j++)
            for (var i = ix - 1; i <= ix + 1; i++)
            {
                uint wi = (uint)Wrap(i, cells), wj = (uint)Wrap(j, cells);
                var px = (i + 0.5 + 0.4 * (U01(wi, wj, 0x91u) - 0.5)) * cell;
                var py = (j + 0.5 + 0.4 * (U01(wi, wj, 0x92u) - 0.5)) * cell;
                var radius = 14 + 4 * U01(wi, wj, 0x93u);
                double dx = x - px, dy = y - py;
                var q = (dx * dx + dy * dy) / (radius * radius);
                if (q < 1) deepest = Math.Max(deepest, 1 - q);
            }
        return (1 - 0.55 * deepest, 1.0);
    }

    /// <summary>
    /// Ground and brushed metal: streaks along v (the grain), a value noise <paramref name="widthTexels"/> wide across
    /// and <paramref name="lengthTexels"/> texels long, plus an occasional deeper scratch (a fraction
    /// <paramref name="scratches"/> of the columns). Ground is coarser and scratchier, brushed finer and more even.
    /// </summary>
    private static (double, double) Streaks(double x, double y, int widthTexels, int lengthTexels, uint salt, double scratches)
    {
        var across = Size / widthTexels;
        var n = 0.65 * ValueNoise(x, y, across, Size / lengthTexels, salt)
              + 0.35 * ValueNoise(x, y, across / 2, Math.Max(1, Size / lengthTexels / 2), salt + 7);
        var col = (uint)Wrap((int)Math.Floor(x / widthTexels), across);
        var scratch = U01(col, 0, salt + 13) < scratches ? 0.35 : 0;
        return (Clamp01(0.25 + 0.75 * n - scratch), 1.0);
    }

    /// <summary>
    /// Wood: growth rings as stripes along v, 32 texels apart, warped across u by a slow periodic value noise so they
    /// wander as a plank's grain does; each ring is a gentle earlywood rise and a narrow latewood groove (the cavity),
    /// with a fine fibre streak along the grain.
    /// </summary>
    private static (double, double) WoodGrain(double x, double y)
    {
        const double ring = 32;
        var warp = 14 * (ValueNoise(x, y, 2, 4, 0xA1u) - 0.5) + 5 * (ValueNoise(x, y, 4, 16, 0xA2u) - 0.5);
        var w = (x + warp) / ring;
        var t = w - Math.Floor(w);
        // Earlywood rises slowly across the ring; the latewood is a narrow rounded groove (smoothstep in and out, so the
        // ring line is soft-edged, as a planed board's is); a fine streak noise along the grain is the fibre.
        var late = t < 0.8 ? 0 : 1 - Math.Abs(t - 0.9) / 0.1;
        var z = 0.62 + 0.28 * (t < 0.8 ? t / 0.8 : 1) - 0.5 * Smooth(late);
        var fibre = 0.08 * (ValueNoise(x, y, 128, 8, 0xA3u) - 0.5);
        return (z + fibre, 1.0);
    }

    // ---- the cellular motifs (engraving and inlay: a border motif's band spans one v period) -------------------------
    //
    // A motif is CARVED: the background is the plate's own surface (h 1), the motif's lines are grooves (h falls to
    // 0.25 on a line's axis) and the mask is 1 on the line, so the shader's ink role darkens exactly the carving and
    // the groove's walls catch the light. Raised work (the pearls, the interlace strands) rises from a lowered field
    // instead, as a cast border does.

    private static (double, double) Groove(double d, double width) { var t = Tube(d, width); return (1 - 0.75 * t, t); }

    /// <summary>A beaded border: a pearl every 32 texels along u, raised from the band's sunk field, between two fine
    /// carved lines that bound the band.</summary>
    private static (double, double) Pearl(double x, double y)
    {
        var dx = Periodic(x - 16, 32);
        var dy = y - Math.Floor(y / 32) * 32 - 16;
        var bead = Tube(Math.Sqrt(dx * dx + dy * dy), 10.5);
        var lines = Math.Max(Tube(Math.Abs(dy + 14), 1.4), Tube(Math.Abs(dy - 14), 1.4));
        var z = bead > 0 ? 0.55 + 0.45 * bead : 0.5 - 0.3 * lines;
        return (z, Math.Max(bead > 0 ? 1 : 0, lines));
    }

    /// <summary>A rope border: strands slanting at 45 degrees every 16 texels across a band 24 tall, each a tube that
    /// tapers to a point at the band's edges, with a notch between strands.</summary>
    private static (double, double) Rope(double x, double y)
    {
        var v = y - Math.Floor(y / 32) * 32 - 16;                        // across the band, -16..16
        if (Math.Abs(v) > 12) return (0.4, 0.0);
        var s = Periodic(x + v, 16);                                     // the slant
        var taper = Math.Sqrt(1 - (v / 12.5) * (v / 12.5));
        var strand = Tube(Math.Abs(s), 6.5 * taper + 0.5);
        return (0.3 + 0.7 * strand, strand > 0 ? 1 : 0);
    }

    /// <summary>The running wave: semicircles of radius 8, alternately above and below the band's centre, joined with
    /// vertical tangents every 16 texels, plus a curl tangent inside each (radius 4). Distance to the nearer.</summary>
    private static double WaveDistance(double x, double y, bool mirrored)
    {
        var v = y - Math.Floor(y / 32) * 32 - 16;
        if (mirrored) v = -v;
        var k = (int)Math.Floor(x / 16);
        var best = double.MaxValue;
        for (var kk = k - 1; kk <= k + 1; kk++)
        {
            var cx = kk * 16 + 8.0;
            var up = (kk & 1) == 0;
            double dx = x - cx, dy = v;
            var r = Math.Sqrt(dx * dx + dy * dy);
            // Only the half of the circle on its own side (above for an up arc) belongs to the wave.
            var onSide = up ? dy <= 0 : dy >= 0;
            var arc = onSide ? Math.Abs(r - 8) : Math.Min(Dist(x, v, cx - 8, 0), Dist(x, v, cx + 8, 0));
            var ccy = up ? -4.0 : 4.0;
            var curl = Math.Abs(Dist(x, v, cx, ccy) - 4);
            best = Math.Min(best, Math.Min(arc, curl));
        }
        return best;
    }

    private static double Dist(double ax, double ay, double bx, double by)
    {
        double dx = ax - bx, dy = ay - by;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static (double, double) RunningScroll(double x, double y) => Groove(WaveDistance(x, y, false), 2.2);

    /// <summary>Interlace: the running wave and its mirror, raised from a sunk field, crossing on the band's centre
    /// every 16 texels and alternating over and under (the under strand dips and is cut by a gutter at the crossing),
    /// with a carved line along each strand's edge.</summary>
    private static (double, double) Interlace(double x, double y)
    {
        var a = WaveDistance(x, y, false);
        var b = WaveDistance(x, y, true);
        const double w = 3.0;
        var ta = Tube(a, w);
        var tb = Tube(b, w);
        if (ta <= 0 && tb <= 0) return (0.35, 0.0);
        var k = (int)Math.Floor((x + 8) / 16);                         // the nearest crossing
        var crossX = k * 16.0;
        var v = y - Math.Floor(y / 32) * 32 - 16;
        var nearCross = Dist(x, v, crossX, 0) < 6;
        var aOver = (k & 1) == 0;
        double za = 0.5 + 0.5 * ta, zb = 0.5 + 0.5 * tb;
        if (nearCross)
        {
            if (aOver) zb -= 0.35; else za -= 0.35;
        }
        var top = ta > 0 && (tb <= 0 || za >= zb) ? za : zb;
        var t = top == za ? ta : tb;
        var edge = t < 0.35 ? 0.25 : 0;                                  // the carved outline along the strand's edge
        return (top - edge, 1.0);
    }

    /// <summary>The Greek key: a base line along the band's foot and a squared spiral hook rising from it every 32
    /// texels (segments in the band cell, distance to the nearest), carved.</summary>
    private static (double, double) Meander(double x, double y)
    {
        var lx = x - Math.Floor(x / 32) * 32;
        var ly = y - Math.Floor(y / 32) * 32;
        var best = double.MaxValue;
        foreach (var shift in new[] { -32.0, 0.0, 32.0 })
        {
            var px = lx - shift;
            best = Math.Min(best, SegmentDistance(px, ly, 0, 27, 32, 27));
            best = Math.Min(best, SegmentDistance(px, ly, 24, 27, 24, 6));
            best = Math.Min(best, SegmentDistance(px, ly, 24, 6, 6, 6));
            best = Math.Min(best, SegmentDistance(px, ly, 6, 6, 6, 20));
            best = Math.Min(best, SegmentDistance(px, ly, 6, 20, 16, 20));
            best = Math.Min(best, SegmentDistance(px, ly, 16, 20, 16, 13));
        }
        return Groove(best, 2.0);
    }

    /// <summary>Diaper: a diamond lattice of carved lines on both diagonals, 32 texels apart, with a drilled dot at the
    /// centre of every diamond.</summary>
    private static (double, double) Diaper(double x, double y)
    {
        const double inv = 0.7071067811865476;
        var d1 = Math.Abs(Periodic(x + y, 32)) * inv;
        var d2 = Math.Abs(Periodic(x - y, 32)) * inv;
        var dot = Math.Sqrt(Periodic(x - 16, 32) * Periodic(x - 16, 32) + Periodic(y, 32) * Periodic(y, 32));
        var dot2 = Math.Sqrt(Periodic(x, 32) * Periodic(x, 32) + Periodic(y - 16, 32) * Periodic(y - 16, 32));
        var line = Math.Max(Tube(d1, 1.6), Tube(d2, 1.6));
        var hole = Math.Max(Tube(dot, 2.8), Tube(dot2, 2.8));
        var t = Math.Max(line, hole);
        return (1 - 0.75 * t, t);
    }

    /// <summary>Foliate: a vesica leaf (the lens of two circles of radius 12, centres 8 apart) on the diagonal of each
    /// 32 x 32 cell, alternate cells turned the other way (half-drop in v), carved in outline with a midrib.</summary>
    private static (double, double) Foliate(double x, double y)
    {
        const double inv = 0.7071067811865476;
        var j = (int)Math.Floor(y / 32);
        var shift = (j & 1) == 0 ? 0 : 16;
        var i = (int)Math.Floor((x - shift) / 32);
        var cx = i * 32 + 16 + shift;
        var cy = j * 32 + 16;
        double lx = x - cx, ly = y - cy;
        var flip = ((i + j) & 1) == 0 ? 1 : -1;
        var a = (lx + flip * ly) * inv;                                 // along the leaf
        var b = (lx - flip * ly) * inv;                                 // across it
        var c1 = Dist(a, b, 0, 8) - 12;                                 // inside both circles = inside the lens
        var c2 = Dist(a, b, 0, -8) - 12;
        var lens = Math.Max(c1, c2);                                    // signed: < 0 inside
        var outline = Tube(Math.Abs(lens), 1.6);
        var rib = Math.Abs(a) < 8 ? Tube(Math.Abs(b), 1.0) : 0;
        var stem = a < -8 && a > -14 ? Tube(Math.Abs(b), 1.2) : 0;
        var t = Math.Max(outline, Math.Max(rib, stem));
        var inside = lens < 0 ? 0.15 : 0;                               // the leaf's face is sunk a touch: it reads cut
        return (1 - 0.75 * t - inside, Math.Max(t, lens < 0 ? 0.6 : 0));
    }

    /// <summary>Damask: a four-petalled medallion in a diamond frame, one per 64 x 64 cell, half-dropped in v, the
    /// petals' fill a tone (mask) with a carved outline, as a woven figure on a plain ground.</summary>
    private static (double, double) Damask(double x, double y)
    {
        var i = (int)Math.Floor(x / 64);
        var shift = (i & 1) == 0 ? 0 : 32;
        var j = (int)Math.Floor((y - shift) / 64);
        var lx = x - (i * 64 + 32);
        var ly = y - (j * 64 + 32 + shift);
        var petals = Math.Min(Math.Min(Dist(lx, ly, 12, 0), Dist(lx, ly, -12, 0)), Math.Min(Dist(lx, ly, 0, 12), Dist(lx, ly, 0, -12))) - 9;
        var heart = Dist(lx, ly, 0, 0) - 5;
        var frame = Math.Abs(Math.Abs(lx) + Math.Abs(ly) - 28);
        var fill = petals < 0 || heart < 0;
        var line = Math.Max(Math.Max(Tube(Math.Abs(petals), 1.3), Tube(Math.Abs(heart), 1.1)), Tube(frame, 1.5));
        return (fill ? 0.75 - 0.5 * line : 0.6 - 0.45 * line, fill ? 1 : line);
    }
}
