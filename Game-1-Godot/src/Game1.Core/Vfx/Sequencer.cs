namespace Game1.Core.Vfx;

/// <summary>
/// The four frame-roles every effect in the game decomposes into. An effect is not "a tween"; it is
/// a telegraph that promises, a contact that lands, an impact that reads, and a decay that releases.
/// Naming them is what lets one Sequencer drive combat tells, crafting feedback, status auras and
/// ambient alike, instead of each surface inventing its own timing.
/// </summary>
public enum PhaseKind { Telegraph, Contact, Impact, Decay }

/// <summary>Shapes progress inside a phase. Archetypes pick these: pressure=Out, deliberate=In.</summary>
public enum Ease { Linear, In, Out, InOut }

/// <summary>How a sequence ends — or refuses to.</summary>
public enum HoldMode
{
    /// <summary>Plays its phases once and finishes. The default for a hit, a pop, a burst.</summary>
    Once,

    /// <summary>Repeats the phase list a fixed number of times (staggered births, multi-hit cadence).</summary>
    Repeat,

    /// <summary>Holds until the owner releases it — a status aura, an idle glow, a charge.
    /// Still bounded by <see cref="SequenceSpec.HardTtlMs"/>: nothing may hold forever.</summary>
    WhileHeld,
}

public sealed class PhaseSpec
{
    public PhaseKind Kind = PhaseKind.Impact;
    public double DurationMs = 120;
    public Ease Ease = Ease.Linear;

    public PhaseSpec() { }
    public PhaseSpec(PhaseKind kind, double durationMs, Ease ease = Ease.Linear)
    { Kind = kind; DurationMs = durationMs; Ease = ease; }
}

/// <summary>
/// The timing half of an effect, deliberately separated from its geometry. Envelopes belong to the
/// Sequencer, never to generators — otherwise every generator grows its own private clock and the
/// "one assembly-local clock" rule dies the first time someone wants a smoother fade.
/// </summary>
public sealed class SequenceSpec
{
    public List<PhaseSpec> Phases = new();
    public HoldMode Hold = HoldMode.Once;

    /// <summary>Repeat mode only: how many passes. 0 or 1 behaves as Once.</summary>
    public int RepeatCount = 1;

    /// <summary>Dead time inserted between passes (a heartbeat, a tick cadence).</summary>
    public double RepeatGapMs;

    /// <summary>
    /// Phases CROSS-FADE rather than cut: for this long, the outgoing phase is still weighted while
    /// the incoming one rises. A cut is the single most common way a modular effect betrays that it
    /// is modular — the seam shows exactly at the moment the player is looking at it.
    /// </summary>
    public double CrossFadeMs = 60;

    /// <summary>
    /// The leak guard. Anything held or repeating MUST die eventually: held auras with no self-free
    /// are how a long session accumulates orphaned effects until the budget is permanently full.
    /// </summary>
    public double HardTtlMs = 60_000;

    public double TotalPhaseMs
    {
        get
        {
            var t = 0.0;
            foreach (var p in Phases) t += Math.Max(0, p.DurationMs);
            return t;
        }
    }

    public static SequenceSpec Strike(double telegraphMs, double activeMs, double decayMs) => new()
    {
        Phases =
        {
            new PhaseSpec(PhaseKind.Telegraph, telegraphMs, Ease.In),
            new PhaseSpec(PhaseKind.Contact, activeMs, Ease.Out),
            new PhaseSpec(PhaseKind.Decay, decayMs, Ease.Out),
        },
    };
}

/// <summary>A phase that is currently contributing, and how much.</summary>
public readonly struct PhaseWeight
{
    public readonly PhaseKind Kind;
    /// <summary>0..1 contribution. During a cross-fade two phases are active and the weights sum to 1.</summary>
    public readonly double Weight;
    /// <summary>0..1 eased progress within that phase.</summary>
    public readonly double Progress;

    public PhaseWeight(PhaseKind kind, double weight, double progress)
    { Kind = kind; Weight = weight; Progress = progress; }
}

/// <summary>
/// A running sequence. Pure: it never reads a clock, only the dt it is handed, so the same sequence
/// produces the same envelope in the game, in a headless test, and in the trainer.
/// </summary>
public sealed class Sequence
{
    public readonly SequenceSpec Spec;

    public double ElapsedMs { get; private set; }
    public double TotalElapsedMs { get; private set; }
    public int Pass { get; private set; }
    public bool Finished { get; private set; }
    public bool Released { get; private set; }

    private readonly List<PhaseWeight> _active = new();
    public IReadOnlyList<PhaseWeight> Active => _active;

    public Sequence(SequenceSpec spec)
    {
        Spec = spec;
        Recompute();
    }

    /// <summary>
    /// Phase starts crossed during the last <see cref="Advance"/>. Gameplay-bearing callbacks must
    /// read THIS, not a weight threshold: a threshold on a discretely sampled weight is missed
    /// outright when a frame is long enough to step over the window, which made an earlier consumer
    /// frame-rate dependent. A boundary crossing cannot be stepped over — a long frame reports every
    /// boundary it passed, in order.
    /// </summary>
    public IReadOnlyList<PhaseKind> CrossedThisStep => _crossed;

    private readonly List<PhaseKind> _crossed = new();

    /// <summary>
    /// Ask a held sequence to stop. It plays its DECAY — it does not replay the rest of the cycle.
    /// Releasing during a telegraph used to run the whole contact phase first, which meant a status
    /// aura kept hitting long after the status was gone.
    /// </summary>
    public void Release()
    {
        if (Released || Finished) return;
        Released = true;

        // Jump to the last phase, unless we are already in or past it.
        if (Spec.Phases.Count == 0) return;
        var lastStart = 0.0;
        for (var i = 0; i < Spec.Phases.Count - 1; i++) lastStart += Math.Max(0, Spec.Phases[i].DurationMs);
        if (ElapsedMs < lastStart) ElapsedMs = lastStart;
        Recompute();
    }

    public void Advance(double dtMs)
    {
        if (Finished) return;

        // A single NaN or infinity would otherwise poison ElapsedMs permanently and defeat the TTL —
        // the one guarantee that stops a held effect leaking forever.
        if (double.IsNaN(dtMs) || double.IsInfinity(dtMs) || dtMs < 0) return;

        var prev = ElapsedMs;
        ElapsedMs += dtMs;
        TotalElapsedMs += dtMs;
        _crossed.Clear();

        if (TotalElapsedMs >= Spec.HardTtlMs)
        {
            Finished = true;
            _active.Clear();
            return;
        }

        var cycle = Spec.TotalPhaseMs + Math.Max(0, Spec.RepeatGapMs);
        if (cycle <= 0) { Finished = true; _active.Clear(); return; }

        CollectCrossings(prev, Math.Min(ElapsedMs, cycle));

        // Consume EVERY elapsed cycle, not just one. Advancing a single cycle per call made repeat
        // and hold envelopes silently tick-rate dependent: a long frame fell behind instead of
        // catching up, so the same sequence ran at different speeds on different machines.
        while (ElapsedMs >= cycle && !Finished)
        {
            var canLoop = Spec.Hold switch
            {
                HoldMode.Repeat => Pass + 1 < Math.Max(1, Spec.RepeatCount),
                HoldMode.WhileHeld => !Released,
                _ => false,
            };
            if (!canLoop) { Finished = true; _active.Clear(); return; }

            Pass++;
            ElapsedMs -= cycle;
            CollectCrossings(0, Math.Min(ElapsedMs, cycle));
        }

        Recompute();
    }

    /// <summary>Record every phase start in (from, to]. Zero-length phases still register.</summary>
    private void CollectCrossings(double from, double to)
    {
        var start = 0.0;
        foreach (var p in Spec.Phases)
        {
            if (start > from && start <= to) _crossed.Add(p.Kind);
            start += Math.Max(0, p.DurationMs);
        }
    }

    /// <summary>
    /// Which phases are contributing right now. Returns two entries inside a cross-fade window, so a
    /// caller can blend instead of switching — "never cut" is expressed in the data, not left to the
    /// renderer's discretion.
    /// </summary>
    private void Recompute()
    {
        _active.Clear();
        if (Spec.Phases.Count == 0) return;

        var t = ElapsedMs;

        // Dead time between repeats. The gap used to pin the final phase at full weight, so a
        // heartbeat spec rendered as a continuous hold instead of a pulse.
        if (t >= Spec.TotalPhaseMs) return;

        var start = 0.0;
        for (var i = 0; i < Spec.Phases.Count; i++)
        {
            var p = Spec.Phases[i];
            var dur = Math.Max(0, p.DurationMs);
            var end = start + dur;

            // A zero-duration phase is an instant boundary: it fires its crossing but never renders.
            if (dur <= 0) { start = end; continue; }

            if (t >= start && t < end)
            {
                var prog = Shape((t - start) / dur, p.Ease);
                var into = end - t;

                // The fade can never be wider than the phases it bridges, or a short phase would be
                // held below dominance for its entire life and never read as itself.
                var next = i + 1 < Spec.Phases.Count ? Spec.Phases[i + 1] : null;
                var fade = Math.Min(Math.Max(0, Spec.CrossFadeMs), dur);
                if (next is not null) fade = Math.Min(fade, Math.Max(0, next.DurationMs));

                if (fade > 0 && into < fade)
                {
                    var w = Math.Clamp(into / fade, 0.0, 1.0);
                    _active.Add(new PhaseWeight(p.Kind, w, prog));

                    // The LAST phase fades out to nothing rather than cutting at full weight. Every
                    // sequence used to end on a hard cut — including the hold-loop seam and the TTL
                    // kill — which is precisely what the cross-fade exists to prevent.
                    if (next is not null) _active.Add(new PhaseWeight(next.Kind, 1.0 - w, 0.0));
                }
                else
                {
                    _active.Add(new PhaseWeight(p.Kind, 1.0, prog));
                }
                return;
            }
            start = end;
        }
    }

    public static double Shape(double u, Ease ease)
    {
        u = Math.Clamp(u, 0.0, 1.0);
        return ease switch
        {
            Ease.In => u * u,
            Ease.Out => 1.0 - (1.0 - u) * (1.0 - u),
            Ease.InOut => u * u * (3.0 - 2.0 * u),
            _ => u,
        };
    }

    /// <summary>Total weight of a given phase right now — the value a modulator multiplies by.</summary>
    public double WeightOf(PhaseKind kind)
    {
        var w = 0.0;
        foreach (var a in _active) if (a.Kind == kind) w += a.Weight;
        return w;
    }

    /// <summary>
    /// How far the named phase is through ITSELF: 0..1, eased, and the value anything with a SIZE
    /// must be driven by. A weight is a blend factor, not a clock — it rises from 0, sits at 1 for
    /// the body of the phase, and falls back to 0 only as the next phase cross-fades in. A radius
    /// taken from it therefore runs the effect backwards, which is exactly what the impact bloom did
    /// on every hit in the game: its ring snapped inward at the moment of contact, held as a small
    /// hoop through the brightest part of its life, and opened outward only while it was fading out.
    /// Weight owns opacity; progress owns radius, length and travel.
    ///
    /// The edges are defined to agree with <see cref="WeightOf"/>, which reports 0 for a phase that
    /// is neither active nor crossing: a phase that has not begun reads 0, and one that is over
    /// reads 1 — so a value sampled a frame late still says "finished" rather than "restarted", and
    /// geometry never snaps back to its birth size. A zero-duration phase is an instant boundary and
    /// is complete the moment it is reached; a kind the spec never lists stays at 0.
    /// </summary>
    public double ProgressOf(PhaseKind kind)
    {
        var t = ElapsedMs;
        var start = 0.0;
        var progress = 0.0;
        foreach (var p in Spec.Phases)
        {
            var dur = Math.Max(0, p.DurationMs);
            var end = start + dur;

            // Later occurrences of a kind overwrite earlier ones once they have begun, so a spec that
            // repeats a kind reports the one actually running instead of a stale completed 1.
            if (p.Kind == kind && t >= start)
                progress = (dur <= 0 || t >= end) ? 1.0 : Shape((t - start) / dur, p.Ease);

            start = end;
        }
        return progress;
    }
}
