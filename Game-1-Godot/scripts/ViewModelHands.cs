using Godot;

namespace Game1.Godot;

/// <summary>
/// Placeholder procedural arms attached to the player (no rigged model yet).
/// A shoulder pivot at chest height carries a forward-pointing arm + fist;
/// CombatWorld points it at the sim facing and calls PlayAttack (overhead
/// swing) or PlayGather (downward chop). Visible in both third and first
/// person since it lives on the body, not the camera.
/// </summary>
public partial class ViewModelHands : Node3D
{
    private Node3D _pivot = null!;
    private Tween? _tween;

    /// <summary>Matches the body capsule color (WorldBootstrap player color).</summary>
    public Color BodyColor { get; set; } = new(80 / 255f, 180 / 255f, 1f);

    public override void _Ready()
    {
        // Shoulder pivot low and to the right so the arm stays out of the
        // first-person view center; it extends forward (-Z).
        _pivot = new Node3D { Position = new Vector3(0.34f, 0.85f, 0) };
        AddChild(_pivot);

        var skin = new StandardMaterial3D { AlbedoColor = BodyColor };

        var arm = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(0.14f, 0.14f, 0.6f) },
            MaterialOverride = skin,
            Position = new Vector3(0, 0, -0.4f),
        };
        _pivot.AddChild(arm);

        var fist = new MeshInstance3D
        {
            Mesh = new BoxMesh { Size = new Vector3(0.2f, 0.2f, 0.2f) },
            MaterialOverride = skin,
            Position = new Vector3(0, 0, -0.72f),
        };
        _pivot.AddChild(fist);

        _pivot.RotationDegrees = new Vector3(-28, 0, 0);   // resting, angled down
    }

    /// <summary>Point the arm along the camera's flattened forward every
    /// frame so it always aims where the player is looking (the capsule
    /// itself never rotates).</summary>
    public override void _Process(double delta)
    {
        var cam = GetViewport().GetCamera3D();
        if (cam is null) return;
        var fwd = -cam.GlobalTransform.Basis.Z;
        fwd.Y = 0;
        if (fwd.LengthSquared() < 1e-4f) return;
        fwd = fwd.Normalized();
        // Local -Z of a Node with yaw θ is (-sinθ, 0, -cosθ); solve for θ so
        // it aligns with fwd.
        Rotation = new Vector3(0, Mathf.Atan2(-fwd.X, -fwd.Z), 0);
    }

    /// <summary>Overhead swing: wind up, snap down, settle. A fixed 0.12 s + 0.22 s tween that knows
    /// nothing about the attack it accompanies, so it is kept only for the skill cast, whose gesture
    /// has no windup/active/recovery of its own to follow. A weapon swing uses the timed overload below
    /// (WEAPON_INTEGRATION_SPEC D20): with a 600 ms windup this tween would finish before the blade
    /// ever appeared.</summary>
    public void PlayAttack()
    {
        _tween?.Kill();
        _tween = CreateTween();
        _pivot.RotationDegrees = new Vector3(-60, 0, 0);   // wound up
        _tween.TweenProperty(_pivot, "rotation_degrees",
            new Vector3(35, 0, 0), 0.12f)
            .SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        _tween.TweenProperty(_pivot, "rotation_degrees",
            new Vector3(-28, 0, 0), 0.22f)
            .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
    }

    /// <summary>
    /// The swing's own timing (D20): wind up over the windup, strike over the active window, settle over
    /// the recovery. Presentation only; nothing reads it back.
    ///
    /// Why it tweens INTO the wound-up pose rather than snapping there like the fixed overload: the
    /// windup is now a real span the player waits through (up to 600 ms for a hammer), and a snap would
    /// show the arm already cocked for the whole of it, which reads as a stalled animation rather than
    /// as anticipation. The floors (40 ms per stroke, 60 ms to settle) only stop a zero or degenerate
    /// timing from producing a zero-length tween, which Godot completes at once, so the arm would jump
    /// to the pose with no motion the eye can read. Every shipped profile's active and recovery is well
    /// above them (the shortest are the dagger's 120 and 160 ms); only a very short windup can meet its
    /// floor, which then delays the hands, never the blade.
    /// </summary>
    public void PlayAttack(double windupMs, double activeMs, double recoveryMs)
    {
        _tween?.Kill();
        _tween = CreateTween();
        _tween.TweenProperty(_pivot, "rotation_degrees", new Vector3(-60, 0, 0),
                             (float)Math.Max(0.04, windupMs / 1000.0))
              .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.Out);
        _tween.TweenProperty(_pivot, "rotation_degrees", new Vector3(35, 0, 0),
                             (float)Math.Max(0.04, activeMs / 1000.0))
              .SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        _tween.TweenProperty(_pivot, "rotation_degrees", new Vector3(-28, 0, 0),
                             (float)Math.Max(0.06, recoveryMs / 1000.0))
              .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
    }

    /// <summary>
    /// The shoulder pivot in world space: the base of the anchor the lifesteal heal burst plays at
    /// (weapon-fx.json outcome rows with <c>at: attacker</c>; the caller adds 0.6 tiles along the
    /// facing, spec section 3.2). The pivot rides the body at chest height, so a burst placed from it is
    /// in view in first person as well as third, where a burst at the capsule centre would sit inside or
    /// behind the camera. Read-only: nothing writes the arm through it.
    /// </summary>
    public Vector3 PivotWorld => _pivot.GlobalPosition;

    /// <summary>Downward chop with a small forward reach (gather).</summary>
    public void PlayGather()
    {
        _tween?.Kill();
        _tween = CreateTween();
        _pivot.RotationDegrees = new Vector3(-45, 0, 0);
        _tween.TweenProperty(_pivot, "rotation_degrees",
            new Vector3(50, 0, 0), 0.16f)
            .SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.Out);
        _tween.TweenProperty(_pivot, "rotation_degrees",
            new Vector3(-28, 0, 0), 0.24f)
            .SetTrans(Tween.TransitionType.Sine).SetEase(Tween.EaseType.InOut);
    }
}
