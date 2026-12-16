using System.Globalization;
using System.Text;

namespace Game1.Core.Looks.Modifiers;

/// <summary>
/// The canonical text of what the stack moved, and its hash (FOLD_IN 3.3 item 4; VAS 4.9 item 4). The text lists,
/// in a fixed order (components as the template declared them, then the designs brought in; parameters ordinal),
/// every value that differs from its base, at the canonical precision the existing texts use (1e-5, as BodyRecipe's
/// Canon.Num), every presence that decides drawing, and every design brought in (one instance per host word, written
/// `+&lt;design&gt;@&lt;host&gt;`). Colour is printed as its 8-bit hex where the swatch encodes, else as its three
/// channels, whenever it differs from the DECLARED swatch (a row or the inherit base rule changed it).
///
/// PRECISION: 1e-5, BodyRecipe's Canon.Num, finer than LookRecipe's 3 decimals. A key's job is to never let two
/// different looks share a mesh; a finer print can only split keys LookRecipe would merge (one extra cache entry for
/// a difference under 1e-3), never merge two that differ, and one precision serves every domain's key alike.
///
/// The keys gain `|mods=&lt;hash&gt;` ONLY when the resolution is not identity, so at zero rows every key, recipe text
/// and golden stays byte-equal: the rule BodyRecipe.SharpDeg (null default) and HeldLook's Grammar &gt; 0 already use.
/// A key whose text prints every resolved value (BodyRecipe's) needs no segment at all.
/// </summary>
public static class ModifierHash
{
    public static string CanonicalText(IReadOnlyList<ComponentResult> components)
    {
        var sb = new StringBuilder();
        foreach (var c in components)
        {
            var moved = c.Values.Where(kv => !kv.Value.Equals(c.Bases.GetValueOrDefault(kv.Key, double.NaN)))
                                .OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList();
            var colourMoved = c.Colour is { } col && col.Moved;
            if (!c.Instantiated && moved.Count == 0 && !colourMoved && c.Drawn == c.BaseDrawn) continue;
            // A brought-in instance's name is already "<design>@<host>"; the "+" marks it as brought in.
            sb.Append(c.Instantiated ? "+" : "").Append(c.Name);
            sb.Append(c.Drawn ? "" : "!off");
            foreach (var (k, v) in moved) sb.Append(';').Append(k).Append('=').Append(Fold.N(v));
            if (colourMoved)
            {
                var cc = c.Colour!;
                sb.Append(";colour=").Append(cc.Hex ?? string.Create(CultureInfo.InvariantCulture,
                    $"{Fold.N(cc.R)},{Fold.N(cc.G)},{Fold.N(cc.B)}"));
            }
            sb.Append('|');
        }
        return sb.ToString();
    }

    public static ulong Hash(string canonicalText) => Seed.Fnv1a64(canonicalText);

    /// <summary>"|mods=&lt;16 hex digits&gt;" for a key, or "" at identity (FOLD_IN 3.3 item 4).</summary>
    public static string Segment(Resolution r) =>
        r.Identity ? "" : "|mods=" + r.Hash.ToString("x16", CultureInfo.InvariantCulture);
}
