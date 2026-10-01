using Godot;
using Game1.Core.Vfx;

namespace Game1.Godot;

/// <summary>
/// Renders an entity's statuses as concentric ground rings — the consumer that makes the live-state
/// channel visible.
///
/// Until now nothing rendered statuses on enemies at all: <c>VisualEffects</c> was a boolean set
/// that CombatWorld never read, so a burning, frozen, poisoned enemy looked exactly like a healthy
/// one. That is a readability hole, not a polish gap.
///
/// Deliberately on the 3D path, as a child of the entity, rather than a 2D screen overlay: a
/// billboarded child inherits depth-occlusion and perspective scaling for free, so the aura hides
/// behind terrain and shrinks with distance. A screen-space ring would have to re-implement both —
/// and until it did, would float over hills it should be behind.
///
/// Rings are POOLED and mutated in place. Statuses persist for seconds, so respawning geometry each
/// frame would churn the budget for no visual difference; instead the aura reserves once per ring
/// and releases when the ring retires.
///
/// Three channels carry the identity, and for a long time only one of them did any work:
///   • HUE, from the row. Fails at distance, fails on bright ground, fails for a colourblind player.
///   • SHAPE, from the row's shape word through <c>VisualRows.ShapeFor</c> — the ring is built facet
///     by facet, so a hexagonal shield, a faceted freeze and a smooth regeneration are genuinely
///     different hoops rather than one torus in three colours.
///   • DECORATION, from the row's sibling word — see <see cref="StatusDecor"/>.
/// </summary>
public partial class StatusAura : Node3D
{
    /// <summary>Beyond this the rings stop reading as separate and start reading as noise.</summary>
    private const int MaxRings = 4;

    private const float BaseRadius = 0.55f;
    private const float RingStep = 0.22f;

    /// <summary>The ring resolution a shape word of `rounded` (facets 0, meaning SMOOTH) asks for.
    /// The table's convention is that a consumer substitutes its own smooth default rather than
    /// trying to draw a 0-gon.</summary>
    private const int SmoothFacets = 40;

    /// <summary>The rim ripple is authored on the impact-rim scale, where it is read on a burst that
    /// exists for a fifth of a second. An aura is on screen for the whole status and sits under a
    /// character, so the same amplitude would be a sculpture; a third of it is a silhouette.</summary>
    private const float RippleGain = 0.35f;

    private const int RingTubeVerts = 5;

    /// <summary>Decorators sit above the ring's own alpha so they still read once the ring has faded
    /// toward the end of a status — they are the channel that survives distance.</summary>
    private const float DecorGain = 1.35f;

    private sealed class Ring
    {
        public required MeshInstance3D Mesh;
        public required StandardMaterial3D Mat;
        public required StatusDecor Decor;

        /// <summary>Held across frames, so it is released through a token that knows its own
        /// scope and class — a bare Release(cost) defaults to Combat and would corrupt the
        /// counters if this aura ever moved to another scope. Named Budget, not Hold, because the
        /// ring also owns a sequencer HOLD and the two meant entirely different things.</summary>
        public VfxBudget.Reservation Budget;
        public bool Reserved;

        /// <summary>The status occupying this slot. A slot is claimed by TAG and kept until the
        /// status retires, which is the whole point — see Sync.</summary>
        public string Tag = "";
        /// <summary>The status is currently applied. False while the ring plays out its fade.</summary>
        public bool Live;

        /// <summary>Birth ramp and death ramp. Held while the status is present, released when it
        /// expires; the ring frees its slot and its budget when the sequence finishes.</summary>
        public Sequence? Seq;
        public bool Fading;
        /// <summary>Whatever the birth ramp had reached at the moment of release, so a status that
        /// expires before it finished appearing fades from where it was rather than snapping to
        /// full and then falling.</summary>
        public float FadeFrom = 1f;

        // The geometry inputs the current mesh was built from. Rebuilding is not per-frame work:
        // these change only when the status's stacks, shape or expiry state change.
        public int MeshFacets = -1;
        public int MeshRippleFreq = -1;
        public float MeshRipple = -1f;
        public float MeshTube = -1f;

        // What Apply decided this frame; _Process animates around it, so the status logic runs at
        // the combat tick while the motion stays smooth at frame rate.
        public string Motion = "out";
        public float BaseRadius;
        /// <summary>Thickness is no longer carried here: it is baked into the ring mesh's stroke by
        /// Rebuild, so nothing per-frame has to know it.</summary>
        public float BaseAlpha;
        public Color Colour = Colors.White;
        /// <summary>Per-ring offset so stacked auras never move in lockstep — two rings breathing in
        /// perfect sync read as one thick ring, which defeats the point of having two.</summary>
        public float Phase;
    }

    private readonly List<Ring> _rings = new();
    private float _bodyRadius = 0.5f;
    private double _t;

    public static StatusAura Attach(Node3D host, float bodyRadius)
    {
        var a = new StatusAura { Name = "StatusAura", _bodyRadius = Mathf.Max(0.25f, bodyRadius) };
        host.AddChild(a);
        return a;
    }

    /// <summary>
    /// Bring the rings in line with the entity's current statuses. Called every frame; cheap because it
    /// mutates rather than rebuilds.
    ///
    /// Rings are keyed by TAG and hold a slot from the moment the status appears until it retires.
    /// They used to be keyed by position in an alphabetically sorted snapshot, which meant applying
    /// or expiring ONE status silently re-dealt every other ring's colour and radius in the same
    /// frame — and the comment sitting here claimed the exact opposite. On any enemy carrying two or
    /// more statuses, which is normal the moment an enchanted weapon lands, the whole aura churned.
    ///
    /// When more statuses are present than there are rings, the extra ones simply do not draw.
    /// First-come is the right rule for that and alphabetical is the wrong one: which status loses
    /// its ring must not change because an unrelated one arrived.
    /// </summary>
    public void Sync(StatusVisualSnapshot? snapshot)
    {
        // Retire slots whose status is gone — RELEASE, not free: the ring plays its decay first, so
        // an expiring status fades out instead of vanishing between two frames.
        foreach (var r in _rings)
            if (r.Live && (snapshot is null || !snapshot.Has(r.Tag)))
                StartFade(r);

        if (snapshot is null || snapshot.Count == 0) return;

        // Statuses already holding a slot are refreshed FIRST, so a newcomer can never be handed a
        // slot that belongs to something still applied. Newcomers are then ordered by tag, so which
        // one wins the last free ring is deterministic rather than dictionary order.
        List<StatusVisualState>? newcomers = null;
        foreach (var s in snapshot.ByTag.Values)
        {
            var slot = SlotOf(s.Tag);
            if (slot >= 0) Apply(slot, s);
            else (newcomers ??= new List<StatusVisualState>()).Add(s);
        }

        if (newcomers is null) return;
        newcomers.Sort((a, b) => string.Compare(a.Tag, b.Tag, StringComparison.OrdinalIgnoreCase));
        foreach (var s in newcomers)
        {
            var slot = FreeSlot();
            if (slot < 0) break;
            Apply(slot, s);
        }
    }

    /// <summary>The slot currently claimed by a tag, fading ones included — a status re-applied
    /// while its ring is still fading takes its own ring back rather than being dealt a new one.</summary>
    private int SlotOf(string tag)
    {
        for (var i = 0; i < _rings.Count; i++)
        {
            var r = _rings[i];
            if ((r.Live || r.Fading) && string.Equals(r.Tag, tag, StringComparison.OrdinalIgnoreCase))
                return i;
        }
        return -1;
    }

    /// <summary>Lowest unclaimed slot, growing the pool on demand. A fading ring still owns its slot
    /// until its sequence finishes, or a newcomer would draw over the fade.</summary>
    private int FreeSlot()
    {
        for (var i = 0; i < MaxRings; i++)
        {
            if (i >= _rings.Count) { _rings.Add(CreateRing()); return i; }
            if (!_rings[i].Live && !_rings[i].Fading) return i;
        }
        return -1;
    }

    private void Apply(int slot, StatusVisualState s)
    {
        var ring = _rings[slot];

        if (!ring.Reserved)
        {
            // Auras are held, not one-shot: reserve once, at body-detail priority so they thin
            // before any player-facing tell does.
            ring.Budget = VfxBudget.Take(1, VfxBudget.Priority.BodyDetail);
            ring.Reserved = ring.Budget.Granted;
            if (!ring.Reserved) { ring.Mesh.Visible = false; return; }
        }

        var row = VisualTheme.Rows.Resolve(new[] { s.Tag });
        var colour = new Color(row.Hue.R / 255f, row.Hue.G / 255f, row.Hue.B / 255f);

        // A slot that was empty, or was fading, starts its birth ramp over. A status merely
        // refreshed keeps the sequence it already has, or every re-application would blink.
        if (ring.Seq is null || ring.Fading || !string.Equals(ring.Tag, s.Tag, StringComparison.OrdinalIgnoreCase))
        {
            ring.Seq = new Sequence(SpecFor(row.Archetype));
            ring.Fading = false;
            ring.FadeFrom = 1f;
        }
        ring.Live = true;
        ring.Tag = s.Tag;

        // Stacks widen the band; time remaining fades it. Urgency rides radius and alpha, never a
        // blink rate — frequency is an attention axis, not an intensity one, and a fast pulse on a
        // common effect is the single most fatiguing thing a game can do.
        var radius = _bodyRadius + BaseRadius + slot * RingStep;
        var thickness = Mathf.Lerp(0.035f, 0.085f, (float)s.StackFraction);
        var alpha = Mathf.Lerp(0.18f, 0.62f, (float)s.Remaining01);

        // The closing fifth reads as a distinct state rather than just "dimmer": the band tightens
        // and brightens, so an expiring freeze or a shield about to break is legible at a glance.
        if (s.Expiring)
        {
            thickness *= 0.6f;
            alpha = Mathf.Max(alpha, 0.45f);
        }

        // SHAPE. The ring was a TorusMesh, which is one hoop however many shape words the rows
        // ship — so a hexagonal shield, a faceted freeze and a smooth regeneration were the same
        // object in three colours. It is now the same Gen.Circle + Deform.Wave + TubeMesh path the
        // skill assemblies use, so a status hoop and a skill ring are made of one material.
        var shape = VisualTheme.Rows.ShapeFor(row.Shape);
        var facets = shape.Facets > 2 ? shape.Facets : SmoothFacets;
        // Built at unit radius and scaled by the instance, so the mesh survives the per-frame radius
        // animation untouched; the stroke is pre-divided by the radius that scale will restore.
        var tube = 0.5f * thickness / Mathf.Max(0.05f, radius);
        Rebuild(ring, facets, shape.Ripple * RippleGain, shape.RippleFreq, tube);

        ring.Decor.Show(row.Sibling);

        ring.Motion = string.IsNullOrEmpty(row.Motion) ? "out" : row.Motion;
        ring.Colour = colour;
        ring.BaseRadius = radius;
        ring.BaseAlpha = alpha;
        ring.Phase = slot * 0.37f;
        ring.Mesh.Visible = true;
    }

    /// <summary>
    /// Rebuild the ring geometry only when the inputs that decide it actually change. These live for
    /// seconds and the inputs are discrete — stacks, the shape word, the expiry flag — so a per-frame
    /// rebuild would be pure waste.
    /// </summary>
    private static void Rebuild(Ring r, int facets, float ripple, int freq, float tube)
    {
        if (r.MeshFacets == facets && r.MeshRippleFreq == freq
            && Mathf.IsEqualApprox(r.MeshRipple, ripple) && Mathf.IsEqualApprox(r.MeshTube, tube))
            return;

        r.MeshFacets = facets;
        r.MeshRippleFreq = freq;
        r.MeshRipple = ripple;
        r.MeshTube = tube;

        // Gen.Circle already lies in the ground plane, so unlike the torus it needs no standing
        // rotation — which is why the motion code's default tilt is now zero rather than a quarter turn.
        var s = Gen.Circle(1f, facets);
        // Waved along UP, exactly as the skill assembler does it: the corrugation is what reads from
        // the side, and Deform's resonance guard is what keeps a ripple whose frequency divides the
        // facet count from evaluating to exactly zero at every sample.
        if (ripple > 0f && freq > 0) Deform.Wave(s, ripple, freq, Vector3.Up);
        r.Mesh.Mesh = TubeMesh.Build(s.Curves, Mathf.Max(0.004f, tube), RingTubeVerts);
    }

    /// <summary>
    /// The aura's envelope, and the first production caller <see cref="Sequence"/> has ever had for
    /// its held mode. Rings used to pop in at full alpha and vanish in a single frame.
    ///
    /// Two phases only, and the absence of a third is the design: the middle of a status has no
    /// duration a clock could know — it lasts exactly as long as the simulation says it does — so
    /// there is nothing for a phase to measure. The ramp in and the ramp out are the only parts
    /// presentation owns. Archetype sets their manners, the same lever it pulls for an impact:
    /// pressure arrives and leaves fast, deliberate settles, structure is slow and even.
    ///
    /// The cross-fade is zero because this consumer reads PROGRESS, never phase weights — the two
    /// ramps are themselves the fade, and a blend window between them would only make the parked
    /// hold report a decay that had not started.
    /// </summary>
    private static SequenceSpec SpecFor(string archetype)
    {
        var (rise, fall) = archetype switch
        {
            "pressure" => (110.0, 190.0),
            "deliberate" => (300.0, 420.0),
            "structure" => (260.0, 360.0),
            "volatile" => (90.0, 300.0),
            _ => (200.0, 320.0),
        };
        return new SequenceSpec
        {
            Phases =
            {
                new PhaseSpec(PhaseKind.Telegraph, rise, Ease.Out),
                new PhaseSpec(PhaseKind.Decay, fall, Ease.In),
            },
            Hold = HoldMode.WhileHeld,
            CrossFadeMs = 0,
        };
    }

    /// <summary>
    /// MOTION: each status moves the way its row says it moves.
    ///
    /// The auras were correct and completely static — seventeen different statuses rendered as the
    /// same flat hoop in seventeen colours, which asks the player to memorise a palette. The rows
    /// have always carried a motion word for each one, and it is exactly the distinction that makes
    /// them readable at a glance without a legend: burn RISES off the body, poison and bleed SINK,
    /// freeze CONTRACTS inward, shock pushes OUT, stun and shield PRECESS, haste slides ACROSS.
    ///
    /// Animated here rather than in Apply so the motion runs at frame rate while the status logic
    /// stays on the combat tick. Amplitudes are small on purpose: this is a readability cue sitting
    /// under a character, not an effect competing with the fight above it.
    /// </summary>
    public override void _Process(double delta)
    {
        _t += delta;
        var dtMs = delta * 1000.0;
        var anyVisible = false;

        foreach (var r in _rings)
        {
            var seq = r.Seq;
            if (!r.Reserved || seq is null || (!r.Live && !r.Fading)) continue;

            if (r.Fading) seq.Advance(dtMs);
            else
            {
                // A held aura has an entry ramp, an indefinite middle and an exit ramp. Running the
                // clock through that middle would be worse than useless: WhileHeld LOOPS the phase
                // list, so the entry ramp would replay every few hundred milliseconds and a status
                // that had not changed would visibly re-fade in. Park the clock EXACTLY at the end
                // of the ramp — not one frame past it, or a long frame would carry it into the decay
                // phase and the release that follows would start a fade already partly run.
                var rise = seq.Spec.Phases.Count > 0 ? seq.Spec.Phases[0].DurationMs : 0.0;
                var toRise = rise - seq.ElapsedMs;
                if (toRise > 0) seq.Advance(Math.Min(dtMs, toRise));
            }

            if (r.Fading && seq.Finished) { FreeRing(r); continue; }

            var env = r.Fading
                ? r.FadeFrom * (1f - (float)seq.ProgressOf(PhaseKind.Decay))
                : (float)seq.ProgressOf(PhaseKind.Telegraph);

            var cycle = (float)((_t * 0.7 + r.Phase) % 1.0);     // 0..1, ~1.4s per loop
            var radius = r.BaseRadius;
            var alpha = r.BaseAlpha;
            var lift = 0.06f;
            var tiltX = 0f;
            var yaw = 0f;
            var side = 0f;

            switch (r.Motion)
            {
                case "up":
                    // A band leaving the body and thinning as it goes.
                    lift = 0.06f + 0.85f * cycle;
                    alpha *= 1f - cycle * 0.75f;
                    radius *= 1f + 0.10f * cycle;
                    break;

                case "down":
                    // The same band, falling: the read is "something is draining out of you".
                    lift = 0.90f - 0.84f * cycle;
                    alpha *= 0.35f + 0.65f * cycle;
                    break;

                case "in":
                    radius *= 1f - 0.20f * cycle;
                    alpha *= 0.55f + 0.45f * cycle;               // tightens AND firms up
                    break;

                case "out":
                    radius *= 1f + 0.24f * cycle;
                    alpha *= 1f - 0.55f * cycle;
                    break;

                case "orbit":
                    // A ring is rotationally symmetric about its own axis, so spinning it there is
                    // invisible. Tilting it and PRECESSING that tilt is the version you can see.
                    tiltX = 0.22f;
                    yaw = cycle * Mathf.Tau;
                    break;

                case "across":
                    side = Mathf.Sin(cycle * Mathf.Tau) * 0.16f;
                    break;
            }

            var centre = new Vector3(side, lift, 0);
            r.Mesh.Position = centre;
            r.Mesh.Rotation = new Vector3(tiltX, yaw, 0);
            r.Mesh.Scale = Vector3.One * radius;
            r.Mat.AlbedoColor = new Color(r.Colour, Mathf.Clamp(alpha * env, 0f, 1f));

            // Decorators ride the ring's own animated centre and radius, so they stay ON the thing
            // they decorate through every motion word rather than orbiting a static circle.
            if (r.Decor.Active)
                r.Decor.Animate(centre, radius, cycle, r.Colour, Mathf.Clamp(alpha * env * DecorGain, 0f, 1f));

            anyVisible = true;
        }

        // Visibility is decided HERE and not in Sync, because the last ring of a cleared snapshot is
        // still fading for a few hundred milliseconds after Sync has stopped hearing about it.
        Visible = anyVisible;
    }

    private Ring CreateRing()
    {
        var mat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            AlbedoColor = new Color(1, 1, 1, 0),
        };
        var mesh = new MeshInstance3D
        {
            MaterialOverride = mat,
            Position = new Vector3(0, 0.06f, 0),
            Visible = false,
        };
        AddChild(mesh);
        return new Ring { Mesh = mesh, Mat = mat, Decor = StatusDecor.Attach(this) };
    }

    /// <summary>Begin the exit ramp. The slot and the budget stay held until the ramp finishes.</summary>
    private static void StartFade(Ring r)
    {
        r.Live = false;
        if (r.Seq is null || !r.Reserved) { FreeRing(r); return; }

        r.FadeFrom = (float)r.Seq.ProgressOf(PhaseKind.Telegraph);
        r.Fading = true;
        r.Seq.Release();
    }

    /// <summary>Hand back everything the ring holds. Idempotent, because it is reached from the fade
    /// finishing, from a status that never got its budget, and from the host dying mid-fade.</summary>
    private static void FreeRing(Ring r)
    {
        if (r.Reserved) { r.Budget.Release(); r.Reserved = false; }
        r.Decor.Clear();
        // Teardown reaches here too, and the budget must come back whether or not the mesh behind it
        // is still alive — the release is what matters, the hide is only housekeeping.
        if (GodotObject.IsInstanceValid(r.Mesh)) r.Mesh.Visible = false;
        r.Live = false;
        r.Fading = false;
        r.Seq = null;
        r.Tag = "";
    }

    public override void _ExitTree()
    {
        // Held reservations must be returned even when the owner dies mid-status, or a long session
        // leaks budget until nothing new can spawn. The decorator holds its own reservation, so
        // freeing the ring is what releases both.
        foreach (var r in _rings) FreeRing(r);
    }
}
