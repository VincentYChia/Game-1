using Godot;

namespace Game1.Godot;

// Engine-bound (spec 10, wave 2): ArrayMesh and Skin are engine resources, so this file is NOT linked into
// either test project. The engine-free half of a body (recipe, arrays, rig) is wave 1's; this file only turns
// it into resources.

/// <summary>
/// One species' built body, shared by every instance of it (spec 7.0, D1). <see cref="Lods"/> holds 3 meshes
/// (surface 0 solid, surface 1 Flame when the species has Flame parts, D37); <see cref="Skin"/> is one Skin
/// shared by all three, whose joint sets are identical (8: "the Skin is shared by all three LOD meshes").
/// </summary>
public sealed class BodyAsset
{
    public required BodyRecipe Recipe;
    /// <summary>Holds the LOD0 build's BodyRestGeometry (5.1): APEX, topple pivots, WhipOver clearance,
    /// support samples.</summary>
    public required BodyRig Rig;
    /// <summary>LOD0, LOD1, LOD2. The MISS asset has no LODs of its own, so all three slots hold its one mesh
    /// (3.8's BodyMissMesh), and a LOD switch on a MISS body is a no-op swap.</summary>
    public required ArrayMesh[] Lods;
    public required Skin Skin;
    /// <summary>One per LOD, with BuildMs filled by BodyLibrary (wave-1 API decision 13: the engine-free
    /// mesher reads no clock).</summary>
    public required BodyMeshStats[] Stats;
    /// <summary>
    /// The config the rig was built with and every instance's BodyPoseSolver runs on (the solver's constructor
    /// takes one and rejects null). Not in 7.0's block: CreatureBody (W2c) needs it and cannot reach the
    /// library's private state. For a MISS asset built with no config loaded (D20) it is the stand-in
    /// BodyLibrary constructs, never null.
    /// </summary>
    public required BodyConfig Config;
}

/// <summary>
/// The BodyArrays → engine-resource conversions (spec 3.8, 7.0). Public because BodyLab (9.2, 11: the
/// mesher-only wolf_grey shadow) turns arrays into a mesh without going through the library cache.
/// </summary>
public static class BodyAssets
{
    // 3.8's vertex layout: CUSTOM0 = (emit, rough, spec, back) and CUSTOM1 = (thin, sway, pieceHash, metal),
    // both four unsigned bytes per vertex that the shader reads as 0..1 (fact 18 verified FormatCustom0Shift /
    // FormatCustom1Shift and ArrayCustomFormat.Rgba8Unorm in GodotSharp 4.4.1). Rgba8Unorm is the enum's value 0
    // (read from the 4.4.1 assembly: Rgba8Unorm = 0, shifts 13 and 16), so this expression is 0 and a surface
    // with no custom bits reads the same format. It is spelled out anyway so the one place that fixes the format
    // names 3.8's format rather than leaning on an enum default: a byte array under any other custom format
    // (the float formats) is read as floats and rejected for its length.
    // No compression flag: FlagCompressAttributes packs positions into RGBA16 against the surface AABB, and the
    // mesh positions are the rest pose every socket and the rig's pivots were measured on (5.1, 6.1).
    private static readonly Mesh.ArrayFormat CustomFormats =
        (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.Rgba8Unorm << (int)Mesh.ArrayFormat.FormatCustom0Shift)
        | (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.Rgba8Unorm << (int)Mesh.ArrayFormat.FormatCustom1Shift);

    /// <summary>
    /// The one winding reversal (3.8: the mesher emits CCW-outward, Godot's front faces are clockwise, and this
    /// is the only reversal site), CUSTOM0 / CUSTOM1 as Mesh.ArrayCustomFormat.Rgba8Unorm, surface 0 from
    /// IndicesCcw with <see cref="BodyShaders.Solid"/> (<see cref="BodyShaders.Miss"/> when
    /// <paramref name="miss"/>), and surface 1 from FlameIndicesCcw with <see cref="BodyShaders.Flame"/>, added
    /// only when that array is non-empty (D37).
    /// <para>
    /// Each surface carries only the vertices its own triangles use. BodyArrays holds one vertex set indexed
    /// by both index arrays, but a Godot surface owns its vertex buffer, and Godot skins every vertex of a
    /// surface on every instance (D28's per-instance skin buffer): handing both surfaces the full set would
    /// skin and store the solid vertices twice on every Flame body. Flame parts are DETAIL (3.1), so the two
    /// sets are disjoint and nothing is duplicated. The kept vertices stay in the mesher's order, so a body
    /// whose surface uses every vertex (every body without Flame) passes the arrays through uncopied.
    /// </para>
    /// Throws ArgumentException when the arrays break 3.8's layout (lengths, index range, a solid surface with
    /// no triangles, a layout Version this code does not know): an ArrayMesh built from them would be a
    /// half-empty surface and an engine error line, not a body. BodyLibrary turns the throw into the MISS asset.
    /// </summary>
    public static ArrayMesh ToArrayMesh(BodyArrays arrays, bool miss = false)
    {
        ArgumentNullException.ThrowIfNull(arrays);
        Validate(arrays);
        var mesh = new ArrayMesh();
        AddSurface(mesh, arrays, arrays.IndicesCcw);
        mesh.SurfaceSetMaterial(0, miss ? BodyShaders.Miss : BodyShaders.Solid);
        if (arrays.FlameIndicesCcw.Length > 0)
        {
            AddSurface(mesh, arrays, arrays.FlameIndicesCcw);
            mesh.SurfaceSetMaterial(1, BodyShaders.Flame);
        }
        return mesh;
    }

    /// <summary>One bind per rig joint in joint order, <c>Skin.AddBind(j, rig.Binds[j])</c> (5.1: bind =
    /// Identity.Translated(-pivot)); shared by the species' three LOD meshes.</summary>
    public static Skin ToSkin(BodyRig rig)
    {
        ArgumentNullException.ThrowIfNull(rig);
        // Binds by bone INDEX, not by name: joint j of the rig is bone j of the body's Skeleton3D (5.1, API
        // decision 6's joint order), and every LOD's skin indices already name joints by that same index, so an
        // index bind is the one mapping all three meshes and the skeleton share. A named bind would add a second
        // key (the joint id) that could disagree with the first.
        var skin = new Skin();
        for (var j = 0; j < rig.JointCount; j++) skin.AddBind(j, rig.Binds[j]);
        return skin;
    }

    private static void AddSurface(ArrayMesh mesh, BodyArrays a, int[] ccw)
    {
        var (keep, cw) = ReverseWinding(ccw, a.Positions.Length);
        var identity = keep.Length == a.Positions.Length;
        var arrays = new global::Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = identity ? a.Positions : Gather(a.Positions, keep);
        arrays[(int)Mesh.ArrayType.Normal] = identity ? a.Normals : Gather(a.Normals, keep);
        arrays[(int)Mesh.ArrayType.Color] = identity ? a.Colors : Gather(a.Colors, keep);
        arrays[(int)Mesh.ArrayType.Custom0] = identity ? a.Custom0 : Gather4(a.Custom0, keep);
        arrays[(int)Mesh.ArrayType.Custom1] = identity ? a.Custom1 : Gather4(a.Custom1, keep);
        arrays[(int)Mesh.ArrayType.Bones] = identity ? a.Bones : Gather4(a.Bones, keep);
        arrays[(int)Mesh.ArrayType.Weights] = identity ? a.Weights : Gather4(a.Weights, keep);
        arrays[(int)Mesh.ArrayType.Index] = cw;
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, null, CustomFormats);
    }

    /// <summary>
    /// THE winding reversal (3.8, P8): the mesher's triangles are CCW seen from outside, Godot's front faces
    /// are clockwise (GodotSharp's ArrayMesh docs), so each (a, b, c) becomes (a, c, b). The same pass keeps
    /// only the vertices <paramref name="ccw"/> references, renumbered in ascending original order.
    /// <c>Keep[k]</c> is the original index of new vertex k; <c>Cw</c> indexes the kept set. Engine-free and
    /// allocation-bounded, so it is the part of the conversion that can be reasoned about (and was checked) in
    /// isolation; <see cref="Validate"/> has already range-checked every index.
    /// </summary>
    private static (int[] Keep, int[] Cw) ReverseWinding(int[] ccw, int vertexCount)
    {
        var remap = new int[vertexCount];
        foreach (var i in ccw) remap[i] = 1;
        var count = 0;
        for (var v = 0; v < vertexCount; v++) if (remap[v] != 0) count++;
        var keep = new int[count];
        var k = 0;
        for (var v = 0; v < vertexCount; v++)
        {
            if (remap[v] == 0) { remap[v] = -1; continue; }
            remap[v] = k;
            keep[k++] = v;
        }
        var cw = new int[ccw.Length];
        for (var t = 0; t < ccw.Length; t += 3)
        {
            cw[t] = remap[ccw[t]];
            cw[t + 1] = remap[ccw[t + 2]];
            cw[t + 2] = remap[ccw[t + 1]];
        }
        return (keep, cw);
    }

    private static T[] Gather<T>(T[] src, int[] keep)
    {
        var dst = new T[keep.Length];
        for (var k = 0; k < keep.Length; k++) dst[k] = src[keep[k]];
        return dst;
    }

    // Four values per vertex (CUSTOM0/1 bytes, bone indices, weights: 3.8's "4/vertex" channels).
    private static T[] Gather4<T>(T[] src, int[] keep)
    {
        var dst = new T[keep.Length * 4];
        for (var k = 0; k < keep.Length; k++) Array.Copy(src, keep[k] * 4, dst, k * 4, 4);
        return dst;
    }

    private static void Validate(BodyArrays a)
    {
        // 3.8's layout is Version 1 (API decision 20: Version changes only when an array's meaning changes),
        // and this conversion reads exactly that meaning: a different stamp is a layout this code has never
        // seen, and reading it as Version 1 would be a plausible-looking wrong mesh.
        if (a.Version != BodyMesher.LayoutVersion)
            throw new ArgumentException($"BodyArrays layout version {a.Version}, this conversion reads {BodyMesher.LayoutVersion} (spec 3.8)", nameof(a));
        var n = a.Positions.Length;
        if (n == 0) throw new ArgumentException("BodyArrays has no vertices", nameof(a));
        Expect(a.Normals.Length, n, "Normals");
        Expect(a.Colors.Length, n, "Colors");
        Expect(a.Custom0.Length, 4 * n, "Custom0");
        Expect(a.Custom1.Length, 4 * n, "Custom1");
        Expect(a.Bones.Length, 4 * n, "Bones");
        Expect(a.Weights.Length, 4 * n, "Weights");
        // Surface 0 must exist with triangles: every body has a solid surface (a Flame part is DETAIL riding
        // a MASS body, 3.1), CreatureBody's dither swap addresses surface 0 by index (D29), and Godot refuses an
        // empty index array.
        if (a.IndicesCcw.Length == 0) throw new ArgumentException("BodyArrays has no solid triangles (surface 0)", nameof(a));
        Triangles(a.IndicesCcw, n, "IndicesCcw");
        Triangles(a.FlameIndicesCcw, n, "FlameIndicesCcw");
    }

    private static void Expect(int got, int want, string name)
    {
        if (got != want) throw new ArgumentException($"BodyArrays.{name} has {got} entries, the layout needs {want} (spec 3.8)");
    }

    private static void Triangles(int[] idx, int n, string name)
    {
        if (idx.Length % 3 != 0) throw new ArgumentException($"BodyArrays.{name} length {idx.Length} is not a whole number of triangles");
        foreach (var i in idx)
            if ((uint)i >= (uint)n) throw new ArgumentException($"BodyArrays.{name} references vertex {i} of {n}");
    }
}
