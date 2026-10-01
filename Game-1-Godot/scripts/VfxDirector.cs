using Godot;
using Game1.Core.Combat.Sweep;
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

    /// <summary>
    /// An untagged effect is not an ERROR — every one of the thirty shipped base skills carries no
    /// combat tags at all. Absence simply means "the effect block is the whole story", which it now
    /// is. The loud miss colour stays reserved for a tag we were GIVEN and could not resolve.
    /// </summary>
    public static string? ElementIn(IReadOnlyList<string> tags)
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
    /// <summary>
    /// Play the effect this skill implies.
    ///
    /// <paramref name="effect"/> is THE CARRIER: the <see cref="SweepSpec"/> the kernel will test.
    /// When one is supplied it is the source of truth for everything the player can see about where
    /// this skill happens — its origin is where the assembly is drawn, its radius is how big the
    /// assembly is, and it is spawned by <paramref name="spawnEffect"/> at the moment the visual
    /// arrives. Misplace the carrier and the damage is misplaced identically, which is the point:
    /// a placement bug becomes something you can SEE rather than a silent divergence between two
    /// truths.
    ///
    /// A null carrier is not a gap, it is a fact: the skill has no location. Most shipped skills are
    /// stat changes on the caster, and for those the honest drawing is on the caster, with no
    /// journey — sending a mote to the cursor would be inventing a destination where nothing
    /// happens, which is the same lie in the other direction.
    /// </summary>
    public static void PlaySkill(Node world, Node3D? follow, SkillDefinition? def,
                                 IReadOnlyList<string> tags, Vector3 origin, Vector3 target,
                                 float coneRange = 3f,
                                 SweepSpec? effect = null,
                                 Action<SweepSpec>? spawnEffect = null)
    {
        if (def is null) return;

        var up = new Vector3(0, 0.12f, 0);

        // ---- no carrier: the effect has no place, so neither does its picture -------------------
        if (effect is null)
        {
            var self = SkillGrammar.Derive(def);
            if (ElementIn(tags) is { } el) Repaint(self, el);
            if (follow is not null) Spawn(follow, self, up);
            else Spawn(world, self, origin + up);
            return;
        }

        // ---- a carrier: it owns size and place --------------------------------------------------
        var v = SkillGrammar.Derive(def, authoritativeRadius: (float)effect.Radius);
        if (ElementIn(tags) is { } element) Repaint(v, element);

        // The invariant this whole refactor exists to hold. It cannot fail while the radius flows
        // through the parameter above — which is the point of routing it that way — but it is cheap,
        // and the failure it guards against was live in the game for the whole of this session
        // without producing a single error: a drawn footprint of 3.0 over a damage radius that
        // scaled with level. Silence is exactly what made it survive.
        if (Mathf.Abs(v.Radius - (float)effect.Radius) > 0.01f)
            GD.PushError($"[vfx] skill '{def.SkillId}' draws r={v.Radius:F2} but its carrier " +
                         $"hits r={effect.Radius:F2} — the picture and the damage have diverged");

        var at = new Vector3((float)effect.OriginX, origin.Y, (float)effect.OriginY) + up;
        var travels = at.DistanceTo(origin) > 0.6f && v.Delivery != DeliveryKind.None;

        if (!travels)
        {
            // Already where it happens. For a caster-centred nova the expanding rim IS the delivery,
            // and it is an honest one because it is the thing the kernel is testing.
            spawnEffect?.Invoke(effect);
            if (follow is not null && at.DistanceTo(origin) < 0.6f) Spawn(follow, v, up);
            else Spawn(world, v, at);
            return;
        }

        // Aimed somewhere else: the payload LANDS, and the carrier is armed where it lands — not
        // where it was aimed. If the journey ends short, the damage ends short with it.
        SkillDelivery.Send(world, v, origin + up + new Vector3(0, 0.8f, 0), at, landed =>
        {
            effect.OriginX = landed.X;
            effect.OriginY = landed.Z;
            spawnEffect?.Invoke(effect);
            Spawn(world, v, landed);
        });
    }

    private static SkillCast Spawn(Node parent, SkillVisual v, Vector3 at)
        => SkillCast.Play(parent, v, at);

    /// <summary>
    /// Repaint an assembly with a declared element, leaving deliberate accents alone.
    ///
    /// HUE AND SILHOUETTE MOVE TOGETHER. This used to change the colour and nothing else, on the
    /// grounds that the element is the more specific claim — but the facet count and rim ripple
    /// already on the spec were derived upstream from the DOMAIN's row, because
    /// <see cref="SkillGrammar"/> reads shape, motion and hue off one row in one go. A fire-tagged
    /// defensive skill therefore drew a shield's hexagon painted fire-orange: two channels of the
    /// same object claiming to be different elements, which is worse than either claim alone. A tag
    /// authoritative enough to repaint is authoritative enough to reshape.
    /// </summary>
    private static void Repaint(SkillVisual v, string element)
    {
        // The OLD element's geometry, resolved before the colour is overwritten: it is the only
        // surviving record of what the element layer contributed, and the rim test below needs it to
        // tell an element baseline apart from a ripple somebody meant.
        var was = VisualTheme.Rows.ShapeFor(VisualTheme.RowFor(new[] { v.Spec.Colour }).Shape);
        var now = VisualTheme.Rows.ShapeFor(VisualTheme.RowFor(new[] { element }).Shape);

        v.Spec.Colour = element;
        v.Archetype = VisualTheme.ArchetypeFor(new[] { element });

        // Segments is written by the element layer and by nothing else in the grammar, so it is
        // re-derived outright. The one place this cannot simply copy SkillGrammar's push: that one
        // starts from a tree which has never been faceted, where "smooth" and "leave it alone" are
        // the same instruction, so it early-returns on a smooth word. Here the tree IS faceted
        // already, so a smooth element has to actively reset to 0 — the Assembler's smooth default —
        // or a heal-tagged skill (rounded, facets 0) keeps wearing its domain's hexagon.
        var segments = now.Facets > 2 ? now.Facets : 0;
        v.Spec.Segments = segments;

        // The rim wave is shared ground. The element supplies a baseline, but the devastate gesture
        // authors its own shockwave ripple and the berserker/damage modifiers deliberately roughen
        // the rim, and both of those outrank an element — exactly as they do upstream, where the
        // element's ripple only lands on a rim that is still clean. So the element layer may replace
        // a wave only when the wave is still precisely what the OLD element put there (or there is
        // none); anything else was authored on purpose and survives the repaint.
        if (Mathf.IsZeroApprox(v.Spec.WaveAmp)
            || (was.Ripple > 0f && Mathf.IsEqualApprox(v.Spec.WaveAmp, was.Ripple)))
        {
            v.Spec.WaveAmp = now.Ripple;
            if (now.Ripple > 0f) v.Spec.WaveFreq = now.RippleFreq;
        }

        Walk(v.Spec, element, segments);

        // Both channels go down the tree in the same walk, for the same reason the colour did: an
        // assembly is one object made of one material, not a hexagon wearing circular jewellery.
        static void Walk(VisualSpec s, string element, int segments)
        {
            foreach (var b in s.Binds)
            {
                if (b.Child.Colour != "holy") b.Child.Colour = element;   // "holy" cores stay accents
                if (b.Child.Gen == GenKind.Circle) b.Child.Segments = segments;
                Walk(b.Child, element, segments);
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
