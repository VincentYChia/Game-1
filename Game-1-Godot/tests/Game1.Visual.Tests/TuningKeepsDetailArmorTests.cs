using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// T82's armor half, <c>TuningKeepsDetail</c> (spec 11.4, T82; review 2 and 2b, RV4R2-53; task AR4h): tuning may move a
/// number, never take detail away. For every outfit x tier x people (on each people's standard build), the VECTOR of
/// what the detail grammar placed on every layered asset - per run (module, variant, anchor, rule, pitch, count, the
/// ladder as written), per module the depths its instances reached at LOD-H and LOD0 after the degrade ladder, and per
/// asset the instance count, the keep-out skips by reason and the degrade steps - must be at least the one before it: no
/// module kind leaves, no count falls, no pitch rises, no depth is demoted (SIL, RELIEF, CREASE, INK, FINISH, none), no
/// degrade step appears, and on a people no keep-out skip is added and no stand-in lost (a fall in the instance count).
/// <para>The before-snapshot of the shipped kit is MA's (taken into <c>w19/tuning/armor.before.json</c> through the dump
/// below) and AR6c's people half; until then this file proves the comparison on the toy outfits (AR1a's) and a fixture
/// people (the toy fit, installed as the Versyn's), green on themselves and red on each of spec T82's mutations: a rivet
/// row deleted from a trim kit, the rivet pitch raised from 0.060 to 0.070, a roll's LOD0 demoted from relief to ink, a
/// degrade step forced by a tighter share, and the fixture people's keep-out pad widened from 0.010 to 0.030.</para>
/// <para>THE DUMP: with <c>T82_DUMP=&lt;file&gt;</c> set, <see cref="DumpsTheVector"/> writes the toy vector's canonical
/// text there (one line per entry, sorted), the form MA's snapshot is taken in.</para>
/// <para>WHERE THE VECTOR COMES FROM: the detail grammar's output on the asset's published field, through the one
/// layered meshing chain's steps 1-4 (LayeredMeshing.BuildAsset) and its per-edge kits (LayeredMeshing.EdgeKits), on
/// each PEOPLE's body, where the bench builds on Planoman only; nothing is meshed, because placement, not meshing, is
/// what tuning could take away. Until row W0 this file wrote that chain out itself, its edge kits at gear scale 1 on
/// every people (request AR4h-1); now the kits it compares are the ones every drawing path builds.</para>
/// </summary>
public class TuningKeepsDetailArmorTests
{
    private readonly ITestOutputHelper _out;

    public TuningKeepsDetailArmorTests(ITestOutputHelper output) => _out = output;

    /// <summary>The fixture people: the toy fit (spec 3.8.19.2's printed gear-fit-versyn.json) on the Versyn, with
    /// <see cref="FixtureKeepOuts"/> added.</summary>
    private const string FixturePeople = "versyn";

    private static string ToyFit => File.ReadAllText(Path.Combine(BodyTestGates.GodotRoot, "tests", "Game1.Core.Tests", "fixtures", "gear-fit-toy.json"));

    /// <summary>The keep-outs the fixture people adds to the toy fit, each at pad 0.010 (spec T82's mutation widens them).</summary>
    private const string FixtureKeepOuts =
        "{ \"of\": \"group:back\", \"pad\": 0.010, \"mode\": \"stop\" }, " +
        "{ \"of\": \"group:head\", \"pad\": 0.010, \"mode\": \"stop\" }, ";

    /// <summary>
    /// The fixture people's fit: the toy fit with two keep-outs on shipped coverage groups (the back and the head) put
    /// first in its list. WHY: the toy fit's own feature keep-outs name the Versyn's <c>crest</c> and <c>trailers</c> groups
    /// and its talon parts, none of which gear-layers.json defines, so they compile to no cell (AssetField.TargetCells
    /// returns none, silently; request AR4h-2) and widening their pad moves nothing the grammar placed: a mutation that
    /// could never be seen. Keep-outs on groups the shipped config compiles reach what the people's harness and head outfits
    /// carry, so the pad's 0.010 -> 0.030 is a real loss of placed detail on that people, as spec T82 means it.
    /// </summary>
    private static string FixtureFit
    {
        get
        {
            const string list = "\"keepOuts\": [ ";
            var fit = ToyFit;
            Assert.True(fit.Split(list).Length == 2, "the toy fit holds one keepOuts list");
            return fit.Replace(list, list + FixtureKeepOuts, StringComparison.Ordinal);
        }
    }

    private static string DefsText(string file) => File.ReadAllText(Path.Combine(Env.Root, "Definitions.JSON", file));

    /// <summary>The detail library from the shipped texts with an edit applied to one file's JSON (null: none).</summary>
    private static GearDetailsConfig Details(Action<JsonObject>? editShared = null, Action<JsonObject>? editArmor = null)
    {
        var shared = JsonNode.Parse(DefsText(GearDetailsConfig.FileName))!.AsObject();
        var armor = JsonNode.Parse(DefsText(GearDetailsConfig.ArmorFileName))!.AsObject();
        editShared?.Invoke(shared);
        editArmor?.Invoke(armor);
        var (cfg, warning, _) = GearDetailsConfig.Parse(shared.ToJsonString(), armor.ToJsonString(), DefsText(GearDetailsConfig.WeaponsFileName),
                                                        DetailLintContext.FromRoot(Env.Root, null));
        Assert.True(cfg is not null && warning is null, $"the detail library did not load: {warning}");
        return cfg!;
    }

    /// <summary>One scope of the vector: the outfits (slot, outfit), tiers and people it covers.</summary>
    private sealed record Scope(IReadOnlyList<(string Slot, string Outfit)> Outfits, IReadOnlyList<int> Tiers, IReadOnlyList<string> Peoples);

    private static readonly int[] AllTiers = [1, 2, 3, 4];

    /// <summary>
    /// The vector over <paramref name="scope"/>: a sorted map from an entry key to its value text, every value a list of
    /// typed components the comparison reads (<see cref="Decreases"/>). Keys: <c>run|people|slot.outfit|tN|asset|runKey</c>
    /// (module, variant, rule, pitch, count, ladder as written), <c>depth|people|slot.outfit|tN|asset|module</c> (the
    /// sorted LOD-H and LOD0 depth ranks of its instances), <c>asset|people|slot.outfit|tN|asset</c> (instances, keep-out
    /// skips, degrade steps).
    /// </summary>
    private static SortedDictionary<string, long[]> Vector(GearLayersCatalog catalog, GearDetailsConfig details, Scope scope,
                                                           DetailBuilder.BudgetShare? share = null, StringBuilder? text = null)
    {
        var kit = PeopleShipped.Kit.Value;
        var ctx = PeopleShipped.Context.Value.WithPaths(GearPathMode.Layered, HeldPathMode.Legacy, details, catalog);
        var v = new SortedDictionary<string, long[]>(StringComparer.Ordinal);
        foreach (var people in scope.Peoples)
        {
            var head = people == KitCatalog.Planoman ? LayeredBench.Body.Head : RaceTree.HeadsOf(kit.Catalog, people)[0];
            var body = new LayerBody(people, "standard", head);
            foreach (var (slot, outfit) in scope.Outfits)
                foreach (var tier in scope.Tiers)
                {
                    var o = GearLayers.Compose(LayeredBench.Preview(slot, outfit, tier, "steel"), slot, outfit, tier, -1, "steel", people, ctx);
                    var look = GearLayers.Resolve(new[] { o }, catalog.Config);
                    foreach (var inst in look.Layers.Where(i => i.Kind != GearLayers.PlaceholderKind))
                    {
                        // The one layered meshing chain's steps 1-4 (LayeredMeshing.BuildAsset, row W0) on this people's
                        // body, at the bench's placement writer, with the share passed: the asset's own details as the
                        // drawing paths build them, at the people's gear scale.
                        var a = LayeredMeshing.BuildAsset(inst, LayeredBench.Placement(look, inst, catalog.Config), body, kit, catalog, details, share);
                        var at = $"{people}|{slot}.{outfit}|t{tier}|{inst.AssetId}";
                        Record(v, at, a.Own, text);

                        // The edge kits (D177): the rolls, rivets and engraved borders of every EXPOSED edge, each one
                        // edge's kit as LayerBuilder.EdgeKit builds it (the very function EdgeModules meshes) at the
                        // people's gear scale, with the share passed. WHY: the kits are not in inst.Details (RA fix 2: no
                        // kit is built twice), and they hold most of what tuning could take away - every rivet pitch,
                        // every roll's ladder and every step of the worn degrade ladder (spec 3.7.7) is an edge-kit run -
                        // so a vector of the surface calls alone would not see a kit row deleted, a roll demoted or a
                        // tighter share (this file's first draft was blind to all three).
                        foreach (var (name, kitOut) in LayeredMeshing.EdgeKits(a, StrataPlacer.ExposedEdges(inst, look, AssetField.Traces(a.Field)), details, share))
                            Record(v, $"{at}#edge.{name}", kitOut, text);
                    }
                }
        }
        return v;
    }

    /// <summary>One host's build into the vector at <paramref name="at"/> (an asset, or one of its edges as
    /// <c>asset#edge.name</c>): its instances, keep-out skips and degrade steps; each run's count, pitch and written
    /// ladder; each module's depth ranks at LOD-H and LOD0 (ladder columns v, lodH, lod0, lod1, lod2).</summary>
    private static void Record(SortedDictionary<string, long[]> v, string at, DetailBuilder.DetailOut d, StringBuilder? text)
    {
        v[$"asset|{at}"] = [d.Instances.Count, d.SkippedByKeepOut, d.Degraded.Count];
        foreach (var run in d.Runs)
            v[$"run|{at}|{run.Key}"] = [run.Count, (long)Math.Round(run.Pitch * 1e6), RankText(run.LadderAsWritten)];
        foreach (var g in d.Instances.GroupBy(i => i.Module, StringComparer.Ordinal))
        {
            var h = g.Select(i => (long)Rank(i.Ladder.Count > 1 ? i.Ladder[1] : Array.Empty<string>())).OrderByDescending(x => x).ToList();
            var l0 = g.Select(i => (long)Rank(i.Ladder.Count > 2 ? i.Ladder[2] : Array.Empty<string>())).OrderByDescending(x => x).ToList();
            v[$"depth|{at}|{g.Key}"] = h.Concat(new long[] { -1 }).Concat(l0).ToArray();
        }
        text?.Append(DetailBuilder.CanonicalText(d).Split('\n')[0]).Append(' ').Append(at).Append('\n');
    }

    /// <summary>A depth word's rank, deepest first (D119's ladder: SIL over RELIEF over the crease over INK over FINISH over
    /// none); a cell holding several words reads its deepest; a ladder text (a row as written, "relief/relief/byDepth")
    /// sums its cells' ranks in column order so any one demotion lowers it.</summary>
    private static int Rank(IReadOnlyList<string> cell) => cell.Count == 0 ? 0 : cell.Max(Rank);

    private static int Rank(string word) => word switch
    {
        // W9: film is a paint form (ink with a height profile), ranked as ink; tint is the far form of paint (a bake into
        // vertex colour), below finish and above none, so a module that loses its tint at LOD1 is a demotion too.
        "sil" => 6, "relief" => 5, "byDepth" => 5, "crease" => 4, "ink" => 3, "film" => 3, "finish" => 2, "tint" => 1, _ => 0,
    };

    private static int RankText(string? ladder) => ladder is null ? 0 : ladder.Split('/').Select((c, i) => c.Split('+').Max(Rank) * (int)Math.Pow(7, 4 - Math.Min(i, 4))).Sum();

    /// <summary>
    /// Every decrease from <paramref name="before"/> to <paramref name="after"/>, one line each: an entry that left (a
    /// module kind, a run, an asset), a run's count fallen, its pitch risen, its written ladder demoted, a module's
    /// depth ranks demoted at LOD-H or LOD0 (compared rank by rank, deepest first), an asset's instance count fallen (a
    /// lost stand-in), its keep-out skips risen or a degrade step appeared. Empty: tuning kept the detail.
    /// </summary>
    private static List<string> Decreases(IReadOnlyDictionary<string, long[]> before, IReadOnlyDictionary<string, long[]> after)
    {
        var bad = new List<string>();
        foreach (var (key, b) in before)
        {
            if (!after.TryGetValue(key, out var a))
            {
                bad.Add($"{key}: left");
                continue;
            }
            if (key.StartsWith("run|", StringComparison.Ordinal))
            {
                if (a[0] < b[0]) bad.Add($"{key}: count {b[0]} -> {a[0]}");
                if (a[1] > b[1]) bad.Add($"{key}: pitch {b[1] / 1e6:0.000} -> {a[1] / 1e6:0.000}");
                if (a[2] < b[2]) bad.Add($"{key}: ladder as written demoted ({b[2]} -> {a[2]})");
            }
            else if (key.StartsWith("depth|", StringComparison.Ordinal))
            {
                if (a.Length < b.Length) bad.Add($"{key}: {b.Length} -> {a.Length} ranks (instances lost)");
                for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
                    if (b[i] >= 0 && a[i] >= 0 && a[i] < b[i])
                    {
                        bad.Add($"{key}: depth demoted at rank {i} ({b[i]} -> {a[i]})");
                        break;
                    }
            }
            else
            {
                if (a[0] < b[0]) bad.Add($"{key}: instances {b[0]} -> {a[0]} (a module or a stand-in lost)");
                if (a[1] > b[1]) bad.Add($"{key}: keep-out skips {b[1]} -> {a[1]}");
                if (a[2] > b[2]) bad.Add($"{key}: degrade steps {b[2]} -> {a[2]}");
            }
        }
        return bad;
    }

    private static GearLayersCatalog ToyCatalog(string? fit = null)
        => LayeredBench.Catalog(new Dictionary<string, string> { ["toy"] = File.ReadAllText(LayeredBench.ToyOutfits) },
                                new Dictionary<string, string> { [FixturePeople] = fit ?? FixtureFit });

    /// <summary>The toy heavy figure's every outfit at every tier, on Planoman and on the fixture people.</summary>
    private static Scope Whole(GearLayersCatalog c)
        => new(c.Config.Outfits.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .SelectMany(kv => kv.Value.Keys.OrderBy(o => o, StringComparer.Ordinal).Select(o => (kv.Key, o))).ToList(),
               AllTiers, [KitCatalog.Planoman, FixturePeople]);

    private static readonly Lazy<(GearLayersCatalog Catalog, GearDetailsConfig Details, SortedDictionary<string, long[]> Before)> Toy = new(() =>
    {
        var c = ToyCatalog();
        var d = Details();
        return (c, d, Vector(c, d, Whole(c)));
    });

    /// <summary>The toy vector is non-trivial (it carries runs, depths and assets on both peoples) and equal to itself
    /// recomputed: the comparison finds no decrease where nothing changed. The recompute reads <see cref="SelfScope"/>,
    /// not the whole toy (review rv-AR4h finding 7: the whole recompute cost 12.6 minutes of every unfiltered Visual run
    /// beside the cached vector it repeats): the heavy chest at T3-T4 is the scope the kit mutations below compare in,
    /// on both peoples, so this is exactly their control.</summary>
    [Fact]
    public void TheToyOutfitsKeepTheirDetail()
    {
        var (c, d, before) = Toy.Value;
        var again = Vector(c, d, SelfScope);
        var mine = Within(before, SelfScope);
        _out.WriteLine($"vector: {before.Count} entries ({before.Keys.Count(k => k.StartsWith("run|"))} runs, {before.Keys.Count(k => k.StartsWith("depth|"))} module depths, {before.Keys.Count(k => k.StartsWith("asset|"))} assets); recomputed {again.Count} in the self scope");
        Assert.True(before.Keys.Count(k => k.StartsWith("run|", StringComparison.Ordinal)) > 20, "the toy vector holds runs");
        Assert.Contains(before.Keys, k => k.StartsWith($"asset|{FixturePeople}|", StringComparison.Ordinal));
        Assert.Contains(again.Keys, k => k.StartsWith($"asset|{FixturePeople}|", StringComparison.Ordinal));
        Assert.True(again.Keys.Count(k => k.StartsWith("run|", StringComparison.Ordinal)) > 0, "the self scope holds runs");
        Assert.Empty(Decreases(mine, again));
        Assert.Equal(mine.Keys, again.Keys);
    }

    /// <summary>The self-equality's scope: the heavy chest at T3-T4 on Planoman and the fixture people.</summary>
    private static readonly Scope SelfScope = new([("chestplate", "heavy")], [3, 4], [KitCatalog.Planoman, FixturePeople]);

    private void AssertRed(string name, IReadOnlyDictionary<string, long[]> before, IReadOnlyDictionary<string, long[]> after, string expect)
    {
        var bad = Decreases(before, after);
        foreach (var b in bad.Take(6)) _out.WriteLine($"{name}: {b}");
        Assert.True(bad.Count > 0, $"{name}: the mutation removed detail and the comparison found no decrease");
        Assert.True(bad.Any(b => b.Contains(expect, StringComparison.Ordinal)), $"{name}: no decrease names '{expect}':\n{string.Join("\n", bad.Take(10))}");
    }

    /// <summary>Restricted to the entries a mutation's scope can reach (the before vector holds every outfit and people).</summary>
    private static SortedDictionary<string, long[]> Within(SortedDictionary<string, long[]> v, Scope s)
    {
        var keep = new SortedDictionary<string, long[]>(StringComparer.Ordinal);
        foreach (var (k, x) in v)
        {
            var f = k.Split('|');
            if (s.Peoples.Contains(f[1]) && s.Outfits.Any(o => $"{o.Slot}.{o.Outfit}" == f[2]) && s.Tiers.Any(t => $"t{t}" == f[3])) keep[k] = x;
        }
        return keep;
    }

    private static readonly Scope Chest34 = new([("chestplate", "heavy")], [3, 4], [KitCatalog.Planoman]);

    /// <summary>Mutation: one rivet call deleted from every metal trim kit (the kits' rivet rows; "deleting one rivet row
    /// from a trim kit").</summary>
    [Fact]
    public void ARivetRowDeletedIsRed()
    {
        var (c, _, before) = Toy.Value;
        var d = Details(editShared: shared =>
        {
            foreach (var (_, kit) in shared["trimKits"]!.AsObject())
                if (kit!["calls"] is JsonArray calls && calls.FirstOrDefault(x => (string?)x!["m"] == "rivet") is { } rivet) calls.Remove(rivet);
        });
        var mc = GearLayersCatalog.Create(c.Config, PeopleShipped.Catalog.Value, d).Catalog;
        AssertRed("rivet row deleted", Within(before, Chest34), Vector(mc, d, Chest34), "left");
    }

    /// <summary>Mutation: the worn rivet pitch raised from 0.060 to 0.070 (spec T82's fixture).</summary>
    [Fact]
    public void ARivetPitchRaisedIsRed()
    {
        var (c, _, before) = Toy.Value;
        var d = Details(editShared: shared => shared["modules"]!["rivet"]!["params"]!["worn"]!["pitch1"] = 0.070);
        var mc = GearLayersCatalog.Create(c.Config, PeopleShipped.Catalog.Value, d).Catalog;
        AssertRed("rivet pitch 0.060 -> 0.070", Within(before, Chest34), Vector(mc, d, Chest34), "pitch");
    }

    /// <summary>
    /// The shipped shared rows with the PRE-W9 relief ladders of the rivet, the roll and the strap (relief at LOD-H and
    /// LOD0; the far rung W9's tint), as DetailFixture.ReliefLadders writes them. W9 (request W9-2 item 2): the roll and
    /// the kits' rivets paint at LOD0 since W9 (and at LOD-H stand only the owner's dated stop-gap relief, capped at the
    /// mesher floor: QUESTIONS 10 (b)), so a case whose mutation is a RELIEF demotion or a degrade step reads them in their
    /// relief form, with the stop-gap's reliefMax dropped as DetailFixture.WithRelief drops it; the before and after
    /// vectors are both built on it.
    /// </summary>
    private static void ReliefRows(JsonObject shared)
    {
        foreach (var id in new[] { "rivet", "roll", "strap" })
        {
            var l = DetailFixture.ReliefLadders[id];
            shared["modules"]![id]!["depth"] = new JsonObject { ["v"] = l[0], ["lodH"] = l[1], ["lod0"] = l[2], ["lod1"] = l[3], ["lod2"] = l[4] };
            (shared["modules"]![id]!["params"]?["worn"] as JsonObject)?.Remove(DetailBuilder.ReliefMaxKey);
        }
    }

    /// <summary>Mutation: the roll's LOD0 column demoted from relief to ink (spec T82's fixture), on the relief rows.</summary>
    [Fact]
    public void ARollDemotedAtLodZeroIsRed()
    {
        var c = ToyCatalog();
        var r = Details(editShared: ReliefRows);
        var rc = GearLayersCatalog.Create(c.Config, PeopleShipped.Catalog.Value, r).Catalog;
        var d = Details(editShared: shared =>
        {
            ReliefRows(shared);
            shared["modules"]!["roll"]!["depth"]!["lod0"] = "ink";
        });
        var mc = GearLayersCatalog.Create(c.Config, PeopleShipped.Catalog.Value, d).Catalog;
        AssertRed("roll lod0 relief -> ink", Vector(rc, r, Chest34), Vector(mc, d, Chest34), "demoted");
    }

    /// <summary>Mutation: a tighter share, so the degrade ladder steps (spec 3.7.7: every degrade step on the shipped kit
    /// counts as a decrease).</summary>
    [Fact]
    public void ADegradeStepFromATighterShareIsRed()
    {
        // On the relief rows (ReliefRows): the ladder's steps are relief -> ink and the rivet rows' pitch, which a chest
        // that paints its kits never needs to take.
        var c = ToyCatalog();
        var d = Details(editShared: ReliefRows);
        var rc = GearLayersCatalog.Create(c.Config, PeopleShipped.Catalog.Value, d).Catalog;
        var tight = new DetailBuilder.BudgetShare(40, 20, 10) { LodH = 80 };
        AssertRed("tighter share", Vector(rc, d, Chest34), Vector(rc, d, Chest34, tight), "degrade steps");
    }

    /// <summary>The people dimension (review 2b, RV4R2-53): the fixture people's keep-out pads widened from 0.010 to
    /// 0.030 skip more of what the grammar placed on its figure, which is a decrease on that people even though no row of
    /// the kit moved.</summary>
    [Fact]
    public void AFixturePeoplesKeepOutPadWidenedIsRed()
    {
        var (_, d, before) = Toy.Value;
        var wide = FixtureFit.Replace("\"pad\": 0.010", "\"pad\": 0.030", StringComparison.Ordinal);
        Assert.NotEqual(FixtureFit, wide);
        var mc = ToyCatalog(wide);
        var scope = Whole(mc) with { Peoples = [FixturePeople] };
        AssertRed("fixture people pad 0.010 -> 0.030", Within(before, scope), Vector(mc, d, scope), FixturePeople);
    }

    /// <summary>The vector's dump mode (MA's before-snapshot is taken through it): with T82_DUMP set, the toy vector and
    /// each asset's canonical head line, sorted, written to that file; without it, the dump text is built and must be
    /// the same twice (the vector is a pure function of the configs).</summary>
    [Fact]
    public void DumpsTheVector()
    {
        var (c, d, before) = Toy.Value;
        var text = new StringBuilder();
        foreach (var (k, x) in before) text.Append(k).Append(' ').Append(string.Join(",", x.Select(n => n.ToString(CultureInfo.InvariantCulture)))).Append('\n');
        var path = System.Environment.GetEnvironmentVariable("T82_DUMP");
        if (!string.IsNullOrEmpty(path))
        {
            File.WriteAllText(path, text.ToString());
            _out.WriteLine($"wrote {before.Count} entries to {path}");
        }
        var again = new StringBuilder();
        foreach (var (k, x) in Vector(c, d, new Scope([("chestplate", "heavy")], [4], [KitCatalog.Planoman])))
            again.Append(k).Append(' ').Append(string.Join(",", x.Select(n => n.ToString(CultureInfo.InvariantCulture)))).Append('\n');
        Assert.Contains(again.ToString().Split('\n')[0], text.ToString(), StringComparison.Ordinal);
    }
}
