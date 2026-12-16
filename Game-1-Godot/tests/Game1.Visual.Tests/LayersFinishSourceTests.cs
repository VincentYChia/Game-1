using System.Text.RegularExpressions;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// CT-5, HELD BY THE LAB'S TEXT (PLAN_DELTA row CT-5; audit Stage 3 S3-001 and S3-006; request CT-2-1).
///
/// WHY. The lab's layered draw path made each figure's detail material itself, as a copy of PersonBody's material rule,
/// and when CR5 gave PersonBody's rule the look's worn finish the copy did not follow: every layered figure the lab drew
/// bound the identity finish, so no picture of the new system ever showed its finish (S3-001), and no record could say so
/// (S3-006). And the `layers` filter could narrow by people (CT-2) but not by tier or slot, so a per-race T1-against-T4
/// pass drew every tier (CT-2-1). PeopleLab is engine-bound and linked into no test project, so, like
/// <see cref="CatalogPathSourceTests"/> and <see cref="PeopleHookSourceTests"/>, this reads the armor partial (and
/// PersonBody, the reference) AS TEXT, comments stripped, and holds the rules a refactor could quietly undo:
///   1. the layered figure's material binds the finish built by WornFinishBuilder.BuildWornFinish, on the same palette
///      argument PersonBody.DetailMaterialFor passes (so the lab draws what the game would), and every detail material
///      the armor partial makes passes a finish;
///   2. the figure's record carries the bound finish (shader.finish), and the record attributes the slot's material by
///      asking the builder itself, never by a copy of its selection rule (the copy is what drifted in S3-001);
///   3. the filter's tier tokens drive the strips' tier loops (both the per-slot and the head-to-toe figures), and its
///      pair tokens narrow the per-slot list and, named alone, skip the head-to-toe figures.
/// The capture runs (the records' finish fields, the per-race T1/T4 pass, the unchanged no-token run, the refusals) are
/// the row's evidence for behaviour: they need the renderer.
///
/// HOW IT FAILS: <see cref="TheChecksSeeTheirMutations"/> undoes each rule in memory, on every run, and asserts each
/// check turns red.
/// </summary>
public class LayersFinishSourceTests
{
    private static string ArmorPath => Path.Combine(BodyTestGates.GodotRoot, "scripts", "tools", "PeopleLab.Armor.cs");
    private static string PersonBodyPath => Path.Combine(BodyTestGates.GodotRoot, "scripts", "people", "godot", "PersonBody.cs");

    private const string Upload = "private void Upload(";
    private const string Capture = "private async Task<LayeredBuild?> CaptureLayered(";
    private const string Record = "private static JsonObject FinishRecord(";
    private const string Stage = "private async Task<IReadOnlyList<string>> LayersStage(";
    private const string GameRule = "private static ShaderMaterial? DetailMaterialFor(";

    /// <summary>The palette argument a call `WornFinishBuilder.BuildWornFinish(&lt;look&gt;, &lt;palette&gt;)` passes, or null.</summary>
    private static string? PaletteArg(string body)
    {
        var m = Regex.Match(body, @"WornFinishBuilder\.BuildWornFinish\(\s*[\w.]+\s*,\s*([^)]*)\)");
        return m.Success ? Regex.Replace(m.Groups[1].Value, @"\s+", "") : null;
    }

    /// <summary>Rules 1 to 3's problems in the armor partial's code, against PersonBody's (both comments stripped).</summary>
    internal static List<string> Problems(string armor, string personBody)
    {
        var problems = new List<string>();
        var upload = PeopleHookSourceTests.MethodBody(armor, Upload);
        if (upload.Length == 0) return new List<string> { "no Upload in PeopleLab.Armor.cs" };
        var game = PeopleHookSourceTests.MethodBody(personBody, GameRule);
        if (game.Length == 0) return new List<string> { "no DetailMaterialFor in PersonBody.cs (the reference moved)" };
        // Rule 1: the same builder on the same palette as the game, and the material handed it.
        var labPalette = PaletteArg(upload);
        var gamePalette = PaletteArg(game);
        if (labPalette is null) problems.Add("rule 1: Upload does not build the look's finish with WornFinishBuilder.BuildWornFinish");
        else if (labPalette != gamePalette)
            problems.Add($"rule 1: Upload builds the finish on palette '{labPalette}', PersonBody on '{gamePalette}'");
        if (!Regex.IsMatch(upload, @"b\.Finish\s*=\s*WornFinishBuilder\.BuildWornFinish\(\s*b\.Look\s*,"))
            problems.Add("rule 1: the finish is not built from the figure's own look onto the build (b.Finish = ...BuildWornFinish(b.Look, ...))");
        var calls = Regex.Matches(armor, @"PeopleShaders\.DetailInstance\(([^;]*);");
        if (calls.Count == 0) problems.Add("rule 1: the armor partial makes no detail material");
        foreach (Match c in calls)
            if (!Regex.IsMatch(c.Groups[1].Value, @"\bfinish:\s*b\.Finish\b"))
                problems.Add($"rule 1: a detail material made without the look's finish: DetailInstance({c.Groups[1].Value.Trim()}");
        // Rule 2: the record carries the bound finish, attributed by the builder itself.
        var capture = PeopleHookSourceTests.MethodBody(armor, Capture);
        if (!Regex.IsMatch(capture, @"shader\[""finish""\]\s*=\s*FinishRecord\(\s*b\.Look\s*,\s*b\.Finish\s*,"))
            problems.Add("rule 2: the figure's record does not carry the bound finish (shader[\"finish\"] = FinishRecord(b.Look, b.Finish, ...))");
        var record = PeopleHookSourceTests.MethodBody(armor, Record);
        if (record.Length == 0) problems.Add("rule 2: no FinishRecord in PeopleLab.Armor.cs");
        else
        {
            if (!record.Contains("WornFinishBuilder.BuildWornFinish(CopyLook(", StringComparison.Ordinal))
                problems.Add("rule 2: FinishRecord does not attribute the slot's material by asking the builder (BuildWornFinish(CopyLook(...)))");
            if (Regex.IsMatch(record, @"\.Tier\s*<\s*tier\b"))
                problems.Add("rule 2: FinishRecord copies the builder's selection rule (p.Tier < tier) instead of asking it");
            foreach (var key in new[] { "[\"bound\"]", "[\"tier\"]", "[\"material\"]", "[\"materialsAtTier\"]" })
                if (!record.Contains(key, StringComparison.Ordinal)) problems.Add($"rule 2: FinishRecord does not write {key}");
        }
        // Rule 3: the tier and pair tokens reach the figures.
        var stage = PeopleHookSourceTests.MethodBody(armor, Stage);
        if (stage.Length == 0) return problems.Append("no LayersStage in PeopleLab.Armor.cs").ToList();
        if (Regex.Matches(stage, @"foreach\s*\(\s*var\s+tier\s+in\s+stripTiers\s*\)").Count != 2)
            problems.Add("rule 3: the per-slot and head-to-toe strip figures do not both loop over the filter's tiers (stripTiers)");
        if (!Regex.IsMatch(stage, @"var\s+stripTiers\s*=\s*tierTokens\.Count\s*==\s*0\s*\?\s*new\[\]\s*\{\s*1\s*,\s*2\s*,\s*3\s*,\s*4\s*\}"))
            problems.Add("rule 3: with no tier token the strips do not keep all four tiers");
        if (!Regex.IsMatch(stage, @"bool\s+Wanted\(string\s+outfit\)\s*=>\s*only\.Count\s*==\s*0\s*&&\s*pairTokens\.Count\s*==\s*0\s*\|\|\s*only\.Contains\(outfit\)"))
            problems.Add("rule 3: the head-to-toe figures are not skipped when the filter names pairs alone");
        if (!Regex.IsMatch(stage, @"outfits\[s\]\.Keys\.Where\(\s*o\s*=>\s*WantedPair\(\s*s\s*,\s*o\s*\)\s*\)"))
            problems.Add("rule 3: the per-slot list is not narrowed by the pair tokens (WantedPair)");
        return problems;
    }

    private static (string Armor, string PersonBody) Sources()
        => (PeopleHookSourceTests.Code(File.ReadAllText(ArmorPath)), PeopleHookSourceTests.Code(File.ReadAllText(PersonBodyPath)));

    [Fact]
    public void TheLayeredFigureBindsTheGamesFinishAndTheFilterNarrowsByTierAndSlot()
    {
        var (armor, personBody) = Sources();
        var problems = Problems(armor, personBody);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void TheChecksSeeTheirMutations()
    {
        var (armor, personBody) = Sources();
        void Red(string what, string from, string to, bool inGame = false)
        {
            var code = inGame ? personBody : armor;
            Assert.True(code.Contains(from, StringComparison.Ordinal), $"mutation '{what}': '{from}' is not in the code");
            var mutated = code.Replace(from, to, StringComparison.Ordinal);
            Assert.True(Problems(inGame ? armor : mutated, inGame ? mutated : personBody).Count > 0, $"mutation '{what}' stayed green");
        }
        // Rule 1: the finish dropped from the material (S3-001 back); built on another palette than the game's; the game's
        // palette moved while the lab's stayed.
        Red("finish dropped", "finish: b.Finish)", "finish: null)");
        Red("lab palette", "BuildWornFinish(b.Look, PeopleLibrary.Context?.Palette)", "BuildWornFinish(b.Look, _palette)");
        Red("game palette", "BuildWornFinish(look, PeopleLibrary.Context?.Palette)", "BuildWornFinish(look, configs.Palette)", inGame: true);
        Red("finish not built", "b.Finish = WornFinishBuilder.BuildWornFinish(b.Look,", "b.Finish = null; _ = (b.Look,");
        // Rule 2: the record left out; the attribution replaced by a copy of the builder's rule.
        Red("no record", "shader[\"finish\"] = FinishRecord(", "shader[\"look\"] = FinishRecord(");
        Red("copied rule", "WornFinishBuilder.BuildWornFinish(CopyLook(", "Guess(CopyLook(");
        Red("no materialsAtTier", "rec[\"materialsAtTier\"]", "rec[\"mats\"]");
        // Rule 3: the tier loops back to all four; the pairs-only filter drawing the full figures; pairs ignored.
        Red("tier loop", "foreach (var tier in stripTiers)", "for (var tier = 1; tier <= 4; tier++)");
        Red("tiers default", "tierTokens.Count == 0 ? new[] { 1, 2, 3, 4 }", "tierTokens.Count == 0 ? new[] { 1, 4 }");
        Red("full on pairs", "only.Count == 0 && pairTokens.Count == 0 || only.Contains(outfit)", "only.Count == 0 || only.Contains(outfit)");
        Red("pairs ignored", "outfits[s].Keys.Where(o => WantedPair(s, o))", "outfits[s].Keys.Where(Wanted)");
    }
}
