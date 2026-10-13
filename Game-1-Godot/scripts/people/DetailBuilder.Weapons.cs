namespace Game1.Godot;

// Engine-free (PEOPLE_AND_GEAR_BUILD_SPEC 5.14.1): the weapons track's half of the detail builder. Created EMPTY by F1c
// (spec 14.1.2.4: "F1c the empty DetailBuilder.Weapons.cs") so the weapons track owns a file of its own from the first
// day and never edits the Foundation's DetailBuilder.cs (D154, D156). WE2a fills it with the generic emitters of the five
// held kinds - w.wrap, w.fuller, w.bevel, w.serration, w.lamination, whose variants are rows of
// gear-details.weapons.json (D172); a defect found later is fixed by a track fix slot WEfix<n> (spec 14.1.2.8).

public static partial class DetailBuilder
{
    /// <summary>Registers the held kinds' emitters (WE2a). Empty until then: no held kind has an emitter, so a call
    /// naming one is the marked module plus one notice (D21), never a silent skip.</summary>
    static partial void RegisterWeaponEmitters(EmitterTable table)
    {
    }
}
