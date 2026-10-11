using Godot;

namespace Game1.Godot;

// Engine-bound (PEOPLE_AND_GEAR_BUILD_SPEC 5.5, 5.6, task W2b): ArrayMesh and Skin are engine resources, so this file lives
// in scripts/people/godot/ and is linked into no test project. The engine-free half of a look (pieces, assembly, rig) is
// LookAssembler's and PieceBuilder's; this file only turns finished arrays into resources, on the main thread.

/// <summary>
/// One assembled look, shared by every person wearing it (spec 5.5 "Looks", D30): the three LOD meshes of the one
/// skinned mesh, the build's Skin, the rig and config the solver runs on, and the assembled rest (what sits ON the
/// figure: the apex the nameplate rides, D68). Cached by <see cref="PeopleLibrary"/> under the look's MeshKey, so a
/// village of one outfit holds one of these.
/// </summary>
public sealed class LookAsset
{
    /// <summary>The look's MeshKey (D55): everything baked into these meshes.</summary>
    public required ulong MeshKey;
    /// <summary>Revision 3 (spec 5.5, 5.8; S5): the race whose base body this look was built on (the look's
    /// <c>Race</c>), carried so a body can name the race its rig and pose numbers belong to without re-reading the
    /// recipe: a Solteria asset's rig has the wing joints, every other race's has none.</summary>
    public required string Race;
    public required string Build;
    public required string Head;
    /// <summary>The base body's recipe: the solver's recipe (sockets, gait, plan), because the rig is the base's (spec 5.5
    /// step 6: a helm never moves a joint).</summary>
    public required BodyRecipe BaseRecipe;
    /// <summary>Built from the base body's own LOD0 rest (LookAssembler.Rig).</summary>
    public required BodyRig Rig;
    /// <summary>LOD0, LOD1, LOD2 of the assembled look (surface 0 PeopleSolid).</summary>
    public required ArrayMesh[] Lods;
    /// <summary>One Skin for all three LODs (the joint sets are the base's, identical at every LOD).</summary>
    public required Skin Skin;
    /// <summary>The config the rig was built with and every person's solver runs on.</summary>
    public required BodyConfig Config;
    /// <summary>The assembled LOD0 rest (spec 5.5 step 6): <c>ApexY</c> covers every worn piece, so a plume lifts the
    /// nameplate; the rest bounds give the cull box.</summary>
    public required BodyRestGeometry Rest;
    /// <summary>The head blob's rest centre in bind space, tiles (the centroid of the base body's head vertices at LOD0),
    /// and the joint that carries it: PersonBody.HeadWorld for the view switch (D43).</summary>
    public required Vector3 HeadRest;
    public required int HeadJoint;
    /// <summary>One per LOD, after masking (spec 5.5 step 6).</summary>
    public required BodyMeshStats[] Stats;
}

/// <summary>
/// The people conversions from BodyArrays to engine resources (spec 5.5, 5.6). An assembled look is a skinned mesh in the
/// body layout (LayoutVersion 1, spec 5.5 step 7), so it goes through BodyAssets.ToArrayMesh - the one winding reversal,
/// the one custom format, the one validation - and only its material changes; a held item has no skeleton, so it is the
/// same conversion without the bone and weight arrays (spec 5.6: "the ToArrayMesh conversion without bone and weight
/// arrays").
/// </summary>
public static class PeopleAssets
{
    private static readonly Mesh.ArrayFormat CustomFormats =
        (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.Rgba8Unorm << (int)Mesh.ArrayFormat.FormatCustom0Shift)
        | (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.Rgba8Unorm << (int)Mesh.ArrayFormat.FormatCustom1Shift);

    /// <summary>
    /// An assembled look's mesh: BodyAssets.ToArrayMesh (which validates the layout and throws on a broken one) with
    /// surface 0 on PeopleSolid. A people look has no Flame part (no kit form bakes a flame swatch), but a surface 1, if
    /// one ever arrives, keeps the body flame material rather than being drawn as solid people skin.
    /// </summary>
    public static ArrayMesh ToLookMesh(BodyArrays arrays)
    {
        var mesh = BodyAssets.ToArrayMesh(arrays);
        mesh.SurfaceSetMaterial(0, PeopleShaders.Solid);
        return mesh;
    }

    /// <summary>The look's Skin: one bind per rig joint, by index (BodyAssets.ToSkin, CBS 5.1).</summary>
    public static Skin ToSkin(BodyRig rig) => BodyAssets.ToSkin(rig);

    /// <summary>
    /// A held item's static mesh (spec 5.6): the solid triangles with positions, normals, colours and both custom byte
    /// channels, no bones and no weights, on PeopleHeld. The winding is reversed here exactly as BodyAssets reverses it
    /// (the mesher emits CCW-outward, Godot's front faces are clockwise): that reversal is private to BodyAssets, and a held
    /// item is the one people mesh that cannot go through it, because Godot refuses a mesh whose bone arrays have no
    /// skeleton to read. Throws ArgumentException on a broken layout, as BodyAssets does.
    /// </summary>
    public static ArrayMesh ToStaticMesh(BodyArrays a)
    {
        ArgumentNullException.ThrowIfNull(a);
        if (a.Version != BodyMesher.LayoutVersion)
            throw new ArgumentException($"BodyArrays layout version {a.Version}, this conversion reads {BodyMesher.LayoutVersion} (spec 3.8)", nameof(a));
        var n = a.Positions.Length;
        if (n == 0 || a.IndicesCcw.Length == 0) throw new ArgumentException("a held item needs vertices and solid triangles", nameof(a));
        if (a.Normals.Length != n || a.Colors.Length != n || a.Custom0.Length != 4 * n || a.Custom1.Length != 4 * n)
            throw new ArgumentException("BodyArrays channel lengths disagree with the vertex count (spec 3.8)", nameof(a));
        if (a.IndicesCcw.Length % 3 != 0) throw new ArgumentException("IndicesCcw is not a whole number of triangles", nameof(a));
        var cw = new int[a.IndicesCcw.Length];
        for (var t = 0; t < cw.Length; t += 3)
        {
            var i0 = a.IndicesCcw[t];
            var i1 = a.IndicesCcw[t + 1];
            var i2 = a.IndicesCcw[t + 2];
            if ((uint)i0 >= (uint)n || (uint)i1 >= (uint)n || (uint)i2 >= (uint)n)
                throw new ArgumentException($"IndicesCcw references a vertex past {n}", nameof(a));
            cw[t] = i0;
            cw[t + 1] = i2;
            cw[t + 2] = i1;
        }
        var arrays = new global::Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = a.Positions;
        arrays[(int)Mesh.ArrayType.Normal] = a.Normals;
        arrays[(int)Mesh.ArrayType.Color] = a.Colors;
        arrays[(int)Mesh.ArrayType.Custom0] = a.Custom0;
        arrays[(int)Mesh.ArrayType.Custom1] = a.Custom1;
        arrays[(int)Mesh.ArrayType.Index] = cw;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, null, CustomFormats);
        mesh.SurfaceSetMaterial(0, PeopleShaders.Held);
        return mesh;
    }
}
