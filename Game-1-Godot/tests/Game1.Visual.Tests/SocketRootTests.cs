using Game1.Godot;
using Godot;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// THE SOCKET ROOT, HELD TO ITS GEOMETRY RATHER THAN TO ITS OWN FORMULA.
///
/// LiveCarrierField.SocketRoot is written as a correction to the authored point:
/// <c>W + (S - R) * (1 - min(x, 1))</c>, with the reach dropped behind the root. A test that restated
/// that expression and compared the two could not fail - that is exactly the lock this project has
/// already shipped once and called verified. So nothing below evaluates the correction. Every case is
/// BUILT from its primitives - an authored root R, a reach vector, the sample's own lateral and
/// vertical offset, a socket S, a local x - and the expected answer is stated in the terms the design
/// uses: the socket becomes the limb frame's origin, so a sample at x is <c>lerp(S, R + reach, x)</c>
/// plus its offset; behind the root it is <c>S</c> plus its offset; beyond the front it is untouched.
///
/// And every sampled test also proves it CAN fail. It asserts the number of cases it checked (a lock
/// that silently checked nothing is the other half of the named defect) and that the socket actually
/// moved the samples it checked, so an identity SocketRoot, or a generator that happened to put every
/// socket on its root, turns the suite red instead of green.
///
/// PRECISION. The inputs are Godot's float Vector3 and the expected values are computed in double
/// from the same float inputs. The 1e-6 and 1e-5 bounds from the build spec are per-component
/// absolute bounds, and they hold because every case keeps world coordinates within about 10 tiles of
/// the origin, where one float ulp is under 1e-6. They are a statement about the maths, not about a
/// position deep in a 100-tile world.
/// </summary>
public class SocketRootTests
{
    private const int SampleCount = 1000;

    // ---- the root: x = 0 -----------------------------------------------------------------------

    [Fact]
    public void RootSampleWithNoOffsetLandsOnTheSocket()
    {
        var checkedCases = 0;
        foreach (var c in RootCases())
        {
            var w = Authored(c.R, c.Reach, Vector3.Zero, 0f);
            var got = LiveCarrierField.SocketRoot(w, c.R, c.Reach, c.S, 0f);
            AssertNear(D3.Of(c.S), got, 1e-6, $"case {checkedCases}: root sample, zero offset");
            checkedCases++;
        }
        Assert.Equal(RootCases().Count(), checkedCases);
        Assert.True(checkedCases >= 6, $"only {checkedCases} root cases were checked");
    }

    [Fact]
    public void RootSampleWithAnOffsetLandsOnTheSocketPlusThatOffset()
    {
        var checkedCases = 0;
        foreach (var c in RootCases())
        {
            var w = Authored(c.R, c.Reach, c.Off, 0f);
            var got = LiveCarrierField.SocketRoot(w, c.R, c.Reach, c.S, 0f);
            AssertNear(D3.Of(c.S) + D3.Of(c.Off), got, 1e-6, $"case {checkedCases}: root sample with offset");
            checkedCases++;
        }
        Assert.True(checkedCases >= 6, $"only {checkedCases} root cases were checked");
    }

    // ---- inside the reach: 0 <= x <= 1 ------------------------------------------------------------

    [Fact]
    public void InsideTheReachTheSampleIsLerpFromSocketToFrontPlusItsOffset()
    {
        var rng = new SplitMix(0x50C4E7_0001UL);
        var checkedCases = 0;
        var maxMove = 0.0;
        for (var i = 0; i < SampleCount; i++)
        {
            var c = RandomCase(rng);
            // Both ends of the interval are sampled exactly, not merely approached: x = 0 is where
            // the socket must be exact and x = 1 is where the correction must have vanished.
            var x = i == 0 ? 0f : i == 1 ? 1f : (float)rng.Range(0.0, 1.0);
            var w = Authored(c.R, c.Reach, c.Off, x);

            var got = LiveCarrierField.SocketRoot(w, c.R, c.Reach, c.S, x);

            var front = D3.Of(c.R) + D3.Of(c.Reach);
            var expected = D3.Lerp(D3.Of(c.S), front, x) + D3.Of(c.Off);
            AssertNear(expected, got, 1e-5, $"sample {i}: x = {x}");

            maxMove = Math.Max(maxMove, (D3.Of(got) - D3.Of(w)).Length);
            checkedCases++;
        }

        Assert.Equal(SampleCount, checkedCases);
        // The expected answer and the authored point differ by (S - R)(1 - x). If they never differed
        // by much, a SocketRoot that returned W unchanged would pass every assertion above.
        Assert.True(maxMove > 0.5, $"the socket moved no sample by more than {maxMove:F4} tiles");
    }

    // ---- beyond the front: x >= 1 -----------------------------------------------------------------

    [Fact]
    public void AtAndBeyondTheFrontTheSampleIsUntouched()
    {
        var rng = new SplitMix(0x50C4E7_0002UL);
        float[] fixedX = { 1f, 1.0001f, 1.25f, 2f, 7.5f, float.PositiveInfinity };
        var checkedCases = 0;
        for (var i = 0; i < SampleCount; i++)
        {
            var c = RandomCase(rng);
            var x = i < fixedX.Length ? fixedX[i] : (float)rng.Range(1.0, 4.0);
            // The authored point is built at a finite x so an infinite x still has a finite sample
            // to leave alone: the question is what the socket does to it, not what x did to W.
            var w = Authored(c.R, c.Reach, c.Off, float.IsFinite(x) ? x : 3f);

            var got = LiveCarrierField.SocketRoot(w, c.R, c.Reach, c.S, x);

            // EXACT, not within a tolerance. A front figure is where the hit is; a socket that nudged
            // it by any amount would be drawing the blow somewhere the kernel did not test it.
            Assert.True(got == w, $"sample {i}: x = {x} moved {w} to {got}");
            checkedCases++;
        }
        Assert.Equal(SampleCount, checkedCases);
    }

    // ---- behind the root: x < 0 -------------------------------------------------------------------

    [Fact]
    public void BehindTheRootTheReachCollapsesAndOnlyTheOffsetSurvives()
    {
        var rng = new SplitMix(0x50C4E7_0003UL);
        var checkedCases = 0;
        var maxCollapsed = 0.0;
        for (var i = 0; i < SampleCount; i++)
        {
            var c = RandomCase(rng);
            // -0.35 is dragon_tail_sweep's beam start, the one shipped primary authored behind its
            // root; it is pinned by name rather than left to the generator to find.
            var x = i == 0 ? -0.35f : (float)rng.Range(-1.5, -1e-4);
            var w = Authored(c.R, c.Reach, c.Off, x);

            var got = LiveCarrierField.SocketRoot(w, c.R, c.Reach, c.S, x);

            AssertNear(D3.Of(c.S) + D3.Of(c.Off), got, 1e-5, $"sample {i}: x = {x}");

            // What the x >= 0 rule would have drawn here, extended past the root: the negative reach
            // survives and the beam runs back through the body. The collapse must actually remove it.
            var extended = D3.Lerp(D3.Of(c.S), D3.Of(c.R) + D3.Of(c.Reach), x) + D3.Of(c.Off);
            maxCollapsed = Math.Max(maxCollapsed, (D3.Of(got) - extended).Length);
            checkedCases++;
        }

        Assert.Equal(SampleCount, checkedCases);
        Assert.True(maxCollapsed > 0.5,
            $"the collapse never removed more than {maxCollapsed:F4} tiles of negative reach");
    }

    [Fact]
    public void BothBranchesAgreeAtTheRoot()
    {
        var rng = new SplitMix(0x50C4E7_0004UL);
        var checkedCases = 0;
        for (var i = 0; i < SampleCount; i++)
        {
            var c = RandomCase(rng);
            var atZero = LiveCarrierField.SocketRoot(Authored(c.R, c.Reach, c.Off, 0f), c.R, c.Reach, c.S, 0f);
            var negZero = LiveCarrierField.SocketRoot(Authored(c.R, c.Reach, c.Off, -0f), c.R, c.Reach, c.S, -0f);
            const float JustBehind = -1e-6f;
            var behind = LiveCarrierField.SocketRoot(Authored(c.R, c.Reach, c.Off, JustBehind),
                                                     c.R, c.Reach, c.S, JustBehind);

            AssertNear(D3.Of(atZero), negZero, 1e-6, $"sample {i}: x = -0");
            AssertNear(D3.Of(atZero), behind, 1e-5, $"sample {i}: x just behind the root");
            checkedCases++;
        }
        Assert.Equal(SampleCount, checkedCases);
    }

    // ---- the identity ----------------------------------------------------------------------------

    [Fact]
    public void SocketOnTheAuthoredRootIsTheIdentityForward()
    {
        var rng = new SplitMix(0x50C4E7_0005UL);
        var checkedCases = 0;
        var collapsedSomething = false;
        for (var i = 0; i < SampleCount; i++)
        {
            var c = RandomCase(rng);
            var x = (float)rng.Range(0.0, 3.0);
            var w = Authored(c.R, c.Reach, c.Off, x);

            var got = LiveCarrierField.SocketRoot(w, c.R, c.Reach, c.R, x);
            Assert.True(got == w, $"sample {i}: x = {x}, S == R moved {w} to {got}");

            // The identity is claimed for x >= 0 ONLY. Behind the root, a socket that sits exactly on
            // the authored root still collapses the reach - the tail is meant to start at the socket
            // whatever the socket is - so an implementation that made x < 0 an identity too would be
            // quietly undoing the collapse.
            var xb = -(float)rng.Range(0.1, 1.0);
            var wb = Authored(c.R, c.Reach, c.Off, xb);
            var gotBehind = LiveCarrierField.SocketRoot(wb, c.R, c.Reach, c.R, xb);
            if ((D3.Of(gotBehind) - D3.Of(wb)).Length > 0.05) collapsedSomething = true;
            checkedCases++;
        }
        Assert.Equal(SampleCount, checkedCases);
        Assert.True(collapsedSomething, "with S == R, no sample behind the root was collapsed");
    }

    // ---- a broken pose ---------------------------------------------------------------------------

    [Fact]
    public void NonFiniteSocketReturnsTheAuthoredPoint()
    {
        float[] poison = { float.NaN, float.PositiveInfinity, float.NegativeInfinity };
        float[] xs = { -0.35f, 0f, 0.5f, 1f, 1.2f };
        var rng = new SplitMix(0x50C4E7_0006UL);
        var checkedCases = 0;
        for (var axis = 0; axis < 3; axis++)
            foreach (var bad in poison)
                foreach (var x in xs)
                {
                    var c = RandomCase(rng);
                    var s = c.S;
                    s[axis] = bad;
                    var w = Authored(c.R, c.Reach, c.Off, x);

                    var got = LiveCarrierField.SocketRoot(w, c.R, c.Reach, s, x);
                    Assert.True(got == w, $"socket {s}, x = {x}: {w} became {got}");
                    checkedCases++;
                }
        Assert.Equal(3 * poison.Length * xs.Length, checkedCases);
    }

    // ---- a straight stroke stays straight ---------------------------------------------------------

    [Fact]
    public void StraightUnlaggedBeamStaysCollinear()
    {
        const int Beams = 40, Points = 64;
        var rng = new SplitMix(0x50C4E7_0007UL);
        var checkedBeams = 0;
        var maxDeviation = 0.0;
        for (var b = 0; b < Beams; b++)
        {
            // UNLAGGED: every sample of the beam shares one mount parameter, so one R and one reach.
            // The beam is straight in the limb frame but slanted - its offset grows linearly with x -
            // because a beam lying on the frame's own axis would be collinear under almost any rule.
            var c = RandomCase(rng);
            var slope = RandomOffset(rng, c.Reach);

            var pts = new Vector3[Points];
            for (var k = 0; k < Points; k++)
            {
                var x = k / (float)(Points - 1);
                var off = c.Off + slope * x;
                pts[k] = LiveCarrierField.SocketRoot(Authored(c.R, c.Reach, off, x), c.R, c.Reach, c.S, x);
            }

            // The beam must genuinely have been re-rooted, or collinearity proves nothing.
            AssertNear(D3.Of(c.S) + D3.Of(c.Off), pts[0], 1e-5, $"beam {b}: first point");

            // A seeded socket can land near the front, shrinking the whole beam to a point; that beam
            // is trivially collinear and its line is too short to measure against, so it is skipped
            // and COUNTED, and the test demands that most beams were genuinely measured.
            var a = D3.Of(pts[0]);
            var dir = D3.Of(pts[Points - 1]) - a;
            if (dir.Length < 0.1) continue;
            for (var k = 1; k < Points - 1; k++)
                maxDeviation = Math.Max(maxDeviation, DistanceToLine(D3.Of(pts[k]), a, dir));
            checkedBeams++;
        }
        Assert.True(checkedBeams >= Beams * 3 / 4, $"only {checkedBeams} of {Beams} beams were measured");
        Assert.True(maxDeviation <= 1e-5, $"a straight beam bent by {maxDeviation:E3} tiles");
    }

    // ---- construction ----------------------------------------------------------------------------

    /// <summary>One authored stroke frame and a socket, built from primitives.</summary>
    private readonly record struct Case(Vector3 R, Vector3 Reach, Vector3 Off, Vector3 S);

    /// <summary>
    /// The sample as the renderer maps it today, without a socket: the root, x of the way along the
    /// reach, plus the sample's own offset. Summed in double and rounded once, so the only float error
    /// in the "given" point is a single rounding.
    /// </summary>
    private static Vector3 Authored(Vector3 r, Vector3 reach, Vector3 off, float x)
        => (D3.Of(r) + D3.Of(reach) * x + D3.Of(off)).ToVector3();

    /// <summary>
    /// A frame with the reach in the ground plane (the reach vector has no Y: sim x and y map to
    /// world X and Z), an offset made of a lateral part perpendicular to the reach and a vertical
    /// part, and a socket kept at least a quarter tile from the root so no case is quietly the
    /// identity.
    /// </summary>
    private static Case RandomCase(SplitMix rng)
    {
        var r = new Vector3((float)rng.Range(-5, 5), (float)rng.Range(0, 1.5), (float)rng.Range(-5, 5));
        var ang = rng.Range(0, 2 * Math.PI);
        var len = rng.Range(0.5, 3.0);
        var reach = new Vector3((float)(Math.Cos(ang) * len), 0f, (float)(Math.Sin(ang) * len));
        var off = RandomOffset(rng, reach);

        var d = new D3(rng.Range(-1.5, 1.5), rng.Range(-1.0, 1.0), rng.Range(-1.5, 1.5));
        if (d.Length < 0.25) d = d + new D3(0.5, 0, 0);
        var s = (D3.Of(r) + d).ToVector3();
        return new Case(r, reach, off, s);
    }

    private static Vector3 RandomOffset(SplitMix rng, Vector3 reach)
    {
        var lat = new D3(-reach.Z, 0, reach.X);
        lat = lat * (1.0 / lat.Length);
        return (lat * rng.Range(-0.6, 0.6) + new D3(0, rng.Range(-0.6, 0.6), 0)).ToVector3();
    }

    /// <summary>
    /// Hand-picked root cases in addition to seeded ones: an axis-aligned reach, a socket straight
    /// above the root (a MAW over its hip), a socket BEHIND the root, and coordinates that are exact
    /// in binary, so a sign slip in the correction cannot hide inside a rounding tolerance.
    /// </summary>
    private static IEnumerable<Case> RootCases()
    {
        yield return new Case(new Vector3(0, 0, 0), new Vector3(2, 0, 0), new Vector3(0, 0.5f, 0.25f),
                              new Vector3(0.5f, 1, 0));
        yield return new Case(new Vector3(1, 0.5f, -2), new Vector3(0, 0, 1.5f), new Vector3(0.25f, -0.125f, 0),
                              new Vector3(1, 1.75f, -2));
        yield return new Case(new Vector3(-3, 0, 3), new Vector3(1, 0, 1), new Vector3(0.5f, 0, -0.5f),
                              new Vector3(-3.5f, 0.75f, 2.5f));
        var rng = new SplitMix(0x50C4E7_0008UL);
        for (var i = 0; i < 8; i++) yield return RandomCase(rng);
    }

    // ---- checks ----------------------------------------------------------------------------------

    private static void AssertNear(D3 expected, Vector3 got, double tol, string what)
    {
        var err = Math.Max(Math.Abs(got.X - expected.X),
                  Math.Max(Math.Abs(got.Y - expected.Y), Math.Abs(got.Z - expected.Z)));
        Assert.True(err <= tol,
            $"{what}: expected ({expected.X:F7}, {expected.Y:F7}, {expected.Z:F7}), got {got}, error {err:E3} > {tol:E0}");
    }

    private static double DistanceToLine(D3 p, D3 a, D3 dir)
    {
        var ap = p - a;
        var t = (ap.X * dir.X + ap.Y * dir.Y + ap.Z * dir.Z) / (dir.X * dir.X + dir.Y * dir.Y + dir.Z * dir.Z);
        return (ap - dir * t).Length;
    }

    /// <summary>Double-precision vector for the expected side, so the reference carries no float
    /// error of its own.</summary>
    private readonly record struct D3(double X, double Y, double Z)
    {
        public static D3 Of(Vector3 v) => new(v.X, v.Y, v.Z);
        public Vector3 ToVector3() => new((float)X, (float)Y, (float)Z);
        public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
        public static D3 operator +(D3 a, D3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static D3 operator -(D3 a, D3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static D3 operator *(D3 a, double k) => new(a.X * k, a.Y * k, a.Z * k);
        public static D3 Lerp(D3 a, D3 b, double t) => a + (b - a) * t;
    }

    /// <summary>
    /// SplitMix64. A fixed, fully specified sequence rather than System.Random, whose algorithm is an
    /// implementation detail of the runtime: the thousand cases must be the same thousand on every
    /// machine or a failure could not be reproduced by the person reading it.
    /// </summary>
    private sealed class SplitMix
    {
        private ulong _s;
        public SplitMix(ulong seed) => _s = seed;

        public double Next01()
        {
            var z = _s += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            z ^= z >> 31;
            return (z >> 11) * (1.0 / (1UL << 53));
        }

        public double Range(double lo, double hi) => lo + (hi - lo) * Next01();
    }
}
