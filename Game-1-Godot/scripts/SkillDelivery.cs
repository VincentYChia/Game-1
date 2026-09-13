using Godot;

namespace Game1.Godot;

/// <summary>How a spell GETS to where it goes.</summary>
public enum DeliveryKind
{
    /// <summary>It is already there — a self-buff has no journey to animate.</summary>
    None,

    /// <summary>A mote flies to the target and blooms on arrival. The default for anything aimed.</summary>
    Bolt,

    /// <summary>A beam extends from the caster to the target, then the payload opens at its tip.</summary>
    Lance,

    /// <summary>An arcing lob that falls onto the point.</summary>
    Lob,

    /// <summary>It comes down from above onto the point.</summary>
    Descend,

    /// <summary>A wave races out along the ground from the caster.</summary>
    Rush,
}

/// <summary>
/// THE JOURNEY. A spell that simply appears where it was aimed is an instant effect wearing a
/// spell's clothes.
///
/// This was the missing beat. Skills resolved, and their assembly blinked into existence at the
/// destination with nothing connecting the caster to it — so a "bolt" and a "blessing" and a "slam"
/// all arrived the same way, which is to say they did not arrive at all, they were simply
/// somewhere. Reach is a huge part of what makes a spell read as a spell: you threw something, it
/// travelled, it landed.
///
/// Delivery is DERIVED like everything else, from the skill's target and verb and the element's own
/// motion word (see <see cref="SkillGrammar"/>). A lance extends, a bolt flies, a lob arcs, a slam
/// falls, a shockwave races the ground.
///
/// HONESTY RULE, and it is the one that constrains this whole class: a delivery may only be drawn
/// where the payload really does land somewhere else. A player-centred nova must NOT be given a
/// journey to the cursor, however much better it would look, because the damage happens at the
/// caster's feet. Travelling to a place nothing happens is precisely the dishonesty the swept
/// attacks were built to remove, and it would be worse here for being prettier.
/// </summary>
public partial class SkillDelivery : Node3D
{
    private const int TrailPoints = 14;

    private MeshInstance3D _mi = null!;
    private ImmediateMesh _mesh = null!;
    private StandardMaterial3D _mat = null!;

    private Vector3 _from, _to;
    private DeliveryKind _kind;
    private Color _colour = Colors.White;
    /// <summary>
    /// Vertices written this frame. An ImmediateMesh surface that is opened and closed with NOTHING
    /// in it makes Godot log "No vertices were added, surface can't be created" every single frame,
    /// and every one of these effects has legitimately-empty frames — a phase whose weight has just
    /// rounded to zero, a trail with one point, a lance with no length yet. The log noise is the
    /// mild part; the real cost is that it buries actual errors.
    /// </summary>
    private int _verts;

    private int _facets = 8;
    private float _size = 0.22f;
    private double _dur = 0.3, _age;
    private Action<Vector3>? _onArrive;
    private bool _arrived;

    private readonly List<Vector3> _trail = new();
    private VfxBudget.Reservation _hold;
    private bool _drawing;
    private bool _released;

    /// <summary>
    /// Send <paramref name="v"/>'s payload from <paramref name="from"/> to <paramref name="to"/>,
    /// invoking <paramref name="onArrive"/> with the landing point when it gets there.
    ///
    /// A <see cref="DeliveryKind.None"/> delivery, a refused budget or a negligible distance all call
    /// back IMMEDIATELY rather than silently dropping the payload — the journey is decoration, the
    /// arrival is not, and a dropped effect must never be a possible outcome of a busy frame.
    /// </summary>
    public static void Send(Node world, SkillVisual v, Vector3 from, Vector3 to,
                            Action<Vector3> onArrive)
    {
        var dist = from.DistanceTo(to);
        if (v.Delivery == DeliveryKind.None || dist < 0.6f)
        {
            onArrive(to);
            return;
        }

        var n = new SkillDelivery
        {
            _from = from,
            _to = to,
            _kind = v.Delivery,
            _colour = VisualTheme.ColorFor(new[] { v.Spec.Colour }),
            _facets = Mathf.Clamp(v.Spec.Segments > 2 ? v.Spec.Segments : 8, 3, 16),
            _size = Mathf.Clamp(v.Radius * 0.18f, 0.10f, 0.40f),
            _onArrive = onArrive,
            // Travel TIME comes from a speed, not a fixed duration: a spell crossing eight tiles
            // should take longer than one crossing two, or distance stops meaning anything.
            _dur = v.Delivery == DeliveryKind.Descend
                ? 0.30
                : Mathf.Clamp(dist / Mathf.Max(1f, v.TravelSpeed), 0.08f, 1.1f),
        };
        n._hold = VfxBudget.Take(1, VfxBudget.Priority.PlayerTell);
        n._drawing = n._hold.Granted;
        world.AddChild(n);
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

    /// <summary>Where the payload is at progress t — the one function every kind differs by.</summary>
    private Vector3 At(float t)
    {
        switch (_kind)
        {
            case DeliveryKind.Lob:
            {
                // A real arc: height peaks at the midpoint and scales with the distance thrown, so a
                // short lob is a hop and a long one is a mortar.
                var flat = _from.Lerp(_to, t);
                var span = _from.DistanceTo(_to);
                return flat + Vector3.Up * (Mathf.Sin(t * Mathf.Pi) * Mathf.Clamp(span * 0.30f, 0.6f, 3.2f));
            }

            case DeliveryKind.Descend:
            {
                // Straight down out of the sky, accelerating — a fall, not a lerp.
                var high = _to + Vector3.Up * 5.0f;
                return high.Lerp(_to, t * t);
            }

            case DeliveryKind.Rush:
                // Hugs the ground: it is a wave, not a flight.
                return new Vector3(Mathf.Lerp(_from.X, _to.X, t), _from.Y + 0.10f,
                                   Mathf.Lerp(_from.Z, _to.Z, t));

            default:
                return _from.Lerp(_to, t);
        }
    }

    public override void _Process(double delta)
    {
        _age += delta;
        var t = (float)Mathf.Clamp(_age / _dur, 0.0, 1.0);

        if (_drawing)
        {
            var head = At(t);
            _trail.Add(head);
            while (_trail.Count > TrailPoints) _trail.RemoveAt(0);
            Build(head, t);
        }

        if (!_arrived && t >= 1f)
        {
            _arrived = true;
            _onArrive?.Invoke(_to);
            _onArrive = null;
            // Let the trail catch up and fade rather than vanishing the instant the payload lands.
            if (!_drawing) { ReleaseOnce(); QueueFree(); return; }
        }

        if (_arrived && _age > _dur + 0.22)
        {
            ReleaseOnce();
            QueueFree();
        }
    }

    public override void _ExitTree() => ReleaseOnce();

    private void ReleaseOnce()
    {
        if (_released) return;
        _released = true;
        // A payload must never be lost to teardown: if the node dies before arriving (scene change,
        // streaming recenter), deliver it now rather than dropping it on the floor.
        _onArrive?.Invoke(_to);
        _onArrive = null;
        _hold.Release();
    }

    private void Build(Vector3 head, float t)
    {
        _mesh.ClearSurfaces();
        _mesh.SurfaceBegin(Mesh.PrimitiveType.Triangles);
        _verts = 0;

        var fade = _arrived ? Mathf.Clamp(1f - (float)((_age - _dur) / 0.22), 0f, 1f) : 1f;

        if (_kind == DeliveryKind.Lance)
        {
            // The lance does not fly — it EXTENDS. Its tip is the contact, and the shaft behind it
            // stays, so the player reads a line drawn between them rather than a thrown object.
            LanceShaft(_from, _from.Lerp(_to, t), fade);
        }
        else if (_kind == DeliveryKind.Rush)
        {
            // A widening crescent on the ground, facing the way it is running.
            GroundWave(head, t, fade);
        }
        else
        {
            Trail(fade);
        }

        if (!_arrived) Core(head, fade);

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

    private Color Shade(float a) => new(_colour.R, _colour.G, _colour.B, Mathf.Clamp(a, 0f, 1f));

    private void Tri(Vector3 p0, Vector3 p1, Vector3 p2, Color c0, Color c1, Color c2)
    {
        _verts += 3;
        _mesh.SurfaceSetColor(c0); _mesh.SurfaceAddVertex(p0);
        _mesh.SurfaceSetColor(c1); _mesh.SurfaceAddVertex(p1);
        _mesh.SurfaceSetColor(c2); _mesh.SurfaceAddVertex(p2);
    }

    private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color ab, Color cd)
    {
        Tri(a, b, c, ab, ab, cd);
        Tri(a, c, d, ab, cd, cd);
    }

    /// <summary>The payload itself: a faceted disc facing the way it is going.</summary>
    private void Core(Vector3 head, float fade)
    {
        var dir = (_to - _from).Normalized();
        if (dir.LengthSquared() < 1e-6f) dir = Vector3.Forward;
        var up = Mathf.Abs(dir.Dot(Vector3.Up)) > 0.95f ? Vector3.Right : Vector3.Up;
        var a = dir.Cross(up).Normalized();
        var b = dir.Cross(a).Normalized();

        var c = Shade(0.95f * fade);
        var edge = Shade(0f);
        for (var i = 0; i < _facets; i++)
        {
            var t0 = Mathf.Tau * i / _facets;
            var t1 = Mathf.Tau * (i + 1) / _facets;
            Tri(head,
                head + (a * Mathf.Cos(t0) + b * Mathf.Sin(t0)) * _size,
                head + (a * Mathf.Cos(t1) + b * Mathf.Sin(t1)) * _size, c, edge, edge);
        }
    }

    /// <summary>A tapering ribbon through the positions the payload actually occupied.</summary>
    private void Trail(float fade)
    {
        if (_trail.Count < 2) return;
        var up = Vector3.Up;
        for (var i = 0; i < _trail.Count - 1; i++)
        {
            var f0 = i / (float)(_trail.Count - 1);
            var f1 = (i + 1) / (float)(_trail.Count - 1);
            var d = (_trail[i + 1] - _trail[i]);
            if (d.LengthSquared() < 1e-8f) continue;
            var side = d.Normalized().Cross(up).Normalized();
            if (side.LengthSquared() < 1e-6f) side = Vector3.Right;

            var w0 = _size * 0.55f * f0;
            var w1 = _size * 0.55f * f1;
            Quad(_trail[i] - side * w0, _trail[i] + side * w0,
                 _trail[i + 1] + side * w1, _trail[i + 1] - side * w1,
                 Shade(0.42f * f0 * f0 * fade), Shade(0.42f * f1 * f1 * fade));
        }
    }

    /// <summary>A shaft from the caster to the current tip, brightest at the tip.</summary>
    private void LanceShaft(Vector3 from, Vector3 tip, float fade)
    {
        var d = tip - from;
        if (d.LengthSquared() < 1e-8f) return;
        var side = d.Normalized().Cross(Vector3.Up).Normalized();
        if (side.LengthSquared() < 1e-6f) side = Vector3.Right;
        var w = _size * 0.45f;
        Quad(from - side * w, from + side * w, tip + side * w, tip - side * w,
             Shade(0.18f * fade), Shade(0.85f * fade));
    }

    /// <summary>A low crescent racing outward from the caster.</summary>
    private void GroundWave(Vector3 head, float t, float fade)
    {
        var dir = (_to - _from);
        dir.Y = 0;
        if (dir.LengthSquared() < 1e-8f) return;
        dir = dir.Normalized();
        var side = dir.Cross(Vector3.Up).Normalized();

        // The wave widens as it travels, the way a real front spreads.
        var half = Mathf.Lerp(0.35f, 1.5f, t) * (1f + _size);
        var depth = _size * 1.4f;
        var c = Shade(0.75f * fade * (1f - t * 0.4f));
        var edge = Shade(0f);

        const int segs = 9;
        for (var i = 0; i < segs; i++)
        {
            var u0 = i / (float)segs * 2f - 1f;
            var u1 = (i + 1) / (float)segs * 2f - 1f;
            // Bow the front back at its edges so it reads as a curved wave, not a plank.
            Vector3 P(float u) => head + side * (u * half) - dir * (u * u * half * 0.45f);
            Quad(P(u0) - dir * depth, P(u0), P(u1), P(u1) - dir * depth, edge, c);
        }
    }
}
