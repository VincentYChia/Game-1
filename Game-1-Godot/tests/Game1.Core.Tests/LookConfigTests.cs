using System.Collections;
using System.Reflection;
using System.Text.Json.Nodes;
using Game1.Core.Content;
using Game1.Core.Looks;
using Game1.Core.Vfx;
using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// T19 for the four small people configs (people spec 3.0, 3.2, 3.4, 3.5, 3.6; D54): gear-looks.json,
/// npc-looks.json, material-palette.json and viewmodel.json. (T19's strict half - humanoid-kit.json and
/// weapon-models.json, a missing required key marking the entry invalid, a piece id defined twice - is
/// KitCatalogTests' and WeaponModelsCatalogTests', task W0d.)
///
/// What these hold, and the mutation that turns each red:
/// - F0 (C3): each built-in IS the shipped file as the build embedded it (Game1.Core.csproj), so a new row in a
///   file needs no C#. <c>XDefaultsEqualTheFile</c> holds "the embedded copy equals the file" and compares every
///   public field, recursively (edit the file without rebuilding: red; the fixtures
///   <see cref="TheEmbeddedCopyLintSeesAFileThatDiffers"/> and <see cref="TheComparerSeesOneChangedValue"/> add a
///   row or change one nested value per file and must see it); <see cref="EveryConfigIsEmbeddedAndItsBuiltInIsThatCopy"/>
///   holds the four resources and that no hand-typed table hides behind a built-in.
/// - The shipped files carry zero notices (add an unknown key to a shipped file: red).
/// - A missing file, a missing root, a broken file and a wrong-typed value are ONE warning and the built-in
///   instance - the embedded copy - and nothing throws (make LookConfigFile.Load rethrow: red).
/// - An unknown key is one notice naming its path; metadata, why and _ keys are silent at every level (make
///   LookConfigReader.IsProse drop the underscore rule: red).
/// - The rung words are the one vocabularies (add a word to rungs.rarity, or a word to weapon-fx.json
///   grades.quality alone: red; the fixture adds "mythical" and must be seen).
/// - viewmodel.json mirror: true is one notice and reads false (drop the refusal in ViewmodelConfig.Parse: red).
/// - Each rule a well-typed value can break is one notice (<see cref="ARuleBrokenIsOneNotice"/>).
/// - Revision 3 (S3): npc-looks.json's race block is in both copies (the comparer row "race.default") and its
///   source is the word race and nothing else (the row "race-source"); every worn prop is decided on every race of
///   the fixture kit (<see cref="RolePropsFitEveryRaceOnTheFixtureKit"/>: drop one from the toy's asBuilt, red).
/// </summary>
public class LookConfigTests
{
    internal static string Root => ContentPaths.TryGetContentRoot()
                                   ?? throw new InvalidOperationException("Game-1-modular content root not found");

    internal static string ShippedPath(string file) => Path.Combine(Root, "Definitions.JSON", file);

    internal static JsonObject ShippedJson(string file) => JsonNode.Parse(File.ReadAllText(ShippedPath(file)))!.AsObject();

    /// <summary>One small people config, seen through the same four doors whatever its type, so every posture
    /// test runs over all four files from one table.</summary>
    public sealed record Kind(string File, object BuiltIn, Func<string, object> Parse,
                              Func<string?, (object Config, string? Warning, IReadOnlyList<string> Notices)> Load,
                              Func<object, IReadOnlyList<string>> Notices);

    internal static readonly IReadOnlyDictionary<string, Kind> Kinds = new Dictionary<string, Kind>
    {
        ["gear"] = new(GearLooksConfig.FileName, GearLooksConfig.BuiltIn, j => GearLooksConfig.Parse(j),
                       r => GearLooksConfig.Load(r), c => ((GearLooksConfig)c).Notices),
        ["npc"] = new(NpcLooksConfig.FileName, NpcLooksConfig.BuiltIn, j => NpcLooksConfig.Parse(j),
                      r => NpcLooksConfig.Load(r), c => ((NpcLooksConfig)c).Notices),
        ["palette"] = new(MaterialPaletteConfig.FileName, MaterialPaletteConfig.BuiltIn, j => MaterialPaletteConfig.Parse(j),
                          r => MaterialPaletteConfig.Load(r), c => ((MaterialPaletteConfig)c).Notices),
        ["viewmodel"] = new(ViewmodelConfig.FileName, ViewmodelConfig.BuiltIn, j => ViewmodelConfig.Parse(j),
                            r => ViewmodelConfig.Load(r), c => ((ViewmodelConfig)c).Notices),
    };

    public static TheoryData<string> KindIds => new() { "gear", "npc", "palette", "viewmodel" };

    // ---- the file and the built-in ----------------------------------------------------------------

    /// <summary>The manifest name Game1.Core.csproj gives a file's embedded copy (its LogicalName).</summary>
    internal static string ResourceName(string file) => "Game1.Core.LookConfig." + file;

    /// <summary>The text of a file's embedded copy, read straight from Game1.Core's manifest: the same bytes
    /// <c>BuiltIn</c> parses, seen without going through the code under test.</summary>
    internal static string EmbeddedText(string file)
    {
        using var stream = typeof(GearLooksConfig).Assembly.GetManifestResourceStream(ResourceName(file))
                           ?? throw new InvalidOperationException(ResourceName(file) + " is not embedded in Game1.Core");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// F0's lint, "the embedded copy equals the file": every field of the embedded copy against the same field of
    /// <paramref name="fileJson"/>, both through the config's one parser. Compared as parsed configs, not bytes, on
    /// purpose: prose keys (metadata, why, "_") are never read, so a prose edit made after the last build changes
    /// nothing a player or a fallback could see. Empty is green; each line names the field that drifted.
    /// </summary>
    internal static List<string> EmbeddedDiff(Kind k, string fileJson)
        => ConfigDiff.Of(k.Parse(EmbeddedText(k.File)), k.Parse(fileJson));

    private static void AssertDefaultsEqualTheFile(Kind k)
    {
        // F0: the embedded copy (the built-in's source) equals the shipped file. Red when the file was edited after
        // the assembly was built, or when the build embedded some other file: either way the fallback a broken
        // content root would draw is no longer the file.
        Assert.Empty(EmbeddedDiff(k, File.ReadAllText(ShippedPath(k.File))));
        // Parse the file directly as well as through Load: Load answers the built-in on ANY failure, so a broken
        // file would make "Load equals BuiltIn" pass for the wrong reason. Parse throws instead.
        var parsed = k.Parse(File.ReadAllText(ShippedPath(k.File)));
        Assert.Empty(ConfigDiff.Of(k.BuiltIn, parsed));
        Assert.Empty(k.Notices(parsed));

        var (loaded, warning, notices) = k.Load(Root);
        Assert.Null(warning);
        Assert.NotSame(k.BuiltIn, loaded);   // the file was read, not the fallback
        Assert.Empty(ConfigDiff.Of(k.BuiltIn, loaded));
        Assert.Empty(notices);               // zero notices on the shipped file (done-when)
        Assert.Empty(k.Notices(k.BuiltIn));
    }

    [Fact] public void GearLooksDefaultsEqualTheFile() => AssertDefaultsEqualTheFile(Kinds["gear"]);
    [Fact] public void NpcLooksDefaultsEqualTheFile() => AssertDefaultsEqualTheFile(Kinds["npc"]);
    [Fact] public void MaterialPaletteDefaultsEqualTheFile() => AssertDefaultsEqualTheFile(Kinds["palette"]);
    [Fact] public void ViewmodelDefaultsEqualTheFile() => AssertDefaultsEqualTheFile(Kinds["viewmodel"]);

    /// <summary>
    /// F0: Game1.Core embeds exactly the four people configs, and each built-in IS its embedded copy parsed (no
    /// hand-typed table left to differ from it). Mutation: drop one EmbeddedResource line from Game1.Core.csproj
    /// (red: the name is missing, and that config's BuiltIn throws), or put a hand-typed table back behind BuiltIn
    /// and change one value in it (red: the diff names it).
    /// </summary>
    [Fact]
    public void EveryConfigIsEmbeddedAndItsBuiltInIsThatCopy()
    {
        var names = typeof(GearLooksConfig).Assembly.GetManifestResourceNames()
                                           .Where(n => n.StartsWith("Game1.Core.LookConfig.", StringComparison.Ordinal))
                                           .OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(Kinds.Values.Select(k => ResourceName(k.File)).OrderBy(n => n, StringComparer.Ordinal), names);
        foreach (var (id, k) in Kinds)
        {
            var diffs = ConfigDiff.Of(k.Parse(EmbeddedText(k.File)), k.BuiltIn);
            Assert.True(diffs.Count == 0, id + ": " + string.Join("; ", diffs));
        }
    }

    /// <summary>
    /// F0's fixture: the embedded-copy lint FAILS when the file and the copy differ. Each row edits the shipped file
    /// in memory the way a data drill would - a new row with no C# (as C3's probe added a toolSubtypes.shovel row and a
    /// materials.etherion row) or one changed value - and the lint must name exactly that field. A lint that
    /// compared the copy with itself, or skipped keyed tables, would pass all of these. The new row is named
    /// f0_fixture_row, a word no data drill will ship, so repeating the probe in the file leaves this green.
    /// </summary>
    [Theory]
    [InlineData("gear", "toolSubtypes", "f0_fixture_row", "ToolSubtypes[f0_fixture_row]: absent vs present")]
    [InlineData("palette", "materials", "f0_fixture_row", "Materials[f0_fixture_row]: absent vs present")]
    [InlineData("viewmodel", "offhand", "f0_fixture_row", "Offhand[f0_fixture_row]: absent vs present")]
    [InlineData("npc", "gestures.work", "f0_fixture_row", "Gestures.Work[f0_fixture_row]: absent vs present")]
    [InlineData("gear", "", "flairTiming.humHz", "FlairTiming.HumHz:")]
    [InlineData("npc", "", "tint.value", "Tint.Value:")]
    public void TheEmbeddedCopyLintSeesAFileThatDiffers(string kind, string table, string row, string expected)
    {
        var k = Kinds[kind];
        var json = ShippedJson(k.File);
        if (table.Length == 0)
        {
            Mutate(json, row);
        }
        else
        {
            JsonNode t = json;
            foreach (var part in table.Split('.')) t = t[part]!;
            // A row of the same shape as the table's first row (a copy), so the edit is well typed and must be SEEN.
            var first = t.AsObject().First(kv => !kv.Key.StartsWith('_')).Value!;
            t.AsObject()[row] = first.DeepClone();
        }
        Assert.StartsWith(expected, Assert.Single(EmbeddedDiff(k, json.ToJsonString())));
    }

    /// <summary>The fixture that shows the defaults tests can fail: one value changed deep in each file is a
    /// named difference. A comparer that skipped nested records or dictionaries would pass a wrong default.</summary>
    [Theory]
    [InlineData("gear", "flairTiming.humHz", "FlairTiming.HumHz")]
    [InlineData("gear", "channels[10].partner", "Channels[10].Partner")]
    [InlineData("gear", "channels[24].source", "Channels[24].Source")]
    [InlineData("npc", "race.default", "Race.Default")]
    [InlineData("npc", "presets.guard.slots.chestplate.step", "Presets[guard].Slots[chestplate].Step")]
    [InlineData("npc", "tint.value", "Tint.Value")]
    [InlineData("palette", "materials.steel.hex", "Materials[steel].Hex")]
    [InlineData("viewmodel", "poses.bow.drawLength", "Poses[bow].Numbers[drawLength]")]
    [InlineData("viewmodel", "anchors[2].hand", "Anchors[2].Hand.Z")]
    public void TheComparerSeesOneChangedValue(string kind, string jsonPath, string expectedDiffPath)
    {
        var k = Kinds[kind];
        var json = ShippedJson(k.File);
        Mutate(json, jsonPath);
        var diffs = ConfigDiff.Of(k.BuiltIn, k.Parse(json.ToJsonString()));
        var d = Assert.Single(diffs);
        Assert.StartsWith(expectedDiffPath + ":", d);
    }

    /// <summary>A deterministic, well-typed edit of the value at a dotted path: a whole number grows by 1, any
    /// other number by 1%; a "#RRGGBB" colour flips its last digit; another string gains a suffix; an array of
    /// three numbers moves its last one by 0.01. Well-typed, so the edit is parsed and must be SEEN, not thrown.</summary>
    private static void Mutate(JsonObject root, string path)
    {
        JsonNode parent = root;
        var parts = path.Split('.');
        for (var i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            int? index = null;
            var b = part.IndexOf('[');
            if (b >= 0)
            {
                index = int.Parse(part[(b + 1)..^1]);
                part = part[..b];
            }
            var last = i == parts.Length - 1;
            var node = parent[part];
            if (index is { } ix)
            {
                if (last)
                {
                    parent[part]![ix] = Nudge(node![ix]);
                    return;
                }
                parent = node![ix]!;
                continue;
            }
            if (last)
            {
                parent.AsObject()[part] = Nudge(node);
                return;
            }
            parent = node!;
        }
    }

    private static JsonNode? Nudge(JsonNode? n) => n switch
    {
        JsonArray a => new JsonArray(a[0]!.DeepClone(), a[1]!.DeepClone(), JsonValue.Create(a[2]!.GetValue<double>() + 0.01)),
        JsonValue v when v.TryGetValue<string>(out var s) && s.Length == 7 && s[0] == '#'
            => JsonValue.Create(s[..6] + (s[6] == '0' ? '1' : '0')),
        JsonValue v when v.TryGetValue<string>(out var s) => JsonValue.Create(s + "_changed"),
        JsonValue v when v.GetValue<double>() is var x && x == Math.Floor(x) => JsonValue.Create(x + 1),
        JsonValue v => JsonValue.Create(v.GetValue<double>() * 1.01),
        _ => throw new InvalidOperationException("cannot nudge " + n),
    };

    // ---- the load posture ---------------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(KindIds))]
    public void AMissingOrBrokenFileIsOneWarningAndTheBuiltIn(string kind)
    {
        var k = Kinds[kind];
        var dir = Path.Combine(Path.GetTempPath(), "lookcfg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "Definitions.JSON"));
        try
        {
            void AssertFallback(string? root, string why)
            {
                var (cfg, warning, notices) = k.Load(root);
                Assert.Same(k.BuiltIn, cfg);
                // F0: the fallback IS the embedded copy of the shipped file, and the warning says so.
                Assert.Empty(ConfigDiff.Of(k.Parse(EmbeddedText(k.File)), cfg));
                Assert.False(string.IsNullOrWhiteSpace(warning), why + ": no warning");
                Assert.Contains("embedded copy", warning!);
                Assert.DoesNotContain("\n", warning!);   // ONE warning, one line
                Assert.Empty(notices);
            }

            AssertFallback(null, "no content root");
            AssertFallback(dir, "missing file");
            AssertFallback(Path.Combine(dir, "no-such-root"), "missing root directory");

            var file = Path.Combine(dir, "Definitions.JSON", k.File);
            File.WriteAllText(file, "{ \"this is\": not json");
            AssertFallback(dir, "unparseable file");

            // A wrong JSON type is a broken file: Parse names the path, Load falls back.
            var json = ShippedJson(k.File);
            var firstSetting = json.First(kv => kv.Key != "metadata").Key;
            json[firstSetting] = "a string where a table belongs";
            var e = Assert.Throws<FormatException>(() => k.Parse(json.ToJsonString()));
            Assert.Contains(k.File + " " + firstSetting + ":", e.Message);
            File.WriteAllText(file, json.ToJsonString());
            AssertFallback(dir, "wrong type");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>One unknown key at a nested level is one notice naming its full path; prose keys (metadata, why,
    /// any key starting with an underscore) at the root and nested are silent, and change nothing.</summary>
    [Theory]
    [InlineData("gear", "glint")]
    [InlineData("npc", "muted")]
    [InlineData("palette", "flair")]
    [InlineData("viewmodel", "crosshair")]
    public void UnknownKeysAreOneNoticeProseKeysAreSilent(string kind, string nested)
    {
        var k = Kinds[kind];
        var json = ShippedJson(k.File);
        json["why"] = "prose at the root";
        json["_notes"] = "underscore prose at the root";
        var o = json[nested]!.AsObject();
        o["why"] = "prose, nested";
        o["_tuned"] = "W2c, 2026-10-04: underscore prose, nested";
        o["metadata"] = new JsonObject { ["note"] = "a prose object, nested" };

        var silent = k.Parse(json.ToJsonString());
        Assert.Empty(k.Notices(silent));
        Assert.Empty(ConfigDiff.Of(k.BuiltIn, silent));

        o["colour"] = "red";
        var notice = Assert.Single(k.Notices(k.Parse(json.ToJsonString())));
        Assert.StartsWith(nested + ".colour: unknown key", notice);
    }

    /// <summary>A missing setting takes its built-in value with one notice: deleting a line changes nothing
    /// but the notice.</summary>
    [Theory]
    [InlineData("gear", "notch", "notch: missing")]
    [InlineData("npc", "fallbackRole", "fallbackRole: missing")]
    [InlineData("palette", "emblemValue", "emblemValue: missing")]
    [InlineData("viewmodel", "toolHoldMs", "toolHoldMs: missing")]
    public void AMissingSettingIsTheBuiltInAndOneNotice(string kind, string key, string expected)
    {
        var k = Kinds[kind];
        var json = ShippedJson(k.File);
        Assert.True(json.Remove(key));
        var cfg = k.Parse(json.ToJsonString());
        Assert.StartsWith(expected, Assert.Single(k.Notices(cfg)));
        Assert.Empty(ConfigDiff.Of(k.BuiltIn, cfg).Where(d => !d.StartsWith("Notices", StringComparison.Ordinal)));
    }

    // ---- the vocabularies ---------------------------------------------------------------------------

    /// <summary>Why the rung words cannot drift from the vocabularies they ladder: an empty list is green.</summary>
    internal static List<string> VocabularyGaps(GearLooksConfig gear, IEnumerable<string> qualityWords)
    {
        var gaps = new List<string>();
        var rarity = gear.Rungs.Rarity.Keys.OrderBy(w => w, StringComparer.Ordinal).ToArray();
        var words = Rarity.Words.OrderBy(w => w, StringComparer.Ordinal).ToArray();
        if (!rarity.SequenceEqual(words))
            gaps.Add($"rungs.rarity [{string.Join(",", rarity)}] is not Rarity.Words [{string.Join(",", words)}]");
        foreach (var (word, rung) in gear.Rungs.Rarity)
            if (rung != Math.Min(Rarity.Rank(word), 4))
                gaps.Add($"rungs.rarity.{word} = {rung}, not min(Rarity.Rank, 4)");
        var quality = gear.Rungs.Quality.Keys.OrderBy(w => w, StringComparer.Ordinal).ToArray();
        var qWords = qualityWords.OrderBy(w => w, StringComparer.Ordinal).ToArray();
        if (!quality.SequenceEqual(qWords))
            gaps.Add($"rungs.quality [{string.Join(",", quality)}] is not weapon-fx grades.quality [{string.Join(",", qWords)}]");
        return gaps;
    }

    [Fact]
    public void RungWordsAreTheOneVocabulary()
    {
        // weapon-fx.json is read through its own loader, so the quality words compared are the ones the game uses.
        var fx = WeaponFxConfig.Load(Root);
        var shipped = GearLooksConfig.Load(Root).Config;
        Assert.Empty(VocabularyGaps(shipped, fx.Quality.Keys));
        Assert.Empty(VocabularyGaps(GearLooksConfig.BuiltIn, WeaponFxConfig.BuiltIn.Quality.Keys));

        // D58's points table matches RewardCalculator.QualityTier's thresholds (fact 68): 0, 25, 50, 75, 90.
        Assert.Equal(new[] { (0, 0), (25, 1), (50, 2), (75, 3), (90, 4) },
                     shipped.Rungs.QualityBands.Select(b => (b.Points, b.Rung)).ToArray());

        // The fixture: a third rarity spelling put in the rung table instead of rarityAliases must be seen,
        // and so must a quality word weapon-fx.json does not know.
        var json = ShippedJson(GearLooksConfig.FileName);
        json["rungs"]!["rarity"]!["mythical"] = 4;
        json["rungs"]!["quality"]!["Exquisite"] = 4;
        var bad = GearLooksConfig.Parse(json.ToJsonString());
        var gaps = VocabularyGaps(bad, fx.Quality.Keys);
        Assert.Contains(gaps, g => g.Contains("mythical"));
        Assert.Contains(gaps, g => g.Contains("Exquisite"));
        Assert.Contains(bad.Notices, n => n.StartsWith("rungs.rarity.mythical: not a Rarity.Words word"));
    }

    // ---- viewmodel.json mirror (D13) ----------------------------------------------------------------

    [Fact]
    public void MirrorTrueIsOneNoticeAndReadsFalse()
    {
        var json = ShippedJson(ViewmodelConfig.FileName);
        json["mirror"] = true;
        var cfg = ViewmodelConfig.Parse(json.ToJsonString());
        Assert.False(cfg.Mirror);
        Assert.StartsWith("mirror: true is reserved", Assert.Single(cfg.Notices));
        Assert.False(ViewmodelConfig.Load(Root).Config.Mirror);
    }

    // ---- rules a well-typed value can break ---------------------------------------------------------

    /// <summary>Each rule the loaders check beyond types is one notice naming the key, and the shipped files
    /// break none of them (the defaults tests). One row per rule.</summary>
    [Theory]
    [InlineData("gear", "rarity-rung", "rungs.rarity.epic: rung 4 is not min(Rarity.Rank, 4) = 3")]
    [InlineData("gear", "rarity-missing", "rungs.rarity.mythic: missing")]
    [InlineData("gear", "bands-fall", "rungs.qualityBands[2]: thresholds must start at 0 and rise")]
    [InlineData("gear", "glyph-dup", "glyphs: Chevron is used by damage_multiplier, slow")]
    [InlineData("gear", "glyph-miss", "glyphMiss: Orb is also an enchantment's glyph")]
    [InlineData("gear", "slot-code", "slotCodes: code 1 is shared by helmet, chestplate")]
    [InlineData("gear", "echo", "glint.echoRung: 2 is below minRung 3")]
    [InlineData("npc", "source", "roleRules[0].source: \"nickname\" is not one of")]
    [InlineData("npc", "order", "roleRules[4].order: \"file\" is not ordinal")]
    [InlineData("npc", "role", "roleRules[1].map.Scholar: role \"sage\" has no preset")]
    [InlineData("npc", "fallback", "fallbackRole: \"nobody\" has no preset")]
    [InlineData("npc", "same", "presets.crowd.same: \"ghost\" is not a preset of its own, so role \"crowd\" wears the fallback role's preset")]
    [InlineData("npc", "gesture", "gestures.work.farmer: \"dig\" is not one of gestures.words")]
    [InlineData("npc", "emblem", "emblems.shapes: \"circle\" is listed 2 times")]
    [InlineData("npc", "variation", "variation.head: \"weighted\" is not uniform")]
    [InlineData("npc", "muted", "muted.maxSaturation: 1.5 is outside [0, 1]")]
    [InlineData("npc", "variants", "presets.farmer.variants: 0 is below 1, using 1")]
    [InlineData("npc", "race-source", "race.source: \"nickname\" is not race, the one field a villager's race may come from")]
    [InlineData("palette", "unknown", "materials.unknown: missing")]
    [InlineData("palette", "trim", "trimValue: 1.2 is outside (0, 1]")]
    [InlineData("palette", "band", "valueBands.FEET: 0 is not > 0")]
    [InlineData("viewmodel", "fov", "fov: the default 130 must lie in [minH, maxH]")]
    [InlineData("viewmodel", "anchors", "anchors[3].fovH: 90 does not rise, using the built-in table")]
    [InlineData("viewmodel", "dryrun", "capture.dryRunEnv: PEOPLE_SHOT_SET is not in automationEnv")]
    [InlineData("viewmodel", "otherenv", "capture.otherEnv: COMBAT_TRACE is also in automationEnv")]
    [InlineData("viewmodel", "ribbon", "ribbon.drawHeightFirst: 1.4 is above maxFirst 1.35")]
    [InlineData("viewmodel", "pitch", "strikePitch: min 30 is above max 25")]
    [InlineData("viewmodel", "ref", "poses.toolSwing.windup: \"tool.gatherSideways\" names no pose class or keyframe")]
    public void ARuleBrokenIsOneNotice(string kind, string rule, string expected)
    {
        var k = Kinds[kind];
        var j = ShippedJson(k.File);
        switch (kind + "/" + rule)
        {
            case "gear/rarity-rung": j["rungs"]!["rarity"]!["epic"] = 4; break;
            case "gear/rarity-missing": j["rungs"]!["rarity"]!.AsObject().Remove("mythic"); break;
            case "gear/bands-fall": j["rungs"]!["qualityBands"]![2] = new JsonArray(20, 2); break;
            case "gear/glyph-dup": j["glyphs"]!["slow"] = "Chevron"; break;
            case "gear/glyph-miss": j["glyphMiss"] = "Orb"; break;
            case "gear/slot-code": j["slotCodes"]!["chestplate"] = 1; break;
            case "gear/echo": j["glint"]!["echoRung"] = 2; break;
            case "npc/source": j["roleRules"]![0]!["source"] = "nickname"; break;
            case "npc/order": j["roleRules"]![4]!["order"] = "file"; break;
            case "npc/role": j["roleRules"]![1]!["map"]!["Scholar"] = "sage"; break;
            case "npc/fallback": j["fallbackRole"] = "nobody"; break;
            case "npc/same": j["presets"]!["crowd"]!["same"] = "ghost"; break;
            case "npc/gesture": j["gestures"]!["work"]!["farmer"] = "dig"; break;
            case "npc/emblem": j["emblems"]!["shapes"]![7] = "circle"; break;
            case "npc/variation": j["variation"]!["head"] = "weighted"; break;
            case "npc/muted": j["muted"]!["maxSaturation"] = 1.5; break;
            case "npc/variants": j["presets"]!["farmer"]!["variants"] = 0; break;
            case "npc/race-source": j["race"]!["source"] = "nickname"; break;
            case "palette/unknown": j["materials"]!.AsObject().Remove("unknown"); break;
            case "palette/trim": j["trimValue"] = 1.2; break;
            case "palette/band": j["valueBands"]!["FEET"] = 0; break;
            case "viewmodel/fov": j["fov"]!["defaultH"] = 130; break;
            case "viewmodel/anchors": j["anchors"]![3]!["fovH"] = 90; break;
            case "viewmodel/dryrun": j["capture"]!["dryRunEnv"]!.AsArray().Add("PEOPLE_SHOT_SET"); break;
            case "viewmodel/otherenv": j["capture"]!["otherEnv"]!.AsArray().Add("COMBAT_TRACE"); break;
            case "viewmodel/ribbon": j["ribbon"]!["drawHeightFirst"] = 1.4; break;
            case "viewmodel/pitch": j["strikePitch"]!["min"] = 30; break;
            case "viewmodel/ref": j["poses"]!["toolSwing"]!["windup"] = "tool.gatherSideways"; break;
            default: throw new InvalidOperationException(kind + "/" + rule);
        }
        Assert.StartsWith(expected, Assert.Single(k.Notices(k.Parse(j.ToJsonString()))));
    }

    /// <summary>The worn props of npc-looks.json: every prop a role preset wears on a visual slot (BACK, HEAD,
    /// TORSO), never a held one (main, off), which is a separate node in tiles and the same on every race (O17).</summary>
    internal static IReadOnlyList<string> WornProps(NpcLooksConfig npc)
        => npc.Presets.Values.SelectMany(p => p.Props).Where(kv => kv.Key is not ("main" or "off")).Select(kv => kv.Value)
              .Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray();

    /// <summary>
    /// Revision 3 (spec 3.1.12, RV3R-2), RolePropsFitEveryRace's fixture half: every worn prop npc-looks.json ships
    /// is, on every race of S1a's fixture kit but Planoman, either a fit.replace key or listed in fit.asBuilt, so the
    /// next role prop is decided per race before it ships, never discovered on a crest. The worn props are read from
    /// the shipped file (a prop added to a preset turns this red until each race decides it); the fixture with one
    /// prop dropped from the toy's asBuilt must be red, naming the race and the prop. The shipped races' half is
    /// RaceBaseTests' (S4, once S7c writes them).
    /// </summary>
    [Fact]
    public void RolePropsFitEveryRaceOnTheFixtureKit()
    {
        var props = WornProps(NpcLooksConfig.Load(Root).Config);
        Assert.Equal(new[] { "prop.apron", "prop.pack", "prop.softcap", "prop.strawhat" }, props);
        var json = JsonNode.Parse(File.ReadAllText(KitCatalogTests.FixturePath("humanoid-kit-races.json")))!.AsObject();
        Assert.Empty(KitLints.RolePropsFitEveryRace(KitCatalog.Parse(json.ToJsonString()), props));

        var asBuilt = json["races"]!["toy"]!["fit"]!["asBuilt"]!.AsArray();
        asBuilt.Remove(asBuilt.Single(n => n!.GetValue<string>() == "prop.apron"));
        var missing = KitLints.RolePropsFitEveryRace(KitCatalog.Parse(json.ToJsonString()), props);
        Assert.Contains(Assert.Single(missing), new[] { "races.toy.fit: worn prop 'prop.apron' is neither replaced nor asBuilt; decide it on this race before it ships (spec 3.1.12)" });
    }

    /// <summary>The copy rule of npc-looks.json presets: crowd is resident's preset with Same set, so the look
    /// functions read it like any other and a sheet can still leave it out of the distinctness rows (T2).</summary>
    [Fact]
    public void SamePresetIsACopyThatSaysSo()
    {
        var npc = NpcLooksConfig.Load(Root).Config;
        var crowd = npc.Presets["crowd"];
        Assert.Equal("resident", crowd.Same);
        Assert.Empty(ConfigDiff.Of(npc.Presets["resident"] with { Same = "resident" }, crowd));
        Assert.All(npc.Presets.Where(p => p.Key != "crowd"), p => Assert.Null(p.Value.Same));
    }
}

/// <summary>
/// T24 (people spec 11.2, ViewmodelConfigTests): the FOV conversion and the anchor table. It lives in this file
/// because task W0c's row names LookConfigTests.cs and MaterialPaletteTests.cs as its only test files; the class
/// keeps the name section 11 gives it.
///
/// Mutation that turns it red: drop the degrees-to-radians conversion in ViewmodelConfig.VerticalFov, or divide
/// by an aspect other than fov.referenceAspect. The in-test fixture (a config at 16:10) shows the typed numbers
/// can tell one aspect from another.
/// </summary>
public class ViewmodelConfigTests
{
    private static ViewmodelConfig Shipped => ViewmodelConfig.Load(LookConfigTests.Root).Config;

    [Theory]
    [InlineData(60, 35.98)]
    [InlineData(90, 58.72)]
    [InlineData(120, 88.51)]
    public void VerticalFovIsTheSixteenNineConversion(double h, double v)
    {
        Assert.InRange(Shipped.VerticalFov(h), v - 0.01, v + 0.01);
        Assert.InRange(ViewmodelConfig.BuiltIn.VerticalFov(h), v - 0.01, v + 0.01);
    }

    [Fact]
    public void TheFixtureAspectIsSeen()
    {
        var json = LookConfigTests.ShippedJson(ViewmodelConfig.FileName);
        json["fov"]!["referenceAspect"] = 1.6;   // 16:10: a slider defined at the wrong aspect
        var wrong = ViewmodelConfig.Parse(json.ToJsonString());
        Assert.False(Math.Abs(wrong.VerticalFov(90) - 58.72) <= 0.01);
    }

    [Fact]
    public void AnchorsInterpolateLinearlyInHorizontalFov()
    {
        var cfg = Shipped;
        var r75 = cfg.Anchors.Single(a => a.FovH == 75);
        var r90 = cfg.Anchors.Single(a => a.FovH == 90);
        var (rig, hand) = cfg.AnchorAt(82.5);
        AssertNear(Mid(r75.Rig, r90.Rig), rig);
        AssertNear(Mid(r75.Hand, r90.Hand), hand);
        // On a row, the row itself.
        foreach (var row in cfg.Anchors)
        {
            var (rr, hh) = cfg.AnchorAt(row.FovH);
            AssertNear(row.Rig, rr);
            AssertNear(row.Hand, hh);
        }
    }

    [Fact]
    public void OutOfRangeValuesClamp()
    {
        var cfg = Shipped;
        Assert.Equal(cfg.VerticalFov(60), cfg.VerticalFov(30));
        Assert.Equal(cfg.VerticalFov(120), cfg.VerticalFov(150));
        Assert.Equal(60, cfg.ClampFovH(-5));
        Assert.Equal(120, cfg.ClampFovH(500));
        var first = cfg.Anchors[0];
        var last = cfg.Anchors[^1];
        Assert.Equal((first.Rig, first.Hand), cfg.AnchorAt(40));
        Assert.Equal((last.Rig, last.Hand), cfg.AnchorAt(130));
    }

    [Fact]
    public void CapsuleModeReadsNinetyTwo()
    {
        var cfg = Shipped;
        Assert.Equal(92, cfg.FirstFovV(meshMode: false, 90));
        Assert.Equal(92, cfg.FirstFovV(meshMode: false, 60));   // the slider does nothing in capsule mode (D3, D61)
        Assert.Equal(cfg.VerticalFov(105), cfg.FirstFovV(meshMode: true, 105));
        Assert.Equal(72, cfg.Fov.ThirdPersonV);
    }

    private static LookVec3 Mid(LookVec3 a, LookVec3 b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2, (a.Z + b.Z) / 2);

    private static void AssertNear(LookVec3 expected, LookVec3 actual)
    {
        Assert.InRange(actual.X, expected.X - 1e-12, expected.X + 1e-12);
        Assert.InRange(actual.Y, expected.Y - 1e-12, expected.Y + 1e-12);
        Assert.InRange(actual.Z, expected.Z - 1e-12, expected.Z + 1e-12);
    }
}

/// <summary>
/// A field-for-field comparison of two config objects: every public instance property, recursively; keyed
/// tables by key (order-free, since a dictionary has no order a reader may rely on); lists in order; numbers
/// exactly (the built-in literal and the parsed JSON number are the same double). Each difference is one line
/// "<path>: <a> vs <b>", so a red defaults test names the field.
/// </summary>
internal static class ConfigDiff
{
    public static List<string> Of(object? a, object? b)
    {
        var diffs = new List<string>();
        Walk(a, b, "", diffs);
        return diffs;
    }

    private static string Show(object? o) => o switch
    {
        null => "null",
        string s => "\"" + s + "\"",
        IFormattable f => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
        _ => o.ToString() ?? "?",
    };

    private static string Join(string path, string member) => path.Length == 0 ? member : path + "." + member;

    private static void Walk(object? a, object? b, string path, List<string> diffs)
    {
        if (a is null || b is null)
        {
            if (!(a is null && b is null)) diffs.Add($"{path}: {Show(a)} vs {Show(b)}");
            return;
        }
        var t = a.GetType();
        if (a is string || t.IsPrimitive || t.IsEnum || a is decimal)
        {
            if (!a.Equals(b)) diffs.Add($"{path}: {Show(a)} vs {Show(b)}");
            return;
        }
        if (a is IDictionary da)
        {
            if (b is not IDictionary db)
            {
                diffs.Add($"{path}: a table vs {b.GetType().Name}");
                return;
            }
            var keysA = da.Keys.Cast<object>().Select(k => k.ToString()!).ToHashSet(StringComparer.Ordinal);
            var keysB = db.Keys.Cast<object>().Select(k => k.ToString()!).ToHashSet(StringComparer.Ordinal);
            foreach (var k in keysA.Union(keysB).OrderBy(k => k, StringComparer.Ordinal))
            {
                if (!keysA.Contains(k) || !keysB.Contains(k))
                {
                    diffs.Add($"{path}[{k}]: {(keysA.Contains(k) ? "present" : "absent")} vs {(keysB.Contains(k) ? "present" : "absent")}");
                    continue;
                }
                Walk(da[KeyOf(da, k)], db[KeyOf(db, k)], $"{path}[{k}]", diffs);
            }
            return;
        }
        if (a is IEnumerable ea)
        {
            if (b is not IEnumerable eb || b is string)
            {
                diffs.Add($"{path}: a list vs {b.GetType().Name}");
                return;
            }
            var la = ea.Cast<object?>().ToList();
            var lb = eb.Cast<object?>().ToList();
            if (la.Count != lb.Count) diffs.Add($"{path}: {la.Count} entries vs {lb.Count}");
            for (var i = 0; i < Math.Min(la.Count, lb.Count); i++) Walk(la[i], lb[i], $"{path}[{i}]", diffs);
            return;
        }
        if (t != b.GetType())
        {
            diffs.Add($"{path}: {t.Name} vs {b.GetType().Name}");
            return;
        }
        var props = t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                     .Where(p => p.GetIndexParameters().Length == 0)
                     .OrderBy(p => p.Name, StringComparer.Ordinal);
        foreach (var p in props) Walk(p.GetValue(a), p.GetValue(b), Join(path, p.Name), diffs);
    }

    private static object KeyOf(IDictionary d, string key) => d.Keys.Cast<object>().First(k => k.ToString() == key);
}
