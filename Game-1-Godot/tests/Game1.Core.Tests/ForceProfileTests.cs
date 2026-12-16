using Game1.Core.Combat;
using Game1.Core.Combat.Sweep;
using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// The guard on the axes that need no table: an attack's own shipped milliseconds.
///
/// Every assertion here is written to catch a SILENT PLAUSIBLE DEFAULT rather than a crash, because
/// that is what the visual audit actually found - 68 defects, almost none of them exceptions. A
/// windup band that quietly answers "Flick" for a number nobody decided, an amplitude axis pointing
/// the wrong way in all nine archetypes, a NaN clamped into something merely small: each of those
/// renders perfectly, ships, and reads as "the attack feels a bit flat".
/// </summary>
public class ForceProfileTests
{
    /// <summary>
    /// The archetype categories, read out of the table itself rather than transcribed, so adding a
    /// tenth archetype moves every assertion below with it instead of leaving a coverage list quietly
    /// agreeing with a stale copy of reality.
    /// </summary>
    private static IReadOnlyCollection<string> Categories => AttackProfileGenerator.Categories;

    /// <summary>
    /// A probe enemy chosen so that NO modifier fires and all three attack slots are built.
    ///
    /// "territorial" is the one behaviour keyword whose windup and recovery multipliers are both 1.0;
    /// Defense 10 misses the tanky gate (needs above 20 with speed at or below 0.8) and Speed 1.0
    /// misses the agile gate (needs 1.3 or more), so the timings that come out are the archetype
    /// table's own numbers and a band assertion is an assertion about SHIPPED CONTENT rather than
    /// about a modifier stack.
    /// </summary>
    private static EnemyDefinition Probe(string category, long tier) => new()
    {
        EnemyId = "force_probe_" + category,
        Name = "Force Probe",
        Tier = tier,
        Category = category,
        Behavior = "territorial",
        Defense = 10,
        Speed = 1.0,
        Ai = new AiPattern("wander", true, true, 0.0, 0.0, false, new List<string>()),
    };

    /// <summary>
    /// Compile an attack the way CombatWorld.BeginEnemySweep does, and only that way.
    ///
    /// The reach the carrier ends up with is the attack's range PLUS 0.6, and the offset forward is
    /// zero, which is what preserves the shipped arc exactly through SubtendedArcDegrees. Measuring
    /// edge speed off the raw template range instead would understate every attack in the game by a
    /// different fraction - the additive 0.6 matters most to the shortest reaches - and would
    /// reorder the axis it is supposed to be measuring.
    /// </summary>
    private static SweepSpec Compile(EnemyAttackDef a) => SweepCompiler.FromFootprint(
        a.Shape, a.Range + 0.6, a.Arc, 1.0, 0.5, a.Range + 0.6, 0.0, 0.0,
        a.Active, ownerId: "force_probe",
        attackerX: 0.0, attackerY: 0.0, attackerZ: 0.0, facingDeg: 0.0);

    private sealed record Shipped(string Key, EnemyAttackDef Attack, SweepSpec Carrier, ForceProfile Force);

    private static List<Shipped> ShippedAttacks(long tier)
    {
        var all = new List<Shipped>();
        foreach (var category in Categories)
            foreach (var atk in AttackProfileGenerator.Generate(Probe(category, tier)))
            {
                var carrier = Compile(atk);
                all.Add(new Shipped(atk.AttackId, atk, carrier, ForceProfile.From(
                    atk.Windup, atk.Active, atk.Recovery, atk.DamageMultiplier, atk.Weight,
                    carrier.ArcDegrees, carrier.Radius, carrier.Kind)));
            }
        return all;
    }

    private static Shipped Find(List<Shipped> all, string key)
    {
        var hit = all.FirstOrDefault(s => s.Key == key);
        Assert.True(hit is not null, $"No shipped attack with key '{key}'. Keys present: "
                                     + string.Join(", ", all.Select(s => s.Key)));
        return hit!;
    }

    // ---- the bands ------------------------------------------------------------------------------

    /// <summary>
    /// Each shipped (category, slot) at unmodified timings lands in a NAMED band.
    ///
    /// The whole value of the anticipation count is that it is stable enough to learn: two strokes
    /// always means the same class of attack. A content edit that moves a windup across 250, 550 or
    /// 850 ms silently re-teaches the player, and this is the only thing that would notice. FORCE's
    /// own review named this hole and did not close it.
    ///
    /// Note what the table shows: NOTHING an enemy ships is a Flick. That band exists for the player,
    /// whose dagger (160 ms) and bare hands (200 ms) are the only attacks in the game fast enough to
    /// have no anticipation at all.
    /// </summary>
    [Fact]
    public void ShippedWindupsPinToNamedBands()
    {
        var expected = new Dictionary<string, WindupBand>
        {
            ["beast_bite"] = WindupBand.Swing,
            ["beast_claw"] = WindupBand.Swing,
            ["beast_lunge"] = WindupBand.Heave,
            ["ooze_engulf"] = WindupBand.Heave,
            ["ooze_splash"] = WindupBand.Commit,
            ["ooze_dissolve"] = WindupBand.Commit,
            ["insect_mandible"] = WindupBand.Swing,
            ["insect_sting"] = WindupBand.Swing,
            ["insect_charge"] = WindupBand.Heave,
            ["construct_slam"] = WindupBand.Heave,
            ["construct_sweep"] = WindupBand.Commit,
            ["construct_smash"] = WindupBand.Commit,
            ["undead_swipe"] = WindupBand.Heave,
            ["undead_grab"] = WindupBand.Heave,
            ["undead_rend"] = WindupBand.Heave,
            ["elemental_pulse"] = WindupBand.Heave,
            ["elemental_blast"] = WindupBand.Heave,
            ["elemental_eruption"] = WindupBand.Heave,
            ["aberration_lash"] = WindupBand.Heave,
            ["aberration_warp_strike"] = WindupBand.Heave,
            ["aberration_devour"] = WindupBand.Heave,
            ["dragon_bite"] = WindupBand.Heave,
            ["dragon_breath"] = WindupBand.Commit,
            ["dragon_tail_sweep"] = WindupBand.Commit,
            ["humanoid_swing"] = WindupBand.Swing,
            ["humanoid_thrust"] = WindupBand.Swing,
            ["humanoid_overhead"] = WindupBand.Heave,
        };

        var all = ShippedAttacks(tier: 4);
        Assert.Equal(9, Categories.Count);
        Assert.Equal(27, all.Count);

        // The pinned set and the table's own key set must be the same set, in both directions. A
        // tenth archetype then fails HERE, at a named key, instead of rendering as an unpinned band.
        Assert.Equal(
            AttackProfileGenerator.AllAttackKeys().OrderBy(k => k, StringComparer.Ordinal).ToArray(),
            expected.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray());

        foreach (var s in all)
        {
            Assert.True(expected.TryGetValue(s.Key, out var want),
                $"'{s.Key}' has no band pinned. A new verb reached the renderer with nobody having "
                + "decided how many anticipation strokes it gets.");
            Assert.True(want == s.Force.Band,
                $"{s.Key}: windup {s.Attack.Windup} ms now reads as {s.Force.Band}, was pinned as "
                + $"{want}. A timing edit has crossed a band threshold and silently changed what the "
                + "player is being told about this attack.");
        }
    }

    /// <summary>
    /// The two category tables that ship agree, in both directions.
    ///
    /// AttackProfileGenerator's archetypes decide what an enemy's attacks ARE;
    /// CombatGen.EnemyAttackProfiles is the fallback used when an enemy ships no attacks of its own.
    /// They are separate tables in separate files keyed by the same nine words, which is the exact
    /// arrangement that produced three drifted copies of the shape table. A category in one and not
    /// the other is a creature whose two code paths disagree about what it is.
    /// </summary>
    [Fact]
    public void TheTwoCategoryTablesAgree()
    {
        var archetypes = Categories.OrderBy(c => c, StringComparer.Ordinal).ToArray();
        var fallbacks = CombatGen.EnemyAttackProfiles.Keys
            .OrderBy(c => c, StringComparer.Ordinal).ToArray();
        Assert.Equal(archetypes, fallbacks);
    }

    /// <summary>The count is the band expressed as a number, never a second independent decision.</summary>
    [Fact]
    public void GatherCountIsTheBandAndNothingElse()
    {
        foreach (var s in ShippedAttacks(tier: 4))
            Assert.Equal(ForceProfile.GatherCountFor(s.Force.Band), s.Force.GatherCount);

        Assert.Equal(0, ForceProfile.GatherCountFor(WindupBand.Unclaimed));
        Assert.Equal(0, ForceProfile.GatherCountFor(WindupBand.Flick));
        Assert.Equal(1, ForceProfile.GatherCountFor(WindupBand.Swing));
        Assert.Equal(2, ForceProfile.GatherCountFor(WindupBand.Heave));
        Assert.Equal(3, ForceProfile.GatherCountFor(WindupBand.Commit));
    }

    /// <summary>
    /// The zero value of the enum is "nobody decided", not "the fastest real band".
    ///
    /// A default-initialised band that landed on Flick would draw zero anticipation strokes and be
    /// indistinguishable on screen from a correctly-decided dagger flick - which is exactly the shape
    /// of defect the audit kept finding.
    /// </summary>
    [Fact]
    public void DefaultBandIsUnclaimed() => Assert.Equal(WindupBand.Unclaimed, default(WindupBand));

    /// <summary>
    /// The band must come from the SHIPPED windup, not the post-resplit one, and here is a shipped
    /// attack that proves the difference is visible rather than academic.
    ///
    /// SweepTiming.ResplitWindupMs takes the blade's travel time out of the windup so time-to-contact
    /// stays invariant, and how much it takes depends on how far away the target is. Read the band off
    /// the post-split number and construct_sweep is a Commit attack when you stand on top of it and a
    /// Heave attack when you back off - the same creature telling you two different things about the
    /// same swing because you moved.
    /// </summary>
    [Fact]
    public void PostResplitWindupWouldMisreportTheBand()
    {
        var sweep = Find(ShippedAttacks(tier: 4), "construct_sweep");
        var shipped = sweep.Force;

        var contactU = sweep.Carrier.CentreParamFor(distance: 2.0, targetRadius: 0.4);
        var resplitWindup = SweepTiming.ResplitWindupMs(
            sweep.Attack.Windup, sweep.Attack.Active, contactU);
        var resplit = ForceProfile.From(
            resplitWindup, sweep.Attack.Active, sweep.Attack.Recovery,
            sweep.Attack.DamageMultiplier, sweep.Attack.Weight,
            sweep.Carrier.ArcDegrees, sweep.Carrier.Radius, sweep.Carrier.Kind);

        Assert.True(resplitWindup < sweep.Attack.Windup, "the re-split must shorten the windup");
        Assert.Equal(WindupBand.Commit, shipped.Band);
        Assert.NotEqual(shipped.Band, resplit.Band);
    }

    // ---- the edge-speed axis --------------------------------------------------------------------

    /// <summary>
    /// Edge speed earns its own axis only if it is NOT a second name for the windup band. It is not,
    /// and it fails to be one in both directions at once.
    ///
    /// humanoid_swing loads in 450 ms and presents a FASTER front than construct_slam's 750 ms, so
    /// the band does not order the speed. insect_sting loads faster than dragon_tail_sweep and
    /// presents a slower front, so it is not inverted either. And the Swing band alone spans better
    /// than a factor of two, so the axis carries information inside a band, not just between bands.
    ///
    /// If this ever fails, the correct response is to DELETE the axis, not to retune it: the entire
    /// justification for spending a front width and a persistence trail on this number is that it
    /// says something the anticipation count does not.
    /// </summary>
    [Fact]
    public void EdgeSpeedIsNotAFunctionOfTheBand()
    {
        var all = ShippedAttacks(tier: 4);
        var swing = Find(all, "humanoid_swing");
        var slam = Find(all, "construct_slam");
        var sting = Find(all, "insect_sting");
        var tail = Find(all, "dragon_tail_sweep");

        Assert.True(swing.Force.Band < slam.Force.Band);
        Assert.True(swing.Force.EdgeSpeed > slam.Force.EdgeSpeed,
            $"humanoid_swing {swing.Force.EdgeSpeed:F5} vs construct_slam {slam.Force.EdgeSpeed:F5}");

        Assert.True(sting.Force.Band < tail.Force.Band);
        Assert.True(sting.Force.EdgeSpeed < tail.Force.EdgeSpeed,
            $"insect_sting {sting.Force.EdgeSpeed:F5} vs dragon_tail_sweep {tail.Force.EdgeSpeed:F5}");

        var inBand = all.Where(s => s.Force.Band == WindupBand.Swing)
                        .Select(s => s.Force.EdgeSpeed).ToList();
        Assert.True(inBand.Count >= 4);
        Assert.True(inBand.Max() / inBand.Min() > 1.8,
            $"the Swing band spans only {inBand.Max() / inBand.Min():F2}x in edge speed; the axis has "
            + "collapsed into the band and no longer says anything the count does not");
    }

    /// <summary>
    /// The axis is not a monoculture on the roster the player actually meets.
    ///
    /// This is the same measurement the element row fails: 20 of the 27 archetype templates carry
    /// only ["physical"], so hue is one colour across almost every enemy in the game, and on a
    /// telegraph it is overridden to salmon anyway. An identity channel that lands every shipped
    /// attack in one bucket is decoration, not information, so the tier-1 primaries - the first
    /// attack of each of the nine archetypes - must populate the broad end, the middle and the narrow
    /// end of the front-width axis.
    /// </summary>
    [Fact]
    public void EdgeSpeedPopulatesBothEndsOfItsAxisOnTheTierOneRoster()
    {
        var t = ForceTuning.Shipped;
        var primaries = Categories
            .Select(c => AttackProfileGenerator.Generate(Probe(c, 1))[0])
            .Select(a =>
            {
                var carrier = Compile(a);
                return ForceProfile.From(a.Windup, a.Active, a.Recovery, a.DamageMultiplier,
                    a.Weight, carrier.ArcDegrees, carrier.Radius, carrier.Kind);
            })
            .ToList();

        Assert.Equal(9, primaries.Count);

        var broad = primaries.Count(p => p.EdgeSpeed <= t.EdgeSlow);
        var narrow = primaries.Count(p => p.EdgeSpeed >= t.EdgeFast);
        var middle = primaries.Count - broad - narrow;

        Assert.True(broad >= 1 && middle >= 1 && narrow >= 1,
            $"edge-speed thresholds {t.EdgeSlow}/{t.EdgeFast} put {broad} broad, {middle} middle and "
            + $"{narrow} narrow across the nine tier-1 primaries. An end with nothing in it means "
            + "that half of the front-width and persistence design is dead on shipped content.");
    }

    /// <summary>Fast is NARROW and persistent, slow is BROAD with no trail. Opposite silhouettes,
    /// deliberately, because two brightnesses do not survive a crowded additive frame.</summary>
    [Fact]
    public void FastFrontsAreNarrowAndSlowFrontsAreBroad()
    {
        var t = ForceTuning.Shipped;
        var fast = ForceProfile.From(400, 200, 300, 1.0, 2, 180, 4.0, SweepKind.Arc);
        var slow = ForceProfile.From(400, 800, 300, 1.0, 2, 20, 0.8, SweepKind.Arc);

        Assert.True(fast.EdgeSpeed > t.EdgeFast);
        Assert.True(slow.EdgeSpeed < t.EdgeSlow);
        Assert.Equal(t.FrontWidthFast, fast.FrontWidthK, 9);
        Assert.Equal(t.FrontWidthSlow, slow.FrontWidthK, 9);
        Assert.Equal(t.MaxPersistSteps, fast.PersistSteps);
        Assert.Equal(0, slow.PersistSteps);
    }

    // ---- the fade -------------------------------------------------------------------------------

    /// <summary>
    /// Recovery becomes the fade, replacing the single 0.18 s literal every attack in the game shares.
    /// A flick is gone before your eye returns to it; a smash is still on the ground when you decide
    /// where to step.
    /// </summary>
    [Fact]
    public void FadeFollowsRecoveryAndIsClampedBothWays()
    {
        var t = ForceTuning.Shipped;
        Assert.Equal(0.160, ForceProfile.From(400, 200, 160, 1.0, 2, 90, 1.5, SweepKind.Arc).FadeSeconds, 9);
        Assert.Equal(0.700, ForceProfile.From(400, 200, 700, 1.0, 2, 90, 1.5, SweepKind.Arc).FadeSeconds, 9);
        Assert.Equal(t.FadeMinSeconds, ForceProfile.From(400, 200, 5, 1.0, 2, 90, 1.5, SweepKind.Arc).FadeSeconds, 9);
        Assert.Equal(t.FadeMaxSeconds, ForceProfile.From(400, 200, 9000, 1.0, 2, 90, 1.5, SweepKind.Arc).FadeSeconds, 9);

        // Negative is finite, so it is a content mistake rather than number corruption: it clamps to
        // the floor and is NOT flagged. Only non-finite recovery is a degenerate number.
        var negative = ForceProfile.From(400, 200, -5, 1.0, 2, 90, 1.5, SweepKind.Arc);
        Assert.Equal(t.FadeMinSeconds, negative.FadeSeconds, 9);
        Assert.False(negative.IsDegenerate);
    }

    // ---- the amplitude --------------------------------------------------------------------------

    /// <summary>
    /// ONE decision, THREE ceilings, ONE clamp.
    ///
    /// The failure this forbids has already happened once in this codebase: SkillGrammar let two tag
    /// families compound multiplicatively with no cap and pushed a skill's late beats past the
    /// renderer's delay clamp. AttackProfileGenerator multiplies its own inputs up to four times over
    /// before any of this runs, so a fifth multiplication anywhere downstream is a defect waiting for
    /// a content edit to expose it.
    /// </summary>
    [Fact]
    public void AmplitudeIsOneDecisionAppliedToThreeCeilings()
    {
        var t = ForceTuning.Shipped;
        foreach (var s in ShippedAttacks(tier: 4))
        {
            Assert.InRange(s.Force.Heft, 0.0, 1.0);
            Assert.Equal(t.MaxLag * s.Force.Heft, s.Force.LagK, 12);
            Assert.Equal(t.MaxSplay * s.Force.Heft, s.Force.SplayK, 12);
            Assert.Equal(t.MaxRise * s.Force.Heft, s.Force.RiseK, 12);
            Assert.InRange(s.Force.LagK, 0.0, t.MaxLag);
            Assert.InRange(s.Force.SplayK, 0.0, t.MaxSplay);
            Assert.InRange(s.Force.RiseK, 0.0, t.MaxRise);
        }

        // Absurd inputs are clamped at the decision, once, and cannot push a K past its ceiling.
        var absurd = ForceProfile.From(400, 200, 300, 500.0, -99, 90, 1.5, SweepKind.Arc);
        Assert.Equal(1.0, absurd.Heft, 12);
        Assert.Equal(t.MaxLag, absurd.LagK, 12);
    }

    /// <summary>
    /// THE TEST THAT CATCHES THE INVERTED AXIS.
    ///
    /// EnemyAttackDef.Weight is the roster weight random.choices selects with - a frequency, not a
    /// mass - and in all nine shipped archetypes the heavy slot is Weight 1 while the ordinary
    /// primary is Weight 3. Read the weight directly as amplitude and every creature in the game
    /// draws its bread-and-butter attack as its heaviest and its rare screen-shaking finisher as its
    /// lightest. Nothing crashes. Nothing looks broken. It is just wrong everywhere, forever.
    ///
    /// Each archetype's third slot is the heavy one (screen shake, damage multiplier 1.2 to 1.5), so
    /// asserting the ordering per archetype is asserting the direction of the axis nine times over.
    /// </summary>
    [Fact]
    public void HeavySlotOutweighsPrimarySlotInEveryArchetype()
    {
        foreach (var category in Categories)
        {
            var attacks = AttackProfileGenerator.Generate(Probe(category, 4));
            Assert.Equal(3, attacks.Count);

            var primary = attacks[0];
            var heavy = attacks[2];
            Assert.True(heavy.Weight < primary.Weight,
                $"{category}: the heavy slot is supposed to be the RARER pick");

            var primaryForce = ForceProfile.From(primary.Windup, primary.Active, primary.Recovery,
                primary.DamageMultiplier, primary.Weight, 90, 1.5, SweepKind.Arc);
            var heavyForce = ForceProfile.From(heavy.Windup, heavy.Active, heavy.Recovery,
                heavy.DamageMultiplier, heavy.Weight, 90, 1.5, SweepKind.Arc);

            Assert.True(heavyForce.Heft > primaryForce.Heft,
                $"{category}: {heavy.AttackId} (weight {heavy.Weight}, damage x{heavy.DamageMultiplier}) "
                + $"came out at heft {heavyForce.Heft:F3}, no heavier than {primary.AttackId} "
                + $"(weight {primary.Weight}) at {primaryForce.Heft:F3}. The amplitude axis is "
                + "reading the selection weight as a mass and pointing backwards.");
        }
    }

    // ---- the neutral profile --------------------------------------------------------------------

    /// <summary>
    /// An attack with no identity must look EXACTLY as it does today. This wave draws nothing new,
    /// and the only way that stays true is if the neutral profile reproduces the two numbers the
    /// renderer already uses: the shared 0.18 s fade and a front width multiplier of one.
    /// </summary>
    [Fact]
    public void NullAndUnclaimedIdentitiesReproduceTodaysLook()
    {
        var unclaimed = new StrikeIdentity(
            Key: "", Family: "beast", IdentitySalt: "grey_wolf", BodyRadius: 0.4, VisualSize: 1.0,
            Tier: 1, Weight: 3, DamageMult: 1.0, ShippedWindupMs: 500, ActiveMs: 200,
            RecoveryMs: 350, Claimed: false);

        foreach (var p in new[]
                 {
                     ForceProfile.Neutral(),
                     ForceProfile.From(null, 90, 1.5, SweepKind.Arc),
                     ForceProfile.From(unclaimed, 90, 1.5, SweepKind.Arc),
                 })
        {
            Assert.Equal(0.18, p.FadeSeconds, 9);
            Assert.Equal(1.0, p.FrontWidthK, 9);
            Assert.Equal(WindupBand.Unclaimed, p.Band);
            Assert.Equal(0, p.GatherCount);
            Assert.Equal(0, p.PersistSteps);
            Assert.Equal(0.0, p.Heft, 12);
            Assert.Equal(0.0, p.LagK, 12);
            Assert.Equal(0.0, p.SplayK, 12);
            Assert.Equal(0.0, p.RiseK, 12);
            Assert.False(p.IsDegenerate);
        }
    }

    /// <summary>A claimed identity is derived from its own numbers, not from the neutral profile.</summary>
    [Fact]
    public void ClaimedIdentityIsDerivedFromItsOwnNumbers()
    {
        var claimed = new StrikeIdentity(
            Key: "construct_smash", Family: "construct", IdentitySalt: "stone_golem",
            BodyRadius: 0.8, VisualSize: 2.0, Tier: 3, Weight: 1, DamageMult: 1.5,
            ShippedWindupMs: 1000, ActiveMs: 450, RecoveryMs: 700, Claimed: true);

        var p = ForceProfile.From(claimed, 120, 3.0, SweepKind.Arc);

        Assert.Equal(WindupBand.Commit, p.Band);
        Assert.Equal(3, p.GatherCount);
        Assert.Equal(0.700, p.FadeSeconds, 9);
        Assert.True(p.Heft > 0.4);
        Assert.False(p.IsDegenerate);
    }

    // ---- degenerate numbers ---------------------------------------------------------------------

    /// <summary>
    /// The only mechanism in the whole attack-identity design that catches bad NUMBERS rather than
    /// bad names, and the reason it exists is that the alternative to loud is not "crash" - it is
    /// "slightly smaller than it should be, forever".
    ///
    /// Note the two checks that were not in the original design and are here anyway: Math.Clamp of a
    /// NaN returns the NaN, not a bound, so an unguarded non-finite recovery produces a carrier that
    /// never finishes fading and an unguarded non-finite reach produces NaN geometry. Both present as
    /// a rendering bug in some other file.
    /// </summary>
    [Theory]
    [InlineData(0.0, 200.0, 350.0, 1.0, "zero windup")]
    [InlineData(-400.0, 200.0, 350.0, 1.0, "negative windup")]
    [InlineData(double.NaN, 200.0, 350.0, 1.0, "NaN windup")]
    [InlineData(400.0, 0.0, 350.0, 1.0, "zero active window")]
    [InlineData(400.0, double.NaN, 350.0, 1.0, "NaN active window")]
    [InlineData(400.0, 200.0, double.NaN, 1.0, "NaN recovery")]
    [InlineData(400.0, 200.0, 350.0, double.NaN, "NaN damage multiplier")]
    [InlineData(400.0, 200.0, 350.0, double.PositiveInfinity, "infinite damage multiplier")]
    public void DegenerateNumbersAreFlaggedAndDrawnLoud(
        double windup, double active, double recovery, double damage, string why)
    {
        var t = ForceTuning.Shipped;
        var p = ForceProfile.From(windup, active, recovery, damage, 2, 90, 1.5, SweepKind.Arc);

        Assert.True(p.IsDegenerate, why + " was not flagged");
        Assert.Equal(WindupBand.Commit, p.Band);
        Assert.Equal(3, p.GatherCount);
        Assert.Equal(t.MaxPersistSteps, p.PersistSteps);
        Assert.Equal(t.FrontWidthFast, p.FrontWidthK, 9);

        Assert.True(double.IsFinite(p.EdgeSpeed), why + ": edge speed escaped as non-finite");
        Assert.True(double.IsFinite(p.FadeSeconds), why + ": fade escaped as non-finite");
        Assert.InRange(p.FadeSeconds, t.FadeMinSeconds, t.FadeMaxSeconds);
        Assert.InRange(p.Heft, 0.0, 1.0);
        Assert.InRange(p.LagK, 0.0, t.MaxLag);
        Assert.InRange(p.SplayK, 0.0, t.MaxSplay);
        Assert.InRange(p.RiseK, 0.0, t.MaxRise);
    }

    /// <summary>Non-finite carrier geometry is degenerate too, and must not reach the renderer as
    /// NaN coordinates that look like a bug in the drawing code.</summary>
    [Fact]
    public void NonFiniteCarrierGeometryIsDegenerate()
    {
        foreach (var p in new[]
                 {
                     ForceProfile.From(400, 200, 350, 1.0, 2, double.NaN, 1.5, SweepKind.Arc),
                     ForceProfile.From(400, 200, 350, 1.0, 2, 90, double.NaN, SweepKind.Arc),
                     ForceProfile.From(400, 200, 350, 1.0, 2, 90, double.PositiveInfinity, SweepKind.Disc),
                 })
        {
            Assert.True(p.IsDegenerate);
            Assert.True(double.IsFinite(p.EdgeSpeed));
            Assert.True(double.IsFinite(p.FrontWidthK));
        }
    }

    /// <summary>The control: ordinary shipped numbers are never flagged. An alarm that fires on
    /// healthy content is an alarm the team learns to ignore.</summary>
    [Fact]
    public void NoShippedAttackIsDegenerate()
    {
        foreach (var s in ShippedAttacks(tier: 1).Concat(ShippedAttacks(tier: 4)))
            Assert.False(s.Force.IsDegenerate, s.Key + " reads as degenerate on shipped numbers");
    }

    // ---- determinism ----------------------------------------------------------------------------

    /// <summary>No clock, no RNG, no process-dependent hash: the same attack derives the same force
    /// in a replay, on another machine, and in a headless dump.</summary>
    [Fact]
    public void DerivationIsPure()
    {
        var a = ForceProfile.From(650, 220, 450, 1.3, 1, 35, 2.8, SweepKind.Arc);
        var b = ForceProfile.From(650, 220, 450, 1.3, 1, 35, 2.8, SweepKind.Arc);
        Assert.Equal(a, b);
    }

    /// <summary>Tuning is data, not consts scattered through the derivation: change a threshold and
    /// the answer moves, with no rebuild of the decision anywhere.</summary>
    [Fact]
    public void ThresholdsComeFromTuningRatherThanLiterals()
    {
        var slowerBands = ForceTuning.Shipped with { FlickMs = 700, SwingMs = 900, HeaveMs = 1200 };
        var p = ForceProfile.From(650, 220, 450, 1.0, 3, 35, 2.8, SweepKind.Arc, slowerBands);
        Assert.Equal(WindupBand.Flick, p.Band);
        Assert.Equal(0, p.GatherCount);
    }
}
