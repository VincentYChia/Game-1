using Godot;
using Game1.Core.Data;
using Game1.Core.Vfx;

namespace Game1.Godot;

/// <summary>
/// Drives a Core <see cref="Sequence"/> from the frame clock and hands the blended phase weights
/// back to a callback. The timing model stays in Core (pure, testable, tick-rate independent); this
/// node only supplies dt and applies the result — render reads the sim, never the reverse.
/// </summary>
public partial class SequenceRunner : Node
{
    private Sequence _seq = null!;
    private Action<Sequence>? _onTick;
    private Action? _onDone;

    public static SequenceRunner Play(Node parent, SequenceSpec spec,
                                      Action<Sequence> onTick, Action? onDone = null)
    {
        var r = new SequenceRunner { _seq = new Sequence(spec), _onTick = onTick, _onDone = onDone };
        parent.AddChild(r);
        return r;
    }

    public void Release() => _seq.Release();

    public override void _Process(double delta)
    {
        _seq.Advance(delta * 1000.0);
        _onTick?.Invoke(_seq);
        if (_seq.Finished)
        {
            _onDone?.Invoke();
            QueueFree();
        }
    }
}

/// <summary>
/// THE DERIVED ENTRY POINT. One call turns a tag set into a finished effect.
///
/// This is where "adding content stops costing art" actually happens. Before it, each call site
/// hand-picked a generator in an if/else chain, hardcoded its colour, and chose its own sizes — so a
/// new element or a new geometry meant editing every site that could produce one. Here the geometry
/// is a TABLE, the colour and feel come from the visual ROW, and the budget is asked once. Adding an
/// element is a JSON row; adding a geometry is one table entry.
///
/// Nothing here may affect gameplay: the kernel owns what an attack hits (Combat/Sweep), and the
/// budget is free to refuse or thin anything below the Critical class.
/// </summary>
public static class VfxDirector
{
    /// <summary>How a geometry tag becomes a generator. A table, so a new geometry is a row, not a branch.</summary>
    private enum Geo { SelfRing, Circle, Beam, Cone, Chain, Slash }

    private static readonly (string Tag, Geo Kind)[] GeometryTable =
    {
        ("circle", Geo.Circle),
        ("beam",   Geo.Beam),
        ("line",   Geo.Beam),
        ("cone",   Geo.Cone),
        ("chain",  Geo.Chain),
        ("splash", Geo.Circle),
        ("single", Geo.Slash),
        ("pierce", Geo.Slash),
    };

    /// <summary>
    /// Archetype seeds the axis defaults BEFORE any per-tag modulator — this is the bridge that makes
    /// "fire feels like pressure" data rather than a hope. One row per archetype, four rows total.
    /// </summary>
    private static (float Size, float Intensity, Ease Ease, double TelegraphMs) Feel(string archetype) =>
        archetype switch
        {
            "pressure" => (1.12f, 1.15f, Ease.Out, 90),    // fast, hot, arrives early
            "deliberate" => (0.94f, 0.90f, Ease.In, 170),  // dwells, then commits
            "structure" => (1.00f, 1.00f, Ease.Linear, 120),
            "volatile" => (1.18f, 1.10f, Ease.InOut, 110), // swings wider
            _ => (1.00f, 1.00f, Ease.Linear, 120),
        };

    /// <summary>How dim the anticipation ring is relative to its own impact.</summary>
    private const float TelegraphIntensity = 0.28f;

    private static Geo Resolve(IReadOnlyCollection<string> tags)
    {
        if (tags.Count == 0) return Geo.SelfRing;
        foreach (var (tag, kind) in GeometryTable)
            foreach (var t in tags)
                if (string.Equals(t, tag, StringComparison.OrdinalIgnoreCase))
                    return kind;
        return Geo.Slash;   // single / pierce / untagged melee
    }

    /// <summary>
    /// Play the effect a tag set implies. <paramref name="circleRadius"/> / <paramref name="coneRange"/>
    /// come from the skill's own params so gameplay reach and visual reach cannot drift apart.
    /// </summary>
    public static void PlaySkill(SkillVfx vfx, IReadOnlyList<string> tags,
                                 Vector3 origin, Vector3 target,
                                 float circleRadius = 3f, float coneRange = 3f,
                                 VfxBudget.Priority prio = VfxBudget.Priority.EnemyTell)
    {
        if (vfx is null) return;

        var row = VisualTheme.RowFor(tags);
        var colour = new Color(row.Hue.R / 255f, row.Hue.G / 255f, row.Hue.B / 255f);
        var (sizeK, intensityK, _, telegraphMs) = Feel(row.Archetype);

        var dir = target - origin;
        var yaw = Mathf.RadToDeg(Mathf.Atan2(-dir.Z, dir.X));
        var up = new Vector3(0, 1.0f, 0);

        switch (Resolve(tags))
        {
            case Geo.SelfRing:
                vfx.Circle(origin, 1.6f * sizeK, colour, intensityK);
                break;

            case Geo.Circle:
                // The telegraph is a faint subset of the impact's own footprint, cross-faded into it —
                // so "what you see is where it lands" holds for AoE, which is where it matters most.
                Telegraph(vfx, target, circleRadius * sizeK, colour, telegraphMs,
                          () => vfx.Circle(target, circleRadius * sizeK, colour, intensityK));
                break;

            case Geo.Beam:
                vfx.Beam(origin + up, target + up, colour, intensityK);
                break;

            case Geo.Cone:
                vfx.Wedge(origin, yaw, Mathf.DegToRad(30f), coneRange * sizeK, colour, intensityK);
                break;

            case Geo.Chain:
                vfx.Beam(origin + up, target + up, colour, intensityK);
                vfx.Burst(target, colour, intensityK);
                break;

            default:
                vfx.Wedge(origin, yaw, 0.45f, 2.2f * sizeK, colour, intensityK);
                break;
        }
    }

    /// <summary>
    /// Draws the anticipation ring NOW and the impact when the sequence hands over.
    ///
    /// The telegraph is a faint subset of the impact's OWN footprint — same centre, same radius,
    /// dimmer — so "what you see is where it lands" is true by construction rather than by a matching
    /// pair of literals. Without the dim ring this would only add latency, which is strictly worse
    /// than firing immediately: a delay the player cannot see is not a tell.
    /// </summary>
    private static void Telegraph(SkillVfx vfx, Vector3 at, float radius, Color colour,
                                  double telegraphMs, Action onImpact)
    {
        // Anticipation: same footprint, well below the impact's intensity. Ambient priority, so under
        // budget pressure the anticipation is what drops — never the impact.
        // 0.28 of the impact's brightness — dim enough to read as anticipation rather than a second
        // hit. This has to travel as `intensity`: dimming the Color alone did nothing, because the
        // material replaces the alpha channel, so the "faint" ring rendered identically to the impact.
        vfx.Circle(at, radius, colour, TelegraphIntensity);

        var spec = new SequenceSpec
        {
            Phases =
            {
                new PhaseSpec(PhaseKind.Telegraph, telegraphMs, Ease.In),
                new PhaseSpec(PhaseKind.Impact, 1, Ease.Linear),
            },
            CrossFadeMs = Math.Min(60, telegraphMs * 0.4),
            HardTtlMs = 4_000,
        };

        var fired = false;
        SequenceRunner.Play(vfx, spec,
            onTick: seq =>
            {
                if (fired) return;
                if (seq.WeightOf(PhaseKind.Impact) > 0.5) { fired = true; onImpact(); }
            },
            onDone: () => { if (!fired) onImpact(); });
    }
}
