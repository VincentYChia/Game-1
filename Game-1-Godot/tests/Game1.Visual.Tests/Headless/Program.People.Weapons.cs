namespace Game1.Visual.Headless;

// The held half of the headless probe's people mode (people spec 14.1.2.5, D180; created empty by F1b). The weapons
// track owns this file: WE2h registers `held-dump` (with `compose us=`, D150) and the strangler's `--held composed`
// (D157) here, and the held [peoplehash] lines arrive with the held cut-over (WE9). Program.cs, the dispatch, never
// changes for them; a name the armor partial already registered is refused when the registry is built.
public static partial class Program
{
    /// <summary>The weapons track's sub-modes and flags (none yet). Called by <see cref="BuildPeopleModes"/>.</summary>
    static partial void RegisterPeopleModesWeapons(PeopleModes modes)
    {
    }
}
