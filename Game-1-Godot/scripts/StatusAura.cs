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
/// </summary>
public partial class StatusAura : Node3D
{
    /// <summary>Beyond this the rings stop reading as separate and start reading as noise.</summary>
    private const int MaxRings = 4;

    private const float BaseRadius = 0.55f;
    private const float RingStep = 0.22f;

    private sealed class Ring
    {
        public required MeshInstance3D Mesh;
        public required StandardMaterial3D Mat;
        public required TorusMesh Torus;
        public string Tag = "";
        /// <summary>Held across frames, so it is released through a token that knows its own
        /// scope and class — a bare Release(cost) defaults to Combat and would corrupt the
        /// counters if this aura ever moved to another scope.</summary>
        public VfxBudget.Reservation Hold;
        public bool Reserved;

        // What Apply decided this frame; _Process animates around it, so the status logic runs at
        // the combat tick while the motion stays smooth at frame rate.
        public string Motion = "out";
        public float BaseRadius;
        public float BaseThickness;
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
    /// </summary>
    public void Sync(StatusVisualSnapshot? snapshot)
    {
        if (snapshot is null || snapshot.Count == 0)
        {
            // The overwhelmingly common case: no statuses. Retire anything showing and do no work.
            if (Visible)
            {
                foreach (var r in _rings) Retire(r);
                Visible = false;
            }
            return;
        }

        // Ordered by TAG, not by time. Sorting by remaining-time was self-defeating: it is exactly
        // the key that changes every frame, so rings swapped radius continuously — the comment that
        // used to sit here claimed the opposite of what the code did. A stable alphabetical order
        // means a given status keeps its ring for as long as it is applied.
        var states = snapshot.ByTag.Values
            .OrderBy(s => s.Tag, StringComparer.OrdinalIgnoreCase)
            .Take(MaxRings)
            .ToList();

        for (var i = 0; i < states.Count; i++) Apply(i, states[i]);
        for (var i = states.Count; i < _rings.Count; i++) Retire(_rings[i]);
        Visible = states.Count > 0;
    }

    private void Apply(int index, StatusVisualState s)
    {
        while (_rings.Count <= index) _rings.Add(CreateRing());
        var ring = _rings[index];

        if (!ring.Reserved)
        {
            // Auras are held, not one-shot: reserve once, at body-detail priority so they thin
            // before any player-facing tell does.
            ring.Hold = VfxBudget.Take(1, VfxBudget.Priority.BodyDetail);
            ring.Reserved = ring.Hold.Granted;
            if (!ring.Reserved) { ring.Mesh.Visible = false; return; }
        }

        var row = VisualTheme.Rows.Resolve(new[] { s.Tag });
        var colour = new Color(row.Hue.R / 255f, row.Hue.G / 255f, row.Hue.B / 255f);

        // Stacks widen the band; time remaining fades it. Urgency rides radius and alpha, never a
        // blink rate — frequency is an attention axis, not an intensity one, and a fast pulse on a
        // common effect is the single most fatiguing thing a game can do.
        var radius = _bodyRadius + BaseRadius + index * RingStep;
        var thickness = Mathf.Lerp(0.035f, 0.085f, (float)s.StackFraction);
        var alpha = Mathf.Lerp(0.18f, 0.62f, (float)s.Remaining01);

        // The closing fifth reads as a distinct state rather than just "dimmer": the band tightens
        // and brightens, so an expiring freeze or a shield about to break is legible at a glance.
        if (s.Expiring)
        {
            thickness *= 0.6f;
            alpha = Mathf.Max(alpha, 0.45f);
        }

        ring.Motion = string.IsNullOrEmpty(row.Motion) ? "out" : row.Motion;
        ring.Colour = colour;
        ring.BaseRadius = radius;
        ring.BaseThickness = thickness;
        ring.BaseAlpha = alpha;
        ring.Phase = index * 0.37f;
        ring.Mesh.Visible = true;
        ring.Tag = s.Tag;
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
        foreach (var r in _rings)
        {
            if (!r.Reserved || !r.Mesh.Visible) continue;

            var cycle = (float)((_t * 0.7 + r.Phase) % 1.0);     // 0..1, ~1.4s per loop
            var radius = r.BaseRadius;
            var alpha = r.BaseAlpha;
            var lift = 0.06f;
            var tiltX = Mathf.Pi / 2f;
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
                    // A torus is rotationally symmetric, so spinning it about its own axis is
                    // invisible. Tilting it and PRECESSING that tilt is the version you can see.
                    tiltX = Mathf.Pi / 2f + 0.22f;
                    yaw = cycle * Mathf.Tau;
                    break;

                case "across":
                    side = Mathf.Sin(cycle * Mathf.Tau) * 0.16f;
                    break;
            }

            r.Torus.OuterRadius = radius;
            r.Torus.InnerRadius = Mathf.Max(0.01f, radius - r.BaseThickness);
            r.Mesh.Position = new Vector3(side, lift, 0);
            r.Mesh.Rotation = new Vector3(tiltX, yaw, 0);
            r.Mat.AlbedoColor = new Color(r.Colour, Mathf.Clamp(alpha, 0f, 1f));
        }
    }

    private Ring CreateRing()
    {
        var torus = new TorusMesh { InnerRadius = 0.5f, OuterRadius = 0.55f };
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
            Mesh = torus,
            MaterialOverride = mat,
            Position = new Vector3(0, 0.06f, 0),
            Rotation = new Vector3(Mathf.Pi / 2, 0, 0),   // lay flat on the ground
            Visible = false,
        };
        AddChild(mesh);
        return new Ring { Mesh = mesh, Mat = mat, Torus = torus };
    }

    private static void Retire(Ring r)
    {
        if (r.Reserved) { r.Hold.Release(); r.Reserved = false; }
        r.Mesh.Visible = false;
        r.Tag = "";
    }

    public override void _ExitTree()
    {
        // Held reservations must be returned even when the owner dies mid-status, or a long session
        // leaks budget until nothing new can spawn.
        foreach (var r in _rings) if (r.Reserved) { r.Hold.Release(); r.Reserved = false; }
    }
}
