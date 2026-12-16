using Godot;

namespace Game1.Godot;

/// <summary>
/// Modular 3D skill/combat effects, keyed on geometry tags the same way the
/// 2D attack_effects manager was (circle → ground ring, beam → thrust,
/// cone → wedge, chain → links, single/pierce → slash). Element tags pick
/// the color. Everything is procedural (mesh + tween), additive-blended, and
/// self-frees — no assets.
/// </summary>
public partial class SkillVfx : Node3D
{
    /// <summary>
    /// Element hue now comes from the shared visual rows (Definitions.JSON/visual-rows.json) via
    /// <see cref="VisualTheme"/>, not from a literal here.
    ///
    /// The literal this replaced knew 9 keys where the canonical vocabulary has 13 (it was missing
    /// frost, slashing, piercing, crushing and energy, and spelled frost as "ice"), disagreed with
    /// visual-config's own fire colour, matched case-sensitively so shipped tags like "Physical" and
    /// "BURN" never hit, and returned the FIRST recognised tag — so a [physical, fire] weapon
    /// rendered white. Resolution is argmax now, and riders tint without hijacking the body.
    /// </summary>
    public static Color ColorFor(IEnumerable<string> tags) => VisualTheme.ColorFor(tags);

    /// <summary>Default additive alpha. Callers scale it via the `intensity` parameter — passing a
    /// pre-dimmed Color does NOT work, because Mat replaces the alpha channel outright.</summary>
    private const float BaseAlpha = 0.85f;

    private static StandardMaterial3D Mat(Color c, float alpha = BaseAlpha)
        => new()
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            AlbedoColor = new Color(c, Mathf.Clamp(alpha, 0f, 1f)),
        };

    /// <summary>Expanding flat ring on the ground (circle/AoE skills).</summary>
    public void Circle(Vector3 pos, float radius, Color color, float intensity = 1f)
    {
        if (!VfxBudget.TryReserve(1, VfxBudget.Priority.EnemyTell)) return;
        var mat = Mat(color, BaseAlpha * intensity);
        var mesh = new MeshInstance3D
        {
            Mesh = new TorusMesh { InnerRadius = radius * 0.72f, OuterRadius = radius },
            MaterialOverride = mat,
            Position = pos + new Vector3(0, 0.12f, 0),
            Rotation = new Vector3(Mathf.Pi / 2, 0, 0),   // lay flat
            Scale = new Vector3(0.2f, 0.2f, 0.2f),
        };
        AddChild(mesh);
        mesh.TreeExiting += () => VfxBudget.Release(1);
        var tw = CreateTween();
        tw.TweenProperty(mesh, "scale", Vector3.One, 0.28f)
            .SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        tw.Parallel().TweenProperty(mat, "albedo_color:a", 0f, 0.5f)
            .SetEase(Tween.EaseType.In);
        tw.TweenCallback(Callable.From(mesh.QueueFree));
    }

    /// <summary>A bright thrust cylinder from origin to target (beam/line).</summary>
    public void Beam(Vector3 from, Vector3 to, Color color, float intensity = 1f)
    {
        if (!VfxBudget.TryReserve(1, VfxBudget.Priority.EnemyTell)) return;
        var mid = (from + to) * 0.5f;
        var len = from.DistanceTo(to);
        if (len < 0.05f) len = 0.05f;
        var mat = Mat(color, BaseAlpha * intensity);
        var mesh = new MeshInstance3D
        {
            Mesh = new CylinderMesh
            { TopRadius = 0.12f, BottomRadius = 0.12f, Height = len },
            MaterialOverride = mat,
            Position = mid,
        };
        // Cylinder's axis is +Y; aim it along (to-from)
        var dir = (to - from).Normalized();
        if (dir.LengthSquared() > 0.001f && Mathf.Abs(dir.Dot(Vector3.Up)) < 0.999f)
            mesh.LookAtFromPosition(mid, to, Vector3.Up);
        mesh.RotateObjectLocal(Vector3.Right, Mathf.Pi / 2);   // +Z → +Y axis
        AddChild(mesh);
        mesh.TreeExiting += () => VfxBudget.Release(1);
        var tw = CreateTween();
        tw.TweenProperty(mat, "albedo_color:a", 0f, 0.3f).SetEase(Tween.EaseType.In);
        tw.Parallel().TweenProperty(mesh, "scale",
            new Vector3(0.3f, 1f, 0.3f), 0.3f);
        tw.TweenCallback(Callable.From(mesh.QueueFree));
    }

    /// <summary>A flat expanding wedge in front of the caster (cone/slash).</summary>
    public void Wedge(Vector3 origin, float yawDeg, float halfAngle, float range,
                      Color color, float intensity = 1f)
    {
        if (!VfxBudget.TryReserve(1, VfxBudget.Priority.EnemyTell)) return;
        var mat = Mat(color, 0.7f * intensity);
        var pivot = new Node3D
        {
            Position = origin + new Vector3(0, 0.9f, 0),
            RotationDegrees = new Vector3(0, yawDeg, 0),
        };
        pivot.AddChild(new MeshInstance3D
        { Mesh = BuildFan(halfAngle, range), MaterialOverride = mat });
        AddChild(pivot);
        pivot.TreeExiting += () => VfxBudget.Release(1);
        var tw = CreateTween();
        tw.TweenProperty(pivot, "scale", Vector3.One * 1.15f, 0.14f)
            .SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        tw.Parallel().TweenProperty(mat, "albedo_color:a", 0f, 0.28f)
            .SetEase(Tween.EaseType.In);
        tw.TweenCallback(Callable.From(pivot.QueueFree));
    }

    /// <summary>A small burst sphere at a point (single-target / chain node).</summary>
    public void Burst(Vector3 pos, Color color, float intensity = 1f)
    {
        if (!VfxBudget.TryReserve(1, VfxBudget.Priority.EnemyTell)) return;
        var mat = Mat(color, BaseAlpha * intensity);
        var mesh = new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = 0.35f, Height = 0.7f },
            MaterialOverride = mat,
            Position = pos + new Vector3(0, 0.9f, 0),
            Scale = Vector3.One * 0.3f,
        };
        AddChild(mesh);
        mesh.TreeExiting += () => VfxBudget.Release(1);
        var tw = CreateTween();
        tw.TweenProperty(mesh, "scale", Vector3.One * 1.4f, 0.22f)
            .SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        tw.Parallel().TweenProperty(mat, "albedo_color:a", 0f, 0.3f)
            .SetEase(Tween.EaseType.In);
        tw.TweenCallback(Callable.From(mesh.QueueFree));
    }

    // Flat fan in the XZ plane pointing +X (before the pivot yaw)
    private static ArrayMesh BuildFan(float halfAngleRad, float range)
    {
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        const int segs = 10;
        for (var i = 0; i < segs; i++)
        {
            var a0 = -halfAngleRad + 2 * halfAngleRad * i / segs;
            var a1 = -halfAngleRad + 2 * halfAngleRad * (i + 1) / segs;
            var c = Vector3.Zero;
            var o0 = new Vector3(Mathf.Cos(a0) * range, 0, Mathf.Sin(a0) * range);
            var o1 = new Vector3(Mathf.Cos(a1) * range, 0, Mathf.Sin(a1) * range);
            st.AddVertex(c); st.AddVertex(o0); st.AddVertex(o1);
        }
        return st.Commit();
    }
}
