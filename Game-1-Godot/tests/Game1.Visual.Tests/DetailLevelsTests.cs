using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// ROW W9 (second-pass plan, review4/PLAN.md section 4: "Details as film and tint, and the INK records by level"; requests
/// FW6-2, ARfix2-1, AR3-4, F4b-5): the detail ladder's levels as the method approved them (PROPOSAL rev 2 section 3.9,
/// step 6: "Relief is at most 0.001, and only at the closest level"; "every detail module keeps its presence and its count;
/// only its form changes by distance").
///
/// THE CENSUS. The toy heavy figure head to toe (AR1a's fixture outfits on the shipped gear-layers.json and the shipped
/// detail library), built through the ONE layered chain (LayeredMeshing.BuildAsset, then each exposed edge's kit), at T1-T4
/// on Planoman. Per module it counts the instances PRESENT (a level mask, or a record WRITTEN by the instance's run that a
/// chart level draws: what some level shows), the DETAIL parts each level meshes, the INK records each chart level draws,
/// and the standing height of every relief part. W9's text gates read these lines and assert them against the census of
/// the PRE-W9 tree (<see cref="Before"/>); the thresholds were fixed in checkpoints/people/S2.W9/PROGRESS.md before
/// anything was measured.
/// </summary>
public class DetailLevelsTests
{
    private readonly ITestOutputHelper _out;

    public DetailLevelsTests(ITestOutputHelper output) => _out = output;

    private static readonly string[] Slots = ["chestplate", "helmet", "gauntlets", "leggings", "boots"];

    /// <summary>One asset's detail output: its own calls' and its exposed edges' kits', each kit with its edge.</summary>
    internal sealed record AssetDetails(LayeredMeshing.Asset Asset, IReadOnlyList<DetailBuilder.DetailOut> Outs);

    /// <summary>The toy heavy figure at <paramref name="tier"/>: every layered asset built through the chain, with the kits of
    /// the edges the look leaves exposed (StrataPlacer.ExposedEdges, as LayeredMeshing.MeshesOf reads them).</summary>
    internal static IReadOnlyList<AssetDetails> HeavyFigure(int tier)
    {
        var catalog = LayeredBench.Toy;
        var look = LayeredBench.HeavyLook(tier);
        var details = LayeredBench.Details.Value;
        var list = new List<AssetDetails>();
        foreach (var inst in look.Layers)
        {
            if (look.Hidden.Contains(inst.PieceId)) continue;
            var place = LayeredBench.Placement(look, inst, catalog.Config);
            var a = LayeredMeshing.BuildAsset(inst, place, LayeredBench.Body, PeopleShipped.Kit.Value, catalog, details);
            var exposed = StrataPlacer.ExposedEdges(inst, look, AssetField.Traces(a.Field));
            var outs = new List<DetailBuilder.DetailOut> { a.Own };
            outs.AddRange(LayeredMeshing.EdgeKits(a, exposed, details).Select(k => k.Kit));
            list.Add(new AssetDetails(a, outs));
        }
        return list;
    }

    /// <summary>
    /// An upper bound on how far one DETAIL part stands over its seat (plan units): the seat field's signed distance at the
    /// part's key points plus the part's own extent off its axis. A loft (LoftAlong writes its first radius along the seat
    /// normal and its second across) is read at every control point, up and at both flanks; a blob, slab or facet at its
    /// centre plus its largest half extent. Conservative (it over-reads a tilted slab), so a part it passes stands no
    /// higher than it says.
    /// </summary>
    internal static double PartReach(JsonObject part, DetailBuilder.ISeatSurface seat)
    {
        static Vector3 V(JsonNode? n) => n is JsonArray a ? new Vector3((float)a[0]!.GetValue<double>(), (float)a[1]!.GetValue<double>(), (float)a[2]!.GetValue<double>()) : Vector3.Zero;
        var kind = part["kind"]?.GetValue<string>() ?? "";
        double best = double.NegativeInfinity;
        if (kind == "loft" && part["ctrl"] is JsonArray ctrl && part["prof"] is JsonArray prof)
        {
            var a = prof.OfType<JsonArray>().Max(k => k[1]!.GetValue<double>());
            var b = prof.OfType<JsonArray>().Max(k => k[2]!.GetValue<double>());
            var pts = ctrl.Select(V).ToList();
            for (var i = 0; i < pts.Count; i++)
            {
                var p = pts[i];
                var n = seat.Normal(p);
                var along = pts.Count > 1 ? (pts[Math.Min(i + 1, pts.Count - 1)] - pts[Math.Max(i - 1, 0)]) : Vector3.Zero;
                var side = along.LengthSquared() > 1e-12f ? along.Cross(n).Normalized() : Vector3.Zero;
                best = Math.Max(best, seat.Distance(p) + a);
                if (side != Vector3.Zero)
                {
                    best = Math.Max(best, seat.Distance(p + side * (float)b));
                    best = Math.Max(best, seat.Distance(p - side * (float)b));
                }
            }
            return best;
        }
        var c = V(part["center"]);
        double ext = 0;
        if (part["radii"] is JsonArray r) ext = r.Max(x => x!.GetValue<double>());
        else if (part["half"] is JsonArray h) ext = Math.Sqrt(h.Sum(x => x!.GetValue<double>() * x!.GetValue<double>()));
        else if (part["radius"] is JsonValue rv) ext = rv.GetValue<double>() + (part["halfDepth"]?.GetValue<double>() ?? 0);
        return seat.Distance(c) + ext;
    }

    /// <summary>The census lines of one tier (printed, and returned for the gates).</summary>
    internal sealed record Census(int Tier, SortedDictionary<string, int> Present, SortedDictionary<string, int> Lod0Records,
                                  SortedDictionary<string, int> HRecords, int Lod0Parts, int HParts, int Lod0ReliefParts,
                                  double MaxHReliefReach, string MaxHReliefWho, int NoSize, int Joined, int Wanted, int Pieces,
                                  IReadOnlyList<string> Notices)
    {
        /// <summary>Each asset's OWN LOD0 records (its edge kits left out), wanted and joined: T101's measure, FW6's "84".</summary>
        public int OwnWanted { get; init; }
        public int OwnJoined { get; init; }
        /// <summary>Per module, the instances whose far form is TINT at LOD1 with records written for the bake.</summary>
        public SortedDictionary<string, int> Tinted { get; init; } = new(StringComparer.Ordinal);
        /// <summary>Per module, the instances eye4 shows (it draws LOD-H, PeopleLab.LayerLevelOf): a DETAIL part in the
        /// LOD-H mask, or a record its run wrote that LOD-H draws.</summary>
        public SortedDictionary<string, int> Eye4 { get; init; } = new(StringComparer.Ordinal);
        /// <summary>Per module, the instances eye8 shows (it draws LOD0): a DETAIL part in the LOD0 mask, or a record its
        /// run wrote that LOD0 draws.</summary>
        public SortedDictionary<string, int> Eye8 { get; init; } = new(StringComparer.Ordinal);
        /// <summary>Per module, the instances eye4 shows as GEOMETRY (a LOD-H DETAIL part: lit relief, which draws today).</summary>
        public SortedDictionary<string, int> Eye4Solid { get; init; } = new(StringComparer.Ordinal);
    }

    /// <summary>
    /// The census of the PRE-W9 tree (the real tree's DetailBuilder.cs, DetailBuilder.Armor.cs, GearGrammar.cs,
    /// GearDetailsConfig.cs and both detail files, every one checked against the clone's base hash), counted the SAME way
    /// (presence by written record), by a temporary census test of the pre-W9 API: log
    /// w19/W9fix/logs/t.mc2.log (S2.W9-fix mutation mc, 2026-11-27, on the real tree after merges 073 and 074, every W9
    /// file restored cmp equal). Per tier: presence per module (the ridge also per variant), LOD0 DETAIL parts, "has no
    /// size" notices, own LOD0 records joined. It was first measured on the tree before merge 073 (t.mb.log, 2026-11-21:
    /// T3 rivet 1015 and 1847 parts, T4 flute 411, rivet 1442 and 3724 parts); W4's present-only strata stack moved those
    /// placements in the pre-W9 state as well, so the baseline is the base this patch lands on, and the rules are unchanged.
    /// </summary>
    internal static readonly IReadOnlyDictionary<int, (IReadOnlyDictionary<string, int> Present, int Lod0Parts, int NoSize, int OwnJoined)> Before =
        new Dictionary<int, (IReadOnlyDictionary<string, int>, int, int, int)>
        {
            [1] = (new Dictionary<string, int> { ["a.quilt"] = 3, ["rivet"] = 4 }, 16, 0, 1),
            // S2.LANE-A-fix (request S2.LANE-A-fix-1, W10): roll 84->80 and stitch 8->6. gear-details.armor.json's
            // a.edge.mail trimKit places "roll" (from:2) along the "mail" idiom's own hem/lower edge perimeter
            // (idioms.mail.edges), so its instance count tracks that hem's arc length. W10 bounded mail.hauberk's
            // cover (gear-layers.json) from the full "torso" word to part:torso:0.12-1.00 because the unbounded hem
            // sank into the thighs below the hip (StrataOnionTests.TheMailUnderTheChestsGapsStandsOnTheBodyNeverInsideIt:
            // 781/1170 skin penetrations at LOD0); the shorter, correctly-fitted hem legitimately fits fewer roll/stitch
            // trim instances than the old oversized one did. Only T2 moves: roll/stitch start at from:2 (T1 has none),
            // and T3/T4's own totals (95, 102; unchanged) are dominated by additional trim calls that only apply
            // from:3/from:4, which swamp the same small hem-length difference mail.hauberk's own hem contributes at
            // every tier. Confirmed not a gap: eye4 and eye8 drop together with no instance left as a record that
            // fails to draw (no e4s < placed mismatch) -- fewer instances placed in total, not broken ones.
            [2] = (new Dictionary<string, int> { ["a.quilt"] = 3, ["a.segment"] = 3, ["ridge/medial"] = 23, ["rivet"] = 4, ["roll"] = 80, ["stitch"] = 6 }, 147, 0, 55),
            [3] = (new Dictionary<string, int> { ["a.mail"] = 15, ["a.segment"] = 3, ["edgeProfile"] = 24, ["engrave"] = 69, ["ridge/medial"] = 31, ["rivet"] = 981, ["roll"] = 95, ["stitch"] = 6 }, 1803, 8, 94),
            [4] = (new Dictionary<string, int> { ["a.mail"] = 15, ["a.segment"] = 3, ["edgeProfile"] = 40, ["engrave"] = 185, ["ridge/flute"] = 365, ["ridge/medial"] = 38, ["rivet"] = 1399, ["roll"] = 102, ["stitch"] = 6 }, 3570, 21, 84),
        };

    internal static Census Count(int tier)
    {
        var figure = HeavyFigure(tier);
        var present = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var lod0 = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var hrec = new SortedDictionary<string, int>(StringComparer.Ordinal);
        int lod0Parts = 0, hParts = 0, lod0Relief = 0, noSize = 0;
        var maxH = 0.0;
        var maxWho = "";
        var wanted = new List<InkRegion>();
        var counts = new List<int>();
        var notices = new List<string>();
        var tinted = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var eye4 = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var eye8 = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var eye4Solid = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var ad in figure)
        {
            var mine = 0;
            foreach (var o in ad.Outs)
            {
                notices.AddRange(o.Notices);
                noSize += o.Notices.Count(n => n.Contains("but has no size", StringComparison.Ordinal));
                // A RUN (one call on one anchor: host, module, variant, anchor, parent, depth) whose records a chart level
                // draws, and one whose records the tint levels bake. A rivet row writes one pearl band for the whole run
                // (EmitRivet, at its first rivet), so a run's record covers every instance of the run; an instance whose
                // run wrote nothing is NOT present by paint, whatever its ladder says (rv-S2.W9 finding 4).
                static (string, string, string, string, int, int) Run(DetailBuilder.ModuleInstance i) => (i.HostId, i.Module, i.Variant, i.Anchor, i.Parent, i.ChildDepth);
                var drawnRuns = o.Instances.GroupBy(Run).Where(g => g.Any(i => DetailBuilder.InkOf(i, GearGrammar.DetailLevel.Lod0).Count > 0
                                                                              || DetailBuilder.InkOf(i, GearGrammar.DetailLevel.LodH).Count > 0))
                                 .Select(g => g.Key).ToHashSet();
                var bakedRuns = o.Instances.GroupBy(Run).Where(g => g.Any(i => i.Tint.Count > 0)).Select(g => g.Key).ToHashSet();
                // The same run rule per level, for the eye4 (LOD-H) and eye8 (LOD0) presence of QUESTIONS 10 (b)'s stop-gap.
                var drawnH = o.Instances.GroupBy(Run).Where(g => g.Any(i => DetailBuilder.InkOf(i, GearGrammar.DetailLevel.LodH).Count > 0)).Select(g => g.Key).ToHashSet();
                var drawn0 = o.Instances.GroupBy(Run).Where(g => g.Any(i => DetailBuilder.InkOf(i, GearGrammar.DetailLevel.Lod0).Count > 0)).Select(g => g.Key).ToHashSet();
                foreach (var i in o.Instances)
                {
                    // Present: geometry at some level, or painted at a chart level by a record its run wrote.
                    if (i.Lods.Length > 0 || ((i.InkLods ?? "hv0").Length > 0 && drawnRuns.Contains(Run(i))))
                    {
                        present[i.Module] = present.GetValueOrDefault(i.Module) + 1;
                        if (i.Module == "ridge") present["ridge/" + i.Variant] = present.GetValueOrDefault("ridge/" + i.Variant) + 1;
                    }
                    if (i.TintLods.Contains('1') && bakedRuns.Contains(Run(i))) tinted[i.Module] = tinted.GetValueOrDefault(i.Module) + 1;
                    var solidH = i.Parts.Any(p => (p["lods"]?.GetValue<string>() ?? "").Contains('h'));
                    var solid0 = i.Parts.Any(p => (p["lods"]?.GetValue<string>() ?? "").Contains('0'));
                    var inks = i.InkLods ?? "hv0";
                    if (solidH) eye4Solid[i.Module] = eye4Solid.GetValueOrDefault(i.Module) + 1;
                    if (solidH || (inks.Contains('h') && drawnH.Contains(Run(i)))) eye4[i.Module] = eye4.GetValueOrDefault(i.Module) + 1;
                    if (solid0 || (inks.Contains('0') && drawn0.Contains(Run(i)))) eye8[i.Module] = eye8.GetValueOrDefault(i.Module) + 1;
                    var at0 = DetailBuilder.InkOf(i, GearGrammar.DetailLevel.Lod0);
                    var atH = DetailBuilder.InkOf(i, GearGrammar.DetailLevel.LodH);
                    if (at0.Count > 0) lod0[i.Module] = lod0.GetValueOrDefault(i.Module) + at0.Count;
                    if (atH.Count > 0) hrec[i.Module] = hrec.GetValueOrDefault(i.Module) + atH.Count;
                    wanted.AddRange(at0);
                    mine += at0.Count;
                    var reliefAt0 = i.Ladder[2].Contains("relief");
                    var reliefAtH = i.Ladder[1].Contains("relief");
                    foreach (var part in i.Parts)
                    {
                        var mask = part["lods"]?.GetValue<string>() ?? "";
                        if (mask.Contains('0')) { lod0Parts++; if (reliefAt0) lod0Relief++; }
                        if (mask.Contains('h'))
                        {
                            hParts++;
                            if (reliefAtH && !i.Ladder[1].Contains("sil"))
                            {
                                var reach = PartReach(part, ad.Asset.Seat);
                                if (reach > maxH) { maxH = reach; maxWho = $"{i.Module}/{i.Variant}@{i.Anchor} on {i.HostId}"; }
                            }
                        }
                    }
                }
            }
            counts.Add(mine);
        }
        var (table, _, _) = InkRegions.Build(wanted, counts, InkRegions.MaxRecords, out _);
        // T101's own measure (FW6, request FW6-1): each asset's OWN records at LOD0 (its edge kits left out), each asset its
        // own piece, joined - FW6's "84" of the heavy T4.
        var own = figure.Select(f => f.Outs[0].InkAt(GearGrammar.DetailLevel.Lod0)).ToList();
        var (ownTable, _, _) = InkRegions.Build(own.SelectMany(o => o).ToList(), own.Select(o => o.Count).ToList(), InkRegions.MaxRecords, out _);
        notices.Add($"own-only LOD0 records: wanted {own.Sum(o => o.Count)} joined {ownTable.Count}");
        return new Census(tier, present, lod0, hrec, lod0Parts, hParts, lod0Relief, maxH, maxWho, noSize, table.Count, wanted.Count,
                          figure.Count, notices.Distinct().ToList())
        {
            OwnWanted = own.Sum(o => o.Count), OwnJoined = ownTable.Count, Tinted = tinted, Eye4 = eye4, Eye8 = eye8, Eye4Solid = eye4Solid,
        };
    }

    /// <summary>The census of a tier, counted once per test run: it is deterministic (no RNG, no clock), and the census and
    /// the stop-gap's presence gate read the same figure, so the second reader never re-meshes the heavy figure.</summary>
    private static readonly ConcurrentDictionary<int, Lazy<Census>> Counted = new();

    internal static Census CountOnce(int tier) => Counted.GetOrAdd(tier, t => new Lazy<Census>(() => Count(t))).Value;

    private void Print(Census c)
    {
        static string Map(SortedDictionary<string, int> m) => string.Join(" ", m.Select(kv => $"{kv.Key}={kv.Value}"));
        _out.WriteLine($"[w9census] T{c.Tier} assets={c.Pieces} present: {Map(c.Present)}");
        _out.WriteLine($"[w9census] T{c.Tier} lod0Records: {Map(c.Lod0Records)} | lodHRecords: {Map(c.HRecords)} | lod1 tinted: {Map(c.Tinted)}");
        _out.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"[w9census] T{c.Tier} parts lod0={c.Lod0Parts} lodH={c.HParts} lod0Relief={c.Lod0ReliefParts} maxLodHReliefReach={c.MaxHReliefReach:0.00000} ({c.MaxHReliefWho}) noSize={c.NoSize} lod0Wanted={c.Wanted} lod0Joined={c.Joined}"));
        foreach (var n in c.Notices) _out.WriteLine($"[w9notice] T{c.Tier} {n}");
    }

    /// <summary>
    /// The census at every tier, printed and ASSERTED against the pre-W9 tree's (<see cref="Before"/>; rv-S2.W9 finding 4).
    /// G1: every module keeps its presence and count, at least as many instances present as before, at every tier. The one
    /// decided exception is the medial ridge, whose staves are now ONE keel (PGS D206, request ARfix2-1): it keeps its
    /// presence (at least one wherever it was) and never grows; the flutes keep their count. G6: no worn call "has no size"
    /// (request AR3-4). G8: the heavy T4 meshes fewer LOD0 DETAIL parts than before (3570 on the base after merge 074, 3724
    /// before merge 073), and its own LOD0 records join to fewer than before (84, FW6-1's figure), both printed.
    /// </summary>
    [Fact]
    [Trait(ArmorTestGates.Trait, ArmorTestGates.Gate)]
    public void TheCensusOfTheToyHeavyFigure()
    {
        var lost = new List<string>();
        for (var t = 1; t <= 4; t++)
        {
            var c = CountOnce(t);
            Print(c);
            var (before, parts, noSize, joined) = Before[t];
            foreach (var (m, n) in before)
            {
                var now = c.Present.GetValueOrDefault(m);
                if (m == "ridge/medial")
                {
                    if (now < 1 || now > n) lost.Add($"T{t} {m}: {now} (before {n}; one keel wherever there were staves, D206)");
                }
                else if (now < n) lost.Add($"T{t} {m}: {now} present, before {n}");
            }
            _out.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"[w9gate] T{t} G1 presence {(lost.Any(l => l.StartsWith($"T{t} ", StringComparison.Ordinal)) ? "LOST" : "kept")}; G6 noSize {c.NoSize} (before {noSize}); G8 lod0Parts {c.Lod0Parts} (before {parts}), own LOD0 records joined {c.OwnJoined} (before {joined})"));
            Assert.Equal(0, c.NoSize);
            if (t == 4)
            {
                Assert.True(c.Lod0Parts < parts, $"T4 LOD0 DETAIL parts {c.Lod0Parts}, before {parts}: G8 wants fewer");
                Assert.True(c.OwnJoined < joined, $"T4 own LOD0 records joined {c.OwnJoined}, before {joined}: G8 wants fewer");
            }
        }
        Assert.True(lost.Count == 0, "a module lost presence (G1):\n" + string.Join("\n", lost));
    }

    /// <summary>
    /// The modules of the owner's DATED STOP-GAP (2026-11-28, QUESTIONS 10 (b); review2 N-S2-24 (3)): relief at LOD-H, capped
    /// at the mesher floor, until W11 makes film draw (request W9-5). Typed here, as every expected value is (spec 11).
    /// </summary>
    private static readonly string[] StopGap = ["rivet", "roll", "strap"];

    /// <summary>
    /// QUESTIONS 10 (b)'s presence gate (fixed before measuring, S2.W9-fix PROGRESS.md attempt 5): "print the eye4 and eye8
    /// presence of those details (they must not vanish)". Per tier, for rivet, roll and strap: the instances eye4 shows
    /// (LOD-H) and eye8 shows (LOD0), and how many of eye4's are lit GEOMETRY. Each is at least the pre-W9 presence
    /// (<see cref="Before"/>) wherever the module was present before, and every placed instance shows at eye4 as geometry
    /// (the stop-gap's point: the film rung draws nothing visible yet, so eye4's presence must not rest on a record).
    /// eye8 counts the LOD0 film records the run writes; those draw on screen once W11's film term lands (N-S2-24 (5)).
    /// </summary>
    [Fact]
    [Trait(ArmorTestGates.Trait, ArmorTestGates.Gate)]
    public void TheStopGapDetailsKeepTheirPresenceAtEye4AndEye8()
    {
        var lost = new List<string>();
        for (var t = 1; t <= 4; t++)
        {
            var c = CountOnce(t);
            var (before, _, _, _) = Before[t];
            foreach (var m in StopGap)
            {
                var placed = c.Present.GetValueOrDefault(m);
                var e4 = c.Eye4.GetValueOrDefault(m);
                var e4s = c.Eye4Solid.GetValueOrDefault(m);
                var e8 = c.Eye8.GetValueOrDefault(m);
                var b = before.GetValueOrDefault(m);
                _out.WriteLine($"[w9stopgap] T{t} {m}: placed {placed}; eye4 {e4} ({e4s} as LOD-H relief); eye8 {e8} (LOD0 film records); before {b}");
                if (e4 < b) lost.Add($"T{t} {m}: eye4 {e4}, before {b}");
                if (e8 < b) lost.Add($"T{t} {m}: eye8 {e8}, before {b}");
                if (e4s < placed) lost.Add($"T{t} {m}: {placed - e4s} of {placed} placed instances have no LOD-H relief");
            }
        }
        Assert.True(lost.Count == 0, "a stop-gap detail vanished (QUESTIONS 10 (b)):\n" + string.Join("\n", lost));
    }

    /// <summary>
    /// The stop-gap stays a stop-gap (QUESTIONS 10 (b)): the size-block key <c>reliefMax</c> (DetailBuilder.ReliefMaxKey)
    /// is written in exactly the three rows' worn blocks of gear-details.json and nowhere else in the three detail files
    /// (no call, kit, idiom or held block), at the mesher's DETAIL floor (BodyGeometry.HalfMinDefault), and those rows,
    /// with the carried ridge, are the only shared rows that stand relief at LOD-H, while their LOD0 stays film. W11 deletes
    /// the key, and this test with it.
    /// </summary>
    [Fact]
    public void TheStopGapReliefSitsAtTheMesherFloorOnExactlyThreeRows()
    {
        var lib = LayeredBench.Details.Value;
        var key = DetailBuilder.ReliefMaxKey;
        var keyed = lib.Modules.Values.Where(m => m.Worn?.ContainsKey(key) == true || m.Held?.ContainsKey(key) == true)
                       .Select(m => m.Id).OrderBy(x => x, StringComparer.Ordinal).ToList();
        Assert.Equal(StopGap.OrderBy(x => x, StringComparer.Ordinal), keyed);
        foreach (var m in StopGap)
        {
            var row = lib.Modules[m];
            Assert.False(row.Held?.ContainsKey(key) == true, $"{m}: a held block carries {key}");
            Assert.Equal((double)BodyGeometry.HalfMinDefault, row.Worn![key]!.GetValue<double>(), 6);
            Assert.Contains("relief", row.Depth.LodH);
            Assert.Equal([DetailBuilder.FilmWord], row.Depth.Lod0);
        }
        foreach (var (file, want) in new[] { ("gear-details.json", 3), ("gear-details.armor.json", 0), ("gear-details.weapons.json", 0) })
        {
            var text = File.ReadAllText(Path.Combine(Env.Root, "Definitions.JSON", file));
            var quoted = "\"" + key + "\"";
            var n = (text.Length - text.Replace(quoted, "", StringComparison.Ordinal).Length) / quoted.Length;
            _out.WriteLine($"[w9stopgap] {file}: {n} '{key}' keys");
            Assert.Equal(want, n);
        }
        // No fourth shared row joins the stop-gap by its ladder: the shared rows standing relief at LOD-H are the three and
        // the carried ridge (request W9-1 item 4).
        var reliefH = lib.Modules.Values.Where(m => m.Owner == GearGrammar.ModuleOwner.Shared && m.Depth.LodH.Contains("relief"))
                         .Select(m => m.Id).OrderBy(x => x, StringComparer.Ordinal).ToList();
        _out.WriteLine($"[w9stopgap] shared modules with relief at LOD-H: {string.Join(" ", reliefH)}");
        Assert.Equal(new[] { "ridge", "rivet", "roll", "strap" }, reliefH);
    }

    /// <summary>The SIL modules (the outline's: crest, edge profile, fringe), which the relief law does not read.</summary>
    private static readonly string[] SilModules = ["crest", "edgeProfile", "a.fringe"];

    /// <summary>
    /// The relief each module's DETAIL parts STAND on the built meshes of the toy heavy figure at <paramref name="tier"/>:
    /// every dressed piece meshed at LOD0 and at LOD-H (LevelVariant, the level the lab and the game mesh), and for every
    /// DETAIL vertex of a relief part its height over the host's seat surface (the field every relief is seated on, plan
    /// units). By module, the largest height and the vertex count, per level. MESH-MEASURED, so a part that stands where
    /// its emitter did not mean it to (a flat flank over a curved host) is read as it is drawn.
    /// </summary>
    internal static SortedDictionary<string, (double H, int Verts, double Zero, int ZeroVerts)> ReliefOnMeshes(int tier)
    {
        var catalog = LayeredBench.Toy;
        var look = LayeredBench.HeavyLook(tier);
        var details = LayeredBench.Details.Value;
        var cfg = PeopleShipped.Config.Value;
        var levelH = LevelVariant.For(GearGrammar.DetailLevel.LodH, details.Levels);
        var by = new SortedDictionary<string, (double H, int Verts, double Zero, int ZeroVerts)>(StringComparer.Ordinal);
        foreach (var inst in look.Layers)
        {
            if (look.Hidden.Contains(inst.PieceId)) continue;
            var place = LayeredBench.Placement(look, inst, catalog.Config);
            var a = LayeredMeshing.BuildAsset(inst, place, LayeredBench.Body, PeopleShipped.Kit.Value, catalog, details);
            var moduleOf = new Dictionary<string, string>(StringComparer.Ordinal);
            // Its own details and the kits of the edges the look leaves exposed (their pieces are the edge-module pieces).
            var exposed = StrataPlacer.ExposedEdges(inst, look, AssetField.Traces(a.Field));
            var kitInstances = LayeredMeshing.EdgeKits(a, exposed, details).SelectMany(k => k.Kit.Instances);
            foreach (var i in a.Own.Instances.Concat(kitInstances))
                if (!SilModules.Contains(i.Module) && i.Role != PieceBuilder.MissSwatch)
                    foreach (var part in i.Parts)
                        if (part["id"]?.GetValue<string>() is { } id) moduleOf[id] = i.Module;
            if (moduleOf.Count == 0) continue;
            var look1 = new LookPiece(inst.PieceId, inst.Material, inst.Ord, "TORSO", inst.Surface, inst.EquipSlot, place.Format())
            {
                Tier = inst.Tier, Stratum = inst.Stratum, Ply = inst.Ply,
            };
            foreach (var kp in a.Dressed.Pieces.Concat(LayeredMeshing.EdgePieces(a, exposed, details).Select(e => e.Piece)))
                foreach (var level in new[] { levelH, null })
                {
                    var built = LayeredMeshing.BuildPiece(PeopleShipped.Builder.Value, LayeredBench.Body, kp, look1, false,
                                                          (float)details.Levels.SharpDeg, level);
                    var r = built.Recipe;
                    var arrays = BodyMesher.Build(r, cfg, 0, new ParallelOptions { MaxDegreeOfParallelism = 4 }, out var report);
                    for (var v = report.MassVertexCount; v < arrays.Positions.Length; v++)
                    {
                        var pid = r.Parts[report.VertexPart[v]].Id;
                        if (!moduleOf.TryGetValue(pid, out var module)) continue;
                        var h = a.Seat.Distance(arrays.Positions[v] / r.Unit);
                        var cur = by.GetValueOrDefault(module);
                        if (Worst is { } w && h > (w.TryGetValue(module, out var prev) ? prev.H : 0))
                            w[module] = (h, $"{pid} level {(level is null ? "0" : "h")} at {arrays.Positions[v] / r.Unit} part {r.Parts[report.VertexPart[v]].Kind}");
                        by[module] = level is null ? cur with { Zero = Math.Max(cur.Zero, h), ZeroVerts = cur.ZeroVerts + 1 }
                                                   : cur with { H = Math.Max(cur.H, h), Verts = cur.Verts + 1 };
                    }
                }
        }
        return by;
    }

    /// <summary>
    /// W9 text gate G2 (fixed before measuring, PROGRESS.md): the relief law. On the built meshes, every relief module but
    /// the ridge stands at most 0.001 (plus 0.0005 of mesh tolerance) at LOD-H and draws no DETAIL vertex at LOD0. The
    /// ridge is printed and carried (its LOD0 film needs the fluted face as one pattern record, request W9-1 item 4). The
    /// first measurement (logs relief.mesh.1.log) found the mesher's DETAIL half-extent floor (BodyGeometry.HalfMinDefault,
    /// 0.002) standing every capped relief part at 0.002-0.006: a relief of at most 0.001 cannot be built as a DETAIL part
    /// today (request W9-1 item 6), so the shipped rows paint those modules at LOD-H too and stand no relief at all - except
    /// the owner's DATED STOP-GAP (2026-11-28, QUESTIONS 10 (b)): rivet, roll and strap stand relief at LOD-H, capped at that
    /// floor, until film draws. For exactly those three the 0.001 law is SUSPENDED at LOD-H (their stand is printed as a
    /// STOP-GAP line, never asserted); their LOD0 is asserted as every other module's.
    /// </summary>
    [Theory]
    [Trait(ArmorTestGates.Trait, ArmorTestGates.Gate)]
    [InlineData(2)]
    [InlineData(4)]
    public void ReliefStandsAtMostAMillTileAndOnlyAtTheClosestLevel(int tier)
    {
        Worst = new Dictionary<string, (double H, string Who)>(StringComparer.Ordinal);
        var by = ReliefOnMeshes(tier);
        foreach (var (m, w) in Worst) _out.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[w9worst] T{tier} {m}: {w.H:0.00000} {w.Who}"));
        Worst = null;
        foreach (var (m, x) in by)
            _out.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"[w9relief] T{tier} {m}: lodH max {x.H:0.00000} over {x.Verts} detail vertices; lod0 max {x.Zero:0.00000} over {x.ZeroVerts}"));
        var over = new List<string>();
        foreach (var (m, x) in by)
        {
            if (x.ZeroVerts > 0) over.Add(string.Create(CultureInfo.InvariantCulture, $"{m}: {x.ZeroVerts} relief vertices at LOD0 (max {x.Zero:0.00000})"));
            if (x.H > ReliefLaw + MeshSlack && !StopGap.Contains(m)) over.Add(string.Create(CultureInfo.InvariantCulture, $"{m}: stands {x.H:0.00000} at LOD-H (the law: at most {ReliefLaw})"));
            if (StopGap.Contains(m))
                _out.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"[w9relief] STOP-GAP T{tier} {m}: stands {x.H:0.00000} at LOD-H over {x.Verts} detail vertices (the 0.001 law suspended here, QUESTIONS 10 (b), until W11's film term)"));
        }
        // CARRIED (rv-S2.W9 finding 2): the ridge breaks the law at both levels, and that is printed on every run, not left
        // out of the assertion. Its LOD0 form is one field record per fluted face, which needs F4b-4's shader split first
        // (request W9-1 item 4); it goes to the owner at checkpoint C (review2 N-S2-9 (5)). Any OTHER module over the law is red.
        foreach (var o in over.Where(o => o.StartsWith(CarriedRelief + ":", StringComparison.Ordinal)))
            _out.WriteLine($"[w9relief] CARRIED T{tier} {o} (request W9-1 item 4; owner at checkpoint C, N-S2-9 (5))");
        var red = over.Where(o => !o.StartsWith(CarriedRelief + ":", StringComparison.Ordinal)).ToList();
        Assert.True(red.Count == 0, $"T{tier} relief law broken:\n" + string.Join("\n", red));
    }

    /// <summary>The one module carried over the relief law (request W9-1 item 4).</summary>
    private const string CarriedRelief = "ridge";

    /// <summary>Diagnostics: the worst relief vertex per module of the last <see cref="ReliefOnMeshes"/> (its part id,
    /// level, position and part kind), when a caller asks for it.</summary>
    [ThreadStatic] internal static Dictionary<string, (double H, string Who)>? Worst;

    private const double ReliefLaw = 0.001;
    private const double MeshSlack = 0.0005;

    // ---- the fast facts (no figure meshed) --------------------------------------------------------------------------

    private static IReadOnlyList<IReadOnlyList<string>> Ladder(params string[][] cells) => cells;

    /// <summary>
    /// Records by level (request FW6-2 item 1): a ladder's records are written only where a level with a chart paints, and
    /// drawn only there. The ridge's shipped ladder before W9 (relief, relief, relief, ink at LOD1, none) wrote a record
    /// that LOD0 and LOD-H then drew over the relief; now it writes none, and says the chartless rung.
    /// </summary>
    [Fact]
    public void ARecordIsWrittenOnlyWhereAChartLevelPaints()
    {
        var relief = Ladder(["relief"], ["relief"], ["relief"], ["ink"], ["none"]);
        Assert.False(DetailBuilder.HasInk(relief, GearGrammar.SizeBlock.Worn));
        Assert.Equal("", DetailBuilder.InkLodsOf(relief, GearGrammar.SizeBlock.Worn));
        Assert.Equal(["lod1"], DetailBuilder.ChartlessPaint(relief));

        var film = Ladder(["relief"], ["relief", DetailBuilder.FilmWord], [DetailBuilder.FilmWord], [DetailBuilder.TintWord], ["none"]);
        Assert.True(DetailBuilder.HasInk(film, GearGrammar.SizeBlock.Worn));
        Assert.Equal("hv0", DetailBuilder.InkLodsOf(film, GearGrammar.SizeBlock.Worn));
        Assert.Equal("1", DetailBuilder.TintLodsOf(film));
        Assert.Empty(DetailBuilder.ChartlessPaint(film));
        // A held host reads its own v column, never lodH.
        Assert.Equal("0", DetailBuilder.InkLodsOf(film, GearGrammar.SizeBlock.Held));

        // A tint alone still writes the records the bake reads, and draws them at no chart level.
        var tintOnly = Ladder(["none"], ["relief"], ["relief"], [DetailBuilder.TintWord], [DetailBuilder.TintWord]);
        Assert.True(DetailBuilder.HasInk(tintOnly, GearGrammar.SizeBlock.Worn));
        Assert.Equal("", DetailBuilder.InkLodsOf(tintOnly, GearGrammar.SizeBlock.Worn));
        Assert.Equal("12", DetailBuilder.TintLodsOf(tintOnly));
    }

    /// <summary>
    /// The plan's lint "a detail rung that says ink at a level without a chart is a load error", read over the shipped
    /// library (DetailBuilder.ChartlessPaintRows; the reader's load error is request W9-1's). Every file keeps the rule,
    /// the held file's w.wrap and w.lamination included since request W9-3 (review2 N-S2-16 (5)): any row that paints
    /// where nothing draws is printed and red here.
    /// </summary>
    [Fact]
    public void NoSharedOrArmorRowPaintsWhereNoChartIs()
    {
        var found = DetailBuilder.ChartlessPaintRows(LayeredBench.Details.Value);
        foreach (var f in found) _out.WriteLine($"[w9lint] paints at a chartless level: {f}");
        _out.WriteLine($"[w9lint] shipped rows that paint at a chartless level: {found.Count}");
        // The reader refuses such a row in every file (GearDetailsConfigTests' ladder fixtures); the held file's w.wrap and
        // w.lamination, the last two, write tint at lod1 since request W9-3 (review2 N-S2-16 (5)), so none remains.
        Assert.Empty(found);
        // The rule itself, on a ladder that breaks it and one that keeps it.
        Assert.Equal(["lod1", "lod2"], DetailBuilder.ChartlessPaint(Ladder(["relief"], ["ink"], ["ink"], ["ink"], ["ink"])));
        Assert.Empty(DetailBuilder.ChartlessPaint(Ladder(["relief"], ["ink"], ["ink"], [DetailBuilder.TintWord], ["none"])));
        // The builder's words are the grammar's (one vocabulary, GearGrammar.LadderWords).
        Assert.Equal(GearGrammar.DepthFilm, DetailBuilder.FilmWord);
        Assert.Equal(GearGrammar.DepthTint, DetailBuilder.TintWord);
        Assert.Contains(DetailBuilder.FilmWord, GearGrammar.LadderWords);
        Assert.Contains(DetailBuilder.TintWord, GearGrammar.LadderWords);
    }

    /// <summary>The emitters draw pattern words by NAME (requests F4b-5, F3-1), each held against the loaded vocabulary.</summary>
    [Fact]
    public void EveryPatternWordAnEmitterNamesIsInTheVocabulary()
    {
        _ = LayeredBench.Details.Value;
        Assert.Empty(DetailBuilder.CheckNamedWords());
        // The source holds no positional read any more (a reorder of the rows can never re-point an emitter).
        foreach (var f in new[] { "DetailBuilder.cs", "DetailBuilder.Armor.cs" })
        {
            var text = File.ReadAllText(Path.Combine(BodyTestGates.GodotRoot, "scripts", "people", f));
            Assert.DoesNotMatch(@"GearGrammar\.(Motifs|FieldPatterns)\[\d+\]", text);
        }
    }

    /// <summary>The crest's painted width (request FW6-2 item 2) is its hump's crest: half the hump for a triangle.</summary>
    [Fact]
    public void ACrestIsTheHumpAboveHalfItsPeak()
    {
        Assert.Equal(0.5, DetailBuilder.CrestShare(1), 6);
        Assert.InRange(DetailBuilder.CrestShare(2), 0.86, 0.87);   // sqrt(3)/2: a round hump
        Assert.InRange(DetailBuilder.CrestShare(10), 0.99, 1.0);  // a flat top
    }

    /// <summary>One asset of the toy heavy figure at a tier, built through the chain (its own calls only).</summary>
    private static LayeredMeshing.Asset AssetOf(int tier, string pieceId)
    {
        var catalog = LayeredBench.Toy;
        var look = LayeredBench.HeavyLook(tier);
        var inst = look.Layers.Single(l => l.PieceId == pieceId);
        return LayeredMeshing.BuildAsset(inst, LayeredBench.Placement(look, inst, catalog.Config), LayeredBench.Body,
                                         PeopleShipped.Kit.Value, catalog, LayeredBench.Details.Value);
    }

    /// <summary>
    /// The plate's ridges on the heavy T4 cuirass: the medial keel is ONE line (PGS D206, its row's n: 1), no ridge of a
    /// relief LOD0 rung has a record at LOD0 (FW6-2's done-when), and a ridge whose library row paints at LOD0 paints each
    /// flute's crest, never the whole flute (a fixture library, so the shipped one is untouched).
    /// </summary>
    [Fact]
    [Trait(ArmorTestGates.Trait, ArmorTestGates.Gate)]
    public void ThePlatesRidgesAreOneKeelAndPaintNoSlab()
    {
        var a = AssetOf(4, "chestplate.heavy.rigid.cuirass");
        var ridges = a.Own.Instances.Where(i => i.Module == "ridge").ToList();
        var medial = ridges.Count(i => i.Variant == "medial");
        _out.WriteLine($"cuirass T4: {medial} medial, {ridges.Count - medial} flute instances; LOD0 ridge records {ridges.Sum(i => DetailBuilder.InkOf(i, GearGrammar.DetailLevel.Lod0).Count)}");
        Assert.Equal(1, medial);
        Assert.All(ridges, i => Assert.Empty(DetailBuilder.InkOf(i, GearGrammar.DetailLevel.Lod0)));

        // The fixture: the ridge row painting at LOD0 (a fresh library, its ridge row's ladder replaced).
        var (cfg, _, _) = GearDetailsConfig.Load(Env.Root);
        var modules = (Dictionary<string, ModuleRow>)cfg!.Modules;
        var row = modules["ridge"];
        modules["ridge"] = row with { Depth = row.Depth with { Lod0 = ["ink"] } };
        var placed = AssetField.Placed(a.Instance, a.Field, a.Seat, a.KeepOuts, AssetField.MaterialFamilyOf(a.Instance, cfg), "", false, a.GearScale);
        var painted = DetailBuilder.Build(placed, a.Instance.Details, cfg, null);
        var flutes = painted.Instances.Where(i => i.Module == "ridge" && i.Variant == "flute").ToList();
        Assert.NotEmpty(flutes);
        var W = row.Variants["flute"]["width"]!.GetValue<double>() * a.GearScale;
        var unit = placed.Charts.First().UnitTiles;
        foreach (var f in flutes)
        {
            // Two humps, two crest lines (each cut round the chest's glyph reserve where it crosses it, ClipInk), each
            // narrower than half the old flute-wide band.
            Assert.True(f.Ink.Count >= 2, $"a flute paints {f.Ink.Count} crest records");
            Assert.All(f.Ink, r => Assert.True(Math.Min(r.U1 - r.U0, r.V1 - r.V0) < W / 2 * unit,
                                               $"a flute's painted band is {Math.Min(r.U1 - r.U0, r.V1 - r.V0):0.0000} across (the flute is {W * unit:0.0000})"));
        }
        Assert.All(painted.InkAt(GearGrammar.DetailLevel.Lod0).Where(r => r.Role == "ink.lift"), r => Assert.Equal("line", r.PatternOrMotif));
    }

    /// <summary>
    /// Request AR3-4: the plate idiom's worn crest calls (the elbow and knee wings, the toe points, the gadlings, the great
    /// helm's horns) draw at their size, a fraction of their host's own girth, the same at every tier.
    /// </summary>
    [Fact]
    [Trait(ArmorTestGates.Trait, ArmorTestGates.Gate)]
    public void TheWornCrestsDrawAtTheirHostsSize()
    {
        foreach (var (tier, piece) in new[] { (3, "gauntlets.heavy.cop.elbow.L"), (4, "gauntlets.heavy.cop.elbow.L"), (3, "helmet.heavy.rigid.greathelm"),
                                              (4, "helmet.heavy.rigid.greathelm"), (4, "gauntlets.heavy.rigid.gauntlet.R") })
        {
            var a = AssetOf(tier, piece);
            var crests = a.Own.Instances.Where(i => i.Module == "crest").ToList();
            _out.WriteLine($"T{tier} {piece}: {string.Join(", ", crests.Select(c => string.Create(CultureInfo.InvariantCulture, $"{c.Variant}@{c.Anchor} {c.Size:0.0000} parts {c.Parts.Count}")))}");
            Assert.NotEmpty(crests);
            Assert.DoesNotContain(a.Own.Notices, n => n.Contains("but has no size", StringComparison.Ordinal));
            Assert.All(crests, c => Assert.True(c.Size > 0 && c.Parts.Count > 0, $"{c.Variant}@{c.Anchor} draws nothing"));
        }
        // The same height at T3 and T4 (tier is quality, never bulk; T48 (a)'s module extent).
        foreach (var piece in new[] { "gauntlets.heavy.cop.elbow.L", "helmet.heavy.rigid.greathelm" })
        {
            var t3 = AssetOf(3, piece).Own.Instances.First(i => i.Module == "crest");
            var t4 = AssetOf(4, piece).Own.Instances.First(i => i.Module == "crest");
            Assert.Equal(t3.Size, t4.Size, 5);
        }
    }

    /// <summary>
    /// rv-S2.W9 finding 1, on the GAME path: the shipped ridge row tints at LOD1 (relief, relief, relief, tint, none), so
    /// every ridge instance writes its crest-line records for the bake; LayeredMeshing.InkOf, the union the layered path
    /// hands to LOD0 and to the detail level, must carry none of them, or the heavy T4's ink.lift slab (FW6-2) is drawn
    /// over the relief again. The records are asserted written (the case can fail) and absent from the union.
    /// </summary>
    [Fact]
    [Trait(ArmorTestGates.Trait, ArmorTestGates.Gate)]
    public void NoTintRecordReachesTheDrawnUnion()
    {
        var lib = LayeredBench.Details.Value;
        Assert.Equal([DetailBuilder.TintWord], lib.Modules["ridge"].Depth.Lod1);
        var look = LayeredBench.HeavyLook(4);
        var a = AssetOf(4, "chestplate.heavy.rigid.cuirass");
        var exposed = StrataPlacer.ExposedEdges(a.Instance, look, AssetField.Traces(a.Field));
        var (union, instances) = LayeredMeshing.InkOf(a, exposed, lib);
        var ridges = instances.Where(i => i.Module == "ridge").ToList();
        var baked = ridges.SelectMany(i => i.Tint).ToList();
        var drawn = union.Count(r => baked.Contains(r));
        _out.WriteLine($"[w9union] T4 cuirass: {ridges.Count} ridge instances, {baked.Count} tint records baked, {drawn} of them in LayeredMeshing.InkOf's union ({union.Count} records)");
        Assert.NotEmpty(baked);
        Assert.Equal(0, drawn);
        Assert.All(ridges, i => Assert.Empty(i.Ink));
        Assert.Empty(a.Own.TintAt(GearGrammar.DetailLevel.Lod0));
        Assert.Equal(baked.Count, a.Own.TintAt(GearGrammar.DetailLevel.Lod1).Count(r => baked.Contains(r)));
    }

    /// <summary>
    /// rv-S2.W9 finding 3: the four connector variants W9 added as rows (gear-details.armor.json moduleVariants: roll/a.piping,
    /// engrave/a.cordRow, rivet/a.pin, strap/a.toggle) each BUILD on a toy host from their rows alone and write their
    /// records: the cord row is a band of rope, the piping is narrower than the round roll on the same edge, the pin is a
    /// smaller painted head than the dome, and the toggle places and paints. With a variant row removed its call places
    /// nothing, which is red here.
    /// </summary>
    [Fact]
    [Trait(ArmorTestGates.Trait, ArmorTestGates.Gate)]
    public void TheConnectorVariantsBuildFromTheirRows()
    {
        var lib = LayeredBench.Details.Value;
        var a = AssetOf(4, "chestplate.heavy.rigid.cuirass");
        var placed = AssetField.Placed(a.Instance, a.Field, a.Seat, a.KeepOuts, AssetField.MaterialFamilyOf(a.Instance, lib), "", false, a.GearScale);
        // A free edge that takes modules and lies outside every keep-out: the upper (neck) edge. The armholes lie in the
        // axilla's gap keep-out, which skips and counts every instance placed on them (AssetField.KeepOuts, spec 3.7.3 item 7).
        var edge = a.Field.Anchors.First(x => x.Kind == GearGrammar.AnchorKind.Edge && x.Samples.Count > 8 && DetailBuilder.EdgeClassOf(x) == "upper");
        var host = a.Field.Anchors.FirstOrDefault(x => x.Kind == GearGrammar.AnchorKind.Point && x.Samples.Count > 0)
                   ?? a.Field.Anchors.First(x => x.Kind == GearGrammar.AnchorKind.Seam && x.Samples.Count > 1);
        string At(DetailBuilder.FieldAnchor x) => $"{GearGrammar.Word(x.Kind)}.{x.Name}";
        DetailBuilder.DetailOut One(string module, string variant, DetailBuilder.FieldAnchor at)
        {
            var o = DetailBuilder.Build(placed, [new DetailCall(module, variant, a.Instance.AssetId, At(at), 1, new JsonObject())], lib, null);
            var mine = o.Instances.Where(i => i.Module == module && i.Variant == variant).ToList();
            _out.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"[w9variant] {module}/{variant}@{At(at)}: {mine.Count} instances, size {(mine.Count > 0 ? mine[0].Size : 0):0.00000}, records {o.Ink.Count} ({string.Join(", ", o.Ink.Select(r => r.PatternOrMotif).Distinct())}){(o.Notices.Count > 0 ? "; " + string.Join(" | ", o.Notices) : "")}"));
            Assert.True(mine.Count > 0, $"{module}/{variant} placed nothing on {At(at)}");
            Assert.NotEmpty(o.Ink);
            return o;
        }
        static double Across(InkRegion r) => Math.Min(r.U1 - r.U0, r.V1 - r.V0);

        var cord = One("engrave", "a.cordRow", edge);
        Assert.All(cord.Ink, r => Assert.Equal("rope", r.PatternOrMotif));
        var round = One("roll", "round", edge);
        var piping = One("roll", "a.piping", edge);
        Assert.True(piping.Instances[0].Size < round.Instances[0].Size, "the piping is not thinner than the roll");
        Assert.True(piping.Ink.Max(Across) < round.Ink.Min(Across), $"the piping paints {piping.Ink.Max(Across):0.00000} across, the roll {round.Ink.Min(Across):0.00000}");
        var dome = One("rivet", "dome", edge);
        var pin = One("rivet", "a.pin", edge);
        Assert.True(pin.Instances[0].Size < dome.Instances[0].Size, "the pin head is not smaller than the dome");
        One("strap", "a.toggle", host);
    }

    /// <summary>A call that binds an anchor and places nothing prints a notice (the plan's lint table); without the
    /// anchor it binds nothing and stays silent (an absence, D21).</summary>
    [Fact]
    [Trait(ArmorTestGates.Trait, ArmorTestGates.Gate)]
    public void ACallThatPlacesNothingIsSaid()
    {
        var a = AssetOf(2, "chestplate.heavy.rigid.cuirass");
        var lib = LayeredBench.Details.Value;
        var empty = new DetailBuilder.FieldAnchor(GearGrammar.AnchorKind.Path, "w9empty", null, false, 0, []);
        var field = a.Field with { Anchors = a.Field.Anchors.Append(empty).ToList() };
        var placed = AssetField.Placed(a.Instance, field, a.Seat, a.KeepOuts, AssetField.MaterialFamilyOf(a.Instance, lib), "", false, a.GearScale);
        var call = new DetailCall("rivet", "dome", a.Instance.AssetId, "path.w9empty", 1, new JsonObject());
        var o = DetailBuilder.Build(placed, [call], lib, null);
        _out.WriteLine(string.Join("\n", o.Notices));
        Assert.Contains(o.Notices, n => n.Contains("placed nothing", StringComparison.Ordinal));
        var none = DetailBuilder.Build(AssetField.Placed(a.Instance, a.Field, a.Seat, a.KeepOuts, AssetField.MaterialFamilyOf(a.Instance, lib), "", false, a.GearScale),
                                       [call], lib, null);
        Assert.DoesNotContain(none.Notices, n => n.Contains("placed nothing", StringComparison.Ordinal));
    }

    // ---- the held details (request H4-4, review2 N-S2-8: "no relief solid at LOD0" on the held side too) ---------------

    /// <summary>
    /// The held half of the relief law: the held path builds a module solid only where the shared ladder's LOD0 rung says
    /// relief (H4's TheHeldDetailsFollowTheSharedDepthLadder), so W9's rows move the cartouche's roll and the pommel's
    /// setting off LOD0 with no held edit. On the shipped longsword T1-T4 (HeldFixtureKit.Sword) every LOD0 module solid
    /// but a SILHOUETTE one is counted; the crest's finials stay, by design: their rung is <c>sil</c> at every level, an
    /// outline (D136's read), not relief. And the setting keeps its presence at LOD0 as the painted stone (EmitSetting's
    /// pearl in the lift role, DetailBuilder.SettingInkRole). Thresholds fixed in PROGRESS.md before measuring: 0 non-SIL solids per tier; at
    /// least one painted stone in the T4 item's INK table.
    /// </summary>
    [Fact]
    public void TheHeldDetailsStandNoReliefAtLodZero()
    {
        var lib = HeldBuildKit.Details;
        var kinds = GearGrammar.ModuleKinds;
        var relief = new List<string>();
        var stones = 0;
        foreach (var tier in new[] { 1, 2, 3, 4 })
        {
            var spec = HeldBuildKit.Compose(HeldFixtureKit.Sword(tier));
            var m = HeldBuildKit.Build(spec.Key);
            var baseIds = spec.Parts.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
            var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
            foreach (var id in HeldFixtureKit.PartIds(m.Side0!).Distinct().Where(i => !baseIds.Contains(i)))
            {
                var seg = id.Split('.');
                var module = kinds.FirstOrDefault(k => seg.Contains(k)) ?? "?";
                var rung = lib.Modules.TryGetValue(module, out var row) ? row.Depth.Lod0 : [];
                if (rung.Contains("sil")) continue;
                counts[module] = counts.TryGetValue(module, out var c) ? c + 1 : 1;
                relief.Add($"T{tier} {id} ({module}: LOD0 rung [{string.Join(", ", rung)}])");
            }
            var painted = m.Regions.Count(r => r.PatternOrMotif == DetailBuilder.MotifPearl && r.Role == DetailBuilder.SettingInkRole);
            if (tier == 4) stones = painted;
            _out.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"[w9held] T{tier} LOD0 non-SIL module solids: {(counts.Count == 0 ? "0" : string.Join(", ", counts.Select(kv => $"{kv.Key} x{kv.Value}")))}; INK records {m.Regions.Count}, painted stones {painted} (thresholds: 0 solids; T4 stones >= 1)"));
        }
        Assert.True(relief.Count == 0, "relief solids at LOD0 on the held side:\n" + string.Join("\n", relief));
        Assert.True(stones >= 1, "the T4 pommel's setting left no painted stone at LOD0: its presence is lost");
    }
}
