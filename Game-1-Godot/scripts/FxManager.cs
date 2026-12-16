using Godot;

namespace Game1.Godot;

/// <summary>
/// Procedural combat/interaction feedback: swing arcs, floating text, scale
/// punches. Pure presentation — CombatWorld spawns these on certified sim
/// events; nothing here owns game state. Damage-number lifetime and crit
/// scale honor the designer's visual-config values (VisualConfig port).
/// </summary>
public partial class FxManager : Node3D
{
    public const float TextLifetime = 1.2f;   // visual-config lifetimeMs 1200
    public const float CritScale = 1.8f;      // visual-config critScaleMultiplier

    /// <summary>
    /// How far above a sprite enemy's root its drawn top sits: where a damage number starts, and where
    /// a weapon's on-hit procs stack from on a target with no active body (weapon spec D17,
    /// CombatWorld.DrawnTop). One named copy, so the number and the procs cannot drift apart - a proc
    /// that started below the number's line would sit inside the sprite it is meant to float over.
    /// </summary>
    public const float SpriteTopLift = 1.9f;

    /// <summary>Rising, fading billboard text (damage numbers, loot, events).</summary>
    public void FloatText(Vector3 worldPos, string text, Color color, float scale = 1f)
        => FloatTextAt(worldPos + new Vector3(0, SpriteTopLift, 0), text, color, scale);

    /// <summary>
    /// FloatText at an exact world position. FloatText's fixed +1.9 lift assumes
    /// a billboard of fixed height; a meshed creature body is as tall as its
    /// skeleton, so the caller passes its own apex and the number starts there
    /// instead of inside a golem or floating far above a rat.
    /// </summary>
    public void FloatTextAt(Vector3 exactWorldPos, string text, Color color, float scale = 1f)
    {
        // Damage numbers are player-facing tells — highest priority, dropped only at the hard ceiling.
        if (!VfxBudget.TryReserve(1, VfxBudget.Priority.PlayerTell)) return;
        var label = new Label3D
        {
            Text = text,
            Modulate = color,
            FontSize = (int)(56 * scale),
            OutlineSize = 14,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            NoDepthTest = true,
            Position = exactWorldPos,
        };
        AddChild(label);
        label.TreeExiting += () => VfxBudget.Release(1);
        var tween = CreateTween();
        tween.TweenProperty(label, "position:y", label.Position.Y + 1.3f, TextLifetime)
             .SetTrans(Tween.TransitionType.Cubic).SetEase(Tween.EaseType.Out);
        tween.Parallel().TweenProperty(label, "modulate:a", 0f, TextLifetime)
             .SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.In);
        tween.TweenCallback(Callable.From(label.QueueFree));
    }

    /// <summary>Impact punch: quick scale-up, springy settle.</summary>
    public void PunchScale(Node3D node, float amount = 1.18f)
    {
        var tween = CreateTween();
        tween.TweenProperty(node, "scale", Vector3.One * amount, 0.05f);
        tween.TweenProperty(node, "scale", Vector3.One, 0.14f)
             .SetTrans(Tween.TransitionType.Back).SetEase(Tween.EaseType.Out);
    }
}
