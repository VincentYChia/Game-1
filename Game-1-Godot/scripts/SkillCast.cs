using Godot;
using Game1.Core.Vfx;

namespace Game1.Godot;

/// <summary>
/// Renders a derived <see cref="SkillVisual"/> in the world: assemble once, draw cheaply, live for a
/// while, leave.
///
/// This is the piece that was missing between the grammar and the game. The assembly engine
/// (<see cref="Assembler"/>, deform / echo / recursive binds) existed and was only ever driven from
/// the VFX Lab, so nothing a player could see used it. Meanwhile the in-game path had four hardcoded
/// primitives and every skill resolved to the same one. This node closes that gap and nothing else:
/// it owns no shapes of its own.
///
/// Cost discipline, because an assembly can legitimately be a hundred curves:
///   - curves are MERGED into one tube mesh per stagger group, so a whole cast is a handful of draw
///     calls rather than one per curve;
///   - points and orbiters go through MultiMesh, so each is a single draw call however many there
///     are;
///   - the Assembler's own caps bound the assembly before any of this runs, degrading the deepest
///     sub-assembly first, so ornament can never outgrow the budget;
///   - the budget reservation is PRICED from the finished assembly rather than asked for a flat 1,
///     so the ceiling meters work instead of merely counting nodes.
///
/// The lifetime runs on a <see cref="Sequence"/>. That is honest here for the same reason it is in
/// ImpactBurst and was NOT in the old cast telegraph: a skill's visual carries no gameplay meaning,
/// nothing waits on it, and it may be dropped entirely. The damage has already resolved.
/// </summary>
public partial class SkillCast : Node3D
{
    private const int MaxPointsDrawn = 64;
    private const int MaxOrbitersDrawn = 32;

    /// <summary>Base stroke width. Each curve scales it by its own sub-assembly's size, so this is
    /// the stroke of a unit-scale feature rather than the stroke of everything.</summary>
    private const float TubeRadius = 0.028f;

    // Budget pricing. Coarse on purpose: the numbers only have to rank a mote against a cathedral,
    // and a formula a reader can evaluate in their head is one they will keep honest.
    private const int CurvesPerUnit = 8;
    private const int PointsPerUnit = 24;
    private const int OrbitersPerUnit = 6;
    private const int MaxCastCost = 24;

    private Sequence _seq = null!;
    private SkillVisual _v = null!;
    private float _intensity = 1f;

    private readonly List<(MeshInstance3D Node, StandardMaterial3D Mat, float Delay)> _groups = new();
    private StandardMaterial3D? _pointMat;
    private StandardMaterial3D? _orbMat;
    private MultiMesh? _orbMesh;
    private readonly List<Orbiter> _orbiters = new();

    /// <summary>Everything drawn hangs off this, so MOTION can move the whole assembly without
    /// disturbing the placement and yaw the director set on the cast itself.</summary>
    private Node3D _drift = null!;

    private VfxBudget.Reservation _hold;
    private bool _drawing;
    private bool _released;
    private double _age;

    /// <summary>Assembled in <see cref="Play"/>, consumed in <c>_Ready</c>: the budget cannot be asked
    /// an honest question until the thing being priced exists.</summary>
    private Scaffold? _scaffold;
    private Assembler.Stats? _stats;

    public static SkillCast Play(Node parent, SkillVisual v, Vector3 at)
    {
        var n = new SkillCast { _v = v, Position = at, _seq = new Sequence(SpecFor(v)) };

        // PRICE THE PROTOTYPE, THEN ASK ONCE, WHOLE OR NOTHING. The reservation used to be taken
        // before anything was built and was always for 1, so a cast of 120 curves and 300 points
        // cost the budget exactly what a single mote did: the ceiling metered NODES, not work, and
        // the one effect capable of exhausting a frame was the one it could not see. Assembling
        // first costs nothing extra - _Ready assembled anyway - and makes the cost derivable.
        //
        // The radius is applied HERE, as the root scale, so the whole tree scales with the effect
        // rather than only its outermost ring. The spec itself stays in unit space.
        n._scaffold = Assembler.Build(v.Spec, out var stats, Mathf.Max(0.05f, v.Radius));
        n._stats = stats;

        // PlayerTell: a cast is the player's own feedback that the button did something, so it
        // outranks ambient detail but must still yield to an enemy telegraph the player has to read.
        n._hold = VfxBudget.Take(CostOf(stats), VfxBudget.Priority.PlayerTell);
        n._drawing = n._hold.Granted;
        parent.AddChild(n);
        return n;
    }

    /// <summary>
    /// What this cast is about to cost the frame, in budget units.
    ///
    /// Counted against what will actually be DRAWN, not what was assembled: points and orbiters past
    /// the draw caps are never instanced, and charging for them would refuse casts over work nobody
    /// was going to do. Curves are all drawn - they merge into a handful of meshes - but the vertex
    /// count rides on them, so they dominate. The clamp stops one legendary reserving a tenth of the
    /// live ceiling in a single breath.
    /// </summary>
    private static int CostOf(Assembler.Stats s)
    {
        var points = Mathf.Min(s.Points, MaxPointsDrawn);
        var orbiters = Mathf.Min(s.Orbiters, MaxOrbitersDrawn);
        var cost = 1 + s.Curves / CurvesPerUnit + points / PointsPerUnit + orbiters / OrbitersPerUnit;
        return Mathf.Clamp(cost, 1, MaxCastCost);
    }

    /// <summary>
    /// Lifetime as three phases. Splitting proportionally rather than by fixed millisecond counts is
    /// what lets an instant skill snap and an extended one dwell without a second table.
    ///
    /// ARCHETYPE OWNS THE INTERNAL SHAPE. Every skill used to run the same 20/48/32 split with the
    /// same cross-fade, so <see cref="SkillVisual.Archetype"/> - derived for all 41 skills from the
    /// element row, and the lever ImpactBurst already pulls for the same purpose - was a write-only
    /// field: pressure and deliberate looked identical in time. They no longer do. Pressure snaps
    /// open and is gone; deliberate opens slowly and holds what it opened; structure is even and
    /// machined; volatile arrives fast and smears out over a wide cross-fade.
    ///
    /// The three proportions always sum to 1, so the TOTAL lifetime is untouched - the effect still
    /// lives exactly as long as the grammar said it does. Only its inner shape changes.
    /// </summary>
    private static SequenceSpec SpecFor(SkillVisual v)
    {
        var ms = Mathf.Clamp(v.LifetimeS, 0.3f, 4f) * 1000.0;

        // open / hold / release proportions, the opener's ease, the release's ease, cross-fade share.
        var (open, hold, release, openEase, releaseEase, fade) = v.Archetype switch
        {
            // Out on the opener is an immediate rise; Out on the release drops most of the light in
            // the first instants and leaves an afterglow.
            "pressure" => (0.08, 0.30, 0.62, Ease.Out, Ease.Out, 0.06),
            // In on the opener builds instead of appearing; In on the release holds full brightness
            // and lets go only at the end.
            "deliberate" => (0.34, 0.46, 0.20, Ease.In, Ease.In, 0.14),
            // Fast in, long ragged out, and a wide fade so the phases bleed rather than step.
            "volatile" => (0.14, 0.30, 0.56, Ease.Out, Ease.Out, 0.16),
            // structure and anything unrecognised: near-equal thirds, smoothly eased at both ends.
            _ => (0.30, 0.36, 0.34, Ease.InOut, Ease.In, 0.10),
        };

        return new SequenceSpec
        {
            Phases =
            {
                new PhaseSpec(PhaseKind.Telegraph, ms * open, openEase),
                new PhaseSpec(PhaseKind.Impact, ms * hold, Ease.Linear),
                new PhaseSpec(PhaseKind.Decay, ms * release, releaseEase),
            },
            CrossFadeMs = ms * fade,
        };
    }

    public override void _Ready()
    {
        _drift = new Node3D();
        AddChild(_drift);
        _intensity = Mathf.Clamp(_v.Spec.Intensity, 0.15f, 1.2f);

        var scaffold = _scaffold;
        var stats = _stats;
        // Refused, or somehow assembled nothing: the node still exists and still lives out its
        // lifetime, it simply draws nothing. Drop the assembly either way - once the meshes are
        // built nothing reads it again, and holding it would keep a few hundred vectors alive for
        // the whole effect.
        _scaffold = null;
        _stats = null;
        if (!_drawing || scaffold is null || stats is null) return;

        BuildCurves(scaffold, stats);
        BuildPoints(scaffold);
        BuildOrbiters(scaffold);
    }

    /// <summary>
    /// One merged tube mesh per STAGGER GROUP.
    ///
    /// Grouping by the phase the echo operator stamped on each curve is what makes a stack of echoes
    /// arrive as a run of beats instead of all at once — the difference between a rising helix and a
    /// cylinder appearing whole. Curves that share a phase share a mesh, so the cost is the number of
    /// distinct beats (typically one to four), not the number of curves.
    /// </summary>
    private void BuildCurves(Scaffold s, Assembler.Stats stats)
    {
        var buckets = new Dictionary<int, List<PolyCurve>>();
        foreach (var c in s.Curves)
        {
            // Quantise to 40ms so near-identical phases share a draw call.
            var key = Mathf.RoundToInt(c.Phase / 0.04f);
            if (!buckets.TryGetValue(key, out var list)) buckets[key] = list = new List<PolyCurve>();
            list.Add(c);
        }

        foreach (var (key, curves) in buckets)
        {
            var mat = Glow(curves[0].Color, 0f);
            // Each curve is swept at the base stroke scaled by its own sub-assembly's size, so a
            // mote's ring is drawn with a mote's line and the root ring with the root's.
            var mi = new MeshInstance3D
            {
                Mesh = TubeMesh.Build(curves, TubeRadius, stroke: stats.Stroke),
                MaterialOverride = mat,
            };
            _drift.AddChild(mi);
            // Stagger is capped well inside the lifetime, or the last echo would still be arriving
            // as the effect began to fade and would never be seen at full strength.
            var delay = Mathf.Clamp(key * 0.04f, 0f, _v.LifetimeS * 0.35f);
            _groups.Add((mi, mat, delay));
        }
    }

    private void BuildPoints(Scaffold s)
    {
        if (s.Points.Count == 0) return;
        var n = Mathf.Min(s.Points.Count, MaxPointsDrawn);
        var mm = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            Mesh = new SphereMesh { Radius = 1f, Height = 2f, RadialSegments = 6, Rings = 3 },
            InstanceCount = n,
        };
        for (var i = 0; i < n; i++)
        {
            var p = s.Points[i];
            var r = Mathf.Max(0.03f, p.Radius);
            mm.SetInstanceTransform(i, new Transform3D(Basis.Identity.Scaled(Vector3.One * r), p.P));
            mm.SetInstanceColor(i, p.Color);
        }
        _pointMat = Glow(Colors.White, 0f);
        _drift.AddChild(new MultiMeshInstance3D { Multimesh = mm, MaterialOverride = _pointMat });
    }

    private void BuildOrbiters(Scaffold s)
    {
        if (s.Orbiters.Count == 0) return;
        var n = Mathf.Min(s.Orbiters.Count, MaxOrbitersDrawn);
        _orbMesh = new MultiMesh
        {
            TransformFormat = MultiMesh.TransformFormatEnum.Transform3D,
            UseColors = true,
            Mesh = new SphereMesh { Radius = 1f, Height = 2f, RadialSegments = 6, Rings = 3 },
            InstanceCount = n,
        };
        for (var i = 0; i < n; i++)
        {
            var o = s.Orbiters[i];
            _orbiters.Add(o);
            _orbMesh.SetInstanceColor(i, o.Color);
        }
        _orbMat = Glow(Colors.White, 0f);
        _drift.AddChild(new MultiMeshInstance3D { Multimesh = _orbMesh, MaterialOverride = _orbMat });
    }

    public override void _Process(double delta)
    {
        _age += delta;
        _seq.Advance(delta * 1000.0);
        if (_seq.Finished)
        {
            ReleaseOnce();
            QueueFree();
            return;
        }
        if (!_drawing) return;

        var alpha = Envelope() * _intensity;

        // A long or extended skill BREATHES rather than sitting flat. Tying the pulse to the
        // effect's own lifetime means a two-second buff and a one-second one breathe at the same
        // rate relative to themselves.
        if (_v.Pulses)
            alpha *= 0.78f + 0.22f * Mathf.Sin((float)_age * 5.2f);

        foreach (var (node, mat, delay) in _groups)
        {
            // Each stagger group runs the same envelope, offset. Before its beat it is simply absent.
            var local = _age - delay;
            if (local <= 0) { node.Visible = false; continue; }
            node.Visible = true;
            var open = Mathf.Clamp((float)local / 0.16f, 0f, 1f);
            mat.AlbedoColor = new Color(1, 1, 1, alpha * open);
            node.Scale = Vector3.One * (0.82f + 0.18f * open);
        }

        ApplyMotion();

        if (_pointMat is not null) _pointMat.AlbedoColor = new Color(1, 1, 1, alpha);

        if (_orbMesh is not null && _orbMat is not null)
        {
            _orbMat.AlbedoColor = new Color(1, 1, 1, Mathf.Min(1f, alpha + 0.15f));
            for (var i = 0; i < _orbiters.Count; i++)
            {
                var o = _orbiters[i];
                var t = o.Phase + (float)_age * o.Speed;
                var r = Mathf.Max(0.03f, o.Size);
                _orbMesh.SetInstanceTransform(i,
                    new Transform3D(Basis.Identity.Scaled(Vector3.One * r), o.Path.Sample(t)));
            }
        }
    }

    /// <summary>
    /// MOTION: the element's own word, applied as a drift over the effect's life.
    ///
    /// Every element in the visual rows ships a motion — fire goes "up", water "down", arcane
    /// "orbit", chaos "chaotic" — and nothing read it. Applied to the whole assembly rather than to
    /// its structure, it stays orthogonal to the verb's gesture: the same `empower` gesture rises as
    /// fire and sinks as water without either of them needing a second gesture written for it.
    ///
    /// Deliberately small. This is seasoning on a shape that already reads correctly; a drift big
    /// enough to notice as travel would start to look like a projectile and make a promise about
    /// reach that the effect does not keep.
    /// </summary>
    private void ApplyMotion()
    {
        var t = (float)Mathf.Min(_age, _v.LifetimeS) / Mathf.Max(0.1f, _v.LifetimeS);
        var r = _v.Radius;
        var d = Vector3.Zero;
        var spin = 0f;
        var swell = 1f;

        switch (_v.Motion)
        {
            case "up": d = new Vector3(0, 0.45f * r * t, 0); break;
            case "down": d = new Vector3(0, -0.30f * r * t, 0); break;
            case "in": swell = 1f - 0.22f * t; break;
            case "out": swell = 1f + 0.20f * t; break;
            case "across": d = new Vector3(0.35f * r * t, 0.05f * r * t, 0); break;
            case "orbit": spin = t * 1.1f; break;
            case "chaotic":
                // A wobble, not noise: two incommensurate frequencies never repeat, so it reads as
                // unstable rather than as a loop.
                d = new Vector3(Mathf.Sin((float)_age * 7.3f), Mathf.Sin((float)_age * 4.1f) * 0.5f,
                                Mathf.Cos((float)_age * 5.9f)) * (0.10f * r);
                spin = Mathf.Sin((float)_age * 2.7f) * 0.35f;
                break;
        }

        _drift.Position = d;
        _drift.Rotation = new Vector3(0, spin, 0);
        _drift.Scale = Vector3.One * swell;
    }

    /// <summary>
    /// The visibility envelope, read from the blended phase weights rather than a timer of its own.
    ///
    /// Weights alone would jump to full the instant the first phase begins; combining each phase's
    /// weight with its own PROGRESS is what turns them into an open / hold / release shape. Because
    /// the phases cross-fade, the transitions are continuous with no seam to tune.
    /// </summary>
    private float Envelope()
    {
        var a = 0f;
        foreach (var w in _seq.Active)
            a += (float)(w.Weight * w.Kind switch
            {
                PhaseKind.Telegraph => w.Progress,        // opening
                PhaseKind.Decay => 1.0 - w.Progress,      // releasing
                _ => 1.0,                                 // held
            });
        return Mathf.Clamp(a, 0f, 1f);
    }

    public override void _ExitTree() => ReleaseOnce();

    private void ReleaseOnce()
    {
        if (_released) return;
        _released = true;
        _hold.Release();
    }

    private static StandardMaterial3D Glow(Color c, float alpha) => new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
        BlendMode = BaseMaterial3D.BlendModeEnum.Add,
        CullMode = BaseMaterial3D.CullModeEnum.Disabled,
        VertexColorUseAsAlbedo = true,
        DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
        AlbedoColor = new Color(1, 1, 1, alpha),
    };
}
