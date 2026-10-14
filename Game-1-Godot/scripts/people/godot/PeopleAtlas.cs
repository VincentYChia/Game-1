using Game1.Core.Looks;
using Godot;

namespace Game1.Godot;

// Engine-bound (PEOPLE_AND_GEAR_BUILD_SPEC 5.12.5, 5.12.7): Image and Texture2DArray are engine resources, so this file
// lives in scripts/people/godot/ and is linked into no test project. The bytes are Core's (DetailAtlas, F2d) and are
// tested there; this file only hands them to the GPU. F1c froze the signature; F2e fills it (spec 14.1.3.1).

/// <summary>
/// The detail atlas on the GPU (spec 5.12.5): a <see cref="Texture2DArray"/> built ONCE from
/// <see cref="DetailAtlas.Build"/>'s bytes - one <see cref="Image"/> per layer through
/// <c>Image.CreateFromData(256, 256, true, Image.Format.Rgba8, bytes)</c> with Core's own mip chain, then
/// <c>Texture2DArray.CreateFromImages</c> - uncompressed (VRAM compression would put a platform encoder on the byte
/// path), sampled with the anisotropic mipmap filter (FP's probe 2 checks mip 0 reads back equal on 4.4.1; its fallback
/// is analytic patterns only, which RF writes into F1c's API.md if the probe fails).
///
/// Layer i is <see cref="DetailAtlas.LayerIds"/>[i]: the shader's pattern codes map to layers through
/// <see cref="DetailAtlas.LayerIndex"/>, one table on both sides. Built on the main thread at configure time, beside
/// the people shader variants (PeopleShaders, F2e); the bytes may be made on a worker or read from the disk cache by
/// their hash first.
/// </summary>
public static class PeopleAtlas
{
    private static readonly object Gate = new();
    private static readonly Dictionary<int, Texture2DArray> Made = new();

    /// <summary>The atlas texture for generator <paramref name="version"/> (<see cref="DetailAtlas.Version"/>), made
    /// once and then reused for the session. Main thread only (it creates a rendering resource).</summary>
    public static Texture2DArray Build(int version)
    {
        lock (Gate)
        {
            if (Made.TryGetValue(version, out var done)) return done;
            // The current version's bytes are the process's one copy (DetailAtlas.Current; JF), so the texture, the cache
            // key and the tail bake never build the atlas twice; any other version is built here (and throws: the
            // generators are one version).
            var tex = FromLayers(version == DetailAtlas.Version ? DetailAtlas.Current : DetailAtlas.Build(version));
            Made[version] = tex;
            return tex;
        }
    }

    /// <summary>
    /// A Texture2DArray from layers in Core's byte layout (spec 5.12.5): each layer <see cref="DetailAtlas.Size"/> square,
    /// RGBA8, its full mip chain concatenated from mip 0 (<see cref="DetailAtlas.BytesPerLayer"/> bytes), handed to
    /// <c>Image.CreateFromData(w, h, true, Rgba8, bytes)</c> so Godot keeps Core's mips (FP's probe 2: the whole chain read
    /// back byte-equal; nothing regenerated) and uploaded UNCOMPRESSED (VRAM compression would put a platform encoder on
    /// the byte path). A layer of the wrong length, or a failed upload, throws naming it: a short atlas would sample
    /// garbage at some mip with no notice. Main thread.
    /// </summary>
    public static Texture2DArray FromLayers(byte[][] layers)
    {
        ArgumentNullException.ThrowIfNull(layers);
        if (layers.Length == 0 || layers.Length > DetailAtlas.MaxLayers)
            throw new ArgumentException($"an atlas has 1-{DetailAtlas.MaxLayers} layers, not {layers.Length}", nameof(layers));
        var images = new global::Godot.Collections.Array<Image>();
        for (var i = 0; i < layers.Length; i++)
        {
            if (layers[i] is null || layers[i].Length != DetailAtlas.BytesPerLayer)
                throw new ArgumentException($"atlas layer {i} is {layers[i]?.Length ?? 0} bytes, not {DetailAtlas.BytesPerLayer} (256^2 RGBA8 with its full mip chain)", nameof(layers));
            images.Add(Image.CreateFromData(DetailAtlas.Size, DetailAtlas.Size, true, Image.Format.Rgba8, layers[i]));
        }
        var tex = new Texture2DArray();
        var err = tex.CreateFromImages(images);
        if (err != Error.Ok) throw new InvalidOperationException($"Texture2DArray.CreateFromImages failed: {err}");
        return tex;
    }

    /// <summary>The atlas layer of a field pattern or motif id, or -1 for an analytic one: Core's table, re-exported so
    /// engine code never keeps a second copy.</summary>
    public static int LayerOf(string patternOrMotif) => DetailAtlas.LayerIndex(patternOrMotif);
}
