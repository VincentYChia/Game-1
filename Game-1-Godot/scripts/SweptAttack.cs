using Godot;
using Game1.Core.Combat.Sweep;

namespace Game1.Godot;

/// <summary>
/// THE ATTACK, DRAWN. One node renders a live <see cref="SweepInstance"/> — and renders nothing it
/// invented itself.
///
/// The designer's ask was that the attack animation BE the attack: "if I swing, the hitbox should be
/// along the visual distance, not instant or delayed." The usual way to approximate that is to author
/// an animation, author a hitbox, and keep their timings in sync by hand — which works until the
/// first time someone edits one of them. Here there is only one object. The kernel advances a
/// <see cref="SweepSpec"/> on the physics tick; this node is handed that same spec at that same
/// progress and derives triangles from it. There is no second set of numbers that could drift, so
/// "what you see is what hits" is a property of the wiring rather than a promise in a comment.
///
/// The arrow is one-way and structurally enforced: Game1.Core has no Godot reference, so nothing
/// here — budget refusal, LOD, a dropped frame — can reach back and change a hit. This node may
/// legally draw nothing at all and the attack still lands identically.
///
/// Three things are drawn, because they are three different facts the player needs:
///   TELEGRAPH  during windup: the whole region the attack WILL pass through. A promise.
///   WAKE       behind the front: where it has already been. Inert, and fading, so it reads as spent.
///   FRONT      the live edge. The only part that is currently dangerous.
/// </summary>
public partial class SweptAttack : Node3D
{
    /// <summary>Angular tessellation of a drawn arc. Render-only: changing it cannot change a hit.</summary>
    private const int ArcSegments = 24;

    private MeshInstance3D _mi = null!;
    private ImmediateMesh _mesh = null!;
    private StandardMaterial3D _mat = null!;
    private SweepSpec _spec = null!;
    private Color _colour = Colors.White;
    private float _height;
    /// <summary>
    /// Vertices written this frame. An ImmediateMesh surface that is opened and closed with NOTHING
    /// in it makes Godot log "No vertices were added, surface can't be created" every single frame,
    /// and every one of these effects has legitimately-empty frames — a phase whose weight has just
    /// rounded to zero, a trail with one point, a lance with no length yet. The log noise is the
    /// mild part; the real cost is that it buries actual errors.
    /// </summary>
    private int _verts;

    private int _ribs = 3;
    private float _serration;
    private float _frontWidthK = 1f;
    private VfxBudget.Reservation _hold;
    private bool _drawing;
    private double _fade = 1.0;
    private bool _finishing;
    private bool _released;

    /// <summary>
    /// Attach a renderer for <paramref name="spec"/>. Returns the node even when the budget refuses,
    /// so callers never branch on it — a refused effect simply draws nothing while the sim runs on.
    /// </summary>
    /// <summary>
    /// SHAPE -> the blade's profile. Every swing in the game drew the identical ribbon, differing
    /// only in hue, which made a mace indistinguishable from a frost blade at a glance. The element's
    /// shipped shape word decides how many ribs run through the wake, how ragged the outer edge is,
    /// and how wide the live front reads — so a crushing blow sweeps broad and clean while a jagged
    /// one tears.
    /// </summary>
    private static (int Ribs, float Serration, float FrontWidth) Profile(string shape) => shape switch
    {
        "blunt" => (2, 0f, 1.8f),        // wide, heavy, clean
        "crushing" => (2, 0.04f, 1.8f),
        "wedge" => (2, 0f, 1.5f),
        "crescent" => (5, 0f, 0.7f),     // thin and clean: the classic slash
        "spike" => (2, 0.05f, 0.45f),    // a needle
        "piercing" => (2, 0.03f, 0.5f),
        "jagged" => (6, 0.055f, 1.0f),   // fire: torn
        "forked" => (5, 0.05f, 0.9f),
        "shattered" => (7, 0.07f, 1.1f),
        "faceted" => (4, 0.035f, 0.8f),  // frost: clean facets
        "chunked" => (3, 0.06f, 1.4f),
        "hex" => (3, 0f, 1.2f),
        "runic" => (4, 0f, 0.9f),
        "wave" => (5, 0.045f, 1.0f),
        "streaked" => (8, 0.02f, 0.6f),  // air: many fine trails
        "beam" => (3, 0.01f, 0.7f),
        "bubbled" => (4, 0.05f, 1.1f),
        "wisp" => (6, 0.045f, 0.8f),
        "radiant" => (7, 0.02f, 1.0f),
        "hollow" => (3, 0.03f, 1.0f),
        _ => (3, 0f, 1.0f),
    };

    /// <summary>
    /// Attach a renderer for <paramref name="spec"/>, styled by <paramref name="tags"/>.
    ///
    /// <paramref name="colourOverride"/> exists for enemy attacks: a tell reads as danger first and
    /// as an element second, so those stay warning-red while still taking their PROFILE from the
    /// attack's own tags. Style and signal are different jobs.
    /// </summary>
    public static SweptAttack Show(Node parent, SweepSpec spec, IReadOnlyList<string> tags,
                                   VfxBudget.Priority priority, float height,
                                   Color? colourOverride = null)
    {
        var row = VisualTheme.RowFor(tags);
        var (ribs, serration, frontWidth) = Profile(row.Shape);
        var n = new SweptAttack
        {
            _spec = spec,
            _colour = colourOverride ?? VisualTheme.ColorFor(tags),
            _height = height,
            _ribs = ribs,
            _serration = serration,
            _frontWidthK = frontWidth,
        };
        n._hold = VfxBudget.Take(1, priority);
        n._drawing = n._hold.Granted;
        parent.AddChild(n);
        return n;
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

    /// <summary>Windup: the whole footprint, brightening as commitment approaches.</summary>
    public void Telegraph(double progress01)
    {
        if (!_drawing || _finishing) return;
        var t = (float)Mathf.Clamp(progress01, 0.0, 1.0);
        // Faint and even early, firming up late — a tell should be legible well before it is urgent,
        // so this ramps rather than flashing at the last moment.
        Build(0.0, 1.0, edge: 1.0, wakeAlpha: 0.05f + 0.16f * t, frontAlpha: 0.10f + 0.30f * t);
    }

    /// <summary>Active: wake behind the front, bright edge at the front. <paramref name="u"/> is the
    /// kernel's own progress for this tick — never a separately-tweened value.</summary>
    public void Advance(double u)
    {
        if (!_drawing || _finishing) return;
        Build(0.0, Mathf.Clamp(u, 0.0, 1.0), edge: Mathf.Clamp(u, 0.0, 1.0),
              wakeAlpha: 0.30f, frontAlpha: 0.95f);
    }

    /// <summary>Let the last frame decay instead of vanishing — the fade is the only part of this
    /// node with a clock of its own, and it runs after the sim is finished with the attack.</summary>
    public void Finish() => _finishing = true;

    public override void _Process(double delta)
    {
        if (!_finishing) return;
        _fade -= delta / 0.18;
        if (_fade <= 0)
        {
            ReleaseOnce();
            QueueFree();
            return;
        }
        if (_drawing && _mat is not null)
            _mat.AlbedoColor = new Color(1, 1, 1, (float)_fade);
    }

    public override void _ExitTree() => ReleaseOnce();

    /// <summary>
    /// Give the reservation back exactly once, however this node ends.
    ///
    /// The first version guarded _ExitTree with <c>if (!_finishing)</c>, reasoning that a fading node
    /// would release itself in _Process. That leaks: a node freed by a scene change or a streaming
    /// recenter WHILE fading is already _finishing, so neither path returned the slot. One leaked
    /// instance per interrupted attack, and the budget only ever ratchets down — the counters drift
    /// until effects stop appearing and nothing in the log says why.
    /// </summary>
    private void ReleaseOnce()
    {
        if (_released) return;
        _released = true;
        _hold.Release();
    }

    // ---- geometry, derived from the spec ---------------------------------------------------------

    private Vector3 P(double simX, double simY) => new((float)simX, _height, (float)simY);

    private Vector3 Polar(double angleDeg, double radius)
    {
        var r = Mathf.DegToRad(angleDeg);
        return P(_spec.OriginX + Math.Cos(r) * radius, _spec.OriginY + Math.Sin(r) * radius);
    }

    /// <summary>
    /// Rebuild the whole mesh for this frame. Cheap enough to do every frame (tens of triangles) and
    /// worth it: a cached mesh would be a second copy of the attack's shape, which is exactly the
    /// duplication this class exists to avoid.
    /// </summary>
    private void Build(double uFrom, double uTo, double edge, float wakeAlpha, float frontAlpha)
    {
        _mesh.ClearSurfaces();
        _mesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        _verts = 0;

        switch (_spec.Kind)
        {
            case SweepKind.Arc: BuildArc(uFrom, uTo, edge, wakeAlpha, frontAlpha); break;
            case SweepKind.Disc: BuildDisc(uTo, wakeAlpha, frontAlpha); break;
            case SweepKind.Line:
            case SweepKind.Point: BuildLine(uTo, wakeAlpha, frontAlpha); break;
            default: BuildRect(wakeAlpha); break;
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

    private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color ab, Color cd)
    {
        _verts += 6;
        _mesh.SurfaceSetColor(ab); _mesh.SurfaceAddVertex(a);
        _mesh.SurfaceSetColor(ab); _mesh.SurfaceAddVertex(b);
        _mesh.SurfaceSetColor(cd); _mesh.SurfaceAddVertex(c);

        _mesh.SurfaceSetColor(ab); _mesh.SurfaceAddVertex(a);
        _mesh.SurfaceSetColor(cd); _mesh.SurfaceAddVertex(c);
        _mesh.SurfaceSetColor(cd); _mesh.SurfaceAddVertex(d);
    }

    private Color Shade(float alpha) => new(_colour.R, _colour.G, _colour.B, alpha);

    private void BuildArc(double uFrom, double uTo, double edge, float wakeAlpha, float frontAlpha)
    {
        var inner = (float)Math.Max(0.0, _spec.InnerRadius);
        var outer = (float)_spec.Radius;
        var a0 = SweepSystem.BladeAngle(_spec, uFrom);
        var a1 = SweepSystem.BladeAngle(_spec, uTo);

        // The wake: a ribbon between inner and outer radius over the span already swept, ramping
        // from nearly gone at the start of the swing to full at the front. The gradient IS the
        // teaching — it shows the player that only the leading edge is live.
        //
        // The outer edge alternates in and out by the element's serration, so a jagged weapon's
        // trail tears while a blunt one stays a clean sweep.
        for (var i = 0; i < ArcSegments; i++)
        {
            var t0 = i / (double)ArcSegments;
            var t1 = (i + 1) / (double)ArcSegments;
            var s0 = a0 + (a1 - a0) * t0;
            var s1 = a0 + (a1 - a0) * t1;
            var c0 = Shade(wakeAlpha * (float)(t0 * t0));
            var c1 = Shade(wakeAlpha * (float)(t1 * t1));
            var o0 = outer * (1f + (i % 2 == 0 ? _serration : -_serration));
            var o1 = outer * ((i + 1) % 2 == 0 ? 1f + _serration : 1f - _serration);
            Quad(Polar(s0, inner), Polar(s0, o0), Polar(s1, o1), Polar(s1, inner), c0, c1);
        }

        // RIBS: thin radial spokes through the wake. They are what makes the swing read as having
        // travelled rather than as a solid fan that appeared — and their count is the element's, so
        // a streaked air weapon leaves many fine trails where a mace leaves two heavy ones.
        for (var r = 1; r <= _ribs; r++)
        {
            var t = r / (double)(_ribs + 1);
            var sa = a0 + (a1 - a0) * t;
            var w = Math.Max(0.6, _spec.ArcDegrees * 0.012);
            var c = Shade(wakeAlpha * 1.35f * (float)(t * t));
            Quad(Polar(sa - w, inner), Polar(sa - w, outer),
                 Polar(sa + w, outer), Polar(sa + w, inner), c, c);
        }

        // The front: a short bright wedge straddling the live blade angle.
        var ae = SweepSystem.BladeAngle(_spec, edge);
        var halfWidth = Math.Max(1.5, _spec.ArcDegrees * 0.06) * _frontWidthK;
        var bright = Shade(frontAlpha);
        var dim = Shade(frontAlpha * 0.15f);
        Quad(Polar(ae - halfWidth, inner), Polar(ae - halfWidth, outer),
             Polar(ae, outer), Polar(ae, inner), dim, bright);
        Quad(Polar(ae, inner), Polar(ae, outer),
             Polar(ae + halfWidth, outer), Polar(ae + halfWidth, inner), bright, dim);
    }

    private void BuildDisc(double u, float wakeAlpha, float frontAlpha)
    {
        // The rim IS the hit: inner targets are struck before outer ones, and the ring the player
        // sees expanding is the literal test boundary rather than a decoration timed to match it.
        var r = (float)(_spec.Radius * u);
        var band = Mathf.Max(0.06f, (float)_spec.Radius * 0.06f);
        var fill = Shade(wakeAlpha * 0.35f);
        var bright = Shade(frontAlpha);
        for (var i = 0; i < ArcSegments * 2; i++)
        {
            var s0 = 360.0 * i / (ArcSegments * 2);
            var s1 = 360.0 * (i + 1) / (ArcSegments * 2);
            Quad(Polar(s0, Mathf.Max(0, r - band)), Polar(s0, r + band * 0.35f),
                 Polar(s1, r + band * 0.35f), Polar(s1, Mathf.Max(0, r - band)), bright, bright);
            // A faint interior so an expanding AoE reads as an area rather than a hoop.
            Quad(Polar(s0, 0), Polar(s0, Mathf.Max(0, r - band)),
                 Polar(s1, Mathf.Max(0, r - band)), Polar(s1, 0), Shade(0f), fill);
        }
    }

    private void BuildLine(double u, float wakeAlpha, float frontAlpha)
    {
        var reach = _spec.Radius * u;
        var w = Mathf.Max(0.08, _spec.CarrierRadius > 0 ? _spec.CarrierRadius : 0.12);
        var perp = _spec.FacingDeg + 90.0;
        var pr = Mathf.DegToRad((float)perp);
        var off = new Vector3(Mathf.Cos(pr) * (float)w, 0, Mathf.Sin(pr) * (float)w);

        var tail = Polar(_spec.FacingDeg, 0);
        var tip = Polar(_spec.FacingDeg, reach);
        Quad(tail - off, tail + off, tip + off, tip - off, Shade(wakeAlpha), Shade(frontAlpha));
    }

    private void BuildRect(float alpha)
    {
        var r = Mathf.DegToRad((float)_spec.FacingDeg);
        var fwd = new Vector3(Mathf.Cos(r), 0, Mathf.Sin(r));
        var side = new Vector3(-fwd.Z, 0, fwd.X) * (float)(_spec.Width / 2.0);
        var half = fwd * (float)(_spec.Height / 2.0);
        var c = P(_spec.OriginX, _spec.OriginY);
        var col = Shade(alpha);
        Quad(c - half - side, c - half + side, c + half + side, c + half - side, col, col);
    }
}
