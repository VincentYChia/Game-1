using System.Collections.Concurrent;
using System.Globalization;
using Game1.Core.Looks;
using Godot;

namespace Game1.Godot;

// Engine-free (PEOPLE_AND_GEAR_BUILD_SPEC 5.3-5.5, task W2a): Godot math types only, no GD.* call, no Node, no clock,
// no RNG. Linked into both visual test projects by the scripts/people/*.cs wildcard. Every result here is a pure function
// of the meshes and the configs handed in, so an assembled look's mesh hash is the same on every run, every thread count
// and every process (T18's assembled half); the only state is the caches below, which memoise pure functions.

/// <summary>
/// What a vertex of a base body or a piece IS, stored as one byte beside each cached mesh (spec 5.5 step 2: "the part
/// and band per vertex are stored as bytes beside each cached base body and piece"). A base body's vertices carry the
/// REGION of the base part that owns them (the key substitution's band and whether the keys apply at all); a piece's
/// vertices carry the SURFACE swatch of the part that owns them (which flair mask they get, and whether the hair tone
/// replaces them). One closed byte set for both, so the disk cache (W2b) stores one array and never a string per vertex.
/// </summary>
public enum PeopleVertexKind : byte
{
    /// <summary>A vertex no rule here reads (an unknown base part, an unknown swatch): left exactly as meshed.</summary>
    Other = 0,
    Torso = 1, Neck = 2, Head = 3, Eye = 4, Arm = 5, Hand = 6, Leg = 7, Foot = 8,
    Body = 16, Trim = 17, Hum = 18, Void = 19, Hair = 20, Tabard = 21, Emblem = 22, Miss = 23,
    /// <summary>Revision 3 (spec 5.2, 5.5, D103): a race feature piece's two key surfaces, decoded between
    /// PieceBuilder.SkinKeyHex and AccentKeyHex and given the look's skin and accent tones, and its fixed surface, a
    /// race palette colour baked as it is and never substituted. New values only: every revision-2 byte keeps its value,
    /// so a cached mesh's kind bytes still read as they were written.</summary>
    Skin = 24, Accent = 25, Fixed = 26,
}

/// <summary>
/// One base body or one worn piece, meshed at up to three LODs, with everything assembly reads beside it (spec 5.3,
/// 5.5): the arrays, the per-vertex kind and band bytes, the measured facet error at each LOD, the recipe (whose MASS
/// field is the masking field, and whose hash keys every mask this mesh casts) and the masks other shells cast on it.
/// The disk cache (W2b) stores exactly these fields; nothing here is engine state.
/// </summary>
public abstract class PeopleMesh
{
    private readonly Lazy<Func<Vector3, float>> _field;

    protected PeopleMesh(BodyRecipe recipe, BodyConfig cfg, BodyArrays?[] lods, byte[]?[] kinds, byte[]?[] bands, float[] epsilon)
    {
        Recipe = recipe ?? throw new ArgumentNullException(nameof(recipe));
        ArgumentNullException.ThrowIfNull(cfg);
        if (lods is not { Length: 3 } || kinds is not { Length: 3 } || bands is not { Length: 3 } || epsilon is not { Length: 3 })
            throw new ArgumentException("a people mesh holds LOD0, LOD1 and LOD2 slots (spec 5.5: the three LODs' arrays)");
        for (var l = 0; l < 3; l++)
        {
            if (lods[l] is not { } a) continue;
            if (kinds[l]?.Length != a.Positions.Length || bands[l]?.Length != a.Positions.Length)
                throw new ArgumentException($"{recipe.EnemyId} LOD{l}: the kind and band bytes must have one entry per vertex (spec 5.5)");
        }
        Lods = lods;
        Kinds = kinds;
        Bands = bands;
        Epsilon = epsilon;
        // The masking field (spec 5.3): BodyMesher.MassField takes and returns TILES (fact 20), so the facet error,
        // the threshold and every vertex compared against it are in one unit. Built on first use: a piece that is never
        // an outer shell of anything never pays for its field, and the delegate is safe to call from several threads.
        _field = new Lazy<Func<Vector3, float>>(() => BodyMesher.MassField(recipe, cfg, false), LazyThreadSafetyMode.ExecutionAndPublication);
    }

    /// <summary>The recipe this mesh was meshed from; its <c>Hash</c> keys the masks this mesh casts (spec 5.3).</summary>
    public BodyRecipe Recipe { get; }

    /// <summary>The arrays at LOD0, LOD1 and LOD2 (null where that LOD was not meshed).</summary>
    public BodyArrays?[] Lods { get; }

    /// <summary>Per vertex, a <see cref="PeopleVertexKind"/> as a byte.</summary>
    public byte[]?[] Kinds { get; }

    /// <summary>Per vertex, the index into the kit's visualSlots of the value band the vertex is shaded in (D19);
    /// <see cref="LookAssembler.NoBand"/> where none applies.</summary>
    public byte[]?[] Bands { get; }

    /// <summary>eps at each LOD (spec 5.3), in tiles: the largest |field| over the centroid and the three edge midpoints
    /// of every triangle of that LOD, i.e. how far the flat facets sag off the true surface. NaN where not meshed.</summary>
    public float[] Epsilon { get; }

    /// <summary>The masks other shells cast on THIS mesh, keyed by <see cref="PieceBuilder.MaskKey"/> (the outer piece's
    /// recipe hash, the LOD, <see cref="LookAssembler.MaskVersion"/>): one bit per triangle, solid triangles first, then
    /// flame triangles; a set bit is a removed triangle. Cached with the inner mesh (spec 5.3), so a village of looks that
    /// share a shirt computes the shirt's mask on the base body once.</summary>
    public ConcurrentDictionary<ulong, ulong[]> Masks { get; } = new();

    /// <summary>The recipe's rest MASS field in tiles (negative inside).</summary>
    public Func<Vector3, float> Field => _field.Value;

    /// <summary>The arrays at <paramref name="lod"/>, or an exception naming the LOD that was never meshed.</summary>
    public BodyArrays Lod(int lod)
        => lod is >= 0 and <= 2 && Lods[lod] is { } a
            ? a
            : throw new ArgumentException($"{Recipe.EnemyId} has no LOD{lod} meshed; mesh it before assembling at that LOD", nameof(lod));
}

/// <summary>A base body (spec 5.1): one race, build and head, the innermost layer (0) of every look.</summary>
public sealed class BaseMesh : PeopleMesh
{
    /// <summary>A Planoman base body (the form every caller before revision 3 builds).</summary>
    public BaseMesh(string build, string head, BodyRecipe recipe, BodyConfig cfg, BodyArrays?[] lods, byte[]?[] kinds,
                    byte[]?[] bands, float[] epsilon)
        : this(KitCatalog.Planoman, build, head, recipe, cfg, lods, kinds, bands, epsilon)
    {
    }

    /// <summary>Revision 3 (spec 5.5): a race's base body; the look's <c>Race</c> selects it.</summary>
    public BaseMesh(string race, string build, string head, BodyRecipe recipe, BodyConfig cfg, BodyArrays?[] lods, byte[]?[] kinds,
                    byte[]?[] bands, float[] epsilon)
        : base(recipe, cfg, lods, kinds, bands, epsilon)
    {
        Race = race ?? throw new ArgumentNullException(nameof(race));
        Build = build ?? throw new ArgumentNullException(nameof(build));
        Head = head ?? throw new ArgumentNullException(nameof(head));
    }

    public string Race { get; }
    public string Build { get; }
    public string Head { get; }
}

/// <summary>
/// One worn piece (spec 5.2) as a look lists it: the <see cref="LookPiece"/> it was built for (id, material, layer,
/// slot, surface, equipment slot, placement parameters), whether it was baked muted, whether it is an outer SHELL that
/// may mask what is under it (spec 5.3: every part a shell form, SH or BD, and the piece valid), and its first-person
/// cell (D37).
/// </summary>
public sealed class PieceMesh : PeopleMesh
{
    public PieceMesh(LookPiece piece, bool muted, bool masksUnder, bool firstPerson, BodyRecipe recipe, BodyConfig cfg,
                     BodyArrays?[] lods, byte[]?[] kinds, byte[]?[] bands, float[] epsilon)
        : base(recipe, cfg, lods, kinds, bands, epsilon)
    {
        Piece = piece ?? throw new ArgumentNullException(nameof(piece));
        Muted = muted;
        MasksUnder = masksUnder;
        FirstPerson = firstPerson;
    }

    public LookPiece Piece { get; }
    public bool Muted { get; }
    public bool MasksUnder { get; }
    public bool FirstPerson { get; }
}

/// <summary>
/// Where each vertex of an assembled mesh came from: <see cref="Mesh"/>[o] is -1 for the base body, else the index of
/// the piece in look.Pieces; <see cref="Vertex"/>[o] is the vertex's index in that mesh at the assembled LOD. The
/// assembly keeps the inputs' vertex order, so this is a pure function of the same inputs as the mesh. Tests and W2d's
/// layer-aware checks (T29 asks which layer a ray's first surface belongs to) read it; nothing ships it.
/// </summary>
public sealed record AssemblySources(int[] Mesh, int[] Vertex);

/// <summary>
/// THE LOOK ASSEMBLER (spec 5.3-5.5, D28, D30, D37, D71): a look's base body and worn pieces concatenated into ONE skinned
/// mesh per LOD, so the body keeps the one-mesh contract (fact 25) and about two draws whatever is worn.
///
/// What <see cref="Assemble(LookRecipe, BaseMesh, IReadOnlyList{PieceMesh}, int)"/> does, in order (spec 5.5):
/// <list type="number">
/// <item>the base body's arrays for the look's build and head, minus every triangle a present outer shell masks: a
///   triangle of an inner mesh Q is removed when all three of its vertices lie inside an outer shell P's field by more
///   than P's own measured facet error at that LOD plus 0.002 plan units (spec 5.3);</item>
/// <item>key substitution on the base body's skin, underlayer and shoe (the three key colours are linearly independent,
///   so each vertex's blend weights are recovered exactly) with the look's skin tone, underlayer tint and shoe leather,
///   each in its region's value band; the shoe muted for a villager (D20); every hair vertex the hair tone;</item>
/// <item>each present piece's arrays, minus its masked triangles, in look.Pieces order, indices offset (bones need no
///   remap: every piece shares the base joint order);</item>
/// <item>the flair masks: Custom0.a = slot code / 8 on an armor piece's body, trim and hum vertices (the armor glint
///   mask, D51), 0 everywhere else;</item>
/// <item>the vertex budget: over it is one notice, never a refusal;</item>
/// <item>Rest recomputed over the assembled vertices (so a plume lifts the nameplate) and Stats summed, while the RIG is
///   built from the base body's own rest (<see cref="Rig"/>), so a helm never moves a joint;</item>
/// <item>Version = BodyMesher.LayoutVersion, so BodyAssets.ToArrayMesh accepts the arrays (fact 21).</item>
/// </list>
/// <see cref="ArmSubset"/> is the first-person arms (D37): the same assembly over the pieces whose first-person cell is
/// show, with the masks recomputed among those pieces only, cut to the triangles weighted to the arm chains.
///
/// REVISION 3 (task S4, spec 5.5's revision 3): the look's race selects its base body (and every piece must have been
/// built for that race, build and head); a base vertex's region comes from its part's joint when the part is not one
/// of the 8 region parts, and only key-swatch parts are substituted (<see cref="BaseKindOf"/>); a feature piece's skin
/// and accent vertices are decoded between their two keys and given the look's skin and accent tones (the race's own
/// ramps); and the apex leaves the wings out. A Planoman look (every look the game builds until NPC data carries a
/// race) meets none of these on revision 2's body and assembles byte for byte as before.
/// </summary>
public sealed class LookAssembler
{
    /// <summary>The masking rule's version (spec 5.3): in every mask key, so a change to the rule here can never read a
    /// mask a previous rule cut. Bump it with any change to <see cref="MaskOf"/>'s test.</summary>
    public const int MaskVersion = 1;

    /// <summary>The band byte of a vertex no value band applies to.</summary>
    public const byte NoBand = 255;

    /// <summary>Spec 5.3's margin past the facet error, in plan units (0.00295 tiles at the standard build).</summary>
    public const double MaskMarginPlan = 0.002;

    private readonly ConcurrentDictionary<string, byte> _noticed = new(StringComparer.Ordinal);
    private readonly ParallelOptions _par;

    public LookAssembler(KitCatalog kit, BodyConfig cfg, MaterialPaletteConfig palette, MutedRule muted,
                         IReadOnlyDictionary<string, int> slotCodes, ParallelOptions? par = null)
    {
        Kit = kit ?? throw new ArgumentNullException(nameof(kit));
        Config = cfg ?? throw new ArgumentNullException(nameof(cfg));
        Palette = palette ?? throw new ArgumentNullException(nameof(palette));
        Muted = muted ?? throw new ArgumentNullException(nameof(muted));
        SlotCodes = slotCodes ?? throw new ArgumentNullException(nameof(slotCodes));
        // Every per-vertex step is independent of every other (a field value, a solved weight), so the thread count
        // changes how fast a mask is cut and never which triangles it cuts (T18 compares 1 thread against 8).
        _par = par ?? new ParallelOptions();
    }

    public KitCatalog Kit { get; }
    public BodyConfig Config { get; }
    public MaterialPaletteConfig Palette { get; }
    public MutedRule Muted { get; }
    public IReadOnlyDictionary<string, int> SlotCodes { get; }

    // =================================================================================================================
    // Meshing a base body and a piece, with the bytes and the facet error assembly reads
    // =================================================================================================================

    /// <summary>
    /// A base body meshed at <paramref name="lods"/> (default all three), with each vertex's region byte (from the
    /// mesher's own per-vertex owning part, MeshReport.VertexPart), its band byte and eps at each LOD (spec 5.3: "when a
    /// piece P (or a base body) is meshed at LOD l, eps is recorded").
    /// </summary>
    public BaseMesh MeshBase(PeopleKit kit, string build, string head, IReadOnlyList<int>? lods = null)
        => MeshBase(kit, KitCatalog.Planoman, build, head, lods);

    /// <summary>
    /// A race's base body (spec 5.5 revision 3), meshed as above, each vertex's kind byte read from its base part by
    /// <see cref="BaseKindOf"/>: the region of a key-swatch part (by its id for the 8 region parts, else by the joint it
    /// rides), so G's jaw, trapezius and deltoid and a race's muzzle, cranium and toes take the substituted skin or
    /// underlayer and their value band; and no substitution for a part baked in any other swatch (the eyes, claws, nails,
    /// the Solteria armature keep their colour).
    /// </summary>
    public BaseMesh MeshBase(PeopleKit kit, string race, string build, string head, IReadOnlyList<int>? lods = null)
    {
        ArgumentNullException.ThrowIfNull(kit);
        var recipe = kit.BaseRecipe(race, build, head);
        if (recipe.IsMiss)
            throw new InvalidOperationException($"{PeopleKit.BaseId(race, build, head)} resolved to MISS ({recipe.MissReason}); a look needs its base body");
        var (arrays, kinds, bands, eps) = MeshAll(recipe, lods, report => (v, part) =>
        {
            var kind = BaseKindOf(part);
            return ((byte)kind, BandIndex(BandOfRegion(kind)));
        });
        return new BaseMesh(race, build, head, recipe, Config, arrays, kinds, bands, eps);
    }

    /// <summary>
    /// One worn piece built by <paramref name="builder"/> and meshed at <paramref name="lods"/> (default all three): each
    /// vertex's surface byte (its owning part's swatch: body, trim, hum, void, hair, tabard, emblem or the miss bands),
    /// its band byte (the piece's slot; HEAD for hair, the band the hair tone is shaded in), eps at each LOD, and whether it
    /// masks what is under it: a valid kit piece whose every form is a shell (SH or BD, spec 5.3). A cut piece (the hood,
    /// the crop), a rigid piece and the marked placeholder never mask: the rule is stated for closed shells that copy the
    /// body under them, and only for those does "deeper than P's facets can sag" mean "inside P's mesh".
    /// </summary>
    public PieceMesh MeshPiece(PieceBuilder builder, string build, string head, LookPiece piece, bool muted,
                               IReadOnlyList<int>? lods = null)
        => MeshPiece(builder, KitCatalog.Planoman, build, head, piece, muted, lods);

    /// <summary>As above, the piece built for a race (spec 5.2 revision 3): on the race's body and lattice, with its own
    /// recipe id, so it can only be assembled into a look of that race.</summary>
    public PieceMesh MeshPiece(PieceBuilder builder, string race, string build, string head, LookPiece piece, bool muted,
                               IReadOnlyList<int>? lods = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(piece);
        var built = builder.Build(race, build, head, piece, muted);
        Kit.Pieces.TryGetValue(piece.PieceId, out var kp);
        var masks = built.InvalidReason is null && kp is { InvalidReason: null, Forms.Count: > 0 }
                    && kp.Forms.All(f => f.Kind is KitFormKind.Shell or KitFormKind.Band);
        var slotBand = BandIndex(piece.Slot);
        var headBand = BandIndex("HEAD");
        var (arrays, kinds, bands, eps) = MeshAll(built.Recipe, lods, report => (v, part) =>
        {
            var kind = SurfaceOf(part.Swatch);
            return ((byte)kind, kind == PeopleVertexKind.Hair ? headBand : slotBand);
        });
        return new PieceMesh(piece, muted, masks, FirstPersonOf(piece), built.Recipe, Config, arrays, kinds, bands, eps);
    }

    private (BodyArrays?[], byte[]?[], byte[]?[], float[]) MeshAll(
        BodyRecipe recipe, IReadOnlyList<int>? lods,
        Func<BodyMesher.MeshReport, Func<int, PartDef, (byte Kind, byte Band)>> classify)
    {
        var arrays = new BodyArrays?[3];
        var kinds = new byte[]?[3];
        var bands = new byte[]?[3];
        var eps = new[] { float.NaN, float.NaN, float.NaN };
        Func<Vector3, float>? field = null;
        foreach (var lod in (lods ?? new[] { 0, 1, 2 }).Distinct().OrderBy(l => l))
        {
            if (lod is < 0 or > 2) throw new ArgumentOutOfRangeException(nameof(lods), lod, "a people mesh has LOD0, LOD1 and LOD2");
            var a = BodyMesher.Build(recipe, Config, lod, _par, out var report);
            var cls = classify(report);
            var k = new byte[a.Positions.Length];
            var b = new byte[a.Positions.Length];
            for (var v = 0; v < k.Length; v++)
            {
                var part = report.VertexPart[v];
                (k[v], b[v]) = part >= 0 && part < recipe.Parts.Length ? cls(v, recipe.Parts[part]) : ((byte)PeopleVertexKind.Other, NoBand);
            }
            field ??= BodyMesher.MassField(recipe, Config, false);
            arrays[lod] = a;
            kinds[lod] = k;
            bands[lod] = b;
            eps[lod] = FacetError(a, field);
        }
        return (arrays, kinds, bands, eps);
    }

    /// <summary>
    /// eps (spec 5.3), in tiles: the largest |field| over the centroid and the three edge midpoints of every triangle.
    /// Vertices are Newton-projected onto the iso-surface (fact 20), so a mesh's error against its own field lives in its
    /// facets; these four points per triangle are where a flat facet strays farthest from a curved surface. A mesh with
    /// no MASS union reads the field's sentinel everywhere, which is no surface at all: eps is then +inf, so such a mesh can
    /// never be judged to enclose anything.
    /// </summary>
    public float FacetError(BodyArrays a, Func<Vector3, float> field)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(field);
        var tris = TriangleList(a);
        var worst = new float[tris.Length / 3];
        Parallel.For(0, worst.Length, _par, t =>
        {
            var p0 = a.Positions[tris[3 * t]];
            var p1 = a.Positions[tris[3 * t + 1]];
            var p2 = a.Positions[tris[3 * t + 2]];
            var m = Math.Abs(field((p0 + p1 + p2) / 3f));
            m = Math.Max(m, Math.Abs(field((p0 + p1) * 0.5f)));
            m = Math.Max(m, Math.Abs(field((p1 + p2) * 0.5f)));
            m = Math.Max(m, Math.Abs(field((p2 + p0) * 0.5f)));
            worst[t] = m;
        });
        var e = 0f;
        foreach (var w in worst) e = Math.Max(e, w);
        return e >= Config.Mesher.Sentinel * 0.5f ? float.PositiveInfinity : e;
    }

    // =================================================================================================================
    // Masking (spec 5.3, D28)
    // =================================================================================================================

    /// <summary>
    /// The triangles of <paramref name="inner"/> at <paramref name="lod"/> that the outer shell <paramref name="outer"/>
    /// removes (spec 5.3): those whose THREE vertices v (bind positions, tiles) satisfy field_P(v) &lt; -(eps_P,l + 0.002 x
    /// Unit). Such a vertex is deeper inside P than P's facets can sag, so it is inside P's mesh, and a triangle with all
    /// three corners inside cannot be seen through P. One bit per triangle (solid, then flame), cached with the inner mesh
    /// under (P's recipe hash, the LOD, <see cref="MaskVersion"/>), so a change to P's thickness, which changes P's hash,
    /// can never serve a stale mask (T27). The base body and every piece of a build share the bind space and one lattice
    /// whatever the head (spec 5.2 item 5), so the comparison is exact. The layer and hide conditions are the caller's
    /// (<see cref="Maskers"/>); this is the geometric test alone.
    /// </summary>
    public ulong[] MaskOf(PieceMesh outer, PeopleMesh inner, int lod)
    {
        ArgumentNullException.ThrowIfNull(outer);
        ArgumentNullException.ThrowIfNull(inner);
        var key = PieceBuilder.MaskKey(outer.Recipe.Hash, lod, MaskVersion);
        return inner.Masks.GetOrAdd(key, _ => CutMask(outer, inner, lod));
    }

    private ulong[] CutMask(PieceMesh outer, PeopleMesh inner, int lod)
    {
        var a = inner.Lod(lod);
        outer.Lod(lod);   // the outer shell must have been meshed at this LOD: its eps is measured on that mesh
        var eps = outer.Epsilon[lod];
        var tris = TriangleList(a);
        var bits = new ulong[(tris.Length / 3 + 63) / 64];
        if (!float.IsFinite(eps)) return bits;
        // The 0.002 plan units are converted with the outer shell's own Unit: every piece of a build carries the build's
        // fit as its Unit (spec 5.2), the same number the base body carries.
        var threshold = -(eps + (float)(MaskMarginPlan * outer.Recipe.Unit));
        var field = outer.Field;
        var inside = new bool[a.Positions.Length];
        Parallel.For(0, inside.Length, _par, v => inside[v] = field(a.Positions[v]) < threshold);
        for (var t = 0; t < tris.Length / 3; t++)
            if (inside[tris[3 * t]] && inside[tris[3 * t + 1]] && inside[tris[3 * t + 2]])
                bits[t >> 6] |= 1UL << (t & 63);
        return bits;
    }

    /// <summary>
    /// Spec 5.3's pairs for one inner mesh: the present outer pieces P that may mask a mesh of layer
    /// <paramref name="innerLayer"/> (the base body is layer 0): P masks (every form a shell, the piece valid) and P's
    /// layer is HIGHER than the inner one's. Hidden pieces are not in a finished look at all (LookOutfit.Finish ran the
    /// hide rules, spec 4.4 step 4), so "P is not hidden" holds for every piece a look lists. Rigid parts never mask.
    /// </summary>
    public static IEnumerable<PieceMesh> Maskers(IEnumerable<PieceMesh> present, int innerLayer)
        => present.Where(p => p.MasksUnder && p.Piece.Layer > innerLayer);

    // =================================================================================================================
    // Assembly (spec 5.5)
    // =================================================================================================================

    /// <summary>Spec 5.5's entry: the look's one skinned mesh at <paramref name="lod"/>.</summary>
    public BodyArrays Assemble(LookRecipe look, BaseMesh baseMesh, IReadOnlyList<PieceMesh> pieces, int lod)
        => Assemble(look, baseMesh, pieces, lod, out _);

    /// <summary>As <see cref="Assemble(LookRecipe, BaseMesh, IReadOnlyList{PieceMesh}, int)"/>, with the notices this
    /// call produced that this assembler has not produced before (the engine logs each once, spec 4.6).</summary>
    public BodyArrays Assemble(LookRecipe look, BaseMesh baseMesh, IReadOnlyList<PieceMesh> pieces, int lod,
                               out IReadOnlyList<string> notices)
        => Assemble(look, baseMesh, pieces, lod, out notices, out _);

    /// <summary>As above, also saying where each output vertex came from (<see cref="AssemblySources"/>).</summary>
    public BodyArrays Assemble(LookRecipe look, BaseMesh baseMesh, IReadOnlyList<PieceMesh> pieces, int lod,
                               out IReadOnlyList<string> notices, out AssemblySources sources)
    {
        var ordered = InLookOrder(look, baseMesh, pieces);
        var list = new List<string>();
        var arrays = Build(look, baseMesh, ordered, ordered, lod, list, armsOnly: false, out sources);
        var budgets = Kit.Budgets.LookVerts;
        if (lod < budgets.Count && arrays.Positions.Length > budgets[lod])
            list.Add(string.Create(CultureInfo.InvariantCulture,
                $"[people] look {look.MeshKey:x16} LOD{lod} has {arrays.Positions.Length} vertices, over its budget {budgets[lod]}"));
        notices = list.Where(n => _noticed.TryAdd(n, 0)).ToArray();
        return WithNotices(arrays, list);
    }

    /// <summary>
    /// The first-person arms (D37, spec 5.3's last paragraph): the base body and every piece whose first-person cell is
    /// show, assembled with the masks recomputed AMONG THOSE PIECES ONLY (so hiding the torso shell never leaves a hole
    /// in the upper arm it had masked), then cut to every triangle whose three vertices are weighted most to an arm chain
    /// joint. The caller caches it under the look's MeshKey plus ":arms" (spec 5.3).
    /// </summary>
    public BodyArrays ArmSubset(LookRecipe look, BaseMesh baseMesh, IReadOnlyList<PieceMesh> pieces, int lod)
        => ArmSubset(look, baseMesh, pieces, lod, out _);

    /// <summary>As above, with each output vertex's source; a piece index here is into look.Pieces, as in Assemble.</summary>
    public BodyArrays ArmSubset(LookRecipe look, BaseMesh baseMesh, IReadOnlyList<PieceMesh> pieces, int lod, out AssemblySources sources)
    {
        var ordered = InLookOrder(look, baseMesh, pieces);
        var shown = ordered.Where(p => p.FirstPerson).ToArray();
        var arrays = Build(look, baseMesh, shown, shown, lod, new List<string>(), armsOnly: true, out var local);
        // Build numbers the pieces it drew; map them back to their place in the look.
        var index = shown.Select(p => ordered.ToList().IndexOf(p)).ToArray();
        sources = new AssemblySources(local.Mesh.Select(m => m < 0 ? -1 : index[m]).ToArray(), local.Vertex);
        return arrays;
    }

    /// <summary>
    /// The rig and solver of a look (spec 5.5 step 6): built from the BASE body's own rest at LOD0 (the rig keeps LOD0's,
    /// CBS 5.1), never from the assembled rest, so a helm or a plume never moves a joint, a crouch or a support sample.
    /// The assembled rest is for what sits ON the figure: the apex, the nameplate and the dev marker.
    /// </summary>
    public BodyRig Rig(BaseMesh baseMesh)
    {
        ArgumentNullException.ThrowIfNull(baseMesh);
        return BodyRig.Build(baseMesh.Recipe, baseMesh.Lod(0).Rest, Config);
    }

    /// <summary>The pieces of <paramref name="pieces"/> that the look lists, in the look's order (spec 5.5 step 3), each
    /// matched by (id, material, placement), so the order the caller happens to hand them in can never reach the mesh.</summary>
    private static IReadOnlyList<PieceMesh> InLookOrder(LookRecipe look, BaseMesh baseMesh, IReadOnlyList<PieceMesh> pieces)
    {
        ArgumentNullException.ThrowIfNull(look);
        ArgumentNullException.ThrowIfNull(baseMesh);
        ArgumentNullException.ThrowIfNull(pieces);
        if (baseMesh.Race != look.Race || baseMesh.Build != look.Build || baseMesh.Head != look.Head)
            throw new ArgumentException($"the look is {look.Race}.{look.Build}.{look.Head} but the base body is {baseMesh.Race}.{baseMesh.Build}.{baseMesh.Head}", nameof(baseMesh));
        // Revision 3: a piece's recipe id names its race (for the four non-Planoman races), build and head, so a piece of
        // another race - built on another body and lattice - can never be concatenated here either.
        var prefix = PieceBuilder.RecipePrefix(look.Race, look.Build);
        static string Key(LookPiece p) => $"{p.PieceId}@{p.Material}#{p.Param}";
        var byKey = new Dictionary<string, PieceMesh>(StringComparer.Ordinal);
        foreach (var m in pieces) byKey.TryAdd(Key(m.Piece), m);
        var ordered = new List<PieceMesh>(look.Pieces.Count);
        foreach (var p in look.Pieces)
        {
            if (!byKey.TryGetValue(Key(p), out var m))
                throw new ArgumentException($"no mesh was handed in for the look's piece {Key(p)}", nameof(pieces));
            // A piece is meshed on its build's lattice and, when it reads the head, for one head (spec 5.2): its recipe id
            // names both (PieceBuilder.RecipeId), so a piece of another build or head can never be concatenated here.
            if (!m.Recipe.EnemyId.StartsWith($"{prefix}{look.Head}.", StringComparison.Ordinal) &&
                !m.Recipe.EnemyId.StartsWith($"{prefix}-.", StringComparison.Ordinal))
                throw new ArgumentException($"piece {Key(p)} was built as {m.Recipe.EnemyId}, not for the look's {look.Race}.{look.Build}.{look.Head}", nameof(pieces));
            if (m.Muted != look.Muted)
                throw new ArgumentException($"piece {Key(p)} was baked {(m.Muted ? "muted" : "unmuted")} but the look is {(look.Muted ? "muted" : "unmuted")} (D20, D29)", nameof(pieces));
            ordered.Add(m);
        }
        return ordered;
    }

    private BodyArrays Build(LookRecipe look, BaseMesh baseMesh, IReadOnlyList<PieceMesh> drawn, IReadOnlyList<PieceMesh> maskers,
                             int lod, List<string> notices, bool armsOnly, out AssemblySources sources)
    {
        var baseArrays = baseMesh.Lod(lod);
        var parts = new List<(PeopleMesh Mesh, PieceMesh? Piece, ulong[] Removed)>
        {
            (baseMesh, null, Removed(baseMesh, 0, maskers, lod)),
        };
        foreach (var p in drawn) parts.Add((p, p, Removed(p, p.Piece.Layer, maskers, lod)));

        var sub = Substitution(look, baseMesh.Recipe, notices);
        var slotCodeOf = new Dictionary<PieceMesh, byte>();
        foreach (var p in drawn)
            slotCodeOf[p] = p.Piece.EquipSlot.Length > 0 && SlotCodes.TryGetValue(p.Piece.EquipSlot, out var code) && !IsVillagerOnly(p.Piece)
                ? BodyMesher.Unorm8(code / 8f) : (byte)0;

        // Pass 1: which vertices survive (referenced by a kept triangle), in mesh order, so the output keeps the inputs'
        // vertex order and is a pure function of them.
        var armJoints = armsOnly ? ArmJointIndices(baseMesh.Recipe) : null;
        var kept = new List<(int Mesh, int[] Solid, int[] Flame)>();
        var total = 0;
        var maps = new int[parts.Count][];
        for (var m = 0; m < parts.Count; m++)
        {
            var a = parts[m].Mesh.Lod(lod);
            var removed = parts[m].Removed;
            var map = new int[a.Positions.Length];
            Array.Fill(map, -1);
            var solid = KeptTriangles(a.IndicesCcw, 0, removed, a, armJoints);
            var flame = KeptTriangles(a.FlameIndicesCcw, a.IndicesCcw.Length / 3, removed, a, armJoints);
            foreach (var v in solid.Concat(flame)) map[v] = 0;
            for (var v = 0; v < map.Length; v++)
                if (map[v] == 0) map[v] = total++;
            maps[m] = map;
            kept.Add((m, solid, flame));
        }

        var pos = new Vector3[total];
        var nor = new Vector3[total];
        var col = new Color[total];
        var c0 = new byte[total * 4];
        var c1 = new byte[total * 4];
        var bones = new int[total * 4];
        var weights = new float[total * 4];
        var srcMesh = new int[total];
        var srcVertex = new int[total];
        var solidOut = new List<int>();
        var flameOut = new List<int>();
        var flameVerts = new HashSet<int>();
        int massParts = 0, detailParts = 0, flameParts = 0;
        float buildMs = 0f;
        var clamps = new List<string>();
        var meshNotices = new List<string>();

        for (var m = 0; m < parts.Count; m++)
        {
            var (mesh, piece, _) = parts[m];
            var a = mesh.Lod(lod);
            var kinds = mesh.Kinds[lod]!;
            var bandIx = mesh.Bands[lod]!;
            var map = maps[m];
            for (var v = 0; v < map.Length; v++)
            {
                var o = map[v];
                if (o < 0) continue;
                srcMesh[o] = m - 1;
                srcVertex[o] = v;
                pos[o] = a.Positions[v];
                nor[o] = a.Normals[v];
                var c = a.Colors[v];
                var kind = (PeopleVertexKind)kinds[v];
                if (piece is null) c = sub.Base(kind, bandIx[v], c);
                else if (kind == PeopleVertexKind.Hair) c = sub.HairAt(c.A);
                else if (kind is PeopleVertexKind.Skin or PeopleVertexKind.Accent) c = sub.Feature(bandIx[v], c);
                col[o] = c;
                Array.Copy(a.Custom0, v * 4, c0, o * 4, 4);
                Array.Copy(a.Custom1, v * 4, c1, o * 4, 4);
                Array.Copy(a.Bones, v * 4, bones, o * 4, 4);
                Array.Copy(a.Weights, v * 4, weights, o * 4, 4);
                // Step 4, the people layout's flair mask: the armor glint's slot code on an armor piece's body, trim and
                // hum vertices; 0 on the base body, hair, villager-only pieces and every void vertex. Custom0.r (the hum
                // mask) is already right: 1.0 on hum swatches, 0 elsewhere (spec 5.2).
                c0[o * 4 + 3] = piece is not null && kind is PeopleVertexKind.Body or PeopleVertexKind.Trim or PeopleVertexKind.Hum
                    ? slotCodeOf[piece] : (byte)0;
            }
            foreach (var i in kept[m].Solid) solidOut.Add(map[i]);
            foreach (var i in kept[m].Flame) { flameOut.Add(map[i]); flameVerts.Add(map[i]); }
            massParts += a.Stats.MassParts;
            detailParts += a.Stats.DetailParts;
            flameParts += a.Stats.FlameParts;
            buildMs += a.Stats.BuildMs;
            clamps.AddRange(a.Stats.Clamps);
            meshNotices.AddRange(a.Stats.Notices);
        }

        // Step 6: the rest over the assembled vertices exactly as the mesher computes it for one recipe. People have no
        // tail and every piece is skinned to the body, so MassBounds and NonTailMassBounds are over every vertex too.
        // Revision 3 (D68, RV3R-24): the apex the nameplate and the dev marker stand on leaves out every vertex weighted
        // most to a Wing joint, so a Solteria's arches (0.30 tiles over her crown) never lift her name off her head. A
        // wingless body has no such vertex, so its apex is every vertex's, computed exactly as before.
        var bounds = BodyMesher.BoundsOf(pos);
        var wingJoints = WingJointIndices(baseMesh.Recipe);
        var apexY = total > 0 ? pos.Max(p => p.Y) : 0f;
        if (wingJoints.Count > 0)
        {
            var body = Enumerable.Range(0, total).Where(v => !wingJoints.Contains(DominantOf(bones, weights, v))).ToArray();
            if (body.Length > 0) apexY = body.Max(v => pos[v].Y);
        }
        var reach = total > 0 ? pos.Max(p => MathF.Sqrt(p.X * p.X + p.Z * p.Z)) : 0f;
        var support = total > 0
            ? BodyMesher.SupportSet(pos, bones, weights, v => !flameVerts.Contains(v), Config.Animation.Death.SupportSamples)
            : Array.Empty<SupportSample>();
        var br = baseMesh.Recipe;
        var stats = new BodyMeshStats(total, (solidOut.Count + flameOut.Count) / 3, baseArrays.Stats.Grid, massParts, detailParts,
                                      flameParts, baseArrays.Stats.Joints, buildMs, br.VisualSize > 0f ? apexY / br.VisualSize : 0f,
                                      br.HurtboxRadius > 0f ? reach / br.HurtboxRadius : 0f,
                                      clamps.Distinct(StringComparer.Ordinal).ToArray(),
                                      meshNotices.Distinct(StringComparer.Ordinal).ToArray());
        sources = new AssemblySources(srcMesh, srcVertex);
        return new BodyArrays
        {
            Positions = pos,
            Normals = nor,
            Colors = col,
            Custom0 = c0,
            Custom1 = c1,
            Bones = bones,
            Weights = weights,
            IndicesCcw = solidOut.ToArray(),
            FlameIndicesCcw = flameOut.ToArray(),
            Version = BodyMesher.LayoutVersion,
            Stats = stats,
            Rest = new BodyRestGeometry(apexY, bounds, bounds, bounds, support, 0f),
        };
    }

    private static BodyArrays WithNotices(BodyArrays a, List<string> extra)
    {
        if (extra.Count == 0) return a;
        a.Stats = a.Stats with { Notices = a.Stats.Notices.Concat(extra).Distinct(StringComparer.Ordinal).ToArray() };
        return a;
    }

    /// <summary>The union of the masks every eligible outer shell casts on one inner mesh (spec 5.3: a triangle is removed
    /// if ANY present outer shell removes it).</summary>
    private ulong[] Removed(PeopleMesh inner, int innerLayer, IReadOnlyList<PieceMesh> maskers, int lod)
    {
        var a = inner.Lod(lod);
        var bits = new ulong[(TriangleCount(a) + 63) / 64];
        foreach (var p in Maskers(maskers, innerLayer))
        {
            var m = MaskOf(p, inner, lod);
            for (var i = 0; i < bits.Length; i++) bits[i] |= m[i];
        }
        return bits;
    }

    private static int[] KeptTriangles(int[] idx, int firstTriangle, ulong[] removed, BodyArrays a, HashSet<int>? armJoints)
    {
        var kept = new List<int>(idx.Length);
        for (var t = 0; t < idx.Length / 3; t++)
        {
            var g = firstTriangle + t;
            if ((removed[g >> 6] & (1UL << (g & 63))) != 0) continue;
            if (armJoints is not null &&
                !(armJoints.Contains(Dominant(a, idx[3 * t])) && armJoints.Contains(Dominant(a, idx[3 * t + 1])) &&
                  armJoints.Contains(Dominant(a, idx[3 * t + 2]))))
                continue;
            kept.Add(idx[3 * t]);
            kept.Add(idx[3 * t + 1]);
            kept.Add(idx[3 * t + 2]);
        }
        return kept.ToArray();
    }

    /// <summary>The joint a vertex is weighted most to (ties: the first of its four slots, as the mesher sorts them).</summary>
    private static int Dominant(BodyArrays a, int v) => DominantOf(a.Bones, a.Weights, v);

    private static int DominantOf(int[] bones, float[] weights, int v)
    {
        var best = 0;
        for (var j = 1; j < 4; j++)
            if (weights[v * 4 + j] > weights[v * 4 + best]) best = j;
        return bones[v * 4 + best];
    }

    /// <summary>The joints of the base body's Wing bones (a Solteria's blades and tails, D94), by their index in its
    /// joint order, the index every skin weight refers to: what the apex leaves out. Empty on every wingless body.</summary>
    private static HashSet<int> WingJointIndices(BodyRecipe baseRecipe)
    {
        var set = new HashSet<int>();
        var wing = baseRecipe.Bones.Where(b => b.Role == BoneRole.Wing).Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
        if (wing.Count == 0) return set;
        var order = BodyRules.JointOrder(baseRecipe);
        for (var i = 0; i < order.Count; i++)
            if (BodyRules.TryParseJoint(order[i], out var bone, out _) && wing.Contains(bone)) set.Add(i);
        return set;
    }

    /// <summary>D37: the arm chain joints (arm.R.0-2 and arm.L.0-2) by their index in the base body's joint order, the
    /// index every skin weight of the base and of every piece refers to.</summary>
    private static HashSet<int> ArmJointIndices(BodyRecipe baseRecipe)
    {
        var order = BodyRules.JointOrder(baseRecipe);
        var set = new HashSet<int>();
        for (var i = 0; i < order.Count; i++)
            if (order[i].StartsWith("arm.", StringComparison.Ordinal)) set.Add(i);
        return set;
    }

    private static int TriangleCount(BodyArrays a) => (a.IndicesCcw.Length + a.FlameIndicesCcw.Length) / 3;

    private static int[] TriangleList(BodyArrays a)
        => a.FlameIndicesCcw.Length == 0 ? a.IndicesCcw : a.IndicesCcw.Concat(a.FlameIndicesCcw).ToArray();

    /// <summary>Spec 3.1.8: faction.* and prop.* are villager-only; they carry no glint whatever slot they sit in.</summary>
    private static bool IsVillagerOnly(LookPiece p)
        => p.PieceId.StartsWith("faction.", StringComparison.Ordinal) || p.PieceId.StartsWith("prop.", StringComparison.Ordinal);

    /// <summary>D37: a kit piece's own cell; a piece the kit does not hold (the marked placeholder) takes its slot's
    /// default (show for UPPER_ARMS, FOREARMS, HANDS, WRIST and FINGER, spec 3.1.4), so a missing sleeve shows its miss
    /// in first person too.</summary>
    private bool FirstPersonOf(LookPiece p)
        => Kit.Pieces.TryGetValue(p.PieceId, out var kp)
            ? kp.FirstPerson
            : p.Slot is "UPPER_ARMS" or "FOREARMS" or "HANDS" or "WRIST" or "FINGER" || p.PieceId == "placeholder.wrist";

    // =================================================================================================================
    // Key substitution (spec 5.5 step 2, D19, D20, D71)
    // =================================================================================================================

    /// <summary>The base part's region: the part id with its side dropped ("arm.R" is an arm).</summary>
    internal static PeopleVertexKind RegionOf(string partId)
    {
        var id = partId.EndsWith(".R", StringComparison.Ordinal) || partId.EndsWith(".L", StringComparison.Ordinal) ? partId[..^2] : partId;
        return id switch
        {
            "torso" => PeopleVertexKind.Torso, "neck" => PeopleVertexKind.Neck, "head" => PeopleVertexKind.Head,
            "eye" => PeopleVertexKind.Eye, "arm" => PeopleVertexKind.Arm, "hand" => PeopleVertexKind.Hand,
            "leg" => PeopleVertexKind.Leg, "foot" => PeopleVertexKind.Foot, _ => PeopleVertexKind.Other,
        };
    }

    /// <summary>
    /// Revision 3 (spec 5.5, fact 92): a base vertex's kind from its owning part. Only a part baked in one of the three
    /// key swatches is substituted, because only a key can be decoded (fact 92: three keys solved in RGB); its region is
    /// its id's when the part is one of the 8 region parts, else the region of the joint it rides (or its bone's first
    /// joint) - spine, wing and wingtail torso; neck, head and jaw head; the upper arm and forearm arm; the wrist hand;
    /// the thigh and shin leg; the ankle foot - so G's jaw, ears, trapezius and deltoids and a race's muzzle, cranium
    /// and toes take the look's skin or underlayer at their band instead of showing the raw key. A part in any other
    /// swatch keeps its baked colour: the eyes as Eye (as ever), every fixed anatomy colour (claws, nails, the Solteria
    /// armature) as Other. Revision 2's base has only the 8 region parts, in key swatches but for the eyes, so every one
    /// of its vertices reads exactly as before.
    /// </summary>
    internal static PeopleVertexKind BaseKindOf(PartDef part)
    {
        var byId = RegionOf(part.Id);
        if (!KitCatalog.KeySwatches.Contains(part.Swatch, StringComparer.Ordinal))
            return byId == PeopleVertexKind.Eye ? PeopleVertexKind.Eye : PeopleVertexKind.Other;
        if (byId != PeopleVertexKind.Other) return byId;
        var joint = part.Rides ?? (part.Bone is { } bone ? BodyRules.JointId(bone, 0) : null);
        return joint is null ? PeopleVertexKind.Other : RegionOfJoint(joint);
    }

    /// <summary>The region a joint's riders belong to (spec 5.5 revision 3's table).</summary>
    internal static PeopleVertexKind RegionOfJoint(string joint)
    {
        if (!BodyRules.TryParseJoint(joint, out var bone, out var k)) return PeopleVertexKind.Other;
        if (bone is "spine" || bone.StartsWith("wing.", StringComparison.Ordinal) || bone.StartsWith("wingtail.", StringComparison.Ordinal))
            return PeopleVertexKind.Torso;
        if (bone is "neck" or "head" or "jaw") return PeopleVertexKind.Head;
        if (bone.StartsWith("arm.", StringComparison.Ordinal)) return k >= 2 ? PeopleVertexKind.Hand : PeopleVertexKind.Arm;
        if (bone.StartsWith("leg.", StringComparison.Ordinal)) return k >= 2 ? PeopleVertexKind.Foot : PeopleVertexKind.Leg;
        return PeopleVertexKind.Other;
    }

    /// <summary>Spec 5.5 step 2's bands: head and neck HEAD, torso TORSO, arm UPPER_ARMS, hand HANDS, leg LEGS, foot
    /// FEET. The eye keeps its colour and has no band.</summary>
    internal static string? BandOfRegion(PeopleVertexKind region) => region switch
    {
        PeopleVertexKind.Head or PeopleVertexKind.Neck => "HEAD",
        PeopleVertexKind.Torso => "TORSO",
        PeopleVertexKind.Arm => "UPPER_ARMS",
        PeopleVertexKind.Hand => "HANDS",
        PeopleVertexKind.Leg => "LEGS",
        PeopleVertexKind.Foot => "FEET",
        _ => null,
    };

    internal static PeopleVertexKind SurfaceOf(string swatch) => swatch switch
    {
        "body" => PeopleVertexKind.Body, "trim" => PeopleVertexKind.Trim, "hum" => PeopleVertexKind.Hum,
        "void" => PeopleVertexKind.Void, "hair" => PeopleVertexKind.Hair, "tabard" => PeopleVertexKind.Tabard,
        "emblem" => PeopleVertexKind.Emblem, PieceBuilder.MissSwatch or PieceBuilder.MissDarkSwatch => PeopleVertexKind.Miss,
        "skin" => PeopleVertexKind.Skin, "accent" => PeopleVertexKind.Accent, "fixed" => PeopleVertexKind.Fixed,
        _ => PeopleVertexKind.Other,
    };

    private byte BandIndex(string? slot)
    {
        if (slot is null) return NoBand;
        for (var i = 0; i < Kit.VisualSlots.Count && i < NoBand; i++)
            if (Kit.VisualSlots[i] == slot) return (byte)i;
        return NoBand;
    }

    /// <summary>The three key colours of the base row as linear-algebra columns, and the look's three substitutes in
    /// every band, solved once per assembly.</summary>
    private Substitutes Substitution(LookRecipe look, BodyRecipe baseRecipe, List<string> notices)
    {
        string Tone(IReadOnlyList<string> tones, int i, string what)
        {
            if (i >= 0 && i < tones.Count) return tones[i];
            notices.Add($"[people] {what} tone {i} is not in {KitCatalog.FileName} (it has {tones.Count}); drawn in the miss colour (D21)");
            return Palette.Flair.Miss;
        }
        // Revision 3 (D103): a race's look indexes the race's own skin ramp and accent ramp; Planoman's block restates no
        // tones, so it reads the root ramp exactly as before. An unknown race is drawn with Planoman's ramps (the look
        // functions have already reported it; assembly never throws for data). Hair is Planoman's alone (every other race
        // is hairless), so it always reads the root's.
        var tones = Kit.Races.TryGetValue(look.Race, out var race) && race.InvalidReason is null ? race.Tones : null;
        var skin = Tone(tones?.Skin ?? Kit.SkinTones, look.SkinTone, "skin");
        var hair = Tone(Kit.HairTones, look.HairTone, "hair");
        // The accent is optional: a race without one (the Solteria, Planoman) has AccentTone -1, and a feature vertex
        // keyed accent on such a body takes the skin tone - an absence, not a miss (D21). An index out of the ramp is a
        // miss, shown and noticed like a bad skin index.
        var accent = look.AccentTone >= 0 ? Tone(tones?.Accent ?? Array.Empty<string>(), look.AccentTone, "accent") : skin;
        string shoe;
        if (Palette.Materials.TryGetValue("leather", out var leather)) shoe = leather.Hex;
        else
        {
            notices.Add("[people] material-palette.json has no 'leather'; the painted shoe is drawn in the miss colour (D21)");
            shoe = Palette.Flair.Miss;
        }
        // D20: the shoe is the one substituted colour that is NOT identity, so a villager's is muted here. The underlayer
        // tint arrives already muted (NpcLook step 6); the skin and hair tones are identity and are never muted (they are
        // authored at saturation 0.43 or less, TonesAreQuiet, so a villager still stays under 0.45 everywhere).
        if (look.Muted) shoe = RoleTints.Mute(shoe, Muted);
        return new Substitutes(this, baseRecipe, skin, look.UnderlayerTint, shoe, hair, accent);
    }

    private sealed class Substitutes
    {
        // Rows of the inverse of the key matrix whose columns are the skin, under and shoe keys (sRGB, as baked).
        private readonly double[,] _inv;
        private readonly Color[] _skin, _under, _shoe, _accent;
        private readonly Color _hair;
        private readonly int _bands;

        // Revision 3 (D103): a feature piece's two keys exactly as PieceBuilder bakes them (byte / 255), and the line
        // between them, which every blend the mesher lerps lies on.
        private static readonly Color FeatureSkinKey = KeyHex(PieceBuilder.SkinKeyHex);
        private static readonly Color FeatureAccentKey = KeyHex(PieceBuilder.AccentKeyHex);

        public Substitutes(LookAssembler a, BodyRecipe baseRecipe, string skin, string under, string shoe, string hair)
            : this(a, baseRecipe, skin, under, shoe, hair, skin)
        {
        }

        public Substitutes(LookAssembler a, BodyRecipe baseRecipe, string skin, string under, string shoe, string hair, string accent)
        {
            var keys = new[] { "skin", "under", "shoe" };
            var m = new double[3, 3];
            for (var k = 0; k < 3; k++)
            {
                var c = KeyColour(baseRecipe, keys[k]);
                m[0, k] = c.R; m[1, k] = c.G; m[2, k] = c.B;
            }
            _inv = Invert(m);
            _bands = a.Kit.VisualSlots.Count;
            _skin = new Color[_bands + 1];
            _under = new Color[_bands + 1];
            _shoe = new Color[_bands + 1];
            _accent = new Color[_bands + 1];
            for (var b = 0; b <= _bands; b++)
            {
                // D19: each substitute is multiplied in HSV value by the band of the vertex's region; index _bands is
                // "no band" (unbanded), which no substituted region uses but which keeps the lookup total.
                var k = b < _bands && a.Palette.ValueBands.TryGetValue(a.Kit.VisualSlots[b], out var band) ? band : 1.0;
                _skin[b] = ToColor(LookColor.FromHex(skin).ScaleValue(k));
                _under[b] = ToColor(LookColor.FromHex(under).ScaleValue(k));
                _shoe[b] = ToColor(LookColor.FromHex(shoe).ScaleValue(k));
                _accent[b] = ToColor(LookColor.FromHex(accent).ScaleValue(k));
            }
            var hb = a.Palette.ValueBands.TryGetValue("HEAD", out var hk) ? hk : 1.0;
            _hair = ToColor(LookColor.FromHex(hair).ScaleValue(hb));
        }

        /// <summary>A key colour exactly as the base recipe carries it, i.e. exactly what the mesher lerped between
        /// (byte / 255, the authored key, KeysSurviveTheResolver), so the solve inverts the very blend that made the
        /// vertex colour and a key edit in the kit can never leave the solver decoding the old keys.</summary>
        private static Color KeyColour(BodyRecipe baseRecipe, string key)
            => baseRecipe.Palette.TryGetValue(key, out var sw)
                ? sw.Srgb
                : throw new InvalidOperationException($"{baseRecipe.EnemyId} has no '{key}' key swatch; the key substitution cannot decode it (spec 3.1.1)");

        /// <summary>A base vertex: substituted when its region is a skin, underlayer or shoe region, else untouched (the
        /// eyes keep their colour). Alpha, the baked AO, is never touched.</summary>
        public Color Base(PeopleVertexKind region, byte band, Color c)
        {
            if (region is PeopleVertexKind.Other or PeopleVertexKind.Eye) return c;
            var (ws, wu, wf) = Weights(c);
            var b = band < _bands ? band : _bands;
            var s = _skin[b]; var u = _under[b]; var f = _shoe[b];
            return new Color((float)(ws * s.R + wu * u.R + wf * f.R), (float)(ws * s.G + wu * u.G + wf * f.G),
                             (float)(ws * s.B + wu * u.B + wf * f.B), c.A);
        }

        public Color HairAt(float ao) => new(_hair.R, _hair.G, _hair.B, ao);

        /// <summary>
        /// A feature piece's vertex (spec 5.5 revision 3, D103): its colour lies on the line between the skin key and the
        /// accent key (the mesher only lerps swatch colours, so a gradient from the crest's root to its fire tips is a
        /// blend of the two), so the skin key's weight is the projection of (colour - accent key) onto (skin key -
        /// accent key), clamped to [0, 1]; the vertex becomes that blend of the look's skin and accent tones at the
        /// piece's slot band. Alpha, the baked AO, is never touched.
        /// </summary>
        public Color Feature(byte band, Color c)
        {
            var w = FeatureSkinWeight(c);
            var b = band < _bands ? band : _bands;
            var s = _skin[b];
            var t = _accent[b];
            return new Color((float)(w * s.R + (1 - w) * t.R), (float)(w * s.G + (1 - w) * t.G), (float)(w * s.B + (1 - w) * t.B), c.A);
        }

        /// <summary>The skin key's weight in a feature vertex's colour (raw: not clamped), the solve <see cref="Feature"/>
        /// uses; the test reads it to show the two keys decode exactly.</summary>
        public static double FeatureSkinWeightRaw(Color c)
        {
            double dr = FeatureSkinKey.R - FeatureAccentKey.R, dg = FeatureSkinKey.G - FeatureAccentKey.G, db = FeatureSkinKey.B - FeatureAccentKey.B;
            double er = c.R - FeatureAccentKey.R, eg = c.G - FeatureAccentKey.G, eb = c.B - FeatureAccentKey.B;
            return (er * dr + eg * dg + eb * db) / (dr * dr + dg * dg + db * db);
        }

        private static double FeatureSkinWeight(Color c) => Math.Clamp(FeatureSkinWeightRaw(c), 0, 1);

        private static Color KeyHex(string hex)
        {
            var c = LookColor.FromHex(hex);
            static float B(double v) => (float)Math.Round(v * 255.0) / 255f;
            return new Color(B(c.R), B(c.G), B(c.B), 1f);
        }

        /// <summary>The blend weights of the three keys in a meshed colour: the 3x3 key system solved, each weight clamped
        /// to [0, 1] and the three renormalised (spec 5.5 step 2). The mesher only ever lerps key colours (region soft
        /// edges, fillet blends), so the raw solution is already a convex combination; the clamp only absorbs float
        /// rounding.</summary>
        public (double Skin, double Under, double Shoe) Weights(Color c)
        {
            var (s, u, f) = RawWeights(c);
            s = Math.Clamp(s, 0, 1); u = Math.Clamp(u, 0, 1); f = Math.Clamp(f, 0, 1);
            var sum = s + u + f;
            return sum > 1e-9 ? (s / sum, u / sum, f / sum) : (1, 0, 0);
        }

        public (double Skin, double Under, double Shoe) RawWeights(Color c)
            => (_inv[0, 0] * c.R + _inv[0, 1] * c.G + _inv[0, 2] * c.B,
                _inv[1, 0] * c.R + _inv[1, 1] * c.G + _inv[1, 2] * c.B,
                _inv[2, 0] * c.R + _inv[2, 1] * c.G + _inv[2, 2] * c.B);

        private static Color ToColor(LookColor c) => new((float)c.R, (float)c.G, (float)c.B, 1f);

        private static double[,] Invert(double[,] m)
        {
            var det = m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1])
                    - m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0])
                    + m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]);
            if (Math.Abs(det) < 1e-6)
                throw new InvalidOperationException($"the base palette's skin, under and shoe keys are not linearly independent (det {det}); the key substitution cannot decode them (spec 3.1.1)");
            var r = new double[3, 3];
            r[0, 0] = (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1]) / det;
            r[0, 1] = (m[0, 2] * m[2, 1] - m[0, 1] * m[2, 2]) / det;
            r[0, 2] = (m[0, 1] * m[1, 2] - m[0, 2] * m[1, 1]) / det;
            r[1, 0] = (m[1, 2] * m[2, 0] - m[1, 0] * m[2, 2]) / det;
            r[1, 1] = (m[0, 0] * m[2, 2] - m[0, 2] * m[2, 0]) / det;
            r[1, 2] = (m[0, 2] * m[1, 0] - m[0, 0] * m[1, 2]) / det;
            r[2, 0] = (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]) / det;
            r[2, 1] = (m[0, 1] * m[2, 0] - m[0, 0] * m[2, 1]) / det;
            r[2, 2] = (m[0, 0] * m[1, 1] - m[0, 1] * m[1, 0]) / det;
            return r;
        }
    }

    /// <summary>The recovered key weights of one meshed base colour (KeysDecodeExactly reads the raw solution through
    /// this, so the test checks the very solver the assembly uses).</summary>
    public (double Skin, double Under, double Shoe) KeyWeights(BaseMesh baseMesh, Color meshed, bool raw)
    {
        ArgumentNullException.ThrowIfNull(baseMesh);
        var s = new Substitutes(this, baseMesh.Recipe, "#000000", "#000000", "#000000", "#000000");
        return raw ? s.RawWeights(meshed) : s.Weights(meshed);
    }

    /// <summary>The skin key's weight recovered from one meshed feature-piece colour (revision 3's two-key decode, raw:
    /// unclamped), read through the very solve the assembly uses; the accent's is one minus it.</summary>
    public static double FeatureKeyWeight(Color meshed) => Substitutes.FeatureSkinWeightRaw(meshed);
}
