using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// THE ANGEL UNFURL AS DATA (LC10; the owner, 2026-10-16: "the wings shouldn't unfurl like an insect but like an angel";
/// "think about how animators stylize their art"). WingUnfurl.cs is the grammar, humanoid-kit.json's root
/// motion.wingUnfurl the shared timing, and each race wing joint's spread row names its stage.
///
/// What this file holds, engine-free:
///   * the curve: progress 0 and 1 give exactly 0 and 1, the smoothstep between keys (its midpoint and its zero slope at
///     a key), every frame bounded by its two keys, clamping and the non-finite rule, and no keys = the linear blend;
///   * the keys' contract, each clause refused by a fixture (first key, last key, order, range, count, a non-number);
///   * the parse: the shipped block read, a broken key a FormatException naming it, a stage the root does not hold a
///     notice, and a kit without the block keeping every joint linear;
///   * Advance: opening at 1 / seconds, closing at 1 / furlSeconds, never past the target;
///   * THE SHIPPED MOTION IS AN ANIMATOR'S, NOT AN INSECT'S, written as checks on the Solteria's stages: the chain plays in
///     sequence (each joint reaches half its out turn after the joint before it: shoulder, elbow, the vanes, the tips:
///     overlap), the shoulder gathers before it opens (anticipation: a key below 0 or a back sweep past 1 before its
///     main sweep), and the last stage overshoots and settles (follow-through: a key past 1). Revision 3's linear blend,
///     the insect opening, fails every one of them (its fixture below). These are the SHAPE of the keys; whether the
///     gather READS is a posed body's question (LC10-fix, the review: a 7 degree dip on a hidden strut passed here), so
///     WingUnfurlPoseTests holds its floor: the wings' mass centre sinks at least 0.05 tiles before it rises.
///
/// Mutations that turn this file red (each run once, seen red, restored with cp; scratchpad/w13/appendixA/LC10.md): the
/// smoothstep replaced by the linear interpolation - TheCurveEasesBetweenKeys; KeysProblem's last-key clause removed -
/// EveryContractClauseIsRefused and ABrokenKeyIsAFormatErrorNamingIt; KitCatalog's stage lint disabled -
/// AStageTheRootLacksIsANotice; the elbow's stage name removed from the shipped kit (that joint back on the linear
/// blend) - TheShippedWingsUnfurlLikeAnAngel and TheShippedBlockIsReadAndEveryWingJointHasAStage.
/// </summary>
public class WingUnfurlTests
{
    private readonly ITestOutputHelper _out;
    public WingUnfurlTests(ITestOutputHelper output) => _out = output;

    private static KitUnfurlKey K(double t, double f) => new(t, f);

    private static KitCatalog Shipped
    {
        get
        {
            var (kit, warning, _) = KitCatalog.Load(LookConfigTests.Root);
            Assert.Null(warning);
            return kit!;
        }
    }

    private static KitCatalog Fixture(Action<JsonObject> edit)
    {
        var json = LookConfigTests.ShippedJson(KitCatalog.FileName);
        edit(json);
        return KitCatalog.Parse(json.ToJsonString());
    }

    // ---- the curve ---------------------------------------------------------------------------------------------------

    [Fact]
    public void TheCurveEasesBetweenKeys()
    {
        var keys = new[] { K(0, 0), K(0.2, -0.5), K(0.6, 1.2), K(1, 1) };
        Assert.Equal(0.0, WingUnfurl.Evaluate(keys, 0));
        Assert.Equal(1.0, WingUnfurl.Evaluate(keys, 1));
        Assert.Equal(-0.5, WingUnfurl.Evaluate(keys, 0.2));
        Assert.Equal(1.2, WingUnfurl.Evaluate(keys, 0.6), 12);
        // Half way between two keys the smoothstep is half way too; a quarter of the way it is 0.15625 of the way
        // (3u^2 - 2u^3 at u = 0.25), where the linear interpolation would be 0.25.
        Assert.Equal(0.35, WingUnfurl.Evaluate(keys, 0.4), 12);
        Assert.Equal(-0.5 + 1.7 * 0.15625, WingUnfurl.Evaluate(keys, 0.3), 12);
        // Zero slope at a key: a hair either side of the overshoot's peak reads below it on both sides.
        Assert.True(WingUnfurl.Evaluate(keys, 0.599) < 1.2 && WingUnfurl.Evaluate(keys, 0.601) < 1.2);
        Assert.True(1.2 - WingUnfurl.Evaluate(keys, 0.599) < 1e-4, "the peak is not eased: the slope at the key is not zero");
    }

    [Fact]
    public void EveryFrameIsBoundedByItsTwoKeys()
    {
        var keys = new[] { K(0, 0), K(0.12, -0.6), K(0.46, 1.15), K(0.68, 1), K(1, 1) };
        for (var i = 0; i <= 1000; i++)
        {
            var p = i / 1000.0;
            var f = WingUnfurl.Evaluate(keys, p);
            var b = Array.FindIndex(keys, k => k.T >= p);
            var lo = b <= 0 ? keys[0] : keys[b - 1];
            var hi = keys[Math.Max(b, 0)];
            Assert.InRange(f, Math.Min(lo.F, hi.F) - 1e-12, Math.Max(lo.F, hi.F) + 1e-12);
        }
    }

    [Fact]
    public void NoKeysIsTheLinearBlendAndBadProgressIsClamped()
    {
        Assert.Equal(0.37, WingUnfurl.Evaluate(null, 0.37));
        Assert.Equal(0.37, WingUnfurl.Evaluate(Array.Empty<KitUnfurlKey>(), 0.37));
        var keys = new[] { K(0, 0), K(0.5, 1.1), K(1, 1) };
        Assert.Equal(0.0, WingUnfurl.Evaluate(keys, -3));
        Assert.Equal(1.0, WingUnfurl.Evaluate(keys, 7));
        Assert.Equal(0.0, WingUnfurl.Evaluate(keys, double.NaN));
        Assert.Equal(0.0, WingUnfurl.Evaluate(null, double.PositiveInfinity));
    }

    // ---- the keys' contract ------------------------------------------------------------------------------------------

    [Fact]
    public void EveryContractClauseIsRefused()
    {
        Assert.Null(WingUnfurl.KeysProblem(new[] { K(0, 0), K(1, 1) }));
        Assert.Null(WingUnfurl.KeysProblem(new[] { K(0, 0), K(0.1, -1), K(0.5, 2), K(1, 1) }));
        var bad = new (string Why, KitUnfurlKey[] Keys)[]
        {
            ("one key", new[] { K(0, 0) }),
            ("first key not the rest", new[] { K(0, 0.1), K(1, 1) }),
            ("first key late", new[] { K(0.05, 0), K(1, 1) }),
            ("last key not the spread", new[] { K(0, 0), K(1, 1.05) }),
            ("last key early", new[] { K(0, 0), K(0.9, 1) }),
            ("out of order", new[] { K(0, 0), K(0.6, 0.5), K(0.4, 0.8), K(1, 1) }),
            ("a repeated progress", new[] { K(0, 0), K(0.5, 0.5), K(0.5, 0.8), K(1, 1) }),
            ("a fraction past 2", new[] { K(0, 0), K(0.5, 2.5), K(1, 1) }),
            ("a fraction under -1", new[] { K(0, 0), K(0.5, -1.5), K(1, 1) }),
            ("not finite", new[] { K(0, 0), K(0.5, double.NaN), K(1, 1) }),
        };
        foreach (var (why, keys) in bad)
        {
            var problem = WingUnfurl.KeysProblem(keys);
            _out.WriteLine($"{why}: {problem}");
            Assert.True(problem is not null, $"the keys' contract admitted: {why}");
        }
    }

    // ---- the parse ---------------------------------------------------------------------------------------------------

    [Fact]
    public void TheShippedBlockIsReadAndEveryWingJointHasAStage()
    {
        var kit = Shipped;
        var u = kit.Motion.WingUnfurl;
        Assert.True(u.Seconds > 0 && u.FurlSeconds > 0, $"seconds {u.Seconds}, furlSeconds {u.FurlSeconds}");
        Assert.NotEmpty(u.Stages);
        foreach (var (name, st) in u.Stages)
        {
            Assert.Null(WingUnfurl.KeysProblem(st.Out));
            Assert.Null(WingUnfurl.KeysProblem(st.Back));
            _out.WriteLine($"stage {name}: out {string.Join(" ", st.Out.Select(k => $"[{k.T},{k.F}]"))}; back {string.Join(" ", st.Back.Select(k => $"[{k.T},{k.F}]"))}");
        }
        var winged = kit.Races.Values.Where(r => r.Motion.Wings.Count > 0).ToList();
        Assert.Contains(winged, r => r.Id == "solteria");
        foreach (var race in winged)
            foreach (var (joint, ws) in race.Motion.Wings)
            {
                Assert.True(ws.Stage is not null, $"{race.Id} {joint} names no stage: it would open on the linear blend, the insect's");
                Assert.True(u.Stages.ContainsKey(ws.Stage!), $"{race.Id} {joint} names the stage '{ws.Stage}', which motion.wingUnfurl lacks");
            }
        Assert.DoesNotContain(kit.Notices, n => n.Contains("wingUnfurl", StringComparison.Ordinal));
    }

    [Fact]
    public void ABrokenKeyIsAFormatErrorNamingIt()
    {
        static JsonObject Elbow(JsonObject j) => j["motion"]!["wingUnfurl"]!["stages"]!["elbow"]!.AsObject();
        var e1 = Assert.Throws<FormatException>(() => Fixture(j => Elbow(j)["out"]!.AsArray().RemoveAt(Elbow(j)["out"]!.AsArray().Count - 1)));
        Assert.Contains("motion.wingUnfurl.stages.elbow.out", e1.Message);
        var e2 = Assert.Throws<FormatException>(() => Fixture(j => Elbow(j)["back"]!.AsArray()[0] = new JsonArray(0, 0.2)));
        Assert.Contains("motion.wingUnfurl.stages.elbow.back", e2.Message);
        var e3 = Assert.Throws<FormatException>(() => Fixture(j => Elbow(j)["out"]!.AsArray()[1] = new JsonArray(0.3)));
        Assert.Contains("a key is [t, f]", e3.Message);
        var e4 = Assert.Throws<FormatException>(() => Fixture(j => j["motion"]!["wingUnfurl"]!["seconds"] = 0));
        Assert.Contains("motion.wingUnfurl.seconds", e4.Message);
        _out.WriteLine(string.Join("\n", e1.Message, e2.Message, e3.Message, e4.Message));
    }

    [Fact]
    public void AStageTheRootLacksIsANotice()
    {
        var kit = Fixture(j => j["races"]!["solteria"]!["motion"]!["wings"]!["spread"]!["wing.X.1"]!["stage"] = "flutter");
        var notice = kit.Notices.SingleOrDefault(n => n.Contains("'flutter' is not a stage of motion.wingUnfurl", StringComparison.Ordinal));
        _out.WriteLine(notice ?? "(none)");
        Assert.NotNull(notice);
        Assert.Equal("flutter", kit.Races["solteria"].Motion.Wings["wing.X.1"].Stage);
    }

    [Fact]
    public void AKitWithoutTheBlockKeepsEveryJointLinear()
    {
        var kit = Fixture(j =>
        {
            j["motion"]!.AsObject().Remove("wingUnfurl");
            foreach (var (_, row) in j["races"]!["solteria"]!["motion"]!["wings"]!["spread"]!.AsObject())
                row!.AsObject().Remove("stage");
        });
        Assert.Same(KitWingUnfurl.None, kit.Motion.WingUnfurl);
        Assert.All(kit.Races["solteria"].Motion.Wings.Values, w => Assert.Null(w.Stage));
        Assert.DoesNotContain(kit.Notices, n => n.Contains("wingUnfurl", StringComparison.Ordinal));
    }

    // ---- Advance -----------------------------------------------------------------------------------------------------

    [Fact]
    public void AdvanceOpensAndClosesAtTheirOwnPace()
    {
        var u = new KitWingUnfurl(0.8, 0.5, new Dictionary<string, KitWingStage>());
        Assert.Equal(0.25, WingUnfurl.Advance(0, 1, 0.2, u), 12);
        Assert.Equal(0.6, WingUnfurl.Advance(1, 0, 0.2, u), 12);
        Assert.Equal(1.0, WingUnfurl.Advance(0.9, 1, 0.5, u));
        Assert.Equal(0.0, WingUnfurl.Advance(0.1, 0, 0.5, u));
        Assert.Equal(0.4, WingUnfurl.Advance(0.4, 0.4, 0.5, u));
        Assert.Equal(0.4, WingUnfurl.Advance(0.4, 1, 0, u));
        Assert.Equal(1.0, WingUnfurl.Advance(0.2, 1, 0.01, KitWingUnfurl.None));
        // A full unfurl from rest in 60 Hz ticks lands at 1 in seconds * 60 ticks (one tick of rounding).
        var p = 0.0;
        var ticks = 0;
        while (p < 1 && ticks < 1000) { p = WingUnfurl.Advance(p, 1, 1.0 / 60, Shipped.Motion.WingUnfurl); ticks++; }
        _out.WriteLine($"a full unfurl at 60 Hz: {ticks} ticks ({Shipped.Motion.WingUnfurl.Seconds} s)");
        Assert.InRange(ticks, (int)Math.Floor(Shipped.Motion.WingUnfurl.Seconds * 60), (int)Math.Ceiling(Shipped.Motion.WingUnfurl.Seconds * 60) + 1);
    }

    // ---- the shipped motion: an animator's, not an insect's ----------------------------------------------------------

    /// <summary>The chain order of the Solteria's wing (the owner's "shoulder, then elbow, then the tips"): the strut,
    /// the blade, the vanes from the blade's side to the tail's, then the tail. Every staged joint of the race must be
    /// in it, so a joint added later is placed in the chain on purpose.</summary>
    private static readonly string[] Chain =
        { "wing.X.0", "wing.X.1", "wing.vane1.X.0", "wing.vane2.X.0", "wing.vane3.X.0", "wing.vane4.X.0", "wing.vane5.X.0", "wingtail.X.0" };

    /// <summary>The first progress (to 0.001) at which a stage's out fraction reaches one half, or NaN.</summary>
    private static double HalfWay(IReadOnlyList<KitUnfurlKey>? keys)
    {
        for (var i = 0; i <= 1000; i++)
            if (WingUnfurl.Evaluate(keys, i / 1000.0) >= 0.5) return i / 1000.0;
        return double.NaN;
    }

    internal static IEnumerable<string> AnimatorFails(KitCatalog kit, string race)
    {
        var wings = kit.Races[race].Motion.Wings;
        var stages = kit.Motion.WingUnfurl.Stages;
        KitWingStage? StageOf(string j) => wings[j].Stage is { } s && stages.TryGetValue(s, out var st) ? st : null;
        foreach (var j in wings.Keys.Where(j => Array.IndexOf(Chain, j) < 0))
            yield return $"{j} is not in the chain order this check knows";
        var order = Chain.Where(wings.ContainsKey).ToArray();
        // Overlap: each joint is half open strictly after the one before it, unless the two play the same stage (the
        // last vane and the tail open together, as the tips).
        var prev = -1.0;
        string? prevStage = null;
        foreach (var j in order)
        {
            var h = HalfWay(StageOf(j)?.Out);
            var same = wings[j].Stage is { } s && s == prevStage;
            if (!(h > prev) && !same) yield return $"{j} is half open at progress {h}, not after the joint before it ({prev}): the chain opens at once";
            prev = h;
            prevStage = wings[j].Stage;
        }
        // Anticipation: the first joint gathers (out below 0, or its back sweep past its mark) before its main sweep.
        var first = StageOf(order[0]);
        var gathers = first is not null && (first.Out.Any(k => k.F < 0 && k.T < HalfWay(first.Out)) || first.Back.Any(k => k.F > 1 && k.T < HalfWay(first.Out)));
        if (!gathers) yield return $"{order[0]} does not gather before it opens (no anticipation)";
        // Follow-through: the last joint overshoots (a key past 1) and settles at 1.
        var last = StageOf(order[^1]);
        if (last is null || !last.Out.Any(k => k.F > 1)) yield return $"{order[^1]} does not overshoot (no follow-through)";
    }

    [Fact]
    public void TheShippedWingsUnfurlLikeAnAngel()
    {
        var kit = Shipped;
        foreach (var j in Chain.Where(kit.Races["solteria"].Motion.Wings.ContainsKey))
        {
            var w = kit.Races["solteria"].Motion.Wings[j];
            var st = kit.Motion.WingUnfurl.Stages[w.Stage!];
            _out.WriteLine($"{j}: stage {w.Stage}, half open at {HalfWay(st.Out):0.000}, spread out {w.OutDeg} back {w.BackDeg}");
        }
        var fails = AnimatorFails(kit, "solteria").ToList();
        Assert.True(fails.Count == 0, string.Join("\n", fails));

        // The insect fixture: revision 3's linear blend (every stage name removed) fails the sequence, the gather and
        // the overshoot.
        var insect = Fixture(j =>
        {
            foreach (var (_, row) in j["races"]!["solteria"]!["motion"]!["wings"]!["spread"]!.AsObject())
                row!.AsObject().Remove("stage");
        });
        var red = AnimatorFails(insect, "solteria").ToList();
        _out.WriteLine("the linear blend: " + string.Join(" | ", red));
        Assert.Contains(red, f => f.Contains("opens at once", StringComparison.Ordinal));
        Assert.Contains(red, f => f.Contains("no anticipation", StringComparison.Ordinal));
        Assert.Contains(red, f => f.Contains("no follow-through", StringComparison.Ordinal));
    }
}
