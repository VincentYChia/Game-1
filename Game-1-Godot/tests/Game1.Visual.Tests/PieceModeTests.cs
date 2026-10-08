using Game1.Core.Combat;
using Game1.Core.Data;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// PIECE MODE, THE ONE MESHER CHANGE (PEOPLE_AND_GEAR_BUILD_SPEC 5.2 items 1-4, D27, T16; task W1a).
///
/// A people piece is a recipe much smaller than the body it sits on; left to the mesher's own rules it would mesh
/// at a finer cell on a lattice of its own, and two surfaces a few hundredths apart on unrelated lattices
/// interpenetrate. BodyRecipe.PieceCells and PieceOrigins make the mesher sample a recipe at a given cell on a
/// given lattice. What these cases pin:
///   * T16, inert for enemies: every body bodies-all enumerates (both enemy loaders, every route, plus the
///     BodyFixtures fixtures) resolves with both fields null and a canonical text carrying neither token, so no
///     recipe hash and no disk-cache key moved (the bodies-all and bodies diffs carry the mesh half at the gate);
///   * the tokens appear only when set, and setting either moves the hash;
///   * the lattice is honoured exactly: a body meshed in piece mode on its OWN cell and grid origin is the same
///     mesh, bit for bit, at every LOD; shifting the origin by whole cells changes nothing but rounding, and by
///     half a cell changes the mesh - so the grid is placed by the lattice, not by the recipe's bounds;
///   * GridOrigin is the grid's real first point (in z the bottom of the z-centred grid, a whole number of cells
///     below 0), so a piece that copies it lands on the body's lattice;
///   * piece mode skips the budget loop (one attempt at the given cell) and refuses malformed inputs loudly.
///
/// Mutations that turn this file red: append a token unconditionally in BodyRecipe.CanonicalText (e.g.
/// "|PieceCells=null") - PieceModeIsInertForEnemies; make Fill ignore the lattice origin -
/// HalfACellShiftMovesTheMesh; report lo.Z instead of the centred z0 as GridOrigin - GridOriginIsTheGridsFirstPoint
/// and PieceModeOnTheBodysOwnLatticeIsTheSameMesh; mesh piece mode at Cell(grid) instead of PieceCells[lod] -
/// TheGivenCellIsMeshedExactly and PieceModeSkipsTheBudgetLoop.
/// </summary>
public class PieceModeTests
{
    private readonly ITestOutputHelper _out;

    public PieceModeTests(ITestOutputHelper output) => _out = output;

    private static readonly Lazy<(BodyConfig Cfg, EnemyDatabase Db)> Loaded = new(() =>
    {
        var (cfg, warning, _) = BodyConfig.Load(Env.Root);
        Assert.True(cfg is not null, $"creature-bodies config did not load: {warning}");
        var db = new EnemyDatabase();
        db.LoadFromFiles(Env.Root);
        UpdateLoader.LoadEnemyUpdates(Env.Root, db);
        return (cfg!, db);
    });

    /// <summary>bodies-all's set by bodies-all's rule (spec 10.3): both loader calls, then the fixtures.</summary>
    private static IEnumerable<(string Id, EnemyDefinition Def)> EveryBody()
    {
        var (_, db) = Loaded.Value;
        return db.Enemies.Select(kv => (kv.Key, kv.Value))
                 .Concat(BodyFixtures.Fixtures.Append(BodyFixtures.HoardKeeper).Select(d => ("fixture." + d.EnemyId, d)))
                 .OrderBy(e => e.Item1, StringComparer.Ordinal);
    }

    /// <summary>A fresh resolve of a shipped enemy: its own object, so a case may set piece mode on it freely.</summary>
    private static BodyRecipe Fresh(string id)
    {
        var (cfg, db) = Loaded.Value;
        var r = BodyResolver.Resolve(db.Enemies[id], cfg, Env.Rows);
        Assert.False(r.IsMiss, r.MissReason);
        return r;
    }

    private static readonly ParallelOptions Par = new() { MaxDegreeOfParallelism = 4 };

    [Fact]
    public void PieceModeIsInertForEnemies()
    {
        var (cfg, _) = Loaded.Value;
        var n = 0;
        foreach (var (id, def) in EveryBody())
        {
            var r = BodyResolver.Resolve(def, cfg, Env.Rows);
            Assert.True(r.PieceCells is null, $"{id}: PieceCells set on an enemy recipe");
            Assert.True(r.PieceOrigins is null, $"{id}: PieceOrigins set on an enemy recipe");
            var text = r.CanonicalText();
            Assert.DoesNotContain("PieceCells", text);
            Assert.DoesNotContain("PieceOrigins", text);
            Assert.EndsWith("|MesherVersion=1", text);
            Assert.Equal(BodyRecipe.Fnv1a64(text), r.Hash);
            n++;
        }
        _out.WriteLine($"{n} bodies, none in piece mode");
        Assert.True(n >= 35, $"bodies-all's W0 count is 35; only {n} enumerated");
    }

    [Fact]
    public void EachTokenIsAppendedOnlyWhenSet()
    {
        var r = Fresh("golem_stone");
        var plain = r.CanonicalText();
        var plainHash = r.ComputeHash();

        r.PieceCells = new[] { 0.02f, 0.045f, 0.1f };
        var withCells = r.CanonicalText();
        Assert.Equal(plain + "|PieceCells=0.02,0.045,0.1", withCells);
        Assert.NotEqual(plainHash, r.ComputeHash());

        r.PieceOrigins = new[] { new Vector3(-0.5f, -0.25f, -0.75f), new Vector3(1f, 0f, -1f), new Vector3(0.125f, 0.5f, 0f) };
        Assert.Equal(withCells + "|PieceOrigins=-0.5,-0.25,-0.75;1,0,-1;0.125,0.5,0", r.CanonicalText());
        var bothHash = r.ComputeHash();
        r.PieceOrigins = new[] { new Vector3(-0.5f, -0.25f, -0.75f), new Vector3(1f, 0f, -1f), new Vector3(0.125f, 0.5f, 0.01f) };
        Assert.NotEqual(bothHash, r.ComputeHash());

        r.PieceCells = null;
        r.PieceOrigins = null;
        Assert.Equal(plain, r.CanonicalText());
        Assert.Equal(plainHash, r.ComputeHash());
    }

    [Theory]
    [InlineData("golem_stone")]
    [InlineData("wolf_grey")]
    public void PieceModeOnTheBodysOwnLatticeIsTheSameMesh(string id)
    {
        var (cfg, _) = Loaded.Value;
        var normal = Fresh(id);
        var cells = new float[3];
        var origins = new Vector3[3];
        var hashes = new ulong[3];
        for (var lod = 0; lod < 3; lod++)
        {
            var a = BodyMesher.Build(normal, cfg, lod, Par, out var rep);
            cells[lod] = rep.Cell;
            origins[lod] = rep.GridOrigin;
            hashes[lod] = a.ComputeHash();
        }

        // The same recipe object state in piece mode. Hash is left as resolved ON PURPOSE: the mesher seeds its
        // crack noise with recipe.Hash (spec 3.7), and a recomputed hash (which now carries the two tokens) would
        // repaint the cracks; this case is about where the grid samples, so the seed is held fixed.
        var piece = Fresh(id);
        piece.PieceCells = cells;
        piece.PieceOrigins = origins;
        for (var lod = 0; lod < 3; lod++)
        {
            var a = BodyMesher.Build(piece, cfg, lod, Par, out var rep);
            Assert.Equal(cells[lod], rep.Cell);
            Assert.Equal(origins[lod], rep.GridOrigin);
            Assert.True(hashes[lod] == a.ComputeHash(),
                $"{id} LOD{lod}: piece mode on the body's own cell {cells[lod]} and origin {origins[lod]} meshed differently");
            _out.WriteLine($"{id} LOD{lod}: cell {cells[lod]} origin {origins[lod]} grid {rep.Grid} mesh {hashes[lod]:x16}");
        }
    }

    [Fact]
    public void GridOriginIsTheGridsFirstPoint()
    {
        // Outside piece mode the grid is centred on z = 0 (Fill: z0 = -ceil(max|z| / cell) * cell), so its first
        // point's z is a whole number of cells below 0, computed exactly as the mesher computes it; x and y are
        // the padded minimum, at or below every MASS vertex. That z is what a piece must reuse.
        var (cfg, _) = Loaded.Value;
        foreach (var id in new[] { "golem_stone", "wolf_grey", "beetle_brown" })
        {
            var r = Fresh(id);
            for (var lod = 0; lod < 3; lod++)
            {
                var a = BodyMesher.Build(r, cfg, lod, Par, out var rep);
                var k = (int)Math.Round(-rep.GridOrigin.Z / rep.Cell);
                Assert.True(k >= 1, $"{id} LOD{lod}: grid origin z {rep.GridOrigin.Z} is not below 0");
                Assert.Equal(-k * rep.Cell, rep.GridOrigin.Z);
                for (var v = 0; v < rep.MassVertexCount; v++)
                {
                    var p = a.Positions[v] / r.Unit;
                    Assert.True(p.X >= rep.GridOrigin.X && p.Y >= rep.GridOrigin.Y && p.Z >= rep.GridOrigin.Z,
                                $"{id} LOD{lod}: MASS vertex {p} below the grid origin {rep.GridOrigin}");
                }
            }
        }
    }

    [Fact]
    public void WholeCellShiftsKeepTheLattice()
    {
        // Moving the origin by whole cells names the same lattice (up to the float rounding of O + k * cell), so the
        // sampled field and the mesh are the same: the grid is placed on the lattice, wherever the origin is written.
        var (cfg, _) = Loaded.Value;
        var (cells, origins) = Lattice("golem_stone");
        var shifted = Fresh("golem_stone");
        shifted.PieceCells = cells;
        shifted.PieceOrigins = origins.Select((o, l) => o + new Vector3(3f, -2f, 5f) * cells[l]).ToArray();
        var reference = Fresh("golem_stone");
        reference.PieceCells = cells;
        reference.PieceOrigins = origins;
        for (var lod = 0; lod < 3; lod++)
        {
            var a = BodyMesher.Build(reference, cfg, lod, Par, out _);
            var b = BodyMesher.Build(shifted, cfg, lod, Par, out var rep);
            Assert.Equal(shifted.PieceOrigins[lod], rep.GridOrigin);
            Assert.Equal(a.IndicesCcw, b.IndicesCcw);
            Assert.Equal(a.Positions.Length, b.Positions.Length);
            var worst = a.Positions.Zip(b.Positions, (p, q) => (p - q).Length()).Max();
            Assert.True(worst < 1e-4f * reference.Unit, $"LOD{lod}: a whole-cell shift moved a vertex by {worst} tiles");
        }
    }

    [Fact]
    public void HalfACellShiftMovesTheMesh()
    {
        // The other half of the claim: an origin half a cell off is a different lattice, and the mesh must say so.
        // A Fill that ignored the origin (meshing on the recipe's own bounds) would produce the same mesh here.
        var (cfg, _) = Loaded.Value;
        var (cells, origins) = Lattice("golem_stone");
        var reference = Fresh("golem_stone");
        reference.PieceCells = cells;
        reference.PieceOrigins = origins;
        var half = Fresh("golem_stone");
        half.PieceCells = cells;
        half.PieceOrigins = origins.Select((o, l) => o + new Vector3(0.5f, 0.5f, 0.5f) * cells[l]).ToArray();
        for (var lod = 0; lod < 3; lod++)
        {
            var a = BodyMesher.Build(reference, cfg, lod, Par, out _);
            var b = BodyMesher.Build(half, cfg, lod, Par, out _);
            Assert.NotEqual(a.ComputeHash(), b.ComputeHash());
            var same = a.Positions.Length == b.Positions.Length &&
                       a.Positions.Zip(b.Positions, (p, q) => (p - q).Length()).Max() < 1e-4f * reference.Unit;
            Assert.False(same, $"LOD{lod}: half a cell of origin moved no vertex");
        }
    }

    [Fact]
    public void PieceModeSkipsTheBudgetLoop()
    {
        // At a cell finer than LOD0's budget allows, the normal loop would fall back to a coarser grid; piece mode
        // keeps its one attempt (spec 5.2 item 2) and says it is over budget.
        var (cfg, _) = Loaded.Value;
        var (cells, origins) = Lattice("golem_stone");
        var fine = Fresh("golem_stone");
        // 0.6, not 0.5: the body's cell is its extent over 53, and half of it is the extent over 106 exactly, so a
        // mesher that dropped the given cell for Cell(round(extent / cell)) would still land on it at 0.5.
        fine.PieceCells = new[] { cells[0] * 0.6f, cells[1], cells[2] };
        fine.PieceOrigins = origins;
        var a = BodyMesher.Build(fine, cfg, 0, Par, out var rep);
        Assert.Equal(cells[0] * 0.6f, rep.Cell);
        Assert.True(a.Positions.Length > cfg.Mesher.VertBudget.Lod0, $"{a.Positions.Length} vertices is not over the LOD0 budget");
        Assert.Contains(a.Stats.Notices, s => s.Contains("in piece mode", StringComparison.Ordinal) && s.Contains("over its budget", StringComparison.Ordinal));
    }

    [Fact]
    public void TheGivenCellIsMeshedExactly()
    {
        // A piece meshes at its BUILD's cell, which is never this recipe's extent over a whole grid count: the cell
        // must arrive exactly as given at every LOD, not as Cell(round(extent / cell)).
        var (cfg, _) = Loaded.Value;
        var (cells, origins) = Lattice("golem_stone");
        var given = cells.Select(c => c * 1.13f).ToArray();
        var r = Fresh("golem_stone");
        r.PieceCells = given;
        r.PieceOrigins = origins;
        for (var lod = 0; lod < 3; lod++)
        {
            BodyMesher.Build(r, cfg, lod, Par, out var rep);
            Assert.Equal(given[lod], rep.Cell);
            Assert.Equal(origins[lod], rep.GridOrigin);
        }
    }

    [Fact]
    public void MalformedPieceModeIsRefused()
    {
        var (cfg, _) = Loaded.Value;
        var (cells, origins) = Lattice("golem_stone");

        var two = Fresh("golem_stone");
        two.PieceCells = new[] { cells[0], cells[1] };
        Assert.Throws<InvalidOperationException>(() => BodyMesher.Build(two, cfg, 0, Par));

        var nan = Fresh("golem_stone");
        nan.PieceCells = new[] { cells[0], float.NaN, cells[2] };
        Assert.Throws<InvalidOperationException>(() => BodyMesher.Build(nan, cfg, 0, Par));

        var originOnly = Fresh("golem_stone");
        originOnly.PieceOrigins = origins;
        Assert.Throws<InvalidOperationException>(() => BodyMesher.Build(originOnly, cfg, 0, Par));

        var shortOrigins = Fresh("golem_stone");
        shortOrigins.PieceCells = cells;
        shortOrigins.PieceOrigins = new[] { origins[0] };
        Assert.Throws<InvalidOperationException>(() => BodyMesher.Build(shortOrigins, cfg, 0, Par));
    }

    /// <summary>The body's own lattice: its kept cell and grid origin at each LOD, from a normal build.</summary>
    private static (float[] Cells, Vector3[] Origins) Lattice(string id)
    {
        var (cfg, _) = Loaded.Value;
        var r = Fresh(id);
        var cells = new float[3];
        var origins = new Vector3[3];
        for (var lod = 0; lod < 3; lod++)
        {
            BodyMesher.Build(r, cfg, lod, Par, out var rep);
            cells[lod] = rep.Cell;
            origins[lod] = rep.GridOrigin;
        }
        return (cells, origins);
    }
}
