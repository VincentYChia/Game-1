using Game1.Core;
using Game1.Core.Combat;
using Game1.Core.Combat.Sweep;
using Game1.Core.Content;
using Game1.Core.Data;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// FIRST CONTACT OF A SWINGING BLADE, against the geometry itself (WEAPON_INTEGRATION_SPEC, D3 and D4;
/// Appendix D, W2G1, the task W2-kernelfix).
///
/// SweepContact.Arc used to take first contact from the tangent of an INFINITE ray, asin(rr/d), for
/// every target. A blade is a finite segment, so once the ray's tangent point lies beyond the tip that
/// angle is wrong both ways: when it fell before the swing's start the solve answered "no hit" although
/// the tip then swept through the target inside the span (gate-W2: WEAPON_SELFTEST in=F for the dagger,
/// spear and staff, and dead-ahead clicks the gate admitted whiffing on golem_stone and every tier-4
/// enemy), and when it fell inside the span it reported contact early - or at all, for a target the tip
/// never actually reached before the swing ended.
///
/// What is asserted, and how each can fail:
///   - the named blind bands gate-W2 found (three narrow arcs at hurtbox 0.8, the spear at 0.4 inside its
///     announced 4.00 contact limit, bare hands against golem_stone and the tier-4 size inside the gate)
///     each take exactly one contact on the real per-tick kernel, in both sweep directions;
///   - D4 made executable: for every class, every shipped enemy hurtbox size and every distance up to
///     the click gate, dead ahead and across the span, the real kernel lands;
///   - the kernel hits EXACTLY the targets the swept blade overlaps - no false hit, no miss - and its
///     contact is the blade's first touch, all against an independent reference (the blade's closest
///     approach, computed here with no kernel code, itself checked against a dense angular sample).
///
/// The mutation that turns this red is the old solve itself: SweepContact.Arc taking asin(rr/d) for
/// every target and asking BladeTouches only when that angle lands before the span. Measured against
/// it (W2-kernelfix RESULT.md), 68 of the 84 cases are red: every named band case misses,
/// AClickTheGateAdmitsAlwaysLands fails for all nine arc classes (the bow's arrow is another solve), the
/// no-false-hit and no-miss theories fail on 12 of the 13 carriers (all but the full 360-degree sweep) and
/// the first-touch theory on all 13. The same mutation also turns SweepCarrierRulesTests'
/// UncappedCarriersAreUnchanged red, on the three arc lines this fix re-pinned.
/// </summary>
public class SweepTipContactTests
{
    private const double Tick = 1000.0 / 60.0;
    private readonly ITestOutputHelper _out;

    public SweepTipContactTests(ITestOutputHelper output) => _out = output;

    // ---- the carriers ------------------------------------------------------------------------------

    /// <summary>A class's carrier exactly as StartMeleeSwing compiles it (the class attack, its ease,
    /// the alternating sweep direction, CombatHeightGate 2.0), at the origin facing 0; the bow's arrow
    /// as the bow branch compiles it (FromProjectile).</summary>
    private static SweepSpec Carrier(string cls, int sweepDir, SweepEase ease = SweepEase.Linear)
    {
        var strike = PlayerStrikes.ForClass(cls, new CombatDataLoader());
        var spec = strike.Projectile is { } arrow
            ? SweepCompiler.FromProjectile(arrow, "player", 0, 0, 0, 0)
            : SweepCompiler.FromAttack(strike.Attack, "player", 0, 0, 0, 0, ease, sweepDir);
        spec.HeightGate = 2.0;
        return spec;
    }

    /// <summary>Contacts the real per-tick kernel (SweepSystem.Step at 60 Hz) makes on one stationary
    /// target over the carrier's whole life - the path every swing in the game walks.</summary>
    private static int Contacts(SweepSpec spec, double x, double y, double h)
    {
        var sys = new SweepSystem();
        sys.Spawn(spec);
        var targets = new[] { new Hurtbox("enemy", h) { WorldX = x, WorldY = y } };
        var n = 0;
        for (var i = 0; i < 4000 && sys.Active.Count > 0; i++) n += sys.Step(Tick, targets).Count;
        return n;
    }

    /// <summary>Every distinct hurtbox radius a shipped enemy has (base content plus every installed
    /// update), from the loaded database rather than typed, so a new size is covered the day it ships.</summary>
    private static List<double> ShippedHurtboxRadii()
    {
        var root = ContentPaths.TryGetContentRoot()!;
        var db = new EnemyDatabase();
        db.LoadFromFiles(root);
        UpdateLoader.LoadEnemyUpdates(root, db);
        var radii = db.Enemies.Values.Select(e => e.HurtboxRadius).Distinct().OrderBy(r => r).ToList();
        Assert.True(radii.Count >= 8, $"expected the 8 shipped hurtbox sizes, loaded {radii.Count}");
        return radii;
    }

    // ---- the blind bands gate-W2 found ---------------------------------------------------------------

    /// <summary>
    /// A narrow arc at a big target dead ahead, between the gate and the contact limit (dagger 3.27-3.39,
    /// staff 3.51-3.79, spear 4.30-4.39 at hurtbox 0.8): the ray tangent lies before the span, so the old
    /// solve answered "no hit", while the TIP enters the target inside the span. These are the cells
    /// WEAPON_SELFTEST's in-probe (OuterReach + h - 0.05) fell into.
    /// </summary>
    [Theory]
    [InlineData("dagger", 0.8, 3.27)]
    [InlineData("dagger", 0.8, 3.35)]
    [InlineData("dagger", 0.8, 3.39)]
    [InlineData("staff", 0.8, 3.51)]
    [InlineData("staff", 0.8, 3.65)]
    [InlineData("staff", 0.8, 3.79)]
    [InlineData("spear", 0.8, 4.30)]
    [InlineData("spear", 0.8, 4.35)]
    [InlineData("spear", 0.8, 4.39)]
    public void ANarrowArcLandsOnABigTargetDeadAhead(string cls, double h, double d)
        => AssertLandsBothWays(cls, h, d, mustBeGated: false);

    /// <summary>The spear against an ordinary 0.4 target at 3.75-3.93, inside the 4.00 "contact limit
    /// dead ahead" section 2.1 announces: the old solve missed it although the tip passes through it.</summary>
    [Theory]
    [InlineData("spear", 0.4, 3.75)]
    [InlineData("spear", 0.4, 3.85)]
    [InlineData("spear", 0.4, 3.93)]
    public void TheSpearLandsInsideItsAnnouncedContactLimit(string cls, double h, double d)
        => AssertLandsBothWays(cls, h, d, mustBeGated: false);

    /// <summary>
    /// Clicks the GATE admits (d &lt;= GateReach + h + 0.5) that the old solve whiffed: bare hands at
    /// golem_stone (0.96, gate 3.26) and at the tier-4 size (1.2, gate 3.50), and the weapon classes
    /// gate-W2 found against the tier-4 sizes. The first two predate the weapon work (bare hands are
    /// bit-identical to before it), which is why D4's algebra alone could never have caught them.
    /// </summary>
    [Theory]
    [InlineData("unarmed", 0.96, 3.05)]
    [InlineData("unarmed", 0.96, 3.10)]
    [InlineData("unarmed", 0.96, 3.21)]
    [InlineData("unarmed", 1.2, 3.40)]
    [InlineData("unarmed", 1.2, 3.45)]
    [InlineData("unarmed", 1.2, 3.50)]
    [InlineData("sword_1h", 1.2, 3.45)]
    [InlineData("mace", 0.96, 3.10)]
    [InlineData("axe", 1.44, 3.55)]
    [InlineData("mace", 1.56, 4.00)]
    public void AGatedClickOnABigEnemyLands(string cls, double h, double d)
        => AssertLandsBothWays(cls, h, d, mustBeGated: true);

    private void AssertLandsBothWays(string cls, double h, double d, bool mustBeGated)
    {
        var strike = PlayerStrikes.ForClass(cls, new CombatDataLoader());
        // The cell must really be reachable, or "it lands" would be asserting a false hit.
        Assert.True(d <= strike.OuterReach + h, $"{cls}: {d} lies beyond the contact limit {strike.OuterReach + h}");
        if (mustBeGated)
            Assert.True(d <= strike.GateReach + h + 0.5, $"{cls}: {d} is not a click the gate admits");
        foreach (var dir in new[] { 1, -1 })
        {
            var n = Contacts(Carrier(cls, dir), d, 0, h);
            _out.WriteLine($"{cls} h={h} d={d} dir={dir}: {n} contact(s)");
            Assert.True(n == 1, $"{cls} (sweep {dir}) at {d:F2} tiles dead ahead, hurtbox {h}: {n} contacts, expected 1");
        }
    }

    // ---- D4, executable ------------------------------------------------------------------------------

    /// <summary>
    /// D4 says a click the gate admits can always land, and PlayerStrikeTests proves only its algebra
    /// (GateReach + 0.5 &lt;= OuterReach - 0.3). This runs the real kernel over every shipped enemy size
    /// and every distance from 0.05 tiles up to the gate (in 0.05 steps, the gate itself included):
    /// dead ahead, and for an arc class across the whole span (the bearing at 0, +-1/2 and +-1 of the
    /// half-span, so a target that drifted sideways during the windup is still covered), in both sweep
    /// directions and all four eases (the ease moves where each tick ends, never whether u = 1 is
    /// reached). For the bow the lateral cells sit half the arrow's contact radius (0.3 + h) off its
    /// line, either side. Every cell must take exactly one contact.
    /// </summary>
    [Theory]
    [MemberData(nameof(PlayerStrikeTests.AllClasses), MemberType = typeof(PlayerStrikeTests))]
    public void AClickTheGateAdmitsAlwaysLands(string cls)
    {
        var strike = PlayerStrikes.ForClass(cls, new CombatDataLoader());
        var bow = strike.Projectile is not null;
        var eases = bow ? new[] { SweepEase.Linear }
                        : new[] { SweepEase.Linear, SweepEase.In, SweepEase.Out, SweepEase.InOut };
        var dirs = bow ? new[] { 1 } : new[] { 1, -1 };
        // Fractions of the arc's half-span, or (bow) of the arrow's contact radius off its flight line.
        // The bow stops at half: its gate margin (0.3 tiles) is a margin ALONG the line, and a target
        // whose centre sits y off the line is touched only sqrt(rr^2 - y^2) before its centre, so at the
        // gate an arrow that ends its 10-tile travel can miss a target 0.9 rr off line (h 0.4: from
        // 10.35 tiles). That is the arrow's travel, not the arc solve; half of rr holds at every
        // shipped size (sqrt(1 - 0.25) rr >= h needs h <= 1.94).
        var lateral = bow ? new[] { 0.0, 0.5, -0.5 } : new[] { 0.0, 0.5, -0.5, 1.0, -1.0 };
        var cells = 0;
        var missed = 0;
        var examples = new List<string>();

        foreach (var h in ShippedHurtboxRadii())
        {
            var gate = strike.GateReach + h + 0.5;   // OutOfSwingReach refuses dist > this
            var distances = new List<double>();
            for (var k = 1; k * 0.05 < gate; k++) distances.Add(k * 0.05);
            distances.Add(gate);

            foreach (var ease in eases)
                foreach (var dir in dirs)
                {
                    // One spec per (ease, dir): with no pose provider SweepSystem never writes to it, so
                    // every cell below starts the same carrier from the same state.
                    var spec = Carrier(cls, dir, ease);
                    foreach (var d in distances)
                        foreach (var f in lateral)
                        {
                            double x, y;
                            if (bow)
                            {
                                y = f * (spec.CarrierRadius + h);
                                if (Math.Abs(y) > d) continue;
                                x = Math.Sqrt(d * d - y * y);
                            }
                            else
                            {
                                var bearing = PyMath.Radians(f * spec.ArcDegrees / 2.0);
                                x = d * Math.Cos(bearing);
                                y = d * Math.Sin(bearing);
                            }
                            cells++;
                            var n = Contacts(spec, x, y, h);
                            if (n == 1) continue;
                            missed++;
                            if (examples.Count < 12)
                                examples.Add($"h={h:0.00} d={d:0.00} lateral={f} dir={dir} ease={ease}: {n} contacts");
                        }
                }
        }

        _out.WriteLine($"{cls}: {cells} gated cells, {missed} that did not land");
        Assert.True(missed == 0,
            $"{cls}: {missed} of {cells} clicks the gate admits never land, e.g. " + string.Join("; ", examples));
    }

    // ---- exactness, against an independent reference -----------------------------------------------

    /// <summary>
    /// The carriers the exactness theories sweep: the nine player arc classes, plus four that reach
    /// corners the player classes cannot - an enemy's widest shipped arc (golem_stone's construct_smash,
    /// 187 degrees, range 3.12 + 0.6, compiled as BeginEnemySweep compiles it) and its narrowest long one
    /// (inferno_drake's beast_lunge, 35 degrees, 2.86 + 0.6), a guarded blade with an INNER radius and
    /// a carrier radius (the inner-end and thick-blade cases), and a full 360-degree sweep.
    /// </summary>
    public static IEnumerable<object[]> Carriers()
    {
        foreach (var kv in CombatGen.WeaponProfiles.Where(kv => kv.Value.Shape == "arc"))
            yield return new object[] { kv.Key };
        yield return new object[] { "enemy:smash187" };
        yield return new object[] { "enemy:lunge35" };
        yield return new object[] { "guarded" };
        yield return new object[] { "full360" };
    }

    private static SweepSpec Named(string name, int dir) => name switch
    {
        "enemy:smash187" => SweepCompiler.FromFootprint("arc", 3.12 + 0.6, 187, 1.0, 0.5, 3.72, 0.0, 0.0,
            518, "golem", 0, 0, 0, 0, SweepEase.Linear, dir),
        "enemy:lunge35" => SweepCompiler.FromFootprint("arc", 2.86 + 0.6, 35, 1.0, 0.5, 3.46, 0.0, 0.0,
            220, "drake", 0, 0, 0, 0, SweepEase.Linear, dir),
        "guarded" => new SweepSpec
        {
            Kind = SweepKind.Arc, Anchor = SweepAnchor.Fixed, FacingDeg = 30, ArcDegrees = 120,
            Radius = 2.6, InnerRadius = 0.5, CarrierRadius = 0.1, DurationMs = 300, SweepDir = dir,
            OwnerId = "probe",
        },
        "full360" => new SweepSpec
        {
            Kind = SweepKind.Arc, Anchor = SweepAnchor.Fixed, FacingDeg = -40, ArcDegrees = 360,
            Radius = 2.2, CarrierRadius = 0.0, DurationMs = 400, SweepDir = dir, OwnerId = "probe",
        },
        _ => Carrier(name, dir),
    };

    /// <summary>Target sizes the exactness grids use: the smallest and largest shipped hurtboxes, the
    /// two sizes gate-W2's bands were found at, and one off-grid size.</summary>
    private static readonly double[] GridSizes = { 0.4, 0.8, 1.2, 1.56, 0.27 };

    /// <summary>Blade angle at progress u: theta(u) = facing + dir * (-arc/2 + arc * u), the carrier's
    /// documented convention, written out here rather than calling SweepSystem.BladeAngle.</summary>
    private static double AngleAt(SweepSpec s, double u)
        => s.FacingDeg + s.SweepDir * (-s.ArcDegrees / 2.0 + s.ArcDegrees * u);

    /// <summary>Distance from (px, py) to the blade [inner, Radius] held at <paramref name="deg"/>,
    /// with its own point-to-segment code so the reference shares nothing with the kernel.</summary>
    private static double BladeDistance(SweepSpec s, double deg, double px, double py)
    {
        var rad = deg * Math.PI / 180.0;
        var c = Math.Cos(rad);
        var sn = Math.Sin(rad);
        var inner = Math.Max(0.0, s.InnerRadius);
        // In the blade's own frame the segment is [inner, Radius] on the x axis.
        var qx = (px - s.OriginX) * c + (py - s.OriginY) * sn;
        var qy = -(px - s.OriginX) * sn + (py - s.OriginY) * c;
        var along = Math.Clamp(qx, inner, s.Radius);
        return Math.Sqrt((qx - along) * (qx - along) + qy * qy);
    }

    private static double Wrap180(double deg) => ((deg % 360.0) + 540.0) % 360.0 - 180.0;

    /// <summary>
    /// The blade's closest approach to (px, py) while u runs over [u0, u1]: the distance at the swept
    /// angle nearest the target's bearing. That angle is the minimiser because the distance from a
    /// point to a segment through the pivot never decreases as the segment turns away from the point's
    /// bearing - the assumption <see cref="TheReferenceIsTheBladesTrueClosestApproach"/> checks against
    /// a dense sample, so the reference does not take the kernel's own reasoning on trust.
    /// </summary>
    private static double ClosestApproach(SweepSpec s, double u0, double u1, double px, double py)
    {
        var a0 = AngleAt(s, u0);
        var a1 = AngleAt(s, u1);
        var mid = (a0 + a1) / 2.0;
        var half = Math.Abs(a1 - a0) / 2.0;
        var bearing = Math.Atan2(py - s.OriginY, px - s.OriginX) * 180.0 / Math.PI;
        var nearest = mid + Math.Clamp(Wrap180(bearing - mid), -half, half);
        return BladeDistance(s, nearest, px, py);
    }

    /// <summary>Every target centre on a 0.07-tile grid (deliberately off the round numbers the radii
    /// use) over the square the blade can reach, for every target size.</summary>
    private static IEnumerable<(double X, double Y, double H)> Grid(SweepSpec s)
    {
        foreach (var h in GridSizes)
        {
            var extent = s.Radius + h + s.CarrierRadius + 0.2;
            var n = (int)Math.Ceiling(extent / 0.07);
            for (var i = -n; i <= n; i++)
                for (var j = -n; j <= n; j++)
                    yield return (s.OriginX + i * 0.07, s.OriginY + j * 0.07, h);
        }
    }

    /// <summary>Cells within 1e-9 of exact tangency are left out of the exactness theories: there
    /// "touches" and "does not" are both right to rounding, so neither answer can be a defect.</summary>
    private const double Tangency = 1e-9;

    /// <summary>
    /// NO FALSE HIT: a target the swept blade never comes within its contact radius of is never hit.
    /// The old solve failed this wherever the ray's tangent point lay beyond the tip while the tangent
    /// angle still fell inside the span (a lateral target near the span's far end, at long range).
    /// </summary>
    [Theory]
    [MemberData(nameof(Carriers))]
    public void ATargetTheBladeNeverOverlapsIsNeverHit(string carrier)
    {
        var (cells, wrong) = Sweep(carrier, (hit, overlaps) => hit.Hit && !overlaps);
        _out.WriteLine($"{carrier}: {cells} cells, {wrong.Count} false hits");
        Assert.True(wrong.Count == 0, $"{carrier}: {wrong.Count} false hits, e.g. {string.Join("; ", wrong.Take(8))}");
    }

    /// <summary>
    /// NO MISS: a target the swept blade does come within its contact radius of is always hit. The old
    /// solve failed this wherever the ray tangent fell before the span while the tip entered inside it,
    /// and for a target hugging the pivot whose window edge wrapped round past u = 1.
    /// </summary>
    [Theory]
    [MemberData(nameof(Carriers))]
    public void ATargetTheBladeOverlapsIsAlwaysHit(string carrier)
    {
        var (cells, wrong) = Sweep(carrier, (hit, overlaps) => !hit.Hit && overlaps);
        _out.WriteLine($"{carrier}: {cells} cells, {wrong.Count} misses");
        Assert.True(wrong.Count == 0, $"{carrier}: {wrong.Count} overlapping targets missed, e.g. {string.Join("; ", wrong.Take(8))}");
    }

    /// <summary>
    /// The contact IS the first touch: at the reported u the blade is within the contact radius, and at
    /// no u more than 1e-6 earlier was it already inside it. The old solve failed the first half for
    /// every tip-first target whose ray tangent fell inside the span (it reported contact early, at a
    /// blade angle that did not yet touch).
    /// </summary>
    [Theory]
    [MemberData(nameof(Carriers))]
    public void TheContactIsTheBladesFirstTouch(string carrier)
    {
        var wrong = new List<string>();
        var checkedCells = 0;
        foreach (var dir in new[] { 1, -1 })
        {
            var s = Named(carrier, dir);
            foreach (var (x, y, h) in Grid(s))
            {
                var rr = h + s.CarrierRadius;
                var hit = SweepContact.Arc(s, 0.0, 1.0, x, y, h);
                if (!hit.Hit || ClosestApproach(s, 0, 1, x, y) > rr - Tangency) continue;
                checkedCells++;
                var at = BladeDistance(s, AngleAt(s, hit.U), x, y);
                var earlier = hit.U > 1e-6 ? ClosestApproach(s, 0, hit.U - 1e-6, x, y) : double.MaxValue;
                if (at > rr + Tangency || earlier < rr - Tangency)
                    wrong.Add($"dir={dir} ({x:0.00},{y:0.00}) h={h}: u={hit.U:0.0000} blade at u {at:0.0000} vs rr {rr}, " +
                              $"closest before u {earlier:0.0000}");
            }
        }
        _out.WriteLine($"{carrier}: {checkedCells} hits checked, {wrong.Count} not the first touch");
        Assert.True(wrong.Count == 0, $"{carrier}: {wrong.Count} contacts are not the first touch, e.g. {string.Join("; ", wrong.Take(8))}");
    }

    /// <summary>One pass of the pure solve over a carrier's grid in both sweep directions, collecting
    /// the cells <paramref name="isWrong"/> flags (the tangency band left out).</summary>
    private static (int Cells, List<string> Wrong) Sweep(string carrier, Func<SweepHit, bool, bool> isWrong)
    {
        var wrong = new List<string>();
        var cells = 0;
        foreach (var dir in new[] { 1, -1 })
        {
            var s = Named(carrier, dir);
            foreach (var (x, y, h) in Grid(s))
            {
                var rr = h + s.CarrierRadius;
                var closest = ClosestApproach(s, 0, 1, x, y);
                if (Math.Abs(closest - rr) <= Tangency) continue;
                cells++;
                var hit = SweepContact.Arc(s, 0.0, 1.0, x, y, h);
                if (isWrong(hit, closest <= rr))
                    wrong.Add($"dir={dir} ({x:0.00},{y:0.00}) h={h}: hit={hit.Hit} u={hit.U:0.0000} closest {closest:0.0000} vs rr {rr}");
            }
        }
        return (cells, wrong);
    }

    /// <summary>
    /// The reference's one assumption, checked rather than trusted: over a dense sample of 1441 blade
    /// angles across the span, no sampled angle comes closer to the target than the closed-form closest
    /// approach (to rounding), and the best sample is within the sampling step of it. A reference that
    /// picked the wrong angle would be beaten by some sample here.
    /// </summary>
    [Theory]
    [MemberData(nameof(Carriers))]
    public void TheReferenceIsTheBladesTrueClosestApproach(string carrier)
    {
        const int samples = 1440;
        foreach (var dir in new[] { 1, -1 })
        {
            var s = Named(carrier, dir);
            var stepRad = s.ArcDegrees / samples * Math.PI / 180.0;
            for (var i = -12; i <= 12; i++)
                for (var j = -12; j <= 12; j++)
                {
                    var x = i * (s.Radius + 1.0) / 12.0 + 0.013;
                    var y = j * (s.Radius + 1.0) / 12.0 - 0.007;
                    var reference = ClosestApproach(s, 0, 1, x, y);
                    // The most a sample can miss the true minimum by: turning the blade one step moves it,
                    // relative to the target, by at most the target's distance from the pivot times the
                    // step, and a distance to a set changes no faster than the point moves.
                    var step = Math.Sqrt(x * x + y * y) * stepRad;
                    var best = double.MaxValue;
                    for (var k = 0; k <= samples; k++)
                        best = Math.Min(best, BladeDistance(s, AngleAt(s, (double)k / samples), x, y));
                    Assert.True(best >= reference - 1e-12,
                        $"{carrier} dir={dir} ({x:0.000},{y:0.000}): a sample came closer ({best}) than the reference ({reference})");
                    Assert.True(best - reference <= step + 1e-12,
                        $"{carrier} dir={dir} ({x:0.000},{y:0.000}): the reference ({reference}) is nowhere near the best sample ({best})");
                }
        }
    }
}
