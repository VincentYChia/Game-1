namespace Game1.Core.Looks;

/// <summary>
/// The body numbers the width estimate reads (people spec 9.1, 9.4, 4.7), in PLAN UNITS and UNBUILT: the arm's
/// lever in the hanging frame (the shoulder's lateral z, the shoulder-to-fist drop, the fist's forward offset from
/// the body axis), the fist's lateral radius, and the arm's and leg's loft profiles (s, lateral radius b). The
/// estimate multiplies them by the build's armZ and limb itself, so one EnvelopeBody serves all three builds of a
/// race.
///
/// WHY a record and not the kit: EnvelopeEstimateTests type the spec's own inputs, so the PREDICTION can fail
/// (COR-1); revision 3 adds bodies (G, each race) whose lever differs from revision 2's, so the lever became an
/// argument instead of three constants. <see cref="Revision2"/> is exactly the constants the estimate used before
/// (0.135, 0.42, 0.04, 0.036 and revision 2's arm and leg), so every pre-revision-3 call keeps its bits (S1b), and
/// <c>RaceTree.EnvelopeBodyOf</c> reads a composed body into the same shape (S7a types G's and asserts they agree).
/// The lists are compared by value where it matters (<see cref="SameAs"/>); record equality on them is reference
/// equality, as for every list-carrying record in Game1.Core.Looks.
/// </summary>
public sealed record EnvelopeBody(double ShoulderZ, double HandDrop, double HandForward, double HandLateralR,
                                  IReadOnlyList<double> ArmS, IReadOnlyList<double> ArmR,
                                  IReadOnlyList<double> LegS, IReadOnlyList<double> LegR)
{
    /// <summary>Revision 2's body (spec 3.1.1, 9.1): the shoulder at z 0.135, the fist 0.42 below it and 0.04 ahead,
    /// the fist's lateral radius 0.036, the arm loft 0.040 / 0.036 / 0.032 and the leg loft 0.054 / 0.042 / 0.033 at
    /// s 0, 0.5, 1. These are the estimate's constants from W0d; every old signature passes this body.</summary>
    public static readonly EnvelopeBody Revision2 = new(
        EnvelopeEstimate.ShoulderZ, EnvelopeEstimate.HandDrop, EnvelopeEstimate.HandForward, 0.036,
        new[] { 0.0, 0.5, 1.0 }, new[] { 0.040, 0.036, 0.032 },
        new[] { 0.0, 0.5, 1.0 }, new[] { 0.054, 0.042, 0.033 });

    /// <summary>The arm loft's lateral radius at s, before the limb factor, by the body system's monotone profile
    /// (Fritsch-Carlson, the rule the mesher draws the loft with), so a row can read the radius its sleeve sits on.</summary>
    public double ArmRadiusAt(double s) => CoreCurves.Monotone(ArmS, ArmR, s);

    /// <summary>The leg loft's lateral radius at s, before the limb factor (as <see cref="ArmRadiusAt"/>).</summary>
    public double LegRadiusAt(double s) => CoreCurves.Monotone(LegS, LegR, s);

    /// <summary>Every number equal within <paramref name="tolerance"/>, the profile lists element by element.</summary>
    public bool SameAs(EnvelopeBody other, double tolerance)
    {
        static bool Close(double a, double b, double t) => Math.Abs(a - b) <= t;
        static bool Lists(IReadOnlyList<double> a, IReadOnlyList<double> b, double t)
            => a.Count == b.Count && a.Zip(b).All(p => Close(p.First, p.Second, t));
        return Close(ShoulderZ, other.ShoulderZ, tolerance) && Close(HandDrop, other.HandDrop, tolerance)
            && Close(HandForward, other.HandForward, tolerance) && Close(HandLateralR, other.HandLateralR, tolerance)
            && Lists(ArmS, other.ArmS, tolerance) && Lists(ArmR, other.ArmR, tolerance)
            && Lists(LegS, other.LegS, tolerance) && Lists(LegR, other.LegR, tolerance);
    }
}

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
/// that hangs `drop` below the shoulder sits at lateral z = shoulderZ armZ + drop sin theta (revision 2's
/// shoulder z is 0.135 and its shoulder-to-hand drop 0.42) and a small forward offset; its surface reaches the arm's
/// radius times the build's limb factor further out, plus whatever is worn over it.
///
/// Revision 3 (spec 4.7, task S1b): the body is an argument. Every method has an overload taking an
/// <see cref="EnvelopeBody"/> FIRST (G's, or a race's, from <c>RaceTree.EnvelopeBodyOf</c>), and every signature
/// W0d wrote is kept as an overload passing <see cref="EnvelopeBody.Revision2"/>, so W0d's typed table and the
/// calls in EnvelopeTests compile and give the same bits until their owners re-type them (S7a). The old signatures
/// are overloads rather than optional arguments because <see cref="Sum(double, double[])"/> is a params method,
/// which cannot take a trailing optional one. The rows that read no body number (the leg panel, a leg-borne
/// surface, a plain sum, a superellipse) take the body too, so a caller typing one body's table passes that body
/// through every row the same way; it is unused there by construction, because those rows' leg terms arrive
/// already built.
/// </summary>
public static class EnvelopeEstimate
{
    /// <summary>Revision 2's shoulder z in the hanging frame (arms.hangCtrl[0].z), plan units.</summary>
    public const double ShoulderZ = 0.135;
    /// <summary>Revision 2's hand blob centre drop below the shoulder (0.925 - 0.505), plan units.</summary>
    public const double HandDrop = 0.42;
    /// <summary>Revision 2's hand blob centre forward offset (hangCtrl[3].x), plan units.</summary>
    public const double HandForward = 0.04;

    // ---- revision 2's signatures (W0d): each passes EnvelopeBody.Revision2 ------------------------------------

    /// <summary>The lateral offset of an arm point `drop` below the shoulder, hung at splay theta: 0.135 armZ +
    /// drop sin theta (spec 9.1's z_h when drop is the hand's 0.42). Revision 2's body.</summary>
    public static double ArmLateral(double armZ, double drop, double splayDeg)
        => ArmLateral(EnvelopeBody.Revision2, armZ, drop, splayDeg);

    /// <summary>An arm-borne surface on revision 2's body; see the <see cref="EnvelopeBody"/> overload.</summary>
    public static double Arm(double fit, double armZ, double limb, double splayDeg, double forward, double drop,
                             double radius, double outside)
        => Arm(EnvelopeBody.Revision2, fit, armZ, limb, splayDeg, forward, drop, radius, outside);

    /// <summary>R_hand (spec 9.1) on revision 2's body: fit x (hypot(0.04, z_h) + r_end x limb + t_end), with
    /// r_end the hand blob's lateral radius (0.036) bare, or the arm loft's end radius (0.032) under a sleeve end of
    /// thickness t_end.</summary>
    public static double Hand(double fit, double armZ, double limb, double splayDeg, double rEnd, double tEnd)
        => Hand(EnvelopeBody.Revision2, fit, armZ, limb, splayDeg, rEnd, tEnd);

    /// <summary>A panel's far bottom corner; see the <see cref="EnvelopeBody"/> overload (no body number enters).</summary>
    public static double Panel(double fit, double legZ, double legRadius, double legShellT, double standoff, double thick,
                               double length, double flareDeg, double halfWidth, double sideDeg)
        => Panel(EnvelopeBody.Revision2, fit, legZ, legRadius, legShellT, standoff, thick, length, flareDeg, halfWidth, sideDeg);

    /// <summary>A surface straight out from the leg's outer side: fit x (legZ + legRadius + outside).</summary>
    public static double LegOut(double fit, double legZ, double legRadius, double outside)
        => LegOut(EnvelopeBody.Revision2, fit, legZ, legRadius, outside);

    /// <summary>A row the spec writes as a plain sum of plan-unit terms (the torso, a seated pad's chain): fit x the sum.</summary>
    public static double Sum(double fit, params double[] terms) => Sum(EnvelopeBody.Revision2, fit, terms);

    /// <summary>The farthest point of a superellipse outline from the body axis; see the <see cref="EnvelopeBody"/> overload.</summary>
    public static double SuperEllipse(double fit, double cx, double cz, double rx, double rz, double e)
        => SuperEllipse(EnvelopeBody.Revision2, fit, cx, cz, rx, rz, e);

    // ---- revision 3: the body first (spec 4.7) -----------------------------------------------------------------

    /// <summary>The lateral offset of an arm point `drop` below the shoulder, hung at splay theta:
    /// body.ShoulderZ x armZ + drop x sin theta.</summary>
    public static double ArmLateral(EnvelopeBody body, double armZ, double drop, double splayDeg)
        => body.ShoulderZ * armZ + drop * Math.Sin(splayDeg * Math.PI / 180.0);

    /// <summary>
    /// An arm-borne surface: fit x (hypot(forward, ArmLateral) + radius x limb + outside). <paramref name="radius"/>
    /// is the base loft's radius (or the hand blob's lateral radius) at that point, before the limb factor;
    /// <paramref name="outside"/> sums what lies over it there (shell t, standoff, a tube's d, a stone), in plan
    /// units. The spec writes `forward` as 0 where its row drops the hypot.
    /// </summary>
    public static double Arm(EnvelopeBody body, double fit, double armZ, double limb, double splayDeg, double forward,
                             double drop, double radius, double outside)
    {
        var z = ArmLateral(body, armZ, drop, splayDeg);
        return fit * (Math.Sqrt(forward * forward + z * z) + radius * limb + outside);
    }

    /// <summary>R_hand (spec 9.1, 9.4): the fist hung at the splay, fit x (hypot(body.HandForward, z_h) + r_end x
    /// limb + t_end), z_h taken at body.HandDrop. r_end is the fist's lateral radius (body.HandLateralR) bare, or
    /// the arm loft's end radius under a sleeve end of thickness t_end.</summary>
    public static double Hand(EnvelopeBody body, double fit, double armZ, double limb, double splayDeg, double rEnd, double tEnd)
        => Arm(body, fit, armZ, limb, splayDeg, body.HandForward, body.HandDrop, rEnd, tEnd);

    /// <summary>
    /// A panel hanging off the leg (spec 3.1.5 PN), its far bottom corner: fit x |(0, legZ) + reach (cos side,
    /// sin side) + halfWidth (-sin side, cos side)|, the farther of its two corners, where reach = legRadius +
    /// legShellT + standoff + thick + length sin(flare) and side is measured from the front toward the outer side
    /// (0 front, 90 outer). legZ and legRadius are already built (the leg's z times legZ, the loft radius times
    /// limb), as the spec's rows write them, so no body number enters here.
    /// </summary>
    public static double Panel(EnvelopeBody body, double fit, double legZ, double legRadius, double legShellT, double standoff,
                               double thick, double length, double flareDeg, double halfWidth, double sideDeg)
    {
        var reach = legRadius + legShellT + standoff + thick + length * Math.Sin(flareDeg * Math.PI / 180.0);
        var a = sideDeg * Math.PI / 180.0;
        double cx = reach * Math.Cos(a), cz = legZ + reach * Math.Sin(a);
        double tx = -Math.Sin(a) * halfWidth, tz = Math.Cos(a) * halfWidth;
        return fit * Math.Max(Math.Sqrt((cx + tx) * (cx + tx) + (cz + tz) * (cz + tz)),
                              Math.Sqrt((cx - tx) * (cx - tx) + (cz - tz) * (cz - tz)));
    }

    /// <summary>A surface straight out from the leg's outer side (a shell, tube or band): fit x (legZ + legRadius +
    /// outside), legZ and legRadius already built (no body number enters).</summary>
    public static double LegOut(EnvelopeBody body, double fit, double legZ, double legRadius, double outside)
        => fit * (legZ + legRadius + outside);

    /// <summary>A row the spec writes as a plain sum of plan-unit terms: fit x the sum (no body number enters).</summary>
    public static double Sum(EnvelopeBody body, double fit, params double[] terms) => fit * terms.Sum();

    /// <summary>
    /// The farthest point from the body axis of a superellipse outline |x/rx|^e + |z/rz|^e = 1 centred at (cx, cz)
    /// in plan (the broad poleyn's row): fit x max over the outline of hypot. Sampled at 0.01 degree, which is
    /// below 1e-6 tiles at these radii; deterministic (no RNG, a fixed grid). No body number enters.
    /// </summary>
    public static double SuperEllipse(EnvelopeBody body, double fit, double cx, double cz, double rx, double rz, double e)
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

    // ---- revision 4: the layered stack (spec 4.8, 3.8.2, 3.8.15.1; AR1b) ------------------------------------------

    /// <summary>
    /// The layered stack at one region (spec 4.8's <c>StrataStack(region, look)</c>): at the region's centre on its host
    /// (the middle of its span and arc), every surface worn there from the outermost down, each the layer that stands
    /// outermost under the one above it (<see cref="StrataPlacer.Beneath"/>, every stratum and every ply, D170) with its
    /// effective t over the skin; <c>Total</c> is the outermost surface's t. Inner first. The SAME function the theta keys
    /// and the seats read (<see cref="StrataPlacer.TEff"/> through TOut), so the stack the envelope and the splay lint sum
    /// is the stack the builder stands each layer on, to the bit. A region the config does not have is an empty stack.
    /// It replaces W2c-F4's estimate rows, which summed a list of nominal deltas by hand and so could not see a ply, a
    /// keyed delta (the gambeson's 0.034 belly) or a relief (the roll at the shoulder).
    /// </summary>
    public static (double Total, IReadOnlyList<(string PieceId, string Stratum, int Ply, double T)> Stack) StrataStack(
        string region, LayeredLook look, GearLayersConfig cfg)
    {
        ArgumentNullException.ThrowIfNull(look);
        ArgumentNullException.ThrowIfNull(cfg);
        if (!cfg.Regions.TryGetValue(region, out var row) || ArmorSentence.CentreOf(row) is not { } c) return (0, Array.Empty<(string, string, int, double)>());
        var stack = new List<(string, string, int, double)>();
        var (ord, ply) = (StrataPlacer.AllStrata, 0);
        while (StrataPlacer.Beneath(look, row.Host, c.S, c.Theta, ord, ply) is { } l)
        {
            stack.Add((l.PieceId, l.Stratum, l.Ply, StrataPlacer.TOut(look, row.Host, c.S, c.Theta, ord, ply)));
            (ord, ply) = (l.Ord, l.Ply);
        }
        stack.Reverse();
        return (stack.Count == 0 ? 0 : stack[^1].Item4, stack);
    }

    /// <summary>
    /// A chest outfit's inner-arc stack on one side (spec 3.8.15.1): the <see cref="StrataStack"/> total on
    /// <c>armpit.&lt;side&gt;</c>, the arm's inner arc, which hangs against the torso's <c>axilla</c> and <c>flank</c>. Rigid
    /// strata never take the inner arc (armpit is a flexion zone), so plate on the arm never widens the splay: heavy's is
    /// arming 0.016 + hauberk 0.010 = 0.026 at every step, the spec's own number. The torso's side stack (the cuirass's
    /// flank straps) is the surface the arm is measured AGAINST, which the width model already carries as the body; adding
    /// it here would count a plate the arm never touches when it hangs at its splay.
    /// </summary>
    public static double InnerArcStack(LayeredLook look, GearLayersConfig cfg, string side = "R")
        => StrataStack("armpit." + side, look, cfg).Total;

    /// <summary>
    /// The splay that clears an inner-arc stack (spec 3.8.15.1, the splay rule): the arm hangs at splay theta about the
    /// shoulder, so a point <c>body.HandDrop</c> below it moves out by drop x sin theta (<see cref="ArmLateral"/>'s own
    /// model); the splay that moves it out by the stack is asin(stack / drop), in degrees. Heavy's 0.026 needs 3.5 degrees
    /// of its 12.5; robes' 0.0169 (the robe and its bell's first rise) needs 2.3 of its 3.
    /// </summary>
    public static double SplayNeededDeg(double innerArcStack, EnvelopeBody body)
    {
        ArgumentNullException.ThrowIfNull(body);
        return Math.Asin(Math.Clamp(innerArcStack / body.HandDrop, 0, 1)) * 180.0 / Math.PI;
    }

    /// <summary>
    /// The splay lint (spec 3.8.15.1: "a family whose splay is under its estimate is a lint error"): null when
    /// <paramref name="armSplayDeg"/> clears the inner-arc stack, else one line naming the outfit, its splay and what it
    /// needs. Callers take the stack over every step they wear (the largest of <see cref="InnerArcStack"/> at steps 1-4).
    /// </summary>
    public static string? SplayLint(string outfit, double armSplayDeg, double innerArcStack, EnvelopeBody body)
    {
        var need = SplayNeededDeg(innerArcStack, body);
        return armSplayDeg + 1e-9 >= need ? null
            : string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"[layers] {outfit}: armSplayDeg {armSplayDeg:0.###} is under its inner-arc stack's {need:0.###} (stack {innerArcStack:0.###}, spec 3.8.15.1)");
    }
}
