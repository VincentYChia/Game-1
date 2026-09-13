using Game1.Core.Progression;

namespace Game1.Core.Vfx;

/// <summary>
/// What a status looks like RIGHT NOW, rather than merely that it is present.
///
/// The visual layer's only window into status was <c>ISet&lt;string&gt; VisualEffects</c> — a boolean
/// flag set. That is enough to say "this entity is burning" and nothing else, which quietly makes a
/// whole class of effect unreachable: stack intensification (3 stacks of poison should read heavier
/// than 1), expiry cues (freeze cracking as it runs out, a shield about to shatter), and tick pulses.
/// Those are roughly a third of the status catalogue, and none of them are "identity from tags" —
/// they were simply blocked on an input signal that did not exist.
///
/// This is a DERIVED read-only view: <see cref="StatusEffect"/> already carries Stacks, MaxStacks,
/// Duration and DurationRemaining, so nothing about the golden-pinned status behaviour changes. The
/// boolean set stays exactly as it was for every existing consumer.
/// </summary>
public readonly struct StatusVisualState
{
    /// <summary>The status id, which is also the visual row key (burn, freeze, regen…).</summary>
    public readonly string Tag;

    public readonly int Stacks;
    public readonly int MaxStacks;

    /// <summary>Total duration in seconds (0 when the status is permanent/untimed).</summary>
    public readonly double Duration;

    /// <summary>Seconds left.</summary>
    public readonly double Remaining;

    /// <summary>
    /// 1 at application, 0 at expiry. The honest progress channel: urgency should ride this and the
    /// radius/alpha it drives, never a blink rate — frequency is not an intensity axis.
    /// </summary>
    public readonly double Remaining01;

    /// <summary>
    /// Stack intensity normalised to its own ceiling, so a 3/3 poison and a 5/5 bleed both read
    /// "full" without the caller knowing either cap.
    /// </summary>
    public readonly double StackFraction;

    public StatusVisualState(string tag, int stacks, int maxStacks, double duration, double remaining)
    {
        Tag = tag;
        Stacks = stacks;
        MaxStacks = Math.Max(1, maxStacks);
        Duration = duration;
        Remaining = remaining;
        Remaining01 = duration > 0 ? Math.Clamp(remaining / duration, 0.0, 1.0) : 1.0;
        StackFraction = Math.Clamp(stacks / (double)Math.Max(1, maxStacks), 0.0, 1.0);
    }

    /// <summary>True in the closing fifth of the effect — the window an expiry cue belongs in.</summary>
    public bool Expiring => Duration > 0 && Remaining01 < 0.2;
}

/// <summary>
/// An entity's status visuals for one frame. Rebuilt from the live effects rather than accumulated,
/// so it cannot drift out of sync with the simulation the way a mirrored set would.
/// </summary>
public sealed class StatusVisualSnapshot
{
    private readonly Dictionary<string, StatusVisualState> _byTag = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyDictionary<string, StatusVisualState> ByTag => _byTag;
    public int Count => _byTag.Count;

    public bool TryGet(string tag, out StatusVisualState state) => _byTag.TryGetValue(tag, out state);
    public bool Has(string tag) => _byTag.ContainsKey(tag);

    /// <summary>
    /// Derive the frame's snapshot from a status manager's live effects. When the same status is
    /// present twice (the documented alias quirk creates a second 'slow' when chill is applied over
    /// it), the one with the most time left wins, so the aura does not flicker between them.
    /// </summary>
    public static StatusVisualSnapshot From(IEnumerable<StatusEffect>? effects)
    {
        var snap = new StatusVisualSnapshot();
        if (effects is null) return snap;

        foreach (var e in effects)
        {
            if (string.IsNullOrWhiteSpace(e.StatusId)) continue;
            var state = new StatusVisualState(e.StatusId, e.Stacks, e.MaxStacks, e.Duration, e.DurationRemaining);
            if (snap._byTag.TryGetValue(e.StatusId, out var existing) && existing.Remaining >= state.Remaining)
                continue;
            snap._byTag[e.StatusId] = state;
        }
        return snap;
    }

    /// <summary>The tags present, for callers that still want the old boolean view.</summary>
    public IEnumerable<string> Tags => _byTag.Keys;
}
