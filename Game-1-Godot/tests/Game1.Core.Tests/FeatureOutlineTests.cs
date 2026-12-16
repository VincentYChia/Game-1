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
///   * THE CHECKOUT CASE (TheDriftAndTheInverseHoldOnEitherLineEnding; review-2 note N17): the drift and the inverse hold on
///     the shipped kit in CRLF (a Windows checkout under core.autocrlf=true) and in LF, and the bake keeps the text's ending.
///   * THE RULES, on fixtures (D193, LC9: "an outline keeps the full span of the parts it replaces"): a fan of four short
///     spokes from one root is ONE ring-exact zigzag, every tip and valley on LOD2's sixths and every valley seated; a
///     Nerrus-like sunburst keeps EVERY blade's tip, is cut one, two, one, two, one, and every valley stays on the band
///     between its own two roots; three spokes are never a three-tip zigzag (its valleys miss the rings); five are cut two,
///     one, two; a crest row keeps both ends of its band (root-ended end runs); long spokes are cut into shorter runs;
///     the downgrade (fixed runs) keeps the first, last and most prominent tips; spokes on two joints are separate
///     features; a lone spoke gets a seated flat-capped twin; converging fronds run outer root, tip, outer root; a three-spar
///     sheet gets a two-spar twin; a spoke the author masked is left alone.
///
/// Mutations that turn this file red (each run once, seen red and restored byte-identical; scratchpad/w13/appendixA/LC6b.md
/// and LC9.md): LC6b's M1-M3 (a baked tip moved; a rule changed without a re-bake; the valley seated from the tips'
/// midpoint). LC9's, each with the kit re-baked so only the rule differs: LC6b's valley seat restored -
/// AnOutlineKeepsTheFullSpanOfTheBladesItReplaces; LC6b's six-spoke runs restored - seven cases, the sunburst and the crest
/// row among them; the band-end rule off - ACrestRowKeepsBothEndsOfItsBand and EachJointIsItsOwnOutlineAndALoneSpokeIsATwin;
/// three-tip zigzags allowed - four cases, ThreeSpokesAreThreeTwinsNeverAThreeTipZigzag among them. LC9's fixer (N17): the
/// LF-only builder restored - the CRLF cases of TheDriftAndTheInverseHoldOnEitherLineEnding and of
/// AnAuthoredMaskIsTheAuthorsAndABakeRoundTrips (and, on a CRLF copy of the kit, the two shipped cases).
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
    public void TheShippedOutlinesAreWhatTheBuilderMakes() => AssertNoDrift(File.ReadAllText(KitPath));

    [Fact]
    public void UnbakeLeavesTheAuthoredText() => AssertInverse(File.ReadAllText(KitPath));

    /// <summary>
    /// THE CHECKOUT CASE (review-2 note N17): the repo has core.autocrlf=true and no .gitattributes, so a Windows checkout
    /// writes humanoid-kit.json with CRLF and a sandbox copy has LF. The drift and the inverse must hold on BOTH, or a clean
    /// clone is red with no outline changed: the shipped text in each ending runs both checks, every text the bake writes keeps
    /// that ending (no LF line slipped into a CRLF file, no CR into an LF one), and the two endings strip to the same
    /// authored text. Red on a builder that writes "\n" whatever the file has (seen once against LC9's first builder).
    /// </summary>
    [Theory]
    [InlineData("CRLF")]
    [InlineData("LF")]
    public void TheDriftAndTheInverseHoldOnEitherLineEnding(string ending)
    {
        var shipped = File.ReadAllText(KitPath);
        var text = InEnding(shipped, ending);
        Assert.Equal(ending == "CRLF", text.Contains('\r'));
        AssertNoDrift(text);
        AssertInverse(text);
        var plain = FeatureOutline.Unbake(text);
        foreach (var (what, t) in new[] { ("Unbake", plain), ("Bake(Unbake)", FeatureOutline.Bake(plain)), ("Bake", FeatureOutline.Bake(text)) })
            Assert.True(InEnding(t, ending) == t, $"{what} of the {ending} kit wrote a line break in the other ending");
        Assert.Equal(InEnding(FeatureOutline.Unbake(InEnding(shipped, "LF")), ending), plain);
    }

    /// <summary>The text with every line break in one ending ("CRLF" or "LF").</summary>
    private static string InEnding(string text, string ending)
    {
        var lf = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        return ending == "CRLF" ? lf.Replace("\n", "\r\n", StringComparison.Ordinal) : lf;
    }

    /// <summary>THE DRIFT CASE on one kit text (see the class summary).</summary>
    private void AssertNoDrift(string text)
    {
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
            // the first differing index; where one text is the other's prefix, the shorter one's end
            var common = Math.Min(baked.Length, text.Length);
            var at = Enumerable.Range(0, common).Where(i => baked[i] != text[i]).Select(i => (int?)i).FirstOrDefault() ?? common;
            var line = text[..at].Count(c => c == '\n') + 1;
            Assert.Fail($"humanoid-kit.json's outlines drifted from FeatureOutline's output (first difference at line {line}): re-bake with " +
                        "FEATURE_OUTLINE_BAKE=1 (FeatureOutlineTests.BakeOnRequest); never hand-edit an outline. Shipped line: " +
                        $"'{LineAt(text, at)}', builder's: '{LineAt(baked, at)}'");
        }
    }

    /// <summary>THE INVERSE on one kit text (see the class summary).</summary>
    private static void AssertInverse(string text)
    {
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
        // Bake keeps the file's own line ending (N17), and an unchanged kit is not written at all, so a re-bake on a CRLF
        // checkout never turns the whole file into an LF diff
        var text = File.ReadAllText(KitPath);
        var baked = FeatureOutline.Bake(text);
        if (baked != text) File.WriteAllText(KitPath, baked);
        _out.WriteLine($"baked {KitPath}: {(baked == text ? "unchanged" : "rewritten")} ({(baked.Contains("\r\n", StringComparison.Ordinal) ? "CRLF" : "LF")})");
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

    /// <summary>A crown fan: four short spokes from one root, splayed in one plane (a four-tip zigzag fits LOD2's floor).</summary>
    private static JsonObject Fan4() => Piece(Enumerable.Range(0, 4).Select(i =>
    {
        var a = (i - 1.5) * 0.5;
        return SpokePart([0.04, 1.12, 0.0], [0.04 - 0.01 * Math.Cos(a), 1.12 + 0.07 * Math.Cos(a), 0.07 * Math.Sin(a)]);
    }).ToArray());

    /// <summary>A crown fan: three spokes from one root.</summary>
    private static JsonObject Fan3() => Piece(
        SpokePart([0.04, 1.12, 0.0], [0.02, 1.27, 0.0]),
        SpokePart([0.04, 1.12, 0.0], [-0.01, 1.24, 0.05]),
        SpokePart([0.04, 1.12, 0.0], [-0.01, 1.24, -0.05]));

    /// <summary>A Nerrus-like sunburst: seven blades rooted ALONG a band across the brow (z -0.048 to 0.048), splaying from
    /// upright in the middle to nearly level at the ends - the shape whose far outline LC6b drew narrow (D193).</summary>
    private static JsonObject Sunburst7(double len = 0.12) => Piece(Enumerable.Range(0, 7).Select(i =>
    {
        var k = i - 3;                                              // -3 .. 3, the centre blade 0
        var a = k * 0.42;                                           // splay, radians from upright
        var root = new[] { 0.039, 1.123, 0.016 * k };
        return SpokePart(root, [0.039 - 0.27 * len * Math.Cos(a), 1.123 + len * Math.Cos(a), 0.016 * k + 0.8 * len * Math.Sin(a)], r0: 0.019, r1: 0.001);
    }).ToArray());

    /// <summary>Every tip kept by a piece's outlines, as member part indices.</summary>
    private static int[] KeptTips(IEnumerable<FeatureOutline.Outline> plan) => plan.SelectMany(o => o.Tips).OrderBy(i => i).ToArray();

    [Fact]
    public void AFanIsOneSeatedRingExactZigzag()
    {
        var piece = Fan4();
        var plan = FeatureOutline.Plan(piece);
        var o = Assert.Single(plan);
        Assert.Equal(new[] { 0, 1, 2, 3 }, o.Members);
        var ctrl = o.Part["ctrl"]!.AsArray().Select(P).ToArray();
        var prof = o.Part["prof"]!.AsArray().Select(P).ToArray();
        Assert.Equal(7, ctrl.Length);                                  // tip, valley, tip, valley, tip, valley, tip
        var tips = piece["parts"]!.AsArray().Select(p => P(p!["ctrl"]![1])).ToArray();
        var root = new[] { 0.04, 1.12, 0.0 };
        // every kept tip is exactly a point of the path (points survive), in path order, with the member's tip radius
        foreach (var j in new[] { 0, 2, 4, 6 })
        {
            Assert.Contains(tips, t => Dist(t, ctrl[j]) < 1e-4);
            Assert.Equal(0.0015, prof[j][1], 4);
        }
        // every valley is seated: past the root into the body (away from the tips) by at least SeatDepth, never lifted
        // off it; the longest pair's valley exactly SeatDepth deep; the valley's section round, at least the members' root
        // radius and at most ValleyBoldMax times it
        var seated = 0;
        foreach (var j in new[] { 1, 3, 5 })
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
        // ring-exact: equal pair paths put the tips at 0, 1/3, 2/3, 1, and this symmetric fan its valleys at 1/6, 1/2, 5/6:
        // all seven points on LOD2's seven rings
        Assert.Equal(new[] { 0.0, 1 / 3.0, 2 / 3.0, 1.0 }.Select(x => Math.Round(x, 3)), new[] { prof[0][0], prof[2][0], prof[4][0], prof[6][0] }.Select(x => Math.Round(x, 3)));
        Assert.Equal(new[] { 1 / 6.0, 0.5, 5 / 6.0 }.Select(x => Math.Round(x, 2)), new[] { prof[1][0], prof[3][0], prof[5][0] }.Select(x => Math.Round(x, 2)));
        Assert.Equal("2", (string)o.Part["lods"]!);
        Assert.True((bool)o.Part["lod2"]!);
        Assert.Equal(new[] { 0, 1, 2, 3 }, o.Part[FeatureOutline.MembersKey]!.AsArray().Select(x => x!.GetValue<int>()));
        // the members' accent tips stay accent at the outline's points: a stop at every tip names the accent
        var stops = o.Part["regions"]![0]!["stops"]!.AsArray().Select(s => ((double)s![0]!, (string)s[1]!)).ToArray();
        foreach (var j in new[] { 0, 2, 4, 6 }) Assert.Contains(stops, s => Math.Abs(s.Item1 - prof[j][0]) < 1e-3 && s.Item2 == "accent");
    }

    /// <summary>Three spokes can never be one zigzag: a three-tip zigzag's valleys fall between LOD2's rings (1/4 and 3/4)
    /// and are cut, so the outline would stand above its roots. A three-blade fan is three seated twins - every point, both
    /// flanks, symmetric.</summary>
    [Fact]
    public void ThreeSpokesAreThreeTwinsNeverAThreeTipZigzag()
    {
        Assert.DoesNotContain(3, FeatureOutline.RingExactTips);
        var plan = FeatureOutline.Plan(Fan3());
        Assert.Equal(3, plan.Count);
        Assert.All(plan, o => Assert.Equal(2, o.Part["ctrl"]!.AsArray().Count));
        Assert.Equal(new[] { 0, 1, 2 }, KeptTips(plan));
    }

    /// <summary>D193 on the shape that showed it: the sunburst's far outlines keep the FULL SPAN of the blades. Every blade's
    /// tip is a point of some outline, so the zigzags reach the outermost tips and lose no blade between; the runs are cut
    /// symmetrically (one, two, one, two, one); and every valley stays on the band between its own two roots, seated into the brow -
    /// the rule LC6b's seat broke, sliding a crown's valleys along the band and off the head into one lump on the brow.</summary>
    [Fact]
    public void AnOutlineKeepsTheFullSpanOfTheBladesItReplaces()
    {
        var piece = Sunburst7();
        var parts = piece["parts"]!.AsArray();
        var roots = parts.Select(p => P(p!["ctrl"]![0])).ToArray();
        var tips = parts.Select(p => P(p!["ctrl"]![1])).ToArray();
        var plan = FeatureOutline.Plan(piece);
        Assert.Equal(Enumerable.Range(0, 7), KeptTips(plan));                      // every point kept
        Assert.Equal(Enumerable.Range(0, 7), plan.SelectMany(o => o.Members).OrderBy(i => i));
        Assert.All(plan, o => Assert.Equal(0, o.Feature));                          // one feature, in several outlines
        // the long middle blades cannot share a four-tip run, three never: one, two, one, two, one (symmetric)
        Assert.Equal(new[] { 1, 2, 1, 2, 1 }, plan.OrderBy(o => o.Members.Min(m => roots[m][2])).Select(o => o.Members.Count));
        foreach (var o in plan.Where(o => o.Members.Count > 1))
        {
            var ctrl = o.Part["ctrl"]!.AsArray().Select(P).ToArray();
            var ordered = o.Tips.ToArray();
            Assert.Equal(2 * ordered.Length - 1, ctrl.Length);
            for (var j = 1; j < ctrl.Length; j += 2)
            {
                var a = ordered[(j - 1) / 2];
                var b = ordered[(j + 1) / 2];
                // on the band: between its own two roots along the band's axis (z here), within a ten-thousandth
                var lo = Math.Min(roots[a][2], roots[b][2]) - 1e-4;
                var hi = Math.Max(roots[a][2], roots[b][2]) + 1e-4;
                Assert.True(ctrl[j][2] >= lo && ctrl[j][2] <= hi,
                    $"{o.Part["id"]}: valley {j} at z {ctrl[j][2]:0.0000} slid off the band between its roots [{lo:0.0000}, {hi:0.0000}]");
                // seated: at least SeatDepth from the roots' midpoint, into the body (below the band)
                var mid = roots[a].Zip(roots[b], (x, y) => 0.5 * (x + y)).ToArray();
                Assert.True(Dist(ctrl[j], mid) >= FeatureOutline.SeatDepth - 1e-4, $"{o.Part["id"]}: valley {j} is only {Dist(ctrl[j], mid):0.0000} into the body");
                Assert.True(ctrl[j][1] < mid[1], $"{o.Part["id"]}: valley {j} is lifted above its roots");
            }
        }
        // the span along the band: the outlines reach exactly as far out as the outermost tips, both ways
        var zs = plan.SelectMany(o => o.Part["ctrl"]!.AsArray().Select(P)).Select(p => p[2]).ToArray();
        Assert.Equal(tips.Min(t => t[2]), zs.Min(), 4);
        Assert.Equal(tips.Max(t => t[2]), zs.Max(), 4);
    }

    /// <summary>Five short spokes could be one four-tip run and a twin, but that cut is lopsided: two, one, two reads as the
    /// fan it is (an asymmetric cut costs one and a half outlines in the choice).</summary>
    [Fact]
    public void FiveSpokesAreCutSymmetricallyKeepingEveryTip()
    {
        var parts = Enumerable.Range(0, 5).Select(i => SpokePart([0.0, 1.10, 0.0], [0.0, 1.10 + 0.06 * Math.Cos(0.3 * i), 0.06 * Math.Sin(0.3 * i)])).ToArray();
        var plan = FeatureOutline.Plan(Piece(parts));
        Assert.Equal(new[] { 1, 2, 2 }, plan.Select(o => o.Members.Count).OrderBy(n => n));
        Assert.Equal(new[] { 2 }, plan.Where(o => o.Members.Count == 1).SelectMany(o => o.Members));   // the middle spoke
        Assert.Equal(Enumerable.Range(0, 5), KeptTips(plan));
        Assert.All(plan, o => Assert.Equal(o.Tips.Count == 1 ? 2 : 2 * o.Tips.Count - 1, o.Part["ctrl"]!.AsArray().Count));
    }

    /// <summary>A crest row of nine short spines rooted along the head (a band): its two end runs carry their end spines'
    /// roots (root, tip, valley, tip), so the band's two ends are drawn; between them the fewest symmetric runs.</summary>
    [Fact]
    public void ACrestRowKeepsBothEndsOfItsBand()
    {
        var parts = Enumerable.Range(0, 9).Select(i => SpokePart([0.03 - 0.01 * i, 1.12 + 0.002 * i, 0.0], [0.03 - 0.012 * i, 1.19, 0.01 * (i % 2)])).ToArray();
        var plan = FeatureOutline.Plan(Piece(parts));
        Assert.Equal(new[] { 2, 2, 1, 2, 2 }, plan.Select(o => o.Members.Count));
        // the first and the last run: four points, the end spine's root first (or last), seated past it along its own axis
        foreach (var (o, end) in new[] { (plan[0], 0), (plan[^1], 8) })
        {
            var ctrl = o.Part["ctrl"]!.AsArray().Select(P).ToArray();
            Assert.Equal(4, ctrl.Length);
            var root = P(parts[end]["ctrl"]![0]);
            var tip = P(parts[end]["ctrl"]![1]);
            var endPoint = Dist(ctrl[0], root) < Dist(ctrl[^1], root) ? ctrl[0] : ctrl[^1];
            Assert.True(Dist(endPoint, tip) >= Dist(root, tip) + FeatureOutline.SeatDepth - 1e-4, $"{o.Part["id"]}: its root end is not seated past spine {end}'s root");
        }
        Assert.Equal(Enumerable.Range(0, 9), plan.SelectMany(o => o.Members).OrderBy(i => i));
        Assert.Equal(Enumerable.Range(0, 9), KeptTips(plan));
    }

    [Fact]
    public void LongSpokesAreCutIntoShorterRunsSoTheRingsLandOnEveryTip()
    {
        // five 0.3-long feathers hanging side by side: a zigzag through three of them would need a path of about 1.4, over
        // MaxPathLength, so the feature is cut two, one, two (a twin in the middle) and every tip is still a point
        var parts = Enumerable.Range(0, 5).Select(i => SpokePart([0.0, 0.7, 0.13 + 0.007 * i], [-0.06, 0.4 - 0.01 * i, 0.17 + 0.007 * i], "arm.R.1")).ToArray();
        var plan = FeatureOutline.Plan(Piece(parts));
        Assert.Equal(Enumerable.Range(0, 5), KeptTips(plan));
        Assert.Equal(new[] { 1, 2, 2 }, plan.Select(o => o.Members.Count).OrderBy(n => n));
        foreach (var o in plan)
        {
            var ctrl = o.Part["ctrl"]!.AsArray().Select(P).ToArray();
            var len = ctrl.Zip(ctrl.Skip(1), Dist).Sum();
            Assert.True(len <= FeatureOutline.MaxPathLength, $"path {len:0.000} over {FeatureOutline.MaxPathLength}");
        }
    }

    /// <summary>The downgrade path (a fixed run length and a re-bake): one run of seven short blades keeps MaxTips of them -
    /// the first, the last, and the most prominent between (the centre blade, the sunburst's tallest, first), so even a
    /// downgraded outline keeps its width and its height.</summary>
    [Fact]
    public void ADowngradedRunKeepsItsFirstLastAndMostProminentTips()
    {
        var piece = Sunburst7(0.05);
        var o = Assert.Single(FeatureOutline.Plan(piece, 7));
        Assert.Equal(Enumerable.Range(0, 7), o.Members);
        Assert.Equal(FeatureOutline.MaxTips, o.Tips.Count);
        Assert.Contains(0, o.Tips);
        Assert.Contains(6, o.Tips);
        Assert.Contains(3, o.Tips);
        Assert.Throws<ArgumentOutOfRangeException>(() => FeatureOutline.Plan(piece, -1));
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
        Assert.Equal(new[] { 0, 1, 2 }, plan.Select(o => o.Feature));
        Assert.Equal(new[] { "arm.R.0", "arm.R.1", "spine.2" }, plan.Select(o => (string)o.Part["rides"]!));
        Assert.Equal(new[] { "outline.0", "outline.1", "outline.2" }, plan.Select(o => (string)o.Part["id"]!));
        // the lone spoke's twin: from its root pushed SeatDepth into the body to its very tip, flat caps, its own radii
        var twin = plan[2].Part;
        var ctrl = twin["ctrl"]!.AsArray().Select(P).ToArray();
        Assert.Equal(2, ctrl.Length);
        Assert.Equal(FeatureOutline.SeatDepth, Dist(ctrl[0], [0, 0.94, 0.0]), 3);
        Assert.True(Dist(ctrl[1], [-0.02, 0.91, 0.01]) < 1e-4);
        Assert.Equal("[\"flat\",\"flat\"]", twin["caps"]!.ToJsonString());
        // two features on ONE joint, rooted 0.09 apart (a beak and the horns behind it): two features, never one spar across.
        // The beak's two spokes share a root (one zigzag); the horns stand 0.036 apart, more than twice their root radius,
        // so each keeps its own flanks as a twin (a two-tip run would carry a root at both ends, off LOD2's rings)
        var two = FeatureOutline.Plan(Piece(
            SpokePart([0.063, 1.057, 0.0], [0.105, 1.027, 0.0]),
            SpokePart([0.063, 1.057, 0.01], [0.103, 1.030, 0.02]),
            SpokePart([0.011, 1.129, 0.018], [-0.095, 1.228, 0.058]),
            SpokePart([0.011, 1.129, -0.018], [-0.095, 1.228, -0.058])));
        Assert.Equal(new[] { new[] { 0, 1 }, new[] { 2, 3 } },
                     two.GroupBy(o => o.Feature).Select(g => g.SelectMany(o => o.Members).OrderBy(i => i).ToArray()));
        Assert.Equal(new[] { 1, 2, 2 }, two.Select(o => o.Part["ctrl"]!.AsArray().Count == 2 ? 2 : 1).OrderBy(x => x).Take(3));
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

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void AnAuthoredMaskIsTheAuthorsAndABakeRoundTrips(string NL)
    {
        var masked = SpokePart([0.04, 1.12, 0.0], [0.02, 1.27, 0.0]);
        masked["lods"] = "012";
        var alone = Assert.Single(FeatureOutline.Plan(Piece(masked, SpokePart([0.04, 1.12, 0.0], [-0.01, 1.24, 0.05]))));
        Assert.Equal(new[] { 1 }, alone.Members);                    // the masked spoke is never a member

        // a tiny kit text: Bake adds the masks and the outline line and keeps every other byte; Unbake undoes it exactly
        var piece = Fan3();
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
        // the bake writes its lines in the text's own ending (N17): a CRLF fixture keeps no bare "\n", an LF one no "\r"
        Assert.Equal(NL, baked.Replace("\r\n", "", StringComparison.Ordinal).Contains('\n') ? "\n" : "\r\n");
        Assert.Equal(NL == "\r\n", baked.Contains('\r'));
    }

    /// <summary>The line of <paramref name="t"/> that holds index <paramref name="at"/>, trimmed (a "\r" with it). The end is
    /// searched from the line's start, never from <paramref name="at"/>: when the first difference IS a line break (a CRLF
    /// text against an LF bake, N17) the two searches used to cross and the drift message threw instead of naming the line.</summary>
    private static string LineAt(string t, int at)
    {
        var s = t.LastIndexOf('\n', Math.Max(0, Math.Min(at, t.Length - 1))) + 1;
        var e = s < t.Length ? t.IndexOf('\n', s) : -1;
        var line = t[s..(e < 0 ? t.Length : e)].Trim();
        return line.Length > 200 ? line[..200] + "..." : line;
    }
}
