using Game1.Core.Vfx;
using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// The animation engine's contract. ~330 of the 408 cataloged visual needs use at least one of
/// phases, repeat, or hold, so these properties are load-bearing for the whole visual programme:
/// phases advance in order, they CROSS-FADE rather than cut, held effects cannot leak, and the
/// envelope is identical at any tick rate.
/// </summary>
public class SequencerTests
{
    private const double Tick = 1000.0 / 60.0;

    private static SequenceSpec Strike() => SequenceSpec.Strike(120, 160, 200);

    private static List<PhaseKind> PhaseOrder(Sequence s, double dt = Tick)
    {
        var seen = new List<PhaseKind>();
        for (var i = 0; i < 2000 && !s.Finished; i++)
        {
            foreach (var a in s.Active)
                if (a.Weight > 0.5 && (seen.Count == 0 || seen[^1] != a.Kind))
                    seen.Add(a.Kind);
            s.Advance(dt);
        }
        return seen;
    }

    [Fact]
    public void PhasesRunInOrder()
    {
        var order = PhaseOrder(new Sequence(Strike()));
        Assert.Equal(new[] { PhaseKind.Telegraph, PhaseKind.Contact, PhaseKind.Decay }, order);
    }

    [Fact]
    public void PhasesCrossFadeRatherThanCut()
    {
        // A cut is how a modular effect betrays that it is modular, right when the player is looking.
        // Inside the fade window two phases must be active and their weights must sum to 1.
        var s = new Sequence(Strike());
        var sawBlend = false;
        for (var i = 0; i < 2000 && !s.Finished; i++)
        {
            if (s.Active.Count == 2)
            {
                sawBlend = true;
                var sum = s.Active[0].Weight + s.Active[1].Weight;
                Assert.Equal(1.0, sum, 6);
                Assert.NotEqual(s.Active[0].Kind, s.Active[1].Kind);
            }
            s.Advance(Tick);
        }
        Assert.True(sawBlend, "a cross-fade window must actually occur");
    }

    [Fact]
    public void NoBlankFrameBetweenPhases()
    {
        // A gap mid-sequence is the visible seam. The tail is allowed to fade to zero — that is the
        // fade-out, asserted separately.
        var s = new Sequence(Strike());
        var tailStart = s.Spec.TotalPhaseMs - s.Spec.CrossFadeMs;
        for (var i = 0; i < 2000 && !s.Finished; i++)
        {
            if (s.ElapsedMs < tailStart)
            {
                var total = 0.0;
                foreach (var a in s.Active) total += a.Weight;
                Assert.True(total > 0.99, $"weight dropped to {total:F3} at t={s.ElapsedMs:F1}ms");
            }
            s.Advance(Tick);
        }
    }

    [Fact]
    public void TheSequenceEndsOnAFadeOutNotAHardCut()
    {
        // Every sequence used to end at FULL weight and vanish — the exact cut CrossFadeMs exists to
        // prevent, and it applied to the hold-loop seam and the TTL kill too.
        var s = new Sequence(Strike());
        var lowest = 1.0;
        var sawDecline = false;
        while (!s.Finished)
        {
            var total = 0.0;
            foreach (var a in s.Active) total += a.Weight;
            if (total < lowest - 1e-6) sawDecline = true;
            if (total > 0) lowest = Math.Min(lowest, total);
            s.Advance(Tick);
        }
        Assert.True(sawDecline, "the final phase must fade out rather than cut at full weight");
        Assert.True(lowest < 0.75, $"the tail should approach zero; lowest observed was {lowest:F3}");
    }

    [Fact]
    public void GameplayBoundariesAreNeverSteppedOverEvenOnALongFrame()
    {
        // A 250ms frame spike must still report every phase it passed. The earlier consumer watched a
        // sampled weight threshold, which a long frame jumps straight over — so it never fired.
        foreach (var dt in new[] { Tick, 100.0, 250.0, 900.0 })
        {
            var s = new Sequence(Strike());
            var seen = new List<PhaseKind>();
            for (var i = 0; i < 500 && !s.Finished; i++)
            {
                s.Advance(dt);
                seen.AddRange(s.CrossedThisStep);
            }
            Assert.Contains(PhaseKind.Contact, seen);
            Assert.Contains(PhaseKind.Decay, seen);
        }
    }

    [Fact]
    public void ZeroDurationPhaseStillReportsItsBoundary()
    {
        // Runtime-generated specs hitting 0ms are normal, not an edge case. A zero-length phase must
        // not render, but its crossing must still fire or a gameplay callback silently vanishes.
        var spec = new SequenceSpec
        {
            Phases =
            {
                new PhaseSpec(PhaseKind.Telegraph, 100),
                new PhaseSpec(PhaseKind.Contact, 0),
                new PhaseSpec(PhaseKind.Decay, 100),
            },
            CrossFadeMs = 0,
        };
        var s = new Sequence(spec);
        var seen = new List<PhaseKind>();
        for (var i = 0; i < 200 && !s.Finished; i++) { s.Advance(Tick); seen.AddRange(s.CrossedThisStep); }
        Assert.Contains(PhaseKind.Contact, seen);
    }

    [Fact]
    public void RepeatGapIsDeadTimeNotAHeldFinalPhase()
    {
        // A heartbeat must actually stop between beats; the gap used to pin the last phase at full
        // weight, rendering a continuous hold.
        var spec = Strike();
        spec.Hold = HoldMode.Repeat;
        spec.RepeatCount = 2;
        spec.RepeatGapMs = 400;
        var s = new Sequence(spec);
        var sawSilence = false;
        for (var i = 0; i < 2000 && !s.Finished; i++)
        {
            if (s.ElapsedMs > s.Spec.TotalPhaseMs && s.Active.Count == 0) sawSilence = true;
            s.Advance(Tick);
        }
        Assert.True(sawSilence, "the gap between passes must render nothing");
    }

    [Fact]
    public void CrossFadeCannotExceedThePhasesItBridges()
    {
        // A fade wider than a phase suppressed that phase below dominance for its entire life, so it
        // never read as itself — while every previous test still passed.
        var spec = new SequenceSpec
        {
            Phases = { new PhaseSpec(PhaseKind.Telegraph, 40), new PhaseSpec(PhaseKind.Contact, 40) },
            CrossFadeMs = 500,
        };
        var s = new Sequence(spec);
        var telegraphPeak = 0.0;
        for (var i = 0; i < 500 && !s.Finished; i++)
        {
            telegraphPeak = Math.Max(telegraphPeak, s.WeightOf(PhaseKind.Telegraph));
            s.Advance(4.0);
        }
        Assert.True(telegraphPeak > 0.5, $"a short phase must still become dominant; peaked at {telegraphPeak:F2}");
    }

    [Fact]
    public void ReleasePlaysTheDecayRatherThanTheRestOfTheCycle()
    {
        // Releasing during the telegraph used to run the whole contact phase first, so an aura kept
        // playing long after its status was gone.
        var spec = Strike();
        spec.Hold = HoldMode.WhileHeld;
        var s = new Sequence(spec);
        s.Advance(Tick);
        s.Release();

        var seen = new List<PhaseKind>();
        for (var i = 0; i < 500 && !s.Finished; i++)
        {
            foreach (var a in s.Active) if (a.Weight > 0.5) seen.Add(a.Kind);
            s.Advance(Tick);
        }
        Assert.DoesNotContain(PhaseKind.Contact, seen);
        Assert.True(s.Finished);
    }

    [Fact]
    public void NonFiniteDeltaCannotDefeatTheTtl()
    {
        // One NaN used to poison ElapsedMs permanently, stranding an invisible never-freed effect.
        var spec = Strike();
        spec.Hold = HoldMode.WhileHeld;
        spec.HardTtlMs = 1_000;
        var s = new Sequence(spec);
        s.Advance(double.NaN);
        s.Advance(double.PositiveInfinity);
        s.Advance(-50);
        for (var i = 0; i < 10_000 && !s.Finished; i++) s.Advance(Tick);
        Assert.True(s.Finished);
        Assert.True(s.TotalElapsedMs >= 1_000 && s.TotalElapsedMs < 1_100);
    }

    [Fact]
    public void RepeatEnvelopesCatchUpAcrossLongFrames()
    {
        // Consuming one cycle per Advance made repeats fall behind on a slow machine instead of
        // catching up, so the same spec ran at different speeds at different frame rates.
        static SequenceSpec Mk()
        {
            var sp = Strike();
            sp.Hold = HoldMode.Repeat;
            sp.RepeatCount = 4;
            return sp;
        }
        var fine = new Sequence(Mk());
        var coarse = new Sequence(Mk());
        var tFine = 0.0;
        var tCoarse = 0.0;
        for (var i = 0; i < 20_000 && !fine.Finished; i++) { fine.Advance(4.0); tFine += 4.0; }
        for (var i = 0; i < 20_000 && !coarse.Finished; i++) { coarse.Advance(200.0); tCoarse += 200.0; }
        Assert.True(Math.Abs(tFine - tCoarse) <= 220.0,
            $"repeat duration drifted with frame rate: {tFine:F0}ms vs {tCoarse:F0}ms");
    }

    [Fact]
    public void EnvelopeDurationIsIndependentOfTickRate()
    {
        // Same effect, different frame rates: it must last the same wall time, or effects run fast on
        // a good machine — the classic frame-coupled animation bug.
        var durations = new List<double>();
        foreach (var dt in new[] { 4.0, 8.0, Tick, 33.0 })
        {
            var s = new Sequence(Strike());
            var elapsed = 0.0;
            for (var i = 0; i < 5000 && !s.Finished; i++) { s.Advance(dt); elapsed += dt; }
            durations.Add(elapsed);
        }
        Assert.True(durations.Max() - durations.Min() <= 34.0,
            $"duration varied with tick rate: {string.Join(", ", durations.Select(d => d.ToString("F0")))}");
    }

    // ---- repetition ------------------------------------------------------------------------------

    [Fact]
    public void RepeatRunsTheRequestedNumberOfPassesThenFinishes()
    {
        var spec = Strike();
        spec.Hold = HoldMode.Repeat;
        spec.RepeatCount = 3;
        var s = new Sequence(spec);
        for (var i = 0; i < 5000 && !s.Finished; i++) s.Advance(Tick);
        Assert.True(s.Finished);
        Assert.Equal(2, s.Pass);        // passes 0,1,2
    }

    [Fact]
    public void RepeatGapInsertsDeadTimeBetweenPasses()
    {
        var spec = Strike();
        spec.Hold = HoldMode.Repeat;
        spec.RepeatCount = 2;
        spec.RepeatGapMs = 500;
        var s = new Sequence(spec);
        var elapsed = 0.0;
        for (var i = 0; i < 5000 && !s.Finished; i++) { s.Advance(Tick); elapsed += Tick; }
        Assert.True(elapsed > 2 * spec.TotalPhaseMs, "the gap must actually extend the sequence");
    }

    // ---- held effects cannot leak ----------------------------------------------------------------

    [Fact]
    public void HeldSequenceKeepsRunningUntilReleased()
    {
        var spec = Strike();
        spec.Hold = HoldMode.WhileHeld;
        var s = new Sequence(spec);
        for (var i = 0; i < 200; i++) s.Advance(Tick);
        Assert.False(s.Finished, "a held aura must persist while its owner holds it");

        s.Release();
        for (var i = 0; i < 200 && !s.Finished; i++) s.Advance(Tick);
        Assert.True(s.Finished, "releasing must let it end");
    }

    [Fact]
    public void HardTtlStopsAHeldSequenceThatIsNeverReleased()
    {
        // The leak class: held/repeating effects with no self-free accumulate across a session until
        // the budget is permanently full. Nothing may hold forever, owner bug or not.
        var spec = Strike();
        spec.Hold = HoldMode.WhileHeld;
        spec.HardTtlMs = 2_000;
        var s = new Sequence(spec);
        for (var i = 0; i < 100_000 && !s.Finished; i++) s.Advance(Tick);
        Assert.True(s.Finished);
        Assert.True(s.TotalElapsedMs >= 2_000 && s.TotalElapsedMs < 2_100);
    }

    [Fact]
    public void InfiniteRepeatAlsoRespectsTheTtl()
    {
        var spec = Strike();
        spec.Hold = HoldMode.WhileHeld;
        spec.HardTtlMs = 5_000;
        var s = new Sequence(spec);
        for (var i = 0; i < 100_000 && !s.Finished; i++) s.Advance(Tick);
        Assert.True(s.Finished);
    }

    // ---- envelopes -------------------------------------------------------------------------------

    [Fact]
    public void EasingKeepsEndpointsAndShapesTheMiddle()
    {
        foreach (var e in new[] { Ease.Linear, Ease.In, Ease.Out, Ease.InOut })
        {
            Assert.Equal(0.0, Sequence.Shape(0, e), 9);
            Assert.Equal(1.0, Sequence.Shape(1, e), 9);
        }
        Assert.True(Sequence.Shape(0.5, Ease.Out) > 0.5);
        Assert.True(Sequence.Shape(0.5, Ease.In) < 0.5);
    }

    [Fact]
    public void WeightOfReportsTheBlendedContributionOfAPhase()
    {
        var s = new Sequence(Strike());
        var tailStart = s.Spec.TotalPhaseMs - s.Spec.CrossFadeMs;
        for (var i = 0; i < 2000 && !s.Finished; i++)
        {
            var sum = s.WeightOf(PhaseKind.Telegraph) + s.WeightOf(PhaseKind.Contact)
                    + s.WeightOf(PhaseKind.Impact) + s.WeightOf(PhaseKind.Decay);
            // Before the closing fade the weights partition 1 exactly; the tail deliberately
            // decays to zero rather than cutting, so it is excluded here.
            if (s.ElapsedMs < tailStart) Assert.InRange(sum, 0.99, 1.01);
            else Assert.InRange(sum, 0.0, 1.01);
            s.Advance(Tick);
        }
    }

    [Fact]
    public void ProgressRunsForwardThroughItsPhaseWhereWeightDoesNot()
    {
        // The bug this accessor exists for: a weight sits at 1 for the body of its phase and falls to
        // 0 only as the next one crosses in, so the impact bloom -- which sized its ring from a
        // weight -- snapped INWARD at the moment of contact and opened outward only while fading.
        // Progress must rise monotonically across the phase it names.
        var s = new Sequence(Strike());
        var last = -1.0;
        for (var i = 0; i < 2000 && !s.Finished; i++)
        {
            var p = s.ProgressOf(PhaseKind.Contact);
            Assert.InRange(p, 0.0, 1.0);
            Assert.True(p >= last - 1e-9, $"progress went backwards: {last:F4} -> {p:F4}");
            last = p;
            s.Advance(Tick);
        }
        Assert.Equal(1.0, last, 6);
    }

    [Fact]
    public void ProgressIsZeroBeforeAPhaseAndOneAfterIt()
    {
        // Sampled a frame late, a finished phase must still read "finished" -- reporting 0 there
        // would snap a radius back to its birth size at the instant the effect ends.
        var s = new Sequence(Strike());
        Assert.Equal(0.0, s.ProgressOf(PhaseKind.Telegraph), 9);   // begun this instant
        Assert.Equal(0.0, s.ProgressOf(PhaseKind.Decay), 9);       // not begun

        s.Advance(130);                                            // the 120ms telegraph is over
        Assert.Equal(1.0, s.ProgressOf(PhaseKind.Telegraph), 9);
        Assert.Equal(0.0, s.ProgressOf(PhaseKind.Decay), 9);

        // A kind the spec never lists contributes nothing and must not read as complete, exactly as
        // WeightOf reports 0 for it.
        Assert.Equal(0.0, s.ProgressOf(PhaseKind.Impact), 9);
    }

    [Fact]
    public void ProgressOfAZeroDurationPhaseIsCompleteRatherThanNaN()
    {
        // Runtime-generated specs hitting 0ms are normal, and the obvious (t-start)/dur divides by
        // zero there -- one NaN radius is a vanished or infinite effect.
        var spec = new SequenceSpec
        {
            Phases =
            {
                new PhaseSpec(PhaseKind.Telegraph, 100),
                new PhaseSpec(PhaseKind.Contact, 0),
                new PhaseSpec(PhaseKind.Decay, 100),
            },
            CrossFadeMs = 0,
        };
        var s = new Sequence(spec);
        Assert.Equal(0.0, s.ProgressOf(PhaseKind.Contact), 9);
        s.Advance(150);
        var p = s.ProgressOf(PhaseKind.Contact);
        Assert.False(double.IsNaN(p));
        Assert.Equal(1.0, p, 9);
    }

    [Fact]
    public void ProgressAgreesWithTheActivePhaseTheSequenceAlreadyReports()
    {
        // One assembly-local clock, not two: when a single phase is active its reported Progress and
        // the value a modulator pulls off the sequence must be the same number, easing included.
        var s = new Sequence(Strike());
        for (var i = 0; i < 2000 && !s.Finished; i++)
        {
            if (s.Active.Count == 1)
                Assert.Equal(s.Active[0].Progress, s.ProgressOf(s.Active[0].Kind), 6);
            s.Advance(Tick);
        }
    }

    [Fact]
    public void AnEmptySequenceFinishesImmediatelyRatherThanHanging()
    {
        var s = new Sequence(new SequenceSpec());
        s.Advance(Tick);
        Assert.True(s.Finished);
    }

    [Fact]
    public void SequencesAreDeterministic()
    {
        static string Trace(SequenceSpec spec)
        {
            var s = new Sequence(spec);
            var sb = new System.Text.StringBuilder();
            for (var i = 0; i < 60 && !s.Finished; i++)
            {
                foreach (var a in s.Active) sb.Append($"{a.Kind}:{a.Weight:F4}:{a.Progress:F4}|");
                s.Advance(Tick);
            }
            return sb.ToString();
        }
        var first = Trace(Strike());
        for (var i = 0; i < 5; i++) Assert.Equal(first, Trace(Strike()));
    }
}
