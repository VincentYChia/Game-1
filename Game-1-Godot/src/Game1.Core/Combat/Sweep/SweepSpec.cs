namespace Game1.Core.Combat.Sweep;

/// <summary>
/// THE HIT SCAFFOLD — "an attack is not an animation that plays while a hitbox exists; it is one
/// object whose time-parameterised shape is simultaneously what the renderer draws and what the
/// kernel tests." (Modular Visual Theory §17.)
///
/// A <see cref="SweepSpec"/> is pure data: no tessellation, no sample count, no colour, no budget,
/// no engine types. Its only discretisation is TIME — progress u advances on the fixed physics tick.
/// The per-tick hit region is the closed-form region the carrier passed through between u_prev and
/// u_now, so results can never depend on frame rate, render LOD, or the VFX budget.
///
/// The render scaffold is DERIVED from this by a one-way compiler on the Godot side; the dependency
/// arrow physically cannot point back (Game1.Core has no Godot reference), which is what makes
/// "budget degradation can never change a hitbox" a structural guarantee rather than a promise.
/// </summary>
public enum SweepKind
{
    /// <summary>A blade swinging through an angle: the carrier is a radial segment at angle θ(u).</summary>
    Arc,

    /// <summary>An expanding ring (slam, pulse, circle skill): the carrier is the rim at radius R·u.
    /// This is literally "the circle telegraph's expansion IS the hit" — inner targets first.</summary>
    Disc,

    /// <summary>A thrust/beam growing from the origin: the carrier is the segment [origin, tip(u)].</summary>
    Line,

    /// <summary>A body/charge volume translating along facing (approximated per tick by its poses).</summary>
    Rect,

    /// <summary>A projectile: the carrier is the moving point p(u); the per-tick test is the capsule
    /// [p(u_prev), p(u_now)], which is what makes fast bolts tunnel-proof. Solved by SweepContact.Point,
    /// which also admits a target that moved onto the stretch swept this tick.</summary>
    Point,
}

/// <summary>Where the sweep's frame is read from each tick.</summary>
public enum SweepAnchor
{
    /// <summary>Frozen at active-start — today's ActiveHitbox semantics. Default for ground AoE.</summary>
    Fixed,

    /// <summary>Re-read from the owner's pose every tick. Default for melee arcs and self-beams.</summary>
    Owner,
}

/// <summary>
/// Shapes u over the active window — the feel lever. Archetype defaults (theory §16.3):
/// pressure = Out (snappy), deliberate = In (dwell then whip), structure = Linear, volatile = InOut.
/// </summary>
public enum SweepEase { Linear, In, Out, InOut }

/// <summary>The immutable description of a swept attack. One struct feeds the kernel and the renderer.</summary>
public sealed class SweepSpec
{
    public SweepKind Kind = SweepKind.Arc;
    public SweepAnchor Anchor = SweepAnchor.Owner;
    public SweepEase Ease = SweepEase.Linear;

    /// <summary>Pivot/origin in world tiles. For Arc this is the attacker's position, not an offset point.</summary>
    public double OriginX;
    public double OriginY;

    /// <summary>Degrees, 0 = right, 90 = down (sim convention).</summary>
    public double FacingDeg;

    /// <summary>Outer reach: arc radius, disc radius, line length, point travel distance.</summary>
    public double Radius = 1.5;

    /// <summary>Angular span for Arc. Sweep runs from -Arc/2 to +Arc/2 about FacingDeg.</summary>
    public double ArcDegrees = 90.0;

    /// <summary>Arc only: targets nearer than this are inside the guard and not hit (apex offset).</summary>
    public double InnerRadius;

    /// <summary>Half-thickness of the carrier: blade thickness, rim width, beam width, projectile radius.</summary>
    public double CarrierRadius = 0.15;

    /// <summary>Rect only.</summary>
    public double Width = 1.0;
    public double Height = 0.5;

    /// <summary>+1 or -1: which way the blade travels. Alternates by combo parity / off-hand.</summary>
    public int SweepDir = 1;

    /// <summary>The active window. Windup/recovery live in the state machine; the sweep owns only ACTIVE.</summary>
    public double DurationMs = 160.0;

    /// <summary>Vertical tolerance (moved out of presentation glue and into the test, as data).</summary>
    public double HeightGate = 2.0;
    public double OriginZ;

    /// <summary>0 = one contact per target per sweep. &gt;0 = a channel that may re-hit on this interval.</summary>
    public double RehitIntervalMs;

    /// <summary>0 = unlimited. Caps the ledger (pierce_count / max_targets).</summary>
    public int MaxTargets;

    /// <summary>All carriers sharing a hit group resolve once per target (a wedge macro = arc + rim + fan).
    /// Echo copies and chain links get distinct groups, so N echoes really are N full resolutions.</summary>
    public string HitGroup = "";

    public string OwnerId = "";
    public Dictionary<string, object?> DamageContext = new();

    /// <summary>
    /// What this carrier LOOKS like, as tags - kept apart from <see cref="DamageContext"/> on
    /// purpose, because the two answer different questions and only one of them is load-bearing.
    ///
    /// The tags in DamageContext are composed into damage by the certified pipeline; changing them
    /// changes what an attack DOES. The presentation layer was reading that same list to pick a hue
    /// and a blade profile, which meant the only way to make a fire skill's damage region look like
    /// fire was to alter the tags its damage resolves with - a balance change wearing a rendering
    /// change's clothes. So a skill's expanding ring drew white and blunt whatever element it was,
    /// and its damage numbers came up white with it.
    ///
    /// Empty means "no separate claim": the renderer falls back to the damage tags, which is the
    /// right answer for a plain weapon swing where the two genuinely are the same thing.
    /// </summary>
    public List<string> VisualTags = new();

    /// <summary>
    /// WHO is striking and with WHAT - kept apart from <see cref="DamageContext"/> for exactly the
    /// reason <see cref="VisualTags"/> is, one level up from hue.
    ///
    /// The tags in DamageContext are composed into damage by the certified pipeline. If identity
    /// travelled in them, the only way to make a wolf's bite read as a bite rather than as the same
    /// anonymous sweep every creature draws would be to edit the tags its damage resolves with - a
    /// balance change wearing a rendering change's clothes, which is the trade this project has
    /// already been burned by twice. So the verb rides here instead, where the kernel cannot see it:
    /// <see cref="SweepSystem"/> and <see cref="SweepContact"/> never read this field, and deleting
    /// every consumer of it leaves every hit in the game landing identically.
    ///
    /// Null means "no identity claimed for this carrier" and is the correct, quiet answer for a
    /// skill carrier, which is not a limb and has no verb. It is NOT the same as a
    /// <see cref="StrikeIdentity"/> whose Claimed flag is false - see that type for why the
    /// difference has to survive the trip.
    /// </summary>
    public StrikeIdentity? Strike;

    /// <summary>Owner-anchored carriers re-read the owner's POSITION every tick; with HoldFacing they keep
    /// the FACING the spawn (or the release re-seat) gave them. The player's swing sets it: Python froze the
    /// swing at the facing captured at spawn (_attack_facing_locked), and a blade that turns with every click
    /// during its active window is a steering lever, not an attack. False everywhere else.</summary>
    public bool HoldFacing;

    /// <summary>Presentation only: this carrier is a player weapon's swing or arrow, so its contacts play the
    /// weapon on-hit layer (weapon-fx.json). Copied to ContactEvent.WeaponFx exactly as VisualTags is; the
    /// kernel never reads it, and deleting every reader leaves every hit landing identically.</summary>
    public bool WeaponFx;

    /// <summary>
    /// Where a dead-ahead target at <paramref name="distance"/> actually sits on u — DERIVED, not
    /// assumed. An earlier draft hardcoded 0.5 ("a centred target is reached mid-swing"); that is
    /// false, because the blade touches the target's near edge asin(rr/d) BEFORE its centre bearing.
    /// Measured true values sit near 0.1-0.25, so re-splitting with 0.5 would have cut windup by far
    /// more than the real travel time and made every weapon 60-100ms faster than the certified
    /// baseline — a silent balance break. Always derive it.
    /// </summary>
    public double CentreParamFor(double distance, double targetRadius)
    {
        var rr = targetRadius + CarrierRadius;
        switch (Kind)
        {
            case SweepKind.Arc:
            {
                if (ArcDegrees <= 1e-9) return 0.0;
                if (distance <= rr) return 0.0;
                var alpha = PyMath.Degrees(Math.Asin(Math.Clamp(rr / distance, 0.0, 1.0)));
                return Math.Clamp(0.5 - alpha / ArcDegrees, 0.0, 1.0);
            }
            case SweepKind.Disc:
            case SweepKind.Line:
            case SweepKind.Point:
                if (Radius <= 1e-9) return 0.0;
                return Math.Clamp((distance - rr) / Radius, 0.0, 1.0);
            default:
                return 0.5;
        }
    }

    public SweepSpec Clone() => (SweepSpec)MemberwiseClone();
}

/// <summary>
/// Timing rules. The one that matters for balance: converting an instant hitbox into a sweep must not
/// change WHEN a centred target is hit, or every weapon silently gets slower and combat re-tunes itself.
/// </summary>
public static class SweepTiming
{
    /// <summary>Below this many ticks a sweep is indistinguishable from a snap; callers may degrade to a
    /// static hitbox + flash (the grammar's degradation ladder applied to gameplay).</summary>
    public const int MinSweepTicks = 3;

    /// <summary>Floor so an attack always has a readable anticipation pose.</summary>
    public const double MinWindupMs = 60.0;

    /// <summary>
    /// TIME-TO-CONTACT IS INVARIANT. A hammer that lands on a target at 600 ms today must still land
    /// at 600 ms as a sweep — the travel time comes OUT of the windup, never on top of it.
    /// windup' = max(MinWindupMs, windup − active·u_contact).
    ///
    /// <paramref name="centreParam"/> MUST come from <see cref="SweepSpec.CentreParamFor"/> at the
    /// engagement distance. Passing a guessed constant here is a balance break, not a rounding error.
    /// </summary>
    public static double ResplitWindupMs(double windupMs, double activeMs, double centreParam) =>
        Math.Max(MinWindupMs, windupMs - activeMs * Math.Clamp(centreParam, 0.0, 1.0));

    /// <summary>Applies the easing curve to raw linear progress.</summary>
    public static double Shape(double u, SweepEase ease)
    {
        u = Math.Clamp(u, 0.0, 1.0);
        return ease switch
        {
            SweepEase.In => u * u,
            SweepEase.Out => 1.0 - (1.0 - u) * (1.0 - u),
            SweepEase.InOut => u * u * (3.0 - 2.0 * u),
            _ => u,
        };
    }
}
