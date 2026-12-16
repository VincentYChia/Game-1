using Game1.Core.Combat;
using Game1.Core.Combat.Sweep;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// The swept melee path AS COMPOSED, not as designed.
///
/// Every part of this already had its own passing test — the compiler, the contact solver, the timing
/// re-split, the state machine. That is exactly the condition under which a system still does the
/// wrong thing, because the bug lives in the wiring between correct parts. Twice this session the
/// lesson has been the same one: assert the property the feature is NAMED after, against the path the
/// runtime actually walks.
///
/// So this replays CombatWorld's own sequence against SHIPPED content — the real generated unarmed
/// attack, the real state machine, the real hurtbox list — and asks the three questions a player
/// would ask. Does my swing connect? Does it connect WHEN it used to? And does it now miss the things
/// it ought to miss?
/// </summary>
public class SweptCombatIntegrationTests
{
    private const double Tick = 1000.0 / 60.0;
    private readonly ITestOutputHelper _out;

    public SweptCombatIntegrationTests(ITestOutputHelper output) => _out = output;

    private sealed class Swing
    {
        public double FirstContactMs = -1;
        public int Contacts;
        public double ContactX, ContactY, ContactU;
    }

    /// <summary>
    /// CombatWorld's melee sequence, with the engine parts removed and nothing else changed:
    /// compile the footprint, re-split the windup, run the state machine, spawn the carrier on the
    /// active-phase event, step it every physics tick, collect what it touched.
    /// </summary>
    /// <param name="ease">The ease the carrier compiles with. Linear by default, which is what every
    /// existing call measured; EveryShippedSwingLandsWhenAnnounced passes the ease StartMeleeSwing
    /// really compiles each item with (PlayerStrikes.SwingEase), because the ease moves first contact.</param>
    private static Swing RunSwing(AttackDefinition attack, HitboxSystem boxes,
                                  double px, double py, double facingDeg,
                                  double engageDistance, double targetRadius,
                                  Action<double>? moveTargets = null,
                                  SweepEase ease = SweepEase.Linear)
    {
        var spec = SweepCompiler.FromAttack(attack, "player", px, py, 0, facingDeg, ease);
        spec.HeightGate = 2.0;
        var swing = SweepCompiler.ResplitForSweep(attack, spec, engageDistance, targetRadius);

        var asm = new AttackStateMachine("player");
        Assert.True(asm.StartAttack(swing, new Dictionary<string, object?>()));

        var sweeps = new SweepSystem();
        var result = new Swing();
        var elapsed = 0.0;

        for (var i = 0; i < 600; i++)
        {
            elapsed += Tick;
            moveTargets?.Invoke(elapsed);

            foreach (var ev in asm.Update(Tick))
                if (ev.Data.TryGetValue("phase", out var ph) && ph is "active")
                    sweeps.Spawn(spec);

            foreach (var c in sweeps.Step(Tick, boxes.Hurtboxes))
            {
                if (result.FirstContactMs < 0)
                {
                    result.FirstContactMs = elapsed;
                    result.ContactX = c.HitPoint.X;
                    result.ContactY = c.HitPoint.Y;
                    result.ContactU = c.ContactParam;
                }
                result.Contacts++;
            }

            if (asm.Phase == AttackPhase.Idle && sweeps.Active.Count == 0 && elapsed > 100) break;
        }
        return result;
    }

    private static (AttackDefinition Atk, HitboxSystem Boxes) Setup(double enemyX, double enemyY,
                                                                    string cls = WeaponClass.Unarmed)
    {
        // The strike the game swings for this class. PlayerStrikes.ForClass is the one place a player
        // strike's definition comes from; for bare hands it is the very object the old boot bind held
        // (same loader cache key), so the facts below measure what they always measured.
        var attack = PlayerStrikes.ForClass(cls, new CombatDataLoader()).Attack;
        var boxes = new HitboxSystem();
        boxes.RegisterHurtbox("player", 0.4);
        boxes.UpdateHurtboxPosition("player", 0, 0, 0);
        boxes.RegisterHurtbox("enemy", 0.4);
        boxes.UpdateHurtboxPosition("enemy", enemyX, enemyY, 0);
        return (attack, boxes);
    }

    [Fact]
    public void ASwingAtAnEnemyInFrontOfMeConnectsExactlyOnce()
    {
        var (unarmed, boxes) = Setup(1.5, 0);
        var s = RunSwing(unarmed, boxes, 0, 0, 0, engageDistance: 1.5, targetRadius: 0.4);

        _out.WriteLine($"windup={unarmed.WindupMs:F0} active={unarmed.ActiveMs:F0} " +
                       $"-> contact at {s.FirstContactMs:F0}ms u={s.ContactU:F3} " +
                       $"point=({s.ContactX:F2},{s.ContactY:F2}) contacts={s.Contacts}");

        Assert.True(s.FirstContactMs > 0, "the swing never connected with an enemy standing in front of it");
        Assert.Equal(1, s.Contacts);   // once per sweep, not once per tick of overlap
    }

    /// <summary>
    /// WHAT THIS CERTIFIES, AND WHAT IT DOES NOT. At the LINEAR ease, for every arc class's geometry,
    /// the re-split (SweepTiming.ResplitWindupMs) and the kernel agree: a swing at a target 1.5 tiles
    /// away lands at the class's shipped windup, within one tick. On the static path the hit resolved
    /// on the first active tick, i.e. at windupMs, so this is time-to-contact invariance.
    ///
    /// It is NOT the shipped-item balance guarantee. The player's swing compiles with its tags' ease,
    /// and only bare hands and iron_warhammer swing Linear; every other ease moves first contact inside
    /// the active window (spec fact 47). The guarantee for what players actually swing is
    /// EveryShippedSwingLandsWhenAnnounced below.
    /// </summary>
    [Theory]
    [MemberData(nameof(PlayerStrikeTests.ArcClasses), MemberType = typeof(PlayerStrikeTests))]
    public void TheSwingStillLandsWhenItUsedTo(string cls)
    {
        var (attack, boxes) = Setup(1.5, 0, cls);
        var s = RunSwing(attack, boxes, 0, 0, 0, engageDistance: 1.5, targetRadius: 0.4);

        var drift = s.FirstContactMs - attack.WindupMs;
        _out.WriteLine($"{cls}: static landed at {attack.WindupMs:F0}ms, swept at {s.FirstContactMs:F1}ms " +
                       $"(drift {drift:+0.0;-0.0}ms)");

        // One physics tick of slack, because contact is detected on a tick boundary.
        Assert.True(s.FirstContactMs > 0, $"{cls}: the swing never connected");
        Assert.True(Math.Abs(drift) <= Tick + 1e-6,
            $"{cls}: time-to-contact moved by {drift:F1}ms - the re-split is not holding");
    }

    /// <summary>
    /// THE SHIPPED-ITEM GUARANTEE (spec D32, section 2.2). Each item is built exactly as StartMeleeSwing
    /// builds it - PlayerStrikes.Resolve, compiled with PlayerStrikes.SwingEase(PlayerStrikes.DamageTags(item)),
    /// re-split at 1.5 tiles against hurtbox 0.4 - and must first touch the target within one tick of the
    /// spec's announced "after" figure: the re-split windup plus active x Shape^-1(u) at the item's own
    /// ease. Eased items land off their shipped windup by the announced amount; that drift is announced,
    /// not corrected (owner decision O17).
    ///
    /// Mutation that turns it red: making SwingEase return Linear moves frostbite_hammer from 689.8 to
    /// 600.0 ms - exactly the path TheSwingStillLandsWhenItUsedTo, compiled at Linear, cannot see.
    /// </summary>
    [Theory]
    [InlineData("iron_shortsword", 289.5)]
    [InlineData("steel_longsword", 289.5)]
    [InlineData("blood_reaver", 319.2)]
    [InlineData("inferno_blade", 468.1)]
    [InlineData("copper_dagger", 160.0)]
    [InlineData("mithril_dagger", 160.0)]
    [InlineData("steel_battleaxe", 380.6)]
    [InlineData("iron_warhammer", 600.0)]
    [InlineData("frostbite_hammer", 689.8)]
    [InlineData("copper_spear", 360.0)]
    [InlineData("void_piercer", 360.0)]
    [InlineData("fire_crystal_staff", 400.0)]
    [InlineData("lightning_chain_whip", 195.7)]
    [InlineData("steel_sickle", 195.7)]
    [InlineData("bamboo_fishing_rod", 200.0)]
    [InlineData("", 200.0)]   // bare hands
    public void EveryShippedSwingLandsWhenAnnounced(string itemId, double announcedMs)
    {
        var item = itemId.Length == 0 ? null : GameEquipment.Item(itemId);
        var strike = PlayerStrikes.Resolve(item, new CombatDataLoader());
        Assert.Null(strike.Projectile);   // these sixteen are the arc swings; the bows fire arrows
        var ease = PlayerStrikes.SwingEase(PlayerStrikes.DamageTags(item), GameEquipment.Rows.Value);

        var boxes = new HitboxSystem();
        boxes.RegisterHurtbox("player", 0.4);
        boxes.UpdateHurtboxPosition("player", 0, 0, 0);
        boxes.RegisterHurtbox("enemy", 0.4);
        boxes.UpdateHurtboxPosition("enemy", 1.5, 0, 0);
        var s = RunSwing(strike.Attack, boxes, 0, 0, 0, engageDistance: 1.5, targetRadius: 0.4, ease: ease);

        var label = itemId.Length == 0 ? "(bare hands)" : itemId;
        _out.WriteLine($"{label,-22} {strike.Class,-9} ease {ease,-6} first contact {s.FirstContactMs:F1}ms " +
                       $"(announced {announcedMs:F1}, shipped windup {strike.Attack.WindupMs:F0})");
        Assert.True(s.FirstContactMs > 0, $"{label}: the swing never connected");
        Assert.True(Math.Abs(s.FirstContactMs - announcedMs) <= Tick + 1e-6,
            $"{label}: first contact at {s.FirstContactMs:F1}ms, announced {announcedMs:F1}ms");
    }

    [Fact]
    public void TheContactPointIsOnTheEnemysEdgeNotItsCentre()
    {
        // "The hitbox is along the visual distance": the blade should register where it MET the body,
        // which is the near edge, not the middle. Downstream this is what knockback direction, spark
        // placement and block facing all read.
        var (unarmed, boxes) = Setup(1.5, 0);
        var s = RunSwing(unarmed, boxes, 0, 0, 0, engageDistance: 1.5, targetRadius: 0.4);

        var d = Math.Sqrt(s.ContactX * s.ContactX + s.ContactY * s.ContactY);
        _out.WriteLine($"contact {d:F2} tiles from the attacker (enemy centre at 1.50, radius 0.40)");
        Assert.InRange(d, 0.9, 1.6);
    }

    [Fact]
    public void AnEnemyThatStepsOutOfTheSwingIsMissed()
    {
        // THE FEATURE. On the static path this enemy is hit: the footprint appears at the active
        // frame and tests wherever the enemy is at that instant. Swept, the blade has to physically
        // reach it, so leaving beats it.
        var (unarmed, boxes) = Setup(1.5, 0);
        var hit = RunSwing(unarmed, boxes, 0, 0, 0, 1.5, 0.4,
            moveTargets: ms =>
            {
                // Walk out sideways, well clear before the blade arrives.
                if (ms > unarmed.WindupMs * 0.4)
                    boxes.UpdateHurtboxPosition("enemy", 1.5, 4.0, 0);
            });

        _out.WriteLine($"stepped aside -> contacts={hit.Contacts}");
        Assert.Equal(0, hit.Contacts);
    }

    [Fact]
    public void AnEnemyBehindMeIsNotHitByASwingAimedForward()
    {
        // The annulus bug, asserted through the composed path rather than the solver alone, because
        // that is how it would be felt: standing with your back to something and killing it.
        var (unarmed, boxes) = Setup(-1.4, 0);
        var s = RunSwing(unarmed, boxes, 0, 0, facingDeg: 0, engageDistance: 1.4, targetRadius: 0.4);
        Assert.Equal(0, s.Contacts);
    }

    /// <summary>
    /// An air click is never gated (spec fact 5), so the carrier itself must be the bound: a swing at
    /// air, engaged at the class's own reach as StartMeleeSwing engages it, touches an enemy dead ahead
    /// just inside OuterReach + its hurtbox and never one just outside. Per class, so a longer weapon's
    /// reach is both delivered and bounded.
    /// </summary>
    [Theory]
    [MemberData(nameof(PlayerStrikeTests.ArcClasses), MemberType = typeof(PlayerStrikeTests))]
    public void SwingingAtAirDoesNotReachAnEnemyBeyondTheWeaponsRange(string cls)
    {
        var strike = PlayerStrikes.ForClass(cls, new CombatDataLoader());
        var edge = strike.OuterReach + 0.4;

        var (attack, outside) = Setup(edge + 0.05, 0, cls);
        var far = RunSwing(attack, outside, 0, 0, 0, engageDistance: strike.Reach, targetRadius: 0.4);
        Assert.True(far.Contacts == 0, $"{cls}: reached an enemy at {edge + 0.05:F2} tiles, beyond {edge:F2}");

        var (_, inside) = Setup(edge - 0.05, 0, cls);
        var near = RunSwing(attack, inside, 0, 0, 0, engageDistance: strike.Reach, targetRadius: 0.4);
        Assert.True(near.Contacts == 1,
            $"{cls}: {near.Contacts} contacts with an enemy at {edge - 0.05:F2} tiles, inside {edge:F2}");
    }

    /// <summary>
    /// The loader caches ONE AttackDefinition per weapon type and hands out the same reference every
    /// swing. Re-splitting it in place would compound: each swing shorter than the last, from a line
    /// that reads like ordinary bookkeeping.
    ///
    /// Probed at 2.0 tiles with a 0.05 target, where every class's centre parameter is 0.38-0.48. At
    /// 1.5 tiles with 0.4 the dagger, staff and spear sit at u = 0, the re-split shortens nothing, and
    /// the copy check could not fail for them.
    /// </summary>
    [Theory]
    [MemberData(nameof(PlayerStrikeTests.ArcClasses), MemberType = typeof(PlayerStrikeTests))]
    public void TheSharedAttackDefinitionIsNeverMutated(string cls)
    {
        var loader = new CombatDataLoader();
        var attack = PlayerStrikes.ForClass(cls, loader).Attack;
        var original = attack.WindupMs;

        var spec = SweepCompiler.FromAttack(attack, "player", 0, 0, 0, 0);
        for (var i = 0; i < 25; i++)
        {
            var swing = SweepCompiler.ResplitForSweep(attack, spec, 2.0, 0.05);
            Assert.True(swing.WindupMs < original, $"{cls}: the re-split did not shorten the windup");
            Assert.Equal(original, attack.WindupMs, 9);    // ...on a copy
        }

        // ...and the loader's cached instance is still pristine for the next caller.
        Assert.Equal(original,
            loader.GetWeaponAttack(cls, 0, CombatGen.WeaponReach(cls), 1.0, null).WindupMs, 9);
    }

    [Fact]
    public void AnEnemyAttackKeepsItsReachWhenRecompiled()
    {
        // The enemy path replaces an instant `distance <= AttackRadius + 0.6` check. Reach must not
        // move: what changes is whether it still connects when you have left, never how far it can
        // touch in the first place.
        const double attackRadius = 1.0;
        const double reach = attackRadius + 0.6;

        foreach (var shape in new[] { "arc", "circle" })
        {
            var spec = SweepCompiler.FromFootprint(shape, reach, 80.0, 1, 0.5, reach, 0, 0,
                                                   240.0, "enemy", 0, 0, 0, facingDeg: 0);
            var sys = new SweepSystem();
            sys.Spawn(spec.Clone());

            // Dead ahead, just inside the old check's boundary.
            var target = new[] { new Hurtbox("player", 0.4) { WorldX = reach + 0.35, WorldY = 0 } };
            var hits = 0;
            for (var i = 0; i < 200 && sys.Active.Count > 0; i++) hits += sys.Step(Tick, target).Count;
            Assert.True(hits > 0, $"{shape}: an enemy stopped reaching a player inside its own range");

            // ...and clearly outside it is still outside it.
            var far = new[] { new Hurtbox("player", 0.4) { WorldX = reach + 1.5, WorldY = 0 } };
            var sys2 = new SweepSystem();
            sys2.Spawn(spec.Clone());
            var farHits = 0;
            for (var i = 0; i < 200 && sys2.Active.Count > 0; i++) farHits += sys2.Step(Tick, far).Count;
            Assert.Equal(0, farHits);
        }
    }

    [Fact]
    public void ASkillsExpandingRingReachesNearTargetsBeforeFarOnes()
    {
        // The AoE claim: the ring the player watches expand IS the test, so order of arrival is
        // geometric. A single frame's worth of "everything inside the radius takes damage" cannot
        // produce this ordering at all.
        var ring = SweepCompiler.FromFootprint("circle", 5.0, 360, 1, 0.5, 5.0, 0, 0,
                                               340.0, "player", 0, 0, 0, 0);
        var sys = new SweepSystem();
        sys.Spawn(ring);
        var targets = new[]
        {
            new Hurtbox("far", 0.4) { WorldX = 4.2, WorldY = 0 },
            new Hurtbox("near", 0.4) { WorldX = 1.1, WorldY = 0 },
            new Hurtbox("mid", 0.4) { WorldX = 2.6, WorldY = 0 },
        };

        var order = new List<string>();
        for (var i = 0; i < 200 && sys.Active.Count > 0; i++)
            foreach (var c in sys.Step(Tick, targets)) order.Add(c.TargetId);

        _out.WriteLine("arrival order: " + string.Join(" -> ", order));
        Assert.Equal(new[] { "near", "mid", "far" }, order);
    }
}
