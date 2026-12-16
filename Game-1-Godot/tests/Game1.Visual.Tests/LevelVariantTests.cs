using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// THE LEVEL VARIANT MAKERS (PEOPLE_AND_GEAR_BUILD_SPEC 5.12.1, D175, D178; review 2 RV4R2-14, fact 181; task F2c).
///
/// LOD-H (cell / 2) and LOD-V (cell / 4) are the same recipes as LOD0, meshed finer, on the same lattice origin.
/// <c>PeopleKit.BaseRecipe(race, build, head, level)</c> and <c>PieceBuilder.Build(..., level)</c> make them through one
/// rule (<see cref="LevelVariant.Apply"/>). What these cases pin:
///   * every Planoman base builds at .h and .v with one level each, at the lattice's LOD0 cell over the divisor, on the
///     LOD0 origin, its id carrying the level's segment, its caps lifted by the divisor (EveryPlanomanBaseBuildsAtHAndV);
///   * every LOD0 lattice point is a lattice point of the finer level, exactly, by the mesher's own expression
///     (EveryLod0LatticePointIsAFinerLatticePoint);
///   * a toy piece (a real kit piece) builds at .h and .v, its parts and their PieceHash untouched (AToyPieceBuildsAtHAndV);
///   * the LOD0-LOD2 recipes are today's: no level token, the same text and hash as the maker without a level
///     (TheLod0ToLod2RecipesAreUnchanged; the [peoplehash] lines are the probe's half);
///   * only LOD-H and LOD-V are people variants, on power-of-two divisors (OnlyTheFinerPeopleLevelsAreVariants).
///
/// Mutation that turns this file red (records of task F2c): the variant on LOD1's origin instead of LOD0's
/// (EveryLod0LatticePointIsAFinerLatticePoint, EveryPlanomanBaseBuildsAtHAndV).
/// </summary>
public class LevelVariantTests
{
    private readonly ITestOutputHelper _out;

    public LevelVariantTests(ITestOutputHelper output) => _out = output;

    private static PeopleKit Kit => PeopleShipped.Kit.Value;
    private static BodyConfig Cfg => PeopleShipped.Config.Value;
    private static readonly ParallelOptions Par = new() { MaxDegreeOfParallelism = 4 };

    /// <summary>The spec's levels block (5.12.1: hCellDiv 2, vArmCellDiv 4), as F1c's LookContextTests fixture writes it;
    /// the shipped file is F2a's and is read by the same <see cref="LevelVariant.For"/>.</summary>
    // FW1: the shipped block carries the sharp-rim angle (levels.sharpDeg 35, the joint window's item 1), which the
    // variant makers do not read (it is a recipe switch the tiered builders set), so the cases below are unchanged by it.
    private static readonly DetailLevels Levels = new(6, 2, 4, 8, 7, 0.5) { SharpDeg = 35 };

    private static LevelVariant H => LevelVariant.For(GearGrammar.DetailLevel.LodH, Levels);
    private static LevelVariant V => LevelVariant.For(GearGrammar.DetailLevel.LodV, Levels);

    /// <summary>
    /// JF (the review of F2c, minor 3): every case here reads the hand-written <see cref="Levels"/> block; this one ties
    /// it to the SHIPPED gear-details.json (F2a's levels row, read through F2a's own loader), so the variants the game's
    /// makers build (PeopleLibrary reads the loaded library's levels through <see cref="LevelVariant.For"/>) are exactly
    /// the ones these cases pin. A shipped hCellDiv or vArmCellDiv that moves turns it red - the shipped LOD-H and LOD-V
    /// would then have left what the cases above proved, silently.
    /// </summary>
    [Fact]
    public void TheShippedLevelsBlockIsTheOneTheseCasesPin()
    {
        var (cfg, warning, notices) = GearDetailsConfig.Load(Env.Root);
        Assert.True(cfg is not null, $"gear-details*.json did not load: {warning}; {string.Join("; ", notices)}");
        var shipped = cfg!.Levels;
        _out.WriteLine($"shipped levels: {shipped}");
        Assert.Equal(Levels, shipped);
        Assert.Equal(H, LevelVariant.For(GearGrammar.DetailLevel.LodH, shipped));
        Assert.Equal(V, LevelVariant.For(GearGrammar.DetailLevel.LodV, shipped));
    }

    [Fact]
    public void EveryPlanomanBaseBuildsAtHAndV()
    {
        foreach (var build in PeopleKit.Builds)
        {
            var lattice = Kit.Lattice(build);
            foreach (var head in PeopleKit.Heads)
                foreach (var level in new[] { H, V })
                {
                    var r = Kit.BaseRecipe(KitCatalog.Planoman, build, head, level);
                    Assert.False(r.IsMiss, r.MissReason);
                    Assert.Equal(PeopleKit.BaseId(build, head) + level.Segment, r.EnemyId);
                    Assert.Equal(level.Letter.ToString(), r.PieceLevels);
                    Assert.Equal(new[] { lattice.Cells[0] / level.CellDiv }, r.PieceCells);
                    Assert.Equal(new[] { lattice.Origins[0] }, r.PieceOrigins);
                    Assert.Equal(BodyGeometry.BlobMaxDefault * level.CellDiv, r.BlobMax);
                    Assert.Equal(BodyGeometry.SlabMaxDefault * level.CellDiv, r.SlabMax);
                    Assert.Equal(Cfg.Mesher.RingVerts.Max * level.CellDiv, r.RingMax);
                    Assert.Equal(r.ComputeHash(), r.Hash);
                    var a = BodyMesher.Build(r, Cfg, 0, Par, out var rep);
                    Assert.Equal(lattice.Cells[0] / level.CellDiv, rep.Cell);
                    Assert.Equal(lattice.Origins[0], rep.GridOrigin);
                    Assert.Throws<ArgumentOutOfRangeException>(() => BodyMesher.Build(r, Cfg, 1, Par));
                    var lod0 = BodyMesher.Build(Kit.BaseRecipe(KitCatalog.Planoman, build, head), Cfg, 0, Par).Positions.Length;
                    _out.WriteLine($"{r.EnemyId}: {a.Positions.Length} vertices at cell {rep.Cell:0.######} ({(float)a.Positions.Length / lod0:0.0}x LOD0's {lod0})");
                    Assert.True(a.Positions.Length > 2 * lod0, $"{r.EnemyId} has {a.Positions.Length} vertices, not finer than LOD0's {lod0}");
                }
        }
    }

    [Fact]
    public void EveryLod0LatticePointIsAFinerLatticePoint()
    {
        foreach (var build in PeopleKit.Builds)
        {
            var lattice = Kit.Lattice(build);
            var c0 = lattice.Cells[0];
            var o = lattice.Origins[0];
            foreach (var level in new[] { H, V })
            {
                var r = Kit.BaseRecipe(KitCatalog.Planoman, build, "round", level);
                var cf = r.PieceCells![0];
                var of = r.PieceOrigins![0];
                Assert.Equal(o, of);
                // The mesher places lattice point k at origin + k x cell (BodyMesher's Fill and SurfaceNets, per axis). A
                // LOD0 point k must be the finer level's point k x divisor, bit for bit, along all three axes.
                for (var k = -400; k <= 400; k++)
                {
                    var kf = k * level.CellDiv;
                    Assert.Equal(o.X + k * c0, of.X + kf * cf);
                    Assert.Equal(o.Y + k * c0, of.Y + kf * cf);
                    Assert.Equal(o.Z + k * c0, of.Z + kf * cf);
                }
            }
        }
    }

    [Fact]
    public void AToyPieceBuildsAtHAndV()
    {
        var builder = PeopleShipped.Builder.Value;
        var piece = PeopleShipped.EveryWornPiece.Value.First(p => p.Slot == "TORSO");
        var plain = builder.Build(KitCatalog.Planoman, "standard", "round", piece, false);
        var lattice = Kit.Lattice("standard");
        foreach (var level in new[] { H, V })
        {
            var res = builder.Build(KitCatalog.Planoman, "standard", "round", piece, false, level);
            Assert.Null(res.InvalidReason);
            var r = res.Recipe;
            Assert.Equal(plain.Recipe.EnemyId + level.Segment, r.EnemyId);
            Assert.Equal(level.Letter.ToString(), r.PieceLevels);
            Assert.Equal(new[] { lattice.Cells[0] / level.CellDiv }, r.PieceCells);
            Assert.Equal(new[] { lattice.Origins[0] }, r.PieceOrigins);
            // The same parts, PieceHash included. A part record holds arrays, which a record compares by reference, so
            // the parts are compared through the canonical text: the variant's text with LOD0's parts swapped in must
            // not move, which holds exactly when every part writes the same canonical object.
            Assert.Equal(plain.Recipe.Parts.Length, r.Parts.Length);
            for (var i = 0; i < r.Parts.Length; i++)
            {
                Assert.Equal(plain.Recipe.Parts[i].Id, r.Parts[i].Id);
                Assert.Equal(plain.Recipe.Parts[i].PieceHash, r.Parts[i].PieceHash);
            }
            var own = r.Parts;
            var text = r.CanonicalText();
            r.Parts = plain.Recipe.Parts;
            Assert.Equal(text, r.CanonicalText());
            r.Parts = own;
            var a = BodyMesher.Build(r, Cfg, 0, Par, out var rep);
            Assert.Equal(lattice.Cells[0] / level.CellDiv, rep.Cell);
            Assert.True(a.Positions.Length > 0);
            _out.WriteLine($"{r.EnemyId}: {a.Positions.Length} vertices");
        }
        var none = builder.Build(KitCatalog.Planoman, "standard", "round", piece, false, null);
        Assert.Equal(plain.Recipe.CanonicalText(), none.Recipe.CanonicalText());
    }

    [Fact]
    public void TheLod0ToLod2RecipesAreUnchanged()
    {
        foreach (var build in PeopleKit.Builds)
            foreach (var head in PeopleKit.Heads)
            {
                var today = Kit.BaseRecipe(build, head);
                var viaLevel = Kit.BaseRecipe(KitCatalog.Planoman, build, head, null);
                Assert.Equal(today.CanonicalText(), viaLevel.CanonicalText());
                Assert.Equal(today.Hash, viaLevel.Hash);
                foreach (var t in ToyBodies.Tokens) Assert.DoesNotContain(t, today.CanonicalText());
                Assert.Null(today.PieceLevels);
                Assert.Null(today.BlobMax);
                Assert.Null(today.SlabMax);
                Assert.Null(today.RingMax);
            }
    }

    [Fact]
    public void OnlyTheFinerPeopleLevelsAreVariants()
    {
        Assert.Equal('h', H.Letter);
        Assert.Equal(2, H.CellDiv);
        Assert.Equal('v', V.Letter);
        Assert.Equal(4, V.CellDiv);
        foreach (var level in new[] { GearGrammar.DetailLevel.V, GearGrammar.DetailLevel.Lod0, GearGrammar.DetailLevel.Lod1, GearGrammar.DetailLevel.Lod2 })
            Assert.Throws<ArgumentException>(() => LevelVariant.For(level, Levels));
        Assert.Throws<ArgumentException>(() => new LevelVariant('h', 3));
        Assert.Throws<ArgumentException>(() => new LevelVariant('h', 1));
        Assert.Throws<ArgumentException>(() => new LevelVariant('0', 2));
        // A variant of a variant is refused: the variant is made from a LOD0-LOD2 recipe.
        var r = Kit.BaseRecipe(KitCatalog.Planoman, "standard", "round", H);
        Assert.Throws<InvalidOperationException>(() => H.Apply(r, Kit.Lattice("standard"), Cfg));
    }
}
