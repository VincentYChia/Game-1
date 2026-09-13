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
    /// A blade sweeping as a radial segment [inner, reach] from θ(uPrev) to θ(uNow).
    /// The blade touches a circle of radius rr at bearing β when its angle is α = asin(rr/d) away,
    /// so the single contact angle is θ* = β − dir·α. Hit iff θ* falls inside this tick's span.
    /// </summary>
    public static SweepHit Arc(SweepSpec s, double uPrev, double uNow, double tx, double ty, double targetRadius)
    {
        var dx = tx - s.OriginX;
        var dy = ty - s.OriginY;
        var d = Math.Sqrt(dx * dx + dy * dy);
        var rr = targetRadius + s.CarrierRadius;

        // Radial band: the blade is a segment, not an infinite ray.
        if (d - targetRadius > s.Radius) return SweepHit.None;
        if (s.InnerRadius > 0 && d + targetRadius < s.InnerRadius) return SweepHit.None;

        double u;
        if (d <= rr || d < 1e-9)
        {
            // Already overlapping the pivot region: touched from the first instant of the sweep.
            u = uPrev;
        }
        else
        {
            var beta = PyMath.Degrees(Math.Atan2(dy, dx));
            var alpha = PyMath.Degrees(Math.Asin(Math.Clamp(rr / d, 0.0, 1.0)));
            var thetaStar = beta - s.SweepDir * alpha;

            // Invert θ(u) = facing + dir·(−arc/2 + arc·u).
            var rel = HitboxGeometry.AngleDelta(s.FacingDeg, thetaStar);
            u = (rel * s.SweepDir + s.ArcDegrees / 2.0) / s.ArcDegrees;

            // A target already inside the blade's starting angle is touched at the sweep's start,
            // not before it — this is honest early contact, not the padding bug.
            if (u < 0) u = 0;
            if (u > 1) return SweepHit.None;
        }

        if (u < uPrev - 1e-9 || u > uNow + 1e-9) return SweepHit.None;
        u = Math.Clamp(u, uPrev, uNow);

        var rad = PyMath.Radians(SweepSystem.BladeAngle(s, u));
        var inner = Math.Max(0, s.InnerRadius);
        var (px, py) = HitboxGeometry.ClosestPointOnSegment(
            s.OriginX + Math.Cos(rad) * inner, s.OriginY + Math.Sin(rad) * inner,
            s.OriginX + Math.Cos(rad) * s.Radius, s.OriginY + Math.Sin(rad) * s.Radius,
            tx, ty);
        return new SweepHit(true, u, px, py);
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
        if (u < 0) u = 0;                                // already overlapping the origin
        if (u > 1) return SweepHit.None;
        if (u < uPrev - 1e-9 || u > uNow + 1e-9) return SweepHit.None;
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
