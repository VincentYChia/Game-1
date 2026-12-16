namespace Game1.Core.Looks;

// THE HELD SENTENCE (people spec 3.9.5, 4.9.3; D150). WE0 scaffolded it; WE1 wrote it and typed its fixtures
// (fixtures/held/*.sentence, T97: the sentence printed in spec 3.9.5 equals HeldGrammar.Sentence of steel_longsword).
//
// WHY A SENTENCE. A composed item is data all the way down, so the only honest way to review one (an examination sheet,
// a CP1 page, a designer reading why blood_reaver signs "droplet": its bleed status row outranks physical) is to print
// what the grammar decided, slot by slot, with the rung, the kind, the anchors the modules bound and the shared numbers
// they read. The effect maker prints its rig the same way (AttackRig's sentence). The sentence is a pure function of the HeldSpec, so it is also a cheap, readable
// golden: a sentence that moves is a composition that moved.

public static partial class HeldGrammar
{
    /// <summary>
    /// The sentence (spec 3.9.5, D150): one line naming the item (class/form, tier, material, grip span, traits, sign,
    /// style and the structure key's short hash), then one line per placed slot (its kind and rung, the AT / ALONG / OVER
    /// binds of <see cref="GearGrammar.BindWords"/> with their anchors, and the shared numbers read), then the finish row.
    /// A trait that lost its slot prints <see cref="LostTraitLine"/>. The slots print INNER TO OUTER by their layer
    /// (<see cref="Layers"/>; RW fix 20), so a reader sees the held "mail under plate" in order: core, fittings,
    /// bindings, surface. A trait whose slot the item's chassis lacks (composite_longbow's <c>precision</c>, whose row sets
    /// the ARROW's head) stays in the key and draws nothing on the item, and prints <c>trait &lt;tag&gt; has no slot
    /// &lt;slot&gt;</c> (RW fix 27), never silently.
    /// </summary>
    ///
    /// THE FORMAT (WE1; ASCII, because it is printed to consoles and dumped into files the sheets read):
    /// <code>
    /// sword_1h/longsword T2 steel two [] sign=crescent style=1 struct=0x........
    ///   core     blank.taper r2 ON face.root seat 0.004: L=0.778 (0.72x1.06x1.02) W=0.093 T=0.010 sec=2.0 distal=0.65 crease=none
    ///              + roll(roped) ALONG edge.cartouche ...
    ///   ...
    ///   ornament border: engrave(border, line, ink.mid) ALONG edge.blade.* inset 0.004
    ///   sign crescent: stamp(ring) OVER face.flat.* on blank s 0.02-0.08 R 0.016
    ///   finish metal r2: rough 0.47 spec 0.48 metal 0.90
    /// </code>
    /// One line per placed slot (its layer, slot.kind, rung, how it is mounted and the numbers it read), the module calls
    /// the slot owns indented under it with a '+', then the ornament, the sign and the finish, then the trait lines.
    /// </summary>
    public static string Sentence(HeldSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var k = spec.Key;
        var sb = new System.Text.StringBuilder();
        sb.Append(System.Globalization.CultureInfo.InvariantCulture,
            $"{k.Family}/{k.Form} T{k.Tier} {k.Material} {k.GripSpan} [{k.Traits}] sign={(k.Sign.Length == 0 ? "none" : k.Sign)} style={k.Style} struct=0x{StructHash(spec):x8}");
        if (k.Muted) sb.Append(" muted");
        sb.Append('\n');
        foreach (var s in spec.Slots)
        {
            switch (s.Slot)
            {
                case "ornament":
                    foreach (var f in s.Facts) sb.Append("  ornament ").Append(f).Append('\n');
                    break;
                case "sign":
                    foreach (var f in s.Facts) sb.Append("  sign ").Append(s.Kind).Append(": ").Append(f).Append('\n');
                    break;
                case "finish":
                    sb.Append(System.Globalization.CultureInfo.InvariantCulture, $"  finish {s.Kind} r{s.Rung}: ").Append(string.Join(' ', s.Facts)).Append('\n');
                    break;
                case "":
                    foreach (var m in s.Modules) sb.Append("  details: ").Append(m).Append('\n');
                    break;
                default:
                    sb.Append("  ").Append(s.Layer.PadRight(8)).Append(' ').Append(s.Slot).Append('.').Append(s.Kind)
                      .Append(System.Globalization.CultureInfo.InvariantCulture, $" r{s.Rung} ").Append(s.Mount);
                    if (s.Facts.Count > 0) sb.Append(": ").Append(string.Join(' ', s.Facts));
                    sb.Append('\n');
                    foreach (var m in s.Modules) sb.Append("             + ").Append(m).Append('\n');
                    break;
            }
        }
        foreach (var t in spec.TraitLines) sb.Append("  ").Append(t).Append('\n');
        return sb.ToString();
    }

    /// <summary>The line a trait prints when another trait (or the signature) claimed its slot first (spec 4.9.3):
    /// <c>trait &lt;tag&gt; lost &lt;slot&gt; to &lt;tag&gt;</c>. Losing is legal and silent in the mesh (one slot, one
    /// kind); the sentence is where a designer sees it.</summary>
    public static string LostTraitLine(string tag, string slot, string winner) => $"trait {tag} lost {slot} to {winner}";
}
