using Game1.Core.Combat;
using Game1.Core.Content;
using Game1.Core.Data;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;
using static Game1.Godot.BodyGeometry;

namespace Game1.Visual.Tests;

/// <summary>
/// Spec 9.1 BodyMesherTests. Two families:
///
/// SYNTHETIC cases mesh ANALYTIC fields - exact spheres and boxes the test defines itself, injected through the
/// mesher's geometry seam - so every expected number is a hand calculation or a closed form on those fields
/// (a sphere's surface, a box face's AO next to a wall, smin at equal distances), never the mesher's own
/// arithmetic run twice. They need no sibling task: BodyGeometry, the loader and the resolver may still be stubs.
///
/// [GATE] cases run the shipped pipeline (BodyConfig.Load, BodyResolver, BodyGeometry) on golem_stone and the
/// W1f probe fixtures; they run at the wave-1 gate. [LIB] cases need every shipped species (wave 5).
/// </summary>
public class BodyMesherTests
{
    private readonly ITestOutputHelper _out;

    public BodyMesherTests(ITestOutputHelper output) => _out = output;

    // ---- the analytic surface ------------------------------------------------------------------------------

    [Fact]
    public void SphereMeshesOntoItsSurfaceWatertightAndOutward()
    {
        var c = new Vector3(0.05f, 0.4f, 0.1f);
        var r = M.Recipe("sphere", [M.Blob("core", c, 0.3f)], unit: 1.5f);
        var a = M.Build(r, M.Config(), 0, out var rep);

        Assert.Equal(1, a.Version);
        Assert.Equal(a.Positions.Length, rep.MassVertexCount);
        Assert.True(a.Positions.Length > 500, $"only {a.Positions.Length} vertices");
        for (var v = 0; v < a.Positions.Length; v++)
        {
            var p = a.Positions[v] / 1.5f;
            // Newton on an exact SDF lands on the surface; the raw Surface Nets crossing mean is ~0.1 cell off.
            Assert.True(Math.Abs((p - c).Length() - 0.3f) < 2e-4f, $"vertex {v} is {(p - c).Length() - 0.3f} off the sphere");
            var n = a.Normals[v];
            Assert.True(Math.Abs(n.Length() - 1f) < 1e-3f, $"normal {v} has length {n.Length()}");
            Assert.True(n.Dot((p - c).Normalized()) > 0.999f, $"normal {v} is not radial");
            Assert.True(a.Colors[v].A > 0.999f, $"an isolated convex sphere occludes nothing, AO {a.Colors[v].A}");
            Assert.Equal(0, a.Bones[4 * v]);
            Assert.Equal(1f, a.Weights[4 * v]);
        }
        M.AssertClosedAndConsistent(a.IndicesCcw, a.Positions, weld: false);
        for (var t = 0; t < a.IndicesCcw.Length; t += 3)
        {
            var (p0, p1, p2) = (a.Positions[a.IndicesCcw[t]], a.Positions[a.IndicesCcw[t + 1]], a.Positions[a.IndicesCcw[t + 2]]);
            var cen = (p0 + p1 + p2) / 3f;
            Assert.True((p1 - p0).Cross(p2 - p0).Dot(cen - c * 1.5f) > 0f, $"triangle {t / 3} is not CCW-outward");
        }
        Assert.Empty(a.FlameIndicesCcw);
    }

    [Fact]
    public void PositionsAreInTilesAndScaleWithUnit()
    {
        var parts = new PartDef[] { M.Blob("core", new Vector3(0, 0.4f, 0), 0.3f) };
        var one = M.Build(M.Recipe("u1", parts, unit: 1f), M.Config(), 0, out _);
        var more = M.Build(M.Recipe("u2", parts, unit: 2.5f), M.Config(), 0, out _);
        Assert.Equal(one.IndicesCcw, more.IndicesCcw);
        Assert.Equal(one.Positions.Length, more.Positions.Length);
        for (var v = 0; v < one.Positions.Length; v++)
            Assert.True((one.Positions[v] * 2.5f - more.Positions[v]).Length() < 1e-6f, $"vertex {v} is not scaled by Unit");
        Assert.Equal(one.Rest.ApexY * 2.5f, more.Rest.ApexY, 5);
    }

    [Fact]
    public void MirroredBodyMeshesMirrorSymmetric()
    {
        // Extents chosen so the padded z-range is not a whole number of cells: a grid laid from its own min
        // would then sample +z and -z at different offsets and the surfaces would disagree by a fraction of a cell.
        var parts = new PartDef[]
        {
            M.Blob("mid", new Vector3(0, 0.35f, 0), 0.21f),
            M.Blob("side.R", new Vector3(0.1f, 0.4f, 0.233f), 0.171f, join: "mid", k: 0.05f),
            M.Blob("side.L", new Vector3(0.1f, 0.4f, -0.233f), 0.171f, join: "mid", k: 0.05f),
        };
        var r = M.Recipe("mirror", parts, vs: 1.2f);
        var a = M.Build(r, M.Config(), 0, out _);
        var tol = 1e-4f * 1.2f;
        var pts = a.Positions;
        var worst = 0f;
        foreach (var p in pts)
        {
            var m = new Vector3(p.X, p.Y, -p.Z);
            var near = float.MaxValue;
            foreach (var q in pts) near = Math.Min(near, (q - m).LengthSquared());
            worst = Math.Max(worst, MathF.Sqrt(near));
        }
        Assert.True(worst < tol, $"a vertex has no mirror twin within {tol}: worst {worst}");
    }

    // ---- the fused field (spec 3.3) ------------------------------------------------------------------------

    [Fact]
    public void FilletIsLocalToDeclaredJoinsOnly()
    {
        var a = new Vector3(-0.15f, 0.4f, 0f);
        var b = new Vector3(0.2f, 0.4f, 0f);
        var cc = new Vector3(-0.15f, 0.4f, 0.42f);
        const float k = 0.06f;
        var parts = new PartDef[]
        {
            M.Blob("a", a, 0.25f, join: "b", k: k),
            M.Blob("b", b, 0.2f),
            M.Blob("c", cc, 0.15f),                       // touches a, NOT joined to it
        };
        const float unit = 1.3f;
        var f = M.Field(M.Recipe("fillet", parts, unit: unit), M.Config());
        float Da(Vector3 p) => (p - a).Length() - 0.25f;
        float Db(Vector3 p) => (p - b).Length() - 0.2f;
        float Dc(Vector3 p) => (p - cc).Length() - 0.15f;

        // P1: further than 2k from both parts of the join, F is the plain min.
        var seed = new StableSeed("fillet-locality");
        var checkedCount = 0;
        for (var i = 0; checkedCount < 200 && i < 20000; i++)
        {
            var p = new Vector3(seed.Range(-0.5f, 0.55f), seed.Range(0.05f, 0.75f), seed.Range(-0.35f, 0.65f));
            if (Math.Abs(Da(p)) <= 2 * k || Math.Abs(Db(p)) <= 2 * k) continue;
            var expect = Math.Min(Da(p), Math.Min(Db(p), Dc(p)));
            // Within 0.1 of the nearest part that part is inside its own grown box (the margin exceeds 0.1
            // here), so no cull can change the plain min; the cull itself is CulledPartNeverBlends.
            if (expect > 0.1f) continue;
            var got = f(p * unit) / unit;
            Assert.True(Math.Abs(got - expect) < 1e-6f, $"at {p}: F {got}, plain min {expect}");
            checkedCount++;
        }
        Assert.Equal(200, checkedCount);

        // Hand: on the a-b line at x = 0.05, d_a = d_b = -0.05, so smin = -0.05 - k/4 = -0.065.
        Assert.Equal(-0.065f, f(new Vector3(0.05f, 0.4f, 0f) * unit) / unit, 4);

        // Hand: between a and c (no join) at z = 0.26, d_a = d_c = 0.01; an undeclared pair must not blend.
        Assert.Equal(0.01f, f(new Vector3(-0.15f, 0.4f, 0.26f) * unit) / unit, 4);
    }

    [Fact]
    public void CulledPartNeverBlends()
    {
        // Two far spheres pin the classification extent at 6.2, so cell0 = 6.2 / 40 and the cull margin
        // g = 3·cell + 1.5·kmax is known before the geometry is placed (spec 3.1, 3.3).
        const float k = 0.05f;
        var cfg = M.Config();
        var cell = 6.2f / cfg.Mesher.GridLod[0];
        var g = 3f * cell + 1.5f * k;
        var db = g + 0.01f;                              // p sits just outside b's grown box
        var p = new Vector3(0f, 0f, 0.1f + db);
        var u = new Vector3(1, 1, 1).Normalized();
        var ca = p - u * (1f + db);                      // a (radius 1) reaches p along its diagonal: d_a == d_b,
        var parts = new PartDef[]                        // and p is inside a's (ungrown) box, so a is unculled
        {
            M.Blob("a", ca, 1f),
            // Fuse mass: at r 0.1 < 2 cells of cell0 the part would otherwise be demoted to DETAIL, leave the
            // field altogether, and make the case pass whether or not culling works.
            M.Blob("b", Vector3.Zero, 0.1f, join: "a", k: k, fuse: Fuse.Mass),
            M.Blob("far0", new Vector3(-3f, 0f, 0f), 0.1f),
            M.Blob("far1", new Vector3(3f, 0f, 0f), 0.1f),
        };
        var f = M.Field(M.Recipe("cull", parts), cfg);
        M.Build(M.Recipe("cull", parts), cfg, 0, out var rep);
        Assert.Contains("b", rep.MassPartIds);
        Assert.Contains((0, 1), rep.Joins);
        // Without the cull the join would give db - k/4.
        Assert.Equal(db, f(p), 4);
        Assert.True(Math.Abs(f(p) - (db - k / 4f)) > 0.01f);
    }

    [Fact]
    public void SubtractCarvesWithTheSmoothMax()
    {
        var parts = new PartDef[]
        {
            M.Box("block", new Vector3(0, 0.3f, 0), new Vector3(0.3f, 0.2f, 0.25f)),
            M.Blob("hole", new Vector3(0, 0.5f, 0), 0.1f, op: PartOp.Subtract, join: "block", k: 0.02f),
        };
        var r = M.Recipe("carve", parts);
        var f = M.Field(r, M.Config());
        // Hand, spec 3.3 smax_k: at the carve centre F_box = 0 and -d_s = 0.1 (|a-b| > k): 0.1.
        Assert.Equal(0.1f, f(new Vector3(0, 0.5f, 0)), 5);
        // On the top face 0.095 from the axis (inside the carve's rim): a = F_box = 0, b = -d_s = 0.005,
        // h = k - 0.005 = 0.015: 0.005 + 0.015²/(4·0.02) = 0.0078125.
        Assert.Equal(0.0078125f, f(new Vector3(0.095f, 0.5f, 0)), 5);
        // Far from the carve the box is untouched: F_box at (0.2, 0.3, 0) is -0.1.
        Assert.Equal(-0.1f, f(new Vector3(0.2f, 0.3f, 0)), 5);

        var a = M.Build(r, M.Config(), 0, out _);
        var dent = a.Positions.Where(q => Math.Abs(q.X) < 0.03f && Math.Abs(q.Z) < 0.03f).Min(q => q.Y);
        Assert.True(dent < 0.42f, $"no surface at the bottom of the carve (lowest top vertex at y {dent})");
        Assert.Equal(2, M.Build(r, M.Config(), 0, out var rep).Stats.MassParts);
        Assert.Contains("hole", rep.MassPartIds);
    }

    // ---- AO and seam hiding (spec 3.5, 3.7) ------------------------------------------------------------------

    [Fact]
    public void AoMatchesTheSpecFormulaBesideAWall()
    {
        // A floor slab with a wall standing on it (no join: the union has a hard 90° crease). A floor vertex at
        // horizontal distance w from the wall, normal +Y, sees U(p + n·h) = min(h, w): the floor is h below the
        // tap and the wall's face is w beside it. So occ = Σ max(0, h_k - w)·decay^(k-1), by hand.
        var parts = new PartDef[]
        {
            M.Box("floor", new Vector3(0, 0.1f, 0), new Vector3(0.6f, 0.1f, 0.6f)),
            M.Box("wall", new Vector3(0.38f, 0.475f, 0), new Vector3(0.08f, 0.325f, 0.6f)),   // thick enough to stay MASS
        };
        var cfg = M.Config();
        var a = M.Build(M.Recipe("wall", parts), cfg, 0, out var rep);
        var ao = cfg.Mesher.Ao;
        var matched = 0;
        var occluded = 0;
        for (var v = 0; v < rep.MassVertexCount; v++)
        {
            var p = a.Positions[v];
            var n = a.Normals[v];
            var w = 0.3f - p.X;
            if (n.Y < 0.99999f || Math.Abs(p.Y - 0.2f) > 1e-4f || Math.Abs(p.Z) > 0.35f || p.X < -0.35f || w < 2f * rep.Cell) continue;
            var occ = 0.0;
            for (var kk = 1; kk <= 5; kk++)
            {
                var h = 0.012 + 0.11 * kk / 5.0;
                occ += Math.Max(0.0, h - w) * Math.Pow(0.8, kk - 1);
            }
            var expect = (float)Math.Clamp(1.0 - 2.2 * occ, 0.0, 1.0);
            Assert.True(Math.Abs(a.Colors[v].A - expect) < 2e-3f, $"floor vertex at x {p.X}: AO {a.Colors[v].A}, spec formula {expect}");
            matched++;
            if (expect < 0.95f) occluded++;
        }
        Assert.True(matched >= 20, $"only {matched} floor vertices qualified");
        Assert.True(occluded >= 3, $"only {occluded} qualifying vertices were occluded; the case would not test AO");
        Assert.Equal(5, ao.Taps);
    }

    [Fact]
    public void SeamIsDarkerThanTheOpenSurface()
    {
        // Spec 9.1's seam-AO criterion on a synthetic crease: two spheres meeting at a sharp angle with a small
        // fillet. Junction vertices (|d1 - d2| < 1 cell on the declared join) mean AO <= 0.85; outward-facing
        // vertices more than 4 cells from the other part mean >= 0.93.
        var ca = new Vector3(-0.25f, 0.4f, 0f);
        var cb = new Vector3(0.25f, 0.4f, 0f);
        var parts = new PartDef[] { M.Blob("a", ca, 0.3f, join: "b", k: 0.03f), M.Blob("b", cb, 0.3f) };
        var a = M.Build(M.Recipe("seam", parts), M.Config(), 0, out var rep);
        var (junction, open) = M.SeamAo(a, rep);
        _out.WriteLine($"junction mean {junction.Mean:F3} (n {junction.N}), open mean {open.Mean:F3} (n {open.N})");
        Assert.True(junction.N > 10 && open.N > 100);
        Assert.True(junction.Mean <= 0.85f, $"junction AO {junction.Mean}");
        Assert.True(open.Mean >= 0.93f, $"open AO {open.Mean}");
    }

    [Fact]
    public void AoTapThatNoPartReachesIsOpenAirAndKeepsTheDecay()
    {
        // Spec 3.7, AD-97 (the owner's variant A). These taps reach h0 + hSpan = 0.32, the shipped reach, past the AO
        // cull margin m: each part is read only within its bounds + m. A floor slab under a roof slab, 0.5 apart and
        // both 1.2 wide. A floor-top vertex (normal +Y) casts tap k to y = 0.2 + h_k; it reaches the floor while
        // y <= 0.2 + m and the roof once y >= 0.7 - m, and in between it reaches NO part. Such a tap is open air
        // (U = h, term 0), and the decay still advances past it, so the last tap, which reaches the roof again, keeps
        // its own weight decay^4. By hand: taps 1-2 read the floor at exactly h (term 0), taps 3-4 reach nothing
        // (term 0) and tap 5 reads the roof's underside 0.18 above it, so occ = (0.32 - 0.18)·0.8^4. The roof's
        // underside sees the same, mirrored. Read raw, the two culled taps' sentinel swamped the sum (AO 1, the
        // slime_green noon patch); a loop that skipped an open-air tap's decay would weigh tap 5 by 0.8^2 (AO 0.80).
        var parts = new PartDef[]
        {
            M.Box("floor", new Vector3(0, 0.1f, 0), new Vector3(0.6f, 0.1f, 0.6f)),
            M.Box("roof", new Vector3(0, 0.78f, 0), new Vector3(0.6f, 0.08f, 0.6f)),     // thick enough to stay MASS
        };
        var cfg = M.Config();
        cfg.Mesher.Ao = new BodyConfig.AoParams { Taps = 5, H0 = 0.06f, HSpan = 0.26f, Decay = 0.8f, Gain = 2.2f, Strength = 0.85f };
        var a = M.Build(M.Recipe("roof", parts), cfg, 0, out var rep);
        Assert.Equal(new[] { "floor", "roof" }, rep.MassPartIds.OrderBy(s => s, StringComparer.Ordinal));
        var m = BodyMesher.AoCullMargin;
        // No join, so the blend margin is 3 cells, under m: the AO field reads every part within its bounds + m.
        Assert.True(3f * rep.Cell < m, $"the blend margin {3f * rep.Cell} would set the AO margin here, not {m}");

        var occ = 0.0;
        var open = 0;
        var reachedAfterOpen = false;
        for (var k = 1; k <= 5; k++)
        {
            var h = 0.06 + 0.26 * k / 5.0;
            var y = 0.2 + h;
            bool floor = y <= 0.2 + m, roof = y >= 0.7 - m;
            if (!floor && !roof) { open++; continue; }
            reachedAfterOpen |= open > 0;
            var u = Math.Min(floor ? h : double.MaxValue, roof ? 0.7 - y : double.MaxValue);
            occ += (h - u) * Math.Pow(0.8, k - 1);
        }
        Assert.Equal(2, open);                                                 // the case has open-air taps...
        Assert.True(reachedAfterOpen, "no tap reaches a part after the open-air ones; the decay would go untested");
        var expect = (float)Math.Clamp(1.0 - 2.2 * occ, 0.0, 1.0);
        Assert.True(expect < 0.9f, $"hand AO {expect}: too little occlusion for the case to tell open air from a swamped sum");

        var matched = 0;
        for (var v = 0; v < rep.MassVertexCount; v++)
        {
            var p = a.Positions[v];
            var n = a.Normals[v];
            var floorTop = n.Y > 0.99999f && Math.Abs(p.Y - 0.2f) < 1e-4f;
            var roofUnder = n.Y < -0.99999f && Math.Abs(p.Y - 0.7f) < 1e-4f;
            if (!(floorTop || roofUnder) || Math.Abs(p.X) > 0.5f || Math.Abs(p.Z) > 0.5f) continue;
            Assert.True(Math.Abs(a.Colors[v].A - expect) < 2e-3f,
                        $"{(floorTop ? "floor-top" : "roof-underside")} vertex at ({p.X}, {p.Z}): AO {a.Colors[v].A}, by hand {expect}");
            matched++;
        }
        Assert.True(matched >= 40, $"only {matched} vertices qualified");
    }

    [Fact]
    public void AoIsContinuousAcrossTheMarginOfTheLastPartATapReaches()
    {
        // Spec 3.7, AD-97: a tap just inside and just outside the cull margin of the last part that reaches it must
        // add the same. Open air is U = h because that is exactly what a convex part reads from just inside its
        // margin: its own surface, at h. The case needs that part to be the vertex's own and something else to
        // occlude an earlier tap, so: a floor slab, a small DETAIL ball resting on it (DETAIL is culled for AO at
        // AoCullMargin) and a far subtract that carves nothing but carries k 0.2, so the MASS AO margin widens to the
        // blend margin M = 3·cell + 1.5·kmax (spec 3.3), past AoCullMargin. Two taps: tap 1 (h 0.2) reads the ball
        // beside the vertex; tap 2 sits a hair inside M in one config and a hair outside it in the other, tap 1
        // unchanged. Inside, tap 2 reads its own floor at exactly h (term 0); outside, it reaches no part and is open
        // air (term 0). So both configs bake the same AO, and that AO is the ball's occlusion alone, by hand. Read
        // raw, the outside config baked AO 1 wherever the ball occluded.
        var ball = new Vector3(0, 0.24f, 0);
        const float br = 0.06f, kSub = 0.2f, h1 = 0.2f, hair = 0.005f;
        var r = M.Recipe("margin",
        [
            M.Box("floor", new Vector3(0, 0.1f, 0), new Vector3(0.6f, 0.1f, 0.6f)),
            M.Blob("ball", ball, br, fuse: Fuse.Detail),
            M.Blob("far", new Vector3(0, -0.5f, 0), 0.05f, op: PartOp.Subtract, join: "floor", k: kSub),
        ]);
        M.Build(r, M.Config(), 0, out var probe);
        var bigM = 3f * probe.Cell + 1.5f * kSub;
        Assert.True(bigM > BodyMesher.AoCullMargin + 0.1f, $"blend margin {bigM}: the floor would not outlast the ball's margin");

        BodyArrays Run(float h2, out BodyMesher.MeshReport rep)
        {
            // h_k = h0 + hSpan·k/2: tap 1 stays at h1 while tap 2 moves to h2.
            var c = M.Config();
            c.Mesher.Ao = new BodyConfig.AoParams { Taps = 2, H0 = 2f * h1 - h2, HSpan = 2f * (h2 - h1), Decay = 0.8f, Gain = 2.2f, Strength = 0.85f };
            return M.Build(r, c, 0, out rep);
        }
        var inside = Run(bigM - hair, out var rep);
        var outside = Run(bigM + hair, out _);
        Assert.Equal(inside.Positions, outside.Positions);

        var ballReach = br + BodyMesher.AoCullMargin;                          // the ball's grown box, about its centre
        var matched = 0;
        var occluded = 0;
        for (var v = 0; v < rep.MassVertexCount; v++)
        {
            var p = inside.Positions[v];
            var s = new Vector2(p.X - ball.X, p.Z - ball.Z).Length();
            if (inside.Normals[v].Y < 0.99999f || Math.Abs(p.Y - 0.2f) > 1e-4f || s < br + 2f * rep.Cell || s > 0.25f) continue;
            var q1 = p + Vector3.Up * h1;
            Assert.True(Math.Abs(q1.X - ball.X) <= ballReach && Math.Abs(q1.Z - ball.Z) <= ballReach && q1.Y - ball.Y <= ballReach);
            var expect = (float)Math.Clamp(1.0 - 2.2 * (h1 - Math.Min(h1, (q1 - ball).Length() - br)), 0.0, 1.0);
            Assert.True(Math.Abs(inside.Colors[v].A - expect) < 2e-3f, $"vertex {s} from the ball: AO {inside.Colors[v].A}, by hand {expect}");
            Assert.True(Math.Abs(outside.Colors[v].A - inside.Colors[v].A) < 1e-4f,
                        $"vertex {s} from the ball: AO {inside.Colors[v].A} with tap 2 just inside the floor's margin, " +
                        $"{outside.Colors[v].A} just outside it");
            matched++;
            if (expect < 0.95f) occluded++;
        }
        Assert.True(matched >= 20, $"only {matched} vertices qualified");
        Assert.True(occluded >= 10, $"only {occluded} qualifying vertices were occluded; the case would not test the margin");
    }

    // ---- paint (spec 3.7) --------------------------------------------------------------------------------------

    [Fact]
    public void SetRegionUsesTheLocalSoftWidth()
    {
        var c = new Vector3(0, 0.4f, 0);
        var rule = M.Set("light", ly: (0.5f, 1f));
        var a = M.Build(M.Recipe("set", [M.Blob("core", c, 0.3f, regions: [rule])]), M.Config(), 0, out _);
        var body = M.Palette["body"].Srgb; var light = M.Palette["light"].Srgb;
        var edge = 0;
        for (var v = 0; v < a.Positions.Length; v++)
        {
            var ly = (a.Positions[v].Y - 0.4f) / 0.3f;
            // Spec 3.7: smoothstep(lo - soft, lo + soft, x)·(1 - smoothstep(hi - soft, hi + soft, x)), soft 0.06
            // for local coordinates.
            var w = Hermite(0.44f, 0.56f, ly) * (1f - Hermite(0.94f, 1.06f, ly));
            var expect = body.Lerp(light, w);
            Assert.True(Math.Abs(a.Colors[v].R - expect.R) < 1e-4f, $"ly {ly}: R {a.Colors[v].R}, expected {expect.R}");
            if (ly > 0.44f && ly < 0.56f) edge++;
        }
        Assert.True(edge > 10, "no vertex fell in the soft band");
    }

    [Fact]
    public void GradientCarriesTheWholeRampInOneRule()
    {
        var rule = new RegionRule(RegionKind.Gradient, "", M.When(axis: "y"), 0f, new[] { (0.25f, "dark"), (0.55f, "light") }, 0, 0.5f, 0f, 0f);
        var a = M.Build(M.Recipe("grad", [M.Blob("core", new Vector3(0, 0.4f, 0), 0.3f, regions: [rule])]), M.Config(), 0, out _);
        var dark = M.Palette["dark"].Srgb; var light = M.Palette["light"].Srgb;
        foreach (var (p, col) in a.Positions.Zip(a.Colors))
        {
            var expect = p.Y <= 0.25f ? dark : p.Y >= 0.55f ? light : dark.Lerp(light, Hermite(0.25f, 0.55f, p.Y));
            Assert.True(Math.Abs(col.G - expect.G) < 1e-4f, $"y {p.Y}: G {col.G}, expected {expect.G}");
        }
    }

    [Fact]
    public void BandPaintsTheFirstDutyOfEachPeriod()
    {
        // ly over [-1, 1] in 4 periods of 0.5; duty 0.5 paints [0, 0.25] of each period (from -1). Soft is the
        // local 0.06, so ly in [0.06, 0.19] is pure band and ly in [0.31, 0.44] is pure base.
        var rule = new RegionRule(RegionKind.Band, "dark", M.When(axis: "ly", range: (-1f, 1f)), 0f, null, 4, 0.5f, 0f, 0f);
        var a = M.Build(M.Recipe("band", [M.Blob("core", new Vector3(0, 0.4f, 0), 0.3f, regions: [rule])]), M.Config(), 0, out _);
        int painted = 0, bare = 0;
        foreach (var (p, col) in a.Positions.Zip(a.Colors))
        {
            var ly = (p.Y - 0.4f) / 0.3f;
            var ph = ly + 1f;
            var inPeriod = ph - 0.5f * MathF.Floor(ph / 0.5f);
            if (inPeriod > 0.06f && inPeriod < 0.19f) { Assert.Equal(M.Palette["dark"].Srgb.R, col.R, 5); painted++; }
            if (inPeriod > 0.31f && inPeriod < 0.44f) { Assert.Equal(M.Palette["body"].Srgb.R, col.R, 5); bare++; }
        }
        Assert.True(painted > 20 && bare > 20, $"painted {painted}, bare {bare}");
    }

    [Fact]
    public void SoftRegionEdgesHaveNoColourJumps()
    {
        var rule = M.Set("dark", ly: (0.0f, 1f));
        var a = M.Build(M.Recipe("soft", [M.Blob("core", new Vector3(0, 0.4f, 0), 0.3f, swatch: "light", regions: [rule])]),
                        M.Config(), 0, out var rep);
        var worst = 0f;
        for (var t = 0; t < a.IndicesCcw.Length; t += 3)
            for (var e = 0; e < 3; e++)
            {
                int i = a.IndicesCcw[t + e], j = a.IndicesCcw[t + (e + 1) % 3];
                if ((a.Positions[i] - a.Positions[j]).Length() >= rep.Cell) continue;
                worst = Math.Max(worst, Math.Abs(a.Colors[i].R - a.Colors[j].R));
            }
        Assert.True(worst <= 0.5f, $"a colour jump of {worst} between neighbours closer than a cell");
        Assert.True(worst > 0.01f, "the rule painted nothing, so the case tested nothing");
    }

    [Fact]
    public void CrackIsSeededByTheRecipeHash()
    {
        var rule = new RegionRule(RegionKind.Crack, "dark", M.When(), 0f, null, 0, 0.5f, 9f, 0.05f);
        var parts = new PartDef[] { M.Blob("core", new Vector3(0, 0.4f, 0), 0.3f, swatch: "light", regions: [rule]) };
        var a1 = M.Build(M.Recipe("crack", parts, hash: 111), M.Config(), 0, out _);
        var a2 = M.Build(M.Recipe("crack", parts, hash: 111), M.Config(), 0, out _);
        var b = M.Build(M.Recipe("crack", parts, hash: 987654321), M.Config(), 0, out _);
        Assert.Equal(a1.Colors, a2.Colors);
        Assert.Contains(a1.Colors, c => c.R < 0.2f);                       // a crack line reaches full dark
        Assert.Contains(a1.Colors, c => c.R > 0.9f);                       // and most of the stone is untouched
        Assert.NotEqual(a1.Colors, b.Colors);
    }

    [Fact]
    public void RimFollowsTheDominantCoveringSwatch()
    {
        var cfg = M.Config();
        float Rim(PartDef[] parts, float rim = float.NaN, float glow = 0f)
            => M.Build(M.Recipe("rim", parts, rim: rim, tierGlow: glow), cfg, 0, out _).Rest.Rim;
        var c = new Vector3(0, 0.4f, 0);
        Assert.Equal(0.5f, Rim([M.Blob("core", c, 0.3f, swatch: "dark")]));             // luma < darkLuma: rimDark
        Assert.Equal(0.3f, Rim([M.Blob("core", c, 0.3f, swatch: "light")]));            // else rimBase
        Assert.Equal(0.7f, Rim([M.Blob("core", c, 0.3f, swatch: "dark")], rim: 0.7f));  // a row's rim stands
        Assert.Equal(0.65f, Rim([M.Blob("core", c, 0.3f, swatch: "light")], glow: 0.35f), 5);
        Assert.Equal(1f, Rim([M.Blob("core", c, 0.3f, swatch: "dark")], glow: 0.9f));   // clamped to [0, 1]
        Assert.Equal(0.5f, Rim([M.Blob("big", c, 0.3f, swatch: "dark"), M.Blob("small", new Vector3(0.8f, 0.4f, 0), 0.12f, swatch: "light")]));
        Assert.Equal(0.3f, Rim([M.Blob("big", c, 0.3f, swatch: "light"), M.Blob("small", new Vector3(0.8f, 0.4f, 0), 0.12f, swatch: "dark")]));
        // The covering swatch, not the part swatch: a light part painted dark over most of it is dark.
        Assert.Equal(0.5f, Rim([M.Blob("core", c, 0.3f, swatch: "light", regions: [M.Set("dark", ly: (-1.5f, 0.6f))])]));
    }

    // ---- skin (spec 3.8) -----------------------------------------------------------------------------------

    [Fact]
    public void LoftSplitMatchesHandValues()
    {
        ReadOnlySpan<float> two = [0f, 0.5f];
        Assert.Equal((0, 0, 0f), BodyMesher.LoftSplit(0.3f, two, 0.08f));
        var (l, u, w) = BodyMesher.LoftSplit(0.45f, two, 0.08f);
        Assert.Equal((0, 1), (l, u)); Assert.Equal(0.092285f, w, 4);    // t = 0.1875: 3t² - 2t³
        Assert.Equal(0.5f, BodyMesher.LoftSplit(0.5f, two, 0.08f).WUpper, 5);
        Assert.Equal(0.907715f, BodyMesher.LoftSplit(0.55f, two, 0.08f).WUpper, 4);
        Assert.Equal((1, 1, 0f), BodyMesher.LoftSplit(0.9f, two, 0.08f));   // past the last joint: all on it
        ReadOnlySpan<float> three = [0f, 0.3f, 0.6f];
        var s61 = BodyMesher.LoftSplit(0.61f, three, 0.08f);
        Assert.Equal((1, 2), (s61.Lower, s61.Upper)); Assert.Equal(0.593262f, s61.WUpper, 4);   // t = 0.5625
        ReadOnlySpan<float> close = [0f, 0.1f, 0.12f];
        var tie = BodyMesher.LoftSplit(0.11f, close, 0.08f);
        Assert.Equal((1, 2), (tie.Lower, tie.Upper)); Assert.Equal(0.406738f, tie.WUpper, 4);  // t = 0.4375
    }

    [Fact]
    public void RigidAndBoneFollowingPartsSkinToTheirJoints()
    {
        var spine = M.Bone("spine", [new Vector3(0, 0.2f, 0), new Vector3(0, 0.5f, 0), new Vector3(0, 0.8f, 0)], [0, 1, 2]);
        var tail = M.Bone("tail", [new Vector3(-0.2f, 0.4f, 0), new Vector3(-0.6f, 0.4f, 0)], [0, 1], parent: "spine");
        // Joint order (BodyRules.JointOrder): root, spine.0, spine.1, spine.2, tail.0, tail.1.
        var parts = new PartDef[]
        {
            M.Blob("head", new Vector3(0, 0.8f, 0), 0.15f, rides: "spine.2"),
            M.Capsule("tail", new Vector3(-0.2f, 0.4f, 0), new Vector3(-0.6f, 0.4f, 0), 0.06f, bone: "tail", rides: null),
        };
        var baker = M.Baker(jointS: new() { [("tail", 0)] = 0f, [("tail", 1)] = 0.5f });
        var a = M.Build(M.Recipe("skin", parts, bones: [spine, tail]), M.Config(), 0, out var rep, baker);
        Assert.Equal(new[] { "root", "spine.0", "spine.1", "spine.2", "tail.0", "tail.1" }, BodyRules.JointOrder(M.Recipe("skin", parts, bones: [spine, tail])));
        var sawBlend = false;
        var sawHead = false;
        for (var v = 0; v < a.Positions.Length; v++)
        {
            var o = 4 * v;
            var sum = a.Weights[o] + a.Weights[o + 1] + a.Weights[o + 2] + a.Weights[o + 3];
            Assert.True(Math.Abs(sum - 1f) < 1e-5f);
            if (rep.VertexPart[v] == 0)
            {
                Assert.Equal(3, a.Bones[o]); Assert.Equal(1f, a.Weights[o]);    // rigid on spine.2
                sawHead = true;
            }
            if (rep.VertexPart[v] == 1)
            {
                // The test's capsule reports BoneS as its own axis fraction; joints sit at s 0 and 0.5.
                var s = Math.Clamp((-0.2f - a.Positions[v].X) / 0.4f, 0f, 1f);
                var wUp = s < 0.42f ? 0f : s > 0.58f ? 1f : Hermite(0.42f, 0.58f, s);
                var got = M.WeightOn(a, v, 5);
                Assert.True(Math.Abs(got - wUp) < 1e-4f, $"tail vertex at s {s}: weight on tail.1 {got}, expected {wUp}");
                if (wUp is > 0.05f and < 0.95f) sawBlend = true;
            }
        }
        Assert.True(sawBlend, "no tail vertex fell in the joint band");
        Assert.True(sawHead);
    }

    [Fact]
    public void FilletBlendAddsTheNeighboursSkinAndLerpsItsColour()
    {
        var bone = M.Bone("b", [new Vector3(-0.3f, 0.4f, 0), new Vector3(0.3f, 0.4f, 0)], [0, 1]);
        var ca = new Vector3(-0.2f, 0.4f, 0); var cb = new Vector3(0.2f, 0.4f, 0);
        const float k = 0.05f;
        var parts = new PartDef[]
        {
            M.Blob("a", ca, 0.25f, swatch: "dark", rides: "b.0", join: "b", k: k),
            M.Blob("b", cb, 0.25f, swatch: "light", rides: "b.1"),
        };
        var a = M.Build(M.Recipe("blend", parts, bones: [bone]), M.Config(), 0, out var rep);
        var seen = 0;
        var rigidOnly = 0;
        for (var v = 0; v < a.Positions.Length; v++)
        {
            var p = a.Positions[v];
            var da = (p - ca).Length() - 0.25f; var db = (p - cb).Length() - 0.25f;
            var w = 0.5f * Math.Clamp(1f - Math.Abs(da - db) / k, 0f, 1f);
            // Past the join's k the blend weight is 0 (spec 3.7), so a rigid part keeps one influence (spec 9.1).
            if (Math.Abs(da - db) > 1.01f * k) { Assert.Equal(1f, a.Weights[4 * v]); rigidOnly++; }
            if (w <= 0.01f) continue;
            // Spec 3.8: the neighbour's weights are ADDED by w, then normalised: second = w / (1 + w).
            var domIsA = da <= db;
            var second = M.WeightOn(a, v, domIsA ? 2 : 1);
            Assert.True(Math.Abs(second - w / (1f + w)) < 2e-3f, $"seam vertex: neighbour weight {second}, expected {w / (1f + w)}");
            // Spec 3.7: colour lerps toward the second part by w.
            var from = M.Palette[domIsA ? "dark" : "light"].Srgb; var to = M.Palette[domIsA ? "light" : "dark"].Srgb;
            Assert.True(Math.Abs(a.Colors[v].R - from.Lerp(to, w).R) < 5e-3f);
            seen++;
        }
        Assert.True(seen > 10, $"only {seen} seam vertices");
        Assert.True(rigidOnly > 100, $"only {rigidOnly} vertices away from the seam");
    }

    [Fact]
    public void WeightsAreNormalisedTopFourWithValidIndices()
    {
        var a = M.Build(M.Busy(), M.Config(), 0, out _);
        var joints = BodyRules.JointOrder(M.Busy()).Count;
        for (var v = 0; v < a.Positions.Length; v++)
        {
            var o = 4 * v;
            var sum = 0f; var nonzero = 0;
            for (var i = 0; i < 4; i++)
            {
                Assert.InRange(a.Bones[o + i], 0, joints - 1);
                Assert.True(a.Weights[o + i] >= 0f);
                sum += a.Weights[o + i];
                if (a.Weights[o + i] > 0f) nonzero++;
            }
            Assert.True(Math.Abs(sum - 1f) < 1e-5f, $"vertex {v} weights sum to {sum}");
            Assert.InRange(nonzero, 1, 4);
        }
    }

    // ---- classification, DETAIL, LOD (spec 3.1, 3.5) --------------------------------------------------------

    [Fact]
    public void ClassificationIsFrozenAcrossLods()
    {
        var parts = new PartDef[]
        {
            M.Blob("core", new Vector3(0, 0.4f, 0), 0.3f),
            M.Facet("gem", new Vector3(0.28f, 0.45f, 0), 0.05f),
            M.Blob("thin", new Vector3(0, 0.71f, 0), 0.015f),                   // < 2 cells of cell0 (~0.63/40)
            M.Blob("thinmass", new Vector3(0, 0.4f, 0.3f), 0.02f, fuse: Fuse.Mass),
            M.Blob("aura", new Vector3(-0.2f, 0.7f, 0), 0.1f, swatch: "fire", fuse: Fuse.Mass),
        };
        var r = M.Recipe("classes", parts);
        var cfg = M.Config();
        var a0 = M.Build(r, cfg, 0, out var r0);
        M.Build(r, cfg, 1, out var r1);
        M.Build(r, cfg, 2, out var r2);
        Assert.Equal(new[] { "core", "thinmass" }, r0.MassPartIds);
        Assert.Equal(r0.MassPartIds, r1.MassPartIds);                         // P4
        Assert.Equal(r0.MassPartIds, r2.MassPartIds);
        Assert.Equal(new[] { "gem", "thin" }, r0.DetailPartIds);
        Assert.Equal(new[] { "aura" }, r0.FlamePartIds);
        Assert.Contains(a0.Stats.Notices, n => n.Contains("'thin'") && n.Contains("demoted"));
        Assert.Contains(a0.Stats.Notices, n => n.Contains("'aura'") && n.Contains("Flame"));
        Assert.Equal((2, 2, 1), (a0.Stats.MassParts, a0.Stats.DetailParts, a0.Stats.FlameParts));
        Assert.DoesNotContain("thin", r2.DetailPartIds);                       // r 0.015 < lod2DropRadiusRef 0.02 × refDim
        Assert.Contains("gem", r2.DetailPartIds);                              // r 0.05 is kept
        Assert.Contains("thin", r1.DetailPartIds);
    }

    [Fact]
    public void Lod1ThinsClumpsAndLod2DropsSmallDetail()
    {
        var core = M.Blob("core", new Vector3(0, 0.4f, 0), 0.3f);
        var parts = new List<PartDef> { core };
        for (var i = 0; i < 5; i++)
            parts.Add(M.Blob($"tuft{i}", new Vector3(-0.2f + 0.1f * i, 0.72f, 0), 0.03f, fuse: Fuse.Detail, group: "tuft"));
        for (var i = 0; i < 4; i++)
            parts.Add(M.Blob($"ring{i}", new Vector3(0.31f, 0.3f + 0.05f * i, 0), 0.01f, fuse: Fuse.Detail, group: "ring", keepLod2: i == 3));
        var gens = new Dictionary<string, BodyGenKind>(StringComparer.Ordinal) { ["tuft"] = BodyGenKind.Clump, ["ring"] = BodyGenKind.Radial };
        var r = M.Recipe("lods", parts.ToArray(), gens: gens);
        var cfg = M.Config();
        M.Build(r, cfg, 0, out var l0); M.Build(r, cfg, 1, out var l1); M.Build(r, cfg, 2, out var l2);
        string[] Tufts(BodyMesher.MeshReport rep) => rep.DetailPartIds.Where(d => d.StartsWith("tuft")).ToArray();
        string[] Rings(BodyMesher.MeshReport rep) => rep.DetailPartIds.Where(d => d.StartsWith("ring")).ToArray();
        Assert.Equal(new[] { "tuft0", "tuft1", "tuft2", "tuft3", "tuft4" }, Tufts(l0));
        Assert.Equal(new[] { "tuft0", "tuft2", "tuft4" }, Tufts(l1));          // every second tuft, golden order
        Assert.Equal(new[] { "ring0", "ring1", "ring2", "ring3" }, Rings(l1));  // a radial ring is not a clump
        Assert.Equal(new[] { "tuft0", "tuft2", "tuft4" }, Tufts(l2));
        Assert.Equal(new[] { "ring3" }, Rings(l2));                            // r 0.01 < 0.02·refDim, unless lod2
    }

    [Fact]
    public void InteriorCullDropsBuriedDetail()
    {
        var c = new Vector3(0, 0.4f, 0);
        var parts = new PartDef[]
        {
            M.Blob("core", c, 0.3f),
            M.Blob("buried", c, 0.1f, fuse: Fuse.Detail),
            M.Blob("half", new Vector3(0, 0.7f, 0), 0.08f, fuse: Fuse.Detail),
        };
        var cfg = M.Config();
        var a = M.Build(M.Recipe("cull", parts), cfg, 0, out var rep);
        Assert.DoesNotContain(1, rep.VertexPart);
        Assert.Contains(2, rep.VertexPart);
        for (var t = 0; t < a.IndicesCcw.Length; t += 3)
        {
            if (rep.VertexPart[a.IndicesCcw[t]] != 2) continue;
            var deepest = Enumerable.Range(0, 3).Max(e => (a.Positions[a.IndicesCcw[t + e]] - c).Length() - 0.3f);
            Assert.True(deepest >= -cfg.Mesher.CullInsideMass, "a kept detail triangle lies wholly inside the mass");
        }
        Assert.Contains(a.IndicesCcw.Chunk(3), tri => tri.All(i => rep.VertexPart[i] == 2) &&
                                                      tri.Any(i => (a.Positions[i] - c).Length() - 0.3f < -cfg.Mesher.CullInsideMass));
    }

    [Fact]
    public void DetailIsDrawnAsEmittedLessTheCull()
    {
        // The analytic emitters are closed and outward by construction, so this pins the mesher's half: every
        // DETAIL triangle it draws is one its part emitted, with the same winding, at every LOD (the interior
        // cull of 'half' drops some; none may be reversed, moved or invented).
        var c = new Vector3(0, 0.4f, 0);
        var parts = new PartDef[]
        {
            M.Blob("core", c, 0.3f),
            M.Blob("half", new Vector3(0, 0.7f, 0), 0.08f, fuse: Fuse.Detail),
            M.Capsule("horn", new Vector3(0.1f, 0.62f, 0), new Vector3(0.3f, 0.85f, 0), 0.03f, fuse: Fuse.Detail),
            M.Blob("aura", new Vector3(-0.2f, 0.72f, 0), 0.08f, swatch: "fire", fuse: Fuse.Detail),
        };
        var r = M.Recipe("drawn", parts, unit: 1.7f);
        var cfg = M.Config();
        for (var lod = 0; lod <= 2; lod++)
        {
            var a = M.Build(r, cfg, lod, out var rep);
            var fail = new List<string>();
            Shipped.DetailIsClosedAndKeptAsEmitted(r, cfg, a, rep, lod, (p, cell) => M.Baker().Bake(p, cell, true),
                                                   (ok, what) => { if (!ok) fail.Add(what); });
            Assert.True(fail.Count == 0, $"LOD{lod}: " + string.Join(" | ", fail));
            Assert.Equal(new[] { "half", "horn" }, rep.DetailPartIds);
            Assert.Equal(new[] { "aura" }, rep.FlamePartIds);
        }
    }

    [Fact]
    public void ShadingFilletLeansDetailNormalsTowardTheField()
    {
        var cm = new Vector3(0, 0.4f, 0);
        var cd = new Vector3(0, 0.72f, 0);
        var parts = new PartDef[] { M.Blob("core", cm, 0.3f), M.Blob("stud", cd, 0.05f, fuse: Fuse.Detail, join: "core", k: 0.03f) };
        var cfg = M.Config();
        var a = M.Build(M.Recipe("fillet", parts), cfg, 0, out var rep);
        var kb = Math.Max(0.03f, cfg.Mesher.Fillet.MinCells * rep.Cell);
        int leaned = 0, plain = 0;
        for (var v = rep.MassVertexCount; v < a.Positions.Length; v++)
        {
            var p = a.Positions[v];
            var n0 = (p - cd).Normalized();
            var f = (p - cm).Length() - 0.3f;
            var g = (p - cm).Normalized();
            var expect = Math.Abs(f) < kb ? n0.Lerp(g, 0.85f * (1f - Math.Abs(f) / kb) * (1f - Math.Abs(f) / kb)).Normalized() : n0;
            Assert.True((a.Normals[v] - expect).Length() < 2e-3f, $"detail normal {a.Normals[v]}, spec fillet {expect} (F {f})");
            if (Math.Abs(f) < kb * 0.5f) leaned++; else plain++;
        }
        Assert.True(leaned > 5 && plain > 5, $"leaned {leaned}, plain {plain}");
    }

    [Fact]
    public void RootPlacementIsReportedNotEnforced()
    {
        var parts = new PartDef[]
        {
            M.Blob("core", new Vector3(0, 0.4f, 0), 0.3f),
            M.Capsule("rooted", new Vector3(0, 0.45f, 0), new Vector3(0, 0.95f, 0), 0.03f, fuse: Fuse.Detail),
            M.Capsule("floating", new Vector3(0.5f, 0.4f, 0), new Vector3(0.8f, 0.4f, 0), 0.03f, fuse: Fuse.Detail),
        };
        var a = M.Build(M.Recipe("roots", parts), M.Config(), 0, out var rep);
        Assert.Contains(a.Stats.Notices, n => n.Contains("'floating'") && n.Contains("root"));
        Assert.DoesNotContain(a.Stats.Notices, n => n.Contains("'rooted'"));
        Assert.Contains("floating", rep.DetailPartIds);                        // a notice, never a drop
    }

    [Fact]
    public void FlamePartsGoToSurfaceOne()
    {
        var parts = new PartDef[]
        {
            M.Blob("core", new Vector3(0, 0.4f, 0), 0.3f),
            M.Blob("aura", new Vector3(0, 0.75f, 0), 0.12f, swatch: "fire", fuse: Fuse.Detail),
            M.Blob("eye", new Vector3(0.29f, 0.45f, 0), 0.04f, swatch: "glow", fuse: Fuse.Detail),   // emissive, NOT flame
        };
        var a = M.Build(M.Recipe("flame", parts), M.Config(), 0, out var rep);
        Assert.NotEmpty(a.FlameIndicesCcw);
        Assert.All(a.FlameIndicesCcw, i => Assert.Equal(1, rep.VertexPart[i]));
        Assert.All(a.IndicesCcw, i => Assert.NotEqual(1, rep.VertexPart[i]));
        Assert.Contains(a.IndicesCcw, i => rep.VertexPart[i] == 2);            // D37: solid emissive stays on surface 0
        for (var v = 0; v < a.Positions.Length; v++)
            if (rep.VertexPart[v] == 1) Assert.Equal(1f, a.Colors[v].A);      // Flame gets no AO
        Assert.Equal(new[] { "aura" }, rep.FlamePartIds);
    }

    [Fact]
    public void MaterialAndThinChannelsAreEncoded()
    {
        var parts = new PartDef[]
        {
            M.Blob("core", new Vector3(0, 0.4f, 0), 0.3f, swatch: "metal", sway: 0.5f, pieceHash: 0.25f),
            M.Blob("wire", new Vector3(0, 0.75f, 0), 0.05f, swatch: "body", fuse: Fuse.Detail),
        };
        var a = M.Build(M.Recipe("chan", parts, unit: 2f), M.Config(), 0, out var rep);
        var mat = M.Palette["metal"];
        var v0 = 0;
        Assert.Equal(new byte[] { B(mat.Emit), B(mat.Rough), B(mat.Spec), B(mat.Back) }, a.Custom0[..4]);
        Assert.Equal(new byte[] { 0, B(0.5f), B(0.25f), B(mat.Metal) }, a.Custom1[(4 * v0)..(4 * v0 + 4)]);
        var d = Array.FindIndex(rep.VertexPart, p => p == 1);
        // thin = radius in tiles / thinRadiusMax = 0.05·2 / 0.25 = 0.4 (spec 3.8).
        Assert.Equal(B(0.4f), a.Custom1[4 * d]);
    }

    // ---- budget, caps, rest geometry (spec 3.1, 3.7, 3.8) ------------------------------------------------------

    [Fact]
    public void Lod0FallsBackThroughTheGridList()
    {
        // DETAIL studs make the DETAIL vertices part of the count the loop compares (spec 3.1: "verts").
        var studs = Enumerable.Range(0, 12).Select(i => (PartDef)M.Blob($"stud{i}",
            new Vector3(0.31f * MathF.Cos(i * 0.5236f), 0.4f + 0.31f * MathF.Sin(i * 0.5236f), 0f), 0.03f, fuse: Fuse.Detail));
        var r = M.Recipe("budget", [M.Blob("core", new Vector3(0, 0.4f, 0), 0.3f), .. studs]);
        int Verts(int grid) { var c = M.SpecConfig(); c.Mesher.GridLod = [grid, 44, 22]; c.Mesher.GridFallback = []; c.Mesher.VertBudget.Lod0 = int.MaxValue; return M.Build(r, c, 0, out _).Positions.Length; }
        var at72 = Verts(72);
        Assert.True(Verts(80) > at72, "the fixture needs more vertices at 80 than at 72");

        var cfg = M.SpecConfig();
        cfg.Mesher.VertBudget.Lod0 = at72;
        var mid = M.Build(r, cfg, 0, out _);
        Assert.Equal(72, mid.Stats.Grid);
        Assert.DoesNotContain(mid.Stats.Notices, n => n.Contains("budget"));

        // MASS alone fits at 88 but MASS + DETAIL does not: the DETAIL vertices must reject the attempt.
        var all = M.SpecConfig(); all.Mesher.VertBudget.Lod0 = int.MaxValue;
        M.Build(r, all, 0, out var rep88);
        cfg.Mesher.VertBudget.Lod0 = rep88.MassVertexCount;
        Assert.Equal(80, M.Build(r, cfg, 0, out _).Stats.Grid);

        cfg.Mesher.VertBudget.Lod0 = 10;
        var over = M.Build(r, cfg, 0, out _);
        Assert.Equal(56, over.Stats.Grid);                                     // the smallest fallback is kept
        Assert.Contains(over.Stats.Notices, n => n.Contains("budget"));

        cfg.Mesher.VertBudget.Lod0Boss = int.MaxValue;
        var boss = M.Build(M.Recipe("boss", [M.Blob("core", new Vector3(0, 0.4f, 0), 0.3f)], vs: 3f), cfg, 0, out _);
        Assert.Equal(88, boss.Stats.Grid);                                     // VS >= 3 reads lod0Boss
        Assert.Equal(44, M.Build(r, cfg, 1, out _).Stats.Grid);
    }

    [Fact]
    public void MassFieldIsTheFieldOfTheKeptLod0Grid()
    {
        // The cull margin is 3·cell (no joins, so kmax is 0: spec 3.3), so a point 0.022 outside the core's box
        // reads the core at the kept grid 72 (3 × 0.6/72 = 0.025) and the sentinel at gridLod[0] = 88
        // (3 × 0.6/88 = 0.0205). The core's box is its diameter, 0.6, the only MASS extent (spec 3.1).
        var studs = Enumerable.Range(0, 12).Select(i => (PartDef)M.Blob($"stud{i}",
            new Vector3(0.31f * MathF.Cos(i * 0.5236f), 0.4f + 0.31f * MathF.Sin(i * 0.5236f), 0f), 0.03f, fuse: Fuse.Detail));
        var r = M.Recipe("kept", [M.Blob("core", new Vector3(0, 0.4f, 0), 0.3f), .. studs]);
        var probe = new Vector3(0f, 0.4f, 0.322f);

        var fits88 = M.SpecConfig();
        fits88.Mesher.VertBudget.Lod0 = int.MaxValue;
        Assert.Equal(88, M.Build(r, fits88, 0, out _).Stats.Grid);
        Assert.Equal(1000f, M.Field(r, fits88)(probe), 3);

        var c = M.SpecConfig(); c.Mesher.GridLod = [72, 44, 22]; c.Mesher.GridFallback = []; c.Mesher.VertBudget.Lod0 = int.MaxValue;
        var at72 = M.Build(r, c, 0, out _).Positions.Length;
        var cfg = M.SpecConfig();
        cfg.Mesher.VertBudget.Lod0 = at72;
        Assert.Equal(72, M.Build(r, cfg, 0, out _).Stats.Grid);
        Assert.Equal(0.022f, M.Field(r, cfg)(probe), 4);

        // MASS fits at 88 and MASS + DETAIL does not, so 80 is kept (3 × 0.6/80 = 0.0225 still reaches the probe).
        M.Build(r, fits88, 0, out var rep88);
        cfg.Mesher.VertBudget.Lod0 = rep88.MassVertexCount;
        Assert.Equal(80, M.Build(r, cfg, 0, out _).Stats.Grid);
        Assert.Equal(0.022f, M.Field(r, cfg)(probe), 4);
    }

    [Fact]
    public void ClosedSurfaceTellsAPinchFromAHole()
    {
        // The helper the shipped invariants read (spec 9.1 "watertight"), on hand-built index lists.
        int[] tet = [0, 1, 2, 0, 3, 1, 0, 2, 3, 1, 3, 2];
        var (open, pinched) = M.ClosedSurface(tet);
        Assert.Empty(open);
        Assert.Equal(0, pinched);

        (open, _) = M.ClosedSurface(tet[..9]);                              // one face missing: three open edges
        Assert.Equal(3, open.Count);

        int[] twoTets = [.. tet, 0, 1, 4, 0, 5, 1, 0, 4, 5, 1, 5, 4];      // two closed solids sharing edge (0, 1)
        (open, pinched) = M.ClosedSurface(twoTets);
        Assert.Empty(open);
        Assert.Equal(1, pinched);
    }

    [Fact]
    public void CapsAreMeasuredAndReported()
    {
        var r = M.Recipe("caps", [M.Blob("core", new Vector3(0.1f, 0.4f, 0), 0.3f)], unit: 2f, vs: 1.25f, hb: 0.5f);
        r.Clamps.Add("skirt clamped to 1.1 hurtbox");
        var a = M.Build(r, M.Config(), 0, out _);
        // Apex: the sphere top at (0.4 + 0.3)·2 = 1.4 tiles; reach: (0.1 + 0.3)·2 = 0.8 tiles.
        Assert.Equal(1.4f / 1.25f, a.Stats.ApexVS, 3);
        Assert.Equal(0.8f / 0.5f, a.Stats.ReachHb, 2);
        Assert.Equal(new[] { "skirt clamped to 1.1 hurtbox" }, a.Stats.Clamps);
        Assert.Equal(a.Positions.Length, a.Stats.Verts);
        Assert.Equal(a.IndicesCcw.Length / 3, a.Stats.Tris);
        Assert.Equal(0f, a.Stats.BuildMs);
    }

    [Fact]
    public void RestGeometryIsFilled()
    {
        var spine = M.Bone("spine", [new Vector3(0, 0.3f, 0), new Vector3(0, 0.6f, 0)], [0]);
        var tail = M.Bone("tail", [new Vector3(-0.3f, 0.4f, 0), new Vector3(-0.8f, 0.4f, 0)], [0], role: BoneRole.Tail, parent: "spine");
        var parts = new PartDef[]
        {
            M.Blob("torso", new Vector3(0, 0.4f, 0), 0.3f, rides: "spine.0"),
            M.Blob("tailtip", new Vector3(-0.75f, 0.4f, 0), 0.15f, rides: "tail.0"),
            M.Blob("aura", new Vector3(0, 0.95f, 0), 0.1f, swatch: "fire", fuse: Fuse.Detail),
        };
        // The support set is sized by animation.death.supportSamples (spec 2.4, shipped 48); 20 here, so a
        // mesher that ignored the key and used the shipped 48 would fail the count and every direction below.
        var cfg = M.Config();
        cfg.Animation.Death.SupportSamples = 20;
        var a = M.Build(M.Recipe("rest", parts, bones: [spine, tail], unit: 1.5f), cfg, 0, out var rep);
        var rest = a.Rest;
        Assert.Equal(a.Positions.Max(p => p.Y), rest.ApexY);
        Assert.Equal((0.95f + 0.1f) * 1.5f, rest.ApexY, 3);                   // the Flame aura is the apex
        Assert.Equal(20, rest.Support.Length);
        var massPts = a.Positions.Take(rep.MassVertexCount).ToArray();
        Assert.Equal(massPts.Min(p => p.X), rest.MassBounds.Position.X, 5);
        Assert.Equal(massPts.Max(p => p.Y), rest.MassBounds.End.Y, 5);
        Assert.True(rest.NonTailMassBounds.Position.X > rest.MassBounds.Position.X + 0.5f, "the tail tip is still in the non-tail bounds");
        Assert.True(Inside(rest.MassBounds, rest.NonTailMassBounds.Position) && Inside(rest.MassBounds, rest.NonTailMassBounds.End));
        for (var i = 0; i < 20; i++)
        {
            var s = rest.Support[i];
            Assert.True(Math.Abs(s.W0 + s.W1 + s.W2 + s.W3 - 1f) < 1e-5f);
            var y = 1.0 - 2.0 * (i + 0.5) / 20.0;
            var phi = i * Math.PI * (3.0 - Math.Sqrt(5.0));
            var dir = new Vector3((float)(Math.Sqrt(1 - y * y) * Math.Cos(phi)), (float)y, (float)(Math.Sqrt(1 - y * y) * Math.Sin(phi)));
            var v = Array.IndexOf(a.Positions, s.Pos);
            Assert.True(v >= 0, "a support sample is not a vertex");
            Assert.NotEqual(2, rep.VertexPart[v]);                            // light holds no corpse up
            for (var u = 0; u < a.Positions.Length; u++)
                if (rep.VertexPart[u] != 2) Assert.True(a.Positions[u].Dot(dir) <= s.Pos.Dot(dir) + 1e-6f);
        }

        // No built-in copy (D20): a config without the key is refused loudly, never read as 48.
        cfg.Animation.Death.SupportSamples = 0;
        Assert.Throws<InvalidOperationException>(() => M.Build(M.Recipe("rest", parts, bones: [spine, tail]), cfg, 0, out _));
    }

    // ---- MISS and the hash (spec 3.8, 4.4) --------------------------------------------------------------------

    [Fact]
    public void MissMeshNeedsNoConfigIsClosedAndStriped()
    {
        const float vs = 1.4f;
        var a = BodyMissMesh.Build(vs);
        Assert.Equal(1, a.Version);
        M.AssertClosedAndConsistent(a.IndicesCcw, a.Positions, weld: true);
        var magenta = new Color(1, 0, 1, 1); var black = new Color(16 / 255f, 16 / 255f, 16 / 255f, 1);
        var centre = new Vector3(0, 0.55f * vs, 0);
        for (var t = 0; t < a.IndicesCcw.Length; t += 3)
        {
            var (p0, p1, p2) = (a.Positions[a.IndicesCcw[t]], a.Positions[a.IndicesCcw[t + 1]], a.Positions[a.IndicesCcw[t + 2]]);
            var cen = (p0 + p1 + p2) / 3f;
            var band = (long)Math.Floor((cen.X + cen.Y + cen.Z) / (0.1f * vs));
            var expect = ((band % 2) + 2) % 2 == 0 ? magenta : black;
            foreach (var i in a.IndicesCcw.AsSpan(t, 3).ToArray()) Assert.Equal(expect, a.Colors[i]);
            var fn = (p1 - p0).Cross(p2 - p0);
            Vector3 outward;
            if (cen.Y > 0.3f * vs + 1e-4f) outward = cen - centre;                                // octahedron face
            else if (p0.Y == 0f && p1.Y == 0f && p2.Y == 0f) outward = Vector3.Down;             // stalk foot
            else if (p0.Y == 0.3f * vs && p1.Y == 0.3f * vs && p2.Y == 0.3f * vs) outward = Vector3.Up;   // stalk top
            else outward = new Vector3(cen.X, 0, cen.Z);                                          // stalk side
            Assert.True(fn.Dot(outward) > 0f, $"MISS triangle {t / 3} is not CCW-outward");
        }
        Assert.Contains(a.Colors, c => c == magenta);
        Assert.Contains(a.Colors, c => c == black);
        Assert.All(a.Colors, c => Assert.Equal(1f, c.A));
        for (var v = 0; v < a.Positions.Length; v++) { Assert.Equal(0, a.Bones[4 * v]); Assert.Equal(1f, a.Weights[4 * v]); }
        Assert.Equal(0.85f * vs, a.Rest.ApexY, 5);
        Assert.Equal(0.30f * vs, a.Positions.Where(p => p.Y > 0.3f * vs + 1e-3f).Max(p => (p - centre).Length()), 4);
        Assert.Equal(0.05f * vs, a.Positions.Where(p => p.Y == 0f).Max(p => new Vector2(p.X, p.Z).Length()), 5);
        Assert.Equal(48, a.Rest.Support.Length);
        Assert.Empty(a.FlameIndicesCcw);
        Assert.Throws<ArgumentOutOfRangeException>(() => BodyMissMesh.Build(0f));
    }

    [Fact]
    public void MeshHashIsFnv1aOverTheArrayBitsInOrder()
    {
        Assert.Equal(14695981039346656037UL, M.Arrays().ComputeHash());      // FNV-1a 64 offset basis: no bytes

        var a = M.Arrays();
        a.Positions = [new Vector3(1.5f, -2f, 0.25f)];
        a.Normals = [new Vector3(0, 1, 0)];
        a.Colors = [new Color(0.1f, 0.2f, 0.3f, 1f)];
        a.Custom0 = [1, 2, 3, 4]; a.Custom1 = [5, 6, 7, 8];
        a.Bones = [0, 3, 0, 0]; a.Weights = [0.75f, 0.25f, 0f, 0f];
        a.IndicesCcw = [0, 0, 0]; a.FlameIndicesCcw = [7];

        // Independent formulation: serialise with BinaryWriter (little-endian IEEE) and FNV the byte stream.
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            foreach (var v in a.Positions) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
            foreach (var v in a.Normals) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
            foreach (var c in a.Colors) { w.Write(c.R); w.Write(c.G); w.Write(c.B); w.Write(c.A); }
            w.Write(a.Custom0); w.Write(a.Custom1);
            foreach (var i in a.Bones) w.Write(i);
            foreach (var f in a.Weights) w.Write(f);
            foreach (var i in a.IndicesCcw) w.Write(i);
            foreach (var i in a.FlameIndicesCcw) w.Write(i);
        }
        var h = 14695981039346656037UL;
        foreach (var b in ms.ToArray()) { h ^= b; h *= 1099511628211UL; }
        Assert.Equal(h, a.ComputeHash());

        var swapped = M.Arrays();
        swapped.Positions = a.Normals; swapped.Normals = a.Positions; swapped.Colors = a.Colors; swapped.Custom0 = a.Custom0;
        swapped.Custom1 = a.Custom1; swapped.Bones = a.Bones; swapped.Weights = a.Weights; swapped.IndicesCcw = a.IndicesCcw;
        swapped.FlameIndicesCcw = a.FlameIndicesCcw;
        Assert.NotEqual(a.ComputeHash(), swapped.ComputeHash());
    }

    [Fact]
    public void MissRecipesAreRefused()
    {
        var r = M.Recipe("miss", [M.Blob("core", Vector3.Zero, 0.3f)]);
        r.IsMiss = true;
        Assert.Throws<ArgumentException>(() => M.Build(r, M.Config(), 0, out _));
    }

    // ---- GATE: the shipped pipeline (golem_stone, the W1f probe fixtures) -------------------------------------

    [Theory]
    [Trait(BodyTestGates.Trait, BodyTestGates.Gate)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void GolemStoneMeshesCleanly(int lod)
    {
        var (r, cfg) = Shipped.Golem();
        var a = BodyMesher.Build(r, cfg, lod, null, out var rep);
        _out.WriteLine($"golem_stone lod{lod}: {a.Stats.Verts} v {a.Stats.Tris} t grid {a.Stats.Grid} apex {a.Stats.ApexVS:F2}VS reach {a.Stats.ReachHb:F2}hb");
        foreach (var n in a.Stats.Notices) _out.WriteLine(n);
        Assert.Empty(a.FlameIndicesCcw);
        // Fit (spec 2.1, 9.1): Unit == fit × VS with golem_stone's own fit 0.85, as float arithmetic.
        Assert.Equal(0.85f * r.VisualSize, r.Unit);
        Assert.True(a.Stats.ApexVS <= cfg.Caps.ApexVS, $"apex {a.Stats.ApexVS} VS over the cap {cfg.Caps.ApexVS}");
        Shipped.AssertInvariants(r, cfg, a, rep, lod, _out);
    }

    [Fact]
    [Trait(BodyTestGates.Trait, BodyTestGates.Gate)]
    public void GolemStoneMassSetIsIdenticalAtEveryLod()
    {
        var (r, cfg) = Shipped.Golem();
        BodyMesher.Build(r, cfg, 0, null, out var r0);
        BodyMesher.Build(r, cfg, 1, null, out var r1);
        BodyMesher.Build(r, cfg, 2, null, out var r2);
        Assert.Equal(r0.MassPartIds, r1.MassPartIds);
        Assert.Equal(r0.MassPartIds, r2.MassPartIds);
    }

    /// <summary>
    /// wolf_grey's spec 9.1 invariants at every LOD. Until gate-W1 they ran only inside
    /// SeamAoIsPinnedForTheWolfGreyProbe, at LOD0; E2 parks that pin's AO verdict (ProbeSkip) until the GolemProbe,
    /// and parking a verdict must not park the watertightness, winding, budget, weight and DETAIL checks that rode
    /// along with it. LOD1 and LOD2 of the organic probe body (spec 11) were checked nowhere.
    /// </summary>
    [Theory]
    [Trait(BodyTestGates.Trait, BodyTestGates.Gate)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void WolfGreyProbeMeshesCleanly(int lod)
    {
        var (r, cfg) = Shipped.Probe("wolf_grey.probe.json", "wolf_grey");
        var a = BodyMesher.Build(r, cfg, lod, null, out var rep);
        _out.WriteLine($"wolf_grey lod{lod}: {a.Stats.Verts} v {a.Stats.Tris} t grid {a.Stats.Grid} ({rep.MassVertexCount} MASS)");
        Shipped.AssertInvariants(r, cfg, a, rep, lod, _out);
    }

    [Fact]
    [Trait(BodyTestGates.Trait, BodyTestGates.Gate)]
    public void WolfGreyProbeMassSetIsIdenticalAtEveryLod()
    {
        var (r, cfg) = Shipped.Probe("wolf_grey.probe.json", "wolf_grey");
        BodyMesher.Build(r, cfg, 0, null, out var r0);
        BodyMesher.Build(r, cfg, 1, null, out var r1);
        BodyMesher.Build(r, cfg, 2, null, out var r2);
        Assert.Equal(r0.MassPartIds, r1.MassPartIds);                         // P4
        Assert.Equal(r0.MassPartIds, r2.MassPartIds);
    }

    /// <summary>
    /// gate-W1 E1: spec 3.1's LOD0 budget loop is a safety net, not the normal path. golem_stone and the
    /// wolf_grey probe must meet their LOD0 budget at gridLod[0] itself. A rejected attempt costs a counting pass
    /// (golem_stone paid four, about 140 ms of a 300 ms build, against spec 8's 200 ms gate), and a kept fallback
    /// meshes the body coarser than spec 3.1 classified it (cell0 is gridLod[0]'s cell), so a part just over two
    /// cells thick at cell0 is meshed under two. A later data edit that pushes either body over its first grid
    /// fails here, before it shows up as build time. flame_probe is deliberately absent: its 0.6-unit MASS core
    /// alone is ~10.4k vertices at any gridLod[0] that keeps golem_stone's prototype cell, so it takes the ladder
    /// (the calib-W1 checkpoint RESULT.md); its budgets are still checked by FlameProbeAuraGoesToSurfaceOne.
    /// </summary>
    [Theory]
    [Trait(BodyTestGates.Trait, BodyTestGates.Gate)]
    [InlineData("golem_stone")]
    [InlineData("wolf_grey")]
    public void ProbeBodiesTakeTheirFirstLod0Grid(string id)
    {
        var (r, cfg) = id == "golem_stone" ? Shipped.Golem() : Shipped.Probe("wolf_grey.probe.json", id);
        var a = BodyMesher.Build(r, cfg, 0, null, out var rep);
        var budget = r.VisualSize >= 3f ? cfg.Mesher.VertBudget.Lod0Boss : cfg.Mesher.VertBudget.Lod0;
        _out.WriteLine($"{id} lod0: {a.Stats.Verts} v at grid {rep.Grid} (gridLod[0] {cfg.Mesher.GridLod[0]}, budget {budget})");
        Assert.Equal(cfg.Mesher.GridLod[0], rep.Grid);
        Assert.True(a.Stats.Verts <= budget, $"{a.Stats.Verts} vertices over {budget}");
        Assert.DoesNotContain(a.Stats.Notices, n => n.Contains("budget", StringComparison.Ordinal));
    }

    /// <summary>
    /// Spec 9.1's seam-AO pin on golem_stone. The open bound is 0.91 here, not the spec's 0.93, since AD-97 (the
    /// owner's variant A, 2026-10-03), re-pinned on this measurement: the 2026-09-27 mesher.ao calibration reached
    /// 0.93 (it read 0.935) only because a tap that reached no part read the sentinel and forced its vertex's AO to
    /// 1.0, and 479 of the 1,870 open vertices took that switch (481 moved in all). Read as open air, those vertices
    /// bake their own AO (mean 0.927 instead of 1.0), so the open mean is 0.916 and the junction mean 0.828 (it was
    /// 0.845; its bound is unchanged). The open vertices the switch never touched read 0.913 before and after, so
    /// 0.93 was never this body's open surface. 0.91 keeps about the calibration's own 0.005 of margin. Getting 0.93
    /// back is a data round on mesher.ao (spec 12.3 #5), not a mesher change.
    /// </summary>
    [Fact(Skip = BodyTestGates.ProbeSkip)]
    [Trait(BodyTestGates.Trait, BodyTestGates.Gate)]
    public void SeamAoIsPinnedForGolemStone()
    {
        var (r, cfg) = Shipped.Golem();
        var a = BodyMesher.Build(r, cfg, 0, null, out var rep);
        var (junction, open) = M.SeamAo(a, rep);
        _out.WriteLine($"golem_stone seam AO: junction {junction.Mean:F3} (n {junction.N}), open {open.Mean:F3} (n {open.N})");
        Assert.True(junction.N > 0 && open.N > 0);
        Assert.True(junction.Mean <= 0.85f, $"junction AO {junction.Mean}");
        Assert.True(open.Mean >= 0.91f, $"open AO {open.Mean}");
    }

    [Fact(Skip = BodyTestGates.ProbeSkip)]
    [Trait(BodyTestGates.Trait, BodyTestGates.Gate)]
    public void SeamAoIsPinnedForTheWolfGreyProbe()
    {
        var (r, cfg) = Shipped.Probe("wolf_grey.probe.json", "wolf_grey");
        var a = BodyMesher.Build(r, cfg, 0, null, out var rep);
        Shipped.AssertInvariants(r, cfg, a, rep, 0, _out);
        var (junction, open) = M.SeamAo(a, rep);
        _out.WriteLine($"wolf_grey seam AO: junction {junction.Mean:F3} (n {junction.N}), open {open.Mean:F3} (n {open.N})");
        Assert.True(junction.Mean <= 0.85f, $"junction AO {junction.Mean}");
        Assert.True(open.Mean >= 0.93f, $"open AO {open.Mean}");
    }

    [Fact]
    [Trait(BodyTestGates.Trait, BodyTestGates.Gate)]
    public void FlameProbeAuraGoesToSurfaceOne()
    {
        var (r, cfg) = Shipped.Probe("flame_probe.json", "flame_probe");
        var invariants = new List<string>();
        for (var lod = 0; lod <= 2; lod++)
        {
            var a = BodyMesher.Build(r, cfg, lod, null, out var rep);
            _out.WriteLine($"flame_probe lod{lod}: {a.Stats.Verts} v grid {a.Stats.Grid} flame tris {a.FlameIndicesCcw.Length / 3}");
            try { Shipped.AssertInvariants(r, cfg, a, rep, lod, _out); }
            catch (Xunit.Sdk.XunitException e) { invariants.Add(e.Message); }
            var flame = rep.FlamePartIds.Select(id => Array.FindIndex(r.Parts, p => p.Id == id)).ToHashSet();
            Assert.NotEmpty(flame);                                            // the aura is lod2: true
            Assert.NotEmpty(a.FlameIndicesCcw);
            Assert.All(a.FlameIndicesCcw, i => Assert.Contains(rep.VertexPart[i], flame));
            Assert.All(a.IndicesCcw, i => Assert.True(i < rep.MassVertexCount || !flame.Contains(rep.VertexPart[i])));
        }
        Assert.True(invariants.Count == 0, string.Join(" || ", invariants));
    }

    [Fact]
    [Trait(BodyTestGates.Trait, BodyTestGates.Gate)]
    public void MassFieldReadsTheMeshedSurface()
    {
        var (r, cfg) = Shipped.Golem();
        var a = BodyMesher.Build(r, cfg, 0, null, out var rep);
        var f = BodyMesher.MassField(r, cfg, excludeTail: false);
        // Every MASS vertex went through Newton on this very field (spec 3.4), so it sits on the zero set to well
        // inside a quarter cell unless the field itself jumps there: a discontinuous part distance has no zero
        // to converge to, and the vertex is left on the step.
        var worst = 0f; var at = -1;
        for (var v = 0; v < rep.MassVertexCount; v++)
        {
            var d = Math.Abs(f(a.Positions[v]));
            if (d > worst) { worst = d; at = v; }
        }
        Assert.True(worst < 0.25f * rep.Cell * r.Unit,
                    $"MASS vertex {at} (part '{r.Parts[rep.VertexPart[Math.Max(at, 0)]].Id}', plan {a.Positions[Math.Max(at, 0)] / r.Unit}) " +
                    $"sits {worst} tiles off the field's zero set; a quarter cell is {0.25f * rep.Cell * r.Unit}");
    }

    [Fact(Skip = BodyTestGates.LibrarySkip)]
    public void EveryShippedSpeciesMeshesCleanlyAtEveryLod()
    {
        var (cfg, rows, db) = Shipped.Load();
        foreach (var id in cfg.Species.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var r = BodyResolver.Resolve(db.Enemies[id], cfg, rows);
            Assert.False(r.IsMiss, $"{id}: {r.MissReason}");
            for (var lod = 0; lod <= 2; lod++)
            {
                var a = BodyMesher.Build(r, cfg, lod, null, out var rep);
                Shipped.AssertInvariants(r, cfg, a, rep, lod, _out);
                if (lod == 0)
                {
                    Assert.True(a.Stats.ApexVS <= cfg.Caps.ApexVS, $"{id} apex {a.Stats.ApexVS} VS");
                    if (a.Stats.ReachHb > cfg.Caps.ReachHurtbox) _out.WriteLine($"{id} reach {a.Stats.ReachHb:F2}hb OVER");
                    var (junction, open) = M.SeamAo(a, rep);
                    _out.WriteLine($"{id} seam AO junction {junction.Mean:F3} open {open.Mean:F3}");
                }
            }
        }
    }

    [Fact(Skip = BodyTestGates.LibrarySkip)]
    public void EverySyntheticFixtureMeshesCleanlyAtEveryLod()
    {
        // Spec 9.1 runs the mesher invariants over the synthetic fixtures too (the 18 of spec 2.10). The four that
        // resolve to MISS (F12, F13, F17, F18) draw BodyMissMesh, which must still build closed; the other 14 are
        // meshed from their fields at every LOD.
        var (cfg, rows, _) = Shipped.Load();
        var meshed = 0;
        foreach (var def in BodyFixtures.Fixtures)
        {
            var r = BodyResolver.Resolve(def, cfg, rows);
            if (r.IsMiss)
            {
                var miss = BodyMissMesh.Build(r.VisualSize);
                M.AssertClosedAndConsistent(miss.IndicesCcw, miss.Positions, weld: true);
                continue;
            }
            for (var lod = 0; lod <= 2; lod++)
            {
                var a = BodyMesher.Build(r, cfg, lod, null, out var rep);
                Shipped.AssertInvariants(r, cfg, a, rep, lod, _out);
            }
            meshed++;
        }
        Assert.Equal(14, meshed);
    }

    [Fact(Skip = BodyTestGates.LibrarySkip)]
    public void SymmetricShippedRowsMeshMirrorSymmetric()
    {
        var (cfg, rows, db) = Shipped.Load();
        var any = false;
        foreach (var id in cfg.Species.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            var r = BodyResolver.Resolve(db.Enemies[id], cfg, rows);
            if (!r.Symmetric) continue;
            any = true;
            var a = BodyMesher.Build(r, cfg, 0, null);
            var tol = 1e-4f * r.VisualSize;
            var sorted = a.Positions.OrderBy(p => p.X).ToArray();
            foreach (var p in a.Positions)
            {
                var m = new Vector3(p.X, p.Y, -p.Z);
                Assert.True(sorted.Any(q => Math.Abs(q.X - m.X) <= tol && (q - m).Length() <= tol), $"{id}: vertex {p} has no mirror twin");
            }
        }
        Assert.True(any, "no shipped row is Symmetric (beetle_brown should be)");
    }

    private static byte B(float x) => (byte)Math.Clamp((int)MathF.Floor(Math.Clamp(x, 0f, 1f) * 255f + 0.5f), 0, 255);

    private static float Hermite(float a, float b, float x)
    {
        var t = Math.Clamp((x - a) / (b - a), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private static bool Inside(Aabb box, Vector3 p)
        => p.X >= box.Position.X - 1e-6f && p.Y >= box.Position.Y - 1e-6f && p.Z >= box.Position.Z - 1e-6f &&
           p.X <= box.End.X + 1e-6f && p.Y <= box.End.Y + 1e-6f && p.Z <= box.End.Z + 1e-6f;
}

/// <summary>The shipped pipeline for the [GATE] and [LIB] cases: loader, resolver and geometry of the siblings.</summary>
internal static class Shipped
{
    internal static (BodyConfig Cfg, VisualRows Rows, EnemyDatabase Db) Load(IReadOnlyList<string>? extra = null)
    {
        var root = Env.Root;
        var (cfg, warning, _) = extra is null ? BodyConfig.Load(root) : BodyConfig.Load(root, extra);
        Assert.True(cfg is not null, $"creature-bodies config did not load: {warning}");
        var db = new EnemyDatabase();
        db.LoadFromFiles(root);
        return (cfg!, Env.Rows, db);
    }

    internal static (BodyRecipe R, BodyConfig Cfg) Golem()
    {
        var (cfg, rows, db) = Load();
        var r = BodyResolver.Resolve(db.Enemies["golem_stone"], cfg, rows);
        Assert.False(r.IsMiss, r.MissReason);
        return (r, cfg);
    }

    /// <summary>A W1f fixture file (spec 10): wolf_grey resolves through its enemy definition; flame_probe has
    /// none and resolves from BodyFixtures.Synthetic("construct", 3, "flame_probe") (spec 11).</summary>
    internal static (BodyRecipe R, BodyConfig Cfg) Probe(string file, string id)
    {
        var path = Path.Combine(BodyTestGates.GodotRoot, "tests", "Game1.Visual.Tests", "fixtures", file);
        // Spec 10 W1f: the fixture when it exists, the shipped data otherwise. Wave 4 moves wolf_grey's fixture into
        // shipped data and deletes the file; an assert here turned that planned move into six false failures.
        var (cfg, rows, db) = File.Exists(path) ? Load(new[] { path }) : Load();
        var def = db.Enemies.TryGetValue(id, out var d) ? d : BodyFixtures.Synthetic("construct", 3, id);
        var r = BodyResolver.Resolve(def, cfg, rows);
        Assert.False(r.IsMiss, r.MissReason);
        return (r, cfg);
    }

    /// <summary>
    /// Spec 9.1's per-species × LOD invariants. Every check runs and every failure is listed in one message, so
    /// a gate run reads the whole state of a body (a budget overrun does not hide a winding defect behind it).
    /// Messages go to <paramref name="log"/> too, when given.
    /// </summary>
    internal static void AssertInvariants(BodyRecipe r, BodyConfig cfg, BodyArrays a, BodyMesher.MeshReport rep, int lod,
                                          ITestOutputHelper? log = null)
    {
        var fail = new List<string>();
        void Check(bool ok, string what) { if (!ok && fail.Count < 40) fail.Add(what); }

        Check(a.Version == 1, $"Version {a.Version}");
        Check(a.Positions.All(p => float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z)), "a non-finite position");
        var badNormal = a.Normals.Select(n => n.Length()).FirstOrDefault(l => !(Math.Abs(l - 1f) < 1e-3f), 1f);
        Check(Math.Abs(badNormal - 1f) < 1e-3f, $"normal length {badNormal}");
        Check(a.Colors.All(c => float.IsFinite(c.R) && float.IsFinite(c.G) && float.IsFinite(c.B) && float.IsFinite(c.A)), "a non-finite colour");

        var mass = new List<int>();
        for (var t = 0; t < a.IndicesCcw.Length; t += 3)
            if (a.IndicesCcw[t] < rep.MassVertexCount) mass.AddRange(a.IndicesCcw.AsSpan(t, 3).ToArray());
        var (open, pinched) = M.ClosedSurface(mass.ToArray());
        Check(open.Count == 0, "MASS is not watertight: " + string.Join(", ", open.Take(5)));
        log?.WriteLine($"{r.EnemyId} LOD{lod}: {pinched} pinched MASS edge(s) (four triangles on one dual edge, spec 3.4)");

        // Winding versus the field gradient > 99% (CCW native).
        var f = BodyMesher.MassField(r, cfg, false);
        var agree = 0;
        var h = 0.25f * rep.Cell * r.Unit;
        for (var t = 0; t < mass.Count; t += 3)
        {
            var (p0, p1, p2) = (a.Positions[mass[t]], a.Positions[mass[t + 1]], a.Positions[mass[t + 2]]);
            var cen = (p0 + p1 + p2) / 3f;
            var g = new Vector3(f(cen + new Vector3(h, 0, 0)) - f(cen - new Vector3(h, 0, 0)),
                                f(cen + new Vector3(0, h, 0)) - f(cen - new Vector3(0, h, 0)),
                                f(cen + new Vector3(0, 0, h)) - f(cen - new Vector3(0, 0, h)));
            if ((p1 - p0).Cross(p2 - p0).Dot(g) > 0f) agree++;
        }
        Check(mass.Count == 0 || agree > 0.99 * (mass.Count / 3), $"only {agree} of {mass.Count / 3} MASS triangles agree with the field");

        var budget = lod switch { 0 => r.VisualSize >= 3f ? cfg.Mesher.VertBudget.Lod0Boss : cfg.Mesher.VertBudget.Lod0, 1 => cfg.Mesher.VertBudget.Lod1, _ => cfg.Mesher.VertBudget.Lod2 };
        Check(a.Positions.Length <= budget,
              $"{a.Positions.Length} vertices ({rep.MassVertexCount} MASS at grid {rep.Grid}) over the budget {budget}");

        var joints = BodyRules.JointOrder(r).Count;
        var rigid = r.Parts.Select(p => p.Bone is null).ToArray();
        for (var v = 0; v < a.Positions.Length; v++)
        {
            var o = 4 * v;
            var sum = a.Weights[o] + a.Weights[o + 1] + a.Weights[o + 2] + a.Weights[o + 3];
            Check(Math.Abs(sum - 1f) < 1e-5f, $"vertex {v}: weights sum {sum}");
            for (var i = 0; i < 4; i++) Check(a.Bones[o + i] >= 0 && a.Bones[o + i] < joints, $"vertex {v}: bone {a.Bones[o + i]} of {joints}");
            if (v >= rep.MassVertexCount && rigid[rep.VertexPart[v]])
                Check(a.Weights[o] == 1f, $"rigid DETAIL part '{r.Parts[rep.VertexPart[v]].Id}' has more than one influence");
        }

        // Rigid parts have a single influence (spec 9.1). A MASS vertex blends a neighbour's skin only through
        // the fillet blend, whose weight is 0 once |d1 - d2| reaches the join's k (spec 3.7), so past the widest
        // k the recipe declares every vertex of a rigid dominant part is on one joint.
        var kmax = r.Parts.Select(p => p.JoinK).Concat(r.JoinGroups.Select(g => g.K)).DefaultIfEmpty(0f).Max();
        for (var v = 0; v < rep.MassVertexCount; v++)
            if (rigid[rep.VertexPart[v]] && !(Math.Abs(rep.VertexD1[v] - rep.VertexD2[v]) < kmax))
                Check(a.Weights[4 * v] == 1f, $"MASS vertex {v} of rigid part '{r.Parts[rep.VertexPart[v]].Id}' away from every join has more than one influence");

        // Fit (spec 2.1, 9.1): Unit == (row.fit ?? plan.fit) × VS, as float arithmetic. The row is the species
        // row the recipe was built from: its own on the species route, the member's on a template route
        // ("template:<row>", spec 2.10); the noun and category routes have none and take the plan's.
        var rowId = r.Route == "species" ? r.EnemyId : r.Route.StartsWith("template:", StringComparison.Ordinal) ? r.Route["template:".Length..] : null;
        var fit = rowId is not null && cfg.Species.TryGetValue(rowId, out var row) && row.Fit is { } rowFit ? rowFit
                : cfg.Plans.TryGetValue(r.Plan, out var plan) ? plan.Fit : float.NaN;
        Check(r.Unit == fit * r.VisualSize, $"Unit {r.Unit} is not fit {fit} x VS {r.VisualSize}");

        var splines = r.Bones.ToDictionary(b => b.Id, b => new BoneSpline(b.Ctrl, b.Frame, b.RmfRef), StringComparer.Ordinal);
        DetailIsClosedAndKeptAsEmitted(r, cfg, a, rep, lod, (p, cell) => BodyGeometry.Bake(p, splines, cell, true), Check);

        Check(a.Positions.Max(p => p.Y) == a.Rest.ApexY, "Rest.ApexY is not the max vertex y");
        Check(a.Rest.Support.Length == cfg.Animation.Death.SupportSamples,
              $"{a.Rest.Support.Length} support samples, animation.death.supportSamples is {cfg.Animation.Death.SupportSamples}");
        Check(a.Rest.Support.All(s => Math.Abs(s.W0 + s.W1 + s.W2 + s.W3 - 1f) < 1e-5f), "a support sample's weights do not sum to 1");
        var mb = a.Rest.MassBounds; var nt = a.Rest.NonTailMassBounds;
        Check(nt.Position.X >= mb.Position.X - 1e-5f && nt.End.X <= mb.End.X + 1e-5f &&
              nt.Position.Y >= mb.Position.Y - 1e-5f && nt.End.Y <= mb.End.Y + 1e-5f &&
              nt.Position.Z >= mb.Position.Z - 1e-5f && nt.End.Z <= mb.End.Z + 1e-5f, "NonTailMassBounds is not inside MassBounds");

        var flame = rep.FlamePartIds.Select(id => Array.FindIndex(r.Parts, p => p.Id == id)).ToHashSet();
        Check(a.IndicesCcw.All(i => i < rep.MassVertexCount || !flame.Contains(rep.VertexPart[i])), "a Flame triangle is on surface 0");
        Check(r.Clamps.SequenceEqual(a.Stats.Clamps), "Stats.Clamps is not the recipe's clamp list");

        // Region soft edges: no colour jump > 0.5 between vertices closer than one cell, except across the
        // part boundary of an explicit DETAIL part (spec 9.1).
        var cellTiles = rep.Cell * r.Unit;
        foreach (var idx in new[] { a.IndicesCcw, a.FlameIndicesCcw })
            for (var t = 0; t < idx.Length; t += 3)
                for (var e = 0; e < 3; e++)
                {
                    int i = idx[t + e], j = idx[t + (e + 1) % 3];
                    if ((a.Positions[i] - a.Positions[j]).Length() >= cellTiles) continue;
                    var detailBoundary = (i >= rep.MassVertexCount || j >= rep.MassVertexCount) && rep.VertexPart[i] != rep.VertexPart[j];
                    if (detailBoundary) continue;
                    var ci = a.Colors[i]; var cj = a.Colors[j];
                    var jump = Math.Max(Math.Abs(ci.R - cj.R), Math.Max(Math.Abs(ci.G - cj.G), Math.Abs(ci.B - cj.B)));
                    Check(jump <= 0.5f, $"a colour jump of {jump} between neighbours {i} and {j}");
                }

        foreach (var x in fail) log?.WriteLine($"{r.EnemyId} LOD{lod} FAIL: {x}");
        Assert.True(fail.Count == 0, $"{r.EnemyId} LOD{lod}: " + string.Join(" | ", fail));
    }

    /// <summary>
    /// Spec 9.1 "DETAIL is closed before culling", and that the mesher draws DETAIL as it was emitted. Each DETAIL
    /// and Flame part this LOD drew is emitted again through BodyGeometry (W1b) at the build's cell and ring
    /// scale (spec 3.1: gridLod[0] ring counts at LOD0, x lod1RingScale at LOD1 and LOD2): after welding
    /// coincident positions every directed edge appears once and has its reverse, and the signed volume is
    /// positive (CCW-outward). Then every triangle the mesh draws for that part must be one of the emitted
    /// triangles with the emitter's own winding: the interior cull may drop triangles (spec 3.5) but never
    /// reverse or invent one. Positions are compared in tiles as the mesher writes them (plan x Unit).
    /// </summary>
    internal static void DetailIsClosedAndKeptAsEmitted(BodyRecipe r, BodyConfig cfg, BodyArrays a, BodyMesher.MeshReport rep,
                                                        int lod, Func<PartDef, float, Shape> bake, Action<bool, string> check)
    {
        var ringScale = lod == 0 ? 1f : cfg.Mesher.Lod1RingScale;
        var drawn = new Dictionary<int, List<(Vector3, Vector3, Vector3)>>();
        foreach (var idx in new[] { a.IndicesCcw, a.FlameIndicesCcw })
            for (var t = 0; t < idx.Length; t += 3)
            {
                if (idx[t] < rep.MassVertexCount) continue;
                var part = rep.VertexPart[idx[t]];
                if (!drawn.TryGetValue(part, out var list)) drawn[part] = list = new();
                list.Add(Canon(a.Positions[idx[t]], a.Positions[idx[t + 1]], a.Positions[idx[t + 2]]));
            }

        foreach (var id in rep.DetailPartIds.Concat(rep.FlamePartIds))
        {
            var pi = Array.FindIndex(r.Parts, p => p.Id == id);
            var m = bake(r.Parts[pi], rep.Cell).Emit(rep.Cell, cfg.Mesher.RingVerts.Min, cfg.Mesher.RingVerts.Max, ringScale);
            var weld = new Dictionary<Vector3, int>();
            var wid = m.Positions.Select(p => weld.TryGetValue(p, out var w) ? w : weld[p] = weld.Count).ToArray();
            var directed = new Dictionary<(int, int), int>();
            var emitted = new HashSet<(Vector3, Vector3, Vector3)>();
            double vol = 0;
            for (var t = 0; t + 2 < m.Indices.Count; t += 3)
            {
                int i0 = m.Indices[t], i1 = m.Indices[t + 1], i2 = m.Indices[t + 2];
                foreach (var e in new[] { (wid[i0], wid[i1]), (wid[i1], wid[i2]), (wid[i2], wid[i0]) })
                    directed[e] = directed.GetValueOrDefault(e) + 1;
                Vector3 p0 = m.Positions[i0], p1 = m.Positions[i1], p2 = m.Positions[i2];
                vol += p0.Dot(p1.Cross(p2)) / 6.0;
                emitted.Add(Canon(p0 * r.Unit, p1 * r.Unit, p2 * r.Unit));
            }
            var open = directed.Count(kv => kv.Value != 1 || !directed.ContainsKey((kv.Key.Item2, kv.Key.Item1)));
            check(open == 0, $"DETAIL part '{id}' is not closed before culling: {open} bad directed edge(s)");
            check(vol > 0, $"DETAIL part '{id}' emits inward (signed volume {vol})");
            var kept = drawn.GetValueOrDefault(pi) ?? new();
            var foreign = kept.Count(tri => !emitted.Contains(tri));
            check(foreign == 0, $"{foreign} of {kept.Count} drawn triangles of DETAIL part '{id}' are not its emitted triangles as wound");
        }
        foreach (var pi in drawn.Keys)
            check(rep.DetailPartIds.Contains(r.Parts[pi].Id) || rep.FlamePartIds.Contains(r.Parts[pi].Id),
                  $"part '{r.Parts[pi].Id}' draws DETAIL triangles but is not a DETAIL part of this LOD");
    }

    /// <summary>A triangle as its positions, rotated so the lexicographically smallest comes first: the same
    /// oriented triangle compares equal whichever vertex it starts on; the reversed one does not.</summary>
    private static (Vector3, Vector3, Vector3) Canon(Vector3 a, Vector3 b, Vector3 c)
    {
        static bool Less(Vector3 x, Vector3 y) => x.X != y.X ? x.X < y.X : x.Y != y.Y ? x.Y < y.Y : x.Z < y.Z;
        if (Less(b, a) && !Less(c, b)) return (b, c, a);
        if (Less(c, a) && Less(c, b)) return (c, a, b);
        return (a, b, c);
    }
}

/// <summary>
/// The synthetic fixtures: analytic shapes behind the mesher's geometry seam, hand-built recipes, and the
/// spec 2.4 config values. Named M to keep the cases readable.
/// </summary>
internal static class M
{
    internal static readonly IReadOnlyDictionary<string, SwatchDef> Palette = new Dictionary<string, SwatchDef>(StringComparer.Ordinal)
    {
        ["body"] = new("body", new Color(0.5f, 0.5f, 0.5f), MatClass.Matte, 0.86f, 0.2f, 0f, 0f, 0f),
        ["dark"] = new("dark", new Color(16 / 255f, 16 / 255f, 16 / 255f), MatClass.Matte, 0.86f, 0.2f, 0f, 0f, 0f),
        ["light"] = new("light", new Color(240 / 255f, 240 / 255f, 240 / 255f), MatClass.Matte, 0.86f, 0.2f, 0f, 0f, 0f),
        ["metal"] = new("metal", new Color(0.69f, 0.65f, 0.67f), MatClass.Metal, 0.4f, 0.5f, 0.8f, 0.1f, 0.3f),
        ["glow"] = new("glow", new Color(1f, 0.9f, 0.35f), MatClass.Gloss, 0.3f, 0.55f, 0f, 0f, 1f),
        ["fire"] = new("fire", new Color(0.97f, 0.51f, 0.71f), MatClass.Flame, 1f, 0f, 0f, 0f, 0.9f),
    };

    /// <summary>Spec 2.4's mesher and shading values, with small grids and generous budgets so the synthetic
    /// cases stay fast; the budget case uses <see cref="SpecConfig"/>.</summary>
    internal static BodyConfig Config()
    {
        var c = SpecConfig();
        c.Mesher.GridLod = [40, 24, 14];
        c.Mesher.GridFallback = [36, 32];
        c.Mesher.VertBudget.Lod0 = c.Mesher.VertBudget.Lod0Boss = c.Mesher.VertBudget.Lod1 = c.Mesher.VertBudget.Lod2 = 1_000_000;
        return c;
    }

    internal static BodyConfig SpecConfig()
    {
        var c = new BodyConfig();
        var m = c.Mesher;
        m.GridLod = [88, 44, 22]; m.GridFallback = [80, 72, 64, 56];
        m.VertBudget = new BodyConfig.VertBudgetParams { Lod0 = 12000, Lod0Boss = 18000, Lod1 = 3500, Lod2 = 1200 };
        m.DetailMinCells = 2f; m.NewtonSteps = 3; m.NewtonMaxCell = 0.5f; m.Sentinel = 1000f;
        m.Ao = new BodyConfig.AoParams { Taps = 5, H0 = 0.012f, HSpan = 0.11f, Decay = 0.8f, Gain = 2.2f, Strength = 0.85f };
        m.Fillet = new BodyConfig.FilletParams { NormalLean = 0.85f, MinCells = 1.5f };
        m.CullInsideMass = 0.004f; m.RegionSoftCells = 1.5f; m.RegionSoftParam = 0.04f;
        m.RingVerts = new BodyConfig.RingVertsParams { Min = 7, Max = 22 };
        m.Lod1RingScale = 0.5f; m.Lod2DropRadiusRef = 0.02f; m.SkinBlendS = 0.08f;
        var s = c.Shading;
        s.EmitMax = 4f; s.RimBase = 0.3f; s.RimDark = 0.5f; s.RimTint = 0.5f; s.DarkLuma = 0.1f;
        s.TierGlow = [0f, 0.15f, 0.35f, 0.6f]; s.ThinPx = 1.2f; s.ThinRadiusMax = 0.25f;
        c.Caps = new BodyConfig.CapsBlock { ApexVS = 1.6f, ReachHurtbox = 1.9f, SkirtHurtbox = 1.1f };
        c.Animation.Death.SupportSamples = 48;
        return c;
    }

    internal static BodyRecipe Recipe(string id, PartDef[] parts, BoneDef[]? bones = null, float unit = 1f, float vs = 1f,
                                      float hb = 0.4f, Dictionary<string, BodyGenKind>? gens = null, float rim = float.NaN,
                                      float tierGlow = 0f, ulong hash = 0x5EEDUL)
        => new()
        {
            EnemyId = id, Plan = "test", Unit = unit, VisualSize = vs, HurtboxRadius = hb, Tier = 1, Category = "construct",
            Parts = parts, Bones = bones ?? [], Palette = Palette, Rim = rim, TierGlow = tierGlow, Hash = hash,
            GeneratorKinds = gens ?? new Dictionary<string, BodyGenKind>(StringComparer.Ordinal),
        };

    /// <summary>A recipe touching joins, a subtract, regions, crack, DETAIL, Flame and a bone split: the
    /// determinism cases hash it.</summary>
    internal static BodyRecipe Busy()
    {
        var bone = Bone("b", [new Vector3(-0.3f, 0.4f, 0), new Vector3(0.3f, 0.4f, 0)], [0, 1]);
        var parts = new PartDef[]
        {
            Blob("a", new Vector3(-0.2f, 0.4f, 0.05f), 0.25f, swatch: "body", rides: "b.0", join: "b", k: 0.05f,
                 regions: [Set("light", ly: (0.4f, 1f)), new RegionRule(RegionKind.Crack, "dark", When(), 0f, null, 0, 0.5f, 9f, 0.03f)]),
            Blob("b", new Vector3(0.2f, 0.42f, -0.03f), 0.22f, swatch: "metal", rides: "b.1"),
            Blob("hole", new Vector3(0.35f, 0.5f, 0f), 0.08f, op: PartOp.Subtract, join: "b", k: 0.02f),
            Capsule("arm", new Vector3(-0.3f, 0.4f, 0f), new Vector3(0.3f, 0.4f, 0.3f), 0.05f, bone: "b", rides: null),
            Blob("stud", new Vector3(-0.2f, 0.66f, 0.05f), 0.03f, swatch: "glow", fuse: Fuse.Detail, join: "a", k: 0.02f),
            Blob("aura", new Vector3(0f, 0.75f, 0f), 0.1f, swatch: "fire", fuse: Fuse.Detail),
        };
        return Recipe("busy", parts, bones: [bone], unit: 1.7f, vs: 2f, hb: 0.8f);
    }

    internal static BoneDef Bone(string id, Vector3[] ctrl, int[] joints, BoneRole role = BoneRole.Spine, string? parent = null)
        => new(id, role, parent, 0, ctrl, joints, FrameMode.Sagittal, new Vector3(1, 0, 0), null, null, null);

    internal static BlobDef Blob(string id, Vector3 c, float r, string swatch = "body", string? rides = "root", Fuse fuse = Fuse.Auto,
                                 PartOp op = PartOp.Union, string? join = null, float k = 0f, RegionRule[]? regions = null,
                                 string group = "", bool keepLod2 = false, float sway = 0f, float pieceHash = 0f)
        => new(id, PartKind.Blob, fuse, op, join, k, swatch, regions ?? [], rides, null, sway, keepLod2, false, null, pieceHash, group,
               c, new Vector3(r, r, r), Quaternion.Identity, 2f);

    internal static SlabDef Box(string id, Vector3 c, Vector3 half, string swatch = "body")
        => new(id, PartKind.Slab, Fuse.Auto, PartOp.Union, null, 0f, swatch, [], "root", null, 0f, false, false, null, 0f, "",
               c, half, Quaternion.Identity, 0f, 0f);

    internal static FacetDef Facet(string id, Vector3 c, float r)
        => new(id, PartKind.Facet, Fuse.Auto, PartOp.Union, null, 0f, "light", [], "root", null, 0f, false, false, null, 0f, "",
               c, Quaternion.Identity, 6, r, 0.02f, 0f, 0f, 0f);

    /// <summary>A loft the test's baker meshes as a capsule from Ctrl[0] to Ctrl[1] with radius Prof[0].A.
    /// A bone-following loft keeps its Ctrl here only for the test's own baker; the mesher never reads it.</summary>
    internal static LoftDef Capsule(string id, Vector3 a, Vector3 b, float r, string? bone = null, string? rides = "root",
                                    Fuse fuse = Fuse.Auto)
        => new(id, PartKind.Loft, fuse, PartOp.Union, null, 0f, "body", [], rides, bone, 0f, false, false, null, 0f, "",
               [a, b], 0f, 1f, FrameMode.Rmf, new Vector3(1, 0, 0), [new ProfileKey(0f, r, r), new ProfileKey(1f, r, r)], [], 2f,
               CapKind.Round, CapKind.Round, 0f);

    internal static RegionWhen When(string? axis = null, (float, float)? range = null, (float, float)? ly = null)
        => new(null, null, null, null, null, ly, null, null, null, null, null, axis, range);

    internal static RegionRule Set(string swatch, (float, float)? ly = null)
        => new(RegionKind.Set, swatch, When(ly: ly), 0f, null, 0, 0.5f, 0f, 0f);

    internal static BodyArrays Arrays() => new()
    {
        Stats = new BodyMeshStats(0, 0, 0, 0, 0, 0, 0, 0f, 0f, 0f, [], []),
        Rest = new BodyRestGeometry(0f, default, default, default, [], 0f),
    };

    /// <summary>The joint arc fractions the synthetic bones use unless a case gives its own.</summary>
    internal static Dictionary<(string, int), float> StandardJoints() => new() { [("b", 0)] = 0f, [("b", 1)] = 1f };

    internal static Analytic Baker(Dictionary<(string, int), float>? jointS = null) => new(jointS ?? StandardJoints());

    internal static BodyArrays Build(BodyRecipe r, BodyConfig cfg, int lod, out BodyMesher.MeshReport rep, Analytic? baker = null,
                                     ParallelOptions? par = null)
        => BodyMesher.Build(r, cfg, lod, par, baker ?? Baker(), out rep);

    internal static Func<Vector3, float> Field(BodyRecipe r, BodyConfig cfg) => BodyMesher.MassField(r, cfg, false, Baker());

    /// <summary>The weight a vertex gives joint <paramref name="joint"/> (0 when it is not an influence).</summary>
    internal static float WeightOn(BodyArrays a, int v, int joint)
    {
        var w = 0f;
        for (var i = 0; i < 4; i++) if (a.Bones[4 * v + i] == joint) w += a.Weights[4 * v + i];
        return w;
    }

    /// <summary>
    /// Spec 9.1 seam AO. Junction: MASS vertices with |d1 - d2| &lt; 1 cell whose dominant and second parts are
    /// a declared join. Open: MASS vertices with d2 - d1 &gt; 4 cells that face outward, read as a normal pointing
    /// away from the centroid of the vertices its own part dominates (a sphere's centre, for the synthetic
    /// cases). d1, d2 and the cell are all plan units.
    /// </summary>
    internal static ((float Mean, int N) Junction, (float Mean, int N) Open) SeamAo(BodyArrays a, BodyMesher.MeshReport rep)
    {
        var joins = rep.Joins.ToHashSet();
        var sum = new Dictionary<int, (Vector3 S, int N)>();
        for (var v = 0; v < rep.MassVertexCount; v++)
        {
            var (s, n) = sum.GetValueOrDefault(rep.VertexPart[v]);
            sum[rep.VertexPart[v]] = (s + a.Positions[v], n + 1);
        }
        double js = 0, os = 0; int jn = 0, on = 0;
        for (var v = 0; v < rep.MassVertexCount; v++)
        {
            var d1 = rep.VertexD1[v]; var d2 = rep.VertexD2[v];
            int pa = rep.VertexPart[v], pb = rep.VertexSecond[v];
            if (pb >= 0 && Math.Abs(d1 - d2) < rep.Cell && joins.Contains(pa < pb ? (pa, pb) : (pb, pa))) { js += a.Colors[v].A; jn++; }
            else if (d2 - d1 > 4 * rep.Cell)
            {
                var (s, n) = sum[pa];
                if (a.Normals[v].Dot(a.Positions[v] - s / n) <= 0f) continue;
                os += a.Colors[v].A; on++;
            }
        }
        return ((jn == 0 ? float.NaN : (float)(js / jn), jn), (on == 0 ? float.NaN : (float)(os / on), on));
    }

    /// <summary>
    /// Spec 9.1 "MASS is watertight", read as spec 3.4's Surface Nets can promise it: the surface has no
    /// boundary. Every undirected edge is used by two triangles, or by four where a grid face is ambiguous (two
    /// opposite corners inside): one vertex per sign-changing cell (3.4) then puts both cells' vertices on all
    /// four quads around that face, a pinch that still encloses the volume. So every count must be 2 or 4; a 1
    /// or a 3 is a hole, and the dual quads can produce nothing else. Returns the offending edges and the number
    /// of pinched ones. Orientation is judged separately, by the winding-versus-gradient share, because spec
    /// 3.4's per-triangle flip may reverse a triangle whose summed normals disagree with its neighbours.
    /// </summary>
    internal static (List<string> Open, int Pinched) ClosedSurface(int[] idx)
    {
        var uses = new Dictionary<(int, int), int>();
        for (var t = 0; t < idx.Length; t += 3)
            for (var e = 0; e < 3; e++)
            {
                int a = idx[t + e], b = idx[t + (e + 1) % 3];
                var key = a < b ? (a, b) : (b, a);
                uses[key] = uses.GetValueOrDefault(key) + 1;
            }
        var open = uses.Where(kv => kv.Value is not (2 or 4)).Select(kv => $"{kv.Key}x{kv.Value}").ToList();
        return (open, uses.Count(kv => kv.Value == 4));
    }

    /// <summary>Every edge used exactly twice, once in each direction (closed and consistently wound).
    /// <paramref name="weld"/> merges vertices by exact position first (flat-shaded meshes).</summary>
    internal static void AssertClosedAndConsistent(int[] idx, Vector3[] pos, bool weld)
    {
        Assert.True(idx.Length % 3 == 0);
        var id = new int[pos.Length];
        if (weld)
        {
            var map = new Dictionary<Vector3, int>();
            for (var i = 0; i < pos.Length; i++) id[i] = map.TryGetValue(pos[i], out var j) ? j : (map[pos[i]] = i);
        }
        else for (var i = 0; i < pos.Length; i++) id[i] = i;
        var directed = new Dictionary<(int, int), int>();
        for (var t = 0; t < idx.Length; t += 3)
            for (var e = 0; e < 3; e++)
            {
                var key = (id[idx[t + e]], id[idx[t + (e + 1) % 3]]);
                Assert.NotEqual(key.Item1, key.Item2);
                directed[key] = directed.GetValueOrDefault(key) + 1;
            }
        foreach (var ((a, b), n) in directed)
        {
            Assert.True(n == 1, $"edge {a}->{b} is used {n} times in one direction");
            Assert.True(directed.ContainsKey((b, a)), $"edge {a}->{b} has no opposite: the surface is open");
        }
    }

    /// <summary>The analytic geometry source behind the mesher's seam.</summary>
    internal sealed class Analytic : BodyMesher.IPartBaker
    {
        private readonly Dictionary<(string, int), float> _jointS;
        public Analytic(Dictionary<(string, int), float> jointS) => _jointS = jointS;

        public Shape Bake(PartDef part, float cell, bool detail) => part switch
        {
            BlobDef b => new SphereShape(b, b.Center, b.Radii.X, flat: false),
            FacetDef f => new SphereShape(f, f.Center, f.Radius, flat: true),
            SlabDef s => new BoxShape(s, s.Center, s.Half),
            LoftDef l => new CapsuleShape(l, l.Ctrl[0], l.Ctrl[^1], l.Prof[0].A),
            _ => throw new NotSupportedException(part.GetType().Name),
        };

        public float JointS(string boneId, int ctrlIndex) => _jointS[(boneId, ctrlIndex)];
    }

    internal sealed class SphereShape : Shape
    {
        private readonly Vector3 _c; private readonly float _r; private readonly bool _flat;
        public SphereShape(PartDef def, Vector3 c, float r, bool flat) : base(def) { _c = c; _r = r; _flat = flat; }
        public override Aabb Bounds => new(_c - new Vector3(_r, _r, _r), new Vector3(2 * _r, 2 * _r, 2 * _r));
        public override float MinThickness => _r;
        public override float MaxRadius => _r;
        public override bool Flat => _flat;
        public override float Distance(Vector3 p) => (p - _c).Length() - _r;
        public override PartLocal Local(Vector3 p)
        {
            var l = (p - _c) / _r;
            return new PartLocal((l.Y + 1f) * 0.5f, float.NaN, 0f, l.Y, l, MathF.Sqrt(l.Y * l.Y + l.Z * l.Z));
        }
        public override PartMesh Emit(float cell, int ringMin, int ringMax, float ringScale)
        {
            const int lon = 16, lat = 10;
            var m = new PartMesh { Flat = _flat };
            void Add(Vector3 dir) { var p = _c + dir * _r; m.Positions.Add(p); m.Normals.Add(dir); m.Locals.Add(Local(p)); }
            Add(Vector3.Up);
            for (var i = 1; i < lat; i++)
                for (var j = 0; j < lon; j++)
                {
                    var th = Math.PI * i / lat; var ph = 2 * Math.PI * j / lon;
                    Add(new Vector3((float)(Math.Sin(th) * Math.Cos(ph)), (float)Math.Cos(th), (float)(Math.Sin(th) * Math.Sin(ph))));
                }
            Add(Vector3.Down);
            var bottom = m.Positions.Count - 1;
            int V(int i, int j) => 1 + (i - 1) * lon + (j % lon);
            void Tri(int a, int b, int c)
            {
                var n = (m.Positions[b] - m.Positions[a]).Cross(m.Positions[c] - m.Positions[a]);
                if (n.Dot((m.Positions[a] + m.Positions[b] + m.Positions[c]) / 3f - _c) < 0f) (b, c) = (c, b);
                m.Indices.Add(a); m.Indices.Add(b); m.Indices.Add(c);
            }
            for (var j = 0; j < lon; j++) Tri(0, V(1, j), V(1, j + 1));
            for (var i = 1; i < lat - 1; i++)
                for (var j = 0; j < lon; j++) { Tri(V(i, j), V(i + 1, j), V(i + 1, j + 1)); Tri(V(i, j), V(i + 1, j + 1), V(i, j + 1)); }
            for (var j = 0; j < lon; j++) Tri(bottom, V(lat - 1, j + 1), V(lat - 1, j));
            return m;
        }
    }

    internal sealed class BoxShape : Shape
    {
        private readonly Vector3 _c, _h;
        public BoxShape(PartDef def, Vector3 c, Vector3 h) : base(def) { _c = c; _h = h; }
        public override Aabb Bounds => new(_c - _h, 2 * _h);
        public override float MinThickness => Math.Min(_h.X, Math.Min(_h.Y, _h.Z));
        public override float MaxRadius => Math.Max(_h.X, Math.Max(_h.Y, _h.Z));
        public override bool Flat => false;
        public override float Distance(Vector3 p)
        {
            var q = (p - _c).Abs() - _h;
            return q.Max(Vector3.Zero).Length() + Math.Min(Math.Max(q.X, Math.Max(q.Y, q.Z)), 0f);
        }
        public override PartLocal Local(Vector3 p)
        {
            var l = (p - _c) / _h;
            return new PartLocal(float.NaN, float.NaN, 0f, float.NaN, l, MathF.Sqrt(l.Y * l.Y + l.Z * l.Z));
        }
        public override PartMesh Emit(float cell, int ringMin, int ringMax, float ringScale) => throw new NotSupportedException("boxes are MASS in these fixtures");
    }

    internal sealed class CapsuleShape : LoftShape
    {
        private readonly Vector3 _a, _b; private readonly float _r;
        public CapsuleShape(LoftDef def, Vector3 a, Vector3 b, float r) : base(def) { _a = a; _b = b; _r = r; }
        public override BoneSpline Spine => throw new NotSupportedException("the mesher reads SectionAt, never the spine");
        private float T(Vector3 p) { var ab = _b - _a; return Math.Clamp((p - _a).Dot(ab) / ab.LengthSquared(), 0f, 1f); }
        public override LoftSection SectionAt(float s)
        {
            var t = (_b - _a).Normalized();
            var n = t.Cross(Vector3.Forward).Length() > 0.1f ? t.Cross(Vector3.Forward).Normalized() : t.Cross(Vector3.Right).Normalized();
            return new LoftSection(_a.Lerp(_b, s), new Frame(t, n, t.Cross(n)), _r, _r);
        }
        public override Aabb Bounds { get { var mn = _a.Min(_b) - new Vector3(_r, _r, _r); return new Aabb(mn, _a.Max(_b) + new Vector3(_r, _r, _r) - mn); } }
        public override float MinThickness => _r;
        public override float MaxRadius => _r;
        public override bool Flat => false;
        public override float Distance(Vector3 p) => (p - _a.Lerp(_b, T(p))).Length() - _r;
        public override PartLocal Local(Vector3 p)
        {
            var t = T(p);
            var l = (p - _a.Lerp(_b, t)) / _r;
            return new PartLocal(t, t, 0f, 0f, l, MathF.Sqrt(l.Y * l.Y + l.Z * l.Z));
        }
        public override PartMesh Emit(float cell, int ringMin, int ringMax, float ringScale)
        {
            const int around = 12;
            var ax = (_b - _a).Normalized();
            var u = ax.Cross(Vector3.Forward).Length() > 0.1f ? ax.Cross(Vector3.Forward).Normalized() : ax.Cross(Vector3.Right).Normalized();
            var w = ax.Cross(u);
            var m = new PartMesh();
            void Add(Vector3 p, Vector3 n) { m.Positions.Add(p); m.Normals.Add(n); m.Locals.Add(Local(p)); }
            var lats = new[] { -3, -2, -1, 0, 0, 1, 2, 3 };
            Add(_a - ax * _r, -ax);
            for (var li = 0; li < lats.Length; li++)
            {
                var phi = lats[li] * Math.PI / 8;
                var centre = li < 4 ? _a : _b;
                for (var j = 0; j < around; j++)
                {
                    var th = 2 * Math.PI * j / around;
                    var radial = u * (float)Math.Cos(th) + w * (float)Math.Sin(th);
                    var n = radial * (float)Math.Cos(phi) + ax * (float)Math.Sin(phi);
                    Add(centre + n * _r, n);
                }
            }
            Add(_b + ax * _r, ax);
            var last = m.Positions.Count - 1;
            int V(int ring, int j) => 1 + ring * around + (j % around);
            void Tri(int a, int b, int c)
            {
                var cen = (m.Positions[a] + m.Positions[b] + m.Positions[c]) / 3f;
                var n = (m.Positions[b] - m.Positions[a]).Cross(m.Positions[c] - m.Positions[a]);
                if (n.Dot(cen - _a.Lerp(_b, T(cen))) < 0f) (b, c) = (c, b);
                m.Indices.Add(a); m.Indices.Add(b); m.Indices.Add(c);
            }
            for (var j = 0; j < around; j++) Tri(0, V(0, j), V(0, j + 1));
            for (var ring = 0; ring < lats.Length - 1; ring++)
                for (var j = 0; j < around; j++) { Tri(V(ring, j), V(ring + 1, j), V(ring + 1, j + 1)); Tri(V(ring, j), V(ring + 1, j + 1), V(ring, j + 1)); }
            for (var j = 0; j < around; j++) Tri(last, V(lats.Length - 1, j + 1), V(lats.Length - 1, j));
            return m;
        }
    }
}
