using System.Text.RegularExpressions;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// CT-6, HELD BY THE LAB'S TEXT (PLAN_DELTA row CT-6; requests MG-S2.CT-4-1 and MG-S2.CT-5-1 part 1).
///
/// WHY. The worn catalogue framed every cell on the first-person eye rig, or CR6's lowered twin of it for a list of two
/// equip slots, so boots ran off the bottom edge at near and near_tq on every people and both paths, the chest items'
/// skirts did the same, and no view showed a ring, an amulet or a bracelet legibly; and nothing measured it. CT-6
/// frames each worn cell on its item's own body region (a visual slot, from data) and gates every drawn cell on the
/// item's OWN mask (a marked twin's difference) touching no frame edge. Separately, a `layers` filter of slot pairs
/// alone whose sections read only the head-to-toe figures drew nothing and was not refused. PeopleLab is engine-bound
/// and linked into no test project, so, like <see cref="CatalogPathSourceTests"/> and
/// <see cref="LayersFinishSourceTests"/>, this reads the two partials AS TEXT, comments stripped, and holds the rules a
/// refactor could quietly undo:
///   1. the frame is chosen from the item's VISUAL slot (KitCatalog.DefaultSlot for an armour slot, the look's piece
///      slot otherwise) through the frame table, never from an item id or an equip-slot list; HEAD keeps the
///      first-person rig; a slot with no row is an error, never a guessed frame; every row registers its view set;
///   2. with no frame CatalogViews draws exactly the four first-person views it always did (the held catalogue and the
///      helm read it), and a frame row moves the eye to its share of the figure's own height and adds the close view
///      (its distance scaled with that height) for a jewellery row only;
///   3. both paths draw a marked twin of each cell (its own pieces in the marked material), the layered twin binds its
///      cell's finish (the finish is look-wide, so a twin's own would repaint other pieces), and the layered cell and
///      its twin read their views at the build's own height from the same registry row the legacy figure reads;
///   4. the framing gate runs over every drawn cell of every path, writes the item's own mask, and fails a view whose
///      mask touches an edge, covers nothing, or (close view) covers under the stated minimum;
///   5. `layers` refuses slot pairs with no bare outfit when no section that reads the per-slot list runs.
/// The capture run's records (every cell's `framing`, the refusals, the ids-only run) are the row's evidence for
/// behaviour: they need the renderer.
///
/// HOW IT FAILS: <see cref="TheChecksSeeTheirMutations"/> undoes each rule in memory, on every run, and asserts each
/// check turns red.
/// </summary>
public class CatalogFramingSourceTests
{
    private static string ArmorPath => Path.Combine(BodyTestGates.GodotRoot, "scripts", "tools", "PeopleLab.Armor.cs");
    private static string WeaponsPath => Path.Combine(BodyTestGates.GodotRoot, "scripts", "tools", "PeopleLab.Weapons.cs");

    private const string FrameOf = "private static (string Slot, CatalogFrame? Frame, string? Error) CatalogFrameOf(";
    private const string Cells = "private List<CatalogWornCell> CatalogWornCells(";
    private const string Register = "partial void RegisterArmorSets(";
    private const string Views = "private List<View> CatalogViews(";
    private const string Figures = "private List<RaceFig> CatalogWornFigures(";
    private const string MarkedLook = "private LookRecipe CatalogMarkedLook(";
    private const string Stage = "private async Task<IReadOnlyList<string>> CatalogWornLayeredStage(";
    private const string Gate = "private List<string> CatalogFramingGate(";
    private const string Mask = "private static (int Px, (int X0, int Y0, int X1, int Y1)? Box, List<string> Edges) ItemMask(";
    private const string Capture = "private async Task<LayeredBuild?> CaptureLayered(";
    private const string LayersStage = "private async Task<IReadOnlyList<string>> LayersStage(";

    /// <summary>Rules 1 to 5's problems in the two partials' code (comments stripped); empty is green.</summary>
    internal static List<string> Problems(string armor, string weapons)
    {
        var problems = new List<string>();
        // Rule 1: the frame from the visual slot, through the table; HEAD the eye rig; a missing row an error.
        var frameOf = PeopleHookSourceTests.MethodBody(armor, FrameOf);
        if (frameOf.Length == 0) return new List<string> { "no CatalogFrameOf in PeopleLab.Armor.cs" };
        if (!Regex.IsMatch(frameOf, @"KitCatalog\.DefaultSlot\.TryGetValue\(\s*item\.Slot\s*,"))
            problems.Add("rule 1: an armour item's frame slot is not its equip slot's own visual slot (KitCatalog.DefaultSlot)");
        if (!Regex.IsMatch(frameOf, @"result\.Pieces\.Select\(\s*p\s*=>\s*p\.Slot\s*\)"))
            problems.Add("rule 1: an accessory's frame slot is not read from its look's piece slot");
        if (!Regex.IsMatch(frameOf, @"CatalogFrames\.FirstOrDefault\(\s*f\s*=>\s*f\.VisualSlot\s*==\s*slot\s*\)"))
            problems.Add("rule 1: the frame row is not looked up by the visual slot in CatalogFrames");
        if (!Regex.IsMatch(frameOf, @"if\s*\(\s*slot\s*==\s*CatalogEyeSlot\s*\)\s*return\s*\(\s*slot\s*,\s*null\s*,\s*null\s*\)"))
            problems.Add("rule 1: the HEAD slot does not keep the first-person rig");
        if (!frameOf.Contains("has no catalogue frame row", StringComparison.Ordinal))
            problems.Add("rule 1: a visual slot with no frame row is not named as an error");
        if (frameOf.Contains("ItemId", StringComparison.Ordinal) || frameOf.Contains("Subtype", StringComparison.Ordinal))
            problems.Add("rule 1: the frame reads an item's id or subtype directly");
        var cells = PeopleHookSourceTests.MethodBody(armor, Cells);
        if (!Regex.IsMatch(cells, @"CatalogFrameOf\(\s*item\s*,\s*result\s*\)"))
            problems.Add("rule 1: CatalogWornCells does not choose the frame through CatalogFrameOf");
        if (!Regex.IsMatch(cells, @"var\s+viewSet\s*=\s*frame\?\.ViewSet\s*\?\?\s*CatalogViewSet\s*;"))
            problems.Add("rule 1: the cell's view set is not its frame row's (or the eye rig's for HEAD)");
        if (Regex.IsMatch(armor + weapons, @"IsLegFocusedSlot|CatalogViewSetLow|legFraming"))
            problems.Add("rule 1: CR6's equip-slot list frame is still in the code");
        var register = PeopleHookSourceTests.MethodBody(armor, Register);
        if (!Regex.IsMatch(register, @"foreach\s*\(\s*var\s+frame\s+in\s+CatalogFrames\s*\)\s*sets\.ViewSet\(\s*frame\.ViewSet\s*,\s*CatalogOwner\s*,\s*\(\s*height\s*,\s*_\s*\)\s*=>\s*CatalogViews\(\s*frame\s*,\s*height\s*\)\s*\)"))
            problems.Add("rule 1: the frame rows are not each registered as a view set at the figure's own height");
        // Rule 2: the no-frame rig unchanged; a frame row moves the eye and adds the close view for a jewellery row.
        var views = PeopleHookSourceTests.MethodBody(weapons, Views);
        if (views.Length == 0) return problems.Append("no CatalogViews in PeopleLab.Weapons.cs").ToList();
        if (!Regex.IsMatch(views, @"var\s+eyeY\s*=\s*frame\s+is\s+null\s*\?\s*EyeHeight\s*:\s*frame\.EyeShare\s*\*\s*height\s*;"))
            problems.Add("rule 2: the eye height is not EyeHeight with no frame and the row's share of the figure's height with one");
        foreach (var v in new[] { @"new\(""near"",\s*0f,\s*0f,\s*eye,\s*SliceNearDist,\s*true\)\s*\{\s*EyeY\s*=\s*eyeY\s*\}",
                                  @"new\(""near_tq"",\s*tq,\s*0f,\s*eye,\s*SliceNearDist,\s*true\)\s*\{\s*EyeY\s*=\s*eyeY,\s*ItemTwist\s*=\s*tq\s*\}",
                                  @"new\(""eye8"",\s*0f,\s*0f,\s*eye,\s*8f,\s*true\)\s*\{\s*EyeY\s*=\s*eyeY\s*\}",
                                  @"new\(""game14"",\s*20f,\s*-18\.3f,\s*72f,\s*14f,\s*false\)" })
            if (!Regex.IsMatch(views, v)) problems.Add($"rule 2: a catalogue rung changed or went missing ({v})");
        if (!Regex.IsMatch(views, @"if\s*\(\s*frame\s+is\s*\{\s*Close:\s*true\s*\}\s*\)\s*views\.Add\("))
            problems.Add("rule 2: the close view is not added for a jewellery row alone");
        if (!Regex.IsMatch(views, @"CatalogCloseDist\s*\*\s*height\s*/\s*CatalogCloseRefHeight"))
            problems.Add("rule 2: the close view's distance does not scale with the figure's own height");
        // Rule 3: the marked twins on both paths, and the layered views at the build's own height from the registry.
        var figures = PeopleHookSourceTests.MethodBody(armor, Figures);
        if (!Regex.IsMatch(figures, @"CatalogWornFig\(\s*c\s*\)\s*,\s*CatalogWornMarkFig\(\s*c\s*\)"))
            problems.Add("rule 3: a legacy cell is not followed by its marked twin");
        var marked = PeopleHookSourceTests.MethodBody(armor, MarkedLook);
        if (!Regex.IsMatch(marked, @"p\.EquipSlot\.Length\s*>\s*0\s*\?\s*p\s+with\s*\{\s*Material\s*=\s*MarkedMaterial\s*\}\s*:\s*p"))
            problems.Add("rule 3: the twin does not mark exactly the cell's own pieces (an equip slot) in the marked material");
        var stage = PeopleHookSourceTests.MethodBody(armor, Stage);
        if (stage.Length == 0) return problems.Append("no CatalogWornLayeredStage in PeopleLab.Armor.cs").ToList();
        if (!Regex.IsMatch(stage, @"RaceViews\(\s*c\.ViewSet\s*,\s*top\s*,"))
            problems.Add("rule 3: the layered cell's views are not the registry's row at the build's own height");
        if (Regex.Matches(stage, @"viewsAt:\s*ViewsAt\b").Count < 2)
            problems.Add("rule 3: the layered cell and its twin do not both read their views at their own height");
        if (!Regex.IsMatch(stage, @"compose:\s*\(\)\s*=>\s*CatalogMarkedLook\(\s*c\s*\)"))
            problems.Add("rule 3: the layered twin is not drawn from the marked look");
        if (!Regex.IsMatch(stage, @"finishFrom:\s*b\s*\)"))
            problems.Add("rule 3: the layered twin does not bind its cell's finish");
        if (!Regex.IsMatch(PeopleHookSourceTests.MethodBody(armor, "private void Upload("), @"if\s*\(\s*finishFrom\s+is\s+not\s+null\s*\)\s*b\.Finish\s*=\s*finishFrom\.Finish\s*;"))
            problems.Add("rule 3: Upload does not let a twin bind its cell's finish");
        var capture = PeopleHookSourceTests.MethodBody(armor, Capture);
        if (!Regex.IsMatch(capture, @"var\s+views\s*=\s*viewsAt\?\.Invoke\(\s*top\s*\)\s*\?\?\s*f\.Views\s*;"))
            problems.Add("rule 3: CaptureLayered does not take its views at the build's own height when asked");
        // Rule 4: the gate over every drawn cell of every path.
        if (!Regex.IsMatch(stage, @"errors\.AddRange\(\s*CatalogFramingGate\(\s*gated\s*\)\s*\)"))
            problems.Add("rule 4: the stage does not run the framing gate");
        if (!Regex.IsMatch(stage, @"var\s+gated\s*=\s*CatalogWornPathsWanted\(\)\.Where\(\s*p\s*=>\s*p\.Path\s*==\s*GearPathMode\.Legacy\s*\)"))
            problems.Add("rule 4: the legacy cells are not gated");
        if (!Regex.IsMatch(stage, @"gated\.Add\(\s*c\s*\)"))
            problems.Add("rule 4: the layered cells are not gated");
        var gate = PeopleHookSourceTests.MethodBody(armor, Gate);
        if (gate.Length == 0) return problems.Append("no CatalogFramingGate in PeopleLab.Armor.cs").ToList();
        if (!Regex.IsMatch(gate, @"if\s*\(\s*px\s*==\s*0\s*\)\s*cellErrors\.Add\("))
            problems.Add("rule 4: an item the view cannot see is not failed");
        if (!Regex.IsMatch(gate, @"if\s*\(\s*edges\.Count\s*>\s*0\s*\)\s*cellErrors\.Add\("))
            problems.Add("rule 4: an item mask touching a frame edge is not failed");
        if (!Regex.IsMatch(gate, @"if\s*\(\s*v\s*==\s*CatalogCloseView\s*&&\s*px\s*<\s*CatalogCloseMinPx\s*\)\s*cellErrors\.Add\("))
            problems.Add("rule 4: a close view under the stated pixel area is not failed");
        if (!Regex.IsMatch(gate, @"if\s*\(\s*c\.FrameError\s+is\s*\{\s*\}\s*fe\s*\)\s*cellErrors\.Add\(\s*fe\s*\)"))
            problems.Add("rule 4: a cell with no frame row is not failed");
        if (!Regex.IsMatch(armor, @"CatalogGateViews\s*=\s*\{\s*""near""\s*,\s*""near_tq""\s*,\s*CatalogCloseView\s*\}"))
            problems.Add("rule 4: the gate does not read near, near_tq and the close view");
        var mask = PeopleHookSourceTests.MethodBody(armor, Mask);
        if (!Regex.IsMatch(mask, @"EdgesTouched\(\s*img\s*\)") || !mask.Contains("SavePng(maskPath)", StringComparison.Ordinal))
            problems.Add("rule 4: the item's mask is not written and read for its edges with EdgesTouched");
        // Rule 5: pairs alone refused when no per-slot reader runs.
        var layers = PeopleHookSourceTests.MethodBody(armor, LayersStage);
        if (!Regex.IsMatch(layers, @"if\s*\(\s*pairTokens\.Count\s*>\s*0\s*&&\s*only\.Count\s*==\s*0\s*&&\s*!pairsRead\s*\)\s*errors\.Add\("))
            problems.Add("rule 5: a pairs-only filter whose sections read no per-slot list is not refused");
        if (!Regex.IsMatch(layers, @"var\s+pairReaders\s*=\s*slice\s*\?\s*Array\.Empty<string>\(\)\s*:\s*PairSections\s*;"))
            problems.Add("rule 5: the per-slot readers are not the slice's none and the layers set's PairSections");
        return problems;
    }

    [Fact]
    public void TheWornCatalogueFramesEachItemsOwnRegionAndGatesIt()
    {
        var problems = Problems(PeopleHookSourceTests.Code(File.ReadAllText(ArmorPath)), PeopleHookSourceTests.Code(File.ReadAllText(WeaponsPath)));
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void TheChecksSeeTheirMutations()
    {
        var armor = PeopleHookSourceTests.Code(File.ReadAllText(ArmorPath));
        var weapons = PeopleHookSourceTests.Code(File.ReadAllText(WeaponsPath));
        void RedArmor(string what, string from, string to)
        {
            Assert.True(armor.Contains(from, StringComparison.Ordinal), $"mutation '{what}': '{from}' is not in the armor code");
            Assert.True(Problems(armor.Replace(from, to, StringComparison.Ordinal), weapons).Count > 0, $"mutation '{what}' stayed green");
        }
        void RedWeapons(string what, string from, string to)
        {
            Assert.True(weapons.Contains(from, StringComparison.Ordinal), $"mutation '{what}': '{from}' is not in the weapons code");
            Assert.True(Problems(armor, weapons.Replace(from, to, StringComparison.Ordinal)).Count > 0, $"mutation '{what}' stayed green");
        }
        // Rule 1.
        RedArmor("frame by equip slot list", "var viewSet = frame?.ViewSet ?? CatalogViewSet;", "var viewSet = item.Slot == \"boots\" ? \"catalog-feet\" : CatalogViewSet;");
        RedArmor("HEAD reframed", "if (slot == CatalogEyeSlot) return (slot, null, null);", "");
        RedArmor("missing row guessed", "has no catalogue frame row", "falls back");
        RedArmor("rows unregistered", "foreach (var frame in CatalogFrames)", "foreach (var frame in CatalogFrames.Take(0))");
        // Rule 2.
        RedWeapons("near moved", "new(\"near\", 0f, 0f, eye, SliceNearDist, true) { EyeY = eyeY }", "new(\"near\", 0f, 0f, eye, 2f, true) { EyeY = eyeY }");
        RedWeapons("eye fixed", "frame is null ? EyeHeight : frame.EyeShare * height", "EyeHeight");
        RedWeapons("close for all", "if (frame is { Close: true })", "if (frame is not null)");
        RedWeapons("close fixed", "CatalogCloseDist * height / CatalogCloseRefHeight", "CatalogCloseDist");
        // Rule 3.
        RedArmor("no legacy twin", "new[] { CatalogWornFig(c), CatalogWornMarkFig(c) }", "new[] { CatalogWornFig(c) }");
        RedArmor("twin marks everything", "p.EquipSlot.Length > 0 ? p with { Material = MarkedMaterial } : p", "p with { Material = MarkedMaterial }");
        RedArmor("layered fixed views", "var views = viewsAt?.Invoke(top) ?? f.Views;", "var views = f.Views;");
        RedArmor("twin's own finish", "viewsAt: ViewsAt, finishFrom: b)", "viewsAt: ViewsAt)");
        // Rule 4.
        RedArmor("no gate", "errors.AddRange(CatalogFramingGate(gated));", "CatalogFramingGate(gated);");
        RedArmor("edges ignored", "if (edges.Count > 0) cellErrors.Add(", "if (edges.Count > 99) cellErrors.Add(");
        RedArmor("empty mask passes", "if (px == 0) cellErrors.Add(", "if (px < 0) cellErrors.Add(");
        RedArmor("close unmeasured", "if (v == CatalogCloseView && px < CatalogCloseMinPx) cellErrors.Add(", "if (false) cellErrors.Add(");
        RedArmor("layered ungated", "gated.Add(c);", "");
        // Rule 5.
        RedArmor("pairs-only drawn", "only.Count == 0 && !pairsRead)", "only.Count == 0 && false)");
    }
}
