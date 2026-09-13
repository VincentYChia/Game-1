using Godot;

namespace Game1.Godot;

/// <summary>
/// Shared "how to play" card builder — ONE consistent, readable presentation for every
/// minigame's instructions: a bordered panel with a big TITLE, a GOAL line, a CONTROLS
/// grid of key-chip → action rows, and optional TIPS bullets. Replaces the old cramped
/// multi-line Labels so the rules are actually organised and easy to read.
///
/// Usage (in a minigame's OnBegin / ready screen):
///   readyBox.AddChild(MinigameInstructions.Build(
///       "Impurity Folds",
///       "Beat the impurities out of the metal — hit each lane's key as its bar reaches the line.",
///       new[] { ("W A S D", "the four lanes (arrows work too)"), ("SPACE", "the accent downbeat") },
///       new[] { "Long clean streaks purify faster.", "The forge never stops — a miss just costs points." },
///       Accent));
/// </summary>
public static class MinigameInstructions
{
    public static Control Build(string title, string goal,
        (string Key, string Action)[] controls, string[] tips, Color accent, float minWidth = 560f)
    {
        var panel = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            CustomMinimumSize = new Vector2(minWidth + 48f, 0),   // hard width floor so nothing collapses
        };
        panel.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(0.07f, 0.09f, 0.13f, 0.96f), accent, 2, 14));

        var pad = new MarginContainer();
        foreach (var s in new[] { "left", "right", "top", "bottom" }) pad.AddThemeConstantOverride($"margin_{s}", 24);
        panel.AddChild(pad);

        var col = new VBoxContainer { CustomMinimumSize = new Vector2(minWidth, 0) };
        col.AddThemeConstantOverride("separation", 12);
        pad.AddChild(col);

        var t = new Label { Text = title, HorizontalAlignment = HorizontalAlignment.Center };
        t.AddThemeFontSizeOverride("font_size", 26);
        t.AddThemeColorOverride("font_color", accent);
        col.AddChild(t);

        if (!string.IsNullOrEmpty(goal))
        {
            col.AddChild(Header("GOAL", accent));
            col.AddChild(Body(goal, 16, 1f));
        }

        if (controls is { Length: > 0 })
        {
            col.AddChild(Header("CONTROLS", accent));
            // One HBox row per control: [key chip] [action label]. Rows are direct VBox children (stretched to
            // full width); the action label uses ExpandFill so it gets real width and wraps normally — a
            // GridContainer collapsed the autowrap label to one-char-per-line, which broke the whole card.
            foreach (var (key, action) in controls)
            {
                var row = new HBoxContainer();
                row.AddThemeConstantOverride("separation", 12);
                var chip = Chip(key, accent);
                chip.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
                row.AddChild(chip);
                var a = Body(action, 16, 1f, VerticalAlignment.Center);
                a.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
                row.AddChild(a);
                col.AddChild(row);
            }
        }

        if (tips is { Length: > 0 })
        {
            col.AddChild(Header("TIPS", accent));
            foreach (var tip in tips) col.AddChild(Body("-  " + tip, 14, 0.82f));
        }

        return panel;
    }

    private static Label Header(string text, Color accent)
    {
        var l = new Label { Text = text };
        l.AddThemeFontSizeOverride("font_size", 13);
        l.AddThemeColorOverride("font_color", new Color(accent.R, accent.G, accent.B, 0.9f));
        return l;
    }

    private static Label Body(string text, int size, float alpha, VerticalAlignment valign = VerticalAlignment.Top)
    {
        var l = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart, VerticalAlignment = valign };
        l.AddThemeFontSizeOverride("font_size", size);
        l.Modulate = new Color(1, 1, 1, alpha);
        return l;
    }

    private static Control Chip(string key, Color accent)
    {
        var p = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter,
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
        };
        p.AddThemeStyleboxOverride("panel", UiTheme.Box(new Color(accent.R * 0.2f, accent.G * 0.2f, accent.B * 0.2f, 0.9f), accent, 1, 6));
        var l = new Label { Text = key, HorizontalAlignment = HorizontalAlignment.Center };
        l.AddThemeFontSizeOverride("font_size", 15);
        l.AddThemeColorOverride("font_color", accent);
        p.AddChild(l);
        return p;
    }
}
