namespace Game1.Core.Combat.Sweep;

/// <summary>
/// A contact is a PLACE and a TIME, not just a pair of ids. Everything downstream keys off this:
/// hit-stop, impact flash, knockback direction, block facing, chain/pierce falloff order.
/// </summary>
public sealed class ContactEvent
{
    public string AttackerId = "";
    public string TargetId = "";
    public Dictionary<string, object?> DamageContext = new();

    /// <summary>
    /// The carrier's presentation tags, copied from <see cref="SweepSpec.VisualTags"/>. Empty means
    /// "no separate claim" and the renderer should read the damage tags instead.
    ///
    /// A contact is already the place presentation reads from - the hit point, the tangent and the
    /// normal are all here so sparks and knockback come off real geometry. What was missing was WHAT
    /// the thing is: the only element available was the one damage is composed from, so making a
    /// fire skill's numbers orange would have meant changing the tags its damage resolves with.
    /// </summary>
    public List<string> VisualTags = new();

    /// <summary>
    /// Presentation only, copied from <see cref="SweepSpec.WeaponFx"/> exactly as VisualTags is: this
    /// contact came from a player weapon's swing or arrow, so the weapon on-hit layer (weapon-fx.json)
    /// may draw its procs for it. The kernel never reads it, and deleting every reader leaves every hit
    /// landing identically - the flag says which layer draws, never what was hit.
    /// </summary>
    public bool WeaponFx;

    /// <summary>Where on the carrier the contact happened (world tiles).</summary>
    public (double X, double Y) HitPoint;

    /// <summary>Where on the sweep it happened: u in [0,1]. Sub-tick resolved, so ordering is exact.</summary>
    public double ContactParam;

    /// <summary>Direction the front was travelling at contact — knockback and spark bias read this.</summary>
    public (double X, double Y) Tangent;

    /// <summary>Outward direction from the carrier to the target at contact.</summary>
    public (double X, double Y) Normal;

    /// <summary>Rank within this sweep, by first contact. Feeds chain_falloff / pierce_falloff.</summary>
    public int HitIndex;

    public string HitGroup = "";
}

/// <summary>A live sweep: the spec plus the state that advances on the tick.</summary>
public sealed class SweepInstance
{
    public SweepSpec Spec;
    public double ElapsedMs;
    public double UPrev;
    public double UNow;
    public bool Finished;

    /// <summary>Once-per-target ledger, keyed by target; value = last contact time (for rehit intervals).</summary>
    public readonly Dictionary<string, double> Ledger = new();
    public int ContactCount;

    public SweepInstance(SweepSpec spec)
    {
        Spec = spec;
    }

    /// <summary>Raw linear progress before easing.</summary>
    public double LinearProgress => Spec.DurationMs <= 0 ? 1.0 : Math.Clamp(ElapsedMs / Spec.DurationMs, 0.0, 1.0);
}

/// <summary>
/// Evaluates swept attacks on the fixed physics tick. Deliberately analytic: no spatial sampling, no
/// engine queries. Godot's Area3D reports overlaps a step late with unspecified ordering, which would
/// make contact order — and therefore chain falloff and kill order — nondeterministic. The headless
/// trainer and the game must agree exactly, so the kernel owns this.
///
/// Additive by design: <see cref="HitboxSystem"/> is untouched and still serves every non-swept attack.
/// </summary>
public sealed class SweepSystem
{
    /// <summary>
    /// Supplies an owner's live pose for <see cref="SweepAnchor.Owner"/> sweeps — melee arcs and
    /// self-beams, the only carriers the compiler ever anchors this way (ground AoE and projectiles
    /// stay <see cref="SweepAnchor.Fixed"/> and never call this).
    ///
    /// CR4 (plan delta section 4): the signature is unchanged (CombatWorld.cs is the only production
    /// wiring, and changing it would have forced edits onto ProvingGround.cs and
    /// SweepCarrierRulesTests.cs, outside this row's files) but what an implementation MAY now return
    /// for x,y is richer than before: CombatWorld's own closure prefers the attacker's live
    /// weapon/limb bone — read off <c>BodyPoseSolver.JointGlobals</c> via the body's own
    /// <c>SocketWorld</c> — over the plain root, whenever the body currently resolves one for its
    /// attack. facingDeg deliberately still never drives a bone lookup: an attack's orientation
    /// commits at windup/release (D8's HoldFacing rule for the player, AttackAnimAngle's committed-
    /// at-windup value for an enemy) so a carrier already in flight cannot be re-aimed — CR4 only
    /// changes WHERE a carrier's pivot samples from, never whether it can be steered.
    /// </summary>
    public delegate bool PoseProvider(string ownerId, out double x, out double y, out double facingDeg);

    public List<SweepInstance> Active = new();
    public PoseProvider? Poses;

    public SweepInstance Spawn(SweepSpec spec)
    {
        var inst = new SweepInstance(spec);
        inst.UNow = SweepTiming.Shape(0, spec.Ease);
        inst.UPrev = inst.UNow;
        Active.Add(inst);
        return inst;
    }

    public void Clear() => Active.Clear();

    /// <summary>
    /// Advance every live sweep one tick and return the contacts, ordered by when they happened.
    /// </summary>
    public List<ContactEvent> Step(double dtMs, IReadOnlyList<Hurtbox> hurtboxes)
    {
        var contacts = new List<ContactEvent>();
        var done = new List<SweepInstance>();

        foreach (var s in Active)
        {
            if (s.Finished) { done.Add(s); continue; }

            // Owner-anchored sweeps track the attacker's pose this tick (a swing follows the body).
            // The position always follows; the facing follows only when the carrier does not hold it
            // (SweepSpec.HoldFacing, D8): the player's swing commits its facing at release, as Python
            // did, so a click during the active window can no longer steer a blade already in flight.
            // CR4: "follows the body" may now mean a live weapon/limb bone rather than the plain
            // root — see PoseProvider's doc above. The formula here is unchanged either way; only
            // what Poses hands back as x/y can differ.
            if (s.Spec.Anchor == SweepAnchor.Owner && Poses is not null &&
                Poses(s.Spec.OwnerId, out var ox, out var oy, out var of))
            {
                s.Spec.OriginX = ox;
                s.Spec.OriginY = oy;
                if (!s.Spec.HoldFacing) s.Spec.FacingDeg = of;   // D8: position follows, a held facing does not
            }

            s.ElapsedMs += dtMs;
            s.UPrev = s.UNow;
            s.UNow = SweepTiming.Shape(s.LinearProgress, s.Spec.Ease);

            // The expiring tick still tests. The base HitboxSystem drops a hitbox without a final
            // test, which is right for a static footprint but would leave a sweep's trailing edge
            // never swept — and guarantees at least one test at u=1 for very short sweeps.
            var expiring = s.ElapsedMs >= s.Spec.DurationMs;
            if (expiring) { s.UNow = 1.0; s.Finished = true; done.Add(s); }

            CollectContacts(s, hurtboxes, contacts);

            // D7(b): an arrow that has spent its targets is gone. Contacts are unaffected - CollectContacts
            // already admits nothing past capacity - so this changes only how long the carrier is drawn.
            // Point only: a capped arc or line is a blade or a shaft, which keeps sweeping (and keeps being
            // drawn) after it has struck its quota; only a projectile stops where it lands.
            if (!s.Finished && s.Spec.Kind == SweepKind.Point && s.Spec.MaxTargets > 0
                && s.ContactCount >= s.Spec.MaxTargets)
            { s.Finished = true; done.Add(s); }
        }

        foreach (var s in done) Active.Remove(s);

        // Ordered by first contact within the tick — never by hurtbox registration order.
        contacts.Sort((a, b) => a.ContactParam.CompareTo(b.ContactParam));
        for (var i = 0; i < contacts.Count; i++) contacts[i].HitIndex = i;
        return contacts;
    }

    private void CollectContacts(SweepInstance s, IReadOnlyList<Hurtbox> hurtboxes, List<ContactEvent> outList)
    {
        var spec = s.Spec;

        // D7(a): a CAPPED carrier (MaxTargets > 0) must spend its capacity on the targets it touched
        // FIRST, not on whichever hurtbox happened to be registered first. Admitting inside the loop
        // below - as this once did for every carrier - meant a non-piercing arrow passing two enemies
        // within one tick hit the one that spawned earlier, even when the other stood in front of it.
        // So a capped carrier's solved contacts are held in `capped` (the ledger and the count stay
        // untouched while the loop runs, so every target is solved against the same state) and admitted
        // in contact order after it. An uncapped carrier never allocates the list and runs the loop
        // exactly as before, which UncappedCarriersAreUnchanged pins bit for bit.
        var capped = spec.MaxTargets > 0 ? new List<ContactEvent>() : null;

        foreach (var t in hurtboxes)
        {
            if (t.EntityId == spec.OwnerId) continue;
            if (t.Invulnerable) continue;
            if (spec.MaxTargets > 0 && s.ContactCount >= spec.MaxTargets) break;

            var alreadyHit = s.Ledger.TryGetValue(t.EntityId, out var lastMs);
            if (alreadyHit)
            {
                if (spec.RehitIntervalMs <= 0) continue;                  // once per sweep
                if (s.ElapsedMs - lastMs < spec.RehitIntervalMs) continue; // channel cadence
            }

            // Height gate is data on the sweep, evaluated BEFORE the ledger is touched — a target
            // failing it must not burn its once-per-sweep slot.
            if (Math.Abs(t.WorldZ - spec.OriginZ) > spec.HeightGate) continue;

            // First touch for a travelling front; sustained overlap for a channel's re-ticks.
            double u, hx, hy;
            if (alreadyHit)
            {
                if (!SweepContact.Overlaps(spec, s.UNow, t.WorldX, t.WorldY, t.Radius)) continue;
                u = s.UNow;
                (hx, hy) = CarrierClosestPoint(spec, u, t.WorldX, t.WorldY);
            }
            else
            {
                var hit = Solve(spec, s.UPrev, s.UNow, t);
                if (!hit.Hit) continue;
                u = hit.U; hx = hit.PointX; hy = hit.PointY;
            }

            var tangent = FrontTangent(spec, u);
            var nx = t.WorldX - hx;
            var ny = t.WorldY - hy;
            var nlen = Math.Sqrt(nx * nx + ny * ny);
            if (nlen > 1e-9) { nx /= nlen; ny /= nlen; }
            else { nx = tangent.X; ny = tangent.Y; }

            var contact = new ContactEvent
            {
                AttackerId = spec.OwnerId,
                TargetId = t.EntityId,
                DamageContext = spec.DamageContext,
                VisualTags = spec.VisualTags,
                WeaponFx = spec.WeaponFx,
                HitPoint = (hx, hy),
                ContactParam = u,
                Tangent = tangent,
                Normal = (nx, ny),
                HitGroup = spec.HitGroup,
            };

            // Capped: hold it; admission waits until every target has been solved (D7a, above).
            if (capped is not null) { capped.Add(contact); continue; }

            s.Ledger[t.EntityId] = s.ElapsedMs;
            s.ContactCount++;
            outList.Add(contact);
        }

        if (capped is null || capped.Count == 0) return;

        // Contact order, then target id (ordinal) so a tie - two targets mirrored about the flight
        // line touch at the same u - resolves the same way on every machine and in every hurtbox order.
        capped.Sort((a, b) =>
        {
            var byParam = a.ContactParam.CompareTo(b.ContactParam);
            return byParam != 0 ? byParam : string.CompareOrdinal(a.TargetId, b.TargetId);
        });
        var room = spec.MaxTargets - s.ContactCount;
        for (var i = 0; i < capped.Count && i < room; i++)
        {
            var c = capped[i];
            s.Ledger[c.TargetId] = s.ElapsedMs;
            s.ContactCount++;
            outList.Add(c);
        }
    }

    /// <summary>Closed-form contact for every carrier kind (Rect falls back to a pose test).</summary>
    public static SweepHit Solve(SweepSpec spec, double uPrev, double uNow, Hurtbox t) =>
        spec.Kind switch
        {
            SweepKind.Arc => SweepContact.Arc(spec, uPrev, uNow, t.WorldX, t.WorldY, t.Radius),
            SweepKind.Disc => SweepContact.Disc(spec, uPrev, uNow, t.WorldX, t.WorldY, t.Radius),
            SweepKind.Line => SweepContact.Line(spec, uPrev, uNow, t.WorldX, t.WorldY, t.Radius),
            // D7(c): a projectile is a point, not a shaft - see SweepContact.Point for why the Line
            // solve drops targets that walk into it.
            SweepKind.Point => SweepContact.Point(spec, uPrev, uNow, t.WorldX, t.WorldY, t.Radius),
            SweepKind.Rect => HitboxGeometry.RectCircle(spec.OriginX, spec.OriginY, spec.FacingDeg,
                                  spec.Width, spec.Height, t.WorldX, t.WorldY, t.Radius)
                              ? new SweepHit(true, uNow, spec.OriginX, spec.OriginY)
                              : SweepHit.None,
            _ => SweepHit.None,
        };

    // ---- geometry: the region the carrier passed through between uPrev and uNow -------------------

    /// <summary>Angle of the blade at progress u (Arc).</summary>
    public static double BladeAngle(SweepSpec spec, double u) =>
        spec.FacingDeg + spec.SweepDir * (-spec.ArcDegrees / 2.0 + spec.ArcDegrees * u);

    private static (double X, double Y) LineTip(SweepSpec spec, double u)
    {
        var rad = PyMath.Radians(spec.FacingDeg);
        return (spec.OriginX + Math.Cos(rad) * spec.Radius * u,
                spec.OriginY + Math.Sin(rad) * spec.Radius * u);
    }

    private static (double X, double Y) PointAt(SweepSpec spec, double u) => LineTip(spec, u);

    /// <summary>The point on the carrier at progress u nearest (px,py) — the contact point.</summary>
    public static (double X, double Y) CarrierClosestPoint(SweepSpec spec, double u, double px, double py)
    {
        switch (spec.Kind)
        {
            case SweepKind.Arc:
            {
                var rad = PyMath.Radians(BladeAngle(spec, u));
                var inner = Math.Max(0, spec.InnerRadius);
                var ax = spec.OriginX + Math.Cos(rad) * inner;
                var ay = spec.OriginY + Math.Sin(rad) * inner;
                var bx = spec.OriginX + Math.Cos(rad) * spec.Radius;
                var by = spec.OriginY + Math.Sin(rad) * spec.Radius;
                return HitboxGeometry.ClosestPointOnSegment(ax, ay, bx, by, px, py);
            }
            case SweepKind.Disc:
            {
                var dx = px - spec.OriginX;
                var dy = py - spec.OriginY;
                var d = Math.Sqrt(dx * dx + dy * dy);
                var rr = spec.Radius * u;
                if (d < 1e-9) return (spec.OriginX + rr, spec.OriginY);
                return (spec.OriginX + dx / d * rr, spec.OriginY + dy / d * rr);
            }
            case SweepKind.Line:
            {
                var (ex, ey) = LineTip(spec, u);
                return HitboxGeometry.ClosestPointOnSegment(spec.OriginX, spec.OriginY, ex, ey, px, py);
            }
            case SweepKind.Point:
                return PointAt(spec, u);
            default:
                return (spec.OriginX, spec.OriginY);
        }
    }

    /// <summary>Unit direction the front is travelling at progress u.</summary>
    public static (double X, double Y) FrontTangent(SweepSpec spec, double u)
    {
        switch (spec.Kind)
        {
            case SweepKind.Arc:
            {
                // Perpendicular to the blade, in the direction of travel.
                var rad = PyMath.Radians(BladeAngle(spec, u) + spec.SweepDir * 90.0);
                return (Math.Cos(rad), Math.Sin(rad));
            }
            case SweepKind.Disc:
                return (0, 0);   // radial: callers use Normal
            default:
            {
                var rad = PyMath.Radians(spec.FacingDeg);
                return (Math.Cos(rad), Math.Sin(rad));
            }
        }
    }
}
