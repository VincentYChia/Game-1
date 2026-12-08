using System.Globalization;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// T50, the weight ladder, on CPU-skinned rest meshes (spec 11.1 T50; task AR4h): at every step 1-4, from the front,
/// standard build, the outfit's half-width (tiles, the greater side from the body's axis, so a one-sided spaulder reads on
/// its own side) at the SHOULDER line (the upper-arm joint's height) and the CHEST line (spine.2's), and the widest
/// half-width in the HEAD, HANDS, LEGS and FEET windows (people_sheet's region bands read in heights): heavy at least
/// max(padded, mail) + 0.020 at the shoulder line and at least max(padded, mail) at the chest line (PROPOSED, below);
/// padded and mail at least light at the chest line; light's spaulder side at most min(padded, mail) + 0.005 at the
/// shoulder line; heavy >= medium >= light in the four windows.
/// <para>THE THIN METHOD (PROPOSAL rev 2, 3.3 and 3.6; owner-approved 2026-11-01): weight reads from coverage, flare and
/// outline families, never from bulk. The shoulder line's 0.020 margin is T50's own (spec 3.8.15, D122: "heavy >= medium
/// + 0.020 at the shoulder and chest lines"), kept as the spec writes it: a heavy meets it by the flare of its hanging
/// cascade, not by thickness. (D82's kept outline gate is a different rule, the shoulder at least 4 px past the sleeve
/// at game14, which the sheet's T13 rows read; PROPOSAL 3.6 keeps it, met by flare.)
/// THE CHEST LINE IS A PROPOSAL, NOT YET A SPEC CHANGE: this file reads it as an ORDER (heavy at least medium), because a
/// thin heavy chest is the mail and a 3-5 mm plate step over it, and a 0.020-tile margin there could only be met by the
/// bulk the method removes. PROPOSAL 3.6 and 8.2 Q2 list what the thin method retires (D17's proud steps, D82's crown
/// heights, D89's area bracket), and T50's chest margin is not on that list, so the order is request AR4h-4's
/// proposal until the owner records it as a T50 change (review rv-AR4h finding 3). AR4h only prints the ladder; the row
/// that first gates it (AR7b) reads AR4h-4's answer first. The window rows were always an order.</para>
/// <para>AR4h PRINTS the ladder (a flag; AR7b gates it on Planoman and GA per people, O33): on the toy outfits (heavy
/// and robes, AR1a's) only the rows two present weights can be read on exist, and the gate case waits for the slot
/// batches. What this file types: the measurement itself (each layered asset built through the bench's chain on the
/// look's own placement, meshed at LOD0 and skinned to the rest pose with the outfit's splay), red when it reads
/// nothing; and the ladder's rule, red on spec T50's two fixtures (the w17 M2 kit, mail 0.280 against heavy 0.246; the
/// revision-4 first knee cops, light 0.030 over medium 0.024 in the LEGS window) beside controls that pass.</para>
/// <para>Mutations that turn this file red (w13/appendixA/AR4h.md): the heavy margin's sign flipped
/// (<see cref="TheM2KitIsRed"/>'s 0.015 case); the windows' rule read in rank order reversed
/// (<see cref="TheFirstKneeCopsAreRed"/>); the half-width read as the full width (<see cref="TheHalfWidthIsTheGreaterSide"/>).</para>
/// </summary>
public class WeightLadderTests
{
    private readonly ITestOutputHelper _out;

    public WeightLadderTests(ITestOutputHelper output) => _out = output;

    /// <summary>The shoulder line's margin (tiles): T50's own (spec 3.8.15, D122), met by flare (PROPOSAL 3.6).</summary>
    internal const double HeavyMargin = 0.020;

    /// <summary>The chest line's margin (tiles): none, PROPOSED (request AR4h-4; the spec's T50 still reads + 0.020).
    /// PROPOSAL 3.3 makes the chest a few millimetres of layers, so the heavy chest is read against the medium ones as an
    /// order (it wears them and more), never as bulk added.</summary>
    internal const double ChestMargin = 0.0;
    internal const double LightSlack = 0.005;

    /// <summary>The weights in ladder order (robes is not on the ladder: a robe is read by its hem, never its width).</summary>
    internal static readonly IReadOnlyDictionary<string, int> Rank = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["light"] = 1, ["medium"] = 2, ["padded"] = 2, ["mail"] = 2, ["heavy"] = 3,
    };

    /// <summary>
    /// The ladder's rows on one step's widths (<c>weight -&gt; line -&gt; half-width</c>): each (rule, margin, holds). Only
    /// the rows the present weights can be read on: a step with heavy and robes alone has no row (the people_sheet
    /// sheet's ladder_flags, the same rules on pictures).
    /// </summary>
    internal static List<(string Rule, double Margin, bool Holds)> Ladder(IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>> w)
    {
        var rows = new List<(string, double, bool)>();
        double? Get(string weight, string line) => w.TryGetValue(weight, out var l) && l.TryGetValue(line, out var v) ? v : null;
        var medium = new[] { "medium", "padded", "mail" }.Where(w.ContainsKey).ToList();
        foreach (var line in new[] { "shoulder", "chest" })
            if (Get("heavy", line) is { } h && medium.Select(m => Get(m, line)).Where(x => x is not null).Select(x => x!.Value).ToList() is { Count: > 0 } ms)
            {
                var margin = line == "shoulder" ? HeavyMargin : ChestMargin;
                rows.Add(($"heavy {line} >= max({string.Join(",", medium)}) + {margin.ToString(CultureInfo.InvariantCulture)}", h - ms.Max() - margin, h >= ms.Max() + margin));
            }
        if (Get("light", "chest") is { } lc)
            foreach (var m in medium)
                if (Get(m, "chest") is { } mc) rows.Add(($"{m} chest >= light chest", mc - lc, mc >= lc));
        if (Get("light", "shoulder") is { } ls && medium.Select(m => Get(m, "shoulder")).Where(x => x is not null).Select(x => x!.Value).ToList() is { Count: > 0 } mins)
            rows.Add(($"light shoulder <= min(medium) + {LightSlack}", mins.Min() + LightSlack - ls, ls <= mins.Min() + LightSlack));
        var ranked = w.Keys.Where(Rank.ContainsKey).OrderBy(k => Rank[k]).ThenBy(k => k, StringComparer.Ordinal).ToList();
        foreach (var line in new[] { "HEAD", "HANDS", "LEGS", "FEET" })
        {
            var seq = ranked.Where(k => Get(k, line) is not null).ToList();
            for (var i = 0; i + 1 < seq.Count; i++)
                if (Rank[seq[i + 1]] > Rank[seq[i]])
                {
                    var (lo, hi) = (Get(seq[i], line)!.Value, Get(seq[i + 1], line)!.Value);
                    rows.Add(($"{line} {seq[i + 1]} >= {seq[i]}", hi - lo, hi >= lo));
                }
        }
        return rows;
    }

    /// <summary>
    /// One outfit worn alone at a step on Planoman's standard build (the bench's body), front view: the half-widths at
    /// the shoulder and chest lines and the widest in its slot's window, tiles. The look is composed and finished as the
    /// game composes it (LayeredLooks.Finished), each layered asset built through the bench's chain on the look's OWN
    /// placement (LookOutfit.Finish's Param) and meshed at LOD0, the base body with it, every vertex skinned to the rest
    /// pose with the outfit's splay (PeopleWorld.Rest, the envelope suite's pose).
    /// </summary>
    internal static IReadOnlyDictionary<string, double> Widths(GearLayersCatalog catalog, string slot, string outfit, int step)
    {
        var world = PeopleWorld.Shipped.Value;
        var cfg = PeopleShipped.Config.Value;
        var par = new ParallelOptions { MaxDegreeOfParallelism = 4 };
        var finished = LayeredLooks.Finished(catalog, (slot, outfit, step));
        var row = catalog.Config.Outfits[slot][outfit];
        var splay = (float)(slot == "chestplate" && row.ArmSplayDeg is { } s ? s : PlayerLook.DefaultSplayDeg);
        var body = LayeredBench.Body;
        var baseMesh = world.Base(body.Race, body.Build, body.Head);
        var rig = world.Assembler.Rig(baseMesh);
        var pose = world.Rest(body.Race, body.Build, body.Head, splay, 0f, 0f, 0f);
        var arrays = new List<BodyArrays> { baseMesh.Lod(0) };
        foreach (var p in finished.Where(p => p.Source is not null))
        {
            var place = LayerPlacement.Parse(p.Param, out var error) ?? throw new InvalidOperationException($"{p.PieceId}: {error}");
            var built = LayeredBench.Build(p.Source!.Look!, p.Source.Instance, catalog, place);
            arrays.AddRange(built.Pieces.Select(r => BodyMesher.Build(r.Recipe, cfg, 0, par, out _)));
        }
        var posed = arrays.Select(a => (P: CpuSkin.Apply(a, pose.Skin).P, T: a.IndicesCcw)).ToList();
        float J(string joint) { var j = rig.IndexOf(joint); return (pose.Skin[j] * (-rig.Binds[j].Origin)).Y; }
        double? At(float h) => HalfWidthAt(posed, h);
        double? Widest(float from, float to)
        {
            double? best = null;
            for (var h = Math.Min(from, to); h <= Math.Max(from, to); h += 0.01f)
                if (At(h) is { } v && (best is null || v > best)) best = v;
            return best;
        }
        var top = posed.Max(x => x.P.Length == 0 ? 0f : x.P.Max(q => q.Y));
        var (elbow, wrist, hip, knee) = (J("arm.R.1"), J("arm.R.2"), J("leg.R.0"), J("leg.R.1"));
        var w = new Dictionary<string, double>(StringComparer.Ordinal);
        void Put(string key, double? v) { if (v is { } x) w[key] = x; }
        Put("shoulder", At(J("arm.R.0")));
        Put("chest", At(J("spine.2")));
        // "waist" (gear-layers.json's own regions table: torso s [0.28, 0.38], "flex": true) rides no joint of its
        // own -- unlike "hips" (s [0.00, 0.28], rides spine.0) and "belly" (s [0.38, 0.55], rides spine.1) either side
        // of it, which is exactly why A3 (PLAN_DELTA LANE-A, "the T3/T4 waist is no wider than T1's") had no existing
        // height to read until now. Its own flex zone sits directly between those two joints, so its height is their
        // midpoint -- the same blend the region's "flex" flag already implies, not a new body landmark.
        Put("waist", At((J("spine.0") + J("spine.1")) / 2f));
        var window = slot switch
        {
            "helmet" => ("HEAD", J("neck.0"), top),
            "gauntlets" => ("HANDS", wrist - 0.6f * Math.Abs(elbow - wrist), elbow),
            "leggings" => ("LEGS", 0f, hip),
            "boots" => ("FEET", 0f, knee),
            _ => ((string?)null, 0f, 0f),
        };
        if (window.Item1 is { } name) Put(name, Widest(window.Item2, window.Item3));
        return w;
    }

    /// <summary>
    /// The half-width (tiles) of posed meshes on the horizontal plane at height <paramref name="h"/>, seen from the front:
    /// every triangle edge crossing the plane gives its crossing's z (the body frame: +x front, +y up, so z is across the
    /// figure), and the half-width is the greater of the two sides' extents from the body's axis (z = 0), so a one-sided
    /// spaulder reads on its own side and never as half of the full width. Null when nothing crosses the plane.
    /// </summary>
    internal static double? HalfWidthAt(IEnumerable<(Vector3[] P, int[] T)> posed, float h)
    {
        float lo = float.MaxValue, hi = float.MinValue;
        foreach (var (p, t) in posed)
            for (var i = 0; i + 2 < t.Length; i += 3)
                for (var e = 0; e < 3; e++)
                {
                    var a = p[t[i + e]];
                    var b = p[t[i + (e + 1) % 3]];
                    if ((a.Y - h) * (b.Y - h) > 0 || a.Y == b.Y) continue;
                    var z = a.Z + (b.Z - a.Z) * (h - a.Y) / (b.Y - a.Y);
                    lo = Math.Min(lo, z);
                    hi = Math.Max(hi, z);
                }
        return hi < lo ? null : Math.Max(hi, -lo);
    }

    /// <summary>The measurement on a mesh whose answer is known: a slab from z = -0.10 to z = +0.30 between heights 1.0
    /// and 1.5 reads 0.30 at 1.2 (the greater side, never the 0.40 full width or the 0.20 mean), and nothing above it.</summary>
    [Fact]
    public void TheHalfWidthIsTheGreaterSide()
    {
        var p = new[]
        {
            new Vector3(0f, 1.0f, -0.10f), new Vector3(0f, 1.0f, 0.30f), new Vector3(0f, 1.5f, 0.30f), new Vector3(0f, 1.5f, -0.10f),
        };
        var t = new[] { 0, 1, 2, 0, 2, 3 };
        var posed = new[] { (p, t) };
        Assert.Equal(0.30, HalfWidthAt(posed, 1.2f)!.Value, 4);
        Assert.Null(HalfWidthAt(posed, 1.7f));
    }

    /// <summary>The ladder of the toy outfits at every step, printed (a flag, AR7b gates it), and the measurement typed:
    /// every outfit reads a finite half-width at its lines and window, and the heavy chest stands wider than the bare body
    /// at the chest line (armor over a body can only add width there).</summary>
    [Fact]
    public void TheLadderOfTheToyOutfitsIsPrinted()
    {
        var catalog = LayeredBench.Toy;
        var world = PeopleWorld.Shipped.Value;
        var bare = world.Base(LayeredBench.Body.Race, LayeredBench.Body.Build, LayeredBench.Body.Head);
        foreach (var step in new[] { 1, 2, 3, 4 })
        {
            var byWeight = new Dictionary<string, IReadOnlyDictionary<string, double>>(StringComparer.Ordinal);
            foreach (var (slot, rows) in catalog.Config.Outfits.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                foreach (var outfit in rows.Keys.OrderBy(o => o, StringComparer.Ordinal))
                {
                    var w = Widths(catalog, slot, outfit, step);
                    _out.WriteLine(string.Create(CultureInfo.InvariantCulture,
                        $"s{step} {slot}.{outfit}: {string.Join("  ", w.Select(kv => $"{kv.Key} {kv.Value:0.0000}"))}"));
                    Assert.True(w.Count > 0 && w.Values.All(double.IsFinite), $"{slot}.{outfit} s{step}: the measurement read nothing");
                    var merged = byWeight.TryGetValue(outfit, out var have) ? new Dictionary<string, double>(have) : new Dictionary<string, double>();
                    foreach (var (k, v) in w) if (slot == "chestplate" || k is "HEAD" or "HANDS" or "LEGS" or "FEET") merged[k] = v;
                    byWeight[outfit] = merged;
                }
            var ladder = Ladder(byWeight);
            foreach (var (rule, margin, holds) in ladder)
                _out.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  s{step} {rule}: {margin:+0.0000;-0.0000} {(holds ? "holds" : "FLAG")}"));
            if (ladder.Count == 0) _out.WriteLine($"  s{step}: no ladder row (weights present: {string.Join(", ", byWeight.Keys)})");
        }
        var heavy = Widths(catalog, "chestplate", "heavy", 1)["chest"];
        var pose = world.Rest(LayeredBench.Body.Race, LayeredBench.Body.Build, LayeredBench.Body.Head, PlayerLook.DefaultSplayDeg, 0f, 0f, 0f);
        var rig = world.Assembler.Rig(bare);
        var j = rig.IndexOf("spine.2");
        var chestY = (pose.Skin[j] * (-rig.Binds[j].Origin)).Y;
        var p = CpuSkin.Apply(bare.Lod(0), pose.Skin).P;
        var t = bare.Lod(0).IndicesCcw;
        var bareHalf = 0f;
        for (var i = 0; i + 2 < t.Length; i += 3)
            for (var e = 0; e < 3; e++)
            {
                var a = p[t[i + e]];
                var b = p[t[i + (e + 1) % 3]];
                if ((a.Y - chestY) * (b.Y - chestY) > 0 || a.Y == b.Y) continue;
                bareHalf = Math.Max(bareHalf, Math.Abs(a.Z + (b.Z - a.Z) * (chestY - a.Y) / (b.Y - a.Y)));
            }
        _out.WriteLine(string.Create(CultureInfo.InvariantCulture, $"bare chest half-width {bareHalf:0.0000}, toy heavy T1 {heavy:0.0000}"));
        Assert.True(heavy > bareHalf, $"the toy heavy chest ({heavy:0.0000}) reads no wider than the bare body ({bareHalf:0.0000}) at the chest line");
        // And not absurdly wider: a chest standing more than 0.15 tiles off the body's own half-width is a measurement
        // fault (the full width read as a half, or the depth axis read as the width), never armor.
        Assert.True(heavy < bareHalf + 0.15, $"the toy heavy chest ({heavy:0.0000}) reads more than 0.15 tiles off the bare body ({bareHalf:0.0000}): a measurement fault");
    }

    private static IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>> W(params (string Weight, string Line, double V)[] xs)
        => xs.GroupBy(x => x.Weight).ToDictionary(g => g.Key, g => (IReadOnlyDictionary<string, double>)g.ToDictionary(x => x.Line, x => x.V));

    /// <summary>Spec T50's fixture: the w17 M2 kit, mail 0.280 against heavy 0.246 at the shoulder line, is red; heavy 0.300
    /// against mail 0.270 holds.</summary>
    [Fact]
    public void TheM2KitIsRed()
    {
        var m2 = Ladder(W(("heavy", "shoulder", 0.246), ("mail", "shoulder", 0.280), ("heavy", "chest", 0.240), ("mail", "chest", 0.262)));
        Assert.Contains(m2, r => !r.Holds && r.Rule.StartsWith("heavy shoulder", StringComparison.Ordinal));
        var fine = Ladder(W(("heavy", "shoulder", 0.300), ("mail", "shoulder", 0.270), ("heavy", "chest", 0.290), ("mail", "chest", 0.262)));
        Assert.NotEmpty(fine);
        Assert.All(fine, r => Assert.True(r.Holds, r.Rule));
        // Wider is not enough at the shoulder: heavy only 0.015 over mail is under the 0.020 outline margin, so the row is red.
        var narrow = Ladder(W(("heavy", "shoulder", 0.285), ("mail", "shoulder", 0.270)));
        Assert.Contains(narrow, r => !r.Holds && r.Rule.StartsWith("heavy shoulder", StringComparison.Ordinal));
    }

    /// <summary>The chest line read as an ORDER, not a bulk margin (PROPOSED, request AR4h-4; PROPOSAL 3.3): a thin heavy
    /// chest 0.005 tiles over the mail holds (a plate step over the same mail), and a heavy chest narrower than the mail is
    /// red.</summary>
    [Fact]
    public void TheChestLineIsAnOrderNotABulkMargin()
    {
        var thin = Ladder(W(("heavy", "chest", 0.267), ("mail", "chest", 0.262)));
        var row = Assert.Single(thin);
        Assert.True(row.Holds, row.Rule);
        var under = Ladder(W(("heavy", "chest", 0.258), ("mail", "chest", 0.262)));
        Assert.Contains(under, r => !r.Holds && r.Rule.StartsWith("heavy chest", StringComparison.Ordinal));
    }

    /// <summary>Spec T50's fixture: revision 4's first knee cops, light 0.030 over medium 0.024 in the LEGS window, is red;
    /// the order turned round holds.</summary>
    [Fact]
    public void TheFirstKneeCopsAreRed()
    {
        var cops = Ladder(W(("light", "LEGS", 0.030), ("medium", "LEGS", 0.024), ("heavy", "LEGS", 0.040)));
        Assert.Contains(cops, r => !r.Holds && r.Rule == "LEGS medium >= light");
        var fine = Ladder(W(("light", "LEGS", 0.024), ("medium", "LEGS", 0.030), ("heavy", "LEGS", 0.040)));
        Assert.Equal(2, fine.Count);
        Assert.All(fine, r => Assert.True(r.Holds, r.Rule));
    }

    /// <summary>A step with heavy and robes alone has no ladder row (robes is read by its hem, never its width), so the
    /// toy's print can never be read as a ladder that held.</summary>
    [Fact]
    public void HeavyAndRobesAloneHaveNoRow()
        => Assert.Empty(Ladder(W(("heavy", "chest", 0.3), ("robes", "chest", 0.2), ("heavy", "HEAD", 0.2), ("robes", "HEAD", 0.25))));
}
