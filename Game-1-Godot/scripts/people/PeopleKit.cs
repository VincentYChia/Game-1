using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Game1.Core.Data;
using Game1.Core.Looks;
using Godot;

namespace Game1.Godot;

// Engine-free (PEOPLE_AND_GEAR_BUILD_SPEC 5, task W1c): Godot math types only, no GD.* call, no Node, no clock, no RNG.
// Linked into both visual test projects by the scripts/people/*.cs wildcard. It meshes (the build's lattice), so it
// runs on whatever thread asks; every cache below is built once per key and is safe to share across threads.

/// <summary>
/// One build's lattice (spec 5.2 item 5, D27): the cell (plan units) and the grid origin (plan units) at LOD0, LOD1 and
/// LOD2 of the round-head base body of that build (revision 3: of one race's build, from the race's first head). Every other base body of the build (the long and square heads) and
/// every piece built for it are meshed in piece mode on exactly these, so two surfaces a few hundredths apart are never
/// tessellated on unrelated grids.
/// </summary>
public sealed record BuildLattice(float[] Cells, Vector3[] Origins);

/// <summary>
/// ADDED BY THE PEOPLE BUILD (PEOPLE_AND_GEAR_BUILD_SPEC 5.12.1, D175, D178, review 2 RV4R2-14; task F2c): a finer people
/// level as a one-level recipe variant. <see cref="Letter"/> is its mask letter and recipe segment (h for LOD-H, v for
/// LOD-V); <see cref="CellDiv"/> divides the build's LOD0 cell (gear-details.json <c>levels.hCellDiv</c> 2 and
/// <c>levels.vArmCellDiv</c> 4, read through <see cref="For"/>, never typed here).
///
/// WHY dyadic, on the LOD0 origin: the variant keeps the build's LOD0 lattice origin and divides its cell by a power of
/// two, so every LOD0 lattice point is a lattice point of the finer level (O + k c0 = O + (k d)(c0 / d), exact in floating
/// point, because dividing by a power of two is exact), and masking, seating and placement keep their meaning at every
/// level. WHY the caps scale by the same divisor: the emitters size a ring by the cell (edge = 1.6 cell), so at cell / d
/// a part asks d times the rings, and caps left at their LOD0 literals would flatten exactly the parts the finer level
/// exists to show. The lifted caps are the defaults (one home each: BodyGeometry's constants and mesher.ringVerts.max)
/// times d, so no new number is introduced. Held V is not a people level: its cell is absolute (weapon-models.json
/// <c>cellsV</c>, the weapons track's), so this type refuses it.
/// </summary>
public sealed record LevelVariant
{
    public char Letter { get; }
    public int CellDiv { get; }

    public LevelVariant(char letter, int cellDiv)
    {
        if (letter is not ('h' or 'v'))
            throw new ArgumentException($"level '{letter}' is not a people level variant: h (LOD-H) or v (LOD-V) (D175)", nameof(letter));
        if (cellDiv < 2 || (cellDiv & (cellDiv - 1)) != 0)
            throw new ArgumentException($"cell divisor {cellDiv} must be a power of two of at least 2, so the LOD0 lattice nests in the finer one (spec 5.12.1)", nameof(cellDiv));
        Letter = letter;
        CellDiv = cellDiv;
    }

    /// <summary>The recipe id segment (D102's precedent): ".h" or ".v".</summary>
    public string Segment => "." + Letter;

    /// <summary>The variant of a detail level, its divisor read from the loaded <c>levels</c> block: LOD-H at
    /// hCellDiv, LOD-V at vArmCellDiv. LOD0-LOD2 are today's recipes and held V is the weapons track's, so both are
    /// refused rather than mapped to a guess.</summary>
    public static LevelVariant For(GearGrammar.DetailLevel level, DetailLevels levels)
    {
        ArgumentNullException.ThrowIfNull(levels);
        return level switch
        {
            GearGrammar.DetailLevel.LodH => new LevelVariant('h', levels.HCellDiv),
            GearGrammar.DetailLevel.LodV => new LevelVariant('v', levels.VArmCellDiv),
            _ => throw new ArgumentException($"{level} has no people level variant: LOD0-LOD2 are the recipes as built, and held V is a held item's (cellsV)", nameof(level)),
        };
    }

    /// <summary>
    /// Turns a freshly built LOD0-LOD2 people recipe into this level's variant, in place (the one implementation the
    /// base maker and the piece maker share): the id gains <see cref="Segment"/>; <c>PieceLevels</c> names the letter;
    /// <c>PieceCells</c> is the lattice's LOD0 cell over the divisor and <c>PieceOrigins</c> its LOD0 origin; the three
    /// caps are lifted (<c>BlobMax</c>, <c>SlabMax</c>, <c>RingMax</c>); the hash is recomputed last. The parts, their
    /// PieceHash (resolved under the LOD0 id, so the per-part shading byte is the same at every level and a level swap
    /// never flickers a piece's tint), the bones and the palette are untouched. A MISS recipe is returned as it is.
    /// </summary>
    public BodyRecipe Apply(BodyRecipe r, BuildLattice lattice, BodyConfig cfg)
    {
        ArgumentNullException.ThrowIfNull(r);
        ArgumentNullException.ThrowIfNull(lattice);
        ArgumentNullException.ThrowIfNull(cfg);
        if (r.IsMiss) return r;
        if (r.PieceLevels is not null)
            throw new InvalidOperationException($"recipe '{r.EnemyId}' is already the '{r.PieceLevels}' variant; a variant is made from a LOD0-LOD2 recipe");
        r.EnemyId += Segment;
        r.PieceLevels = Letter.ToString();
        r.PieceCells = [lattice.Cells[0] / CellDiv];
        r.PieceOrigins = [lattice.Origins[0]];
        r.BlobMax = BodyGeometry.BlobMaxDefault * CellDiv;
        r.SlabMax = BodyGeometry.SlabMaxDefault * CellDiv;
        r.RingMax = cfg.Mesher.RingVerts.Max * CellDiv;
        r.Hash = r.ComputeHash();
        return r;
    }
}

/// <summary>
/// The people base bodies (spec 3.1.1, 3.1.2, 5.1, D25, D26): humanoid-kit.json's <c>base</c> species row with a build
/// and a head shape applied, parsed against the loaded creature-body config and resolved through the species route with
/// the row injected, never added to <c>cfg.Species</c>. Three builds x three heads = the 9 base recipes; the round-head
/// recipe of each build is meshed normally and its kept cells and grid origins ARE the build's lattice.
///
/// WHY the build edits the JSON rather than the resolved recipe: the row is then validated by the body system's own
/// species parser and resolved by its own route (bones, palette, sockets, mirrors), so a build can never produce a body
/// the creature system would refuse, and the recipe hash covers the build because the build is in the row.
///
/// REVISION 3 (task S4; D90, D102, spec 5.1): every base row is <c>RaceTree.Compose(kit, race, build, head)</c>, the ONE
/// composer Core's placer, the envelope estimate and the lints also read, so the engine can never mesh a body the look
/// functions did not place on. A race is a delta from G; Planoman's block is empty and its composition is byte-equal to
/// the row this class built before revision 3 (S1b's EmptyDeltaIsTheRoot), so the two-argument forms below still mean
/// Planoman and its ids, hashes and lattices do not move. The four other races get a race segment in every id and one
/// lattice per (race, build), from the race's first head: 9 Planoman bases + 15 race bases = 24 bodies on 15 lattices.
/// </summary>
public sealed class PeopleKit
{
    /// <summary>The file the base row lives in: the source file a parsed row names, so a notice points at it.</summary>
    public const string SourceFile = KitCatalog.FileName;

    /// <summary>The closed build and head sets in their canonical order (spec 3.1.2, D23, D24). Revision 3: these are
    /// PLANOMAN's (the player's race and, until NPC data carries a race, every villager's); a race's own sets are
    /// <see cref="BuildsOf"/> and <see cref="HeadsOf"/>, read from its block.</summary>
    public static readonly IReadOnlyList<string> Builds = new[] { "slim", "standard", "broad" };
    public static readonly IReadOnlyList<string> Heads = new[] { "round", "long", "square" };

    /// <summary>The head whose base body defines a Planoman build's lattice (spec 5.2 item 5). A race's lattice head
    /// is its first head (<see cref="LatticeHeadOf"/>), which for Planoman is this one.</summary>
    public const string LatticeHead = "round";

    private readonly ConcurrentDictionary<(string Race, string Build), Lazy<BuildLattice>> _lattices = new();
    private readonly ParallelOptions _par;

    public PeopleKit(KitCatalog catalog, BodyConfig cfg, VisualRows rows, ParallelOptions? par = null)
    {
        Catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        Config = cfg ?? throw new ArgumentNullException(nameof(cfg));
        Rows = rows ?? throw new ArgumentNullException(nameof(rows));
        // The mesher's output does not depend on its thread count (CBS D34, spec 4.4), so this only sets how fast the
        // lattice is found; W1d's --threads probe compares 1 against 8 to prove exactly that.
        _par = par ?? new ParallelOptions();
    }

    public KitCatalog Catalog { get; }
    public BodyConfig Config { get; }
    public VisualRows Rows { get; }

    /// <summary>The recipe id of a Planoman base body: <c>people.base.&lt;build&gt;.&lt;head&gt;</c> (spec 5.1).</summary>
    public static string BaseId(string build, string head) => $"people.base.{build}.{head}";

    /// <summary>
    /// The recipe id of a race's base body (D102): <c>people.base.&lt;build&gt;.&lt;head&gt;</c> for Planoman, exactly as
    /// before revision 3, and <c>people.base.&lt;race&gt;.&lt;build&gt;.&lt;head&gt;</c> for the four other races. WHY no
    /// segment for Planoman: the id is in the recipe's canonical text and so in its hash, the disk cache's file name and
    /// [peoplehash]; an unprefixed Planoman keeps every one of them, which is what proves this step inert (S4).
    /// </summary>
    public static string BaseId(string race, string build, string head)
        => race == KitCatalog.Planoman ? BaseId(build, head) : $"people.base.{race}.{build}.{head}";

    /// <summary>A race's builds in file order (its own block's, or the root's for Planoman: D90's inheritance).</summary>
    public IReadOnlyList<string> BuildsOf(string race) => RaceTree.BuildsOf(Catalog, race).Keys.ToArray();

    /// <summary>A race's head shapes in file order (its own, or Planoman's round, long, square).</summary>
    public IReadOnlyList<string> HeadsOf(string race) => RaceTree.HeadsOf(Catalog, race);

    /// <summary>The head whose base body defines a race's lattices (spec 5.1 revision 3): the race's first head, which
    /// is Planoman's round.</summary>
    public string LatticeHeadOf(string race)
    {
        var heads = HeadsOf(race);
        return heads.Count > 0 ? heads[0] : throw new InvalidOperationException($"race '{race}' has no head shape (spec 3.1.10)");
    }

    /// <summary>A Planoman base species row (spec 3.1.2): <see cref="BaseRow(string, string, string)"/> on Planoman.</summary>
    public JsonObject BaseRow(string build, string head) => BaseRow(KitCatalog.Planoman, build, head);

    /// <summary>
    /// The base species row of a race, build and head, as JSON: <c>RaceTree.Compose</c> (spec 3.1.10, D90), G
    /// deep-copied, then the race's delta, its hang turned into the bind, the head, the posture and the build. For
    /// Planoman that is exactly what this method built before revision 3: <c>fit</c> replaced by the build's; every arm
    /// control's z shifted by shoulderZ x (armZ - 1) and every leg control's z and the foot's by hipZ x (legZ - 1), the
    /// shoulder and hip read from the row's own first controls; a and b of every arm and leg profile key and the radii of
    /// the hand and foot blobs multiplied by limb; the head blob's radii and exponent replaced by the head shape's;
    /// nothing else (D23). An unknown race, build or head is an ArgumentException naming the valid ones.
    /// </summary>
    public JsonObject BaseRow(string race, string build, string head) => RaceTree.Compose(Catalog, race, build, head);

    /// <summary>
    /// A Planoman base body's recipe (spec 5.1): <see cref="BaseRow(string, string)"/> parsed by <c>cfg.ParseSpeciesRow</c>
    /// under the id <c>people.base.&lt;build&gt;.&lt;head&gt;</c> and resolved by <c>BodyResolver.ResolveRow</c>. The round
    /// head of a build is meshed normally and defines the build's lattice; the long and square heads carry
    /// <c>PieceCells</c>/<c>PieceOrigins</c> equal to it (spec 5.2 item 5), so the three base bodies of a build share
    /// one grid and every piece meets every head on it. A fresh recipe every call (resolving is cheap; only the lattice,
    /// which meshes, is cached), so a caller may set fields on it without reaching anyone else's copy. A broken row
    /// comes back as the resolver's visible MISS, never as a plausible body (D19, D21).
    /// </summary>
    public BodyRecipe BaseRecipe(string build, string head)
        => BaseRecipe(KitCatalog.Planoman, build, head, out _);

    /// <summary>As <see cref="BaseRecipe(string, string)"/>, with the one-row parse's notices.</summary>
    public BodyRecipe BaseRecipe(string build, string head, out IReadOnlyList<string> notices)
        => BaseRecipe(KitCatalog.Planoman, build, head, out notices);

    /// <summary>A race's base body recipe (spec 5.1 revision 3): the composed row resolved under
    /// <see cref="BaseId(string, string, string)"/>; the race's first head defines the (race, build) lattice and its
    /// other heads are meshed on it.</summary>
    public BodyRecipe BaseRecipe(string race, string build, string head)
        => BaseRecipe(race, build, head, out _);

    /// <summary>
    /// ADDED BY THE PEOPLE BUILD (spec 5.12.1, review 2 RV4R2-14; task F2c): a race's base body at a finer level, the
    /// one-level variant <see cref="LevelVariant.Apply"/> makes from <see cref="BaseRecipe(string, string, string)"/>.
    /// Every head, the lattice head included, is then in piece mode on the (race, build) lattice's LOD0 origin at the
    /// level's cell: "the base body's LOD-H is the round-head base in piece mode at c0 / 2 on its own LOD0 origin". A
    /// null level is today's recipe, unchanged. I1 adds the arm-only selection for LOD-V to this maker.
    /// </summary>
    public BodyRecipe BaseRecipe(string race, string build, string head, LevelVariant? level)
        => BaseRecipe(race, build, head, level, out _);

    /// <summary>As <see cref="BaseRecipe(string, string, string, LevelVariant?)"/>, with the one-row parse's notices.</summary>
    public BodyRecipe BaseRecipe(string race, string build, string head, LevelVariant? level, out IReadOnlyList<string> notices)
    {
        var r = BaseRecipe(race, build, head, out notices);
        return level is null ? r : level.Apply(r, Lattice(race, build), Config);
    }

    /// <summary>As <see cref="BaseRecipe(string, string, string)"/>, with the one-row parse's notices.</summary>
    public BodyRecipe BaseRecipe(string race, string build, string head, out IReadOnlyList<string> notices)
    {
        var list = new List<string>();
        var id = BaseId(race, build, head);
        var row = Config.ParseSpeciesRow(BaseRow(race, build, head), id, SourceFile, list);
        var r = BodyResolver.ResolveRow(id, row, Config, Rows);
        notices = list;
        if (r.IsMiss || head == LatticeHeadOf(race)) return r;
        var lattice = Lattice(race, build);
        r.PieceCells = lattice.Cells.ToArray();
        r.PieceOrigins = lattice.Origins.ToArray();
        // The resolver set Hash before piece mode existed on this recipe; the two tokens are part of what it meshes
        // (spec 5.2 item 1), so the hash is recomputed after them, as every builder sets Hash last.
        r.Hash = r.ComputeHash();
        return r;
    }

    /// <summary>A Planoman build's lattice: <see cref="Lattice(string, string)"/> on Planoman.</summary>
    public BuildLattice Lattice(string build) => Lattice(KitCatalog.Planoman, build);

    /// <summary>
    /// The lattice of one race's build (spec 5.2 item 5, revision 3 5.1): the race's lattice-head base body meshed
    /// normally at LOD0, LOD1 and LOD2, each LOD's kept cell and <c>MeshReport.GridOrigin</c>. Computed once per (race,
    /// build) and kept for this kit's life (it is a pure function of the row, the config and the code, all fixed while
    /// the kit object lives). Per race because a race's body has its own extent: the mesher's cell is the extent over
    /// the grid (fact 20), so a Nerrus meshed on a Planoman lattice would be sampled at another body's spacing.
    /// </summary>
    public BuildLattice Lattice(string race, string build)
        => _lattices.GetOrAdd((race, build), k => new Lazy<BuildLattice>(() => MeasureLattice(k.Race, k.Build),
                                                                         LazyThreadSafetyMode.ExecutionAndPublication)).Value;

    private BuildLattice MeasureLattice(string race, string build)
    {
        var head = LatticeHeadOf(race);
        var r = BaseRecipe(race, build, head);
        if (r.IsMiss)
            throw new InvalidOperationException($"{BaseId(race, build, head)} resolved to MISS ({r.MissReason}), so the build has no lattice for its pieces");
        var cells = new float[3];
        var origins = new Vector3[3];
        for (var lod = 0; lod < 3; lod++)
        {
            BodyMesher.Build(r, Config, lod, _par, out var report);
            if (!(report.Cell > 0f) || !report.GridOrigin.IsFinite())
                throw new InvalidOperationException($"{r.EnemyId} LOD{lod} reported cell {report.Cell} origin {report.GridOrigin}: no lattice (spec 5.2 item 5)");
            cells[lod] = report.Cell;
            origins[lod] = report.GridOrigin;
        }
        return new BuildLattice(cells, origins);
    }
}
