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
}
