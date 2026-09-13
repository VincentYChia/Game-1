using Game1.Core.Combat;
using Game1.Core.Combat.Sweep;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// Does turning every attack into a sweep change WHAT IT HITS?
///
/// This is the question that decides whether the swept path can ship. The rest of the system can be
/// beautiful and still be unacceptable if converting the shipped footprints quietly shrinks (or
/// widens) every weapon's reach — that is a balance change disguised as a rendering change, and it
/// would be invisible until someone noticed the game got harder.
///
/// So this measures rather than asserts. A grid of target positions runs through BOTH paths — the
/// certified static footprint and the compiled sweep run to completion — and the disagreement is
/// counted and printed. The floors below were set from the measured numbers, not chosen first and
/// hoped for; they exist to catch a regression, not to bless the current value.
/// </summary>
public class SweepParityTests
{
    private const double Tick = 1000.0 / 60.0;
    private readonly ITestOutputHelper _out;

    public SweepParityTests(ITestOutputHelper output) => _out = output;

    /// <summary>The certified path: does the STATIC footprint contain this target?</summary>
    private static bool StaticHits(string shape, double radius, double arcDeg, double width,
                                   double height, double length, double offsetForward,
                                   double px, double py, double facingDeg,
                                   double tx, double ty, double tr)
    {
        var def = new HitboxDefinition
        {
            Shape = shape, Radius = radius, ArcDegrees = arcDeg,
            Width = width, Height = height, Length = length, OffsetForward = offsetForward,
        };
        var (hx, hy) = def.ComputeWorldPosition(px, py, facingDeg);
        return shape switch
        {
            "circle" => HitboxGeometry.CircleCircle(hx, hy, radius, tx, ty, tr),
            "rect" => HitboxGeometry.RectCircle(hx, hy, facingDeg, width, height, tx, ty, tr),
            "line" => HitboxGeometry.LineCircle(hx, hy, facingDeg, length, tx, ty, tr),
            _ => HitboxGeometry.ArcCircle(hx, hy, facingDeg, radius, arcDeg, tx, ty, tr),
        };
    }

    /// <summary>The swept path: does the carrier EVER touch this target over the whole active window?</summary>
    private static bool SweptHits(SweepSpec spec, double tx, double ty, double tr)
    {
        var sys = new SweepSystem();
        sys.Spawn(spec.Clone());
        var hb = new[] { new Hurtbox("t", tr) { WorldX = tx, WorldY = ty } };
        for (var i = 0; i < 400 && sys.Active.Count > 0; i++)
            if (sys.Step(Tick, hb).Count > 0) return true;
        return false;
    }

    private readonly record struct Parity(int Both, int Neither, int LostBySweep, int GainedBySweep)
    {
        public int Disagree => LostBySweep + GainedBySweep;
        public int Total => Both + Neither + Disagree;
        /// <summary>Agreement over the cells either path calls a hit — the number that matters.
        /// Counting the empty field as agreement would flatter any footprint to ~99%.</summary>
        public double HitAgreement => Both + Disagree == 0 ? 1.0 : (double)Both / (Both + Disagree);
    }

    /// <summary>Sweep a grid of target centres through both paths and tally the disagreement.</summary>
    private static Parity Compare(string shape, double radius, double arcDeg, double width,
                                  double height, double length, double offsetForward,
                                  double targetRadius, double facingDeg)
    {
        int both = 0, neither = 0, lost = 0, gained = 0;
        var spec = SweepCompiler.FromFootprint(
            shape, radius, arcDeg, width, height, length, offsetForward, 0.0,
            160.0, "player", 0, 0, 0, facingDeg);

        // 0.05-tile grid over a box comfortably larger than any footprint here.
        for (var gx = -400; gx <= 400; gx += 5)
        for (var gy = -400; gy <= 400; gy += 5)
        {
            var tx = gx / 100.0;
            var ty = gy / 100.0;
            var s = StaticHits(shape, radius, arcDeg, width, height, length, offsetForward,
                               0, 0, facingDeg, tx, ty, targetRadius);
            var w = SweptHits(spec, tx, ty, targetRadius);
            if (s && w) both++;
            else if (!s && !w) neither++;
            else if (s) lost++;
            else gained++;
        }
        return new Parity(both, neither, lost, gained);
    }

    [Fact]
    public void TheUnarmedSwingCoversWhatItsStaticFootprintCovered()
    {
        // The shipped unarmed/weapon default: arc, radius 1.5, 90 degrees, 0.8 tiles ahead.
        var p = Compare("arc", 1.5, 90.0, 1.0, 0.5, 2.0, 0.8, targetRadius: 0.4, facingDeg: 0);
        _out.WriteLine($"arc r1.5 a90 off0.8 tr0.4 -> both={p.Both} lost={p.LostBySweep} " +
                       $"gained={p.GainedBySweep} agreement={p.HitAgreement:P1}");

        // Floors from the measured run: agreement 73.1%, lost 3 of 1768, gained 646.
        //
        // Exact equality is impossible by construction — the swing pivots at the body rather than at
        // a sector hovering 0.8 tiles in front of it — so the two properties that actually matter are
        // asserted separately instead of hiding behind one aggregate:
        //
        //   LOST must be ~zero. An attack that used to connect and now whiffs is a balance change and
        //   a betrayal of muscle memory. Three cells out of 1768 is grid quantisation at the rim.
        //
        //   GAINED is allowed but BOUNDED. The swing genuinely does pass through the space beside the
        //   player that the detached sector never covered, so some gain is the feature working. Left
        //   unbounded, though, it is indistinguishable from the annulus bug this test first caught,
        //   so the swept region is held to within half again the certified area.
        Assert.True(p.LostBySweep < p.Both * 0.01,
            $"the sweep stopped reaching {p.LostBySweep} cells the static hitbox hit (of {p.Both})");
        Assert.True(p.Both + p.GainedBySweep < (p.Both + p.LostBySweep) * 1.5,
            $"swept region ballooned to {p.Both + p.GainedBySweep} cells against the certified " +
            $"{p.Both + p.LostBySweep}");
        Assert.True(p.HitAgreement > 0.70,
            $"swept footprint diverged too far from the certified one ({p.HitAgreement:P1})");
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(37.0)]
    [InlineData(90.0)]
    [InlineData(-128.0)]
    [InlineData(180.0)]
    public void ParityDoesNotDependOnWhichWayTheAttackerFaces(double facingDeg)
    {
        // A rotation-dependent parity would mean the compile leaks the sim's angle convention
        // somewhere — the exact class of bug that shows up as "attacks feel worse facing north".
        var p = Compare("arc", 1.5, 90.0, 1.0, 0.5, 2.0, 0.8, targetRadius: 0.4, facingDeg: facingDeg);
        _out.WriteLine($"facing {facingDeg,6:F0} -> agreement={p.HitAgreement:P1} " +
                       $"lost={p.LostBySweep} gained={p.GainedBySweep}");
        Assert.True(p.HitAgreement > 0.70, $"facing {facingDeg}: agreement {p.HitAgreement:P1}");
        Assert.True(p.LostBySweep < p.Both * 0.01, $"facing {facingDeg}: lost {p.LostBySweep}");
    }

    [Theory]
    [InlineData("circle", 2.0, 0.0)]
    [InlineData("circle", 1.2, 0.8)]
    [InlineData("line", 0.0, 0.5)]
    [InlineData("rect", 0.0, 0.6)]
    public void TheExactlyConvertibleShapesAreExactlyConverted(string shape, double radius, double offset)
    {
        // circle/line/rect compile to carriers whose FINAL frame is the static footprint itself, so
        // these must agree essentially perfectly. Anything less means the compile moved a frame.
        var p = Compare(shape, radius, 90.0, 1.0, 0.5, 2.0, offset, targetRadius: 0.4, facingDeg: 31.0);
        _out.WriteLine($"{shape} r{radius} off{offset} -> both={p.Both} lost={p.LostBySweep} " +
                       $"gained={p.GainedBySweep} agreement={p.HitAgreement:P1}");
        Assert.True(p.HitAgreement > 0.99, $"{shape}: agreement only {p.HitAgreement:P1}");
        Assert.Equal(0, p.LostBySweep);
    }

    [Fact]
    public void ASwingNeverReachesBehindThePlayer()
    {
        // REGRESSION. SweepContact.Arc clamped a negative contact parameter straight to u=0, meaning
        // "already touching when the swing begins". But the parameter comes through AngleDelta, which
        // WRAPS: a target 150 degrees round the player's back solves to a large negative u exactly
        // like one a hair inside the start angle. Both were admitted, so the region actually swept
        // was a two-thirds annulus — 3.1x the certified footprint, i.e. melee hitting enemies
        // standing behind you. The grid parity test is what surfaced it; this pins the specific case.
        var spec = SweepCompiler.FromFootprint("arc", 1.5, 90.0, 1, 0.5, 2, 0.8, 0,
                                               160.0, "player", 0, 0, 0, facingDeg: 0);
        for (var bearing = 100; bearing <= 260; bearing += 10)
        {
            var rad = PyMath.Radians(bearing);
            var tx = Math.Cos(rad) * 1.2;
            var ty = Math.Sin(rad) * 1.2;
            Assert.False(SweptHits(spec, tx, ty, 0.4),
                $"a swing facing +x reached a target at bearing {bearing} degrees");
        }
    }

    [Fact]
    public void ABeamNeverReachesBehindTheCaster()
    {
        // REGRESSION, same shape of bug in Cartesian form: proj is signed, so a target behind the
        // caster produced a large negative contact distance that was clamped to u=0. The beam hit
        // everything in a strip running BACKWARDS out of the caster — four times the certified
        // capsule's area.
        var spec = SweepCompiler.FromFootprint("line", 0, 0, 1, 0.5, 2.0, 0.5, 0,
                                               160.0, "player", 0, 0, 0, facingDeg: 0);
        foreach (var behind in new[] { -0.8, -1.5, -3.0, -6.0 })
            Assert.False(SweptHits(spec, behind, 0.0, 0.4),
                $"a beam aimed at +x reached a target {-behind:F1} tiles behind the caster");

        // ...and still reaches what it is aimed at, so the fix is not just "reject everything".
        Assert.True(SweptHits(spec, 1.5, 0.0, 0.4));
    }

    [Fact]
    public void ReachDeadAheadIsPreservedExactly()
    {
        // The one number a player can actually feel: how far in front of me can I hit?
        foreach (var (radius, offset) in new[] { (1.5, 0.8), (2.2, 0.5), (1.0, 1.0) })
        {
            var spec = SweepCompiler.FromFootprint("arc", radius, 90.0, 1, 0.5, 2, offset, 0,
                                                   160.0, "p", 0, 0, 0, 0);
            Assert.Equal(offset + radius, spec.Radius, 9);
        }
    }

    [Fact]
    public void ASectorSittingOnTheBodyKeepsItsOwnAngle()
    {
        // offset 0 is the degenerate case the subtended-angle formula must reduce to exactly, or
        // every offset-free attack silently changes width.
        Assert.Equal(90.0, SweepCompiler.SubtendedArcDegrees(0.0, 1.5, 90.0), 9);
        Assert.Equal(80.0, SweepCompiler.SubtendedArcDegrees(0.0, 2.0, 80.0), 9);

        // ...and an offset sector is NARROWER from the body, never wider. Copying arcDegrees across
        // would have widened every offset swing in the game.
        Assert.True(SweepCompiler.SubtendedArcDegrees(0.8, 1.5, 90.0) < 90.0);
        Assert.True(SweepCompiler.SubtendedArcDegrees(1.5, 1.0, 80.0) < 80.0);
    }

    [Fact]
    public void ConvertingAnAttackDoesNotChangeWhenItLands()
    {
        // Time-to-contact invariance, measured on the compiled spec rather than a hand-built one:
        // the travel time must come OUT of the windup, so a swing still connects when it used to.
        var atk = new AttackDefinition
        {
            AttackId = "test_swing", WindupMs = 300, ActiveMs = 160, RecoveryMs = 200,
            HitboxShape = "arc",
            HitboxParamsData = new HitboxParams { Radius = 1.5, ArcDegrees = 90, OffsetForward = 0.8 },
        };
        var spec = SweepCompiler.FromAttack(atk, "player", 0, 0, 0, 0);

        foreach (var distance in new[] { 1.0, 1.5, 2.0, 2.3 })
        {
            var u = spec.CentreParamFor(distance, 0.4);
            var windup = SweepTiming.ResplitWindupMs(atk.WindupMs, atk.ActiveMs, u);
            var landsAt = windup + atk.ActiveMs * u;
            _out.WriteLine($"d={distance:F1} u={u:F3} windup {atk.WindupMs:F0}->{windup:F0} lands@{landsAt:F0}ms");
            Assert.Equal(atk.WindupMs, landsAt, 6);
        }
    }

    [Fact]
    public void AnAttackTooShortToReSplitIsClampedRatherThanInverted()
    {
        // A fast jab cannot lend 160ms of travel out of an 80ms windup. The floor must hold, and the
        // attack must not end up with a negative or zero anticipation.
        var windup = SweepTiming.ResplitWindupMs(80, 400, 0.9);
        Assert.Equal(SweepTiming.MinWindupMs, windup);
        Assert.True(windup > 0);
    }
}
