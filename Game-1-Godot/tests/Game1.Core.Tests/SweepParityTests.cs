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

    /// <summary>The certified path: does the STATIC footprint contain this target?
    /// Takes the HitboxDefinition itself so the AttackDefinition overload of Compare can hand it
    /// exactly what CombatDataLoader.HitboxDefFromAttack builds - the footprint the game's static (F10)
    /// path really tests - rather than a hand-assembled copy of it.</summary>
    private static bool StaticHits(HitboxDefinition def, double px, double py, double facingDeg,
                                   double tx, double ty, double tr)
    {
        var (hx, hy) = def.ComputeWorldPosition(px, py, facingDeg);
        return def.Shape switch
        {
            "circle" => HitboxGeometry.CircleCircle(hx, hy, def.Radius, tx, ty, tr),
            "rect" => HitboxGeometry.RectCircle(hx, hy, facingDeg, def.Width, def.Height, tx, ty, tr),
            "line" => HitboxGeometry.LineCircle(hx, hy, facingDeg, def.Length, tx, ty, tr),
            _ => HitboxGeometry.ArcCircle(hx, hy, facingDeg, def.Radius, def.ArcDegrees, tx, ty, tr),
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
    /// <param name="halfWidth">Half the side of the square grid, in tiles. 4.0 is the box every
    /// hand-built footprint here was measured in, so their floors do not move; a longer weapon needs a
    /// box that still holds its whole reach plus the target, or "lost" cells would fall off the edge
    /// uncounted.</param>
    private static Parity Compare(string shape, double radius, double arcDeg, double width,
                                  double height, double length, double offsetForward,
                                  double targetRadius, double facingDeg, double halfWidth = 4.0)
    {
        var def = new HitboxDefinition
        {
            Shape = shape, Radius = radius, ArcDegrees = arcDeg,
            Width = width, Height = height, Length = length, OffsetForward = offsetForward,
        };
        var spec = SweepCompiler.FromFootprint(
            shape, radius, arcDeg, width, height, length, offsetForward, 0.0,
            160.0, "player", 0, 0, 0, facingDeg);
        return Tally(def, spec, targetRadius, facingDeg, halfWidth);
    }

    /// <summary>
    /// The same comparison for a real AttackDefinition, compiled down BOTH of the game's paths: the
    /// static footprint from CombatDataLoader.HitboxDefFromAttack (shape, radius, arc, offset) and the
    /// carrier from SweepCompiler.FromAttack. That is exactly what the swing and the static fallback
    /// compile, so this certifies the footprint the game swings, not one assembled by hand beside it.
    /// </summary>
    private static Parity Compare(AttackDefinition atk, double targetRadius, double facingDeg, double halfWidth)
        => Tally(CombatDataLoader.HitboxDefFromAttack(atk),
                 SweepCompiler.FromAttack(atk, "player", 0, 0, 0, facingDeg),
                 targetRadius, facingDeg, halfWidth);

    private static Parity Tally(HitboxDefinition def, SweepSpec spec, double targetRadius,
                                double facingDeg, double halfWidth)
    {
        int both = 0, neither = 0, lost = 0, gained = 0;

        // 0.05-tile grid over a box comfortably larger than the footprint. Integer hundredths so the
        // cell centres are exact decimals and the grid is identical on every run.
        var n = (int)Math.Round(halfWidth * 100.0);
        for (var gx = -n; gx <= n; gx += 5)
        for (var gy = -n; gy <= n; gy += 5)
        {
            var tx = gx / 100.0;
            var ty = gy / 100.0;
            var s = StaticHits(def, 0, 0, facingDeg, tx, ty, targetRadius);
            var w = SweptHits(spec, tx, ty, targetRadius);
            if (s && w) both++;
            else if (!s && !w) neither++;
            else if (s) lost++;
            else gained++;
        }
        return new Parity(both, neither, lost, gained);
    }

    [Fact]
    public void TheLoaderDefaultFootprintStaysCertified()
    {
        // Arc, radius 1.5, 90 degrees, 0.8 tiles ahead: CombatDataLoader.HitboxDefFromAttack's
        // null-coalescing DEFAULT, which no attack actually uses (bare hands swing r1.8 / 50 degrees,
        // and every class's own row is certified by EveryShippedArcClassCoversWhatItsStaticFootprintCovered
        // below). Kept because every earlier measurement of the compiler was taken on this footprint.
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

    /// <summary>
    /// THE FOOTPRINTS THE GAME SWINGS. Every arc class through PlayerStrikes.ForClass - the very
    /// definition the player's swing compiles - and the AttackDefinition overload, so the static
    /// footprint and the carrier come out of the game's own two compile paths. Same three floors as the
    /// loader-default fact. The bow is excluded by name: in play it fires an arrow, not an arc (spec D6).
    ///
    /// The grid's half-width is the reach plus the target plus the gate's grace, rounded up to the next
    /// 0.05, so the whole region either path can touch is inside it whatever the class's Radius.
    ///
    /// Mutation that turns it red: setting a row's Radius to 0.5 (agreement falls to about 59%), or a
    /// ForClass that compiled with the wrong range (the Radius assertion).
    /// </summary>
    [Theory]
    [MemberData(nameof(PlayerStrikeTests.ArcClasses), MemberType = typeof(PlayerStrikeTests))]
    public void EveryShippedArcClassCoversWhatItsStaticFootprintCovered(string cls)
    {
        Assert.NotEqual("bow", cls);
        var atk = PlayerStrikes.ForClass(cls, new CombatDataLoader()).Attack;
        var profile = CombatGen.WeaponProfiles[cls];
        Assert.Equal(CombatGen.WeaponReach(cls), atk.HitboxParamsData.Radius);
        Assert.Equal(profile.Arc, atk.HitboxParamsData.ArcDegrees);

        var r = CombatGen.WeaponReach(cls);
        var halfWidth = Math.Ceiling((0.8 + r + 0.4 + 0.5) * 20) / 20;
        var p = Compare(atk, targetRadius: 0.4, facingDeg: 0, halfWidth: halfWidth);
        var region = (double)(p.Both + p.GainedBySweep) / (p.Both + p.LostBySweep);
        _out.WriteLine($"{cls,-9} r{r} a{profile.Arc} box +/-{halfWidth:F2} -> both={p.Both} " +
                       $"lost={p.LostBySweep} gained={p.GainedBySweep} region x{region:F3} " +
                       $"agreement={p.HitAgreement:P1}");

        Assert.True(p.LostBySweep < p.Both * 0.01,
            $"{cls}: the sweep stopped reaching {p.LostBySweep} cells the static hitbox hit (of {p.Both})");
        Assert.True(p.Both + p.GainedBySweep < (p.Both + p.LostBySweep) * 1.5,
            $"{cls}: swept region ballooned to {p.Both + p.GainedBySweep} cells against the certified " +
            $"{p.Both + p.LostBySweep}");
        Assert.True(p.HitAgreement > 0.70,
            $"{cls}: swept footprint diverged too far from the certified one ({p.HitAgreement:P1})");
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
