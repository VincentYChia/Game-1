using Game1.Core.Combat.Sweep;

namespace Game1.Core.Combat;

/// <summary>
/// How long an attack loads for, as a NAMED band rather than a number.
///
/// The band exists so the anticipation pose can be a COUNT. At gameplay distance, through a crowd,
/// against an additive renderer with no alpha ledger, counting two strokes against three is the most
/// reliable read a player has; brightness is the least, because six overlapping telegraphs sum to
/// clipped white and the sector boundaries that carry the information vanish exactly when there are
/// most of them to read.
///
/// Unclaimed is deliberately the zero value, so a default-initialised profile reports "nobody decided
/// this" instead of quietly reporting the fastest real band. That is the same choice
/// <see cref="StrikeIdentity"/> makes with its Claimed flag, for the same reason: this project's
/// audit found 68 defects and almost none were crashes - they were plausible defaults.
/// </summary>
public enum WindupBand
{
    Unclaimed = 0,
    Flick,
    Swing,
    Heave,
    Commit,
}

/// <summary>
/// Every threshold <see cref="ForceProfile"/> decides against, in one place.
///
/// These are the numbers Definitions.JSON/attack-rigs.json is specified to carry: its loader builds
/// one of these from the file and hands it to ForceProfile.From, and <see cref="Shipped"/> is the
/// built-in default that must stay identical to the file's contents, so a missing or unparseable
/// file degrades to exactly what it would have said. Holding them as a record instead of consts is
/// the whole point: a const here plus a JSON row there is two copies of one table, which is the named
/// defect this codebase keeps paying for - three drifted shape tables, one of them read by nothing.
/// </summary>
/// <param name="FlickMs">Windup below this is a Flick: no anticipation strokes at all.</param>
/// <param name="SwingMs">Windup below this is a Swing: one stroke.</param>
/// <param name="HeaveMs">Windup below this is a Heave: two strokes. At or above it, Commit: three.</param>
/// <param name="EdgeSlow">Tiles/ms at or below which the front is drawn broad, dim and trail-less.</param>
/// <param name="EdgeFast">Tiles/ms at or above which the front is drawn narrow, hot and persistent.</param>
/// <param name="MaxLag">Ceiling on how far behind the live front, in u, a trailing sample may ride.</param>
/// <param name="MaxSplay">Ceiling on lateral spread, in units of the carrier's outer radius.</param>
/// <param name="MaxRise">Ceiling on vertical rise, in units of the carrier's outer radius.</param>
/// <param name="WeightK">Amplitude per selection-weight step away from the most frequent attack.</param>
/// <param name="DamageK">Amplitude per unit of damage multiplier above 1.</param>
/// <param name="FadeMinSeconds">Floor on the post-strike fade; below this nothing reads as a fade.</param>
/// <param name="FadeMaxSeconds">Ceiling on the post-strike fade, so a mis-authored recovery cannot
/// leave a ribbon lying on the ground indefinitely.</param>
/// <param name="NeutralFadeSeconds">The literal every attack in the game currently shares (0.18, in
/// SweptAttack). It is what a carrier with no identity must keep looking like, exactly.</param>
/// <param name="FrontWidthSlow">Front-width multiplier at the slow end - BROAD.</param>
/// <param name="FrontWidthFast">Front-width multiplier at the fast end - NARROW. The two ends are
/// opposite silhouettes on purpose, not two brightnesses of the same one.</param>
/// <param name="MaxPersistSteps">Persistence trail steps at the fast end; the slow end gets none.</param>
/// <param name="HeaviestSelectionWeight">The largest EnemyAttackDef.Weight the shipped archetype
/// table uses (3). Read the remarks on ForceProfile.From for why the distance DOWN from this number,
/// rather than the weight itself, is the amplitude axis.</param>
public sealed record ForceTuning(
    double FlickMs = 250.0,
    double SwingMs = 550.0,
    double HeaveMs = 850.0,
    double EdgeSlow = 0.008,
    double EdgeFast = 0.015,
    double MaxLag = 0.28,
    double MaxSplay = 0.65,
    double MaxRise = 0.80,
    double WeightK = 0.18,
    double DamageK = 0.22,
    double FadeMinSeconds = 0.10,
    double FadeMaxSeconds = 0.75,
    double NeutralFadeSeconds = 0.18,
    double FrontWidthSlow = 1.6,
    double FrontWidthFast = 0.6,
    int MaxPersistSteps = 4,
    long HeaviestSelectionWeight = 3)
{
    /// <summary>The built-in defaults, which must stay identical to attack-rigs.json.</summary>
    public static readonly ForceTuning Shipped = new();
}

/// <summary>
/// HOW HARD an attack moves, derived from milliseconds it already ships.
///
/// Every attack in this game carries a windup, an active window, a recovery and a damage multiplier,
/// authored per verb in <see cref="AttackProfileGenerator"/>'s archetype table and scaled per enemy
/// by tier, behaviour and stat feel. The renderer read none of them: it shared one hardcoded 0.18 s
/// fade and one front width across all twenty-seven verbs. That is a rich identity channel sitting
/// unused, and unlike hue it is not a monoculture - 20 of the 27 archetype templates carry only
/// ["physical"], so the element row gives almost every enemy in the game the same white, and on a
/// telegraph it is overridden to salmon anyway.
///
/// Two of the axes here are deliberately OPPOSITE SILHOUETTES rather than two brightnesses of one
/// silhouette: a fast edge is narrow and hot and leaves persistence behind it, a slow edge is broad
/// and dim and leaves none. Brightness does not survive a crowded additive frame; shape does.
///
/// This type is pure: no engine types, no state, no clock, no RNG, no I/O. It computes and it is
/// read; it never draws. Deleting every consumer leaves every hit in the game landing identically.
/// </summary>
/// <param name="Band">Which named band the SHIPPED windup falls in - before
/// <see cref="SweepTiming.ResplitWindupMs"/>, which subtracts the blade's travel time to the target
/// and therefore differs at every engagement distance. Derive the look from the post-split number and
/// one creature reads as two merely because it attacked from further away.</param>
/// <param name="GatherCount">A literal count of anticipation strokes, 0 to 3. This must never thin
/// under budget pressure: dropping three strokes to two silently downgrades a Commit attack to a
/// Heave one, which is a budget decision changing what the player reads as danger.</param>
/// <param name="EdgeSpeed">Tiles per millisecond travelled by the outer edge of the carrier, in one
/// unit across every carrier kind so an arc and a ring are comparable.</param>
/// <param name="FrontWidthK">Multiplier on the front wedge's width. Slow is broad, fast is narrow.</param>
/// <param name="PersistSteps">How many trailing copies of the front the fast end earns; none at the
/// slow end.</param>
/// <param name="FadeSeconds">How long the carrier lingers after the strike, from recovery. A 160 ms
/// flick is gone before your eye returns to it; a 700 ms smash is still on the ground when you decide
/// where to step.</param>
/// <param name="Heft">The single amplitude decision, in [0,1]. See the remarks on From.</param>
/// <param name="LagK">Heft against the lag ceiling. In u.</param>
/// <param name="SplayK">Heft against the lateral ceiling. In outer-radius units.</param>
/// <param name="RiseK">Heft against the vertical ceiling. In outer-radius units.</param>
/// <param name="IsDegenerate">A number arrived that cannot describe a real attack. The profile is
/// still usable - clamped, finite, drawable - but it is FLAGGED, and everything it drives is pushed
/// to the loud end of its axis so bad numbers look alarming instead of merely small. This is the only
/// mechanism in the attack-identity design that catches bad NUMBERS rather than bad names.</param>
public sealed record ForceProfile(
    WindupBand Band,
    int GatherCount,
    double EdgeSpeed,
    double FrontWidthK,
    int PersistSteps,
    double FadeSeconds,
    double Heft,
    double LagK,
    double SplayK,
    double RiseK,
    bool IsDegenerate)
{
    /// <summary>
    /// What a zero or non-finite active window is replaced with before dividing by it. Small on
    /// purpose: the resulting EdgeSpeed pins the fast end of every derived axis, which is the loud
    /// answer. A larger, more "reasonable" stand-in would drop a corrupt attack somewhere in the
    /// middle of the range, where nobody would ever notice it.
    /// </summary>
    private const double DegenerateActiveMs = 1.0;

    /// <summary>
    /// What a carrier with no identity gets: today's look, to the digit.
    ///
    /// Nothing may change visually for an attack that claims nothing - a skill carrier, an ability,
    /// bare hands. The fade is the same 0.18 s literal every attack in the game shares today and the
    /// front width multiplier is exactly 1, so this wave is invisible until an identity actually
    /// arrives. The band is Unclaimed rather than Flick because "nobody decided" and "decided: the
    /// fastest band" are different facts, and a consumer that cannot tell them apart will eventually
    /// draw the second when it meant the first.
    /// </summary>
    public static ForceProfile Neutral(ForceTuning? tuning = null)
    {
        var t = tuning ?? ForceTuning.Shipped;
        return new ForceProfile(
            Band: WindupBand.Unclaimed,
            GatherCount: 0,
            EdgeSpeed: 0.0,
            FrontWidthK: 1.0,
            PersistSteps: 0,
            FadeSeconds: t.NeutralFadeSeconds,
            Heft: 0.0,
            LagK: 0.0,
            SplayK: 0.0,
            RiseK: 0.0,
            IsDegenerate: false);
    }

    /// <summary>
    /// The anticipation stroke count for a band, decided in exactly one place.
    ///
    /// A band added to the enum without a count throws HERE rather than falling through to zero,
    /// because a silently strokeless new band is indistinguishable on screen from a Flick and would
    /// teach the player the wrong thing about a genuinely slow attack.
    /// </summary>
    public static int GatherCountFor(WindupBand band) => band switch
    {
        WindupBand.Unclaimed => 0,
        WindupBand.Flick => 0,
        WindupBand.Swing => 1,
        WindupBand.Heave => 2,
        WindupBand.Commit => 3,
        _ => throw new ArgumentOutOfRangeException(nameof(band), band,
            "No anticipation stroke count is authored for this windup band."),
    };

    /// <summary>Derive the force axes from an attack's own shipped numbers.</summary>
    /// <remarks>
    /// AMPLITUDE IS DECIDED ONCE, APPLIED ONCE, CLAMPED ONCE. <see cref="Heft"/> is the single
    /// decision and the only clamp; the three K values are that one number against three ceilings.
    /// This is not decorative hygiene. <see cref="AttackProfileGenerator"/> already multiplies windup,
    /// active, recovery and arc up to four times over (behaviour modifier, meta tag, tanky, agile),
    /// and SkillGrammar shipped a defect where two tag families compounded multiplicatively with no
    /// cap and pushed a skill's late beats past the renderer's delay clamp, so the two skills whose
    /// whole identity is a slow pulse landed every beat on the same frame. A consumer of this profile
    /// must therefore APPLY these numbers, never re-scale them by weight or damage a second time.
    ///
    /// Heft rises as the selection weight FALLS. EnemyAttackDef.Weight is the roster weight
    /// random.choices picks with - a frequency, not a mass, as StrikeIdentity's own parameter doc
    /// says - and across all nine shipped archetypes the heavy slot is Weight 1 while the ordinary
    /// primary is Weight 3. Reading the weight directly as amplitude would draw every creature's
    /// bread-and-butter attack as its heaviest and its rare screen-shaking finisher as its lightest,
    /// in every archetype, with nothing on screen to say so. The distance DOWN from
    /// <see cref="ForceTuning.HeaviestSelectionWeight"/> is the honest axis, and the damage
    /// multiplier agrees with it: 1.2 to 1.5 on every heavy slot, 0.8 on the weakened ooze splash.
    ///
    /// The result is that an ordinary primary has Heft exactly 0. That is the reference point, not a
    /// hole: the per-category material row carries its own baseline lag, bow and fray, so a plain
    /// bite is still built out of beast and a plain slam still out of construct.
    /// </remarks>
    /// <param name="shippedWindupMs">The windup as the attack SHIPS it, before
    /// <see cref="SweepTiming.ResplitWindupMs"/> mutates the runtime copy in place.</param>
    /// <param name="activeMs">The active window - the part of the attack the carrier owns.</param>
    /// <param name="recoveryMs">Recovery, which becomes the fade.</param>
    /// <param name="damageMultiplier">EnemyAttackDef.DamageMultiplier. An amplitude here and nothing
    /// else; no consumer of this profile may touch damage.</param>
    /// <param name="weight">EnemyAttackDef.Weight of the attack that was selected, 1 to 3.</param>
    /// <param name="arcDegrees">The carrier's angular span, used for Arc.</param>
    /// <param name="radius">The carrier's outer reach.</param>
    /// <param name="kind">Which carrier this is, so one EdgeSpeed unit covers all of them.</param>
    /// <param name="tuning">Thresholds; <see cref="ForceTuning.Shipped"/> when omitted.</param>
    public static ForceProfile From(
        double shippedWindupMs, double activeMs, double recoveryMs,
        double damageMultiplier, long weight,
        double arcDegrees, double radius, SweepKind kind,
        ForceTuning? tuning = null)
    {
        var t = tuning ?? ForceTuning.Shipped;

        // Bad NUMBERS, caught one name at a time. Non-finite recovery and non-finite reach are not in
        // the original design's list and are checked anyway, because Math.Clamp(NaN, lo, hi) returns
        // NaN rather than a bound: an unguarded NaN recovery yields a carrier that never finishes
        // fading, and an unguarded NaN radius yields NaN geometry. Both present as a rendering bug
        // somewhere else entirely, which is the expensive kind to chase.
        var windupBad = !double.IsFinite(shippedWindupMs) || shippedWindupMs <= 0.0;
        var activeBad = !double.IsFinite(activeMs) || activeMs <= 0.0;
        var damageBad = !double.IsFinite(damageMultiplier);
        var recoveryBad = !double.IsFinite(recoveryMs);
        var reachBad = !double.IsFinite(arcDegrees) || !double.IsFinite(radius);
        var degenerate = windupBad || activeBad || damageBad || recoveryBad || reachBad;

        var windup = windupBad ? SweepTiming.MinWindupMs : shippedWindupMs;
        var active = activeBad ? DegenerateActiveMs : activeMs;
        var damage = damageBad ? 1.0 : damageMultiplier;
        var recovery = recoveryBad ? t.NeutralFadeSeconds * 1000.0 : recoveryMs;
        var arc = reachBad ? 0.0 : arcDegrees;
        var reach = reachBad ? 0.0 : radius;

        // One unit for every carrier kind: an Arc's edge travels the chord of its own sweep, and a
        // Disc, Line or Point edge travels its reach. Measured over the shipped archetype table as
        // BeginEnemySweep actually compiles it - reach is the attack's range plus 0.6 - this runs
        // 0.0051 (ooze engulf) to 0.0216 (dragon tail sweep) at tier 1, and it is genuinely
        // independent of the band: humanoid swing loads in 450 ms and presents a FASTER front than
        // construct slam's 750 ms, which is what earns it a second axis rather than a second name for
        // the windup. Measure it off the raw template range instead and the additive 0.6 tilts every
        // short-reach attack by a different fraction, which reorders the axis being measured.
        var travel = kind == SweepKind.Arc ? PyMath.Radians(arc) * reach : reach;
        var edgeSpeed = travel / active;
        var fastness = InverseLerp(t.EdgeSlow, t.EdgeFast, edgeSpeed);

        // A degenerate profile takes the LOUD end of every axis that has one, rather than whatever
        // its clamped stand-ins happened to compute. A NaN reach clamps to zero and would otherwise
        // present as a broad, dim, trail-less front - which is to say as a slow attack, which is to
        // say as nothing wrong at all.
        var band = degenerate ? WindupBand.Commit : BandFor(windup, t);
        var frontWidthK = degenerate
            ? t.FrontWidthFast
            : Lerp(t.FrontWidthSlow, t.FrontWidthFast, fastness);
        var persistSteps = degenerate
            ? t.MaxPersistSteps
            : (int)Math.Round(t.MaxPersistSteps * fastness, MidpointRounding.AwayFromZero);

        var fadeSeconds = Math.Clamp(recovery / 1000.0, t.FadeMinSeconds, t.FadeMaxSeconds);

        var heft = Math.Clamp(
            t.WeightK * (t.HeaviestSelectionWeight - weight) + t.DamageK * (damage - 1.0),
            0.0, 1.0);

        return new ForceProfile(
            Band: band,
            GatherCount: GatherCountFor(band),
            EdgeSpeed: edgeSpeed,
            FrontWidthK: frontWidthK,
            PersistSteps: persistSteps,
            FadeSeconds: fadeSeconds,
            Heft: heft,
            LagK: t.MaxLag * heft,
            SplayK: t.MaxSplay * heft,
            RiseK: t.MaxRise * heft,
            IsDegenerate: degenerate);
    }

    /// <summary>
    /// The identity overload. A null identity, and an identity that claims nothing, both yield
    /// <see cref="Neutral"/> - today's look, unchanged. Claimed is read HERE and nowhere below it,
    /// because "how hard does this move" and "do we have a gesture for it" are separate questions and
    /// the whole design turns on not conflating them.
    /// </summary>
    public static ForceProfile From(StrikeIdentity? id, double arcDegrees, double radius,
                                    SweepKind kind, ForceTuning? tuning = null)
        => id is null || !id.Claimed
            ? Neutral(tuning)
            : From(id.ShippedWindupMs, id.ActiveMs, id.RecoveryMs, id.DamageMult, id.Weight,
                   arcDegrees, radius, kind, tuning);

    /// <summary>
    /// The call the renderer makes: the identity rides on the carrier, and the carrier already knows
    /// its own geometry. The active window is taken from the IDENTITY rather than from
    /// <see cref="SweepSpec.DurationMs"/> so every force axis is derived from one source; the two
    /// agree today, and if they ever stop agreeing the identity is the one that describes the attack
    /// rather than the compiled carrier.
    /// </summary>
    public static ForceProfile From(StrikeIdentity? id, SweepSpec spec, ForceTuning? tuning = null)
        => From(id, spec.ArcDegrees, spec.Radius, spec.Kind, tuning);

    private static WindupBand BandFor(double windupMs, ForceTuning t)
        => windupMs < t.FlickMs ? WindupBand.Flick
         : windupMs < t.SwingMs ? WindupBand.Swing
         : windupMs < t.HeaveMs ? WindupBand.Heave
         : WindupBand.Commit;

    /// <summary>Where v sits between lo and hi, clamped. A collapsed or inverted range answers an end
    /// rather than dividing by zero and handing NaN to everything downstream.</summary>
    private static double InverseLerp(double lo, double hi, double v)
        => hi - lo <= 1e-12 ? (v >= hi ? 1.0 : 0.0) : Math.Clamp((v - lo) / (hi - lo), 0.0, 1.0);

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;
}
