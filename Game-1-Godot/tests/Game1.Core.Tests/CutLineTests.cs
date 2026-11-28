using System.Globalization;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// W5 (PLAN rev 2, Phase 3; PLAN_DELTA rev 3 sections 2 and 3): the coverage cut-lines, the per-family cut-line ladder,
/// the inward-face rules and the signed-distance evaluator in LayerCoverage.cs, judged by TEXT GATES whose thresholds were
/// fixed before anything was measured (checkpoints/people/S2.W5/PROGRESS.md records them first):
///   * a scallop row reads clean at LOD0: the zero contour of the evaluator sampled on the LOD0 rim mesh (LOD0's cell,
///     0.0221 plan, subdivided once near the edge: the owner's QUESTIONS 5 (a), 2026-11-28) has a length within 3% of the
///     true outline's and strays at most 0.30 cell from it, at the worst of 16 grid phases; the same grid read as
///     membership only (what a lattice with no signed distance cuts) fails that gate; the raw cell is a printed
///     diagnostic (AScallopRowReadsCleanAtLod0);
///   * a family's ladder selects its profile by rung: a fixture hem is straight at rung 0 and notched at rung 1, and a
///     rung past the ladder's end is a notice that draws the top rung (AFamilysLadderSelectsItsProfileByRung);
///   * the shipped ladders read with no notice and serve every rung VS1b's tier rows reach (TheShippedLaddersServeEveryTierRung);
///   * an inward-face row holds the armpit and inner-thigh totals on the toy, and touches nothing off its face
///     (AnInwardFaceRowHoldsTheArmpitAndInnerThighTotalsOnTheToy); a broken face row is a notice (ABrokenFaceRowIsANotice);
///   * a hem across many cells of the region table is one design line: one closed outline, an even pitch, one depth, and
///     point for point the one-cell hem (AHemAcrossManyCellsIsOneDesignLine; review rv-S2.W5 finding 3).
/// The trim half of the row (pixel-true at eye8) is Game1.Visual.Tests' CoverageEdgeDistanceTests, on SurfaceChart.
///
/// Mutations that turn this file red (recorded in w13/appendixA/S2.W5.md and S2.W5-fix.md): the evaluator's distance
/// taken from the unprofiled cells; CutLines.At ignoring the rung; CoverFaces.Cut ignoring the carry list; the run pieces
/// never joined; ReadRow accepting an unknown shape; the face overlap check skipped; the shipped shell ladder's top rung
/// dropped.
/// </summary>
public class CutLineTests
{
    private readonly ITestOutputHelper _out;

    public CutLineTests(ITestOutputHelper output) => _out = output;

    /// <summary>LOD0's mesher cell in plan units (fact 120; SurfaceChart.SeamBandPlan).</summary>
    private const double CellLod0 = 0.0221;

    /// <summary>
    /// The Planoman torso's metric at its hem, in plan units, from the shipped humanoid-kit.json: the spine runs from y
    /// 0.5933 to 0.9389 (length 0.3456), and its s 0 section has half-axes 0.0783 and 0.1129, whose ellipse has a
    /// circumference of 0.6057 (Ramanujan's formula), a mean radius of 0.0964.
    /// </summary>
    private static readonly PartMetric Torso = new(0.3456, 0.6057 / (2 * Math.PI));

    private static GearLayersConfig Shipped()
    {
        var (cfg, warning, notices) = GearLayersConfig.Load(LookConfigTests.Root);
        Assert.True(cfg is not null, warning);
        Assert.DoesNotContain(notices, n => n.Contains("cutLines", StringComparison.Ordinal));
        return cfg!;
    }

    private void Line(string text) => _out.WriteLine(text);

    private static string F(double v, string format = "0.0000") => v.ToString(format, CultureInfo.InvariantCulture);

    // ---- the shipped ladders ------------------------------------------------------------------------------------------

    /// <summary>Every shipped ladder reads with no notice, its rung 0 is straight, and the rungs VS1b's tier rows reach
    /// (T1-T2 at 0, T3 at 1, T4 at 2: tier.finish.t3 and t4 each add 1 to cutLine) all exist, so no tier prints the
    /// past-the-end notice. The families are exactly those whose purpose declares a cutLine (visual-designs.json).</summary>
    [Fact]
    public void TheShippedLaddersServeEveryTierRung()
    {
        var cfg = Shipped();
        var ladders = CutLines.Ladders(cfg, out var notices);
        Assert.Empty(notices);
        Assert.Equal(new[] { "cop", "drape", "hang", "headShell", "lames", "patch", "shell" }, ladders.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray());
        foreach (var (family, ladder) in ladders.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            Assert.True(ladder.Rungs[0].IsStraight, $"{family}: rung 0 is the plainest outline");
            var said = new List<string>();
            var words = new List<string>();
            for (var rung = 0; rung <= 2; rung++)
                words.Add(CutLines.At(ladders, family, rung, said)!.Row.Shape);
            Assert.Empty(said);
            Line($"[cutline] {family}: edge {ladder.Edge}, rungs {string.Join(" > ", words)}");
        }
    }

    // ---- the ladder selects by rung ----------------------------------------------------------------------------------

    /// <summary>
    /// A fixture family's ladder (straight, then notched) on the toy's shell row, read through the game's own loader: the
    /// hips hem is straight at rung 0 (every outline point at s 0, its length exactly the turn) and notched at rung 1 (six
    /// notches, as deep as the row says), and rung 2 is past the end: one notice, and the top rung (the notches) drawn.
    /// Mutation: At ignoring the rung (always rung 0) turns the rung-1 half red.
    /// </summary>
    [Fact]
    public void AFamilysLadderSelectsItsProfileByRung()
    {
        using var toy = LayerToy.Load(f => f[GearLayersConfig.LayersFile]["kinds"]!["shell"]!["cutLines"] = JsonNode.Parse(
            """{ "edge": "lower", "rungs": [ { "shape": "straight" }, { "shape": "notch", "depth": 0.20, "count": 6, "width": 0.5 } ] }"""));
        Assert.DoesNotContain(toy.Notices, n => n.Contains("cutLines", StringComparison.Ordinal));
        var ladders = CutLines.Ladders(toy.Config, out var read);
        Assert.Empty(read);
        var hips = LayerCoverage.Compile(["hips"], toy.Config, out var errors);
        Assert.Empty(errors);

        (int Notches, double Spread, double Length, int Said) Hem(int rung)
        {
            var said = new List<string>();
            var cut = CutLines.At(ladders, "shell", rung, said);
            var outline = CutLines.Compile(hips, "torso", Torso, cut);
            var hem = outline.Lines.Single(l => l.Average(p => p.S) < 0.14);
            var s = hem.Select(p => p.S).ToList();
            var notches = 0;
            for (var i = 1; i + 1 < s.Count; i++)
                if (s[i] > s[i - 1] + 1e-12 && s[i] >= s[i + 1]) notches++;
            var length = 0.0;
            for (var i = 0; i + 1 < hem.Count; i++)
            {
                var dx = (hem[i + 1].Th - hem[i].Th) * Math.PI / 180 * Torso.Radius;
                var dy = (hem[i + 1].S - hem[i].S) * Torso.Length;
                length += Math.Sqrt(dx * dx + dy * dy);
            }
            return (notches, s.Max() - s.Min(), length, said.Count);
        }

        var turn = 2 * Math.PI * Torso.Radius;
        var r0 = Hem(0);
        var r1 = Hem(1);
        var r2 = Hem(2);
        Line($"[cutline] fixture hem rung 0: {r0.Notches} notches, s spread {F(r0.Spread)}, length {F(r0.Length)} (turn {F(turn)})");
        Line($"[cutline] fixture hem rung 1: {r1.Notches} notches, s spread {F(r1.Spread)} (row depth {F(0.20 * Torso.Radius / Torso.Length)}), length {F(r1.Length)}");
        Line($"[cutline] fixture hem rung 2: {r2.Said} notice, {r2.Notches} notches (the top rung)");
        Assert.Equal(0, r0.Notches);
        Assert.Equal(0, r0.Spread, 12);
        Assert.Equal(turn, r0.Length, 9);
        Assert.Equal(6, r1.Notches);
        Assert.Equal(0.20 * Torso.Radius / Torso.Length, r1.Spread, 9);
        Assert.True(r1.Length > turn * 1.01, "a notched hem is longer than the straight one");
        Assert.Equal(1, r2.Said);
        Assert.Equal(6, r2.Notches);

        // The notice names the family, the rung and the ladder's length.
        var words = new List<string>();
        CutLines.At(ladders, "shell", 5, words);
        Assert.Contains("rung 5 is past its cutLines ladder's end (2 rungs)", Assert.Single(words), StringComparison.Ordinal);
        // A family with no ladder at a rung above 0 says so too (it draws straight).
        words.Clear();
        Assert.Null(CutLines.At(ladders, "band", 1, words));
        Assert.Contains("has no cutLines ladder", Assert.Single(words), StringComparison.Ordinal);
    }

    /// <summary>A broken rung is a notice and invalidates its whole ladder (a dropped rung would shift every rung above it);
    /// an unknown shape and a depth out of range are each named.</summary>
    [Fact]
    public void ABrokenLadderIsANotice()
    {
        var said = new List<string>();
        Assert.Null(CutLines.ReadLadder("fixture", JsonNode.Parse("""{ "edge": "lower", "rungs": [ { "shape": "straight" }, { "shape": "zigzag", "depth": 0.1, "count": 4 } ] }""")!, said));
        Assert.Contains(said, n => n.Contains("\"zigzag\" is not a cut-line shape", StringComparison.Ordinal));
        Assert.Contains(said, n => n.Contains("rung 1 is broken, so the whole ladder is ignored", StringComparison.Ordinal));
        said.Clear();
        Assert.Null(CutLines.ReadLadder("fixture", JsonNode.Parse("""{ "edge": "lower", "rungs": [ { "shape": "scallop", "depth": 1.5, "count": 4 } ] }""")!, said));
        Assert.Contains(said, n => n.Contains("depth 1.5 is not in (0, 1] host radii", StringComparison.Ordinal));
        said.Clear();
        Assert.Null(CutLines.ReadLadder("fixture", JsonNode.Parse("""{ "edge": "hem", "rungs": [ { "shape": "straight" } ] }""")!, said));
        Assert.Contains(said, n => n.Contains("\"hem\" is not an edge word", StringComparison.Ordinal));
    }

    // ---- the scallop reads clean at LOD0 -----------------------------------------------------------------------------

    /// <summary>
    /// THE EDGE-LENGTH GATE. The shipped shell ladder's rung 1 (a scallop, 0.25 host radii deep, 6 lobes per turn) on the
    /// Planoman hips hem, sampled in the part's own metric on the LOD0 RIM MESH: LOD0's cell (0.0221 plan) subdivided once
    /// near the edge, the mesh that draws a profiled cut (PLAN section 3: the conformal layer "subdivides its own copy 1-2
    /// levels near rims"; PROPOSAL 3.2 step 3). The zero contour of the signed distance (marching squares, the crossing
    /// interpolated on each grid edge: what a mesher's cut and the chart's interpolated z both draw) is measured against the
    /// true outline: its length ratio and its largest stray (each contour point's exact distance to the outline, in cells of
    /// the grid it was sampled on), at the worst of 4 x 4 grid phases. The gate: ratio in [0.97, 1.03] and stray at most 0.30
    /// cell. The control reads the same rim grid as MEMBERSHIP only (inside or out, the crossing at each edge's middle: a
    /// lattice with no signed distance), and must fail the gate, so the evaluator is what makes it clean.
    /// WHY THE RIM MESH (the owner's decision of 2026-11-28, QUESTIONS 5 (a); review2 N-S2-24): a scallop's cusp is a corner,
    /// and a lattice of the raw LOD0 cell rounds it off by about half a cell (4% of the hem's length), so a gate on the raw
    /// cell would judge a mesh nothing draws. The bands were fixed before measuring and did not move; the raw-cell numbers
    /// stay printed as a DIAGNOSTIC (request S2.W5-2 keeps the subdivision itself W1's).
    /// </summary>
    [Fact]
    public void AScallopRowReadsCleanAtLod0()
    {
        var cfg = Shipped();
        var ladders = CutLines.Ladders(cfg, out _);
        var said = new List<string>();
        var cut = CutLines.At(ladders, "shell", 1, said)!;
        Assert.Empty(said);
        Assert.Equal("scallop", cut.Row.Shape);
        var hips = LayerCoverage.Compile(["hips"], cfg, out var errors);
        Assert.Empty(errors);
        var outline = CutLines.Compile(hips, "torso", Torso, cut);
        var hem = outline.Lines.Single(l => l.Average(p => p.S) < 0.14);
        var trueLength = PolyLength(hem);

        // The worst of the 4 x 4 grid phases on one cell, read with the signed distance or as membership only.
        (double Ratio, double Stray) Worst(double cell, bool membershipOnly)
        {
            var w = (Ratio: 1.0, Stray: 0.0);
            for (var ox = 0; ox < 4; ox++)
                for (var oy = 0; oy < 4; oy++)
                {
                    var c = Contour(outline, ox / 4.0, oy / 4.0, membershipOnly, cell);
                    w = (Far(w.Ratio, c.Length / trueLength), Math.Max(w.Stray, c.Stray));
                }
            return w;
        }
        var rimCell = CellLod0 / 2;
        var worst = Worst(rimCell, membershipOnly: false);
        var control = Worst(rimCell, membershipOnly: true);
        Line($"[cutline] scallop hem on the LOD0 rim mesh, subdivided once (cell {F(rimCell)} plan; LOD0 pitch {F(2 * Math.PI * Torso.Radius / 6 / CellLod0, "0.0")} cells, depth {F(cut.Row.Depth * Torso.Radius / CellLod0, "0.00")} cells): "
             + $"length ratio {F(worst.Ratio)} (band 0.97-1.03), stray {F(worst.Stray, "0.000")} cell (<= 0.30)");
        Line($"[cutline] control, membership only on the rim mesh: length ratio {F(control.Ratio)}, stray {F(control.Stray, "0.000")} cell");
        // DIAGNOSTIC, no gate: the raw LOD0 cell with no rim subdivision (the gate's base before QUESTIONS 5 (a)), printed so
        // a later row sees what an unsubdivided rim would draw.
        var raw = Worst(CellLod0, membershipOnly: false);
        var rawControl = Worst(CellLod0, membershipOnly: true);
        Line($"[cutline] DIAGNOSTIC (no gate), raw LOD0 cell {F(CellLod0)} plan: length ratio {F(raw.Ratio)}, stray {F(raw.Stray, "0.000")} cell; "
             + $"membership only {F(rawControl.Ratio)} / {F(rawControl.Stray, "0.000")}");
        Assert.InRange(worst.Ratio, 0.97, 1.03);
        Assert.InRange(worst.Stray, 0, 0.30);
        Assert.False(control.Ratio is >= 0.97 and <= 1.03 && control.Stray <= 0.30, "the membership-only control must fail the gate");
    }

    /// <summary>The ratio farther from 1 of two.</summary>
    private static double Far(double a, double b) => Math.Abs(b - 1) > Math.Abs(a - 1) ? b : a;

    private static double PolyLength(IReadOnlyList<(double S, double Th)> line)
    {
        var length = 0.0;
        for (var i = 0; i + 1 < line.Count; i++)
        {
            var dx = (line[i + 1].Th - line[i].Th) * Math.PI / 180 * Torso.Radius;
            var dy = (line[i + 1].S - line[i].S) * Torso.Length;
            length += Math.Sqrt(dx * dx + dy * dy);
        }
        return length;
    }

    /// <summary>
    /// The zero contour of the outline's signed distance on a periodic LOD0 grid round the turn, rows from s -0.10 to
    /// 0.20 (the hem only; its cut reaches 0.07), offset by a fraction of a cell. Returns its length (plan) and its largest
    /// stray in cells (the exact distance of each contour vertex to the outline). Marching squares, a saddle resolved by
    /// the cell's centre value.
    /// </summary>
    private static (double Length, double Stray) Contour(CutOutline outline, double fx, double fy, bool membershipOnly, double cell = CellLod0)
    {
        var turn = 2 * Math.PI * Torso.Radius;
        var cols = (int)Math.Round(turn / cell);
        var hx = turn / cols;
        var y0 = -0.10 * Torso.Length + fy * cell;
        var rows = (int)Math.Ceiling((0.30 * Torso.Length) / cell) + 1;
        double X(int i) => (i + fx) * hx;
        double Y(int j) => y0 + j * cell;
        (double S, double Th) Canon(double x, double y) => (y / Torso.Length, x / Torso.Radius * 180 / Math.PI);
        var val = new double[cols, rows];
        for (var i = 0; i < cols; i++)
            for (var j = 0; j < rows; j++)
            {
                var (s, th) = Canon(X(i), Y(j));
                val[i, j] = membershipOnly ? (outline.Inside(s, th) ? 1 : -1) : outline.SignedDistance(s, th);
            }
        (double X, double Y) Cross(double xa, double ya, double va, double xb, double yb, double vb)
        {
            var t = membershipOnly ? 0.5 : va / (va - vb);
            return (xa + (xb - xa) * t, ya + (yb - ya) * t);
        }
        var length = 0.0;
        var stray = 0.0;
        for (var i = 0; i < cols; i++)
            for (var j = 0; j + 1 < rows; j++)
            {
                var i1 = (i + 1) % cols;
                double xa = X(i), xb = X(i) + hx, ya = Y(j), yb = Y(j + 1);
                // Corners counter-clockwise: (a,a) (b,a) (b,b) (a,b).
                var v = new[] { val[i, j], val[i1, j], val[i1, j + 1], val[i, j + 1] };
                var px = new[] { xa, xb, xb, xa };
                var py = new[] { ya, ya, yb, yb };
                var hits = new List<(int Edge, double X, double Y)>();
                for (var e = 0; e < 4; e++)
                {
                    var a = e;
                    var b = (e + 1) % 4;
                    if (v[a] >= 0 != v[b] >= 0)
                    {
                        var (cx, cy) = Cross(px[a], py[a], v[a], px[b], py[b], v[b]);
                        hits.Add((e, cx, cy));
                    }
                }
                if (hits.Count < 2) continue;
                var pairs = new List<((double X, double Y) A, (double X, double Y) B)>();
                if (hits.Count == 2) pairs.Add(((hits[0].X, hits[0].Y), (hits[1].X, hits[1].Y)));
                else
                {
                    // A saddle: the centre's sign decides which corners join (0 with 1 and 2 with 3, or 1 with 2 and 3 with 0).
                    var centre = v.Average() >= 0;
                    var joinFirst = centre == v[0] >= 0;
                    var h = hits.OrderBy(x => x.Edge).ToList();
                    if (joinFirst) { pairs.Add(((h[0].X, h[0].Y), (h[3].X, h[3].Y))); pairs.Add(((h[1].X, h[1].Y), (h[2].X, h[2].Y))); }
                    else { pairs.Add(((h[0].X, h[0].Y), (h[1].X, h[1].Y))); pairs.Add(((h[2].X, h[2].Y), (h[3].X, h[3].Y))); }
                }
                foreach (var (a, b) in pairs)
                {
                    length += Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y));
                    foreach (var p in new[] { a, b })
                    {
                        var (s, th) = Canon(p.X, p.Y);
                        stray = Math.Max(stray, Math.Abs(outline.SignedDistance(s, th)) / cell);
                    }
                }
            }
        return (length, stray);
    }

    // ---- a hem across many cells is one design line --------------------------------------------------------------------

    /// <summary>The cut side's polyline(s) of an outline: the lines that run along theta below s 0.50 (the hem rows sit at
    /// s 0.38; the coverage's tops and theta sides lie above or run along s).</summary>
    private static List<IReadOnlyList<(double S, double Th)>> HemLines(CutOutline o)
        => o.Lines.Where(l => l.Average(p => p.S) < 0.50 && l.Max(p => p.Th) - l.Min(p => p.Th) > 1).ToList();

    /// <summary>The thetas (mod 360, sorted, each once) where a lower hem reaches its deepest point: the scallop's cusps.</summary>
    private static List<double> Cusps(IReadOnlyList<(double S, double Th)> hem)
    {
        var deepest = hem.Max(p => p.S);
        return hem.Where(p => p.S >= deepest - 1e-12).Select(p => ((p.Th % 360) + 360) % 360)
                  .Select(th => th > 360 - 1e-9 ? 0 : th).Distinct().OrderBy(th => th).ToList();
    }

    /// <summary>
    /// THE RUN GATE (review rv-S2.W5 finding 3; exact facts, no measured band). A shell hem across belly [-75, 75], both
    /// flanks [75, 105] and [255, 285] and the lower back [105, 255] - four cells of the region table, each at s 0.38 -
    /// is ONE design line: one closed polyline round the turn, its lobes at an even pitch from the front centre (six cusps,
    /// 60 degrees apart, at the shipped shell rung 1's six lobes per turn), and point for point the hem of one full-turn
    /// cell at the same s. With a row deep enough that the shortest cells clamp it (0.40 host radii, past belly's half
    /// span of 0.085 s), the whole run takes the one clamped depth with one notice, so no join steps. An open run (belly
    /// and both flanks, theta -105..105) lays a whole number of lobes end to end (round(6 x 210 / 360) = 4) and mirrors
    /// about the front. Mutation: the pieces never joined (each cell's piece its own run, as before the fix) splits the
    /// hem into four lines and turns this red.
    /// </summary>
    [Fact]
    public void AHemAcrossManyCellsIsOneDesignLine()
    {
        var cfg = Shipped();
        var ladders = CutLines.Ladders(cfg, out _);
        var said = new List<string>();
        var scallop = CutLines.At(ladders, "shell", 1, said)!;
        Assert.Empty(said);
        var round = LayerCoverage.Compile(["belly", "flank.*", "back.lower"], cfg, out var errors);
        Assert.Empty(errors);
        Line($"[cutline] round hem cells: {LayerCoverage.Text(round)}");
        IReadOnlyList<CoverCell> one = [new CoverCell("torso", 0.38, 0.55, 0, 360, false)];

        foreach (var (name, cut, clamps) in new[] { ("scallop rung 1", scallop, false),
                                                    ("deep scallop 0.40", new CutEdge("lower", new CutLineRow("scallop", 0.40, 6, 0.5, 2)), true) })
        {
            var split = CutLines.Compile(round, "torso", Torso, cut);
            var whole = CutLines.Compile(one, "torso", Torso, cut);
            var hems = HemLines(split);
            Line($"[cutline] {name}, four cells: {hems.Count} hem line(s), {split.Notices.Count} notice(s){(split.Notices.Count > 0 ? ": " + split.Notices[0] : "")}");
            var hem = Assert.Single(hems);
            // Closed round the turn: it starts at the front centre and ends there one turn on, at the same s.
            Assert.Equal(0, hem[0].Th, 9);
            Assert.Equal(360, hem[^1].Th, 9);
            Assert.Equal(hem[0].S, hem[^1].S, 12);
            // Point for point the one-cell hem: the region table's split leaves no trace in the outline.
            var reference = Assert.Single(HemLines(whole));
            Assert.Equal(reference.Count, hem.Count);
            var worst = 0.0;
            for (var i = 0; i < hem.Count; i++)
            {
                Assert.Equal(reference[i].Th, hem[i].Th, 9);
                worst = Math.Max(worst, Math.Abs(reference[i].S - hem[i].S));
            }
            Assert.True(worst <= 1e-12, $"{name}: the four-cell hem differs from the one-cell hem by {worst} s");
            // An even pitch from the front centre.
            var cusps = Cusps(hem);
            Line($"[cutline] {name}, four cells: cusps at {string.Join(", ", cusps.Select(c => F(c, "0.###")))}");
            Assert.Equal(Enumerable.Range(0, 6).Select(k => 60.0 * k).ToArray(), cusps.ToArray(), new Near(1e-6));
            // One depth along the run: the deepest point at every cusp is the same s (no step at a join).
            var wantS = cut.Row.Depth * Torso.Radius / Torso.Length;
            var depth = hem.Max(p => p.S) - 0.38;
            Assert.Equal(clamps ? 0.085 : wantS, depth, 9);
            if (clamps) Assert.Contains("clamped to 0.085", Assert.Single(split.Notices), StringComparison.Ordinal);
            else Assert.Empty(split.Notices);
        }

        // The open front run: four lobes of 52.5 degrees from -105 to 105, mirror-symmetric about the front.
        var front = CutLines.Compile(LayerCoverage.Compile(["belly", "flank.*"], cfg, out _), "torso", Torso, scallop);
        var fh = Assert.Single(HemLines(front));
        // The run starts at its first piece with no predecessor, the right flank's 255 (-105), and runs on through the
        // belly to 465 (105), theta continuous along the line.
        Assert.Equal(255, fh[0].Th, 9);
        Assert.Equal(465, fh[^1].Th, 9);
        var fc = Cusps(fh);
        Line($"[cutline] open front run: cusps at {string.Join(", ", fc.Select(c => F(c, "0.###")))}");
        Assert.Equal(new[] { 0.0, 52.5, 105, 255, 307.5 }, fc.ToArray(), new Near(1e-6));
        for (var i = 0; i < fh.Count; i++)
        {
            // theta and its mirror about the front centre sum to a whole number of turns.
            var sum = fh[i].Th + fh[fh.Count - 1 - i].Th;
            Assert.Equal(0, sum - 360 * Math.Round(sum / 360), 9);
            Assert.Equal(fh[i].S, fh[fh.Count - 1 - i].S, 12);
        }
    }

    /// <summary>Two doubles equal within a tolerance (for sequence asserts).</summary>
    private sealed class Near(double tol) : IEqualityComparer<double>
    {
        public bool Equals(double a, double b) => Math.Abs(a - b) <= tol;

        public int GetHashCode(double v) => 0;
    }

    // ---- the evaluator itself ----------------------------------------------------------------------------------------

    /// <summary>The evaluator on simple cases with exact answers: a straight hem's distance is the s distance times the
    /// part's length; a seam between two cells of one coverage is no edge; a notch's deepest point sits exactly at the
    /// row's depth; and membership agrees with the sign of the distance everywhere on a grid. Mutation: the distance taken
    /// from the unprofiled cells turns the notch case red.</summary>
    [Fact]
    public void TheEvaluatorMeasuresTheProfiledBoundary()
    {
        var cfg = Shipped();
        var hips = LayerCoverage.Compile(["hips"], cfg, out _);
        var plain = CutLines.Compile(hips, "torso", Torso);
        Assert.Equal(0.05 * Torso.Length, plain.SignedDistance(0.05, 33), 9);
        Assert.Equal(-0.02 * Torso.Length, plain.SignedDistance(-0.02, 200), 9);
        // hips + waist: the seam at s 0.28 is no edge, so the point at 0.28 is as far from the hem as its s says (the
        // waist's top, 0.38, is 0.10 away, nearer than the hem's 0.28: the outline's top).
        var two = CutLines.Compile(LayerCoverage.Compile(["hips", "waist"], cfg, out _), "torso", Torso);
        Assert.Contains(two.Lines, l => l.All(p => Math.Abs(p.S) < 1e-12));
        Assert.Contains(two.Lines, l => l.All(p => Math.Abs(p.S - 0.38) < 1e-12));
        Assert.DoesNotContain(two.Lines, l => l.All(p => Math.Abs(p.S - 0.28) < 1e-12));
        Assert.Equal(0.10 * Torso.Length, two.SignedDistance(0.28, 10), 9);

        var notch = new CutEdge("lower", new CutLineRow("notch", 0.20, 6, 0.5, 2));
        var cut = CutLines.Compile(hips, "torso", Torso, notch);
        var depthS = 0.20 * Torso.Radius / Torso.Length;
        // The middle of the first lobe (theta 30 on a full-turn cell starting at 0) is the notch's deepest point.
        Assert.Equal(0, cut.SignedDistance(depthS, 30), 9);
        Assert.False(cut.Inside(depthS * 0.5, 30));
        Assert.True(cut.Inside(depthS * 0.5, 0.0));
        for (var s = -0.05; s <= 0.30; s += 0.0137)
            for (var th = 0.0; th < 360; th += 7.3)
                Assert.Equal(cut.Inside(s, th), cut.SignedDistance(s, th) >= 0);
    }

    // ---- the face rules ----------------------------------------------------------------------------------------------

    /// <summary>
    /// The face rows as they stand in gear-layers.json's <c>faces</c> block (request S2.W5-1 admits the block; PROPOSAL rev
    /// 2 3.3's face table): the torso side under the arm and the arm root's inner face (armpit.X) carry the suit and mail
    /// only, mail at a fifth of its step (0.010 to 0.002); so do the inner upper arm and the inner forearm past the root
    /// (the table's "inner upper arm, inner forearm", the same inward arc 200..290 as armpit.X, on upperArm.X and
    /// forearm.X), both looking into the armpit gap; the inner thigh carries the suit only. <c>max</c> is the table's gate
    /// number, re-measured after W6's relative-bulk pass, and the mail scale is re-derived there as max over mail's step.
    /// </summary>
    internal const string FaceRows = """
        {
          "armpit": { "at": ["axilla.*", "armpit.*"], "carry": { "under": 1, "mail": 0.2 }, "max": 0.002 },
          "innerArm": { "at": ["upperArm.*@200..290", "forearm.*@200..290"], "carry": { "under": 1, "mail": 0.2 }, "max": 0.002 },
          "innerThigh": { "at": ["groin.*", "thigh.inner.*"], "carry": { "under": 1 }, "max": 0 }
        }
        """;

    /// <summary>
    /// THE FACE GATE on the toy (the heavy chest, step 1, and the light leggings, on Planoman): with the face rows applied
    /// (CoverFaces.Apply on every outfit's layers and the look's), the stack's total over the skin (StrataPlacer.TOut, the
    /// one formula) at every sample of each face is at most the row's max: 0.002 at the armpit, 0 at the inner thigh.
    /// Without the rows the same samples stand above the max (the control: the rule is what holds them), and off every
    /// face the totals are unchanged to the bit. Mutation: Cut ignoring the carry list (every stratum loses the face)
    /// leaves the mail gusset out, so the armpit's mail sample reads 0 and its expected 0.002 is red.
    /// </summary>
    [Fact]
    public void AnInwardFaceRowHoldsTheArmpitAndInnerThighTotalsOnTheToy()
    {
        var cfg = LayeredToy.Catalog().Config;
        var faces = CoverFaces.Read(JsonNode.Parse(FaceRows), cfg, out var notices);
        Assert.Empty(notices);
        Assert.Equal(new[] { "armpit", "innerArm", "innerThigh" }, faces.Select(f => f.Id).ToArray());
        var look = LayeredToy.Look(LayeredToy.Compose("heavy", 1), LayeredToy.Compose("light", 1, slot: "leggings", material: "cloth"));
        var faced = new LayeredLook(look.Outfits.Select(o => o with { Layers = CoverFaces.Apply(o.Layers, faces) }).ToList(),
                                    CoverFaces.Apply(look.Layers, faces), look.Hidden);

        double Total(LayeredLook l, string part, double s, double th) => StrataPlacer.TOut(l, part, s, th, int.MaxValue, int.MaxValue);
        foreach (var f in faces)
        {
            var before = 0.0;
            var after = 0.0;
            var n = 0;
            foreach (var c in f.Cells)
                for (var i = 0; i < 5; i++)
                    for (var j = 0; j < 5; j++)
                    {
                        var s = c.S0 + (c.S1 - c.S0) * (i + 0.5) / 5;
                        var th = c.Th0 + (c.Th1 - c.Th0) * (j + 0.5) / 5;
                        before = Math.Max(before, Total(look, c.Part, s, th));
                        after = Math.Max(after, Total(faced, c.Part, s, th));
                        n++;
                    }
            Line($"[cutline] face {f.Id}: {n} samples, total over the skin {F(before)} without the row, {F(after)} with it (max {F(f.Max)})");
            Assert.True(after <= f.Max + 1e-12, $"face {f.Id}: {after} over its max {f.Max}");
            Assert.True(before > f.Max, $"face {f.Id}: the control already holds ({before}), so the gate proves nothing");
        }
        // The mail gusset: the armpit carries mail at its face step, not nothing.
        Assert.Equal(0.002, Total(faced, "torso", 0.78, 90), 9);
        // Off every face nothing moves: the chest front, the back, the outer upper arm, the outer thigh, the shin.
        foreach (var (part, s, th) in new[] { ("torso", 0.75, 0.0), ("torso", 0.45, 180.0), ("arm.R", 0.30, 90.0), ("leg.R", 0.25, 60.0), ("leg.L", 0.65, 0.0) })
            Assert.Equal(Total(look, part, s, th), Total(faced, part, s, th));
    }

    /// <summary>A face row that names no stratum the table has, a scale over 1, or cells another face holds is one notice
    /// and left out.</summary>
    [Fact]
    public void ABrokenFaceRowIsANotice()
    {
        var cfg = LayeredToy.Catalog().Config;
        var faces = CoverFaces.Read(JsonNode.Parse("""
            {
              "a": { "at": ["axilla.*"], "carry": { "chainmail": 1 }, "max": 0.002 },
              "b": { "at": ["axilla.*"], "carry": { "mail": 2 }, "max": 0.002 },
              "c": { "at": ["axilla.*"], "carry": { "mail": 0.5 }, "max": 0.002 },
              "d": { "at": ["axilla.R"], "carry": { "under": 1 }, "max": 0 }
            }
            """), cfg, out var notices);
        Assert.Equal(new[] { "c" }, faces.Select(f => f.Id).ToArray());
        Assert.Contains(notices, n => n.Contains("faces.a: carry.chainmail: no such stratum", StringComparison.Ordinal));
        Assert.Contains(notices, n => n.Contains("faces.b: carry.mail: the scale is not in (0, 1]", StringComparison.Ordinal));
        Assert.Contains(notices, n => n.Contains("faces.d: its cells overlap face 'c'", StringComparison.Ordinal));
    }
}
