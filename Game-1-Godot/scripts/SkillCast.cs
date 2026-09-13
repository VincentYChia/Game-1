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
///     sub-assembly first, so ornament can never outgrow the budget.
///
/// The lifetime runs on a <see cref="Sequence"/>. That is honest here for the same reason it is in
/// ImpactBurst and was NOT in the old cast telegraph: a skill's visual carries no gameplay meaning,
/// nothing waits on it, and it may be dropped entirely. The damage has already resolved.
/// </summary>
public partial class SkillCast : Node3D
{
    private const int MaxPointsDrawn = 64;
    private const int MaxOrbitersDrawn = 32;
    private const float TubeRadius = 0.028f;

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

    public static SkillCast Play(Node parent, SkillVisual v, Vector3 at)
    {
        var n = new SkillCast { _v = v, Position = at, _seq = new Sequence(SpecFor(v)) };
        // PlayerTell: a cast is the player's own feedback that the button did something, so it
        // outranks ambient detail but must still yield to an enemy telegraph the player has to read.
        n._hold = VfxBudget.Take(1, VfxBudget.Priority.PlayerTell);
        n._drawing = n._hold.Granted;
        parent.AddChild(n);
        return n;
    }

    /// <summary>
    /// Lifetime as three phases. Splitting proportionally rather than by fixed millisecond counts is
    /// what lets an instant skill snap and an extended one dwell without a second table.
    /// </summary>
    private static SequenceSpec SpecFor(SkillVisual v)
    {
        var ms = Mathf.Clamp(v.LifetimeS, 0.3f, 4f) * 1000.0;
        return new SequenceSpec
        {
            Phases =
            {
                new PhaseSpec(PhaseKind.Telegraph, ms * 0.20, Ease.Out),   // open
                new PhaseSpec(PhaseKind.Impact, ms * 0.48, Ease.Linear),   // hold
                new PhaseSpec(PhaseKind.Decay, ms * 0.32, Ease.In),        // let go
            },
            CrossFadeMs = ms * 0.10,
        };
    }

    public override void _Ready()
    {
        _drift = new Node3D();
        AddChild(_drift);
        var scaffold = Assembler.Build(_v.Spec, out _);
        _intensity = Mathf.Clamp(_v.Spec.Intensity, 0.15f, 1.2f);
        if (!_drawing) return;

        BuildCurves(scaffold);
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
    private void BuildCurves(Scaffold s)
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
            var mi = new MeshInstance3D { Mesh = TubeMesh.Build(curves, TubeRadius), MaterialOverride = mat };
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
