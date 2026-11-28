using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// IT7 (PLAN row IT7), the builder's half of the station templates (the composer's half is
/// <c>Game1.Core.Tests.StationTemplatesTests</c>): every shipped station placement, resolved from its content record's
/// fields through station-looks.json (StationLooks) exactly as WorldBootstrap.BuildStations resolves it, built through
/// the shared HeldBuilder at world scale. Step 1's go/no-go spike and the row's done-when, as TEXT GATES whose
/// thresholds were fixed in checkpoints/people/S2.IT7/PROGRESS.md before anything was measured:
/// <list type="bullet">
/// <item>S2 <see cref="EveryStationBuildsAtEveryLevelWithNoNotice"/>: LOD0-LOD2 of all 20, no build notice, no empty
///   level, and S3 the go/no-go time: one station's three levels in at most <see cref="BuildSecondsCap"/> s (the totals and
///   every level's vertices are reported, never gated: D187);</item>
/// <item>S4 <see cref="NothingOnAStationFloats"/>: T63's seat reading over all 20;</item>
/// <item>S5 <see cref="EveryTierStaysInsideItsFootprint"/>: every tier's LOD0 bounds inside the template's footprint (the
///   collision box) plus half a LOD0 cell, and T4's plan bounds equal T1's within the same half cell;</item>
/// <item>S6 <see cref="TierIsFinishNotBulkOnEveryStation"/>: the front and side silhouettes at 120 px per tile, T4 at most
///   <see cref="AreaCap"/> times T1;</item>
/// <item>the loom drill's builder half, <see cref="TheLoomBuildsAndStandsFromRowsAlone"/>: S2, S4 and S5 on the drill's
///   rows (Game1.Core.Tests/fixtures/stations/loom-rows.json) added to the shipped files.</item>
/// </list>
/// </summary>
public sealed class StationTemplatesBuildTests(ITestOutputHelper output)
{
    /// <summary>S3's go/no-go cap (fixed before measuring): one station's LOD0-LOD2 build, wall seconds, in this process.</summary>
    public const double BuildSecondsCap = 5.0;

    /// <summary>S5's tolerance (fixed before measuring): half the LOD0 cell of weapon-models.json (0.010 tiles).</summary>
    public const double FootprintTolerance = 0.005;

    /// <summary>S6's cap (fixed before measuring; the held archetypes' own): T4's silhouette area at most this times T1's.</summary>
    public const double AreaCap = 1.03;

    /// <summary>S6's scale (fixed before measuring): eye8's 120 px per tile.</summary>
    public const double Ppt = 120;

    /// <summary>The shipped placements' looks, resolved from the content as the world resolves them.</summary>
    internal static readonly Lazy<IReadOnlyList<(StationPlacement At, StationLook Look)>> Shipped = new(() =>
    {
        var (cfg, warning) = StationLooksConfig.Load(Env.Root);
        Assert.True(cfg is not null, warning);
        var db = new MaterialDatabase();
        db.LoadFromFiles(Env.Root);
        var recipes = new RecipeDatabase();
        recipes.LoadFromFiles(Env.Root);
        var (reader, _) = RecipeMaterials.Build(recipes, Env.Root, HeldBuildKit.Palette);
        var hints = reader.Hints();
        var list = new List<(StationPlacement, StationLook)>();
        foreach (var at in cfg!.Placements())
        {
            var notices = new List<string>();
            var f = StationLooks.Definition(cfg, db.Materials.Values, at, notices);
            var look = StationLooks.For(f, at, cfg, HeldBuildKit.Weapons, hints, HeldBuildKit.Palette);
            Assert.True(notices.Count == 0 && look.Notices.Count == 0 && look.Key is not null,
                        string.Join("\n", notices.Concat(look.Notices)));
            list.Add((at, look));
        }
        return list;
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    private static HeldMeshes Build(HeldKey k)
        => HeldBuilder.Build(HeldBuildKit.Compose(k), HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null, HeldBuildKit.Palette, HeldBuildKit.Muted);

    private static float At(Vector3 p, int axis) => axis switch { 0 => p.X, 1 => p.Y, _ => p.Z };

    // ---- S2 and S3 ----------------------------------------------------------------------------------------------

    [Fact]
    public void EveryStationBuildsAtEveryLevelWithNoNotice()
    {
        var problems = new List<string>();
        var total = 0.0;
        var worst = 0.0;
        // Sequential on purpose: S3 times ONE station's build, so no two builds share the cores while one is timed.
        foreach (var (at, look) in Shipped.Value)
        {
            var sw = Stopwatch.StartNew();
            var m = Build(look.Key!);
            var s = sw.Elapsed.TotalSeconds;
            total += s;
            worst = Math.Max(worst, s);
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"[it7] S2 {at.Type} T{at.Tier} -> {look.Template}/{look.Key!.Form} ({look.Route}, material {look.Key.Material}): LOD0 {m.Lod0.Core.Positions.Length} LOD1 {m.Lod1.Core.Positions.Length} LOD2 {m.Lod2.Core.Positions.Length} vertices, {m.Regions.Count} INK records, {m.Notices.Count} notices, {s:0.000} s"));
            foreach (var b in m.Budget) output.WriteLine("  " + b.Line(m.RecipeId));
            foreach (var n in m.Notices) problems.Add($"{at.Type} T{at.Tier}: {n}");
            if (m.Lod0.Core.Positions.Length == 0 || m.Lod1.Core.Positions.Length == 0 || m.Lod2.Core.Positions.Length == 0)
                problems.Add($"{at.Type} T{at.Tier}: an empty level");
            if (s > BuildSecondsCap) problems.Add(string.Create(CultureInfo.InvariantCulture, $"{at.Type} T{at.Tier}: {s:0.000} s over S3's {BuildSecondsCap} s"));
        }
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"[it7] S3 {Shipped.Value.Count} stations: total {total:0.000} s, worst {worst:0.000} s (cap {BuildSecondsCap} s each)"));
        foreach (var p in problems) output.WriteLine("  " + p);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    // ---- S4 -----------------------------------------------------------------------------------------------------

    [Fact]
    public void NothingOnAStationFloats()
    {
        var problems = new ConcurrentBag<string>();
        var seats = 0;
        var shallow = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
        Parallel.ForEach(Shipped.Value, HeldBuildKit.Sweep, x =>
        {
            var spec = HeldBuildKit.Compose(x.Look.Key!);
            var r = HeldBuilder.Seats(spec, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, "", HeldBuildKit.Palette, HeldBuildKit.Muted);
            Interlocked.Add(ref seats, r.Seats.Count);
            if (r.Seats.Count < 1) problems.Add($"{x.At.Type} T{x.At.Tier}: no seat read");
            foreach (var p in r.Problems) problems.Add($"{x.At.Type} T{x.At.Tier}: {p}");
            foreach (var s in r.Seats) shallow[$"{x.At.Type} T{x.At.Tier} {s.Kind}"] = s.Line;
        });
        output.WriteLine($"[it7] S4 T63: {Shipped.Value.Count} stations, {seats} seats read, {problems.Count} problem line(s)");
        foreach (var (k, l) in shallow.OrderBy(kv => kv.Key, StringComparer.Ordinal)) output.WriteLine("  " + l);
        foreach (var p in problems.OrderBy(x => x, StringComparer.Ordinal)) output.WriteLine("  " + p);
        Assert.True(problems.IsEmpty, string.Join("\n", problems.OrderBy(x => x, StringComparer.Ordinal)));
    }

    // ---- S5 -----------------------------------------------------------------------------------------------------

    [Fact]
    public void EveryTierStaysInsideItsFootprint()
    {
        var (cfg, _) = StationLooksConfig.Load(Env.Root);
        var frame = cfg!.Frame;
        var problems = new ConcurrentBag<string>();
        var lines = new ConcurrentBag<string>();
        var bounds = new ConcurrentDictionary<(string, int), (double[] Min, double[] Max)>();
        Parallel.ForEach(Shipped.Value, HeldBuildKit.Sweep, x =>
        {
            var p = Build(x.Look.Key!).Lod0.Core.Positions;
            var mn = new double[3];
            var mx = new double[3];
            for (var a = 0; a < 3; a++)
            {
                mn[a] = p.Min(q => At(q, a));
                mx[a] = p.Max(q => At(q, a));
            }
            bounds[(x.At.Type, x.At.Tier)] = (mn, mx);
            var fp = x.Look.Footprint;
            // The footprint in the item frame: centred on the side and front axes, from the ground up along up.
            var half = new double[3];
            half[frame.Side] = fp.Width / 2;
            half[frame.Front] = fp.Depth / 2;
            lines.Add(string.Create(CultureInfo.InvariantCulture,
                $"[it7] S5 {x.At.Type} T{x.At.Tier}: up {mn[frame.Up]:0.0000}..{mx[frame.Up]:0.0000} of {fp.Height:0.00}; side {mn[frame.Side]:0.0000}..{mx[frame.Side]:0.0000} of +-{half[frame.Side]:0.000}; front {mn[frame.Front]:0.0000}..{mx[frame.Front]:0.0000} of +-{half[frame.Front]:0.000}"));
            if (mn[frame.Up] < -FootprintTolerance || mx[frame.Up] > fp.Height + FootprintTolerance)
                problems.Add($"{x.At.Type} T{x.At.Tier}: up extent outside 0..{fp.Height}");
            foreach (var a in new[] { frame.Side, frame.Front })
                if (mn[a] < -half[a] - FootprintTolerance || mx[a] > half[a] + FootprintTolerance)
                    problems.Add(string.Create(CultureInfo.InvariantCulture, $"{x.At.Type} T{x.At.Tier}: axis {"xyz"[a]} {mn[a]:0.0000}..{mx[a]:0.0000} outside +-{half[a]:0.000}"));
        });
        foreach (var type in Shipped.Value.Select(x => x.At.Type).Distinct())
        {
            if (!bounds.TryGetValue((type, 1), out var b1) || !bounds.TryGetValue((type, 4), out var b4)) continue;
            foreach (var a in new[] { frame.Side, frame.Front })
                if (Math.Abs(b4.Min[a] - b1.Min[a]) > FootprintTolerance || Math.Abs(b4.Max[a] - b1.Max[a]) > FootprintTolerance)
                    problems.Add(string.Create(CultureInfo.InvariantCulture,
                        $"{type}: T4's plan bounds on {"xyz"[a]} {b4.Min[a]:0.0000}..{b4.Max[a]:0.0000} differ from T1's {b1.Min[a]:0.0000}..{b1.Max[a]:0.0000}"));
        }
        foreach (var l in lines.OrderBy(x => x, StringComparer.Ordinal)) output.WriteLine(l);
        foreach (var p in problems.OrderBy(x => x, StringComparer.Ordinal)) output.WriteLine("  " + p);
        Assert.True(problems.IsEmpty, string.Join("\n", problems.OrderBy(x => x, StringComparer.Ordinal)));
    }

    // ---- S6 -----------------------------------------------------------------------------------------------------

    [Fact]
    public void TierIsFinishNotBulkOnEveryStation()
    {
        var (cfg, _) = StationLooksConfig.Load(Env.Root);
        var frame = cfg!.Frame;
        var problems = new ConcurrentBag<string>();
        var lines = new ConcurrentBag<string>();
        Parallel.ForEach(Shipped.Value.Select(x => x.At.Type).Distinct().ToArray(), HeldBuildKit.Sweep, type =>
        {
            var k1 = Shipped.Value.First(x => x.At.Type == type && x.At.Tier == 1).Look.Key!;
            var k4 = Shipped.Value.First(x => x.At.Type == type && x.At.Tier == 4).Look.Key!;
            var m1 = Build(k1).Lod0.Core;
            var m4 = Build(k4).Lod0.Core;
            foreach (var (view, u) in new[] { ("front", frame.Side), ("side", frame.Front) })
            {
                var all = m1.Positions.Concat(m4.Positions).ToArray();
                var pad = 4 / Ppt;
                var f = (all.Min(p => At(p, u)) - pad, all.Max(p => At(p, u)) + pad, all.Min(p => At(p, frame.Up)) - pad, all.Max(p => At(p, frame.Up)) + pad);
                var a1 = HeldMask.Measure(HeldMask.Open2x2(HeldArchetypesPoleLimbedBoardBuildTests.Raster(m1, Ppt, u, frame.Up, f)), Ppt).Area;
                var a4 = HeldMask.Measure(HeldMask.Open2x2(HeldArchetypesPoleLimbedBoardBuildTests.Raster(m4, Ppt, u, frame.Up, f)), Ppt).Area;
                var ratio = a4 / a1;
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"[it7] S6 {type} {view}: T1 {a1:0.0000} T4 {a4:0.0000} tiles^2, ratio {ratio:0.0000} (cap {AreaCap})"));
                if (ratio > AreaCap) problems.Add(string.Create(CultureInfo.InvariantCulture, $"{type} {view}: T4/T1 area {ratio:0.0000} over {AreaCap}"));
            }
        });
        foreach (var l in lines.OrderBy(x => x, StringComparer.Ordinal)) output.WriteLine(l);
        foreach (var p in problems.OrderBy(x => x, StringComparer.Ordinal)) output.WriteLine("  " + p);
        Assert.True(problems.IsEmpty, string.Join("\n", problems.OrderBy(x => x, StringComparer.Ordinal)));
    }
    // ---- the loom drill, built ------------------------------------------------------------------------------------

    [Fact]
    public void TheLoomBuildsAndStandsFromRowsAlone()
    {
        var rows = JsonNode.Parse(LoomRows())!.AsObject();
        var weapons = CatalogWithStationRows(rows["weapon-parts-station.json"]!.AsObject());
        var (shipped, _) = StationLooksConfig.Load(Env.Root);
        // The drill's footprint row, read as the row it is (the table's own merge is the composer half's).
        var fj = rows["station-looks.json"]!["templates"]!["loom"]!["footprint"]!;
        var fp = new StationFootprint(fj["width"]!.GetValue<double>(), fj["depth"]!.GetValue<double>(), fj["height"]!.GetValue<double>());
        var frame = shipped!.Frame;
        var problems = new List<string>();
        for (var t = 1; t <= 4; t++)
        {
            var spec = HeldGrammar.Compose(new HeldKey("loom", "loom", HeldGrammar.GripSpanOne, t, "", "", "iron", 0, false), weapons, HeldBuildKit.Details, Env.Rows, HeldBuildKit.Palette);
            var m = HeldBuilder.Build(spec, weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null, HeldBuildKit.Palette, HeldBuildKit.Muted);
            var seats = HeldBuilder.Seats(spec, weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, "", HeldBuildKit.Palette, HeldBuildKit.Muted);
            var p = m.Lod0.Core.Positions;
            var half = new double[3];
            half[frame.Side] = fp.Width / 2;
            half[frame.Front] = fp.Depth / 2;
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"[it7] loom T{t}: LOD0 {p.Length} vertices, {spec.Notices.Count + m.Notices.Count} notices, {seats.Seats.Count} seats, {seats.Problems.Count} seat problems; up {p.Min(q => At(q, frame.Up)):0.0000}..{p.Max(q => At(q, frame.Up)):0.0000} of {fp.Height}; side +-{p.Max(q => Math.Abs(At(q, frame.Side))):0.0000} of {half[frame.Side]}; front +-{p.Max(q => Math.Abs(At(q, frame.Front))):0.0000} of {half[frame.Front]}"));
            problems.AddRange(spec.Notices.Concat(m.Notices).Concat(seats.Problems).Select(n => $"T{t}: {n}"));
            if (p.Min(q => At(q, frame.Up)) < -FootprintTolerance || p.Max(q => At(q, frame.Up)) > fp.Height + FootprintTolerance) problems.Add($"T{t}: up outside its footprint");
            foreach (var a in new[] { frame.Side, frame.Front })
                if (p.Max(q => Math.Abs(At(q, a))) > half[a] + FootprintTolerance) problems.Add($"T{t}: axis {"xyz"[a]} outside its footprint");
        }
        foreach (var p in problems) output.WriteLine("  " + p);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>The shipped weapon-models.json and weapon-parts-*.json with the drill's rows ADDED to
    /// weapon-parts-station.json, through the real loaders (the composer half's helper, typed again here: the two test
    /// assemblies do not reference each other).</summary>
    private static WeaponModelsCatalog CatalogWithStationRows(JsonObject add)
    {
        var defs = Path.Combine(Env.Root, "Definitions.JSON");
        var files = new List<WeaponPartsFile>();
        var notices = new List<string>();
        foreach (var path in Directory.GetFiles(defs, WeaponPartsConfig.FileGlob).OrderBy(p => Path.GetFileName(p), StringComparer.Ordinal))
        {
            var name = Path.GetFileName(path);
            var j = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            if (name == "weapon-parts-station.json")
                foreach (var (block, rowsNode) in add)
                    foreach (var (key, row) in rowsNode!.AsObject())
                    {
                        Assert.False(j[block]!.AsObject().ContainsKey(key), $"the drill would EDIT {block}.{key}, not add it");
                        j[block]![key] = row!.DeepClone();
                    }
            var (f, n) = WeaponPartsConfig.ParseFile(name, j.ToJsonString());
            files.Add(f);
            notices.AddRange(n);
        }
        var cat = WeaponModelsCatalog.Parse(File.ReadAllText(Path.Combine(defs, WeaponModelsCatalog.FileName)), new WeaponPartsConfig { Files = files, Notices = notices }, null);
        Assert.True(cat.GrammarAvailable, cat.GrammarWarning);
        return cat;
    }

    /// <summary>tests/Game1.Core.Tests/fixtures/stations/loom-rows.json (the drill's one file of rows).</summary>
    private static string LoomRows()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var p = Path.Combine(dir.FullName, "tests", "Game1.Core.Tests", "fixtures", "stations", "loom-rows.json");
            if (File.Exists(p)) return File.ReadAllText(p);
        }
        throw new FileNotFoundException("Game1.Core.Tests/fixtures/stations/loom-rows.json");
    }
}
