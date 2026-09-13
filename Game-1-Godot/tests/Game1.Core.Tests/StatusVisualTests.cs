using Game1.Core.Progression;
using Game1.Core.Vfx;
using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// The live-state channel. Before it, the visual layer saw only a boolean flag set, which made
/// stack intensification, expiry cues and tick pulses unreachable — not because the grammar could
/// not express them, but because the signal did not exist. These assert the derived view stays true
/// to the simulation without changing it.
/// </summary>
public class StatusVisualTests
{
    private sealed class Dummy : IStatusTarget
    {
        public bool HasSpeed => false;
        public double Speed { get; set; }
        public bool HasMovementSpeed => false;
        public double MovementSpeed { get; set; }
        public bool HasAttackSpeed => false;
        public double AttackSpeed { get; set; }
        public bool HasTakeDamage => false;
        public void TakeDamage(double amount, string damageType, IReadOnlyList<string> tags) { }
        public double CurrentHealth { get; set; } = 100;
        public double MaxHealth => 100;
        public bool HasHeal => false;
        public void Heal(double amount) { }
        public double ShieldAmount { get; set; }
        public double ShieldHealth => ShieldAmount;
        public bool IsFrozen { get; set; }
        public bool IsStunned { get; set; }
        public bool IsRooted { get; set; }
        public bool IsPhased { get; set; }
        public bool IgnoreCollisions { get; set; }
        public bool IsInvisible { get; set; }
        public double EmpowerDamageMultiplier { get; set; } = 1;
        public double FortifyDamageReduction { get; set; }
        public double DamageMultiplier { get; set; } = 1;
        public double DamageTakenMultiplier { get; set; } = 1;
        public ISet<string> VisualEffects { get; } = new HashSet<string>();
    }

    private sealed class Fake : StatusEffect
    {
        public override void OnApply(IStatusTarget t) { }
        public override void OnRemove(IStatusTarget t) { }
        protected override void ApplyPeriodicEffect(double dt, IStatusTarget t) { }
    }

    private static Fake Make(string id, int stacks = 1, int maxStacks = 3,
                             double duration = 10, double remaining = 10) =>
        new() { StatusId = id, Name = id, MaxStacks = maxStacks, Stacks = stacks,
                Duration = duration, DurationRemaining = remaining };

    [Fact]
    public void SnapshotExposesStacksAndRemainingThatTheBooleanSetCouldNot()
    {
        var snap = StatusVisualSnapshot.From(new[] { Make("poison", stacks: 3, maxStacks: 5, duration: 8, remaining: 2) });
        Assert.True(snap.TryGet("poison", out var s));
        Assert.Equal(3, s.Stacks);
        Assert.Equal(0.6, s.StackFraction, 6);
        Assert.Equal(0.25, s.Remaining01, 6);
    }

    [Fact]
    public void RemainingDrivesUrgencyAndFlagsTheExpiryWindow()
    {
        // Expiry cues (freeze cracking, a shield about to shatter) need a window, not a flag.
        Assert.False(StatusVisualSnapshot.From(new[] { Make("freeze", duration: 10, remaining: 5) })
            .ByTag["freeze"].Expiring);
        Assert.True(StatusVisualSnapshot.From(new[] { Make("freeze", duration: 10, remaining: 1) })
            .ByTag["freeze"].Expiring);
    }

    [Fact]
    public void UntimedStatusesReadAsFullRatherThanExpired()
    {
        var s = StatusVisualSnapshot.From(new[] { Make("shield", duration: 0, remaining: 0) }).ByTag["shield"];
        Assert.Equal(1.0, s.Remaining01, 6);
        Assert.False(s.Expiring);
    }

    [Fact]
    public void DuplicateStatusesCollapseToTheLongestSoTheAuraDoesNotFlicker()
    {
        // Applying 'chill' over 'slow' creates a second slow (the documented alias quirk). The visual
        // must pick one deterministically rather than alternating between them frame to frame.
        var snap = StatusVisualSnapshot.From(new[]
        {
            Make("slow", duration: 10, remaining: 2),
            Make("slow", duration: 10, remaining: 7),
        });
        Assert.Equal(1, snap.Count);
        Assert.Equal(7, snap.ByTag["slow"].Remaining, 6);
    }

    [Fact]
    public void StackFractionNormalisesAgainstEachStatusOwnCeiling()
    {
        // A caller should not need to know that poison caps at 3 and bleed at 5 to render "full".
        var a = StatusVisualSnapshot.From(new[] { Make("poison", stacks: 3, maxStacks: 3) }).ByTag["poison"];
        var b = StatusVisualSnapshot.From(new[] { Make("bleed", stacks: 5, maxStacks: 5) }).ByTag["bleed"];
        Assert.Equal(1.0, a.StackFraction, 6);
        Assert.Equal(1.0, b.StackFraction, 6);
    }

    [Fact]
    public void SnapshotIsDerivedFromLiveEffectsAndTracksThem()
    {
        // Rebuilt, never accumulated — a mirrored set is what drifts out of sync with the sim.
        var target = new Dummy();
        var mgr = new StatusEffectManager(target);
        mgr.ActiveEffects.Add(Make("burn", duration: 4, remaining: 4));

        Assert.True(StatusVisualSnapshot.From(mgr.ActiveEffects).Has("burn"));
        mgr.ActiveEffects.Clear();
        Assert.False(StatusVisualSnapshot.From(mgr.ActiveEffects).Has("burn"));
    }

    [Fact]
    public void EmptyAndNullInputsAreSafe()
    {
        Assert.Equal(0, StatusVisualSnapshot.From(null).Count);
        Assert.Equal(0, StatusVisualSnapshot.From(Array.Empty<StatusEffect>()).Count);
    }

    [Fact]
    public void EveryStatusTagCanBeLookedUpCaseInsensitively()
    {
        var snap = StatusVisualSnapshot.From(new[] { Make("Burn") });
        Assert.True(snap.Has("burn"));
        Assert.True(snap.Has("BURN"));
    }
}
