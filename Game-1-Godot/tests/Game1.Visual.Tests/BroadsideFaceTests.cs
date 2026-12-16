using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// CT-8, THE BROADSIDE FACE (audit Stage 2, ledger S2-O01 and S2-O05; PLAN_DELTA row CT-8).
///
/// WHY. PeopleLab's broadside rungs (near, near_tq, eye8, game14, eye14) once placed EVERY held item as a blade: its +X to
/// the screen's right, its +Z up, its Y to the lens. A bow's limbs and a shield's board lie across the grip instead, so
/// the rig drew a bow as a short cylinder and a shield as its rim, and every area and outline number on the five classes
/// measured thickness - silently: the pictures still came out and the records still passed. CT-8 reads the face from the
/// item's own built geometry (PeopleLab.Weapons.cs's BroadsideFaceOf: an item that spans across its grip shows its
/// thinnest axis to the lens). PeopleLab is engine-bound and linked into no test project, so, like
/// <see cref="HeldFramingSourceTests"/>, the code's rules are held AS TEXT (comments stripped):
///   1. the placement turns by the face (<c>* face.Turn</c>) read from the item's own points, and FitDist, PlaceSliceItem
///      and CaptureSliceItem all hand their item's points to it, so the fit and the draw can never place two ways;
///   2. the face code reads no class, chassis or form word (every id of the loaded weapon-parts-*.json files, and no
///      Family, Chassis or ItemId member): a new chassis lying across its grip is shown by its face with no edit;
///   3. fp42's "span across the grip" note and the face read ONE helper (SpansAcrossGrip), and its numbers are the ones
///      the data margins below are held against (2x, ProudShare 0.05);
///   4. the slice's rungs include near_tq (the done-when's off-frame check at near and near_tq for every class);
///   5. the broadside record's grip-to-tip axis is the screen's right for every item (review rv-S2.CT-8 #1), so the
///      weapons sheet's frame readings never go n/a on a face-turned board.
/// And the DATA is held clear of the rule's thresholds (<see cref="EveryHeldItemSitsClearOfTheFaceThresholds"/>), so no
/// tier, style or form sits where a rounding could turn it a quarter: every composed item of every chassis, T1-T4, styles
/// 0 and 3. Every band is fixed here before measuring.
///
/// HOW IT FAILS: <see cref="TheChecksSeeTheirMutations"/> drops the turn, feeds the fit no points, adds a class word and
/// puts fp42's old inline read back, in memory, on every run, and asserts each check turns red.
/// </summary>
public sealed class BroadsideFaceTests(ITestOutputHelper output)
{
    private static string WeaponsPath => Path.Combine(BodyTestGates.GodotRoot, "scripts", "tools", "PeopleLab.Weapons.cs");

    private const string FaceOf = "private static BroadsideFace BroadsideFaceOf(";
    private const string Spans = "private static bool SpansAcrossGrip(";
    private const string Placement = "BroadsidePlacement(View v, IReadOnlyList<Vector3> points)";
    private const string Place = "private (Vector3 Grip, Vector3 Axis) PlaceSliceItem(";
    private const string Fit = "private float FitDist(";
    private const string Capture = "private async Task CaptureSliceItem(";
    private const string Views = "private List<View> SliceViews(";

    // ---- the code, as text ----------------------------------------------------------------------------------------

    /// <summary>Rule 1's problems (comments stripped); empty is green.</summary>
    internal static List<string> PlacementProblems(string code)
    {
        var problems = new List<string>();
        var placement = PeopleHookSourceTests.MethodBody(code, Placement);
        if (placement.Length == 0) return new List<string> { "no BroadsidePlacement(View v, IReadOnlyList<Vector3> points)" };
        if (!Regex.IsMatch(placement, @"var\s+face\s*=\s*BroadsideFaceOf\(\s*points\s*\)\s*;"))
            problems.Add("BroadsidePlacement does not read the face from the item's own points (var face = BroadsideFaceOf(points);)");
        if (!Regex.IsMatch(placement, @"\*\s*face\.Turn\s*;"))
            problems.Add("BroadsidePlacement does not turn the item by its face (... * face.Turn;)");
        if (!PeopleHookSourceTests.MethodBody(code, Fit).Contains("BroadsidePlacement(v, points)", StringComparison.Ordinal))
            problems.Add("FitDist does not fit to the placement of the item's own points (BroadsidePlacement(v, points))");
        if (!PeopleHookSourceTests.MethodBody(code, Place).Contains("BroadsidePlacement(v, points)", StringComparison.Ordinal))
            problems.Add("PlaceSliceItem does not draw the placement of the item's own points (BroadsidePlacement(v, points))");
        if (!PeopleHookSourceTests.MethodBody(code, Capture).Contains("PlaceSliceItem(node, v, how.Points)", StringComparison.Ordinal))
            problems.Add("CaptureSliceItem does not place each item by its own built points (PlaceSliceItem(node, v, how.Points))");
        if (Regex.Matches(code, @"\bBroadsidePlacement\(").Count != 3)
            problems.Add($"BroadsidePlacement appears {Regex.Matches(code, @"\bBroadsidePlacement\(").Count} times (want its declaration, FitDist's and PlaceSliceItem's calls)");
        return problems;
    }

    /// <summary>Rule 2's problems: <paramref name="words"/> are every class, chassis and form id the data loads.</summary>
    internal static List<string> NamedWordProblems(string code, IEnumerable<string> words)
    {
        var problems = new List<string>();
        foreach (var sig in new[] { FaceOf, Spans, Placement, Place })
        {
            var body = PeopleHookSourceTests.MethodBody(code, sig);
            if (body.Length == 0)
            {
                problems.Add($"no {sig}...");
                continue;
            }
            foreach (var w in words.Distinct(StringComparer.Ordinal))
                if (Regex.IsMatch(body, @"(?<![\w])" + Regex.Escape(w) + @"(?![\w])"))
                    problems.Add($"{sig.Trim('(')}: names the data word '{w}' (the face must come from the item's own geometry)");
            foreach (var m in new[] { "Family", "Chassis", "ItemId" })
                if (Regex.IsMatch(body, @"\." + m + @"\b"))
                    problems.Add($"{sig.Trim('(')}: reads .{m} (the face must come from the item's own geometry)");
        }
        return problems;
    }

    /// <summary>Rule 3's problems; empty is green.</summary>
    internal static List<string> OneReadProblems(string code)
    {
        var problems = new List<string>();
        var spans = PeopleHookSourceTests.MethodBody(code, Spans);
        if (!spans.Contains("MathF.Max(Span(q => q.Y), Span(q => q.Z)) > 2f * Span(q => q.X)", StringComparison.Ordinal))
            problems.Add("SpansAcrossGrip is not 'span in Y or Z over twice the span in X' (the margins below are held to 2x)");
        if (!PeopleHookSourceTests.MethodBody(code, FaceOf).Contains("if (!SpansAcrossGrip(points)) return BroadsideFace.Blade;", StringComparison.Ordinal))
            problems.Add("BroadsideFaceOf does not start from SpansAcrossGrip (a blade-like item keeps the first rule)");
        if (!PeopleHookSourceTests.MethodBody(code, Capture).Contains("var spanWide = SpansAcrossGrip(how.Points);", StringComparison.Ordinal))
            problems.Add("fp42's note does not read SpansAcrossGrip (two reads of one fact can drift)");
        if (!Regex.IsMatch(code, @"private\s+const\s+float\s+ProudShare\s*=\s*0\.05f\s*;"))
            problems.Add("ProudShare is not 0.05f (the margins below are held to it)");
        return problems;
    }

    /// <summary>Rule 5's problems (review rv-S2.CT-8 #1): the broadside record's grip-to-tip axis is the screen's right
    /// for EVERY item, face-turned or not. A board turned to its face has its own +X on the lens axis, so returning it put
    /// the tip pixel on the grip pixel and the weapons sheet's every frame reading went n/a, silently. Empty is green.</summary>
    internal static List<string> RecordAxisProblems(string code)
    {
        var body = PeopleHookSourceTests.MethodBody(code, Place);
        var problems = new List<string>();
        if (!Regex.IsMatch(body, @"return\s*\(\s*grip\s*,\s*right\s*\)\s*;"))
            problems.Add("PlaceSliceItem's broadside return is not (grip, right): the record's grip-to-tip axis must lie in the image plane");
        if (Regex.IsMatch(body, @"\bbasis\.X\b"))
            problems.Add("PlaceSliceItem's broadside path reads basis.X: a face-turned board's +X points at the lens (tip pixel == grip pixel)");
        return problems;
    }

    /// <summary>Rule 4's problems; empty is green.</summary>
    internal static List<string> NearTqProblems(string code)
    {
        var body = PeopleHookSourceTests.MethodBody(code, Views);
        return Regex.IsMatch(body, @"new\(\s*""near_tq""\s*,\s*tq\s*,[^;]*\{\s*ItemTwist\s*=\s*tq\s*\}")
            ? new List<string>()
            : new List<string> { "SliceViews has no near_tq rung turned by the tq twist" };
    }

    private static IEnumerable<string> DataWords()
    {
        var parts = HeldBuildKit.Weapons.Parts!;
        return parts.Files.Select(f => f.Chassis)
            .Concat(parts.Files.SelectMany(f => f.Classes).Select(c => c.Id))
            .Concat(parts.Files.SelectMany(f => f.Forms).Select(f => f.Id))
            .Concat(HeldBuildKit.Weapons.ChassisRows.Select(c => c.Id));
    }

    private static string WeaponsCode() => PeopleHookSourceTests.Code(File.ReadAllText(WeaponsPath));

    [Fact]
    public void ThePlacementTurnsByTheItemsOwnFace()
    {
        var problems = PlacementProblems(WeaponsCode());
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void TheFaceNamesNoClassChassisOrForm()
    {
        var problems = NamedWordProblems(WeaponsCode(), DataWords());
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void Fp42AndTheFaceReadOneSpan()
    {
        var problems = OneReadProblems(WeaponsCode());
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void TheSliceHasNearTq()
    {
        var problems = NearTqProblems(WeaponsCode());
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void TheRecordAxisStaysInTheImagePlane()
    {
        var problems = RecordAxisProblems(WeaponsCode());
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void TheChecksSeeTheirMutations()
    {
        var code = WeaponsCode();
        Assert.Empty(PlacementProblems(code));
        // The turn dropped (the pre-CT-8 basis): rule 1 must see it.
        Assert.NotEmpty(PlacementProblems(Regex.Replace(code, @"\s*\*\s*face\.Turn\s*;", ";")));
        // The fit fed no points (the fit and the draw place two ways): rule 1 must see it.
        Assert.NotEmpty(PlacementProblems(code.Replace("BroadsidePlacement(v, points);\n        var t = MathF.Tan",
                                                       "BroadsidePlacement(v, Array.Empty<Vector3>());\n        var t = MathF.Tan", StringComparison.Ordinal)));
        // A class word in the face code: rule 2 must see it.
        var words = DataWords().ToList();
        Assert.Contains("bow", words);
        Assert.NotEmpty(NamedWordProblems(code.Replace("if (!SpansAcrossGrip(points)) return BroadsideFace.Blade;",
                                                       "if (!SpansAcrossGrip(points) && \"bow\" != \"\") return BroadsideFace.Blade;", StringComparison.Ordinal), words));
        // A chassis read in the placement: rule 2 must see it.
        Assert.NotEmpty(NamedWordProblems(code.Replace("var face = BroadsideFaceOf(points);",
                                                       "var face = BroadsideFaceOf(points); var ch = spec.Key.Family;", StringComparison.Ordinal), words));
        // fp42's old inline read put back: rule 3 must see it.
        Assert.NotEmpty(OneReadProblems(code.Replace("var spanWide = SpansAcrossGrip(how.Points);",
                                                     "var spanWide = how.Points.Length > 0;", StringComparison.Ordinal)));
        // The threshold moved: rule 3 must see it.
        Assert.NotEmpty(OneReadProblems(code.Replace("> 2f * Span(q => q.X)", "> 1.5f * Span(q => q.X)", StringComparison.Ordinal)));
        // The first pass's record axis put back (a face-turned item returns its own +X): rule 5 must see it.
        Assert.Empty(RecordAxisProblems(code));
        Assert.NotEmpty(RecordAxisProblems(code.Replace("return (grip, right);",
                                                        "return (grip, BroadsideFaceOf(points).Across ? basis.X.Normalized() : right);", StringComparison.Ordinal)));
        // near_tq dropped: rule 4 must see it.
        Assert.NotEmpty(NearTqProblems(Regex.Replace(code, @"new\(\s*""near_tq""[^\n]*\n", "")));
    }

    // ---- the data's margins ---------------------------------------------------------------------------------------

    /// <summary>The span-across-grip ratio (max(span Y, span Z) / span X; the rule's line is 2) is never inside this band:
    /// every item is either clearly along its grip or clearly across it. Fixed before measuring.</summary>
    private const double SpanBandLo = 1.5, SpanBandHi = 3.0;

    /// <summary>A spanning item's thinnest axis is thinner than its next by at least this factor, so the axis that faces
    /// the lens can never swap on a rounding. Fixed before measuring.</summary>
    private const double ThinMargin = 1.25;

    /// <summary>A spanning item's bounds' centre along its lens axis, as a share of its depth, is never inside this band
    /// around ProudShare (0.05): either level about the grip or clearly proud on one side. Fixed before measuring.</summary>
    private const double ProudBandLo = 0.025, ProudBandHi = 0.10;

    [Fact]
    public void EveryHeldItemSitsClearOfTheFaceThresholds()
    {
        var parts = HeldBuildKit.Weapons.Parts!;
        var keys = parts.Files.SelectMany(f => f.Classes.SelectMany(c => f.Forms.Where(x => x.Class == c.Id && !x.Latent).SelectMany(form =>
            new[] { 0, 3 }.Where(st => st < Math.Max(1, c.Styles)).SelectMany(st => Enumerable.Range(1, 4).Select(t =>
                (Chassis: f.Chassis, Key: new HeldKey(c.Id, form.Id, c.Hands == 2 ? HeldGrammar.GripSpanTwo : HeldGrammar.GripSpanOne, t, "", "", "iron", st, false)))))))
            .ToArray();
        var lines = new ConcurrentBag<string>();
        var problems = new ConcurrentBag<string>();
        var ranges = new ConcurrentDictionary<string, (double Lo, double Hi, int Across, int N)>(StringComparer.Ordinal);
        Parallel.ForEach(keys, HeldBuildKit.Sweep, k =>
        {
            Vector3[] p;
            try
            {
                p = HeldBuilder.Build(HeldBuildKit.Compose(k.Key), HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null,
                                      HeldBuildKit.Palette, HeldBuildKit.Muted).Lod0.Core.Positions;
            }
            catch (Exception e)
            {
                // Not this row's gate (G3 of the archetype rows builds every class); said, never silently skipped.
                lines.Add($"[ct8] {k.Key.Family}/{k.Key.Form} T{k.Key.Tier} s{k.Key.Style}: not built ({e.GetType().Name}); not measured");
                return;
            }
            if (p.Length == 0) return;
            var lo = new[] { p.Min(q => q.X), p.Min(q => q.Y), p.Min(q => q.Z) };
            var hi = new[] { p.Max(q => q.X), p.Max(q => q.Y), p.Max(q => q.Z) };
            var ext = Enumerable.Range(0, 3).Select(i => (double)(hi[i] - lo[i])).ToArray();
            var ratio = Math.Max(ext[1], ext[2]) / ext[0];
            var across = ratio > 2.0;
            var name = $"{k.Key.Family}/{k.Key.Form} T{k.Key.Tier} s{k.Key.Style}";
            ranges.AddOrUpdate(k.Chassis + " " + k.Key.Family, (ratio, ratio, across ? 1 : 0, 1),
                               (_, r) => (Math.Min(r.Lo, ratio), Math.Max(r.Hi, ratio), r.Across + (across ? 1 : 0), r.N + 1));
            if (ratio >= SpanBandLo && ratio <= SpanBandHi)
                problems.Add(string.Create(CultureInfo.InvariantCulture, $"{name}: span ratio {ratio:0.000} inside [{SpanBandLo}, {SpanBandHi}]"));
            if (!across) return;
            var order = Enumerable.Range(0, 3).OrderBy(i => ext[i]).ThenBy(i => i).ToArray();
            var thin = ext[order[1]] / ext[order[0]];
            var proud = Math.Abs((lo[order[0]] + hi[order[0]]) * 0.5) / ext[order[0]];
            lines.Add(string.Create(CultureInfo.InvariantCulture,
                $"[ct8] {name}: across its grip, ratio {ratio:0.000}; thinnest {"XYZ"[order[0]]} {ext[order[0]]:0.0000} (next {thin:0.00}x); proud share {proud:0.000}"));
            if (thin < ThinMargin) problems.Add(string.Create(CultureInfo.InvariantCulture, $"{name}: thinnest axis only {thin:0.000}x thinner than the next (< {ThinMargin})"));
            if (proud >= ProudBandLo && proud <= ProudBandHi)
                problems.Add(string.Create(CultureInfo.InvariantCulture, $"{name}: proud share {proud:0.000} inside [{ProudBandLo}, {ProudBandHi}]"));
        });
        foreach (var (cls, r) in ranges.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[ct8] {cls}: span ratio {r.Lo:0.000}..{r.Hi:0.000}, across its grip {r.Across}/{r.N}"));
        foreach (var l in lines.OrderBy(x => x, StringComparer.Ordinal)) output.WriteLine(l);
        foreach (var x in problems.OrderBy(x => x, StringComparer.Ordinal)) output.WriteLine("  " + x);
        output.WriteLine($"[ct8] {keys.Length} compositions, {problems.Count} margin problem(s)");
        Assert.True(problems.IsEmpty, string.Join("\n", problems.OrderBy(x => x, StringComparer.Ordinal).Take(40)));
    }
}
