using System.Text.RegularExpressions;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// CT-4, HELD BY THE LAB'S TEXT (audit Stage 0, review6/stage0/CENSUS.md; PLAN_DELTA row CT-4 as amended 2026-12-10).
///
/// WHY. The worn catalogue composed every figure on the legacy path (the figure's GearPath default) and no record said
/// which path drew it, so the catalogue the owner reviewed was the revision-3 kit while it read as "the shipped items".
/// CT-4 gives `catalog-worn` the path switch (`catalog-worn:legacy,layered`, legacy alone by default), draws the layered
/// half through the `layers` set's chain, and labels every record and folder with its path; the held catalogue already
/// drew the composed path (audit S2-001) and only gains the labels. PeopleLab is engine-bound and linked into no test
/// project, so, like <see cref="PeopleHookSourceTests"/> and <see cref="HeldFramingSourceTests"/>, this reads the two
/// partials AS TEXT, comments stripped, and holds the rules a refactor could quietly undo:
///   1. a worn cell's look is composed on a context carrying the CELL'S path (never the lab's legacy context), and its
///      figure carries that path into ComposeLook;
///   2. every worn record writes the path labels (gearPath, layered, structureKey, drawnBy) and the folder id ends with
///      the path word;
///   3. the set takes the filter and the layered stage, and with no filter draws the legacy path alone;
///   4. the layered stage never draws a request that fell back to the revision-3 family (it is "not built"), and draws
///      each cell through CaptureLayered under its folder id on the plain backdrop;
///   5. the held catalogue labels its stage and rows with the held path and a builder, and never reads the legacy held
///      path for its drawing context (a legacy default would empty it: every row Grammar 0).
/// The capture run's records (both paths of every worn item, the not-built cells with their exceptions) are the run's
/// evidence, not a unit test: they need the renderer.
///
/// HOW IT FAILS: <see cref="TheChecksSeeTheirMutations"/> undoes each rule in memory, on every run, and asserts each
/// check turns red.
/// </summary>
public class CatalogPathSourceTests
{
    private static string ArmorPath => Path.Combine(BodyTestGates.GodotRoot, "scripts", "tools", "PeopleLab.Armor.cs");
    private static string WeaponsPath => Path.Combine(BodyTestGates.GodotRoot, "scripts", "tools", "PeopleLab.Weapons.cs");

    private const string Cells = "private List<CatalogWornCell> CatalogWornCells(";
    private const string FigOf = "private RaceFig CatalogWornFig(";
    private const string Wanted = "private IReadOnlyList<(string Word, GearPathMode Path)> CatalogWornPathsWanted(";
    private const string Stage = "private async Task<IReadOnlyList<string>> CatalogWornLayeredStage(";
    private const string Register = "partial void RegisterArmorSets(";
    private const string HeldStage = "private async Task<IReadOnlyList<string>> CatalogHeldStage(";

    /// <summary>Rules 1 to 4's problems in the armor partial's code (comments stripped); empty is green.</summary>
    internal static List<string> WornProblems(string code)
    {
        var problems = new List<string>();
        var cells = PeopleHookSourceTests.MethodBody(code, Cells);
        if (cells.Length == 0) return new List<string> { "no CatalogWornCells in PeopleLab.Armor.cs" };
        if (!Regex.IsMatch(cells, @"var\s+pathCtx\s*=\s*ctx\.WithPaths\(\s*path\s*,"))
            problems.Add("rule 1: the cells' context does not carry the cell's path (ctx.WithPaths(path, ...))");
        if (!Regex.IsMatch(cells, @"GearLook\.For\(\s*item\s*,\s*item\.Slot\s*,\s*pathCtx\s*,\s*race\s*\)"))
            problems.Add("rule 1: the item's look is not composed on the cell's path context (GearLook.For(item, item.Slot, pathCtx, race))");
        foreach (var key in new[] { "[\"gearPath\"] = path.ToString()", "[\"layered\"] = result.Layered", "[\"structureKey\"] = result.StructureKey", "[\"drawnBy\"]" })
            if (!cells.Contains(key, StringComparison.Ordinal)) problems.Add($"rule 2: the worn record does not write {key}");
        if (!cells.Contains("$\"catalog.{item.ItemId}.{race}.{word}\"", StringComparison.Ordinal))
            problems.Add("rule 2: the worn figure's folder id does not end with its path word");
        var fig = PeopleHookSourceTests.MethodBody(code, FigOf);
        // An expression-bodied member has no braces of its own before its `with { ... }`: MethodBody then finds that block.
        if (!Regex.IsMatch(fig, @"GearPath\s*=\s*c\.Path\b"))
            problems.Add("rule 1: the worn figure does not carry its cell's path into ComposeLook (GearPath = c.Path)");
        var register = PeopleHookSourceTests.MethodBody(code, Register);
        if (!Regex.IsMatch(register, @"Name\s*=\s*CatalogWorn\b[^}]*Filter\s*=\s*CatalogWornFilter[^}]*Stage\s*=\s*CatalogWornLayeredStage"))
            problems.Add("rule 3: catalog-worn is not registered with its path filter and its layered stage");
        var wanted = PeopleHookSourceTests.MethodBody(code, Wanted);
        if (!wanted.Contains("new[] { \"legacy\" }", StringComparison.Ordinal))
            problems.Add("rule 3: with no filter the worn catalogue does not default to the legacy path alone");
        var stage = PeopleHookSourceTests.MethodBody(code, Stage);
        if (stage.Length == 0) return problems.Append("no CatalogWornLayeredStage in PeopleLab.Armor.cs").ToList();
        var guard = PeopleHookSourceTests.MethodBody(stage, "if (!c.Result.Layered)");
        if (guard.Length == 0 || !guard.Contains("not built", StringComparison.Ordinal) || !guard.Contains("continue;", StringComparison.Ordinal))
            problems.Add("rule 4: a layered request that fell back to the revision-3 family is not recorded as not built and skipped");
        if (!Regex.IsMatch(stage, @"CaptureLayered\([^;]*recordKey:\s*c\.Id[^;]*plainBackdrop:\s*true"))
            problems.Add("rule 4: the layered cells are not drawn through CaptureLayered under their folder id on the plain backdrop");
        return problems;
    }

    /// <summary>Rule 5's problems in the weapons partial's code (comments stripped); empty is green.</summary>
    internal static List<string> HeldProblems(string code)
    {
        var problems = new List<string>();
        var stage = PeopleHookSourceTests.MethodBody(code, HeldStage);
        if (stage.Length == 0) return new List<string> { "no CatalogHeldStage in PeopleLab.Weapons.cs" };
        if (Regex.Matches(stage, Regex.Escape("[\"heldPath\"] = ctx.HeldPath.ToString()")).Count < 2)
            problems.Add("rule 5: the held stage and each of its rows do not both write heldPath");
        if (!stage.Contains("[\"builder\"] = \"none\"", StringComparison.Ordinal))
            problems.Add("rule 5: a held row has no builder label until CaptureSliceItem names one");
        if (stage.Contains("HeldPathMode.Legacy", StringComparison.Ordinal))
            problems.Add("rule 5: the held catalogue reads the legacy held path (a legacy default empties it)");
        if (!Regex.IsMatch(code, @"HeldCtx\(\)\s*=>\s*_ctx!\.WithPaths\(\s*GearPathMode\.Legacy\s*,\s*HeldPathMode\.Composed\b"))
            problems.Add("rule 5: HeldCtx no longer composes on the composed held path");
        return problems;
    }

    [Fact]
    public void TheWornCatalogueTakesThePathSwitchAndLabelsIt()
    {
        var problems = WornProblems(PeopleHookSourceTests.Code(File.ReadAllText(ArmorPath)));
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void TheHeldCatalogueKeepsTheComposedPathAndLabelsIt()
    {
        var problems = HeldProblems(PeopleHookSourceTests.Code(File.ReadAllText(WeaponsPath)));
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void TheChecksSeeTheirMutations()
    {
        var armor = PeopleHookSourceTests.Code(File.ReadAllText(ArmorPath));
        var weapons = PeopleHookSourceTests.Code(File.ReadAllText(WeaponsPath));
        void Red(string what, string from, string to, Func<string, List<string>> check, string code)
        {
            Assert.True(code.Contains(from, StringComparison.Ordinal), $"mutation '{what}': '{from}' is not in the code");
            Assert.True(check(code.Replace(from, to, StringComparison.Ordinal)).Count > 0, $"mutation '{what}' stayed green");
        }
        // Rule 1: the look composed on the lab's legacy context again; the figure left on its default path.
        Red("legacy context", "GearLook.For(item, item.Slot, pathCtx, race)", "GearLook.For(item, item.Slot, ctx, race)", WornProblems, armor);
        Red("path ignored", "ctx.WithPaths(path,", "ctx.WithPaths(GearPathMode.Legacy,", WornProblems, armor);
        Red("figure path", "GearPath = c.Path", "GearPath = GearPathMode.Legacy", WornProblems, armor);
        // Rule 2: a label dropped; the folder id without its path word.
        Red("gearPath label", "[\"gearPath\"] = path.ToString(),", "", WornProblems, armor);
        Red("structureKey label", "[\"structureKey\"] = result.StructureKey", "[\"key\"] = result.StructureKey", WornProblems, armor);
        Red("folder word", "$\"catalog.{item.ItemId}.{race}.{word}\"", "$\"catalog.{item.ItemId}.{race}\"", WornProblems, armor);
        // Rule 3: the filter or the stage unregistered; the default moved to the layered path.
        Red("no stage", "Stage = CatalogWornLayeredStage", "Stage = null", WornProblems, armor);
        Red("default path", "new[] { \"legacy\" }", "new[] { \"layered\" }", WornProblems, armor);
        // Rule 4: a fallen-back request drawn anyway; the cells drawn on the live sky.
        Red("fallback drawn", "if (!c.Result.Layered)", "if (false)", WornProblems, armor);
        Red("live sky", "recordKey: c.Id, plainBackdrop: true", "recordKey: c.Id, plainBackdrop: false", WornProblems, armor);
        // Rule 5: the labels dropped; the held catalogue given a legacy default.
        Red("held label", "[\"heldPath\"] = ctx.HeldPath.ToString(), [\"builder\"] = \"none\"", "[\"builder\"] = \"none\"", HeldProblems, weapons);
        Red("builder label", "[\"builder\"] = \"none\"", "[\"held\"] = \"none\"", HeldProblems, weapons);
        Red("legacy held default", "var ctx = HeldCtx();", "var ctx = _ctx!.WithPaths(GearPathMode.Legacy, HeldPathMode.Legacy, _ctx.Details, _ctx.Layers);", HeldProblems, weapons);
    }
}
