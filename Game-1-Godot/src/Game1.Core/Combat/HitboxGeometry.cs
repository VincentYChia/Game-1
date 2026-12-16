namespace Game1.Core.Combat;

/// <summary>
/// The certified collision primitives, extracted from <see cref="HitboxSystem"/> as pure functions
/// over plain parameters so they can be reused without an <see cref="ActiveHitbox"/> instance.
///
/// WHY THIS EXISTS: the swept-attack system (<c>Sweep/</c>) must test *sub-shapes* — a sub-sector of
/// an arc between two angles, a growing line, an annulus — every physics tick. Those are the same
/// tests, on different numbers. Duplicating the maths would let the two copies drift, and this maths
/// is golden-pinned against the Python original (ActionCombatTests). So it lives here once, and
/// <see cref="HitboxSystem"/>'s methods are thin delegates: identical behaviour, one source.
///
/// Conventions are the sim's, inherited from Combat/hitbox_system.py: world-space tiles, angles in
/// degrees, 0 = right, 90 = down (pygame y-down). Pure doubles, no engine types, deterministic.
/// </summary>
public static class HitboxGeometry
{
    /// <summary>Circle vs circle.</summary>
    public static bool CircleCircle(double hx, double hy, double radius,
                                    double tx, double ty, double targetRadius)
    {
        var dx = tx - hx;
        var dy = ty - hy;
        var combined = radius + targetRadius;
        return dx * dx + dy * dy <= combined * combined;
    }

    /// <summary>
    /// Sector vs circle: inside the angular span, or clipping one of the two edge rays.
    /// The edge-ray branch is what lets a hurtbox that merely touches the blade register — and it is
    /// what makes per-tick sub-sectors exhaustive for a sweep (consecutive sectors share an edge).
    /// </summary>
    public static bool ArcCircle(double hx, double hy, double facingDeg, double radius, double arcDegrees,
                                 double tx, double ty, double targetRadius)
    {
        var dx = tx - hx;
        var dy = ty - hy;
        var dist = Math.Sqrt(dx * dx + dy * dy);

        if (dist > radius + targetRadius)
            return false;

        var angleToTarget = PyMath.Degrees(Math.Atan2(dy, dx));
        var angleDiff = PyMath.Mod(angleToTarget - facingDeg + 180, 360) - 180;
        var halfArc = arcDegrees / 2.0;

        if (Math.Abs(angleDiff) <= halfArc)
            return true;

        foreach (var sign in new[] { 1, -1 })
        {
            var edgeRad = PyMath.Radians(facingDeg + sign * halfArc);
            var rayEndX = hx + Math.Cos(edgeRad) * radius;
            var rayEndY = hy + Math.Sin(edgeRad) * radius;
            if (SegmentCircle(hx, hy, rayEndX, rayEndY, tx, ty, targetRadius))
                return true;
        }

        return false;
    }

    /// <summary>Oriented rectangle vs circle (rect centred on the hitbox, long axis along facing).</summary>
    public static bool RectCircle(double hx, double hy, double facingDeg, double width, double height,
                                  double tx, double ty, double targetRadius)
    {
        var dx = tx - hx;
        var dy = ty - hy;
        var angleRad = PyMath.Radians(-facingDeg);
        var cosA = Math.Cos(angleRad);
        var sinA = Math.Sin(angleRad);
        var localX = dx * cosA - dy * sinA;
        var localY = dx * sinA + dy * cosA;

        var halfW = width / 2.0;
        var halfH = height / 2.0;
        var closestX = Math.Max(-halfW, Math.Min(localX, halfW));
        var closestY = Math.Max(-halfH, Math.Min(localY, halfH));

        var ex = localX - closestX;
        var ey = localY - closestY;
        return ex * ex + ey * ey <= targetRadius * targetRadius;
    }

    /// <summary>Segment [a,b] vs circle. The general form the line/arc-edge tests are built on.</summary>
    public static bool SegmentCircle(double ax, double ay, double bx, double by,
                                     double tx, double ty, double targetRadius)
    {
        var (cx, cy) = ClosestPointOnSegment(ax, ay, bx, by, tx, ty);
        var ex = tx - cx;
        var ey = ty - cy;
        return ex * ex + ey * ey <= targetRadius * targetRadius;
    }

    /// <summary>Ray from an origin along a facing for a given length, vs circle.</summary>
    public static bool LineCircle(double hx, double hy, double facingDeg, double length,
                                  double tx, double ty, double targetRadius)
    {
        var angleRad = PyMath.Radians(facingDeg);
        var endX = hx + Math.Cos(angleRad) * length;
        var endY = hy + Math.Sin(angleRad) * length;

        var segDx = endX - hx;
        var segDy = endY - hy;
        if (segDx * segDx + segDy * segDy < 0.0001)
        {
            var pdx = tx - hx;
            var pdy = ty - hy;
            return pdx * pdx + pdy * pdy <= targetRadius * targetRadius;
        }

        return SegmentCircle(hx, hy, endX, endY, tx, ty, targetRadius);
    }

    /// <summary>The point on segment [a,b] nearest p — the contact point for every segment-based test.</summary>
    public static (double X, double Y) ClosestPointOnSegment(double ax, double ay, double bx, double by,
                                                             double px, double py)
    {
        var segDx = bx - ax;
        var segDy = by - ay;
        var segLenSq = segDx * segDx + segDy * segDy;
        if (segLenSq < 0.0001) return (ax, ay);

        var t = Math.Max(0.0, Math.Min(1.0,
            ((px - ax) * segDx + (py - ay) * segDy) / segLenSq));
        return (ax + t * segDx, ay + t * segDy);
    }

    /// <summary>Signed angular difference b - a, wrapped to (-180, 180].</summary>
    public static double AngleDelta(double aDeg, double bDeg) =>
        PyMath.Mod(bDeg - aDeg + 180, 360) - 180;
}
