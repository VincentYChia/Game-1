using Godot;
using Game1.Core.Vfx;

namespace Game1.Godot;

/// <summary>
/// THE MOMENT OF CONTACT, as a phased effect rather than a single tween.
///
/// This exists because the swept path made contact into information it never was before. A static
/// hitbox knows only that an overlap happened somewhere; a carrier knows the exact POINT the front
/// met the body and the OUTWARD direction from the carrier to the target. Those two facts are what
/// let an impact face the right way instead of being a symmetric puff centred on the target.
///
/// It is also the one place a <see cref="Sequence"/> is honest. The Sequencer was hardened, tested,
/// and then left without a caller, because its previous user — a cast "telegraph" — was drawing
/// anticipation for damage that had already resolved, on a clock of its own invention. A telegraph
/// must be driven by the sim's real windup (which is now the swept attack's job, see SweptAttack).
/// An impact is different: it carries no gameplay meaning at all, nothing waits on it, and it may be
/// dropped entirely. Presentation with no sim counterpart is exactly where a presentation clock
/// belongs, and it buys the thing a lerp cannot — a sharp flash that hands over to a slower bloom
/// with a real cross-fade between them.
/// </summary>
public partial class ImpactBurst : Node3D
{
    private const int Segments = 16;

    private MeshInstance3D _mi = null!;
    private ImmediateMesh _mesh = null!;
    private StandardMaterial3D _mat = null!;
    private Sequence _seq = null!;
    private Vector3 _outward = Vector3.Right;
    private Color _colour = Colors.White;
    private float _scale = 1f;
    private VfxBudget.Reservation _hold;
    private bool _drawing;
    private bool _released;

    /// <summary>
    /// Play an impact at <paramref name="at"/>, opening away from <paramref name="outward"/>.
    ///
    /// Priority is BodyDetail deliberately: this is the most droppable thing on screen. A busy fight
    /// should lose its sparks long before it loses a telegraph, and losing them changes nothing about
    /// what hit what.
    /// </summary>
    public static void Play(Node parent, Vector3 at, Vector3 outward, Color colour,
                            string archetype, float scale = 1f)
    {
        var n = new ImpactBurst
        {
            Position = at,
            _outward = outward.LengthSquared() > 1e-6f ? outward.Normalized() : Vector3.Right,
            _colour = colour,
            _scale = scale,
            _seq = new Sequence(SpecFor(archetype)),
        };
        n._hold = VfxBudget.Take(1, VfxBudget.Priority.BodyDetail);
        n._drawing = n._hold.Granted;
        parent.AddChild(n);
    }

    /// <summary>
    /// Archetype shapes the impact in time, the same lever it pulls everywhere else in the grammar:
    /// pressure hits hard and is gone, deliberate lands heavy and lingers, volatile scatters.
    /// It never changes where the impact IS.
    /// </summary>
    private static SequenceSpec SpecFor(string archetype)
    {
        var (contact, impact, decay, fade) = archetype switch
        {
            "pressure" => (26.0, 90.0, 130.0, 24.0),
            "deliberate" => (46.0, 150.0, 260.0, 60.0),
            "volatile" => (30.0, 130.0, 220.0, 70.0),
            _ => (34.0, 120.0, 190.0, 44.0),
        };
        return new SequenceSpec
        {
            Phases =
            {
                new PhaseSpec(PhaseKind.Contact, contact, Ease.Out),
                new PhaseSpec(PhaseKind.Impact, impact, Ease.Out),
                new PhaseSpec(PhaseKind.Decay, decay, Ease.In),
            },
            CrossFadeMs = fade,
        };
    }

    public override void _Ready()
    {
        _mesh = new ImmediateMesh();
        _mat = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            VertexColorUseAsAlbedo = true,
            DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled,
        };
        _mi = new MeshInstance3D { Mesh = _mesh, MaterialOverride = _mat, Visible = _drawing };
        AddChild(_mi);
    }

    public override void _Process(double delta)
    {
        _seq.Advance(delta * 1000.0);
        if (_seq.Finished)
        {
            ReleaseOnce();
            QueueFree();
            return;
        }
        if (_drawing) Build();
    }

    public override void _ExitTree() => ReleaseOnce();

    private void ReleaseOnce()
    {
        if (_released) return;
        _released = true;
        _hold.Release();
    }

    private void Build()
    {
        // Weights BLEND across the cross-fade, so the flash is still dying while the bloom is already
        // growing. Reading them as three independent amplitudes rather than switching on a current
        // phase is what makes the handover continuous.
        var flash = (float)_seq.WeightOf(PhaseKind.Contact);
        var bloom = (float)_seq.WeightOf(PhaseKind.Impact);
        var decay = (float)_seq.WeightOf(PhaseKind.Decay);

        _mesh.ClearSurfaces();
        _mesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);

        // A basis around the contact normal, so the effect opens along the direction the blade was
        // pushing rather than in some arbitrary world plane.
        var n = _outward;
        var up = Mathf.Abs(n.Dot(Vector3.Up)) > 0.95f ? Vector3.Right : Vector3.Up;
        var a = n.Cross(up).Normalized();
        var b = n.Cross(a).Normalized();

        // 1. The flash: a small bright disc facing outward, at full size immediately.
        if (flash > 0.001f)
            Disc(a, b, 0.30f * _scale * (0.6f + 0.4f * flash), Shade(0.95f * flash));

        // 2. The bloom: a ring expanding outward, brightest at its rim.
        if (bloom > 0.001f)
        {
            var grow = 1.0f - bloom;                       // Impact eases Out, so weight falls as it opens
            Ring(a, b, (0.22f + 0.85f * grow) * _scale, 0.10f * _scale, Shade(0.75f * bloom));
        }

        // 3. The decay: three short streaks pushed along the outward direction.
        if (decay > 0.001f)
            for (var i = 0; i < 3; i++)
            {
                var ang = -0.5f + i * 0.5f;
                var dir = (n * Mathf.Cos(ang) + a * Mathf.Sin(ang)).Normalized();
                var len = (0.35f + 0.5f * (1f - decay)) * _scale;
                Streak(dir, b, len, 0.045f * _scale, Shade(0.55f * decay));
            }

        _mesh.SurfaceEnd();
    }

    private Color Shade(float alpha) => new(_colour.R, _colour.G, _colour.B, Mathf.Clamp(alpha, 0f, 1f));

    private void Tri(Vector3 p0, Vector3 p1, Vector3 p2, Color c0, Color c1, Color c2)
    {
        _mesh.SurfaceSetColor(c0); _mesh.SurfaceAddVertex(p0);
        _mesh.SurfaceSetColor(c1); _mesh.SurfaceAddVertex(p1);
        _mesh.SurfaceSetColor(c2); _mesh.SurfaceAddVertex(p2);
    }

    private void Disc(Vector3 a, Vector3 b, float r, Color c)
    {
        var edge = new Color(c.R, c.G, c.B, 0f);
        for (var i = 0; i < Segments; i++)
        {
            var t0 = Mathf.Tau * i / Segments;
            var t1 = Mathf.Tau * (i + 1) / Segments;
            Tri(Vector3.Zero,
                a * (Mathf.Cos(t0) * r) + b * (Mathf.Sin(t0) * r),
                a * (Mathf.Cos(t1) * r) + b * (Mathf.Sin(t1) * r), c, edge, edge);
        }
    }

    private void Ring(Vector3 a, Vector3 b, float r, float w, Color c)
    {
        var edge = new Color(c.R, c.G, c.B, 0f);
        for (var i = 0; i < Segments; i++)
        {
            var t0 = Mathf.Tau * i / Segments;
            var t1 = Mathf.Tau * (i + 1) / Segments;
            Vector3 At(float t, float rad) => a * (Mathf.Cos(t) * rad) + b * (Mathf.Sin(t) * rad);
            var i0 = At(t0, r - w); var o0 = At(t0, r + w);
            var i1 = At(t1, r - w); var o1 = At(t1, r + w);
            Tri(i0, o0, o1, edge, c, c);
            Tri(i0, o1, i1, edge, c, edge);
        }
    }

    private void Streak(Vector3 dir, Vector3 side, float len, float w, Color c)
    {
        var tip = dir * len;
        var off = side * w;
        var faded = new Color(c.R, c.G, c.B, 0f);
        Tri(-off, off, tip, c, c, faded);
    }
}
