namespace Game1.Godot;

// Engine-free (PEOPLE_AND_GEAR_BUILD_SPEC 5.5, 5.12.9; tasks W1c, F2f): no `using Godot`, no GD.* call, no clock, no RNG.
// Linked into both visual test projects by the scripts/people/*.cs wildcard, so T27 tests it with injected values and
// fixture roots.

/// <summary>
/// The people disk cache's config key (spec 5.5 "The key", 5.12.9): <c>peopleConfigHash</c>, the fourth field of every
/// <c>user://people_cache/&lt;recipeHash&gt;_&lt;kitVersion&gt;_&lt;MesherVersion&gt;_&lt;peopleConfigHash&gt;.bin</c> name.
///
/// WHY a key of its own beside the recipe hash. A piece's recipe hash covers the piece's own geometry and colours,
/// but a cached file also holds what that hash cannot see: the mesh the MESHER made of it (every mesher and
/// shading block of creature-bodies.json, plus the compiled code, which the body cache's configHash already covers),
/// the masks (whose rule is LookAssembler's MaskVersion), the kit the piece was expanded from (an edit to a form's
/// grammar that left one recipe's numbers alone would still be a different kit), the held models and the palette.
/// Any one of those changing must miss the cache, or a stale mesh is served as if it were current - the failure the
/// body cache's "trust nothing it has not re-checked" rule exists for (fact 55).
///
/// REVISION 4 (spec 5.12.9, task F2f): THE REGISTRY. Revision 4's gear arrives as many files - the shared detail library
/// and its two namespaced extensions, the layer grammar, one outfit file per slot, one fit file per people, one part file
/// per held chassis - and the set GROWS AS DATA: a sixth chassis or a new people's fit file is a file, never a code edit
/// (D132, D180; review-2 note N12). So the key is no longer "three files": it is an ORDERED REGISTRY of every gear config
/// file the people are built from (<see cref="Registry"/>), each row an exact name or a glob family, each family expanded
/// in name order, plus the detail atlas's hash. A file the registry names cannot change, appear or disappear without
/// moving the key, and a file it does not name (an enemy file, a backup, weapon-fx.json, which reaches no people mesh)
/// cannot move it.
///
/// WHY a pure function of injected inputs. In the game <c>bodyConfigHash</c> is <c>BodyLibrary.ConfigHash(cfg)</c>, which
/// lives in an engine-bound file no test can link (fact 73), and the atlas hash is <c>DetailAtlas.Hash</c> of the atlas
/// the game builds; taking both as numbers lets T27 prove that every input reaches the key without an engine, and
/// PEOPLE_CACHE_SELFTEST proves the game's real mesher-config edit moves it.
///
/// THE ALGORITHM: FNV-1a 64 over the BYTES of the inputs, in this order: the body-config hash (8 bytes, least significant
/// first); kitVersion and MaskVersion (4 bytes each, least significant first); the number of registry entries (4 bytes);
/// each entry as its file NAME (its UTF-8 bytes behind a 4-byte length) and then its canonical BYTES (behind a 4-byte
/// length; a missing file is length 0, spec 5.12.9); then the atlas hash (8 bytes). Every variable-length field is
/// preceded by its length, so the stream parses one way only: without that, moving one byte from the end of one file to
/// the start of the next would hash the same stream, and two different config sets would share one key (W1c's rule).
/// THE NAME IS HASHED (F2f's one addition to the spec's "length + bytes"): a glob family's member is identified by its
/// name (a fit file's race, a part file's chassis, an outfit file's slot), so renaming gear-fit-nerrus.json to
/// gear-fit-arval.json with the same bytes changes what is built and must move the key; with bytes alone it would not.
///
/// ROW W1 (the conformal layers): NOTHING IS ADDED TO THIS STREAM, by design. A conformal piece mesh shares its formed
/// piece's recipe (the solid stays the logical layer), so it can never be filed under that recipe hash: its entry is filed
/// under its own key (LayeredPieceInfo.ConformalKey, made from PieceBuilder.ConformalKey at every level: the base level's
/// recipe hash, the layer's hash and LookAssembler.ConformalVersion). The emitter's version therefore already reaches every
/// conformal file name, the gear files it reads already reach this key through the registry, and the composed key of a
/// legacy look (every look of the game while GearPath is Legacy) stays byte for byte what it was, so no legacy cache file
/// is invalidated by W1.
/// </summary>
public static class PeopleCacheKey
{
    private const ulong Offset = 14695981039346656037UL;
    private const ulong Prime = 1099511628211UL;

    /// <summary>
    /// THE REGISTRY, in order (spec 5.12.9): the gear config files of the people, each an exact file name or a glob family
    /// (one <c>*</c>), all under <c>Definitions.JSON/</c>. Exact rows always enter (a missing file as length 0, so a row
    /// that comes or goes moves the key); a family enters each member, sorted by name (ordinal), and none when it has no
    /// member yet. weapon-fx.json is not here: it styles strikes and trails, never a people mesh.
    ///
    /// THE MODIFIER STACK'S FILES (FOLD_IN 3.3 item 5, task VS2m): visual-designs.json (the shared design families, the
    /// purposes, hosts and surface parameters) and the visual-modifiers*.json family (the rows), the very files
    /// <c>ModifierCatalog.Load</c> reads into the session's <c>LookContext.Mods</c> - so the two lists cannot drift, the
    /// names are the catalog's own constants. Every look the people build is resolved against that catalog once the
    /// adapters wire (VS3a, VS3h), and a shared family's base moves every look that wears it without touching any gear
    /// file, so without these rows an edited base would serve the old meshes from disk. They go LAST, after the gear
    /// files, so the order of every row before them (and the documented stream) is unchanged.
    /// </summary>
    public static readonly IReadOnlyList<string> Registry =
    [
        "humanoid-kit.json", "weapon-models.json", "material-palette.json", "gear-looks.json", "gear-details*.json",
        "gear-layers.json", "gear-outfits-*.json", "gear-fit-*.json", "weapon-parts-*.json",
        Game1.Core.Looks.Modifiers.ModifierCatalog.DesignsFile, Game1.Core.Looks.Modifiers.ModifierCatalog.ModifiersGlob,
    ];

    /// <summary>One registry entry: a file name (no directory) and its canonical bytes (CRLF folded to LF, as
    /// <see cref="PeopleConfigs.CanonicalBytes"/> reads them; empty when the file is missing or unreadable).</summary>
    public readonly record struct ConfigFile(string Name, byte[] Bytes);

    /// <summary>
    /// The registry's entries under <paramref name="root"/> (a content root: its <c>Definitions.JSON/</c> is read), in
    /// registry order. Never throws: an unreadable directory gives every exact row as missing and every family empty, and
    /// the key of that is a key of its own (never one shared with whatever was read last). With no root, the same.
    /// </summary>
    public static IReadOnlyList<ConfigFile> Gather(string? root)
    {
        var present = new List<string>();
        if (root is not null)
        {
            try
            {
                var dir = Path.Combine(root, "Definitions.JSON");
                if (Directory.Exists(dir))
                    foreach (var f in Directory.EnumerateFiles(dir)) present.Add(Path.GetFileName(f));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                present.Clear();
            }
        }
        var entries = new List<ConfigFile>();
        foreach (var row in Registry)
        {
            if (!row.Contains('*'))
            {
                entries.Add(new ConfigFile(row, PeopleConfigs.CanonicalBytes(root, row)));
                continue;
            }
            foreach (var name in present.Where(n => Matches(row, n)).OrderBy(n => n, StringComparer.Ordinal))
                entries.Add(new ConfigFile(name, PeopleConfigs.CanonicalBytes(root, name)));
        }
        return entries;
    }

    /// <summary>
    /// Whether file <paramref name="name"/> belongs to registry row <paramref name="pattern"/>: equal to an exact row, or,
    /// for a family, starting with the text before its one <c>*</c> and ending with the text after it (ordinal, so the
    /// match is the same on every file system). A family never matches an exact row's own file: no row's prefix and
    /// suffix cover another row's name (checked by T27 over the registry itself).
    /// </summary>
    public static bool Matches(string pattern, string name)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(name);
        var star = pattern.IndexOf('*');
        if (star < 0) return string.Equals(pattern, name, StringComparison.Ordinal);
        var prefix = pattern[..star];
        var suffix = pattern[(star + 1)..];
        return name.Length >= prefix.Length + suffix.Length
               && name.StartsWith(prefix, StringComparison.Ordinal)
               && name.EndsWith(suffix, StringComparison.Ordinal);
    }

    /// <summary>The key (spec 5.5, 5.12.9). Pure: the same inputs give the same key in every process and on every machine.
    /// <paramref name="files"/> is hashed in the order given (<see cref="Gather"/> gives the registry's), so a shuffled
    /// list is a different key.</summary>
    public static ulong Compose(ulong bodyConfigHash, int kitVersion, int maskVersion, IReadOnlyList<ConfigFile> files,
                                ulong atlasHash)
    {
        ArgumentNullException.ThrowIfNull(files);
        var h = Offset;
        void Byte(byte b) { h ^= b; h *= Prime; }
        void Int(int v) { for (var i = 0; i < 4; i++) Byte((byte)(v >> (8 * i))); }
        void Long(ulong v) { for (var i = 0; i < 8; i++) Byte((byte)(v >> (8 * i))); }
        void Bytes(byte[] a) { Int(a.Length); foreach (var b in a) Byte(b); }
        Long(bodyConfigHash);
        Int(kitVersion);
        Int(maskVersion);
        Int(files.Count);
        foreach (var f in files)
        {
            ArgumentNullException.ThrowIfNull(f.Name);
            Bytes(System.Text.Encoding.UTF8.GetBytes(f.Name));
            Bytes(f.Bytes ?? Array.Empty<byte>());
        }
        Long(atlasHash);
        return h;
    }

    /// <summary>
    /// The key of the three files W1c keyed (the kit, the weapon models and the palette) under their registry names, with
    /// no other file and an atlas hash of 0: the same algorithm, never a second one. For a check that is about those three
    /// files' bytes alone (PeopleConfigsTests' CRLF case); the game composes the whole registry
    /// (<see cref="Gather"/>).
    /// </summary>
    public static ulong Compose(ulong bodyConfigHash, int kitVersion, int maskVersion,
                                ReadOnlySpan<byte> kitBytes, ReadOnlySpan<byte> weaponBytes, ReadOnlySpan<byte> paletteBytes)
        => Compose(bodyConfigHash, kitVersion, maskVersion,
                   [new ConfigFile(Registry[0], kitBytes.ToArray()), new ConfigFile(Registry[1], weaponBytes.ToArray()),
                    new ConfigFile(Registry[2], paletteBytes.ToArray())],
                   atlasHash: 0);
}
