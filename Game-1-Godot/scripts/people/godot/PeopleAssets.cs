using Game1.Core.Looks;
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

    /// <summary>
    /// Revision 4 (spec 5.12.1, 5.12.9; D178): the look's LOD-H mesh (cell / 2, with the people channels) while it is
    /// resident, else null. Set and cleared on the main thread by the library's LOD-H residency (F2f: the player always,
    /// the nearest ranked people within <c>levels.hTiles</c>); PersonBody draws it in place of LOD0 when its body ranks
    /// and stands within range, and falls back to LOD0 the moment it is cleared.
    /// </summary>
    public ArrayMesh? LodH { get; set; }

    /// <summary>Revision 4 (D176, spec 5.12.4): the look's INK region table packed (InkRegions.Pack: MaxRecords x 12 floats, 64 x 12 since FW1), the
    /// array its detail material instance carries; empty for a look with no INK record (legacy looks), whose vertices all
    /// carry the "no region" sentinels.</summary>
    public float[] InkTable { get; init; } = [];

    // The look's own detail material instances (spec 5.12.4: "a uniform array on the look's own material instance"), made
    // on first use by PersonBody on the main thread and shared by every body wearing this look, like the meshes.
    internal ShaderMaterial? DetailMaterial;
    internal ShaderMaterial? DetailDitherMaterial;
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
    /// surface 0 on PeopleSolid. FW3b: surface 1 is the look's FILM SURFACE - every part whose swatch has the shading class
    /// flame, which the body mesher routes to its own non-solid index list (D37) - drawn by the energy membrane material
    /// (material-palette.json membranes' film row, PeopleShaders.Membrane), the lite variant here (LOD1, LOD2). Before FW3b
    /// no people look had one and it kept the enemies' flame material; a look without film parts has no surface 1 at all,
    /// so nothing changes for it.
    /// </summary>
    public static ArrayMesh ToLookMesh(BodyArrays arrays)
    {
        var mesh = BodyAssets.ToArrayMesh(arrays);
        mesh.SurfaceSetMaterial(0, PeopleShaders.Solid);
        if (mesh.GetSurfaceCount() > 1) mesh.SurfaceSetMaterial(1, PeopleShaders.Membrane(MaterialPaletteConfig.FilmRow, detail: false));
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

    // =================================================================================================================
    // Revision 4: the people-only uploads with the detail channels (spec 5.12.4, D168; task F2e)
    // =================================================================================================================
    //
    // WHY PEOPLE-ONLY VARIANTS. The detail levels carry CUSTOM2 (RGBA_FLOAT, or RGBA_HALF on LOD0), CUSTOM3 (RGBA8),
    // TANGENT and, on LOD-H/LOD-V/V, the bind channels in UV and UV2 (spec 5.12.4). BodyAssets is shared with every enemy
    // and its format flags, its winding pass and its validation are held byte-identical (spec 5.12.4: "BodyAssets, its
    // format flags and every enemy mesh stay byte-identical"), so the channels are uploaded here, from the Foundation's
    // carrier PeopleArrays (review-2 note N7), and BodyAssets is never touched. LOD1 and LOD2 carry no channels and keep
    // going through ToLookMesh, unchanged.
    //
    // NO ATTRIBUTE COMPRESSION (API.md R2). UV2.y holds the octahedral bind normal as two 15-bit values in one float's BITS
    // (SurfaceChart.PackFinite30); Godot's attribute compression would quantise UV2 and destroy them, so no flag but the
    // custom formats is ever passed.

    /// <summary>The CUSTOM2 format of a level letter (D168): float on the detail levels ("h", "v"), half on LOD0 ("0").
    /// Any other letter throws: LOD1 and LOD2 carry no channels.</summary>
    private static bool FloatChannels(string level) => level switch
    {
        "h" or "v" => true,
        "0" => false,
        _ => throw new ArgumentException($"level '{level}' carries no people channels (only h, v and 0 do, spec 5.12.4)", nameof(level)),
    };

    private static Mesh.ArrayFormat DetailFormats(bool floats)
        => CustomFormats
           | (Mesh.ArrayFormat)((long)(floats ? Mesh.ArrayCustomFormat.RgbaFloat : Mesh.ArrayCustomFormat.RgbaHalf) << (int)Mesh.ArrayFormat.FormatCustom2Shift)
           | (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.Rgba8Unorm << (int)Mesh.ArrayFormat.FormatCustom3Shift);

    /// <summary>
    /// Checks a carrier against its own level's contract (spec 5.12.4): CUSTOM2 16 bytes per vertex on the detail levels
    /// and 8 on LOD0, CUSTOM3 4, TANGENT 4 floats, and UV and UV2 2 floats each on the detail levels and none on LOD0. A
    /// mismatch throws naming the array: a short side array would shift every later vertex's channels by one with no
    /// visible error but a wrong pattern.
    /// </summary>
    private static (bool Floats, int N) ValidateChannels(PeopleArrays p)
    {
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(p.Core);
        var floats = FloatChannels(p.Level);
        var n = p.Core.Positions.Length;
        if (p.Custom2.Length != n * (floats ? 16 : 8))
            throw new ArgumentException($"CUSTOM2 is {p.Custom2.Length} bytes for {n} vertices; level '{p.Level}' carries {(floats ? 16 : 8)} per vertex", nameof(p));
        if (p.Custom3.Length != n * 4) throw new ArgumentException($"CUSTOM3 is {p.Custom3.Length} bytes for {n} vertices, not {n * 4}", nameof(p));
        if (p.Tangent.Length != n * 4) throw new ArgumentException($"TANGENT is {p.Tangent.Length} floats for {n} vertices, not {n * 4}", nameof(p));
        var uv = floats ? n * 2 : 0;
        if (p.Uv.Length != uv || p.Uv2.Length != uv)
            throw new ArgumentException($"UV/UV2 are {p.Uv.Length}/{p.Uv2.Length} floats for {n} vertices; level '{p.Level}' carries {uv} each (the bind channels ride the detail levels only, D177)", nameof(p));
        return (floats, n);
    }

    /// <summary>
    /// The winding reversal and compaction for a people channel upload: the mesher emits CCW-outward triangles and Godot's
    /// front faces are clockwise, so (a, b, c) becomes (a, c, b); and, as BodyAssets does, only the vertices the triangles
    /// reference are kept, renumbered in ascending original order (a mask hides triangles and leaves their vertices
    /// behind). BodyAssets' own pass is private to that enemy-shared file, which this work may not edit, so the same rule
    /// is written once more here for the people channel uploads (this file is engine-bound and linked into no test
    /// project, so the details sheet checks the round trip by drawing a synthetic carrier through it). Throws on an
    /// index out of range.
    /// </summary>
    private static (int[] Keep, int[] Cw) Compact(int[] ccw, int n)
    {
        if (ccw.Length == 0 || ccw.Length % 3 != 0) throw new ArgumentException("a people mesh needs whole triangles", nameof(ccw));
        var remap = new int[n];
        foreach (var i in ccw)
        {
            if ((uint)i >= (uint)n) throw new ArgumentException($"IndicesCcw references a vertex past {n}", nameof(ccw));
            remap[i] = 1;
        }
        var count = 0;
        for (var v = 0; v < n; v++) if (remap[v] != 0) count++;
        var keep = new int[count];
        var k = 0;
        for (var v = 0; v < n; v++)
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

    private static T[] Pick<T>(T[] src, int[] keep, int stride)
    {
        var dst = new T[keep.Length * stride];
        for (var k = 0; k < keep.Length; k++) Array.Copy(src, keep[k] * stride, dst, k * stride, stride);
        return dst;
    }

    private static Vector2[] Pairs(float[] src, int[] keep)
    {
        var dst = new Vector2[keep.Length];
        for (var k = 0; k < keep.Length; k++) dst[k] = new Vector2(src[2 * keep[k]], src[2 * keep[k] + 1]);
        return dst;
    }

    /// <summary>The surface arrays of a channel upload, skinned or not, compacted and rewound; CUSTOM2 as floats on the
    /// detail levels (Godot reads RGBA_FLOAT from a float array) and as its half bytes on LOD0. <paramref name="indicesCcw"/>
    /// is the surface's own triangle list: the solid one (surface 0), or FW3b's film list (surface 1, the flame-class
    /// parts), each compacted over the vertices it references, because an ArrayMesh surface owns its vertex arrays.</summary>
    private static global::Godot.Collections.Array ChannelArrays(PeopleArrays p, bool floats, bool skinned, int[] indicesCcw, out int[] cw)
    {
        var a = p.Core;
        var n = a.Positions.Length;
        if (a.Normals.Length != n || a.Colors.Length != n || a.Custom0.Length != 4 * n || a.Custom1.Length != 4 * n)
            throw new ArgumentException("BodyArrays channel lengths disagree with the vertex count (spec 3.8)", nameof(p));
        if (skinned && (a.Bones.Length != 4 * n || a.Weights.Length != 4 * n))
            throw new ArgumentException("a skinned look needs 4 bones and 4 weights per vertex (spec 3.8)", nameof(p));
        var (keep, rewound) = Compact(indicesCcw, n);
        cw = rewound;
        var arrays = new global::Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = Pick(a.Positions, keep, 1);
        arrays[(int)Mesh.ArrayType.Normal] = Pick(a.Normals, keep, 1);
        arrays[(int)Mesh.ArrayType.Tangent] = Pick(p.Tangent, keep, 4);
        arrays[(int)Mesh.ArrayType.Color] = Pick(a.Colors, keep, 1);
        arrays[(int)Mesh.ArrayType.Custom0] = Pick(a.Custom0, keep, 4);
        arrays[(int)Mesh.ArrayType.Custom1] = Pick(a.Custom1, keep, 4);
        if (floats)
        {
            var c2 = new float[p.Custom2.Length / 4];
            Buffer.BlockCopy(p.Custom2, 0, c2, 0, p.Custom2.Length);
            arrays[(int)Mesh.ArrayType.Custom2] = Pick(c2, keep, 4);
            arrays[(int)Mesh.ArrayType.TexUV] = Pairs(p.Uv, keep);
            arrays[(int)Mesh.ArrayType.TexUV2] = Pairs(p.Uv2, keep);
        }
        else
        {
            arrays[(int)Mesh.ArrayType.Custom2] = Pick(p.Custom2, keep, 8);
        }
        arrays[(int)Mesh.ArrayType.Custom3] = Pick(p.Custom3, keep, 4);
        if (skinned)
        {
            arrays[(int)Mesh.ArrayType.Bones] = Pick(a.Bones, keep, 4);
            arrays[(int)Mesh.ArrayType.Weights] = Pick(a.Weights, keep, 4);
        }
        arrays[(int)Mesh.ArrayType.Index] = cw;
        return arrays;
    }

    /// <summary>
    /// A look's detail level (LOD-H, LOD-V or LOD0; spec 5.12.1, 5.12.4) as a skinned mesh WITH the people channels. Its
    /// surface keeps PeopleSolid as its own material, so any run without the detail path (headless, the dummy renderer,
    /// an atlas failure) still draws the look exactly as the lite path does; PersonBody puts the look's detail material on
    /// as the surface override when the path is available. Throws ArgumentException on a carrier that breaks its level's
    /// contract.
    /// </summary>
    public static ArrayMesh ToDetailLookMesh(PeopleArrays p)
    {
        var (floats, _) = ValidateChannels(p);
        if (p.Core.Version != BodyMesher.LayoutVersion)
            throw new ArgumentException($"BodyArrays layout version {p.Core.Version}, this conversion reads {BodyMesher.LayoutVersion} (spec 3.8)", nameof(p));
        var arrays = ChannelArrays(p, floats, skinned: true, p.Core.IndicesCcw, out _);
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, null, DetailFormats(floats));
        mesh.SurfaceSetMaterial(0, PeopleShaders.Solid);
        AddFilmSurface(mesh, p, floats, skinned: true);
        return mesh;
    }

    /// <summary>
    /// FW3b: the FILM SURFACE of a detail level (surface 1): the carrier's flame-class triangles (the body mesher's own
    /// non-solid list, D37) in the same channel format as surface 0, drawn by the energy membrane's detail variant, whose
    /// faint pattern rides the part's surface chart (CUSTOM2.xy). Before FW3b a flame list here threw ("no kit form bakes
    /// a flame swatch"); now a part becomes film by its swatch, as data. No film parts, no surface 1.
    /// </summary>
    private static void AddFilmSurface(ArrayMesh mesh, PeopleArrays p, bool floats, bool skinned)
    {
        if (p.Core.FlameIndicesCcw.Length == 0) return;
        var film = ChannelArrays(p, floats, skinned, p.Core.FlameIndicesCcw, out _);
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, film, null, null, DetailFormats(floats));
        mesh.SurfaceSetMaterial(1, PeopleShaders.Membrane(MaterialPaletteConfig.FilmRow, detail: true));
    }

    /// <summary>
    /// A held item's detail level (held V or LOD0; spec 3.9.14 item 6, D168) as a static mesh with the people channels,
    /// beside the unchanged <see cref="ToStaticMesh"/>. Its own material is PeopleHeld (the lite path); the item's detail
    /// material (PeopleShaders.HeldDetailInstance, with its region table, sign and cartouche) is the caller's to set.
    /// </summary>
    public static ArrayMesh ToHeldDetailMesh(PeopleArrays p)
    {
        var (floats, _) = ValidateChannels(p);
        if (p.Core.Version != BodyMesher.LayoutVersion)
            throw new ArgumentException($"BodyArrays layout version {p.Core.Version}, this conversion reads {BodyMesher.LayoutVersion} (spec 3.8)", nameof(p));
        var arrays = ChannelArrays(p, floats, skinned: false, p.Core.IndicesCcw, out _);
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, null, DetailFormats(floats));
        mesh.SurfaceSetMaterial(0, PeopleShaders.Held);
        // FW3b: a held item's film parts (an energy blade, a ward's face) are its surface 1, as on a look.
        AddFilmSurface(mesh, p, floats, skinned: false);
        return mesh;
    }

    /// <summary>Whether a mesh's surface 0 carries the people channels (CUSTOM2): the mesh, not a flag beside it, says
    /// whether a detail material may draw it, so a lite mesh can never be drawn by a material that reads channels it lacks
    /// (which would read a zero chart as region 0 and a zero tangent as a broken grain).</summary>
    public static bool HasDetailChannels(Mesh? mesh)
        => mesh is ArrayMesh am && am.GetSurfaceCount() > 0
           && (am.SurfaceGetFormat(0) & Mesh.ArrayFormat.FormatCustom2) != 0;

    /// <summary>
    /// One small limb for the detail prewarm (API.md B9) under <paramref name="parent"/> at <paramref name="at"/>: an
    /// 8-sided tube in exactly the vertex format the game uploads at that level (the detail levels: CUSTOM2 float with the
    /// bind channels; LOD0: CUSTOM2 half without them), skinned to a one-bone skeleton for the body variants, because the
    /// pipeline a draw needs is keyed by the shader AND the vertex format. Returns the mesh instance to put the material on.
    /// </summary>
    internal static MeshInstance3D PrewarmLimb(Node parent, Vector3 at, bool half, bool skinned)
    {
        const int ring = 8;
        const int rows = 2;
        var n = ring * rows;
        var core = new BodyArrays
        {
            Positions = new Vector3[n], Normals = new Vector3[n], Colors = new Color[n], Custom0 = new byte[4 * n], Custom1 = new byte[4 * n],
            Bones = new int[4 * n], Weights = new float[4 * n], Version = BodyMesher.LayoutVersion,
            Stats = default!, Rest = default!,
        };
        for (var r = 0; r < rows; r++)
            for (var k = 0; k < ring; k++)
            {
                var i = r * ring + k;
                var th = MathF.Tau * k / ring;
                var nrm = new Vector3(0f, MathF.Cos(th), MathF.Sin(th));
                core.Positions[i] = new Vector3(0.2f * r, 0f, 0f) + nrm * 0.05f;
                core.Normals[i] = nrm;
                core.Colors[i] = new Color(0.4f, 0.4f, 0.4f, 1f);
                core.Weights[4 * i] = 1f;
            }
        var idx = new List<int>();
        for (var k = 0; k < ring; k++)
        {
            int a0 = k, a1 = (k + 1) % ring, b0 = ring + k, b1 = ring + (k + 1) % ring;
            // CCW from outside, the mesher's winding: (a1 - a0) x (b0 - a0) = the ring tangent x the axis = outward.
            idx.AddRange(new[] { a0, a1, b0, a1, b1, b0 });
        }
        core.IndicesCcw = idx.ToArray();
        var p = new PeopleArrays
        {
            Core = core, Level = half ? "0" : "h", Custom2 = new byte[n * (half ? 8 : 16)], Custom3 = new byte[4 * n],
            Tangent = Enumerable.Range(0, n).SelectMany(_ => new[] { 1f, 0f, 0f, 1f }).ToArray(),
            Uv = half ? [] : new float[2 * n], Uv2 = half ? [] : new float[2 * n],
        };
        var floats = !half;
        var arrays = ChannelArrays(p, floats, skinned, core.IndicesCcw, out _);
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, null, null, DetailFormats(floats));
        var mi = new MeshInstance3D { Mesh = mesh, Position = at, CastShadow = GeometryInstance3D.ShadowCastingSetting.On };
        if (!skinned)
        {
            parent.AddChild(mi);
            return mi;
        }
        var root = new Node3D { Position = at };
        parent.AddChild(root);
        var sk = new Skeleton3D();
        root.AddChild(sk);
        sk.AddBone("root");
        var skin = new Skin();
        skin.AddBind(0, Transform3D.Identity);
        mi.Position = Vector3.Zero;
        mi.Skin = skin;
        sk.AddChild(mi);
        mi.Skeleton = new NodePath("..");
        return mi;
    }
}
