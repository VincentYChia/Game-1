using System.Globalization;

namespace Game1.Core.Looks;

// WHY ITS OWN FILE (people spec 14.1.2.4, D156, D180; moved by F1b): the held record belongs to the weapons track (WE0
// adds the grammar fields of spec 4.9.2, WE9 cuts over), while LookRecipe.cs belongs to the armor track. A file has one
// owner per step, and the sandbox merge refuses a change outside its task's globs, so a record both tracks would have
// edited in one file is split by owner before either track starts. Its constructor and key are byte-for-byte what
// LookRecipe.cs held, and KeyText (review-2 note N3) writes the held entry's text FullText used to format inline, so every
// look key and canonical text stays equal.

/// <summary>
/// One held item (people spec 4.1). Hand "main" | "off" | "holster". Family: a weapon class word, "buckler" |
/// "kite" | "tower", a tool family, a prop id ("prop.pitchfork") or "placeholder". Focus: the staff focus shape
/// word, "miss" (the marked focus) or "". Grip: "one" | "hilt:&lt;x&gt;" | "spaced:&lt;x&gt;" | "bow". AttachLeft:
/// true for the bow (D12), every off-hand item and a shield in the main hand (D50). PoseClass: the pose family
/// the viewmodel and the body use (the class word; "unarmed" for a main-hand shield and the placeholder;
/// "toolSwing" for a swung main-hand tool; "tool" for a gathering tool; "offhand" for an off-hand shield; "prop"
/// for a villager's held prop).
/// </summary>
public sealed record HeldLook(string Hand, string Family, int Step, int Variant, string Material,
                              string Focus, string Grip, bool AttachLeft, string PoseClass)
{
    /// <summary>The held item's own mesh key (spec 4.1): what is baked into its model, so two hands holding the
    /// same model share one cached mesh whatever hand, grip or pose they use.</summary>
    public ulong MeshKey(int kitVersion, bool muted)
        => LookHash.Fnv1a64($"held|kit={kitVersion}|{Family}|{Step}|{Variant}|{Material}|{Focus}|muted={(muted ? 1 : 0)}");

    /// <summary>This held entry's text in <see cref="LookRecipe.FullText"/> (spec 4.1's grammar), and its ONE writer
    /// (review-2 note N3; F1b): FullText joins these, so the weapons track adds its grammar tokens here (WE0, only when
    /// Grammar &gt; 0) and never edits LookRecipe.cs, which the armor track owns. Today's text exactly, invariant culture:
    /// every look hash is unchanged.</summary>
    public string KeyText()
        => string.Create(CultureInfo.InvariantCulture,
               $"{Hand}:{Family}:{Step}:{Variant}:{Material}:{Focus}:{Grip}:{(AttachLeft ? 1 : 0)}:{PoseClass}");
}
