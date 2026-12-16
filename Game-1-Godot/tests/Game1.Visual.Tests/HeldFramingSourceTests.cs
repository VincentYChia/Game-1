using System.Text.RegularExpressions;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// CT-3, HELD BY THE LAB'S TEXT (audit Stage 2, ledger S2-008 and S2-012; PLAN_DELTA row CT-3).
///
/// WHY. PeopleLab's first-person view (fp42) once read ONE pose for every held item - <c>vm.Poses.TryGetValue("sword_1h",
/// ...)</c> - so a spear, a staff or a tool was pictured at a sword's rest, silently: the picture still came out, the record
/// still passed, and nothing said which pose it was. CT-3 reads each item's own pose class (HeldLook.PoseClass) through
/// <c>Fp42PoseOf</c> and names the key in the record, and the held catalogue gains the fp42 view. Both files are engine-
/// bound and linked into no test project, so, like <see cref="PeopleHookSourceTests"/>, this reads them AS TEXT, comments
/// stripped, and holds the two rules a refactor could quietly undo:
///   1. no pose class is named in the lab's code: viewmodel.json's poses are looked up by a variable, never a literal,
///      so no class's rest can stand in for another's again;
///   2. the held catalogue's stage adds the fp42 view (<c>views.Add(Fp42());</c>) and poses each row by its own look
///      (<c>Fp42PoseOf(held.PoseClass, held.AttachLeft, held.Family)</c>: the family finds an off-hand rest, CT-3-2);
///   3. spec 6.4 target 5 is a FLAG WITH A PICTURE, never blocking (spec 6.4: "Flags with pictures: 4, 5, 6 and 11"; FPV-10):
///      the off-hand branch of both capture paths (the held catalogue's <c>CaptureSliceItem</c> and the figures'
///      <c>CaptureItemViews</c>) measures it and never writes to <c>errors</c>, and the catalogue records a miss in the row's
///      <c>fp42Flags</c> with its picture (review rv-S2.CT-3 #1: the catalogue once filed the shield's miss as an error).
/// The picture checks themselves (every composed shipped item inside the near and near_tq frames, the grip at fp42) are the
/// capture run's record, not a unit test: they need the renderer.
///
/// HOW IT FAILS: <see cref="TheChecksSeeTheirMutations"/> puts the old sword_1h literal back, drops the fp42 view, and
/// files a target-5 miss as an error on each path, in memory, on every run, and asserts each check turns red.
/// </summary>
public class HeldFramingSourceTests
{
    private static string LabPath => Path.Combine(BodyTestGates.GodotRoot, "scripts", "tools", "PeopleLab.cs");
    private static string WeaponsPath => Path.Combine(BodyTestGates.GodotRoot, "scripts", "tools", "PeopleLab.Weapons.cs");

    // A pose looked up by a string literal: Poses.TryGetValue("...") or Poses["..."].
    private static readonly Regex LiteralPose = new(@"\bPoses\s*(\.\s*TryGetValue\s*\(\s*""|\[\s*"")");

    /// <summary>Rule 1's problems in the lab's code (comments stripped); empty is green.</summary>
    internal static List<string> LiteralPoseProblems(string code)
        => LiteralPose.Matches(code).Select(m => $"a pose class is named by a literal: '{m.Value}...' (fp42 must read the item's own pose class)").ToList();

    /// <summary>Rule 2's problems in the weapons partial's code (comments stripped); empty is green.</summary>
    internal static List<string> CatalogFp42Problems(string code)
    {
        var problems = new List<string>();
        var body = PeopleHookSourceTests.MethodBody(code, "private async Task<IReadOnlyList<string>> CatalogHeldStage(");
        if (body.Length == 0) return new List<string> { "no CatalogHeldStage in PeopleLab.Weapons.cs" };
        if (!body.Contains("views.Add(Fp42());", StringComparison.Ordinal))
            problems.Add("catalog-held does not add the fp42 view to its views");
        if (!Regex.IsMatch(body, @"Pose\s*=\s*Fp42PoseOf\(\s*held\.PoseClass\s*,\s*held\.AttachLeft\s*,\s*held\.Family\s*\)"))
            problems.Add("catalog-held does not pose each row by its own look's pose class (Fp42PoseOf(held.PoseClass, held.AttachLeft, held.Family))");
        return problems;
    }

    private static readonly Regex ErrorsWrite = new(@"\berrors\b");

    /// <summary>Rule 3's problems in one capture method's off-hand branch (comments stripped); empty is green.
    /// <paramref name="flagged"/>: the branch must also record a miss in the row's fp42Flags (the catalogue's path).</summary>
    internal static List<string> Target5FlagProblems(string code, string method, bool flagged)
    {
        var body = PeopleHookSourceTests.MethodBody(code, method);
        if (body.Length == 0) return new List<string> { $"no {method}..." };
        // The off-hand branch: the block after "is { OffHand: true } offPose)" (MethodBody finds the first brace after it).
        var branch = PeopleHookSourceTests.MethodBody(body, "} offPose)");
        if (branch.Length == 0 || !branch.Contains("Target5(", StringComparison.Ordinal))
            return new List<string> { $"{method}: no off-hand branch measuring spec 6.4 target 5" };
        var problems = new List<string>();
        if (ErrorsWrite.IsMatch(branch))
            problems.Add($"{method}: the off-hand branch writes to errors; spec 6.4 target 5 is a flag with a picture, never blocking");
        if (flagged && !branch.Contains("r[\"fp42Flags\"]", StringComparison.Ordinal))
            problems.Add($"{method}: a target-5 miss is not recorded in the row's fp42Flags");
        return problems;
    }

    private const string SliceCapture = "private async Task CaptureSliceItem(";
    private const string FigureCapture = "private async Task CaptureItemViews(";

    [Fact]
    public void Target5IsAFlagNeverAnError()
    {
        var problems = Target5FlagProblems(PeopleHookSourceTests.Code(File.ReadAllText(WeaponsPath)), SliceCapture, flagged: true)
            .Concat(Target5FlagProblems(PeopleHookSourceTests.Code(File.ReadAllText(LabPath)), FigureCapture, flagged: false)).ToList();
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void Fp42ReadsNoNamedPoseClass()
    {
        var problems = LiteralPoseProblems(PeopleHookSourceTests.Code(File.ReadAllText(LabPath)))
            .Concat(LiteralPoseProblems(PeopleHookSourceTests.Code(File.ReadAllText(WeaponsPath)))).ToList();
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void TheHeldCatalogueHasFirstPersonAtEachItemsOwnRest()
    {
        var problems = CatalogFp42Problems(PeopleHookSourceTests.Code(File.ReadAllText(WeaponsPath)));
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void TheChecksSeeTheirMutations()
    {
        var lab = PeopleHookSourceTests.Code(File.ReadAllText(LabPath));
        var weapons = PeopleHookSourceTests.Code(File.ReadAllText(WeaponsPath));
        // The pre-CT-3 line, put back: rule 1 must see it.
        var oldFp42 = lab + "\nPoseKey? rest = vm.Poses.TryGetValue(\"sword_1h\", out var cls) ? null : null;\n";
        Assert.NotEmpty(LiteralPoseProblems(oldFp42));
        // The fp42 view dropped from the catalogue: rule 2 must see it.
        Assert.Contains("views.Add(Fp42());", weapons, StringComparison.Ordinal);
        Assert.NotEmpty(CatalogFp42Problems(weapons.Replace("views.Add(Fp42());", "", StringComparison.Ordinal)));
        // Each row posed at one fixed class instead of its own: rule 2 must see it.
        Assert.NotEmpty(CatalogFp42Problems(Regex.Replace(weapons, @"Fp42PoseOf\(\s*held\.PoseClass\s*,\s*held\.AttachLeft\s*,\s*held\.Family\s*\)",
                                                          "Fp42PoseOf(\"sword_1h\", false)")));
        // The catalogue's target-5 miss filed as an error again (the pre-fix line): rule 3 must see it.
        const string flagLine = "Line((JsonArray)(r[\"fp42Flags\"] ??= new JsonArray()),";
        Assert.Contains(flagLine, weapons, StringComparison.Ordinal);
        Assert.NotEmpty(Target5FlagProblems(weapons.Replace(flagLine, "Line(errors,", StringComparison.Ordinal), SliceCapture, flagged: true));
        // The figure path's warning turned into an error: rule 3 must see it there too.
        const string warnLine = "if (!t5Pass) Warn(";
        Assert.Contains(warnLine, lab, StringComparison.Ordinal);
        Assert.NotEmpty(Target5FlagProblems(lab.Replace(warnLine, "if (!t5Pass) errors.Add(", StringComparison.Ordinal), FigureCapture, flagged: false));
    }
}
