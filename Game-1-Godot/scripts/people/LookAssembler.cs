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

    // ---- revision 4 (F2d; spec 5.12.1, 5.12.3, 5.12.4): the detail levels, the topology and the surface inputs ------

    /// <summary>
    /// The levels a people mesh may hold, by their <c>lods</c> mask letters (GearGrammar.MaskLetters), in LEVEL-INDEX
    /// order: "0", "1" and "2" are the three slots of <see cref="Lods"/> (index 0-2, exactly as before), "h" is LOD-H
    /// (cell / 2, index 3) and "v" is LOD-V (cell / 4, index 4). One index space, so a mask key, a chart and an
    /// assembly name a level the same way everywhere; LOD0-LOD2 keep their old indices, so every legacy key and byte
    /// stays where it was.
    /// </summary>
    public static readonly IReadOnlyList<string> LevelLetters = ["0", "1", "2", "h", "v"];

    /// <summary>The level index of a level letter (0-4), or an exception naming the letters a people mesh has.</summary>
    public static int LevelIndex(string level)
    {
        var i = GearGrammar.IndexOf(LevelLetters, level ?? "");
        return i >= 0 ? i : throw new ArgumentException($"'{level}' is not a people level; the levels are {string.Join(", ", LevelLetters)} (spec 5.12.1)", nameof(level));
    }

    /// <summary>
    /// One detail level's mesh (LOD-H or LOD-V): the one-level VARIANT recipe it was meshed from (F2c's <c>.h</c> or
    /// <c>.v</c> recipe, its own hash, so a mask it casts is keyed apart from LOD0's), its arrays, the kind and band bytes
    /// per vertex and its measured facet error, exactly the fields a LOD0 slot holds (spec 5.12.1: "a separate cache
    /// entry with its own hash").
    /// </summary>
    public sealed record LevelSlot(BodyRecipe Recipe, BodyArrays Arrays, byte[] Kinds, byte[] Bands, float Epsilon);

    private readonly ConcurrentDictionary<string, LevelSlot> _detailLevels = new(StringComparer.Ordinal);

    /// <summary>The arrays at a level letter: "0"-"2" are <see cref="Lod(int)"/>; "h" and "v" are the detail slots
    /// (review 2: "PeopleMesh.Lod accepts h and v"), or an exception naming the level that was never meshed.</summary>
    public BodyArrays Lod(string level) => LevelArrays(LevelIndex(level));

    /// <summary>The LOD-H or LOD-V slot, or null when that level was never meshed.</summary>
    public LevelSlot? LevelOf(string level)
        => level is "h" or "v" ? _detailLevels.GetValueOrDefault(level) : throw new ArgumentException($"'{level}' is not a detail level (h or v)", nameof(level));

    /// <summary>Fills the LOD-H or LOD-V slot, once (LookAssembler.MeshLevel). A second fill is refused: a level is a
    /// pure function of its variant recipe, so a different second mesh would be a caller's bug, never a refresh.</summary>
    public void SetLevel(string level, LevelSlot slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        if (level is not ("h" or "v")) throw new ArgumentException($"'{level}' is not a detail level (h or v); LOD0-LOD2 come with the mesh", nameof(level));
        if (slot.Kinds.Length != slot.Arrays.Positions.Length || slot.Bands.Length != slot.Arrays.Positions.Length)
            throw new ArgumentException($"{Recipe.EnemyId} {level}: the kind and band bytes must have one entry per vertex (spec 5.5)", nameof(slot));
        if (!_detailLevels.TryAdd(level, slot))
            throw new InvalidOperationException($"{Recipe.EnemyId} already holds a level-{level} mesh");
    }

    internal BodyArrays LevelArrays(int li) => li <= 2 ? Lod(li) : Slot(li).Arrays;
    internal byte[] LevelKinds(int li) => li <= 2 ? Kinds[li]! : Slot(li).Kinds;
    internal byte[] LevelBands(int li) => li <= 2 ? Bands[li]! : Slot(li).Bands;
    internal float LevelEpsilon(int li) => li <= 2 ? Epsilon[li] : Slot(li).Epsilon;
    internal BodyRecipe LevelRecipe(int li) => li <= 2 ? Recipe : Slot(li).Recipe;

    private LevelSlot Slot(int li)
    {
        if (li is < 0 or > 4) throw new ArgumentOutOfRangeException(nameof(li), li, "a people level index is 0-4");
        var letter = LevelLetters[li];
        return _detailLevels.TryGetValue(letter, out var s)
            ? s
            : throw new ArgumentException($"{Recipe.EnemyId} has no level-{letter} mesh; mesh its variant (LookAssembler.MeshLevel) before assembling at that level");
    }

    private readonly ConcurrentDictionary<string, PeopleMeshTopology> _topology = new(StringComparer.Ordinal);

    /// <summary>The mesher's per-vertex side of a level (which part owns each vertex, the second part, d1 and d2,
    /// where DETAIL starts and the cell), recorded when the level is meshed; null when it was not (a mesh read back
    /// from the disk cache), in which case the chart re-meshes once to recover it.</summary>
    public PeopleMeshTopology? TopologyOf(string level) => _topology.GetValueOrDefault(level);

    internal void SetTopology(string level, PeopleMeshTopology topology) => _topology.TryAdd(level, topology);

    private readonly ConcurrentDictionary<string, DetailInputs> _inputs = new(StringComparer.Ordinal);

    /// <summary>
    /// The surface inputs of one level, handed in by whoever placed the detail (the armor and held builders, AR2b's
    /// exposure; F2b's DetailBuilder records): the asset's published EDGE polylines in this mesh's frame (at most
    /// SurfaceChart.MaxEdgesPerAsset) and the INK region records this mesh wants at this level. A legacy kit piece has
    /// neither, and draws no edge band and no region. Set before the level's chart is first built (the chart is cached
    /// with the mesh, spec 5.12.4); a later set is refused rather than silently ignored.
    /// </summary>
    public void SetDetailInputs(string level, IReadOnlyList<SurfaceChart.EdgeLine> edges, IReadOnlyList<InkRegion> records)
    {
        ArgumentNullException.ThrowIfNull(edges);
        ArgumentNullException.ThrowIfNull(records);
        LevelIndex(level);
        if (Charts.Keys.Any(k => k.Level == level))
            throw new InvalidOperationException($"{Recipe.EnemyId} level {level}: its chart is already built; hand the detail inputs in before the first assembly");
        _inputs[level] = new DetailInputs(edges, records);
    }

    /// <summary>The level's surface inputs (none for a legacy piece).</summary>
    public DetailInputs InputsOf(string level) => _inputs.GetValueOrDefault(level) ?? DetailInputs.None;

    /// <summary>
    /// The charts built for this mesh (LookAssembler.ChartOf fills it), by level letter AND the detail library the
    /// assembler read: a chart's family bytes, pattern period and finish depend on that library, so two assemblers with
    /// two libraries (the game has one; tests and the headless probe build several) can never be served each other's
    /// chart from a mesh they share. The library is compared by reference: a library is immutable once loaded, and a
    /// reload is a new object, so a reloaded library re-charts instead of reading a stale family.
    /// </summary>
    internal ConcurrentDictionary<(string Level, GearDetailsConfig? Library), Lazy<LookAssembler.ChartEntry>> Charts { get; } = new(ChartKeyComparer.Instance);

    private sealed class ChartKeyComparer : IEqualityComparer<(string Level, GearDetailsConfig? Library)>
    {
        public static readonly ChartKeyComparer Instance = new();
        public bool Equals((string Level, GearDetailsConfig? Library) a, (string Level, GearDetailsConfig? Library) b)
            => string.Equals(a.Level, b.Level, StringComparison.Ordinal) && ReferenceEquals(a.Library, b.Library);
        public int GetHashCode((string Level, GearDetailsConfig? Library) k)
            => HashCode.Combine(StringComparer.Ordinal.GetHashCode(k.Level), k.Library is null ? 0 : System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(k.Library));
    }
}

/// <summary>The mesher's per-vertex side of one meshed level of a people mesh (spec 5.12.3; BodyMesher.MeshReport's
/// arrays, copied out): the owning part, the second-nearest MASS part (-1 for none and for DETAIL), d1 and d2 in plan
/// units (NaN on DETAIL), the first DETAIL vertex and the level's cell in plan units.</summary>
public sealed record PeopleMeshTopology(int[] VertexPart, int[] VertexSecond, float[] D1, float[] D2, int MassVertexCount, float CellPlan);

/// <summary>A level's surface inputs (<see cref="PeopleMesh.SetDetailInputs"/>).</summary>
public sealed record DetailInputs(IReadOnlyList<SurfaceChart.EdgeLine> Edges, IReadOnlyList<InkRegion> Records)
{
    public static DetailInputs None { get; } = new([], []);
}

/// <summary>
/// The people assembly's switches (spec 5.12.4, 5.12.6; review 2 RV4R2-15). <see cref="LegacyBytes"/> is F2d's
/// legacy-bytes switch: the assembly with the finish rewrite and the channels left out, whose <c>Core.ComputeHash()</c>
/// F2f's <c>people --legacy-bytes</c> prints (T83), so a layered look's un-rewritten bytes stay comparable.
/// <see cref="Exposure"/> names, per mesh, the published edges Core's coverage algebra found exposed (AR2b, D177); left
/// null, every edge a mesh publishes is exposed (a lone asset on a stand: nothing covers its edges).
/// </summary>
public sealed record PeopleAssemblyOptions
{
    public static PeopleAssemblyOptions Default { get; } = new();
    public bool LegacyBytes { get; init; }
    public Func<PeopleMesh, IReadOnlySet<string>>? Exposure { get; init; }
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

    /// <summary>
    /// Revision 4 (F2d): the shared detail library (gear-details.json and its extensions; PeopleConfigs.Details), which
    /// the people assembly reads for a tiered piece's finish (FinishRow), its field pattern (surfaces, patterns) and
    /// tail, a legacy piece's surface family (byMaterial) and the look's INK region cap. Null for a caller that
    /// predates the library: a legacy look then assembles exactly as before, and a tiered piece or an unmapped family
    /// is a notice, never a guess.
    /// </summary>
    public GearDetailsConfig? Details { get; init; }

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
        var (arrays, kinds, bands, eps, topology) = MeshAll(recipe, lods, _ => BaseClassifier());
        var mesh = new BaseMesh(race, build, head, recipe, Config, arrays, kinds, bands, eps);
        if (topology is { } t) mesh.SetTopology("0", t);
        return mesh;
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
        var (arrays, kinds, bands, eps, topology) = MeshAll(built.Recipe, lods, _ => PieceClassifier(piece));
        var mesh = new PieceMesh(piece, muted, masks, FirstPersonOf(piece), built.Recipe, Config, arrays, kinds, bands, eps);
        if (topology is { } t) mesh.SetTopology("0", t);
        return mesh;
    }

    /// <summary>A base vertex's kind and band: its part's region (<see cref="BaseKindOf"/>) and that region's band.</summary>
    private Func<int, PartDef, (byte Kind, byte Band)> BaseClassifier() => (v, part) =>
    {
        var kind = BaseKindOf(part);
        return ((byte)kind, BandIndex(BandOfRegion(kind)));
    };

    /// <summary>A piece vertex's kind and band: its part's swatch, and the piece's slot band (HEAD for hair).</summary>
    private Func<int, PartDef, (byte Kind, byte Band)> PieceClassifier(LookPiece piece)
    {
        var slotBand = BandIndex(piece.Slot);
        var headBand = BandIndex("HEAD");
        return (v, part) =>
        {
            var kind = SurfaceOf(part.Swatch);
            return ((byte)kind, kind == PeopleVertexKind.Hair ? headBand : slotBand);
        };
    }

    /// <summary>
    /// Revision 4 (spec 5.12.1; F2d): meshes one DETAIL LEVEL of a base body or piece - LOD-H ("h") or LOD-V ("v") -
    /// from its one-level variant recipe (F2c's <c>PeopleKit.BaseRecipe(race, build, head, level)</c> or the
    /// <c>PieceBuilder</c> level overload: <c>PieceLevels = 1</c>, the first cell c0/2 or c0/4, the same lattice origins),
    /// and fills <paramref name="mesh"/>'s slot with its arrays, the same kind and band bytes the LOD0 mesh carries, its
    /// facet error and its topology. The variant recipe is meshed at its first (only) cell; its own hash keys the masks
    /// it casts and receives at that level, so a LOD-H mask is never served a LOD0 one.
    /// </summary>
    public void MeshLevel(PeopleMesh mesh, string level, BodyRecipe variant)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(variant);
        if (level is not ("h" or "v")) throw new ArgumentException($"'{level}' is not a detail level (h or v)", nameof(level));
        if (variant.IsMiss) throw new InvalidOperationException($"{variant.EnemyId} resolved to MISS ({variant.MissReason}); a level needs its variant");
        var classify = mesh is PieceMesh pm ? PieceClassifier(pm.Piece) : BaseClassifier();
        var a = BodyMesher.Build(variant, Config, 0, _par, out var report);
        var k = new byte[a.Positions.Length];
        var b = new byte[a.Positions.Length];
        for (var v = 0; v < k.Length; v++)
        {
            var part = report.VertexPart[v];
            (k[v], b[v]) = part >= 0 && part < variant.Parts.Length ? classify(v, variant.Parts[part]) : ((byte)PeopleVertexKind.Other, NoBand);
        }
        var eps = FacetError(a, BodyMesher.MassField(variant, Config, false));
        mesh.SetLevel(level, new PeopleMesh.LevelSlot(variant, a, k, b, eps));
        mesh.SetTopology(level, TopologyOf(report));
    }

    private static PeopleMeshTopology TopologyOf(BodyMesher.MeshReport report)
        => new((int[])report.VertexPart.Clone(), (int[])report.VertexSecond.Clone(), (float[])report.VertexD1.Clone(),
               (float[])report.VertexD2.Clone(), report.MassVertexCount, report.Cell);

    private (BodyArrays?[], byte[]?[], byte[]?[], float[], PeopleMeshTopology?) MeshAll(
        BodyRecipe recipe, IReadOnlyList<int>? lods,
        Func<BodyMesher.MeshReport, Func<int, PartDef, (byte Kind, byte Band)>> classify)
    {
        PeopleMeshTopology? topology = null;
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
            // LOD0 is the one level of the three that carries people channels (spec 5.12.4); its topology is kept for
            // the chart, which reads it lazily on the first channel assembly. LOD1 and LOD2 keep today's layout.
            if (lod == 0) topology = TopologyOf(report);
        }
        return (arrays, kinds, bands, eps, topology);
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
        if (lod is < 0 or > 2) inner.Lod(lod);   // the old message for an LOD that is not one of the three
        return MaskAt(outer, inner, lod);
    }

    /// <summary>
    /// <see cref="MaskOf"/> at a LEVEL INDEX (0-2 the three LODs, exactly as before; 3 LOD-H and 4 LOD-V, F2d): keyed by
    /// the outer shell's recipe hash AT THAT LEVEL (its one-level variant's for LOD-H and LOD-V, a different hash), the
    /// level index and the rule's version, so a LOD-H mask and a LOD0 mask can never be served for each other.
    /// </summary>
    internal ulong[] MaskAt(PieceMesh outer, PeopleMesh inner, int li)
    {
        var key = PieceBuilder.MaskKey(outer.LevelRecipe(li).Hash, li, MaskVersion);
        return inner.Masks.GetOrAdd(key, _ => CutMask(outer, inner, li));
    }

    private ulong[] CutMask(PieceMesh outer, PeopleMesh inner, int lod)
    {
        var a = inner.LevelArrays(lod);
        outer.LevelArrays(lod);   // the outer shell must have been meshed at this LOD: its eps is measured on that mesh
        var eps = outer.LevelEpsilon(lod);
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
        if (lod is < 0 or > 2) baseMesh.Lod(lod);   // the old message for an LOD that is not one of the three
        var arrays = Build(look, baseMesh, ordered, ordered, lod, list, armsOnly: false, finish: true, out sources);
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
        if (lod is < 0 or > 2) baseMesh.Lod(lod);
        var arrays = Build(look, baseMesh, shown, shown, lod, new List<string>(), armsOnly: true, finish: true, out var local);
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
        // A tiered piece's key names its tier, stratum and ply too (F2d): two layered pieces that differ only there are
        // two meshes. An untiered piece's key is exactly the old one.
        static string Key(LookPiece p) => p.Tier > 0 ? $"{p.PieceId}@{p.Material}#{p.Param}#t{p.Tier}:{p.Stratum}:{p.Ply}" : $"{p.PieceId}@{p.Material}#{p.Param}";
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

    /// <summary>
    /// The assembly proper, at a LEVEL INDEX <paramref name="lod"/> (0-2 the three LODs; 3 LOD-H and 4 LOD-V, F2d). With
    /// <paramref name="finish"/> it also writes the finish of every TIERED piece (spec 5.12.6; <see cref="FinishOf"/>):
    /// CUSTOM0.g, CUSTOM0.b and CUSTOM1.a from FinishRow.For(shading class, tier) on the piece's body, trim and hum
    /// vertices (the surfaces baked in its material; hair, void, faction and miss vertices keep their bytes), and at
    /// LOD1 and LOD2 the field pattern's tail (API.md B4). An untiered piece is never touched, so a legacy look
    /// assembles byte for byte as before whatever <paramref name="finish"/> says (T83).
    /// </summary>
    private BodyArrays Build(LookRecipe look, BaseMesh baseMesh, IReadOnlyList<PieceMesh> drawn, IReadOnlyList<PieceMesh> maskers,
                             int lod, List<string> notices, bool armsOnly, bool finish, out AssemblySources sources)
    {
        var baseArrays = baseMesh.LevelArrays(lod);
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
            var a = parts[m].Mesh.LevelArrays(lod);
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
        var finishOf = new FinishBytes?[parts.Count];
        if (finish)
            for (var m = 1; m < parts.Count; m++)
                if (parts[m].Piece is { Piece.Tier: > 0 } tiered) finishOf[m] = FinishOf(tiered.Piece, lod, notices, look.Muted);

        // FW4w (JC3-7; D196, R6, T9): a muted (villager) look's FILM is muted like the rest of the look. The base body's
        // film vertices (a race anatomy part on a flame-class swatch: the Solteria's wing membranes) are in no key swatch,
        // so the substitution leaves them as baked (kind Other), and the race palette's anatomy swatches are identity in
        // the base recipe (the base is shared by every look of its race, build and head, muted or not, so it can never be
        // baked muted). The film is the one base colour that is neither identity nor a key and yet must follow the
        // villager rule, like the shoe above: it is muted here, per look, at assembly (MutedFilm: D20's transform, #7868B4
        // at saturation 0.42 to 0.23, its value then held so its light is no more than a player's film). Its GLOW is
        // kept (anatomy, not flair; R6's one exception, D196): the membrane material draws the muted colour, so the
        // villager's wings glow with less colour and never more light. A piece's
        // film needs nothing: a piece is baked muted (PieceBuilder.SurfaceSwatch). An unmuted look skips the set entirely.
        HashSet<int>? baseFilm = null;
        if (look.Muted && baseArrays.FlameIndicesCcw.Length > 0) baseFilm = [.. baseArrays.FlameIndicesCcw];
        var mutedFilm = new Dictionary<Color, Color>();

        for (var m = 0; m < parts.Count; m++)
        {
            var (mesh, piece, _) = parts[m];
            var a = mesh.LevelArrays(lod);
            var kinds = mesh.LevelKinds(lod);
            var bandIx = mesh.LevelBands(lod);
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
                if (piece is null)
                {
                    c = sub.Base(kind, bandIx[v], c);
                    if (baseFilm is not null && baseFilm.Contains(v)) c = MutedFilm(mutedFilm, c);
                }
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
                // Spec 5.12.6 (F2d): a tiered piece's finish is written here, never meshed, on the surfaces baked in its
                // material; at LOD1 and LOD2 its field pattern's tail rides the same bytes (API.md B4).
                if (finishOf[m] is { } fin && kind is PeopleVertexKind.Body or PeopleVertexKind.Trim or PeopleVertexKind.Hum)
                {
                    c0[o * 4 + 1] = fin.Rough;
                    c0[o * 4 + 2] = fin.Spec;
                    c1[o * 4 + 3] = fin.Metal;
                    if (fin.Ao < c.A) col[o] = new Color(c.R, c.G, c.B, fin.Ao);
                    // FW3b: the family's look as a mean at LOD1 and LOD2 (FamilyLookMean), so the swap does not pop.
                    if (fin.Look is { } famLook) col[o] = ApplyLook(col[o], famLook);
                }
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
        var a = inner.LevelArrays(lod);
        var bits = new ulong[(TriangleCount(a) + 63) / 64];
        foreach (var p in Maskers(maskers, innerLayer))
        {
            var m = MaskAt(p, inner, lod);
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

    /// <summary>FW4w (JC3-7): a base film vertex's colour as a villager's look shows it: the 8-bit colour the mesher baked
    /// (byte / 255, so the transform reads exactly the swatch's bytes) through the film row's MuteFilm - D20's muted
    /// transform (saturation x 0.55, capped at 0.45, hue kept), its value then lowered until the light the film gives off
    /// is no more than a player's (a paler colour of one value is a brighter light; MembraneRow.MuteFilm says why) - its
    /// alpha (the baked AO) untouched. Without a film row (a palette that lost it, D21) D20 alone. A film has one or two
    /// colours, so each is muted once per assembly (<paramref name="cache"/>, keyed by the opaque colour).</summary>
    private Color MutedFilm(Dictionary<Color, Color> cache, Color c)
    {
        var key = new Color(c.R, c.G, c.B, 1f);
        if (!cache.TryGetValue(key, out var muted))
        {
            static int B(float x) => Math.Clamp((int)MathF.Round(x * 255f), 0, 255);
            var hex = string.Create(CultureInfo.InvariantCulture, $"#{B(c.R):X2}{B(c.G):X2}{B(c.B):X2}");
            var mutedHex = Palette.Membranes.TryGetValue(MaterialPaletteConfig.FilmRow, out var film) ? film.MuteFilm(hex, Muted) : RoleTints.Mute(hex, Muted);
            var lc = LookColor.FromHex(mutedHex);
            muted = new Color((float)lc.R, (float)lc.G, (float)lc.B, 1f);
            cache[key] = muted;
        }
        return new Color(muted.R, muted.G, muted.B, c.A);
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
    // Revision 4 (F2d): the finish at assembly, the people assembly and its channels (spec 5.12.3-5.12.6; D168, D176,
    // D177; review 2 RV4R2-15, RV4R2-16; API.md R1-R3, B4)
    // =================================================================================================================
    //
    // WHY ASSEMBLY AND NOT MESHING. Everything here is a function of a piece that is already meshed and cached: the
    // finish is per (shading class, tier), the chart per (piece, level), the exposure per look (which other slots cover
    // an edge, D177), the region table per look (D176). So a tier change, a helmet swap or a new ornament record costs
    // a rewrite of bytes, never a re-mesh, and the mesher - shared with every enemy - is not touched (spec 10.7).

    /// <summary>One tiered piece's finish bytes at one level (CUSTOM0.g, CUSTOM0.b, CUSTOM1.a) and the ambient floor its
    /// field pattern's tail bakes into COLOR.a at LOD1 and LOD2 (1 elsewhere: no bake).</summary>
    private readonly record struct FinishBytes(byte Rough, byte Spec, byte Metal, float Ao)
    {
        /// <summary>FW3b: the family's look baked at LOD1 and LOD2 (see <see cref="FamilyLookMean"/>), or null (LOD0 and
        /// the detail levels, where the detail shader draws it, and every family without a look row).</summary>
        public FamilyLook? Look { get; init; }
    }

    /// <summary>FW3b: a family's look as a mean, in linear light: the tint the albedo is multiplied by, the colour seen in
    /// the cavities and the grain, and the share of the surface that shows it (cavity share times the pattern's mean hole
    /// depth, plus the grain's mean). <c>SatCap</c> is the HSV saturation the result is capped at, in sRGB: 1 (no cap)
    /// for a player's look, the muted rule's maxSaturation (0.45) for a villager's (D20 applied after the tint, D188).</summary>
    internal readonly record struct FamilyLook(float TintR, float TintG, float TintB, float CavR, float CavG, float CavB, float Share,
                                               float SatCap = 1f);

    /// <summary>The detail atlas (a tiered piece at LOD1 or LOD2 reads its tail): the process's one copy,
    /// DetailAtlas.Current, which the cache key and the GPU texture read too (JF), so every assembler shares it.</summary>
    private static readonly Lazy<byte[][]> AtlasLayers = new(() => DetailAtlas.Current, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>
    /// A tiered piece's finish (spec 5.12.6): FinishRow.For(the shading class of its material, its tier) - polish as
    /// roughness, specular and metal, never albedo (C8, C9). At LOD1 and LOD2 (API.md B4) the roughness also takes the
    /// Toksvig term of its field pattern's tail (DetailAtlas.TailOf through ToksvigRoughness, the one law the shader's
    /// fade uses), and COLOR.a the tail's occlusion by min, rescaled to the lite path's albedo-multiplied AO
    /// (albedo x mix(1, a, ao_strength), so an AO of 1 - (1 - occlusion) / ao_strength darkens it exactly by the tail's
    /// occlusion): the LOD0 to LOD1 swap at 20 tiles then changes nothing visible. A piece with no library, an unknown
    /// material or an unmapped pattern is a notice and keeps its meshed bytes: a finish is never guessed.
    /// </summary>
    private FinishBytes? FinishOf(LookPiece piece, int li, List<string> notices, bool muted = false)
    {
        if (Details is null)
        {
            notices.Add($"[people] piece {piece.PieceId} is tier {piece.Tier} but the assembler has no gear-details library; its finish is left as meshed (spec 5.12.6)");
            return null;
        }
        if (!Palette.Materials.TryGetValue(piece.Material, out var swatch))
        {
            notices.Add($"[people] piece {piece.PieceId} is tier {piece.Tier} in material '{piece.Material}', which material-palette.json does not hold; its finish is left as meshed (D21)");
            return null;
        }
        // FW1: the piece's surface family's own finish row when it has one (finishByFamily: a mail asset of steel reads
        // mail's response, rough and ring-shadowed, never the plate's polish), else its class's (spec 5.12.6).
        var (rough, spec, metal) = FinishRow.For(swatch.Mat, piece.Tier, Details, PieceFamily(piece));
        var ao = 1f;
        if (li is 1 or 2 && FieldPatternOf(piece, notices) is { } row)
        {
            var tail = DetailAtlas.TailOf(row, AtlasLayers.Value);
            rough = DetailAtlas.ToksvigRoughness(rough, tail.SlopeVariance);
            var k = Config.Mesher.Ao.Strength;
            ao = k > 0f ? Math.Clamp(1f - (1f - tail.Occlusion) / k, 0f, 1f) : 1f;
        }
        return new FinishBytes(BodyMesher.Unorm8(rough), BodyMesher.Unorm8(spec), BodyMesher.Unorm8(metal), ao)
        {
            Look = li is 1 or 2 ? FamilyLookMean(PieceFamily(piece), FieldPatternOf(piece, new List<string>()), muted) : null,
        };
    }

    /// <summary>
    /// FW3b (the owner's rule 2; material-palette.json pbr tint, cavity, cavityMix, grainPeriod, grainContrast): the MEAN of
    /// what the detail shader draws for a family's look, for the lite levels. At LOD-H and LOD0 the detail block tints the
    /// albedo, mixes the cavity colour into the pattern's cavities by the family's cavity share and draws the row grain in
    /// that colour, each band-limited so it filters (the atlas) or fades (the grain) to its mean; LOD1 and LOD2 carry no
    /// chart, so the same mean is baked into the vertex colour here (as F2d bakes the pattern's tail into roughness and
    /// AO), and the swap at 20 tiles changes nothing visible. The mean share is cavityMix x the pattern's mean hole depth
    /// (an atlas layer's 1 - B at its 1x1 mip, recovered from the tail's occlusion 1 - c (1 - B); an analytic profile's
    /// 1/2) plus grainContrast x 35/128 (the trough profile's mean, the shader's constant). Null for a family without a
    /// look (tint #FFFFFF, no cavity, no grain), which keeps its bytes exactly.
    ///
    /// <paramref name="muted"/> (a villager's look; the second pass of FW3b, after the review): D20's muted transform is
    /// applied AFTER the tint, as D188 keeps it (R6: "the villager muted transform is applied after every tint, and T9's
    /// saturation caps hold"). The piece's own colours were muted when it was baked, so muting the vertex colour again would
    /// mute the material twice; instead every colour the LOOK brings in - its tint and its cavity colour - takes the muted
    /// transform (RoleTints.Mute, saturation x 0.55 capped at 0.45, value and hue kept), and the composed result is then
    /// capped at the muted rule's maxSaturation in sRGB HSV, keeping value and hue (<c>SatCap</c>), because the product of
    /// two quiet colours of one hue is more saturated than either (a 0.45 coat under a 0.0625 tint is 0.48). So no tint or
    /// cavity row, however strong its hue, can lift a villager over 0.45: T9's cap holds by construction, and a villager's
    /// ring holes show the quiet coat colour, never the player's. The detail shader draws the same for a muted look's own
    /// material (PeopleShaders.DetailInstance muted: the muted tables and look_sat_cap), so the swap does not pop.
    /// </summary>
    internal FamilyLook? FamilyLookMean(string? family, PatternRow? pattern, bool muted = false)
    {
        if (family is null || !Palette.Pbr.TryGetValue(family, out var row)) return null;
        if (!row.HasLook) return null;
        var hole = 0f;
        if (pattern is { } pr && pr.Id != "plain" && pr.Contrast > 0)
            hole = pr.Atlas ? Math.Clamp((1f - DetailAtlas.TailOf(pr, AtlasLayers.Value).Occlusion) / (float)pr.Contrast, 0f, 1f) : 0.5f;
        var share = Math.Clamp((float)row.CavityMix * hole + (row.GrainPeriod > 0 ? (float)row.GrainContrast * 35f / 128f : 0f), 0f, 1f);
        var (tintHex, cavityHex) = row.LookHexes(muted ? Muted : null);
        var t = LookColor.FromHex(tintHex);
        var (tr, tg, tb) = (SrgbToLinear((float)t.R), SrgbToLinear((float)t.G), SrgbToLinear((float)t.B));
        float cr, cg, cb;
        if (cavityHex is { } hex)
        {
            var c = LookColor.FromHex(hex);
            (cr, cg, cb) = (SrgbToLinear((float)c.R), SrgbToLinear((float)c.G), SrgbToLinear((float)c.B));
        }
        else
        {
            // The shader's fallback with no cavity colour: the tinted albedo at 0.35, written as a negative marker so the
            // bake multiplies instead of mixing toward a colour (see ApplyLook).
            (cr, cg, cb) = (-0.35f, -0.35f, -0.35f);
        }
        return new FamilyLook(tr, tg, tb, cr, cg, cb, share, muted ? (float)Muted.MaxSaturation : 1f);
    }

    /// <summary>FW3b: a vertex colour (sRGB, as the mesher bakes it) through a family's mean look, in linear light: the
    /// tint multiplied in, then the cavity colour mixed in by the share (or, with no cavity colour, the tinted colour
    /// darkened to 0.35 by the share), then, for a muted look, capped at its <c>SatCap</c> (<see cref="CapSaturation"/>).
    /// Alpha (the AO) is kept.</summary>
    internal static Color ApplyLook(Color c, FamilyLook l)
    {
        float One(float srgb, float tint, float cav)
        {
            var lin = SrgbToLinear(srgb) * tint;
            var seen = cav < 0f ? lin * -cav : cav;
            return LinearToSrgb(lin + (seen - lin) * l.Share);
        }
        var (r, g, b) = CapSaturation(One(c.R, l.TintR, l.CavR), One(c.G, l.TintG, l.CavG), One(c.B, l.TintB, l.CavB), l.SatCap);
        return new Color(r, g, b, c.A);
    }

    /// <summary>
    /// FW3b: an sRGB colour's HSV saturation capped at <paramref name="cap"/>, keeping its value (the largest channel) and
    /// its hue: each channel is pulled toward the value by cap / saturation, so (max - min) / max becomes exactly the cap.
    /// The detail shader's look_sat_cap line is the same arithmetic (PeopleShaders.DetailFragment), so the bake and the
    /// drawn LOD0 agree. A cap of 1 or more, or a colour already under it, is returned unchanged.
    /// </summary>
    internal static (float R, float G, float B) CapSaturation(float r, float g, float b, float cap)
    {
        if (cap >= 1f) return (r, g, b);
        var mx = Math.Max(r, Math.Max(g, b));
        var mn = Math.Min(r, Math.Min(g, b));
        if (mx <= 0f) return (r, g, b);
        var s = (mx - mn) / mx;
        if (s <= cap) return (r, g, b);
        var k = cap / s;
        return (mx - (mx - r) * k, mx - (mx - g) * k, mx - (mx - b) * k);
    }

    // The exact piecewise sRGB curve (the shader's srgb2lin and its inverse), so the bake and the detail shader agree.
    private static float SrgbToLinear(float c) => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);
    private static float LinearToSrgb(float l) => Math.Clamp(l <= 0.0031308f ? 12.92f * l : 1.055f * MathF.Pow(l, 1f / 2.4f) - 0.055f, 0f, 1f);

    /// <summary>The finish bytes a tiered piece's body, trim and hum vertices take at LOD0 (the class and tier row through
    /// FinishRow; no tail): what the finish rewrite writes, for the typed class x tier test and the sheets.</summary>
    public (byte Rough, byte Spec, byte Metal)? FinishBytesOf(LookPiece piece)
    {
        ArgumentNullException.ThrowIfNull(piece);
        if (piece.Tier <= 0) return null;
        var f = FinishOf(piece, 0, new List<string>());
        return f is { } b ? (b.Rough, b.Spec, b.Metal) : null;
    }

    /// <summary>
    /// The SURFACE FAMILY of a piece (SurfaceChart.SubClasses; RF's fix 1, the total mapping of API.md section 9 item
    /// 10): a <c>mail</c> stratum is <c>mail</c> whatever its metal (spec 3.7.10's byMaterial note); a faction tabard or
    /// emblem is <c>cloth</c>; a piece with no material is hair, <c>fur</c>; every other piece reads byMaterial of its
    /// material. Null when the library is missing or holds no row (the chart then packs the marked family 15 and the
    /// shader draws the miss, D21).
    /// </summary>
    public string? PieceFamily(LookPiece piece)
    {
        ArgumentNullException.ThrowIfNull(piece);
        if (piece.Stratum == "mail") return "mail";
        if (piece.Material.StartsWith("tabard.", StringComparison.Ordinal) || piece.Material.StartsWith("emblem.", StringComparison.Ordinal))
            return "cloth";
        if (piece.Material.Length == 0) return "fur";
        return Details is not null && Details.ByMaterial.TryGetValue(piece.Material, out var family) ? family : null;
    }

    /// <summary>
    /// The families of the race anatomy colours that are MATERIALS rather than skin (API.md section 9 item 10: claws and
    /// nails are horn, the Solteria armature and gilt are metal, the veil is cloth), keyed by the base palette's swatch
    /// word. Every other fixed anatomy swatch is a miss here, so a new race colour must be given a family before its
    /// vertices read as anything (SurfaceFamiliesAreTotal walks every swatch the shipped kit bakes).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> AnatomyFamilies = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["claw"] = "horn", ["nail"] = "horn", ["armature"] = "metal", ["gilt"] = "metal", ["veil"] = "cloth",
        // FW3b: the energy membrane's surface role (SurfaceChart.SubClasses' membrane). A race feature or a kit piece whose
        // part is on the swatch word "membrane" reads it; with that swatch's shading class flame, the body mesher puts the
        // part on the film surface, which PeopleAssets draws with the membrane material (material-palette.json membranes).
        ["membrane"] = "membrane",
    };

    /// <summary>The field pattern row of a tiered piece: its family's surface ladder at its tier (Q3's one substitutive
    /// row, spec 3.7.8), or null with a notice when the library has no such ladder or pattern.</summary>
    private PatternRow? FieldPatternOf(LookPiece piece, List<string> notices)
    {
        if (Details is null || piece.Tier <= 0) return null;
        var family = PieceFamily(piece);
        if (family is null || !Details.Surfaces.TryGetValue(family, out var ladder) || ladder.Count < piece.Tier)
        {
            notices.Add($"[people] piece {piece.PieceId}: no surface ladder for family '{family}' at tier {piece.Tier}; no field pattern is drawn or baked (D21)");
            return null;
        }
        if (!Details.Patterns.TryGetValue(ladder[piece.Tier - 1], out var row))
        {
            notices.Add($"[people] piece {piece.PieceId}: surfaces.{family} names pattern '{ladder[piece.Tier - 1]}', which patterns does not hold (D21)");
            return null;
        }
        return row;
    }

    /// <summary>A level letter as the grammar's level (h LOD-H, v LOD-V: a people mesh's v is the arm level, never the
    /// held item's V, which HeldBuilder owns).</summary>
    public static GearGrammar.DetailLevel DetailLevelOf(string level) => level switch
    {
        "0" => GearGrammar.DetailLevel.Lod0,
        "1" => GearGrammar.DetailLevel.Lod1,
        "2" => GearGrammar.DetailLevel.Lod2,
        "h" => GearGrammar.DetailLevel.LodH,
        "v" => GearGrammar.DetailLevel.LodV,
        _ => throw new ArgumentException($"'{level}' is not a people level; the levels are {string.Join(", ", PeopleMesh.LevelLetters)}", nameof(level)),
    };

    /// <summary>
    /// THE PEOPLE ASSEMBLY (spec 5.12.4; review 2: "the side arrays and the table carried in PeopleArrays beside today's
    /// Assemble, which keeps returning BodyArrays"): the look at one level, as the channel carrier. Core is the very
    /// assembly <see cref="Assemble(LookRecipe, BaseMesh, IReadOnlyList{PieceMesh}, int)"/> makes (the finish of every
    /// tiered piece written, the legacy pieces untouched); at V, LOD-H, LOD-V and LOD0 the side arrays follow:
    /// <list type="bullet">
    /// <item>each mesh's chart (<see cref="ChartOf"/>, cached with the mesh) copied vertex for vertex through the
    ///   assembly's own source map, so a removed triangle's vertices never reach it;</item>
    /// <item>CUSTOM2.z, the signed distance to the nearest EXPOSED edge (D177): the exposure is the look's
    ///   (<see cref="PeopleAssemblyOptions.Exposure"/>), never the piece's, so a helmet swap rewrites a float and
    ///   re-meshes nothing (T99);</item>
    /// <item>the look's INK region table (D176): every mesh's records in look order (base first, then the pieces), the
    ///   field patterns first (FW1, N16), merged and degraded by InkRegions.Build to the library's cap, each step one
    ///   <c>[details] degraded</c> notice, and each vertex's region indices re-pointed into it; a table still over its cap
    ///   after every step keeps its first records (the surfaces always among them) and every vertex of a record past the
    ///   cap is re-pointed to the MISS index (InkRegions.MissByte / MissFloat, drawn in the marked colour), one notice per
    ///   such record (FW1, N16 item 4): T52's failure in tests and a visible miss in the game, never a silent drop;</item>
    /// <item>CUSTOM3.b, the convexity post-pass (one fixed step, every level; spec 5.12.4);</item>
    /// <item>the theta-seam split (SurfaceChart.SplitSeam), which appends the vertices it copies after every assembled
    ///   one, so Core's vertex count can grow by the seam rings.</item>
    /// </list>
    /// LOD1 and LOD2 carry no side arrays (their Core has the tail bake). <see cref="PeopleAssemblyOptions.LegacyBytes"/>
    /// leaves out the rewrite and the channels: its Core is byte for byte today's assembly (T83).
    /// </summary>
    public PeopleArrays AssemblePeople(LookRecipe look, BaseMesh baseMesh, IReadOnlyList<PieceMesh> pieces, string level,
                                       out IReadOnlyList<string> notices, PeopleAssemblyOptions? options = null)
    {
        options ??= PeopleAssemblyOptions.Default;
        var li = PeopleMesh.LevelIndex(level);
        var ordered = InLookOrder(look, baseMesh, pieces);
        var list = new List<string>();
        var core = Build(look, baseMesh, ordered, ordered, li, list, armsOnly: false, finish: !options.LegacyBytes, out var sources);
        var budgets = Kit.Budgets.LookVerts;
        if (li <= 2 && li < budgets.Count && core.Positions.Length > budgets[li])
            list.Add(string.Create(CultureInfo.InvariantCulture,
                $"[people] look {look.MeshKey:x16} LOD{li} has {core.Positions.Length} vertices, over its budget {budgets[li]}"));
        PeopleArrays result = options.LegacyBytes || SurfaceChart.PrecisionOf(DetailLevelOf(level)) is null
            ? new PeopleArrays { Core = WithNotices(core, list), Level = level }
            : Channels(look, baseMesh, ordered, core, sources, level, options, list);
        notices = list.Where(n => _noticed.TryAdd(n, 0)).ToArray();
        return result;
    }

    // =================================================================================================================
    // JF: a LOOSE piece - one recipe no body wears - meshed and assembled through this very code (the details sheet)
    // =================================================================================================================

    /// <summary>
    /// A piece mesh of <paramref name="recipe"/>, a recipe no PieceBuilder made (JF's details sheet: a host loft carrying
    /// F2b's DETAIL parts), meshed at LOD0-LOD2 with the piece classifier exactly as <see cref="MeshPiece"/> meshes a kit
    /// piece: its kind and band bytes from its parts' swatches, its facet error, its LOD0 topology. Its detail levels
    /// come through <see cref="MeshLevel"/>, as every piece's do. It never masks (it is no kit shell). Nothing in the game
    /// calls it.
    /// </summary>
    internal PieceMesh MeshLoose(LookPiece piece, BodyRecipe recipe)
    {
        ArgumentNullException.ThrowIfNull(piece);
        ArgumentNullException.ThrowIfNull(recipe);
        if (recipe.IsMiss) throw new InvalidOperationException($"{recipe.EnemyId} resolved to MISS ({recipe.MissReason})");
        var (arrays, kinds, bands, eps, topology) = MeshAll(recipe, null, _ => PieceClassifier(piece));
        var mesh = new PieceMesh(piece, false, false, false, recipe, Config, arrays, kinds, bands, eps);
        if (topology is { } t) mesh.SetTopology("0", t);
        return mesh;
    }

    /// <summary>
    /// A loose piece at one level as the channel carrier. Core is its own arrays with its tier's finish written exactly as
    /// <see cref="Build"/> writes a worn piece's (CUSTOM0.g, CUSTOM0.b and CUSTOM1.a on its body, trim and hum vertices;
    /// at LOD1 and LOD2 the field pattern's tail in the roughness and COLOR.a) and no glint code (CUSTOM0.a 0: it is no
    /// equipped item). At the channel levels the side arrays come from the one body of code a look's assembly runs
    /// (<c>Channels</c> over a one-mesh list, the identity source map: no base body, no mask), so JF's details sheet shows
    /// F2d's chart, exposure, region table, convexity and seam split on F2b's modules, never a copy of them. Nothing in
    /// the game calls it.
    /// </summary>
    internal PeopleArrays AssembleLoose(PieceMesh piece, string level, out IReadOnlyList<string> notices)
    {
        ArgumentNullException.ThrowIfNull(piece);
        var li = PeopleMesh.LevelIndex(level);
        var list = new List<string>();
        var a = piece.LevelArrays(li);
        var kinds = piece.LevelKinds(li);
        var n = a.Positions.Length;
        var col = (Color[])a.Colors.Clone();
        var c0 = (byte[])a.Custom0.Clone();
        var c1 = (byte[])a.Custom1.Clone();
        var fin = piece.Piece.Tier > 0 ? FinishOf(piece.Piece, li, list) : null;
        for (var v = 0; v < n; v++)
        {
            c0[v * 4 + 3] = 0;
            if (fin is { } f && (PeopleVertexKind)kinds[v] is PeopleVertexKind.Body or PeopleVertexKind.Trim or PeopleVertexKind.Hum)
            {
                c0[v * 4 + 1] = f.Rough;
                c0[v * 4 + 2] = f.Spec;
                c1[v * 4 + 3] = f.Metal;
                var c = col[v];
                if (f.Ao < c.A) col[v] = new Color(c.R, c.G, c.B, f.Ao);
            }
        }
        var core = new BodyArrays
        {
            Positions = a.Positions, Normals = a.Normals, Colors = col, Custom0 = c0, Custom1 = c1, Bones = a.Bones,
            Weights = a.Weights, IndicesCcw = a.IndicesCcw, FlameIndicesCcw = a.FlameIndicesCcw, Version = a.Version,
            Stats = a.Stats, Rest = a.Rest,
        };
        var self = new int[n];
        Array.Fill(self, -1);
        var sources = new AssemblySources(self, Enumerable.Range(0, n).ToArray());
        var result = SurfaceChart.PrecisionOf(DetailLevelOf(level)) is null
            ? new PeopleArrays { Core = WithNotices(core, list), Level = level }
            : Channels(new PeopleMesh[] { piece }, $"piece {piece.Recipe.EnemyId}", core, sources, level, PeopleAssemblyOptions.Default, list);
        notices = list.ToArray();
        return result;
    }

    private PeopleArrays Channels(LookRecipe look, BaseMesh baseMesh, IReadOnlyList<PieceMesh> ordered, BodyArrays core,
                                  AssemblySources sources, string level, PeopleAssemblyOptions options, List<string> list)
    {
        var meshes = new PeopleMesh[ordered.Count + 1];
        meshes[0] = baseMesh;
        for (var i = 0; i < ordered.Count; i++) meshes[i + 1] = ordered[i];
        return Channels(meshes, string.Create(CultureInfo.InvariantCulture, $"look {look.MeshKey:x16}"), core, sources, level, options, list);
    }

    /// <summary>
    /// The side arrays over the meshes of one assembly (spec 5.12.4): <paramref name="meshes"/>[0] is the mesh a source
    /// index of -1 names (a look's base body, or a loose piece itself), [m + 1] the m-th piece; <paramref name="who"/>
    /// names the assembly in the over-cap notice. ONE body of code for a look and for a loose piece (JF), so the details
    /// sheet's hosts are charted exactly as a worn piece is.
    /// </summary>
    private PeopleArrays Channels(IReadOnlyList<PeopleMesh> meshes, string who, BodyArrays core, AssemblySources sources,
                                  string level, PeopleAssemblyOptions options, List<string> list)
    {
        var dl = DetailLevelOf(level);
        var precision = SurfaceChart.PrecisionOf(dl)!.Value;
        var bind = SurfaceChart.CarriesBind(dl);
        var per = precision == SurfaceChart.ChannelPrecision.Float ? 16 : 8;
        var entries = meshes.Select(m => EntryOf(m, level)).ToArray();
        foreach (var e in entries) list.AddRange(e.Notices);

        // CUSTOM2.z per mesh, from the look's exposure.
        var z = new float[meshes.Count][];
        for (var m = 0; m < meshes.Count; m++)
        {
            var ch = entries[m].Chart;
            var exposed = options.Exposure?.Invoke(meshes[m]) ?? new HashSet<string>(ch.EdgeNames, StringComparer.Ordinal);
            z[m] = SurfaceChart.ExposedZ(ch, exposed, entries[m].CellTiles);
        }

        // The look's INK region table, and where each mesh's own records went in it.
        var wanted = new List<InkRegion>();
        var offsets = new int[meshes.Count];
        for (var m = 0; m < meshes.Count; m++)
        {
            offsets[m] = wanted.Count;
            wanted.AddRange(meshes[m].InputsOf(level).Records);
        }
        var cap = Math.Min(InkRegions.MaxRecords, Details?.Budgets.InkRegionsPerLook ?? InkRegions.MaxRecords);
        var (table, degraded, over) = InkRegions.Build(wanted, cap, out var map);
        list.AddRange(degraded);
        if (over)
            list.Add(string.Create(CultureInfo.InvariantCulture,
                $"[details] {who} level {level} needs {table.Count} INK regions after every step, over its cap {cap} (T52)"));
        // FW1 (review-2 note N16 item 4): JF kept the first MaxRecords records and pointed every later vertex at NO record,
        // so a heavy figure's legs lost their mail with only the over-cap notice above. The field patterns are first in
        // the table now (InkRegions.Build) and fit (one record per drawing); what can still be over is ornament the steps
        // could not merge, and each such record is SAID and its vertices take the MISS index, which the detail shader draws
        // in the marked colour (D21): the table the GPU gets holds what fits, and nothing that did not fit is quiet.
        IReadOnlyList<InkRegion> regions = table;
        if (table.Count > cap)
        {
            regions = table.Take(cap).ToArray();
            for (var r = cap; r < table.Count; r++)
                list.Add(string.Create(CultureInfo.InvariantCulture,
                    $"[details] {who} level {level}: INK record {r} ({table[r].Kind} {table[r].PatternOrMotif}) is over the cap {cap}; its vertices draw the miss (D21, T52)"));
        }
        int Remap(int m, int local)
        {
            if (local < 0) return -1;
            var g = map[offsets[m] + local];
            return g < regions.Count ? g : MissIndex;
        }

        var total = core.Positions.Length;
        var c2 = new byte[total * per];
        var c3 = new byte[total * 4];
        var uv = bind ? new float[total * 2] : [];
        var uv2 = bind ? new float[total * 2] : [];
        var tangent = new float[total * 4];
        var wrap = new float[total];
        for (var o = 0; o < total; o++)
        {
            var m = sources.Mesh[o] + 1;
            var v = sources.Vertex[o];
            var ch = entries[m].Chart;
            Array.Copy(ch.Custom2, v * per, c2, o * per, per);
            SurfaceChart.WriteC2(c2, precision, o, 2, z[m][v]);
            var border = SurfaceChart.ReadC2(ch.Custom2, precision, v, 3);
            var borderAt = Remap(m, border >= 0 ? (int)border : -1);
            SurfaceChart.WriteC2(c2, precision, o, 3, borderAt == MissIndex ? InkRegions.MissFloat : borderAt);
            var field = ch.Custom3[v * 4];
            var fieldAt = field == InkRegions.NoRegionByte ? -1 : Remap(m, field);
            c3[o * 4] = fieldAt == MissIndex ? InkRegions.MissByte : fieldAt < 0 ? InkRegions.NoRegionByte : (byte)fieldAt;
            c3[o * 4 + 1] = ch.Custom3[v * 4 + 1];
            c3[o * 4 + 2] = entries[m].Convexity[v];
            c3[o * 4 + 3] = ch.Custom3[v * 4 + 3];
            if (bind)
            {
                uv[o * 2] = ch.Uv[v * 2];
                uv[o * 2 + 1] = ch.Uv[v * 2 + 1];
                uv2[o * 2] = ch.Uv2[v * 2];
                uv2[o * 2 + 1] = ch.Uv2[v * 2 + 1];
            }
            Array.Copy(ch.Tangent, v * 4, tangent, o * 4, 4);
            wrap[o] = ch.WrapU[v];
        }
        var split = SurfaceChart.SplitSeam(core, precision, c2, c3, uv, uv2, tangent, wrap);
        return new PeopleArrays
        {
            Core = WithNotices(split.Arrays, list),
            Custom2 = split.Custom2,
            Custom3 = split.Custom3,
            Uv = split.Uv,
            Uv2 = split.Uv2,
            Tangent = split.Tangent,
            Regions = regions,
            Level = level,
        };
    }

    /// <summary>FW1: Remap's answer for a record past the cap (never a table index, never "no region").</summary>
    private const int MissIndex = int.MinValue;

    /// <summary>One mesh's chart at one level, with what the assembly reads beside it: the level's cell in tiles (the
    /// clamp of CUSTOM2.z), the convexity byte per vertex and the notices the chart raised (an unmapped family).</summary>
    public sealed record ChartEntry(SurfaceChart.PieceChart Chart, float CellTiles, byte[] Convexity, IReadOnlyList<string> Notices)
    {
        /// <summary>The chart parts this level was charted with (each part's length, mean circumference and base period):
        /// LOD0's are the scale every other channel level of the mesh takes (JF).</summary>
        public IReadOnlyList<SurfaceChart.ChartPart> Parts { get; init; } = [];
    }

    /// <summary>The chart of <paramref name="mesh"/> at <paramref name="level"/> (V, LOD-H, LOD-V or LOD0), built once
    /// and cached with the mesh (spec 5.12.4: "cached with the piece"), so a village sharing a shirt charts it once.</summary>
    public SurfaceChart.PieceChart ChartOf(PeopleMesh mesh, string level) => EntryOf(mesh, level).Chart;

    /// <summary>The convexity bytes of <paramref name="mesh"/> at <paramref name="level"/> (CUSTOM3.b; cached with the chart).</summary>
    public byte[] ConvexityOf(PeopleMesh mesh, string level) => EntryOf(mesh, level).Convexity;

    internal ChartEntry EntryOf(PeopleMesh mesh, string level)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        var li = PeopleMesh.LevelIndex(level);
        var dl = DetailLevelOf(level);
        if (SurfaceChart.PrecisionOf(dl) is null)
            throw new ArgumentException($"level {level} carries no people channels (spec 5.12.4: only V, LOD-H, LOD-V and LOD0)", nameof(level));
        return mesh.Charts.GetOrAdd((level, Details), _ => new Lazy<ChartEntry>(() => BuildEntry(mesh, level, li, dl), LazyThreadSafetyMode.ExecutionAndPublication)).Value;
    }

    private ChartEntry BuildEntry(PeopleMesh mesh, string level, int li, GearGrammar.DetailLevel dl)
    {
        var arrays = mesh.LevelArrays(li);
        var recipe = mesh.LevelRecipe(li);
        var notes = new List<string>();
        var topo = mesh.TopologyOf(level) ?? Remeshed(mesh, level, li, recipe, arrays);
        if (topo.VertexPart.Length != arrays.Positions.Length)
            throw new InvalidOperationException($"{recipe.EnemyId} level {level}: its topology has {topo.VertexPart.Length} vertices for {arrays.Positions.Length}");
        var locals = PartLocals(recipe, arrays, topo);
        var side = new SurfaceChart.MeshSide(locals, topo.VertexPart, topo.VertexSecond, topo.D1, topo.D2, topo.MassVertexCount);
        var used = topo.VertexPart.Distinct().OrderBy(i => i).ToArray();
        if (used.Length > 0 && (used[0] < 0 || used[^1] >= recipe.Parts.Length))
            throw new InvalidOperationException($"{recipe.EnemyId} level {level}: a vertex names part {used[0]}, outside the recipe's {recipe.Parts.Length}");
        var traces = SurfaceChart.AxisTraces(arrays, side, used);
        var piece = (mesh as PieceMesh)?.Piece;
        var tier = piece?.Tier ?? 0;
        var basePeriod = 0.0;
        if (piece is { Tier: > 0 } && Details is not null && FieldPatternOf(piece, notes) is { Period: > 0 } row)
            basePeriod = TierQuality.Pitch(row.Period, piece.Tier, Details) * recipe.Unit;
        var asset = piece?.PieceId ?? "base";
        // ONE SCALE PER PART AT EVERY LEVEL (JF; spec 5.12.3's "one repeat count per (asset, part)"): LOD-H and LOD-V take
        // each part's length and mean circumference from the mesh's LOD0 chart, so the repeat count N, the wrap and the
        // v scale are the same numbers at every level - a field pattern does not jump at the 6-tile LOD-H/LOD0 swap, and
        // an INK record (which DetailBuilder writes once, for every level) lands at the same place on both. Measured per
        // level they differed: LOD-H's finer trace and LOD0's coarser one gave a flat-capped tube a wrap 8% apart (JF's
        // details sheet). A part LOD0 does not mesh (a DETAIL part masked out of LOD0) keeps its own level's trace.
        var lod0Parts = level != "0" && li > 2 && mesh.Lods[0] is { Positions.Length: > 0 }
            ? EntryOf(mesh, "0").Parts.ToDictionary(p => p.PartIndex)
            : new Dictionary<int, SurfaceChart.ChartPart>();
        var parts = used.Select(pi =>
        {
            var def = recipe.Parts[pi];
            if (lod0Parts.TryGetValue(pi, out var at0)) return at0;
            var trace = traces[pi];
            return new SurfaceChart.ChartPart(pi, def.Id, asset, trace.Length,
                                              def.Kind == PartKind.Membrane ? 0 : trace.MeanCircumference, basePeriod,
                                              def.Kind is PartKind.Blob or PartKind.Slab);
        }).ToArray();
        var cellTiles = topo.CellPlan * recipe.Unit;
        var inputs = mesh.InputsOf(level);
        var chart = SurfaceChart.Build(arrays, side, parts, inputs.Edges, inputs.Records, dl, cellTiles,
                                       piece is null ? "skin" : PieceFamily(piece) ?? "", tier);

        // The family per vertex (CUSTOM3.g's low four bits): a base body and a piece are not one material throughout.
        var families = FamiliesOf(mesh, li, arrays, topo, recipe);
        var marked = 0;
        for (var v = 0; v < families.Length; v++)
        {
            var sub = SurfaceChart.SubClassOf(families[v]);
            if (sub == SurfaceChart.MarkedSubClass && (PeopleVertexKind)mesh.LevelKinds(li)[v] != PeopleVertexKind.Miss) marked++;
            chart.Custom3[v * 4 + 1] = SurfaceChart.PackSubClassTier(sub, tier);
        }
        if (marked > 0)
            notes.Add($"[people] {recipe.EnemyId} level {level}: {marked} vertices have no surface family (drawn as the miss, D21)");
        return new ChartEntry(chart, cellTiles, ConvexityBytes(mesh, arrays, topo, recipe.Unit), notes) { Parts = parts };
    }

    /// <summary>A mesh read back without its topology (the disk cache keeps the arrays, not the mesher's report) is
    /// meshed once more to recover it; the arrays must come back identical, or the cached mesh is not this recipe's.</summary>
    private PeopleMeshTopology Remeshed(PeopleMesh mesh, string level, int li, BodyRecipe recipe, BodyArrays arrays)
    {
        var a = BodyMesher.Build(recipe, Config, li <= 2 ? li : 0, _par, out var report);
        if (a.ComputeHash() != arrays.ComputeHash())
            throw new InvalidOperationException($"{recipe.EnemyId} level {level}: re-meshing for its topology gave other arrays; the cached mesh is stale");
        var t = TopologyOf(report);
        mesh.SetTopology(level, t);
        return t;
    }

    /// <summary>
    /// Every vertex's part-local coordinates (spec 5.12.3; BodyGeometry.PartLocal), from the recipe's own geometry: each
    /// part baked as the mesher bakes it (MASS or DETAIL, at the level's cell) and asked where the vertex sits on it
    /// (Shape.Local at the vertex's position in plan units) - the very call the mesher's paint pass makes for regions
    /// and skin weights, so the chart, the regions and the weights agree on where a vertex is. F2c's non-hashed
    /// <c>MeshReport.PartLocal</c> exports the same numbers from inside the mesher; until a caller hands those in, this
    /// derives them from the recipe, which every people mesh carries.
    /// </summary>
    private BodyGeometry.PartLocal[] PartLocals(BodyRecipe recipe, BodyArrays arrays, PeopleMeshTopology topo)
    {
        var splines = new Dictionary<string, BodyGeometry.BoneSpline>(StringComparer.Ordinal);
        foreach (var b in recipe.Bones) splines[b.Id] = new BodyGeometry.BoneSpline(b.Ctrl, b.Frame, b.RmfRef);
        var n = arrays.Positions.Length;
        var shapes = new Dictionary<(int Part, bool Detail), BodyGeometry.Shape>();
        for (var v = 0; v < n; v++)
        {
            var key = (topo.VertexPart[v], v >= topo.MassVertexCount);
            if (!shapes.ContainsKey(key)) shapes[key] = BodyGeometry.Bake(recipe.Parts[key.Item1], splines, topo.CellPlan, key.Item2);
        }
        var locals = new BodyGeometry.PartLocal[n];
        var unit = recipe.Unit;
        Parallel.For(0, n, _par, v => locals[v] = shapes[(topo.VertexPart[v], v >= topo.MassVertexCount)].Local(arrays.Positions[v] / unit));
        return locals;
    }

    /// <summary>
    /// The surface family of every vertex of a mesh (API.md section 9 item 10, "F2d's mapping is total"):
    /// <list type="bullet">
    /// <item>a base body's key-swatch vertex reads its DOMINANT key: skin <c>skin</c>, the painted underlayer
    ///   <c>cloth</c> (spec 5.12.7 gives the linen underlayer its own sheen, which a skin byte would deny it) and the
    ///   painted shoe <c>leather</c>; an eye <c>skin</c>; a fixed anatomy colour its <see cref="AnatomyFamilies"/>
    ///   family;</item>
    /// <item>a piece's body, trim, hum and void vertices read the piece's family (<see cref="PieceFamily"/>), hair
    ///   <c>fur</c>, a feature's skin and accent <c>skin</c>, a fixed race colour its anatomy family, the faction tabard
    ///   and emblem <c>cloth</c>, and the miss stays the miss.</item>
    /// </list>
    /// "" (unmapped) packs the marked family and is counted into a notice.
    /// </summary>
    private string[] FamiliesOf(PeopleMesh mesh, int li, BodyArrays arrays, PeopleMeshTopology topo, BodyRecipe recipe)
    {
        var n = arrays.Positions.Length;
        var kinds = mesh.LevelKinds(li);
        var families = new string[n];
        string Anatomy(string swatch) => AnatomyFamilies.TryGetValue(swatch, out var f) ? f : "";
        if (mesh is BaseMesh b)
        {
            var sub = new Substitutes(this, b.Recipe, "#000000", "#000000", "#000000", "#000000");
            for (var v = 0; v < n; v++)
            {
                var kind = (PeopleVertexKind)kinds[v];
                if (kind == PeopleVertexKind.Eye) { families[v] = "skin"; continue; }
                if (kind == PeopleVertexKind.Other) { families[v] = Anatomy(recipe.Parts[topo.VertexPart[v]].Swatch); continue; }
                var (ws, wu, wf) = sub.Weights(arrays.Colors[v]);
                families[v] = ws >= wu && ws >= wf ? "skin" : wu >= wf ? "cloth" : "leather";
            }
            return families;
        }
        var piece = ((PieceMesh)mesh).Piece;
        var pieceFamily = PieceFamily(piece) ?? "";
        var kitSwatch = Kit.Pieces.TryGetValue(piece.PieceId, out var kp) ? kp.Swatch : null;
        // A fixed race colour is named by its part's swatch, or (a piece baked "fixed") by the kit piece's own swatch.
        string FixedFamily(string partSwatch)
            => AnatomyFamilies.ContainsKey(partSwatch) ? Anatomy(partSwatch) : kitSwatch is { } k ? Anatomy(k) : "";
        for (var v = 0; v < n; v++)
        {
            families[v] = (PeopleVertexKind)kinds[v] switch
            {
                PeopleVertexKind.Hair => "fur",
                PeopleVertexKind.Skin or PeopleVertexKind.Accent => "skin",
                PeopleVertexKind.Fixed => FixedFamily(recipe.Parts[topo.VertexPart[v]].Swatch),
                PeopleVertexKind.Tabard or PeopleVertexKind.Emblem => "cloth",
                PeopleVertexKind.Miss => "",
                _ => pieceFamily,
            };
        }
        return families;
    }

    /// <summary>
    /// CUSTOM3.b for every vertex (spec 5.12.4): a MASS vertex's convexity from the piece's own MASS field by the 7-point
    /// Laplacian at the one fixed step (SurfaceChart.ConvexityByte), so LOD-H and LOD0 agree at coincident points; a
    /// DETAIL vertex's (a rigid part of its own, not in the MASS field) from its one-ring of normals
    /// (SurfaceChart.DetailConvexityByte), the same curvature measured on the mesh it was emitted as.
    /// </summary>
    private byte[] ConvexityBytes(PeopleMesh mesh, BodyArrays arrays, PeopleMeshTopology topo, float unit)
    {
        var n = arrays.Positions.Length;
        var conv = new byte[n];
        var field = mesh.Field;
        var mass = Math.Min(topo.MassVertexCount, n);
        Parallel.For(0, mass, _par, v => conv[v] = SurfaceChart.ConvexityByte(field, arrays.Positions[v], unit));
        if (mass < n)
        {
            var ring = new List<int>[n - mass];
            for (var i = 0; i < ring.Length; i++) ring[i] = new List<int>();
            void Tri(int a, int b, int c)
            {
                foreach (var (x, y) in new[] { (a, b), (b, c), (c, a), (b, a), (c, b), (a, c) })
                    if (x >= mass && !ring[x - mass].Contains(y)) ring[x - mass].Add(y);
            }
            for (var i = 0; i + 2 < arrays.IndicesCcw.Length; i += 3) Tri(arrays.IndicesCcw[i], arrays.IndicesCcw[i + 1], arrays.IndicesCcw[i + 2]);
            for (var i = 0; i + 2 < arrays.FlameIndicesCcw.Length; i += 3) Tri(arrays.FlameIndicesCcw[i], arrays.FlameIndicesCcw[i + 1], arrays.FlameIndicesCcw[i + 2]);
            for (var v = mass; v < n; v++)
                conv[v] = SurfaceChart.DetailConvexityByte(arrays.Positions[v], arrays.Normals[v],
                                                           ring[v - mass].Select(u => (arrays.Positions[u], arrays.Normals[u])), unit);
        }
        return conv;
    }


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
