namespace Game1.Core.Combat.Sweep;

/// <summary>The exact moment and place a carrier touches a target, solved in closed form.</summary>
public readonly struct SweepHit
{
    public readonly bool Hit;
    /// <summary>Progress at which the carrier first touches — exact, not tick-quantised.</summary>
    public readonly double U;
    public readonly double PointX;
    public readonly double PointY;

    public SweepHit(bool hit, double u = 0, double px = 0, double py = 0)
    { Hit = hit; U = u; PointX = px; PointY = py; }

    public static readonly SweepHit None = new(false);
}

/// <summary>
/// CLOSED-FORM CONTACT. Deliberately NOT "call the existing shape test on a thin sub-shape".
///
/// That approach looks like sound reuse and is quietly wrong: <see cref="HitboxGeometry.ArcCircle"/>
/// grows capsules around the sector's edge rays, so the region actually tested is the sector
/// Minkowski-summed with the target's radius. The contact then fires while the drawn blade is still
/// asin(r/d) short of the target — a lead that grows as the target closes, so at real melee range the
/// sweep degenerates back into the instant hitbox it exists to replace. Measured before this rewrite:
/// 8.4° of lead at 1.0 tiles, with contact landing on tick 1.
///
/// So instead of asking "does this thin shape overlap?", we solve "at what angle/extension does the
/// carrier first touch this circle?" directly. One root, no bisection, no padding, exactly one contact
/// per target, and the contact parameter is exact — which is what makes "the hitbox is along the
/// visual distance" literally true rather than approximately true.
/// </summary>
public static class SweepContact
{
    /// <summary>
    /// A blade sweeping as a radial segment [inner, Radius] from theta(uPrev) to theta(uNow), where
    /// theta(u) = facing + dir * (-arc/2 + arc * u). FIRST CONTACT is the earliest u in [0, 1] at which
    /// that segment comes within rr (target radius + carrier radius) of the target's centre.
    ///
    /// The whole solve rests on one fact: seen from the pivot, the blade's distance to the target only
    /// grows as the angle between the blade and the target's bearing grows. That distance is measured to
    /// the blade's side, its tip or its inner end (the three cases <see cref="ContactHalfAngle"/> names);
    /// each grows with the angle, and they meet continuously. So the blade touches exactly while that
    /// angle is within one HALF-WINDOW of the bearing, and the sweep's first touch is either u = 0 (the
    /// blade is already inside the window when the swing begins) or the instant it reaches the window's
    /// near edge, bearing - dir * halfWindow. Hit iff that instant falls inside this tick's span.
    ///
    /// The half-window depends on WHICH part of the blade is nearest the target at its edge
    /// (<see cref="ContactHalfAngle"/>): the blade's side (the infinite ray's tangent, asin(rr/d)), the
    /// blade's TIP, or the guard's inner end. This method once used the side for every target, which
    /// is only right while the ray's tangent point lies on the blade. For a target whose tangent point
    /// lies beyond the tip it is wrong both ways: it reported contact up to the whole difference early
    /// (or at all, when the tip never actually enters the target before the sweep ends), and when the
    /// ray tangent fell before the sweep's start it reported NOTHING even though the tip then swept
    /// through the target inside the span. That second half is the measured defect (weapon spec,
    /// Appendix D, W2G1): a dagger, spear or staff clicked dead ahead at a big enemy, and bare hands at
    /// golem_stone inside the click gate, whiffed through targets the blade visibly crossed.
    /// </summary>
    public static SweepHit Arc(SweepSpec s, double uPrev, double uNow, double tx, double ty, double targetRadius)
    {
        var dx = tx - s.OriginX;
        var dy = ty - s.OriginY;
        var d = Math.Sqrt(dx * dx + dy * dy);
        var rr = targetRadius + s.CarrierRadius;
        var inner = Math.Max(0, s.InnerRadius);

        // Radial band: the blade is the segment [inner, Radius], not an infinite ray. Pointed straight at
        // the target it is as near as it ever gets, so if even then it is more than rr away it never
        // touches. Measured with rr, the carrier's own contact radius, exactly as BladeTouches and
        // Overlaps measure it; every compiled carrier has CarrierRadius 0, where rr IS the target radius,
        // so for them this is the old test bit for bit.
        if (d - rr > s.Radius) return SweepHit.None;
        if (inner > 0 && d + rr < inner) return SweepHit.None;

        double u;
        if (d + inner <= rr || d < 1e-9)
        {
            // The target covers the blade's whole circle of motion (with no guard: it covers the pivot),
            // so every angle touches - including the one the blade holds when the target walks in. That
            // is why this answers uPrev rather than 0: a target that steps onto the pivot mid-swing is
            // struck on that tick. With no guard this is exactly the old `d <= rr` test.
            u = uPrev;
        }
        else if (BladeTouches(s, 0.0, tx, ty, rr))
        {
            // Already inside the window when the swing begins: the earliest touch is the first instant.
            // Asked before the window edge is solved, on the blade's own segment, because the edge's
            // angle is reduced modulo 360 below - for a target hugging the pivot the window is so wide
            // that its near edge can wrap round to a point the blade only reaches late, or never.
            u = 0;
        }
        else
        {
            var beta = PyMath.Degrees(Math.Atan2(dy, dx));
            var thetaStar = beta - s.SweepDir * ContactHalfAngle(d, rr, inner, s.Radius);

            // Invert theta(u) = facing + dir * (-arc/2 + arc * u).
            var rel = HitboxGeometry.AngleDelta(s.FacingDeg, thetaStar);
            u = (rel * s.SweepDir + s.ArcDegrees / 2.0) / s.ArcDegrees;

            // Not touching at u = 0, so a near edge that solves to u < 0 is not one the blade has just
            // passed: AngleDelta wraps, and the edge really lies most of a turn ahead. Clamping such a u
            // to 0 (as this once did) admitted targets standing behind the swing - the swept region
            // measured 3.1x the certified sector's area, an annulus rather than a sector.
            if (u < 0 || u > 1) return SweepHit.None;
        }

        if (u < uPrev - 1e-9 || u > uNow + 1e-9) return SweepHit.None;
        u = Math.Clamp(u, uPrev, uNow);

        var rad = PyMath.Radians(SweepSystem.BladeAngle(s, u));
        var (px, py) = HitboxGeometry.ClosestPointOnSegment(
            s.OriginX + Math.Cos(rad) * inner, s.OriginY + Math.Sin(rad) * inner,
            s.OriginX + Math.Cos(rad) * s.Radius, s.OriginY + Math.Sin(rad) * s.Radius,
            tx, ty);
        return new SweepHit(true, u, px, py);
    }

    /// <summary>
    /// The half-window of <see cref="Arc"/>, in degrees: the largest angle between the blade and the
    /// bearing of a target at distance <paramref name="d"/> at which the segment [inner, outer] is
    /// still within <paramref name="rr"/> of the target's centre. The caller has already ruled out
    /// "never touches" (the radial band) and "touches at every angle" (d + inner &lt;= rr), so d &gt; 0
    /// and the window is a proper one.
    ///
    /// Which part of the blade is nearest the target at the window's edge decides the formula, and the
    /// tangent foot - how far out along the blade a ray tangent to the target's circle touches it,
    /// sqrt(d^2 - rr^2) - says which:
    ///   on the blade (inner &lt;= foot &lt;= outer): the blade's SIDE touches, at asin(rr / d), the old
    ///     solve's angle, kept as the very same expression so every contact it already got right is
    ///     unchanged to the bit;
    ///   beyond the tip (foot &gt; outer): the TIP touches first, where the circle of radius outer meets
    ///     the target's circle: cos = (outer^2 + d^2 - rr^2) / (2 outer d) (the law of cosines);
    ///   inside the guard (foot &lt; inner, or d &lt;= rr, where there is no foot): the guard's INNER END
    ///     touches, by the same law with inner for outer.
    /// At foot == outer or foot == inner the two neighbouring formulas give the same angle, so the
    /// boundaries need no tolerance. The clamps only absorb rounding in an argument the band checks have
    /// already bounded to [-1, 1].
    /// </summary>
    private static double ContactHalfAngle(double d, double rr, double inner, double outer)
    {
        if (d > rr)
        {
            var foot = Math.Sqrt(d * d - rr * rr);
            if (foot > outer)
                return PyMath.Degrees(Math.Acos(Math.Clamp(
                    (outer * outer + d * d - rr * rr) / (2.0 * outer * d), -1.0, 1.0)));
            if (foot >= inner)
                return PyMath.Degrees(Math.Asin(Math.Clamp(rr / d, 0.0, 1.0)));
        }

        // Inside the guard. inner > 0 here: with no guard, d <= rr is "touches at every angle" and a foot
        // is never below 0, so neither case reaches this line.
        return PyMath.Degrees(Math.Acos(Math.Clamp(
            (inner * inner + d * d - rr * rr) / (2.0 * inner * d), -1.0, 1.0)));
    }

    /// <summary>
    /// Is the blade at progress <paramref name="u"/> within <paramref name="rr"/> of the target?
    /// The certified segment primitive, applied to the blade's own segment. This is what separates
    /// "already touching when the swing begins" from "standing behind the swing".
    /// </summary>
    private static bool BladeTouches(SweepSpec s, double u, double tx, double ty, double rr)
    {
        var rad = PyMath.Radians(SweepSystem.BladeAngle(s, u));
        var inner = Math.Max(0, s.InnerRadius);
        return HitboxGeometry.SegmentCircle(
            s.OriginX + Math.Cos(rad) * inner, s.OriginY + Math.Sin(rad) * inner,
            s.OriginX + Math.Cos(rad) * s.Radius, s.OriginY + Math.Sin(rad) * s.Radius,
            tx, ty, rr);
    }

    /// <summary>An expanding rim touches the target when its radius reaches dist − rr.</summary>
    public static SweepHit Disc(SweepSpec s, double uPrev, double uNow, double tx, double ty, double targetRadius)
    {
        if (s.Radius <= 1e-9) return SweepHit.None;
        var dx = tx - s.OriginX;
        var dy = ty - s.OriginY;
        var d = Math.Sqrt(dx * dx + dy * dy);
        var rr = targetRadius + s.CarrierRadius;

        var u = (d - rr) / s.Radius;
        if (u < 0) u = 0;                          // already inside the rim at t=0
        if (u > 1) return SweepHit.None;           // the ring never grows far enough
        if (u < uPrev - 1e-9 || u > uNow + 1e-9) return SweepHit.None;
        u = Math.Clamp(u, uPrev, uNow);

        var rr2 = s.Radius * u;
        if (d < 1e-9) return new SweepHit(true, u, s.OriginX + rr2, s.OriginY);
        return new SweepHit(true, u, s.OriginX + dx / d * rr2, s.OriginY + dy / d * rr2);
    }

    /// <summary>
    /// A tip advancing along facing (thrust, beam, projectile). Contact when the extension reaches
    /// the target's near intersection: proj − sqrt(rr² − perp²).
    /// </summary>
    public static SweepHit Line(SweepSpec s, double uPrev, double uNow, double tx, double ty, double targetRadius)
    {
        if (s.Radius <= 1e-9) return SweepHit.None;
        var rad = PyMath.Radians(s.FacingDeg);
        var fx = Math.Cos(rad);
        var fy = Math.Sin(rad);
        var dx = tx - s.OriginX;
        var dy = ty - s.OriginY;

        var proj = dx * fx + dy * fy;                    // along the shaft
        var perpX = dx - proj * fx;
        var perpY = dy - proj * fy;
        var perp = Math.Sqrt(perpX * perpX + perpY * perpY);
        var rr = targetRadius + s.CarrierRadius;
        if (perp > rr) return SweepHit.None;             // passes to the side

        var back = Math.Sqrt(Math.Max(0, rr * rr - perp * perp));
        var contactDist = proj - back;
        var u = contactDist / s.Radius;
        if (u > 1) return SweepHit.None;
        if (u < 0)
        {
            // The same trap the arc had, in Cartesian form: proj is SIGNED, so a target standing
            // behind the caster gives a large negative contactDist, and clamping that to u=0 admits
            // it. The result is a beam that also hits everything in a strip running backwards out of
            // the caster — measured at four times the certified capsule's area.
            //
            // At u=0 the carrier is just the origin point, so the only honest reason to admit a
            // negative u is that the target already overlaps that point.
            if (dx * dx + dy * dy > rr * rr) return SweepHit.None;
            u = 0;
        }
        if (u < uPrev - 1e-9 || u > uNow + 1e-9) return SweepHit.None;
        u = Math.Clamp(u, uPrev, uNow);

        var reach = s.Radius * u;
        return new SweepHit(true, u, s.OriginX + fx * reach, s.OriginY + fy * reach);
    }

    /// <summary>
    /// A POINT travelling along facing (a projectile). Line's solve asks when the FRONT reaches the target's
    /// near edge, which is right for a shaft but wrong for a point against a target that moves: a target
    /// walking toward the arrow can step from just ahead of the tip to just behind it within one tick, and
    /// Line then reports the touch as "before this tick" and drops it - measured 8-25% of Python's hits lost
    /// at shipped chase speeds. A point has hit whatever now overlaps the stretch it flew this tick, so
    /// when the first-touch solve lies before uPrev, admit the target at uPrev if its circle still reaches
    /// that stretch (far intersection >= uPrev). Everything else is Line verbatim, so every stationary
    /// target resolves exactly as Line resolves it.
    /// </summary>
    public static SweepHit Point(SweepSpec s, double uPrev, double uNow, double tx, double ty, double targetRadius)
    {
        if (s.Radius <= 1e-9) return SweepHit.None;
        var rad = PyMath.Radians(s.FacingDeg);
        var fx = Math.Cos(rad);
        var fy = Math.Sin(rad);
        var dx = tx - s.OriginX;
        var dy = ty - s.OriginY;

        var proj = dx * fx + dy * fy;                    // along the flight line
        var perpX = dx - proj * fx;
        var perpY = dy - proj * fy;
        var perp = Math.Sqrt(perpX * perpX + perpY * perpY);
        var rr = targetRadius + s.CarrierRadius;
        if (perp > rr) return SweepHit.None;             // passes to the side

        var back = Math.Sqrt(Math.Max(0, rr * rr - perp * perp));
        var contactDist = proj - back;
        var u = contactDist / s.Radius;
        if (u > 1) return SweepHit.None;
        if (u < 0)
        {
            // Line's guard, kept: proj is SIGNED, so a target behind the archer gives a large negative
            // contactDist, and clamping that to u=0 would admit a strip running backwards out of the
            // bow. At u=0 the point is the origin, so only a target overlapping it is admitted there.
            if (dx * dx + dy * dy > rr * rr) return SweepHit.None;
            u = 0;
        }
        if (u > uNow + 1e-9) return SweepHit.None;
        if (u < uPrev - 1e-9)
        {
            // The point already flew past the near edge - but if the target's circle still reaches the
            // stretch [p(uPrev), p(uNow)], it walked onto the arrow this tick: a hit, at the start of the stretch.
            var far = (proj + back) / s.Radius;
            if (far < uPrev - 1e-9) return SweepHit.None;
            u = uPrev;
        }
        u = Math.Clamp(u, uPrev, uNow);

        var reach = s.Radius * u;
        return new SweepHit(true, u, s.OriginX + fx * reach, s.OriginY + fy * reach);
    }

    /// <summary>
    /// SUSTAINED OVERLAP, as opposed to first touch. A swing is a moving front: it touches once and
    /// moves on, which is why <see cref="Arc"/> solves a single contact instant. A CHANNEL (a held
    /// beam, a lingering zone) is the other kind of attack — its carrier keeps occupying space, so
    /// re-hits must ask "is the carrier on the target right now?" at the current progress.
    /// Conflating the two is how channels silently stop ticking.
    /// </summary>
    public static bool Overlaps(SweepSpec s, double u, double tx, double ty, double targetRadius)
    {
        var rr = targetRadius + s.CarrierRadius;
        switch (s.Kind)
        {
            case SweepKind.Arc:
            {
                var rad = PyMath.Radians(SweepSystem.BladeAngle(s, u));
                var inner = Math.Max(0, s.InnerRadius);
                var (px, py) = HitboxGeometry.ClosestPointOnSegment(
                    s.OriginX + Math.Cos(rad) * inner, s.OriginY + Math.Sin(rad) * inner,
                    s.OriginX + Math.Cos(rad) * s.Radius, s.OriginY + Math.Sin(rad) * s.Radius,
                    tx, ty);
                return (tx - px) * (tx - px) + (ty - py) * (ty - py) <= rr * rr;
            }
            case SweepKind.Disc:
            {
                var d = Math.Sqrt((tx - s.OriginX) * (tx - s.OriginX) + (ty - s.OriginY) * (ty - s.OriginY));
                return Math.Abs(d - s.Radius * u) <= rr;
            }
            case SweepKind.Line:
            case SweepKind.Point:
            {
                var rad = PyMath.Radians(s.FacingDeg);
                var (px, py) = HitboxGeometry.ClosestPointOnSegment(
                    s.OriginX, s.OriginY,
                    s.OriginX + Math.Cos(rad) * s.Radius * u, s.OriginY + Math.Sin(rad) * s.Radius * u,
                    tx, ty);
                return (tx - px) * (tx - px) + (ty - py) * (ty - py) <= rr * rr;
            }
            default:
                return HitboxGeometry.RectCircle(s.OriginX, s.OriginY, s.FacingDeg, s.Width, s.Height,
                                                 tx, ty, targetRadius);
        }
    }
}
