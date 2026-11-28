using System.Text;
using System.Text.Json.Nodes;
using Game1.Core.Looks.Modifiers;
using Game1.Godot;
using Godot;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// THE PEOPLE DISK CACHE'S CONFIG KEY AND ITS EVICTION ORDER (PEOPLE_AND_GEAR_BUILD_SPEC 5.5 "The key", 5.12.9; T27,
/// re-typed by task F2f for revision 4's registry).
///
/// <c>peopleConfigHash = PeopleCacheKey.Compose(bodyConfigHash, kitVersion, MaskVersion, PeopleCacheKey.Gather(root),
/// atlasHash)</c>. A cached piece is valid only while every one of those is unchanged, so a key that ignored any one
/// input would serve a stale mesh or mask. Revision 4's gear arrives as a GROWING SET OF FILES (an outfit file per slot, a
/// fit file per people, a part file per chassis), so the key is an ordered registry of every gear config file, each glob
/// family expanded in name order, plus the detail atlas's hash. These cases build fixture content roots in a temporary
/// directory and prove:
///   * a one-byte edit of EACH registered file moves the key (every exact row and a member of every family);
///   * ADDING a file that matches gear-outfits-*.json, gear-fit-*.json or weapon-parts-*.json moves it, and so does
///     removing one, and renaming one (the name is hashed, F2f's addition);
///   * a file the registry does not name (an enemy file, weapon-fx.json, a backup) does not move it;
///   * a SHUFFLED-ORDER registry gives a different key, and Gather gives the documented order;
///   * a missing exact file enters as length 0 (still an entry, so it appearing moves the key);
///   * the body-config hash, kitVersion, MaskVersion and the atlas hash each move it;
///   * the key is FNV-1a 64 over the documented byte stream, pinned against an independent copy of that stream here;
///   * CRLF and LF checkouts share a key (canonical bytes);
/// and THE EVICTION ORDER (spec 5.12.9; RV4R-30): every stale-config file goes before any current one, current ones by
/// use count (least used first, ties by name), the soft cap stops eviction as soon as the directory fits, the file a write
/// just stored is never its own victim, and the use counter persists in cache.idx across cache objects (processes);
/// and REVISION 4'S ENTRIES (spec 5.12.1, 5.12.9): a one-level file (a LOD-H variant under its own recipe hash) round-trips
/// with its mesher topology and keeps only the masks that fit it, a three-LOD file keeps topology per level, a ragged entry
/// or a topology of the wrong length or cell is never written, and a topology part index below the -1 sentinel is refused
/// on read;
/// and THE MODIFIER STACK'S FILES (FOLD_IN 3.3 item 5, task VS2m): visual-designs.json and the visual-modifiers*.json family
/// are registry rows (the catalog's own file-name constants), so editing ONE SHARED FAMILY'S BASE in the shipped
/// visual-designs.json - a value the catalog really reads - moves the key, and restoring it brings the key back
/// (EditingASharedFamilysBaseMovesThePeopleKey); and PeopleLibrary.Context loads the catalog into the one context
/// (TheLibrarysContextLoadsTheCatalog, a source pin: the library is engine-bound; the engine self-test's mods=loaded word
/// is its run-time half).
///
/// Mutations that turn this file red (each run in F2f, see its records): drop a registry row (EveryRegisteredFileMovesTheKey);
/// sort a family by anything but ordinal name (GatherGivesTheRegistryOrder); hash the bytes without their length or
/// without the name (TheKeyIsFnv1aOverTheDocumentedStream, ARenamedFamilyMemberMovesTheKey); drop the atlas hash
/// (EveryScalarInputMovesTheKey); order current files before stale ones, or by name only
/// (EveryStaleFileGoesBeforeAnyCurrentOne, CurrentFilesGoByUseCountThenName); keep every offered mask in a one-level file
/// (AOneLevelFileRoundTripsWithItsTopologyAndItsOwnMasks); accept any level count (ARaggedEntryOrAWrongTopologyIsNeverWritten);
/// drop the topology's sentinel check (ATopologyIndexBelowTheSentinelIsRefusedOnRead); skip writing a level's topology
/// (AThreeLodFileKeepsTopologyWhereGivenAndNoneElsewhere).
/// </summary>
public class PeopleCacheKeyTests
{
    // A member of every registry row: the four exact files, two members of each family (so "sorted by name" is
    // observable), and two files the registry must ignore.
    private static readonly string[] FixtureFiles =
    [
        "humanoid-kit.json", "weapon-models.json", "material-palette.json", "gear-looks.json",
        "gear-details.json", "gear-details.armor.json", "gear-details.weapons.json", "gear-layers.json",
        "gear-outfits-head.json", "gear-outfits-chest.json", "gear-fit-versyn.json", "gear-fit-arval.json",
        "weapon-parts-bladed.json", "weapon-parts-hafted.json",
        "visual-designs.json", "visual-modifiers.json", "visual-modifiers-elements.json",
    ];

    // A backup of a modifier file is ignored like any other backup: the family's suffix is ".json".
    private static readonly string[] IgnoredFiles = ["weapon-fx.json", "hostiles-1.JSON", "gear-outfits-chest.json.bak",
                                                     "visual-modifiers.json.bak"];

    private const ulong Body = 0x0123456789ABCDEFUL;
    private const ulong Atlas = 0xFEDCBA9876543210UL;

    private sealed class Fixture : IDisposable
    {
        public readonly DirectoryInfo Root = Directory.CreateTempSubdirectory("peoplekey_");
        public string Defs => Path.Combine(Root.FullName, "Definitions.JSON");

        public Fixture(IEnumerable<string>? files = null)
        {
            Directory.CreateDirectory(Defs);
            foreach (var f in files ?? FixtureFiles.Concat(IgnoredFiles)) Write(f, $"{{\"file\": \"{f}\", \"rows\": [1, 2, 3]}}\n");
        }

        public void Write(string name, string text) => File.WriteAllText(Path.Combine(Defs, name), text, new UTF8Encoding(false));
        public string PathOf(string name) => Path.Combine(Defs, name);

        public ulong Key(ulong body = Body, int kit = 1, int mask = 1, ulong atlas = Atlas)
            => PeopleCacheKey.Compose(body, kit, mask, PeopleCacheKey.Gather(Root.FullName), atlas);

        public void Dispose() => Root.Delete(recursive: true);
    }

    private static void FlipOneByte(string path, int at)
    {
        var b = File.ReadAllBytes(path);
        b[at] ^= 0x01;
        File.WriteAllBytes(path, b);
    }

    /// <summary>
    /// JF (the review of F2a, minor 2, carried to F2f's file): the holder the game's context is made from carries the
    /// shared detail library on the shipped tree - PeopleConfigs.Load(root).Details is the loaded library and its gear
    /// warnings are empty (spec 3.8.19.1; review 2, RV4R2-10). Layers is deliberately not asserted: AR1a fills it, and
    /// this file is frozen in the tracks, so a null check here would be a red AR1a could not fix. Before this only a
    /// deleted scratch probe (F2a) and the engine self-test's "details=loaded" showed it, so a refactor that dropped the
    /// load left every game look without INK, finish rows or LOD-H levels and no unit test red.
    /// </summary>
    [Fact]
    public void TheShippedHolderCarriesTheLibrary()
    {
        var set = PeopleConfigs.Load(Env.Root);
        Assert.True(set.Available, string.Join("; ", set.Warnings));
        Assert.NotNull(set.Details);
        Assert.Empty(set.GearWarnings);
        Assert.Equal(2, set.Details!.Levels.HCellDiv);
    }

    [Fact]
    public void GatherGivesTheRegistryOrder()
    {
        using var fx = new Fixture();
        var names = PeopleCacheKey.Gather(fx.Root.FullName).Select(f => f.Name).ToArray();
        // The spec's order (5.12.9), each family sorted by name (ordinal): gear-details.armor sorts before gear-details,
        // because '.a' < '.j'; a missing exact row (gear-layers.json is present here) would still hold its place.
        Assert.Equal(new[]
        {
            "humanoid-kit.json", "weapon-models.json", "material-palette.json", "gear-looks.json",
            "gear-details.armor.json", "gear-details.json", "gear-details.weapons.json",
            "gear-layers.json",
            "gear-outfits-chest.json", "gear-outfits-head.json",
            "gear-fit-arval.json", "gear-fit-versyn.json",
            "weapon-parts-bladed.json", "weapon-parts-hafted.json",
            "visual-designs.json",
            "visual-modifiers-elements.json", "visual-modifiers.json",
        }, names);
        Assert.Equal(new[]
        {
            "humanoid-kit.json", "weapon-models.json", "material-palette.json", "gear-looks.json", "gear-details*.json",
            "gear-layers.json", "gear-outfits-*.json", "gear-fit-*.json", "weapon-parts-*.json",
            "visual-designs.json", "visual-modifiers*.json",
        }, PeopleCacheKey.Registry);
        // The stack's rows are the catalog's own names, so the key and the loader cannot drift apart (VS2m).
        Assert.Contains(ModifierCatalog.DesignsFile, PeopleCacheKey.Registry);
        Assert.Contains(ModifierCatalog.ModifiersGlob, PeopleCacheKey.Registry);
        // No family covers another row's file, and no family member is an exact row's name: each file enters once.
        foreach (var file in FixtureFiles)
            Assert.Single(PeopleCacheKey.Registry, row => PeopleCacheKey.Matches(row, file));
        foreach (var file in IgnoredFiles)
            Assert.DoesNotContain(PeopleCacheKey.Registry, row => PeopleCacheKey.Matches(row, file));
    }

    [Fact]
    public void EveryRegisteredFileMovesTheKey()
    {
        using var fx = new Fixture();
        var basis = fx.Key();
        Assert.Equal(basis, fx.Key());                                           // deterministic
        foreach (var file in FixtureFiles)
        {
            var path = fx.PathOf(file);
            var before = File.ReadAllBytes(path);
            FlipOneByte(path, 3);
            Assert.True(fx.Key() != basis, $"a one-byte edit of {file} must move the key");
            File.WriteAllBytes(path, before);
            Assert.Equal(basis, fx.Key());                                       // restored: the key comes back
        }
    }

    [Fact]
    public void AFileOutsideTheRegistryNeverMovesTheKey()
    {
        using var fx = new Fixture();
        var basis = fx.Key();
        foreach (var file in IgnoredFiles) FlipOneByte(fx.PathOf(file), 3);
        fx.Write("hostiles-2.JSON", "{}");
        fx.Write("gear-outfits-legs.json.orig", "{}");
        fx.Write("gear-fit-.txt", "{}");
        Assert.Equal(basis, fx.Key());
    }

    [Fact]
    public void AddingOrRemovingAFamilyMemberMovesTheKey()
    {
        foreach (var added in new[] { "gear-outfits-legs.json", "gear-fit-nerrus.json", "weapon-parts-flail.json", "gear-details.extra.json",
                                      "visual-modifiers-held.json" })
        {
            using var fx = new Fixture();
            var basis = fx.Key();
            fx.Write(added, "{}");
            var grown = fx.Key();
            Assert.True(grown != basis, $"adding {added} must move the key");
            File.Delete(fx.PathOf(added));
            Assert.Equal(basis, fx.Key());
            File.Delete(fx.PathOf(FixtureFiles.First(f => PeopleCacheKey.Registry.Any(r => r.Contains('*') && PeopleCacheKey.Matches(r, f) && PeopleCacheKey.Matches(r, added)))));
            Assert.True(fx.Key() != basis, $"removing a member of {added}'s family must move the key");
        }
    }

    [Fact]
    public void ARenamedFamilyMemberMovesTheKey()
    {
        // The same bytes under another people's name build another people's fit: the name is part of the key.
        using var fx = new Fixture(FixtureFiles.Where(f => f != "gear-fit-arval.json"));
        var basis = fx.Key();
        File.Move(fx.PathOf("gear-fit-versyn.json"), fx.PathOf("gear-fit-nerrus.json"));
        Assert.True(fx.Key() != basis);
    }

    [Fact]
    public void AMissingExactFileEntersAsLengthZero()
    {
        using var fx = new Fixture(FixtureFiles.Where(f => f != "gear-layers.json"));
        var entries = PeopleCacheKey.Gather(fx.Root.FullName);
        var layers = Assert.Single(entries, e => e.Name == "gear-layers.json");
        Assert.Empty(layers.Bytes);
        Assert.Equal(7, entries.ToList().FindIndex(e => e.Name == "gear-layers.json"));   // still in its place, after the details
        var missing = fx.Key();
        fx.Write("gear-layers.json", "{}");
        Assert.True(fx.Key() != missing, "the layer grammar appearing must move the key");
        // No root at all: every exact row missing, every family empty, a key of its own, and never a throw.
        var none = PeopleCacheKey.Gather(null);
        Assert.Equal(new[] { "humanoid-kit.json", "weapon-models.json", "material-palette.json", "gear-looks.json", "gear-layers.json",
                             "visual-designs.json" },
                     none.Select(e => e.Name));
        Assert.All(none, e => Assert.Empty(e.Bytes));
        Assert.Equal(none.Select(e => e.Name), PeopleCacheKey.Gather(Path.Combine(fx.Root.FullName, "no-such-root")).Select(e => e.Name));
    }

    /// <summary>
    /// VS2m's T27-style case (FOLD_IN 3.3 item 5): a content root holding the SHIPPED visual-designs.json and
    /// visual-modifiers*.json; one shared family's parameter base edited (the first family whose owner is "shared", its
    /// first numeric base, plus a quarter); the catalog loaded from the edited root must read the new base (so the edit is
    /// a value the stack really uses, never noise in a comment) and the people key must move; restoring the file brings
    /// the key back. Red when the registry drops visual-designs.json.
    /// </summary>
    [Fact]
    public void EditingASharedFamilysBaseMovesThePeopleKey()
    {
        var shipped = Path.Combine(Env.Root, "Definitions.JSON");
        var stackFiles = new[] { ModifierCatalog.DesignsFile }
            .Concat(Directory.GetFiles(shipped, ModifierCatalog.ModifiersGlob).Select(Path.GetFileName).OfType<string>())
            .OrderBy(n => n, StringComparer.Ordinal).ToList();
        Assert.Contains(ModifierCatalog.ModifiersFile, stackFiles);
        using var fx = new Fixture(FixtureFiles.Where(f => !f.StartsWith("visual-", StringComparison.Ordinal)));
        foreach (var f in stackFiles) File.Copy(Path.Combine(shipped, f), fx.PathOf(f));
        var basis = fx.Key();
        var loaded = ModifierCatalog.Load(fx.Root.FullName, Env.Rows);
        Assert.True(loaded.Errors.Count == 0, string.Join(" | ", loaded.Errors));

        var designsPath = fx.PathOf(ModifierCatalog.DesignsFile);
        var original = File.ReadAllBytes(designsPath);
        var json = JsonNode.Parse(Encoding.UTF8.GetString(original))!;
        var (family, param) = json["families"]!.AsObject()
            .Where(kv => (string?)kv.Value!["owner"] == "shared")
            .SelectMany(kv => kv.Value!["params"]!.AsObject()
                .Where(p => p.Value!["base"] is JsonValue v && v.TryGetValue<double>(out _))
                .Select(p => (kv.Key, p.Key)))
            .First();
        var before = json["families"]![family]!["params"]![param]!["base"]!.GetValue<double>();
        Assert.Equal((double?)before, loaded.Families[family].Params[param].Base);
        json["families"]![family]!["params"]![param]!["base"] = before + 0.25;
        File.WriteAllText(designsPath, json.ToJsonString(), new UTF8Encoding(false));

        var edited = ModifierCatalog.Load(fx.Root.FullName, Env.Rows);
        Assert.Empty(edited.Errors);
        Assert.Equal((double?)(before + 0.25), edited.Families[family].Params[param].Base);
        Assert.True(fx.Key() != basis, $"editing the shared family {family}'s {param} base must move the people key");
        File.WriteAllBytes(designsPath, original);
        Assert.Equal(basis, fx.Key());
    }

    /// <summary>
    /// VS2m: PeopleLibrary.Context (Open) loads the modifier catalog into the one context the game and the lab read, over
    /// the context's own visual rows, and prints its notices. A source pin, because the library is engine-bound (fact 73)
    /// and no xunit project can link it; LookContextTests holds the engine-free half (the catalog reaching AsPlayer) and
    /// the engine cache self-test's <c>mods=loaded</c> word the run-time one.
    /// </summary>
    [Fact]
    public void TheLibrarysContextLoadsTheCatalog()
    {
        var path = Path.Combine(BodyTestGates.GodotRoot, "scripts", "people", "godot", "PeopleLibrary.cs");
        Assert.True(File.Exists(path), $"no PeopleLibrary.cs at {path}");
        var src = File.ReadAllText(path);
        var open = src.IndexOf("private static State Open()", StringComparison.Ordinal);
        Assert.True(open >= 0, "PeopleLibrary.Open is gone");
        var body = src[open..src.IndexOf("return st;", open, StringComparison.Ordinal)];
        var load = body.IndexOf("LookContext.LoadMods(root, VisualTheme.Rows)", StringComparison.Ordinal);
        var carry = body.IndexOf("ctx = ctx.WithMods(mods);", StringComparison.Ordinal);
        var state = body.IndexOf("new State(cfg, ctx,", StringComparison.Ordinal);
        Assert.True(load >= 0 && carry > load && state > carry,
                    "Open must load the catalog, set it on the context, and only then build the State from that context");
        Assert.Contains("foreach (var n in modsNotices) Notice(st, n);", body, StringComparison.Ordinal);
        Assert.Contains("mods={mods}", src, StringComparison.Ordinal);   // the self-test reports it
    }

    [Fact]
    public void AShuffledRegistryGivesADifferentKey()
    {
        using var fx = new Fixture();
        var files = PeopleCacheKey.Gather(fx.Root.FullName);
        var basis = PeopleCacheKey.Compose(Body, 1, 1, files, Atlas);
        var swapped = files.ToList();
        (swapped[1], swapped[2]) = (swapped[2], swapped[1]);
        Assert.NotEqual(basis, PeopleCacheKey.Compose(Body, 1, 1, swapped, Atlas));
        var reversed = files.Reverse().ToList();
        Assert.NotEqual(basis, PeopleCacheKey.Compose(Body, 1, 1, reversed, Atlas));
        // Two files' bytes swapped between their names is a different config set too.
        var crossed = files.ToList();
        (crossed[0], crossed[1]) = (crossed[0] with { Bytes = files[1].Bytes }, crossed[1] with { Bytes = files[0].Bytes });
        Assert.NotEqual(basis, PeopleCacheKey.Compose(Body, 1, 1, crossed, Atlas));
    }

    [Fact]
    public void EveryScalarInputMovesTheKey()
    {
        using var fx = new Fixture();
        var basis = fx.Key();
        Assert.NotEqual(basis, fx.Key(body: Body ^ 1UL));                        // a mesher or shading edit (one bit)
        Assert.NotEqual(basis, fx.Key(body: Body ^ (1UL << 63)));                // the high byte reaches the key too
        Assert.NotEqual(basis, fx.Key(kit: 2));                                  // kitVersion
        Assert.NotEqual(basis, fx.Key(mask: 2));                                 // MaskVersion
        Assert.NotEqual(basis, fx.Key(atlas: Atlas ^ 1UL));                      // the detail atlas (one bit)
        Assert.NotEqual(basis, fx.Key(atlas: Atlas ^ (1UL << 63)));
        // kitVersion and MaskVersion are separate inputs, not one sum: swapping them moves the key.
        Assert.NotEqual(fx.Key(kit: 1, mask: 2), fx.Key(kit: 2, mask: 1));
    }

    [Fact]
    public void AByteMovedAcrossAFileBoundaryMovesTheKey()
    {
        // The same byte stream split differently between two files is a different set of configs.
        PeopleCacheKey.ConfigFile F(string n, params byte[] b) => new(n, b);
        var a = PeopleCacheKey.Compose(7, 1, 1, [F("a.json", 1, 2, 3), F("b.json", 4)], 0);
        var b = PeopleCacheKey.Compose(7, 1, 1, [F("a.json", 1, 2), F("b.json", 3, 4)], 0);
        var c = PeopleCacheKey.Compose(7, 1, 1, [F("a.json", 1, 2), F("b.json", 3), F("c.json", 4)], 0);
        Assert.NotEqual(a, b);
        Assert.NotEqual(b, c);
        Assert.NotEqual(a, c);
        // And a byte moved between a name and its bytes.
        Assert.NotEqual(PeopleCacheKey.Compose(7, 1, 1, [F("ab", (byte)'c')], 0), PeopleCacheKey.Compose(7, 1, 1, [F("a", (byte)'b', (byte)'c')], 0));
    }

    [Fact]
    public void TheKeyIsFnv1aOverTheDocumentedStream()
    {
        // An independent copy of the stream PeopleCacheKey documents: the body-config hash (8 bytes, least significant
        // first), kitVersion and MaskVersion (4 bytes each), the entry count (4 bytes), each entry's UTF-8 name and its
        // bytes each behind a 4-byte length, then the atlas hash (8 bytes).
        static ulong Reference(ulong body, int kit, int mask, IReadOnlyList<PeopleCacheKey.ConfigFile> files, ulong atlas)
        {
            if (!BitConverter.IsLittleEndian) throw new InvalidOperationException("the reference assumes a little-endian host");
            var stream = new List<byte>();
            stream.AddRange(BitConverter.GetBytes(body));
            stream.AddRange(BitConverter.GetBytes(kit));
            stream.AddRange(BitConverter.GetBytes(mask));
            stream.AddRange(BitConverter.GetBytes(files.Count));
            foreach (var f in files)
            {
                var name = Encoding.UTF8.GetBytes(f.Name);
                stream.AddRange(BitConverter.GetBytes(name.Length));
                stream.AddRange(name);
                stream.AddRange(BitConverter.GetBytes(f.Bytes.Length));
                stream.AddRange(f.Bytes);
            }
            stream.AddRange(BitConverter.GetBytes(atlas));
            var h = 14695981039346656037UL;
            foreach (var b in stream) { h ^= b; h *= 1099511628211UL; }
            return h;
        }
        using var fx = new Fixture();
        var files = PeopleCacheKey.Gather(fx.Root.FullName);
        Assert.Equal(Reference(Body, 1, 1, files, Atlas), PeopleCacheKey.Compose(Body, 1, 1, files, Atlas));
        Assert.Equal(Reference(42, 3, 9, [], 5), PeopleCacheKey.Compose(42, 3, 9, [], 5));
        // The three-file form is the same algorithm over the three registry names, never a second one.
        byte[] k = [0x7B, 0x7D], w = [0x5B, 0x5D], p = [0x31];
        Assert.Equal(Reference(9, 2, 1, [new("humanoid-kit.json", k), new("weapon-models.json", w), new("material-palette.json", p)], 0),
                     PeopleCacheKey.Compose(9, 2, 1, k, w, p));
        // The empty configs are never the bare offset basis: the count and the scalars are hashed even then.
        Assert.NotEqual(14695981039346656037UL, PeopleCacheKey.Compose(0, 0, 0, [], 0));
    }

    [Fact]
    public void CrlfAndLfCheckoutsShareAKey()
    {
        using var lf = new Fixture();
        using var crlf = new Fixture();
        foreach (var f in FixtureFiles) crlf.Write(f, $"{{\"file\": \"{f}\",\r\n \"rows\": [1, 2, 3]}}\r\n");
        foreach (var f in FixtureFiles) lf.Write(f, $"{{\"file\": \"{f}\",\n \"rows\": [1, 2, 3]}}\n");
        Assert.Equal(lf.Key(), crlf.Key());
    }

    // ---- the eviction order (spec 5.12.9; RV4R-30) ------------------------------------------------------------------

    private const string Suffix = "_2_1_00000000000000aa.bin";                    // kitVersion 2, MesherVersion 1, key aa

    private static string Cur(int i) => $"{i:x16}{Suffix}";
    private static string Old(int i) => $"{i:x16}_2_1_00000000000000bb.bin";     // the same recipe under a superseded key

    [Fact]
    public void EveryStaleFileGoesBeforeAnyCurrentOne()
    {
        var files = new List<(string, long)>
        {
            (Cur(1), 100), (Old(9), 100), (Cur(2), 100), ("foreign.bin", 100), (Old(3), 100), ($"{4:x16}_1_1_00000000000000aa.bin", 100),
        };
        // The current files have been used far less than... nothing: a stale file is never read again, so its count is
        // irrelevant; even a stale file with a huge count goes before a current file never used.
        var uses = new Dictionary<string, long> { [Old(9)] = 1000, [Cur(1)] = 0, [Cur(2)] = 5 };
        var order = PeopleDiskCache.EvictionOrder(files, uses, Suffix);
        Assert.Equal(new[]
        {
            Old(3), $"{4:x16}_1_1_00000000000000aa.bin", Old(9), "foreign.bin",           // stale, by name (ordinal)
            Cur(1), Cur(2),                                                             // current, by use count
        }, order);
        Assert.True(PeopleDiskCache.IsCurrent(Cur(1), Suffix));
        Assert.False(PeopleDiskCache.IsCurrent(Old(3), Suffix));                      // another config key
        Assert.False(PeopleDiskCache.IsCurrent($"{4:x16}_1_1_00000000000000aa.bin", Suffix)); // another kitVersion
        Assert.False(PeopleDiskCache.IsCurrent("x" + Cur(1), Suffix));                // not the documented shape
    }

    [Fact]
    public void CurrentFilesGoByUseCountThenName()
    {
        var files = Enumerable.Range(1, 6).Select(i => (Cur(i), 10L)).ToList();
        var uses = new Dictionary<string, long> { [Cur(1)] = 7, [Cur(2)] = 3, [Cur(3)] = 3, [Cur(5)] = 1 };   // 4 and 6: never
        Assert.Equal(new[] { Cur(4), Cur(6), Cur(5), Cur(2), Cur(3), Cur(1) }, PeopleDiskCache.EvictionOrder(files, uses, Suffix));
        // The same files listed in another order give the same order (the order is a function of names and counts).
        Assert.Equal(PeopleDiskCache.EvictionOrder(files, uses, Suffix),
                     PeopleDiskCache.EvictionOrder(files.AsEnumerable().Reverse().ToList(), uses, Suffix));
    }

    [Fact]
    public void TheSoftCapStopsAsSoonAsTheDirectoryFits()
    {
        var files = new List<(string, long)> { (Old(1), 40), (Cur(2), 30), (Cur(3), 20), (Cur(4), 10) };   // 100 bytes
        var uses = new Dictionary<string, long> { [Cur(2)] = 1, [Cur(3)] = 9, [Cur(4)] = 2 };
        Assert.Empty(PeopleDiskCache.PlanEviction(files, uses, Suffix, capBytes: 100));               // at the cap: nothing
        Assert.Equal(new[] { Old(1) }, PeopleDiskCache.PlanEviction(files, uses, Suffix, capBytes: 99));
        Assert.Equal(new[] { Old(1), Cur(2) }, PeopleDiskCache.PlanEviction(files, uses, Suffix, capBytes: 59));
        Assert.Equal(new[] { Old(1), Cur(2), Cur(4) }, PeopleDiskCache.PlanEviction(files, uses, Suffix, capBytes: 29));
        // The file a write just stored is passed over, never its own write's victim; the next in order goes instead.
        Assert.Equal(new[] { Old(1), Cur(4) }, PeopleDiskCache.PlanEviction(files, uses, Suffix, capBytes: 59, keep: Cur(2)));
        Assert.Equal(new[] { Old(1), Cur(4), Cur(3) }, PeopleDiskCache.PlanEviction(files, uses, Suffix, capBytes: 30, keep: Cur(2)));
        Assert.Equal(256L << 20, PeopleDiskCache.SoftCapBytes);
    }

    [Fact]
    public void TheUseCounterPersistsAndEnforceEvictsInOrder()
    {
        var dir = Directory.CreateTempSubdirectory("peopleevict_");
        try
        {
            const ulong config = 0xaaUL;
            var cache = new PeopleDiskCache(dir.FullName, config, 2);
            Assert.Equal($"_2_{BodyMesher.MesherVersion}_00000000000000aa.bin", cache.CurrentSuffix);
            // Three current files and one stale one, 1000 bytes each (the cache never reads them here: the order and the
            // cap are about names, sizes and counts).
            string Name(int i) => cache.FileName((ulong)i);
            foreach (var n in new[] { Name(1), Name(2), Name(3), $"{9:x16}_2_{BodyMesher.MesherVersion}_00000000000000bb.bin" })
                File.WriteAllBytes(Path.Combine(dir.FullName, n), new byte[1000]);
            var census = cache.Report();
            Assert.Equal(new PeopleDiskCache.CacheCensus(4, 4000, 1, 1000), census);
            Assert.Equal((4, 4000L), cache.Census());

            // Uses, as TryLoad and Store count them, persisted through cache.idx: a second cache object over the same
            // directory (a second process, or the next boot) reads the same counts.
            foreach (var (n, times) in new[] { (Name(1), 3), (Name(2), 1), (Name(3), 2) })
                for (var t = 0; t < times; t++) cache.Use(n);
            Assert.Null(cache.FlushUses());
            var index = File.ReadAllLines(Path.Combine(dir.FullName, PeopleDiskCache.IndexFileName));
            Assert.Equal(new[] { "G1PPLIDX 1", $"{Name(1)} 3", $"{Name(2)} 1", $"{Name(3)} 2" }, index);
            var next = new PeopleDiskCache(dir.FullName, config, 2);
            Assert.Equal(3, next.UseSnapshot()[Name(1)]);
            Assert.Null(next.IndexWarning);

            // Over a 2500-byte cap: the stale file first, then the least used current file (2), and then it fits.
            var (files, bytes, lines) = next.Enforce(2500);
            Assert.Equal((2, 2000L), (files, bytes));
            Assert.Equal(new[] { $"[people] cache evicted {9:x16}_2_{BodyMesher.MesherVersion}_00000000000000bb.bin stale",
                                 $"[people] cache evicted {Name(2)} uses=1" }, lines);
            Assert.True(File.Exists(Path.Combine(dir.FullName, Name(1))));
            Assert.True(File.Exists(Path.Combine(dir.FullName, Name(3))));
            // The evicted file's count is forgotten on disk too, so the index never grows with the dead.
            Assert.Equal(new[] { "G1PPLIDX 1", $"{Name(1)} 3", $"{Name(3)} 2" },
                         File.ReadAllLines(Path.Combine(dir.FullName, PeopleDiskCache.IndexFileName)));
            Assert.Equal(0, next.Enforce(2500).Files);                                // under the cap now: nothing more

            // A damaged index is ignored whole, reported, and the counts start at 0 (the order stays total, by name).
            File.WriteAllText(Path.Combine(dir.FullName, PeopleDiskCache.IndexFileName), "G1PPLIDX 1\nnot a line\n");
            var damaged = new PeopleDiskCache(dir.FullName, config, 2);
            Assert.Empty(damaged.UseSnapshot());
            Assert.Contains("malformed", damaged.IndexWarning!, StringComparison.Ordinal);
        }
        finally { dir.Delete(recursive: true); }
    }

    // =================================================================================================================
    // Revision 4's entries (spec 5.12.1, 5.12.9; F2f): a ONE-LEVEL file (a LOD-H variant, under its own recipe hash) and
    // the mesher topology each level carries, so a LOD-H look and every LOD0 chart are built from the files alone.
    // These cases live here, beside the key and the eviction order, because PeopleDiskCacheTests is another task's file;
    // they write real files through the real Store and TryLoad.
    // =================================================================================================================

    // A one-triangle level with distinct bytes per seed: small enough to type, real enough for Store's checks (layout
    // version, whole triangles, per-vertex channel lengths) and for the mesh hash the reader recomputes.
    private static BodyArrays Level(float s)
    {
        var p = new[] { new Vector3(0f, 0f, 0f), new Vector3(s, 0f, 0f), new Vector3(0f, s, 0f) };
        return new BodyArrays
        {
            Positions = p, Normals = [Vector3.Back, Vector3.Back, Vector3.Back], Colors = [Colors.White, Colors.Gray, Colors.Black],
            Custom0 = new byte[12], Custom1 = new byte[12], Bones = new int[12], Weights = [1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f, 0f, 0f, 0f],
            IndicesCcw = [0, 1, 2], FlameIndicesCcw = [], Version = BodyMesher.LayoutVersion,
            Stats = new BodyMeshStats(3, 1, 0, 1, 0, 0, 1, 0f, 0f, 0f, [], []),
            Rest = new BodyRestGeometry(s, new Aabb(Vector3.Zero, new Vector3(s, s, 0f)), new Aabb(), new Aabb(), [], 0f),
        };
    }

    // A level's topology with a DETAIL tail: parts 0 and 2, the second part -1 (none) on the DETAIL vertex, d1/d2 NaN there.
    private static PeopleCachedTopology Topo(float cell)
        => new([0, 2, 2], [2, 0, -1], [0.01f, 0.02f, float.NaN], [0.03f, 0.04f, float.NaN], 2, cell);

    [Fact]
    public void AOneLevelFileRoundTripsWithItsTopologyAndItsOwnMasks()
    {
        var dir = Directory.CreateTempSubdirectory("peoplelevel_");
        try
        {
            var cache = new PeopleDiskCache(dir.FullName, 0xaaUL, 2);
            var h = Level(0.5f);
            // Two masks offered: one cut at this level (one word: one triangle), one of the mesh's LOD0 file whose word
            // count fits nothing here (a two-word bitset). Only the first belongs in the .h file.
            var masks = new Dictionary<ulong, ulong[]> { [0x11UL] = [0x1UL], [0x22UL] = [0x1UL, 0x0UL] };
            var entry = PeopleCacheEntry.OfLevel(h, [7, 7, 9], [1, 1, 1], 0.0042f, masks, Topo(0.0163f));
            Assert.Single(entry.Masks);
            Assert.Equal(1, PeopleCacheEntry.CountFitting(masks, [h]));
            var note = cache.Store(0x5eedUL, entry);
            Assert.Equal($"cache=new mesh={h.ComputeHash():x16}", note);                 // one level: one hash
            var hit = new PeopleDiskCache(dir.FullName, 0xaaUL, 2).TryLoad(0x5eedUL, out var warning);
            Assert.Null(warning);
            Assert.NotNull(hit);
            Assert.Single(hit!.Lods);
            Assert.Equal(h.ComputeHash(), hit.Lods[0].ComputeHash());
            Assert.Equal(new byte[] { 7, 7, 9 }, hit.Kinds[0]);
            Assert.Equal(0.0042f, hit.Epsilon[0]);
            Assert.Equal(0x11UL, Assert.Single(hit.Masks).Key);
            var t = Assert.Single(hit.Topology)!;
            Assert.Equal(new[] { 0, 2, 2 }, t.VertexPart);
            Assert.Equal(new[] { 2, 0, -1 }, t.VertexSecond);
            Assert.Equal(0.02f, t.D1[1]);
            Assert.True(float.IsNaN(t.D2[2]));
            Assert.Equal((2, 0.0163f), (t.MassVertexCount, t.CellPlan));
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public void AThreeLodFileKeepsTopologyWhereGivenAndNoneElsewhere()
    {
        var dir = Directory.CreateTempSubdirectory("peoplelevel_");
        try
        {
            var cache = new PeopleDiskCache(dir.FullName, 0xaaUL, 2);
            var lods = new[] { Level(1f), Level(2f), Level(3f) };
            var entry = new PeopleCacheEntry(lods, [[1, 1, 1], [1, 1, 1], [1, 1, 1]], [[0, 0, 0], [0, 0, 0], [0, 0, 0]], [0.1f, 0.2f, 0.3f], [])
            {
                Topology = [Topo(0.0326f), null, null],
            };
            Assert.StartsWith("cache=new mesh=", cache.Store(0xb0d1UL, entry), StringComparison.Ordinal);
            var hit = cache.TryLoad(0xb0d1UL, out var warning)!;
            Assert.Null(warning);
            Assert.Equal(3, hit.Lods.Length);
            Assert.Equal(3, hit.Topology.Count);
            Assert.Equal(0.0326f, hit.Topology[0]!.CellPlan);
            Assert.Null(hit.Topology[1]);
            Assert.Null(hit.Topology[2]);

            // No topology at all reads back as none (an entry the pre-revision-4 way: its chart re-meshes once).
            Assert.StartsWith("cache=new", cache.Store(0xb1d1UL, entry with { Topology = [] }), StringComparison.Ordinal);
            Assert.Empty(cache.TryLoad(0xb1d1UL, out _)!.Topology);
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public void ARaggedEntryOrAWrongTopologyIsNeverWritten()
    {
        var dir = Directory.CreateTempSubdirectory("peoplelevel_");
        try
        {
            var cache = new PeopleDiskCache(dir.FullName, 0xaaUL, 2);
            var two = new PeopleCacheEntry([Level(1f), Level(2f)], [[1, 1, 1], [1, 1, 1]], [[0, 0, 0], [0, 0, 0]], [0f, 0f], []);
            Assert.StartsWith("cache=unwritten", cache.Store(1UL, two), StringComparison.Ordinal);           // 2 levels
            var one = PeopleCacheEntry.OfLevel(Level(1f), [1, 1, 1], [0, 0, 0], 0f, new Dictionary<ulong, ulong[]>(), null);
            Assert.StartsWith("cache=unwritten", cache.Store(2UL, one with { Topology = [null, null] }), StringComparison.Ordinal);
            var shortTopo = new PeopleCachedTopology([0, 0], [0, 0], [0f, 0f], [0f, 0f], 2, 0.01f);           // 2 of 3 vertices
            Assert.StartsWith("cache=unwritten", cache.Store(3UL, one with { Topology = [shortTopo] }), StringComparison.Ordinal);
            var badCell = Topo(0f);                                                                          // cell 0
            Assert.StartsWith("cache=unwritten", cache.Store(4UL, one with { Topology = [badCell] }), StringComparison.Ordinal);
            Assert.Equal(0, cache.Report().Files);                                                           // nothing landed
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public void ATopologyIndexBelowTheSentinelIsRefusedOnRead()
    {
        var dir = Directory.CreateTempSubdirectory("peoplelevel_");
        try
        {
            // The writer checks lengths and the cell, not part indices (it does not know the recipe), so a writer defect
            // can store a part index of -2; the reader must refuse the file (REJECTED, deleted), never hand it to a chart.
            var cache = new PeopleDiskCache(dir.FullName, 0xaaUL, 2);
            var bad = new PeopleCachedTopology([0, -2, 0], [-1, -1, -1], [0f, 0f, 0f], [0f, 0f, 0f], 3, 0.01f);
            var entry = PeopleCacheEntry.OfLevel(Level(1f), [1, 1, 1], [0, 0, 0], 0f, new Dictionary<ulong, ulong[]>(), bad);
            Assert.StartsWith("cache=new", cache.Store(5UL, entry), StringComparison.Ordinal);
            Assert.Null(cache.TryLoad(5UL, out var warning));
            Assert.Contains("REJECTED", warning!, StringComparison.Ordinal);
            Assert.Contains("topology part -2", warning!, StringComparison.Ordinal);
            Assert.False(File.Exists(cache.PathOf(5UL)));
        }
        finally { dir.Delete(recursive: true); }
    }
}
