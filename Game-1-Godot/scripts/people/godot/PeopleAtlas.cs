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
    /// <summary>The atlas texture for generator <paramref name="version"/> (<see cref="DetailAtlas.Version"/>), made
    /// once and then reused for the session. Main thread only (it creates a rendering resource).</summary>
    public static Texture2DArray Build(int version)
        => throw new NotImplementedException("PeopleAtlas.Build is F2e's (people spec 14.1.3.1); F1c froze its signature");

    /// <summary>The atlas layer of a field pattern or motif id, or -1 for an analytic one: Core's table, re-exported so
    /// engine code never keeps a second copy.</summary>
    public static int LayerOf(string patternOrMotif) => DetailAtlas.LayerIndex(patternOrMotif);
}
