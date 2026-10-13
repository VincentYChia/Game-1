namespace Game1.Godot;

// PeopleLab's `details` set (people spec 12.1; created empty by F1b, spec 14.1.2.5). F2e owns this file in step F2: the
// synthetic channel mesh (every atlas layer on a cylinder at 4, 8, 14 and 20 tiles, and the finish rows per class x tier
// at noon) registers here; JF captures the real sheet. PeopleLab.cs lists `details` as pending until then.
public partial class PeopleLab
{
    /// <summary>The Foundation's detail sets (none yet). Called by BuildSets.</summary>
    partial void RegisterDetailsSets(LabSets sets)
    {
    }
}
