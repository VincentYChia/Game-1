using System.Collections.Concurrent;
using System.Text;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// A whole layered look built at rest (AR2a): every layer the look WEARS (StrataPlacer's stack: present, or hidden only
/// because what is above covers it) built by <see cref="LayeredBench.Build"/>, so a test can ask what lies under a layer
/// as built geometry, not as data: the base body and every worn layer below it (a lower stratum, or a lower ply of its
/// own), unioned as the mesher's own MASS fields.
/// </summary>
internal sealed class LayeredScene
{
    public LayeredLook Look { get; }
    public GearLayersCatalog Catalog { get; }
    public IReadOnlyList<LayerInstance> Worn { get; }
    private readonly ConcurrentDictionary<string, LayeredBench.Built> _built = new(StringComparer.Ordinal);

    public LayeredScene(LayeredLook look, GearLayersCatalog catalog)
    {
        Look = look;
        Catalog = catalog;
        var worn = new List<LayerInstance>(look.Layers);
        foreach (var o in look.Outfits)
            foreach (var l in o.Layers)
                if (!worn.Any(w => w.PieceId == l.PieceId) && l.Kind != GearLayers.PlaceholderKind && look.Hidden.Contains(l.PieceId)
                    && !(l.State is not null && look.Layers.Any(p => p.State is not null && p.State != l.State && GearLayers.BaseOf(p.AssetId) == GearLayers.BaseOf(l.AssetId))))
                    worn.Add(l);
        Worn = worn;
    }

    public LayeredBench.Built Built(LayerInstance l) => _built.GetOrAdd(l.PieceId, _ => LayeredBench.Build(Look, l, Catalog));

    public LayerInstance Layer(string pieceId) => Worn.First(l => l.PieceId == pieceId);

    /// <summary>The asset's own MASS field (its built pieces), plan units.</summary>
    public Func<Vector3, float> FieldOf(LayerInstance l) => LayeredBench.Union(Built(l).Pieces.Select(p => p.Recipe));

    /// <summary>What lies under the asset, built: the base body and every worn layer of a lower stratum or a lower ply of
    /// its own that shares a part with it (a layer on no part of this one cannot be under it).</summary>
    public Func<Vector3, float> SupportOf(LayerInstance a)
        => LayeredBench.Union(new[] { LayeredBench.BaseBody }.Concat(Below(a).SelectMany(l => Built(l).Pieces.Select(p => p.Recipe))));

    /// <summary>The worn layers under an asset (<see cref="SupportOf"/>'s rule).</summary>
    public IEnumerable<LayerInstance> Below(LayerInstance a)
    {
        var parts = a.Cover.Select(c => c.Part).ToHashSet(StringComparer.Ordinal);
        return Worn.Where(l => (l.Ord < a.Ord || l.Ord == a.Ord && l.Ply < a.Ply) && (l.Cover.Any(c => parts.Contains(c.Part)) || parts.Count == 0));
    }
}

/// <summary>An oriented box: a built slab form (its centre, and its three axes each scaled by its half size), read
/// exactly from the form's JSON - a hang's panel, tab and tent walls are thin DETAIL slabs the fused MASS field never
/// holds, so a silhouette of them is read from their own shape.</summary>
internal readonly record struct SlabBox(Vector3 C, Vector3 X, Vector3 Y, Vector3 Z)
{
    public static SlabBox Of(KitForm f)
    {
        var c = LayerBuilder.Vec((JsonArray)f.Json["center"]!);
        var h = LayerBuilder.Vec((JsonArray)f.Json["half"]!);
        var rot = (JsonArray)f.Json["rot"]!;
        var r = PieceRotation.FromEulerDegrees(rot[0]!.GetValue<double>(), rot[1]!.GetValue<double>(), rot[2]!.GetValue<double>());
        return new SlabBox(c, r.Apply(new Vector3(1, 0, 0)) * h.X, r.Apply(new Vector3(0, 1, 0)) * h.Y, r.Apply(new Vector3(0, 0, 1)) * h.Z);
    }

    public Vector3 Corner(int i) => C + X * ((i & 1) == 0 ? -1 : 1) + Y * ((i & 2) == 0 ? -1 : 1) + Z * ((i & 4) == 0 ? -1 : 1);

    /// <summary>The box's section by the horizontal plane at height <paramref name="y"/>: the points where its twelve
    /// edges cross the plane (empty when the plane misses it).</summary>
    public List<Vector3> Section(double y)
    {
        var pts = new List<Vector3>();
        for (var i = 0; i < 8; i++)
            foreach (var bit in new[] { 1, 2, 4 })
            {
                if ((i & bit) != 0) continue;
                var a = Corner(i);
                var b = Corner(i | bit);
                if ((a.Y - y) * (b.Y - y) > 0 || Math.Abs(a.Y - b.Y) < 1e-9) continue;
                pts.Add(a + (b - a) * (float)((y - a.Y) / (b.Y - a.Y)));
            }
        return pts;
    }

    /// <summary>The box's signed distance (plan units).</summary>
    public float Distance(Vector3 p)
    {
        var d = p - C;
        float Q(Vector3 axis)
        {
            var len = axis.Length();
            return len < 1e-9f ? -1e-9f : Math.Abs(d.Dot(axis / len)) - len;
        }
        var q = new Vector3(Q(X), Q(Y), Q(Z));
        var outside = new Vector3(Math.Max(q.X, 0), Math.Max(q.Y, 0), Math.Max(q.Z, 0)).Length();
        return outside + Math.Min(Math.Max(q.X, Math.Max(q.Y, q.Z)), 0);
    }
}

/// <summary>
/// T45, NOTHING FLOATS (PEOPLE_AND_GEAR_BUILD_SPEC revision 4, 3.8.5 C-1..C-6, 11.4.1; D113; task AR2a on the toy), and T95,
/// THE THETA KEYS FOLLOW THE STACK (D174; AR2a's half: the robe over a front-only breastplate).
///
/// Measured on BUILT geometry at rest - the mesher's own MASS fields of the base body and of every piece LayerBuilder and
/// PieceBuilder made - along rays from the part's axis in body theta's direction (LayerGeometry.Dir), never from the data
/// that made them: the support's outer surface is the last zero crossing of the union of everything under the asset, and
/// the asset's material begins at the first point its own field goes inside. The GAP is the second less the first: at
/// most <c>layering.noFloat.rest</c> (0.006) is a touch.
///
/// The rows (and what turns each red, each a permanent fixture in its case): the 70% contact row (C-5: every shell, patch,
/// cop and lame of the toy heavy figure touches its support on at least 70% of its footprint, every 0.02 of s and 15 degrees
/// of theta; red on revision 3's <c>pad.mail.R</c>, a blob seated 0.034 off the arm, as a fixture asset); the hang's seal
/// (C-3: the mail skirt's every panel tucks at least 0.010 under its belt's lower edge and its top lies within 0.004 of the
/// stack under the belt; red on the same skirt built 0.010 off its belt; a sided pair, the T3 tassets, hangs each piece's
/// own sides over its own thigh, sealed under the fauld; red when a sided hang is mirrored into a skirt); the ply row (C-6: the shoulder lames, ply 1, stand
/// at least their delta over the rerebrace, ply 0, under them; red when built with their ply ignored, the camail grown to
/// the hauberk's own surface); T95 (the robe stands at the plate's height plus its delta in front and at its own delta over
/// the arming coat behind, each within one LOD-H cell; red with its theta keys ignored, the revision-4 sector-shell flaw).
/// AR2a-fix's rows: the closed tent (C-3's third clause: no sky between a hang and what is under it in the front and side
/// silhouettes; red with the tent walls stripped); an upper hang outside the hangs under it (request AR/4: the tassets
/// hinge outside the mail skirt; red on hinges blind to lower hangs); the free child's root (C-4: a MASS child rooted at
/// least layering.noFloat.childRoot inside its host, read in the builder's notice; red on a bill offset clear of its cap);
/// and the plate's side edge past the robe's flank, read from behind on the built meshes (hidden by D116, so never drawn).
/// Gait (walk8, run8) is the posed figure's, AR7's rows, never meshed here.
/// </summary>
public class NothingFloatsTests
{
    private readonly ITestOutputHelper _out;

    public NothingFloatsTests(ITestOutputHelper output) => _out = output;

    private static readonly Lazy<LayeredScene> Heavy3 = new(() => new LayeredScene(LayeredBench.HeavyLook(3), LayeredBench.Toy));

    private const double Touch = 0.006;      // layering.noFloat.rest
    private const double Contact = 0.70;    // layering.noFloat.contact
    private const double LodHCell = 0.011;  // one LOD-H cell (spec 3.8.6: two of them are 0.022)
    private const double PlyTolerance = 0.004; // a third of the rigid delta: the fields are exact, so a ply ignored (0) reads

    /// <summary>The gap at a canonical (part, s, theta) between the support's outer surface and where the asset's material
    /// starts, plan units (negative: the asset reaches into its support, rooted; NaN: the ray meets no asset).</summary>
    private static double Gap(Func<Vector3, float> support, Func<Vector3, float> asset, string part, double s, double theta)
        => Gap(support, asset, LayeredBench.Body, part, s, theta);

    /// <summary><see cref="Gap(Func{Vector3, float}, Func{Vector3, float}, string, double, double)"/> on any people's body
    /// (row CT-7): the ray starts on THAT body's axis in ITS body theta (<see cref="AxisOn"/>), so the shipped templates are
    /// measured on each of the five peoples by the one gap rule; on the bench's Planoman it is the toy rows' gap exactly.</summary>
    private static double Gap(Func<Vector3, float> support, Func<Vector3, float> asset, LayerBody body, string part, double s, double theta)
    {
        var (o, d) = AxisOn(body, part, s, theta);
        var sup = LayeredBench.Ray(support, o, d, 0.45, 0.002).Outer;
        var me = LayeredBench.Ray(asset, o, d, 0.45, 0.002).FirstIn;
        return me - sup;
    }

    private static readonly ConcurrentDictionary<LayerBody, (PieceBuilder.BaseGeometry Geo, CanonMap Canon)> Bodies = new();

    /// <summary>A body's geometry and canon map, read once per body (LayerGeometry builds them from the kit).</summary>
    private static (PieceBuilder.BaseGeometry Geo, CanonMap Canon) GeoOf(LayerBody body)
        => Bodies.GetOrAdd(body, b => (LayerGeometry.Base(PeopleShipped.Kit.Value, b.Race, b.Build, b.Head),
                                       LayerGeometry.Canon(PeopleShipped.Kit.Value, b.Race, b.Build, b.Head)));

    /// <summary>The axis point and body-theta direction of a canonical (part, s, theta) on <paramref name="body"/>: the
    /// arithmetic of <see cref="LayeredBench.Axis"/>, which reads the bench's Planoman only.</summary>
    private static (Vector3 Origin, Vector3 Dir) AxisOn(LayerBody body, string part, double s, double theta)
    {
        var (geo, canon) = GeoOf(body);
        var sb = LayerGeometry.BodyS(canon, part, s);
        return (geo.Centre(part, sb), LayerGeometry.Dir(geo, part, sb, theta));
    }

    // ---- C-5: the 70% contact row ----------------------------------------------------------------------------------

    /// <summary>The footprint of a shell, patch, cop or lame stack: every 0.02 of canonical s and 15 degrees of theta inside its
    /// coverage on its loft parts (blob parts, a toe cap or a companion, are read by the head-shell rows, not here).</summary>
    private static List<(string Part, double S, double Theta)> Footprint(LayerInstance a) => Footprint(a, LayeredBench.Body);

    /// <summary>The footprint on any people's body (row CT-7): the loft parts and companions are that body's own.</summary>
    private static List<(string Part, double S, double Theta)> Footprint(LayerInstance a, LayerBody body)
    {
        var list = new List<(string, double, double)>();
        var geo = GeoOf(body).Geo;
        foreach (var part in a.Cover.Select(c => c.Part).Distinct(StringComparer.Ordinal))
        {
            if (!geo.Parts.TryGetValue(part, out var def) || def is not LoftDef) continue;
            if (LayerGeometry.CompanionOf(PeopleShipped.Kit.Value, body.Race, part) is { } host && a.Cover.Any(c => c.Part == host)) continue;
            for (var s = 0.01; s < 1; s += 0.02)
                for (var th = 0.0; th < 360; th += 15)
                    if (LayerCoverage.Contains(a.Cover, part, s, th)) list.Add((part, s, th));
        }
        return list;
    }

    /// <summary>The fraction of a footprint whose gap is a touch, and the worst gap.</summary>
    private static (double Fraction, double Worst, int Samples) ContactOf(Func<Vector3, float> support, Func<Vector3, float> asset,
                                                                         IReadOnlyList<(string Part, double S, double Theta)> footprint)
        => ContactOf(support, asset, footprint, LayeredBench.Body);

    /// <summary>The contact row on any people's body (row CT-7).</summary>
    private static (double Fraction, double Worst, int Samples) ContactOf(Func<Vector3, float> support, Func<Vector3, float> asset,
                                                                         IReadOnlyList<(string Part, double S, double Theta)> footprint,
                                                                         LayerBody body)
    {
        var gaps = new double[footprint.Count];
        Parallel.For(0, footprint.Count, new ParallelOptions { MaxDegreeOfParallelism = 6 },
                     i => gaps[i] = Gap(support, asset, body, footprint[i].Part, footprint[i].S, footprint[i].Theta));
        var measured = gaps.Where(double.IsFinite).ToList();
        if (measured.Count == 0) return (0, double.NaN, 0);
        return (measured.Count(g => g <= Touch) / (double)measured.Count, measured.Max(), measured.Count);
    }

    [Fact]
    public void EveryShellPatchCopAndLameTouchesItsSupport()
    {
        var scene = Heavy3.Value;
        var problems = new List<string>();
        var checkedAssets = 0;
        foreach (var a in scene.Look.Layers.Where(l => l.Kind is "shell" or "patch" or "cop" or "lames"))
        {
            var fp = Footprint(a);
            if (fp.Count == 0) continue;
            // A coarse footprint keeps the case quick: every third sample of the spec's grid, never fewer than 40.
            var pick = fp.Count > 120 ? fp.Where((_, i) => i % 3 == 0).ToList() : fp;
            var (fraction, worst, n) = ContactOf(scene.SupportOf(a), scene.FieldOf(a), pick);
            checkedAssets++;
            _out.WriteLine($"{a.PieceId} ({a.Kind}): {n} samples, {fraction:P0} touch, worst gap {worst:0.0000}");
            if (n == 0) problems.Add($"{a.PieceId}: no footprint ray meets the asset");
            else if (fraction < Contact) problems.Add($"{a.PieceId}: touches its support on {fraction:P0} of its footprint (C-5 needs {Contact:P0}); worst gap {worst:0.0000}");
        }
        Assert.True(checkedAssets >= 10, $"only {checkedAssets} assets measured");
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    // ---- CT-7: the 70% contact row on the SHIPPED templates (a report, never a gate) ---------------------------------

    /// <summary>The layer kinds the 70% contact row reads (C-5): the toy row's own filter.</summary>
    private static bool IsContactKind(LayerInstance l) => l.Kind is "shell" or "patch" or "cop" or "lames";

    /// <summary>
    /// The recipes of a layer as the cell built it: the layered meshes the lab's chain handed the assembler for that layer
    /// (its own pieces; its edge-module pieces are kits on its edges, never its body, so they are left out as the toy row's
    /// <see cref="LayeredScene.FieldOf"/> leaves them out). A worn layer the look does not draw (hidden by what covers it,
    /// D116) has no finished placement, so it is built on the same people at the bench's placement writer
    /// (<see cref="LayeredBench.Placement"/>, the toy row's own), only so the layer above it has the support it stands on.
    /// A paint layer builds no form (row W3) and has no recipe.
    /// </summary>
    private static IReadOnlyList<BodyRecipe> RecipesOf(LayerInstance l, ShippedArmourBench.Cell cell, LayeredLook layered, LayerBody body,
                                                       GearLayersCatalog catalog, out bool benchPlaced)
    {
        benchPlaced = false;
        if (StrataPlacer.IsPaint(l)) return [];
        var drawn = cell.Meshes.Where(m => !m.EdgeModule && m.Piece.Source?.Instance.PieceId == l.PieceId).Select(m => m.Recipe).ToList();
        if (drawn.Count > 0 || cell.Look!.Pieces.Any(p => p.Source?.Instance.PieceId == l.PieceId)) return drawn;
        benchPlaced = true;
        var details = LayeredBench.Details.Value;
        var place = LayeredBench.Placement(layered, l, catalog.Config);
        var a = LayeredMeshing.BuildAsset(l, place, body, PeopleShipped.Kit.Value, catalog, details);
        var piece = new LookPiece(l.PieceId, l.Material, l.Ord, "TORSO", l.Surface, l.EquipSlot, place.Format())
        {
            Tier = l.Tier, Stratum = l.Stratum, Ply = l.Ply,
        };
        return a.Dressed.Pieces.Select(kp => LayeredMeshing.BuildPiece(PeopleShipped.Builder.Value, body, kp, piece, false,
                                                                       (float)details.Levels.SharpDeg).Recipe).ToList();
    }

    private static readonly ConcurrentDictionary<LayerBody, Func<Vector3, float>> BareBodies = new();

    /// <summary>
    /// THE BARE BODY AS A SUPPORT on a people (row CT-7; measured, threshold unchanged: checkpoints/people/S2.CT-7/PROGRESS.md):
    /// the base body's MASS field united with the baked shape of every part the mesher classifies DETAIL. WHY: the mesher
    /// classifies the whole base body at ITS cell (spec 3.1), so a limb thinner than two of those cells (every arm, leg,
    /// hand and foot: only the torso, traps, head and jaw stay MASS) is DETAIL, and the fused MASS field the toy row reads
    /// never holds it. The toy figure never showed it, because a MASS layer (the hose, the arming coat's sleeve) always lies
    /// under its limb armour; a shipped template worn alone sits on the bare limb, and every ray of a boot, a bracer or a
    /// couter met no support at all (a NaN gap, dropped), so those pieces read "no ray meets". The DETAIL parts are baked as
    /// the floating-pad row bakes its blob (BodyGeometry.Bake over the recipe's own bone splines, plan units), so the
    /// support is the surface the figure draws, not the half the fused field keeps. Layered pieces are classified at their
    /// own piece cell (piece mode), which keeps a thin shell MASS, so their fields stay exactly the toy row's.
    /// </summary>
    private static Func<Vector3, float> BareBodyOf(LayerBody body)
        => BareBodies.GetOrAdd(body, b =>
        {
            var r = PeopleShipped.Kit.Value.BaseRecipe(b.Race, b.Build, b.Head);
            BodyMesher.Build(r, PeopleShipped.Config.Value, 0, new ParallelOptions { MaxDegreeOfParallelism = 1 }, out var report);
            var detail = report.DetailPartIds.ToHashSet(StringComparer.Ordinal);
            var splines = r.Bones.ToDictionary(x => x.Id, x => new BodyGeometry.BoneSpline(x.Ctrl, x.Frame, x.RmfRef), StringComparer.Ordinal);
            var shapes = r.Parts.Where(x => x.Op == PartOp.Union && detail.Contains(x.Id)).Select(x => BodyGeometry.Bake(x, splines, 0f, true)).ToList();
            var mass = LayeredBench.Union([r]);
            return p =>
            {
                var best = mass(p);
                foreach (var shape in shapes) best = Math.Min(best, shape.Distance(p));
                return best;
            };
        });

    /// <summary>
    /// Why the C-5 row does not read a drawn piece, named by the piece's ROUTE (its kinds row, with LayerBuilder's own seat
    /// override: <see cref="ShippedArmourBench.RouteOf"/>), so each kind is sent to the reading that owns it (review
    /// rv-S2.CT-7: a head shell was given the reason written for hangs and straps). The kinds C-5 reads stay the toy row's
    /// own filter (<see cref="IsContactKind"/>); this only words the skip.
    /// </summary>
    private static string NotContactWhy(LayerInstance a, GearLayersConfig cfg)
        => ShippedArmourBench.RouteOf(a, cfg, out var miss) switch
        {
            null => $"its kind has no route ({miss}), so no builder draws a form to measure",
            { Path: "conformal" } r when ConformalLayer.KeptSeats.Contains(r.Seat) => $"a head shell (conformal/{r.Seat}): read by the head-shell rows, not C-5",
            { Path: "conformal", Seat: "ring" } => "a band (conformal/ring): its seat on its loft is read by the band rows, not C-5",
            { Path: "echo" } r => $"a hang (echo/{r.Seat}): its seal is read by the hang rows, not C-5",
            { Path: "ribbon" } r => $"a strap or drape (ribbon/{r.Seat}): its seats are read by the strap rows, not C-5",
            { Path: "paint" } r => $"paint (paint/{r.Seat}) builds no form (row W3), so nothing stands off its support",
            { } r => $"{r.Path}/{r.Seat}: not a C-5 contact kind",
        };

    /// <summary>
    /// The 70% row's reading of one shipped piece (row CT-7): ContactOf's arithmetic (the body-aware overload)
    /// computed on one thread (the cells already run in parallel), plus the DEEPEST gap (the minimum: how far the piece's
    /// material starts inside its support, its rooting), which the report prints and the negative control reads.
    /// <paramref name="lift"/> is that control's switch only (0 for the report): every measured gap is raised by it, i.e.
    /// the asset is read as standing that much further out along each ray, so no field is eroded and no ray is lost.
    /// </summary>
    private static (double Fraction, double Worst, double Deepest, int Samples) ContactRead(Func<Vector3, float> support, Func<Vector3, float> asset,
                                                                                         IReadOnlyList<(string Part, double S, double Theta)> footprint,
                                                                                         LayerBody body, double lift)
    {
        var measured = new List<double>(footprint.Count);
        foreach (var (part, s, theta) in footprint)
        {
            var g = Gap(support, asset, body, part, s, theta);
            if (double.IsFinite(g)) measured.Add(g + lift);
        }
        if (measured.Count == 0) return (0, double.NaN, double.NaN, 0);
        return (measured.Count(g => g <= Touch) / (double)measured.Count, measured.Max(), measured.Min(), measured.Count);
    }

    /// <summary>
    /// One cell's contact report: a line per layered piece the look draws, and the counts the summary reads (with each
    /// read piece's deepest gap, by piece id, for the negative control). <paramref name="liftOf"/> is that control's switch
    /// only (null for the report): the outward lift each read piece is given (<see cref="ContactRead"/>).
    /// </summary>
    private static (string Text, int Pieces, int Measured, List<string> Under, Dictionary<string, double> Deepest) ContactReport(
        ShippedArmourBench.Cell cell, GearLayersCatalog catalog, Func<LayerInstance, double>? liftOf = null)
    {
        var sb = new StringBuilder();
        var deepest = new Dictionary<string, double>(StringComparer.Ordinal);
        if (cell.Error is not null)
        {
            sb.Append($"[ct7float] {cell.Label}: not built: {cell.ErrorText}\n");
            sb.Append(ShippedArmourBench.NoticeLines(cell, "ct7float"));
            return (sb.ToString(), 0, 0, [], deepest);
        }
        var look = cell.Look!;
        var layered = look.Layered ?? throw new InvalidOperationException($"{cell.Label}: the finished look carries no layered composition");
        var body = new LayerBody(look.Race, look.Build, look.Head);
        var scene = new LayeredScene(layered, catalog);
        var recipes = new Dictionary<string, IReadOnlyList<BodyRecipe>>(StringComparer.Ordinal);
        var benchPlaced = new List<string>();
        foreach (var l in scene.Worn)
        {
            recipes[l.PieceId] = RecipesOf(l, cell, layered, body, catalog, out var bench);
            if (bench) benchPlaced.Add(l.PieceId);
        }
        var bare = BareBodyOf(body);
        var pieces = look.Pieces.Where(p => p.Source is not null).Select(p => p.Source!.Instance).ToList();
        sb.Append($"[ct7float] {cell.Label}: built on {body.Race}.{body.Build}.{body.Head}; {pieces.Count} layered pieces drawn; " +
                  $"{benchPlaced.Count} undrawn layers in the support at the bench's placement{(benchPlaced.Count == 0 ? "" : " (" + string.Join(", ", benchPlaced) + ")")}; " +
                  $"{cell.Notices.Count} chain notices{(liftOf is null ? "" : "; NEGATIVE CONTROL: each read piece lifted outward along its rays")}\n");
        sb.Append(ShippedArmourBench.NoticeLines(cell, "ct7float"));
        var measured = 0;
        var under = new List<string>();
        foreach (var a in pieces)
        {
            var head = $"[ct7float]   {cell.Label} {a.PieceId} ({a.Kind})";
            if (!IsContactKind(a))
            {
                sb.Append($"{head}: {NotContactWhy(a, catalog.Config)}\n");
                continue;
            }
            var fp = Footprint(a, body);
            if (fp.Count == 0)
            {
                sb.Append($"{head}: no loft footprint (its parts are blobs or a companion's, read by the head-shell rows)\n");
                continue;
            }
            // The toy row's own sampling: every third sample of the spec's grid when the footprint is large.
            var pick = fp.Count > 120 ? fp.Where((_, i) => i % 3 == 0).ToList() : fp;
            var below = LayeredBench.Union(scene.Below(a).SelectMany(l => recipes[l.PieceId]));
            Func<Vector3, float> support = p => Math.Min(bare(p), below(p));
            var field = LayeredBench.Union(recipes[a.PieceId]);
            var lift = liftOf?.Invoke(a) ?? 0;
            var (fraction, worst, deep, n) = ContactRead(support, field, pick, body, lift);
            measured++;
            deepest[a.PieceId] = deep;
            var verdict = n == 0 ? "no footprint ray meets the asset" : fraction < Contact ? $"UNDER {Contact:P0}" : "touches";
            sb.Append(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{head}: {n} of {pick.Count} rays measured, {fraction:P0} touch, worst gap {worst:0.0000}, deepest gap {deep:0.0000}" +
                $"{(liftOf is null ? "" : $", lifted {lift:0.0000}")} => {verdict}\n"));
            if (n == 0 || fraction < Contact)
                under.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"{cell.Label} {a.PieceId}: {(n == 0 ? "no ray meets it" : $"{fraction:P0} touch, worst gap {worst:0.0000}")}"));
        }
        return (sb.ToString(), pieces.Count, measured, under, deepest);
    }

    /// <summary>
    /// CT-7 (review5 PLAN_DELTA row CT-7; audit review6 S5-001 and S1-004): THE 70% CONTACT ROW ON THE SHIPPED ARMOUR. The
    /// row above measures the toy heavy figure (<see cref="LayeredBench.Toy"/>), which is not what ships; this one runs the
    /// SAME metric (<see cref="Contact"/> 0.70, <see cref="Touch"/> 0.006, the same footprint grid and sampling, the same
    /// built-geometry gap along body theta) on every claimed template of the shipped <c>gear-outfits-*.json</c> files,
    /// loaded as the lab's <c>layers</c> set loads them (<see cref="ShippedArmourBench"/>), worn alone at T1 and T4 on all
    /// five peoples, each piece on its own finished placement on that people's own body. It prints one line per drawn
    /// layered piece: its contact share and worst gap for a shell, patch, cop or lame stack, or why the row does not read it.
    /// <para>IT REPORTS, IT DOES NOT GATE (the row's contract): a template the lab's chain cannot build prints "not built" with
    /// the exception (today chestplate.light and chestplate.padded, audit S1-002), and a piece under 70% prints its share.
    /// The case passes when every buildable cell is measured, and it carries the armour gate trait, which the default suite
    /// filters (<c>Armor!=Gate</c>), so no report enters the carried list. <c>CT7_REPORT</c> names a folder for the text.</para>
    /// </summary>
    [Fact]
    [Trait(ArmorTestGates.Trait, ArmorTestGates.Gate)]
    public void EveryShippedTemplatesPiecesReportTheirContact()
    {
        var (catalog, warning, loadNotices) = ShippedArmourBench.Shipped.Value;
        var templates = ShippedArmourBench.Templates(catalog);
        var sb = new StringBuilder();
        sb.Append($"[ct7float] the shipped layered catalog (GearLayersConfig.Load + GearLayersCatalog.Create on the content root): warning {warning ?? "none"}; {loadNotices.Count} load and lint notices\n");
        foreach (var n in loadNotices) sb.Append("  [ct7load] ").Append(n).Append('\n');
        sb.Append($"[ct7float] {templates.Count} claimed templates ({string.Join(", ", templates.Select(t => $"{t.Slot}.{t.Outfit}"))}) x tiers " +
                  $"{string.Join("/", ShippedArmourBench.Tiers.Select(t => "T" + t))} x peoples {string.Join("/", ShippedArmourBench.Peoples)}; contact row {Contact:P0}, touch {Touch}\n");
        var cells = ShippedArmourBench.All(catalog);
        var reports = new (string Text, int Pieces, int Measured, List<string> Under, Dictionary<string, double> Deepest)[cells.Count];
        Parallel.For(0, cells.Count, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i => reports[i] = ContactReport(cells[i], catalog));
        var empty = new List<string>();
        for (var i = 0; i < cells.Count; i++)
        {
            sb.Append(reports[i].Text);
            if (cells[i].Error is null && reports[i].Pieces == 0) empty.Add(cells[i].Label);
        }
        var built = cells.Count(x => x.Error is null);
        var under = reports.SelectMany(r => r.Under).ToList();
        var unread = ShippedArmourBench.Unread(cells, reports.Select(r => r.Measured).ToList());
        sb.Append($"[ct7float] summary: {cells.Count} cells, {built} built, {cells.Count - built} not built " +
                  $"({string.Join(", ", cells.Where(x => x.Error is not null).GroupBy(x => $"{x.Slot}.{x.Outfit}").Select(g => $"{g.Key} x{g.Count()}"))}); " +
                  $"{reports.Sum(r => r.Pieces)} layered pieces drawn, {reports.Sum(r => r.Measured)} read by the contact row; " +
                  $"built templates with 0 pieces read: {(unread.Count == 0 ? "none" : string.Join(", ", unread))}; " +
                  $"{under.Count} under {Contact:P0} or met by no ray\n");
        foreach (var u in under) sb.Append("  [ct7under] ").Append(u).Append('\n');
        var text = sb.ToString();
        _out.WriteLine(text);
        ShippedArmourBench.Save("ct7_contact.txt", text);
        Assert.Equal(templates.Count * ShippedArmourBench.Tiers.Length * ShippedArmourBench.Peoples.Length, cells.Count);
        Assert.True(templates.Count > 0, "the shipped outfit files claim no template: the report would measure nothing");
        Assert.True(built > 0, "no shipped template built on any people: the report measured nothing");
        Assert.True(empty.Count == 0, "a built cell drew no layered piece, so the report measured nothing there: " + string.Join(", ", empty));
    }

    /// <summary>How far the contact report's negative control stands each read piece off its support: four touches (0.024
    /// plan), measured from the piece's DEEPEST sample, so every ray the piece is read along shows a gap of at least that.</summary>
    private const double ControlStandOff = 4 * Touch;

    /// <summary>
    /// THE CONTACT REPORT'S NEGATIVE CONTROL (review rv-S2.CT-7: the report's own path - the axis on a non-Planoman body
    /// (<see cref="AxisOn"/>) and the bare-body support (<see cref="BareBodyOf"/>) - was never shown able to read UNDER
    /// 70%, and the shipped data never reaches that branch). The first built shipped cell, in report order at T1 on a
    /// people other than Planoman, that has a piece the row reads, is reported twice by the SAME report: as it stands, and
    /// with each read piece lifted outward along its rays until its deepest sample stands <see cref="ControlStandOff"/> off
    /// its support (lift = the stand-off minus the piece's own deepest gap). WHY FROM THE DEEPEST GAP, not a uniform lift
    /// (measured, CT-7 fix pass: a uniform four-touch pull left every piece of the first cell touching, because shipped
    /// pieces are ROOTED, their material starting 0.02 to 0.11 plan inside their support, and the row counts a rooted
    /// sample as a touch): only a lift from the deepest sample puts every read ray past <see cref="Touch"/>, so the outcome
    /// is known exactly. EVERY piece the plain reading measured must then read UNDER 70%, and more of them than the plain
    /// reading puts there: a report whose rays met no support or no asset on that people (the wrong body's axis, a support
    /// that cannot see a limb) reads "no ray meets" instead, and this case is red. The cell is found by the data, never
    /// named by a template or an item.
    /// </summary>
    [Fact]
    [Trait(ArmorTestGates.Trait, ArmorTestGates.Gate)]
    public void TheShippedContactReportReadsAPieceStandingOff()
    {
        var (catalog, _, _) = ShippedArmourBench.Shipped.Value;
        foreach (var race in ShippedArmourBench.Peoples.Where(r => r != LayeredBench.Body.Race))
            foreach (var (slot, outfit) in ShippedArmourBench.Templates(catalog))
            {
                var cell = ShippedArmourBench.Build(catalog, slot, outfit, ShippedArmourBench.Tiers[0], race);
                if (cell.Error is not null) continue;
                var plain = ContactReport(cell, catalog);
                if (plain.Measured == 0) continue;
                var lifted = ContactReport(cell, catalog, a => ControlStandOff - plain.Deepest[a.PieceId]);
                _out.WriteLine(plain.Text);
                _out.WriteLine(lifted.Text);
                // Only a MEASURED verdict counts (a line's "=> touches" or "=> UNDER"): a piece no ray meets is also on the
                // under list, and a reading that lost its rays would pass on that for the wrong reason.
                int Verdicts(string text, string verdict) => text.Split('\n').Count(l => l.Contains("=> " + verdict, StringComparison.Ordinal));
                var underWord = $"UNDER {Contact:P0}";
                var read = Verdicts(plain.Text, "touches") + Verdicts(plain.Text, underWord);
                var (before, after) = (Verdicts(plain.Text, underWord), Verdicts(lifted.Text, underWord));
                _out.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"[ct7floatctl] {cell.Label}: {read} pieces measured; {before} under {Contact:P0} as built, {after} with each lifted " +
                    $"until its deepest sample stands {ControlStandOff:0.000} off"));
                Assert.True(read > 0 && after == read && after > before,
                            $"{cell.Label}: lifted {ControlStandOff} off its support, {after} of {read} measured pieces read under {Contact:P0} (as built: {before})");
                return;
            }
        Assert.Fail("no shipped cell on a people other than Planoman has a piece the contact row reads: the control found nothing to read");
    }

    /// <summary>
    /// Revision 3's floating pad (fact 119, spec 3.8.5: "the rev-3 PD pad fails C-5 at its rim"): the shoulder pad as the kit
    /// ships it (<c>pad.medium.R</c>, a superellipsoid seated 0.006 off the arm) and the spec's fixture <c>pad.mail.X</c>
    /// (the same pad seated 0.034 off; the kit no longer ships a mail pad, so the fixture is the medium pad at that
    /// standoff), each as a fixture asset over the bare body. Their rays reach the arm, cross air and then the pad: red.
    /// </summary>
    [Theory]
    [InlineData(0.006, 0.006)]
    [InlineData(0.034, 0.030)]
    public void TheRevisionThreePadFloats(double standoff, double worstAtLeast)
    {
        var kit = PeopleShipped.Catalog.Value;
        var pad = kit.Pieces["pad.medium.R"];
        var form = pad.Forms[0];
        var fixture = new KitPiece
        {
            Id = "fixture.pad.mail.R", AuthoredId = "fixture.pad.mail.R", Side = "", Slot = pad.Slot, Layer = 0, Surface = pad.Surface,
            Parts = new JsonArray(), Forms = [new KitForm { Kind = form.Kind, Json = form.Json, Place = form.Place! with { Standoff = standoff }, PadStep = form.PadStep, IsMass = true }],
        };
        var look = new LookPiece(fixture.Id, "iron", 0, pad.Slot, pad.Surface, "chestplate", "");
        var built = PeopleShipped.Builder.Value.Build(LayeredBench.Body.Race, LayeredBench.Body.Build, LayeredBench.Body.Head, fixture, look, false);
        Assert.Null(built.InvalidReason);
        // The pad's own shape (a blob the mesher demotes to DETAIL when thin, so it is read from its baked shape, not the
        // fused MASS field): its signed distance in plan units.
        var geo = LayerGeometry.Base(PeopleShipped.Kit.Value, LayeredBench.Body.Race, LayeredBench.Body.Build, LayeredBench.Body.Head);
        var blobDef = built.Recipe.Parts.OfType<BlobDef>().Single();
        var shape = BodyGeometry.Bake(blobDef, geo.Splines, 0f, false);
        Func<Vector3, float> padField = shape.Distance;
        var body = LayeredBench.Union([LayeredBench.BaseBody]);
        // The pad's footprint: rays from the shoulder's axis point (arm s 0) through a cone of 30 degrees round the pad's own
        // centre, so every ray that can meet the pad does.
        var centre = blobDef.Center;
        var (origin, _) = LayeredBench.Axis("arm.R", 0, 0);
        var d0 = (centre - origin).Normalized();
        var a = DetailBuilder.PerpendicularTo(d0);
        var b = d0.Cross(a).Normalized();
        var gaps = new List<double>();
        for (var ring = 0; ring <= 3; ring++)
            for (var k = 0; k < (ring == 0 ? 1 : 12); k++)
            {
                var off = ring * 10.0 * Math.PI / 180;
                var phi = k * Math.PI / 6;
                var dir = (d0 * (float)Math.Cos(off) + (a * (float)Math.Cos(phi) + b * (float)Math.Sin(phi)) * (float)Math.Sin(off)).Normalized();
                var sup = LayeredBench.Ray(body, origin, dir, 0.45, 0.001).Outer;
                var me = LayeredBench.Ray(padField, origin, dir, 0.45, 0.001).FirstIn;
                if (double.IsFinite(me) && double.IsFinite(sup)) gaps.Add(me - sup);
            }
        var n = gaps.Count;
        var fraction = n == 0 ? 0 : gaps.Count(g => g <= Touch) / (double)n;
        var worst = n == 0 ? double.NaN : gaps.Max();
        _out.WriteLine($"pad at standoff {standoff}: {n} rays meet it, {fraction:P0} touch, worst gap {worst:0.0000}");
        Assert.True(n > 0, "no footprint ray meets the fixture pad (the fixture would prove nothing)");
        Assert.True(fraction < Contact, $"the floating pad passed the contact row ({fraction:P0}): the check cannot fail");
        Assert.True(worst >= worstAtLeast, $"the pad's worst gap is {worst:0.0000}, under its standoff {standoff}");
    }

    // ---- C-3: the hang's seal -----------------------------------------------------------------------------------------

    /// <summary>The seal of a hang (C-3) on built geometry: each panel's top tab must stand at least
    /// <c>layering.noFloat.hangTuck</c> above its hanger's lower edge (under the belt), and at its top its inner face must lie
    /// within <c>hangInner</c> of the stack under the hanger. Returns one line per breach.</summary>
    private static List<string> SealProblems(LayeredScene scene, LayerInstance hang, LayeredBench.Built built)
    {
        var cfg = scene.Catalog.Config.Layering.NoFloat;
        var edge = LayeredBench.Hanger(scene.Look, hang) ?? throw new InvalidOperationException($"{hang.PieceId} has no hanger");
        var (eo, _) = LayeredBench.Axis(edge.Part, edge.S, 0);
        var support = scene.SupportOf(hang);
        var problems = new List<string>();
        var tabs = built.Forms.Pieces.SelectMany(p => p.Forms).Where(f => f.Id.EndsWith(".top", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(tabs);
        foreach (var t in tabs)
        {
            var c = LayerBuilder.Vec((JsonArray)t.Json["center"]!);
            var half = LayerBuilder.Vec((JsonArray)t.Json["half"]!);
            var rot = (JsonArray)t.Json["rot"]!;
            var r = PieceRotation.FromEulerDegrees(rot[0]!.GetValue<double>(), rot[1]!.GetValue<double>(), rot[2]!.GetValue<double>());
            var x = r.Apply(new Vector3(1, 0, 0));
            var y = r.Apply(new Vector3(0, 1, 0));
            var top = c + y * half.Y;
            if (top.Y < eo.Y + cfg.HangTuck - 0.002)
                problems.Add($"{t.Id}: its top stands {top.Y - eo.Y:0.0000} above the belt's lower edge, under the tuck {cfg.HangTuck}");
            // The inner face at the top, against the stack under the belt: along the panel's outward normal from inside.
            var inner = top - x * half.X - y * 0.004f;
            var dir = new Vector3(x.X, 0, x.Z).Normalized();
            var from = new Vector3(eo.X, inner.Y, eo.Z);
            var sup = LayeredBench.Ray(support, from, dir, 0.45, 0.001).Outer;
            var at = (inner - from).Dot(dir);
            var gap = at - sup;
            if (!(gap <= cfg.HangInner + 0.001))
                problems.Add($"{t.Id}: its top's inner face stands {gap:0.0000} off the stack under the belt (C-3: {cfg.HangInner})");
        }
        return problems;
    }

    [Fact]
    public void TheMailSkirtSealsUnderItsBelt()
    {
        var scene = Heavy3.Value;
        var skirt = scene.Layer("chestplate.heavy.mail.skirt");
        var problems = SealProblems(scene, skirt, scene.Built(skirt));
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>The same skirt built 0.010 off its belt (its placement's station under the belt lifted by 0.010, so the
    /// builder seals it against a surface that is not there): red.</summary>
    [Fact]
    public void AHangTenMillimetresOffItsBeltIsRed()
    {
        var scene = Heavy3.Value;
        var skirt = scene.Layer("chestplate.heavy.mail.skirt");
        var lifted = LayeredBench.Placement(scene.Look, skirt, scene.Catalog.Config, hangLift: 0.010);
        var built = LayeredBench.Build(scene.Look, skirt, scene.Catalog, lifted);
        var problems = SealProblems(scene, skirt, built);
        _out.WriteLine(string.Join("\n", problems));
        Assert.True(problems.Count > 0, "a hang 0.010 off its belt passed the seal row: the check cannot fail");
        Assert.Contains(problems, p => p.Contains("inner face", StringComparison.Ordinal));
    }

    /// <summary>The SIDE WORD after ".side" in a panel slab's id (the &lt;deg&gt; of <c>&lt;piece&gt;.side&lt;deg&gt;[...]</c>,
    /// request W8-1's grammar): null when the id has no such token. Row W8's cascade may build many strips and elements
    /// a side, but every one of them carries the same side word, so this is what still names exactly the written sides.</summary>
    private static string? SideWordOf(string id)
    {
        var m = System.Text.RegularExpressions.Regex.Match(id, @"\.side(\d+(?:\.\d+)?)");
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>
    /// A SIDED hang is one of a pair (the T3 plate's <c>rigid.tasset.X</c>, sides [0, 90], hung from the fauld's last
    /// lame): each piece hangs exactly its written sides (the right as written, the left mirrored), its front panel over
    /// its own thigh, the pair mirror images that share no panel, and each panel sealed under the fauld (C-3). Red when the
    /// builder mirrors a sided hang into a symmetric skirt: each piece then carries centre front and both flanks, so the
    /// pair draws every panel twice in the same place (three a piece where Core's anchors count two) and no tasset covers
    /// a thigh.
    /// </summary>
    [Fact]
    public void ASidedHangHangsItsOwnSidesOverItsOwnLeg()
    {
        var scene = Heavy3.Value;
        var centres = new Dictionary<string, List<(string Id, Vector3 C)>>(StringComparer.Ordinal);
        foreach (var side in new[] { "R", "L" })
        {
            var hang = scene.Layer($"chestplate.heavy.rigid.tasset.{side}");
            var built = scene.Built(hang);
            var written = ((JsonArray)hang.Params["sides"]!).Count;
            var panels = built.Forms.Pieces.SelectMany(p => p.Forms)
                              .Where(f => f.Id.Contains(".side", StringComparison.Ordinal) && !f.Id.EndsWith(".top", StringComparison.Ordinal)
                                          && !f.Id.EndsWith(".knee", StringComparison.Ordinal))
                              .Select(f => (f.Id, C: LayerBuilder.Vec((JsonArray)f.Json["center"]!))).ToList();
            _out.WriteLine($"{hang.PieceId}: {panels.Count} panel(s): {string.Join("; ", panels.Select(p => $"{p.Id} ({p.C.X:0.000}, {p.C.Y:0.000}, {p.C.Z:0.000})"))}");
            // Request W8-1: row W8's cascade builds n elements x m strips a side (a T3 tasset is 4 lames x 5 strips),
            // so the panel COUNT is no longer one per written side - that pin is a retired structural rule, not a
            // defect. What still names exactly the written sides is the distinct SIDE WORD (the <deg> after
            // ".side"), so the count is read there; the mirror check below (every right slab has a left slab, and
            // none at the same place) stays the row's real guard against a sided hang mirrored into a skirt.
            var sideWords = panels.Select(p => SideWordOf(p.Id)).Where(w => w is not null).Distinct(StringComparer.Ordinal).ToList();
            Assert.True(sideWords.Count == written, $"{hang.PieceId} builds {sideWords.Count} distinct side(s) ({string.Join(",", sideWords)}) for its {written} written sides (a sided hang is never mirrored into a skirt)");
            var seal = SealProblems(scene, hang, built);
            Assert.True(seal.Count == 0, string.Join("\n", seal));
            centres[side] = panels;
        }
        // The pair: mirror images (z negated) that share no panel.
        foreach (var (_, r) in centres["R"])
        {
            Assert.Contains(centres["L"], l => (l.C - new Vector3(r.X, r.Y, -r.Z)).Length() < 0.002f);
            Assert.DoesNotContain(centres["L"], l => (l.C - r).Length() < 0.02f);
        }
        // The front panel (side 0) of the right tasset covers the right thigh: its centre lies over the leg's axis there.
        var front = centres["R"].Single(p => p.Id.EndsWith(".side0", StringComparison.Ordinal)).C;
        var geo = LayerGeometry.Base(PeopleShipped.Kit.Value, LayeredBench.Body.Race, LayeredBench.Body.Build, LayeredBench.Body.Head);
        var leg = geo.LoftSpline(geo.Loft("leg.R"));
        var nearest = Enumerable.Range(0, 65).Select(i => leg.PointAt(i / 64f)).MinBy(p => Math.Abs(p.Y - front.Y));
        var width = ((JsonValue)scene.Layer("chestplate.heavy.rigid.tasset.R").Params["width"]!).GetValue<double>();
        Assert.True(Math.Abs(front.Z - nearest.Z) <= width / 2,
                    $"the right tasset's front panel centres at z {front.Z:0.000}, off the right thigh's axis at z {nearest.Z:0.000} by more than its half-width");
    }

    // ---- C-3: the closed tent -----------------------------------------------------------------------------------------

    /// <summary>The depth a silhouette column reaches past the hang and the body's axis on either side (plan): wide enough to
    /// take the whole leg under a panel, narrow enough that a hand hanging beside the hip, or the far leg seen past the
    /// near one, never fills a gap the panel leaves.</summary>
    private const double TentDepthMargin = 0.02;
    private const double TentStep = 0.002;

    /// <summary>The panels of a hang grouped by side, each side's every slab: its tab (<c>.side&lt;n&gt;.top</c>), its panel
    /// (and a split panel's knee slab) and its tent walls (<c>.tent&lt;n&gt;.*</c>).</summary>
    private static Dictionary<string, List<SlabBox>> SidesOf(LayerInstance hang, LayerForms forms)
    {
        var bySide = new Dictionary<string, List<SlabBox>>(StringComparer.Ordinal);
        var rx = new System.Text.RegularExpressions.Regex(@"^(side|tent)(\d+(?:\.\d+)?)");
        foreach (var f in forms.Pieces.SelectMany(p => p.Forms))
        {
            if (f.PartKind != "slab" || !f.Id.StartsWith(hang.PieceId + ".", StringComparison.Ordinal)) continue;
            var m = rx.Match(f.Id[(hang.PieceId.Length + 1)..]);
            if (!m.Success) continue;
            var key = m.Groups[2].Value;
            if (!bySide.TryGetValue(key, out var list)) bySide[key] = list = [];
            list.Add(SlabBox.Of(f));
        }
        return bySide;
    }

    /// <summary>What a hang's tent may close on, built: <see cref="LayeredScene.SupportOf"/> (the base body and the worn
    /// layers under it, their MASS) and those layers' thin DETAIL slabs (a lower hang's panels and walls: C-3's "the body
    /// or a lower worn layer").</summary>
    private static Func<Vector3, float> TentSupport(LayeredScene scene, LayerInstance hang)
    {
        var mass = scene.SupportOf(hang);
        var boxes = scene.Below(hang).SelectMany(l => scene.Built(l).Forms.Pieces.SelectMany(p => p.Forms))
                         .Where(f => f.PartKind == "slab" && !f.IsMass && f.Json["center"] is JsonArray).Select(SlabBox.Of).ToList();
        return p =>
        {
            var best = mass(p);
            foreach (var b in boxes) best = Math.Min(best, b.Distance(p));
            return best;
        };
    }

    /// <summary>
    /// C-3's closed tent on built geometry: in the FRONT silhouette (seen along the body's forward axis at the hanger) and
    /// the SIDE silhouette (seen along its lateral axis), every 0.01 down each side's slabs from the hanger's lower edge (the
    /// tab's tuck above it is under the hanger) to its hem, the panel's projected section must meet the projected section of what is under it: the gap between the two
    /// (zero where they overlap: the panel stands in front of the body) is at most a touch. A silhouette column is
    /// marched in depth through the hang's own reach and the body's axis (<see cref="TentDepthMargin"/> past both), so
    /// what fills a gap is what lies behind that panel. Returns one line per side and view whose worst gap is sky, and
    /// prints every side's worst gap per view.
    /// </summary>
    private List<string> TentProblems(LayeredScene scene, LayerInstance hang, LayerForms forms)
    {
        var edge = LayeredBench.Hanger(scene.Look, hang) ?? throw new InvalidOperationException($"{hang.PieceId} has no hanger");
        var (centre, d0) = LayeredBench.Axis(edge.Part, edge.S, 0);
        var up = new Vector3(0, 1, 0);
        var fwd = new Vector3(d0.X, 0, d0.Z).Normalized();
        var lat = fwd.Cross(up).Normalized();
        var support = TentSupport(scene, hang);
        var problems = new List<string>();
        var sides = SidesOf(hang, forms);
        Assert.NotEmpty(sides);
        var lines = new ConcurrentBag<(string Side, string View, double Worst, double AtY)>();
        Parallel.ForEach(sides, new ParallelOptions { MaxDegreeOfParallelism = 6 }, kv =>
        {
            var boxes = kv.Value;
            var corners = boxes.SelectMany(b => Enumerable.Range(0, 8).Select(b.Corner)).ToList();
            // From the hanger's lower edge down: the tuck above it lies under the hanger, which hides it from every view.
            var top = Math.Min(corners.Max(c => c.Y), centre.Y) - 0.004;
            var bottom = corners.Min(c => c.Y) + 0.004;
            foreach (var (view, v, h) in new[] { ("front", fwd, lat), ("side", lat, fwd) })
            {
                var worst = 0.0;
                var at = double.NaN;
                for (var y = top; y >= bottom; y -= 0.01)
                {
                    var g = SilhouetteGap(support, boxes, y, h, v, centre);
                    if (double.IsFinite(g) && g > worst || double.IsPositiveInfinity(g)) { worst = g; at = y; }
                }
                lines.Add((kv.Key, view, worst, at));
            }
        });
        foreach (var (side, view, worst, at) in lines.OrderBy(l => double.Parse(l.Side, System.Globalization.CultureInfo.InvariantCulture)).ThenBy(l => l.View, StringComparer.Ordinal))
        {
            _out.WriteLine($"{hang.PieceId} side {side} {view}: worst sky {worst:0.0000}{(double.IsFinite(at) ? $" at y {at:0.000}" : "")}");
            if (worst > Touch) problems.Add($"{hang.PieceId} side {side}: {worst:0.0000} of sky between it and what is under it in the {view} silhouette at y {at:0.000} (C-3: a closed tent)");
        }
        return problems;
    }

    /// <summary>The gap in one silhouette row (plan): the boxes' section at height <paramref name="y"/> projected on
    /// <paramref name="h"/>, against the support's silhouette in that row (any point of a depth column along
    /// <paramref name="v"/> inside the support); 0 where they overlap, NaN where the row misses the boxes.</summary>
    private static double SilhouetteGap(Func<Vector3, float> support, List<SlabBox> boxes, double y, Vector3 h, Vector3 v, Vector3 centre)
    {
        var pts = boxes.SelectMany(b => b.Section(y)).ToList();
        if (pts.Count == 0) return double.NaN;
        double a = pts.Min(p => p.Dot(h));
        double b = pts.Max(p => p.Dot(h));
        var cv = centre.Dot(v);
        var lo = Math.Min(cv, pts.Min(p => p.Dot(v))) - TentDepthMargin;
        var hi = Math.Max(cv, pts.Max(p => p.Dot(v))) + TentDepthMargin;
        var up = new Vector3(0, 1, 0);
        bool Column(double x)
        {
            for (var d = lo; d <= hi;)
            {
                var f = support(h * (float)x + v * (float)d + up * (float)y);
                if (f < 0) return true;
                // Marched in depth by the field's value, between 0.0015 and 0.006: the fused MASS fields are distance
                // estimates, not bounds (a smooth join reads long near a crease), so an uncapped step jumps the thin
                // crotch between the thighs; 0.006 is a touch, the finest sky the row judges. A non-finite value is
                // stepped over at the floor, never trusted.
                d += float.IsFinite(f) ? Math.Clamp(0.9 * f, 0.0015, Touch) : 0.0015;
            }
            return false;
        }
        for (var x = a; x <= b + 1e-9; x += TentStep)
            if (Column(x)) return 0;
        for (var off = TentStep; off <= 0.25; off += TentStep)
            if (Column(a - off) || Column(b + off)) return off;
        return double.PositiveInfinity;
    }

    /// <summary>T45's closed-tent row (C-3) on the toy heavy figure at T3: the mail skirt's every panel and both tasset
    /// pieces' every panel close their tents - no sky between a panel and the body or a lower worn layer in the front or
    /// side silhouette.</summary>
    [Fact]
    public void EveryHangClosesItsTent()
    {
        var scene = Heavy3.Value;
        var problems = new List<string>();
        foreach (var id in new[] { "chestplate.heavy.mail.skirt", "chestplate.heavy.rigid.tasset.R", "chestplate.heavy.rigid.tasset.L" })
        {
            var hang = scene.Layer(id);
            problems.AddRange(TentProblems(scene, hang, scene.Built(hang).Forms));
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>The same hangs built with their tent walls stripped (the panels as revision 4's first builder hung them:
    /// flared plates standing their standoff off the body): the flank tassets stand beside the narrowing thigh and the
    /// skirt's panels off the leg, and the row is red for every one.</summary>
    [Fact]
    public void AHangWithoutItsTentWallsShowsSky()
    {
        var scene = Heavy3.Value;
        foreach (var id in new[] { "chestplate.heavy.mail.skirt", "chestplate.heavy.rigid.tasset.R", "chestplate.heavy.rigid.tasset.L" })
        {
            var hang = scene.Layer(id);
            LayerForms Strip(LayerForms f)
                => f with
                {
                    Pieces = f.Pieces.Select(p => LayerBuilder.MakePiece(hang, p.Id, p.Forms.Where(x => !x.Id.Contains(".tent", StringComparison.Ordinal)).ToList())).ToList(),
                };
            var bare = LayeredBench.Build(scene.Look, hang, scene.Catalog, null, Strip);
            Assert.DoesNotContain(bare.Forms.Pieces.SelectMany(p => p.Forms), f => f.Id.Contains(".tent", StringComparison.Ordinal));
            var problems = TentProblems(scene, hang, bare.Forms);
            Assert.True(problems.Count > 0, $"{id} without its tent walls passed the closed-tent row: the check cannot fail");
        }
    }

    // ---- C-6: plies stack ---------------------------------------------------------------------------------------------

    /// <summary>The outer surface of an asset less its support's, sampled on its footprint (the stack it adds there).</summary>
    private static List<double> Stand(Func<Vector3, float> under, Func<Vector3, float> asset, IEnumerable<(string Part, double S, double Theta)> pts)
    {
        var list = new List<double>();
        foreach (var (part, s, th) in pts)
        {
            var (o, d) = LayeredBench.Axis(part, s, th);
            var a = LayeredBench.Ray(asset, o, d, 0.45, 0.002).Outer;
            var u = LayeredBench.Ray(under, o, d, 0.45, 0.002).Outer;
            if (double.IsFinite(a) && double.IsFinite(u)) list.Add(a - u);
        }
        return list;
    }

    [Fact]
    public void APlyOneLayerStandsItsDeltaOverPlyZero()
    {
        var scene = Heavy3.Value;
        var lames = scene.Layer("chestplate.heavy.lames.shoulder.R");
        var rerebrace = scene.Layer("chestplate.heavy.rigid.rerebrace.R");
        Assert.Equal(1, lames.Ply);
        Assert.Equal(0, rerebrace.Ply);
        var pts = Footprint(lames).Where(p => LayerCoverage.Contains(rerebrace.Cover, p.Part, p.S, p.Theta)).Where((_, i) => i % 2 == 0).ToList();
        Assert.NotEmpty(pts);
        var delta = scene.Catalog.Config.Strata["rigid"].Delta;
        var stands = Stand(scene.FieldOf(rerebrace), scene.FieldOf(lames), pts);
        _out.WriteLine($"lames over rerebrace: min {stands.Min():0.0000} mean {stands.Average():0.0000} (delta {delta})");
        Assert.True(stands.Min() >= delta - PlyTolerance, $"the ply-1 lames stand only {stands.Min():0.0000} over the ply-0 rerebrace (C-6: {delta})");
    }

    /// <summary>The same lames with their ply ignored (placed as if ply 0, the camail grown to the hauberk's own surface):
    /// they stand where the rerebrace does, inside it, and the row is red.</summary>
    [Fact]
    public void APlyIgnoredIsRed()
    {
        var scene = Heavy3.Value;
        var lames = scene.Layer("chestplate.heavy.lames.shoulder.R");
        var rerebrace = scene.Layer("chestplate.heavy.rigid.rerebrace.R");
        var flat = lames with { Ply = 0 };
        var place = LayeredBench.Placement(scene.Look, flat, scene.Catalog.Config);
        var built = LayeredBench.Build(scene.Look, lames, scene.Catalog, place);
        var pts = Footprint(lames).Where(p => LayerCoverage.Contains(rerebrace.Cover, p.Part, p.S, p.Theta)).Where((_, i) => i % 2 == 0).ToList();
        var stands = Stand(scene.FieldOf(rerebrace), LayeredBench.Union(built.Pieces.Select(p => p.Recipe)), pts);
        var delta = scene.Catalog.Config.Strata["rigid"].Delta;
        _out.WriteLine($"ply ignored: min {stands.Min():0.0000}");
        Assert.True(stands.Min() < delta - PlyTolerance, "lames built with their ply ignored still stand their delta over the rerebrace: the check cannot fail");
    }

    // ---- T95: the theta keys follow the stack ---------------------------------------------------------------------------

    private const string RobeOverPlate = """
{
  "metadata": { "purpose": "AR2a's T95 fixture: an arming coat, a FRONT-ONLY breastplate (the shipped cuirass held to chest and belly) and a robe over both" },
  "outfits": {
    "chestplate": {
      "heavy": { "baseMaterial": "item", "idiom": "plate",
               "wear": [ { "asset": "soft.arming" }, { "asset": "rigid.cuirass", "cover": ["chest", "belly"] }, { "asset": "over.robe" } ] }
    }
  }
}
""";

    private static readonly Lazy<LayeredScene> RobeScene = new(() =>
    {
        var c = LayeredBench.Catalog(new Dictionary<string, string> { ["t95"] = RobeOverPlate });
        return new LayeredScene(GearLayers.Resolve([LayeredBench.Compose(c, "chestplate", "heavy", 2)], c.Config), c);
    });

    /// <summary>The robe's outer surface less the bare body's at a point, and the plate's and the coat's.</summary>
    private static double Over(Func<Vector3, float> f, double s, double theta)
    {
        var (o, d) = LayeredBench.Axis("torso", s, theta);
        var body = LayeredBench.Ray(LayeredBench.Union([LayeredBench.BaseBody]), o, d, 0.45, 0.001).Outer;
        return LayeredBench.Ray(f, o, d, 0.45, 0.001).Outer - body;
    }

    private (double Front, double Back, double PlateFront, double CoatBack) RobeReads(Func<LayerForms, LayerForms>? mutate)
    {
        var scene = RobeScene.Value;
        var robe = scene.Layer("chestplate.heavy.over.robe");
        var plate = scene.Layer("chestplate.heavy.rigid.cuirass");
        var coat = scene.Layer("chestplate.heavy.soft.arming");
        var robeBuilt = mutate is null ? scene.Built(robe) : LayeredBench.Build(scene.Look, robe, scene.Catalog, null, mutate);
        var robeField = LayeredBench.Union(robeBuilt.Pieces.Select(p => p.Recipe));
        return (Over(robeField, 0.70, 0), Over(robeField, 0.70, 180), Over(scene.FieldOf(plate), 0.70, 0), Over(scene.FieldOf(coat), 0.70, 180));
    }

    [Fact]
    public void TheRobeStandsOnThePlateInFrontAndOnTheCoatBehind()
    {
        var scene = RobeScene.Value;
        var delta = scene.Layer("chestplate.heavy.over.robe").Profile.Delta;
        var (front, back, plate, coat) = RobeReads(null);
        _out.WriteLine($"robe front {front:0.0000} (plate {plate:0.0000}), back {back:0.0000} (coat {coat:0.0000}), own delta {delta}");
        // Request W4-3 #1, re-based (row W12, the request's own option 2: "assert the present-only stack"). Under
        // W4's "a hidden layer adds 0" (D116, StrataPlacer.Hidden), the front-only plate's WHOLE coverage lies
        // inside the robe's, so D116 hides it entirely (T95's own purpose, documented at
        // TheRobeHidesThePlatesSideEdgeFromBehind below: "armour under a robe reads as the robe's bulk"). The robe
        // therefore adds its own delta over the bare body everywhere it covers uniformly, front and back alike -
        // never the front-only plate's taller delta (the OLD assertion pinned exactly the retired WORN reading,
        // present plus every covered layer, which W4's done-when explicitly removed).
        Assert.True(Math.Abs(front - delta) <= LodHCell, $"the robe's front stands {front:0.0000}, not its own delta {delta} over the bare body");
        Assert.True(Math.Abs(back - delta) <= LodHCell, $"the robe's back stands {back:0.0000}, not its own delta {delta} over the bare body");
        // Under present-only semantics the robe has nothing left to vary by theta (the plate it would have varied
        // against is hidden whole, D116), so it builds flat, the same as the round arming coat: neither carries a
        // ThetaT key any longer (the OLD assertion pinned the retired reading, where the robe tracked the plate's
        // taller front against the coat's shorter back).
        Assert.DoesNotContain(scene.Built(scene.Layer("chestplate.heavy.over.robe")).Pieces, p => p.Recipe.CanonicalText().Contains("ThetaT", StringComparison.Ordinal));
        Assert.DoesNotContain(scene.Built(scene.Layer("chestplate.heavy.soft.arming")).Pieces, p => p.Recipe.CanonicalText().Contains("ThetaT", StringComparison.Ordinal));
    }

    /// <summary>The robe less the plate, outer surface to outer surface, over the plate's whole torso footprint (every 0.01 of
    /// s, every 2 degrees of theta, on the analytic fields), worst first.</summary>
    private static List<(double D, double S, double Theta)> RobeLessPlate(bool envelope)
    {
        var scene = RobeScene.Value;
        var robe = scene.Layer("chestplate.heavy.over.robe");
        var plate = scene.Layer("chestplate.heavy.rigid.cuirass");
        var built = envelope ? scene.Built(robe)
                             : LayeredBench.Build(scene.Look, robe, scene.Catalog, LayeredBench.Placement(scene.Look, robe, scene.Catalog.Config, envelope: false));
        var rf = LayeredBench.Union(built.Pieces.Select(p => p.Recipe));
        var pf = scene.FieldOf(plate);
        var list = new List<(double, double, double)>();
        for (var k = 0; k <= 100; k++)
            for (var th = 0.0; th < 360; th += 2)
            {
                var sv = k / 100.0;
                if (!LayerCoverage.Contains(plate.Cover, "torso", Math.Min(sv, 1 - 1e-6), th)) continue;
                var (o, d) = LayeredBench.Axis("torso", sv, th);
                var po = LayeredBench.Ray(pf, o, d, 0.45, 0.001).Outer;
                var ro = LayeredBench.Ray(rf, o, d, 0.45, 0.001).Outer;
                if (double.IsFinite(po) && double.IsFinite(ro)) list.Add((ro - po, sv, th));
            }
        return list.OrderBy(x => x.Item1).ToList();
    }

    /// <summary>T95's footprint row (AR2a): over the front-only plate's WHOLE footprint the robe stands outside the plate,
    /// at its edges too - the plate's half-open top end at s 0.93 and its sides at 75 degrees, where a key that read the
    /// stack only at itself let the chord to its neighbour sink inside the plate (request AR/2, item 5: the envelope). A
    /// cloth tent past an edge is allowed; poke-through is not.
    /// <para>RETIRED (request W4-3 #2, row W12, 2026-12-08, dated note): under W4's "a hidden layer adds 0" (D116,
    /// StrataPlacer.Hidden), T95's front-only plate has its WHOLE coverage inside the robe's, so it is hidden and
    /// never drawn (confirmed by this file's own <see cref="TheRobeHidesThePlatesSideEdgeFromBehind"/>: "the plate's
    /// whole coverage lies inside the robe's, so D116 hides it: the assembly never draws it"). A footprint clearance
    /// row judged against a surface the eye never sees tests nothing a poke-through could show; the retired
    /// envelope reading this case pinned (the robe standing clear of the plate's OWN surface) is carried instead by
    /// <see cref="TheRobeStandsOnThePlateInFrontAndOnTheCoatBehind"/>'s present-only reading (the robe's own delta
    /// over the bare body, uniformly).</para></summary>
    [Fact(Skip = "RETIRED (W4-3 #2, row W12, 2026-12-08): the front-only plate it measures against is entirely hidden " +
                 "by D116 and never drawn (T95's own purpose); see TheRobeStandsOnThePlateInFrontAndOnTheCoatBehind")]
    public void TheRobeNeverSinksIntoThePlateAtItsEdges()
    {
        var reads = RobeLessPlate(envelope: true);
        foreach (var r in reads.Take(8)) _out.WriteLine($"robe - plate {r.D:0.0000} at s {r.S:0.00} theta {r.Theta:0}");
        _out.WriteLine($"{reads.Count} points; under 0: {reads.Count(r => r.D < 0)}");
        Assert.True(reads.Count > 500, "the plate's footprint was not read");
        Assert.True(reads[0].D >= RobeClear, $"the robe sinks into the plate: {reads[0].D:0.0000} at s {reads[0].S:0.00}, theta {reads[0].Theta:0}");
    }

    /// <summary>The literal keys (the stack read only AT each key, StrataPlacer.ThetaKeys today): the robe sinks into the
    /// plate at its top end, and the footprint row is red.</summary>
    [Fact]
    public void TheRobeOnLiteralKeysSinksIntoThePlate()
    {
        var reads = RobeLessPlate(envelope: false);
        foreach (var r in reads.Take(4)) _out.WriteLine($"literal keys: robe - plate {r.D:0.0000} at s {r.S:0.00} theta {r.Theta:0}");
        Assert.True(reads[0].D < RobeClear, "a robe on literal keys clears the plate everywhere: the footprint row cannot fail");
    }

    /// <summary>The least the robe's outer surface may stand over the plate's: half its delta (0.016 / 2), so the cloth is
    /// never drawn into the plate's facets at LOD0 (a cell's sag on a thin shell is 0.005-0.008, FX-2S).</summary>
    private const double RobeClear = 0.008;

    /// <summary>The robe with its theta keys ignored (every shell's thetaT stripped): its front stands at the round shell's
    /// height, inside the plate - the revision-4 sector-shell flaw's mirror - and the case's check is red.</summary>
    [Fact]
    public void TheRobeWithItsThetaKeysIgnoredIsRed()
    {
        static LayerForms Strip(LayerForms f)
        {
            foreach (var p in f.Pieces)
                foreach (var form in p.Forms)
                    form.Json.Remove("thetaT");
            return f;
        }
        var scene = RobeScene.Value;
        var delta = scene.Layer("chestplate.heavy.over.robe").Profile.Delta;
        var (front, _, plate, _) = RobeReads(Strip);
        _out.WriteLine($"keys ignored: robe front {front:0.0000}, plate {plate:0.0000}");
        Assert.True(Math.Abs(front - (plate + delta)) > LodHCell, "a robe with no theta keys still stands on the plate: the check cannot fail");
        Assert.True(front < plate, "with no keys the robe's front should sit inside the plate");
    }

    // ---- the plate's side edge past the robe's flank (AR2a's review, finding 7; request AR/3 item 2) ------------------

    /// <summary>
    /// A z-buffer of a scene's built LOD0 meshes (the body and the given layers' pieces, as the mesher makes them) seen from
    /// BEHIND, orthographic along +x on a <paramref name="cell"/> grid over (y, z): the number of cells whose nearest surface
    /// belongs to a layer of <paramref name="stratum"/>, and the box they span. The picture is the ground truth here: a
    /// field read along rays from the torso axis meets the robe's SLEEVE beside the flank and reads it as the robe's
    /// width (AR2a-fix's probe: the robe's "flank" at theta 80-100 came out 0.25-0.36 out, the arm), so the case reads the
    /// meshes the way the picture does.
    /// </summary>
    private static (int Cells, string Where) ShowsFromBehind(LayeredScene scene, IEnumerable<LayerInstance> drawn, string stratum, double cell = 0.004)
    {
        var cfg = PeopleShipped.Config.Value;
        var par = new ParallelOptions { MaxDegreeOfParallelism = 4 };
        var meshes = new List<(bool Mine, BodyArrays A)> { (false, BodyMesher.Build(LayeredBench.BaseBody, cfg, 0, par, out _)) };
        foreach (var inst in drawn)
            foreach (var piece in scene.Built(inst).Pieces)
                meshes.Add((inst.Stratum == stratum, BodyMesher.Build(piece.Recipe, cfg, 0, par, out _)));
        var all = meshes.SelectMany(m => m.A.Positions).ToList();
        double y0 = all.Min(v => v.Y), z0 = all.Min(v => v.Z);
        var ny = (int)Math.Ceiling((all.Max(v => v.Y) - y0) / cell) + 1;
        var nz = (int)Math.Ceiling((all.Max(v => v.Z) - z0) / cell) + 1;
        var depth = new double[ny, nz];
        var mine = new bool[ny, nz];
        for (var i = 0; i < ny; i++) for (var j = 0; j < nz; j++) depth[i, j] = double.PositiveInfinity;
        foreach (var (isMine, a) in meshes)
            for (var t = 0; t + 2 < a.IndicesCcw.Length; t += 3)
            {
                var p0 = a.Positions[a.IndicesCcw[t]];
                var p1 = a.Positions[a.IndicesCcw[t + 1]];
                var p2 = a.Positions[a.IndicesCcw[t + 2]];
                // Barycentrics in the (y, z) plane; the viewer stands at -x, so the nearest surface has the least x.
                double ay = p0.Y, az = p0.Z, by = p1.Y, bz = p1.Z, cy = p2.Y, cz = p2.Z;
                var den = (bz - cz) * (ay - cy) + (cy - by) * (az - cz);
                if (Math.Abs(den) < 1e-14) continue;
                var i0 = Math.Max(0, (int)Math.Floor((Math.Min(ay, Math.Min(by, cy)) - y0) / cell));
                var i1 = Math.Min(ny - 1, (int)Math.Ceiling((Math.Max(ay, Math.Max(by, cy)) - y0) / cell));
                var j0 = Math.Max(0, (int)Math.Floor((Math.Min(az, Math.Min(bz, cz)) - z0) / cell));
                var j1 = Math.Min(nz - 1, (int)Math.Ceiling((Math.Max(az, Math.Max(bz, cz)) - z0) / cell));
                for (var i = i0; i <= i1; i++)
                    for (var j = j0; j <= j1; j++)
                    {
                        double y = y0 + i * cell, z = z0 + j * cell;
                        var l0 = ((bz - cz) * (y - cy) + (cy - by) * (z - cz)) / den;
                        var l1 = ((cz - az) * (y - cy) + (ay - cy) * (z - cz)) / den;
                        var l2 = 1 - l0 - l1;
                        if (l0 < 0 || l1 < 0 || l2 < 0) continue;
                        var x = l0 * p0.X + l1 * p1.X + l2 * p2.X;
                        if (x < depth[i, j]) { depth[i, j] = x; mine[i, j] = isMine; }
                    }
            }
        var hits = new List<(double Y, double Z)>();
        for (var i = 0; i < ny; i++) for (var j = 0; j < nz; j++) if (mine[i, j]) hits.Add((y0 + i * cell, z0 + j * cell));
        return (hits.Count, hits.Count == 0 ? "" : $"y {hits.Min(h => h.Y):0.000}-{hits.Max(h => h.Y):0.000}, |z| {hits.Min(h => Math.Abs(h.Z)):0.000}-{hits.Max(h => Math.Abs(h.Z)):0.000}");
    }

    /// <summary>
    /// What the grey band of plate beside and below the robe's sleeve is (z2_robe_zoom.png, right panel; AR2a's review,
    /// finding 7). T95's cuirass covers the chest and belly to 75 degrees either side of the front, where its flat side
    /// wall stands about 0.058 over the body, and the robe's keys past that edge drop to the arming coat's within one key
    /// step, so the plate's side edge projects LATERALLY past the robe's flank, which no radial footprint row can see.
    /// But the plate's whole coverage lies inside the robe's, so D116 (StrataPlacer.Hidden) HIDES it: the assembly never
    /// draws it, and the robe stands on its envelope unseen (T95's purpose: armour under a robe reads as the robe's bulk).
    /// The picture drew it because AR2a's dump drew every outfit layer, hidden ones included; so did its flute spikes
    /// (request AR/3's evidence; AR/3 itself stands for a plate only partly under an upper stratum, which D116 leaves
    /// drawn). Read on the built meshes from BEHIND, where the front-only plate can only show past the robe's flank: the
    /// DRAWN look shows no plate cell, and the same scene drawn with its hidden layers shows the band (the check sees it).
    /// A plate that is drawn is by D116 not inside the robe's coverage, so its edge past the robe is visible by design.
    /// W9 (request W9-2 item 2): the band that showed with the hidden layers drawn was the medial ridge's splayed staves
    /// (ARfix2's pictures). The ridge is now ONE keel lying on its host (PGS D206, ARfix2-1), so with the hidden layers
    /// drawn the robe covers the plate too, and that count is printed. The check's sight is shown on the plate itself:
    /// the same scene with the robe taken away shows the plate's shoulder and side from behind (252 cells at W9), so a
    /// plate that showed past the robe would be seen.
    /// </summary>
    /// <summary>The robe's stratum (the over layer the scene's robe is worn in).</summary>
    private const string RobeStratum = "over";

    [Fact]
    public void TheRobeHidesThePlatesSideEdgeFromBehind()
    {
        var scene = RobeScene.Value;
        Assert.Contains("chestplate.heavy.rigid.cuirass", scene.Look.Hidden);
        var (drawn, _) = ShowsFromBehind(scene, scene.Look.Layers, "rigid");
        var (all, where) = ShowsFromBehind(scene, scene.Worn, "rigid");
        var (bare, bareWhere) = ShowsFromBehind(scene, scene.Worn.Where(l => l.Stratum != RobeStratum), "rigid");
        _out.WriteLine($"plate cells showing from behind: drawn look {drawn}; with its hidden layers drawn {all} ({where}); with the robe taken away {bare} ({bareWhere})");
        Assert.True(drawn == 0, $"the drawn look shows the plate from behind over {drawn} cells of 4 mm");
        Assert.True(bare > 50, $"with the robe taken away, the plate shows from behind over only {bare} cells: the check cannot see the band");
    }

    // ---- an upper hang outside the hangs under it (request AR/4) -------------------------------------------------------

    /// <summary>A hang's panel and tab slabs by side (its tent walls left out: the panel's own faces are what another hang
    /// must stand outside of).</summary>
    private static List<SlabBox> PanelsOf(LayerInstance hang, LayerForms forms)
        => forms.Pieces.SelectMany(p => p.Forms)
                .Where(f => f.PartKind == "slab" && f.Id.StartsWith(hang.PieceId + ".side", StringComparison.Ordinal))
                .Select(SlabBox.Of).ToList();

    /// <summary>How far (plan) the lower hang's panels stand in FRONT of the upper hang's inner face, worst over the upper's
    /// panels: each panel's inner face (its centre less its outward half-axis) sampled 5 across and 9 down, each sample
    /// marched outward along the panel's normal through 0.06; the first lower-panel material met in front of the inner
    /// face is a protrusion of that depth, 0 where the lower hang lies behind the upper or beside it.</summary>
    private static (double Worst, string Where) Protrusion(List<SlabBox> upper, List<SlabBox> lower)
    {
        var worst = 0.0;
        var where = "";
        foreach (var box in upper)
        {
            var n = box.X.Normalized();
            for (var j = -4; j <= 4; j++)
                for (var k = -2; k <= 2; k++)
                {
                    var p = box.C - box.X + box.Y * (j / 4f) + box.Z * (k / 2f);
                    var hit = 0.0;
                    for (var t = 0.0; t <= 0.06; t += 0.001)
                    {
                        var q = p + n * (float)t;
                        if (lower.Any(b => b.Distance(q) < 0)) hit = t;
                    }
                    if (hit > worst) { worst = hit; where = $"({p.X:0.000}, {p.Y:0.000}, {p.Z:0.000})"; }
                }
        }
        return (worst, where);
    }

    /// <summary>
    /// Request AR/4 (AR2a-fix, from its T3 and T4 pictures): the tassets hung INSIDE the mail skirt. A hang's hinge offset
    /// (D72, the placement's <c>Hinges</c>) was the largest t under it on the leg over s 0-0.6, which counts the shells and
    /// patches there and never a lower hang's panels, which stand off the leg by their own hinge, standoff, thickness and
    /// flare; so the rigid tassets (standoff 0) hinged just outside the cuisses and the mail skirt's panels (standoff
    /// 0.010-0.030, 0.008 thick, flared) hung through them. With the bench's rule (<see cref="LayeredBench.HingeOffset"/>:
    /// a lower hang's reach at a side within 45 degrees, on the same written-side key, is its hinge plus standoff plus
    /// thickness plus length sin flare) every tasset panel's inner face stands outside the skirt's panels under it.
    /// </summary>
    [Fact]
    public void ATassetHangsOutsideTheMailSkirt()
    {
        var scene = Heavy3.Value;
        var skirt = PanelsOf(scene.Layer("chestplate.heavy.mail.skirt"), scene.Built(scene.Layer("chestplate.heavy.mail.skirt")).Forms);
        Assert.NotEmpty(skirt);
        foreach (var id in new[] { "chestplate.heavy.rigid.tasset.R", "chestplate.heavy.rigid.tasset.L" })
        {
            var tasset = scene.Layer(id);
            var (worst, where) = Protrusion(PanelsOf(tasset, scene.Built(tasset).Forms), skirt);
            _out.WriteLine($"{id}: the mail skirt stands {worst:0.0000} in front of its inner face at {where}");
            Assert.True(worst <= Touch, $"{id} hangs inside the mail skirt: its panels stand {worst:0.0000} in front of the tasset's inner face at {where} (request AR/4)");
        }
    }

    /// <summary>The same tassets on hinges blind to the hangs under them (the rule as LookOutfit writes it today): the mail
    /// skirt's panels stand through the tasset, and the row is red.</summary>
    [Fact]
    public void ATassetOnHingesBlindToTheSkirtHangsInsideIt()
    {
        var scene = Heavy3.Value;
        var skirt = PanelsOf(scene.Layer("chestplate.heavy.mail.skirt"), scene.Built(scene.Layer("chestplate.heavy.mail.skirt")).Forms);
        var tasset = scene.Layer("chestplate.heavy.rigid.tasset.R");
        var blind = LayeredBench.Build(scene.Look, tasset, scene.Catalog, LayeredBench.Placement(scene.Look, tasset, scene.Catalog.Config, lowerHangs: false));
        var (worst, where) = Protrusion(PanelsOf(tasset, blind.Forms), skirt);
        _out.WriteLine($"blind hinges: the mail skirt stands {worst:0.0000} in front of the tasset's inner face at {where}");
        Assert.True(worst > Touch, "a tasset hinged blind to the mail skirt still hangs outside it: the check cannot fail");
    }

    // ---- C-4: free children root --------------------------------------------------------------------------------------

    /// <summary>The builder's C-4 notice names the fraction and the row (LayerBuilder.Children).</summary>
    private const string ChildRootNotice = "C-4 asks";

    /// <summary>An outfit file whose light helmet is the shipped soft cap and nothing else.</summary>
    private const string CapOutfit
        = "{ \"metadata\": { \"purpose\": \"c4\" }, \"outfits\": { \"helmet\": { \"light\": { \"baseMaterial\": \"leather\", \"idiom\": \"hood\", \"wear\": [ { \"asset\": \"soft.cap\" } ] } } } }";

    /// <summary>The shipped gear-layers.json with soft.cap's bill slab centred <paramref name="forward"/> of the brow point
    /// (null: the shipped row untouched). The row lives on the ASSET, so the fixture edits it there; everything else
    /// (half box, tip, anchor) stays the shipped row's.</summary>
    private static string? CapLayers(double? forward)
    {
        if (forward is not { } f) return null;
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(Env.Root, "Definitions.JSON", GearLayersConfig.LayersFile)))!;
        var bill = root["assets"]!["soft.cap"]!["parts"]!.AsArray().Single(p => (string?)p!["id"] == "bill")!;
        bill["center"] = new JsonArray(f, 0.0, 0.0);
        return root.ToJsonString();
    }

    private static LayeredBench.Built BuiltCap(double? forward)
    {
        var c = LayeredBench.Catalog(new Dictionary<string, string> { ["c4"] = CapOutfit }, layers: CapLayers(forward));
        var look = GearLayers.Resolve([LayeredBench.Compose(c, "helmet", "light", 2)], c.Config);
        var cap = look.ByPiece("helmet.light.soft.cap") ?? throw new InvalidOperationException("no soft cap in the fixture look");
        return LayeredBench.Build(look, cap, c);
    }

    /// <summary>C-4 on a rooted child: the cap's bill with its slab centred on the brow point (half its box inside the cap)
    /// is a MASS child the builder places with no root notice.</summary>
    [Fact]
    public void AChildRootedInItsHostRaisesNoNotice()
    {
        var b = BuiltCap(0.0);
        foreach (var n in b.Notices) _out.WriteLine(n);
        Assert.Contains(b.Forms.Pieces.SelectMany(p => p.Forms), f => f.Id.EndsWith(".bill", StringComparison.Ordinal) && f.IsMass);
        Assert.DoesNotContain(b.Notices, n => n.Contains(ChildRootNotice, StringComparison.Ordinal));
    }

    /// <summary>The fixture: the same bill offset 0.080 forward of the brow, its whole box clear of the cap. One notice
    /// names the part, its root fraction and C-4's number; the bill is still drawn where its row puts it (D21).</summary>
    [Fact]
    public void AChildOffsetClearOfItsHostIsRed()
    {
        var b = BuiltCap(0.080);
        var notices = b.Notices.Where(n => n.Contains(ChildRootNotice, StringComparison.Ordinal)).ToList();
        foreach (var n in notices) _out.WriteLine(n);
        Assert.Single(notices);
        Assert.Contains("'helmet.light.soft.cap.bill'", notices[0], StringComparison.Ordinal);
        Assert.Contains("rooted 0%", notices[0], StringComparison.Ordinal);
        Assert.Contains(b.Forms.Pieces.SelectMany(p => p.Forms), f => f.Id.EndsWith(".bill", StringComparison.Ordinal) && f.IsMass);
    }

    /// <summary>The shipped soft cap's bill (gear-layers.json: revision 3's slab, R.x + 0.045 forward of the brow) as the
    /// builder measures it: printed, and its notices with it, so the data slot reads the row's root here rather than in
    /// a picture. Not asserted: the row is data, and a short root is the data slot's finding, not the builder's.</summary>
    [Fact]
    public void TheShippedCapsBillReportsItsRoot()
    {
        var b = BuiltCap(null);
        var notices = b.Notices.Where(n => n.Contains(ChildRootNotice, StringComparison.Ordinal)).ToList();
        _out.WriteLine(notices.Count == 0 ? "the shipped bill roots at least 25% in its cap" : string.Join("\n", notices));
        Assert.Contains(b.Forms.Pieces.SelectMany(p => p.Forms), f => f.Id.EndsWith(".bill", StringComparison.Ordinal) && f.IsMass);
    }
}
