using System.Globalization;
using Game1.Godot;
using Godot;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// Spec 9.1 BodyDeterminismTests and 4.4: the recipe hash is identical over resolves; the mesh hash (FNV-1a 64
/// over every BodyArrays array) is identical over builds, over MaxDegreeOfParallelism 1 and 8, and over two
/// processes. The synthetic cases hash a recipe that touches every stage the mesher has - joins, a subtract,
/// regions, crack noise, a bone split, DETAIL with a fillet, a Flame part - through the analytic geometry seam;
/// the [GATE] cases do the same for golem_stone through the real pipeline, and run the Headless probe twice.
/// </summary>
public class BodyDeterminismTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void MeshHashIsIdenticalOverBuildsAndThreadCounts(int lod)
    {
        var r = M.Busy();
        var one = M.Build(r, M.Config(), lod, out _, par: new ParallelOptions { MaxDegreeOfParallelism = 1 });
        var eight = M.Build(r, M.Config(), lod, out _, par: new ParallelOptions { MaxDegreeOfParallelism = 8 });
        var again = M.Build(r, M.Config(), lod, out _, par: new ParallelOptions { MaxDegreeOfParallelism = 8 });
        Assert.True(one.Positions.Length > 100 && one.FlameIndicesCcw.Length > 0, "the fixture must exercise MASS, DETAIL and Flame");
        Assert.Equal(one.ComputeHash(), eight.ComputeHash());
        Assert.Equal(eight.ComputeHash(), again.ComputeHash());
        // The hash agreeing is only worth something if the arrays do: compare them outright too.
        Assert.Equal(one.Positions, eight.Positions);
        Assert.Equal(one.IndicesCcw, eight.IndicesCcw);
        Assert.Equal(one.Colors, eight.Colors);
        Assert.Equal(one.Weights, eight.Weights);
    }

    [Fact]
    public void MeshHashSeesEveryArray()
    {
        var baseline = M.Build(M.Busy(), M.Config(), 0, out _);
        var h = baseline.ComputeHash();
        foreach (var poke in new Action<BodyArrays>[]
                 {
                     a => a.Positions[3] += new Vector3(1e-6f, 0, 0),
                     a => a.Normals[3] = -a.Normals[3],
                     a => a.Colors[3] = a.Colors[3] with { A = a.Colors[3].A * 0.5f },
                     a => a.Custom0[3] ^= 1,
                     a => a.Custom1[3] ^= 1,
                     a => a.Bones[1] ^= 1,
                     a => a.Weights[0] *= 0.5f,
                     a => (a.IndicesCcw[1], a.IndicesCcw[2]) = (a.IndicesCcw[2], a.IndicesCcw[1]),
                     a => (a.FlameIndicesCcw[1], a.FlameIndicesCcw[2]) = (a.FlameIndicesCcw[2], a.FlameIndicesCcw[1]),
                 })
        {
            var copy = M.Build(M.Busy(), M.Config(), 0, out _);
            Assert.Equal(h, copy.ComputeHash());
            poke(copy);
            Assert.NotEqual(h, copy.ComputeHash());
        }
    }

    [Fact]
    public void MissMeshHashIsStable()
    {
        Assert.Equal(BodyMissMesh.Build(1.4f).ComputeHash(), BodyMissMesh.Build(1.4f).ComputeHash());
        Assert.NotEqual(BodyMissMesh.Build(1.4f).ComputeHash(), BodyMissMesh.Build(2f).ComputeHash());
    }

    // ---- GATE ------------------------------------------------------------------------------------------------

    [Fact]
    [Trait(BodyTestGates.Trait, BodyTestGates.Gate)]
    public void RecipeHashIsIdenticalOverTwoResolves()
    {
        var (cfg, rows, db) = Shipped.Load();
        var def = db.Enemies["golem_stone"];
        var a = BodyResolver.Resolve(def, cfg, rows);
        var b = BodyResolver.Resolve(def, cfg, rows);
        Assert.False(a.IsMiss, a.MissReason);
        Assert.Equal(a.Hash, b.Hash);
        Assert.Equal(a.ComputeHash(), a.Hash);
    }

    [Fact]
    [Trait(BodyTestGates.Trait, BodyTestGates.Gate)]
    public void GolemMeshHashIsIdenticalOverBuildsAndThreadCounts()
    {
        var (r, cfg) = Shipped.Golem();
        for (var lod = 0; lod <= 2; lod++)
        {
            var one = BodyMesher.Build(r, cfg, lod, new ParallelOptions { MaxDegreeOfParallelism = 1 });
            var eight = BodyMesher.Build(r, cfg, lod, new ParallelOptions { MaxDegreeOfParallelism = 8 });
            var again = BodyMesher.Build(r, cfg, lod, new ParallelOptions { MaxDegreeOfParallelism = 8 });
            Assert.Equal(one.ComputeHash(), eight.ComputeHash());
            Assert.Equal(eight.ComputeHash(), again.ComputeHash());
        }
    }

    [Fact]
    [Trait(BodyTestGates.Trait, BodyTestGates.Gate)]
    public void HeadlessBodiesModeAgreesAcrossProcessesAndWithInProcess()
    {
        var first = Probe.Run("bodies");
        var second = Probe.Run("bodies");
        Assert.False(first.Crashed, first.Report);
        Assert.Equal(0, first.ExitCode);
        Assert.Equal(0, second.ExitCode);

        var a = HashLines(first.StdOut);
        var b = HashLines(second.StdOut);
        Assert.Contains("golem_stone", a.Keys);
        Assert.Equal(a, b);

        var (cfg, rows, db) = Shipped.Load();
        foreach (var (id, (recipeHash, meshHash)) in a)
        {
            var r = BodyResolver.Resolve(db.Enemies[id], cfg, rows);
            Assert.Equal(recipeHash, r.Hash);
            Assert.Equal(meshHash, BodyMesher.Build(r, cfg, 0, null).ComputeHash());
        }
    }

    /// <summary>The [bodyhash] lines as id -> (recipe hash, LOD0 mesh hash), parsed as numbers so the check is
    /// on the values the spec names and not on how the probe happens to spell them.</summary>
    private static Dictionary<string, (ulong Recipe, ulong Mesh)> HashLines(string stdout)
    {
        var map = new Dictionary<string, (ulong, ulong)>(StringComparer.Ordinal);
        foreach (var line in stdout.Split('\n'))
        {
            var f = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (f.Length != 4 || f[0] != "[bodyhash]") continue;
            map.Add(f[1], (ulong.Parse(f[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                           ulong.Parse(f[3], NumberStyles.HexNumber, CultureInfo.InvariantCulture)));
        }
        return map;
    }
}
