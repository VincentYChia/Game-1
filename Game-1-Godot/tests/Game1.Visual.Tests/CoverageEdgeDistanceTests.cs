using System.Globalization;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// W5's trim half (PLAN rev 2, Phase 3: "trims drawn from the edge distance are pixel-true at eye8"; the SurfaceChart row
/// of section 2.2: "its edge distance comes from coverage"). A synthetic Planoman torso loft on the LOD0 RIM MESH: LOD0's
/// vertex spacing (cell 0.0326 tiles = 0.0221 plan at the standard build's 1.475 tiles per plan) subdivided once over the
/// hem's span, the mesh that draws a profiled cut (PLAN section 3: the conformal layer "subdivides its own copy 1-2 levels
/// near rims"; the owner's QUESTIONS 5 (a), 2026-11-28, review2 N-S2-24), charted by SurfaceChart.Build with a
/// hem EdgeLine that carries its coverage and cut-line (EdgeLine.Cover). The trim is the band 0 &lt;= z &lt;= w of the
/// interpolated CUSTOM2.z (ExposedZ), w = 0.025 tiles (3 px at eye8). For samples along the TRUE outline, the band's two
/// borders are found along the outline's inward normal on the interpolated z, and their error against 0 and w is read in
/// pixels at eye8: 120 px per tile (the lab's 1080-px frame, 90-degree horizontal field at 16:9, 8 tiles). Thresholds fixed
/// before measuring: a straight hem at most 0.5 px; the shipped scallop at p95 at most 0.5 px and max at most 1.5 px (a
/// cusp is a corner a mesh's triangles cannot hold to a pixel; its lapse stays inside the cusp's own triangles). The
/// control charts the same scallop on the same rim mesh through the polyline path a publisher without coverage hands in
/// (the cell's straight edge) and must fail. WHY THE RIM MESH: on the raw LOD0 cell the scallop's cusps lapse up to 1.6 px
/// inside their own triangles, a mesh nothing draws a profiled cut on; the bands did not move, and the raw-cell numbers
/// stay printed as a DIAGNOSTIC (request S2.W5-2 keeps the subdivision itself W1's).
/// </summary>
public class CoverageEdgeDistanceTests
{
    private readonly ITestOutputHelper _out;

    public CoverageEdgeDistanceTests(ITestOutputHelper output) => _out = output;

    private const float CellLod0 = 0.0326f;
    private const double TilesPerPlan = 1.475;
    private const double PxPerTileEye8 = 1080.0 / (2 * 8 * 0.5625);
    private const double Band = 0.025;

    /// <summary>The Planoman torso at its hem in tiles (CutLineTests.Torso times 1.475).</summary>
    private static readonly double Length = 0.3456 * TilesPerPlan;
    private static readonly double Radius = 0.6057 / (2 * Math.PI) * TilesPerPlan;

    private sealed record Tube(BodyArrays Arrays, BodyGeometry.PartLocal[] Locals, int[] Indices);

    /// <summary>The fixture coat's coverage: the torso from s 0.30 to 0.60, all round, so its hem lies inside the part
    /// with the tube's vertices on both sides of it (a loft's chart clamps s to [0, 1], so a hem at s 0 has no outside).</summary>
    private const string Coat = "part:torso:0.30-0.60";

    /// <summary>The tube's span of s: the hem's band and well past it both ways (the band search reaches 0.10 s below the
    /// hem and 0.15 above its deepest cut).</summary>
    private const double SFrom = 0.15, STo = 0.60;

    /// <summary>A straight tube of the torso's length and mean radius, rings and columns at LOD0's cell, its part-local
    /// coordinates as the mesher writes a loft's (L.x = 2s - 1; L.y, L.z the section's axes, so Theta01 is the column's
    /// angle), the columns closing round the seam.</summary>
    private static Tube Hips(double cell = CellLod0)
    {
        var columns = (int)Math.Round(2 * Math.PI * Radius / cell);
        var rings = (int)Math.Ceiling((STo - SFrom) * Length / cell) + 1;
        var n = rings * columns;
        var pos = new Vector3[n];
        var nrm = new Vector3[n];
        var loc = new BodyGeometry.PartLocal[n];
        for (var r = 0; r < rings; r++)
        {
            var s = SFrom + (STo - SFrom) * r / (rings - 1);
            for (var k = 0; k < columns; k++)
            {
                var th = 2 * Math.PI * k / columns;
                float c = (float)Math.Cos(th), sn = (float)Math.Sin(th);
                var v = r * columns + k;
                pos[v] = new Vector3((float)Radius * c, (float)(s * Length), (float)Radius * sn);
                nrm[v] = new Vector3(c, 0, sn);
                loc[v] = new BodyGeometry.PartLocal((float)s, (float)s, 0f, c, new Vector3((float)(2 * s - 1), c, sn), 1f);
            }
        }
        var idx = new List<int>();
        for (var r = 0; r + 1 < rings; r++)
            for (var k = 0; k < columns; k++)
            {
                int a = r * columns + k, b = (r + 1) * columns + k, c = (r + 1) * columns + (k + 1) % columns, d = r * columns + (k + 1) % columns;
                idx.AddRange([a, b, c, a, c, d]);
            }
        var arrays = new BodyArrays
        {
            Positions = pos, Normals = nrm, Colors = Enumerable.Repeat(new Color(0.5f, 0.5f, 0.5f, 1f), n).ToArray(),
            Custom0 = new byte[n * 4], Custom1 = new byte[n * 4], Bones = new int[n * 4], Weights = new float[n * 4],
            IndicesCcw = idx.ToArray(), FlameIndicesCcw = [], Version = 1,
            Stats = new BodyMeshStats(n, idx.Count / 3, 0, 1, 0, 0, 0, 0f, 0f, 0f, [], []),
            Rest = new BodyRestGeometry(0f, default, default, default, [], 0f),
        };
        return new Tube(arrays, loc, idx.ToArray());
    }

    private static SurfaceChart.MeshSide SideOf(BodyGeometry.PartLocal[] locals)
    {
        var n = locals.Length;
        return new SurfaceChart.MeshSide(locals, new int[n], Enumerable.Repeat(-1, n).ToArray(),
                                         Enumerable.Repeat(float.NaN, n).ToArray(), Enumerable.Repeat(float.NaN, n).ToArray(), n);
    }

    private static GearLayersConfig Shipped()
    {
        var (cfg, warning, _) = GearLayersConfig.Load(Env.Root);
        Assert.True(cfg is not null, warning);
        return cfg!;
    }

    /// <summary>The interpolated z at canonical (s, theta) on the tube: the triangle holding it in (s, theta), barycentric.</summary>
    private static double ZAt(Tube t, float[] z, double s, double thetaDeg)
    {
        var th = ((thetaDeg % 360) + 360) % 360;
        for (var i = 0; i < t.Indices.Length; i += 3)
        {
            var (a, b, c) = (t.Indices[i], t.Indices[i + 1], t.Indices[i + 2]);
            double U(int v) => SurfaceChart.Theta01(t.Locals[v]) * 360;
            double S(int v) => SurfaceChart.AxisParam(t.Locals[v]);
            double ua = U(a), ub = U(b), uc = U(c);
            // The seam column: a triangle whose angles span more than half a turn wraps; lift its low angles a turn.
            if (Math.Max(ua, Math.Max(ub, uc)) - Math.Min(ua, Math.Min(ub, uc)) > 180)
            {
                if (ua < 180) ua += 360;
                if (ub < 180) ub += 360;
                if (uc < 180) uc += 360;
            }
            foreach (var q in new[] { th, th + 360 })
            {
                double sa = S(a), sb = S(b), sc = S(c);
                var den = (sb - sc) * (ua - uc) + (uc - ub) * (sa - sc);
                if (Math.Abs(den) < 1e-15) continue;
                var wa = ((sb - sc) * (q - uc) + (uc - ub) * (s - sc)) / den;
                var wb = ((sc - sa) * (q - uc) + (ua - uc) * (s - sc)) / den;
                var wc = 1 - wa - wb;
                if (wa >= -1e-9 && wb >= -1e-9 && wc >= -1e-9) return z[a] * wa + z[b] * wb + z[c] * wc;
            }
        }
        throw new InvalidOperationException($"({s}, {thetaDeg}) is off the tube");
    }

    /// <summary>The band's border errors in px at eye8, at every sample of the true hem outline: along the outline's inward
    /// normal (in the part's metric), where the interpolated z reaches 0 and the band's width w.</summary>
    private static List<double> BorderErrors(Tube t, float[] z, IReadOnlyList<(double S, double Th)> hem)
    {
        var errors = new List<double>();
        for (var i = 0; i + 1 < hem.Count; i++)
        {
            var (s0, t0) = hem[i];
            var (s1, t1) = hem[i + 1];
            // The segment's direction in metric (x = theta rad x R, y = s x L); its inward normal points to rising s.
            var dx = (t1 - t0) * Math.PI / 180 * Radius;
            var dy = (s1 - s0) * Length;
            var len = Math.Sqrt(dx * dx + dy * dy);
            if (len <= 0) continue;
            var (nx, ny) = (-dy / len, dx / len);
            if (ny < 0) (nx, ny) = (-nx, -ny);
            var (ms, mt) = ((s0 + s1) / 2, (t0 + t1) / 2);
            double ZAlong(double d) => ZAt(t, z, ms + ny * d / Length, mt + nx * d / Radius * 180 / Math.PI);
            double Find(double target)
            {
                double lo = -2 * Band, hi = 3 * Band;
                for (var k = 0; k < 60; k++)
                {
                    var mid = (lo + hi) / 2;
                    if (ZAlong(mid) < target) lo = mid; else hi = mid;
                }
                return (lo + hi) / 2;
            }
            errors.Add(Math.Abs(Find(0)) * PxPerTileEye8);
            errors.Add(Math.Abs(Find(Band) - Band) * PxPerTileEye8);
        }
        return errors;
    }

    private static double P95(List<double> v)
    {
        var sorted = v.OrderBy(x => x).ToList();
        return sorted[(int)Math.Floor(0.95 * (sorted.Count - 1))];
    }

    private static string F(double v) => v.ToString("0.000", CultureInfo.InvariantCulture);

    [Fact]
    public void TrimsDrawnFromTheEdgeDistanceArePixelTrueAtEye8()
    {
        var cfg = Shipped();
        var ladders = CutLines.Ladders(cfg, out var notices);
        Assert.Empty(notices);
        var hips = LayerCoverage.Compile([Coat], cfg, out var errors);
        Assert.Empty(errors);
        // The gate's mesh: the tube at the rim's one subdivision level (half LOD0's cell). Its span (SFrom to STo) is the
        // hem's neighbourhood that the band search reads, so the whole tube is the rim zone. The raw LOD0 tube is the
        // diagnostic. SurfaceChart.Build and ExposedZ still take LOD0's cell: the chart's seam band is LOD0's, and the
        // subdivision refines the triangles the z is interpolated on, not the level the chart is built for.
        var tube = Hips(CellLod0 / 2);
        var raw = Hips();
        var part = new SurfaceChart.ChartPart(0, "torso", "fixture.coat", Length, 2 * Math.PI * Radius, 0, false);
        var metric = new PartMetric(Length, Radius);
        var exposed = new HashSet<string> { "edge.hem" };

        (double P95, double Max, int N) Measure(CutEdge? cut, SurfaceChart.EdgeLine edge, Tube? on = null)
        {
            var t = on ?? tube;
            var chart = SurfaceChart.Build(t.Arrays, SideOf(t.Locals), [part], [edge], [], GearGrammar.DetailLevel.Lod0, CellLod0, "metal", 2);
            var z = SurfaceChart.ExposedZ(chart, exposed, CellLod0);
            var hem = CutLines.Compile(hips, "torso", metric, cut).Lines.Single(l => l.Average(p => p.S) < 0.45);
            var e = BorderErrors(t, z, hem);
            return (P95(e), e.Max(), e.Count);
        }

        var coverEdge = new SurfaceChart.EdgeLine("edge.hem", "hem", []);
        var straightCut = CutLines.At(ladders, "shell", 0, []);
        var scallopCut = CutLines.At(ladders, "shell", 1, []);
        Assert.True(straightCut!.Row.IsStraight);
        Assert.Equal("scallop", scallopCut!.Row.Shape);
        var straight = Measure(straightCut, coverEdge with { Cover = new SurfaceChart.CoverEdge(hips, "torso", straightCut) });
        var scallop = Measure(scallopCut, coverEdge with { Cover = new SurfaceChart.CoverEdge(hips, "torso", scallopCut) });
        // The control: the publisher with no coverage hands the cell's straight hem as a polyline, its ring at s 0.30,
        // run with the coat's face on its left seen from outside (SignedEdgeDistance's orientation rule: decreasing angle).
        var ring = Enumerable.Range(0, 73).Select(k => 2 * Math.PI * (72 - k) / 72)
                             .Select(a => new Vector3((float)(Radius * Math.Cos(a)), (float)(0.30 * Length), (float)(Radius * Math.Sin(a)))).ToList();
        var control = Measure(scallopCut, coverEdge with { Points = ring });

        _out.WriteLine($"[cutline] trim band {F(Band)} tiles at eye8 ({F(PxPerTileEye8)} px/tile), on the LOD0 rim mesh subdivided once (cell {F(CellLod0 / 2)} tiles; LOD0 {F(CellLod0)}):");
        _out.WriteLine($"[cutline]   straight hem from coverage: p95 {F(straight.P95)} px, max {F(straight.Max)} px over {straight.N} border samples (max <= 0.5)");
        _out.WriteLine($"[cutline]   scallop hem from coverage:  p95 {F(scallop.P95)} px, max {F(scallop.Max)} px over {scallop.N} border samples (p95 <= 0.5, max <= 1.5)");
        _out.WriteLine($"[cutline]   control, the polyline edge:  p95 {F(control.P95)} px, max {F(control.Max)} px");
        // DIAGNOSTIC, no gate: the same three hems on the raw LOD0 tube (no rim subdivision; the gate's base before
        // QUESTIONS 5 (a)), printed so a later row sees what an unsubdivided rim would draw.
        var rawStraight = Measure(straightCut, coverEdge with { Cover = new SurfaceChart.CoverEdge(hips, "torso", straightCut) }, raw);
        var rawScallop = Measure(scallopCut, coverEdge with { Cover = new SurfaceChart.CoverEdge(hips, "torso", scallopCut) }, raw);
        var rawControl = Measure(scallopCut, coverEdge with { Points = ring }, raw);
        _out.WriteLine($"[cutline]   DIAGNOSTIC (no gate), raw LOD0 cell: straight max {F(rawStraight.Max)} px; scallop p95 {F(rawScallop.P95)} px, max {F(rawScallop.Max)} px; "
                       + $"polyline control p95 {F(rawControl.P95)} px, max {F(rawControl.Max)} px");
        Assert.InRange(straight.Max, 0, 0.5);
        Assert.InRange(scallop.P95, 0, 0.5);
        Assert.InRange(scallop.Max, 0, 1.5);
        Assert.False(control.P95 <= 0.5 && control.Max <= 1.5, "the polyline control must fail the gate");
    }

    /// <summary>A coverage edge on a part the piece does not chart is refused loudly, never read as distance 0. Mutation
    /// (S2.W5-fix): Build falling back to the piece's first part instead of refusing turns this red.</summary>
    [Fact]
    public void ACoverageEdgeOnAnUnchartedPartIsRefused()
    {
        var cfg = Shipped();
        var tube = Hips();
        var part = new SurfaceChart.ChartPart(0, "torso", "fixture.coat", Length, 2 * Math.PI * Radius, 0, false);
        var edge = new SurfaceChart.EdgeLine("edge.cuff", "cuff", []) { Cover = new SurfaceChart.CoverEdge(LayerCoverage.Compile(["wrist.R"], cfg, out _), "arm.R", null) };
        Assert.Throws<ArgumentException>(() => SurfaceChart.Build(tube.Arrays, SideOf(tube.Locals), [part], [edge], [], GearGrammar.DetailLevel.Lod0, CellLod0, "metal", 2));
    }
}
