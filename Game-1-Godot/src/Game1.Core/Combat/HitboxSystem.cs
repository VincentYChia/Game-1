namespace Game1.Core.Combat;

/// <summary>
/// Port of Combat/hitbox_system.py — melee collision. World-space tiles;
/// angles in degrees, 0 = right, 90 = down (pygame y-down; the Godot
/// presentation layer maps to 3D, the sim keeps this convention).
/// </summary>
public sealed class HitboxDefinition
{
    public string Shape = "arc";          // "circle", "arc", "rect", "line"
    public double Radius = 1.5;
    public double ArcDegrees = 90.0;
    public double Width = 1.0;
    public double Height = 0.5;
    public double Length = 2.0;
    public double OffsetForward = 0.8;
    public double OffsetLateral = 0.0;
    public bool Piercing;

    public (double X, double Y) ComputeWorldPosition(
        double entityX, double entityY, double facingAngle)
    {
        var angleRad = PyMath.Radians(facingAngle);
        var wx = entityX + Math.Cos(angleRad) * OffsetForward;
        var wy = entityY + Math.Sin(angleRad) * OffsetForward;

        if (OffsetLateral != 0)
        {
            var perpRad = angleRad + Math.PI / 2.0;
            wx += Math.Cos(perpRad) * OffsetLateral;
            wy += Math.Sin(perpRad) * OffsetLateral;
        }

        return (wx, wy);
    }
}

public sealed class ActiveHitbox
{
    public HitboxDefinition Definition;
    public double WorldX;
    public double WorldY;
    public double FacingAngle;
    public string OwnerId;
    public double RemainingMs;
    public Dictionary<string, object?> DamageContext;
    public HashSet<string> Hits = new();

    /// <summary>
    /// CR4 (plan delta section 4, row CR4): true for a hitbox that should re-sample its attacker's
    /// live pose every tick it is active — a weapon or limb swing. False (the default) for one that
    /// is anchored where it spawned and must stay there: an AoE-on-impact explosion
    /// (<see cref="ProjectileSystem.Update"/>'s own <c>SpawnHitbox</c> call, which never sets this),
    /// a ground effect, or any other pre-CR4 caller. Every existing spawn site compiles and behaves
    /// exactly as before — this flag opts a hitbox IN to the new per-tick resampling in
    /// <see cref="HitboxSystem.Update"/>; it is never on by default.
    /// </summary>
    public bool TrackOwner;

    public ActiveHitbox(HitboxDefinition definition, double worldX, double worldY,
                        double facingAngle, string ownerId, double durationMs,
                        Dictionary<string, object?> damageContext, bool trackOwner = false)
    {
        Definition = definition;
        WorldX = worldX;
        WorldY = worldY;
        FacingAngle = facingAngle;
        OwnerId = ownerId;
        RemainingMs = durationMs;
        DamageContext = damageContext;
        TrackOwner = trackOwner;
    }
}

public sealed class Hurtbox
{
    public string EntityId;
    public double Radius;
    public double WorldX;
    public double WorldY;
    /// <summary>Height, for the swept-attack height gate. Defaults to 0 so the flat 2D case — and
    /// every golden-pinned path — behaves exactly as before (roadmap principle 5: 2D is a subset of 3D).</summary>
    public double WorldZ;
    public bool Invulnerable;

    public Hurtbox(string entityId, double radius)
    {
        EntityId = entityId;
        Radius = radius;
    }
}

public sealed class HitboxSystem
{
    /// <summary>
    /// CR4: supplies a live sample point for a <see cref="ActiveHitbox.TrackOwner"/> hitbox, each
    /// tick it is active. The caller (CombatWorld) is expected to prefer the attacker's own
    /// weapon/limb bone — read off <c>BodyPoseSolver.JointGlobals</c> via the body's own
    /// <c>SocketWorld</c> — when the body currently resolves one for its attack, and otherwise fall
    /// back to the attacker's live root; either answer is strictly more "live" than the single
    /// <see cref="HitboxDefinition.ComputeWorldPosition"/> a hitbox was given at spawn and then froze
    /// at for its whole active window (the legacy gap this row closes). Returning false means "the
    /// owner cannot be resolved at all right now" (dead, despawned): the hitbox then keeps whatever
    /// position it already had, exactly as every hitbox did before CR4.
    /// </summary>
    public delegate bool PoseProvider(string ownerId, out double x, out double y);

    /// <summary>Null by default — every existing test and <see cref="ProjectileSystem"/>'s own
    /// AoE-on-impact spawn never sets this and never spawns a <c>TrackOwner</c> hitbox, so both see
    /// byte-identical behaviour to before CR4. Set once by CombatWorld once PersonBody/CreatureBody
    /// exist.</summary>
    public PoseProvider? Poses;

    public List<ActiveHitbox> ActiveHitboxes = new();
    // Python dict preserves insertion order; iteration order matters for the
    // order hit events are emitted in — mirror with an ordered list + index.
    private readonly List<Hurtbox> _hurtboxOrder = new();
    private readonly Dictionary<string, Hurtbox> _hurtboxes = new();

    public IReadOnlyList<Hurtbox> Hurtboxes => _hurtboxOrder;

    public Hurtbox RegisterHurtbox(string entityId, double radius)
    {
        var hb = new Hurtbox(entityId, radius);
        // Python dict: assigning an existing key keeps its insertion slot.
        if (_hurtboxes.TryGetValue(entityId, out var existing))
            _hurtboxOrder[_hurtboxOrder.IndexOf(existing)] = hb;
        else
            _hurtboxOrder.Add(hb);
        _hurtboxes[entityId] = hb;
        return hb;
    }

    public void UnregisterHurtbox(string entityId)
    {
        if (_hurtboxes.Remove(entityId, out var hb))
            _hurtboxOrder.Remove(hb);
    }

    public Hurtbox? GetHurtbox(string entityId) =>
        _hurtboxes.TryGetValue(entityId, out var hb) ? hb : null;

    public void UpdateHurtboxPosition(string entityId, double worldX, double worldY)
    {
        if (_hurtboxes.TryGetValue(entityId, out var hb))
        {
            hb.WorldX = worldX;
            hb.WorldY = worldY;
        }
    }

    /// <summary>Position with height, for swept attacks that honour a height gate.</summary>
    public void UpdateHurtboxPosition(string entityId, double worldX, double worldY, double worldZ)
    {
        if (_hurtboxes.TryGetValue(entityId, out var hb))
        {
            hb.WorldX = worldX;
            hb.WorldY = worldY;
            hb.WorldZ = worldZ;
        }
    }

    public ActiveHitbox SpawnHitbox(HitboxDefinition definition,
                                    (double X, double Y) worldPos,
                                    double facingAngle, string ownerId,
                                    double durationMs,
                                    Dictionary<string, object?> damageContext,
                                    bool trackOwner = false)
    {
        var hb = new ActiveHitbox(definition, worldPos.X, worldPos.Y,
                                  facingAngle, ownerId, durationMs, damageContext, trackOwner);
        ActiveHitboxes.Add(hb);
        return hb;
    }

    /// <summary>Advance timers, check collisions, return hits (in Python's
    /// hitbox-then-hurtbox iteration order).</summary>
    public List<HitEvent> Update(double dtMs)
    {
        var hits = new List<HitEvent>();
        var expired = new List<ActiveHitbox>();

        foreach (var hitbox in ActiveHitboxes)
        {
            hitbox.RemainingMs -= dtMs;
            if (hitbox.RemainingMs <= 0)
            {
                expired.Add(hitbox);
                continue;
            }

            // CR4: a TrackOwner hitbox re-samples its attacker's live pose every tick it is active,
            // instead of staying at the single ComputeWorldPosition it was given at spawn. FacingAngle
            // is deliberately never touched here: an attack's orientation commits at spawn (the same
            // "facing deliberately does not track" rule SweepSystem's owner-anchor follows), so this
            // changes WHERE a hitbox samples from, never whether it can be re-aimed mid-swing. A
            // hitbox spawned with TrackOwner false — every pre-CR4 call site, and every AoE-on-impact
            // explosion — is never touched here, even when Poses is wired.
            if (hitbox.TrackOwner && Poses is not null && Poses(hitbox.OwnerId, out var bx, out var by))
            {
                hitbox.WorldX = bx;
                hitbox.WorldY = by;
            }

            foreach (var hurtbox in _hurtboxOrder)
            {
                if (hurtbox.EntityId == hitbox.OwnerId) continue;
                if (hitbox.Hits.Contains(hurtbox.EntityId) && !hitbox.Definition.Piercing) continue;
                if (hurtbox.Invulnerable) continue;

                if (CheckCollision(hitbox, hurtbox))
                {
                    hitbox.Hits.Add(hurtbox.EntityId);
                    hits.Add(new HitEvent(
                        attackerId: hitbox.OwnerId,
                        targetId: hurtbox.EntityId,
                        damageContext: hitbox.DamageContext,
                        hitPosition: (hurtbox.WorldX, hurtbox.WorldY),
                        isProjectile: false));
                }
            }
        }

        foreach (var hb in expired)
            ActiveHitboxes.Remove(hb);

        return hits;
    }

    public void Clear() => ActiveHitboxes.Clear();

    public bool CheckCollision(ActiveHitbox hitbox, Hurtbox hurtbox) =>
        hitbox.Definition.Shape switch
        {
            "circle" => CollidesCircleCircle(hitbox, hurtbox),
            "arc" => CollidesArcCircle(hitbox, hurtbox),
            "rect" => CollidesRectCircle(hitbox, hurtbox),
            "line" => CollidesLineCircle(hitbox, hurtbox),
            _ => false,
        };

    // The maths lives once in HitboxGeometry so the swept-attack system reuses the same certified
    // primitives instead of a second copy. These delegates are behaviour-identical (golden-pinned).

    private static bool CollidesCircleCircle(ActiveHitbox h, Hurtbox t) =>
        HitboxGeometry.CircleCircle(h.WorldX, h.WorldY, h.Definition.Radius,
                                    t.WorldX, t.WorldY, t.Radius);

    private static bool CollidesArcCircle(ActiveHitbox h, Hurtbox t) =>
        HitboxGeometry.ArcCircle(h.WorldX, h.WorldY, h.FacingAngle,
                                 h.Definition.Radius, h.Definition.ArcDegrees,
                                 t.WorldX, t.WorldY, t.Radius);

    private static bool CollidesRectCircle(ActiveHitbox h, Hurtbox t) =>
        HitboxGeometry.RectCircle(h.WorldX, h.WorldY, h.FacingAngle,
                                  h.Definition.Width, h.Definition.Height,
                                  t.WorldX, t.WorldY, t.Radius);

    private static bool CollidesLineCircle(ActiveHitbox h, Hurtbox t) =>
        HitboxGeometry.LineCircle(h.WorldX, h.WorldY, h.FacingAngle, h.Definition.Length,
                                  t.WorldX, t.WorldY, t.Radius);
}
