using Game1.Core.Combat;
using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// CR4 (plan delta section 4, row CR4): "Feed BodyPoseSolver's per-joint JointGlobals into the combat
/// hitbox/sweep system, so a hitbox samples the attacker's real bone position every tick instead of
/// only its root position/facing." Before this row, <see cref="ActiveHitbox"/> was given a single
/// <see cref="HitboxDefinition.ComputeWorldPosition"/> at spawn and froze there for its whole active
/// window — this is the "pre-fix root-only sampling" the row's own done-when names.
///
/// This proves the mechanism (<see cref="HitboxSystem.Poses"/> + <see cref="ActiveHitbox.TrackOwner"/>)
/// in isolation, with a synthetic provider standing in for CombatWorld's real one (which reads
/// BodyPoseSolver.JointGlobals via PersonBody/CreatureBody.SocketWorld — see
/// CombatWorld.TryGetAttackerBoneWorld). HitboxSystem itself is engine-free by design (Game1.Core never
/// references Godot), so the resampling logic is fully provable without a live body or Godot at all.
/// </summary>
public class HitboxBonePoseTests
{
    /// <summary>
    /// A synthetic "weapon hand" tracing a quarter-circle of radius 2 around a FIXED root at the
    /// origin, from (2,0) to (0,2) as T advances 0..1. The root itself never moves, so this path is
    /// not reachable by re-reading a live ROOT position (as the swept path's Poses did before CR4) —
    /// only a genuine bone transform, resampled every tick, can reproduce it. This is exactly the
    /// "moving/rotating bone" the row's done-when asks a test to prove tracking against.
    /// </summary>
    private sealed class SweepingBone
    {
        public double T;
        public bool Called;

        public bool Provide(string ownerId, out double x, out double y)
        {
            Called = true;
            if (ownerId != "attacker") { x = 0; y = 0; return false; }
            var theta = T * Math.PI / 2.0;
            x = 2.0 * Math.Cos(theta);
            y = 2.0 * Math.Sin(theta);
            return true;
        }
    }

    [Fact]
    public void TrackOwnerHitboxFollowsALiveBoneAcrossTicks()
    {
        var sys = new HitboxSystem();
        var target = sys.RegisterHurtbox("target", 0.4);
        target.WorldX = 0.0;
        target.WorldY = 2.0;   // where the bone ARRIVES at the end of its sweep — nowhere near spawn

        var bone = new SweepingBone();
        sys.Poses = bone.Provide;

        // Spawned at the bone's START point (2,0) — the far end from the target, exactly what
        // ComputeWorldPosition would have given a real attack at the windup's release instant.
        var live = sys.SpawnHitbox(new HitboxDefinition { Shape = "circle", Radius = 0.3 },
                                   (2.0, 0.0), facingAngle: 37.0, ownerId: "attacker",
                                   durationMs: 500.0, damageContext: new(), trackOwner: true);

        // Tick 0: the bone has not moved from the spawn point yet — no hit, same as the pre-fix path
        // would read at this instant.
        bone.T = 0.0;
        Assert.Empty(sys.Update(100.0));
        Assert.Equal(2.0, live.WorldX, 1e-9);
        Assert.Equal(0.0, live.WorldY, 1e-9);

        // Mid-sweep: the hitbox has moved OFF its spawn position. A hitbox frozen at spawn (the
        // pre-CR4 behaviour) would still read (2,0) here and would never reach the target at all.
        bone.T = 0.5;
        Assert.Empty(sys.Update(100.0));
        Assert.True(live.WorldX < 2.0 && live.WorldY > 0.5,
            $"the hitbox did not move off its spawn position: ({live.WorldX},{live.WorldY})");

        // The bone reaches the target — this is the contact a root/frozen sample could never produce,
        // since neither the root nor the spawn point ever sits at (0,2).
        bone.T = 1.0;
        var hits = sys.Update(100.0);
        Assert.Single(hits);
        Assert.Equal("attacker", hits[0].AttackerId);
        Assert.Equal("target", hits[0].TargetId);
        Assert.Equal(0.0, live.WorldX, 1e-6);
        Assert.Equal(2.0, live.WorldY, 1e-6);

        // FacingAngle is NEVER touched by the live resample — CR4 changes WHERE a hitbox samples
        // from, never whether its orientation can be re-aimed mid-attack (the same rule the swept
        // path's HoldFacing/AttackAnimAngle already follow for the player and enemies).
        Assert.Equal(37.0, live.FacingAngle);
        Assert.True(bone.Called, "the provider was never consulted");
    }

    [Fact]
    public void AHitboxWithoutTrackOwnerIgnoresPosesEvenWhenWired()
    {
        // The pre-fix behaviour, preserved on purpose: an AoE-on-impact explosion
        // (ProjectileSystem.Update's own SpawnHitbox call) must stay anchored exactly where it
        // spawned, never follow its owner, even though THIS HitboxSystem instance has a live Poses
        // provider wired for the melee path (CombatWorld wires one global Poses delegate per
        // instance). trackOwner defaults to false, so every pre-CR4 call site — this one included —
        // is unaffected by Poses being set at all.
        var sys = new HitboxSystem();
        sys.RegisterHurtbox("target", 0.4);

        var bone = new SweepingBone();
        sys.Poses = bone.Provide;

        var anchored = sys.SpawnHitbox(new HitboxDefinition { Shape = "circle", Radius = 0.3 },
                                       (0.0, 2.0), facingAngle: 0.0, ownerId: "attacker",
                                       durationMs: 500.0, damageContext: new());
        // trackOwner left at its default (false).

        bone.T = 1.0;   // the bone is now AT (0,2) — the explosion's own spawn point, were it to track
        sys.Update(100.0);
        Assert.Equal(0.0, anchored.WorldX, 1e-9);
        Assert.Equal(2.0, anchored.WorldY, 1e-9);   // unchanged: its own spawn point, not re-sampled
        Assert.False(anchored.TrackOwner);
    }

    [Fact]
    public void AnOwnerThePoseProviderCannotResolveLeavesTheHitboxWhereItWas()
    {
        // "owner gone" (dead/despawned mid-swing): Poses returns false, so the hitbox keeps whatever
        // position it last had — it still expires normally on its own timer, it just stops tracking.
        var sys = new HitboxSystem();
        sys.Poses = (string _, out double x, out double y) => { x = 0; y = 0; return false; };

        var live = sys.SpawnHitbox(new HitboxDefinition { Shape = "circle", Radius = 0.3 },
                                   (5.0, 5.0), facingAngle: 0.0, ownerId: "attacker",
                                   durationMs: 500.0, damageContext: new(), trackOwner: true);

        sys.Update(100.0);
        Assert.Equal(5.0, live.WorldX, 1e-9);
        Assert.Equal(5.0, live.WorldY, 1e-9);
    }
}
