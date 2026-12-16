using System.Text.Json.Nodes;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// Row FX-2 (audit S1-027; request CT-6-2): THE SHIPPED JEWELLERY, DRAWN WHERE THE PLAYER CAN SEE IT, on every people.
/// <para>HISTORY. CT-6's framing gate found the layered amulet covering 0 px in every view on all five peoples and the
/// layered bracelet 0 px on Nerrus and Versyn (63 px on Solteria), while their legacy twins drew plainly. The pieces
/// composed and meshed; they meshed INSIDE the body. A ribbon (a strap or a drape) was seated on its own part's analytic
/// surface alone, and the collar's neck lies 0.02-0.06 plan units under the trapezius and the chest on every people, the
/// cuff's wrist up to 0.014 inside the hand blob. Nothing said so.</para>
/// <para>WHAT IS PINNED, through the game's own chain (<see cref="ShippedArmourBench.BuildItem"/>: PlayerLook.For,
/// LayeredMeshing.MeshesOf, LookAssembler.Conformal, LookAssembler.Assemble, on the shipped files), for every shipped
/// equipment item whose JSON <c>slot</c> is <c>accessory</c> (chosen by that field, never by an id), on all five peoples:
/// <list type="number">
/// <item>every ribbon point lies on or outside the drawn body, measured by a hull built HERE, independently of the
/// builder (the base recipe's own parts, baked and min-joined: the body without its join fillets, so it can only read a
/// buried point as shallower than it is, never a seated one as buried), and every archetype part hung on the ribbon (a
/// pendant, a bead) shows at least part of itself and rides its ribbon's own joint (so it stays on its cord once posed);</item>
/// <item>a band the hull finds inside the body is SAID by the build (fix guideline G4): red on the tree before FX-2,
/// where the amulet and the bracelet were buried and silent;</item>
/// <item>a drape's width is its row's width carried by its HOST'S OWN RADIUS on that people (the row's "sizes ... from its
/// host's own radius"), never by the people's gear scale.</item>
/// </list></para>
/// Deterministic: no RNG, no clock; items by id order, peoples in the lab lineup's order.
/// </summary>
public class JewelleryDrapeTests
{
    private readonly ITestOutputHelper _out;

    public JewelleryDrapeTests(ITestOutputHelper output) => _out = output;

    /// <summary>The ribbon path's built part id ends (LayerBuilder.Strap names its loft "&lt;piece&gt;.&lt;kind&gt;").</summary>
    private static readonly string[] RibbonEnds = [".drape", ".strap"];

    /// <summary>The width gate's tolerance: the built width is rounded to 6 decimals of a few thousandths (R6), so 1%
    /// holds a correct scale with room and fails a gear scale that is off its host by more (Arval's neck is 1.35 of
    /// Planoman's under a 1.26 gear scale, Solteria's 0.81 under 0.93).</summary>
    private const double WidthTolerance = 0.01;

    /// <summary>The game's own equipment files (the bench's), and the accessories among them by their JSON slot.</summary>
    private static readonly Lazy<IReadOnlyList<string>> Accessories = new(() =>
    {
        var db = new EquipmentDatabase();
        foreach (var f in new[] { "items-tools-1.JSON", "items-smithing-2.JSON" })
        {
            var p = Path.Combine(Env.Root, "items.JSON", f);
            if (File.Exists(p)) db.LoadFromFile(p);
        }
        return db.Items.Where(kv => kv.Value["slot"] is JsonValue v && v.TryGetValue<string>(out var s) && s == "accessory")
                       .Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();
    });

    /// <summary>The test's own hull of a people's base body: every Union part of its recipe baked at cell 0, min-joined.</summary>
    private sealed class TestHull
    {
        private readonly BodyGeometry.Shape[] _shapes;

        public TestHull(PieceBuilder.BaseGeometry geo)
            => _shapes = geo.Recipe.Parts.Where(p => p.Op == PartOp.Union).Select(p => BodyGeometry.Bake(p, geo.Splines, 0f, false)).ToArray();

        public float Distance(Vector3 p) => _shapes.Min(s => s.Distance(p));
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, TestHull> Hulls = new();

    private static (PieceBuilder.BaseGeometry Geo, TestHull Hull) BodyOf(LookRecipe look)
    {
        var geo = LayerGeometry.Base(PeopleShipped.Kit.Value, look.Race, look.Build, look.Head);
        return (geo, Hulls.GetOrAdd($"{look.Race}|{look.Build}|{look.Head}", _ => new TestHull(geo)));
    }

    /// <summary>Every shipped accessory on every people, built once through the game's chain.</summary>
    private static readonly Lazy<IReadOnlyList<ShippedArmourBench.Cell>> Cells = new(() =>
    {
        var (c, _, _) = ShippedArmourBench.Shipped.Value;
        var keys = Accessories.Value.SelectMany(item => ShippedArmourBench.Peoples.Select(race => (item, race))).ToList();
        var cells = new ShippedArmourBench.Cell[keys.Count];
        Parallel.For(0, keys.Count, new ParallelOptions { MaxDegreeOfParallelism = 6 },
                     i => cells[i] = ShippedArmourBench.BuildItem(c, "accessory", keys[i].item, keys[i].race));
        return cells;
    });

    private static IEnumerable<(ShippedArmourBench.Drawn Drawn, LoftDef Ribbon)> Ribbons(ShippedArmourBench.Cell cell)
        => cell.Meshes.SelectMany(d => d.Recipe.Parts.OfType<LoftDef>()
                                         .Where(l => RibbonEnds.Any(e => l.Id.EndsWith(e, StringComparison.Ordinal)))
                                         .Select(l => (d, l)));

    /// <summary>
    /// THE SHIPPED-CONTENT GATE (fix guideline G3; red before FX-2 on the amulet and the bracelet, every people): every
    /// shipped accessory builds with every piece drawn, every point of its ribbon lies no deeper in the body than half the
    /// ribbon's thickness (so its outer face shows), and every blob hung on it (a pendant, a bead) has its centre no deeper
    /// than its own thinnest radius (so part of it shows).
    /// </summary>
    [Fact]
    public void ShippedJewelleryLiesOnTheBodyOnEveryPeople()
    {
        Assert.NotEmpty(Accessories.Value);
        var problems = new List<string>();
        foreach (var cell in Cells.Value)
        {
            if (cell.Error is not null || cell.Look is null)
            {
                problems.Add($"{cell.Label}: not built: {cell.ErrorText}");
                continue;
            }
            foreach (var e in cell.Empty) problems.Add($"{cell.Label}: the worn piece {e} draws no vertex");
            // A builder notice on the jewellery (a child floating off its seat, a band inside the body, a host it cannot be
            // sized from) is a finding of its own (G4), printed and failed, never only counted.
            foreach (var n in cell.Notices.Concat(cell.Look.Notices).Where(n => n.StartsWith("[layers]", StringComparison.Ordinal)).Distinct(StringComparer.Ordinal))
            {
                _out.WriteLine($"[fx2] {cell.Label} notice: {n}");
                problems.Add($"{cell.Label}: {n}");
            }
            var (_, hull) = BodyOf(cell.Look);
            var ribbons = Ribbons(cell).ToList();
            if (ribbons.Count == 0) problems.Add($"{cell.Label}: no ribbon was drawn");
            foreach (var (d, r) in ribbons)
            {
                var half = r.Prof.Length > 0 ? r.Prof[0].A : 0;
                var depths = r.Ctrl.Select(p => hull.Distance(p)).ToList();
                var buried = depths.Count(f => f < -half);
                _out.WriteLine($"[fx2] {cell.Label} {r.Id}: {r.Ctrl.Length} points, body distance min {depths.Min():F4} max {depths.Max():F4}, half thickness {half:F4}, buried {buried}");
                if (buried > 0) problems.Add($"{cell.Label}: {buried} of {r.Ctrl.Length} points of {r.Id} lie deeper in the body than half its thickness (min {depths.Min():F4})");
                foreach (var b in d.Recipe.Parts.OfType<BlobDef>())
                {
                    var thin = Math.Min(b.Radii.X, Math.Min(b.Radii.Y, b.Radii.Z));
                    var f = hull.Distance(b.Center);
                    _out.WriteLine($"[fx2] {cell.Label} {b.Id}: centre body distance {f:F4}, thinnest radius {thin:F4}, rides {b.Rides} (ribbon {r.Rides})");
                    if (f <= -thin) problems.Add($"{cell.Label}: {b.Id} lies wholly inside the body (centre {f:F4}, radius {thin:F4})");
                    // Nothing floats once posed: a part hung on the ribbon rides the ribbon's own joint, or the posed figure
                    // carries it away from its cord (row FX-2's first bead rode spine.2 and hung in the air beside the hand).
                    if (b.Rides != r.Rides) problems.Add($"{cell.Label}: {b.Id} rides {b.Rides}, its ribbon {r.Id} rides {r.Rides}; posed, it leaves its cord");
                }
            }
        }
        foreach (var p in problems) _out.WriteLine($"[fx2] PROBLEM {p}");
        Assert.Empty(problems);
    }

    /// <summary>
    /// NO SILENT BAND (fix guideline G4; red before FX-2): wherever this test's own hull finds a ribbon point deeper in the
    /// body than half the ribbon's thickness, the build must have said that the band lies inside the body. Before FX-2 the
    /// buried amulet and bracelet were said by nothing; after it, no shipped band is buried, and the rule stands for the
    /// next one that is.
    /// </summary>
    [Fact]
    public void ABandInsideTheBodyIsSaid()
    {
        var silent = new List<string>();
        foreach (var cell in Cells.Value.Where(c => c.Look is not null))
        {
            var (_, hull) = BodyOf(cell.Look!);
            foreach (var (d, r) in Ribbons(cell))
            {
                var half = r.Prof.Length > 0 ? r.Prof[0].A : 0;
                if (!r.Ctrl.Any(p => hull.Distance(p) < -half)) continue;
                var said = cell.Notices.Concat(cell.Look!.Notices).Any(n => n.Contains(d.Piece.PieceId, StringComparison.Ordinal)
                                                                            && n.Contains("inside the body", StringComparison.Ordinal));
                _out.WriteLine($"[fx2] {cell.Label} {r.Id}: buried, {(said ? "said" : "SILENT")}");
                if (!said) silent.Add($"{cell.Label}: {r.Id} lies inside the body and no notice says so");
            }
        }
        Assert.Empty(silent);
    }

    /// <summary>
    /// A DRAPE SIZES FROM ITS HOST'S OWN RADIUS (the row's done-when; red before FX-2, which scaled by the people's gear
    /// scale): on every people, each shipped drape's built width over its first seat part's radius on that people equals
    /// its row's width over the row's reference radius (bulk.hostRadius of its host word), both radii by bulk.hostRadius's
    /// one rule (a loft's widest section's smaller radius, a blob's smallest radius).
    /// </summary>
    [Fact]
    public void ADrapeSizesFromItsHostsOwnRadius()
    {
        var cfg = ShippedArmourBench.Shipped.Value.Catalog.Config;
        var bulk = cfg.Bulk!;
        var problems = new List<string>();
        var read = 0;
        foreach (var cell in Cells.Value.Where(c => c.Look is not null))
        {
            var (geo, _) = BodyOf(cell.Look!);
            foreach (var (pieceId, layer) in cell.Look!.Pieces.Where(p => p.Source?.Instance is { Kind: "drape" })
                                                             .Select(p => (p.PieceId, p.Source!.Instance!)).Distinct())
            {
                var baseId = GearLayers.BaseOf(layer.AssetId);
                if (!bulk.Hosts.TryGetValue(baseId, out var word) && !bulk.Hosts.TryGetValue(layer.AssetId, out word))
                {
                    problems.Add($"{cell.Label}: {layer.AssetId} names no host word");
                    continue;
                }
                var rowWidth = LayerBuilder.Num(layer.Params["width"]) ?? double.NaN;
                var seatPart = (layer.Params["seats"] as JsonArray)?[0]?["part"]?.GetValue<string>();
                if (seatPart is null) continue;
                seatPart = seatPart.EndsWith(".X", StringComparison.Ordinal) ? seatPart[..^2] + (layer.AssetId.EndsWith(".L", StringComparison.Ordinal) ? ".L" : ".R") : seatPart;
                double radius = geo.Parts[seatPart] switch
                {
                    LoftDef l => l.Prof.Max(k => Math.Min(k.A, k.B)),
                    BlobDef b => Math.Min(b.Radii.X, Math.Min(b.Radii.Y, b.Radii.Z)),
                    _ => double.NaN,
                };
                var want = rowWidth * radius / bulk.HostRadius[word];
                foreach (var m in cell.Meshes.Where(m => m.Piece.PieceId == pieceId))
                    foreach (var r in m.Recipe.Parts.OfType<LoftDef>().Where(l => l.Id.EndsWith(".drape", StringComparison.Ordinal)))
                    {
                        var got = 2.0 * r.Prof[0].B;
                        var off = Math.Abs(got / want - 1);
                        read++;
                        _out.WriteLine($"[fx2] {cell.Label} {r.Id}: width {got:F6}, host {seatPart} r {radius:F4} (reference {word} {bulk.HostRadius[word]:F4}), wanted {want:F6}, off {off:P2}");
                        if (off > WidthTolerance) problems.Add($"{cell.Label}: {r.Id} is {got:F6} wide, its host's radius asks {want:F6} ({off:P2} off)");
                    }
            }
        }
        Assert.True(read > 0, "no shipped drape was read");
        Assert.Empty(problems);
    }

    /// <summary>
    /// THE GEAR-SCALE NOTICE ON A PLANTED ROW (review rv-S2.FX-2, finding 1; G4, red-able by construction): the shipped
    /// files with every drape archetype's <c>host</c> word taken out (its relative standoff written back as the plain
    /// number the shipped load resolves it to, so the row still loads). LayerBuilder.RibbonHostScale then has no host of
    /// bulk.hostRadius to size the drape from, so every shipped accessory, on every people, must SAY so (the notice names
    /// the piece) and draw at the people's gear scale (its row width times the canon's gear scale), never at a silent
    /// stand-in. Without this plant the notice was never seen to fire: every shipped drape names its host.
    /// </summary>
    [Fact]
    public void ADrapeWithNoHostWordIsSaidAndTakesTheGearScale()
    {
        var shipped = ShippedArmourBench.Shipped.Value.Catalog.Config;
        var layersText = File.ReadAllText(Path.Combine(Env.Root, "Definitions.JSON", GearLayersConfig.LayersFile));
        var planted = JsonNode.Parse(layersText)!.AsObject();
        var unhosted = new List<string>();
        foreach (var (id, node) in (JsonObject)planted["assets"]!)
        {
            if (node is not JsonObject a || a["kind"] is not JsonValue kv || kv.GetValue<string>() != "drape" || !a.Remove("host")) continue;
            if (a["standoff"] is JsonValue sv && sv.TryGetValue<string>(out _))
                a["standoff"] = shipped.Assets[id].Geometry["standoff"]!.GetValue<double>();
            unhosted.Add(id);
        }
        Assert.NotEmpty(unhosted);
        _out.WriteLine($"[fx2] plant: host word taken out of {string.Join(", ", unhosted)}");
        var (cfg, loadNotices) = LoadPlanted(planted.ToJsonString());
        foreach (var n in loadNotices.Where(n => unhosted.Any(u => n.Contains(u, StringComparison.Ordinal)))) _out.WriteLine($"[fx2] plant load notice: {n}");
        Assert.All(unhosted, id => Assert.True(cfg.Assets.ContainsKey(id), $"the planted {id} was refused at load"));
        var (catalog, _) = GearLayersCatalog.Create(cfg, PeopleShipped.Catalog.Value, LayeredBench.Details.Value, PeopleShipped.Context.Value.Gear);
        var problems = new List<string>();
        var read = 0;
        foreach (var item in Accessories.Value)
            foreach (var race in ShippedArmourBench.Peoples)
            {
                var worn = ShippedArmourBench.Item(item);
                var cell = ShippedArmourBench.Run(catalog, "accessory", item, (int)Math.Round(worn.Tier), race, () =>
                {
                    var eq = new EquipmentManager();
                    eq.Slots["accessory"] = worn;
                    return PlayerLook.For(eq, new PlayerLookState(null, race), ShippedArmourBench.Ctx(catalog));
                });
                if (cell.Look is null)
                {
                    problems.Add($"{cell.Label}: not built: {cell.ErrorText}");
                    continue;
                }
                var canon = LayerGeometry.Canon(PeopleShipped.Kit.Value, cell.Look.Race, cell.Look.Build, cell.Look.Head);
                var gear = canon.IsIdentity ? 1.0 : canon.GearScale;
                var notices = cell.Notices.Concat(cell.Look.Notices).ToList();
                foreach (var (pieceId, layer) in cell.Look.Pieces.Where(p => p.Source?.Instance is { Kind: "drape" })
                                                                 .Select(p => (p.PieceId, p.Source!.Instance!)).Distinct())
                {
                    read++;
                    var said = notices.FirstOrDefault(n => n.Contains(pieceId, StringComparison.Ordinal)
                                                           && n.Contains("names no host of bulk.hostRadius", StringComparison.Ordinal));
                    _out.WriteLine($"[fx2] plant {cell.Label} {pieceId}: {(said is null ? "SILENT" : "said: " + said)}");
                    if (said is null) problems.Add($"{cell.Label}: {pieceId} has no host word and no notice says so");
                    var want = 2.0 * LayerBuilder.R6((LayerBuilder.Num(layer.Params["width"]) ?? double.NaN) * gear / 2);
                    foreach (var r in cell.Meshes.Where(m => m.Piece.PieceId == pieceId).SelectMany(m => m.Recipe.Parts.OfType<LoftDef>())
                                                 .Where(l => l.Id.EndsWith(".drape", StringComparison.Ordinal)))
                    {
                        var got = 2.0 * r.Prof[0].B;
                        _out.WriteLine($"[fx2] plant {cell.Label} {r.Id}: width {got:F6}, gear scale {gear:F4} asks {want:F6}");
                        if (Math.Abs(got - want) > 1e-6) problems.Add($"{cell.Label}: {r.Id} is {got:F6} wide, the gear scale asks {want:F6}");
                    }
                }
            }
        Assert.True(read > 0, "no planted drape was read");
        foreach (var p in problems) _out.WriteLine($"[fx2] PROBLEM {p}");
        Assert.Empty(problems);
    }

    /// <summary>
    /// WHY NO DATA CAN SINK A BAND (review rv-S2.FX-2, finding 1): the plant the review asked for, a drape row whose
    /// standoff puts the band inside its host, is refused at LOAD. A negative standoff is "a size is 0 or more"
    /// (GearLayersConfig's NonNegative), so the row is one notice naming it and is left out; it never reaches the builder.
    /// This pins that guard (it holds on any tree, so it is a pin, never a red-before), the reason the builder's own
    /// inside check is a post-condition (<see cref="ASunkBandIsJudgedInsideByTheBuildersOwnCheck"/>).
    /// </summary>
    [Fact]
    public void ADrapeWithANegativeStandoffIsRefusedAtLoad()
    {
        var layersText = File.ReadAllText(Path.Combine(Env.Root, "Definitions.JSON", GearLayersConfig.LayersFile));
        var planted = JsonNode.Parse(layersText)!.AsObject();
        var sunk = new List<string>();
        foreach (var (id, node) in (JsonObject)planted["assets"]!)
            if (node is JsonObject a && a["kind"] is JsonValue kv && kv.GetValue<string>() == "drape" && a.ContainsKey("host"))
            {
                a["standoff"] = "-0.6r";
                sunk.Add(id);
            }
        Assert.NotEmpty(sunk);
        var (cfg, notices) = LoadPlanted(planted.ToJsonString());
        foreach (var id in sunk)
        {
            var said = notices.Where(n => n.Contains("assets." + id, StringComparison.Ordinal)).ToList();
            foreach (var n in said) _out.WriteLine($"[fx2] negative standoff {id}: {n}");
            Assert.Contains(said, n => n.Contains("a size is 0 or more", StringComparison.Ordinal) && n.Contains("left out", StringComparison.Ordinal));
            Assert.False(cfg.Assets.ContainsKey(id), $"{id} with a negative standoff must be left out");
        }
    }

    /// <summary>
    /// THE INSIDE NOTICE'S JUDGE ON A PLANTED SUNK BAND (review rv-S2.FX-2, finding 1; G4, red-able by construction): no
    /// data can sink a band (<see cref="ADrapeWithANegativeStandoffIsRefusedAtLoad"/>), so the band is sunk HERE. Every
    /// shipped accessory's ribbon, on every people, is read as built (its centreline lies on its host, so the builder's
    /// judge, LayerBuilder.SunkInHost, finds no point inside: the shipped green), then each centreline point is pushed
    /// into its host along the host field's normal to a depth of the band's whole thickness. The builder's judge must
    /// find EVERY such point inside, the independent hull of this file must agree that the band is buried (so
    /// <see cref="ABandInsideTheBodyIsSaid"/> would demand a notice), and the builder's notice for it
    /// (LayerBuilder.InsideNotice) must be one that rule reads as said (it names the piece and "inside the body").
    /// </summary>
    [Fact]
    public void ASunkBandIsJudgedInsideByTheBuildersOwnCheck()
    {
        var problems = new List<string>();
        var read = 0;
        foreach (var cell in Cells.Value.Where(c => c.Look is not null))
        {
            var (geo, hull) = BodyOf(cell.Look!);
            foreach (var (d, r) in Ribbons(cell))
            {
                var layer = d.Piece.Source?.Instance;
                var part = (layer?.Params["seats"] as JsonArray)?[0]?["part"]?.GetValue<string>();
                if (layer is null || part is null || !geo.Parts.ContainsKey(part))
                {
                    problems.Add($"{cell.Label}: {r.Id} names no seat part this test can read");
                    continue;
                }
                read++;
                var thick = 2.0 * r.Prof[0].A;
                var host = BodyHull.Of(geo, part);
                var asBuilt = r.Ctrl.Count(p => LayerBuilder.SunkInHost(geo, part, p, thick));
                var sunk = r.Ctrl.Select(p => Sink(host, p, thick)).ToList();
                var unreached = sunk.Count(q => !(host.Distance(q) <= -thick * SinkReach));
                if (unreached > 0) problems.Add($"{cell.Label}: {r.Id}: the plant could not sink {unreached} points to its depth (a plant failure, not the judge's)");
                var judged = sunk.Count(q => LayerBuilder.SunkInHost(geo, part, q, thick));
                var independent = sunk.Count(q => hull.Distance(q) < -thick / 2);
                var notice = LayerBuilder.InsideNotice(d.Piece.PieceId, layer.Kind, judged, sunk.Count);
                _out.WriteLine($"[fx2] sunk {cell.Label} {r.Id}: as built {asBuilt} inside; sunk by {thick:F4}: builder {judged}/{sunk.Count}, independent hull {independent}/{sunk.Count}");
                if (asBuilt > 0) problems.Add($"{cell.Label}: {r.Id} as built has {asBuilt} points the builder judges inside");
                if (judged != sunk.Count) problems.Add($"{cell.Label}: {r.Id} sunk by its thickness, the builder judges only {judged} of {sunk.Count} points inside");
                if (independent == 0) problems.Add($"{cell.Label}: {r.Id} sunk by its thickness, the independent hull finds no point buried (the plant sank nothing)");
                if (!(notice.Contains(d.Piece.PieceId, StringComparison.Ordinal) && notice.Contains("inside the body", StringComparison.Ordinal)))
                    problems.Add($"{cell.Label}: the builder's inside notice is not one the no-silent-band rule reads: {notice}");
            }
        }
        Assert.True(read > 0, "no shipped ribbon was read");
        foreach (var p in problems) _out.WriteLine($"[fx2] PROBLEM {p}");
        Assert.Empty(problems);
    }

    /// <summary>How deep the sunk-band plant must reach, as a fraction of the band's thickness: past the judge's half
    /// thickness with room, so a point the plant sank is plainly inside.</summary>
    private const double SinkReach = 0.9;

    /// <summary>The sunk-band plant's one point: stepped into the host field along its normal until it lies a band's
    /// thickness deep. A loft's baked distance is exact only at its surface (BodyHull.LayOn says why), so one step can
    /// fall short at a crease (measured: 2 of 49 amulet points on Arval); a few steps reach the depth.</summary>
    private static Vector3 Sink(BodyHull host, Vector3 p, double thick)
    {
        for (var i = 0; i < 16; i++)
        {
            var f = host.Distance(p);
            if (f <= -thick) break;
            p -= host.Normal(p) * (float)(f + thick);
        }
        return p;
    }

    /// <summary>The shipped layer, outfit and fit files in a scratch content root with gear-layers.json replaced, loaded as
    /// the game loads them (LaneCChestSmokeTests' plant, the same steps: its helper is private to that file). The load's
    /// notices are returned, never asserted empty: a plant is MEANT to be said. The scratch root is deleted at once.</summary>
    private static (GearLayersConfig Config, IReadOnlyList<string> Notices) LoadPlanted(string layers)
    {
        var root = Path.Combine(Path.GetTempPath(), "fx2-plant-" + Guid.NewGuid().ToString("N"));
        var defs = Path.Combine(root, "Definitions.JSON");
        Directory.CreateDirectory(defs);
        try
        {
            var shipped = Path.Combine(Env.Root, "Definitions.JSON");
            foreach (var f in Directory.GetFiles(shipped, GearLayersConfig.OutfitsPrefix + "*.json").Concat(Directory.GetFiles(shipped, GearLayersConfig.FitPrefix + "*.json")))
                File.Copy(f, Path.Combine(defs, Path.GetFileName(f)));
            File.WriteAllText(Path.Combine(defs, GearLayersConfig.LayersFile), layers);
            var (config, warning, notices) = GearLayersConfig.Load(root);
            Assert.True(config is not null, $"the planted layered config did not load: {warning}");
            return (config!, notices);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// G12's text record (row FX-2 changes how EVERY ribbon is seated, so every user is read, not only the jewellery):
    /// each ribbon part of every shipped template at T1 and T4 on all five peoples (ShippedArmourBench.All), as one line of
    /// its control points rounded to 6 decimals and their FNV hash. Written to <c>FX2_RIBBONS</c> (a file path) when set,
    /// so the row's before and after runs are compared line by line; a ribbon that moved is a user to re-render. It asserts
    /// only that the shipped templates still build (a report, never a gate on where a strap may lie).
    /// </summary>
    [Fact]
    public void ShippedRibbonsReport()
    {
        var (c, _, _) = ShippedArmourBench.Shipped.Value;
        var lines = new List<string>();
        var notBuilt = new List<string>();
        // FX2_TEMPLATES (optional, "slot.outfit,slot.outfit"): only those templates, at the same tiers and peoples, so a
        // ribbon the full report shows moving can be measured point by point without the 40-minute full build.
        var only = System.Environment.GetEnvironmentVariable("FX2_TEMPLATES") is { Length: > 0 } t
            ? t.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal) : null;
        var cells = only is null ? ShippedArmourBench.All(c)
            : ShippedArmourBench.Templates(c).Where(x => only.Contains($"{x.Slot}.{x.Outfit}"))
                .SelectMany(x => ShippedArmourBench.Tiers.SelectMany(tier => ShippedArmourBench.Peoples.Select(race => ShippedArmourBench.Build(c, x.Slot, x.Outfit, tier, race))))
                .ToList();
        foreach (var cell in cells)
        {
            if (cell.Error is not null) notBuilt.Add($"{cell.Label}: {cell.ErrorText}");
            foreach (var (d, r) in Ribbons(cell))
            {
                var text = string.Join(";", r.Ctrl.Select(p => FormattableString.Invariant($"{p.X:F6},{p.Y:F6},{p.Z:F6}")));
                lines.Add($"{cell.Label} {r.Id} n={r.Ctrl.Length} prof={r.Prof[0].A:F6}/{r.Prof[0].B:F6} hash={LookHash.Fnv1a64(text):x16} pts={text}");
            }
        }
        foreach (var l in lines) _out.WriteLine($"[fx2-ribbon] {l}");
        _out.WriteLine($"[fx2-ribbon] {lines.Count} ribbon parts; {notBuilt.Count} cells not built");
        if (System.Environment.GetEnvironmentVariable("FX2_RIBBONS") is { Length: > 0 } path) File.WriteAllLines(path, lines);
        foreach (var n in notBuilt) _out.WriteLine($"[fx2-ribbon] NOT BUILT {n}");
        Assert.Empty(notBuilt);
    }
}
