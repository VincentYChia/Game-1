using Game1.Core.Looks;
using Game1.Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// The LOD-H look budget (spec 13.1, 13.2; D178, D187; review 2 RV4R2-41; AR2b): every look's LOD-H vertices printed
/// against JF's figures, REPORT-ONLY (red only under budgets.mode "enforce"). JF re-measured probe 7 on F2c's real
/// one-level makers (scratchpad/w19/budgets.json, source "JF", 2026-10-14: LookAssembler.MeshLevel on
/// PeopleKit.BaseRecipe(race, build, head, LevelVariant) and the PieceBuilder level overload, assembled WITH the people
/// channels) and proposed the LOD-H target 60,000 and gate 64,000; its measured looks are typed below, so this suite never
/// reads a scratch file and re-measures the same looks the same way. SC-AR3 re-measures the real layered heavy figure
/// and re-prints the reference (no ARfix, spec 13.2's table). A report-only test can still fail (D187): it is red when
/// its number is missing, or not the count an independent recount gives on a fixture of known size.
/// </summary>
public class LodHBudgetTests
{
    private readonly ITestOutputHelper _out;

    public LodHBudgetTests(ITestOutputHelper output) => _out = output;

    /// <summary>JF's proposed LOD-H look target and gate (budgets.json lodH.proposed).</summary>
    public const int Target = 60_000, Gate = 64_000;

    /// <summary>JF's measured assembled LOD-H vertices (budgets.json lodH.measuredAssembledVerts).</summary>
    public static readonly IReadOnlyDictionary<string, int> JfMeasured = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["arm4"] = 88_948, ["heavy4"] = 59_124, ["solteria_robes3"] = 47_139, ["versyn_bare"] = 16_328,
    };

    private static string Mode => DetailBudgets.ResolveMode(LayeredLooks.Details.Value.Budgets.Mode, System.Environment.GetEnvironmentVariable("PEOPLE_BUDGETS")).Mode;

    /// <summary>The LOD-H line of one look (spec 13.2's format) and whether it is red under <paramref name="mode"/>.</summary>
    public static (string Line, bool Red) Check(string look, int measured, string mode)
    {
        var (line, _, overGate) = LookAssembler.BudgetLine($"[peoplebuild] lodH look {look}", measured, Target, Gate);
        if (JfMeasured.TryGetValue(look, out var jf))
            line += string.Create(System.Globalization.CultureInfo.InvariantCulture, $" jf={jf} ({100.0 * (measured - jf) / jf:+0.0;-0.0}%)");
        return (line, mode == DetailBudgets.Enforce && overGate);
    }

    /// <summary>The theta-seam split's unreferenced copies on the bare Planoman standard.long base at LOD-H: 0. Request
    /// AR2b-1 typed 1 here (9,936 assembled, 9,935 referenced); F8 landed the split's move (a vertex every corner of which
    /// crosses the seam is raised in place, never copied into an orphan) with WE's chart checker, and re-typed it.</summary>
    private const int KnownSeamOrphans = 0;

    private static readonly LevelVariant H = LevelVariant.For(GearGrammar.DetailLevel.LodH, LayeredLooks.Details.Value.Levels);

    /// <summary>A look at LOD-H as JF's probe assembled it: the base and every piece meshed at LOD0 and through F2c's real
    /// LOD-H makers, then the people assembly at "h" (the channels and the theta-seam split included).</summary>
    private static PeopleArrays AtLodH(LookAssembler asm, LookRecipe look)
    {
        var kit = PeopleShipped.Kit.Value;
        var bm = asm.MeshBase(kit, look.Race, look.Build, look.Head, new[] { 0 });
        asm.MeshLevel(bm, "h", kit.BaseRecipe(look.Race, look.Build, look.Head, H));
        var pieces = look.Pieces.Select(p =>
        {
            var m = asm.MeshPiece(PeopleShipped.Builder.Value, look.Race, look.Build, look.Head, p, look.Muted, new[] { 0 });
            asm.MeshLevel(m, "h", PeopleShipped.Builder.Value.Build(look.Race, look.Build, look.Head, p, look.Muted, H).Recipe);
            return m;
        }).ToArray();
        return asm.AssemblePeople(look, bm, pieces, "h", out _);
    }

    [Fact]
    public void AFixtureLookTenPercentOverIsAFlagAndRedOnlyUnderEnforce()
    {
        var over = (int)Math.Ceiling(Gate * 1.10);
        var (report, redReport) = Check("fixture.over", over, DetailBudgets.Report);
        var (_, redEnforce) = Check("fixture.over", over, DetailBudgets.Enforce);
        _out.WriteLine(report);
        Assert.EndsWith("over-target over-gate", report);
        Assert.False(redReport);
        Assert.True(redEnforce);
        var (fits, redFits) = Check("fixture.fits", Target, DetailBudgets.Enforce);
        Assert.DoesNotContain("over-", fits, StringComparison.Ordinal);
        Assert.False(redFits);
    }

    [Fact]
    public void TheCountIsTheIndependentRecountOnAFixtureOfKnownSize()
    {
        // The bare Planoman base at LOD-H (no piece, so no mask): the share count is exactly the base's referenced LOD-H vertices,
        // and the people assembly's every vertex is referenced by a triangle (its theta-seam copies included).
        var asm = LayeredLooks.Assembler();
        var look = LayeredLooks.Look(Array.Empty<LookPiece>());
        var kit = PeopleShipped.Kit.Value;
        var bm = asm.MeshBase(kit, look.Build, look.Head, new[] { 0 });
        asm.MeshLevel(bm, "h", kit.BaseRecipe(look.Race, look.Build, look.Head, H));
        // The known size: the base's LOD-H vertices that a triangle references (the mesher can leave a vertex no triangle
        // uses; the assembly keeps only referenced vertices, as it always has).
        var meshed = bm.LevelOf("h")!.Arrays;
        var known = meshed.IndicesCcw.Concat(meshed.FlameIndicesCcw).Distinct().Count();
        Assert.Equal(known, asm.CountShares(look, bm, [], "h").Total);
        var people = asm.AssemblePeople(look, bm, [], "h", out _);
        var referenced = people.Core.IndicesCcw.Concat(people.Core.FlameIndicesCcw).Distinct().Count();
        // The printed LOD-H number is the people assembly's (the channels' theta-seam split appends its copies); every
        // copy must be one more referenced vertex. Request AR2b-1 found ONE appended vertex no triangle referenced on this
        // base (9,936 assembled, 9,935 referenced); F8's split moves such a vertex instead of copying it, so the count is
        // typed 0 and any orphan the split ever leaves again turns this line red.
        _out.WriteLine($"bare base LOD-H: {meshed.Positions.Length} meshed, {known} referenced, {people.Core.Positions.Length} assembled ({people.Core.Positions.Length - known} seam copies), {referenced} referenced after");
        Assert.True(people.Core.Positions.Length >= known);
        Assert.Equal(KnownSeamOrphans, people.Core.Positions.Length - referenced);
        var (line, red) = Check("planoman_bare", people.Core.Positions.Length, Mode);
        _out.WriteLine(line);
        Assert.False(red, line);
    }

    [Fact]
    public void JFsLooksPrintAgainstJFsFigures()
    {
        // The two of JF's probe-7 looks this suite can make without a sibling task: the bare Versyn and the T4 heavy head
        // to toe as stacked legacy pieces (JF's heavy4: the heavy families of every armor slot at step 4).
        var asm = LayeredLooks.Assembler();
        var kit = PeopleShipped.Catalog.Value;
        // The bare Versyn as the player's race preview draws it: the race's base and its name-feature pieces, nothing worn.
        var versyn = PlayerLook.For(new Game1.Core.Data.EquipmentManager(), new PlayerLookState(null, "versyn"), PeopleShipped.Context.Value);
        Assert.Equal("versyn", versyn.Race);
        var worn = new List<LookPiece>();
        foreach (var slot in new[] { "chestplate", "helmet", "gauntlets", "leggings", "boots" })
        {
            if (!kit.Families[slot].TryGetValue("heavy", out var f)) continue;
            var variant = f.VariantsAt(4).Count == 0 ? -1 : 0;
            worn.AddRange(kit.PiecesFor(f, 4, variant).Select(id => PeopleShipped.Worn(kit.Pieces[id], f.BaseMaterial == "item" ? "iron" : f.BaseMaterial)));
        }
        var heavy = new LookRecipe
        {
            KitVersion = kit.KitVersion, Build = "standard", Head = "round", SkinTone = kit.Player.Skin, HairTone = kit.Player.HairTone,
            UnderlayerTint = kit.Player.Underlayer, Muted = false, ArmSplayDeg = 12.5f, Pieces = PeopleShipped.Finish(worn, "standard"),
            Held = Array.Empty<HeldLook>(), Flair = Array.Empty<FlairItem>(), Mark = true, DevMarker = false, Notices = Array.Empty<string>(),
        };
        foreach (var (name, look) in new[] { ("versyn_bare", versyn), ("heavy4", heavy) })
        {
            var a = AtLodH(asm, look);
            var n = a.Core.Positions.Length;
            Assert.True(n > 0, $"{name}: no LOD-H count (a report-only row with no number is red, D187)");
            var (line, red) = Check(name, n, Mode);
            _out.WriteLine($"{line} pieces={look.Pieces.Count}");
            Assert.False(red, line);
        }
    }
}
