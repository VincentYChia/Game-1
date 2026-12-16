using Game1.Godot;
using Godot;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// The deformer contract, which the whole "derive last, never transform a field" design rests on.
///
/// Anchors are not authored: a curve is bent and the anchor field is recomputed FROM the bent
/// samples. That buys decorators that follow a bend for free - and it only holds if two things are
/// true of every warp. An OPEN curve's ends must not move, or a bowed beam's ORIGIN and TIP drift
/// away from the places the gameplay says the beam starts and stops. A CLOSED ring must stay closed,
/// or the tube renderer draws a folded lobe at the seam. Both were broken in shipped code, neither
/// was visible to any test, and one of them (the twist seam) is reachable from the grammar's own
/// critical / precision / finisher family.
/// </summary>
public class DeformTests
{
    /// <summary>Amplitudes and frequencies wide enough to include anything the grammar or a row can ask for.</summary>
    public static TheoryData<float, float> Warps()
    {
        var d = new TheoryData<float, float>();
        foreach (var amp in new[] { 0.05f, 0.3f, 1f, 2.5f })
            foreach (var freq in new[] { 0.5f, 1f, 2f, 3.7f, 5f, 9f, 16f })
                d.Add(amp, freq);
        return d;
    }

    /// <summary>
    /// THE KEYSTONE. Bow a beam and the TIP anchor must sit exactly on the last sample of the BOWED
    /// curve - not on the last sample of the straight one it was generated from, and not on some
    /// stored copy of it. Nothing anywhere proved this, and it is the single claim that makes every
    /// bound decorator trustworthy: if the field were captured before the deform, a bowed beam would
    /// keep throwing its burst where the beam used to be.
    /// </summary>
    [Fact]
    public void DerivedAnchorsSitOnTheDeformedGeometry()
    {
        var s = Gen.Beam(4f);
        var curve = s.Curves[0];
        var straight = new List<Vector3>(curve.Pts);

        Deform.Bow(s, 1.25f, Vector3.Up);

        // The bend has to be real, or the rest of this proves nothing.
        Assert.True(Geometry.MaxDisplacement(straight, curve.Pts) > 1f,
            "the bow did not move the curve, so this test would pass on a no-op deformer");

        var field = s.Field();
        var tip = field.Points.Single(p => p.Name == "TIP");
        var origin = field.Points.Single(p => p.Name == "ORIGIN");

        Assert.Equal(curve.Pts[^1], tip.P);
        Assert.Equal(curve.Pts[0], origin.P);

        // And the path anchor samples the bent curve, not a chord across it.
        var path = field.Paths.Single(p => p.Name == "SPINE");
        Assert.True(path.Sample(0.5f).DistanceTo(curve.Sample(0.5f)) < 1e-5f);
        Assert.True(path.Sample(0.5f).Y > 1f, "the SPINE anchor is sampling a straight line, not the bow");
    }

    /// <summary>
    /// The same claim one layer up: a decorator bound AT the TIP of a bowed beam is placed on the
    /// bend. This is what a player actually sees, and it is the behaviour the anchor derivation
    /// exists to deliver.
    /// </summary>
    [Fact]
    public void ABoundDecoratorFollowsTheBend()
    {
        Env.Require();
        var spec = new VisualSpec
        {
            Gen = GenKind.Beam, Size = 2f, Colour = "fire",
            Binds = { new BindSpec { Mode = BindMode.At, Anchor = "TIP", Scale = 0.3f,
                                     Child = new VisualSpec { Gen = GenKind.Point, Colour = "fire" } } },
        };

        var flat = Assembler.Build(spec, out var flatStats);
        spec.Bow = 1.5f;
        var bowed = Assembler.Build(spec, out var bowedStats);

        Assert.Equal(0, flatStats.Unbound);
        Assert.Equal(0, bowedStats.Unbound);

        // A beam's TIP is an endpoint, so the bow leaves the decorator where it was - that is the
        // point of the sin envelope. What must follow the bend is the SPINE, so check there too.
        var flatTip = flat.Points.Single(p => p.Depth == 1).P;
        var bowedTip = bowed.Points.Single(p => p.Depth == 1).P;
        Assert.True(flatTip.DistanceTo(bowedTip) < 1e-4f,
            "the TIP moved under a bow; open-curve endpoints are supposed to be fixed");

        var spine = bowed.Curves.Single(c => c.Depth == 0);
        Assert.True(spine.Sample(0.5f).Y > 1f);
    }

    /// <summary>
    /// WARPS FIX ENDPOINTS, for every amplitude and frequency. Bow gets this from sin(pi t); Wave
    /// needed an envelope added, because a raw sin(2 pi f t) at a fractional frequency lifts the far
    /// end of the curve - and an anchor derived from a lifted end is an anchor that lies about where
    /// the beam stops.
    /// </summary>
    [Theory]
    [MemberData(nameof(Warps))]
    public void OpenCurveEndpointsSurviveEveryWarp(float amp, float freq)
    {
        var bow = Gen.Beam(3f);
        var bowStart = bow.Curves[0].Pts[0];
        var bowEnd = bow.Curves[0].Pts[^1];
        Deform.Bow(bow, amp, Vector3.Up);
        Assert.True(bow.Curves[0].Pts[0].DistanceTo(bowStart) < 1e-5f, "bow moved the first sample");
        Assert.True(bow.Curves[0].Pts[^1].DistanceTo(bowEnd) < 1e-5f, "bow moved the last sample");

        var wave = Gen.Beam(3f);
        var waveStart = wave.Curves[0].Pts[0];
        var waveEnd = wave.Curves[0].Pts[^1];
        Deform.Wave(wave, amp, freq, Vector3.Up);
        Assert.True(wave.Curves[0].Pts[0].DistanceTo(waveStart) < 1e-5f, $"wave({amp}x{freq}) moved the first sample");
        Assert.True(wave.Curves[0].Pts[^1].DistanceTo(waveEnd) < 1e-5f, $"wave({amp}x{freq}) moved the last sample");

        // The interior must still move, or "endpoints fixed" is being satisfied by doing nothing.
        Assert.True(wave.Curves[0].Pts.Skip(1).Take(wave.Curves[0].Count - 2)
                        .Any(p => Mathf.Abs(p.Y) > amp * 0.05f),
            $"wave({amp}x{freq}) flattened the whole interior");
    }

    public static TheoryData<int, float, float, float> RingWarps()
    {
        var d = new TheoryData<int, float, float, float>();
        // Facet counts the shipped shape table actually produces, plus the smooth defaults the
        // consumers substitute for a 0.
        foreach (var facets in new[] { 3, 5, 6, 7, 8, 12, 16, 24, 40, 48 })
            foreach (var amp in new[] { 0.1f, 0.6f })
                foreach (var freq in new[] { 1f, 3f, 12f })
                    foreach (var twist in new[] { 0f, 25f, 90f, 200f })
                        d.Add(facets, amp, freq, twist);
        return d;
    }

    /// <summary>
    /// A CLOSED RING STAYS CLOSED under every deformer, including twist.
    ///
    /// The old twist rotated each sample about the ring's own plane normal by an angle proportional
    /// to t. On a ring that is geometrically a no-op - it slides each sample around the same circle -
    /// except at the seam, where sample n-1 is carried PAST sample 0 and the closing segment runs
    /// backwards. The renderer drew that as a doubled, folded lobe: the "this was assembled" tell,
    /// and reachable from the grammar's critical / precision / finisher family. The seam is measured
    /// against the WIDEST gap the warps opened anywhere else along the same curve, so the claim is
    /// scale-free: it reads the same for a triangle, for a 48-gon, and for a violently waved ring.
    /// </summary>
    [Theory]
    [MemberData(nameof(RingWarps))]
    public void AClosedRingStaysClosedUnderEveryDeformer(int facets, float amp, float freq, float twist)
    {
        var s = Gen.Circle(1f, facets);
        Deform.Bow(s, amp, Vector3.Up);
        Deform.Wave(s, amp, freq, Vector3.Up);
        Deform.Twist(s, twist);
        Deform.Rotate(s, Vector3.Right, 90f);

        var c = s.Curves[0];
        Assert.True(c.Closed);
        var ratio = Geometry.SeamRatio(c);
        Assert.True(ratio < 1.5f,
            $"the seam of a {facets}-gon opened to {ratio:0.00}x the widest gap anywhere else along it, " +
            $"after bow/wave({amp}x{freq})/twist({twist} deg): the closing segment is a tear, not a segment");
    }

    /// <summary>
    /// A twist on a ring must do SOMETHING. The seam fix would be equally satisfied by a twist that
    /// quietly does nothing at all to a closed curve, which is precisely what the old rule amounted
    /// to everywhere except the seam - so the saddle is asserted here rather than assumed.
    /// </summary>
    [Fact]
    public void TwistingARingLiftsItOutOfItsPlane()
    {
        var s = Gen.Circle(1f, 48);
        var before = new List<Vector3>(s.Curves[0].Pts);
        Deform.Twist(s, 60f);
        var after = s.Curves[0].Pts;

        Assert.True(after.Max(p => Mathf.Abs(p.Y)) > 0.1f,
            "the ring is still flat: a twist that leaves a ring in its own plane is a no-op");
        // Two lobes up and two down - the saddle - so the lift must cancel around the loop.
        Assert.True(Mathf.Abs(after.Sum(p => p.Y)) < 0.05f * after.Count,
            "the twisted ring drifted off its plane instead of forming a saddle");
        Assert.True(Geometry.MaxDisplacement(before, after) > 0.1f);
    }

    /// <summary>
    /// THE THRESHOLD ACTUALLY DISCRIMINATES. The seam test above is only worth having if the rule it
    /// replaced would fail it, so the OLD rule is reproduced here - rotate every sample about the
    /// ring's own plane normal by totalDeg times t - and measured with the same instrument. It tears
    /// the seam by a wide margin, and (the reason it was never noticed) it changes nothing else at
    /// all: a rigid in-plane spin of a ring is geometrically a no-op, so the only visible artefact
    /// was one folded lobe where the tube closed.
    /// </summary>
    [Fact]
    public void TheSupersededTwistRuleWouldTearTheSeamThisTestMeasures()
    {
        var s = Gen.Circle(1f, 48);
        var c = s.Curves[0];
        var ctr = c.Centroid();
        var axis = c.Axis().Normalized();
        var rad = Mathf.DegToRad(200f);
        var before = new List<Vector3>(c.Pts);
        for (var i = 0; i < c.Pts.Count; i++)
            c.Pts[i] = ctr + (c.Pts[i] - ctr).Rotated(axis, rad * c.TOf(i));

        Assert.True(Geometry.SeamRatio(c) > 5f,
            "the old rule no longer tears the seam, so the closure test above is measuring nothing");

        // Every sample still sits on the original circle: the spin moved points along the ring and
        // nowhere else, which is why a defect this loud stayed invisible everywhere but the seam.
        foreach (var p in c.Pts)
            Assert.True(Mathf.Abs(p.DistanceTo(ctr) - 1f) < 1e-4f);
        Assert.True(Geometry.MaxDisplacement(before, c.Pts) > 0.5f, "the old rule did not move anything at all");
    }

    /// <summary>
    /// A straight beam has no volume to twist: its samples lie ON the chord the rotation uses as an
    /// axis. The open-curve rule is unchanged by the ring fix and this pins that, so a future
    /// "simplification" that gives both kinds the same rule shows up here.
    /// </summary>
    [Fact]
    public void TwistingAStraightBeamChangesNothing()
    {
        var s = Gen.Beam(3f);
        var before = new List<Vector3>(s.Curves[0].Pts);
        Deform.Twist(s, 180f);
        Assert.True(Geometry.MaxDisplacement(before, s.Curves[0].Pts) < 1e-5f);
    }
}
