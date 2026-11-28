using Game1.Godot;
using Godot;
using Xunit;
using static Game1.Godot.BodyGeometry;

namespace Game1.Visual.Tests;

/// <summary>
/// BODY GEOMETRY HELD TO GEOMETRY (spec 9.1 BodyGeometryTests; spec 3.2, 3.3, 3.5, 3.6).
///
/// The mesher (W1c) consumes these distance functions blind: it trusts their sign, their units and the frame
/// they are evaluated in. So every expectation below is stated in terms that do not run through the code
/// under test: a sphere's distance is |p - c| - r, a box corner's is the distance to the rounded corner, a
/// capsule's is the distance to its axis less its radius, a quarter circle is pi/2 long, a tube around a
/// circular arc contains exactly the points within r of the arc, a closed outward mesh has every directed
/// edge once and a positive signed volume, and a mirror image is a mirror image. Where a generator's output
/// is checked against a formula, the formula is the spec's own, restated here from its text with the one
/// seed stream (StableSeed, wave 0), never read back from BodyGeometry.
///
/// Every sampled test also counts what it checked and demands both outcomes where a sign is at stake, so a
/// suite that silently checked nothing, or only points that were trivially outside, turns red.
/// </summary>
public class BodyGeometryTests
{
    private static readonly IReadOnlyDictionary<string, BoneSpline> NoBones = new Dictionary<string, BoneSpline>(StringComparer.Ordinal);

    // ---- builders ---------------------------------------------------------------------------------------

    private static Vector3 V(float x, float y, float z = 0f) => new(x, y, z);

    private static Vector3 Mz(Vector3 v) => new(v.X, v.Y, -v.Z);

    private static LoftDef OwnLoft(string id, Vector3[] ctrl, ProfileKey[] prof, CapKind cs = CapKind.Round, CapKind ce = CapKind.Round,
                                   FrameMode frame = FrameMode.Sagittal, Vector3? rf = null, SagKey[]? sag = null, float superN = 2f,
                                   float flare = 0f)
        => (LoftDef)BodyRules.ToDef(new BodyConfig.LoftSpec
        {
            Id = id, Swatch = "s", Rides = "root", Ctrl = ctrl, Prof = prof, CapStart = cs, CapEnd = ce, Frame = frame, Ref = rf,
            Sag = sag ?? [], SuperN = superN, Flare = flare,
        }, _ => null);

    private static BoneDef Bone(string id, Vector3[] ctrl, FrameMode frame = FrameMode.Sagittal, int[]? joints = null, Vector3? rf = null)
        => new(id, BoneRole.Spine, null, 0, ctrl, joints ?? Enumerable.Range(0, ctrl.Length - 1).ToArray(), frame, rf ?? V(1f, 0f), null, null, null);

    private static LoftDef BoneLoft(string id, BoneDef bone, ProfileKey[] prof, (float, float) span, CapKind cs = CapKind.Round, CapKind ce = CapKind.Round)
        => (LoftDef)BodyRules.ToDef(new BodyConfig.LoftSpec
        {
            Id = id, Swatch = "s", Bone = bone.Id, Span = span, Prof = prof, CapStart = cs, CapEnd = ce,
        }, b => b == bone.Id ? bone : null);

    private static BlobDef Blob(string id, Vector3 c, Vector3 r, Vector3 rotDeg = default, float e = 2f)
        => (BlobDef)BodyRules.ToDef(new BodyConfig.BlobSpec { Id = id, Swatch = "s", Rides = "root", Center = c, Radii = r, Rot = rotDeg, E = e }, _ => null);

    private static SlabDef Slab(string id, Vector3 c, Vector3 half, float bevel, float taper = 0f, Vector3 rotDeg = default)
        => (SlabDef)BodyRules.ToDef(new BodyConfig.SlabSpec { Id = id, Swatch = "s", Rides = "root", Center = c, Half = half, Bevel = bevel, Taper = taper, Rot = rotDeg }, _ => null);

    private static FacetDef Facet(string id, Vector3 c, int sides, float radius, float hd, float tipTop = 0f, float tipBot = 0f, float jitter = 0f, Vector3 rotDeg = default)
        => (FacetDef)BodyRules.ToDef(new BodyConfig.FacetSpec
        {
            Id = id, Swatch = "s", Rides = "root", Center = c, Sides = sides, Radius = radius, HalfDepth = hd, TipTop = tipTop, TipBottom = tipBot,
            Jitter = jitter, Rot = rotDeg,
        }, _ => null);

    /// <summary>The drake wing of spec 2.9 (inferno_drake, "W wing.R spars=..."), with a sag added so the
    /// sag path is exercised.</summary>
    private static MembraneDef Wing(string id = "wing.R", float sag = 0.02f, int scallops = 4, float depth = 0.03f)
        => (MembraneDef)BodyRules.ToDef(new BodyConfig.MembraneSpec
        {
            Id = id, Swatch = "s", Rides = "wing.R.0", Thickness = 0.008f, ScallopCount = scallops, ScallopDepth = depth, Sag = sag,
            Spars =
            [
                [V(.10f, .58f, .08f), V(0f, .78f, .20f), V(-.10f, .96f, .30f)],
                [V(0f, .78f, .20f), V(-.20f, .90f, .34f)],
                [V(0f, .78f, .20f), V(-.26f, .78f, .36f)],
                [V(0f, .78f, .20f), V(-.26f, .64f, .34f)],
                [V(0f, .78f, .20f), V(-.20f, .54f, .26f)],
                [V(.10f, .58f, .08f), V(-.06f, .50f, .10f)],
            ],
        }, _ => null);

    private static Shape Bake(PartDef d, float cell = 0.02f, bool detail = false, IReadOnlyDictionary<string, BoneSpline>? bones = null)
        => BodyGeometry.Bake(d, bones ?? NoBones, cell, detail);

    private static Dictionary<string, BoneSpline> Splines(params BoneDef[] bones)
        => bones.ToDictionary(b => b.Id, b => new BoneSpline(b.Ctrl, b.Frame, b.RmfRef), StringComparer.Ordinal);

    /// <summary>A deterministic sampler for test points (the one seed stream; never System.Random, whose
    /// sequence is not promised across runtimes).</summary>
    private sealed class Sampler(string key)
    {
        private StableSeed _s = new(key);
        public float Range(float lo, float hi) => _s.Range(lo, hi);
        public Vector3 In(Vector3 lo, Vector3 hi) => new(Range(lo.X, hi.X), Range(lo.Y, hi.Y), Range(lo.Z, hi.Z));
    }

    // ---- 3.2 splines --------------------------------------------------------------------------------------

    [Fact]
    public void TwoControlPointsAreTheStraightSegmentAtArcLength()
    {
        var a = V(0.1f, 0.2f, -0.3f);
        var b = V(1.1f, 0.7f, 0.4f);
        var sp = new BoneSpline([a, b], FrameMode.Rmf, V(0f, 1f));
        Assert.Equal(a.DistanceTo(b), sp.Length, 5);
        for (var k = 0; k <= 20; k++)
        {
            var s = k / 20f;
            Assert.True(sp.PointAt(s).DistanceTo(a.Lerp(b, s)) < 1e-5f, $"s={s}");
            Assert.True(sp.TangentAt(s).DistanceTo((b - a).Normalized()) < 1e-5f, $"tangent at s={s}");
        }
        Assert.Equal(0f, sp.CtrlS(0));
        Assert.Equal(1f, sp.CtrlS(1), 6);
    }

    [Fact]
    public void QuarterCircleIsHalfPiLongAndArcLengthParameterised()
    {
        // Nine points on the unit quarter circle: the centripetal spline through them is a circle to about
        // 1e-4, so its length is pi/2 and the point at s is the point at angle s * 90 degrees.
        var ctrl = Enumerable.Range(0, 9).Select(i => V(MathF.Cos(i * MathF.PI / 16f), MathF.Sin(i * MathF.PI / 16f))).ToArray();
        var sp = new BoneSpline(ctrl, FrameMode.Sagittal, V(1f, 0f));
        Assert.InRange(sp.Length, MathF.PI / 2f - 1e-3f, MathF.PI / 2f + 1e-3f);
        foreach (var s in new[] { 0.1f, 0.25f, 0.5f, 0.8f })
        {
            var ang = s * MathF.PI / 2f;
            var d = sp.PointAt(s).DistanceTo(V(MathF.Cos(ang), MathF.Sin(ang)));
            Assert.True(d < 1e-3f, $"s={s}: {d}");
        }
    }

    [Fact]
    public void ArcLengthSpacingDeviationIsUnderFivePercent()
    {
        // Spec 9.1: rings are evenly spaced by arc length. The control polygon is deliberately uneven
        // (segments 0.21, 0.37, 0.61, 0.76), so an index-parameterised spline would space its samples in the
        // same uneven ratios.
        var ctrl = new[] { V(0f, 0f), V(0.05f, 0.2f, 0f), V(0.4f, 0.3f, 0.1f), V(0.5f, 0.9f, 0.1f), V(1.2f, 1.0f, -0.2f) };
        var sp = new BoneSpline(ctrl, FrameMode.Rmf, V(1f, 0f));
        var n = 24;
        var chords = Enumerable.Range(0, n).Select(k => sp.PointAt(k / (float)n).DistanceTo(sp.PointAt((k + 1) / (float)n))).ToArray();
        var mean = chords.Average();
        Assert.All(chords, c => Assert.True(MathF.Abs(c - mean) / mean < 0.05f, $"chord {c} vs mean {mean}"));

        // The same through a baked loft: its section centres (no sag) at even s are evenly spaced too.
        var loft = (LoftShape)Bake(OwnLoft("l", ctrl, [new(0f, 0.05f, 0.05f), new(1f, 0.05f, 0.05f)], frame: FrameMode.Rmf), cell: 0.02f);
        var lc = Enumerable.Range(0, n).Select(k => loft.SectionAt(k / (float)n).Center.DistanceTo(loft.SectionAt((k + 1) / (float)n).Center)).ToArray();
        var lm = lc.Average();
        Assert.All(lc, c => Assert.True(MathF.Abs(c - lm) / lm < 0.05f, $"loft chord {c} vs mean {lm}"));
    }

    [Fact]
    public void ControlPointsSitAtTheirCtrlS()
    {
        // The spline interpolates its control points, so the point at CtrlS(i) is control point i.
        var ctrl = new[] { V(0f, 0.4f), V(0.012f, 0.66f, 0.355f), V(0.03f, 0.54f, 0.375f), V(0.085f, 0.315f, 0.392f), V(0.10f, 0.265f, 0.40f) };
        var sp = new BoneSpline(ctrl, FrameMode.Rmf, V(1f, 0f));
        var prev = -1f;
        for (var i = 0; i < ctrl.Length; i++)
        {
            var s = sp.CtrlS(i);
            Assert.True(s > prev, "CtrlS is increasing");
            prev = s;
            Assert.True(sp.PointAt(s).DistanceTo(ctrl[i]) < 1e-4f, $"ctrl {i}");
        }
        Assert.Equal(0f, sp.CtrlS(0));
        Assert.Equal(1f, sp.CtrlS(ctrl.Length - 1), 6);
        // Collinear, evenly spaced points: the joint fraction is exactly i / (n - 1).
        var line = new BoneSpline([V(0f, 0f), V(1f, 0f), V(2f, 0f), V(3f, 0f)], FrameMode.Sagittal, V(1f, 0f));
        Assert.Equal(1f / 3f, line.CtrlS(1), 4);
        Assert.Equal(2f / 3f, line.CtrlS(2), 4);
        Assert.Equal(3f, line.Length, 4);
        Assert.Equal(3 * 32 + 1, line.ToPolyCurve().Count);   // 32 samples per span plus the last point
        Assert.True(line.ToPolyCurve().Pts[^1].DistanceTo(V(3f, 0f)) < 1e-6f);
    }

    [Fact]
    public void MonotoneCubicNeverOvershoots()
    {
        // Random key sets: between two keys the profile stays inside their range, and it passes through
        // every key. A plain Catmull-Rom or unclamped Hermite overshoots at every local extremum.
        var rng = new Sampler("BodyGeometryTests:monotone");
        var checkedPoints = 0;
        var extrema = 0;
        for (var trial = 0; trial < 200; trial++)
        {
            var n = 3 + (int)rng.Range(0f, 5f);
            var xs = Enumerable.Range(0, n).Select(_ => rng.Range(0f, 1f)).OrderBy(x => x).ToArray();
            for (var i = 1; i < n; i++) if (xs[i] - xs[i - 1] < 0.02f) xs[i] = xs[i - 1] + 0.02f;
            var ys = Enumerable.Range(0, n).Select(_ => rng.Range(0.01f, 0.5f)).ToArray();
            for (var i = 1; i < n - 1; i++) if ((ys[i] - ys[i - 1]) * (ys[i + 1] - ys[i]) < 0) extrema++;
            for (var i = 0; i < n; i++) Assert.Equal(ys[i], Profile.Monotone(xs, ys, xs[i]), 5);
            for (var i = 0; i < n - 1; i++)
            {
                var lo = MathF.Min(ys[i], ys[i + 1]) - 1e-6f;
                var hi = MathF.Max(ys[i], ys[i + 1]) + 1e-6f;
                for (var k = 1; k < 40; k++)
                {
                    var x = xs[i] + (xs[i + 1] - xs[i]) * k / 40f;
                    Assert.InRange(Profile.Monotone(xs, ys, x), lo, hi);
                    checkedPoints++;
                }
            }
        }
        Assert.True(checkedPoints > 20000, $"checked {checkedPoints}");
        Assert.True(extrema > 100, $"only {extrema} interior extrema: the trials would not catch an overshoot");

        // Through a loft: a profile with a sharp peak stays within its keys at every section.
        ProfileKey[] prof = [new(0f, 0.05f, 0.05f), new(0.3f, 0.25f, 0.05f), new(0.35f, 0.05f, 0.05f), new(1f, 0.2f, 0.05f)];
        var loft = (LoftShape)Bake(OwnLoft("peak", [V(0f, 0f), V(0.5f, 0f), V(1f, 0f)], prof, frame: FrameMode.Rmf, rf: V(0f, 1f)));
        for (var k = 0; k <= 400; k++)
        {
            var s = k / 400f;
            var a = loft.SectionAt(s).A;
            var i = s < 0.3f ? 0 : s < 0.35f ? 1 : 2;
            Assert.InRange(a, MathF.Min(prof[i].A, prof[i + 1].A) - 1e-5f, MathF.Max(prof[i].A, prof[i + 1].A) + 1e-5f);
        }
    }

    [Fact]
    public void RmfFramesAreOrthonormalAndDoNotFlipOnAHelix()
    {
        // Three turns of a helix about +Y (radius 0.3, rise 0.2 per turn). A rotation-minimising frame has no
        // rotation about the tangent: dN . B = 0. Frenet's frame rotates at the torsion (0.35 per unit length
        // here) and a projected fixed reference far faster, so this is what makes the frame an RMF.
        var ctrl = Enumerable.Range(0, 37).Select(i =>
        {
            var t = i * MathF.Tau / 12f;
            return V(0.3f * MathF.Cos(t), 0.2f * t / MathF.Tau, 0.3f * MathF.Sin(t));
        }).ToArray();
        var sp = new BoneSpline(ctrl, FrameMode.Rmf, V(1f, 0f));
        var n = 2000;
        var prev = sp.FrameAt(0f);
        var maxTwist = 0f;
        for (var k = 0; k <= n; k++)
        {
            var s = k / (float)n;
            var f = sp.FrameAt(s);
            Assert.Equal(1f, f.T.Length(), 4);
            Assert.Equal(1f, f.N.Length(), 4);
            Assert.Equal(1f, f.B.Length(), 4);
            Assert.True(MathF.Abs(f.T.Dot(f.N)) < 1e-4f && MathF.Abs(f.T.Dot(f.B)) < 1e-4f && MathF.Abs(f.N.Dot(f.B)) < 1e-4f, $"orthogonal at {s}");
            Assert.True(f.T.Cross(f.N).DistanceTo(f.B) < 1e-4f, $"right-handed at {s}");
            if (k > 0)
            {
                Assert.True(f.N.Dot(prev.N) > 0.99f, $"N flipped at s={s}");
                var arc = sp.Length / n;
                maxTwist = MathF.Max(maxTwist, MathF.Abs((f.N - prev.N).Dot(prev.B)) / arc);
            }
            prev = f;
        }
        Assert.True(maxTwist < 0.05f, $"N twists about T at {maxTwist} rad per unit length; an RMF does not");
    }

    [Fact]
    public void SagittalFramesOfMirroredBonesMirror()
    {
        // A mirror maps T and N as polar vectors and B = T x N as an axial one: T' = M T, N' = M N, B' = -M B.
        var ctrl = new[] { V(0.10f, 0.50f, 0.20f), V(0.20f, 0.40f, 0.30f), V(0.35f, 0.20f, 0.32f), V(0.36f, 0.05f, 0.30f) };
        foreach (var mode in new[] { FrameMode.Sagittal, FrameMode.Rmf })
        {
            var rf = V(0.3f, 0.2f, 0.9f);
            var a = new BoneSpline(ctrl, mode, rf);
            var b = new BoneSpline(ctrl.Select(Mz).ToArray(), mode, Mz(rf));
            for (var k = 0; k <= 50; k++)
            {
                var s = k / 50f;
                var fa = a.FrameAt(s);
                var fb = b.FrameAt(s);
                Assert.True(b.PointAt(s).DistanceTo(Mz(a.PointAt(s))) < 1e-6f, $"{mode} point {s}");
                Assert.True(fb.T.DistanceTo(Mz(fa.T)) < 1e-6f, $"{mode} T {s}");
                Assert.True(fb.N.DistanceTo(Mz(fa.N)) < 1e-6f, $"{mode} N {s}");
                Assert.True(fb.B.DistanceTo(-Mz(fa.B)) < 1e-6f, $"{mode} B {s}");
            }
        }
        // The sagittal N is Z x T: it never leans laterally, and a forward-running torso's N is up (the
        // dorsal side is cos theta = 1, spec 3.2).
        var torso = new BoneSpline([V(-0.34f, 0.78f), V(0.04f, 0.765f), V(0.32f, 0.80f)], FrameMode.Sagittal, V(1f, 0f));
        for (var k = 0; k <= 10; k++)
        {
            var f = torso.FrameAt(k / 10f);
            Assert.Equal(0f, f.N.Z, 6);
            Assert.True(f.N.Y > 0.95f, "dorsal N");
        }
        Assert.True(Bake(OwnLoft("torso", [V(0f, 0.5f), V(1f, 0.5f)], [new(0f, 0.1f, 0.1f), new(1f, 0.1f, 0.1f)])).Local(V(0.5f, 0.58f)).CosTheta > 0.999f);
    }

    // ---- 3.3 distance functions ---------------------------------------------------------------------------

    [Fact]
    public void StraightTaperedLoftSignMatchesBruteForceSections()
    {
        // A loft along +X (collinear, evenly spaced control points, so s is x), sagittal (N = +Y, B = +Z),
        // a linear taper from (a 0.2, b 0.1) to (0.1, 0.06), flat ends. Its sections are the ellipses
        // (y - .5)^2 / a(x)^2 + z^2 / b(x)^2 <= 1 in the planes x = const, and nothing lies past its ends.
        var loft = Bake(OwnLoft("taper", [V(0f, 0.5f), V(0.5f, 0.5f), V(1f, 0.5f)], [new(0f, 0.2f, 0.1f), new(1f, 0.1f, 0.06f)],
                                CapKind.Flat, CapKind.Flat));
        var rng = new Sampler("BodyGeometryTests:taper");
        int inside = 0, outside = 0;
        for (var tries = 0; inside + outside < 2000 && tries < 10000; tries++)
        {
            var p = rng.In(V(-0.2f, 0.2f, -0.2f), V(1.2f, 0.8f, 0.2f));
            float a = 0.2f - 0.1f * p.X, b = 0.1f - 0.04f * p.X;
            var inPlane = p.X >= 0f && p.X <= 1f;
            var k = MathF.Sqrt((p.Y - 0.5f) * (p.Y - 0.5f) / (a * a) + p.Z * p.Z / (b * b));
            if (MathF.Abs(k - 1f) < 0.03f || MathF.Abs(p.X) < 0.005f || MathF.Abs(p.X - 1f) < 0.005f) continue;
            var expectInside = inPlane && k < 1f;
            var d = loft.Distance(p);
            Assert.True(expectInside ? d < 0f : d > 0f, $"p={p} k={k} d={d}");
            if (expectInside) inside++; else outside++;
        }
        Assert.True(inside >= 200 && outside >= 200 && inside + outside == 2000, $"inside {inside}, outside {outside}");
    }

    [Fact]
    public void CurvedTubeSignMatchesTheDistanceToItsArc()
    {
        // A constant-radius tube (r 0.12) around the unit quarter circle in the XY plane, flat ends. A point is
        // inside iff its angle lies within the arc and its distance to the circle is below r.
        var ctrl = Enumerable.Range(0, 9).Select(i => V(MathF.Cos(i * MathF.PI / 16f), MathF.Sin(i * MathF.PI / 16f))).ToArray();
        const float r = 0.12f;
        var tube = Bake(OwnLoft("tube", ctrl, [new(0f, r, r), new(1f, r, r)], CapKind.Flat, CapKind.Flat));
        var rng = new Sampler("BodyGeometryTests:tube");
        int inside = 0, outside = 0;
        for (var tries = 0; inside + outside < 2000 && tries < 10000; tries++)
        {
            var phi = rng.Range(-0.3f, MathF.PI / 2f + 0.3f);
            var rho = rng.Range(0.8f, 1.2f);
            var p = V(rho * MathF.Cos(phi), rho * MathF.Sin(phi), rng.Range(-0.2f, 0.2f));
            var dc = MathF.Sqrt((rho - 1f) * (rho - 1f) + p.Z * p.Z);
            if (MathF.Abs(dc - r) < 0.01f || MathF.Abs(phi) < 0.02f || MathF.Abs(phi - MathF.PI / 2f) < 0.02f) continue;
            var expectInside = phi > 0f && phi < MathF.PI / 2f && dc < r;
            var d = tube.Distance(p);
            Assert.True(expectInside ? d < 0f : d > 0f, $"phi={phi} rho={rho} z={p.Z} d={d}");
            if (expectInside) inside++; else outside++;
        }
        Assert.True(inside >= 200 && outside >= 200 && inside + outside == 2000, $"inside {inside}, outside {outside}");
    }

    [Fact]
    public void LoftAxisAIsNAndAxisBIsB()
    {
        // Spec 3.2: a loft's a axis is N and its b axis is B. On a sagittal loft along +X, N is +Y and B is +Z.
        // IQ's bound is exact on the section axes inside the section and in the surface band; further out the
        // ring ball joints make it a lower bound (spec 3.3), so only the sign is held there.
        var loft = Bake(OwnLoft("ab", [V(0f, 0.5f), V(0.5f, 0.5f), V(1f, 0.5f)], [new(0f, 0.2f, 0.1f), new(1f, 0.2f, 0.1f)]));
        Assert.Equal(-0.05f, loft.Distance(V(0.43f, 0.65f)), 4);        // 0.15 above the spine, a = 0.2
        Assert.Equal(-0.05f, loft.Distance(V(0.43f, 0.5f, 0.05f)), 4);  // 0.05 aside, b = 0.1
        Assert.Equal(0.001f, loft.Distance(V(0.43f, 0.701f)), 4);
        Assert.Equal(0.001f, loft.Distance(V(0.43f, 0.5f, 0.101f)), 4);
        Assert.True(loft.Distance(V(0.5f, 0.8f)) > 0f);
        Assert.True(loft.Distance(V(0.5f, 0.69f)) < 0f);
        Assert.True(loft.Distance(V(0.5f, 0.5f, 0.11f)) > 0f);
        Assert.Equal(1f, loft.Local(V(0.5f, 0.6f)).CosTheta, 4);
        Assert.Equal(-1f, loft.Local(V(0.5f, 0.4f)).CosTheta, 4);
        Assert.Equal(0f, loft.Local(V(0.5f, 0.5f, 0.05f)).CosTheta, 4);
    }

    [Fact]
    public void FlatBasedDomeIsNonNegativeBelowItsBase()
    {
        // P2 (spec 3.3, 9.1). slime_green's dome profile on a vertical 4-point spine, flat base at y = 0.
        // Interior joint balls longer than their segment, or a rounded flat cap, would reach below the base.
        ProfileKey[] prof = [new(0f, .335f, .335f), new(.35f, .335f, .335f), new(.75f, .326f, .326f), new(1f, .31f, .31f)];
        var dome = Bake(OwnLoft("dome", [V(0f, 0f), V(0f, 0.15f), V(0f, 0.3f), V(0f, 0.45f)], prof, CapKind.Flat, CapKind.Round,
                                FrameMode.Rmf, V(1f, 0f)));
        var n = 0;
        foreach (var y in new[] { -1e-3f, -0.01f, -0.05f, -0.2f })
            for (var x = -0.6f; x <= 0.6f; x += 0.03f)
                for (var z = -0.6f; z <= 0.6f; z += 0.03f)
                {
                    Assert.True(dome.Distance(V(x, y, z)) >= 0f, $"F < 0 below the base at ({x}, {y}, {z})");
                    n++;
                }
        Assert.True(n > 6000);
        // Just above the base its nearest surface IS the base, 1e-3 away. This line used to demand < -0.3 (the
        // section radius), which pinned the step the wave-1 gate removed: a distance field reading -0.335 a
        // thousandth above a surface it reads +0.001 a thousandth below (spec 3.3; FlatEndPlaneBounds... below).
        Assert.Equal(-1e-3f, dome.Distance(V(0f, 1e-3f)), 5);
        Assert.True(dome.Distance(V(0f, 0.2f)) < -0.19f, "the dome is solid well above its base");
        Assert.True(dome.Distance(V(0.3f, 0.02f, 0.1f)) < 0f, "and out to its rim");
    }

    [Fact]
    public void FlatEndPlaneBoundsTheInsideAsWellAsTheOutside()
    {
        // A flat-ended straight cylinder (radius 0.15 along +X from x 0 to 1 at y 0.5) is the section disc
        // intersected with the slab 0 <= x <= 1, so near either end plane its distance is exact and continuous:
        // inside it is max(rho - R, -min(x, 1 - x)), and just past a plane within the section it is the depth past
        // that plane. The wave-1 gate found the inside reading only the section (-0.15 on the axis one hair behind
        // the plane, +eps one hair past it), a step that Newton cannot converge onto (spec 3.3, 3.4). The circle
        // makes IQ's section bound exact (rho - R), so every expectation here is plain geometry.
        const float R = 0.15f;
        var cyl = Bake(OwnLoft("cyl", [V(0f, 0.5f), V(0.5f, 0.5f), V(1f, 0.5f)], [new(0f, R, R), new(1f, R, R)],
                               CapKind.Flat, CapKind.Flat));
        static float Exact(Vector3 p)
        {
            var rho = MathF.Sqrt((p.Y - 0.5f) * (p.Y - 0.5f) + p.Z * p.Z);
            return MathF.Max(rho - 0.15f, MathF.Max(-p.X, p.X - 1f));
        }
        foreach (var p in new[] { V(0.999f, 0.5f), V(0.001f, 0.5f), V(0.995f, 0.6f, 0.05f), V(0.004f, 0.42f, -0.06f),
                                  V(0.99f, 0.5f, 0.145f), V(0.5f, 0.5f, 0.14f), V(1.01f, 0.5f), V(-0.02f, 0.55f, 0.05f) })
            Assert.True(MathF.Abs(cyl.Distance(p) - Exact(p)) < 2e-5f, $"at {p}: {cyl.Distance(p)}, exact {Exact(p)}");

        // Continuity across both planes over the whole section disc: the field may change by at most the distance
        // the point moved (1-Lipschitz), 2 eps, so no step of any size survives.
        const float eps = 1e-4f;
        var n = 0;
        for (var y = 0.36f; y <= 0.64f; y += 0.02f)
            for (var z = -0.14f; z <= 0.14f; z += 0.02f)
            {
                if ((y - 0.5f) * (y - 0.5f) + z * z > 0.14f * 0.14f) continue;
                foreach (var x0 in new[] { 0f, 1f })
                {
                    var jump = MathF.Abs(cyl.Distance(V(x0 + eps, y, z)) - cyl.Distance(V(x0 - eps, y, z)));
                    Assert.True(jump <= 2f * eps + 1e-6f, $"field steps by {jump} across the plane x = {x0} at y {y}, z {z}");
                    n++;
                }
            }
        Assert.True(n > 200, $"checked {n} crossings");
    }

    [Fact]
    public void CapsuleDistanceIsExactWhereTheBoundIsExact()
    {
        // A straight loft of constant radius with round caps is a capsule: distance = |p - axis segment| - r.
        // IQ's bound is exact inside the sections, on the surface band and on the spherical end caps; off the
        // surface beside the body the interior ball joints make it a lower bound, so there only the sign is held.
        const float r = 0.1f;
        var cap = Bake(OwnLoft("capsule", [V(0f, 0f), V(1f, 0f)], [new(0f, r, r), new(1f, r, r)], frame: FrameMode.Rmf, rf: V(0f, 1f)));
        static float Exact(Vector3 p)
        {
            var t = Math.Clamp(p.X, 0f, 1f);
            return p.DistanceTo(V(t, 0f)) - 0.1f;
        }
        foreach (var p in new[] { V(1.3f, 0f), V(-0.25f, 0f), V(1.2f, 0.2f), V(-0.1f, -0.05f, 0.12f), V(1.05f, 0.03f, -0.02f) })
            Assert.True(MathF.Abs(cap.Distance(p) - Exact(p)) < 1e-5f, $"end cap at {p}: {cap.Distance(p)} vs {Exact(p)}");
        foreach (var p in new[] { V(0.37f, 0.03f, 0.04f), V(0.5f, 0f), V(0.81f, -0.07f, 0.01f), V(0.43f, 0.101f), V(0.66f, 0f, -0.1005f) })
            Assert.True(MathF.Abs(cap.Distance(p) - Exact(p)) < 1e-5f, $"body at {p}: {cap.Distance(p)} vs {Exact(p)}");
        var rng = new Sampler("BodyGeometryTests:capsule");
        int inside = 0, outside = 0;
        for (var i = 0; i < 2000; i++)
        {
            var p = rng.In(V(-0.3f, -0.3f, -0.3f), V(1.3f, 0.3f, 0.3f));
            var e = Exact(p);
            if (MathF.Abs(e) < 1e-3f) continue;
            Assert.True(MathF.Sign(cap.Distance(p)) == MathF.Sign(e), $"sign at {p}");
            if (e < 0f) inside++; else outside++;
        }
        Assert.True(inside >= 50 && outside >= 500, $"inside {inside}, outside {outside}");
    }

    [Fact]
    public void SphereDistanceIsExact()
    {
        var c = V(0.2f, 0.7f, -0.1f);
        var sphere = Bake(Blob("ball", c, V(0.5f, 0.5f, 0.5f), V(20f, -35f, 60f)));
        var rng = new Sampler("BodyGeometryTests:sphere");
        for (var i = 0; i < 500; i++)
        {
            var p = rng.In(V(-1.5f, -1f, -1.5f), V(1.5f, 2f, 1.5f));
            Assert.True(MathF.Abs(sphere.Distance(p) - (p.DistanceTo(c) - 0.5f)) < 1e-5f, $"at {p}");
        }
        Assert.Equal(-0.5f, sphere.Distance(c), 5);
    }

    [Fact]
    public void EllipsoidAndSuperellipsoidAxisDistancesAreExact()
    {
        // rot (0, 0, 90): local +X turns onto world +Y, local +Y onto world -X.
        var c = V(0f, 1f);
        var ell = Bake(Blob("ell", c, V(0.3f, 0.2f, 0.1f), V(0f, 0f, 90f)));
        Assert.Equal(0.2f, ell.Distance(c + V(0f, 0.5f)), 4);   // along local x: 0.5 - 0.3
        Assert.Equal(0.3f, ell.Distance(c + V(0.5f, 0f)), 4);   // along local -y: 0.5 - 0.2
        Assert.Equal(0.4f, ell.Distance(c + V(0f, 0f, 0.5f)), 4); // along local z: 0.5 - 0.1
        Assert.Equal(0.5f, ell.Local(c + V(0f, 0.15f)).L.X, 4);

        // e = 4, radius 0.2: on an axis (0.3/0.2 - 1) 0.2 = 0.1; at the cube corner (.2,.2,.2) the norm is
        // 3^(1/4), so (3^(1/4) - 1) 0.2; at the centre -0.2.
        var sup = Bake(Blob("sup", Vector3.Zero, V(0.2f, 0.2f, 0.2f), e: 4f));
        Assert.Equal(0.1f, sup.Distance(V(0.3f, 0f)), 5);
        Assert.Equal((MathF.Pow(3f, 0.25f) - 1f) * 0.2f, sup.Distance(V(0.2f, 0.2f, 0.2f)), 5);
        Assert.Equal(-0.2f, sup.Distance(Vector3.Zero), 5);
    }

    [Fact]
    public void BoxCornerFaceAndTaperDistancesAreExact()
    {
        var c = V(0f, 0.5f);
        var box = Bake(Slab("box", c, V(0.3f, 0.2f, 0.1f), 0.02f));
        Assert.Equal(0.1f, box.Distance(c + V(0f, 0.3f)), 5);                                  // 0.1 above the top face
        Assert.Equal(V(0.22f, 0.22f, 0.22f).Length() - 0.02f, box.Distance(c + V(0.5f, 0.4f, 0.3f)), 5); // to the rounded corner
        Assert.Equal(-0.1f, box.Distance(c), 5);                                                // the thinnest half
        var edge = 0.02f / MathF.Sqrt(2f);
        Assert.Equal(0f, box.Distance(c + V(0.28f + edge, 0.18f + edge)), 5);                  // on the rounded edge
        Assert.Equal(0.4f - 0.3f, Bake(Slab("rot", c, V(0.3f, 0.2f, 0.1f), 0.02f, 0f, V(0f, 90f, 0f))).Distance(c + V(0f, 0f, -0.4f)), 5);

        // Taper 0.5: x and z half extents scale by 1 - T at y = -h and 1 + T at y = +h, linearly between.
        var tap = Bake(Slab("tap", Vector3.Zero, V(0.3f, 0.2f, 0.1f), 0.02f, 0.5f));
        var fTop = 1f + 0.5f * ((0.17f / 0.2f + 1f) * 0.5f) * 2f - 0.5f;
        var fBot = 1f + 0.5f * ((-0.17f / 0.2f + 1f) * 0.5f) * 2f - 0.5f;
        Assert.Equal(0.5f - 0.3f * fTop, tap.Distance(V(0.5f, 0.17f)), 5);
        Assert.Equal(0.2f - 0.3f * fBot, tap.Distance(V(0.2f, -0.17f)), 5);
    }

    [Fact]
    public void FacetIsTheConvexHalfSpaceMaxOfItsPrism()
    {
        // A regular hexagonal prism of circumradius 1 and half depth 0.1: side planes at the apothem cos 30.
        var ap = MathF.Cos(MathF.PI / 6f);
        var hex = Bake(Facet("hex", Vector3.Zero, 6, 1f, 0.1f));
        Assert.Equal(2f * ap - ap, hex.Distance(V(2f, 0f)), 5);                             // toward a vertex
        Assert.Equal(2f - ap, hex.Distance(V(2f * ap, 0f, 2f * 0.5f)), 5);                  // along a face normal
        Assert.Equal(0.4f, hex.Distance(V(0f, 0.5f)), 5);                                    // above the top
        Assert.Equal(-0.1f, hex.Distance(Vector3.Zero), 5);
        // A tip of 0.3 on top: the pyramid face through the apothem point (ap, 0.1) and the apex (0, 0.4) has
        // the outward normal (0.3, ap) / |(0.3, ap)| in the (apothem, y) plane.
        var tip = Bake(Facet("tip", Vector3.Zero, 6, 1f, 0.1f, tipTop: 0.3f));
        var len = MathF.Sqrt(0.09f + ap * ap);
        var o = (0.3f * ap + ap * 0.1f) / len;
        Assert.Equal(ap * 0.5f / len - o, tip.Distance(V(0f, 0.5f)), 4);
        Assert.True(tip.Distance(V(0f, 0.39f)) < 0f && tip.Distance(V(0f, 0.41f)) > 0f, "apex at 0.4");
        Assert.True(hex.Flat);
    }

    [Fact]
    public void EverySdfIsFiniteEverywhere()
    {
        var shapes = AllShapes();
        var far = new[] { 0f, 1e3f, -1e3f, 1e10f, -1e10f, 1e30f, -1e30f, 3e38f, -3e38f, float.MaxValue, float.MinValue };
        var n = 0;
        foreach (var (name, s) in shapes)
        {
            foreach (var x in far)
                foreach (var y in new[] { 0f, 0.5f, x })
                {
                    var d = s.Distance(V(x, y, -x));
                    Assert.True(float.IsFinite(d), $"{name} at ({x}, {y}, {-x}) = {d}");
                    if (MathF.Abs(x) <= 1e10f)
                    {
                        var l = s.Local(V(x, y, -x));
                        Assert.True(float.IsFinite(l.S) && float.IsFinite(l.CosTheta) && float.IsFinite(l.RadialYZ), $"{name} local at {x}");
                    }
                    n++;
                }
            // A non-finite query takes the P3 sentinel, never NaN.
            foreach (var bad in new[] { V(float.NaN, 0f), V(float.PositiveInfinity, 0f), V(0f, float.NegativeInfinity, 1f) })
                Assert.Equal(1000f, s.Distance(bad));
        }
        Assert.True(n >= shapes.Count * far.Length * 3);
    }

    private static List<(string, Shape)> AllShapes()
    {
        var bone = Bone("arm.R", [V(0f, 0.8f, 0.31f), V(0.012f, 0.66f, 0.355f), V(0.03f, 0.54f, 0.375f), V(0.085f, 0.315f, 0.392f)], FrameMode.Rmf);
        return
        [
            ("loft", Bake(OwnLoft("l", [V(0f, 0f), V(0.2f, 0.3f, 0.1f), V(0.5f, 0.2f)], [new(0f, 0.1f, 0.05f), new(1f, 0.02f, 0.03f)], CapKind.Round, CapKind.Point,
                                   FrameMode.Rmf, V(0f, 1f), [new SagKey(0f, 0f), new SagKey(0.5f, -0.03f), new SagKey(1f, 0f)]))),
            ("boneLoft", Bake(BoneLoft("arm.R", bone, [new(0f, 0.078f, 0.078f), new(1f, 0.088f, 0.088f)], (0.1f, 0.9f), CapKind.Flat), bones: Splines(bone))),
            ("blob", Bake(Blob("b", V(0f, 0.5f), V(0.2f, 0.1f, 0.3f), V(10f, 20f, 30f)))),
            ("superblob", Bake(Blob("sb", V(0f, 0.5f), V(0.125f, 0.062f, 0.08f), V(0f, 0f, 0f), 2.6f))),
            ("slab", Bake(Slab("s", V(0f, 0.8f), V(0.13f, 0.16f, 0.07f), 0.035f, 0.28f, V(28f, 0f, -8f)))),
            ("facet", Bake(Facet("f", V(0.2f, 0.6f), 5, 0.1f, 0.03f, 0.07f, 0.02f, 0.2f, V(0f, 0f, -90f)))),
            ("membrane", Bake(Wing())),
        ];
    }

    // ---- 3.5 emitters ---------------------------------------------------------------------------------------

    /// <summary>
    /// A closed, outward, consistently wound mesh: after welding coincident positions (a facet duplicates its
    /// vertices for flat shading), every directed edge appears exactly once and its reverse exists, so every
    /// undirected edge is used exactly twice (spec 9.1); and the signed volume is positive, which is
    /// CCW-outward by the divergence theorem. Returns the volume.
    /// </summary>
    private static double AssertClosedOutward(PartMesh m, string what)
    {
        Assert.True(m.Indices.Count >= 12 && m.Indices.Count % 3 == 0, $"{what}: {m.Indices.Count} indices");
        Assert.Equal(m.Positions.Count, m.Normals.Count);
        Assert.Equal(m.Positions.Count, m.Locals.Count);
        var weld = new Dictionary<Vector3, int>();
        var id = new int[m.Positions.Count];
        for (var i = 0; i < m.Positions.Count; i++)
        {
            var p = m.Positions[i];
            Assert.True(p.IsFinite(), $"{what}: vertex {i} not finite");
            Assert.True(MathF.Abs(m.Normals[i].Length() - 1f) < 1e-3f, $"{what}: normal {i} not unit ({m.Normals[i]})");
            if (!weld.TryGetValue(p, out var w)) { w = weld.Count; weld[p] = w; }
            id[i] = w;
        }
        var directed = new Dictionary<(int, int), int>();
        double vol = 0;
        for (var t = 0; t < m.Indices.Count; t += 3)
        {
            int a = m.Indices[t], b = m.Indices[t + 1], c = m.Indices[t + 2];
            Assert.True(a >= 0 && b >= 0 && c >= 0 && a < id.Length && b < id.Length && c < id.Length, $"{what}: index out of range");
            int wa = id[a], wb = id[b], wc = id[c];
            Assert.True(wa != wb && wb != wc && wa != wc, $"{what}: degenerate triangle {t / 3}");
            foreach (var e in new[] { (wa, wb), (wb, wc), (wc, wa) })
            {
                directed.TryGetValue(e, out var k);
                directed[e] = k + 1;
            }
            Vector3 pa = m.Positions[a], pb = m.Positions[b], pc = m.Positions[c];
            vol += (pa.X * ((double)pb.Y * pc.Z - (double)pb.Z * pc.Y) - pa.Y * ((double)pb.X * pc.Z - (double)pb.Z * pc.X)
                    + pa.Z * ((double)pb.X * pc.Y - (double)pb.Y * pc.X)) / 6.0;
        }
        foreach (var ((a, b), k) in directed)
        {
            Assert.True(k == 1, $"{what}: directed edge {a}->{b} used {k} times (inconsistent winding or non-manifold)");
            Assert.True(directed.ContainsKey((b, a)), $"{what}: edge {a}-{b} has no twin (open boundary)");
        }
        Assert.True(vol > 0, $"{what}: signed volume {vol} is not positive (inward winding)");
        return vol;
    }

    [Fact]
    public void EveryEmitterProducesAClosedMesh()
    {
        var bone = Bone("leg.R", [V(0f, 0.4f, 0.1f), V(0.02f, 0.26f, 0.145f), V(0f, 0.1f, 0.165f), V(0.1f, 0.035f, 0.17f)], FrameMode.Rmf);
        var cases = new List<(string, Shape)>
        {
            ("loft round/round", Bake(OwnLoft("a", [V(0f, 0f), V(0.3f, 0.2f), V(0.6f, 0.1f, 0.1f)], [new(0f, 0.08f, 0.05f), new(1f, 0.04f, 0.03f)]), detail: true)),
            ("loft round/point flared", Bake(OwnLoft("ear.R", [V(.50f, 1.37f, .115f), V(.48f, 1.51f, .175f), V(.46f, 1.64f, .23f)],
                                                     [new(0f, .05f, .13f), new(.45f, .04f, .09f), new(1f, .004f, .006f)], CapKind.Round, CapKind.Point,
                                                     FrameMode.Rmf, V(1f, 0f), flare: 0.15f), detail: true)),
            ("loft flat/flat superN 4", Bake(OwnLoft("fin.R", [V(-.13f, .96f, .25f), V(-.04f, 1.07f, .26f), V(.08f, .98f, .25f)],
                                                     [new(0f, .03f, .05f), new(1f, .026f, .045f)], CapKind.Flat, CapKind.Flat, FrameMode.Rmf, V(0f, 0f, 1f), superN: 4f),
                                             detail: true)),
            ("bone loft sub-span", Bake(BoneLoft("leg.R", bone, [new(0f, .095f, .09f), new(.5f, .088f, .082f), new(1f, .09f, .085f)], (0f, 0.72f)),
                                        detail: true, bones: Splines(bone))),
            ("blob", Bake(Blob("eye", V(.236f, .655f), V(.02f, .066f, .066f)))),
            ("superellipsoid", Bake(Blob("boot.R", V(.035f, .058f, .17f), V(.125f, .062f, .08f), V(15f, 30f, 0f), 2.6f))),
            ("slab tapered", Bake(Slab("pauldron.R", V(-.01f, .86f, .28f), V(.13f, .16f, .07f), .035f, .28f, V(28f, 0f, -8f)))),
            ("facet tipped jittered", Bake(Facet("gem.R", V(.2f, .6f), 6, .1f, .03f, .07f, .02f, .1f, V(0f, 0f, -90f)))),
            ("facet flat", Bake(Facet("bezel", V(.212f, .655f), 8, .115f, .03f, rotDeg: V(0f, 0f, -90f)))),
            ("membrane", Bake(Wing())),
        };
        var ctx = new GenContext { EnemyId = "w", Joints = [("head.0", V(0.5f, 1.2f))] };
        var tuft = Expand(new BodyConfig.ClumpSpec
        {
            Id = "tuft", Swatch = "s", Rides = "head.0", Anchor = [V(0.58f, 1.16f, 0.17f), V(0.47f, 1.0f, 0.19f)], Lateral = 0.01f,
            Dir = V(-0.45f, -0.35f, 0.85f), Len = (0.13f, 0.13f), Radius = 0.075f,
        }, 2, ctx);
        cases.Add(("clump tuft", Bake(tuft.Parts[1], detail: true)));

        foreach (var (name, s) in cases)
            foreach (var (cell, scale) in new[] { (0.02f, 1f), (0.04f, 0.5f) })
            {
                var m = s.Emit(cell, 7, 22, scale);
                AssertClosedOutward(m, $"{name} cell {cell}");
                Assert.Equal(s.Flat, m.Flat);
                // Every vertex lies on or near the part's own surface (caps and poles within a few percent of
                // the part's size; the superellipse section of a DETAIL loft is not its elliptical SDF).
                var tol = 0.35f * s.MaxRadius + 0.01f;
                Assert.All(m.Positions, p => Assert.True(MathF.Abs(s.Distance(p)) < tol, $"{name}: vertex {p} is {s.Distance(p)} off its surface"));
            }

        // Volumes: the blob mesh of an ellipsoid holds (4/3) pi abc within 6%, the slab its rounded box.
        var ell = Bake(Blob("e", Vector3.Zero, V(0.3f, 0.2f, 0.1f)));
        var ev = AssertClosedOutward(ell.Emit(0.01f, 7, 22, 1f), "ellipsoid");
        Assert.InRange(ev, 0.94 * 4.0 / 3.0 * Math.PI * 0.006, 1.0 * 4.0 / 3.0 * Math.PI * 0.006);
        var bx = Bake(Slab("b", Vector3.Zero, V(0.3f, 0.2f, 0.1f), 0.02f));
        var bv = AssertClosedOutward(bx.Emit(0.01f, 7, 22, 1f), "box");
        var exactBox = 0.6 * 0.4 * 0.2 - (8 - 4 * Math.PI / 3) * Math.Pow(0.02, 3) - (4 * 0.02 * 0.02 - Math.PI * 0.02 * 0.02) * (0.56 + 0.36 + 0.16);
        Assert.InRange(bv, 0.97 * exactBox, 1.01 * exactBox);
    }

    /// <summary>
    /// Spec 3.1's LOD clause "detail ring counts x lod1RingScale (minimum 5)" reaches the slab emitter (gate-W1
    /// E1: it did not, so golem_stone's six capplates kept their LOD0 lattice at LOD1 and LOD2). The slab's ring
    /// count is its lattice steps per face edge n: a section round any axis is a ring of 4n vertices, so the
    /// 5-vertex floor is n >= 2. Counts are by hand: a closed-by-index subdivided cube of n steps has
    /// (n + 1)^3 - (n - 1)^3 = 6n^2 + 2 surface lattice points. A tiny cell clamps n0 to spec 3.5's 10.
    /// Facet and membrane counts are authored or cell-derived, not ring counts, and must NOT move with the scale.
    /// </summary>
    [Fact]
    public void RingScaleThinsTheSlabLatticeAndLeavesAuthoredShapesAlone()
    {
        var slab = Bake(Slab("plate", Vector3.Zero, V(0.1f, 0.1f, 0.1f), 0.01f));
        int Verts(float scale) => AssertClosedOutwardCount(slab.Emit(0.001f, 7, 22, scale), $"slab scale {scale}");
        Assert.Equal(6 * 10 * 10 + 2, Verts(1f));                              // LOD0: spec 3.5's n, untouched
        Assert.Equal(6 * 5 * 5 + 2, Verts(0.5f));                              // x lod1RingScale 0.5: n = 5
        Assert.Equal(6 * 3 * 3 + 2, Verts(0.3f));                              // round(3.0) = 3
        Assert.Equal(6 * BodyGeometry.SlabLodFloor * BodyGeometry.SlabLodFloor + 2, Verts(0.05f));   // round(0.5) = 0, held at the floor
        Assert.Equal(2, BodyGeometry.SlabLodFloor);
        Assert.True(4 * BodyGeometry.SlabLodFloor >= BodyGeometry.LodRingFloor && 4 * (BodyGeometry.SlabLodFloor - 1) < BodyGeometry.LodRingFloor,
                    "the slab floor is the smallest n whose 4n-vertex ring meets the 5-vertex floor");

        foreach (var (name, s) in new[] { ("facet", Bake(Facet("bezel", V(.212f, .655f), 8, .115f, .03f, rotDeg: V(0f, 0f, -90f)))), ("membrane", Bake(Wing())) })
        {
            var full = s.Emit(0.02f, 7, 22, 1f).Positions;
            var thinned = s.Emit(0.02f, 7, 22, 0.5f).Positions;
            Assert.True(full.SequenceEqual(thinned), $"{name}: a LOD ring scale moved {full.Count} vertices to {thinned.Count}");
        }
    }

    private static int AssertClosedOutwardCount(PartMesh m, string what)
    {
        AssertClosedOutward(m, what);
        return m.Positions.Count;
    }

    [Fact]
    public void MembraneIsClosed()
    {
        AssertClosedOutward(Bake(Fan()).Emit(0.02f, 7, 22, 1f), "fan membrane");
        foreach (var (sag, depth) in new[] { (0f, 0f), (0.02f, 0.03f), (-0.03f, 0.05f) })
        {
            var wing = Bake(Wing(sag: sag, depth: depth));
            foreach (var cell in new[] { 0.015f, 0.03f, 0.08f })
            {
                var m = wing.Emit(cell, 7, 22, 1f);
                var vol = AssertClosedOutward(m, $"membrane sag {sag} depth {depth} cell {cell}");
                // Thin: the enclosed volume is about area x thickness, far below the sheet's extent cubed.
                Assert.True(vol < 0.008 * 0.2, $"volume {vol}");
                Assert.All(m.Locals, l => Assert.InRange(l.V, 0f, 1f));
                Assert.All(m.Locals, l => Assert.InRange(l.S, 0f, 1f));
            }
        }
    }

    /// <summary>A membrane of four spars over a gently tilted sheet. With <paramref name="sharedRoot"/> they fan
    /// from one point, so near the root the panels lie within one thickness of each other; spread, their
    /// roots sit 0.05 apart along a short root edge and every panel is a clean sheet.</summary>
    private static MembraneDef Fan(string id = "fan.R", bool sharedRoot = true)
    {
        Vector3 Root(int k) => sharedRoot ? V(0f, 1f, 0.1f) : V(-0.05f * k, 1f, 0.1f);
        return (MembraneDef)BodyRules.ToDef(new BodyConfig.MembraneSpec
        {
            Id = id, Swatch = "s", Rides = "root", Thickness = 0.01f, ScallopCount = 3, ScallopDepth = 0.02f, Sag = 0.03f,
            Spars =
            [
                [Root(0), V(0.1f, 1.2f, 0.4f), V(0f, 1.3f, 0.7f)],
                [Root(1), V(-0.15f, 1.15f, 0.6f)],
                [Root(2), V(-0.3f, 1.05f, 0.5f)],
                [Root(3), V(-0.4f, 0.95f, 0.3f)],
            ],
        }, _ => null);
    }

    [Fact]
    public void MembraneSagDroopsAndScallopPullsTheTrailingEdge()
    {
        // One square panel in the plane y = 1 between two spars running along +Z (s along z, v along x).
        // Spec 3.5: sag Sag sin(pi v) sin(pi s) along the sheet normal (positive droops, errata), and the
        // trailing row pulled toward the root by ScallopDepth sin(pi v) (one pair, so one scallop).
        var panel = (MembraneDef)BodyRules.ToDef(new BodyConfig.MembraneSpec
        {
            Id = "panel", Swatch = "s", Rides = "root", Thickness = 0.01f, Sag = 0.05f, ScallopCount = 1, ScallopDepth = 0.1f,
            Spars = [[V(0f, 1f, 0f), V(0f, 1f, 1f)], [V(1f, 1f, 0f), V(1f, 1f, 1f)]],
        }, _ => null);
        var m = Bake(panel, cell: 0.01f);
        Assert.True(m.Distance(V(0.5f, 0.95f, 0.5f)) < 0f, "the middle hangs 0.05 below the spars");
        Assert.InRange(m.Distance(V(0.5f, 1f, 0.5f)), 0.04f, 0.05f);
        Assert.True(m.Distance(V(0.02f, 1f, 0.99f)) < 0f, "beside a spar the trailing edge reaches the tip");
        Assert.True(m.Distance(V(0.5f, 1f, 0.95f)) > 0.03f, "mid-edge it is pulled 0.1 toward the root");
        Assert.True(m.Distance(V(0.5f, 0.995f, 0.89f)) < 0.01f);
        var l = m.Local(V(0.5f, 0.95f, 0.5f));
        // The scallop pull ramps in over the rows (errata), so the row found at z = 0.5 mid-panel is the one
        // pulled back from z = 0.5 + 0.1 s: s = 0.5 / 0.9 = 0.556.
        Assert.Equal(0.5f / 0.9f, l.S, 2);
        Assert.Equal(0.5f, l.V, 2);
        Assert.Empty(m.Notices);
    }

    [Fact]
    public void SagAndScallopRunPerSparPairAndLeaveEverySparInPlace()
    {
        // Two square panels side by side (spars along +Z at x = 0, 1, 2; y = 1). Spec 3.5 lofts "each adjacent
        // spar pair" and scallops the edge "between spar tips", so v in both formulas is the pair's own vLocal:
        // the sheet lies ON the middle spar (global v 0.5) and droops the full 0.05 mid-panel (global v 0.25,
        // where a global-v sin(pi v) would give only 0.035), and the middle spar's tip is never pulled back.
        // The authored count (1) disagrees with the 2 gaps: one scallop per gap, and a notice says so.
        var twin = (MembraneDef)BodyRules.ToDef(new BodyConfig.MembraneSpec
        {
            Id = "twin", Swatch = "s", Rides = "root", Thickness = 0.01f, Sag = 0.05f, ScallopCount = 1, ScallopDepth = 0.1f,
            Spars = [[V(0f, 1f, 0f), V(0f, 1f, 1f)], [V(1f, 1f, 0f), V(1f, 1f, 1f)], [V(2f, 1f, 0f), V(2f, 1f, 1f)]],
        }, _ => null);
        var m = Bake(twin, cell: 0.01f);
        Assert.True(m.Distance(V(1f, 1f, 0.5f)) < 0f, "the sheet passes through the middle spar");
        Assert.InRange(m.Distance(V(1f, 0.95f, 0.5f)), 0.04f, 0.05f);
        foreach (var x in new[] { 0.5f, 1.5f })
        {
            // Mid-panel the droop is sin(pi / 2) sin(pi s) 0.05 with s = 0.5 / 0.9 (the scallop ramp, as above).
            var drop = 0.05f * MathF.Sin(MathF.PI * 0.5f / 0.9f);
            Assert.True(m.Distance(V(x, 1f - drop, 0.5f)) < 0f, $"panel at x {x} droops {drop}");
            Assert.True(m.Distance(V(x, 1f, 0.5f)) > 0.03f, $"panel at x {x} is not flat");
            Assert.True(m.Distance(V(x, 1f, 0.95f)) > 0.03f, $"mid-gap at x {x} is pulled 0.1 toward the root");
        }
        Assert.True(m.Distance(V(1f, 1f, 0.995f)) < 0f, "the middle spar's tip stays at its tip");
        Assert.Equal(1f, m.Local(V(0.5f, 1f, 0.2f)).V + m.Local(V(1.5f, 1f, 0.2f)).V, 2);   // regions keep the global v
        Assert.Contains(m.Notices, n => n.Contains("scallop count 1 but 2 spar gaps", StringComparison.Ordinal));
    }

    [Fact]
    public void EmittedTrianglesFaceAlongThePartGradient()
    {
        // The drake wing is left out here: its authored spars (spec 2.9) give the arm-to-first-finger pair and
        // the last-finger-to-body pair the same row-0 edge (root to wrist), so the sheet folds onto itself there
        // and its layers lie inside each other's thickness. It is closed and consistently wound (MembraneIsClosed);
        // the fan below is the clean sheet whose layers the gradient must agree with. Its spar roots are spread:
        // spars that meet at one point (the shared-root fan of MembraneIsClosed) put the neighbouring panels
        // within half a thickness of each other in the first row strip, where the gradient is the neighbour's.
        var checkedTris = 0;
        foreach (var (name, s) in AllShapes().Where(x => x.Item1 != "membrane").Append(("fan membrane", Bake(Fan(sharedRoot: false)))))
        {
            var m = s.Emit(0.02f, 7, 22, 1f);
            var agree = 0;
            var total = 0;
            for (var t = 0; t < m.Indices.Count; t += 3)
            {
                Vector3 a = m.Positions[m.Indices[t]], b = m.Positions[m.Indices[t + 1]], c = m.Positions[m.Indices[t + 2]];
                var n = (b - a).Cross(c - a);
                if (n.LengthSquared() < 1e-14f) continue;
                var g = (a + b + c) / 3f;
                const float h = 1e-4f;
                var grad = new Vector3(s.Distance(g + V(h, 0f)) - s.Distance(g - V(h, 0f)), s.Distance(g + V(0f, h)) - s.Distance(g - V(0f, h)),
                                       s.Distance(g + V(0f, 0f, h)) - s.Distance(g - V(0f, 0f, h)));
                // Only where the field is decisive: a membrane's rim strip stands edge-on to its thickened sheet,
                // whose gradient there is the sheet normal, perpendicular to the rim face and silent about it.
                if (MathF.Abs(n.Normalized().Dot(grad.Normalized())) < 0.25f) continue;
                total++;
                if (n.Dot(grad) >= 0f) agree++;
            }
            checkedTris += total;
            Assert.True(agree >= 0.99 * total, $"{name}: {agree} of {total} triangles face along the gradient");
        }
        Assert.True(checkedTris > 3000);
    }

    // ---- mirror ---------------------------------------------------------------------------------------------

    [Fact]
    public void MirroredPartsMirrorTheirDistance()
    {
        // Spec 9.1: d_mirrored(p) == d(mirror(p)) within 1e-6, for every kind, through BodyRules.Mirror (the
        // one mirror the resolver applies).
        var bone = Bone("leg.R", [V(0f, 0.4f, 0.1f), V(0.02f, 0.26f, 0.145f), V(0f, 0.1f, 0.165f), V(0.1f, 0.035f, 0.17f)], FrameMode.Rmf, rf: V(0.2f, 0.3f, 0.9f));
        var mbone = BodyRules.Mirror(bone);
        var bones = Splines(bone, mbone);
        var parts = new PartDef[]
        {
            OwnLoft("ear.R", [V(.50f, 1.37f, .115f), V(.48f, 1.51f, .175f), V(.46f, 1.64f, .23f)], [new(0f, .05f, .13f), new(1f, .004f, .006f)],
                    CapKind.Round, CapKind.Point, FrameMode.Rmf, V(1f, 0f), [new SagKey(0f, 0f), new SagKey(1f, 0.02f)], flare: 0.15f),
            OwnLoft("side.R", [V(0.1f, 0.5f, 0.2f), V(0.2f, 0.4f, 0.3f), V(0.35f, 0.2f, 0.32f)], [new(0f, .06f, .03f), new(1f, .03f, .02f)],
                    CapKind.Flat, CapKind.Round, FrameMode.Sagittal),
            BoneLoft("leg.R", bone, [new(0f, .095f, .06f), new(1f, .09f, .05f)], (0f, 0.72f)),
            Blob("boot.R", V(.035f, .058f, .17f), V(.125f, .062f, .08f), V(15f, 30f, 10f), 2.6f),
            Blob("eye.R", V(.715f, 1.30f, .12f), V(.032f, .04f, .02f), V(0f, -24f, 5f)),
            Slab("pauldron.R", V(-.01f, .86f, .28f), V(.13f, .16f, .07f), .035f, .28f, V(28f, 0f, -8f)),
            Facet("gem.R", V(.2f, .6f, .1f), 5, .1f, .03f, .07f, .02f, .2f, V(10f, 20f, -70f)),
            Wing(),
        };
        var rng = new Sampler("BodyGeometryTests:mirror");
        var checkedPoints = 0;
        foreach (var d in parts)
        {
            var md = BodyRules.Mirror(d);
            Assert.NotEqual(d.Id, md.Id);
            var s = Bake(d, bones: bones);
            var ms = Bake(md, bones: bones);
            var bb = s.Bounds;
            var lo = bb.Position - V(0.1f, 0.1f, 0.1f);
            var hi = bb.End + V(0.1f, 0.1f, 0.1f);
            var inside = 0;
            for (var i = 0; i < 400; i++)
            {
                var p = rng.In(lo, hi);
                var a = s.Distance(p);
                var b = ms.Distance(Mz(p));
                Assert.True(MathF.Abs(a - b) <= 1e-6f, $"{d.Id}: {a} vs mirrored {b} at {p}");
                if (a < 0f) inside++;
                checkedPoints++;
            }
            Assert.True(inside > 0, $"{d.Id}: no sample fell inside the part");
            Assert.True(ms.Bounds.GetCenter().DistanceTo(Mz(s.Bounds.GetCenter())) < 1e-6f, $"{d.Id}: mirrored bounds");
        }
        Assert.True(checkedPoints == parts.Length * 400);
    }

    // ---- locals and bounds ----------------------------------------------------------------------------------

    [Fact]
    public void LocalCoordinatesFollowTheSpec()
    {
        var bone = Bone("tail", [V(0f, 0.5f), V(0.5f, 0.5f), V(1f, 0.5f)]);
        var sub = Bake(BoneLoft("tail", bone, [new(0f, .1f, .1f), new(1f, .1f, .1f)], (0.2f, 0.8f)), bones: Splines(bone));
        var l = sub.Local(V(0.5f, 0.55f));
        Assert.Equal(0.5f, l.S, 3);
        Assert.Equal(0.5f, l.BoneS, 3);
        l = sub.Local(V(0.35f, 0.45f, 0.02f));
        Assert.Equal(0.25f, l.S, 3);
        Assert.Equal(0.35f, l.BoneS, 3);
        Assert.Equal(-0.5f, l.L.Y, 3);   // u / a: 0.05 below the axis, a = 0.1
        Assert.Equal(0.2f, l.L.Z, 3);    // v / b
        Assert.True(float.IsNaN(Bake(OwnLoft("own", [V(0f, 0f), V(1f, 0f)], [new(0f, .1f, .1f)])).Local(V(0.5f, 0.02f)).BoneS));

        // golem_stone's eye (App. A): the rim region is rYZ in [0.79, 1] of its normalised local y/z.
        var eye = Bake(Blob("eye", V(.236f, .655f), V(.02f, .066f, .066f)));
        Assert.Equal(0.8f, eye.Local(V(.236f, .655f + .066f * 0.8f)).RadialYZ, 4);
        Assert.Equal(0.5f, Bake(Slab("s", Vector3.Zero, V(0.2f, 0.1f, 0.4f), 0.01f)).Local(V(0.1f, -0.05f, 0.2f)).L.X, 4);
    }

    [Fact]
    public void BoundsHoldTheSurfaceAndIgnoreTheCell()
    {
        var bone = Bone("leg.R", [V(0f, 0.4f, 0.1f), V(0.02f, 0.26f, 0.145f), V(0f, 0.1f, 0.165f), V(0.1f, 0.035f, 0.17f)], FrameMode.Rmf);
        var defs = new PartDef[]
        {
            OwnLoft("l", [V(0f, 0f), V(0.2f, 0.3f, 0.1f), V(0.5f, 0.2f)], [new(0f, 0.1f, 0.05f), new(1f, 0.02f, 0.03f)], CapKind.Round, CapKind.Point,
                    FrameMode.Rmf, V(0f, 1f), [new SagKey(0f, 0f), new SagKey(0.5f, -0.03f), new SagKey(1f, 0f)]),
            BoneLoft("leg.R", bone, [new(0f, .095f, .09f), new(1f, .09f, .085f)], (0f, 0.72f)),
            Blob("b", V(0f, 0.5f), V(0.2f, 0.1f, 0.3f), V(10f, 20f, 30f), 3f),
            Slab("s", V(0f, 0.8f), V(0.13f, 0.16f, 0.07f), 0.035f, 0.28f, V(28f, 0f, -8f)),
            Facet("f", V(0.2f, 0.6f), 5, 0.1f, 0.03f, 0.07f, 0.02f, 0.2f, V(0f, 0f, -90f)),
            Wing(),
        };
        foreach (var d in defs)
        {
            var fine = Bake(d, cell: 0.01f, bones: Splines(bone));
            var coarse = Bake(d, cell: 0.05f, detail: true, bones: Splines(bone));
            Assert.Equal(fine.Bounds, coarse.Bounds);
            Assert.Equal(fine.MinThickness, coarse.MinThickness);
            Assert.Equal(fine.MaxRadius, coarse.MaxRadius);
            Assert.True(fine.MinThickness > 0f && fine.MaxRadius >= fine.MinThickness, d.Id);
            foreach (var s in new[] { fine, coarse })
            {
                var grown = s.Bounds.Grow(1e-5f);
                Assert.All(s.Emit(0.02f, 7, 22, 1f).Positions, p => Assert.True(grown.HasPoint(p), $"{d.Id}: {p} outside {s.Bounds}"));
            }
        }
    }

    [Fact]
    public void CurvatureGuardShrinksATightBendAndSaysSo()
    {
        // A radius of 0.2 around a bend of radius about 0.1: max(a, b) kappa is about 2, far over 0.9.
        var tight = Bake(OwnLoft("hook", [V(0f, 0f), V(0.1f, 0.1f), V(0f, 0.2f), V(-0.1f, 0.1f)], [new(0f, 0.2f, 0.2f), new(1f, 0.2f, 0.2f)],
                                 frame: FrameMode.Rmf));
        Assert.Contains(tight.Notices, n => n.Contains("curvature guard", StringComparison.Ordinal) && n.Contains("hook", StringComparison.Ordinal));
        var minA = Enumerable.Range(0, 101).Min(k => ((LoftShape)tight).SectionAt(k / 100f).A);
        Assert.True(minA < 0.2f * 0.9f, $"min a {minA}");
        var gentle = Bake(OwnLoft("gentle", [V(0f, 0f), V(1f, 0.1f), V(2f, 0f)], [new(0f, 0.1f, 0.1f), new(1f, 0.1f, 0.1f)]));
        Assert.Empty(gentle.Notices);
    }

    [Fact]
    public void ClampedInputsAreNoticesNotSilentDefaults()
    {
        // A value the geometry cannot draw as written is drawn at its floor, and the bake says so.
        Assert.Contains(Bake(Blob("flat", Vector3.Zero, V(0.1f, 0f, 0.1f))).Notices, n => n.Contains("flat", StringComparison.Ordinal));
        Assert.Contains(Bake(Slab("wide", Vector3.Zero, V(0.1f, 0.1f, 0.1f), 0.5f)).Notices, n => n.Contains("bevel", StringComparison.Ordinal));
        Assert.Contains(Bake(Facet("two", Vector3.Zero, 2, 0.1f, 0.02f)).Notices, n => n.Contains("sides", StringComparison.Ordinal));
        Assert.Contains(Bake(OwnLoft("back", [V(0f, 0f), V(1f, 0f)], [new(1f, 0.1f, 0.1f), new(0f, 0.2f, 0.2f)])).Notices,
                        n => n.Contains("s order", StringComparison.Ordinal));
        Assert.Empty(Bake(Blob("fine", Vector3.Zero, V(0.1f, 0.1f, 0.1f))).Notices);
        // Spec 2.9's drake wing writes scal=(4, .03) over 6 spars (5 gaps): the count cannot be honoured as
        // written, so the bake says so; with a count that matches its gaps the wing is silent.
        Assert.Contains(Bake(Wing()).Notices, n => n.Contains("scallop count 4 but 5 spar gaps", StringComparison.Ordinal));
        Assert.Empty(Bake(Wing(scallops: 5)).Notices);
    }

    // ---- 3.6 generators -------------------------------------------------------------------------------------

    private static float H(string enemy, string gen, int i) => StableSeed.Hash01($"{enemy}:{gen}:{i}");

    private static BodyConfig.ClumpSpec Ruff() => new()
    {
        // wolf_grey's ruff (App. B), with its rides and host kept.
        Id = "ruff", Swatch = "white", Rides = "spine.3", Anchor = [V(0.62f, 1.06f), V(0.40f, 0.68f)], Lateral = 0.18f, Dir = V(0.40f, -0.85f),
        FanZ = 1.4f, Len = (0.17f, 0.17f), Bump = 0.25f, Falloff = 0.16f, Radius = 0.10f, Flat = 0.42f, Sag = 0.15f, Lod2 = true, Module = "ruff.chest",
    };

    [Fact]
    public void ClumpTuftsFollowTheSpecFormula()
    {
        var ctx = new GenContext { EnemyId = "wolf_grey" };
        var g = Ruff();
        var res = Expand(g, 9, ctx);
        Assert.Equal(9, res.Parts.Count);
        Assert.Empty(res.Bones);
        for (var i = 0; i < 9; i++)
        {
            // Spec 3.6, restated: u = frac(0.5 + 0.618034 i); v = (2 h(i) - 1) lat; a = polyline(u) + (0, 0, v);
            // d = normalize(dir + (0, 0, fan v)); len = 0.17 (1 - bump + bump sin(pi u)) (1 - fall |v| / lat)
            // (1 + 0.15 (2 h(i + 31) - 1)); R = rr len / 0.2; down = (0, -sag len, 0).
            var u = 0.5f + 0.618034f * i;
            u -= MathF.Floor(u);
            var v = (2f * H("wolf_grey", "ruff", i) - 1f) * 0.18f;
            var a = V(0.62f, 1.06f).Lerp(V(0.40f, 0.68f), u) + V(0f, 0f, v);
            var d = (V(0.40f, -0.85f) + V(0f, 0f, 1.4f * v)).Normalized();
            var len = 0.17f * (1f - 0.25f + 0.25f * MathF.Sin(MathF.PI * u)) * (1f - 0.16f * MathF.Abs(v) / 0.18f)
                      * (1f + 0.15f * (2f * H("wolf_grey", "ruff", i + 31) - 1f));
            var r = 0.10f * len / 0.2f;
            var down = V(0f, -0.15f * len);
            var p = Assert.IsType<LoftDef>(res.Parts[i]);
            Assert.Equal($"ruff.{i}", p.Id);
            Assert.Equal("ruff", p.Group);
            Assert.Equal(0f, p.PieceHash);
            Assert.Equal("spine.3", p.Rides);
            Assert.Equal(Fuse.Detail, p.Fuse);
            Assert.Equal("white", p.Swatch);
            Assert.True(p.KeepLod2);
            Assert.Equal("ruff.chest", p.Module);
            Assert.Equal((CapKind.Round, CapKind.Point), (p.CapStart, p.CapEnd));
            Assert.Equal(FrameMode.Rmf, p.Frame);
            Assert.Equal(V(0f, 1f), p.Ref);
            Assert.Null(p.Bone);
            Vector3[] ctrl = [a - d * len * 0.28f, a + d * len * 0.40f + 0.3f * down, a + d * len + down];
            for (var k = 0; k < 3; k++) Assert.True(p.Ctrl[k].DistanceTo(ctrl[k]) < 1e-5f, $"tuft {i} ctrl {k}: {p.Ctrl[k]} vs {ctrl[k]}");
            ProfileKey[] prof = [new(0f, .8f * r, .8f * r * .42f), new(.3f, r, r * .42f), new(.7f, .55f * r, .495f * r * .42f), new(1f, .003f, .002f)];
            Assert.Equal(4, p.Prof.Length);
            for (var k = 0; k < 4; k++)
            {
                Assert.Equal(prof[k].S, p.Prof[k].S, 6);
                Assert.Equal(prof[k].A, p.Prof[k].A, 6);
                Assert.Equal(prof[k].B, p.Prof[k].B, 6);
            }
        }
        // Deterministic, and keyed by the enemy: another species' ruff lies elsewhere.
        var again = Expand(g, 9, ctx);
        Assert.Equal(res.Parts.Cast<LoftDef>().SelectMany(p => p.Ctrl), again.Parts.Cast<LoftDef>().SelectMany(p => p.Ctrl));
        var other = Expand(g, 9, new GenContext { EnemyId = "wolf_dire" });
        Assert.NotEqual(res.Parts.Cast<LoftDef>().SelectMany(p => p.Ctrl), other.Parts.Cast<LoftDef>().SelectMany(p => p.Ctrl));
    }

    [Fact]
    public void ClumpSpreadHostAndNearestRides()
    {
        // spr: every blade sits exactly on the cone of half-angle spr about dir.
        var baseDir = V(-0.62f, -0.70f).Normalized();
        var tail = new BodyConfig.ClumpSpec
        {
            Id = "tailtuft", Swatch = "tailtip", Rides = "nearest", Anchor = [V(-0.855f, 0.325f)], Dir = V(-0.62f, -0.70f), SpreadDeg = 30f,
            Len = (0.15f, 0.15f), Radius = 0.045f, Flat = 0.5f, Sag = 0f,
        };
        var ctx = new GenContext
        {
            EnemyId = "wolf_grey",
            Joints = [("spine.1", V(-0.16f, 0.775f)), ("tail.3", V(-0.79f, 0.40f)), ("tail.2", V(-0.72f, 0.58f))],
        };
        var res = Expand(tail, 5, ctx);
        Assert.Equal(5, res.Parts.Count);
        var azimuths = new HashSet<float>();
        foreach (var p in res.Parts.Cast<LoftDef>())
        {
            var d = (p.Ctrl[2] - p.Ctrl[0]).Normalized();
            Assert.Equal(30f, Mathf.RadToDeg(MathF.Acos(Math.Clamp(d.Dot(baseDir), -1f, 1f))), 2);
            Assert.Equal("tail.3", p.Rides);   // the nearest pivot to (-0.855, 0.325)
            azimuths.Add(MathF.Round(d.X, 4));
        }
        Assert.Equal(5, azimuths.Count);

        // Anti-hedgehog: a blade aimed straight out of its host is laid back to 50 degrees off the normal; one
        // already flatter is left alone.
        var host = Bake(Blob("torso", V(0f, 1f), V(0.5f, 0.5f, 0.5f)));
        var hctx = new GenContext { EnemyId = "e", Host = id => id == "torso" ? host : null };
        var outward = new BodyConfig.ClumpSpec
        {
            Id = "spike", Swatch = "s", Rides = "spine.0", Host = "torso", Anchor = [V(0f, 1.5f)], Dir = V(0f, 1f), Len = (0.1f, 0.1f), Radius = 0.02f, Sag = 0f,
        };
        var laid = (LoftDef)Expand(outward, 1, hctx).Parts[0];
        var ld = (laid.Ctrl[2] - laid.Ctrl[0]).Normalized();
        Assert.Equal(50f, Mathf.RadToDeg(MathF.Acos(ld.Y)), 2);
        outward.Dir = V(1f, 0.2f);
        var flat = (LoftDef)Expand(outward, 1, hctx).Parts[0];
        Assert.True((flat.Ctrl[2] - flat.Ctrl[0]).Normalized().DistanceTo(V(1f, 0.2f).Normalized()) < 1e-5f);
        // A host the body does not have is a notice, not a guess.
        Assert.Contains(Expand(outward, 1, new GenContext { EnemyId = "e" }).Notices, n => n.Contains("torso", StringComparison.Ordinal));
    }

    [Fact]
    public void RadialCopiesSitOnTheirRingInTheTemplateFrame()
    {
        // wolf_elder's mane (spec 2.9): ax (.95, -.10, 0) about ctr (.54, .88), rad .20, jit .35, a loft template.
        var mane = new BodyConfig.RadialSpec
        {
            Id = "mane", Swatch = "mane", Rides = "neck.0", Center = V(.54f, .88f), Axis = V(.95f, -.10f), Radius = .20f, Jitter = .35f, Lod2 = true,
            Template = new BodyConfig.GenTemplate
            {
                Parts =
                {
                    new BodyConfig.LoftSpec
                    {
                        Ctrl = [V(0f, 0f), V(.12f, -.04f), V(.22f, -.10f)], CapEnd = CapKind.Point, Frame = FrameMode.Rmf,
                        Prof = [new(0f, .09f, .045f), new(.3f, .095f, .05f), new(.7f, .055f, .03f), new(1f, .003f, .002f)],
                    },
                },
            },
        };
        var ctx = new GenContext { EnemyId = "wolf_elder" };
        var res = Expand(mane, 24, ctx);
        Assert.Equal(24, res.Parts.Count);
        // Spec 3.6, restated: E1 = normalize(Up - (Up . ax) ax), E2 = ax x E1, theta0 = 360 h("theta0"),
        // b_i = theta0 + 360 (i + jit (h(i) - .5)) / n; origin = ctr + rad (cos b E1 + sin b E2); template +X is
        // radial, +Y is ax.
        var ax = V(.95f, -.10f).Normalized();
        var e1 = (V(0f, 1f) - ax * ax.Y).Normalized();
        var e2 = ax.Cross(e1);
        var theta0 = 360f * StableSeed.Hash01("wolf_elder:mane:θ0");
        for (var i = 0; i < 24; i++)
        {
            var b = Mathf.DegToRad(theta0 + 360f * (i + .35f * (H("wolf_elder", "mane", i) - 0.5f)) / 24f);
            var x = MathF.Cos(b) * e1 + MathF.Sin(b) * e2;
            var origin = V(.54f, .88f) + .20f * x;
            var p = Assert.IsType<LoftDef>(res.Parts[i]);
            Assert.True(p.Ctrl[0].DistanceTo(origin) < 1e-5f, $"copy {i} origin");
            Assert.True(p.Ctrl[1].DistanceTo(origin + .12f * x - .04f * ax) < 1e-5f, $"copy {i} template frame");
            Assert.Equal($"mane.{i}", p.Id);
            Assert.Equal("mane", p.Group);
            Assert.Equal("neck.0", p.Rides);
            Assert.Equal("mane", p.Swatch);
            Assert.True(p.KeepLod2);
            Assert.Equal(0.09f, p.Prof[0].A, 6);
        }
    }

    [Fact]
    public void RadialAboutUpMeasuresBearingsFromTheBack()
    {
        // With ax = +Y the Up projection vanishes; bearings are measured from -X (spec 2.9, entity_primordial's
        // crown "about +Y from the body's -X (back) direction"), turning right-handed about +Y toward +Z.
        BodyConfig.RadialSpec One(float a0, float a1) => new()
        {
            Id = "r", Swatch = "s", Rides = "root", Center = V(0f, 0.5f), Radius = 0.3f, Arc = (a0, a1),
            Template = new BodyConfig.GenTemplate { Parts = { new BodyConfig.BlobSpec { Radii = V(0.05f, 0.05f, 0.05f) } } },
        };
        var ctx = new GenContext { EnemyId = "e" };
        Assert.True(((BlobDef)Expand(One(-10f, 10f), 1, ctx).Parts[0]).Center.DistanceTo(V(-0.3f, 0.5f)) < 1e-5f);
        Assert.True(((BlobDef)Expand(One(80f, 100f), 1, ctx).Parts[0]).Center.DistanceTo(V(0f, 0.5f, 0.3f)) < 1e-5f);
        // The crown's arc (-120, 120) keeps every copy at or behind 0.5 rad forward.
        var crown = One(-120f, 120f);
        crown.Jitter = 0.35f;
        Assert.All(Expand(crown, 8, ctx).Parts.Cast<BlobDef>(), p => Assert.True(p.Center.X <= 0.5f * 0.3f + 1e-5f, $"{p.Center}"));
    }

    [Fact]
    public void RadialTemplateBonesAndLengthJitter()
    {
        // entity_primordial's crown (spec 2.9): a Tendril bone template whose control polygon is
        // 0.1562 + 0.2000 + 0.2280 = 0.5842 long (W1.0 decision 28), lenJit [.50, .64], riding spine.2, joined
        // to the torso, a loft following the template bone.
        var tendril = new BoneDef("tendril", BoneRole.Tendril, null, 0, [V(0f, 0f), V(.12f, .10f), V(.24f, .26f), V(.30f, .48f)], [0, 1],
                                  FrameMode.Rmf, V(1f, 0f), null, null, null);
        var crown = new BodyConfig.RadialSpec
        {
            Id = "crown", Swatch = "body", Rides = "spine.2", JoinPart = "torso", JoinK = 0.03f, Center = V(-.02f, .74f), Radius = .18f,
            Arc = (-120f, 120f), Jitter = .35f, LenJitter = (.50f, .64f), Lod2 = true, Module = "tendril.crown",
            Template = new BodyConfig.GenTemplate
            {
                Bones = { new BodyConfig.BoneSpec { Def = tendril } },
                Parts = { new BodyConfig.LoftSpec { Bone = "tendril", Prof = [new(0f, .04f, .04f), new(.7f, .022f, .022f), new(1f, .006f, .006f)], CapEnd = CapKind.Point } },
            },
        };
        var res = Expand(crown, 8, new GenContext { EnemyId = "entity_primordial" });
        Assert.Equal(8, res.Bones.Count);
        Assert.Equal(8, res.Parts.Count);
        var nominal = MathF.Sqrt(.12f * .12f + .10f * .10f) + 0.2f + MathF.Sqrt(.06f * .06f + .22f * .22f);
        Assert.Equal(0.5842f, nominal, 3);
        for (var i = 0; i < 8; i++)
        {
            var bone = res.Bones[i];
            var scale = (.50f + .14f * H("entity_primordial", "crown", i + 70)) / nominal;
            Assert.Equal($"crown.{i}", bone.Id);
            Assert.Equal("spine", bone.Parent);
            Assert.Equal(2, bone.ParentJoint);
            Assert.Equal(BoneRole.Tendril, bone.Role);
            Assert.Equal(new[] { 0, 1 }, bone.Joints);
            Assert.Equal("tendril.crown", bone.Module);
            Assert.Equal(MathF.Sqrt(.12f * .12f + .10f * .10f) * scale, bone.Ctrl[0].DistanceTo(bone.Ctrl[1]), 5);
            Assert.Equal(0.2f * scale, bone.Ctrl[1].DistanceTo(bone.Ctrl[2]), 5);
            // Up is the template's +Y: every tendril rises by 0.48 x its scale.
            Assert.Equal(.48f * scale, bone.Ctrl[3].Y - bone.Ctrl[0].Y, 5);
            var part = Assert.IsType<LoftDef>(res.Parts[i]);
            Assert.Equal($"crown.{i}", part.Id);
            Assert.Equal($"crown.{i}", part.Bone);
            Assert.Null(part.Rides);
            Assert.Equal("torso", part.JoinPart);
            Assert.Equal(0.03f, part.JoinK);
            Assert.Equal("body", part.Swatch);
            Assert.Equal("crown", part.Group);
            Assert.Equal(.04f * scale, part.Prof[0].A, 6);
        }
        // The copies bake against their own bones.
        var splines = res.Bones.ToDictionary(b => b.Id, b => new BoneSpline(b.Ctrl, b.Frame, b.RmfRef), StringComparer.Ordinal);
        Assert.All(res.Parts, p => Assert.True(Bake(p, bones: splines).Distance(((LoftDef)p).Bone is { } b ? splines[b].PointAt(0.5f) : default) < 0f));
    }

    [Fact]
    public void TinesFollowTheLenRampAndStandOnTheirHost()
    {
        // inferno_drake's ridge rule (6 tines, len [.03, .02], W1.0 decision 27) on a straight host tail of
        // radius 0.1 whose bone has joints at ctrl 0 and 1 (s 0 and 0.5).
        var tailBone = Bone("tail", [V(0f, .5f), V(.5f, .5f), V(1f, .5f)]);
        var bones = Splines(tailBone);
        var host = Bake(BoneLoft("tail", tailBone, [new(0f, .1f, .1f), new(1f, .1f, .1f)], (0f, 1f)), cell: 0f, bones: bones);
        var ctx = new GenContext
        {
            EnemyId = "inferno_drake", Bones = bones, Host = id => id == "tail" ? host : null,
            Joints = [("root", Vector3.Zero), ("tail.0", V(0f, .5f)), ("tail.1", V(.5f, .5f))],
        };
        float[] at = [.1f, .25f, .4f, .55f, .7f, .85f];
        var ridge = new BodyConfig.TinesSpec { Id = "ridge", Swatch = "horn", Host = "tail", At = at, Side = V(0f, 1f), Len = [.03f, .02f], Radius = (.01f, .002f) };
        var res = Expand(ridge, 0, ctx);
        Assert.Equal(6, res.Parts.Count);
        var dir = V(0.3f, 1f).Normalized();
        for (var i = 0; i < 6; i++)
        {
            var len = .03f + (.02f - .03f) * i / 5f;
            var p = Assert.IsType<LoftDef>(res.Parts[i]);
            var bse = V(at[i], .5f + .8f * .1f);
            Assert.True(p.Ctrl[0].DistanceTo(bse) < 1e-4f, $"tine {i} base {p.Ctrl[0]} vs {bse}");
            Assert.True(p.Ctrl[1].DistanceTo(bse + dir * len * 0.6f + V(0f, .02f)) < 1e-4f, $"tine {i} mid");
            Assert.True(p.Ctrl[2].DistanceTo(bse + dir * len + V(0f, .05f)) < 1e-4f, $"tine {i} tip");
            Assert.Equal(at[i] < .5f ? "tail.0" : "tail.1", p.Rides);
            Assert.Equal((.01f, .002f), (p.Prof[0].A, p.Prof[^1].A));
            Assert.Equal(Fuse.Detail, p.Fuse);
            Assert.Equal($"ridge.{i}", p.Id);
        }
        // One length per tine when the list is complete, one length for all when it is single.
        ridge.Len = [.1f, .2f, .3f, .4f, .5f, .6f];
        var each = Expand(ridge, 0, ctx).Parts.Cast<LoftDef>().Select(p => (p.Ctrl[2] - V(0f, .05f) - p.Ctrl[0]).Length()).ToArray();
        for (var i = 0; i < 6; i++) Assert.Equal(ridge.Len[i], each[i], 4);
        ridge.Len = [.07f];
        Assert.All(Expand(ridge, 0, ctx).Parts.Cast<LoftDef>(), p => Assert.Equal(.07f, (p.Ctrl[2] - V(0f, .05f) - p.Ctrl[0]).Length(), 4));
    }

    [Fact]
    public void ScatterPiecesSitSunkOnTheHostWhereAllowed()
    {
        // golem_stone's capplates (App. A): 6 slabs over the top of the core sphere (r .225), ly in [.55, 1],
        // size [.8, 1.2], sink [.20, .25] of the piece height, tilt from the structure archetype [8, 12].
        var core = Bake(Blob("core", V(0f, .68f), V(.225f, .225f, .225f)) with { Rides = "spine.1" });
        var ctx = new GenContext { EnemyId = "golem_stone", Host = id => id == "core" ? core : null, ScatterTiltDeg = (8f, 12f) };
        var plates = new BodyConfig.ScatterSpec
        {
            Id = "capplates", Swatch = "light", Host = "core", Module = "plates.rock", Size = (.8f, 1.2f), Sink = (.20f, .25f),
            Where = new RegionWhen(null, null, null, null, null, (.55f, 1f), null, null, null, null, null, null, null),
            Template = new BodyConfig.GenTemplate { Parts = { new BodyConfig.SlabSpec { Half = V(.09f, .022f, .11f), Bevel = .012f } } },
        };
        var res = Expand(plates, 6, ctx);
        Assert.Equal(6, res.Parts.Count);
        Assert.Empty(res.Notices);
        foreach (var part in res.Parts)
        {
            var s = Assert.IsType<SlabDef>(part);
            var rel = s.Center - V(0f, .68f);
            var n = rel.Normalized();
            Assert.True(n.Y >= .55f - 0.02f, $"{s.Id} at ly {n.Y}");
            var size = s.Half.X / .09f;
            Assert.InRange(size, .8f - 1e-5f, 1.2f + 1e-5f);
            Assert.Equal(size, s.Half.Y / .022f, 4);
            Assert.Equal(.012f * size, s.Bevel, 5);
            var height = 2f * .022f * size;
            Assert.InRange(rel.Length(), .225f - .25f * height - 1e-4f, .225f - .20f * height + 1e-4f);
            var up = new Basis(s.Rot) * V(0f, 1f);
            var tilt = Mathf.RadToDeg(MathF.Acos(Math.Clamp(up.Dot(n), -1f, 1f)));
            Assert.InRange(tilt, 8f - 0.05f, 12f + 0.05f);
            Assert.Equal("spine.1", s.Rides);
            Assert.Equal("light", s.Swatch);
            Assert.Equal("capplates", s.Group);
            Assert.Equal("plates.rock", s.Module);
        }
        Assert.Equal(6, res.Parts.Select(p => p.Id).Distinct().Count());

        // A where nothing can satisfy places nothing and says so.
        plates.Where = new RegionWhen(null, null, null, null, null, (2f, 3f), null, null, null, null, null, null, null);
        var none = Expand(plates, 6, ctx);
        Assert.Empty(none.Parts);
        Assert.Contains(none.Notices, n => n.Contains("0 of 6", StringComparison.Ordinal));
    }

    // ---- the body field (VAS 2.4; fold-in VS2, PLAN F2) -----------------------------------------------------------

    /// <summary>
    /// An attachment by host word lands on the drawn surface and its depth sinks it by a fraction of the host radius,
    /// stated here without the publisher's arithmetic: on a sphere head of radius 0.1 at (0, 1.1, 0), the centre of an
    /// "up" cap is the sphere's top (0, 1.2, 0) with the normal straight up, and half sunk it is (0, 1.15, 0); a tail
    /// loft's tip band lands at distance 0 from the tail's own distance function; a word whose rule names a role this
    /// body lacks (an arm's finger) is one "no host" notice and no landing; the landmarks are every bone's root, joints
    /// and end.
    /// </summary>
    [Fact]
    public void AHostWordLandsOnTheDrawnSurfaceAndDepthSinksIt()
    {
        var head = new BoneDef("head", BoneRole.Head, null, 0, [V(0f, 1f), V(0f, 1.2f)], [0], FrameMode.Sagittal, V(1f, 0f), null, null, null);
        var tail = new BoneDef("tail", BoneRole.Tail, null, 0, [V(0f, .5f), V(-.5f, .5f)], [0], FrameMode.Sagittal, V(0f, 1f), null, null, null);
        var skull = Blob("skull", V(0f, 1.1f), V(.1f, .1f, .1f)) with { Rides = "head.0" };
        var tailLoft = BoneLoft("tailLoft", tail, [new(0f, .05f, .05f), new(1f, .05f, .05f)], (0f, 1f));
        var recipe = new BodyRecipe { EnemyId = "fixture.field", Bones = [head, tail], Parts = [skull, tailLoft] };
        var map = HostMap.Parse(System.Text.Json.Nodes.JsonNode.Parse("""
        { "crown": "top", "tip": "free end", "finger": "ring line",
          "_roots": { "body": {
            "crown":  [ { "role": "head", "cap": "up", "half": 30 } ],
            "tip":    [ { "role": "tail", "s": [0.9, 1.0], "face": "all" } ],
            "finger": [ { "role": "arm", "cap": "distal", "half": 40 } ] } } }
        """));
        Assert.Empty(map.Errors);
        var f = BodyField.Publish(recipe, map, "body");
        Assert.Equal(new[] { "crown", "tip" }, f.Hosts.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray());
        Assert.Equal(new[] { "head.root", "head.0", "head.end", "tail.root", "tail.0", "tail.end" }, f.Landmarks.Select(l => l.Name).ToArray());
        Assert.Equal("head", f.RoleOf("skull"));
        Assert.Equal("tail", f.RoleOf("tailLoft"));

        var notices = new List<string>();
        var top = Assert.Single(f.Land("crown", 0, 0, 0, notices));
        Assert.True((top.P - V(0f, 1.2f)).Length() < 1e-4f, $"the cap's centre landed at {top.P}, not the sphere's top");
        Assert.True(top.N.Dot(V(0f, 1f)) > 0.999f, $"the normal at the top is {top.N}");
        Assert.Equal(.1, top.Radius, 4);
        var sunk = Assert.Single(f.Land("crown", 0, 0, 0.5, notices));
        Assert.True((sunk.P - V(0f, 1.15f)).Length() < 1e-4f, $"half sunk landed at {sunk.P}");
        var rim = Assert.Single(f.Land("crown", 1, 0.25, 0, notices));
        Assert.True(Math.Abs((rim.P - V(0f, 1.1f)).Length() - .1f) < 1e-4f, $"the cap's rim point {rim.P} is off the sphere");
        Assert.InRange(Mathf.RadToDeg(MathF.Acos((rim.P - V(0f, 1.1f)).Normalized().Dot(V(0f, 1f)))), 30f - 0.05f, 30f + 0.05f);

        var shape = BodyGeometry.Bake(tailLoft, new Dictionary<string, BoneSpline>(StringComparer.Ordinal) { ["tail"] = new(tail.Ctrl, tail.Frame, tail.RmfRef) }, 0f, false);
        foreach (var (u, v) in new[] { (0.0, 0.0), (0.5, 0.3), (1.0, 0.75) })
        {
            var x = Assert.Single(f.Land("tip", u, v, 0, notices));
            Assert.True(Math.Abs(shape.Distance(x.P)) < 1e-4f, $"tip at ({u}, {v}) is {shape.Distance(x.P)} off the tail's surface");
            Assert.True(x.P.X < -.44f, $"tip at ({u}, {v}) is not near the tail's free end: {x.P}");
        }
        Assert.Empty(notices);
        Assert.Empty(f.Land("finger", 0, 0, 0, notices));
        Assert.Contains("no host 'finger'", Assert.Single(notices), StringComparison.Ordinal);
    }
}
