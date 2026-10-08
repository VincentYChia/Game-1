using Game1.Core.Content;
using Game1.Core.Looks;

namespace Game1.Godot;

// Engine-free (PEOPLE_AND_GEAR_BUILD_SPEC 3.0, D54, D61, task W2b): no `using Godot`, no GD.* call, no clock, no RNG.
// Linked into both visual test projects by the scripts/people/*.cs wildcard, so PeopleConfigsTests loads a fixture root
// through exactly the code the game runs.

/// <summary>
/// The six people configs loaded from one content root, once (spec 3.0 "One holder, loaded once"): the four small
/// files with built-in defaults (gear-looks, npc-looks, material-palette, viewmodel; WIS D26) and the two strict
/// geometry files with none (humanoid-kit, weapon-models; CBS D20). <see cref="Available"/> is false exactly when a
/// strict file failed: then <see cref="Kit"/> or <see cref="Weapons"/> is null, the people cannot be built, and
/// PeopleMode runs capsule mode (D61).
///
/// The canonical bytes of the kit, the weapon models and the palette are kept beside the parsed configs because the
/// people disk cache keys its files by them (spec 5.5 "The key", PeopleCacheKey): a cached piece is valid only for the
/// files it was expanded and baked from. Canonical means line endings folded to LF, so a CRLF checkout (git's autocrlf)
/// and an LF one share a key: the key is about what the file says, never how git wrote it.
/// </summary>
public sealed class PeopleConfigSet
{
    public required string? Root { get; init; }
    public required GearLooksConfig Gear { get; init; }
    public required NpcLooksConfig Npc { get; init; }
    public required MaterialPaletteConfig Palette { get; init; }
    public required ViewmodelConfig Viewmodel { get; init; }
    /// <summary>Null when humanoid-kit.json failed to load (then <see cref="Available"/> is false).</summary>
    public required KitCatalog? Kit { get; init; }
    /// <summary>Null when weapon-models.json failed to load (then <see cref="Available"/> is false).</summary>
    public required WeaponModelsCatalog? Weapons { get; init; }

    /// <summary>Both strict files loaded (D54): the people can be built. False forces capsule mode (D61).</summary>
    public bool Available => Kit is not null && Weapons is not null;

    /// <summary>One line per file that is missing or would not load, in the fixed file order of
    /// <see cref="PeopleConfigs.Load"/>. Empty on the shipped tree.</summary>
    public required IReadOnlyList<string> Warnings { get; init; }

    /// <summary>Every loader's notices (unknown keys, invalid entries), each prefixed with its file name, in the same
    /// order. Zero on the shipped files (W0c, W0d).</summary>
    public required IReadOnlyList<string> Notices { get; init; }

    /// <summary>The canonical bytes of humanoid-kit.json, weapon-models.json and material-palette.json (empty for a file
    /// that could not be read): the last three inputs of PeopleCacheKey.Compose.</summary>
    public required byte[] KitBytes { get; init; }
    public required byte[] WeaponBytes { get; init; }
    public required byte[] PaletteBytes { get; init; }
}

/// <summary>
/// THE ONE HOLDER of the people configs (spec 3.0, D61; task W2b). Every consumer, in the game and in PeopleLab, reads the
/// six files through <see cref="Current"/>, so a session can never mix two versions of one file, and the strict files'
/// verdict, <see cref="Available"/>, is the one PeopleMode turns into the effective mode.
///
/// LAZY, ON FIRST ACCESS. A capsule run (today's game) never reads a people file nor prints a word about one: PeopleMode
/// asks for <see cref="Available"/> only when PEOPLE_MODE asked for mesh (W0a), and nothing else touches this class in
/// capsule mode. ONCE: the first access loads, every later one returns the same instance, and the warnings and notices
/// are printed that one time (D54's "one warning").
///
/// WHY Console.Error and not GD.PushWarning: this file is engine-free (it is linked into the tests), and Game1.Core's
/// loaders that run at boot report the same way (NpcDatabase, UpdateLoader); a Godot console run shows stderr beside the
/// engine's own warnings.
/// </summary>
public static class PeopleConfigs
{
    private static readonly Lazy<PeopleConfigSet> Shared = new(LoadShared, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>The six configs of this process, loaded on first access from ContentPaths.TryGetContentRoot()
    /// (GAME1_CONTENT_ROOT first, fact 80).</summary>
    public static PeopleConfigSet Current => Shared.Value;

    /// <summary>Both strict files of <see cref="Current"/> loaded (D54, D61). PeopleMode's availability probe.</summary>
    public static bool Available => Current.Available;

    /// <summary>The load warnings of <see cref="Current"/> (spec 3.0).</summary>
    public static IReadOnlyList<string> Warnings => Current.Warnings;

    /// <summary>
    /// Loads the six files from <paramref name="root"/> (its Definitions.JSON folder), never throwing (spec 3.0: every
    /// loader returns its warning instead). Tests call it with a fixture root; the shared holder calls it with the
    /// content root. Prints nothing: printing is the shared holder's, once per process.
    /// </summary>
    public static PeopleConfigSet Load(string? root)
    {
        var warnings = new List<string>();
        var notices = new List<string>();
        void Take(string file, string? warning, IReadOnlyList<string> found)
        {
            if (warning is not null) warnings.Add(warning);
            foreach (var n in found) notices.Add($"[looks] {file}: {n}");
        }

        // The fixed file order: the four small files, then the two strict ones. Warnings and notices come out in it,
        // so two processes print the same lines in the same order.
        var (gear, gw, gn) = GearLooksConfig.Load(root);
        Take(GearLooksConfig.FileName, gw, gn);
        var (npc, nw, nn) = NpcLooksConfig.Load(root);
        Take(NpcLooksConfig.FileName, nw, nn);
        var (palette, pw, pn) = MaterialPaletteConfig.Load(root);
        Take(MaterialPaletteConfig.FileName, pw, pn);
        var (viewmodel, vw, vn) = ViewmodelConfig.Load(root);
        Take(ViewmodelConfig.FileName, vw, vn);
        var (kit, kw, kn) = KitCatalog.Load(root);
        Take(KitCatalog.FileName, kw, kn);
        var (weapons, ww, wn) = WeaponModelsCatalog.Load(root);
        Take(WeaponModelsCatalog.FileName, ww, wn);

        return new PeopleConfigSet
        {
            Root = root, Gear = gear, Npc = npc, Palette = palette, Viewmodel = viewmodel, Kit = kit, Weapons = weapons,
            Warnings = warnings, Notices = notices,
            KitBytes = CanonicalBytes(root, KitCatalog.FileName),
            WeaponBytes = CanonicalBytes(root, WeaponModelsCatalog.FileName),
            PaletteBytes = CanonicalBytes(root, MaterialPaletteConfig.FileName),
        };
    }

    /// <summary>
    /// A file's bytes with every CRLF folded to LF (see <see cref="PeopleConfigSet"/> for why), or no bytes when the file
    /// cannot be read. An unreadable strict file has already made the set unavailable, so its empty bytes key nothing;
    /// an unreadable palette runs its built-in defaults, and the empty bytes give those meshes a key of their own rather
    /// than one shared with whatever file was read last.
    /// </summary>
    public static byte[] CanonicalBytes(string? root, string fileName)
    {
        if (root is null) return Array.Empty<byte>();
        byte[] raw;
        try
        {
            raw = File.ReadAllBytes(Path.Combine(root, "Definitions.JSON", fileName));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return Array.Empty<byte>();
        }
        var outBytes = new List<byte>(raw.Length);
        for (var i = 0; i < raw.Length; i++)
        {
            if (raw[i] == (byte)'\r' && i + 1 < raw.Length && raw[i + 1] == (byte)'\n') continue;
            outBytes.Add(raw[i]);
        }
        return outBytes.ToArray();
    }

    private static PeopleConfigSet LoadShared()
    {
        var set = Load(ContentPaths.TryGetContentRoot());
        // Once per process (D54): every warning, then every distinct notice. A strict file's warning already says the
        // consequence ("people are drawn as capsules"), so no second line repeats it.
        foreach (var w in set.Warnings) Console.Error.WriteLine(w);
        foreach (var n in set.Notices.Distinct(StringComparer.Ordinal)) Console.Error.WriteLine(n);
        return set;
    }
}
