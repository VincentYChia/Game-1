using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// The width envelope's estimate (people spec 9.1, D10, D107; W0d, re-typed by S7a for revision 3). Every row of
/// section 9.1's REVISION-3 table ("the envelope on the heroic body") is typed here with its own inputs and G's body,
/// and the estimate must give the row's R. The kit is never read for a row (spec 9.1): T13 calls the same function
/// with the shipped kit's values, so a tuned kit is compared with its own estimate, while these rows keep the design
/// honest. The one read of the kit is the assertion that the composed Planoman IS the body typed here
/// (RaceTree.EnvelopeBodyOf), so the typed constants cannot drift from the shipped G unseen.
///
/// G's body (spec 3.1.1a, 9.1): shoulder z 0.1359, shoulder-to-fist drop 0.4205, the fist 0.023 ahead of the axis,
/// its lateral radius 0.0369, and G's arm and leg profiles. G keeps revision 2's arm lever on purpose (D91), so the
/// bare-handed rows hold; what moves is everything placed by the canonical frame (D100): a sleeve end authored at a
/// canonical arm s sits at G's mapped s (its drop, forward offset and loft radius are read there), and a panel's top
/// and bottom are mapped heights (a robe panel authored 0.40 long is 0.4845 long on G and hangs from body y 0.6089,
/// over G's thicker thigh). The row inputs are the spec's scratch model's (`scratchpad/w15/rev3/env.py`): the arm
/// point on G's hanging spline at the mapped s, the loft radius by linear interpolation between G's profile keys
/// (extrapolated above the hip, 0.0702, where a panel's mapped top lies above the hip joint), and the canonical
/// heights mapped through G's landmarks. They are typed, never recomputed, so the PREDICTION can fail.
///
/// What these hold, and the mutation that turns each red:
/// - Each typed row equals its R to the table's rounding (drop the hand's forward offset from Hand: the bare-hand
///   rows go red; drop the limb factor: the broad rows go red; read the panel's side from the outer side instead of
///   the front: the diagonal rows go red; give the bare-hand rows revision 2's lever, EnvelopeBody.Revision2, in place
///   of G's: all seven go red; type G's shoulder z as revision 2's 0.135: the bare-hand and sleeve rows and the
///   composed-body row go red; both seen at S7a, which is how the redo of W0d's table was shown to bite).
/// - The composed Planoman's EnvelopeBody equals G's typed constants on every build (EnvelopeBodyOf is unbuilt, so one
///   body serves all three; type 0.135 for the shoulder: red).
/// - D107: every row of the player's build (standard) is inside hitRadius + epsilon (0.405), except the hems section
///   9.1 names as over at revision 2's flares (the robe's front and outer panels at 12 degrees, the robe's diagonal at
///   10), which W2c flattens first; those must still estimate over, so a stale "over" mark cannot hide a row that
///   fits or the reverse. The widest bare-handed case is the broad heavy chest, 0.388 (G keeps the lever).
/// - The bulk cue survives the builds (D31, spec 9.1 and 9.4): splay moves the standard hand about 0.043 from light to
///   heavy, a build at most 0.024 at one splay on the broad side.
/// - The function is pure: the same inputs give the same bits.
///
/// The knee pieces (the medium kneepad's spike, the heavy tasset lame, the light knee guard) and the exempt rows are
/// not typed: section 9.1 gives the knee pieces as ranges ("about 0.40-0.43"; the measurement decides, at Gate 2S
/// and W2c), and the exempt rows are re-estimated in S7a's records with RaceTree.EnvelopeBodyOf, not in the spec.
/// </summary>
public class EnvelopeEstimateTests
{
    private readonly ITestOutputHelper _out;

    public EnvelopeEstimateTests(ITestOutputHelper output) => _out = output;

    // The builds of spec 3.1.2 (G keeps them: 1.62, 1.70 and 1.76 tiles): (fit, armZ, limb).
    private const double StdFit = 1.475, StdZ = 1.00, StdLimb = 1.00;
    private const double SlimFit = 1.405, SlimZ = 0.97, SlimLimb = 0.94;
    private const double BroadFit = 1.530, BroadZ = 1.03, BroadLimb = 1.07;

    /// <summary>G (spec 3.1.1a), typed: the arm's lever in the hanging frame and the fist, and the lateral radius b of
    /// the arm and leg lofts at their keys. Never read from the kit (spec 9.1, RV3R-31).</summary>
    internal static readonly EnvelopeBody G = new(
        0.1359, 0.4205, 0.023, 0.0369,
        new[] { 0.0, 0.1957, 0.4788, 0.5781, 0.8894, 1.0 }, new[] { 0.0438, 0.0415, 0.0334, 0.0369, 0.0242, 0.0242 },
        new[] { 0.0, 0.2122, 0.3608, 0.4244, 0.5694, 0.8526, 1.0 }, new[] { 0.0691, 0.0599, 0.0426, 0.0392, 0.0449, 0.0253, 0.0253 });

    // G's leg: its root z 0.0645 (times the build's legZ), its thickest leg shell 0.022 (the robe trousers' billow
    // band under a hem, as revision 2's table), and the leg loft's radius where each panel's MAPPED top lies (before
    // limb): 0.0702 at the mapped 0.52 (body y 0.6089, above the hip joint, the model's linear extrapolation), 0.0691
    // at the mapped 0.50 (the hip, 0.5933), 0.0611 at the mapped 0.40 (0.4756, leg s 0.185).
    private const double LegRootZ = 0.0645, ThickestLegShell = 0.022;
    private const double LegRAt052 = 0.0702, LegRAt050 = 0.0691, LegRAt040 = 0.0611;

    // The mapped lengths (D100 rule 2: mapped(top) - mapped(top - length)): a robe panel 0.40 from 0.52 is 0.4845; a
    // tasset 0.20 is 0.2275; a tunic hem 0.12 is 0.1333; the peplum 0.15 from 0.50 is 0.1765; the mail tier 0.22 from
    // 0.40 is 0.2719; the padded side skirt 0.14 from 0.52 is 0.1569.
    private const double RobeL = 0.4845, TassetL = 0.2275, TunicL = 0.1333, PeplumL = 0.1765, TierL = 0.2719, SideSkirtL = 0.1569;

    /// <summary>One typed row: its name, the estimate from the row's own terms, the table's R, whether it is a body
    /// row (against 0.405) or an exempt one, the player's build or not (D107: only the player's build is gated), and
    /// whether section 9.1 names it as over the line at revision 2's flares (W2c's first tuning).</summary>
    public sealed record Row(string Name, double Estimate, double TableR, bool PlayerBuild, bool OverForW2c = false, double Tolerance = 0.0006);

    private static double Hand(double fit, double armZ, double limb, double splay) => EnvelopeEstimate.Hand(G, fit, armZ, limb, splay, G.HandLateralR, 0);

    private static double Panel(bool broad, double legR, double standoff, double thick, double length, double flare, double halfWidth, double side)
        => EnvelopeEstimate.Panel(G, broad ? BroadFit : StdFit, LegRootZ * (broad ? BroadZ : StdZ), legR * (broad ? BroadLimb : StdLimb),
                                  ThickestLegShell, standoff, thick, length, flare, halfWidth, side);

    public static IEnumerable<Row> Rows()
    {
        // Bare hands at each family's splay (R_hand: the fist's lateral radius 0.0369 at G's lever). The standard heavy
        // cell is typed 0.365 by the spec and estimates 0.3644 (S1b's cell report: it rounds to 0.364), so it is held to
        // 0.001, which still sees a dropped forward offset (0.002 here) or revision 2's lever under G's fist (0.366).
        yield return new("standard, light or robes chest (6), bare hands", Hand(StdFit, StdZ, StdLimb, 6), 0.322, true);
        yield return new("standard, medium chest (8), bare hands", Hand(StdFit, StdZ, StdLimb, 8), 0.343, true);
        yield return new("standard, heavy chest (10), bare hands", Hand(StdFit, StdZ, StdLimb, 10), 0.365, true, Tolerance: 0.001);
        yield return new("slim, heavy chest (10), bare hands", Hand(SlimFit, SlimZ, SlimLimb, 10), 0.338, false);
        yield return new("broad, light chest (6), bare hands", Hand(BroadFit, BroadZ, BroadLimb, 6), 0.344, false);
        yield return new("broad, medium chest (8), bare hands", Hand(BroadFit, BroadZ, BroadLimb, 8), 0.366, false);
        yield return new("broad, heavy chest (10), bare hands", Hand(BroadFit, BroadZ, BroadLimb, 10), 0.388, false);
        // Sleeve ends and arm-borne pieces at G's mapped arm s (rule 1): (forward, drop) are the hanging spline's point
        // there, the radius the arm loft's there.
        yield return new("broad, robes (6), the bell cuff at the wrist (t 0.030)", EnvelopeEstimate.Hand(G, BroadFit, BroadZ, BroadLimb, 6, 0.0242, 0.030), 0.369, false);
        yield return new("broad, mail sleeve end at canonical s 0.82 (G's 0.835; 8, t 0.020)", EnvelopeEstimate.Arm(G, BroadFit, BroadZ, BroadLimb, 8, 0.0142, 0.3516, 0.0264, 0.020), 0.364, false);
        yield return new("broad, full-plate sleeve end at canonical s 0.55 (G's 0.575; 10, t 0.030)", EnvelopeEstimate.Arm(G, BroadFit, BroadZ, BroadLimb, 10, 0.0096, 0.2423, 0.0368, 0.030), 0.385, false);
        yield return new("broad, robes (6), the mantle bell at canonical s 0.36 (G's 0.383)", EnvelopeEstimate.Arm(G, BroadFit, BroadZ, BroadLimb, 6, 0.0063, 0.1614, 0.0361, 0.0198 + 0.006 + 0.033), 0.389, false);
        yield return new("broad, padded (8), the puff at canonical s 0.24 (G's 0.256)", EnvelopeEstimate.Arm(G, BroadFit, BroadZ, BroadLimb, 8, 0.0042, 0.1076, 0.0398, 0.022 + 0.006 + 0.030), 0.391, false);
        yield return new("broad, mail (8), the tippet at canonical s 0.40 (G's 0.426)", EnvelopeEstimate.Arm(G, BroadFit, BroadZ, BroadLimb, 8, 0.0071, 0.1794, 0.0349, 0.020 + 0.006 + 0.024), 0.386, false);
        // Hems on the player's build and the broad one (reported, D107), side measured from the front toward outer.
        foreach (var broad in new[] { false, true })
        {
            var b = broad ? "broad" : "standard";
            double R(double std, double brd) => broad ? brd : std;
            yield return new($"{b}, robe front and outer panels' hem, flare 12 (revision 2's)", Panel(broad, LegRAt052, 0.010, 0.010, RobeL, 12, 0.0475, 90), R(0.415, 0.441), !broad, OverForW2c: true);
            yield return new($"{b}, robe front and outer panels' hem, flare 10", Panel(broad, LegRAt052, 0.010, 0.010, RobeL, 10, 0.0475, 90), R(0.391, 0.416), !broad);
            yield return new($"{b}, robe front and outer panels' hem, flare 9", Panel(broad, LegRAt052, 0.010, 0.010, RobeL, 9, 0.0475, 90), R(0.379, 0.403), !broad);
            yield return new($"{b}, robe diagonal panel (45), flare 10 (revision 2's), standoff 0.032", Panel(broad, LegRAt052, 0.032, 0.010, RobeL, 10, 0.0475, 45), R(0.413, 0.438), !broad, OverForW2c: true);
            yield return new($"{b}, robe diagonal panel (45), flare 8", Panel(broad, LegRAt052, 0.032, 0.010, RobeL, 8, 0.0475, 45), R(0.390, 0.414), !broad);
            yield return new($"{b}, robe diagonal panel (45), flare 7", Panel(broad, LegRAt052, 0.032, 0.010, RobeL, 7, 0.0475, 45), R(0.378, 0.402), !broad);
            yield return new($"{b}, light peplum (45), flare 24, standoff 0.040", Panel(broad, LegRAt050, 0.040, 0.010, PeplumL, 24, 0.045, 45), R(0.404, 0.429), !broad);
            yield return new($"{b}, light peplum (45), flare 22", Panel(broad, LegRAt050, 0.040, 0.010, PeplumL, 22, 0.045, 45), R(0.396, 0.421), !broad);
            yield return new($"{b}, light peplum (45), flare 18", Panel(broad, LegRAt050, 0.040, 0.010, PeplumL, 18, 0.045, 45), R(0.380, 0.404), !broad);
            yield return new($"{b}, mail tier (60), flare 12, from canonical y 0.40", Panel(broad, LegRAt040, 0.046, 0.008, TierL, 12, 0.05, 60), R(0.387, 0.411), !broad);
            yield return new($"{b}, padded side skirt (45), flare 12", Panel(broad, LegRAt052, 0.038, 0.016, SideSkirtL, 12, 0.05, 45), R(0.360, 0.383), !broad);
            yield return new($"{b}, plate tasset hem (8)", Panel(broad, LegRAt052, 0.010, 0.012, TassetL, 8, 0.045, 90), R(0.317, 0.339), !broad);
            yield return new($"{b}, light tunic hem (6)", Panel(broad, LegRAt052, 0.010, 0.008, TunicL, 6, 0.045, 90), R(0.286, 0.307), !broad);
            // The widest torso shell in armour: G's chest half-width b 0.1244 (torso key s 0.7333) plus the plate's 0.049.
            yield return new($"{b}, plate torso at the chest", EnvelopeEstimate.Sum(G, broad ? BroadFit : StdFit, 0.1244, 0.049), R(0.256, 0.265), !broad);
        }
    }

    public static TheoryData<string> RowNames()
    {
        var d = new TheoryData<string>();
        foreach (var r in Rows()) d.Add(r.Name);
        return d;
    }

    [Theory]
    [MemberData(nameof(RowNames))]
    public void EachTypedRowGivesItsR(string name)
    {
        var row = Rows().Single(r => r.Name == name);
        _out.WriteLine($"{row.Name}: estimate {row.Estimate:0.0000}, table {row.TableR:0.000}");
        Assert.InRange(row.Estimate, row.TableR - row.Tolerance, row.TableR + row.Tolerance);
    }

    [Fact]
    public void TheComposedPlanomanIsGsBody()
    {
        // Spec 14 S7a, RV3R-31: the typed constants above are G's, and the shipped kit's Planoman composes to them on
        // every build (EnvelopeBodyOf returns the body UNBUILT, so the estimate applies armZ and limb once).
        var (kit, warning, _) = KitCatalog.Load(LookConfigTests.Root);
        Assert.Null(warning);
        foreach (var build in new[] { "slim", "standard", "broad" })
        {
            var body = RaceTree.EnvelopeBodyOf(kit!, KitCatalog.Planoman, build);
            _out.WriteLine($"{build}: shoulder z {body.ShoulderZ:0.000000}, drop {body.HandDrop:0.000000}, forward {body.HandForward:0.000000}, fist {body.HandLateralR:0.000000}");
            Assert.True(body.SameAs(G, 1e-9), $"{build}: the composed Planoman is not G's typed body");
        }
        Assert.False(EnvelopeBody.Revision2.SameAs(G, 1e-4));
    }

    [Fact]
    public void ThePlayersBuildFitsAndTheNamedHemsAreW2cs()
    {
        // D107: T13 gates the player's build (standard) at hitRadius + epsilon = 0.405; the other builds are measured
        // and reported. Section 9.1's revision-3 "what it means": on the player's build every arm case and every torso
        // shell fits with room; the robe hems at revision 2's flares are over and are W2c's first lever (their flare).
        foreach (var r in Rows().Where(r => r.PlayerBuild))
        {
            if (r.OverForW2c) Assert.True(r.Estimate > 0.405, $"{r.Name}: {r.Estimate:0.0000} fits, but section 9.1 names it as over");
            else Assert.True(r.Estimate <= 0.405, $"{r.Name}: {r.Estimate:0.0000}");
        }
        // W2c's starting proposal flattens them inside the 0.390 margin it keeps for the rest frame's residual.
        Assert.True(Rows().Single(r => r.Name == "standard, robe front and outer panels' hem, flare 10").Estimate <= 0.392);
        Assert.True(Rows().Single(r => r.Name == "standard, robe diagonal panel (45), flare 8").Estimate <= 0.390);
        // The widest bare-handed case is still the broad heavy chest, and G keeps it at revision 2's 0.388-0.389.
        var bare = Rows().Where(r => r.Name.Contains("bare hands", StringComparison.Ordinal)).MaxBy(r => r.Estimate)!;
        _out.WriteLine($"widest bare-handed row: {bare.Name} {bare.Estimate:0.0000}");
        Assert.Equal("broad, heavy chest (10), bare hands", bare.Name);
        Assert.Equal(0.388, bare.Estimate, 3);
    }

    [Fact]
    public void TheBulkCueSurvivesTheBuilds()
    {
        // D31, spec 9.1: G's standard hand moves from 0.322 (light) to 0.343 (medium) to 0.365 (heavy), while the broad
        // build moves it by at most 0.024 at one splay, so the shoulder layout and the hem carry the weight read where
        // splay alone is small (T11 measures it; this is the estimate's half).
        var light = Hand(StdFit, StdZ, StdLimb, 6);
        var heavy = Hand(StdFit, StdZ, StdLimb, 10);
        Assert.InRange(heavy - light, 0.041, 0.044);
        var widestBuildStep = 0.0;
        foreach (var splay in new[] { 6.0, 8.0, 10.0 })
        {
            var std = Hand(StdFit, StdZ, StdLimb, splay);
            var slim = Hand(SlimFit, SlimZ, SlimLimb, splay);
            var broad = Hand(BroadFit, BroadZ, BroadLimb, splay);
            _out.WriteLine($"splay {splay}: slim {slim:0.0000} (-{std - slim:0.0000}) std {std:0.0000} broad {broad:0.0000} (+{broad - std:0.0000})");
            // The broad side is the spec's "at most 0.024"; the slim side runs a little past it (0.026 at 10 degrees on
            // G, as on revision 2, W0d's records): what must hold is the read, below.
            Assert.True(broad - std <= 0.024 + 1e-9, $"splay {splay}: broad {broad:0.0000} std {std:0.0000}");
            widestBuildStep = Math.Max(widestBuildStep, Math.Max(std - slim, broad - std));
        }
        // The weight read beats the build read: light to heavy moves the hand further than any build at one splay.
        Assert.True(heavy - light > widestBuildStep * 1.5, $"weight {heavy - light:0.0000} vs build {widestBuildStep:0.0000}");
    }

    [Fact]
    public void TheHandsOffsetsAreInTheLever()
    {
        // COR-1: revision 0 used the shoulder-to-wrist lever and dropped the hand's lateral and forward offsets,
        // predicting 0.05 too little. On G the fist sits 0.023 ahead of the axis (revision 2's 0.04), worth about 0.002
        // at the broad heavy case, and its lateral radius about 0.060: both are in Hand.
        var with = Hand(BroadFit, BroadZ, BroadLimb, 10);
        var noForward = EnvelopeEstimate.Arm(G, BroadFit, BroadZ, BroadLimb, 10, 0, G.HandDrop, G.HandLateralR, 0);
        var noRadius = EnvelopeEstimate.Arm(G, BroadFit, BroadZ, BroadLimb, 10, G.HandForward, G.HandDrop, 0, 0);
        Assert.True(with - noForward > 0.0015, $"{with:0.0000} vs {noForward:0.0000}");
        Assert.Equal(BroadFit * G.HandLateralR * BroadLimb, with - noRadius, 12);
        Assert.Equal(0.1359 * 1.03 + 0.4205 * Math.Sin(10 * Math.PI / 180), EnvelopeEstimate.ArmLateral(G, 1.03, 0.4205, 10), 12);
    }

    [Fact]
    public void TheEstimateIsPure()
    {
        var a = Rows().Select(r => BitConverter.DoubleToInt64Bits(r.Estimate)).ToArray();
        var b = Rows().Select(r => BitConverter.DoubleToInt64Bits(r.Estimate)).ToArray();
        Assert.Equal(a, b);
    }
}
