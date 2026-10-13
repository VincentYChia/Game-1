namespace Game1.Visual.Headless;

// The Foundation's detail half of the headless probe's people mode (people spec 14.1.2.5, D180; created empty by F1b).
// F2f owns this file in step F2: the `--legacy-bytes` hash mode (the pre-revision-4 arrays) and the atlas and detail hash
// lines are registered here, so the dispatch in Program.cs never changes for them.
public static partial class Program
{
    /// <summary>The Foundation's detail sub-modes and flags (none yet: F2f adds <c>--legacy-bytes</c>). Called by
    /// <see cref="BuildPeopleModes"/>.</summary>
    static partial void RegisterPeopleModesDetails(PeopleModes modes)
    {
    }
}
