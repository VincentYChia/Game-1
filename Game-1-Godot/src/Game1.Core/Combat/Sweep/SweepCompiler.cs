namespace Game1.Core.Combat.Sweep;

/// <summary>
/// THE COMPILER: a shipped attack footprint becomes the swept attack that replaces it.
///
/// This is the piece that makes "every attack is a projectile" affordable. The alternative —
/// authoring a sweep per weapon, per enemy attack, per skill — is exactly the per-instance cost the
/// whole modular programme exists to avoid, and it would rot the moment content was added. Instead
/// the footprint the game already ships (shape + radius + arc + offset, straight out of the attack
/// JSON) is compiled deterministically into a carrier. Add a weapon, get a sweep. Nothing to author.
///
/// GEOMETRY PARITY IS THE WHOLE RISK. Three of the four shapes convert exactly, because the static
/// footprint is already the sweep's final frame:
///
///   circle -> Disc   expanding from the footprint's own centre; at u=1 it IS the static circle.
///   line   -> Line   growing from the footprint's own origin; at u=1 it IS the static segment.
///   rect   -> Rect   a translating pose; the per-tick test is the static test.
///
/// Only "arc" genuinely changes shape, and deliberately: a static arc sits as a detached sector
/// hovering <c>offsetForward</c> in front of the attacker, while a swing pivots at the BODY. Keeping
/// the detached apex would make the blade appear to orbit a point in mid-air. So the pivot moves to
/// the attacker and the sector is re-derived to preserve what the player can feel:
///
///   reach  - the far edge dead ahead, offsetForward + radius, is preserved exactly;
///   spread - the pivot angle is the angle the static sector actually SUBTENDS from the body, which
///            is narrower than its own apex angle (a 90 degree sector 0.8 tiles ahead subtends only
///            about 59 degrees from the attacker). Copying arcDegrees across would have silently
///            widened every swing in the game.
///
/// The residual disagreement is measured, not asserted: see SweepParityTests, which runs a grid of
/// target positions through both paths and holds this compiler to a measured floor.
/// </summary>
public static class SweepCompiler
{
    /// <summary>
    /// Half-thickness of a COMPILED carrier, and it is deliberately zero.
    ///
    /// SweepSpec defaults to 0.15 because a hand-authored carrier (a projectile, a thick beam) has
    /// real girth. A compiled one must not: the certified footprints this converts from have no
    /// thickness at all — ArcCircle, LineCircle and CircleCircle each inflate by the TARGET's radius
    /// and nothing else. Carrying 0.15 through added that margin to every attack in the game, which
    /// measured as a free 0.15 tiles of reach on every weapon and enemy. Small, invisible, and
    /// exactly the kind of silent balance drift converting to sweeps must not introduce.
    ///
    /// Presentation is unaffected: the ribbon is drawn from the swept region's own geometry, never
    /// from this number.
    /// </summary>
    public const double DefaultCarrierRadius = 0.0;

    /// <summary>
    /// Archetype chooses the swing's shape in TIME — the feel lever from theory 16.3. It changes
    /// WHEN within the active window contact happens, never whether it happens or how far it reaches.
    /// </summary>
    public static SweepEase EaseForArchetype(string archetype) => archetype switch
    {
        "pressure" => SweepEase.Out,      // snaps out, trails off
        "deliberate" => SweepEase.In,     // dwells, then whips through
        "volatile" => SweepEase.InOut,
        _ => SweepEase.Linear,
    };

    /// <summary>
    /// Compile a footprint into a carrier. Parameters are plain numbers rather than an
    /// <see cref="AttackDefinition"/> so the enemy path — whose timings live as loose fields on
    /// EnemyRuntime — compiles through this identical code instead of a near-copy that could drift.
    /// </summary>
    /// <param name="offsetForward">How far ahead of the attacker the static footprint sat.</param>
    public static SweepSpec FromFootprint(
        string shape, double radius, double arcDegrees, double width, double height, double length,
        double offsetForward, double offsetLateral, double activeMs,
        string ownerId, double attackerX, double attackerY, double attackerZ, double facingDeg,
        SweepEase ease = SweepEase.Linear, int sweepDir = 1)
    {
        var spec = new SweepSpec
        {
            OwnerId = ownerId,
            OriginX = attackerX,
            OriginY = attackerY,
            OriginZ = attackerZ,
            FacingDeg = facingDeg,
            DurationMs = Math.Max(1.0, activeMs),
            Ease = ease,
            SweepDir = sweepDir >= 0 ? 1 : -1,
            CarrierRadius = DefaultCarrierRadius,
        };

        // Where the static footprint's own frame sat. Every shape but the arc keeps it.
        var rad = PyMath.Radians(facingDeg);
        var fx = attackerX + Math.Cos(rad) * offsetForward;
        var fy = attackerY + Math.Sin(rad) * offsetForward;
        if (offsetLateral != 0)
        {
            var perp = rad + Math.PI / 2.0;
            fx += Math.Cos(perp) * offsetLateral;
            fy += Math.Sin(perp) * offsetLateral;
        }

        switch ((shape ?? "arc").ToLowerInvariant())
        {
            case "circle":
                // Exact: the rim expands from the footprint's own centre and ends on it.
                spec.Kind = SweepKind.Disc;
                spec.Anchor = SweepAnchor.Fixed;
                spec.OriginX = fx;
                spec.OriginY = fy;
                spec.Radius = radius;
                break;

            case "line":
                // Exact: the tip grows along the footprint's own ray and ends on it.
                spec.Kind = SweepKind.Line;
                spec.Anchor = SweepAnchor.Fixed;
                spec.OriginX = fx;
                spec.OriginY = fy;
                spec.Radius = length;
                break;

            case "rect":
                spec.Kind = SweepKind.Rect;
                spec.Anchor = SweepAnchor.Fixed;
                spec.OriginX = fx;
                spec.OriginY = fy;
                spec.Width = width;
                spec.Height = height;
                break;

            default:   // "arc", and anything unrecognised — a swing is the safe default
                spec.Kind = SweepKind.Arc;
                spec.Anchor = SweepAnchor.Owner;
                spec.Radius = offsetForward + radius;
                spec.InnerRadius = Math.Max(0.0, offsetForward - radius);
                spec.ArcDegrees = SubtendedArcDegrees(offsetForward, radius, arcDegrees);
                break;
        }

        return spec;
    }

    /// <summary>
    /// The angle a sector of radius <paramref name="radius"/> and span <paramref name="arcDegrees"/>,
    /// sitting <paramref name="offsetForward"/> ahead, subtends from the ATTACKER.
    ///
    /// The extreme bearing is the sector's far corner — walking either the outer rim or an edge ray
    /// out from the apex, the angle seen from the body increases monotonically to that corner — so
    /// the half-angle is atan2(r sin(a/2), f + r cos(a/2)).
    ///
    /// Degenerate cases fall back to the span itself: offset 0 already yields exactly arcDegrees, and
    /// a sector wider than a half-circle wraps behind its own apex, where "subtended" stops meaning
    /// anything useful.
    /// </summary>
    public static double SubtendedArcDegrees(double offsetForward, double radius, double arcDegrees)
    {
        if (arcDegrees >= 180.0 || offsetForward <= 1e-9 || radius <= 1e-9) return arcDegrees;
        var half = PyMath.Radians(arcDegrees / 2.0);
        var cx = offsetForward + radius * Math.Cos(half);
        var cy = radius * Math.Sin(half);
        if (cx <= 1e-9) return arcDegrees;                     // corner sits beside or behind the body
        return Math.Clamp(2.0 * PyMath.Degrees(Math.Atan2(cy, cx)), 1.0, 360.0);
    }

    /// <summary>
    /// The whole timing conversion for a weapon attack, in one call: work out where the target sits
    /// on the sweep, take that travel time OUT of the windup, and hand back a COPY carrying the new
    /// timing.
    ///
    /// It lives here rather than in the engine glue for two reasons. It is the step most likely to be
    /// got wrong — skip it and every weapon silently gets slower, guess the contact parameter and
    /// every weapon gets faster — so it belongs where it can be tested headlessly. And a COPY is
    /// essential: the loader hands out one shared <see cref="AttackDefinition"/> per weapon type, so
    /// editing the windup in place would make the shortening permanent and cumulative, with each
    /// swing faster than the last until the floor caught it.
    /// </summary>
    /// <param name="engagementDistance">Distance to what is actually being swung at.</param>
    public static AttackDefinition ResplitForSweep(AttackDefinition atk, SweepSpec spec,
                                                   double engagementDistance, double targetRadius)
    {
        var u = spec.CentreParamFor(engagementDistance, targetRadius);
        return WithWindup(atk, SweepTiming.ResplitWindupMs(atk.WindupMs, atk.ActiveMs, u));
    }

    /// <summary>A copy of <paramref name="atk"/> with one field changed. Never mutate the original.</summary>
    public static AttackDefinition WithWindup(AttackDefinition atk, double windupMs) => new()
    {
        AttackId = atk.AttackId,
        WindupMs = windupMs,
        ActiveMs = atk.ActiveMs,
        RecoveryMs = atk.RecoveryMs,
        CooldownMs = atk.CooldownMs,
        HitboxShape = atk.HitboxShape,
        HitboxParamsData = atk.HitboxParamsData,
        DamageMultiplier = atk.DamageMultiplier,
        MovementMultiplier = atk.MovementMultiplier,
        CanBeInterrupted = atk.CanBeInterrupted,
        AnimationId = atk.AnimationId,
        ProjectileId = atk.ProjectileId,
        StatusTags = atk.StatusTags,
        ScreenShake = atk.ScreenShake,
        TelegraphColor = atk.TelegraphColor,
        ComboNext = atk.ComboNext,
        ComboWindowMs = atk.ComboWindowMs,
        Tags = atk.Tags,
    };

    /// <summary>
    /// Compile straight from an <see cref="AttackDefinition"/> — the player/weapon path. The returned
    /// spec's default Arc case anchors <see cref="SweepAnchor.Owner"/> (FromFootprint's own default),
    /// so once armed its carrier is re-posed every tick by <see cref="SweepSystem.Poses"/>. CR4 (plan
    /// delta section 4): CombatWorld's wiring of that provider now prefers the swinging weapon/limb's
    /// own live bone over the plain root when the player's body resolves one — see
    /// <see cref="SweepSystem.PoseProvider"/>'s doc. Nothing here changes: this method still only
    /// compiles the INITIAL footprint (reach, arc span, timing) from the shipped attack data; no
    /// number this function computes moves by a hair for CR4.
    /// </summary>
    public static SweepSpec FromAttack(AttackDefinition atk, string ownerId,
                                       double attackerX, double attackerY, double attackerZ,
                                       double facingDeg, SweepEase ease = SweepEase.Linear,
                                       int sweepDir = 1)
    {
        var p = atk.HitboxParamsData;
        return FromFootprint(
            atk.HitboxShape,
            p.Radius ?? 1.5, p.ArcDegrees ?? 90.0,
            p.Width ?? 1.0, p.Height ?? 0.5, p.Length ?? 2.0,
            p.OffsetForward, p.OffsetLateral ?? 0.0,
            atk.ActiveMs, ownerId, attackerX, attackerY, attackerZ, facingDeg, ease, sweepDir);
    }

    /// <summary>
    /// Compile a projectile into a Point carrier: a point travelling MaxRange along the facing at Speed,
    /// tested per tick against the stretch it swept (SweepContact.Point), which is tunnel-proof for a
    /// target standing still or walking into it, from a FIXED origin - an arrow does not follow the
    /// archer. Non-piercing projectiles stop at their first target (MaxTargets 1; the kernel finishes a
    /// Point carrier that has spent its capacity). Homing and gravity are NOT compiled; the caller is
    /// told through PlayerStrike.Notice.
    /// </summary>
    public static SweepSpec FromProjectile(ProjectileDefinition p, string ownerId,
                                           double x, double y, double z, double facingDeg) => new()
    {
        Kind = SweepKind.Point,
        Anchor = SweepAnchor.Fixed,
        Ease = SweepEase.Linear,
        OwnerId = ownerId,
        OriginX = x, OriginY = y, OriginZ = z,
        FacingDeg = facingDeg,
        Radius = p.MaxRange,
        CarrierRadius = p.HitboxRadius,
        // Flight time is travel over speed, so the arrow keeps Python's 12 tiles/s whatever its range;
        // the floors keep a degenerate definition (zero speed, zero range) from dividing by zero or
        // spawning a carrier that never ticks.
        DurationMs = Math.Max(1.0, 1000.0 * p.MaxRange / Math.Max(1e-6, p.Speed)),
        MaxTargets = p.Piercing ? 0 : 1,
        SweepDir = 1,
    };
}
