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
/// LOD2 of the round-head base body of that build. Every other base body of the build (the long and square heads) and
/// every piece built for it are meshed in piece mode on exactly these, so two surfaces a few hundredths apart are never
/// tessellated on unrelated grids.
/// </summary>
public sealed record BuildLattice(float[] Cells, Vector3[] Origins);

/// <summary>
/// The people base bodies (spec 3.1.1, 3.1.2, 5.1, D25, D26): humanoid-kit.json's <c>base</c> species row with a build
/// and a head shape applied, parsed against the loaded creature-body config and resolved through the species route with
/// the row injected, never added to <c>cfg.Species</c>. Three builds x three heads = the 9 base recipes; the round-head
/// recipe of each build is meshed normally and its kept cells and grid origins ARE the build's lattice.
///
/// WHY the build edits the JSON rather than the resolved recipe: the row is then validated by the body system's own
/// species parser and resolved by its own route (bones, palette, sockets, mirrors), so a build can never produce a body
/// the creature system would refuse, and the recipe hash covers the build because the build is in the row.
/// </summary>
public sealed class PeopleKit
{
    /// <summary>The file the base row lives in: the source file a parsed row names, so a notice points at it.</summary>
    public const string SourceFile = KitCatalog.FileName;

    /// <summary>The closed build and head sets in their canonical order (spec 3.1.2, D23, D24).</summary>
    public static readonly IReadOnlyList<string> Builds = new[] { "slim", "standard", "broad" };
    public static readonly IReadOnlyList<string> Heads = new[] { "round", "long", "square" };

    /// <summary>The head whose base body defines a build's lattice (spec 5.2 item 5).</summary>
    public const string LatticeHead = "round";

    private readonly ConcurrentDictionary<string, Lazy<BuildLattice>> _lattices = new(StringComparer.Ordinal);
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

    /// <summary>The recipe id of a base body: <c>people.base.&lt;build&gt;.&lt;head&gt;</c> (spec 5.1).</summary>
    public static string BaseId(string build, string head) => $"people.base.{build}.{head}";

    /// <summary>
    /// The base species row for a build and head, as JSON (spec 3.1.2): a deep copy of <c>base</c> with
    /// <list type="bullet">
    /// <item><c>fit</c> replaced by the build's (height is the main build axis);</item>
    /// <item>every arm control's z shifted by shoulderZ x (armZ - 1), and every leg control's z and the foot's by
    ///   hipZ x (legZ - 1), the shoulder and hip read from the row's own first controls (0.135 and 0.060 shipped), so
    ///   the whole limb moves with its root;</item>
    /// <item>a and b of every arm and leg profile key, and the radii of the hand and foot blobs, multiplied by limb;</item>
    /// <item>the head blob's radii and exponent replaced by the head shape's.</item>
    /// </list>
    /// Nothing else changes per build (D23): not the torso, the neck, the head's place or the spine bone.
    /// </summary>
    public JsonObject BaseRow(string build, string head)
    {
        if (!Catalog.Builds.TryGetValue(build, out var b))
            throw new ArgumentException($"'{build}' is not a build of {SourceFile} (spec 3.1.2)", nameof(build));
        if (!Catalog.Heads.TryGetValue(head, out var h))
            throw new ArgumentException($"'{head}' is not a head shape of {SourceFile} (spec 3.1.2)", nameof(head));
        var row = Catalog.BaseCopy();
        row["fit"] = b.Fit;
        foreach (var bone in (row["bones"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
        {
            var id = (string?)bone["id"];
            if (id is not ("arm.R" or "leg.R") || bone["ctrl"] is not JsonArray ctrl || ctrl.Count == 0) continue;
            var rootZ = Num(ctrl[0]![2]);
            var shift = rootZ * ((id == "arm.R" ? b.ArmZ : b.LegZ) - 1.0);
            foreach (var c in ctrl.OfType<JsonArray>()) c[2] = Num(c[2]) + shift;
            if (bone["foot"] is JsonArray foot) foot[2] = Num(foot[2]) + shift;
        }
        foreach (var part in (row["parts"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
        {
            switch ((string?)part["id"])
            {
                case "arm.R" or "leg.R" when part["prof"] is JsonArray prof:
                    foreach (var k in prof.OfType<JsonArray>())
                    {
                        k[1] = Num(k[1]) * b.Limb;
                        k[2] = Num(k[2]) * b.Limb;
                    }
                    break;
                case "hand.R" or "foot.R" when part["radii"] is JsonArray radii:
                    for (var i = 0; i < 3; i++) radii[i] = Num(radii[i]) * b.Limb;
                    break;
                case "head":
                    part["radii"] = new JsonArray(h.Radii.X, h.Radii.Y, h.Radii.Z);
                    part["e"] = h.E;
                    break;
            }
        }
        return row;
    }

    /// <summary>
    /// A base body's recipe (spec 5.1): <see cref="BaseRow"/> parsed by <c>cfg.ParseSpeciesRow</c> under the id
    /// <c>people.base.&lt;build&gt;.&lt;head&gt;</c> and resolved by <c>BodyResolver.ResolveRow</c>. The round head of a
    /// build is meshed normally and defines the build's lattice; the long and square heads carry
    /// <c>PieceCells</c>/<c>PieceOrigins</c> equal to it (spec 5.2 item 5), so the three base bodies of a build share
    /// one grid and every piece meets every head on it. A fresh recipe every call (resolving is cheap; only the lattice,
    /// which meshes, is cached), so a caller may set fields on it without reaching anyone else's copy. A broken row
    /// comes back as the resolver's visible MISS, never as a plausible body (D19, D21).
    /// </summary>
    public BodyRecipe BaseRecipe(string build, string head)
        => BaseRecipe(build, head, out _);

    /// <summary>As <see cref="BaseRecipe(string, string)"/>, with the one-row parse's notices.</summary>
    public BodyRecipe BaseRecipe(string build, string head, out IReadOnlyList<string> notices)
    {
        var list = new List<string>();
        var id = BaseId(build, head);
        var row = Config.ParseSpeciesRow(BaseRow(build, head), id, SourceFile, list);
        var r = BodyResolver.ResolveRow(id, row, Config, Rows);
        notices = list;
        if (r.IsMiss || head == LatticeHead) return r;
        var lattice = Lattice(build);
        r.PieceCells = lattice.Cells.ToArray();
        r.PieceOrigins = lattice.Origins.ToArray();
        // The resolver set Hash before piece mode existed on this recipe; the two tokens are part of what it meshes
        // (spec 5.2 item 1), so the hash is recomputed after them, as every builder sets Hash last.
        r.Hash = r.ComputeHash();
        return r;
    }

    /// <summary>
    /// The build's lattice (spec 5.2 item 5): the round-head base body meshed normally at LOD0, LOD1 and LOD2, each
    /// LOD's kept cell and <c>MeshReport.GridOrigin</c>. Computed once per build and kept for this kit's life (it is a
    /// pure function of the row, the config and the code, all fixed while the kit object lives).
    /// </summary>
    public BuildLattice Lattice(string build)
        => _lattices.GetOrAdd(build, b => new Lazy<BuildLattice>(() => MeasureLattice(b), LazyThreadSafetyMode.ExecutionAndPublication)).Value;

    private BuildLattice MeasureLattice(string build)
    {
        var r = BaseRecipe(build, LatticeHead);
        if (r.IsMiss)
            throw new InvalidOperationException($"{BaseId(build, LatticeHead)} resolved to MISS ({r.MissReason}), so the build has no lattice for its pieces");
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

    private static double Num(JsonNode? n) => n?.GetValue<double>() ?? throw new FormatException($"{SourceFile} base: a number is missing");
}
