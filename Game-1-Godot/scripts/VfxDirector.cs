using Godot;
using Game1.Core.Data;

namespace Game1.Godot;

/// <summary>
/// THE DERIVED ENTRY POINT. One call turns a skill into a finished effect.
///
/// This used to resolve a skill's look by scanning its `combatTags` for "circle" / "beam" / "cone"
/// and picking one of six hardcoded generators. The fatal detail: **not one of the thirty shipped
/// skills carries a combat tag**, so every single one fell through to the same self-ring in the same
/// neutral blue. A modular grammar was installed and the game was drawing one effect with it.
///
/// Now the look is DERIVED from what a skill actually is — its effect verb, domain, magnitude,
/// target, duration, tier and rarity (see <see cref="SkillGrammar"/>) — and rendered through the
/// real assembly engine (deform, echo, recursive binds). Combat tags are still honoured where they
/// exist, but only for the two things they genuinely know better than the effect block: which
/// element to paint with, and whether the skill is aimed rather than centred.
///
/// Nothing here may affect gameplay: the kernel owns what an attack hits (Combat/Sweep), and the
/// budget is free to refuse or thin anything below the Critical class.
/// </summary>
public static class VfxDirector
{
    /// <summary>
    /// Element tags that should override the domain palette when a skill carries one. A skill that
    /// declares itself fire should look like fire, whatever category it files under — the element is
    /// the more specific claim.
    /// </summary>
    private static readonly string[] ElementTags =
    {
        "fire", "frost", "ice", "lightning", "poison", "holy", "shadow", "arcane", "chaos",
        "energy", "water", "void", "earth", "air", "heal", "shield", "physical",
    };

    /// <summary>Geometry tags that mean "this is aimed at something", not "centred on me".</summary>
    private static readonly string[] AimedTags = { "beam", "line", "pierce", "cone", "chain" };

    /// <summary>
    /// An untagged effect is not an ERROR — every one of the thirty shipped base skills carries no
    /// combat tags at all. Absence simply means "the effect block is the whole story", which it now
    /// is. The loud miss colour stays reserved for a tag we were GIVEN and could not resolve.
    /// </summary>
    private static bool Has(IReadOnlyList<string> tags, string[] set)
    {
        foreach (var t in tags)
            foreach (var s in set)
                if (string.Equals(t, s, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static string? ElementIn(IReadOnlyList<string> tags)
    {
        foreach (var t in tags)
            foreach (var e in ElementTags)
                if (string.Equals(t, e, StringComparison.OrdinalIgnoreCase)) return e;
        return null;
    }

    /// <summary>
    /// Play the effect this skill implies.
    ///
    /// <paramref name="follow"/> is the caster's node: a self-targeted buff parents to it so a
    /// two-second effect travels with the player instead of being left behind the moment they walk
    /// away — the kind of small wrongness that reads as the effect not belonging to you.
    /// </summary>
    /// <param name="centredOnCaster">
    /// TRUE when the skill's damage resolves around the CASTER rather than where it was aimed.
    ///
    /// This is not a style flag, it is a correctness one. The devastate skills run through
    /// SkillManager.InstantAoe, which damages everything within a radius of the PLAYER — but the
    /// effect's own target field says "area", so the assembly was being drawn at the cursor. Two
    /// visuals, in two places, for one attack that only happened in one of them. A player reading
    /// the screen would have aimed at the wrong thing and been right to.
    ///
    /// When this is set the payload stays on the caster and its journey is suppressed, because
    /// travelling to a point where nothing happens is exactly the dishonesty the swept attacks
    /// exist to remove — and worse here for being better-looking.
    /// </param>
    public static void PlaySkill(Node world, Node3D? follow, SkillDefinition? def,
                                 IReadOnlyList<string> tags, Vector3 origin, Vector3 target,
                                 float circleRadius = 3f, float coneRange = 3f,
                                 bool centredOnCaster = false)
    {
        if (def is null) return;

        var v = SkillGrammar.Derive(def, areaRadiusHint: circleRadius);

        // A declared element beats the domain palette, and recolours the whole tree with it.
        if (ElementIn(tags) is { } element) Repaint(v, element);

        var up = new Vector3(0, 0.12f, 0);
        var aimed = v.Spec.Gen == GenKind.Beam || Has(tags, AimedTags);
        var toTarget = target - origin;
        toTarget.Y = 0;

        if (centredOnCaster)
        {
            // The nova erupts from the caster, and the swept ring expanding outward from their feet
            // IS the delivery — an honest one, because it is the thing the kernel is testing.
            if (follow is not null) Spawn(follow, v, up);
            else Spawn(world, v, origin + up);
            return;
        }

        // A beam is the one gesture defined by a direction rather than a centre: stretch it to span
        // the gap and yaw it onto the target, so its reach is the reach the player aimed at. The
        // lance delivery draws the line first; the payload opens at its tip.
        if (aimed && v.Spec.Gen == GenKind.Beam && toTarget.Length() > 0.4f)
        {
            var dist = Mathf.Min(toTarget.Length(), Mathf.Max(coneRange, 2f) * 2.2f);
            v.Spec.Size = dist * 0.5f;
            var tip = origin + toTarget.Normalized() * dist;
            var mid = origin + toTarget.Normalized() * (dist * 0.5f) + up + new Vector3(0, 0.85f, 0);
            SkillDelivery.Send(world, v, origin + up + new Vector3(0, 0.85f, 0), tip, _ =>
            {
                var node = Spawn(world, v, mid);
                node.Rotation = new Vector3(0, Mathf.Atan2(-toTarget.Z, toTarget.X), 0);
            });
            return;
        }

        switch (v.Placement)
        {
            case SkillPlacement.Self:
                // Parented to the caster, so it rides along. No journey: it is already here.
                if (follow is not null) Spawn(follow, v, up);
                else Spawn(world, v, origin + up);
                break;

            default:
            {
                // Aimed somewhere else: throw it, and open the payload where it lands.
                var dest = (toTarget.LengthSquared() > 0.04f ? target : origin) + up;
                SkillDelivery.Send(world, v, origin + up + new Vector3(0, 0.8f, 0), dest,
                                   at => Spawn(world, v, at));
                break;
            }
        }
    }

    private static SkillCast Spawn(Node parent, SkillVisual v, Vector3 at)
        => SkillCast.Play(parent, v, at);

    /// <summary>Repaint an assembly with a declared element, leaving deliberate accents alone.</summary>
    private static void Repaint(SkillVisual v, string element)
    {
        v.Spec.Colour = element;
        v.Archetype = VisualTheme.ArchetypeFor(new[] { element });
        Walk(v.Spec, element);

        static void Walk(VisualSpec s, string element)
        {
            foreach (var b in s.Binds)
            {
                if (b.Child.Colour != "holy") b.Child.Colour = element;   // "holy" cores stay accents
                Walk(b.Child, element);
            }
        }
    }

    // NOTE — there is deliberately no telegraph here. An earlier version drew an anticipation ring
    // and delayed the impact behind a Sequence, which was wrong on this path in three ways: the
    // damage has ALREADY resolved by the time this runs, so the "anticipation" landed after the hit;
    // the handover fired on a sampled weight threshold, making it frame-rate dependent; and it
    // reserved a budget slot it never released, leaking one instance per cast.
    //
    // A telegraph is only honest where a real windup precedes the damage — the enemy attack phases,
    // or the swept player attack (Combat/Sweep). It belongs there, driven by the sim's own progress.
}
