using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// THE CREASE-LOOP EMITTER (PEOPLE_AND_GEAR_BUILD_SPEC 5.12.2, D144; task F2c), with the ring snap and the lifted caps.
///
/// Smooth and hard edges are a recipe switch on DETAIL slabs and lofts: at every face edge two extra rows (at the bevel
/// and at 0.3 of it) keep a rolled edge's curvature in a strip one bevel wide instead of one face quad wide, and a dihedral
/// above <c>CreaseDeg</c> (35) splits normals, so a hard corner reads hard and a blade's edge is a line. What these cases
/// pin:
///   * a creased slab with a hard (bevel 0) corner splits its normals at every edge vertex and keeps the exact face
///     normal everywhere inside a face; the same slab without the switch has one normal per position
///     (ACreasedHardSlabSplitsItsEdges);
///   * a creased rolled slab gains rows at the line where the face meets the roll and inside the roll, its face is flat
///     to the tangent line, and the roll does not split (ACreasedRolledSlabKeepsItsRows);
///   * the rows do not depend on the ring count, so they survive LOD1's ring scale (TheRowsSurviveTheRingScale);
///   * a creased diamond loft splits at its four section corners and its flat end rims (ACreasedDiamondLoftSplits);
///   * the ring snap puts a vertex on every quarter of a section (RingSnapPutsAVertexOnEveryCorner);
///   * the mesher passes the recipe's switches to the emitters, and only that recipe's (TheMesherHonoursTheSwitches).
///
/// Mutations that turn this file red (records of task F2c): the crease slab normals smoothed instead of creased
/// (ACreasedHardSlabSplitsItsEdges); the crease rows left out (ACreasedRolledSlabKeepsItsRows).
/// </summary>
public class CreaseEmitterTests
{
    private readonly ITestOutputHelper _out;

    public CreaseEmitterTests(ITestOutputHelper output) => _out = output;

    private static readonly IReadOnlyDictionary<string, BodyGeometry.BoneSpline> NoBones =
        new Dictionary<string, BodyGeometry.BoneSpline>(StringComparer.Ordinal);

    private static readonly BodyGeometry.EmitSwitches Crease = BodyGeometry.EmitSwitches.Default with { CreaseDeg = 35f };

    private static BodyGeometry.PartMesh Emit(string json, float cell, BodyGeometry.EmitSwitches sw, float ringScale = 1f)
        => BodyGeometry.Bake(ToyBodies.Part(json), NoBones, cell, true).Emit(cell, 7, 22, ringScale, sw);

    private static string Slab(float bevel)
        => "{\"id\":\"plate\",\"kind\":\"slab\",\"swatch\":\"body\",\"rides\":\"root\",\"fuse\":\"detail\",\"center\":[0,0,0],"
           + "\"half\":[0.1,0.05,0.08],\"bevel\":" + bevel.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}";

    /// <summary>Every position of a mesh with the distinct normals its vertices carry there (exact positions: the
    /// crease copies a vertex's position bit for bit).</summary>
    private static Dictionary<Vector3, List<Vector3>> NormalsByPosition(BodyGeometry.PartMesh m)
    {
        var d = new Dictionary<Vector3, List<Vector3>>();
        for (var v = 0; v < m.Positions.Count; v++)
        {
            if (!d.TryGetValue(m.Positions[v], out var l)) d[m.Positions[v]] = l = new List<Vector3>();
            if (!l.Any(n => n.Dot(m.Normals[v]) > 0.9999f)) l.Add(m.Normals[v]);
        }
        return d;
    }

    private static bool Near(float a, float b) => MathF.Abs(a - b) <= 1e-5f;

    [Fact]
    public void ACreasedHardSlabSplitsItsEdges()
    {
        var hx = 0.1f; var hy = 0.05f; var hz = 0.08f;
        var m = Emit(Slab(0f), 0.02f, Crease);
        var byPos = NormalsByPosition(m);
        var edgeVerts = 0;
        foreach (var (p, normals) in byPos)
        {
            var onX = Near(MathF.Abs(p.X), hx); var onY = Near(MathF.Abs(p.Y), hy); var onZ = Near(MathF.Abs(p.Z), hz);
            var faces = (onX ? 1 : 0) + (onY ? 1 : 0) + (onZ ? 1 : 0);
            if (faces >= 2)
            {
                edgeVerts++;
                Assert.True(normals.Count == faces, $"edge vertex {p} carries {normals.Count} normals, not {faces}");
            }
            else
            {
                Assert.True(normals.Count == 1, $"face vertex {p} was split");
                var want = onX ? new Vector3(MathF.Sign(p.X), 0f, 0f) : onY ? new Vector3(0f, MathF.Sign(p.Y), 0f) : new Vector3(0f, 0f, MathF.Sign(p.Z));
                Assert.True(normals[0].Dot(want) > 0.99999f, $"face vertex {p} normal {normals[0]} is not its face's {want}");
            }
        }
        _out.WriteLine($"hard slab: {m.Positions.Count} vertices over {byPos.Count} positions, {edgeVerts} edge positions split");
        Assert.True(edgeVerts >= 12 * 3, $"only {edgeVerts} edge positions");

        // The same slab without the switch: one vertex, one normal, per position (today's emitter).
        var smooth = Emit(Slab(0f), 0.02f, BodyGeometry.EmitSwitches.Default);
        Assert.Equal(smooth.Positions.Count, smooth.Positions.Distinct().Count());
    }

    [Fact]
    public void ACreasedRolledSlabKeepsItsRows()
    {
        var hx = 0.1f; var hy = 0.05f; var bevel = 0.02f;
        var m = Emit(Slab(bevel), 0.02f, Crease);
        // The tangent row: on the top face (y = hy) at x = hx - bevel, where the flat face meets the roll.
        Assert.Contains(m.Positions, p => Near(p.Y, hy) && Near(p.X, hx - bevel));
        // The 0.3 row: on the roll of the +X/+Y edge at 35 degrees (atan(0.7)) from the top face's normal, about the
        // roll's axis (hx - bevel, hy - bevel).
        var c = new Vector2(hx - bevel, hy - bevel);
        var dir = new Vector2(0.7f, 1f).Normalized();
        var onRoll = c + dir * bevel;
        Assert.Contains(m.Positions, p => Near(p.X, onRoll.X) && Near(p.Y, onRoll.Y));
        // Flat to the tangent line: every top-face vertex lies within the inner box in x, and its normal is +Y.
        var top = Enumerable.Range(0, m.Positions.Count).Where(v => Near(m.Positions[v].Y, hy)).ToArray();
        Assert.All(top, v => Assert.True(MathF.Abs(m.Positions[v].X) <= hx - bevel + 1e-5f, $"a top-face vertex at {m.Positions[v]} is past the tangent line"));
        // The gradient at the tangent line leans by the central difference reaching into the roll (step / (4 x bevel),
        // about 2 degrees); everywhere else on the face it is exactly +Y.
        Assert.All(top, v => Assert.True(m.Normals[v].Y > 0.999f, $"top-face vertex {m.Positions[v]} normal {m.Normals[v]} is not +Y"));
        // A roll turns 45 degrees between rows at most: no split anywhere.
        Assert.Equal(m.Positions.Count, m.Positions.Distinct().Count());
        // Without the switch the uniform lattice (9 steps of 2/9) has no row at the tangent line.
        var smooth = Emit(Slab(bevel), 0.02f, BodyGeometry.EmitSwitches.Default);
        Assert.DoesNotContain(smooth.Positions, p => Near(p.Y, hy) && Near(p.X, hx - bevel));
    }

    [Fact]
    public void TheRowsSurviveTheRingScale()
    {
        var hx = 0.1f; var hy = 0.05f; var bevel = 0.02f;
        var full = Emit(Slab(bevel), 0.02f, Crease, 1f);
        var thinned = Emit(Slab(bevel), 0.02f, Crease, 0.5f);
        Assert.True(thinned.Positions.Count < full.Positions.Count, "the ring scale thinned nothing");
        Assert.Contains(thinned.Positions, p => Near(p.Y, hy) && Near(p.X, hx - bevel));
        Assert.Contains(thinned.Positions, p => Near(p.Y, hy) && Near(p.X, -(hx - bevel)));
    }

    private static string Blade(float superN, string caps)
        => "{\"id\":\"blank\",\"kind\":\"loft\",\"swatch\":\"body\",\"rides\":\"root\",\"fuse\":\"detail\","
           + "\"ctrl\":[[0,0,0],[0.4,0,0]],\"prof\":[[0,0.03,0.008],[1,0.03,0.008]],\"caps\":" + caps + ","
           + "\"frame\":\"rmf\",\"ref\":[0,1,0],\"superN\":" + superN.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}";

    [Fact]
    public void ACreasedDiamondLoftSplits()
    {
        // superN 1 is a true diamond: corners at +-a on N (+Y, the edges) and +-b on B (+Z, the ridge). The edge's
        // dihedral is 2 atan(a / b) (about 150 degrees) and the ridge's 2 atan(b / a) (about 30), so at 35 degrees the
        // edges split and the ridge stays smooth; the flat end rims (90 degrees) split.
        var sw = Crease with { RingSnap = 4 };
        var m = Emit(Blade(1f, "[\"flat\",\"flat\"]"), 0.004f, sw);
        var byPos = NormalsByPosition(m);
        var mid = byPos.Where(kv => kv.Key.X > 0.1f && kv.Key.X < 0.3f).ToArray();
        var edges = mid.Where(kv => Near(MathF.Abs(kv.Key.Y), 0.03f) && Near(kv.Key.Z, 0f)).ToArray();
        Assert.True(edges.Length >= 4, $"only {edges.Length} vertices on the blade's edges");
        Assert.All(edges, kv => Assert.True(kv.Value.Count == 2, $"edge vertex {kv.Key} carries {kv.Value.Count} normals"));
        var ridge = mid.Where(kv => Near(MathF.Abs(kv.Key.Z), 0.008f) && Near(kv.Key.Y, 0f)).ToArray();
        Assert.True(ridge.Length >= 4, $"only {ridge.Length} vertices on the ridge");
        Assert.All(ridge, kv => Assert.True(kv.Value.Count == 1, $"ridge vertex {kv.Key} split at a 30-degree dihedral"));
        var rim = byPos.Where(kv => Near(kv.Key.X, 0.4f) && (MathF.Abs(kv.Key.Y) > 0.001f || MathF.Abs(kv.Key.Z) > 0.001f)).ToArray();
        Assert.True(rim.Length >= 8, $"only {rim.Length} rim vertices at the flat end");
        Assert.All(rim, kv => Assert.True(kv.Value.Count >= 2, $"flat-end rim vertex {kv.Key} was not split"));
        // Without the switch nothing splits.
        var smooth = Emit(Blade(1f, "[\"flat\",\"flat\"]"), 0.004f, BodyGeometry.EmitSwitches.Default with { RingSnap = 4 });
        Assert.Equal(smooth.Positions.Count, smooth.Positions.Distinct().Count());
    }

    [Fact]
    public void RingSnapPutsAVertexOnEveryCorner()
    {
        // At cell 0.02 the blade asks round(2 pi 0.03 / 0.032) = 6 ring vertices, clamped up to the ring floor of 7:
        // 7 is no multiple of 4, so no vertex sits at a quarter turn (the ridge, +Z). Snapped to 4: 8, and one does.
        static bool OnRidge(Vector3 p) => p.X > 0.1f && p.X < 0.3f && MathF.Abs(p.Y) < 1e-5f && MathF.Abs(p.Z - 0.008f) < 1e-5f;
        var plain = Emit(Blade(1.15f, "[\"flat\",\"point\"]"), 0.02f, BodyGeometry.EmitSwitches.Default);
        var snapped = Emit(Blade(1.15f, "[\"flat\",\"point\"]"), 0.02f, BodyGeometry.EmitSwitches.Default with { RingSnap = 4 });
        Assert.DoesNotContain(plain.Positions, OnRidge);
        Assert.Contains(snapped.Positions, OnRidge);
    }

    [Fact]
    public void TheMesherHonoursTheSwitches()
    {
        var cfg = ToyBodies.Cfg;
        var plain = ToyBodies.InPieceMode(ToyBodies.Recipe("toy.crease", Slab(0f)), 0.02f, 0.045f, 0.1f);
        var creased = ToyBodies.InPieceMode(ToyBodies.Recipe("toy.crease", Slab(0f)), 0.02f, 0.045f, 0.1f);
        creased.CreaseDeg = 35f;
        creased.Hash = creased.ComputeHash();
        var a = BodyMesher.Build(plain, cfg, 0, ToyBodies.Par);
        var b = BodyMesher.Build(creased, cfg, 0, ToyBodies.Par);
        Assert.Equal(a.Positions.Length, a.Positions.Distinct().Count());
        Assert.True(b.Positions.Distinct().Count() < b.Positions.Length, "the mesher did not pass CreaseDeg to the slab");
        Assert.EndsWith("|CreaseDeg=35", creased.CanonicalText());
        Assert.DoesNotContain("CreaseDeg", plain.CanonicalText());
    }

    /// <summary>A flat-capped MASS tube (radius 0.1, length 0.3) on a lattice whose origin meets neither cap nor wall,
    /// meshed in piece mode at LOD0's 0.02 cell (or LOD-H's 0.01, a one-level variant).</summary>
    private static BodyArrays RimTube(float? sharpDeg, float cell, int threads)
    {
        var r = ToyBodies.Recipe("toy.rim", "{\"id\":\"tube\",\"kind\":\"loft\",\"swatch\":\"body\",\"rides\":\"root\","
                                            + "\"ctrl\":[[0,0,0],[0,0.3,0]],\"prof\":[[0,0.1,0.1],[1,0.1,0.1]],\"caps\":[\"flat\",\"flat\"]}");
        var o = new Vector3(-1.0037f, -1.0113f, -0.9929f);
        r.PieceCells = [cell, 0.045f, 0.1f];
        r.PieceOrigins = [o, o, o];
        r.SharpDeg = sharpDeg;
        r.Hash = r.ComputeHash();
        return BodyMesher.Build(r, ToyBodies.Cfg, 0, new ParallelOptions { MaxDegreeOfParallelism = threads });
    }

    /// <summary>The top rim's corner cut round the loop: in each of 24 theta bins (15 degrees, over a cell of arc at LOD0), the least of max(R - r, L - y) over the
    /// vertices near the corner (0 where a vertex sits on the true corner), and its mean and largest over the bins.</summary>
    private static (double Mean, double Max) RimCut(BodyArrays a, float cell)
    {
        const float R = 0.1f, L = 0.3f;
        var cut = Enumerable.Repeat(double.MaxValue, 24).ToArray();
        foreach (var p in a.Positions)
        {
            var rr = MathF.Sqrt(p.X * p.X + p.Z * p.Z);
            var dy = L - p.Y;
            if (dy > 3 * cell || R - rr > 3 * cell) continue;
            var b = (int)((MathF.Atan2(p.Z, p.X) * 180f / MathF.PI + 360f) % 360f / 15f) % 24;
            cut[b] = Math.Min(cut[b], Math.Max(R - rr, dy));
        }
        Assert.All(cut, c => Assert.True(c < double.MaxValue, "a theta bin of the rim has no vertex near the corner"));
        return (cut.Average(), cut.Max());
    }

    /// <summary>
    /// FW1 (the joint window's item 1, JF's flag 3: "LOD0 rims float off the cap's corner chamfer; LOD-H rims sawtooth"; spec
    /// 5.12.2 levels.sharpDeg). A flat-capped shell's rim is a 90-degree corner the lattice almost never meets, so Surface
    /// Nets cut it with a chamfer of up to two cells that changes size round the loop (a sawtooth on the silhouette) and a
    /// trim roll seated on the true rim floats off it. With <c>SharpDeg</c> a cell whose crossing normals spread past the
    /// angle takes its FEATURE vertex (the point that best fits every crossing's plane): the rim is the corner itself at
    /// LOD0 and at LOD-H, the cut a small fraction of a cell, where the plain mesher's is several times larger. The switch
    /// is pure per vertex (equal on 1 and 8 threads), reaches the canonical text only when set (every enemy leaves it
    /// null: NoEnemyCarriesAFidelityToken), and refuses an angle outside (0, 180). Mutation (FW1's records): FeatureVertex
    /// returning false (the plain mass point) turns the sharp bounds red.
    /// </summary>
    [Fact]
    public void ASharpRimSitsOnItsCorner()
    {
        foreach (var cell in new[] { 0.02f, 0.01f })
        {
            var plain = RimCut(RimTube(null, cell, 4), cell);
            var sharp = RimCut(RimTube(35f, cell, 4), cell);
            _out.WriteLine($"cell {cell}: rim cut plain mean {plain.Mean:0.#####} max {plain.Max:0.#####}; sharp mean {sharp.Mean:0.#####} max {sharp.Max:0.#####}");
            Assert.True(sharp.Mean <= 0.15 * cell, $"cell {cell}: the sharp rim's mean cut {sharp.Mean:0.#####} is over 0.15 cell");
            Assert.True(sharp.Max <= 0.35 * cell, $"cell {cell}: the sharp rim's largest cut {sharp.Max:0.#####} is over 0.35 cell");
            Assert.True(plain.Mean >= 3 * sharp.Mean, $"cell {cell}: the plain rim's mean cut {plain.Mean:0.#####} is not three times the sharp one's");
        }
        Assert.Equal(RimTube(35f, 0.02f, 1).Positions, RimTube(35f, 0.02f, 8).Positions);
        var text = ToyBodies.Recipe("toy.rim", Slab(0f));
        Assert.DoesNotContain("SharpDeg", text.CanonicalText());
        text.SharpDeg = 35f;
        Assert.EndsWith("|SharpDeg=35", text.CanonicalText());
        Assert.Throws<InvalidOperationException>(() => RimTube(180f, 0.02f, 1));
    }
}
