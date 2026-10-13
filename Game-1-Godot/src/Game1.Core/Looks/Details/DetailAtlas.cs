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

    /// <summary>The layer index of a pattern or motif id, or -1 for an analytic one (or an unknown word).</summary>
    public static int LayerIndex(string id) => GearGrammar.IndexOf(LayerIds, id);

    /// <summary>
    /// The atlas: one byte array per <see cref="LayerIds"/> entry, each <see cref="BytesPerLayer"/> long (mip 0 first).
    /// Pure and deterministic: a function of <paramref name="version"/> alone (F2d: under 150 ms on a worker, or disk-
    /// cached by its hash). An unknown version throws.
    /// </summary>
    public static byte[][] Build(int version)
        => throw new NotImplementedException("DetailAtlas.Build is F2d's (people spec 14.1.3.1); F1c froze its signature");

    /// <summary>The atlas hash the people cache key folds in (spec 5.12.9; F2f): FNV-1a 64 over the layers in order,
    /// each preceded by its length, the PeopleCacheKey convention.</summary>
    public static ulong Hash(byte[][] layers)
        => throw new NotImplementedException("DetailAtlas.Hash is F2d's (people spec 14.1.3.1); F1c froze its signature");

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
    /// The tail of one field pattern (F2d): for an atlas layer (<see cref="PatternRow.Atlas"/>), read from its 1x1 mip in
    /// <paramref name="layers"/> - B as the occlusion, the shortened RG gradient through <see cref="SlopeVarianceOf"/>;
    /// for an analytic pattern, from the row's contrast by the analytic mean the shader's fade removes. <c>plain</c> is
    /// (1, 0). F2d's assembly bakes it at LOD1 and LOD2 on a piece with Tier above 0 (CUSTOM0.g through
    /// <see cref="ToksvigRoughness"/>, COLOR.a by min); a legacy piece is never touched, so the legacy bytes hold.
    /// </summary>
    public static TailResponse TailOf(PatternRow row, byte[][] layers)
        => throw new NotImplementedException("DetailAtlas.TailOf is F2d's (people spec 14.1.3.1); RF froze its signature");

    /// <summary>The slope variance an averaged surface-gradient length implies (Toksvig: a gradient that cancels
    /// under filtering keeps its lost energy as variance). <paramref name="averagedLength"/> is the length of the
    /// filtered RG gradient over its unfiltered length, 0-1. F2d writes the expression; F2e's shader mirrors it.</summary>
    public static float SlopeVarianceOf(float averagedLength)
        => throw new NotImplementedException("DetailAtlas.SlopeVarianceOf is F2d's (people spec 14.1.3.1); RF froze its signature");

    /// <summary>
    /// THE one Toksvig law (F2d writes it; F2e's DetailFragment mirrors it in GLSL): the perceptual roughness a surface of
    /// <paramref name="roughness"/> shows when <paramref name="slopeVariance"/> of its normal detail has been filtered
    /// away. Every user goes through it: the footprint fade of an analytic term (the faded amplitude's variance), an
    /// atlas sample (its mip's <see cref="SlopeVarianceOf"/>) and the LOD1/LOD2 bake (<see cref="TailOf"/>), so a mail
    /// shell reads the same roughness through the fade, at 20 tiles on LOD0 and on LOD1. Monotone, 0 variance returns
    /// <paramref name="roughness"/> unchanged, and the result never exceeds 1.
    /// </summary>
    public static float ToksvigRoughness(float roughness, float slopeVariance)
        => throw new NotImplementedException("DetailAtlas.ToksvigRoughness is F2d's (people spec 14.1.3.1); RF froze its signature");
}
