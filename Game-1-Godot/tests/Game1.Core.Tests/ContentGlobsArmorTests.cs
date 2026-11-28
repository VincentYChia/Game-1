using System.IO.Enumeration;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Game1.Core.Content;
using Game1.Core.Looks;
using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// T89's armor half (PEOPLE_AND_GEAR_BUILD_SPEC revision 4, 11.4.3; task AR0; review 2, fact 188, notes N11 and N12).
///
/// WHY. Revision 4 ships its armor as data files in Definitions.JSON beside the game's sacred content, and the game's
/// loaders find their files by GLOB. A new file whose name an existing glob happens to match would be read as hostiles,
/// chunk templates or update armor - silently, at boot, in a loader that knows nothing about it (spec fact 86: "no loader
/// globs a name like the new files"). So the audit is re-run here as a test instead of a one-time grep: every file-system
/// enumeration in the game's code is CENSUSED (a new one anywhere is red until it is audited), every audited content
/// glob is matched against every armor name and both armor families with the operating system's own matcher, and every
/// file the armor's own globs match must load under its strict loader with ZERO warnings and zero notices.
///
/// What it covers: the armor's files - gear-layers.json, the gear-outfits-*.json and gear-fit-*.json families - and the
/// two library names the armor owns or reads, gear-details.json and gear-details.armor.json. The held half
/// (weapon-parts-*.json, gear-details.weapons.json) is WE0's ContentGlobsHeldTests.
///
/// How it can fail (each shown by a case below, so the gate is never a test that cannot go red): a fixture loader
/// globbing "*-chest.json"; an outfit or fit file that does not parse; a fit file for another people or for no people of
/// the kit; an assets block in an outfit file; a slot outfitted twice (dropped from BOTH files, whichever name sorts
/// first: SC-A0, RA fix 10) or by the wrong group; an unknown top-level key; a layer table of another layersVersion
/// (strict: no config at all, RA fix 11).
///
/// WHAT IT NEVER PINS. This file belongs to the whole build (AR0 wrote it; after AR0 only AR, ARfix, GA, I, J2 and SC-A0
/// may edit it), so every assertion is one that holds from the scaffold to the finished armor: no assertion reads a
/// row the scaffold leaves empty, and no assertion is an equality to today's list of files. The families are GLOBS
/// (review 2, RV4R2-9 and N12: "a new people's fit file could not ship as data" was the defect), so a fifth slot-group
/// file or a fifth people's fit file is audited by the same cases and must merely load clean; the four files of each
/// family named below are a floor (they must stay), never a ceiling.
/// </summary>
public class ContentGlobsArmorTests
{
    // ---- the names --------------------------------------------------------------------------------------------------

    /// <summary>The shipped armor files, named one by one (review 2, RV4R2-21): each must be present, and the fixtures
    /// edit them by name. A family may hold more files than these; every one the glob matches is loaded below.</summary>
    private static readonly string[] OutfitFiles =
        ["gear-outfits-chest.json", "gear-outfits-hands.json", "gear-outfits-head.json", "gear-outfits-legs.json"];
    private static readonly string[] FitFiles =
        ["gear-fit-arval.json", "gear-fit-nerrus.json", "gear-fit-solteria.json", "gear-fit-versyn.json"];

    /// <summary>A member of each family that does not exist: a glob that matches the family matches it, so a family is
    /// audited, not only today's four members of it (N12: a fifth people or slot group ships as data).</summary>
    private const string OutfitsProbe = "gear-outfits-zz.json";
    private const string FitProbe = "gear-fit-zz.json";

    /// <summary>Every name the armor half audits.</summary>
    private static IReadOnlyList<string> ArmorNames() =>
        [GearLayersConfig.LayersFile, "gear-details.json", "gear-details.armor.json", .. OutfitFiles, .. FitFiles,
         OutfitsProbe, FitProbe];

    // ---- the census of every file-system enumeration in the game's code ---------------------------------------------

    /// <summary>Where an audited site's globs look: a content directory (Definitions.JSON, progression, Skills,
    /// items.JSON), an Update-N folder, or nowhere of its own (JsonUtil.GlobSorted, the helper whose patterns are its
    /// callers'). The cache directories under user:// are <see cref="NotPinned"/>.</summary>
    public enum Scope { Content, Update, Helper }

    /// <summary>
    /// One audited source file: how many enumeration calls it makes (pinned, so a new one is red until audited), the scope
    /// its globs look in, the patterns as the file system sees them, and the text that must appear in the file for each
    /// (the literal, or the expression that builds it), so the table can never drift from the code it describes.
    /// </summary>
    public sealed record Audited(string File, int Sites, Scope Scope, string[] Patterns, string[] Evidence);

    /// <summary>
    /// Fact 86, re-run on the frozen F1 tree (AR0, 2026-10-13): every file of src/ and scripts/ that enumerates the file
    /// system and is not <see cref="NotPinned"/>. A Content glob must match no armor name; an Update glob looks only in
    /// Update-N folders (UpdateLoader); JsonUtil.GlobSorted is the helper the content and update loaders call.
    /// </summary>
    public static readonly Audited[] Census =
    [
        new("src/Game1.Core/Combat/Enemies.cs", 2, Scope.Content,
            ["hostiles-*.JSON", "hostiles-generated-*.JSON"], ["\"hostiles-*.JSON\"", "\"hostiles-generated-*.JSON\""]),
        new("src/Game1.Core/Data/ChunkTemplateDatabase.cs", 2, Scope.Content,
            ["Chunk-templates-*.JSON", "Chunk-templates-generated-*.JSON"],
            ["\"Chunk-templates-*.JSON\"", "\"Chunk-templates-generated-*.JSON\""]),
        new("src/Game1.Core/Data/JsonUtil.cs", 1, Scope.Helper, [], ["Directory.GetFiles(dir, pattern)"]),
        new("src/Game1.Core/Data/MaterialDatabase.cs", 1, Scope.Content,
            ["items-materials-generated-*.JSON"], ["\"items-materials-generated-*.JSON\""]),
        new("src/Game1.Core/Data/NpcDatabase.cs", 2, Scope.Content,
            ["npcs-generated-*.JSON", "quests-generated-*.JSON"], ["\"npcs-generated-*.JSON\"", "\"quests-generated-*.JSON\""]),
        new("src/Game1.Core/Data/ResourceNodeDatabase.cs", 2, Scope.Content,
            ["resource-node-*.JSON", "resource-node-generated-*.JSON"],
            ["\"resource-node-*.JSON\"", "\"resource-node-generated-*.JSON\""]),
        new("src/Game1.Core/Data/SkillDatabase.cs", 2, Scope.Content,
            ["skills-skills-*.JSON", "skills-generated-*.JSON"], ["\"skills-skills-*.JSON\"", "\"skills-generated-*.JSON\""]),
        new("src/Game1.Core/Data/TitleDatabase.cs", 2, Scope.Content,
            ["titles-*.JSON", "titles-generated-*.JSON"], ["\"titles-*.JSON\"", "\"titles-generated-*.JSON\""]),
        new("src/Game1.Core/Data/UpdateLoader.cs", 7, Scope.Update,
            ["*items*.JSON", "*weapons*.JSON", "*armor*.JSON", "*tools*.JSON", "*skills*.JSON", "*materials*.JSON",
             "*consumables*.JSON", "*devices*.JSON", "*recipes*.JSON", "*titles*.JSON", "*hostiles*.JSON", "*enemies*.JSON",
             "*skill-unlocks*.JSON", "*skill_unlocks*.JSON"],
            ["\"*items*.JSON\"", "\"*weapons*.JSON\"", "\"*armor*.JSON\"", "\"*tools*.JSON\"", "\"*skills*.JSON\"",
             "\"*materials*.JSON\"", "\"*consumables*.JSON\"", "\"*devices*.JSON\"", "\"*recipes*.JSON\"", "\"*titles*.JSON\"",
             "\"*hostiles*.JSON\"", "\"*enemies*.JSON\"", "\"*skill-unlocks*.JSON\"", "\"*skill_unlocks*.JSON\""]),
        // Fact 86 re-run for the modifier stack (JH, 2026-11-14, request P0-8-4): ModifierCatalog.Load lists the stack's own
        // row files in Definitions.JSON (ModifiersGlob). The glob matches visual-modifiers.json and visual-modifiers-<word>.json
        // only and no armor name or family, so it is a Content row the armor-name guard below holds green. Track a was audited
        // before the stack shared a tree with it, so the census first met this site at the merge home.
        new("src/Game1.Core/Looks/Modifiers/ModifierCatalog.cs", 1, Scope.Content,
            ["visual-modifiers*.json"], ["\"visual-modifiers*.json\""]),
        new("scripts/body/BodyConfig.cs", 1, Scope.Content,
            ["creature-species-*"], ["SpeciesPrefix + \"*\"", "\"creature-species-\""]),
    ];

    /// <summary>
    /// Files whose enumeration calls are NOT pinned, each with its reason. The cache files enumerate their own user://
    /// directory and nothing else, and a Foundation task may add a cache sweep (F2f owns PeopleDiskCache.cs); the
    /// revision-4 readers exist to read the new files (the armor's own loader, audited by <see cref="OwnGlobs"/> below;
    /// F2f's cache-key registry, which must fold every gear file into the people cache key, spec 5.12.9; the held
    /// loaders' home, audited by WE0's ContentGlobsHeldTests). Every OTHER file that enumerates is red until audited.
    ///
    /// WHY THE THREE REVISION-4 PATHS ARE LEFT OUT WHOLE, NOT PINNED SITE BY SITE. Their readers read the armor and held
    /// families ON PURPOSE (F2a's GearDetailsConfig already globs gear-outfits-*.json, gear-fit-*.json and
    /// weapon-parts-*.json for T54's one-law lint), so matching their globs against the armor names would only
    /// ever report the intended reads; and pinning their counts here would couple this armor file to three other tracks'
    /// files (Details is F2a's, Held is WE0's, the cache key is F2f's), so every new deliberate reader there would need an
    /// ARfix to this file. The trade: a further glob in those paths is audited by its owner's tests (F2a's library tests,
    /// WE0's ContentGlobsHeldTests, F2f's cache-key tests), not by this census.
    /// </summary>
    public static readonly (string Path, string Reason)[] NotPinned =
    [
        ("scripts/body/BodyLibrary.cs", "cache: the enemy body cache under user://, pattern <enemyId>_*"),
        ("scripts/people/PeopleDiskCache.cs", "cache: the people piece cache under user://, patterns *.bin and <hash>_*"),
        ("src/Game1.Core/Looks/Layers/", "revision 4: the armor's own loader (gear-outfits-*.json, gear-fit-*.json), audited by OwnGlobs"),
        ("scripts/people/PeopleCacheKey.cs", "revision 4: F2f's registry folds every gear file into the cache key on purpose; F2f's tests"),
        ("src/Game1.Core/Looks/Held/", "revision 4: the held loaders (weapon-parts-*.json) on purpose; WE0's ContentGlobsHeldTests"),
        ("src/Game1.Core/Looks/Details/", "revision 4: the library's loader reads gear-details*.json and globs all three families on purpose (T54's one-law lint); F2a's tests"),
    ];

    /// <summary>A call that enumerates the file system: a member call, so a declaration (JsonUtil's own
    /// <c>GlobSorted(</c>) is not a site.</summary>
    private static readonly Regex Site = new(
        @"\.(GlobSorted|GetFiles|EnumerateFiles|GetFileSystemEntries|EnumerateFileSystemEntries|GetDirectories|EnumerateDirectories)\s*\(",
        RegexOptions.CultureInvariant);

    [Fact]
    public void EveryFileSystemEnumerationInTheGameIsAudited()
    {
        var counts = SiteCounts(GodotRoot);
        var problems = new List<string>();
        foreach (var (file, n) in counts)
        {
            if (NotPinned.Any(np => file == np.Path || (np.Path.EndsWith('/') && file.StartsWith(np.Path, StringComparison.Ordinal))))
                continue;
            var audited = Census.FirstOrDefault(a => a.File == file);
            if (audited is null)
                problems.Add($"{file}: {n} file-system enumeration(s) no audit covers: re-run fact 86 for it and add it to " +
                             "the census (does any glob of it match an armor name?)");
            else if (audited.Sites != n)
                problems.Add($"{file}: {n} enumeration(s), the census audited {audited.Sites}: audit the change");
        }
        foreach (var a in Census)
        {
            if (!counts.ContainsKey(a.File))
                problems.Add($"{a.File}: audited but enumerates nothing now (or is gone): update the census");
            var text = File.ReadAllText(Path.Combine(GodotRoot, a.File));
            foreach (var e in a.Evidence)
                if (!text.Contains(e, StringComparison.Ordinal))
                    problems.Add($"{a.File}: the audited pattern text {e} is not in the file any more: re-audit it");
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void NoExistingContentGlobMatchesAnArmorNameOrFamily()
    {
        var hits = Hits(Census.Where(a => a.Scope == Scope.Content).SelectMany(a => a.Patterns), ArmorNames());
        Assert.True(hits.Count == 0, "an existing content loader would read an armor file: " + string.Join("; ", hits));
    }

    /// <summary>
    /// UpdateLoader's globs look only in the installed Update-N folders, and one of them, <c>*armor*.JSON</c>, DOES match
    /// <c>gear-details.armor.json</c> (case-insensitively, as Windows matches): typed here, so the hazard is a known fact
    /// and not a surprise. It is safe exactly while no armor file is ever shipped through an Update-N folder, which the
    /// second half checks on the content root under test.
    /// </summary>
    [Fact]
    public void UpdateGlobsMatchOnlyTheKnownNameAndNoArmorFileLivesInAnUpdateFolder()
    {
        var hits = Hits(Census.Where(a => a.Scope == Scope.Update).SelectMany(a => a.Patterns), ArmorNames());
        Assert.Equal(new[] { "*armor*.JSON ~ gear-details.armor.json" }, hits);

        var inUpdates = Directory.GetDirectories(ContentRoot, "Update-*")
            .SelectMany(d => Directory.GetFiles(d, "*", SearchOption.AllDirectories))
            .Select(Path.GetFileName)
            .Where(n => n is not null && (ArmorNames().Contains(n, StringComparer.OrdinalIgnoreCase)
                                          || Matches(GearLayersConfig.OutfitsGlob, n) || Matches(GearLayersConfig.FitGlob, n)))
            .ToList();
        Assert.True(inUpdates.Count == 0, "an armor file sits in an Update-N folder: " + string.Join(", ", inUpdates));
    }

    /// <summary>The armor's own globs read their own family and nothing else of the armor's names.</summary>
    [Fact]
    public void OwnGlobs()
    {
        Assert.Equal(OutfitFiles.Append(OutfitsProbe), ArmorNames().Where(n => Matches(GearLayersConfig.OutfitsGlob, n)).Order(StringComparer.Ordinal));
        Assert.Equal(FitFiles.Append(FitProbe), ArmorNames().Where(n => Matches(GearLayersConfig.FitGlob, n)).Order(StringComparer.Ordinal));
    }

    /// <summary>The check can fail: a fixture loader globbing <c>*-chest.json</c> reads the chest outfits, and one globbing
    /// <c>gear-*</c> reads every armor file. If the matcher could not see these, the two audits above would be empty
    /// for the wrong reason.</summary>
    [Fact]
    public void AFixtureGlobThatWouldReadAnArmorFileIsCaught()
    {
        Assert.Equal(new[] { "*-chest.json ~ gear-outfits-chest.json" }, Hits(["*-chest.json"], ArmorNames()));
        Assert.Equal(ArmorNames().Count, Hits(["gear-*"], ArmorNames()).Count);
        Assert.Contains("hostiles-*.JSON ~ hostiles-x.json", Hits(["hostiles-*.JSON"], ["hostiles-x.json"]));
    }

    // ---- the shipped files load -------------------------------------------------------------------------------------

    /// <summary>The layer table is present, every named file of each family is present (a floor, not the list), and
    /// EVERY file the two globs match parses as a JSON object: a sixth people's fit file is checked the day it lands.</summary>
    [Fact]
    public void EveryFileTheArmorGlobsMatchParsesAndTheNamedFilesArePresent()
    {
        var dir = Path.Combine(ContentRoot, "Definitions.JSON");
        Assert.True(File.Exists(Path.Combine(dir, GearLayersConfig.LayersFile)), "gear-layers.json is missing");
        var outfits = GlobNames(dir, GearLayersConfig.OutfitsGlob);
        var fits = GlobNames(dir, GearLayersConfig.FitGlob);
        Assert.True(OutfitFiles.All(outfits.Contains), "a named outfit file is missing: " + string.Join(", ", OutfitFiles.Except(outfits)));
        Assert.True(FitFiles.All(fits.Contains), "a named fit file is missing: " + string.Join(", ", FitFiles.Except(fits)));
        foreach (var f in new[] { GearLayersConfig.LayersFile }.Concat(outfits).Concat(fits))
            Assert.True(JsonNode.Parse(File.ReadAllText(Path.Combine(dir, f))) is JsonObject, $"{f} is not a JSON object");
    }

    /// <summary>
    /// T89's load half: every file the armor's globs match loads under its strict loader with zero warnings and zero
    /// notices, the loader read exactly the files the globs match (none skipped, none extra), every armor slot is
    /// outfitted by some file, and every fit file read is its own people's and a people of the shipped kit. Nothing here
    /// reads a row, so it holds from the empty scaffold to the finished armor.
    /// </summary>
    [Fact]
    public void EveryArmorFileLoadsWithZeroWarningsAndZeroNotices()
    {
        var dir = Path.Combine(ContentRoot, "Definitions.JSON");
        var outfits = GlobNames(dir, GearLayersConfig.OutfitsGlob);
        var fits = GlobNames(dir, GearLayersConfig.FitGlob);

        var (cfg, warning, notices) = GearLayersConfig.Load(ContentRoot);
        Assert.True(warning is null, "the armor files load with a warning: " + warning);
        Assert.True(notices.Count == 0, "the armor files load with notices:\n" + string.Join("\n", notices));
        Assert.NotNull(cfg);
        Assert.Equal(1, cfg!.LayersVersion); // spec 3.8.19.1: metadata.layersVersion is 1; any other is a warning and no config
        Assert.Equal(new[] { GearLayersConfig.LayersFile }.Concat(outfits).Concat(fits), cfg.Files);
        Assert.Equal(GearLook.ArmorSlots.Order(StringComparer.Ordinal), cfg.Outfits.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(fits.Select(f => Path.GetFileNameWithoutExtension(f)[GearLayersConfig.FitPrefix.Length..]), cfg.Fit.Keys.Order(StringComparer.Ordinal));

        // The fit files' peoples are races of the shipped kit (the half of spec 3.8.19.1's race rule that needs the kit),
        // so the catalog keeps every one of them; and every delta a stratum takes from the shipped library resolves (RA
        // fix 13), so the catalog of the shipped files is notice-free in both halves.
        var (kit, kitWarning, _) = KitCatalog.Load(ContentRoot);
        Assert.Null(kitWarning);
        Assert.NotNull(kit);
        var (details, detailsWarning, _) = GearDetailsConfig.Load(ContentRoot);
        Assert.Null(detailsWarning);
        var (catalog, catalogNotices) = GearLayersCatalog.Create(cfg, kit, details);
        Assert.True(catalogNotices.Count == 0, "the catalog reports:\n" + string.Join("\n", catalogNotices));
        Assert.All(catalog.Config.Fit.Keys, race => Assert.True(kit!.Races.ContainsKey(race), $"{race} is not a race of the kit"));
        Assert.Equal(cfg.Fit.Keys.Order(StringComparer.Ordinal), catalog.Config.Fit.Keys.Order(StringComparer.Ordinal));
    }

    // ---- the loader's posture can fail ------------------------------------------------------------------------------

    /// <summary>One fixture: the shipped armor files copied into a scratch content root, one edit applied, and the text
    /// the load must then report (in the warning when <paramref name="Warning"/> is true, else in a notice), and, where the
    /// report alone could be right for the wrong reason, a check of the loaded config (<paramref name="Then"/>).</summary>
    public sealed record Fixture(string Name, Action<string> Edit, string Expect, bool Warning, Action<GearLayersConfig>? Then = null);

    public static TheoryData<string> Fixtures()
    {
        var data = new TheoryData<string>();
        foreach (var f in FixtureTable) data.Add(f.Name);
        return data;
    }

    private static readonly Fixture[] FixtureTable =
    [
        new("outfits file does not parse", d => File.WriteAllText(Path.Combine(d, "gear-outfits-head.json"), "{ \"outfits\": "),
            "gear-outfits-head.json would not load", true),
        new("fit file does not parse", d => File.WriteAllText(Path.Combine(d, "gear-fit-arval.json"), "not json"),
            "gear-fit-arval.json would not load", true),
        new("fit file misses a required key", d => EditJson(d, "gear-fit-nerrus.json", o => o.Remove("details")),
            "gear-fit-nerrus.json would not load", true),
        new("fit file for another people", d => EditJson(d, "gear-fit-solteria.json", o => o["race"] = "arval"),
            "gear-fit-solteria.json race: \"arval\" is not this file's people \"solteria\"", false),
        new("assets block in an outfit file", d => EditJson(d, "gear-outfits-legs.json", o => o["assets"] = new JsonObject()),
            "gear-outfits-legs.json assets: an outfit file holds outfits only", false),
        new("a group file outfitting another group's slot", d => EditJson(d, "gear-outfits-hands.json", o => o["outfits"]!["boots"] = new JsonObject()),
            "the hands file outfits gauntlets only", false),
        // A slot two files claim is dropped from BOTH (RA fix 10; spec 3.8.19.1: a duplicate invalidates both), whichever
        // file name sorts first: "first file wins" would let an open-family file that sorts before the slot's own group
        // file ("aa" < "head") silently take the slot. The two fixtures are the two orders.
        new("slot claimed by a second file", d => File.WriteAllText(Path.Combine(d, "gear-outfits-zz.json"),
                "{ \"metadata\": {}, \"outfits\": { \"helmet\": {} } }"),
            "gear-outfits-zz.json outfits.helmet: \"helmet\" is outfitted by gear-outfits-head.json and gear-outfits-zz.json",
            false, c => Assert.False(c.Outfits.ContainsKey("helmet"), "a slot claimed by two files must be outfitted by neither")),
        new("slot claimed by an earlier-sorting file", d => File.WriteAllText(Path.Combine(d, "gear-outfits-aa.json"),
                "{ \"metadata\": {}, \"outfits\": { \"helmet\": {} } }"),
            "gear-outfits-head.json outfits.helmet: \"helmet\" is outfitted by gear-outfits-aa.json and gear-outfits-head.json",
            false, c => Assert.False(c.Outfits.ContainsKey("helmet"), "a slot claimed by two files must be outfitted by neither")),
        new("not an armor slot", d => EditJson(d, "gear-outfits-chest.json", o => o["outfits"]!["mainHand"] = new JsonObject()),
            "outfits.mainHand: \"mainHand\" is not an armor slot", false),
        new("unknown top-level key", d => EditJson(d, "gear-layers.json", o => o["stratta"] = new JsonObject()),
            "gear-layers.json stratta: unknown key, ignored", false),
        // No fixture reads a row: the scaffold's "rows not read" notice is AR1a's to retire with its row readers, so a
        // case for it belongs in a file AR1a owns (GearLayersTests), never in this whole-build gate.
    ];

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void TheStrictLoaderReportsEachFixture(string name)
    {
        var f = FixtureTable.Single(x => x.Name == name);
        var root = Directory.CreateTempSubdirectory("ar0-t89-");
        try
        {
            var dir = Directory.CreateDirectory(Path.Combine(root.FullName, "Definitions.JSON")).FullName;
            var shipped = Path.Combine(ContentRoot, "Definitions.JSON");
            // Every shipped armor file, whatever the families hold by then, so the copy is the real config.
            foreach (var file in new[] { GearLayersConfig.LayersFile }
                         .Concat(GlobNames(shipped, GearLayersConfig.OutfitsGlob)).Concat(GlobNames(shipped, GearLayersConfig.FitGlob)))
                File.Copy(Path.Combine(shipped, file), Path.Combine(dir, file));

            // The untouched copy is clean, so the fixture's report is the edit's and nothing else's.
            var clean = GearLayersConfig.Load(root.FullName);
            Assert.Null(clean.Warning);
            Assert.Empty(clean.Notices);

            f.Edit(dir);
            var (cfg, warning, notices) = GearLayersConfig.Load(root.FullName);
            Assert.NotNull(cfg); // an outfit or fit file never takes the layer table down with it
            if (f.Warning)
            {
                Assert.NotNull(warning);
                Assert.Contains(f.Expect, warning);
                Assert.Empty(notices);
            }
            else
            {
                Assert.Null(warning);
                Assert.True(notices.Any(n => n.Contains(f.Expect, StringComparison.Ordinal)),
                            $"expected a notice containing <{f.Expect}>, got: {string.Join(" | ", notices)}");
            }
            f.Then?.Invoke(cfg!);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void AMissingLayerTableIsOneWarningAndNoConfig()
    {
        var root = Directory.CreateTempSubdirectory("ar0-t89-");
        try
        {
            Directory.CreateDirectory(Path.Combine(root.FullName, "Definitions.JSON"));
            var (cfg, warning, notices) = GearLayersConfig.Load(root.FullName);
            Assert.Null(cfg);
            Assert.Contains("gear-layers.json is missing or would not load", warning);
            Assert.Empty(notices);
            Assert.Contains("no content root", GearLayersConfig.Load(null).Warning);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    /// <summary>
    /// RA fix 11 (strict, as CBS D20): a layer table of a <c>metadata.layersVersion</c> other than 1 is the file-level
    /// warning and NO config (the layered path off, every armor slot on the revision-3 kit), never "read as version 1"
    /// beside a config that says 2. The edit is on a copy of the shipped table, so the case holds whatever its rows are.
    /// </summary>
    [Fact]
    public void ALayersVersionOtherThanOneIsOneWarningAndNoConfig()
    {
        var root = Directory.CreateTempSubdirectory("ar0-t89-");
        try
        {
            var dir = Directory.CreateDirectory(Path.Combine(root.FullName, "Definitions.JSON")).FullName;
            File.Copy(Path.Combine(ContentRoot, "Definitions.JSON", GearLayersConfig.LayersFile), Path.Combine(dir, GearLayersConfig.LayersFile));
            Assert.NotNull(GearLayersConfig.Load(root.FullName).Config); // the untouched copy loads
            EditJson(dir, GearLayersConfig.LayersFile, o => o["metadata"]!["layersVersion"] = 2);
            var (cfg, warning, notices) = GearLayersConfig.Load(root.FullName);
            Assert.Null(cfg);
            Assert.Contains("metadata.layersVersion is 2; this build reads version 1 only", warning);
            Assert.Empty(notices);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    /// <summary>A fit file whose people is no race of the kit is one notice from the catalog, and that people is left
    /// out (it draws the revision-3 kit); the loader alone cannot see it, because it never reads the kit.</summary>
    [Fact]
    public void AFitForNoRaceOfTheKitIsANotice()
    {
        var root = Directory.CreateTempSubdirectory("ar0-t89-");
        try
        {
            var dir = Directory.CreateDirectory(Path.Combine(root.FullName, "Definitions.JSON")).FullName;
            File.Copy(Path.Combine(ContentRoot, "Definitions.JSON", GearLayersConfig.LayersFile), Path.Combine(dir, GearLayersConfig.LayersFile));
            File.WriteAllText(Path.Combine(dir, "gear-fit-elf.json"),
                              "{ \"metadata\": {}, \"race\": \"elf\", \"fit\": {}, \"details\": {}, \"outfits\": {} }");
            var (cfg, warning, notices) = GearLayersConfig.Load(root.FullName);
            Assert.Null(warning);
            Assert.Empty(notices);
            var (kit, _, _) = KitCatalog.Load(ContentRoot);
            var (details, _, _) = GearDetailsConfig.Load(ContentRoot);
            var (catalog, catalogNotices) = GearLayersCatalog.Create(cfg!, kit, details);
            Assert.Contains(catalogNotices, n => n.StartsWith("gear-fit-elf.json race: \"elf\" is not a race of humanoid-kit.json", StringComparison.Ordinal));
            Assert.Empty(catalog.Config.Fit);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    // ---- helpers ----------------------------------------------------------------------------------------------------

    private static string ContentRoot => ContentPaths.TryGetContentRoot()
                                         ?? throw new InvalidOperationException("Game-1-modular content root not found");

    private static readonly Lazy<string> Root = new(() =>
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Game1.Godot.csproj")) && File.Exists(Path.Combine(d.FullName, "project.godot")))
                return d.FullName;
        throw new InvalidOperationException("the Game-1-Godot root (Game1.Godot.csproj + project.godot) was not found above " +
                                            AppContext.BaseDirectory);
    });

    private static string GodotRoot => Root.Value;

    /// <summary>The enumeration calls per source file of src/ and scripts/ (forward slashes, relative to the Godot root),
    /// build output excluded.</summary>
    private static SortedDictionary<string, int> SiteCounts(string root)
    {
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var top in new[] { "src", "scripts" })
            foreach (var path in Directory.GetFiles(Path.Combine(root, top), "*.cs", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, path).Replace('\\', '/');
                if (rel.Split('/').Any(seg => seg is "obj" or "bin" or ".godot")) continue;
                var n = Site.Matches(File.ReadAllText(path)).Count;
                if (n > 0) counts[rel] = n;
            }
        return counts;
    }

    /// <summary>The file names a glob matches in <paramref name="dir"/>, ordinal-sorted: the order the loader reads them in
    /// (JsonUtil.GlobSorted), so a list built here compares equal to <see cref="GearLayersConfig.Files"/>.</summary>
    private static List<string> GlobNames(string dir, string glob)
        => Directory.GetFiles(dir, glob).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal).ToList();

    /// <summary>Whether the file system's own matcher (Win32 semantics, case-insensitive, as Directory.GetFiles matches
    /// on Windows, where the game runs) matches <paramref name="name"/> with <paramref name="pattern"/>.</summary>
    private static bool Matches(string pattern, string name)
        => FileSystemName.MatchesWin32Expression(FileSystemName.TranslateWin32Expression(pattern), name, ignoreCase: true);

    private static List<string> Hits(IEnumerable<string> patterns, IEnumerable<string> names)
        => (from p in patterns from n in names where Matches(p, n) select $"{p} ~ {n}").ToList();

    private static void EditJson(string dir, string file, Action<JsonObject> edit)
    {
        var path = Path.Combine(dir, file);
        var o = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        edit(o);
        File.WriteAllText(path, o.ToJsonString());
    }
}
