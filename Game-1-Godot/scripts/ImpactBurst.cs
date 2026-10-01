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
    private MeshInstance3D _mi = null!;
    private ImmediateMesh _mesh = null!;
    private StandardMaterial3D _mat = null!;
    private Sequence _seq = null!;
    private Vector3 _outward = Vector3.Right;
    private Color _colour = Colors.White;
    private float _scale = 1f;
    /// <summary>
    /// Vertices written this frame. An ImmediateMesh surface that is opened and closed with NOTHING
    /// in it makes Godot log "No vertices were added, surface can't be created" every single frame,
    /// and every one of these effects has legitimately-empty frames — a phase whose weight has just
    /// rounded to zero, a trail with one point, a lance with no length yet. The log noise is the
    /// mild part; the real cost is that it buries actual errors.
    /// </summary>
    private int _verts;

    private int _segments = 16;
    private int _streaks = 3;
    private float _serration;
    private string _motion = "out";
    private VfxBudget.Reservation _hold;
    private bool _drawing;
    private bool _released;

    /// <summary>
    /// Play an impact for <paramref name="tags"/>, opening away from <paramref name="outward"/> — the
    /// element decides everything else about it.
    ///
    /// Priority is BodyDetail deliberately: this is the most droppable thing on screen. A busy fight
    /// should lose its sparks long before it loses a telegraph, and losing them changes nothing about
    /// what hit what.
    ///
    /// Taking TAGS rather than a pre-resolved colour is the point: an impact that only varies by hue
    /// is still the same impact thirty times over. The row behind the tag already carries a shape
    /// word and a motion word, so fire throws jagged sparks upward, frost breaks into faceted shards,
    /// water splashes down and shadow draws its wisps back inward — all from data that was already
    /// shipped and, until now, never read.
    /// </summary>
    public static void Play(Node parent, Vector3 at, Vector3 outward, IReadOnlyList<string> tags,
                            float scale = 1f)
    {
        var row = VisualTheme.RowFor(tags);
        var (segments, streaks, serration) = Silhouette(row.Shape);
        var n = new ImpactBurst
        {
            Position = at,
            _outward = outward.LengthSquared() > 1e-6f ? outward.Normalized() : Vector3.Right,
            _colour = VisualTheme.ColorFor(tags),
            _scale = scale,
            _segments = segments,
            _streaks = streaks,
            _serration = serration,
            _motion = string.IsNullOrEmpty(row.Motion) ? "out" : row.Motion,
            _seq = new Sequence(SpecFor(row.Archetype)),
        };
        n._hold = VfxBudget.Take(1, VfxBudget.Priority.BodyDetail);
        n._drawing = n._hold.Granted;
        parent.AddChild(n);
    }

    /// <summary>
    /// SHAPE -> how the impact breaks up: the bloom ring's facet count, how many streaks fly off, and
    /// how ragged the rim is. A blunt hit puts out two fat spurs; a shattered one sprays six.
    ///
    /// The numbers are DATA. This was the last of three private C# tables interpreting the same shape
    /// words (SkillGrammar's silhouette and SweptAttack's blade profile were moved first), and it knew
    /// eighteen of the twenty-six words the rows actually ship: an impact from anything whose row says
    /// cracked, drag, drooped, droplet, starburst, tendril, rounded or missing fell through to a
    /// generic hoop with no silhouette channel at all — the hue-is-the-only-channel failure the rows
    /// exist to end, reintroduced one layer down. Do not reinstate a local table; read the rows.
    ///
    /// Facets of 0 means SMOOTH by the table's own convention, so a smooth word takes this file's own
    /// 16 rather than asking <see cref="Disc"/> and <see cref="Ring"/> to draw a 0-gon. Where the two
    /// tables disagreed the shared data kept the finer count, so nine words come out a touch smoother
    /// than they did — a rounder burst ring, not a different one.
    /// </summary>
    private static (int Segments, int Streaks, float Serration) Silhouette(string shape)
    {
        var p = VisualTheme.Rows.ShapeFor(shape);
        return (p.Facets > 2 ? p.Facets : 16, p.Streaks, p.Serration);
    }

    /// <summary>
    /// MOTION -> which way the debris goes. The normal is only the DEFAULT direction; an element that
    /// rises should throw its sparks up off the contact whatever angle the blade came in at.
    /// </summary>
    private Vector3 StreakDir(Vector3 n, Vector3 a, Vector3 b, int i)
    {
        switch (_motion)
        {
            case "up": return (n * 0.5f + Vector3.Up).Normalized();
            case "down": return (n * 0.6f + Vector3.Down * 0.9f).Normalized();
            case "in": return -n;
            case "across": return (a * (i % 2 == 0 ? 1f : -1f) + n * 0.25f).Normalized();
            case "orbit": return (a + n * 0.35f).Normalized();
            case "chaotic":
                // Deterministic per streak, incommensurate frequencies: scatter, never a fan.
                var t = i * 2.399f;
                return (n + a * Mathf.Sin(t * 1.7f) + b * Mathf.Cos(t * 1.3f)).Normalized();
            default: return n;
        }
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

        // Weight is for BRIGHTNESS only. Anything with a size reads PROGRESS instead, because a
        // weight sits at 1 through the body of its phase and falls only as the next one crosses in —
        // so the ring used to snap inward on contact, hold as a small static hoop while it was at its
        // brightest, and expand outward only as it faded. That is an implosion, played on every hit.
        var bloomOpen = (float)_seq.ProgressOf(PhaseKind.Impact);
        var streakOut = (float)_seq.ProgressOf(PhaseKind.Decay);

        _mesh.ClearSurfaces();
        _mesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        _verts = 0;

        // A basis around the contact normal, so the effect opens along the direction the blade was
        // pushing rather than in some arbitrary world plane.
        var n = _outward;
        var up = Mathf.Abs(n.Dot(Vector3.Up)) > 0.95f ? Vector3.Right : Vector3.Up;
        var a = n.Cross(up).Normalized();
        var b = n.Cross(a).Normalized();

        // 1. The flash: a small bright disc facing outward, at full size immediately.
        if (flash > 0.001f)
            Disc(a, b, 0.30f * _scale * (0.6f + 0.4f * flash), Shade(0.95f * flash));

        // 2. The bloom: a ring expanding outward, brightest at its rim, faceted by the element. It
        // opens monotonically from the contact point while its alpha cross-fades independently.
        if (bloom > 0.001f)
            Ring(a, b, (0.22f + 0.85f * bloomOpen) * _scale, 0.10f * _scale, Shade(0.75f * bloom));

        // 3. The decay: streaks thrown the way the element moves, as many as its shape implies.
        if (decay > 0.001f)
            for (var i = 0; i < _streaks; i++)
            {
                // Spread them across the element's own direction rather than always straight out.
                var spread = _streaks <= 1 ? 0f : (i / (_streaks - 1f) - 0.5f) * 1.1f;
                var basis = StreakDir(n, a, b, i);
                var dir = (basis + a * Mathf.Sin(spread) * 0.6f).Normalized();
                var len = (0.30f + 0.55f * streakOut) * _scale * (1f + _serration * (i % 3));
                Streak(dir, b, len, 0.045f * _scale, Shade(0.55f * decay));
            }

        // An empty frame is legitimate, but an empty SURFACE is not: close it with one fully
        // transparent degenerate triangle so the mesh is valid and nothing is drawn.
        if (_verts == 0)
        {
            var none = new Color(0, 0, 0, 0);
            _mesh.SurfaceSetColor(none); _mesh.SurfaceAddVertex(Vector3.Zero);
            _mesh.SurfaceSetColor(none); _mesh.SurfaceAddVertex(Vector3.Zero);
            _mesh.SurfaceSetColor(none); _mesh.SurfaceAddVertex(Vector3.Zero);
        }
        _mesh.SurfaceEnd();
    }

    private Color Shade(float alpha) => new(_colour.R, _colour.G, _colour.B, Mathf.Clamp(alpha, 0f, 1f));

    private void Tri(Vector3 p0, Vector3 p1, Vector3 p2, Color c0, Color c1, Color c2)
    {
        _verts += 3;
        _mesh.SurfaceSetColor(c0); _mesh.SurfaceAddVertex(p0);
        _mesh.SurfaceSetColor(c1); _mesh.SurfaceAddVertex(p1);
        _mesh.SurfaceSetColor(c2); _mesh.SurfaceAddVertex(p2);
    }

    private void Disc(Vector3 a, Vector3 b, float r, Color c)
    {
        var edge = new Color(c.R, c.G, c.B, 0f);
        var segs = Mathf.Max(3, _segments);
        for (var i = 0; i < segs; i++)
        {
            var t0 = Mathf.Tau * i / segs;
            var t1 = Mathf.Tau * (i + 1) / segs;
            Tri(Vector3.Zero,
                a * (Mathf.Cos(t0) * r) + b * (Mathf.Sin(t0) * r),
                a * (Mathf.Cos(t1) * r) + b * (Mathf.Sin(t1) * r), c, edge, edge);
        }
    }

    private void Ring(Vector3 a, Vector3 b, float r, float w, Color c)
    {
        var edge = new Color(c.R, c.G, c.B, 0f);
        var segs = Mathf.Max(3, _segments);

        // Serration alternates the rim in and out, so a jagged element's bloom breaks up while a
        // blunt one stays a clean hoop. It is a wave with a WHOLE number of lobes around the circle
        // rather than an even/odd test on the facet index, because the index test does not close on
        // itself: with an odd facet count the vertex at angle 0 got the outward sign and its own twin
        // at Tau got the inward one, tearing a fixed radial seam into every shattered impact (5) and
        // every chunked one (7). At an even count cos(t * segs/2) is exactly the old +/- alternation,
        // so blunt, hex and the rest are untouched.
        var lobes = Mathf.Max(1, segs / 2);
        for (var i = 0; i < segs; i++)
        {
            var t0 = Mathf.Tau * i / segs;
            var t1 = Mathf.Tau * (i + 1) / segs;
            float Rad(float t, float rad) => rad * (1f + _serration * Mathf.Cos(t * lobes));
            Vector3 At(float t, float rad) => a * (Mathf.Cos(t) * rad) + b * (Mathf.Sin(t) * rad);
            var i0 = At(t0, Rad(t0, r - w)); var o0 = At(t0, Rad(t0, r + w));
            var i1 = At(t1, Rad(t1, r - w)); var o1 = At(t1, Rad(t1, r + w));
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
