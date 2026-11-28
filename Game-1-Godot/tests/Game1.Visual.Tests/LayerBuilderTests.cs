using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// THE LAYERED BENCH (AR2a; spec 3.8, 5.13.1, 11.4.1): a layered look composed through the real Core composers from the
/// SHIPPED gear-layers.json and detail library and AR1a's toy outfits (tests/Game1.Core.Tests/fixtures/
/// gear-outfits-toy.json: spec 3.8.9's heavy chest literally, the heavy helmet, gauntlets, leggings and boots, the robes
/// chest and hood), installed in a scratch content root as the toy's own header says; each layer's placement written by
/// <see cref="Placement"/>, and built by LayerBuilder and PieceBuilder exactly as the layered path builds it.
///
/// WHY A PLACEMENT WRITER HERE. LookOutfit.LayerPlacementOf (AR1b, Core) clears a layer's stations when the stack under
/// it is round and writes stations only for shells, patches, cops and head shells, so the builder could not know what a
/// hauberk stands on when the arming coat under it is round, nor where a band, a lame stack or a hang stands (request
/// AR/2, scratchpad/w19/requests/AR/2.md). This writer is that request's contract, in the test, through the very Core
/// functions the writer calls (StrataPlacer.Stations, ThetaKeys, TClear): every station kept, and stations for every kind
/// that stands on what is under it. <see cref="LayerBuilderTests.WriterAgrees"/> (an Armor=Gate case, green once ARfix2
/// lands the request) types the two equal.
/// </summary>
internal static class LayeredBench
{
    public static readonly Lazy<GearDetailsConfig> Details = new(() =>
    {
        var (cfg, warning, _) = GearDetailsConfig.Load(Env.Root);
        Assert.True(cfg is not null, $"gear-details.json did not load: {warning}");
        return cfg!;
    });

    /// <summary>AR1a's toy outfits file.</summary>
    public static string ToyOutfits => Path.Combine(BodyTestGates.GodotRoot, "tests", "Game1.Core.Tests", "fixtures", "gear-outfits-toy.json");

    private static readonly ConcurrentDictionary<string, GearLayersCatalog> Catalogs = new(StringComparer.Ordinal);

    /// <summary>
    /// A catalog over the shipped gear-layers.json and the given outfit files (each installed as
    /// <c>gear-outfits-&lt;name&gt;.json</c>, an open-family word, so it may outfit every slot; the shipped scaffold files
    /// are left out because they CLAIM every slot, and a slot claimed twice is dropped from both, RA fix 10) and fit
    /// files (<c>gear-fit-&lt;race&gt;.json</c>). Loaded with zero warnings and zero notices, or the case fails.
    /// <paramref name="layers"/>, when given, replaces the shipped gear-layers.json text: a fixture that moves one asset's
    /// row (C-4's child offset clear of its host) edits the ASSET, where the row lives, because an outfit's wear row may
    /// carry only placement keys and geometry overrides (D171) and refuses a parts list.
    /// </summary>
    public static GearLayersCatalog Catalog(IReadOnlyDictionary<string, string> outfits, IReadOnlyDictionary<string, string>? fits = null,
                                            string? layers = null)
    {
        var key = string.Join("|", outfits.OrderBy(k => k.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value))
                  + "#" + string.Join("|", (fits ?? new Dictionary<string, string>()).OrderBy(k => k.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value))
                  + "#" + (layers ?? "");
        return Catalogs.GetOrAdd(key, _ =>
        {
            var root = Path.Combine(Path.GetTempPath(), "ar2a-bench-" + Guid.NewGuid().ToString("N"));
            var defs = Path.Combine(root, "Definitions.JSON");
            Directory.CreateDirectory(defs);
            try
            {
                if (layers is null) File.Copy(Path.Combine(Env.Root, "Definitions.JSON", GearLayersConfig.LayersFile), Path.Combine(defs, GearLayersConfig.LayersFile));
                else File.WriteAllText(Path.Combine(defs, GearLayersConfig.LayersFile), layers);
                foreach (var (name, text) in outfits) File.WriteAllText(Path.Combine(defs, $"{GearLayersConfig.OutfitsPrefix}{name}.json"), text);
                foreach (var (race, text) in fits ?? new Dictionary<string, string>())
                    File.WriteAllText(Path.Combine(defs, $"{GearLayersConfig.FitPrefix}{race}.json"), text);
                var (config, warning, notices) = GearLayersConfig.Load(root);
                Assert.True(config is not null, $"the bench's layered config did not load: {warning}");
                Assert.True(warning is null, warning);
                Assert.True(notices.Count == 0, string.Join("\n", notices));
                var (catalog, more) = GearLayersCatalog.Create(config!, PeopleShipped.Catalog.Value, Details.Value);
                Assert.True(more.Count == 0, string.Join("\n", more));
                return catalog;
            }
            finally
            {
                Directory.Delete(root, recursive: true);
            }
        });
    }

    /// <summary>The toy outfits' catalog.</summary>
    public static GearLayersCatalog Toy => Catalog(new Dictionary<string, string> { ["toy"] = File.ReadAllText(ToyOutfits) });

    /// <summary>The shipped context on the layered path over a catalog.</summary>
    public static LookContext Ctx(GearLayersCatalog catalog)
        => PeopleShipped.Context.Value.WithPaths(GearPathMode.Layered, HeldPathMode.Legacy, Details.Value, catalog);

    /// <summary>D66's preview item of a slot's outfit at a tier.</summary>
    public static EquipmentItem Preview(string slot, string outfit, int tier, string material)
        => new()
        {
            ItemId = $"preview:{slot}:{outfit}:{tier}:{material}", Name = "Preview", Tier = tier, Rarity = "common", Slot = slot,
            Subtype = outfit, ItemType = "armor", Tags = new List<string>(),
        };

    /// <summary>One slot's outfit composed through GearLayers.Compose on Planoman.</summary>
    public static LayeredOutfit Compose(GearLayersCatalog catalog, string slot, string outfit, int tier, string material = "iron", string race = KitCatalog.Planoman)
    {
        var o = GearLayers.Compose(Preview(slot, outfit, tier, material), slot, outfit, tier, -1, material, race, Ctx(catalog));
        return o;
    }

    /// <summary>The toy heavy figure head to toe at a tier.</summary>
    public static LayeredLook HeavyLook(int tier, string material = "iron")
    {
        var c = Toy;
        return GearLayers.Resolve(new[] { "chestplate", "helmet", "gauntlets", "leggings", "boots" }.Select(s => Compose(c, s, "heavy", tier, material)), c.Config);
    }

    /// <summary>
    /// THE PLACEMENT, AS REQUEST AR/2 ASKS THE WRITER TO WRITE IT: every station of a shell, patch, cop, head shell, band
    /// and lame stack kept (StrataPlacer.Stations, each key the asset's effective t over the ENVELOPE of what is under it,
    /// <see cref="EnvelopeKeys"/>), a round stack included; a hang's one station on its hanger's part at the hanger's lower
    /// edge, its keys the t UNDER the hang there (TClear at the hang's ord and ply: the stack and, request AR/3, the proud face
    /// detail of what lies under it, as every key below reads it); a strap's and a drape's stations at every
    /// point the builder seats it at (StrataPlacer.SeatStations, ARfix2: the seats are the builder's own reading, ported to
    /// Core and pinned to it by PlacementWriterTests, so the bench reads the one port rather than a third copy; the toy's
    /// flank straps then lie on the cuirass, never buried at skin level); the hinges as <see cref="HingeOffset"/> writes them
    /// (D72's rule plus request AR/4's lower-hang term); the hem parts and detail hash as LookOutfit writes them.
    /// <paramref name="envelope"/> false writes the literal keys (StrataPlacer.ThetaKeys: the stack AT each key), the
    /// fixture that shows why the envelope is the contract; <paramref name="lowerHangs"/> false writes the hinges blind
    /// to the hangs under the hang (LookOutfit's rule today), the fixture of request AR/4.
    /// </summary>
    public static LayerPlacement Placement(LayeredLook look, LayerInstance inst, GearLayersConfig cfg, double hangLift = 0,
                                           bool envelope = true, bool lowerHangs = true)
    {
        var stations = new List<ThetaStation>();
        if (inst.Kind is "shell" or "patch" or "cop" or "headShell" or "band" or "lames")
            foreach (var g in StrataPlacer.Stations(inst, cfg).GroupBy(x => x.Part, StringComparer.Ordinal))
            {
                var ss = g.Select(x => x.S).ToList();
                var blob = inst.Cover.Any(c => c.Part == g.Key && c.Blob);
                var grid = new Dictionary<(double, double), double>();
                for (var i = 0; i < ss.Count; i++)
                    stations.Add(new ThetaStation(g.Key, ss[i], envelope
                        ? EnvelopeKeys(look, inst, g.Key, ss[i], i > 0 ? ss[i - 1] : ss[i], i + 1 < ss.Count ? ss[i + 1] : ss[i], blob, cfg, grid)
                        : StrataPlacer.ThetaKeys(look, inst, g.Key, ss[i], cfg)));
            }
        if (inst.Kind == "hang" && Hanger(look, inst) is { } edge)
        {
            var step = cfg.Layering.Sector.ThetaStepDeg;
            var keys = Enumerable.Range(0, (int)Math.Round(360 / step))
                .Select(k => (k * step, StrataPlacer.TClear(look, edge.Part, edge.S, k * step, inst.Ord, inst.Ply) + hangLift)).ToList();
            stations.Add(new ThetaStation(edge.Part, edge.S, keys));
        }
        if (inst.Kind is "strap" or "drape") stations.AddRange(StrataPlacer.SeatStations(look, inst, cfg));
        var hinges = new List<(double, double)>();
        if (inst.Kind == "hang" && inst.Params["sides"] is JsonArray sides)
            foreach (var node in sides)
            {
                var side = node!.GetValue<double>();
                hinges.Add((side, HingeOffset(look, inst, side, cfg, lowerHangs)));
            }
        var text = string.Join("\n", inst.Details.Select(ArmorSentence.CallText)) + "\n#\n" + string.Join("\n", inst.EdgeKit.Select(ArmorSentence.CallText));
        var raw = new LayerPlacement(stations, hinges, inst.HemParts.OrderBy(h => h, StringComparer.Ordinal).ToList(), LookHash.Fnv1a64(text));
        // Through the one text format (three decimals, D174), as the layered path reads it back.
        return LayerPlacement.Parse(raw.Format(), out var error) ?? throw new InvalidOperationException(error);
    }

    /// <summary>
    /// THE HINGE OFFSET of a hang's side (D72: the panel clears every bulge below its top; the placement's <c>Hinges</c>,
    /// keyed by the written side, which the builder reads by the side's 0-180 mirror): the largest t under the hang on
    /// the leg(s) the side faces over s 0-0.6, as LookOutfit writes it today, AND (request AR/4, raised by AR2a-fix from its
    /// pictures: the tassets hung inside the mail skirt) the outer reach of every LOWER hang's panel at a side within 45
    /// degrees of this one on the 0-180 key: that hang's own hinge offset (this rule again, so a skirt under a tasset
    /// under a tabard chains) plus its standoff, its thickness (0.004 at least, the builder's floor) and its hem's flare
    /// reach, length sin flare. The hem reach is an upper bound over the panel's height, so the upper hang clears the lower
    /// at its hem as well as at its top; the price, a hinge a little further out than the lower panel's reach at the
    /// upper's own top, is closed by the upper's tent walls (C-3). Core has every number here (the rows, and TClear), so
    /// LookOutfit.LayerPlacementOf can write the same.
    /// </summary>
    public static double HingeOffset(LayeredLook look, LayerInstance inst, double side, GearLayersConfig cfg, bool lowerHangs = true)
    {
        var a = ((side % 360) + 360) % 360;
        var legs = a < 1e-9 || Math.Abs(a - 180) < 1e-9 ? new[] { ("leg.R", a), ("leg.L", a) }
                 : a < 180 ? new[] { ("leg.R", a) } : new[] { ("leg.L", 360 - a) };
        var offset = 0.0;
        foreach (var (leg, theta) in legs)
            for (var s = 0.0; s <= 0.6 + 1e-9; s += cfg.Layering.Sector.SpanStep)
                offset = Math.Max(offset, StrataPlacer.TClear(look, leg, s, theta, inst.Ord, inst.Ply));
        if (!lowerHangs) return offset;
        var key = a > 180 ? 360 - a : a;
        foreach (var lower in look.Layers.Where(l => l.Kind == "hang" && l.PieceId != inst.PieceId
                                                     && (l.Ord < inst.Ord || l.Ord == inst.Ord && l.Ply < inst.Ply)))
            foreach (var node in lower.Params["sides"] as JsonArray ?? [])
            {
                if (LayerBuilder.Num(node) is not { } ls) continue;
                var la = ((ls % 360) + 360) % 360;
                var lkey = la > 180 ? 360 - la : la;
                if (Math.Abs(lkey - key) > 45) continue;
                var reach = HingeOffset(look, lower, ls, cfg)
                            + (LayerBuilder.SideKeyed(lower.Params["standoff"], lkey) ?? 0)
                            + Math.Max(LayerBuilder.SideKeyed(lower.Params["thick"], lkey) ?? 0.008, 0.004)
                            + (LayerBuilder.SideKeyed(lower.Params["length"], lkey) ?? 0.2)
                              * Math.Sin((LayerBuilder.SideKeyed(lower.Params["flare"], lkey) ?? 0) * Math.PI / 180);
                offset = Math.Max(offset, reach);
            }
        return offset;
    }

    /// <summary>
    /// THE ENVELOPE KEYS (request AR/2, item 5; AR2a's T95 footprint row): the key at (s, theta_k) is
    /// TEff(asset, s, theta_k, U), U the LARGEST clearance under the asset (StrataPlacer.TClear: the stack and the proud face
    /// detail of what lies under it, request AR/3) over the closed window from the neighbouring station
    /// below to the one above and from theta_(k-1) to theta_(k+1), sampled every 0.01 of s (both ends and just inside
    /// them) and every quarter key step of theta. WHY: PieceBuilder lays the keys onto its sections and the mesher
    /// interpolates linearly between them, so a key that reads the stack only AT itself lets the chord to its neighbour
    /// cut under a lower asset whose edge falls between the two: a robe's station at s 0.930, the front-only plate's
    /// half-open top end, read the arming coat (0.016), and the robe sank 0.015 INSIDE the plate over s 0.90-0.93; its
    /// key at 80 degrees read the coat beside a plate edge at 75. With both ends of every interval at least the window's
    /// largest t, the chord never dips under the stack; the price is a closed tent of at most one key step or one
    /// station past an edge, the drape of cloth off a plate rim (C-5 allows a closed tent; sky is never made). Only the
    /// stack term is enveloped: the asset's own delta keys, relief, dome and shape are read at the key itself, so a
    /// gambeson's roll or a cuirass's V is never smeared. A round stack's envelope is its literal key.
    /// </summary>
    public static IReadOnlyList<(double ThetaDeg, double T)> EnvelopeKeys(LayeredLook look, LayerInstance inst, string part, double s,
                                                                         double sBelow, double sAbove, bool blob, GearLayersConfig cfg,
                                                                         Dictionary<(double, double), double> grid)
    {
        var step = cfg.Layering.Sector.ThetaStepDeg;
        var n = (int)Math.Round(360 / step);
        var sSamples = new SortedSet<double> { sBelow, s, sAbove };
        for (var v = sBelow; v < sAbove; v += 0.01) sSamples.Add(Math.Round(v, 6));
        // Just inside each end: a cover cell is half-open, so a lower asset ending exactly at a station is read there.
        foreach (var v in new[] { sBelow, s, sAbove }) { sSamples.Add(v - 1e-6); sSamples.Add(v + 1e-6); }
        var sList = sSamples.Where(v => v >= sBelow - 1e-6 && v <= sAbove + 1e-6)
                            .Select(v => blob ? v : Math.Clamp(v, 0, 1 - 1e-6)).Distinct().ToList();
        double Under(double sv, double th)
        {
            var key = (sv, th);
            if (!grid.TryGetValue(key, out var u))
                grid[key] = u = StrataPlacer.TClear(look, part, sv, th, inst.Ord, inst.Ply);
            return u;
        }
        var keys = new List<(double, double)>(n);
        for (var k = 0; k < n; k++)
        {
            var theta = k * step;
            var u = 0.0;
            for (var q = -4; q <= 4; q++)
            {
                var th = ((theta + q * step / 4) % 360 + 360) % 360;
                foreach (var sv in sList) u = Math.Max(u, Under(sv, Math.Round(th, 6)));
            }
            keys.Add((theta, StrataPlacer.TEff(inst, part, s, theta, u)));
        }
        return keys;
    }

    /// <summary>The hanger of a hang as (part, canonical s of its lower edge): its named band's part and s less half its
    /// width (the belt's lower edge), or the lowest end of its named asset's coverage on its first part.</summary>
    public static (string Part, double S)? Hanger(LayeredLook look, LayerInstance inst)
    {
        if (inst.Params["hanger"] is not JsonValue hv || !hv.TryGetValue<string>(out var hanger)) return null;
        var id = hanger.Split(':')[0];
        var host = look.Layers.FirstOrDefault(l => l.AssetId == id || GearLayers.BaseOf(l.AssetId) == id);
        if (host is null) return null;
        if (host.Kind == "band" && host.Cover.Count > 0) return (host.Cover[0].Part, host.Cover[0].S0);
        var c = host.Cover.Where(x => double.IsFinite(x.S0)).OrderBy(x => x.S0).FirstOrDefault();
        return c is null ? null : (c.Part, c.S0);
    }

    /// <summary>One layer built: its forms (with its exposure-independent details), its field, its seat, its built pieces.</summary>
    public sealed record Built(LayerInstance Instance, LayerPlacement Placement, LayerForms Forms, DetailBuilder.Field Field,
                               DetailBuilder.ISeatSurface Seat, IReadOnlyList<PieceResult> Pieces, IReadOnlyList<string> Notices);

    public static readonly LayerBody Body = new(KitCatalog.Planoman, "standard", "round");

    /// <summary>
    /// Builds one layer of a look end to end (spec 5.13.1's steps 1-5) through the one layered meshing chain
    /// (LayeredMeshing.BuildAsset and BuildPiece, row W0, request AR4h-1), the very steps the headless probe and PeopleLab
    /// mesh, on the bench's Planoman at the bench's placement writer (<see cref="Placement"/>) unless one is given. WHY THE
    /// BENCH KEEPS ITS OWN PLACEMENT AND LOOK PIECE: they are what the bench tests the builder against (request AR/2's
    /// writer; one look piece per asset, as LookOutfit.Finish writes it), never part of the chain. The signature and
    /// <see cref="Built"/>'s members stay as they were: ArmorBudgetTests reaches this method by name with five arguments.
    /// </summary>
    public static Built Build(LayeredLook look, LayerInstance inst, GearLayersCatalog catalog, LayerPlacement? placement = null,
                              Func<LayerForms, LayerForms>? mutate = null)
    {
        var details = Details.Value;
        var place = placement ?? Placement(look, inst, catalog.Config);
        var a = LayeredMeshing.BuildAsset(inst, place, Body, PeopleShipped.Kit.Value, catalog, details, null, mutate);
        var look1 = new LookPiece(inst.PieceId, inst.Material, inst.Ord, "TORSO", inst.Surface, inst.EquipSlot, place.Format())
        {
            Tier = inst.Tier, Stratum = inst.Stratum, Ply = inst.Ply,
        };
        var pieces = a.Dressed.Pieces.Select(p => LayeredMeshing.BuildPiece(PeopleShipped.Builder.Value, Body, p, look1, false,
                                                                             (float)details.Levels.SharpDeg)).ToList();
        var notices = a.Forms.Notices.Concat(a.FieldNotices).Concat(pieces.SelectMany(p => p.Notices)).ToList();
        return new Built(inst, place, a.Dressed, a.Field, a.Seat, pieces, notices);
    }

    /// <summary>The signed MASS field of a set of recipes at rest (their union: the least distance), in PLAN units on
    /// both sides (BodyMesher.MassField reads and answers tiles; every recipe of one body has the build's one unit).</summary>
    public static Func<Vector3, float> Union(IEnumerable<BodyRecipe> recipes)
    {
        var cfg = PeopleShipped.Config.Value;
        var list = recipes.ToList();
        var fields = list.Select(r => (F: BodyMesher.MassField(r, cfg, false), U: r.Unit)).ToList();
        return p =>
        {
            var best = float.MaxValue;
            foreach (var (f, u) in fields) best = Math.Min(best, f(p * u) / u);
            return best;
        };
    }

    /// <summary>The base body at rest.</summary>
    public static BodyRecipe BaseBody => PeopleShipped.Kit.Value.BaseRecipe(Body.Race, Body.Build, Body.Head);

    /// <summary>
    /// Along a ray from <paramref name="origin"/> (an axis point, inside the body) in <paramref name="dir"/>: the FIRST point
    /// the field goes inside (0 when the ray starts inside) and the first point after it where it comes out again - the
    /// surface nearest the axis on that side, so an arm hanging beside the torso, which the ray would meet further out, is
    /// never read as the torso's stack. NaN where the ray never enters, or never leaves. Bracketed bisection at 1e-5.
    /// </summary>
    public static (double Outer, double FirstIn) Ray(Func<Vector3, float> field, Vector3 origin, Vector3 dir, double maxR = 0.6, double step = 0.0015)
    {
        double outer = double.NaN, firstIn = double.NaN;
        var prev = field(origin);
        if (prev < 0) firstIn = 0;
        for (var r = step; r <= maxR; r += step)
        {
            var v = field(origin + dir * (float)r);
            if (prev >= 0 && v < 0 && double.IsNaN(firstIn)) firstIn = Bisect(field, origin, dir, r - step, r);
            if (prev < 0 && v >= 0 && !double.IsNaN(firstIn))
            {
                outer = Bisect(field, origin, dir, r - step, r);
                break;
            }
            prev = v;
        }
        return (outer, firstIn);
    }

    private static double Bisect(Func<Vector3, float> f, Vector3 o, Vector3 d, double a, double b)
    {
        var fa = f(o + d * (float)a);
        for (var i = 0; i < 30; i++)
        {
            var m = (a + b) / 2;
            var fm = f(o + d * (float)m);
            if (Math.Sign(fm) == Math.Sign(fa)) { a = m; fa = fm; } else b = m;
        }
        return (a + b) / 2;
    }

    /// <summary>The axis point and body-theta direction of a canonical (part, s, theta) on the bench's body.</summary>
    public static (Vector3 Origin, Vector3 Dir) Axis(string part, double s, double theta)
    {
        var kit = PeopleShipped.Kit.Value;
        var geo = LayerGeometry.Base(kit, Body.Race, Body.Build, Body.Head);
        var canon = LayerGeometry.Canon(kit, Body.Race, Body.Build, Body.Head);
        var sb = LayerGeometry.BodyS(canon, part, s);
        return (geo.Centre(part, sb), LayerGeometry.Dir(geo, part, sb, theta));
    }
}

/// <summary>
/// THE LAYER BUILDER (AR2a; spec 3.8.3, 3.8.4, 5.13.1, D174, D175, D177): the nine layer kinds made into kit forms and built
/// by the unchanged PieceBuilder and mesher, and the anchors AssetField publishes from them. Each case names the defect it
/// would catch.
/// </summary>
public class LayerBuilderTests
{
    private readonly ITestOutputHelper _out;

    public LayerBuilderTests(ITestOutputHelper output) => _out = output;

    private static readonly Lazy<LayeredScene> Heavy2 = new(() => new LayeredScene(LayeredBench.HeavyLook(2), LayeredBench.Toy));

    /// <summary>Every layer of the toy heavy figure, at every tier, builds with no invalid piece and meshes at LOD0: a
    /// layer kind with no builder, a form PieceBuilder cannot expand or a part the mesher drops would be a piece that is
    /// the marked placeholder or draws nothing.
    /// <para>THE DRAWN SURFACE (row W2, request W2-3, review2 N-S2-15; 2026-11-27). A layer the conformal emitter draws
    /// (ConformalLayer.Routes: its kinds row names the conformal path, and it covers a loft) is asked at LOD0 on its DRAWN
    /// surface (LookAssembler.Conformal, the surface the lab, the probe and W1's gates draw), every other piece on the
    /// lattice as before. Why: row W2 retired the band's two-cell floor (request AR3-8), so the belt is built at its row's
    /// 0.0138 plan, a little over half a LOD0 lattice cell (0.0221), and its FORMED recipe falls between the lattice's rows
    /// (fact 120) while the drawn belt is present at every level. A routed layer's formed recipe is its logical layer, never
    /// what is drawn. The two-cell rule's job is this clause now: a routed asset with no drawn piece, or a drawn piece whose
    /// LOD0 holds no triangle, is red.</para></summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void EveryToyLayerBuildsAndMeshes(int tier)
    {
        var scene = tier == 2 ? Heavy2.Value : new LayeredScene(LayeredBench.HeavyLook(tier), LayeredBench.Toy);
        var cfg = PeopleShipped.Config.Value;
        // The same figure through the drawing path (ConformalLayerTests.Setup: the shipped layers with the toy outfits, the
        // steps PeopleLab and the probe take), at this tier; its conformal pieces by their formed piece's id.
        var setup = DrawnSetup.Value;
        var drawn = setup.BuildAll(KitCatalog.Planoman, HeavySlots.Select(x => (x, "heavy")).ToArray(), tier);
        var drawnOf = drawn.Conformal.Where(m => m.Layered?.Conformal is not null).ToLookup(m => m.Piece.PieceId, StringComparer.Ordinal);
        var geo = LayerGeometry.Base(setup.Kit, drawn.Look.Race, drawn.Look.Build, drawn.Look.Head);
        var problems = new List<string>();
        int routedAssets = 0, drawnPieces = 0, latticePieces = 0;
        foreach (var inst in scene.Look.Layers)
        {
            var b = scene.Built(inst);
            if (b.Pieces.Count == 0) problems.Add($"{inst.PieceId} ({inst.Kind}): built no piece");
            var routed = ConformalLayer.Routes(inst, geo, setup.Layers.Config);
            if (routed)
            {
                routedAssets++;
                if (!b.Pieces.Any(p => drawnOf.Contains(p.PieceId)))
                    problems.Add($"{inst.PieceId} ({inst.Kind}): routed to the conformal path, but no piece of it is drawn there");
            }
            foreach (var p in b.Pieces)
            {
                if (p.InvalidReason is { } why) problems.Add($"{p.PieceId}: invalid ({why})");
                if (routed && drawnOf.Contains(p.PieceId))
                {
                    drawnPieces++;
                    var tris = drawnOf[p.PieceId].Sum(m => m.LevelArrays(0).IndicesCcw.Length / 3);
                    if (tris == 0) problems.Add($"{p.PieceId}: its drawn surface holds no triangle at LOD0");
                    continue;
                }
                // Not drawn by the emitter (an unrouted kind, or a routed asset's edge module): the lattice clause.
                latticePieces++;
                var arrays = BodyMesher.Build(p.Recipe, cfg, 0, new ParallelOptions { MaxDegreeOfParallelism = 2 }, out _);
                if (arrays.Positions.Length == 0) problems.Add($"{p.PieceId}: meshes nothing at LOD0");
            }
            foreach (var n in b.Notices) _out.WriteLine($"{inst.PieceId}: {n}");
        }
        _out.WriteLine($"[w2toy] T{tier}: layers {scene.Look.Layers.Count}, routed {routedAssets} (pieces read on the drawn surface {drawnPieces}), pieces read on the lattice {latticePieces}; problems {problems.Count}");
        Assert.True(routedAssets > 0, "no toy layer routes to the conformal path: the drawn clause tested nothing");
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>The slots of LayeredBench.HeavyLook, the toy heavy figure head to toe.</summary>
    private static readonly string[] HeavySlots = { "chestplate", "helmet", "gauntlets", "leggings", "boots" };

    /// <summary>One drawing-path setup for the four tiers (its assembler caches the base body's levels).</summary>
    private static readonly Lazy<ConformalLayerTests.Setup> DrawnSetup = new(() => ConformalLayerTests.Setup.Create(new ParallelOptions { MaxDegreeOfParallelism = 4 }));

    /// <summary>
    /// D174's pass-through: a layered shell carries its theta keys in the layered grammar (canonical s, body theta) only
    /// where they vary, and PieceBuilder lays them onto the built loft's sections (its own s strictly rising in [0, 1], one
    /// key every <c>thetaStepDeg</c>); a round shell carries none, and a revision-3 shell never does (the legacy
    /// PieceBuilderTests run unedited beside these). The keyed case is the cop's dome (a crown peaking at the landmark: its
    /// t varies round the arm).
    /// </summary>
    [Fact]
    public void ThetaKeysPassThroughToTheLoftSections()
    {
        var scene = Heavy2.Value;
        var cop = scene.Built(scene.Layer("chestplate.heavy.cop.shoulder.R"));
        var shell = cop.Forms.Pieces.SelectMany(p => p.Forms).First(f => f.Kind == KitFormKind.Shell && f.Base == "arm.R");
        Assert.NotNull(shell.Json["thetaT"]);
        var loft = cop.Pieces.SelectMany(p => p.Recipe.Parts).OfType<LoftDef>().First(l => l.Id == shell.Id);
        Assert.NotNull(loft.ThetaT);
        Assert.All(loft.ThetaT!, sec => Assert.Equal(36, sec.Keys.Length));
        var ss = loft.ThetaT!.Select(x => x.S).ToList();
        Assert.True(ss.Zip(ss.Skip(1)).All(p => p.Second > p.First) && ss[0] >= 0 && ss[^1] <= 1, "thetaT sections are not strictly rising in the loft's own s");
        Assert.True(loft.ThetaT!.Max(sec => sec.Keys.Max(k => k.Dt)) > 0.01f, "the cop's dome reached the keys as no variation");
        // The arming coat, round over skin, carries none.
        var coat = scene.Built(scene.Layer("chestplate.heavy.soft.arming"));
        Assert.All(coat.Forms.Pieces.SelectMany(p => p.Forms).Where(f => f.Kind == KitFormKind.Shell), f => Assert.Null(f.Json["thetaT"]));
        Assert.All(coat.Pieces.SelectMany(p => p.Recipe.Parts).OfType<LoftDef>(), l => Assert.Null(l.ThetaT));
    }

    /// <summary>Fact 167: the fused field applies a subtract to every union part in its bounds, so a piece never holds two
    /// shells a fan could reach - an asset whose fans would reach another of its shells is one piece per part (each lame of
    /// the shoulder stack, open under the arm, its own piece), and every fan of a piece carves a shell of that piece.</summary>
    [Fact]
    public void AFanCarvesOnlyItsOwnShell()
    {
        var scene = Heavy2.Value;
        foreach (var inst in scene.Look.Layers)
        {
            var b = scene.Built(inst);
            foreach (var p in b.Forms.Pieces)
            {
                var shells = p.Forms.Where(f => f.Kind == KitFormKind.Shell).ToList();
                var fans = p.Forms.Where(f => f.Kind == KitFormKind.Cut).ToList();
                if (fans.Count == 0) continue;
                Assert.All(fans, f => Assert.Contains(shells, s => s.Id == f.CutIn));
                // Two shells in a piece with fans are one shell at two level masks (D175's copies), never two shells.
                Assert.True(shells.Select(s => s.Base).Distinct().Count() == 1, $"{p.Id}: fans beside shells of {string.Join(", ", shells.Select(s => s.Base).Distinct())}");
            }
        }
        var lames = scene.Built(scene.Layer("chestplate.heavy.lames.shoulder.R"));
        Assert.Equal(TierQuality.Count(1, 2, LayeredBench.Details.Value), lames.Forms.Pieces.Count);
        Assert.All(lames.Forms.Pieces, p => Assert.Contains("/", p.Id));
    }

    /// <summary>What every placed asset publishes (spec 3.8.4), classified by the Foundation's one rule: the cuirass's
    /// bottom boundary is the hem (its HemParts), its two armholes are each ONE armhole edge (the chained sides and sill of
    /// the axilla opening), its neck edges upper; a cop's rim and a lame's lower edges are lower (RA fix 3); a lame stack
    /// publishes its seams; every name is unique; Traces carries exactly the field's edges; EdgeLines keeps at most the chart's cap and names what it drops.</summary>
    [Fact]
    public void TheFieldPublishesClassifiedUniqueAnchors()
    {
        var scene = Heavy2.Value;
        var cuirass = scene.Built(scene.Layer("chestplate.heavy.rigid.cuirass")).Field;
        string[] Edges(DetailBuilder.Field f) => f.Anchors.Where(a => a.Kind == GearGrammar.AnchorKind.Edge).Select(a => a.Name).ToArray();
        Assert.Equal(new[] { "armhole.0", "armhole.1", "hem", "upper.0", "upper.1" }, Edges(cuirass).OrderBy(x => x, StringComparer.Ordinal).ToArray());
        Assert.Contains(cuirass.Anchors, a => a.Kind == GearGrammar.AnchorKind.Point && a.Name == "sternum");
        Assert.Contains("lower", Edges(scene.Built(scene.Layer("chestplate.heavy.cop.shoulder.R")).Field));
        var fauld = scene.Built(scene.Layer("chestplate.heavy.rigid.fauld")).Field;
        Assert.Equal(new[] { "lower.0", "lower.1", "lower.2", "upper" }, Edges(fauld));
        // A lame stack publishes its seams like every asset (spec 3.8.4), so the fauld's side and back can be laced,
        // riveted or strapped (T56).
        Assert.Equal(new[] { "back", "closure", "side.L", "side.R" },
                     fauld.Anchors.Where(a => a.Kind == GearGrammar.AnchorKind.Seam).Select(a => a.Name).OrderBy(x => x, StringComparer.Ordinal).ToArray());
        foreach (var inst in scene.Look.Layers)
        {
            var f = scene.Built(inst).Field;
            var names = f.Anchors.Select(a => DetailBuilder.FullName(a)).ToList();
            Assert.True(names.Count == names.Distinct(StringComparer.Ordinal).Count(), $"{inst.PieceId}: a name is published twice ({string.Join(" ", names)})");
            var traces = AssetField.Traces(f);
            Assert.Equal(Edges(f), traces.Select(t => t.Name));
            var (lines, notices) = AssetField.EdgeLines(f);
            Assert.True(lines.Count <= SurfaceChart.MaxEdgesPerAsset);
            if (Edges(f).Length > SurfaceChart.MaxEdgesPerAsset) Assert.Single(notices);
            else Assert.Empty(notices);
        }
        // The edge's samples run with the face on their left (F2b's convention): T x N points away from the face.
        var hem = cuirass.Anchors.Single(a => a.Name == "hem" && a.Kind == GearGrammar.AnchorKind.Edge);
        Assert.All(hem.Samples, x => Assert.True(DetailBuilder.Outward(x).Y < -0.5f, $"the hem's outward direction {DetailBuilder.Outward(x)} does not point down"));
    }

    /// <summary>D177: the exposure-dependent edge modules are their own pieces keyed by (asset recipe hash, edge, exposure)
    /// only - one per exposed edge whose kit places geometry, none for an edge not listed as exposed, and the key never moves
    /// with another slot - and the asset recipe hash moves with any form of the asset.</summary>
    [Fact]
    public void EdgeModulesAreKeyedByAssetEdgeAndExposure()
    {
        var scene = Heavy2.Value;
        var inst = scene.Layer("chestplate.heavy.rigid.cuirass");
        var b = scene.Built(inst);
        // W9 (request W9-2 item 2): an edge-module PIECE is an exposed edge's kit that places geometry, and the shipped
        // kit's rolls and rivets paint since W9; their relief form (DetailFixture.ReliefLib) is the case's vehicle.
        var details = DetailFixture.ReliefLib.Value;
        var some = LayerBuilder.EdgeModules(inst, b.Field, ["hem", "armhole.0"], b.Forms.RecipeHash, b.Seat, [], details);
        var none = LayerBuilder.EdgeModules(inst, b.Field, [], b.Forms.RecipeHash, b.Seat, [], details);
        Assert.Empty(none);
        Assert.NotEmpty(some);
        Assert.All(some, e => Assert.Equal(LayerBuilder.EdgeModuleKey(b.Forms.RecipeHash, e.Edge, true), e.Key));
        Assert.All(some, e => Assert.Contains(e.Edge, new[] { "hem", "armhole.0" }));
        Assert.NotEqual(LayerBuilder.EdgeModuleKey(1, "hem", true), LayerBuilder.EdgeModuleKey(1, "hem", false));
        Assert.NotEqual(LayerBuilder.EdgeModuleKey(1, "hem", true), LayerBuilder.EdgeModuleKey(2, "hem", true));
        // The same asset in a look with no helmet, gauntlets, leggings or boots: the same recipe hash, so the same edge keys.
        var c = LayeredBench.Toy;
        var other = GearLayers.Resolve([LayeredBench.Compose(c, "chestplate", "heavy", 2)], c.Config);
        var again = LayeredBench.Build(other, other.ByPiece(inst.PieceId)!, c);
        Assert.Equal(b.Forms.RecipeHash, again.Forms.RecipeHash);
        // The recipe hash is the forms': a one-key change of a form moves it. The form edited is the fresh build's above
        // (never the scene's cached one, which other cases read), so the one chain builds it (row W0: no case composes
        // LayerBuilder's steps by hand).
        var before = LayerBuilder.HashOf("x", again.Forms.Pieces);
        again.Forms.Pieces[0].Forms.First(f => f.Kind == KitFormKind.Shell).Json["t"]![0]![1] = 0.5;
        Assert.NotEqual(before, LayerBuilder.HashOf("x", again.Forms.Pieces));
    }

    /// <summary>Review-2 note N27 (RV4R2-84): a worn edge is classified among the TEN geometric classes of the grammar, never
    /// a class a held part kind declares. The ten are the grammar's thirteen less the three declared ones; a worn edge
    /// classified <c>rim</c> (or <c>blade</c>, <c>cartouche</c>, or a word outside the grammar) is a load error the publisher
    /// returns and drops; and every edge the toy heavy figure publishes is one of the ten.</summary>
    [Fact]
    public void AWornEdgeClassifiedRimIsALoadError()
    {
        Assert.Equal(10, AssetField.WornEdgeClasses.Count);
        Assert.Equal(GearGrammar.EdgeClasses.Count - GearGrammar.DeclaredEdgeClasses.Count, AssetField.WornEdgeClasses.Count);
        Assert.All(AssetField.WornEdgeClasses, c => Assert.Null(AssetField.WornEdgeClassError("x", c)));
        foreach (var held in GearGrammar.DeclaredEdgeClasses.Append("bevel"))
            Assert.Contains("load error", AssetField.WornEdgeClassError("chestplate.heavy.rigid.cuirass", held) ?? "", StringComparison.Ordinal);
        Assert.NotNull(AssetField.WornEdgeClassError("x", "rim"));
        var scene = Heavy2.Value;
        foreach (var inst in scene.Look.Layers)
        {
            var b = scene.Built(inst);
            Assert.DoesNotContain(b.Notices, n => n.Contains("review-2 note N27", StringComparison.Ordinal));
            Assert.All(b.Field.Anchors.Where(a => a.Kind == GearGrammar.AnchorKind.Edge),
                       a => Assert.Contains(DetailBuilder.EdgeClassOf(a), AssetField.WornEdgeClasses));
        }
    }

    /// <summary>
    /// REQUEST AR/2: LookOutfit.Finish's placement (LayerPlacementOf) agrees with the bench's writer, the contract the builder
    /// is tested against (every station kept; band, lame, hang, strap and drape stations; request AR/4's hinges). An
    /// Armor=Gate case (spec 14.1.2.8's rule for a running requester, RV4R2-86), red by design until the armor fix slot
    /// ARfix2 landed the request (the writer had cleared a round stack's stations and written none for bands, lames, hangs
    /// and straps), green since; SC-AR2 runs it as its close. PlacementWriterTests (ARfix2) holds the same agreement for
    /// every slot of the toy heavy figure at T1-T4.
    /// </summary>
    [Fact]
    [Trait(ArmorTestGates.Trait, ArmorTestGates.Gate)]
    public void WriterAgrees()
    {
        var c = LayeredBench.Toy;
        var ctx = LayeredBench.Ctx(c);
        var look = GearLook.For(LayeredBench.Preview("chestplate", "heavy", 2, "iron"), "chestplate", ctx);
        var finished = PeopleShipped.Finish(look.Pieces, "standard", ctx);
        foreach (var p in finished.Where(p => p.Source is not null))
            Assert.Equal(LayeredBench.Placement(p.Source!.Look!, p.Source.Instance, c.Config).Format(), p.Param);
    }

    /// <summary>
    /// The five armor emitters (DetailBuilder.Armor.cs; D172: a kind is behaviour, its variants rows): each is registered
    /// for its kind, and every variant row of gear-details.armor.json draws on a built asset's own anchors (the hauberk's
    /// cuff for the mail row edge and the fringe, its closure seam for the lace, its face for the quilt and the segments) at
    /// T4, with no miss notice - so a row the emitter cannot read would be the builder's one notice and a red case.
    /// </summary>
    [Fact]
    public void TheFiveArmorEmittersDrawEveryVariantRow()
    {
        var scene = Heavy2.Value;
        var details = LayeredBench.Details.Value;
        var hauberk = scene.Layer("chestplate.heavy.mail.hauberk");
        var b = scene.Built(hauberk);
        var placed = AssetField.Placed(hauberk, b.Field, b.Seat, [], AssetField.MaterialFamilyOf(hauberk, details), "", true, 1f) with { Tier = 4 };
        foreach (var kind in GearGrammar.ModuleKinds.Where(k => k.StartsWith(GearGrammar.ArmorPrefix, StringComparison.Ordinal)))
        {
            Assert.NotNull(DetailBuilder.Emitters.Get(kind));
            var row = details.Modules[kind];
            var at = row.Bind.Contains(GearGrammar.AnchorKind.Seam) ? "seam.closure"
                   : row.Bind.Contains(GearGrammar.AnchorKind.Face) ? "face.outer" : "edge.cuff";
            foreach (var variant in row.VariantWords)
            {
                var call = new DetailCall(kind, variant, hauberk.PieceId, at, 1, new System.Text.Json.Nodes.JsonObject());
                var o = DetailBuilder.Build(placed, [call], details, null);
                _out.WriteLine($"{kind}.{variant} at {at}: {o.Instances.Count} instances, {o.Parts.Count} parts, {o.Ink.Count} ink; {string.Join(" | ", o.Notices)}");
                Assert.True(o.Instances.Count > 0, $"{kind}.{variant}: no instance placed at {at}");
                Assert.True(o.Parts.Count + o.Ink.Count > 0, $"{kind}.{variant}: its emitter drew nothing");
                Assert.DoesNotContain(o.Notices, n => n.Contains("drew nothing", StringComparison.Ordinal) || n.Contains("no emitter", StringComparison.Ordinal));
            }
        }
    }

    /// <summary>Review 2b (RV4R2-50, note N16): an asset's surface field pattern is ONE full-chart record per drawing
    /// (InkRegions.FieldEverywhere: everywhere, wrap 0), its family's ladder at its tier; two assets of one family and tier
    /// write the identical record (so the look's table merges them), and the mail stratum reads the mail ladder whatever its
    /// metal.</summary>
    [Fact]
    public void TheSurfaceFieldIsOneFullChartRecordPerDrawing()
    {
        var scene = Heavy2.Value;
        var details = LayeredBench.Details.Value;
        var notices = new List<string>();
        var hauberk = AssetField.SurfaceRecord(scene.Layer("chestplate.heavy.mail.hauberk"), details, notices);
        var chausses = AssetField.SurfaceRecord(scene.Layer("leggings.heavy.mail.chausses.R"), details, notices);
        var cuirass = AssetField.SurfaceRecord(scene.Layer("chestplate.heavy.rigid.cuirass"), details, notices);
        Assert.Empty(notices);
        Assert.NotNull(hauberk);
        Assert.True(InkRegions.IsEverywhere(hauberk!) && InkRegions.IsFieldPattern(hauberk!), "the hauberk's surface is not a full-chart field record");
        Assert.Equal(hauberk, chausses);
        Assert.Equal(details.Surfaces["mail"][1], hauberk!.PatternOrMotif);
        Assert.Equal(details.Surfaces["metal"][1], cuirass!.PatternOrMotif);
    }
}

/// <summary>
/// ROW W0, ONE LAYERED MESHING CHAIN (second-pass plan, request AR4h-1; beside the bench it rebuilt): the bench, the
/// headless probe, PeopleLab and T82 all build layered assets through <see cref="LayeredMeshing"/>, and its edge kits take
/// the people's gear scale. Each case names the defect it would catch; every threshold here was fixed before anything was
/// measured.
/// </summary>
public class LayeredMeshingTests
{
    private readonly ITestOutputHelper _out;

    public LayeredMeshingTests(ITestOutputHelper output) => _out = output;

    // ---- the search: the chain is composed in LayeredMeshing only ---------------------------------------------------

    /// <summary>The chain's steps that only LayeredMeshing may call: the forms, the published field, the dressing and
    /// one edge's kit. A second file calling any of them is composing the chain again.</summary>
    private static readonly string[] OnlyInTheChain =
        { "LayerBuilder.BuildForms(", "AssetField.Derive(", "LayerBuilder.Dress(", "LayerBuilder.EdgeKit(" };

    /// <summary>An asset's own detail build (the chain's step 3 written by hand: DetailBuilder.Build on an asset's
    /// <c>.Details</c>) and a hand-picked edge kit (the edge-kit half written by hand: an asset's <c>EdgeKit.Where(</c>).</summary>
    private static readonly (string Step, Regex Pattern)[] HalfCopies =
    {
        ("asset details by hand", new Regex(@"DetailBuilder\.Build\(\s*\w+\s*,\s*\w+\.Details\s*,", RegexOptions.CultureInvariant)),
        ("edge kit by hand", new Regex(@"\.EdgeKit\.Where\(", RegexOptions.CultureInvariant)),
    };

    /// <summary>A C# string literal on one line (regular, interpolated or verbatim, with its escapes).</summary>
    private static readonly Regex Literal = new(@"""(?:[^""\\]|\\.)*""", RegexOptions.CultureInvariant);

    /// <summary>Where the chain lives, and LayerBuilder.cs, which DEFINES the edge kit (its own EdgeKit.Where is the one
    /// selection every reader goes through).</summary>
    private const string Home = "scripts/people/LayeredMeshing.cs";
    private const string Definer = "scripts/people/LayerBuilder.cs";

    /// <summary>
    /// What outside the chain may still name a step, each with why. EdgeModules is the entry point a unit test reads on
    /// one bench asset (keys, tier elaboration), never a copy of the chain. The two CARRIED half copies are in files row
    /// W0 does not own; request W0-1 (w19/requests/W0-1.md) routes them onto LayeredMeshing. A file not listed that
    /// names a step is red.
    /// </summary>
    private static readonly Dictionary<string, string> Allowed = new(StringComparer.Ordinal)
    {
        ["LayerBuilder.EdgeModules( tests/Game1.Visual.Tests/LayerBuilderTests.cs"] = "the edge-module key case reads the entry point on one bench asset",
        ["LayerBuilder.EdgeModules( tests/Game1.Visual.Tests/TierLadderTests.cs"] = "the tier ladder reads the entry point on one bench asset",
        ["edge kit by hand tests/Game1.Visual.Tests/TierLadderTests.cs"] = "CARRIED: request W0-1 (TierLadderTests.EdgeAt rebuilds one edge's kit)",
        ["asset details by hand tests/Game1.Visual.Tests/ArmorBudgetTests.cs"] = "CARRIED: request W0-1 (TheToyFiguresRealRecordsFitTheTable rebuilds the asset details)",
    };

    /// <summary>Every call of a chain step in one source text, string literals, comment lines and trailing comments left
    /// out: (step, 1-based line).</summary>
    internal static List<(string Step, int Line)> StepsIn(string text)
    {
        var found = new List<(string, int)>();
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            // String literals first (this class's tables and fixtures name every step in quotes), then the comment: a
            // call is code, never text.
            var code = Literal.Replace(lines[i], "\"\"");
            var cut = code.IndexOf("//", StringComparison.Ordinal);
            if (cut >= 0) code = code[..cut];
            if (code.Trim().Length == 0) continue;
            foreach (var step in OnlyInTheChain.Append("LayerBuilder.EdgeModules("))
                if (code.Contains(step, StringComparison.Ordinal)) found.Add((step, i + 1));
            foreach (var (step, pattern) in HalfCopies)
                if (pattern.IsMatch(code)) found.Add((step, i + 1));
        }
        return found;
    }

    /// <summary>The search's own control, run every time before the tree is read: a synthetic file holding a copy of the
    /// chain (forms, field, dressing, asset details by hand, an edge kit by hand) is found at every step, and the same
    /// calls in comments or in string literals are not, so a search that went blind could never pass the tree.</summary>
    [Fact]
    public void TheSearchFindsACopyAndIgnoresComments()
    {
        var copy = string.Join("\n", new[]
        {
            "var forms = LayerBuilder" + ".BuildForms(inst, place, body, kit, layers, details);",
            "var (field, n) = AssetField" + ".Derive(inst, forms, body, kit, layers);",
            "var own = DetailBuilder" + ".Build(placed, inst.Details, details, null);",
            "var dressed = LayerBuilder" + ".Dress(forms, own);",
            "var calls = inst.EdgeKit" + ".Where(c => true).ToList();",
            "foreach (var e in LayerBuilder" + ".EdgeModules(inst, field, exposed, h, seat, k, details)) { }",
        }) + "\n";
        var steps = StepsIn(copy).Select(s => s.Step).ToList();
        Assert.Equal(new[] { "LayerBuilder.BuildForms(", "AssetField.Derive(", "asset details by hand", "LayerBuilder.Dress(", "edge kit by hand", "LayerBuilder.EdgeModules(" }, steps);
        var commented = string.Join("\n", copy.Split('\n').Select(l => "/// " + l)) + "\nvar x = 1; // LayerBuilder" + ".Dress(forms, own);\n";
        Assert.Empty(StepsIn(commented));
        Assert.Empty(StepsIn("var s = \"LayerBuilder" + ".BuildForms(\"; var t = $\"x {y} AssetField" + ".Derive(\";\n"));
    }

    /// <summary>
    /// THE DONE-WHEN'S SEARCH (row W0): over every C# file of the Godot project (scripts, src, tests; bin and obj left out),
    /// the chain's own steps (BuildForms, Derive, Dress, EdgeKit) are called in LayeredMeshing.cs only, and every other
    /// call of a step (EdgeModules, an asset's details or an edge kit built by hand) is a listed, reasoned exception. The
    /// defect it catches: a fourth copy of the chain, or one of the deleted copies coming back.
    /// </summary>
    [Fact]
    public void TheChainIsComposedInLayeredMeshingOnly()
    {
        var root = BodyTestGates.GodotRoot;
        var files = new[] { "scripts", "src", "tests" }
            .SelectMany(d => Directory.EnumerateFiles(Path.Combine(root, d), "*.cs", SearchOption.AllDirectories))
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .Where(f => !f.Split('/').Any(seg => seg is "bin" or "obj"))
            .OrderBy(f => f, StringComparer.Ordinal).ToList();
        Assert.Contains(Home, files);
        var bad = new List<string>();
        var homeSteps = new HashSet<string>(StringComparer.Ordinal);
        var carried = new List<string>();
        foreach (var f in files)
            foreach (var (step, line) in StepsIn(File.ReadAllText(Path.Combine(root, f))))
            {
                if (f == Home) { homeSteps.Add(step); continue; }
                if (f == Definer && step == "edge kit by hand") continue;
                if (Allowed.TryGetValue($"{step} {f}", out var why))
                {
                    if (why.StartsWith("CARRIED", StringComparison.Ordinal)) carried.Add($"{f}:{line} {step} ({why})");
                    continue;
                }
                bad.Add($"{f}:{line} calls {step} outside LayeredMeshing");
            }
        foreach (var c in carried) _out.WriteLine($"[w0chain] carried {c}");
        _out.WriteLine($"[w0chain] files={files.Count} homeSteps={string.Join(",", homeSteps.OrderBy(s => s, StringComparer.Ordinal))} outside={bad.Count} carried={carried.Count}");
        // The chain really lives there: every step it owns, and the edge modules, are called in it.
        foreach (var step in OnlyInTheChain.Append("LayerBuilder.EdgeModules("))
            Assert.Contains(step, homeSteps);
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    // ---- the edge kits at the people's gear scale ---------------------------------------------------------------------

    /// <summary>The band fixed before measuring (row W0's done-when): within 1% of the gear-scale ratio.</summary>
    private const double RatioTolerance = 0.01;

    /// <summary>The toy heavy chest's cuirass on one people at a tier, built through the chain, and every rivet its
    /// exposed edges' kits placed (edge, size).</summary>
    private static (LayeredMeshing.Asset Asset, List<(string Edge, float Size)> Rivets) CuirassRivets(string race, int tier)
    {
        var c = LayeredBench.Toy;
        var kit = PeopleShipped.Kit.Value;
        var details = LayeredBench.Details.Value;
        var head = race == KitCatalog.Planoman ? LayeredBench.Body.Head : RaceTree.HeadsOf(kit.Catalog, race)[0];
        var look = GearLayers.Resolve([LayeredBench.Compose(c, "chestplate", "heavy", tier, "steel", race)], c.Config);
        var inst = look.Layers.Single(l => l.PieceId == "chestplate.heavy.rigid.cuirass");
        var a = LayeredMeshing.BuildAsset(inst, LayeredBench.Placement(look, inst, c.Config), new LayerBody(race, "standard", head), kit, c, details);
        var exposed = StrataPlacer.ExposedEdges(inst, look, AssetField.Traces(a.Field));
        var rivets = LayeredMeshing.EdgeKits(a, exposed, details)
            .SelectMany(k => k.Kit.Instances.Where(i => i.Module == "rivet").Select(i => (k.Edge, i.Size))).ToList();
        return (a, rivets);
    }

    private static double Median(IEnumerable<float> xs)
    {
        var s = xs.Select(x => (double)x).OrderBy(x => x).ToList();
        return s.Count == 0 ? double.NaN : s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
    }

    /// <summary>
    /// THE DONE-WHEN'S RIVET (row W0, request AR4h-1's note): the toy heavy cuirass's edge-kit rivets on a Nerrus are
    /// Planoman's times the Nerrus gear scale (humanoid-kit.json, 1.1), within 1%, on every edge both bodies expose, at
    /// every tier; a tier whose kit places no rim rivet on Planoman places none on the Nerrus either, and T4's does place
    /// them (so the ratio is read at least once). The defect it catches: an edge kit built at gear scale 1 on every
    /// people (LayerBuilder.EdgeModules' fixed 1f until W0), which leaves a Nerrus rim's rivets 1/1.1 the size of the
    /// rivets on its face.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void ANerrusEdgeKitRivetIsPlanomansTimesItsGearScale(int tier)
    {
        const string nerrus = "nerrus";
        var catalog = PeopleShipped.Kit.Value.Catalog;
        var want = LayeredMeshing.GearScaleOf(catalog, nerrus) / LayeredMeshing.GearScaleOf(catalog, KitCatalog.Planoman);
        Assert.Equal(1.1, want, 6);
        var (pa, plano) = CuirassRivets(KitCatalog.Planoman, tier);
        var (na, ner) = CuirassRivets(nerrus, tier);
        Assert.Equal(1f, pa.GearScale);
        Assert.Equal((float)want, na.GearScale);
        _out.WriteLine($"[w0rivet] t{tier} rim rivets planoman={plano.Count} nerrus={ner.Count}");
        Assert.Equal(plano.Count == 0, ner.Count == 0);
        if (tier == 4) Assert.NotEmpty(plano);
        if (plano.Count == 0) return;
        var edges = plano.Select(r => r.Edge).Intersect(ner.Select(r => r.Edge), StringComparer.Ordinal).OrderBy(e => e, StringComparer.Ordinal).ToList();
        Assert.NotEmpty(edges);
        foreach (var e in edges)
        {
            var p = Median(plano.Where(r => r.Edge == e).Select(r => r.Size));
            var n = Median(ner.Where(r => r.Edge == e).Select(r => r.Size));
            var ratio = n / p;
            _out.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"[w0rivet] t{tier} edge={e} planoman n={plano.Count(r => r.Edge == e)} median={p:0.000000} nerrus n={ner.Count(r => r.Edge == e)} median={n:0.000000} ratio={ratio:0.0000} want={want:0.0000} band={RatioTolerance:0.00}"));
            Assert.True(Math.Abs(ratio / want - 1) <= RatioTolerance, $"t{tier} {e}: Nerrus rivet {n:0.000000} / Planoman {p:0.000000} = {ratio:0.0000}, want {want:0.0000} within {RatioTolerance:P0}");
        }
        // One scale per asset: the edge kits read the very gear scale the asset's own details were placed at.
        var own = na.Own.Instances.Where(i => i.Module == "rivet").Select(i => i.Size).ToList();
        if (own.Count > 0)
            _out.WriteLine(string.Create(CultureInfo.InvariantCulture, $"[w0rivet] t{tier} nerrus own-detail rivets n={own.Count} median={Median(own):0.000000}"));
    }

    // ---- the lab's mesh list and the probe's line ---------------------------------------------------------------------

    /// <summary>
    /// THE DONE-WHEN'S HASH, IN PROCESS (row W0): a layered look meshed as PeopleLab meshes it (LayeredMeshing.MeshesOf
    /// with the LOD-H detail level, its surface inputs at LOD0 and LOD-H) and as the headless probe's layered list
    /// meshes it (the same call with no level) assembles to the SAME LOD0 bytes, the probe's <c>[peoplehash]</c> quantity
    /// (LookAssembler.Assemble at LOD0, BodyArrays.ComputeHash). Printed as
    /// <c>[w0labhash] &lt;probe name&gt; &lt;MeshKey&gt; &lt;lab hash&gt;</c> for the looks of the probe's list it composes the
    /// probe's way (PlayerLook.For on a D66 preview item, Planoman), so the checkpoint joins them to the probe's own
    /// lines across processes. The defect it catches: a lab path whose LOD0 differs from the probe's (an extra level or
    /// input changing the shared bytes), which would make every hash line a claim about pictures it does not describe.
    /// </summary>
    [Theory]
    [InlineData("chestplate", "heavy", 1)]
    [InlineData("chestplate", "heavy", 2)]
    public void TheLabsMeshListHashesAsTheProbesLine(string slot, string outfit, int tier)
    {
        var c = LayeredBench.Toy;
        var details = LayeredBench.Details.Value;
        var ctx = LayeredBench.Ctx(c);
        var eq = new EquipmentManager();
        var material = c.Config.Outfits[slot][outfit].BaseMaterial != "item" ? c.Config.Outfits[slot][outfit].BaseMaterial : "steel";
        eq.Slots[slot] = new EquipmentItem
        {
            ItemId = string.Create(CultureInfo.InvariantCulture, $"preview:{slot}:{outfit}:{tier}:{material}"),
            Name = string.Create(CultureInfo.InvariantCulture, $"Preview {outfit} (T{tier} {material})"),
            Tier = tier, Rarity = "common", Slot = slot, Defense = 0, ItemType = "armor", Subtype = outfit, Tags = new List<string>(),
        };
        var look = PlayerLook.For(eq, new PlayerLookState(null), ctx);
        var par = new ParallelOptions { MaxDegreeOfParallelism = 4 };
        var asm = new LookAssembler(PeopleShipped.Catalog.Value, PeopleShipped.Config.Value, PeopleShipped.Palette.Value, PeopleShipped.Npc.Value.Muted,
                                    ctx.Gear.SlotCodes, par) { Details = details, Layers = c.Config };
        var builder = PeopleShipped.Builder.Value;
        var kit = PeopleShipped.Kit.Value;
        var level = LevelVariant.For(GearGrammar.DetailLevel.LodH, details.Levels);
        ulong Lod0(LevelVariant? lv, out int meshes, out int assets)
        {
            var list = LayeredMeshing.MeshesOf(look, asm, builder, kit, c, details, lv, new List<string>(), out assets);
            meshes = list.Count;
            var b = asm.MeshBase(kit, look.Race, look.Build, look.Head);
            return asm.Assemble(look, b, list, 0).ComputeHash();
        }
        var lab = Lod0(level, out var labMeshes, out var labAssets);
        var probe = Lod0(null, out var probeMeshes, out var probeAssets);
        var name = $"layered.{slot}.{outfit}.t{tier}";
        _out.WriteLine($"[w0labhash] {name} {look.MeshKey:x16} {lab:x16} meshes={labMeshes} assets={labAssets}");
        _out.WriteLine($"[w0probehash] {name} {look.MeshKey:x16} {probe:x16} meshes={probeMeshes} assets={probeAssets}");
        Assert.True(labAssets > 0, $"{name}: no layered asset reached the chain");
        Assert.Equal(probeMeshes, labMeshes);
        Assert.Equal(probe, lab);
    }
}
