namespace Game1.Godot;

// Engine-free (PEOPLE_AND_GEAR_BUILD_SPEC 5.13.1): the armor track's half of the detail builder. Created EMPTY by F1c
// (spec 14.1.2.4: "F1c the empty DetailBuilder.Armor.cs") so the armor track owns a file of its own from the first day
// and never edits the Foundation's DetailBuilder.cs (D154, D156). AR2a fills it with the generic emitters of the five
// armor kinds - a.lace, a.quilt, a.mail, a.fringe, a.segment, whose variants are rows of gear-details.armor.json (D172)
// - and the lames' children; a defect found later is fixed by a track fix slot ARfix<n> (spec 14.1.2.8).

public static partial class DetailBuilder
{
    /// <summary>Registers the armor kinds' emitters (AR2a). Empty until then: no armor kind has an emitter, so a call
    /// naming one is the marked module plus one notice (D21), never a silent skip.</summary>
    static partial void RegisterArmorEmitters(EmitterTable table)
    {
    }
}
