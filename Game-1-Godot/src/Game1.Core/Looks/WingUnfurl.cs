namespace Game1.Core.Looks;

// THE WING UNFURL AS DATA (LC10; the owner, 2026-10-16: "the wings shouldn't unfurl like an insect but like an angel",
// and "think about how animators stylize their art").
//
// WHY a staged timing and not one linear blend (the revision-3 wing layer, D94): with every wing joint interpolated by
// the same WingSpread01, the whole chain opened as one rigid lever - the blade, its elbow and its tail all arriving at
// the same instant, sideways, like an insect's elytra. An animator draws an angel's wing as a wave travelling out
// along it: the shoulder leads, the elbow follows, the tips trail and overshoot, then settle (overlap and
// follow-through), and before any of it the wing gathers a little the other way (anticipation). Those are TIMINGS of
// each joint against the one progress number the caller drives, so they live in humanoid-kit.json as a few keys per
// stage, never as code per pose:
//
//   motion.wingUnfurl            (the root kit: SHARED by every winged people, today the Solteria, later any other)
//     seconds, furlSeconds       how long a full unfurl and a full furl take (Advance)
//     stages.<name>.out / .back  keys [t, f]: at progress t the joint has made the fraction f of its out (or back) turn
//   races.<id>.motion.wings.spread.<joint>.stage   which stage a race's wing joint plays (absent: the linear blend)
//
// A race keeps its own ANGLES (its spread row says how far each joint turns: the design pose) and borrows the shared
// TIMING (how it gets there), so a second winged people is its angles plus three stage names. Out and back have their
// own keys so a joint's two turns can peak at different moments, which is what bends the tip's path into an ARC
// instead of a straight line between the two poses.
//
// The keys' contract (KeysProblem, the parse refuses anything else): at least two keys, the first exactly (0, 0) and the
// last exactly (1, 1), t strictly increasing, f finite within [-1, 2]. So progress 0 is the rest pose and progress 1 the
// spread pose EXACTLY (T41's "the configured angles at spread 1" holds whatever the stage), and a key above 1 or below 0
// is an overshoot or a gather, by design.
//
// The curve between two keys is the smoothstep (zero slope at each key): animation's slow-in and slow-out. A key is
// therefore a held extreme - the gather's deepest point, the overshoot's peak - and the motion between extremes eases
// out of one and into the next and never wobbles past either (a cubic through the keys, Catmull-Rom, would add
// overshoots nobody wrote). Monotone between keys is also what lets a test bound every frame by its two keys.
//
// Engine-free and deterministic: doubles, no clock, no RNG, no static mutable state.

/// <summary>One timing key: at unfurl progress <see cref="T"/> (0..1) the joint has made the fraction <see cref="F"/> of
/// its turn (0 the rest angle, 1 the spread angle; above 1 an overshoot, below 0 a gather).</summary>
public readonly record struct KitUnfurlKey(double T, double F);

/// <summary>One stage of the unfurl (a role a wing joint plays: shoulder, elbow, tips), its out and back keys.</summary>
public sealed record KitWingStage(IReadOnlyList<KitUnfurlKey> Out, IReadOnlyList<KitUnfurlKey> Back);

/// <summary>
/// <c>humanoid-kit.json motion.wingUnfurl</c> (LC10): the shared unfurl timing of every winged people. <see cref="Seconds"/>
/// and <see cref="FurlSeconds"/> are a full unfurl's and a full furl's durations (<see cref="WingUnfurl.Advance"/>);
/// <see cref="Stages"/> the timing per stage name. <see cref="None"/> (a kit that writes no block: revision 3's, every
/// fixture kit) has no stage, so every wing joint keeps the linear blend it always had.
/// </summary>
public sealed record KitWingUnfurl(double Seconds, double FurlSeconds, IReadOnlyDictionary<string, KitWingStage> Stages)
{
    public static readonly KitWingUnfurl None = new(0, 0, new Dictionary<string, KitWingStage>(StringComparer.Ordinal));
}

/// <summary>The unfurl's pure readings: a stage's fraction at a progress, the keys' contract, and the progress a caller
/// steps toward its target.</summary>
public static class WingUnfurl
{
    /// <summary>The range a key's fraction may take: a gather to -1 or an overshoot to 2 is already a wild drawing; past
    /// that a typo (an angle written where a fraction belongs) would fling the wing through the body.</summary>
    public const double MinF = -1, MaxF = 2;

    /// <summary>
    /// The fraction of its turn a joint has made at <paramref name="progress"/> (clamped to 0..1; a non-finite progress
    /// reads 0, the rest, as the solver's own WingSpread01 rule). Null or empty keys: the progress itself, the linear
    /// blend of revision 3. Between two keys the smoothstep of the local parameter, so each key is an eased extreme.
    /// </summary>
    public static double Evaluate(IReadOnlyList<KitUnfurlKey>? keys, double progress)
    {
        var s = double.IsFinite(progress) ? Math.Clamp(progress, 0.0, 1.0) : 0.0;
        if (keys is null || keys.Count == 0) return s;
        if (s <= keys[0].T) return keys[0].F;
        for (var i = 0; i + 1 < keys.Count; i++)
        {
            var a = keys[i];
            var b = keys[i + 1];
            if (s > b.T) continue;
            var u = (s - a.T) / (b.T - a.T);
            var h = u * u * (3.0 - 2.0 * u);
            return a.F + (b.F - a.F) * h;
        }
        return keys[^1].F;
    }

    /// <summary>The keys' contract (see the file header), or null when it holds: what the parse refuses, named.</summary>
    public static string? KeysProblem(IReadOnlyList<KitUnfurlKey> keys)
    {
        if (keys.Count < 2) return "needs at least two keys, [0, 0] first and [1, 1] last";
        if (keys[0] != new KitUnfurlKey(0, 0)) return $"the first key is [{keys[0].T}, {keys[0].F}], not [0, 0] (progress 0 is the rest)";
        if (keys[^1] != new KitUnfurlKey(1, 1)) return $"the last key is [{keys[^1].T}, {keys[^1].F}], not [1, 1] (progress 1 is the spread)";
        for (var i = 0; i < keys.Count; i++)
        {
            var k = keys[i];
            if (!double.IsFinite(k.T) || !double.IsFinite(k.F)) return $"key {i} is not finite";
            if (k.F < MinF || k.F > MaxF) return $"key {i}'s fraction {k.F} is outside [{MinF}, {MaxF}]";
            if (i > 0 && !(k.T > keys[i - 1].T)) return $"key {i}'s progress {k.T} does not follow {keys[i - 1].T}";
        }
        return null;
    }

    /// <summary>
    /// One step of the unfurl's progress toward <paramref name="target"/> (0 furled, 1 spread) over <paramref name="dt"/>
    /// seconds: at 1 / Seconds per second while opening and 1 / FurlSeconds while closing, never past the target. A
    /// duration of 0 (or <see cref="KitWingUnfurl.None"/>) jumps straight to the target. The caller that owns a winged
    /// body's combat state (the owner's later location-based combat engine; villagers never unfurl) feeds the result to
    /// PeopleInput.WingSpread01 each tick, so the stages play in real time; furling plays the same keys backward, the
    /// tips leading the close and the shoulder's gather becoming the settle at rest.
    /// </summary>
    public static double Advance(double current, double target, double dt, KitWingUnfurl unfurl)
    {
        var c = double.IsFinite(current) ? Math.Clamp(current, 0.0, 1.0) : 0.0;
        var t = double.IsFinite(target) ? Math.Clamp(target, 0.0, 1.0) : 0.0;
        if (c == t || !(dt > 0)) return c;
        var seconds = t > c ? unfurl.Seconds : unfurl.FurlSeconds;
        if (!(seconds > 0)) return t;
        var step = dt / seconds;
        return t > c ? Math.Min(t, c + step) : Math.Max(t, c - step);
    }
}
