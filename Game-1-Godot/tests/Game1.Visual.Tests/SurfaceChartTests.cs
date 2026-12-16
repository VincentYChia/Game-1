using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// THE SURFACE CHART (people spec 5.12.3-5.12.4; D168, D176, D177; F2d; T98 and the chart half of API.md R1-R2). Every
/// case runs on a SYNTHETIC mesh side built here - a cylinder or cone loft with its part-local coordinates written by
/// hand, a flat LOD0 grid, a blob - so the chart is pinned on F2c's API (BodyGeometry.PartLocal and the mesher's
/// per-vertex arrays), never on its code, and a fixture this small makes every expected number exact.
///
/// What these cases pin:
///   * the synthetic PartLocal fixture round-trips into the channels: v = S x part length, u = theta / 2pi x N x
///     basePeriod, the bind channels on blobs and slabs at the detail levels and nowhere else
///     (APartLocalFixtureRoundTripsIntoTheChannels, BindChannelsRideBlobsAndSlabsAtTheDetailLevelsOnly);
///   * T98, one repeat count per (asset, part): on a cone whose circumference grows by 60% along its length every ring
///     wraps at the same u, N x basePeriod, so the rows never tear along a contour (OneRepeatCountPerAssetAndPart);
///   * T98, no vertex interpolates across the theta seam once SplitSeam has run, and the split keeps every triangle and
///     every original vertex (NoTriangleInterpolatesAcrossTheThetaSeam); a vertex every corner of which crosses is moved
///     one wrap up in place, never copied into an orphan (request AR2b-1, FW5w: ASplitLeavesNoOrphanVertex);
///   * T98, the signed edge distance on a DIAGONAL LOD0 cut where no vertex lies on the edge: the per-vertex z
///     interpolates to the true signed distance inside every triangle, so its zero crossing is the edge and an inset band
///     keeps its exact width; it is clamped to +-4 cells and +4 cells where no edge is exposed
///     (SignedEdgeDistanceCrossesZeroOnADiagonalCut, ExposureChoosesTheNearestExposedEdgeAndClamps);
///   * T98, the region indices are FLAT: whole numbers naming a record that covers the vertex, or the sentinel, in both
///     precisions (RegionIndicesAreWholeAndNameACoveringRecord);
///   * T98, the convexity is level-free and distance-free: one fixed field step, normalised by the gradient, gives the
///     same byte for an exact and a pseudo distance at the same curvature and the same byte whatever the level's cell
///     (ConvexityIsOneByteWhateverTheFieldScale);
///   * R1, the tangent: along the part's axis in the surface plane, w constant over a part, and a mirrored part takes the
///     other sign (TangentSignIsOnePerPartAndMirrors);
///   * R2 and RF's fix 3: the octahedral bind normal survives PackFinite30 within 0.01 degree and is always a finite
///     normal float (TheBindNormalRoundTripsAsAFiniteFloat); RF's fix 1: the CUSTOM3.g layout, every byte the packer
///     makes and nothing else (SubClassAndTierPackExactly);
///   * the seam weight: 1 inside a part, 0 where two MASS parts are equally near, 1 on DETAIL (SeamWeightFadesWhereTwoPartsMeet).
///
/// Mutations that turn this file red (recorded in scratchpad/w13/appendixA/F2d.md): a per-ring wrap (WrapOf from each
/// ring's own circumference); SplitSeam skipping its copies; the edge distance's sign dropped; the tangent's w taken per
/// vertex instead of per part, or fixed at +1; the convexity step scaled by the level's cell.
/// </summary>
public class SurfaceChartTests
{
    // ---- fixtures ------------------------------------------------------------------------------------------------------

    /// <summary>A loft fixture: rings x columns vertices on a cone along +y (radius r0 at s 0 to r1 at s 1), its part-local
    /// coordinates written as the mesher writes a loft's (L.x = 2s - 1; L.y, L.z the section's normalised axes), the
    /// columns closing round the theta seam. <paramref name="mirror"/> reflects it in x as a .L limb is.</summary>
    private sealed record Loft(BodyArrays Arrays, BodyGeometry.PartLocal[] Locals, int Rings, int Columns);

    private static Loft Cone(int rings, int columns, float r0, float r1, float length, Vector3 offset, bool mirror = false)
    {
        var n = rings * columns;
        var pos = new Vector3[n];
        var nrm = new Vector3[n];
        var loc = new BodyGeometry.PartLocal[n];
        for (var r = 0; r < rings; r++)
        {
            var s = r / (float)(rings - 1);
            var radius = r0 + (r1 - r0) * s;
            for (var k = 0; k < columns; k++)
            {
                var th = 2 * Math.PI * k / columns;
                float c = (float)Math.Cos(th), sn = (float)Math.Sin(th);
                var x = mirror ? -c : c;
                var v = r * columns + k;
                pos[v] = offset + new Vector3(radius * x, s * length, radius * sn);
                nrm[v] = new Vector3(x, 0, sn);
                loc[v] = new BodyGeometry.PartLocal(s, s, 0f, c, new Vector3(2 * s - 1, c, sn), 1f);
            }
        }
        var idx = new List<int>();
        for (var r = 0; r + 1 < rings; r++)
            for (var k = 0; k < columns; k++)
            {
                int a = r * columns + k, b = (r + 1) * columns + k, c = (r + 1) * columns + (k + 1) % columns, d = r * columns + (k + 1) % columns;
                idx.AddRange([a, b, c, a, c, d]);
            }
        return new Loft(ArraysOf(pos, nrm, idx.ToArray()), loc, rings, columns);
    }

    private static BodyArrays ArraysOf(Vector3[] pos, Vector3[] nrm, int[] idx)
    {
        var n = pos.Length;
        return new BodyArrays
        {
            Positions = pos, Normals = nrm, Colors = Enumerable.Repeat(new Color(0.5f, 0.5f, 0.5f, 1f), n).ToArray(),
            Custom0 = new byte[n * 4], Custom1 = new byte[n * 4], Bones = new int[n * 4], Weights = new float[n * 4],
            IndicesCcw = idx, FlameIndicesCcw = [], Version = 1,
            Stats = new BodyMeshStats(n, idx.Length / 3, 0, 1, 0, 0, 0, 0f, 0f, 0f, [], []),
            Rest = new BodyRestGeometry(0f, default, default, default, [], 0f),
        };
    }

    /// <summary>A mesh side where every vertex is MASS, on <paramref name="part"/>, with no second part.</summary>
    private static SurfaceChart.MeshSide SideOf(BodyGeometry.PartLocal[] locals, int[]? part = null)
    {
        var n = locals.Length;
        return new SurfaceChart.MeshSide(locals, part ?? new int[n], Enumerable.Repeat(-1, n).ToArray(),
                                         Enumerable.Repeat(float.NaN, n).ToArray(), Enumerable.Repeat(float.NaN, n).ToArray(), n);
    }

    private const float CellLod0 = 0.0326f;
    private const float CellLodH = 0.0163f;

    private static float U(SurfaceChart.PieceChart c, int v) => SurfaceChart.ReadC2(c.Custom2, c.Precision, v, 0);
    private static float V(SurfaceChart.PieceChart c, int v) => SurfaceChart.ReadC2(c.Custom2, c.Precision, v, 1);
    private static float W(SurfaceChart.PieceChart c, int v) => SurfaceChart.ReadC2(c.Custom2, c.Precision, v, 3);

    // ---- the chart ---------------------------------------------------------------------------------------------------

    [Fact]
    public void APartLocalFixtureRoundTripsIntoTheChannels()
    {
        // A straight cylinder of radius 0.05 tiles and length 0.6, basePeriod 0.025: N = round(2 pi 0.05 / 0.025) = 13.
        var loft = Cone(9, 24, 0.05f, 0.05f, 0.6f, Vector3.Zero);
        var part = new SurfaceChart.ChartPart(0, "arm.R", "fixture.sleeve", 0.6, 2 * Math.PI * 0.05, 0.025, false);
        var chart = SurfaceChart.Build(loft.Arrays, SideOf(loft.Locals), [part], [], [], GearGrammar.DetailLevel.LodH,
                                       CellLodH, "cloth", 0);
        Assert.Equal(13, SurfaceChart.RepeatCount(part.MeanCircumference, part.BasePeriod));
        var wrap = 13 * 0.025;
        Assert.Equal(SurfaceChart.ChannelPrecision.Float, chart.Precision);
        Assert.Equal(loft.Arrays.Positions.Length * 16, chart.Custom2.Length);
        for (var r = 0; r < loft.Rings; r++)
            for (var k = 0; k < loft.Columns; k++)
            {
                var v = r * loft.Columns + k;
                Assert.Equal(r / 8.0 * 0.6, V(chart, v), 5);                  // v = S x part length
                Assert.Equal(k / 24.0 * wrap, U(chart, v), 5);                // u = theta / 2pi x N x basePeriod
                Assert.Equal((float)wrap, chart.WrapU[v], 6);
                Assert.Equal(SurfaceChart.EdgeClampCells * CellLodH, SurfaceChart.ReadC2(chart.Custom2, chart.Precision, v, 2));
                Assert.Equal(InkRegions.NoRegionFloat, W(chart, v));
                Assert.Equal(InkRegions.NoRegionByte, chart.Custom3[v * 4]);
                Assert.Equal(SurfaceChart.PackSubClassTier(SurfaceChart.SubClassOf("cloth"), 0), chart.Custom3[v * 4 + 1]);
                Assert.Equal(SurfaceChart.FlatConvexity, chart.Custom3[v * 4 + 2]);
                Assert.Equal(255, chart.Custom3[v * 4 + 3]);
            }
        // A loft carries no bind channels even at a detail level: they are zero, never a guess.
        Assert.All(chart.Uv, x => Assert.Equal(0f, x));
        Assert.All(chart.Uv2, x => Assert.Equal(0f, x));

        // A vertex on a part the chart was not given is refused, never charted by a default.
        var stray = SideOf(loft.Locals, Enumerable.Repeat(3, loft.Locals.Length).ToArray());
        Assert.Throws<ArgumentException>(() => SurfaceChart.Build(loft.Arrays, stray, [part], [], [], GearGrammar.DetailLevel.LodH, CellLodH, "cloth", 0));
        // LOD1 and LOD2 carry no channels.
        Assert.Throws<ArgumentException>(() => SurfaceChart.Build(loft.Arrays, SideOf(loft.Locals), [part], [], [], GearGrammar.DetailLevel.Lod1, CellLod0, "cloth", 0));
    }

    [Fact]
    public void OneRepeatCountPerAssetAndPart()
    {
        // A cone whose radius grows from 0.10 to 0.16 tiles: a per-ring repeat count would change from 31 to 50 along it
        // and tear the rows along a contour. The one count, from the part's MEAN circumference as the assembler measures
        // it (AxisTraces), is 41 at basePeriod 0.02, and every ring wraps at 41 x 0.02.
        var loft = Cone(13, 32, 0.10f, 0.16f, 0.5f, new Vector3(0.3f, 0.2f, -0.1f));
        var side = SideOf(loft.Locals);
        var trace = SurfaceChart.AxisTraces(loft.Arrays, side, [0])[0];
        Assert.Equal(0.5, trace.Length, 2);
        Assert.Equal(2 * Math.PI * 0.13, trace.MeanCircumference, 2);
        var part = new SurfaceChart.ChartPart(0, "torso", "fixture.coat", trace.Length, trace.MeanCircumference, 0.02, false);
        var chart = SurfaceChart.Build(loft.Arrays, side, [part], [], [], GearGrammar.DetailLevel.Lod0, CellLod0, "mail", 2);
        var n = SurfaceChart.RepeatCount(part.MeanCircumference, part.BasePeriod);
        Assert.Equal(41, n);
        Assert.All(chart.WrapU, w => Assert.Equal((float)(n * 0.02), w, 5));
        for (var k = 0; k < loft.Columns; k++)
        {
            var u0 = U(chart, k);
            for (var r = 1; r < loft.Rings; r++) Assert.Equal(u0, U(chart, r * loft.Columns + k));
            // Half precision on LOD0 keeps the column's u to well under a pattern period.
            Assert.Equal(k / 32.0 * n * 0.02, u0, 2);
        }
        // An asset with no field period wraps at its true circumference (a plain surface's u is the arc length), and an
        // open part (a membrane) has no wrap at all.
        Assert.Equal(trace.MeanCircumference, SurfaceChart.WrapOf(part with { BasePeriod = 0 }), 9);
        Assert.Equal(0, SurfaceChart.WrapOf(part with { MeanCircumference = 0 }));
        Assert.Equal(1, SurfaceChart.RepeatCount(0.001, 0.02));
    }

    [Fact]
    public void NoTriangleInterpolatesAcrossTheThetaSeam()
    {
        var loft = Cone(6, 20, 0.08f, 0.08f, 0.3f, Vector3.Zero);
        var part = new SurfaceChart.ChartPart(0, "arm.R", "fixture.sleeve", 0.3, 2 * Math.PI * 0.08, 0.016, false);
        foreach (var level in new[] { GearGrammar.DetailLevel.Lod0, GearGrammar.DetailLevel.LodH })
        {
            var chart = SurfaceChart.Build(loft.Arrays, SideOf(loft.Locals), [part], [], [], level, CellLod0, "cloth", 0);
            var wrap = chart.WrapU[0];
            int Crossing(int[] idx, Func<int, float> u)
            {
                var count = 0;
                for (var t = 0; t < idx.Length; t += 3)
                {
                    float a = u(idx[t]), b = u(idx[t + 1]), c = u(idx[t + 2]);
                    if (Math.Max(a, Math.Max(b, c)) - Math.Min(a, Math.Min(b, c)) > wrap * 0.5f) count++;
                }
                return count;
            }
            // The fixture really crosses: two triangles per ring gap close the last column onto the first.
            Assert.Equal(2 * (loft.Rings - 1), Crossing(loft.Arrays.IndicesCcw, v => U(chart, v)));

            var split = SurfaceChart.SplitSeam(loft.Arrays, chart.Precision, chart.Custom2, chart.Custom3, chart.Uv, chart.Uv2,
                                               chart.Tangent, chart.WrapU);
            var per = chart.Precision == SurfaceChart.ChannelPrecision.Float ? 16 : 8;
            float Us(int v) => SurfaceChart.ReadC2(split.Custom2, chart.Precision, v, 0);
            Assert.Equal(0, Crossing(split.Arrays.IndicesCcw, Us));
            // One ring of copies per loft (the column at theta 0), appended after every original vertex.
            Assert.Equal(loft.Rings, split.Arrays.Positions.Length - loft.Arrays.Positions.Length);
            Assert.Equal(loft.Arrays.IndicesCcw.Length, split.Arrays.IndicesCcw.Length);
            Assert.Equal(split.Arrays.Positions.Length * per, split.Custom2.Length);
            Assert.Equal(split.Arrays.Positions.Length, split.Arrays.Stats.Verts);
            var n = loft.Arrays.Positions.Length;
            for (var v = 0; v < n; v++)
            {
                Assert.Equal(v, split.Source[v]);
                Assert.Equal(loft.Arrays.Positions[v], split.Arrays.Positions[v]);
                Assert.Equal(U(chart, v), Us(v));
            }
            for (var c = n; c < split.Arrays.Positions.Length; c++)
            {
                var src = split.Source[c];
                Assert.Equal(0, src % loft.Columns);                        // the theta-0 column
                Assert.Equal(loft.Arrays.Positions[src], split.Arrays.Positions[c]);
                Assert.Equal(loft.Arrays.Normals[src], split.Arrays.Normals[c]);
                // One wrap higher: with the integer repeat count it draws exactly what u draws.
                Assert.Equal(U(chart, src) + wrap, Us(c), 3);
                Assert.Equal(chart.Custom3[src * 4 + 1], split.Custom3[c * 4 + 1]);
            }
        }
    }

    /// <summary>
    /// Request AR2b-1 (FW5w, 2026-10-31): the split leaves no vertex that no triangle references. AR2b measured one on the
    /// bare Planoman base at LOD-H (9,936 vertices after the split, 9,935 referenced), so every printed LOD-H count was one
    /// over an independent recount (D187). The orphan was an ORIGINAL vertex whose every corner crossed the seam: each
    /// was re-pointed to its copy and nothing read the original any more. Two fixtures on one wrap of 1: (a) vertex 0 at
    /// u 0.05 used only by a triangle reaching u 0.9 and 0.95 - it is moved to u 1.05 in place, no copy, four vertices
    /// out of four in; (b) the same plus a triangle that keeps vertex 0 at its own u - a copy at u 1.05 is appended and
    /// the original keeps 0.05. In both, every output vertex is referenced and no triangle spans more than half the
    /// wrap. Red with the copy-always split restored: (a) then has five vertices and one orphan.
    /// </summary>
    [Fact]
    public void ASplitLeavesNoOrphanVertex()
    {
        const SurfaceChart.ChannelPrecision prec = SurfaceChart.ChannelPrecision.Float;
        (BodyArrays A, byte[] C2, float[] Wrap) Fixture(float[] u, int[] idx)
        {
            var n = u.Length;
            var pos = Enumerable.Range(0, n).Select(i => new Vector3(i * 0.01f, 0, 0)).ToArray();
            var nrm = Enumerable.Repeat(new Vector3(0, 0, 1), n).ToArray();
            var c2 = new byte[n * 16];
            for (var v = 0; v < n; v++) SurfaceChart.WriteC2(c2, prec, v, 0, u[v]);
            return (ArraysOf(pos, nrm, idx), c2, Enumerable.Repeat(1f, n).ToArray());
        }
        void Check(float[] u, int[] idx, int wantVerts, string what)
        {
            var (a, c2, wrap) = Fixture(u, idx);
            var n = u.Length;
            var split = SurfaceChart.SplitSeam(a, prec, c2, new byte[n * 4], new float[n * 2], new float[n * 2], new float[n * 4], wrap);
            var verts = split.Arrays.Positions.Length;
            Assert.True(verts == wantVerts, $"{what}: {verts} vertices after the split, want {wantVerts}");
            Assert.Equal(verts, split.Arrays.Stats.Verts);
            var used = split.Arrays.IndicesCcw.Concat(split.Arrays.FlameIndicesCcw).ToHashSet();
            var orphans = Enumerable.Range(0, verts).Where(v => !used.Contains(v)).ToList();
            Assert.True(orphans.Count == 0, $"{what}: vertices {string.Join(", ", orphans)} are referenced by no triangle (an orphan the counts print)");
            float U(int v) => SurfaceChart.ReadC2(split.Custom2, prec, v, 0);
            for (var t = 0; t < split.Arrays.IndicesCcw.Length; t += 3)
            {
                var us = new[] { U(split.Arrays.IndicesCcw[t]), U(split.Arrays.IndicesCcw[t + 1]), U(split.Arrays.IndicesCcw[t + 2]) };
                Assert.True(us.Max() - us.Min() <= 0.5f, $"{what}: triangle {t / 3} still spans u {us.Min()}-{us.Max()}");
            }
            Assert.Equal(idx.Length, split.Arrays.IndicesCcw.Length);
        }
        // (a) vertex 0 only in the crossing triangle: moved, never copied.
        float[] ua = [0.05f, 0.9f, 0.95f, 0.6f];
        int[] ia = [0, 1, 2, 1, 3, 2];
        Check(ua, ia, 4, "(a) moved");
        var (aa, ca, wa) = Fixture(ua, ia);
        var sa = SurfaceChart.SplitSeam(aa, prec, ca, new byte[16], new float[8], new float[8], new float[16], wa);
        Assert.Equal(1.05f, SurfaceChart.ReadC2(sa.Custom2, prec, 0, 0), 5);
        Assert.Equal(new[] { 0, 1, 2, 3 }, sa.Source);
        // F8 (request FW5-3): the moved vertex is on the published high side although it is no copy (Source[0] == 0).
        Assert.Equal(new[] { true, false, false, false }, sa.HighSide);
        Assert.Equal(0.05f, SurfaceChart.ReadC2(ca, prec, 0, 0), 5);   // the caller's array is never written
        // (b) a second, non-crossing triangle keeps vertex 0 at its own u: one copy, and the original stays.
        float[] ub = [0.05f, 0.9f, 0.95f, 0.6f, 0.1f, 0.2f];
        int[] ib = [0, 1, 2, 1, 3, 2, 0, 4, 5];
        Check(ub, ib, 7, "(b) copied");
        var (ab, cb, wb) = Fixture(ub, ib);
        var sb = SurfaceChart.SplitSeam(ab, prec, cb, new byte[24], new float[12], new float[12], new float[24], wb);
        Assert.Equal(0.05f, SurfaceChart.ReadC2(sb.Custom2, prec, 0, 0), 5);
        Assert.Equal(1.05f, SurfaceChart.ReadC2(sb.Custom2, prec, 6, 0), 5);
        Assert.Equal(0, sb.Source[6]);
        Assert.Equal(new[] { false, false, false, false, false, false, true }, sb.HighSide);
        Assert.Equal(new[] { 6, 1, 2 }, sb.Arrays.IndicesCcw.Take(3));
    }

    // ---- the signed edge distance (T98) --------------------------------------------------------------------------------

    /// <summary>A flat LOD0 patch: a lattice of cell <see cref="CellLod0"/> in the xy plane, normal +z.</summary>
    private static (BodyArrays Arrays, BodyGeometry.PartLocal[] Locals, int Side) Grid(int side)
    {
        var pos = new Vector3[side * side];
        var nrm = new Vector3[side * side];
        var loc = new BodyGeometry.PartLocal[side * side];
        for (var j = 0; j < side; j++)
            for (var i = 0; i < side; i++)
            {
                var v = j * side + i;
                pos[v] = new Vector3(i * CellLod0, j * CellLod0, 0);
                nrm[v] = new Vector3(0, 0, 1);
                // A membrane-like open sheet (no wrap): local x along j, local y along i.
                loc[v] = new BodyGeometry.PartLocal(j / (float)(side - 1), float.NaN, 0f, 1f,
                                                    new Vector3(2f * j / (side - 1) - 1, 2f * i / (side - 1) - 1, 0), 1f);
            }
        var idx = new List<int>();
        for (var j = 0; j + 1 < side; j++)
            for (var i = 0; i + 1 < side; i++)
            {
                int a = j * side + i, b = a + 1, c = a + side + 1, d = a + side;
                idx.AddRange([a, b, c, a, c, d]);
            }
        return (ArraysOf(pos, nrm, idx.ToArray()), loc, side);
    }

    [Fact]
    public void SignedEdgeDistanceCrossesZeroOnADiagonalCut()
    {
        // An armhole's cut on a LOD0 patch: the edge runs diagonally (direction (1, 0.7)) through the lattice and passes
        // through no vertex. The publisher's orientation rule puts the face on the LEFT of the edge seen from outside.
        var (arrays, locals, side) = Grid(12);
        var dir = new Vector3(1f, 0.7f, 0f).Normalized();
        var o = new Vector3(0.162f, 0.19f, 0f);
        var edge = new SurfaceChart.EdgeLine("edge.armhole", "armhole", [o - dir * 2f, o, o + dir * 2f]);
        var left = new Vector3(-dir.Y, dir.X, 0f);                         // cross(N, T) for N = +z
        float Truth(Vector3 p) => (p - o).Dot(left);
        var part = new SurfaceChart.ChartPart(0, "torso", "fixture.cuirass", 0.36, 0, 0, false);
        var chart = SurfaceChart.Build(arrays, SideOf(locals), [part], [edge], [], GearGrammar.DetailLevel.Lod0, CellLod0, "metal", 3);
        Assert.Equal(["edge.armhole"], chart.EdgeNames);
        var z = SurfaceChart.ExposedZ(chart, new HashSet<string> { "edge.armhole" }, CellLod0);
        var limit = SurfaceChart.EdgeClampCells * CellLod0;

        // No vertex on the edge: the zero set is never sampled, only interpolated.
        Assert.All(arrays.Positions, p => Assert.True(Math.Abs(Truth(p)) > 1e-3f));
        Assert.Contains(arrays.Positions, p => Truth(p) > 0);
        Assert.Contains(arrays.Positions, p => Truth(p) < 0);

        var straddling = 0;
        var idx = arrays.IndicesCcw;
        for (var t = 0; t < idx.Length; t += 3)
        {
            int a = idx[t], b = idx[t + 1], c = idx[t + 2];
            if (Math.Abs(z[a]) >= limit || Math.Abs(z[b]) >= limit || Math.Abs(z[c]) >= limit) continue;   // clamped: no band there
            if (Math.Sign(z[a]) != Math.Sign(z[b]) || Math.Sign(z[b]) != Math.Sign(z[c])) straddling++;
            // Inside the clamp the interpolated z IS the signed distance (it is linear on a plane), so the zero crossing is
            // the edge and a band drawn at z = inset +- w/2 has width w exactly, with no vertex on either line.
            for (var i = 0; i <= 4; i++)
                for (var j = 0; i + j <= 4; j++)
                {
                    float wa = i / 4f, wb = j / 4f, wc = 1 - wa - wb;
                    var p = arrays.Positions[a] * wa + arrays.Positions[b] * wb + arrays.Positions[c] * wc;
                    var zi = z[a] * wa + z[b] * wb + z[c] * wc;
                    // Within float rounding of a tenth of a tile (two ulps of the distance, a millionth of a cell).
                    Assert.True(Math.Abs(Truth(p) - zi) < 2e-6f, $"z {zi} at a point {Truth(p)} from the edge");
                }
        }
        Assert.True(straddling >= 12, $"only {straddling} triangles cross the cut");

        // The 0.004-wide glint band at inset 0.012 along the perpendicular through the cut: its two borders are where the
        // interpolated z is 0.010 and 0.014, exactly 0.004 apart.
        float ZAt(Vector3 p)
        {
            for (var t = 0; t < idx.Length; t += 3)
            {
                Vector3 A = arrays.Positions[idx[t]], B = arrays.Positions[idx[t + 1]], C = arrays.Positions[idx[t + 2]];
                var den = (B.Y - C.Y) * (A.X - C.X) + (C.X - B.X) * (A.Y - C.Y);
                var wa = ((B.Y - C.Y) * (p.X - C.X) + (C.X - B.X) * (p.Y - C.Y)) / den;
                var wb = ((C.Y - A.Y) * (p.X - C.X) + (A.X - C.X) * (p.Y - C.Y)) / den;
                var wc = 1 - wa - wb;
                if (wa >= -1e-6f && wb >= -1e-6f && wc >= -1e-6f) return z[idx[t]] * wa + z[idx[t + 1]] * wb + z[idx[t + 2]] * wc;
            }
            throw new InvalidOperationException("outside the patch");
        }
        Vector3 Cross(float target)
        {
            float lo = -0.03f, hi = 0.03f;
            for (var k = 0; k < 60; k++)
            {
                var mid = (lo + hi) / 2;
                if (ZAt(o + left * mid) < target) lo = mid; else hi = mid;
            }
            return o + left * ((lo + hi) / 2);
        }
        Assert.InRange((Cross(0.014f) - Cross(0.010f)).Length(), 0.004f - 1e-5f, 0.004f + 1e-5f);
        Assert.InRange((Cross(0f) - o).Length(), 0f, 1e-5f);

        // The far side of the patch is clamped to -4 cells and the near side to +4 cells.
        Assert.Equal(-limit, z.Min());
        Assert.Equal(limit, z.Max());
    }

    [Fact]
    public void ExposureChoosesTheNearestExposedEdgeAndClamps()
    {
        var (arrays, locals, _) = Grid(8);
        // Two horizontal edges: the lower hem at y = 0.05 (face above it) and the upper edge at y = 0.17 (face below it).
        var hem = new SurfaceChart.EdgeLine("edge.lower", "lower", [new Vector3(-1, 0.05f, 0), new Vector3(1, 0.05f, 0)]);
        var top = new SurfaceChart.EdgeLine("edge.upper", "upper", [new Vector3(1, 0.17f, 0), new Vector3(-1, 0.17f, 0)]);
        var part = new SurfaceChart.ChartPart(0, "torso", "fixture.tasset", 0.23, 0, 0, false);
        var chart = SurfaceChart.Build(arrays, SideOf(locals), [part], [hem, top], [], GearGrammar.DetailLevel.Lod0, CellLod0, "metal", 2);
        var limit = SurfaceChart.EdgeClampCells * CellLod0;
        Assert.Equal(arrays.Positions.Length * 2, chart.EdgeDistances.Length);

        var both = SurfaceChart.ExposedZ(chart, new HashSet<string> { "edge.lower", "edge.upper" }, CellLod0);
        var hemOnly = SurfaceChart.ExposedZ(chart, new HashSet<string> { "edge.lower" }, CellLod0);
        var none = SurfaceChart.ExposedZ(chart, new HashSet<string>(), CellLod0);
        for (var v = 0; v < arrays.Positions.Length; v++)
        {
            var y = arrays.Positions[v].Y;
            var toHem = y - 0.05f;
            var toTop = 0.17f - y;
            var nearest = Math.Abs(toHem) <= Math.Abs(toTop) ? toHem : toTop;
            Assert.Equal(Math.Clamp(nearest, -limit, limit), both[v], 5);
            Assert.Equal(Math.Clamp(toHem, -limit, limit), hemOnly[v], 5);
            // Nothing exposed (a gauntlet cuff covers the edge): +4 cells everywhere, no band drawn.
            Assert.Equal(limit, none[v]);
        }
        // The cached distances are untouched by any exposure (the chart is shared by every look that wears the piece).
        Assert.Equal(chart.EdgeDistances, SurfaceChart.Build(arrays, SideOf(locals), [part], [hem, top], [], GearGrammar.DetailLevel.Lod0, CellLod0, "metal", 2).EdgeDistances);
        Assert.Throws<ArgumentException>(() => SurfaceChart.Build(arrays, SideOf(locals), [part],
            Enumerable.Range(0, SurfaceChart.MaxEdgesPerAsset + 1).Select(i => hem with { Name = $"edge.lower.{i}" }).ToArray(),
            [], GearGrammar.DetailLevel.Lod0, CellLod0, "metal", 2));
    }

    // ---- region indices (T98's flat half; D176) -------------------------------------------------------------------------

    [Fact]
    public void RegionIndicesAreWholeAndNameACoveringRecord()
    {
        var loft = Cone(9, 24, 0.06f, 0.06f, 0.4f, Vector3.Zero);
        var part = new SurfaceChart.ChartPart(0, "arm.R", "fixture.sleeve", 0.4, 2 * Math.PI * 0.06, 0.02, false);
        var wrap = SurfaceChart.WrapOf(part);
        // Every bound lies between vertices (the rings sit at v = 0.05 k, the columns at u = wrap k / 24), and so does every
        // bound grown by the reach (1.5 x 0.0326), so the expectation never hangs on which way a rounding at a bound fell.
        InkRegion[] table =
        [
            new(0f, (float)wrap, 0f, 0.4f, "field", "mail.riveted", "ink.dark", 0.02f, 0.45f, 0f),
            new(0f, (float)wrap, 0.04f, 0.11f, "band", "rope", "ink.mid", 0.025f, 0.4f, 0f),
            new(0f, (float)wrap * 0.51f, 0.29f, 0.36f, "border", "pearl", "ink.lift", 0.025f, 0.4f, 0.012f),
        ];
        foreach (var level in new[] { GearGrammar.DetailLevel.Lod0, GearGrammar.DetailLevel.LodH, GearGrammar.DetailLevel.V })
        {
            var chart = SurfaceChart.Build(loft.Arrays, SideOf(loft.Locals), [part], [], table, level, CellLod0, "mail", 2);
            int field = 0, banded = 0, bordered = 0;
            for (var v = 0; v < loft.Arrays.Positions.Length; v++)
            {
                double u = U(chart, v), vv = V(chart, v);
                var r = chart.Custom3[v * 4];
                var w = W(chart, v);
                Assert.Equal(Math.Floor(w), w);                              // a whole number: an index, never a blend
                Assert.True(r == InkRegions.NoRegionByte || r < table.Length);
                Assert.True(w == InkRegions.NoRegionFloat || (w >= 0 && w < table.Length));
                // JF: a record names the vertices it covers and, failing an exact cover, those within its bounds grown by
                // RegionReachCells cells (a band narrower than a triangle must reach every triangle it touches; the flat
                // index decides whether a triangle draws it at all). Written out here, not through SurfaceChart.Reaches.
                var reach = SurfaceChart.RegionReachCells * CellLod0;
                bool In(InkRegion rec, double g) => u >= rec.U0 - g && u <= rec.U1 + g && vv >= rec.V0 - g && vv <= rec.V1 + g;
                // The field index is the covering (else the reaching) field record; the border index the first covering
                // band or border, else the first reaching one.
                Assert.Equal(In(table[0], 0) || In(table[0], reach) ? 0 : InkRegions.NoRegionByte, r);
                var expectW = In(table[1], 0) ? 1 : In(table[2], 0) ? 2 : In(table[1], reach) ? 1 : In(table[2], reach) ? 2 : -1;
                Assert.Equal(expectW, (int)w);
                if (r == 0) field++;
                if (expectW == 1) banded++;
                if (expectW == 2) bordered++;
            }
            Assert.True(field > 0 && banded > 0 && bordered > 0, $"{level}: the fixture must exercise every kind ({field}/{banded}/{bordered})");
        }
    }

    /// <summary>
    /// FW1 (review-2 note N16 item 2): a vertex has ONE field slot, and a full-chart surface record (InkRegions.FieldEverywhere:
    /// the mail rings, what the layer IS) reaches every vertex. A BOUNDED field (an ornament field: a foliate stole, a diaper
    /// face) wins every vertex it reaches, exactly or within the reach, and the surface fills the rest - whichever of the two
    /// the table lists first, since the order a figure's emitters wrote them in must not decide what a vertex draws. Every
    /// vertex carries one of the two. Mutation (FW1's records): the table-order rule of JF (the first field record that reaches
    /// wins) turns the surface-first table red: the surface shadows the ornament everywhere.
    /// </summary>
    [Fact]
    public void ABoundedFieldWinsWhereItReaches()
    {
        var loft = Cone(9, 24, 0.06f, 0.06f, 0.4f, Vector3.Zero);   // rings every 0.05 tiles
        var part = new SurfaceChart.ChartPart(0, "arm.R", "fixture.sleeve", 0.4, 2 * Math.PI * 0.06, 0.02, false);
        var wrap = (float)SurfaceChart.WrapOf(part);
        var surface = InkRegions.FieldEverywhere("mail.riveted", "ink.dark", 0.02f, 0.45f);
        // Its v bounds and the reach (1.5 x 0.0326) all fall between rings, so no expectation hangs on a rounding.
        var ornament = new InkRegion(0f, wrap, 0.14f, 0.26f, "field", "foliate", "ink.mid", 0.03f, 0.4f, 0f);
        var reach = SurfaceChart.RegionReachCells * CellLod0;
        foreach (var table in new[] { new[] { surface, ornament }, new[] { ornament, surface } })
        {
            var chart = SurfaceChart.Build(loft.Arrays, SideOf(loft.Locals), [part], [], table, GearGrammar.DetailLevel.Lod0, CellLod0, "mail", 2);
            var (iS, iO) = (Array.IndexOf(table, surface), Array.IndexOf(table, ornament));
            int onOrnament = 0, onSurface = 0;
            for (var v = 0; v < loft.Arrays.Positions.Length; v++)
            {
                var vv = V(chart, v);
                var reaches = vv >= 0.14f - reach && vv <= 0.26f + reach;
                var r = chart.Custom3[v * 4];
                Assert.True(r == (reaches ? iO : iS), $"table [{string.Join(", ", table.Select(t => t.PatternOrMotif))}] vertex {v} (v {vv:0.###}): field {r}, want {(reaches ? iO : iS)}");
                if (reaches) onOrnament++; else onSurface++;
            }
            Assert.True(onOrnament > 0 && onSurface > 0, $"the fixture must exercise both ({onOrnament}/{onSurface})");
        }
    }

    /// <summary>
    /// JF: a band narrower than a triangle (a seam band, a stitch row, an inset border line) reaches every triangle it
    /// touches: the region index is read through a flat varying, so a triangle whose provoking vertex lacks it draws no
    /// band at all, and the band is then cut from the interpolated v (spec 5.12.4). Here no vertex lies inside the band
    /// (it sits between two rings), so an index given to covered vertices only would draw it nowhere - what JF's details
    /// sheet showed before the fix. Mutation (records): the reach set to 0 cells turns this red.
    /// </summary>
    [Fact]
    public void ANarrowBandReachesEveryTriangleItTouches()
    {
        var loft = Cone(9, 24, 0.06f, 0.06f, 0.4f, Vector3.Zero);   // rings every 0.05 tiles
        var part = new SurfaceChart.ChartPart(0, "arm.R", "fixture.sleeve", 0.4, 2 * Math.PI * 0.06, 0, false);
        var wrap = (float)SurfaceChart.WrapOf(part);
        InkRegion[] table = [new(0f, wrap, 0.12f, 0.125f, "band", "line", "ink.dark", 0.02f, 1f, 0f)];
        var chart = SurfaceChart.Build(loft.Arrays, SideOf(loft.Locals), [part], [], table, GearGrammar.DetailLevel.Lod0, CellLod0, "metal", 2);
        Assert.DoesNotContain(Enumerable.Range(0, loft.Arrays.Positions.Length), v => V(chart, v) >= 0.12f && V(chart, v) <= 0.125f);
        var idx = loft.Arrays.IndicesCcw;
        var touched = 0;
        for (var t = 0; t + 2 < idx.Length; t += 3)
        {
            var vs = new[] { V(chart, idx[t]), V(chart, idx[t + 1]), V(chart, idx[t + 2]) };
            if (vs.Max() < 0.12f || vs.Min() > 0.125f) continue;
            touched++;
            for (var k = 0; k < 3; k++)
                Assert.True(W(chart, idx[t + k]) == 0f, $"triangle {t / 3} touches the band but its vertex {idx[t + k]} (v {V(chart, idx[t + k]):0.###}) carries index {W(chart, idx[t + k])}");
        }
        Assert.True(touched >= 24, $"only {touched} triangles touch the band");
    }

    /// <summary>
    /// JF: a record across the chart's theta seam (u wraps at the part's wrap: the back centre of a Planoman torso) reaches
    /// the vertices on BOTH sides of it when it carries its chart's wrap (InkRegion.Wrap), and only one side without - a
    /// back seam's band or a lacing row drawn by half. The shader's pd_inside tests u modulo the same wrap
    /// (PeopleShaderSourceTests.RegionBoundsWrapWithTheirChart). Mutation (records): the vertex test ignoring the wrap.
    /// </summary>
    [Fact]
    public void ARecordAcrossTheThetaSeamReachesBothSides()
    {
        var loft = Cone(9, 24, 0.06f, 0.06f, 0.4f, Vector3.Zero);
        var part = new SurfaceChart.ChartPart(0, "arm.R", "fixture.sleeve", 0.4, 2 * Math.PI * 0.06, 0, false);
        var wrap = (float)SurfaceChart.WrapOf(part);
        var step = wrap / 24;
        var band = new InkRegion(-0.4f * step, 0.4f * step, 0f, 0.4f, "band", "line", "ink.dark", 0.02f, 1f, 0f);
        foreach (var (rec, wraps) in new[] { (band with { Wrap = wrap }, true), (band, false) })
        {
            var chart = SurfaceChart.Build(loft.Arrays, SideOf(loft.Locals), [part], [], [rec], GearGrammar.DetailLevel.Lod0, CellLod0, "metal", 2);
            var n = loft.Arrays.Positions.Length;
            var first = Enumerable.Range(0, n).Where(v => U(chart, v) < 0.5f * step).ToList();
            var last = Enumerable.Range(0, n).Where(v => U(chart, v) > wrap - 1.5f * step).ToList();
            Assert.NotEmpty(first);
            Assert.NotEmpty(last);
            Assert.All(first, v => Assert.Equal(0f, W(chart, v)));
            if (wraps) Assert.All(last, v => Assert.Equal(0f, W(chart, v)));
            else Assert.All(last, v => Assert.Equal(InkRegions.NoRegionFloat, W(chart, v)));
        }
    }

    /// <summary>
    /// JF: a flat-capped tube's axis trace measures its true length and section at LOD0 and at LOD-H alike (within 2%):
    /// its cap bins and a ring the lattice cut one-sided are left out (AxisTrace.WholeBins). Before, the LOD0 trace read
    /// the tube 45% long (a one-sided bin's centroid 0.06 tiles off the axis zigzagged the polyline) and its section 10%
    /// short, so the chart's v and u scales were wrong at LOD0 and differed from LOD-H's (JF's details sheet). Mutation
    /// (records): WholeBins returning every filled bin turns this red.
    /// </summary>
    [Fact]
    public void ACappedTubeMeasuresItsTrueScaleAtEveryLevel()
    {
        var cfg = PeopleShipped.Config.Value;
        var lattice = PeopleShipped.Kit.Value.Lattice("standard");
        const float unit = 1.475f, length = 0.16f, radius = 0.055f;
        var tube = new JsonObject
        {
            ["id"] = "host", ["kind"] = "loft", ["swatch"] = "body", ["rides"] = "root",
            ["ctrl"] = new JsonArray(new JsonArray(0.0, 0.0, 0.0), new JsonArray(0.0, (double)length, 0.0)),
            ["prof"] = new JsonArray(new JsonArray(0.0, (double)radius, (double)radius), new JsonArray(1.0, (double)radius, (double)radius)),
            ["caps"] = new JsonArray("flat", "flat"),
        };
        var def = BodyRules.ToDef(cfg.ParsePart(tube, "tube", new List<string>()), _ => null);
        foreach (var (letter, cell) in new[] { ("0", lattice.Cells[0]), ("h", lattice.Cells[0] / 2) })
        {
            var r = new BodyRecipe
            {
                EnemyId = "tube." + letter, Plan = "biped", Units = "H", Unit = unit, VisualSize = 1f, HurtboxRadius = 0.4f, Tier = 1,
                Category = "humanoid", Rim = 0f, Parts = [def],
                Palette = new Dictionary<string, SwatchDef>(StringComparer.Ordinal) { ["body"] = new SwatchDef("body", new Color(0.5f, 0.5f, 0.5f, 1f), MatClass.Metal, 0.5f, 0.4f, 0.7f, 0f, 0f) },
                // LOD0 on the build's three cells (meshed at the first); LOD-H a one-level variant at half that cell.
                PieceCells = letter == "h" ? [cell] : lattice.Cells.ToArray(),
                PieceOrigins = letter == "h" ? [lattice.Origins[0]] : lattice.Origins.ToArray(),
                PieceLevels = letter == "h" ? "h" : null,
            };
            r.Hash = r.ComputeHash();
            var a = BodyMesher.Build(r, cfg, 0, null, out var rep);
            var shape = BodyGeometry.Bake(def, new Dictionary<string, BodyGeometry.BoneSpline>(), rep.Cell, false);
            var locals = a.Positions.Select(p => shape.Local(p / unit)).ToArray();
            var side = new SurfaceChart.MeshSide(locals, rep.VertexPart, rep.VertexSecond, rep.VertexD1, rep.VertexD2, rep.MassVertexCount);
            var trace = SurfaceChart.AxisTraces(a, side, [0])[0];
            var wantL = length * unit;
            var wantC = 2 * Math.PI * radius * unit;
            Assert.True(Math.Abs(trace.Length - wantL) <= 0.02 * wantL, $"level {letter}: the trace reads the tube {trace.Length:0.####} tiles long, the tube is {wantL:0.####}");
            Assert.True(Math.Abs(trace.MeanCircumference - wantC) <= 0.02 * wantC, $"level {letter}: the trace reads a section of {trace.MeanCircumference:0.####} tiles round, the tube's is {wantC:0.####}");
        }
    }

    // ---- bind channels, seam weight, pole fade -------------------------------------------------------------------------

    [Fact]
    public void BindChannelsRideBlobsAndSlabsAtTheDetailLevelsOnly()
    {
        // Two parts in one piece: a loft (part 0) and a blob (part 1, a gauntlet's knuckle dome as a cone fixture).
        var loft = Cone(5, 12, 0.05f, 0.05f, 0.2f, Vector3.Zero);
        var blob = Cone(5, 12, 0.03f, 0.03f, 0.08f, new Vector3(0, 0.25f, 0.02f));
        var n0 = loft.Arrays.Positions.Length;
        var pos = loft.Arrays.Positions.Concat(blob.Arrays.Positions).ToArray();
        var nrm = loft.Arrays.Normals.Concat(blob.Arrays.Normals).ToArray();
        var idx = loft.Arrays.IndicesCcw.Concat(blob.Arrays.IndicesCcw.Select(i => i + n0)).ToArray();
        var arrays = ArraysOf(pos, nrm, idx);
        var locals = loft.Locals.Concat(blob.Locals).ToArray();
        var parts = Enumerable.Repeat(0, n0).Concat(Enumerable.Repeat(1, blob.Locals.Length)).ToArray();
        SurfaceChart.ChartPart[] chartParts =
        [
            new(0, "arm.R", "fixture.vambrace", 0.2, 2 * Math.PI * 0.05, 0, false),
            new(1, "hand.R", "fixture.vambrace", 0.08, 2 * Math.PI * 0.03, 0, true),
        ];
        foreach (var level in new[] { GearGrammar.DetailLevel.LodH, GearGrammar.DetailLevel.LodV, GearGrammar.DetailLevel.V })
        {
            Assert.True(SurfaceChart.CarriesBind(level));
            var chart = SurfaceChart.Build(arrays, SideOf(locals, parts), chartParts, [], [], level, CellLodH, "metal", 4);
            for (var v = 0; v < pos.Length; v++)
            {
                if (v < n0)
                {
                    Assert.Equal(0f, chart.Uv[v * 2]);
                    Assert.Equal(0f, chart.Uv2[v * 2 + 1]);
                    continue;
                }
                // The bind-space position and normal, read in vertex() before skinning, so the biplanar pattern never swims.
                Assert.Equal(pos[v].X, chart.Uv[v * 2]);
                Assert.Equal(pos[v].Y, chart.Uv[v * 2 + 1]);
                Assert.Equal(pos[v].Z, chart.Uv2[v * 2]);
                var back = SurfaceChart.UnpackOctahedral(chart.Uv2[v * 2 + 1]);
                Assert.True(back.Dot(nrm[v]) > 0.999999f, $"vertex {v}: {back} for {nrm[v]}");
                Assert.Equal(255, chart.Custom3[v * 4 + 3]);
            }
        }
        // LOD0 carries no bind channels; its blob fades its pattern within 15 degrees of each pole instead (the ends of
        // the part, |local x| = 1, fade to 0), while the loft keeps a full seam weight.
        Assert.False(SurfaceChart.CarriesBind(GearGrammar.DetailLevel.Lod0));
        var lod0 = SurfaceChart.Build(arrays, SideOf(locals, parts), chartParts, [], [], GearGrammar.DetailLevel.Lod0, CellLod0, "metal", 4);
        Assert.Empty(lod0.Uv);
        Assert.Empty(lod0.Uv2);
        for (var v = 0; v < pos.Length; v++)
        {
            var poleEnd = Math.Abs(locals[v].L.X) == 1f;
            var expect = v >= n0 && poleEnd ? 0 : 255;
            Assert.Equal(expect, lod0.Custom3[v * 4 + 3]);
        }
        Assert.Equal(1f, SurfaceChart.PoleWeight(new BodyGeometry.PartLocal(0, 0, 0, 1, new Vector3(0.95f, 0.3f, 0), 1)));
        Assert.Equal(0.5f, SurfaceChart.PoleWeight(new BodyGeometry.PartLocal(0, 0, 0, 1, new Vector3((1 + SurfaceChart.PoleFadeSine) / 2, 0.1f, 0), 1)), 4);
    }

    [Fact]
    public void SeamWeightFadesWhereTwoPartsMeet()
    {
        // Four vertices: inside a part (no second), at a shell's shellWith seam (d1 = d2), half a band from it, and a
        // DETAIL vertex (past MassVertexCount), which is one part by construction (held meshes always read 1, T78).
        var locals = Enumerable.Repeat(new BodyGeometry.PartLocal(0.5f, 0.5f, 0, 1, new Vector3(0, 1, 0), 1), 4).ToArray();
        var side = new SurfaceChart.MeshSide(locals, [0, 0, 0, 0], [-1, 1, 1, 1], [float.NaN, 0.010f, 0.010f, 0.01f],
                                             [float.NaN, 0.010f, 0.010f + SurfaceChart.SeamBandPlan / 2, 0.01f], 3);
        Assert.Equal(1f, SurfaceChart.SeamWeight(side, 0));
        Assert.Equal(0f, SurfaceChart.SeamWeight(side, 1));
        Assert.Equal(0.5f, SurfaceChart.SeamWeight(side, 2), 5);
        Assert.Equal(1f, SurfaceChart.SeamWeight(side, 3));
    }

    // ---- convexity (T98) -----------------------------------------------------------------------------------------------

    [Fact]
    public void ConvexityIsOneByteWhateverTheFieldScale()
    {
        // A sphere of radius 0.03 plan units (a rivet's dome) at 1.4 tiles per plan unit, measured at points ON its surface.
        const float unit = 1.4f;
        var radius = 0.03f * unit;
        float Exact(Vector3 p) => p.Length() - radius;
        // A pseudo-distance with the same zero set and another gradient: the blob's own superellipsoid field,
        // (norm(q / radii) - 1) x MinThickness (BodyGeometry.BlobPart.Distance), here with MinThickness 0.25 tiles, so
        // its gradient is about six where the exact distance's is one.
        float Pseudo(Vector3 p) => (p.Length() / radius - 1f) * 0.25f;
        // A flat sheet and a concave bowl, for the sign.
        float Plane(Vector3 p) => p.Y;
        float Bowl(Vector3 p) => radius - p.Length();
        var dirs = new[] { new Vector3(1, 0, 0), new Vector3(0.6f, 0.8f, 0), new Vector3(0.2f, -0.3f, 0.93f).Normalized() };
        foreach (var d in dirs)
        {
            var p = d * radius;
            var exact = SurfaceChart.ConvexityByte(Exact, p, unit);
            Assert.InRange(SurfaceChart.ConvexityByte(Pseudo, p, unit) - exact, -1, 1);
            Assert.True(exact > SurfaceChart.FlatConvexity + 20, $"a 0.03 dome reads convex ({exact})");
            Assert.True(SurfaceChart.ConvexityByte(Bowl, p, unit) < SurfaceChart.FlatConvexity - 20);
        }
        Assert.Equal(SurfaceChart.FlatConvexity, SurfaceChart.ConvexityByte(Plane, new Vector3(0.1f, 0f, 0.2f), unit));
        // The step is ONE fixed 0.008 plan at every level: the byte at a point is a function of the field and the point,
        // never of the cell the level was meshed at, so LOD-H and LOD0 agree at coincident points (the assembled half,
        // on a real body at two levels, is LookAssemblerTests.ConvexityAgreesAcrossLevels).
        Assert.Equal(0.008f, SurfaceChart.ConvexityStepPlan);
        // The DETAIL estimate on a meshed sphere gives the MASS estimate's byte at the same radius within a few steps.
        var ring = Enumerable.Range(0, 6).Select(i =>
        {
            var a = i * Math.PI / 3;
            var q = new Vector3((float)Math.Cos(a) * 0.25f, 1f, (float)Math.Sin(a) * 0.25f).Normalized();
            return (q * radius, q);
        }).ToArray();
        var top = new Vector3(0, 1, 0);
        var detail = SurfaceChart.DetailConvexityByte(top * radius, top, ring, unit);
        Assert.InRange(detail - SurfaceChart.ConvexityByte(Exact, top * radius, unit), -3, 3);
    }

    // ---- the tangent (R1) ----------------------------------------------------------------------------------------------

    [Fact]
    public void TangentSignIsOnePerPartAndMirrors()
    {
        var right = Cone(7, 16, 0.05f, 0.04f, 0.3f, new Vector3(0.2f, 0, 0));
        var left = Cone(7, 16, 0.05f, 0.04f, 0.3f, new Vector3(-0.2f, 0, 0), mirror: true);
        var n0 = right.Arrays.Positions.Length;
        var arrays = ArraysOf(right.Arrays.Positions.Concat(left.Arrays.Positions).ToArray(),
                              right.Arrays.Normals.Concat(left.Arrays.Normals).ToArray(),
                              right.Arrays.IndicesCcw.Concat(left.Arrays.IndicesCcw.Select(i => i + n0)).ToArray());
        var locals = right.Locals.Concat(left.Locals).ToArray();
        var parts = Enumerable.Repeat(0, n0).Concat(Enumerable.Repeat(1, n0)).ToArray();
        SurfaceChart.ChartPart[] chartParts =
        [
            new(0, "arm.R", "fixture.sleeve", 0.3, 2 * Math.PI * 0.045, 0.02, false),
            new(1, "arm.L", "fixture.sleeve", 0.3, 2 * Math.PI * 0.045, 0.02, false),
        ];
        var chart = SurfaceChart.Build(arrays, SideOf(locals, parts), chartParts, [], [], GearGrammar.DetailLevel.LodH, CellLodH, "metal", 3);
        var wRight = chart.Tangent[3];
        var wLeft = chart.Tangent[n0 * 4 + 3];
        for (var v = 0; v < 2 * n0; v++)
        {
            var t = new Vector3(chart.Tangent[v * 4], chart.Tangent[v * 4 + 1], chart.Tangent[v * 4 + 2]);
            Assert.Equal(1f, t.Length(), 4);
            Assert.Equal(0f, t.Dot(arrays.Normals[v]), 4);                    // in the surface plane
            Assert.True(Math.Abs(t.Y) > 0.99f, $"vertex {v}: the grain runs along the bone ({t})");
            Assert.Equal(v < n0 ? wRight : wLeft, chart.Tangent[v * 4 + 3]);   // one sign per part
        }
        Assert.Equal(1f, Math.Abs(wRight));
        Assert.Equal(-wRight, wLeft);                                         // the mirrored part takes the other sign
    }

    // ---- packing (R2, RF's fixes 1 and 3) ----------------------------------------------------------------------------

    [Fact]
    public void TheBindNormalRoundTripsAsAFiniteFloat()
    {
        // 20,000 normals on a Fibonacci sphere, the poles, the axes and the octahedron's folds: the worst angle is under
        // 0.01 degree and every packed value is a finite NORMAL float (no NaN, infinity, denormal or zero to be
        // canonicalised or flushed on another vendor's card).
        var normals = new List<Vector3>
        {
            new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0), new(0, -1, 0), new(0, 0, 1), new(0, 0, -1),
            new Vector3(1, 1, -1).Normalized(), new Vector3(-1, 0, -1).Normalized(), new Vector3(0, -1, -1e-4f).Normalized(),
        };
        const int count = 20000;
        var golden = Math.PI * (3 - Math.Sqrt(5));
        for (var i = 0; i < count; i++)
        {
            var y = 1 - 2 * (i + 0.5) / count;
            var r = Math.Sqrt(1 - y * y);
            normals.Add(new Vector3((float)(r * Math.Cos(golden * i)), (float)y, (float)(r * Math.Sin(golden * i))));
        }
        var worst = 0.0;
        foreach (var nrm in normals)
        {
            var packed = SurfaceChart.PackOctahedral(nrm);
            Assert.True(float.IsNormal(packed), $"{nrm} packs to a non-normal float");
            var back = SurfaceChart.UnpackOctahedral(packed);
            // The angle in doubles by atan2(|a x b|, a . b): a float dot product of two unit vectors is 1 to within
            // 6e-8, which alone reads as 0.02 degrees through acos, three times the error being measured.
            double ax = nrm.X, ay = nrm.Y, az = nrm.Z, bx = back.X, by = back.Y, bz = back.Z;
            double cx = ay * bz - az * by, cy = az * bx - ax * bz, cz = ax * by - ay * bx;
            var angle = Math.Atan2(Math.Sqrt(cx * cx + cy * cy + cz * cz), ax * bx + ay * by + az * bz);
            worst = Math.Max(worst, angle * 180 / Math.PI);
        }
        Assert.True(worst < 0.01, $"worst bind-normal error {worst:0.0000} degrees");
        foreach (var (a, b) in new[] { (0, 0), (SurfaceChart.Unorm15Max, SurfaceChart.Unorm15Max), (0x7F80, 0x1), (0x4000, 0x7FFF) })
        {
            var f = SurfaceChart.PackFinite30(a, b);
            Assert.True(float.IsNormal(f));
            Assert.Equal((a, b), SurfaceChart.UnpackFinite30(f));
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => SurfaceChart.UnpackFinite30(float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => SurfaceChart.UnpackFinite30(0f));
    }

    [Fact]
    public void SubClassAndTierPackExactly()
    {
        var made = new HashSet<byte>();
        for (var sub = 0; sub < 16; sub++)
            for (var tier = 0; tier <= 4; tier++)
            {
                var b = SurfaceChart.PackSubClassTier(sub, tier);
                Assert.True(made.Add(b), $"({sub}, {tier}) collides");
                Assert.Equal((sub, tier), SurfaceChart.UnpackSubClassTier(b));
                Assert.Equal(tier > 0, (b & SurfaceChart.TieredBit) != 0);
                Assert.Equal(0, b & 0x80);
            }
        Assert.Equal(80, made.Count);
        for (var b = 0; b < 256; b++)
            if (!made.Contains((byte)b)) Assert.Throws<ArgumentOutOfRangeException>(() => SurfaceChart.UnpackSubClassTier((byte)b));
        Assert.Equal(13, SurfaceChart.SubClasses.Count);
        Assert.Equal(1, SurfaceChart.SubClassOf("mail"));
        Assert.Equal(11, SurfaceChart.SubClassOf("skin"));
        // FW3b: the energy membrane's role took the first spare code, appended, so every earlier family keeps its byte.
        Assert.Equal(12, SurfaceChart.SubClassOf("membrane"));
        Assert.Equal(SurfaceChart.MarkedSubClass, SurfaceChart.SubClassOf("silk"));
        Assert.Equal(SurfaceChart.MarkedSubClass, SurfaceChart.SubClassOf(""));
        Assert.Throws<ArgumentOutOfRangeException>(() => SurfaceChart.PackSubClassTier(16, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => SurfaceChart.PackSubClassTier(3, 5));
        // An unmapped family on a built chart packs the marked family: the assembler's total-mapping test fails on it.
        var loft = Cone(3, 8, 0.05f, 0.05f, 0.1f, Vector3.Zero);
        var chart = SurfaceChart.Build(loft.Arrays, SideOf(loft.Locals), [new(0, "arm.R", "x", 0.1, 0.3, 0, false)], [], [],
                                       GearGrammar.DetailLevel.Lod0, CellLod0, "silk", 2);
        Assert.All(Enumerable.Range(0, loft.Locals.Length), v =>
            Assert.Equal((SurfaceChart.MarkedSubClass, 2), SurfaceChart.UnpackSubClassTier(chart.Custom3[v * 4 + 1])));
    }
}
