namespace Game1.Godot;

// PeopleLab's held sets (people spec 12.1; created empty by F1b, spec 14.1.2.5). The weapons track owns this file:
// `slice-held` (WE2h) and the full `weapons` set (WE7) register here through RegisterWeaponsSets, and its examination
// rows (spec 12.1, D160) through LabSets.ExamineSource, each held row naming its item spawner so the examine driver
// captures it alone at fp42. PeopleLab.cs lists `weapons` and `slice-held` as pending until then, and a real registration
// supersedes the pending name; a name the armor partial already registered is refused before anything is drawn.
public partial class PeopleLab
{
    /// <summary>The weapons track's sets (none yet). Called by BuildSets.</summary>
    partial void RegisterWeaponsSets(LabSets sets)
    {
    }
}
