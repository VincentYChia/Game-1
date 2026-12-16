using System.Text;
using System.Text.RegularExpressions;
using Game1.Core.Content;
using Game1.Core.Looks;
using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// T89's held half (PEOPLE_AND_GEAR_BUILD_SPEC 11.4.3, 14.1.5 WE0; fact 86, fact 188; review 2, RV4R2-9): the held
/// grammar's new content files are read by their own loader and by nothing else, and every one of them loads.
///
/// WHY IT MATTERS. Revision 4 ships its held content as a FAMILY of files, <c>weapon-parts-*.json</c> (one per chassis, so
/// five agents author them at once with no C#, D132, D159), plus the held extension of the detail library,
/// <c>gear-details.weapons.json</c>. If any existing loader's glob also matched one of those names, the game would feed a
/// chassis file to, say, the update loader's equipment reader, and the failure would be a confusing parse error far from
/// its cause, or worse a silent partial read. Fact 86 established by grep that no loader globbed such a name when the six
/// revision-3 files were added; a grep is a moment, not a guard. This test re-runs fact 86 on every build: it scans the
/// game's C# (src/ and scripts/) for every file-enumeration call, resolves each pattern it can (string literals, string
/// constants, and their concatenations), and requires that each one either CANNOT match a held file name in any directory
/// (decided exactly, by intersecting the two glob languages) or is an AUDITED site whose directory can never hold the
/// held files (the update folders, the caches, the family's own reader). A new loader is therefore audited the day it is
/// written, and a stale audit row (a site that no longer exists) is red too, so the table cannot rot.
///
/// The second half loads every file the held glob matches under its strict loader (<see cref="WeaponPartsConfig"/>) and
/// requires zero warnings and zero notices (T89: "every file a revision-4 glob matches loads under its strict loader with
/// zero warnings"). Both halves are shown red on fixtures: a fixture loader globbing <c>weapon-*.json</c> (the held twin of
/// T89's <c>*-chest.json</c>) and a <c>weapon-parts-x.json</c> that does not parse.
///
/// The armor half (<c>ContentGlobsArmorTests</c>, AR0) covers <c>gear-outfits-*.json</c>, <c>gear-fit-*.json</c>,
/// <c>gear-layers.json</c> and <c>gear-details.armor.json</c>; the two halves were written in parallel sandboxes (spec
/// 14.1.4, 14.1.5) and meet at J2.
/// </summary>
public class ContentGlobsHeldTests
{
    private static string ContentRoot => ContentPaths.TryGetContentRoot()
        ?? throw new InvalidOperationException("Game-1-modular content root not found (set GAME1_CONTENT_ROOT)");

    // ---- the strict loader: every matched file loads clean ----------------------------------------------------

    /// <summary>The five chassis files WE0 shipped (spec 14.1.5), each valid and with no rows. A sixth chassis is a sixth
    /// file (D132) and passes this test unchanged: it checks that the five exist and that EVERY matched file loads.</summary>
    private static readonly string[] ShippedChassis = ["bladed", "hafted", "pole", "limbed", "board"];

    [Fact]
    public void EveryHeldPartsFileLoadsWithZeroWarnings()
    {
        var (cfg, warning, notices) = WeaponPartsConfig.Load(ContentRoot);
        Assert.True(warning is null, warning);
        Assert.NotNull(cfg);
        Assert.True(notices.Count == 0, "notices on the shipped weapon-parts files:\n" + string.Join("\n", notices));

        // The loader read exactly the files the glob matches on disk (an independent listing), in ordinal order.
        var onDisk = Directory.GetFiles(Path.Combine(ContentRoot, "Definitions.JSON"), WeaponPartsConfig.FileGlob)
            .Select(p => Path.GetFileName(p)).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(onDisk, cfg!.Files.Select(f => f.FileName).ToArray());

        foreach (var chassis in ShippedChassis)
            Assert.True(cfg.FileOf(chassis) is not null, $"weapon-parts-{chassis}.json is missing (WE0 ships all five)");
        foreach (var f in cfg.Files)
        {
            Assert.Equal(WeaponPartsConfig.ChassisOfFileName(f.FileName), f.Chassis);
            Assert.Equal(WeaponPartsConfig.SupportedVersion, f.Version);
        }
    }

    [Fact]
    public void ABrokenPartsFileIsOneWarningAndAnUnknownKeyOneNotice()
    {
        const string valid = """
            { "metadata": { "chassis": "x", "version": 1, "purpose": "a fixture" }, "_note": "prose, silent",
              "classes": {}, "forms": {}, "latentForms": {}, "traits": {}, "kinds": {}, "props": {} }
            """;

        // The positive control: the same loader, a valid fixture, a clean load. Without it every red below could be a
        // loader that refuses everything.
        var ok = LoadFixture(("weapon-parts-x.json", valid));
        Assert.True(ok.Warning is null, ok.Warning);
        Assert.Empty(ok.Notices);
        Assert.Equal("x", Assert.Single(ok.Config!.Files).Chassis);

        // An unknown key is a notice naming the file and the key, never silence and never a failure.
        var extra = LoadFixture(("weapon-parts-x.json", valid.Replace("\"props\": {}", "\"props\": {}, \"extra\": {}")));
        Assert.Null(extra.Warning);
        Assert.Equal("weapon-parts-x.json: extra: unknown key, ignored", Assert.Single(extra.Notices));

        // T89's fixture: a weapon-parts-x.json that does not parse is ONE warning naming the file, and no config.
        AssertRefused(LoadFixture(("weapon-parts-x.json", "{ \"metadata\": { not json")), "weapon-parts-x.json", "not valid JSON");
        // The envelope's other refusals, each a warning naming its cause.
        AssertRefused(LoadFixture(("weapon-parts-x.json", valid.Replace("\"chassis\": \"x\"", "\"chassis\": \"y\""))),
                      "weapon-parts-x.json", "is not the file's own chassis 'x'");
        AssertRefused(LoadFixture(("weapon-parts-x.json", valid.Replace("\"version\": 1", "\"version\": 2"))),
                      "weapon-parts-x.json", "metadata.version: 2");
        AssertRefused(LoadFixture(("weapon-parts-x.json", valid.Replace("\"kinds\": {}", "\"kinds\": []"))),
                      "weapon-parts-x.json", "kinds: expected an object");
        AssertRefused(LoadFixture(("weapon-parts-x.json", valid.Replace("\"kinds\": {}, ", ""))),
                      "weapon-parts-x.json", "kinds: missing");
        AssertRefused(LoadFixture(("weapon-parts-x.json", valid.Replace("\"metadata\": { \"chassis\": \"x\", \"version\": 1, \"purpose\": \"a fixture\" }, ", ""))),
                      "weapon-parts-x.json", "metadata: missing");
        // A name the glob matches (case-insensitively, on Windows) but whose chassis word is not a lowercase id.
        AssertRefused(LoadFixture(("weapon-parts-Bad.json", valid.Replace("\"chassis\": \"x\"", "\"chassis\": \"Bad\""))),
                      "weapon-parts-Bad.json", "lowercase chassis word");
        // One broken file refuses the family, whatever the good files beside it say (strict, CBS D20).
        AssertRefused(LoadFixture(("weapon-parts-a.json", valid.Replace("\"chassis\": \"x\"", "\"chassis\": \"a\"")),
                                  ("weapon-parts-x.json", "[]")), "weapon-parts-x.json", "expected an object");
    }

    private static void AssertRefused((WeaponPartsConfig? Config, string? Warning, IReadOnlyList<string> Notices) r,
                                      string file, string cause)
    {
        Assert.Null(r.Config);
        Assert.NotNull(r.Warning);
        Assert.Contains(file, r.Warning!);
        Assert.Contains(cause, r.Warning!);
        Assert.Empty(r.Notices);
    }

    private static (WeaponPartsConfig? Config, string? Warning, IReadOnlyList<string> Notices) LoadFixture(
        params (string Name, string Json)[] files)
    {
        var root = Directory.CreateTempSubdirectory("we0-parts-");
        try
        {
            var defs = Directory.CreateDirectory(Path.Combine(root.FullName, "Definitions.JSON"));
            foreach (var (name, json) in files) File.WriteAllText(Path.Combine(defs.FullName, name), json);
            return WeaponPartsConfig.Load(root.FullName);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    // ---- the glob audit (fact 86, re-run) ---------------------------------------------------------------------

    [Fact]
    public void NoExistingLoaderGlobMatchesAHeldFile()
    {
        var sites = HeldGlobAudit.Scan(HeldGlobAudit.FindSourceRoot());

        // The scan walked the tree it meant to and resolved what it should: anchors of fact 86, a literal, a constant
        // through its declaration (SkillDatabase.SacredGlob) and a constant + literal concatenation (BodyConfig's
        // SpeciesPrefix + "*"). If any of these vanished the scan would be checking nothing.
        Assert.True(sites.Count >= 25, $"only {sites.Count} enumeration sites found: the scan did not walk src/ and scripts/");
        Assert.Contains(sites, s => s.File == "src/Game1.Core/Combat/Enemies.cs" && s.Patterns.Contains("hostiles-*.JSON"));
        Assert.Contains(sites, s => s.File == "src/Game1.Core/Data/SkillDatabase.cs" && s.Patterns.Contains("skills-skills-*.JSON"));
        Assert.Contains(sites, s => s.File == "scripts/body/BodyConfig.cs" && s.Patterns.Contains("creature-species-*"));
        Assert.Contains(sites, s => s.File == "src/Game1.Core/Looks/Held/WeaponPartsConfig.cs" && s.Patterns.Contains(WeaponPartsConfig.FileGlob));

        var findings = HeldGlobAudit.Audit(sites, HeldGlobAudit.Audited);
        Assert.True(findings.Count == 0, "the held content globs are not safe:\n" + string.Join("\n", findings));
    }

    [Fact]
    public void TheAuditRefusesAFixtureLoader()
    {
        // A fake source tree with one file of loaders: four that could read a held file, one the scan cannot resolve,
        // one harmless, and one only in a comment. The audit table is empty, as it would be for a loader written today.
        var root = Directory.CreateTempSubdirectory("we0-globs-");
        try
        {
            var dir = Directory.CreateDirectory(Path.Combine(root.FullName, "src", "Fixture"));
            File.WriteAllText(Path.Combine(dir.FullName, "Loader.cs"), """
                namespace Fixture;
                static class Loader
                {
                    private const string ChassisGlob = "*-bladed.json";
                    static void Load(string dir, string p)
                    {
                        foreach (var f in J.GlobSorted(dir, "weapon-*.json")) { }
                        foreach (var f in System.IO.Directory.GetFiles(dir, ChassisGlob)) { }
                        foreach (var f in J.GlobSorted(dir, "hostiles-*.JSON", "*weapons*.JSON")) { }
                        var everything = System.IO.Directory.GetFiles(dir);
                        foreach (var f in System.IO.Directory.EnumerateFiles(dir, p + "*", System.IO.SearchOption.AllDirectories)) { }
                        foreach (var f in J.GlobSorted(System.IO.Path.Combine(dir, "Definitions.JSON"), "resource-node-*.JSON")) { }
                        // foreach (var f in J.GlobSorted(dir, "weapon-parts-*.json")) { }   a comment is not a loader
                    }
                }
                """);
            var sites = HeldGlobAudit.Scan(root.FullName);
            Assert.Equal(6, sites.Count);   // the commented call is not a site

            var findings = HeldGlobAudit.Audit(sites, []);
            Assert.True(findings.Count == 5, "expected exactly five findings:\n" + string.Join("\n", findings));
            Assert.Contains(findings, f => f.Contains(":7:") && f.Contains("'weapon-*.json'") && f.Contains("weapon-parts-*.json"));
            Assert.Contains(findings, f => f.Contains(":8:") && f.Contains("'*-bladed.json'"));
            Assert.Contains(findings, f => f.Contains(":9:") && f.Contains("'*weapons*.JSON'") && f.Contains("gear-details.weapons.json"));
            Assert.Contains(findings, f => f.Contains(":10:") && f.Contains("'*'"));
            Assert.Contains(findings, f => f.Contains(":11:") && f.Contains("cannot be resolved"));
            Assert.DoesNotContain(findings, f => f.Contains(":12:"));

            // An audit row for a site that does not exist is red too, so the table cannot keep a dead reason.
            var stale = HeldGlobAudit.Audit(sites, [new HeldGlobAudit.AuditedSite("src/Fixture/Gone.cs", "\"x-*.json\"", "gone")]);
            Assert.Contains(stale, f => f.Contains("src/Fixture/Gone.cs") && f.Contains("no longer exists"));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("weapon-parts-*.json", "hostiles-*.JSON", false)]
    [InlineData("weapon-parts-*.json", "weapon-*.json", true)]
    [InlineData("weapon-parts-*.json", "*-bladed.json", true)]
    [InlineData("weapon-parts-*.json", "*tools*.JSON", true)]          // a chassis word may contain "tools": dir-scoped
    [InlineData("weapon-parts-*.json", "weapon-models.json", false)]
    [InlineData("weapon-parts-*.json", "*.bin", false)]
    [InlineData("weapon-parts-*.json", "WEAPON-PARTS-?.JSON", true)]    // Windows globs ignore case
    [InlineData("weapon-parts-*.json", "weapon-parts-??", false)]       // the family ends in ".json"
    [InlineData("gear-details.weapons.json", "*weapons*.JSON", true)]
    [InlineData("gear-details.weapons.json", "gear-details.json", false)]
    [InlineData("gear-details.weapons.json", "gear-details.*", true)]
    [InlineData("a*b*c", "*c*a*", true)]                               // "acab...": both orders of the stars meet
    [InlineData("a*", "b*", false)]
    [InlineData("*", "", true)]
    [InlineData("?", "", false)]
    public void GlobIntersectionIsExact(string a, string b, bool meet)
    {
        Assert.Equal(meet, HeldGlobAudit.Intersect(a, b));
        Assert.Equal(meet, HeldGlobAudit.Intersect(b, a));
    }
}

/// <summary>
/// Fact 86 as code (T89's held half): every file-enumeration call of the game's C#, its patterns resolved where they can
/// be, and the audit against the held content names. Kept in the held test's file because WE0 owns it; the armor half
/// (AR0) audits its own names.
/// </summary>
internal static class HeldGlobAudit
{
    /// <summary>The held content names (spec 3.9.12): the chassis family and the held extension of the detail library.
    /// A glob that can match any name of the family (any chassis word) collides with it.</summary>
    public static readonly IReadOnlyList<string> HeldNames = [WeaponPartsConfig.FileGlob, "gear-details.weapons.json"];

    /// <summary>
    /// An audited site: a call whose pattern could match a held name, or cannot be resolved statically, and the reason
    /// its directory can never hold the held files (they live in Definitions.JSON only, spec 3.0). Matched by file and
    /// by its pattern arguments exactly as written (whitespace collapsed), so a changed call is re-audited.
    /// </summary>
    public sealed record AuditedSite(string File, string Args, string Why);

    public static readonly IReadOnlyList<AuditedSite> Audited =
    [
        new("src/Game1.Core/Data/JsonUtil.cs", "pattern",
            "J.GlobSorted's own Directory.GetFiles: the patterns are its callers', and every caller is a site of this scan"),
        new("src/Game1.Core/Data/UpdateLoader.cs", "\"*items*.JSON\"|\"*weapons*.JSON\"|\"*armor*.JSON\"|\"*tools*.JSON\"",
            "UpdateLoader.LoadAll reads each installed Update-N folder (updates_manifest.json), never Definitions.JSON"),
        new("src/Game1.Core/Data/UpdateLoader.cs", "\"*skills*.JSON\"", "an Update-N folder, never Definitions.JSON"),
        new("src/Game1.Core/Data/UpdateLoader.cs", "\"*materials*.JSON\"|\"*consumables*.JSON\"|\"*devices*.JSON\"",
            "an Update-N folder, never Definitions.JSON"),
        new("src/Game1.Core/Data/UpdateLoader.cs", "\"*recipes*.JSON\"", "an Update-N folder, never Definitions.JSON"),
        new("src/Game1.Core/Data/UpdateLoader.cs", "\"*titles*.JSON\"", "an Update-N folder, never Definitions.JSON"),
        new("src/Game1.Core/Data/UpdateLoader.cs", "\"*hostiles*.JSON\"|\"*enemies*.JSON\"", "an Update-N folder, never Definitions.JSON"),
        new("src/Game1.Core/Data/UpdateLoader.cs", "\"*skill-unlocks*.JSON\"|\"*skill_unlocks*.JSON\"",
            "an Update-N folder, never Definitions.JSON"),
        new("src/Game1.Core/Looks/Held/WeaponPartsConfig.cs", "FileGlob", "the held family's own reader (WE0)"),
        new("scripts/body/BodyLibrary.cs", "enemyId + \"_*\"", "the body bake cache's prune, in the user directory (BODY cache)"),
        new("scripts/people/PeopleDiskCache.cs", "prefix + \"*\"", "the people disk cache's prune, in the user directory"),
        // Added at SC-WE0 (rows named and verified by WE0-fix on an overlay of b0 and the F2 sandboxes): the two
        // Foundation sites JF brings that read Definitions.JSON with a pattern the scan cannot clear by itself.
        new("src/Game1.Core/Looks/Details/GearDetailsConfig.cs", "pattern",
            "F2a's LintGearFiles: the loop's patterns are the literals gear-outfits-*.json, gear-fit-*.json and " +
            "weapon-parts-*.json; it reads the held family on purpose, to look for second laws, and never loads a held " +
            "file as another content type"),
        new("scripts/people/PeopleCacheKey.cs", "",
            "F2f's config registry lists Definitions.JSON to hash the registered gear files (weapon-parts-*.json among " +
            "them) into the cache key; it reads bytes and never parses a held file as another content type"),
    ];

    /// <summary>One enumeration call: its file (relative, forward slashes), line, method, pattern arguments as written
    /// (whitespace collapsed, '|'-joined) and each pattern resolved, or null where it cannot be.</summary>
    public sealed record Site(string File, int Line, string Method, string Args, IReadOnlyList<string?> Patterns);

    private static readonly Regex Call = new(
        @"\b(GlobSorted|GetFiles|EnumerateFiles|GetFileSystemEntries|EnumerateFileSystemEntries)\s*\(", RegexOptions.CultureInvariant);

    private static readonly Regex Declaration = new(@"\b(public|private|internal|protected|static)\b", RegexOptions.CultureInvariant);

    /// <summary>The Game-1-Godot directory (the one holding Game1.sln), walking up from the test assembly.</summary>
    public static string FindSourceRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Game1.sln"))) return dir.FullName;
        throw new InvalidOperationException("Game1.sln not found above " + AppContext.BaseDirectory);
    }

    /// <summary>Every enumeration call under <paramref name="root"/>'s src/ and scripts/ (bin and obj skipped), in
    /// ordinal file order then text order. A call inside a line comment is not a site; a method declaration is not a call.</summary>
    public static List<Site> Scan(string root)
    {
        var files = new List<(string Rel, string Text)>();
        foreach (var top in new[] { "src", "scripts" })
        {
            var dir = Path.Combine(root, top);
            if (!Directory.Exists(dir)) continue;
            foreach (var f in Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, f).Replace('\\', '/');
                if (rel.Split('/').Any(s => s.Equals("bin", StringComparison.OrdinalIgnoreCase) || s.Equals("obj", StringComparison.OrdinalIgnoreCase)))
                    continue;
                files.Add((rel, File.ReadAllText(f)));
            }
        }
        files.Sort((a, b) => string.CompareOrdinal(a.Rel, b.Rel));

        var sites = new List<Site>();
        foreach (var (rel, text) in files)
            foreach (Match m in Call.Matches(text))
            {
                var lineStart = text.LastIndexOf('\n', Math.Max(0, m.Index - 1)) + 1;
                var before = text[lineStart..m.Index];
                if (before.Contains("//", StringComparison.Ordinal)) continue;              // a comment
                if (!before.TrimEnd().EndsWith('.') && Declaration.IsMatch(before)) continue;   // a declaration
                var args = Arguments(text, m.Index + m.Length);
                var patternArgs = args.Skip(1)
                    .Where(a => !a.StartsWith("SearchOption.", StringComparison.Ordinal)
                                && !a.StartsWith("System.IO.SearchOption.", StringComparison.Ordinal)
                                && !a.Contains("EnumerationOptions", StringComparison.Ordinal))
                    .ToList();
                // A call with no pattern lists every file of its directory: it reads everything there.
                var patterns = patternArgs.Count == 0
                    ? new List<string?> { "*" }
                    : patternArgs.Select(a => Resolve(a, text, files)).ToList();
                var line = 1 + text.AsSpan(0, m.Index).Count('\n');
                sites.Add(new Site(rel, line, m.Groups[1].Value, string.Join("|", patternArgs), patterns));
            }
        return sites;
    }

    /// <summary>
    /// The audit (fact 86): a site whose every pattern resolves and can match no held name in any directory is safe by
    /// itself; any other site must be an <see cref="AuditedSite"/>. Every audited row must still name a live site. The
    /// findings are "file:line: why", in scan order, then the stale rows.
    /// </summary>
    public static List<string> Audit(IReadOnlyList<Site> sites, IReadOnlyList<AuditedSite> audited)
    {
        var findings = new List<string>();
        var used = new HashSet<AuditedSite>();
        foreach (var s in sites)
        {
            var problems = new List<string>();
            foreach (var p in s.Patterns)
            {
                if (p is null) { problems.Add("a pattern that cannot be resolved statically"); continue; }
                foreach (var held in HeldNames.Where(h => Intersect(p, h)))
                    problems.Add($"'{p}' can match {held}");
            }
            if (problems.Count == 0) continue;
            var row = audited.FirstOrDefault(a => a.File == s.File && a.Args == s.Args);
            if (row is not null) { used.Add(row); continue; }
            findings.Add($"{s.File}:{s.Line}: {s.Method}({s.Args}): {string.Join("; ", problems)}, and the site is not audited " +
                         "(add it to HeldGlobAudit.Audited with the reason its directory never holds the held files)");
        }
        foreach (var a in audited.Where(a => !used.Contains(a) && !sites.Any(s => s.File == a.File && s.Args == a.Args)))
            findings.Add($"{a.File}: the audited site {a.Args} no longer exists (remove the row, or re-audit the changed call)");
        return findings;
    }

    /// <summary>
    /// Whether two globs can match one common name (Windows file-system semantics: '*' any run, '?' one character,
    /// letters compared without case). Exact, not a sample: the product of the two patterns' automata is searched for a
    /// path that ends both, so a family glob such as <c>weapon-parts-*.json</c> is tested against EVERY chassis word at
    /// once. A plain name is a glob with no wildcard.
    /// </summary>
    public static bool Intersect(string a, string b)
    {
        var seen = new HashSet<(int, int)>();
        var todo = new Stack<(int I, int J)>();
        todo.Push((0, 0));
        while (todo.Count > 0)
        {
            var (i, j) = todo.Pop();
            if (!seen.Add((i, j))) continue;
            if (i == a.Length && j == b.Length) return true;
            // A star may match nothing.
            if (i < a.Length && a[i] == '*') todo.Push((i + 1, j));
            if (j < b.Length && b[j] == '*') todo.Push((i, j + 1));
            if (i == a.Length || j == b.Length) continue;
            // Both consume one common character. Two stars consuming together change nothing (already covered by the
            // empty moves), so only the pairs that make progress are pushed.
            var sa = a[i] == '*';
            var sb = b[j] == '*';
            if (sa && !sb) todo.Push((i, j + 1));
            else if (!sa && sb) todo.Push((i + 1, j));
            else if (!sa && !sb && (a[i] == '?' || b[j] == '?' || char.ToUpperInvariant(a[i]) == char.ToUpperInvariant(b[j])))
                todo.Push((i + 1, j + 1));
        }
        return false;
    }

    /// <summary>The call's top-level arguments, from just after its '(' to the matching ')', strings and nested
    /// parentheses respected, each trimmed with its whitespace collapsed.</summary>
    private static List<string> Arguments(string text, int start)
    {
        var args = new List<string>();
        var cur = new StringBuilder();
        var depth = 0;
        for (var k = start; k < text.Length; k++)
        {
            var c = text[k];
            if (c == '"')
            {
                var end = k + 1;
                while (end < text.Length && text[end] != '"') end += text[end] == '\\' ? 2 : 1;
                cur.Append(text, k, Math.Min(end, text.Length - 1) - k + 1);
                k = end;
                continue;
            }
            if (c is '(' or '[' or '{') depth++;
            else if (c is ')' or ']' or '}')
            {
                if (depth == 0) break;
                depth--;
            }
            else if (c == ',' && depth == 0)
            {
                args.Add(Collapse(cur.ToString()));
                cur.Clear();
                continue;
            }
            cur.Append(c);
        }
        if (cur.Length > 0 || args.Count > 0) args.Add(Collapse(cur.ToString()));
        return args;
    }

    private static string Collapse(string s) => Regex.Replace(s.Trim(), @"\s+", " ");

    /// <summary>
    /// A pattern argument's value: a string literal, a string constant (declared in the same file, else in exactly one
    /// scanned file; a qualified name reads its last segment), or a '+' concatenation of those. Null for anything else
    /// (a parameter, a local, an interpolation, a call), which the audit then requires to be audited by hand.
    /// </summary>
    private static string? Resolve(string arg, string ownText, IReadOnlyList<(string Rel, string Text)> files)
    {
        var parts = new List<string>();
        var cur = new StringBuilder();
        var inString = false;
        for (var k = 0; k < arg.Length; k++)
        {
            var c = arg[k];
            if (c == '"' && (k == 0 || arg[k - 1] != '\\')) inString = !inString;
            if (c == '+' && !inString) { parts.Add(cur.ToString().Trim()); cur.Clear(); continue; }
            cur.Append(c);
        }
        parts.Add(cur.ToString().Trim());

        var value = new StringBuilder();
        foreach (var part in parts)
        {
            if (part.Length >= 2 && part[0] == '"' && part[^1] == '"' && !part.Contains('{'))
            {
                value.Append(Regex.Unescape(part[1..^1]));
                continue;
            }
            var name = part.Split('.')[^1];
            if (!Regex.IsMatch(name, @"^[A-Za-z_][A-Za-z0-9_]*$")) return null;
            var decl = new Regex($@"\bconst\s+string\s+{name}\s*=\s*""([^""\\]*)""\s*;", RegexOptions.CultureInvariant);
            var own = decl.Match(ownText);
            if (own.Success) { value.Append(own.Groups[1].Value); continue; }
            var elsewhere = files.Select(f => decl.Match(f.Text)).Where(mm => mm.Success).Select(mm => mm.Groups[1].Value)
                                 .Distinct(StringComparer.Ordinal).ToList();
            if (elsewhere.Count != 1) return null;
            value.Append(elsewhere[0]);
        }
        return value.ToString();
    }
}

/// <summary>
/// The held API's real one-line laws (SC-WE0, applying RW's review of WE0's API, checkpoints/people/RW/RESULT.md): the key
/// law <see cref="HeldGrammar.KeyOf"/> (fix 19), a box length that refuses a word it does not know (fix 22), the kind
/// instance id (fix 13), the separate pieces' key (fix 8) and the one INK axis conversion (fix 18). Every other change
/// of that review is a record, an init-only member or a stub that throws by name, so it has no behaviour to pin yet.
///
/// WHY THEY LIVE IN THIS FILE. A merge refuses any path outside its task's globs (spec 14.1.2.2), and the WE0 window's
/// only test file is this one (owners/SC-WE0.globs); <c>HeldGrammarTests.cs</c> is WE1's, created by WE1. The class is
/// its own, so WE1 may move it there unchanged when it lands. Each case was shown red by a one-line mutation of the law
/// it pins (scratchpad/w13/appendixA/SC-WE0.md).
/// </summary>
public class HeldScaffoldLawTests
{
    /// <summary>A composed steel longsword (spec 3.9.5's sentence fixture): every grammar field set, Focus "" as the
    /// grammar path writes it (spec 4.9.1).</summary>
    private static HeldLook Composed() => new("main", "sword_1h", 2, 3, "steel", "", "hilt:-0.10", false, "sword_1h")
    {
        Grammar = 1, Form = "longsword", GripSpan = HeldGrammar.GripSpanTwo, Traits = "bleed,lifesteal", Sign = "crescent",
    };

    /// <summary>
    /// RW fix 19: the mesh text is a function of exactly the HeldKey on the grammar path. Over a base look, one change per
    /// key field, the muted flag, and a change to the fields neither reads (hand, grip, side, pose: one cached mesh
    /// whatever holds it), every pair has equal mesh text EXACTLY when it has equal keys. So a key field the mesh text
    /// drops would serve one composition for another, and a mesh field the key drops (a KeyOf that forgets Muted) would
    /// compose a villager's item unmuted under the muted key: both red here.
    /// </summary>
    [Fact]
    public void TheMeshTextIsAFunctionOfExactlyTheHeldKey()
    {
        var b = Composed();
        var cases = new List<(string Name, HeldLook Look, bool Muted)>
        {
            ("base", b, false),
            ("muted", b, true),
            ("family", b with { Family = "sword_2h" }, false),
            ("form", b with { Form = "sword" }, false),
            ("gripSpan", b with { GripSpan = HeldGrammar.GripSpanOne }, false),
            ("tier", b with { Step = 3 }, false),
            ("traits", b with { Traits = "bleed" }, false),
            ("sign", b with { Sign = "spike" }, false),
            ("material", b with { Material = "iron" }, false),
            ("style", b with { Variant = 4 }, false),
            ("hand", b with { Hand = "off", Grip = "one", AttachLeft = true, PoseClass = "offhand" }, false),
        };
        foreach (var x in cases)
            foreach (var y in cases)
            {
                var sameText = x.Look.MeshText(3, x.Muted) == y.Look.MeshText(3, y.Muted);
                var sameKey = HeldGrammar.KeyOf(x.Look, x.Muted) == HeldGrammar.KeyOf(y.Look, y.Muted);
                Assert.True(sameText == sameKey, $"{x.Name} vs {y.Name}: mesh text equal {sameText}, HeldKey equal {sameKey}");
            }
        Assert.Equal(new HeldKey("sword_1h", "longsword", "two", 2, "bleed,lifesteal", "crescent", "steel", 3, true),
                     HeldGrammar.KeyOf(b, true));
    }

    /// <summary>RW fix 19: a legacy look has no HeldKey, and a composed look with a focus is a contradiction (the focus
    /// is the sign on the grammar path); both throw rather than return a plausible key (D21).</summary>
    [Fact]
    public void KeyOfRefusesALegacyLookAndAComposedFocus()
    {
        var legacy = new HeldLook("main", "sword_1h", 2, 3, "steel", "", "one", false, "sword_1h");
        Assert.Throws<ArgumentException>(() => HeldGrammar.KeyOf(legacy, false));
        Assert.Throws<ArgumentException>(() => HeldGrammar.KeyOf(Composed() with { Focus = "fire" }, false));
    }

    /// <summary>RW fix 22: a box's length reads only the two grip span words; "" (the legacy path's), a wrong case or a
    /// typo throws instead of silently reading as one fist (a shortened two-hand grip, T74).</summary>
    [Fact]
    public void ABoxLengthRefusesAWordThatIsNotAGripSpan()
    {
        var grip = new HeldBox(0.165, 0.21, 0.034, 0.034);
        Assert.Equal(0.165, grip.L(HeldGrammar.GripSpanOne));
        Assert.Equal(0.21, grip.L(HeldGrammar.GripSpanTwo));
        foreach (var word in new[] { "", "One", "both", "2" })
            Assert.Throws<ArgumentException>(() => grip.L(word));
    }

    /// <summary>RW fix 13: the kind instance id is the part id without its index, in the spec's spelling (3.9.5), so a
    /// call's host, the chart's asset and the parts it groups name one thing.</summary>
    [Fact]
    public void APartIdIsItsKindInstanceIdAndItsIndex()
    {
        Assert.Equal("guard.quillons.r2", HeldGrammar.KindInstanceId("guard", "quillons", 2));
        Assert.Equal("guard.quillons.recurved.r3", HeldGrammar.KindInstanceId("guard", "quillons.recurved", 3));
        Assert.Equal("guard.quillons.r2.1", HeldGrammar.PartId("guard", "quillons", 2, 1));
        for (var n = 0; n < 2; n++)
            Assert.Equal(HeldGrammar.KindInstanceId("guard", "quillons", 2) + "." + n, HeldGrammar.PartId("guard", "quillons", 2, n));
    }

    /// <summary>RW fix 8: a separate piece's key is derived from the item's mesh key by one spelling (the V key's
    /// pattern), apart for every piece and every enarmes step, and the item itself, an unknown piece, a negative step and
    /// a sheath keyed by a step are refused.</summary>
    [Fact]
    public void APieceKeyIsDerivedFromTheItemKeyByOneSpelling()
    {
        var item = Composed().MeshKey(3, false);
        var other = (Composed() with { Sign = "spike" }).MeshKey(3, false);
        Assert.Equal(LookHash.Fnv1a64($"{item:x16}|piece=sheath|t=0"), HeldLook.PieceKey(item, HeldGrammar.PieceSheath, 0));
        var keys = new[]
        {
            item, other,
            HeldLook.PieceKey(item, HeldGrammar.PieceSheath, 0), HeldLook.PieceKey(other, HeldGrammar.PieceSheath, 0),
            HeldLook.PieceKey(item, HeldGrammar.PieceEnarmes, 0), HeldLook.PieceKey(item, HeldGrammar.PieceEnarmes, 1),
            HeldLook.PieceKey(item, HeldGrammar.PieceEnarmes, 2),
        };
        Assert.Equal(keys.Length, keys.Distinct().Count());
        Assert.Throws<ArgumentException>(() => HeldLook.PieceKey(item, HeldGrammar.PieceItem, 0));
        Assert.Throws<ArgumentException>(() => HeldLook.PieceKey(item, "scabbard", 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => HeldLook.PieceKey(item, HeldGrammar.PieceEnarmes, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => HeldLook.PieceKey(item, HeldGrammar.PieceSheath, 1));
    }

    /// <summary>RW fix 18, on an asymmetric fixture (s span != v span, length != wrap): along the part (HeldInk.S) becomes
    /// the chart's V x length, around it (HeldInk.V) the chart's U x wrap, or x length on an open part; a swap of the
    /// two axes or of the two scales is red.</summary>
    [Fact]
    public void AnInkRecordMapsAlongToVAndAroundToU()
    {
        var ink = new HeldInk("blank.taper.r2.0", "band", "rope", 0.10f, 0.30f, 0.60f, 0.90f, "ink.mid", 0.02f, 0.4f)
        {
            Inset = 0.004f,
        };
        var closed = HeldGrammar.ToInkRegion(ink, 0.72, 0.05);
        Assert.Equal(0.030, closed.U0, 5);
        Assert.Equal(0.045, closed.U1, 5);
        Assert.Equal(0.072, closed.V0, 5);
        Assert.Equal(0.216, closed.V1, 5);
        Assert.Equal(0.05, closed.Wrap, 5);
        Assert.Equal(0.004, closed.Inset, 5);
        Assert.Equal(("band", "rope", "ink.mid"), (closed.Kind, closed.PatternOrMotif, closed.Role));
        Assert.Equal((0.02f, 0.4f), (closed.Period, closed.Contrast));
        var open = HeldGrammar.ToInkRegion(ink, 0.72, 0);
        Assert.Equal(0.432, open.U0, 5);
        Assert.Equal(0.648, open.U1, 5);
        Assert.Equal(0.072, open.V0, 5);
        Assert.Equal(0.216, open.V1, 5);
        Assert.Equal(0.0, open.Wrap, 5);
    }
}
