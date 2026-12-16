using Game1.Core.Content;
using Game1.Core.Looks;

namespace Game1.Godot;

// Engine-free (PEOPLE_AND_GEAR_BUILD_SPEC 3.0, D54, D61, task W2b): no `using Godot`, no GD.* call, no clock, no RNG.
// Linked into both visual test projects by the scripts/people/*.cs wildcard, so PeopleConfigsTests loads a fixture root
// through exactly the code the game runs.

/// <summary>
/// The six people configs (and, from revision 4, the shared detail library) loaded from one content root, once (spec 3.0 "One holder, loaded once"): the four small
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

    /// <summary>
    /// The shared detail library (gear-details.json with its two namespaced extensions; spec 3.7.10, 3.8.19.1; review
    /// 2, RV4R2-10; F2a), or null when gear-details.json is missing or refused. It never decides
    /// <see cref="Available"/>: until AR8 and WE9 the legacy kit draws every person and reads no detail row, and after
    /// them a missing library means layered and held gear build without details, never capsule mode (spec 3.8.19.1's
    /// row). The game's context carries it through LookContext.WithPaths (F2f), beside <see cref="Layers"/>.
    /// </summary>
    public required GearDetailsConfig? Details { get; init; }

    /// <summary>
    /// The layered armor's config (gear-layers.json, the four outfit files and the fit files; spec 3.8.19) through the
    /// Foundation seam <see cref="IGearLayers"/> (a <see cref="GearLayersCatalog"/>), or null when gear-layers.json is
    /// missing or refused. Declared here by JF (the step that closes F2; review of F2f, major 1) and filled by AR1a's
    /// load in <see cref="PeopleConfigs.Load"/>: the game's context (PeopleLibrary) and the headless probe pass it
    /// through LookContext.WithPaths, and both call sites are Foundation files frozen in the tracks (spec 14.1.2.4). Not
    /// required: a set built by hand carries null, which reads as "no layered files", exactly as a fixture root without
    /// them does. It never decides <see cref="Available"/> (spec 3.8.19.1: no gear file does until AR8), and with
    /// LookContext.GearPath = Legacy (the default) no look reads it, so loading it moves no legacy byte.
    /// </summary>
    public IGearLayers? Layers { get; init; }

    /// <summary>Both strict files loaded (D54): the people can be built. False forces capsule mode (D61).</summary>
    public bool Available => Kit is not null && Weapons is not null;

    /// <summary>One line per file that is missing or would not load, in the fixed file order of
    /// <see cref="PeopleConfigs.Load"/>. Empty on the shipped tree.</summary>
    public required IReadOnlyList<string> Warnings { get; init; }

    /// <summary>Every loader's notices (unknown keys, invalid entries), each prefixed with its file name, in the same
    /// order. Zero on the shipped files (W0c, W0d).</summary>
    public required IReadOnlyList<string> Notices { get; init; }

    /// <summary>
    /// The revision-4 gear files' warnings, one line each: a missing or refused gear-details.json or extension, and
    /// (AR1a) a missing or refused gear-layers.json, outfit file or fit file. Kept apart from <see cref="Warnings"/>,
    /// which is the six files' availability story (D54, D61): no gear file decides whether people can be built until
    /// AR8 (spec 3.8.19.1), so a fixture root holding only the six files stays a six-file story. Printed once with the
    /// others; empty on the shipped tree. Their error lines are in <see cref="Notices"/> like every loader's.
    /// </summary>
    public required IReadOnlyList<string> GearWarnings { get; init; }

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

        // The detail library last (RV4R2-10): its own warnings list (see PeopleConfigSet.GearWarnings), its notices in
        // the one list. The surface families are the engine's own (SurfaceChart.SubClasses, RF's fix 1): this holder is
        // the one place that sees both Core's loader and the channel layout, so the library is linted against exactly
        // the families the shader packs, with no second copy of the list anywhere.
        var gearWarnings = new List<string>();
        var (details, dw, dn) = GearDetailsConfig.Load(root, SurfaceChart.SubClasses);
        if (dw is not null) gearWarnings.AddRange(dw.Split('\n'));
        foreach (var n in dn) notices.Add($"[looks] gear-details: {n}");

        // The layered armor last (AR1a; review 2, RV4R2-10): gear-layers.json, every gear-outfits-*.json and every
        // gear-fit-*.json, checked by the catalog against the kit (a fit's race), the library just loaded (trim's delta,
        // every idiom and module the layer files name) and gear-looks.json (an outfit's weight). Its warnings join the
        // gear warnings, one line per file (the loader joins several with a newline); its notices and the catalog's
        // lints join the one list. It never decides Available: until AR8 a missing layer table only means every armor
        // slot keeps the revision-3 kit (spec 3.8.19.1).
        IGearLayers? layers = null;
        var (layerCfg, lw, ln) = GearLayersConfig.Load(root);
        if (lw is not null) gearWarnings.AddRange(lw.Split('\n'));
        foreach (var n in ln) notices.Add($"[looks] gear-layers: {n}");
        if (layerCfg is not null)
        {
            var (catalog, cn) = GearLayersCatalog.Create(layerCfg, kit, details, gear);
            foreach (var n in cn) notices.Add($"[looks] gear-layers: {n}");
            layers = catalog;
        }

        return new PeopleConfigSet
        {
            Root = root, Gear = gear, Npc = npc, Palette = palette, Viewmodel = viewmodel, Kit = kit, Weapons = weapons,
            Details = details, Layers = layers, GearWarnings = gearWarnings,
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
        foreach (var w in set.Warnings.Concat(set.GearWarnings)) Console.Error.WriteLine(w);
        foreach (var n in set.Notices.Distinct(StringComparer.Ordinal)) Console.Error.WriteLine(n);
        return set;
    }
}
