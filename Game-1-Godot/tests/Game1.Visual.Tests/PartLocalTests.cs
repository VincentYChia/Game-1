using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// THE PART-LOCAL EXPORT (PEOPLE_AND_GEAR_BUILD_SPEC 5.12.3, fact 122; task F2c). The mesher already knows each vertex's
/// place on its part (its paint and skin read it); <c>MeshReport.PartLocal</c> hands it on, one per vertex, so the surface
/// chart (F2d) can lay patterns round a body and along a limb. It is reported, never hashed (the GridOrigin precedent).
/// What these cases pin:
///   * one entry per vertex, equal bit for bit across 1 and 8 threads, on an enemy, a people base and a people piece
///     (PartLocalIsOnePerVertexAndThreadFree);
///   * a MASS vertex's entry is its dominant part's own Local at the vertex, the coordinates its colour and skin were read
///     at, and a DETAIL vertex's lies on its emitting part (PartLocalIsWhatThePaintRead);
///   * the mesh's own hash does not see it (the arrays are unchanged: BodyArrays carries no PartLocal).
///
/// Mutation that turns this file red (records of task F2c): leaving a MASS vertex's entry unwritten.
/// </summary>
public class PartLocalTests
{
    private readonly ITestOutputHelper _out;

    public PartLocalTests(ITestOutputHelper output) => _out = output;

    private static (BodyArrays A, BodyMesher.MeshReport R) Build(BodyRecipe r, int lod, int threads)
    {
        var a = BodyMesher.Build(r, PeopleShipped.Config.Value, lod, new ParallelOptions { MaxDegreeOfParallelism = threads }, out var rep);
        return (a, rep);
    }

    private static int Bits(float f) => BitConverter.SingleToInt32Bits(f);

    private static bool Same(BodyGeometry.PartLocal a, BodyGeometry.PartLocal b)
        => Bits(a.S) == Bits(b.S) && Bits(a.BoneS) == Bits(b.BoneS) && Bits(a.V) == Bits(b.V) && Bits(a.CosTheta) == Bits(b.CosTheta)
           && Bits(a.L.X) == Bits(b.L.X) && Bits(a.L.Y) == Bits(b.L.Y) && Bits(a.L.Z) == Bits(b.L.Z) && Bits(a.RadialYZ) == Bits(b.RadialYZ);

    private static IEnumerable<(string Name, BodyRecipe Recipe)> Subjects()
    {
        var (cfg, db) = ToyBodies.Loaded.Value;
        yield return ("golem_stone", BodyResolver.Resolve(db.Enemies["golem_stone"], cfg, Env.Rows));
        yield return ("people.base.standard.round", PeopleShipped.Kit.Value.BaseRecipe("standard", "round"));
        // A torso piece (a shell over the body, so both MASS and DETAIL vertices): the first the kit lists.
        var piece = PeopleShipped.EveryWornPiece.Value.First(p => p.Slot == "TORSO");
        yield return (piece.PieceId, PeopleShipped.Builder.Value.Build("standard", "round", piece, false).Recipe);
    }

    [Fact]
    public void PartLocalIsOnePerVertexAndThreadFree()
    {
        foreach (var (name, r) in Subjects())
            for (var lod = 0; lod < 3; lod++)
            {
                var (a1, r1) = Build(r, lod, 1);
                var (a8, r8) = Build(r, lod, 8);
                Assert.Equal(a1.Positions.Length, r1.PartLocal.Length);
                Assert.Equal(a1.ComputeHash(), a8.ComputeHash());
                Assert.Equal(r1.PartLocal.Length, r8.PartLocal.Length);
                for (var v = 0; v < r1.PartLocal.Length; v++)
                    Assert.True(Same(r1.PartLocal[v], r8.PartLocal[v]), $"{name} LOD{lod} vertex {v}: {r1.PartLocal[v]} at 1 thread, {r8.PartLocal[v]} at 8");
                _out.WriteLine($"{name} LOD{lod}: {r1.PartLocal.Length} part-local entries, equal at 1 and 8 threads");
            }
    }

    [Fact]
    public void PartLocalIsWhatThePaintRead()
    {
        foreach (var (name, r) in Subjects())
        {
            var (a, rep) = Build(r, 0, 4);
            var splines = r.Bones.ToDictionary(b => b.Id, b => new BodyGeometry.BoneSpline(b.Ctrl, b.Frame, b.RmfRef), StringComparer.Ordinal);
            var shapes = new Dictionary<int, BodyGeometry.Shape>();
            BodyGeometry.Shape Shape(int part, bool detail)
            {
                if (!shapes.TryGetValue(part, out var s)) shapes[part] = s = BodyGeometry.Bake(r.Parts[part], splines, rep.Cell, detail);
                return s;
            }
            var worst = 0f;
            var checkedMass = 0;
            for (var v = 0; v < rep.MassVertexCount; v++)
            {
                // The mesher read Local at the plan-unit position; the array holds tiles (x Unit), so the position is
                // divided back, within float rounding, and the comparison carries a matching tolerance.
                var want = Shape(rep.VertexPart[v], false).Local(a.Positions[v] / r.Unit);
                var got = rep.PartLocal[v];
                var d = Math.Max((want.L - got.L).Length(), Math.Abs(want.S - got.S));
                worst = Math.Max(worst, d);
                Assert.True(d < 1e-3f, $"{name} MASS vertex {v} on '{r.Parts[rep.VertexPart[v]].Id}': PartLocal {got} but the part reads {want}");
                checkedMass++;
            }
            for (var v = rep.MassVertexCount; v < a.Positions.Length; v++)
            {
                var l = rep.PartLocal[v];
                Assert.True(l.S is >= 0f and <= 1f && l.CosTheta is >= -1.0001f and <= 1.0001f && l.L.IsFinite(),
                            $"{name} DETAIL vertex {v} on '{r.Parts[rep.VertexPart[v]].Id}' carries an unplaced local {l}");
            }
            _out.WriteLine($"{name}: {checkedMass} MASS vertices read back within {worst:0.#######}");
            Assert.True(checkedMass > 0, $"{name} has no MASS vertex to check");
        }
    }
}
