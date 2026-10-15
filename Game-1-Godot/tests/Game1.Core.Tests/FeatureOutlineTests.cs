using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// THE FAR OUTLINES ARE DATA THE BUILDER WROTE (PEOPLE_AND_GEAR_BUILD_SPEC revision 4, 14.1.6, task LC6b; D109, D129, D175).
///
/// FeatureOutline is a generic builder whose output is baked into humanoid-kit.json, never computed at load. These cases
/// hold the two sides together and prove the builder's rules on fixtures:
///   * THE DRIFT CASE (TheShippedOutlinesAreWhatTheBuilderMakes): Bake(shipped text) must return the shipped text byte for
///     byte. Bake removes its previous output and writes the builder's, so ANY difference - an outline hand-edited, a member
///     mask dropped, a member's geometry tuned without a re-bake, or the builder's rules changed - is red, and the message
///     names the first piece that differs. The fix is a re-bake, never an edit of the outline text.
///   * THE RE-BAKE (BakeOnRequest): with FEATURE_OUTLINE_BAKE=1 in the environment this case writes Bake(shipped) back to the
///     kit and prints what it wrote; without it the case only reports that it did nothing. It is the one tool a designer
///     runs after adding a people or a feature: `FEATURE_OUTLINE_BAKE=1 dotnet test --filter FeatureOutlineTests.BakeOnRequest`.
///   * THE INVERSE (UnbakeLeavesTheAuthoredText): Unbake strips exactly the bake's output, and Bake(Unbake) is the shipped text.
///   * THE RULES, on fixtures: a fan of spokes on one joint is ONE outline zigzagging tip, valley, tip, every tip exactly a
///     point of the path and every valley's section reaching its roots (seated); five spokes keep four tips (the first and
///     the last always); nine spokes are two runs; spokes on two joints are two outlines (one joint each: rigid with their
///     members); a lone spoke gets a seated flat-capped twin; converging fronds run outer root, tip, outer root; a three-spar
///     sheet gets a two-spar twin; a spoke the author masked
///     is left alone.
///
/// Mutations that turn this file red (each run once, seen red and restored byte-identical; scratchpad/w13/appendixA/LC6b.md):
/// M1, one baked outline's tip moved in the kit text - TheShippedOutlinesAreWhatTheBuilderMakes and UnbakeLeavesTheAuthoredText;
/// M2, MaxTips 4 -> 3 in the builder with the kit not re-baked - the same two (the fixture cases read MaxTips, so they follow
/// it); M3, the valley seated from the tips' midpoint instead of the roots' - AFanIsOneSeatedZigzag ("valley 1 is lifted off
/// the root toward the tips"), LongSpokesKeepFewerTipsSoTheRingsLandOnThem and the two shipped cases.
/// </summary>
public class FeatureOutlineTests
{
    private readonly ITestOutputHelper _out;

    public FeatureOutlineTests(ITestOutputHelper output) => _out = output;

    private static string KitPath => LookConfigTests.ShippedPath(KitCatalog.FileName);

    // ==================================================================================================================
    // The shipped kit
    // ==================================================================================================================

    [Fact]
    public void TheShippedOutlinesAreWhatTheBuilderMakes()
    {
        var text = File.ReadAllText(KitPath);
        var baked = FeatureOutline.Bake(text);
        var root = JsonNode.Parse(text)!.AsObject();
        var outlines = root["pieces"]!.AsArray().OfType<JsonObject>()
            .SelectMany(p => p["parts"] is JsonArray a ? a.OfType<JsonObject>().Where(FeatureOutline.IsOutline).Select(o => (Piece: (string)p["id"]!, Part: o)) : [])
            .ToArray();
        foreach (var (piece, part) in outlines)
            _out.WriteLine($"{piece,-28} {(string)part["id"]!,-10} {(string)part["kind"]!,-9} stands in for parts [{string.Join(", ", part[FeatureOutline.MembersKey]!.AsArray())}]");
        Assert.True(outlines.Length > 0, "the shipped kit carries no outline: run the bake (FEATURE_OUTLINE_BAKE=1, BakeOnRequest)");
        if (baked != text)
        {
            var at = Enumerable.Range(0, Math.Min(baked.Length, text.Length)).FirstOrDefault(i => baked[i] != text[i]);
            var line = text[..at].Count(c => c == '\n') + 1;
            Assert.Fail($"humanoid-kit.json's outlines drifted from FeatureOutline's output (first difference at line {line}): re-bake with " +
                        "FEATURE_OUTLINE_BAKE=1 (FeatureOutlineTests.BakeOnRequest); never hand-edit an outline. Shipped line: " +
                        $"'{LineAt(text, at)}', builder's: '{LineAt(baked, at)}'");
        }
    }

    [Fact]
    public void UnbakeLeavesTheAuthoredText()
    {
        var text = File.ReadAllText(KitPath);
        var plain = FeatureOutline.Unbake(text);
        Assert.DoesNotContain($"\"id\": \"{FeatureOutline.IdPrefix}", plain, StringComparison.Ordinal);
        Assert.DoesNotContain($"\"lods\": \"{FeatureOutline.MemberLevels}\"", plain, StringComparison.Ordinal);
        Assert.DoesNotContain($"\"lods\": \"{FeatureOutline.NearMemberLevels}\"", plain, StringComparison.Ordinal);
        Assert.Equal(text, FeatureOutline.Bake(plain));
        Assert.Equal(plain, FeatureOutline.Unbake(plain));
    }

    /// <summary>The re-bake tool (see the class summary). Writes only when FEATURE_OUTLINE_BAKE=1.</summary>
    [Fact]
    public void BakeOnRequest()
    {
        if (Environment.GetEnvironmentVariable("FEATURE_OUTLINE_BAKE") != "1")
        {
            _out.WriteLine("FEATURE_OUTLINE_BAKE is not 1: nothing written");
            return;
        }
        var text = File.ReadAllText(KitPath);
        var baked = FeatureOutline.Bake(text);
        File.WriteAllText(KitPath, baked);
        _out.WriteLine($"baked {KitPath}: {(baked == text ? "unchanged" : "rewritten")}");
    }

    // ==================================================================================================================
    // The rules, on fixtures
    // ==================================================================================================================

    /// <summary>A spoke as the kit writes one: a two-point lod2 loft tapering to its tip, skin at the root and accent at the tip.</summary>
    private static JsonObject SpokePart(double[] root, double[] tip, string rides = "head.0", double r0 = 0.016, double r1 = 0.0015)
        => JsonNode.Parse($$"""
            { "kind": "loft", "ctrl": [[{{N(root[0])}}, {{N(root[1])}}, {{N(root[2])}}], [{{N(tip[0])}}, {{N(tip[1])}}, {{N(tip[2])}}]],
              "prof": [[0, {{N(r0)}}, {{N(r0)}}], [1, {{N(r1)}}, {{N(r1)}}]], "caps": ["round", "point"], "rides": "{{rides}}",
              "regions": [{ "kind": "gradient", "axis": "s", "stops": [[0.4, "skin"], [1, "accent"]] }], "lod2": true }
            """)!.AsObject();

    private static string N(double x) => x.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

    private static JsonObject Piece(params JsonObject[] parts)
        => new() { ["id"] = "fixture.piece", ["race"] = "fixture", ["parts"] = new JsonArray(parts.Select(p => (JsonNode)p).ToArray()) };

    private static double[] P(JsonNode? n) => n!.AsArray().Select(x => x!.GetValue<double>()).ToArray();
    private static double Dist(double[] a, double[] b) => Math.Sqrt(a.Zip(b, (x, y) => (x - y) * (x - y)).Sum());

    /// <summary>A crown fan: three spokes from one root.</summary>
    private static JsonObject Fan3() => Piece(
        SpokePart([0.04, 1.12, 0.0], [0.02, 1.27, 0.0]),
        SpokePart([0.04, 1.12, 0.0], [-0.01, 1.24, 0.05]),
        SpokePart([0.04, 1.12, 0.0], [-0.01, 1.24, -0.05]));

    [Fact]
    public void AFanIsOneSeatedZigzag()
    {
        var piece = Fan3();
        var plan = FeatureOutline.Plan(piece);
        var o = Assert.Single(plan);
        Assert.Equal(new[] { 0, 1, 2 }, o.Members);
        var ctrl = o.Part["ctrl"]!.AsArray().Select(P).ToArray();
        var prof = o.Part["prof"]!.AsArray().Select(P).ToArray();
        Assert.Equal(5, ctrl.Length);                                  // tip, valley, tip, valley, tip
        var tips = piece["parts"]!.AsArray().Select(p => P(p!["ctrl"]![1])).ToArray();
        var root = new[] { 0.04, 1.12, 0.0 };
        // every kept tip is exactly a point of the path (points survive), in path order, with the member's tip radius
        foreach (var j in new[] { 0, 2, 4 })
        {
            Assert.Contains(tips, t => Dist(t, ctrl[j]) < 1e-4);
            Assert.Equal(0.0015, prof[j][1], 4);
        }
        // every valley is seated: past the root into the body (away from the tips) by at least SeatDepth, never lifted
        // off it; the longest pair's valley exactly SeatDepth deep; the valley's section round, at least the members' root
        // radius and at most ValleyBoldMax times it
        var seated = 0;
        foreach (var j in new[] { 1, 3 })
        {
            var mid = ctrl[j - 1].Zip(ctrl[j + 1], (x, y) => 0.5 * (x + y)).ToArray();
            var lift = ctrl[j].Zip(root, (v, r) => v - r).Zip(mid.Zip(root, (m, r) => m - r), (u, w) => u * w).Sum();
            Assert.True(lift < 0, $"valley {j} is lifted off the root toward the tips ({lift:0.000000})");
            Assert.True(Dist(ctrl[j], root) >= FeatureOutline.SeatDepth - 1e-4, $"valley {j} only {Dist(ctrl[j], root):0.0000} below the root");
            if (Math.Abs(Dist(ctrl[j], root) - FeatureOutline.SeatDepth) < 2e-4) seated++;
            Assert.InRange(prof[j][1], 0.016, 0.016 * FeatureOutline.ValleyBoldMax + 1e-4);
            Assert.Equal(prof[j][1], prof[j][2]);
        }
        Assert.True(seated >= 1, "no valley sits exactly SeatDepth below the root");
        // equal pair paths: the kept tips sit at equal arc fractions (0, 1/2, 1), which LOD2's rings land on
        Assert.Equal(new[] { 0.0, 0.5, 1.0 }, new[] { prof[0][0], prof[2][0], prof[4][0] }.Select(x => Math.Round(x, 3)));
        Assert.Equal("2", (string)o.Part["lods"]!);
        Assert.True((bool)o.Part["lod2"]!);
        Assert.Equal(new[] { 0, 1, 2 }, o.Part[FeatureOutline.MembersKey]!.AsArray().Select(x => x!.GetValue<int>()));
        // the members' accent tips stay accent at the outline's points: a stop at every tip names the accent
        var stops = o.Part["regions"]![0]!["stops"]!.AsArray().Select(s => ((double)s![0]!, (string)s[1]!)).ToArray();
        foreach (var j in new[] { 0, 2, 4 }) Assert.Contains(stops, s => Math.Abs(s.Item1 - prof[j][0]) < 1e-3 && s.Item2 == "accent");
    }

    [Fact]
    public void FiveSpokesKeepFourTipsFirstAndLast()
    {
        var parts = Enumerable.Range(0, 5).Select(i => SpokePart([0.0, 1.10, 0.0], [0.0, 1.10 + 0.06 * Math.Cos(0.3 * i), 0.06 * Math.Sin(0.3 * i)])).ToArray();
        var o = Assert.Single(FeatureOutline.Plan(Piece(parts)));
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, o.Members);
        Assert.Equal(FeatureOutline.MaxTips, o.Tips.Count);
        Assert.Equal(new[] { 0, 4 }, new[] { o.Tips[0], o.Tips[^1] }.OrderBy(i => i));
        Assert.Equal(2 * FeatureOutline.MaxTips - 1, o.Part["ctrl"]!.AsArray().Count);
    }

    [Fact]
    public void NineSpokesAreTwoRuns()
    {
        var parts = Enumerable.Range(0, 9).Select(i => SpokePart([0.03 - 0.01 * i, 1.12 + 0.002 * i, 0.0], [0.03 - 0.012 * i, 1.19, 0.01 * (i % 2)])).ToArray();
        var plan = FeatureOutline.Plan(Piece(parts));
        Assert.Equal(2, plan.Count);
        Assert.Equal(new[] { 5, 4 }, plan.Select(o => o.Members.Count));
        Assert.Equal(Enumerable.Range(0, 9), plan.SelectMany(o => o.Members).OrderBy(i => i));
        Assert.All(plan, o => Assert.Equal(Math.Min(FeatureOutline.MaxTips, o.Members.Count), o.Tips.Count));
    }

    [Fact]
    public void LongSpokesKeepFewerTipsSoTheRingsLandOnThem()
    {
        // five 0.3-long feathers hanging side by side: four tips would need a 6-leg path of about 1.8, over MaxPathLength
        var parts = Enumerable.Range(0, 5).Select(i => SpokePart([0.0, 0.7, 0.13 + 0.007 * i], [-0.06, 0.4 - 0.01 * i, 0.17 + 0.007 * i], "arm.R.1")).ToArray();
        var o = Assert.Single(FeatureOutline.Plan(Piece(parts)));
        var ctrl = o.Part["ctrl"]!.AsArray().Select(P).ToArray();
        var len = ctrl.Zip(ctrl.Skip(1), Dist).Sum();
        Assert.True(len <= FeatureOutline.MaxPathLength, $"path {len:0.000} over {FeatureOutline.MaxPathLength}");
        Assert.Equal(2, o.Tips.Count);
    }

    [Fact]
    public void EachJointIsItsOwnOutlineAndALoneSpokeIsATwin()
    {
        var piece = Piece(
            SpokePart([0, 0.9, 0.17], [-0.06, 0.99, 0.26], "arm.R.0"),
            SpokePart([0, 0.9, 0.17], [-0.09, 0.98, 0.28], "arm.R.0"),
            SpokePart([0, 0.7, 0.14], [-0.07, 0.67, 0.18], "arm.R.1"),
            SpokePart([0, 0.7, 0.14], [-0.08, 0.62, 0.17], "arm.R.1"),
            SpokePart([0, 0.94, 0.0], [-0.02, 0.91, 0.01], "spine.2"));
        var plan = FeatureOutline.Plan(piece);
        Assert.Equal(3, plan.Count);
        Assert.Equal(new[] { 0, 1 }, plan[0].Members);
        Assert.Equal(new[] { 2, 3 }, plan[1].Members);
        Assert.Equal(new[] { 4 }, plan[2].Members);
        Assert.Equal(new[] { "arm.R.0", "arm.R.1", "spine.2" }, plan.Select(o => (string)o.Part["rides"]!));
        Assert.Equal(new[] { "outline.0", "outline.1", "outline.2" }, plan.Select(o => (string)o.Part["id"]!));
        // the lone spoke's twin: from its root pushed SeatDepth into the body to its very tip, flat caps, its own radii
        var twin = plan[2].Part;
        var ctrl = twin["ctrl"]!.AsArray().Select(P).ToArray();
        Assert.Equal(2, ctrl.Length);
        Assert.Equal(FeatureOutline.SeatDepth, Dist(ctrl[0], [0, 0.94, 0.0]), 3);
        Assert.True(Dist(ctrl[1], [-0.02, 0.91, 0.01]) < 1e-4);
        Assert.Equal("[\"flat\",\"flat\"]", twin["caps"]!.ToJsonString());
        // two features on ONE joint, rooted 0.09 apart (a beak and the horns behind it): two outlines, never one spar across
        var two = FeatureOutline.Plan(Piece(
            SpokePart([0.063, 1.057, 0.0], [0.105, 1.027, 0.0]),
            SpokePart([0.063, 1.057, 0.01], [0.103, 1.030, 0.02]),
            SpokePart([0.011, 1.129, 0.018], [-0.095, 1.228, 0.058]),
            SpokePart([0.011, 1.129, -0.018], [-0.095, 1.228, -0.058])));
        Assert.Equal(new[] { new[] { 0, 1 }, new[] { 2, 3 } }, two.Select(o => o.Members.ToArray()));
    }

    [Fact]
    public void ConvergingFrondsRunOuterRootTipOuterRoot()
    {
        var tip = new[] { -0.19, 0.4, 0.23 };
        var piece = Piece(
            SpokePart([-0.138, 0.783, 0.236], tip, "wingtail.R.0", 0.0069, 0.001),
            SpokePart([-0.124, 0.853, 0.229], tip, "wingtail.R.0", 0.0069, 0.001),
            SpokePart([-0.109, 0.922, 0.221], tip, "wingtail.R.0", 0.0069, 0.001));
        var o = Assert.Single(FeatureOutline.Plan(piece));
        var ctrl = o.Part["ctrl"]!.AsArray().Select(P).ToArray();
        Assert.Equal(3, ctrl.Length);                                  // outer root, shared tip, other outer root
        var roots = piece["parts"]!.AsArray().Select(p => P(p!["ctrl"]![0])).ToArray();
        Assert.Equal(new[] { roots[0], roots[2] }.Select(r => string.Join(",", r)).OrderBy(x => x),
                     new[] { ctrl[0], ctrl[2] }.Select(r => string.Join(",", r.Select(x => Math.Round(x, 4)))).OrderBy(x => x));
        Assert.True(Dist(tip, ctrl[1]) < 1e-4);
        Assert.Equal(new[] { 0, 1, 2 }, o.Members);
        Assert.Equal(FeatureOutline.WholeLevels, (string)o.Part["lods"]!);       // loses no point: drawn from LOD1
        Assert.Equal(FeatureOutline.NearMemberLevels, FeatureOutline.MemberMaskFor(FeatureOutline.WholeLevels));
    }

    [Fact]
    public void AThreeSparSheetGetsATwoSparTwin()
    {
        var sheet = JsonNode.Parse("""
            { "kind": "membrane", "spars": [[[0, 0.9, 0.06], [-0.1, 0.9, 0.18]], [[0, 0.9, 0.06], [-0.09, 1.04, 0.15]], [[0, 0.9, 0.06], [-0.06, 1.25, 0.05]]],
              "thickness": 0.006, "rides": "wing.R.1", "lod2": true }
            """)!.AsObject();
        var o = Assert.Single(FeatureOutline.Plan(Piece(sheet)));
        Assert.Equal("membrane", (string)o.Part["kind"]!);
        var spars = o.Part["spars"]!.AsArray();
        Assert.Equal(2, spars.Count);
        Assert.Equal(sheet["spars"]![0]!.ToJsonString(), spars[0]!.ToJsonString());
        Assert.Equal(sheet["spars"]![2]!.ToJsonString(), spars[1]!.ToJsonString());
        Assert.Equal(FeatureOutline.WholeLevels, (string)o.Part["lods"]!);
    }

    [Fact]
    public void AnAuthoredMaskIsTheAuthorsAndABakeRoundTrips()
    {
        var masked = SpokePart([0.04, 1.12, 0.0], [0.02, 1.27, 0.0]);
        masked["lods"] = "012";
        var alone = Assert.Single(FeatureOutline.Plan(Piece(masked, SpokePart([0.04, 1.12, 0.0], [-0.01, 1.24, 0.05]))));
        Assert.Equal(new[] { 1 }, alone.Members);                    // the masked spoke is never a member

        // a tiny kit text: Bake adds the masks and the outline line and keeps every other byte; Unbake undoes it exactly
        var piece = Fan3();
        const string NL = "\n";
        var partLines = string.Join("," + NL, piece["parts"]!.AsArray().Select(p => "        " + FeatureOutline.Line(p)));
        var text = "{" + NL + "  \"pieces\": [" + NL + "    { \"_section\": \"x\" }," + NL
                   + "    { \"id\": \"fixture.piece\", \"race\": \"fixture\"," + NL + "      \"parts\": [" + NL
                   + partLines + NL + "      ] }" + NL + "  ]" + NL + "}" + NL;
        var baked = FeatureOutline.Bake(text);
        _out.WriteLine(baked);
        Assert.Equal(3, baked.Split($"\"lods\": \"{FeatureOutline.MemberLevels}\"").Length - 1);
        Assert.Contains("\"id\": \"outline.0\"", baked, StringComparison.Ordinal);
        Assert.Equal(baked, FeatureOutline.Bake(baked));
        Assert.Equal(text, FeatureOutline.Unbake(baked));
    }

    private static string LineAt(string t, int at)
    {
        var s = t.LastIndexOf('\n', Math.Max(0, Math.Min(at, t.Length - 1))) + 1;
        var e = t.IndexOf('\n', Math.Min(at, t.Length - 1));
        var line = t[s..(e < 0 ? t.Length : e)].Trim();
        return line.Length > 200 ? line[..200] + "..." : line;
    }
}
