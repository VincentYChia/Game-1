using Godot;
using Game1.Core.Content;
using Game1.Core.Data;

namespace Game1.Godot;

/// <summary>
/// The game's single access point to the visual rows — "fire is always fire", enforced.
///
/// Before this existed there were three divergent fire colours in the tree (a C# literal in
/// SkillVfx, visual-config's typeColors, and hardcoded values inside the 2D state visuals), and the
/// lookups were first-tag-wins and case-sensitive. A [physical, fire] weapon rendered white; the
/// shipped tags `Physical` / `SLASHING` / `BURN` fell through to a generic fallback entirely.
///
/// Every Godot-side visual now resolves through here, so adding an element is one JSON row rather
/// than an edit in each renderer. Degrades safely: if the rows cannot be found the miss colour is
/// returned, which is deliberately loud — a missing row should be obvious in a screenshot, never a
/// plausible default.
/// </summary>
public static class VisualTheme
{
    private static VisualRows? _rows;

    public static VisualRows Rows
    {
        get
        {
            if (_rows is not null) return _rows;
            _rows = new VisualRows();
            var root = ContentPaths.TryGetContentRoot();
            if (root is not null) _rows.Load(root);
            if (!_rows.Loaded)
                GD.PushWarning("[vfx] visual-rows.json not found — every element will render as the " +
                               "magenta miss colour. Check GAME1_CONTENT_ROOT.");
            return _rows;
        }
    }

    private static Color ToColor(VisualRow r) =>
        new(r.Hue.R / 255f, r.Hue.G / 255f, r.Hue.B / 255f);

    /// <summary>The winning hue for a tag set (argmax over rows; riders tint but never win).</summary>
    public static Color ColorFor(IEnumerable<string> tags) => ToColor(Rows.Resolve(tags));

    /// <summary>The winning hue for a single tag.</summary>
    public static Color ColorFor(string tag) => ToColor(Rows.Resolve(new[] { tag }));

    /// <summary>The full row, for callers that also want the shape / motion / archetype channels.</summary>
    public static VisualRow RowFor(IEnumerable<string> tags) => Rows.Resolve(tags);

    /// <summary>Archetype seeds axis defaults before per-tag modulators fold in.</summary>
    public static string ArchetypeFor(IEnumerable<string> tags) => Rows.Resolve(tags).Archetype;
}
