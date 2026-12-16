using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// K1, KEEP-OUTS THAT CAN FAIL (PLAN review4 row K1; request AR4h-2, with AR4h-6's re-worded mutation and P1-1-4's crest
/// stop). Before K1 a people's keep-out whose target compiled to no coverage cell was silent (AssetField.TargetCells
/// returned none and dropped the compiler's errors), and every feature keep-out of spec 3.8.19.2's printed Versyn fit named
/// such a target (<c>group:crest</c>, <c>group:trailers</c>, the talon parts), so none of them protected anything. Now a
/// target is a coverage selector or a RACE FEATURE (a kit group the race owns, a part its block adds), resolved through the
/// joint the kit attaches each part by to the coverage cells it rides (AssetField.KeepOutCells), and a target neither
/// vocabulary holds is one load notice (GearLayersLint.KeepOutTargets, run by GearLayersCatalog.Create).
/// <para>The gates, fixed before anything was measured (checkpoints/people/S2.K1/PROGRESS.md):
/// (1) every keep-out of the printed fit (the toy fit) and of the shipped gear-fit-versyn.json holds more than 0 cells on
/// the Versyn, counts printed; (2) a target that compiles to nothing is exactly one load notice naming the target, its
/// file and the vocabulary it was looked up in, and the geometry half names it too, while the shipped fit gives none;
/// (3) on the Versyn wearing the toy chest and helmet outfits at T1, T3 and T4 with the shipped fit, no rivet or roll
/// instance lies within its keep-out's pad of the crest or trailer surface (0 within), and with the fits off (the
/// mutation) at least one does, so the clause can fail; (4) widening the toy fit's OWN crest pads 0.010 -> 0.030 adds
/// keep-out skips or loses instances on the Versyn (T82's decrease rule), the mutation AR4h could not make fail.</para>
/// <para>THE PICTURE the row names for (3) is replaced by its text gate under the second-pass checking policy (PLAN_DELTA
/// section 2: captures only for a first look, a spot check, a gate out of band or a load notice); the printed distances
/// are the evidence, and a gate out of band would take the picture.</para>
/// </summary>
public class KeepOutsThatCanFailTests
{
    private readonly ITestOutputHelper _out;

    public KeepOutsThatCanFailTests(ITestOutputHelper output) => _out = output;

    private const string People = "versyn";

    private static string F(double v) => v.ToString("0.0000", CultureInfo.InvariantCulture);

    /// <summary>Spec 3.8.19.2's printed gear-fit-versyn.json (the toy fit, a frozen fixture).</summary>
    private static string ToyFit => File.ReadAllText(Path.Combine(BodyTestGates.GodotRoot, "tests", "Game1.Core.Tests", "fixtures", "gear-fit-toy.json"));

    /// <summary>The shipped Versyn fit.</summary>
    private static string ShippedFit => File.ReadAllText(Path.Combine(Env.Root, "Definitions.JSON", "gear-fit-versyn.json"));

    private static string ToyOutfits => File.ReadAllText(LayeredBench.ToyOutfits);

    /// <summary>The bench catalog over the toy outfits with <paramref name="fit"/> as the Versyn's (it loads with zero
    /// notices or the case fails: so a fit whose keep-outs did not resolve could not even load here).</summary>
    private static GearLayersCatalog Catalog(string fit)
        => LayeredBench.Catalog(new Dictionary<string, string> { ["toy"] = ToyOutfits }, new Dictionary<string, string> { [People] = fit });

    private static LayerBody Body()
        => new(People, "standard", RaceTree.HeadsOf(PeopleShipped.Kit.Value.Catalog, People)[0]);

    // ---- (1) every keep-out holds cells ------------------------------------------------------------------------------

    [Fact]
    public void EveryKeepOutOfTheVersynFitsHoldsCells()
    {
        var kit = PeopleShipped.Kit.Value;
        var body = Body();
        var geo = LayerGeometry.Base(kit, body.Race, body.Build, body.Head);
        var canon = LayerGeometry.Canon(kit, body.Race, body.Build, body.Head);
        foreach (var (name, text) in new[] { ("printed (toy)", ToyFit), ("shipped", ShippedFit) })
        {
            var c = Catalog(text);
            var fit = c.Config.Fit[People];
            Assert.Equal(7, fit.KeepOuts.Count);
            foreach (var k in fit.KeepOuts)
            {
                var cells = AssetField.KeepOutCells(k.Of, c.Config, kit, People, geo, canon, out var why);
                var hosts = string.Join(", ", cells.GroupBy(x => x.Part, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key} {g.Count()}"));
                _out.WriteLine($"[k1cells] {name} fit: '{k.Of}' ({k.Mode}, pad {k.Pad:0.000}) -> {cells.Count} cells [{hosts}]{(why is null ? "" : " why: " + why)}");
                Assert.True(cells.Count > 0, $"{name} fit: keep-out '{k.Of}' holds no cell ({why})");
                Assert.Null(why);
            }
        }
    }

    // ---- (2) a target that compiles to nothing is a load notice ------------------------------------------------------

    /// <summary>The shipped gear-layers.json and one Versyn fit loaded from a scratch root: the loader's notices, then
    /// GearLayersCatalog.Create's (the load path the game's PeopleConfigs takes, which logs both).</summary>
    private static IReadOnlyList<string> LoadNotices(string fit)
    {
        var root = Path.Combine(Path.GetTempPath(), "k1-fit-" + Guid.NewGuid().ToString("N"));
        var defs = Path.Combine(root, "Definitions.JSON");
        Directory.CreateDirectory(defs);
        try
        {
            File.Copy(Path.Combine(Env.Root, "Definitions.JSON", GearLayersConfig.LayersFile), Path.Combine(defs, GearLayersConfig.LayersFile));
            File.WriteAllText(Path.Combine(defs, $"{GearLayersConfig.FitPrefix}{People}.json"), fit);
            var (config, warning, notices) = GearLayersConfig.Load(root);
            Assert.True(config is not null && warning is null, warning);
            return notices.Concat(GearLayersCatalog.Create(config!, PeopleShipped.Catalog.Value, LayeredBench.Details.Value).Notices).ToList();
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static string WithKeepOut(string fit, string keepOut)
    {
        var o = JsonNode.Parse(fit)!.AsObject();
        ((JsonArray)o["fit"]!["keepOuts"]!).Add(JsonNode.Parse(keepOut));
        return o.ToJsonString();
    }

    [Fact]
    public void AKeepOutThatCompilesToNothingIsOneLoadNotice()
    {
        var clean = LoadNotices(ShippedFit);
        _out.WriteLine($"[k1notice] shipped fit: {clean.Count} notices");
        Assert.Empty(clean);
        foreach (var target in new[] { "group:nosuchfeature", "part:nosuchpart.*", "nosuchregion" })
        {
            var red = LoadNotices(WithKeepOut(ShippedFit, $"{{ \"of\": \"{target}\", \"pad\": 0.010, \"mode\": \"stop\" }}"));
            foreach (var n in red) _out.WriteLine($"[k1notice] + '{target}': {n}");
            var line = Assert.Single(red);
            Assert.Contains(target, line, StringComparison.Ordinal);
            Assert.Contains("gear-fit-versyn.json", line, StringComparison.Ordinal);
            // The vocabulary: a prefixed target was looked up in the coverage grammar and the race's kit (the loader
            // refuses an unprefixed word that is no region itself, naming the grammar, before the catalog sees it).
            if (target.Contains(':', StringComparison.Ordinal))
            {
                Assert.Contains("kit groups: ", line, StringComparison.Ordinal);
                Assert.Contains("crest", line, StringComparison.Ordinal);
                Assert.Contains("added parts: ", line, StringComparison.Ordinal);
            }
        }

        // The geometry half (AssetField.KeepOuts with notices): the same mutation names the target once per asset it
        // would apply to, and the shipped fit names nothing.
        var c = Catalog(ShippedFit);
        var kit = PeopleShipped.Kit.Value;
        var body = Body();
        var look = GearLayers.Resolve(new[] { GearLayers.Compose(LayeredBench.Preview("helmet", "heavy", 3, "steel"), "helmet", "heavy", 3, -1, "steel", People, LayeredBench.Ctx(c)) }, c.Config);
        var inst = look.Layers.First(i => i.Kind != GearLayers.PlaceholderKind && i.Stratum == "rigid");
        var fit = c.Config.Fit[People];
        var none = new List<string>();
        var shippedKeep = AssetField.KeepOuts(fit, inst, body, kit, c, none);
        var mutant = fit with { KeepOuts = fit.KeepOuts.Append(new FitKeepOut("group:nosuchfeature", 0.010, "stop", null, null)).ToList() };
        var said = new List<string>();
        AssetField.KeepOuts(mutant, inst, body, kit, c, said);
        _out.WriteLine($"[k1notice] geometry half on {inst.PieceId}: shipped {shippedKeep.Count} keep-outs, {none.Count} notices; mutant {said.Count}: {string.Join(" | ", said)}");
        Assert.Empty(none);
        Assert.Contains(shippedKeep, k => k.Reason == "feature.group:crest");
        Assert.Contains("'group:nosuchfeature'", Assert.Single(said), StringComparison.Ordinal);
    }

    // ---- (3) the crest is clear of every rivet and roll --------------------------------------------------------------

    /// <summary>The Versyn's crest and trailer surfaces (every kit piece of the two groups, every variant: the keep-out
    /// protects them all), sampled along each part's control polyline at 0.002 with its profile radius, each with the pad
    /// of its group's keep-out in <paramref name="fit"/> (the largest when two rules name it). Independent of the
    /// resolver: it reads the kit rows, never the cells.</summary>
    private static List<(Vector3 P, double R, double Pad, string Group)> FeatureSurface(RaceLayerFit fit)
    {
        var kit = PeopleShipped.Kit.Value.Catalog;
        var list = new List<(Vector3, double, double, string)>();
        foreach (var piece in kit.Pieces.Values.Where(p => p.Race == People && p.Group is "crest" or "trailers"))
        {
            var pad = fit.KeepOuts.Where(k => k.Of == "group:" + piece.Group).Select(k => k.Pad).DefaultIfEmpty(0).Max();
            var mirror = piece.Side == "L";
            // Only the parts drawn at the near levels (the kit's D175 level mask "lods" holds LOD0, or the part has none):
            // a far outline (FeatureOutline, mask "2") is LOD2's stand-in for its members, its valleys seated INTO the body
            // by design, so measuring a near rivet against it counted the head under the helm and the forearm under the
            // hem as crest and trailer (attempt 1's gate: all 20 of its T3 hits, w19/K1/logs/diag1.log). Every member it
            // stands in for is sampled. The threshold (0 within the pad) is unchanged.
            foreach (var part in piece.Parts.OfType<JsonObject>().Where(DrawnNear))
            {
                Vector3 V(JsonNode n) { var a = (JsonArray)n; return new Vector3(a[0]!.GetValue<float>(), a[1]!.GetValue<float>(), (mirror ? -1 : 1) * a[2]!.GetValue<float>()); }
                if (part["ctrl"] is JsonArray ctrl && ctrl.All(x => x is JsonArray { Count: 3 }))
                {
                    var pts = ctrl.Select(x => V(x!)).ToList();
                    var keys = (part["prof"] as JsonArray ?? []).OfType<JsonArray>().Select(k => (S: k[0]!.GetValue<double>(), R: (k[1]!.GetValue<double>() + k[2]!.GetValue<double>()) / 2)).OrderBy(k => k.S).ToList();
                    var total = 0.0;
                    for (var i = 1; i < pts.Count; i++) total += (pts[i] - pts[i - 1]).Length();
                    var run = 0.0;
                    for (var i = 1; i < pts.Count; i++)
                    {
                        var seg = (pts[i] - pts[i - 1]).Length();
                        var n = Math.Max(1, (int)Math.Ceiling(seg / 0.002));
                        for (var k = 0; k <= n; k++)
                        {
                            var t = k / (double)n;
                            var s = total < 1e-9 ? 0 : (run + seg * t) / total;
                            var r = keys.Count == 0 ? 0.01 : keys.Zip(keys.Skip(1)).Where(z => s >= z.First.S && s <= z.Second.S)
                                        .Select(z => z.First.R + (z.Second.R - z.First.R) * (s - z.First.S) / Math.Max(1e-9, z.Second.S - z.First.S))
                                        .DefaultIfEmpty(s <= keys[0].S ? keys[0].R : keys[^1].R).First();
                            list.Add((pts[i - 1] + (pts[i] - pts[i - 1]) * (float)t, r, pad, piece.Group!));
                        }
                        run += seg;
                    }
                }
                else if (part["center"] is JsonArray { Count: 3 } c && c.All(x => x is JsonValue))
                    list.Add((V(c), (part["radii"] as JsonArray)?.Max(x => x!.GetValue<double>()) ?? 0.01, pad, piece.Group!));
            }
        }
        return list;
    }

    /// <summary>True when the kit draws <paramref name="part"/> at LOD0 (no level mask, or a mask naming level 0).</summary>
    private static bool DrawnNear(JsonObject part)
        => part["lods"] is not JsonValue v || !v.TryGetValue<string>(out var m) || m.Contains('0', StringComparison.Ordinal);

    private static readonly (string Slot, string Outfit)[] HeadAndChest = [("chestplate", "heavy"), ("chestplate", "robes"), ("helmet", "heavy"), ("helmet", "robes")];

    /// <summary>Every detail build of the outfits on the Versyn at a tier: each layered asset's own calls and each exposed
    /// edge's kit, through the one layered meshing chain (LayeredMeshing.BuildAsset and EdgeKits, row W0).</summary>
    private static IEnumerable<(string Asset, DetailBuilder.DetailOut Out)> Builds(GearLayersCatalog c, int tier, IReadOnlyList<(string Slot, string Outfit)> outfits)
    {
        var kit = PeopleShipped.Kit.Value;
        var details = LayeredBench.Details.Value;
        var ctx = PeopleShipped.Context.Value.WithPaths(GearPathMode.Layered, HeldPathMode.Legacy, details, c);
        var body = Body();
        foreach (var (slot, outfit) in outfits)
        {
            var o = GearLayers.Compose(LayeredBench.Preview(slot, outfit, tier, "steel"), slot, outfit, tier, -1, "steel", People, ctx);
            var look = GearLayers.Resolve(new[] { o }, c.Config);
            foreach (var inst in look.Layers.Where(i => i.Kind != GearLayers.PlaceholderKind))
            {
                var a = LayeredMeshing.BuildAsset(inst, LayeredBench.Placement(look, inst, c.Config), body, kit, c, details);
                var at = $"{slot}.{outfit}|t{tier}|{inst.AssetId}";
                yield return (at, a.Own);
                foreach (var (edge, kitOut) in LayeredMeshing.EdgeKits(a, StrataPlacer.ExposedEdges(inst, look, AssetField.Traces(a.Field)), details))
                    yield return ($"{at}#edge.{edge}", kitOut);
            }
        }
    }

    [Fact]
    public void TheCrestIsClearOfEveryRivetAndRoll()
    {
        var shipped = Catalog(ShippedFit);
        var surface = FeatureSurface(shipped.Config.Fit[People]);
        Assert.True(surface.Count > 100, "the crest and trailer surface is sampled");
        var sb = new StringBuilder("[k1crest] the Versyn crest and trailers against every rivet and roll (toy chest and helmet outfits)\n");
        var verdict = new Dictionary<(int, string), int>();
        foreach (var tier in new[] { 1, 3, 4 })
            foreach (var (tag, c) in new[] { ("shipped", shipped), ("nofit", shipped.WithoutFits()) })
            {
                int placed = 0, within = 0, skipped = 0;
                var nearest = double.PositiveInfinity;
                var near = new List<string>();
                foreach (var (at, o) in Builds(c, tier, HeadAndChest))
                {
                    skipped += o.SkippedByKeepOut;
                    foreach (var mi in o.Instances.Where(i => i.Module is "rivet" or "roll"))
                    {
                        placed++;
                        var (d, pad) = surface.Select(f => ((double)(f.P - mi.P).Length() - f.R, f.Pad)).MinBy(x => x.Item1);
                        nearest = Math.Min(nearest, d);
                        if (d > pad) continue;
                        within++;
                        if (near.Count < 6) near.Add($"{at.Split('|')[^1]}:{mi.Module}@{mi.Anchor} {F(d)}");
                    }
                }
                verdict[(tier, tag)] = within;
                sb.Append($"  T{tier} {tag,-7}: {placed} rivet/roll instances, {skipped} detail instances skipped by keep-outs; nearest to the crest or trailer surface {F(double.IsFinite(nearest) ? nearest : -1)}; within pad {within}")
                  .Append(near.Count > 0 ? " [" + string.Join("; ", near) + "]" : "").Append('\n');
            }
        _out.WriteLine(sb.ToString());
        foreach (var tier in new[] { 1, 3, 4 })
            Assert.True(verdict[(tier, "shipped")] == 0, $"T{tier}: the shipped fit seats {verdict[(tier, "shipped")]} rivet or roll within its pad of the crest or trailers\n{sb}");
        Assert.True(new[] { 1, 3, 4 }.Any(t => verdict[(t, "nofit")] > 0), $"the clause cannot fail: with the fits off no rivet or roll lies within the pad either\n{sb}");
    }

    // ---- (4) T82's people mutation on the fit's own crest keep-outs --------------------------------------------------

    /// <summary>Per asset build: instances and keep-out skips.</summary>
    private static SortedDictionary<string, (int Instances, int Skipped)> Tally(GearLayersCatalog c)
    {
        var v = new SortedDictionary<string, (int, int)>(StringComparer.Ordinal);
        foreach (var tier in new[] { 3, 4 })
            foreach (var (at, o) in Builds(c, tier, HeadAndChest)) v[at] = (o.Instances.Count, o.SkippedByKeepOut);
        return v;
    }

    [Fact]
    public void TheToyFitsOwnCrestPadWidenedIsRed()
    {
        var wide = ToyFit.Replace("\"pad\": 0.010", "\"pad\": 0.030", StringComparison.Ordinal);
        Assert.NotEqual(ToyFit, wide);
        // Only the crest's two rules carry 0.010 in the printed fit: the mutation is the crest pad and nothing else.
        Assert.Equal(2, ToyFit.Split("\"pad\": 0.010").Length - 1);
        var before = Tally(Catalog(ToyFit));
        var after = Tally(Catalog(wide));
        var bad = new List<string>();
        foreach (var (k, b) in before)
        {
            if (!after.TryGetValue(k, out var a)) { bad.Add($"{k}: left"); continue; }
            if (a.Instances < b.Instances) bad.Add($"{k}: instances {b.Instances} -> {a.Instances}");
            if (a.Skipped > b.Skipped) bad.Add($"{k}: keep-out skips {b.Skipped} -> {a.Skipped}");
        }
        _out.WriteLine($"[k1pad] toy fit crest pad 0.010 -> 0.030 on the Versyn (chest and helmet outfits, T3-T4): {before.Count} builds, " +
                       $"skips {before.Values.Sum(x => x.Skipped)} -> {after.Values.Sum(x => x.Skipped)}, instances {before.Values.Sum(x => x.Instances)} -> {after.Values.Sum(x => x.Instances)}; {bad.Count} decreases");
        foreach (var b in bad.Take(8)) _out.WriteLine($"[k1pad]   {b}");
        Assert.True(bad.Count > 0, "widening the printed fit's own crest pads took no detail away: the crest keep-outs are still inert");
    }
}
