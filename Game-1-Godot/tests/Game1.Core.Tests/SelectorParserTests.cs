using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// The one selector and call grammar (people spec 3.7.3, 3.8.1; D172; T-D1; review-2 note N8; F2a). Every selector the
/// spec prints parses to its typed reading; every call shape but the one is refused by name; the coverage grammar
/// parses every form spec 3.8.1 lists; and <see cref="SelectorParser.Bind"/> binds a selector to published anchors by
/// one rule (index, .last, side, window).
///
/// The mutations that turn each red: drop the station merge in Segments (<c>ring.arm.X.s0.18</c> then reads index 18);
/// drop <c>rim</c>/<c>cartouche</c> from GearGrammar.EdgeClasses (N8: <c>edge.rim.inner</c> no longer parses); let the
/// parser accept an unknown call key, a size block in params or a third level of children (each refusal case passes
/// when it must not); make an unsided selector bind a sided anchor (<c>point.end</c> then binds half a pair silently).
/// </summary>
public class SelectorParserTests
{
    /// <summary>Every selector spec 3.7-3.9 prints (the calls' <c>at</c> values and the anchor names in the text), each
    /// typed as (kind, name, index, side).</summary>
    public static TheoryData<string, string, string, int?, string?> PrintedSelectors => new()
    {
        { "face.outer", "face", "outer", null, null },
        { "point.apex", "point", "apex", null, null },
        { "edge.hem", "edge", "hem", null, null },
        { "edge.upper", "edge", "upper", null, null },
        { "edge.lower", "edge", "lower", null, null },
        { "seam.closure", "seam", "closure", null, null },
        { "ring.pommel.top", "ring", "pommel.top", null, null },
        { "ring.grip.top", "ring", "grip.top", null, null },
        { "ring.grip.bottom", "ring", "grip.bottom", null, null },
        { "ring.arm.X.s0.50", "ring", "arm.X.s0.50", null, null },
        { "ring.arm.X.s0.30", "ring", "arm.X.s0.30", null, null },
        { "ring.arm.X.s0.18", "ring", "arm.X.s0.18", null, null },
        { "ring.leg.X.s0.47", "ring", "leg.X.s0.47", null, null },
        { "point.toe", "point", "toe", null, null },
        { "point.sternum", "point", "sternum", null, null },
        { "point.seat.*", "point", "seat", null, "*" },
        { "point.quillon.*", "point", "quillon", null, "*" },
        { "point.pommel.face", "point", "pommel.face", null, null },
        { "point.knuckle.*", "point", "knuckle", null, "*" },
        { "point.eyeline", "point", "eyeline", null, null },
        { "point.end.*", "point", "end", null, "*" },
        { "point.end.2.L", "point", "end", 2, "L" },
        { "edge.lower.*", "edge", "lower", null, "*" },
        { "edge.lower.2", "edge", "lower", 2, null },
        { "edge.lower.last", "edge", "lower", SelectorParser.Last, null },
        { "edge.cuff", "edge", "cuff", null, null },
        { "edge.collar", "edge", "collar", null, null },
        { "edge.armhole", "edge", "armhole", null, null },
        { "edge.cartouche", "edge", "cartouche", null, null },
        { "edge.blade.*", "edge", "blade", null, "*" },
        { "edge.blade.L", "edge", "blade", null, "L" },
        { "edge.rim", "edge", "rim", null, null },
        { "edge.rim.inner", "edge", "rim.inner", null, null },
        { "edge.rim.outer", "edge", "rim.outer", null, null },
        { "path.spine", "path", "spine", null, null },
        { "path.grip", "path", "grip", null, null },
        { "path.limb", "path", "limb", null, null },
        { "seam.side.R", "seam", "side", null, "R" },
        { "seam.meridian.3", "seam", "meridian", 3, null },
        { "seam.meridian.*", "seam", "meridian", null, "*" },
        { "face.flat.+", "face", "flat.+", null, null },
        { "face.riser.back", "face", "riser.back", null, null },
        { "point.holster.hip", "point", "holster.hip", null, null },
        { "point.sheath.throat", "point", "sheath.throat", null, null },
    };

    [Theory]
    [MemberData(nameof(PrintedSelectors))]
    public void EveryPrintedSelectorParses(string at, string kind, string name, int? index, string? side)
    {
        var p = SelectorParser.ParseAt(at, out var error);
        Assert.Null(error);
        Assert.NotNull(p);
        Assert.Equal((kind, name, index, side), (p!.Value.Kind, p.Value.Name, p.Value.Index, p.Value.Side));
        Assert.Null(p.Value.Window);
    }

    [Fact]
    public void AWindowBoundsTheChart()
    {
        var p = SelectorParser.ParseAt("face.outer[0.1..0.4,0..0.33]", out var error);
        Assert.Null(error);
        Assert.Equal((0.1, 0.4, 0.0, 0.33), p!.Value.Window);
        Assert.Equal("outer", p.Value.Name);
    }

    /// <summary>Review-2 note N8, folded into GearGrammar: thirteen edge classes, <c>rim</c> and <c>cartouche</c> among
    /// them, with <c>.inner</c>/<c>.outer</c> as suffixes; any other edge word, or a suffix that is not one of the two,
    /// is an edge no kit can dress and is refused.</summary>
    [Fact]
    public void EdgeSelectorsUseTheThirteenClasses()
    {
        Assert.Equal(13, GearGrammar.EdgeClasses.Count);
        Assert.NotNull(SelectorParser.ParseAt("edge.rim.inner", out _));
        Assert.NotNull(SelectorParser.ParseAt("edge.cartouche", out _));
        Assert.Null(SelectorParser.ParseAt("edge.hemline", out var e1));
        Assert.Contains("13 edge classes", e1, StringComparison.Ordinal);
        Assert.Null(SelectorParser.ParseAt("edge.rim.middle", out var e2));
        Assert.Contains(".inner or .outer", e2, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "an empty selector")]
    [InlineData("apex", "a selector is")]
    [InlineData("corner.apex", "not an anchor kind")]
    [InlineData("point..apex", "a selector is")]
    [InlineData("point.*.end", "'*' may only close")]
    [InlineData("point.ap ex", "a selector is")]
    [InlineData("face.outer[0.4..0.1,0..1]", "the window")]
    [InlineData("face.outer[0..1]", "the window")]
    [InlineData("face.outer[0..1,0..1", "a window is written")]
    public void ABrokenSelectorIsRefusedByName(string at, string says)
    {
        Assert.Null(SelectorParser.ParseAt(at, out var error));
        Assert.Contains(says, error, StringComparison.Ordinal);
    }

    // ---- the coverage grammar (spec 3.8.1) ----------------------------------------------------------------------

    public static TheoryData<string, string, bool, string?, double?, double?, double?, double?> CoverForms => new()
    {
        { "chest", "chest", false, null, null, null, null, null },
        { "back.upper", "back.upper", false, null, null, null, null, null },
        { "shin.X", "shin", false, "X", null, null, null, null },
        { "elbow.*", "elbow", false, "*", null, null, null, null },
        { "elbow.*:0.40-0.52", "elbow", false, "*", 0.40, 0.52, null, null },
        { "back.upper@140..220", "back.upper", false, null, null, null, 140, 220 },
        { "shin.X@90..270", "shin", false, "X", null, null, 90, 270 },
        { "upperArm.X@-70..200", "upperArm", false, "X", null, null, -70, 200 },
        { "forearm.X:0.52-0.70@60..120", "forearm", false, "X", 0.52, 0.70, 60, 120 },
        { "part:arm.X:0.00-0.55", "arm", true, "X", 0.00, 0.55, null, null },
        { "part:leg.X:0.52-1.0@0..180", "leg", true, "X", 0.52, 1.0, 0, 180 },
    };

    [Theory]
    [MemberData(nameof(CoverForms))]
    public void EveryCoverageFormParses(string selector, string name, bool isPart, string? side, double? s0, double? s1, double? t0, double? t1)
    {
        var c = SelectorParser.ParseCover(selector, out var error);
        Assert.Null(error);
        Assert.Equal(new CoverSelector(name, isPart, side, s0 is { } a ? (a, s1!.Value) : null, t0 is { } b ? (b, t1!.Value) : null), c);
    }

    [Theory]
    [InlineData("")]
    [InlineData("shin:0.80")]
    [InlineData("shin:0.9-0.8")]
    [InlineData("shin:0.5-1.2")]
    [InlineData("back.upper@220..140")]
    [InlineData("part:arm.X")]
    [InlineData("elbow.*.pit")]
    [InlineData("shin .X")]
    [InlineData("shin..X")]
    public void ABrokenCoverageSelectorIsRefused(string selector)
    {
        Assert.Null(SelectorParser.ParseCover(selector, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    // ---- the one call shape (D172; T-D1) ------------------------------------------------------------------------

    private static JsonObject J(string json) => JsonNode.Parse(json)!.AsObject();

    [Fact]
    public void TheOneCallShapeParses()
    {
        var call = SelectorParser.ParseCall(J("""
            { "m": "roll", "variant": { "2": "flat", "3": "round", "4": "roped" }, "host": { "stratum": "rigid" }, "at": "edge.lower.last",
              "from": 2, "params": { "d": 0.012, "role": { "2": "ink.dark", "3": "thread" } },
              "children": [ { "m": "stitch", "variant": "row", "at": "edge.lower", "children": [ { "m": "rivet", "variant": "dome", "at": "point.end.*" } ] } ],
              "_": "prose is silent" }
            """), out var error);
        Assert.Null(error);
        Assert.NotNull(call);
        Assert.Equal(("roll", "edge.lower.last", 2), (call!.Module, call.At, call.FromTier));
        Assert.Null(call.Variant);
        Assert.Equal(("stratum", "rigid"), call.Host!.Value);
        Assert.Equal(new[] { 2, 3, 4 }, call.VariantByTier!.Keys.OrderBy(k => k));
        Assert.Equal(new[] { null, "flat", "round", "roped" }, Enumerable.Range(1, 4).Select(call.VariantAt));
        Assert.Equal("stitch", call.Children.Single().Module);
        Assert.Equal("rivet", call.Children.Single().Children.Single().Module);
        Assert.False(call.Params.ContainsKey("_"));

        var t3 = call.ResolveAt(3, "rigid.cuirass", "edge.hem")!;
        Assert.Equal(("roll", "round", "rigid.cuirass", "edge.lower.last", 2), (t3.Module, t3.Variant, t3.HostId, t3.Selector, t3.FromTier));
        Assert.Equal("thread", t3.Params["role"]!.GetValue<string>());
        Assert.Equal(0.012, t3.Params["d"]!.GetValue<double>());
        Assert.Equal("rigid.cuirass", t3.Children.Single().HostId);
        Assert.Equal("point.end.*", t3.Children.Single().Children.Single().Selector);
        Assert.Null(call.ResolveAt(1, "rigid.cuirass", "edge.hem"));
        // A call that names no anchor binds where it is placed.
        var bare = SelectorParser.ParseCall(J("""{ "m": "rivet", "variant": "dome", "from": 3 }"""), out _)!;
        Assert.Equal(("", 3), (bare.At, bare.FromTier));
        Assert.Equal("edge.hem", bare.ResolveAt(4, "h", "edge.hem")!.Selector);
        Assert.Equal(1, SelectorParser.ParseCall(J("""{ "m": "rivet", "variant": "dome" }"""), out _)!.FromTier);
    }

    [Theory]
    [InlineData("""{ "m": "roll", "variant": "flat", "colour": "red" }""", "unknown key 'colour'")]
    [InlineData("""{ "variant": "flat" }""", "'m' (the module id) is missing")]
    [InlineData("""{ "m": "roll" }""", "'variant' is missing")]
    [InlineData("""{ "m": "roll", "variant": 3 }""", "neither a word nor a tier rung")]
    [InlineData("""{ "m": "roll", "variant": { "5": "flat" } }""", "is not a tier 1-4")]
    [InlineData("""{ "m": "roll", "variant": { "3": "round" }, "from": 2 }""", "starts at T3, after its from T2")]
    [InlineData("""{ "m": "roll", "variant": "flat", "host": { "colour": "red" } }""", "'host' must name exactly one of")]
    [InlineData("""{ "m": "roll", "variant": "flat", "host": { "asset": "a", "stratum": "b" } }""", "'host' must name exactly one of")]
    [InlineData("""{ "m": "roll", "variant": "flat", "from": 5 }""", "'from' is not a tier 1-4")]
    [InlineData("""{ "m": "roll", "variant": "flat", "from": 2.5 }""", "'from' is not a tier 1-4")]
    [InlineData("""{ "m": "roll", "variant": "flat", "at": "edge.hemline" }""", "is not one of the 13 edge classes")]
    [InlineData("""{ "m": "roll", "variant": "flat", "params": { "worn": { "d": 0.1 } } }""", "never names a size block")]
    [InlineData("""{ "m": "roll", "variant": "flat", "params": { "d": { "2": 0.1, "x": 0.2 } } }""", "mixes tier keys")]
    [InlineData("""{ "m": "roll", "variant": "flat", "params": { "d": { "2": { "3": 0.1 } } } }""", "not another rung")]
    [InlineData("""{ "m": "roll", "variant": "flat", "children": [ { "m": "a", "variant": "b", "children": [ { "m": "c", "variant": "d", "children": [ { "m": "e", "variant": "f" } ] } ] } ] }""", "children nest deeper than 2")]
    [InlineData("""{ "m": "roll", "variant": "flat", "children": { "m": "a" } }""", "'children' is not an array")]
    public void EveryOtherCallShapeIsRefusedByName(string json, string says)
    {
        Assert.Null(SelectorParser.ParseCall(J(json), out var error));
        Assert.Contains(says, error, StringComparison.Ordinal);
    }

    // ---- binding (T-D1) -----------------------------------------------------------------------------------------

    private static readonly string[] Stack =
    [
        "edge.lower.0", "edge.lower.1", "edge.lower.2", "point.end.0.L", "point.end.0.R", "point.end.1.L", "point.end.1.R",
        "edge.hem", "point.apex", "seam.side.R", "seam.side.L", "face.outer",
    ];

    [Theory]
    [InlineData("edge.lower.last", "edge.lower.2")]
    [InlineData("edge.lower.1", "edge.lower.1")]
    [InlineData("edge.lower", "edge.lower.0 edge.lower.1 edge.lower.2")]
    [InlineData("edge.lower.*", "edge.lower.0 edge.lower.1 edge.lower.2")]
    [InlineData("point.end.*", "point.end.0.L point.end.0.R point.end.1.L point.end.1.R")]
    [InlineData("point.end.1.L", "point.end.1.L")]
    [InlineData("point.end.last.R", "point.end.1.R")]
    [InlineData("seam.side.R", "seam.side.R")]
    [InlineData("point.apex", "point.apex")]
    [InlineData("point.apex.*", "point.apex")]
    [InlineData("face.outer[0..0.5,0..1]", "face.outer")]
    [InlineData("point.end", "")]
    [InlineData("edge.collar", "")]
    [InlineData("edge.lower.7", "")]
    [InlineData("seam.side", "")]
    public void ASelectorBindsByOneRule(string selector, string expected)
    {
        var bound = SelectorParser.Bind(selector, Stack, out var error);
        Assert.Null(error);
        Assert.Equal(expected, string.Join(' ', bound!));
    }

    /// <summary>A stack that publishes a literal <c>.last</c> (spec 3.7.3: a lame stack publishes edge.lower.k and
    /// edge.lower.last) binds that one; a published name that does not parse is the publisher's error, by name.</summary>
    [Fact]
    public void LastIsLiteralWhenPublishedAndAnUnparseableAnchorIsAnError()
    {
        Assert.Equal(new[] { "edge.lower.last" }, SelectorParser.Bind("edge.lower.last", ["edge.lower.0", "edge.lower.last"], out _));
        Assert.Null(SelectorParser.Bind("edge.hem", ["edge.hemline"], out var e1));
        Assert.Contains("published anchor 'edge.hemline'", e1, StringComparison.Ordinal);
        Assert.Null(SelectorParser.Bind("edge.hemline", ["edge.hem"], out var e2));
        Assert.Contains("13 edge classes", e2, StringComparison.Ordinal);
    }
}
