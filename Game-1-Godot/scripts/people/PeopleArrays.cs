using Game1.Core.Looks;

namespace Game1.Godot;

// Engine-free (PEOPLE_AND_GEAR_BUILD_SPEC 5.12.4, 10.7; review-2 note N7, RV4R2-15): no Godot type, no clock, no RNG;
// linked into both visual test projects by the scripts/people/*.cs wildcard. F1c wrote the carrier (the stub of note N7);
// F2d fills ComputePeopleHash and writes the arrays at assembly, F2e uploads them, F2f prints their hash.

/// <summary>
/// THE CHANNEL CARRIER: one level of one assembled look (or held item), as assembly hands it to upload. Today's arrays
/// (<see cref="Core"/>, whose <see cref="BodyArrays.ComputeHash"/> is UNCHANGED) plus the people-only side arrays of the
/// per-vertex contract (D168, spec 5.12.4) and the look's INK region table (D176).
///
/// WHY A SEPARATE CARRIER. F2d (assembly), F2e (upload, shaders) and F2f (the probe's hash lines) run in parallel and
/// must agree on one type; <see cref="BodyArrays"/> is shared with every enemy and is F2c's file, so it must not grow
/// (fact 181). The side arrays therefore ride beside it, and the enemy bytes, BodyAssets and every legacy
/// <c>[peoplehash]</c> line stay byte-equal: the default lines keep printing <c>Core.ComputeHash()</c> of the legacy
/// assembly (no channels, no finish rewrite on a piece with Tier = 0) through JF and the tracks; F2f's
/// <c>people --channels</c> prints <c>[peoplechan] &lt;name&gt; &lt;ComputePeopleHash:x16&gt;</c>.
///
/// The layouts are the frozen ones of <see cref="SurfaceChart"/> (strides, the CUSTOM3.g bit layout, the region
/// sentinels) and <see cref="InkRegions"/> (the table). Only V, LOD-H, LOD-V and LOD0 carry side arrays; LOD1 and LOD2
/// leave them empty.
/// </summary>
public sealed class PeopleArrays
{
    /// <summary>Today's arrays of this level: positions, normals, colours, CUSTOM0, CUSTOM1, bones, weights, indices.</summary>
    public required BodyArrays Core { get; init; }

    /// <summary>CUSTOM2 as upload bytes: four 32-bit floats per vertex (16 B) on V, LOD-H and LOD-V, four halves (8 B) on
    /// LOD0 (<see cref="SurfaceChart.PrecisionOf"/>): u, v, the signed edge distance z, the border region index w.</summary>
    public byte[] Custom2 { get; init; } = [];

    /// <summary>CUSTOM3, RGBA8, 4 B per vertex: the field region index, the sub-class and tier, the convexity, the seam
    /// weight.</summary>
    public byte[] Custom3 { get; init; } = [];

    /// <summary>UV, 2 floats per vertex on the detail levels: the bind-space position x, y (blob- and slab-hosted
    /// vertices; zero on lofts; D177).</summary>
    public float[] Uv { get; init; } = [];

    /// <summary>UV2, 2 floats per vertex on the detail levels: the bind-space position z and the octahedral bind normal
    /// (<see cref="SurfaceChart.PackOctahedral"/>).</summary>
    public float[] Uv2 { get; init; } = [];

    /// <summary>TANGENT, xyzw per vertex: the grain direction and its sign.</summary>
    public float[] Tangent { get; init; } = [];

    /// <summary>The look's (or item's) INK region table, at most <see cref="InkRegions.MaxRecords"/> records.</summary>
    public IReadOnlyList<InkRegion> Regions { get; init; } = [];

    /// <summary>The level, as a <c>lods</c> mask letter (<see cref="GearGrammar.MaskLetters"/>): "h", "v", "0", "1" or "2".</summary>
    public string Level { get; init; } = "";

    /// <summary>
    /// The people hash of this level (F2d): FNV-1a 64 over, in this fixed order, <c>Core.ComputeHash()</c> (8 bytes,
    /// least significant first), then each side array preceded by its length (4 bytes) - <see cref="Custom2"/>,
    /// <see cref="Custom3"/>, <see cref="Uv"/>, <see cref="Uv2"/>, <see cref="Tangent"/> (floats as their IEEE bits,
    /// least significant byte first) - then the region table as <see cref="InkRegions.Pack"/>'s floats, then
    /// <see cref="Level"/>'s UTF-16 code units. The PeopleCacheKey convention (each array behind its length), so moving a
    /// byte from one array to the next can never hash the same. Equal across processes and across 1 and 8 threads.
    /// </summary>
    public ulong ComputePeopleHash()
    {
        var h = 14695981039346656037UL;
        void Byte(byte b) { h ^= b; h *= 1099511628211UL; }
        void Int(int x) { Byte((byte)x); Byte((byte)(x >> 8)); Byte((byte)(x >> 16)); Byte((byte)(x >> 24)); }
        void Floats(float[] a) { Int(a.Length); foreach (var f in a) Int(BitConverter.SingleToInt32Bits(f)); }
        var core = Core.ComputeHash();
        for (var i = 0; i < 8; i++) Byte((byte)(core >> (8 * i)));
        Int(Custom2.Length);
        foreach (var b in Custom2) Byte(b);
        Int(Custom3.Length);
        foreach (var b in Custom3) Byte(b);
        Floats(Uv);
        Floats(Uv2);
        Floats(Tangent);
        // The table as the shader receives it (InkRegions.Pack: MaxRecords (64, FW1) x 12 floats, unused records zero), behind
        // its length like every side array, so an empty table and a table of zero records hash alike only because they
        // ARE alike on the GPU.
        Floats(InkRegions.Pack(Regions));
        foreach (var c in Level) { Byte((byte)c); Byte((byte)(c >> 8)); }
        return h;
    }
}
