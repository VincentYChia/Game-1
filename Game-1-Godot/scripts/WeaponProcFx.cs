using Godot;
using Game1.Core.Vfx;

namespace Game1.Godot;

/// <summary>
/// A WEAPON HIT'S CONSEQUENCES, drawn: one small burst per thing the hit was observed to do (a status
/// added, refreshed or stacked; the attacker healed; knockback started), on top of the impact the hit
/// already draws (weapon spec D17, D28).
///
/// It draws only what it is handed. The outcomes come from <see cref="HitOutcome.Between"/>, which
/// compares state before and after the certified call, so this file never decides WHETHER a proc
/// happened - re-deriving "a DoT lands only on a survivor, lifesteal always" here would be the
/// drifted second copy of the orchestrator's rules the observation exists to avoid. It decides only
/// HOW a proc reads: which visual row, where, how big, when, and whether the budget can spare it.
/// Every one of those answers is weapon-fx.json data (<see cref="WeaponFxConfig"/>); the only code
/// here is the closed set of anchors ("target", "attacker") and the order rule.
///
/// Two placement rules keep a proc from merging with its own impact, which sits at the contact
/// point and flashes for its first few tens of milliseconds:
///   * WHERE. Target bursts stack ABOVE the struck target's drawn top, the k-th at lift x k, so two
///     procs on one hit are two separate figures rather than one muddy one. The heal plays at the
///     attacker's hands instead, the one anchor that is in view in first person.
///   * WHEN. Each burst reserves its slot at the hit but starts drawing its row's delayMs later
///     (ImpactBurst's delay), past the impact's flash, so it reads as a consequence of the blow.
///
/// THE FACING RULE. A proc is a figure to be READ, not a blow with a direction, so every burst opens
/// toward the viewer: its outward is the active camera's backward axis, which puts the flash disc and
/// bloom ring flat in the image plane, a full circle on screen. An impact has a true outward (the
/// carrier-to-target normal), a proc has none; it used to be handed world Up, and from the game
/// camera's -18 deg pitch that laid every ring nearly edge-on - a thin coloured line above the target
/// (the W4a review). Only the orientation changes: where a burst sits, its size, its colour and its
/// timing are the rules above, and nothing in the sim reads any of it.
///
/// THE BUDGET RULE (D28). Procs ask at Ambient, but the arbiter gives Ambient and BodyDetail - the
/// impacts' class - one shared ceiling, first come first served: a lower priority does not make a
/// proc yield. So before each burst this checks <see cref="VfxBudget.Room"/> and declines unless more
/// than the configured headroom (procBudget.live / .perFrame) would still be free. In a crowd the
/// procs stop first and the impacts keep their slots, which is the only ordering the arbiter can give.
///
/// Engine-side (it creates nodes), so it is not linked into the Visual tests. Deterministic: anchors,
/// order and scale are pure functions of the outcomes and the config, the facing is a pure function
/// of the camera's pose at the hit, and the only clock is the render clock the bursts' own delay and
/// sequence already run on.
/// </summary>
public static class WeaponProcFx
{
    /// <summary>The outcome kinds already warned about for having no row, so a config missing one
    /// kind says so once per session rather than once per hit.</summary>
    private static readonly HashSet<string> WarnedMissingKind = new(StringComparer.Ordinal);

    /// <summary>The <c>$status</c> look word: draw the status with its OWN row, which the statuses
    /// contract already guarantees exists, rather than a stand-in word.</summary>
    private const string StatusLook = "$status";

    /// <summary>The anchor word that puts a burst at the attacker's hands; every other value the
    /// loader accepts ("target") stacks above the struck target.</summary>
    private const string AtAttacker = "attacker";

    /// <summary>
    /// Draw up to cfg.MaxOutcomesPerHit bursts, in outcome order, at Ambient priority, each delayed by its
    /// row's delayMs. A burst is skipped (counted as refused) while VfxBudget.Room(Ambient) leaves no more
    /// than cfg.ProcHeadroomLive live or cfg.ProcHeadroomPerFrame per-frame slots (D28), or when
    /// ImpactBurst.Play reports the reservation refused. Returns what was drawn and refused.
    ///
    /// <paramref name="targetTop"/> is the struck target's drawn top (its body's apex, else the sprite
    /// top), <paramref name="attackerAnchor"/> the attacker's hands; the caller supplies both because
    /// only it knows the body and camera. <paramref name="gradeScale"/> multiplies every row's scale
    /// (WeaponGrade's amplitude; 1.0 for an ungraded weapon).
    ///
    /// The k used for stacking counts every target outcome that has a row, drawn or not, so a burst's
    /// position depends only on the outcome list - never on how full the budget happened to be.
    /// </summary>
    public static (int Drawn, int Refused) Play(Node parent, Vector3 targetTop, Vector3 attackerAnchor,
                                                IReadOnlyList<ProcOutcome> outcomes, double gradeScale,
                                                WeaponFxConfig cfg)
    {
        var drawn = 0;
        var refused = 0;
        var targetK = 0;
        // One facing for the whole hit: every proc of one blow is seen from the same camera, and
        // reading it once keeps a stack of them parallel rather than each fanned to its own ray.
        var facing = ViewerFacing(parent);

        // "Considered" includes an outcome skipped for having no row: the cap is on the hit's outcome
        // list, in its fixed order, so which bursts a hit shows never depends on the config's gaps.
        var considered = Math.Min(outcomes.Count, Math.Max(0, cfg.MaxOutcomesPerHit));
        for (var i = 0; i < considered; i++)
        {
            var o = outcomes[i];
            if (!cfg.Outcomes.TryGetValue(o.Kind, out var row))
            {
                if (WarnedMissingKind.Add(o.Kind))
                    GD.PushWarning($"[weaponfx] weapon-fx.json has no outcomes.{o.Kind} row - " +
                                   $"'{o.Kind}' procs are not drawn.");
                continue;
            }

            var look = row.Look == StatusLook ? o.Word : row.Look;
            Vector3 anchor;
            if (row.At == AtAttacker)
                anchor = attackerAnchor + Vector3.Up * (float)row.Lift;
            else
            {
                targetK++;
                anchor = targetTop + Vector3.Up * (float)(row.Lift * targetK);
            }

            // D28: leave the shared ceiling's last slots to the impacts. Room is a pure read (it
            // reserves nothing), so a declined proc costs the arbiter nothing and books no refusal.
            var room = VfxBudget.Room(VfxBudget.Priority.Ambient);
            if (room.Live <= cfg.ProcHeadroomLive || room.Frame <= cfg.ProcHeadroomPerFrame)
            {
                refused++;
                continue;
            }

            if (ImpactBurst.Play(parent, anchor, facing, new[] { look }, (float)(row.Scale * gradeScale),
                                 VfxBudget.Priority.Ambient, row.DelayMs))
                drawn++;
            else
                refused++;
        }

        DrawnTotal += drawn;
        RefusedTotal += refused;
        return (drawn, refused);
    }

    /// <summary>
    /// The outward every proc of a hit opens along (the facing rule above): the camera's backward axis,
    /// the direction from the scene toward the viewer.
    ///
    /// The camera's AXIS, not the ray from the camera to each anchor: a disc normal to the view axis lies
    /// in the image plane and projects to a true circle, where one turned to face the eye along an
    /// off-centre ray projects as a slight ellipse - and the axis is one vector for the whole hit, so the
    /// facing cannot vary with where a burst sits.
    ///
    /// It is read from the parent's viewport, so it is whatever camera is drawing that parent: the orbit
    /// camera in third person, the first-person camera there (the heal at the hands then faces the eye),
    /// the shot camera in a ProvingGround capture, which PlaceShotCamera poses before the hit is played.
    /// A burst keeps the facing it was born with for its few hundred milliseconds - ImpactBurst bakes its
    /// basis at Play - so a camera turning mid-burst tilts it slightly rather than the proc chasing the
    /// view. No camera (a parent outside the tree, a viewport with none) falls back to world Up, the
    /// facing every proc had before this rule, so the worst case is the old look, never a missing burst.
    /// </summary>
    private static Vector3 ViewerFacing(Node parent)
    {
        var cam = parent.IsInsideTree() ? parent.GetViewport()?.GetCamera3D() : null;
        if (cam is null) return Vector3.Up;
        var back = cam.GlobalTransform.Basis.Z;
        return back.LengthSquared() > 1e-6f ? back.Normalized() : Vector3.Up;
    }

    /// <summary>Bursts actually granted and drawn, summed since boot, for acceptance J and the
    /// VFX_VERBOSE line only. Never read by gameplay.</summary>
    public static long DrawnTotal { get; private set; }

    /// <summary>Bursts declined for headroom or refused by the arbiter, summed since boot, for
    /// acceptance J and the VFX_VERBOSE line only. Never read by gameplay.</summary>
    public static long RefusedTotal { get; private set; }
}
