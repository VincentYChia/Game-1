namespace Game1.Core.Looks;

/// <summary>
/// The width envelope's estimate (people spec 9.1, D10): how far from the body's vertical axis a worn surface
/// reaches at rest, in TILES, as a pure function of explicit inputs. Plan-unit terms go in; each is multiplied by
/// the build's fit once, at the end, exactly as the spec's arithmetic column writes it.
///
/// WHY a pure function of explicit inputs, never the kit: EnvelopeEstimateTests call it with the spec's own
/// typed revision-2 inputs, so the PREDICTION itself can fail (revision 0's lever dropped the hand's offsets and
/// predicted 0.05 too little, COR-1); T13 (W2d) calls it with the shipped kit's values, so a tuned kit is
/// compared with its own estimate. If it read the kit, a tuning pass and its check would move together.
///
/// The model (D78, spec 9.1): at rest the arm hangs at the family's splay theta about the shoulder, so a point
/// that hangs `drop` below the shoulder sits at lateral z = 0.135 armZ + drop sin theta (0.135 is the base row's
/// shoulder z, 0.42 the shoulder-to-hand drop) and a small forward offset; its surface reaches the arm's radius
/// times the build's limb factor further out, plus whatever is worn over it.
/// </summary>
public static class EnvelopeEstimate
{
    /// <summary>The base row's shoulder z in the hanging frame (arms.hangCtrl[0].z), plan units.</summary>
    public const double ShoulderZ = 0.135;
    /// <summary>The hand blob centre's drop below the shoulder (0.925 - 0.505), plan units.</summary>
    public const double HandDrop = 0.42;
    /// <summary>The hand blob centre's forward offset (hangCtrl[3].x), plan units.</summary>
    public const double HandForward = 0.04;

    /// <summary>The lateral offset of an arm point `drop` below the shoulder, hung at splay theta: 0.135 armZ +
    /// drop sin theta (spec 9.1's z_h when drop is the hand's 0.42).</summary>
    public static double ArmLateral(double armZ, double drop, double splayDeg)
        => ShoulderZ * armZ + drop * Math.Sin(splayDeg * Math.PI / 180.0);

    /// <summary>
    /// An arm-borne surface: fit x (hypot(forward, ArmLateral) + radius x limb + outside). <paramref name="radius"/>
    /// is the base loft's radius (or the hand blob's lateral radius) at that point, before the limb factor;
    /// <paramref name="outside"/> sums what lies over it there (shell t, standoff, a tube's d, a stone), in plan
    /// units. The spec writes `forward` as 0 where its row drops the hypot.
    /// </summary>
    public static double Arm(double fit, double armZ, double limb, double splayDeg, double forward, double drop,
                             double radius, double outside)
    {
        var z = ArmLateral(armZ, drop, splayDeg);
        return fit * (Math.Sqrt(forward * forward + z * z) + radius * limb + outside);
    }

    /// <summary>R_hand (spec 9.1): the hand hung at the splay, fit x (hypot(0.04, z_h) + r_end x limb + t_end),
    /// with r_end the hand blob's lateral radius (0.036) bare, or the arm loft's end radius (0.032) under a sleeve
    /// end of thickness t_end.</summary>
    public static double Hand(double fit, double armZ, double limb, double splayDeg, double rEnd, double tEnd)
        => Arm(fit, armZ, limb, splayDeg, HandForward, HandDrop, rEnd, tEnd);

    /// <summary>
    /// A panel hanging off the leg (spec 3.1.5 PN), its far bottom corner: fit x |(0, legZ) + reach (cos side,
    /// sin side) + halfWidth (-sin side, cos side)|, the farther of its two corners, where reach = legRadius +
    /// legShellT + standoff + thick + length sin(flare) and side is measured from the front toward the outer side
    /// (0 front, 90 outer). legZ and legRadius are already built (the leg's z times legZ, the loft radius times
    /// limb), as the spec's rows write them.
    /// </summary>
    public static double Panel(double fit, double legZ, double legRadius, double legShellT, double standoff, double thick,
                               double length, double flareDeg, double halfWidth, double sideDeg)
    {
        var reach = legRadius + legShellT + standoff + thick + length * Math.Sin(flareDeg * Math.PI / 180.0);
        var a = sideDeg * Math.PI / 180.0;
        double cx = reach * Math.Cos(a), cz = legZ + reach * Math.Sin(a);
        double tx = -Math.Sin(a) * halfWidth, tz = Math.Cos(a) * halfWidth;
        return fit * Math.Max(Math.Sqrt((cx + tx) * (cx + tx) + (cz + tz) * (cz + tz)),
                              Math.Sqrt((cx - tx) * (cx - tx) + (cz - tz) * (cz - tz)));
    }

    /// <summary>A surface straight out from the leg's outer side (a shell, tube or band): fit x (legZ + legRadius +
    /// outside), legZ and legRadius already built.</summary>
    public static double LegOut(double fit, double legZ, double legRadius, double outside) => fit * (legZ + legRadius + outside);

    /// <summary>A row the spec writes as a plain sum of plan-unit terms (the torso, a seated pad's chain): fit x the sum.</summary>
    public static double Sum(double fit, params double[] terms) => fit * terms.Sum();

    /// <summary>
    /// The farthest point from the body axis of a superellipse outline |x/rx|^e + |z/rz|^e = 1 centred at (cx, cz)
    /// in plan (the broad poleyn's row): fit x max over the outline of hypot. Sampled at 0.01 degree, which is
    /// below 1e-6 tiles at these radii; deterministic (no RNG, a fixed grid).
    /// </summary>
    public static double SuperEllipse(double fit, double cx, double cz, double rx, double rz, double e)
    {
        var best = 0.0;
        for (var i = 0; i < 36000; i++)
        {
            var t = i * Math.PI * 2 / 36000;
            double c = Math.Cos(t), s = Math.Sin(t);
            var x = cx + rx * Math.Sign(c) * Math.Pow(Math.Abs(c), 2 / e);
            var z = cz + rz * Math.Sign(s) * Math.Pow(Math.Abs(s), 2 / e);
            best = Math.Max(best, Math.Sqrt(x * x + z * z));
        }
        return fit * best;
    }
}
