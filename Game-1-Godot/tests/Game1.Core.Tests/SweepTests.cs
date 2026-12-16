using Game1.Core.Combat;
using Game1.Core.Combat.Sweep;
using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// The "attack == animation" contract, asserted rather than asserted-about.
///
/// The designer's ask: "if I swing, the hitbox should be along the visual distance — not instant or
/// delayed; treat every attack like a projectile." These tests pin the properties that makes that
/// true and fair: the front travels, only the front hurts, nothing is skipped between ticks, contact
/// order is geometric, and converting an instant hitbox into a sweep does not change time-to-hit.
/// </summary>
public class SweepTests
{
    private const double Tick = 1000.0 / 60.0;

    private static Hurtbox Target(string id, double x, double y, double r = 0.4, double z = 0)
    {
        var h = new Hurtbox(id, r) { WorldX = x, WorldY = y, WorldZ = z };
        return h;
    }

    private static SweepSpec Arc(double arcDeg = 90, double radius = 1.5, double durMs = 160,
                                 double facing = 0, int dir = 1) => new()
    {
        Kind = SweepKind.Arc,
        Anchor = SweepAnchor.Fixed,
        OriginX = 0,
        OriginY = 0,
        FacingDeg = facing,
        ArcDegrees = arcDeg,
        Radius = radius,
        DurationMs = durMs,
        SweepDir = dir,
        OwnerId = "player",
    };

    /// <summary>Run a sweep to completion, returning contacts in order.</summary>
    private static List<ContactEvent> RunToEnd(SweepSpec spec, params Hurtbox[] targets)
    {
        var sys = new SweepSystem();
        sys.Spawn(spec);
        var all = new List<ContactEvent>();
        for (var i = 0; i < 1000 && sys.Active.Count > 0; i++)
            all.AddRange(sys.Step(Tick, targets));
        return all;
    }

    // ---- the front travels: position in the arc decides WHEN you are hit ------------------------

    [Fact]
    public void ArcHitsEarlyTargetBeforeLateTarget()
    {
        // Sweep runs from -45° to +45°. A target at -40° is reached near the start, +40° near the end.
        var early = Target("early", Math.Cos(PyMath.Radians(-40)) * 1.0, Math.Sin(PyMath.Radians(-40)) * 1.0);
        var late = Target("late", Math.Cos(PyMath.Radians(40)) * 1.0, Math.Sin(PyMath.Radians(40)) * 1.0);

        var contacts = RunToEnd(Arc(), late, early);   // registration order deliberately reversed

        Assert.Equal(2, contacts.Count);
        Assert.Equal("early", contacts[0].TargetId);
        Assert.Equal("late", contacts[1].TargetId);
        Assert.True(contacts[0].ContactParam < contacts[1].ContactParam,
            "contact order must be geometric (by sweep progress), not registration order");
    }

    [Fact]
    public void ReversingSweepDirectionReversesContactOrder()
    {
        var a = Target("a", Math.Cos(PyMath.Radians(-40)), Math.Sin(PyMath.Radians(-40)));
        var b = Target("b", Math.Cos(PyMath.Radians(40)), Math.Sin(PyMath.Radians(40)));

        var forward = RunToEnd(Arc(dir: 1), a, b);
        var reversed = RunToEnd(Arc(dir: -1), a, b);

        Assert.Equal("a", forward[0].TargetId);
        Assert.Equal("b", reversed[0].TargetId);
    }

    [Fact]
    public void TargetBehindTheSweepIsNeverHit()
    {
        // Directly behind the attacker: outside the ±45° span at every u.
        var behind = Target("behind", -1.0, 0.0);
        Assert.Empty(RunToEnd(Arc(), behind));
    }

    // ---- only the front hurts, exactly once ----------------------------------------------------

    [Fact]
    public void EachTargetIsHitExactlyOncePerSweep()
    {
        var t = Target("t", 1.0, 0.0);
        var contacts = RunToEnd(Arc(), t);
        Assert.Single(contacts);
    }

    [Fact]
    public void RehitIntervalAllowsAChannelToTickRepeatedly()
    {
        var spec = Arc(durMs: 300);
        spec.RehitIntervalMs = 100;
        var contacts = RunToEnd(spec, Target("t", 1.0, 0.0));
        Assert.True(contacts.Count >= 2, $"a 300ms channel at 100ms cadence should re-hit; got {contacts.Count}");
    }

    [Fact]
    public void MaxTargetsCapsTheLedger()
    {
        var spec = Arc();
        spec.MaxTargets = 1;
        var a = Target("a", Math.Cos(PyMath.Radians(-40)), Math.Sin(PyMath.Radians(-40)));
        var b = Target("b", Math.Cos(PyMath.Radians(40)), Math.Sin(PyMath.Radians(40)));
        Assert.Single(RunToEnd(spec, a, b));
    }

    // ---- nothing is skipped between ticks ------------------------------------------------------

    [Fact]
    public void NoTargetIsSkippedAnywhereAlongTheArc()
    {
        // A ring of targets across the whole span: the per-tick sub-sectors must be exhaustive.
        var targets = new List<Hurtbox>();
        for (var deg = -44; deg <= 44; deg += 2)
            targets.Add(Target($"t{deg}", Math.Cos(PyMath.Radians(deg)) * 1.2,
                                          Math.Sin(PyMath.Radians(deg)) * 1.2));

        var contacts = RunToEnd(Arc(), targets.ToArray());
        Assert.Equal(targets.Count, contacts.Count);
    }

    [Fact]
    public void FastShortSweepStillTestsAtFullExtension()
    {
        // 10ms is under one tick: the expiring-tick test must still fire (a static hitbox would
        // otherwise vanish untested — the bug class this design exists to remove).
        var contacts = RunToEnd(Arc(durMs: 10), Target("t", 1.0, 0.0));
        Assert.Single(contacts);
    }

    [Fact]
    public void ContactOrderIsIndependentOfTickSize()
    {
        var a = Target("a", Math.Cos(PyMath.Radians(-40)), Math.Sin(PyMath.Radians(-40)));
        var b = Target("b", Math.Cos(PyMath.Radians(40)), Math.Sin(PyMath.Radians(40)));

        foreach (var dt in new[] { 8.0, Tick, 33.0 })
        {
            var sys = new SweepSystem();
            sys.Spawn(Arc());
            var got = new List<ContactEvent>();
            for (var i = 0; i < 1000 && sys.Active.Count > 0; i++) got.AddRange(sys.Step(dt, new[] { b, a }));
            Assert.Equal(2, got.Count);
            Assert.Equal("a", got[0].TargetId);
        }
    }

    // ---- projectiles cannot tunnel -------------------------------------------------------------

    [Fact]
    public void FastProjectileCannotTunnelThroughATarget()
    {
        // 20 tiles of travel in 50ms: without a swept capsule test the point would jump past.
        var spec = new SweepSpec
        {
            Kind = SweepKind.Point,
            Anchor = SweepAnchor.Fixed,
            OriginX = 0, OriginY = 0, FacingDeg = 0,
            Radius = 20, DurationMs = 50, CarrierRadius = 0.05,
            OwnerId = "player",
        };
        Assert.Single(RunToEnd(spec, Target("mid", 10.0, 0.0, 0.3)));
    }

    // ---- expanding ring: inner targets first ---------------------------------------------------

    [Fact]
    public void ExpandingDiscHitsNearTargetsBeforeFarOnes()
    {
        var spec = new SweepSpec
        {
            Kind = SweepKind.Disc,
            Anchor = SweepAnchor.Fixed,
            OriginX = 0, OriginY = 0,
            Radius = 4.0, DurationMs = 300, CarrierRadius = 0.1,
            OwnerId = "player",
        };
        var far = Target("far", 3.5, 0);
        var near = Target("near", 1.0, 0);

        var contacts = RunToEnd(spec, far, near);
        Assert.Equal(2, contacts.Count);
        Assert.Equal("near", contacts[0].TargetId);
    }

    // ---- the contact carries a place and a direction --------------------------------------------

    [Fact]
    public void ContactCarriesPointOnCarrierAndOutwardNormal()
    {
        var t = Target("t", 1.0, 0.0, 0.4);
        var c = Assert.Single(RunToEnd(Arc(), t));

        var d = Math.Sqrt(c.HitPoint.X * c.HitPoint.X + c.HitPoint.Y * c.HitPoint.Y);
        Assert.InRange(d, 0.0, 1.5 + 1e-9);          // the contact point lies on the blade

        var nlen = Math.Sqrt(c.Normal.X * c.Normal.X + c.Normal.Y * c.Normal.Y);
        Assert.InRange(nlen, 0.99, 1.01);            // unit normal, for knockback / spark bias
        Assert.InRange(c.ContactParam, 0.0, 1.0);
    }

    // ---- height gate ---------------------------------------------------------------------------

    [Fact]
    public void HeightGateExcludesTargetsAboveOrBelow()
    {
        var spec = Arc();
        spec.HeightGate = 2.0;
        Assert.Empty(RunToEnd(spec, Target("high", 1.0, 0.0, 0.4, z: 5.0)));
        Assert.Single(RunToEnd(spec, Target("level", 1.0, 0.0, 0.4, z: 0.0)));
    }

    // ---- the balance invariant -----------------------------------------------------------------

    [Fact]
    public void CentreParamIsDerivedFromGeometryNotAssumedHalf()
    {
        // The bug this pins: an earlier draft assumed a centred target sits at u = 0.5. It does not —
        // the blade touches the near edge asin(rr/d) BEFORE the centre bearing, so the true value is
        // much earlier. Asserting 0.5 would have shipped a 60-100ms balance break.
        var s = Arc(arcDeg: 50, radius: 1.8, durMs: 160);
        var u = s.CentreParamFor(distance: 1.8, targetRadius: 0.4);
        Assert.True(u < 0.45, $"centre param must be well below 0.5; got {u:F3}");
        Assert.True(u > 0.0);

        // Closer targets are contacted even earlier in the sweep.
        Assert.True(s.CentreParamFor(1.2, 0.4) < u);
    }

    [Fact]
    public void ResplitPreservesTimeToContactUsingTheDerivedParam()
    {
        // Time-to-contact must be identical before and after conversion, or every weapon silently
        // changes DPS. The invariant only holds with the DERIVED param.
        var s = Arc(arcDeg: 50, radius: 1.8, durMs: 400);
        const double windup = 600;
        var uc = s.CentreParamFor(1.8, 0.4);

        var w2 = SweepTiming.ResplitWindupMs(windup, s.DurationMs, uc);
        Assert.Equal(windup, w2 + s.DurationMs * uc, 6);
    }

    [Fact]
    public void EasingShapesProgressButKeepsEndpoints()
    {
        foreach (var e in new[] { SweepEase.Linear, SweepEase.In, SweepEase.Out, SweepEase.InOut })
        {
            Assert.Equal(0.0, SweepTiming.Shape(0, e), 9);
            Assert.Equal(1.0, SweepTiming.Shape(1, e), 9);
        }
        Assert.True(SweepTiming.Shape(0.5, SweepEase.Out) > 0.5, "ease-out is ahead at the midpoint");
        Assert.True(SweepTiming.Shape(0.5, SweepEase.In) < 0.5, "ease-in dwells at the start");
    }

    // ---- the property the contract is named after: the hitbox IS the visual --------------------

    [Fact]
    public void ContactFiresExactlyWhenTheDrawnBladeTouches_NoAngularLead()
    {
        // THE regression test for the padding bug. The old implementation reused the sector shape
        // test, which Minkowski-sums the sector with the target radius and fired contact while the
        // blade was still up to 8.4 degrees short of the target. If the hitbox is the visual, then at
        // the reported contact param the blade must be touching — distance to the blade == rr.
        foreach (var d in new[] { 1.0, 1.2, 1.5, 1.8 })
        {
            foreach (var bearing in new[] { -30.0, -10.0, 0.0, 15.0, 35.0 })
            {
                var spec = Arc(arcDeg: 90, radius: 2.0, durMs: 200);
                var t = Target("t", Math.Cos(PyMath.Radians(bearing)) * d,
                                    Math.Sin(PyMath.Radians(bearing)) * d);
                var contacts = RunToEnd(spec, t);
                if (contacts.Count == 0) continue;

                var u = contacts[0].ContactParam;
                if (u <= 1e-6) continue;          // already overlapping at sweep start: honest early contact

                var rad = PyMath.Radians(SweepSystem.BladeAngle(spec, u));
                var (bx, by) = HitboxGeometry.ClosestPointOnSegment(
                    spec.OriginX, spec.OriginY,
                    spec.OriginX + Math.Cos(rad) * spec.Radius,
                    spec.OriginY + Math.Sin(rad) * spec.Radius,
                    t.WorldX, t.WorldY);
                var gap = Math.Sqrt(Math.Pow(t.WorldX - bx, 2) + Math.Pow(t.WorldY - by, 2));
                var expected = t.Radius + spec.CarrierRadius;

                Assert.True(Math.Abs(gap - expected) < 0.02,
                    $"blade must be touching at contact (d={d}, bearing={bearing}): gap={gap:F4}, expected={expected:F4}");
            }
        }
    }

    [Fact]
    public void DiscContactFiresWhenTheRimReachesTheTarget()
    {
        var spec = new SweepSpec
        {
            Kind = SweepKind.Disc, Anchor = SweepAnchor.Fixed,
            OriginX = 0, OriginY = 0, Radius = 5.0, DurationMs = 400,
            CarrierRadius = 0.1, OwnerId = "p",
        };
        var t = Target("t", 3.0, 0.0, 0.4);
        var c = Assert.Single(RunToEnd(spec, t));
        // rim radius at contact should equal dist - (r + carrier)
        var rim = spec.Radius * c.ContactParam;
        Assert.Equal(3.0 - 0.5, rim, 2);
    }

    [Fact]
    public void LineContactFiresWhenTheTipReachesTheTarget()
    {
        var spec = new SweepSpec
        {
            Kind = SweepKind.Line, Anchor = SweepAnchor.Fixed,
            OriginX = 0, OriginY = 0, FacingDeg = 0, Radius = 4.0,
            DurationMs = 200, CarrierRadius = 0.1, OwnerId = "p",
        };
        var c = Assert.Single(RunToEnd(spec, Target("t", 2.0, 0.0, 0.3)));
        var tip = spec.Radius * c.ContactParam;
        Assert.Equal(2.0 - 0.4, tip, 2);
    }

    [Fact]
    public void ContactParamIsIndependentOfTickRate()
    {
        // Same geometry, different tick sizes: the EXACT contact param must agree, because it is
        // solved in closed form rather than discovered by stepping. This is what lets the headless
        // trainer at a different rate reproduce the game's combat.
        var t = Target("t", 1.4, 0.35, 0.4);
        var us = new List<double>();
        foreach (var dt in new[] { 4.0, 8.0, Tick, 25.0 })
        {
            var spec = Arc(arcDeg: 90, radius: 2.0, durMs: 240);
            var sys = new SweepSystem();
            sys.Spawn(spec);
            for (var i = 0; i < 2000 && sys.Active.Count > 0; i++)
            {
                var cs = sys.Step(dt, new[] { t });
                if (cs.Count > 0) { us.Add(cs[0].ContactParam); break; }
            }
        }
        Assert.Equal(4, us.Count);
        Assert.True(us.Max() - us.Min() < 0.02,
            $"contact param must not depend on tick rate; spread was {us.Max() - us.Min():F4}");
    }

    // ---- determinism ---------------------------------------------------------------------------

    [Fact]
    public void SweepIsDeterministicAcrossIdenticalRuns()
    {
        var targets = new[] { Target("a", 1.0, 0.3), Target("b", 0.9, -0.5), Target("c", 1.3, 0.1) };

        static string Key(List<ContactEvent> cs) =>
            string.Join("|", cs.Select(c => $"{c.TargetId}:{c.ContactParam:F9}:{c.HitPoint.X:F9},{c.HitPoint.Y:F9}"));

        var first = Key(RunToEnd(Arc(), targets));
        for (var i = 0; i < 5; i++)
            Assert.Equal(first, Key(RunToEnd(Arc(), targets)));
    }

    [Fact]
    public void OwnerAnchoredSweepFollowsTheAttackersPose()
    {
        // The swing travels with the body: a target only reachable after the attacker moves is hit.
        var spec = Arc();
        spec.Anchor = SweepAnchor.Owner;
        var ox = 0.0;
        var sys = new SweepSystem
        {
            Poses = (string id, out double x, out double y, out double f) =>
            { x = ox; y = 0; f = 0; return id == "player"; },
        };
        sys.Spawn(spec);

        var t = Target("t", 3.0, 0.0);
        var contacts = new List<ContactEvent>();
        for (var i = 0; i < 100 && sys.Active.Count > 0; i++)
        {
            ox += 0.25;                       // attacker advances while swinging
            contacts.AddRange(sys.Step(Tick, new[] { t }));
        }
        Assert.Single(contacts);
    }
}
