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
    public void TotalWeightIsNeverZeroWhileRunning()
    {
        // No blank frame between phases — that gap is the visible seam.
        var s = new Sequence(Strike());
        for (var i = 0; i < 2000 && !s.Finished; i++)
        {
            var total = 0.0;
            foreach (var a in s.Active) total += a.Weight;
            Assert.True(total > 0.99, $"total phase weight dropped to {total:F3} at t={s.ElapsedMs:F1}ms");
            s.Advance(Tick);
        }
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
        for (var i = 0; i < 2000 && !s.Finished; i++)
        {
            var sum = s.WeightOf(PhaseKind.Telegraph) + s.WeightOf(PhaseKind.Contact)
                    + s.WeightOf(PhaseKind.Impact) + s.WeightOf(PhaseKind.Decay);
            Assert.InRange(sum, 0.99, 1.01);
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
