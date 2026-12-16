using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// The fixture hosts of the detail builder's tests (PEOPLE_AND_GEAR_BUILD_SPEC 14.1.3.1 row F2b; 3.7.3, 3.8.4, 3.9.6):
/// fixtures/detail-hosts.json's analytic surfaces turned into placed forms - a sampled (s, theta) grid, the anchor field
/// DetailBuilder.FieldOf derives from it, the same analytic shape as the seat surface, the host's joint and chart.
///
/// WHY ANALYTIC HOSTS. The armor and held composers that publish real anchors are the tracks' (AR2a's AssetField,
/// WE2a's held anchors), built after the Foundation freezes. The builder must be proven before them, on hosts whose
/// every length, normal and seat is known by hand: a plane's lower edge is exactly its width long, a cylinder's seat
/// distance is exactly |radial| - R, so a count, a pitch or a standoff is checked against arithmetic, not against a
/// second implementation of the same placement.
/// </summary>
internal static class DetailFixture
{
    internal static string FixtureDir => Path.Combine(BodyTestGates.GodotRoot, "tests", "Game1.Visual.Tests", "fixtures");

    private static readonly Lazy<JsonArray> HostRows = new(() =>
        (JsonNode.Parse(File.ReadAllText(Path.Combine(FixtureDir, "detail-hosts.json")))!["hosts"] as JsonArray)
        ?? throw new InvalidDataException("detail-hosts.json has no hosts array"));

    /// <summary>Every fixture host id, in file order.</summary>
    internal static IReadOnlyList<string> HostIds => HostRows.Value.Select(h => Str(h!["id"])).ToList();

    internal static JsonObject Row(string id)
        => HostRows.Value.OfType<JsonObject>().FirstOrDefault(h => Str(h["id"]) == id)
           ?? throw new KeyNotFoundException($"no fixture host '{id}' in detail-hosts.json");

    /// <summary>The shipped detail library, through F2a's loader (the one table; spec 3.7.10).</summary>
    internal static readonly Lazy<GearDetailsConfig> Lib = new(() =>
    {
        var (cfg, warning, notices) = GearDetailsConfig.Load(Env.Root);
        Assert.True(cfg is not null, $"gear-details*.json did not load: {warning}; {string.Join("; ", notices)}");
        return cfg!;
    });

    /// <summary>
    /// W9 (request W9-2 item 2): the shipped library with the PRE-W9 ladders of the modules that stood as relief at LOD-H
    /// and LOD0 before W9 painted them (film), and the rivet's pre-W9 head radius (rOverPitch 0.28): rivet relief, relief,
    /// byDepth; roll and strap relief, relief, relief; setting relief at every chart level; a.quilt and a.segment relief at
    /// LOD-H and LOD0, a.lace relief at LOD-H. Each keeps W9's far rung (tint, the word the reader asks for at LOD1).
    /// WHY: the cases that test the builder's MECHANICS (seating, keep-outs, joints, degrade, budgets, edge kits, the
    /// bake) need a vehicle WITH GEOMETRY, and the shipped rivet, roll and strap were that vehicle; under W9 they draw none.
    /// This keeps each case testing its own law on the same vehicle, the rows overridden in memory on a fresh load, so the
    /// shipped library (and every case that reads it) is untouched.
    /// </summary>
    internal static readonly Lazy<GearDetailsConfig> ReliefLib = new(() => WithRelief(LoadFresh()));

    /// <summary>A fresh load of the shipped library (its own instance, which <see cref="WithRelief"/> may edit).</summary>
    internal static GearDetailsConfig LoadFresh()
    {
        var (cfg, warning, notices) = GearDetailsConfig.Load(Env.Root);
        Assert.True(cfg is not null, $"gear-details*.json did not load: {warning}; {string.Join("; ", notices)}");
        return cfg!;
    }

    /// <summary>The pre-W9 relief ladders (v, lodH, lod0, lod1, lod2) of <see cref="ReliefLib"/>, by module.</summary>
    internal static readonly IReadOnlyDictionary<string, string[]> ReliefLadders = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["rivet"] = ["relief", "relief", "byDepth", "tint", "none"],
        ["roll"] = ["relief", "relief", "relief", "tint", "none"],
        ["strap"] = ["relief", "relief", "relief", "tint", "none"],
        ["setting"] = ["relief", "relief", "relief", "none", "none"],
        ["a.quilt"] = ["none", "relief", "relief", "tint", "none"],
        ["a.lace"] = ["none", "relief", "film", "none", "none"],
        ["a.segment"] = ["none", "relief", "relief", "tint", "none"],
    };

    /// <summary>
    /// <paramref name="cfg"/> (a library of the caller's own, never the shared <see cref="Lib"/>) with
    /// <see cref="ReliefLadders"/> written over its rows and the rivet's worn rOverPitch at its pre-W9 0.28, in place.
    /// The owner's dated stop-gap (QUESTIONS 10 (b)) caps the shipped rivet, roll and strap at the mesher floor through
    /// their worn blocks' reliefMax; the pre-W9 relief form had no cap, so the key is dropped from every row written here,
    /// and each mechanism case keeps the heights its law was written against.
    /// </summary>
    internal static GearDetailsConfig WithRelief(GearDetailsConfig cfg)
    {
        var modules = (Dictionary<string, ModuleRow>)cfg.Modules;
        foreach (var (id, l) in ReliefLadders)
            if (modules.TryGetValue(id, out var row))
            {
                var uncapped = row.Worn;
                if (uncapped is not null && uncapped.ContainsKey(DetailBuilder.ReliefMaxKey))
                {
                    uncapped = (JsonObject)uncapped.DeepClone();
                    uncapped.Remove(DetailBuilder.ReliefMaxKey);
                }
                modules[id] = row with { Depth = new DepthLadder([l[0]], [l[1]], [l[2]], [l[3]], [l[4]]), Worn = uncapped };
            }
        var rivet = modules["rivet"];
        var worn = (JsonObject)rivet.Worn!.DeepClone();
        worn["rOverPitch"] = 0.28;
        modules["rivet"] = rivet with { Worn = worn };
        return cfg;
    }

    /// <summary>The shipped creature-body config, whose ParsePart every DETAIL part must pass (spec 5.2).</summary>
    internal static readonly Lazy<BodyConfig> Body = new(() =>
    {
        var (cfg, warning, _) = BodyConfig.Load(Env.Root);
        Assert.True(cfg is not null, $"creature-bodies config did not load: {warning}");
        return cfg!;
    });

    internal static bool IsHeld(string id) => Str(Row(id)["block"]) == "held";

    /// <summary>
    /// A placed host at <paramref name="tier"/>: its grid and field from the fixture, its analytic seat (optionally
    /// wrapped: a standoff fixture), its joint and chart, its glyph keep-outs. <paramref name="scale"/> overrides the
    /// worn gearScale (T55: detail is gear-sized); <paramref name="anchorLift"/> publishes every anchor that far off
    /// its surface along the normal (a publisher's error the builder's seating must absorb).
    /// </summary>
    internal static DetailBuilder.PlacedForm Host(string id, int tier, float? scale = null,
                                                   Func<DetailBuilder.ISeatSurface, DetailBuilder.ISeatSurface>? wrapSeat = null,
                                                   bool player = true, float anchorLift = 0f)
    {
        var row = Row(id);
        var (grid, seat) = Shape(row);
        var field = DetailBuilder.FieldOf(id, grid, Spec(row));
        if (anchorLift != 0f)
            field = field with
            {
                Anchors = field.Anchors.Select(a => a with
                {
                    Samples = a.Samples.Select(s => s with { P = s.P + s.N * anchorLift }).ToList(),
                }).ToList(),
            };
        var block = Str(row["block"]) == "held" ? GearGrammar.SizeBlock.Held : GearGrammar.SizeBlock.Worn;
        var material = Str(row["material"]);
        var family = Lib.Value.ByMaterial.TryGetValue(material, out var f) ? f : material;
        var chart = row["chart"]!.AsObject();
        var keepOuts = (row["keepouts"] as JsonArray ?? []).OfType<JsonObject>().Select(k => new DetailBuilder.KeepOut(
            Str(k["reason"]), Str(k["part"]), Num(k["s"]![0]), Num(k["s"]![1]), Num(k["theta"]![0]), Num(k["theta"]![1]))).ToList();
        return new DetailBuilder.PlacedForm(id, Str(row["kind"]), Str(row["stratum"]), (int)Num(row["ply"]), family,
                                            Str(row["class"]), block, tier, player, scale ?? Num(row["scale"]), field,
                                            wrapSeat is null ? seat : wrapSeat(seat), keepOuts)
        {
            Rides = [new DetailBuilder.RideSpan(Str(row["part"]), 1f, Str(row["joint"]))],
            Charts = [new DetailBuilder.PartChart(Str(row["part"]), Num(chart["lengthTiles"]), Num(chart["turnTiles"]), Num(chart["unitTiles"]))],
        };
    }

    /// <summary>The analytic seat of a host (its outermost present surface: the fixture has one stratum).</summary>
    internal static DetailBuilder.ISeatSurface Seat(string id) => Shape(Row(id)).Seat;

    /// <summary>The fixture's grid, sampled from its analytic shape, and that shape as a signed-distance seat.</summary>
    internal static (DetailBuilder.SurfaceGrid Grid, DetailBuilder.ISeatSurface Seat) Shape(JsonObject row)
    {
        var shape = row["shape"]!.AsObject();
        var g = row["grid"]!.AsObject();
        var (s0, s1) = (Num(g["s"]![0]), Num(g["s"]![1]));
        var (t0, t1) = (Num(g["theta"]![0]), Num(g["theta"]![1]));
        var rows = (int)Num(g["rows"]);
        var cols = (int)Num(g["cols"]);
        var S = Enumerable.Range(0, rows).Select(i => s0 + (s1 - s0) * i / (rows - 1)).ToList();
        var Th = Enumerable.Range(0, cols).Select(j => t0 + (t1 - t0) * j / (cols - 1)).ToList();
        var P = new List<Vector3>(rows * cols);
        var N = new List<Vector3>(rows * cols);
        DetailBuilder.ISeatSurface seat;
        switch (Str(shape["type"]))
        {
            case "plane":
            {
                var o = V(shape["origin"]);
                var (u, v) = (V(shape["u"]), V(shape["v"]));
                var (u0, u1) = (Num(shape["uSpan"]![0]), Num(shape["uSpan"]![1]));
                var (v0, v1) = (Num(shape["vSpan"]![0]), Num(shape["vSpan"]![1]));
                // Outward is dP/ds x dP/dtheta (a torso cylinder's rule, applied to a plane): the face whose rows run
                // up and whose columns run across lies with its outward normal toward the viewer.
                var n = (v * (v1 - v0)).Cross(u * (u1 - u0)).Normalized();
                for (var i = 0; i < rows; i++)
                    for (var j = 0; j < cols; j++)
                    {
                        var fs = (S[i] - s0) / (s1 - s0);
                        var ft = (Th[j] - t0) / (t1 - t0);
                        P.Add(o + u * (u0 + (u1 - u0) * ft) + v * (v0 + (v1 - v0) * fs));
                        N.Add(n);
                    }
                seat = new PlaneSeat(o, n);
                break;
            }
            case "cylinder":
            {
                var o = V(shape["origin"]);
                var axis = V(shape["axis"]).Normalized();
                var (a0, a1) = (Num(shape["axisSpan"]![0]), Num(shape["axisSpan"]![1]));
                var r = Num(shape["radius"]);
                var (e1, e2) = (V(shape["e1"]), V(shape["e2"]));
                for (var i = 0; i < rows; i++)
                    for (var j = 0; j < cols; j++)
                    {
                        var fs = (S[i] - s0) / (s1 - s0);
                        var th = Mathf.DegToRad(Th[j]);
                        var radial = e1 * Mathf.Cos(th) + e2 * Mathf.Sin(th);
                        P.Add(o + axis * (a0 + (a1 - a0) * fs) + radial * r);
                        N.Add(radial);
                    }
                seat = new CylinderSeat(o, axis, r, e1);
                break;
            }
            case "dome":
            {
                var c = V(shape["centre"]);
                var pole = V(shape["pole"]).Normalized();
                var r = Num(shape["radius"]);
                var (p0, p1) = (Num(shape["polar"]![0]), Num(shape["polar"]![1]));
                var (e1, e2) = (V(shape["e1"]), V(shape["e2"]));
                for (var i = 0; i < rows; i++)
                    for (var j = 0; j < cols; j++)
                    {
                        var fs = (S[i] - s0) / (s1 - s0);
                        var phi = Mathf.DegToRad(p0 + (p1 - p0) * fs);
                        var th = Mathf.DegToRad(Th[j]);
                        var dir = pole * Mathf.Cos(phi) + (e1 * Mathf.Cos(th) + e2 * Mathf.Sin(th)) * Mathf.Sin(phi);
                        P.Add(c + dir * r);
                        N.Add(dir);
                    }
                seat = new SphereSeat(c, r);
                break;
            }
            case "disc":
            {
                var c = V(shape["centre"]);
                var n = V(shape["normal"]).Normalized();
                var (r0, r1) = (Num(shape["radii"]![0]), Num(shape["radii"]![1]));
                var (e1, e2) = (V(shape["e1"]), V(shape["e2"]));
                for (var i = 0; i < rows; i++)
                    for (var j = 0; j < cols; j++)
                    {
                        var fs = (S[i] - s0) / (s1 - s0);
                        var th = Mathf.DegToRad(Th[j]);
                        P.Add(c + (e1 * Mathf.Cos(th) + e2 * Mathf.Sin(th)) * (r0 + (r1 - r0) * fs));
                        N.Add(n);
                    }
                seat = new PlaneSeat(c, n);
                break;
            }
            default: throw new InvalidDataException($"unknown fixture shape '{Str(shape["type"])}'");
        }
        var grid = new DetailBuilder.SurfaceGrid(Str(row["part"]), S, Th, P, N, g["closedTheta"]?.GetValue<bool>() ?? false);
        return (grid, seat);
    }

    /// <summary>What the host publishes besides its grid (FieldSpec), from the fixture: the classifier's flags only.</summary>
    internal static DetailBuilder.FieldSpec Spec(JsonObject row)
    {
        var edges = (row["edges"] as JsonArray ?? []).OfType<JsonObject>().Select(e => (
            Enum.Parse<DetailBuilder.GridSide>(Str(e["side"])),
            new DetailBuilder.EdgeFlags(Lowest: Bool(e["lowest"]), Covered: Bool(e["covered"]), Inner: Bool(e["inner"]),
                                        Cut: Bool(e["cut"]), AtAxilla: Bool(e["axilla"]), AtNeck: Bool(e["neck"]),
                                        Declared: e["declared"]?.GetValue<string>(), Suffix: e["suffix"]?.GetValue<string>()))).ToList();
        var lines = (row["lines"] as JsonArray ?? []).OfType<JsonObject>().Select(l => new DetailBuilder.GridLine(
            GearGrammar.AnchorOf(Str(l["kind"]))!.Value, Str(l["name"]), Num(l["theta"]))).ToList();
        var loops = (row["loops"] as JsonArray ?? []).OfType<JsonObject>().Select(l => new DetailBuilder.GridLoop(
            GearGrammar.AnchorOf(Str(l["kind"]))!.Value, Str(l["name"]), Num(l["s"]))).ToList();
        var points = (row["points"] as JsonArray ?? []).OfType<JsonObject>().Select(p => new DetailBuilder.GridPoint(
            Str(p["name"]), Num(p["s"]), Num(p["theta"]))).ToList();
        return new DetailBuilder.FieldSpec(edges, lines, loops, points, row["face"]?.GetValue<string>());
    }

    /// <summary>
    /// A ModuleCall resolved for one host at one tier, as the composers resolve kit calls (spec 3.7.3, 3.8.10): absent
    /// below its first tier, its variant read from its rung, its params kept as written (DetailBuilder reads a param's
    /// tier rung itself), bound where the kit is placed unless the call names its own anchor; children recursively.
    /// Written here rather than borrowed from a resolver, so these tests depend only on the frozen record shapes.
    /// </summary>
    internal static DetailCall? Resolve(ModuleCall c, int tier, string hostId, string placedAt)
    {
        if (c.FromTier > tier) return null;
        var variant = c.Variant;
        if (variant is null && c.VariantByTier is { } rung)
            for (var t = GearGrammar.MinTier; t <= tier; t++)
                if (rung.TryGetValue(t, out var w)) variant = w;
        if (variant is null) return null;
        var children = c.Children.Select(ch => Resolve(ch, tier, hostId, ch.At)).OfType<DetailCall>().ToList();
        return new DetailCall(c.Module, variant, hostId, c.At.Length > 0 ? c.At : placedAt, c.FromTier,
                              (JsonObject)c.Params.DeepClone()) { Children = children };
    }

    /// <summary>A shared trim kit's calls at one tier, placed on one anchor of one host.</summary>
    internal static List<DetailCall> Kit(GearDetailsConfig cfg, string kit, int tier, string hostId, string at)
        => cfg.TrimKits[kit].Calls.Select(c => Resolve(c, tier, hostId, at)).OfType<DetailCall>().ToList();

    /// <summary>A direct call (a chassis row, an idiom's sil3, a test's own).</summary>
    internal static DetailCall Call(string hostId, string module, string variant, string at, JsonObject? p = null, int from = 1)
        => new(module, variant, hostId, at, from, p ?? new JsonObject());

    internal static string Str(JsonNode? n) => n?.GetValue<string>() ?? "";
    internal static float Num(JsonNode? n) => n is null ? 0f : (float)n.GetValue<double>();
    internal static bool Bool(JsonNode? n) => n?.GetValue<bool>() ?? false;
    internal static Vector3 V(JsonNode? n) => new(Num(n![0]), Num(n[1]), Num(n[2]));

    // ---- the analytic seats: signed distances, exact (spec 3.7.3 item 5; D170) ------------------------------------

    internal sealed class PlaneSeat(Vector3 origin, Vector3 normal) : DetailBuilder.ISeatSurface
    {
        public float Distance(Vector3 p) => (p - origin).Dot(normal);
        public Vector3 Normal(Vector3 p) => normal;
    }

    internal sealed class CylinderSeat(Vector3 origin, Vector3 axis, float radius, Vector3 fallback) : DetailBuilder.ISeatSurface
    {
        private Vector3 Radial(Vector3 p)
        {
            var q = p - origin;
            return q - axis * q.Dot(axis);
        }
        public float Distance(Vector3 p) => Radial(p).Length() - radius;
        public Vector3 Normal(Vector3 p) => Radial(p) is { } r && r.LengthSquared() > 1e-12f ? r.Normalized() : fallback;
    }

    internal sealed class SphereSeat(Vector3 centre, float radius) : DetailBuilder.ISeatSurface
    {
        public float Distance(Vector3 p) => (p - centre).Length() - radius;
        public Vector3 Normal(Vector3 p) => (p - centre) is { } d && d.LengthSquared() > 1e-12f ? d.Normalized() : new Vector3(0, 1, 0);
    }

    /// <summary>A seat moved <paramref name="standoff"/> out along its normal: what a builder that seated on the wrong
    /// surface would stand on (T45's relief-seat fixture, T-D4: a rivet at +0.01 must be red).</summary>
    internal sealed class StandoffSeat(DetailBuilder.ISeatSurface inner, float standoff) : DetailBuilder.ISeatSurface
    {
        public float Distance(Vector3 p) => inner.Distance(p) - standoff;
        public Vector3 Normal(Vector3 p) => inner.Normal(p);
    }
}

/// <summary>
/// THE DETAIL BUILDER (PEOPLE_AND_GEAR_BUILD_SPEC 3.7.2-3.7.7, 5.13.1; D118, D119, D172, D173, D175, D176; task F2b).
///
/// The builder is the effect maker's decorator half for gear: every rivet, roll, ridge, edge profile, engraving, inlay,
/// strap, stitch, crest and setting on worn and held gear is a ROW of the shared library, bound by ONE placement
/// grammar to the anchors placed geometry publishes, drawn at its depth per level of detail. What these cases pin, on
/// the analytic hosts of fixtures/detail-hosts.json (a plate slab, a longer plate, a cuirass span, a pad, a band, a
/// hanging panel, a blade flat, a shield face, a grip and a haft):
///   * the anchor field each host publishes and the edge classes DERIVED from its geometry (spec 3.8.4; the held
///     classes blade and rim DECLARED by their part kinds, review-2 note N8) (TheHostsPublishTheGrammarsAnchors,
///     TheEdgeClassifierReadsGeometry);
///   * every shared module builds on every host it may bind to, every variant, at LOD-H (V held), LOD0, LOD1 and
///     LOD2, with no notice; every DETAIL part passes the body loader's ParsePart and carries the level mask its
///     ladder says, and the mesher honours that mask level by level (EverySharedModuleBuildsOnEveryHost);
///   * T-D3, the host halves of T49 and T55: pitch runs place floor((L - 2m) / p) + 1 instances at p = pitch1 x
///     gearScale / d(t), mean spacing within 5% of the pitch, every jittered instance within the precision law of its
///     slot, and INK periods follow d(t) and gearScale (PitchRunsFollowTheLaw);
///   * T-D4, T45's relief-seat half: every geometry instance stands on the outermost present surface (gap at most
///     0.002), even when its anchors were published off it, and a seat 0.01 out is red (ReliefSeatsOnItsSurface);
///   * T-D2, T53's byte half: the canonical text of one workload is equal at 1 and 8 threads and in a second process
///     (TheBytesAreEqualAcrossThreadsAndProcesses);
///   * keep-outs are skipped and counted, the count typed, and only the T2 ink.mid border crosses a glyph reserve
///     (KeepOutsAreSkippedAndCounted); a line is tested along its length, so a two-point strap across the chest reserve
///     is cut at its edge (ASparseLineIsCutAtTheReserve); the degrade ladder steps modules down their own ladders,
///     prints each step, and never deletes a module (DegradeStepsDownNeverDeletes);
///   * misses are loud: geometry on a host that rides no joint there, or a variant row that draws nothing, is said and
///     costs no budget (AGeometryInstanceThatRidesNoJointIsSaid); a value-only kind in a surface role says the hue it
///     cannot draw (ASurfaceRoleOnAnInkKindIsSaid);
///   * a .L twin built on its own from the reflected grid draws the mirror of its .R twin at T1's full jitter
///     (MirroredTwinsDrawMirroredDetails);
///   * a selector with no anchor is an error; a valid one finding nothing on this host is an absence
///     (ASelectorWithNoAnchorIsAnError); children bind to their parent's published anchors and draw only where it
///     does (ChildrenBindToTheirParentsAnchors);
///   * T92, VariantIsData: a toy edge profile, rivet head and crest added only as JSON rows build and bind with no
///     C# change, a word with no row is a load error, and no variant word of the library is a string literal in
///     DetailBuilder*.cs (TheToyVariantsBuildFromRowsAlone, NoVariantWordIsALiteralInTheBuilder);
///   * T93's fixture half, OneEdgeLaw: one shared kit at one material and tier gives one manifest on a worn and a held
///     host, each in its own size block (OneKitOneManifestOnWornAndHeld).
///
/// Every case that builds needs the library loader, TierQuality and SelectorParser (F2a) and the parts' level-mask
/// key and one-level switch (F2c), and the source lint reads F2a's gear-details*.json: siblings of this task in step
/// F2, so those cases carry People=Gate and run at JF (spec 14.1.3); the anchor-field, classifier and emitter-table
/// cases read only F2b's own code and run in the sandbox. Mutations that turn this file red (tasks F2b and F2b-fix,
/// each run and restored): a variant word typed as a literal in DetailBuilder.cs; seating removed from the placement;
/// the pitch read without gearScale; a degrade step that drops a run; a joint-less instance dropped with no notice; a
/// .L edge slot reading its own seed, or a reversed loop starting at its last column; a line tested only at its own
/// samples; any line border let through a reserve; a stud grid left exact at T1; the thread swap unsaid; a record
/// clipped to one rectangle dropped; one crossing counted twice; a rivet head's radius read as its width.
/// </summary>
public class DetailBuilderTests
{
    private readonly ITestOutputHelper _out;

    public DetailBuilderTests(ITestOutputHelper output) => _out = output;

    private static GearDetailsConfig Lib => DetailFixture.Lib.Value;

    /// <summary>The ten shared module kinds, in the closed vocabulary's order.</summary>
    private static IReadOnlyList<string> SharedKinds
        => GearGrammar.ModuleKinds.Where(k => GearGrammar.OwnerOfModule(k) == GearGrammar.ModuleOwner.Shared).ToList();

    // ==== the anchor field (no sibling needed) =====================================================================

    [Fact]
    public void TheHostsPublishTheGrammarsAnchors()
    {
        // Every name below is derived: the classifier read each boundary's direction in the body frame (worn) or the
        // part kind's declaration (held); the fixture gave only lowest / declared / suffix. The spec's names (3.8.4,
        // 3.9.6): a pauldron plate's lower and upper edges and two leads, a cuirass's hem, a cop's closed lower rim,
        // a band's two cuffs, a panel's hem, a blade's edge.blade.L/R, a shield's closed edge.rim.
        var want = new Dictionary<string, string[]>
        {
            ["fix.plate.slab"] = ["edge.lower", "edge.upper", "edge.lead.0", "edge.lead.1", "seam.meridian.0", "point.end.0.L", "point.end.0.R", "point.apex", "face.outer"],
            ["fix.plate.long"] = ["edge.lower", "edge.upper", "edge.lead.0", "edge.lead.1", "point.end.0.L", "point.end.0.R", "face.outer"],
            ["fix.shell.span"] = ["edge.hem", "edge.upper", "edge.lead.0", "edge.lead.1", "seam.closure", "seam.side.R", "seam.side.L", "ring.s0.60", "point.sternum", "face.outer"],
            ["fix.pad"] = ["edge.lower", "ring.s0.50", "point.apex", "face.outer"],
            ["fix.band.R"] = ["edge.cuff.0", "edge.cuff.1", "seam.back", "ring.s0.30", "face.outer"],
            ["fix.panel"] = ["edge.hem", "edge.lead.0", "edge.lead.1", "seam.closure", "face.outer"],
            ["fix.blade"] = ["edge.blade.L", "edge.blade.R", "path.spine", "point.tip", "face.flat"],
            ["fix.shield"] = ["edge.rim", "point.boss", "face.front"],
            ["fix.grip"] = ["path.grip", "ring.grip.top", "ring.grip.bottom", "point.pommelSeat", "face.outer"],
            ["fix.haft"] = ["path.haft", "ring.throat", "point.butt", "face.outer"],
        };
        Assert.Equal(want.Keys.OrderBy(k => k, StringComparer.Ordinal), DetailFixture.HostIds.OrderBy(k => k, StringComparer.Ordinal));
        foreach (var id in DetailFixture.HostIds)
        {
            var row = DetailFixture.Row(id);
            var (grid, _) = DetailFixture.Shape(row);
            var field = DetailBuilder.FieldOf(id, grid, DetailFixture.Spec(row));
            Assert.Equal(want[id], field.Anchors.Select(DetailBuilder.FullName).ToArray());
            // Closed loops are the closed-theta boundaries and rings; every EDGE runs with its face on its left, so
            // its outward direction T x N points away from the face (an inset moves against it).
            var face = field.Anchors.FirstOrDefault(a => a.Kind == GearGrammar.AnchorKind.Face);
            var centre = face is null ? Vector3.Zero : face.Samples.Aggregate(Vector3.Zero, (a, s) => a + s.P) / face.Samples.Count;
            foreach (var e in field.Anchors.Where(a => a.Kind == GearGrammar.AnchorKind.Edge))
            {
                Assert.Equal(ClosedEdges.Contains($"{id}:{DetailBuilder.FullName(e)}"), e.Closed);
                var mid = e.Samples[e.Samples.Count / 2];
                var away = mid.P - centre;
                Assert.True(DetailBuilder.Outward(mid).Dot(away - mid.N * away.Dot(mid.N)) > 0,
                            $"{id}: {DetailBuilder.FullName(e)} does not run with its face on its left");
            }
        }
    }

    /// <summary>The edges that close into a loop: the s-boundaries of the closed-theta hosts (a cop's rim, a band's two
    /// cuffs, a shield's rim); every other edge is an open polyline.</summary>
    private static readonly HashSet<string> ClosedEdges =
        ["fix.pad:edge.lower", "fix.band.R:edge.cuff.0", "fix.band.R:edge.cuff.1", "fix.shield:edge.rim"];

    [Fact]
    public void TheEdgeClassifierReadsGeometry()
    {
        // One case per class (spec 3.8.4's thirteen; review-2 note N8), first rule that holds, in the classifier's order.
        DetailBuilder.EdgeFacts F(string part, bool closed, Vector3 o, DetailBuilder.EdgeFlags? f = null)
            => new(part, closed, o, 0.5f, f ?? new DetailBuilder.EdgeFlags());
        var down = new Vector3(0, -1, 0);
        Assert.Equal("covered", DetailBuilder.ClassifyEdge(F("torso", false, down, new(Covered: true, Lowest: true))));
        Assert.Equal("inner", DetailBuilder.ClassifyEdge(F("torso", false, down, new(Inner: true))));
        Assert.Equal("opening", DetailBuilder.ClassifyEdge(F("head", false, down, new(Cut: true))));
        Assert.Equal("collar", DetailBuilder.ClassifyEdge(F("torso", true, Vector3.Zero, new(AtNeck: true))));
        Assert.Equal("cuff", DetailBuilder.ClassifyEdge(F("arm.L", true, Vector3.Zero)));
        Assert.Equal("armhole", DetailBuilder.ClassifyEdge(F("torso", false, new Vector3(0.1f, -0.2f, 0.97f), new(AtAxilla: true))));
        // The same direction off the axilla band is a lead, not an armhole: the band is the publisher's region fact.
        Assert.Equal("lead", DetailBuilder.ClassifyEdge(F("torso", false, new Vector3(0.1f, -0.2f, 0.97f))));
        Assert.Equal("hem", DetailBuilder.ClassifyEdge(F("torso", false, down, new(Lowest: true))));
        Assert.Equal("lower", DetailBuilder.ClassifyEdge(F("torso", false, new Vector3(0.3f, -0.95f, 0))));
        Assert.Equal("upper", DetailBuilder.ClassifyEdge(F("arm.R", false, new Vector3(0, 1, 0.2f))));
        Assert.Equal("lead", DetailBuilder.ClassifyEdge(F("torso", false, new Vector3(1, 0, 0))));
        foreach (var declared in GearGrammar.DeclaredEdgeClasses)
            Assert.Equal(declared, DetailBuilder.ClassifyEdge(F("blank", false, down, new(Declared: declared, Covered: true))));
        Assert.Throws<ArgumentException>(() => DetailBuilder.ClassifyEdge(F("blank", false, down, new(Declared: "hem"))));
        // Every class the classifier returns is one of the closed thirteen.
        Assert.Equal(13, GearGrammar.EdgeClasses.Count);
    }

    [Fact]
    public void TheEmitterTableHoldsTheTenSharedKinds()
    {
        Assert.Equal(SharedKinds, DetailBuilder.Emitters.Kinds.Take(SharedKinds.Count));
        foreach (var k in SharedKinds)
        {
            Assert.NotNull(DetailBuilder.Emitters.Get(k));
            Assert.NotNull(DetailBuilder.Emitters.TraitsOf(k));
        }
        var t = new DetailBuilder.EmitterTable();
        static IReadOnlyList<DetailBuilder.ModuleInstance> Noop(DetailBuilder.EmitInput i) => i.Placed;
        t.Add(SharedKinds[0], Noop);
        Assert.Throws<ArgumentException>(() => t.Add(SharedKinds[0], Noop));        // one emitter per kind
        Assert.Throws<ArgumentException>(() => t.Add("scale", Noop));               // not a module kind
        Assert.Throws<ArgumentException>(() => t.Add(SharedKinds[1], Noop, DetailBuilder.EmitterTable.DefaultTraits with { SizeKeys = [] }));
    }

    // ==== T92's source half: no variant word is code (no sibling needed) ==========================================

    /// <summary>
    /// T92's lint (D172: a kind is behaviour, its variants are data). Every variant word of the library - the shared
    /// file's, both extensions' (their modules and their moduleVariants) and the toy rows' - is collected from the JSON
    /// itself, and no string literal of DetailBuilder*.cs may equal one, because a literal word is a branch on data: a
    /// `case "scallop":` makes a scallop C#, and a new hem shape a code change. A literal that is a SCHEMA KEY of the
    /// library (a key of a module row, a size block or a variant row: stitch's quilt row's <c>double</c>, inlay's held
    /// <c>wire</c>) reads the schema, not a word, and is exempt by that rule alone - so a track adding a variant whose
    /// word happens to spell an existing key cannot turn this red. Comments are not literals (a lexer pass skips them).
    /// It reads the shipped gear-details*.json, which F2a writes in the same step: People=Gate until JF.
    /// </summary>
    [Fact]
    [Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void NoVariantWordIsALiteralInTheBuilder()
    {
        var words = new SortedSet<string>(StringComparer.Ordinal);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var defs = Path.Combine(Env.Root, "Definitions.JSON");
        var files = new[] { "gear-details.json", "gear-details.armor.json", "gear-details.weapons.json" }
            .Select(f => Path.Combine(defs, f)).Where(File.Exists).ToList();
        Assert.True(files.Count >= 1, $"no gear-details*.json under {defs}");
        foreach (var f in files)
        {
            var root = JsonNode.Parse(File.ReadAllText(f))!.AsObject();
            foreach (var (_, row) in (root["modules"] as JsonObject ?? []))
                if (row is JsonObject r) WordsAndKeys(r, words, keys);
            foreach (var (_, added) in (root["moduleVariants"] as JsonObject ?? []))
                if (added is JsonObject a)
                    foreach (var (w, v) in a)
                    {
                        if (!w.StartsWith('_')) words.Add(w);
                        Keys(v, keys);
                    }
        }
        var toy = JsonNode.Parse(File.ReadAllText(Path.Combine(DetailFixture.FixtureDir, "gear-details-toyvariants.json")))!.AsObject();
        foreach (var (_, byWord) in toy["variants"]!.AsObject())
            foreach (var (w, v) in byWord!.AsObject())
            {
                words.Add(w);
                Keys(v, keys);
            }
        Assert.Contains("scallop", words);   // the lint sees the library, not an empty set

        var sources = Directory.GetFiles(Path.Combine(BodyTestGates.GodotRoot, "scripts", "people"), "DetailBuilder*.cs")
            .OrderBy(p => p, StringComparer.Ordinal).ToList();
        Assert.Contains(sources, p => Path.GetFileName(p) == "DetailBuilder.cs");
        var hits = new List<string>();
        foreach (var path in sources)
            foreach (var (text, line) in Literals(File.ReadAllText(path)))
                if (words.Contains(text) && !keys.Contains(text))
                    hits.Add($"{Path.GetFileName(path)}:{line} \"{text}\"");
        _out.WriteLine($"{words.Count} variant words, {keys.Count} schema keys, {sources.Count} files");
        Assert.True(hits.Count == 0, "variant words typed in code (D172, T92: a variant is a row, never C#):\n" + string.Join("\n", hits));
    }

    private static void WordsAndKeys(JsonObject row, ISet<string> words, ISet<string> keys)
    {
        foreach (var (k, v) in row)
        {
            if (k.StartsWith('_')) continue;
            keys.Add(k);
            if (k == "variants" && v is JsonObject variants)
            {
                foreach (var (w, vr) in variants)
                {
                    if (w.StartsWith('_')) continue;
                    words.Add(w);
                    Keys(vr, keys);
                }
                continue;
            }
            Keys(v, keys);
        }
    }

    private static void Keys(JsonNode? n, ISet<string> keys)
    {
        switch (n)
        {
            case JsonObject o:
                foreach (var (k, v) in o)
                {
                    if (!k.StartsWith('_')) keys.Add(k);
                    Keys(v, keys);
                }
                break;
            case JsonArray a:
                foreach (var v in a) Keys(v, keys);
                break;
        }
    }

    /// <summary>
    /// Every string literal of a C# source with its line: regular, verbatim and interpolated (each literal segment of an
    /// interpolation, and every literal nested in its holes), with comments and character literals skipped. Raw string
    /// literals are refused (the builder writes none, and a lexer that guessed at one could miss a word inside it).
    /// </summary>
    internal static List<(string Text, int Line)> Literals(string src)
    {
        var list = new List<(string, int)>();
        var i = 0;
        var line = 1;
        Lex(src, ref i, ref line, list, hole: false);
        return list;
    }

    private static void Lex(string s, ref int i, ref int line, List<(string, int)> list, bool hole)
    {
        var depth = 0;
        while (i < s.Length)
        {
            var c = s[i];
            if (c == '\n') { line++; i++; continue; }
            if (c == '/' && i + 1 < s.Length && s[i + 1] == '/') { while (i < s.Length && s[i] != '\n') i++; continue; }
            if (c == '/' && i + 1 < s.Length && s[i + 1] == '*')
            {
                i += 2;
                while (i + 1 < s.Length && !(s[i] == '*' && s[i + 1] == '/')) { if (s[i] == '\n') line++; i++; }
                i += 2;
                continue;
            }
            if (c == '\'')
            {
                i++;
                while (i < s.Length && s[i] != '\'') i += s[i] == '\\' ? 2 : 1;
                i++;
                continue;
            }
            if (hole && c == '{') { depth++; i++; continue; }
            if (hole && c == '}')
            {
                if (depth == 0) { i++; return; }
                depth--; i++; continue;
            }
            var interp = false;
            var verbatim = false;
            var j = i;
            while (j < s.Length && (s[j] == '$' || s[j] == '@'))
            {
                if (s[j] == '$') interp = true; else verbatim = true;
                j++;
            }
            if (j < s.Length && s[j] == '"' && (j > i || c == '"'))
            {
                if (j + 2 < s.Length && s[j + 1] == '"' && s[j + 2] == '"')
                    throw new FormatException($"line {line}: a raw string literal; the T92 lexer does not read them");
                i = j + 1;
                var start = line;
                var sb = new StringBuilder();
                while (i < s.Length)
                {
                    var ch = s[i];
                    if (ch == '\n') line++;
                    if (verbatim && ch == '"' && i + 1 < s.Length && s[i + 1] == '"') { sb.Append('"'); i += 2; continue; }
                    if (!verbatim && ch == '\\') { sb.Append(s[i + 1]); i += 2; continue; }
                    if (ch == '"') { i++; break; }
                    if (interp && ch == '{' && i + 1 < s.Length && s[i + 1] == '{') { sb.Append('{'); i += 2; continue; }
                    if (interp && ch == '}' && i + 1 < s.Length && s[i + 1] == '}') { sb.Append('}'); i += 2; continue; }
                    if (interp && ch == '{')
                    {
                        if (sb.Length > 0) list.Add((sb.ToString(), start));
                        sb.Clear();
                        i++;
                        Lex(s, ref i, ref line, list, hole: true);
                        start = line;
                        continue;
                    }
                    sb.Append(ch);
                    i++;
                }
                if (sb.Length > 0 || !interp) list.Add((sb.ToString(), start));
                continue;
            }
            i++;
        }
    }

    // ==== the builder on the fixture hosts (F2a's loader and law, F2c's lods: People=Gate) =========================

    /// <summary>The params a caller writes for each shared module on each block (spec 3.7.5's key parameters): what the
    /// row's own size block cannot give - a crest's height, a setting's or an inlaid point's R, a held echo's n.</summary>
    private static JsonObject CallParams(string module, bool held, GearGrammar.AnchorKind kind)
    {
        var p = new JsonObject();
        switch (module)
        {
            case "rivet" when held && kind != GearGrammar.AnchorKind.Point: p["n"] = 6; break;   // a held echo (3.7.3 item 10)
            case "crest" when !held: p["height"] = 0.05; break;
            case "setting" when !held: p["R"] = 0.010; break;
            case "inlay": p["R"] = held ? 0.006 : 0.012; break;
        }
        return p;
    }

    [Fact]
    [Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void EverySharedModuleBuildsOnEveryHost()
    {
        var body = DetailFixture.Body.Value;
        var failures = new List<string>();
        var built = 0;
        var meshed = 0;
        var covered = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in DetailFixture.HostIds)
            foreach (var tier in new[] { 1, 4 })
            {
                var host = DetailFixture.Host(id, tier);
                var held = host.Block == GearGrammar.SizeBlock.Held;
                foreach (var module in SharedKinds)
                {
                    var row = Lib.Modules[module];
                    foreach (var anchor in host.Anchors.Anchors)
                    {
                        if (!row.Bind.Contains(anchor.Kind)) continue;
                        foreach (var variant in row.VariantWords)
                        {
                            var call = DetailFixture.Call(id, module, variant, DetailBuilder.FullName(anchor), CallParams(module, held, anchor.Kind));
                            var o = DetailBuilder.Build(host, [call], Lib, null);
                            built++;
                            covered.Add($"{module}/{variant}/{(held ? "held" : "worn")}");
                            var where = $"{id} T{tier} {module}/{variant}@{DetailBuilder.FullName(anchor)}";
                            failures.AddRange(o.Notices.Select(n => $"{where}: notice {n}"));
                            // Nothing placed is a failure unless a keep-out took it (the cuirass span's chest glyph
                            // reserve covers its sternum, spec 3.7.9.2 C3: skipped and counted, never silent).
                            if (o.Instances.Count == 0 && o.SkippedByKeepOut == 0) failures.Add($"{where}: placed nothing");
                            foreach (var inst in o.Instances)
                            {
                                var want = DetailBuilder.LodsOf(inst.Ladder, host.Block);
                                if (inst.Lods != want) failures.Add($"{where}#{inst.Index}: lods '{inst.Lods}', ladder says '{want}'");
                                if (inst.Lods.Length > 0 && inst.Parts.Count == 0) failures.Add($"{where}#{inst.Index}: geometry at '{inst.Lods}' but no part");
                                // Each part is meshed at some of the instance's levels, and together they cover them all
                                // (an edge profile draws its far levels with its turning keys only, D175).
                                var cover = string.Concat(inst.Parts.Select(q => q["lods"]?.GetValue<string>() ?? ""));
                                if (inst.Parts.Count > 0 && !inst.Lods.All(cover.Contains))
                                    failures.Add($"{where}#{inst.Index}: parts cover '{cover}' of '{inst.Lods}'");
                                foreach (var part in inst.Parts)
                                {
                                    var mask = part["lods"]?.GetValue<string>() ?? "";
                                    if (mask.Length == 0 || !mask.All(inst.Lods.Contains)) failures.Add($"{where}: part {part["id"]} lods '{mask}' outside '{inst.Lods}'");
                                    var notices = new List<string>();
                                    try { body.ParsePart(part, where, notices); }
                                    catch (FormatException ex) { failures.Add($"{where}: part {part["id"]} refused: {ex.Message}"); }
                                    failures.AddRange(notices.Select(n => $"{where}: part notice {n}"));
                                }
                            }
                            // A run that paints anywhere it is built draws at least one INK record (a dot row, a band, a
                            // border); a chart-less record would have been a notice above.
                            // ink.bright is the players' and T4's only (C6): below T4 its absence is the law, not a miss.
                            // W9 (rv-S2.W9 finding 1): the records a paint ladder WRITES are the drawn ones (o.Ink, chart
                            // levels) and the baked ones (each instance's Tint, LOD1/LOD2). A module that is relief at every
                            // chart level and tints at LOD1 (the plate's ridges) keeps its records in Tint alone, by design,
                            // so a write is missed only when both lists are empty.
                            var gated = o.Instances.All(i => GearGrammar.PlayerOnlyInkRoles.Contains(i.Role)) && tier < GearGrammar.MaxTier;
                            var written = o.Ink.Count + o.Instances.Sum(i => i.Tint.Count);
                            if (o.Instances.Any(i => DetailBuilder.HasInk(i.Ladder, host.Block)) && written == 0 && !gated
                                && o.SkippedByKeepOut == 0)
                                failures.Add($"{where}: INK on its ladder but no INK record");
                            // The mesher honours the mask level by level (D175): one representative per (host, module,
                            // variant) at tier 4, its parts meshed at LOD0-LOD2 against the same toy without them.
                            if (tier == 4 && MeshedHosts.Contains(id) && o.Parts.Count > 0
                                && ReferenceEquals(anchor, host.Anchors.Anchors.First(a => row.Bind.Contains(a.Kind))))
                            {
                                meshed++;
                                foreach (var problem in MaskProblems(o, held, where)) failures.Add(problem);
                            }
                        }
                    }
                }
            }
        _out.WriteLine($"{built} builds, {meshed} meshed across LOD0-LOD2, {failures.Count} failures");
        // Every variant of every shared module was built on a worn host and on a held host (each binds something on
        // both: the fixture hosts publish every anchor kind between them).
        var missing = SharedKinds.SelectMany(m => Lib.Modules[m].VariantWords.SelectMany(w => new[] { $"{m}/{w}/worn", $"{m}/{w}/held" }))
                                 .Where(k => !covered.Contains(k)).ToList();
        Assert.True(missing.Count == 0, "never built: " + string.Join(", ", missing));
        Assert.True(failures.Count == 0, string.Join("\n", failures.Take(60)));
    }

    /// <summary>The hosts whose builds are also meshed level by level (one worn plate, one held face, one held ring): the
    /// mesher's mask rule does not depend on the host, so three cover it at a bounded cost.</summary>
    private static readonly HashSet<string> MeshedHosts = ["fix.plate.slab", "fix.shield", "fix.grip"];

    /// <summary>
    /// Meshes one build's DETAIL parts as a piece at the people cells (piece mode: LOD0-LOD2 at the host's level cells,
    /// <see cref="CellsOf"/>) and checks each level against the parts' masks: vertices exactly at the levels a mask
    /// names, none where no mask does (D175: the ladder is real per level, and the mesher's own LOD2 radius rule does not
    /// silently overrule it). The parts ride the toy's root and take its one swatch: the joint and swatch names are the
    /// host's, and ParsePart already passed them.
    /// </summary>
    private static IEnumerable<string> MaskProblems(DetailBuilder.DetailOut o, bool held, string where)
    {
        var counts = MeshCounts(o.Parts, held);
        for (var level = 0; level < 4; level++)
        {
            var letter = level < 3 ? (char)('0' + level) : held ? 'v' : 'h';
            var masked = o.Parts.Any(p => (p["lods"]?.GetValue<string>() ?? "").Contains(letter));
            if (masked && counts[level] == 0) yield return $"{where}: masked at level '{letter}' but meshed no vertex";
            if (!masked && counts[level] != 0) yield return $"{where}: not masked at level '{letter}' but meshed {counts[level]} vertices";
        }
    }

    /// <summary>The people cells a host's pieces are meshed at (LOD0, LOD1, LOD2): worn in plan units (fact 120: 0.0326,
    /// 0.072 and 0.157 tiles at 1.475 tiles per plan unit), held in tiles (weapon-models.json's cells).</summary>
    private static float[] CellsOf(bool held) => held ? [0.010f, 0.025f, 0.050f] : [0.0221f, 0.0488f, 0.1064f];

    /// <summary>The vertex count of a set of DETAIL parts meshed alone as a piece at LOD0, LOD1 and LOD2, then at the
    /// host's detail level as a one-level variant (F2c's PieceLevels: LOD-H at cell / 2 worn, V at weapon-models.json's
    /// cellsV 0.004 held). No MASS: the count is the parts' own, whatever the lattice around them would be.</summary>
    private static int[] MeshCounts(IReadOnlyList<JsonObject> parts, bool held)
    {
        var toy = parts.Select(p =>
        {
            var q = (JsonObject)p.DeepClone();
            q["rides"] = "root";
            q["swatch"] = "body";
            return q;
        }).ToList();
        var r = ToyRecipe("toy.detail", toy);
        var cells = CellsOf(held);
        // The lattice starts just below the parts (their lowest coordinate less a margin of 0.02), so the piece grid
        // spans the parts and not the space between them and a far origin: at V's 0.004 cell that is the difference
        // between thousands of cells and tens of millions.
        var lo = Lowest(toy) - new Vector3(0.02f, 0.02f, 0.02f);
        r.PieceCells = cells;
        r.PieceOrigins = [lo, lo, lo];
        r.Hash = r.ComputeHash();
        var counts = new int[4];
        for (var lod = 0; lod < 3; lod++) counts[lod] = BodyMesher.Build(r, DetailFixture.Body.Value, lod, null).Positions.Length;
        var one = ToyRecipe("toy.detail." + (held ? "v" : "h"), toy);
        SetPieceLevels(one, held ? "v" : "h");
        one.PieceCells = [held ? 0.004f : cells[0] / 2];
        one.PieceOrigins = [lo];
        one.Hash = one.ComputeHash();
        counts[3] = BodyMesher.Build(one, DetailFixture.Body.Value, 0, null).Positions.Length;
        return counts;
    }

    /// <summary>
    /// Sets F2c's one-level switch (<c>BodyRecipe.PieceLevels</c>, D175) by name. WHY BY NAME: the switch is a sibling
    /// task's member in step F2 (F2c adds it to scripts/body/BodyRecipe.cs), and this file must compile in F2b's own
    /// sandbox, where it does not exist yet; the cases that call this carry People=Gate and run at JF, where it does. A
    /// missing member throws there, loudly - never a silent multi-level mesh.
    /// </summary>
    private static void SetPieceLevels(BodyRecipe r, string letter)
    {
        const string name = "PieceLevels";
        var t = typeof(BodyRecipe);
        if (t.GetField(name) is { } f) f.SetValue(r, f.FieldType == typeof(string) ? letter : Convert.ChangeType(letter, f.FieldType, CultureInfo.InvariantCulture));
        else if (t.GetProperty(name) is { } p) p.SetValue(r, letter);
        else throw new MissingMemberException(nameof(BodyRecipe), name + " (F2c's one-level switch, D175)");
    }

    /// <summary>The lowest x, y and z any coordinate triple of the parts reaches (centres, control points, spars).</summary>
    private static Vector3 Lowest(IEnumerable<JsonNode?> nodes)
    {
        var lo = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        void Walk(JsonNode? n)
        {
            if (n is JsonArray a)
            {
                if (a.Count == 3 && a.All(x => x is JsonValue v && v.TryGetValue<double>(out _)))
                    lo = new Vector3(Math.Min(lo.X, (float)a[0]!.GetValue<double>()), Math.Min(lo.Y, (float)a[1]!.GetValue<double>()),
                                     Math.Min(lo.Z, (float)a[2]!.GetValue<double>()));
                else foreach (var x in a) Walk(x);
            }
            else if (n is JsonObject o)
                foreach (var (k, v) in o)
                    if (k is "center" or "ctrl" or "spars") Walk(v);
        }
        foreach (var n in nodes) Walk(n);
        return lo.X == float.MaxValue ? Vector3.Zero : lo;
    }

    /// <summary>A bone-less toy recipe of the given parts (every part rides the root), as a piece is converted: each
    /// part through the loaded config's ParsePart and BodyRules.ToDef, one metal swatch, hashed last.</summary>
    private static BodyRecipe ToyRecipe(string id, IReadOnlyList<JsonObject> parts)
    {
        var cfg = DetailFixture.Body.Value;
        var defs = parts.Select(p => BodyRules.ToDef(cfg.ParsePart(p, id, new List<string>()), _ => null)).ToArray();
        var r = new BodyRecipe
        {
            EnemyId = id, Plan = "biped", Units = "H", Unit = 1f, VisualSize = 1f, HurtboxRadius = 0.4f, Tier = 1,
            Category = "humanoid", Rim = 0f, Parts = defs,
            Palette = new Dictionary<string, SwatchDef>(StringComparer.Ordinal)
            {
                ["body"] = new SwatchDef("body", new Color(0.55f, 0.45f, 0.35f, 1f), MatClass.Metal, 0.5f, 0.4f, 0.7f, 0f, 0f),
            },
        };
        r.Hash = r.ComputeHash();
        return r;
    }

    /// <summary>
    /// The vertex budgets F2b re-measures (spec 3.7.5's budget column: "estimates per instance at LOD0 / LOD1 / LOD2,
    /// measured by F2b (shared)"; the setting's row says "first numbers; F2b re-measures"): one instance of every shared
    /// module and variant meshed alone, worn on the plate slab and held on the shield, printed beside the row's number.
    /// The numbers are a measurement for the records and the data owner, not a gate here (T52 is the gate, AR4h's).
    /// </summary>
    [Fact]
    [Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void MeasuresTheSharedBudgets()
    {
        var lines = new List<string>();
        foreach (var id in new[] { "fix.plate.slab", "fix.shield" })
        {
            var host = DetailFixture.Host(id, 4);
            var held = host.Block == GearGrammar.SizeBlock.Held;
            foreach (var module in SharedKinds)
            {
                var row = Lib.Modules[module];
                var anchor = host.Anchors.Anchors.FirstOrDefault(a => row.Bind.Contains(a.Kind)
                    && (a.Kind != GearGrammar.AnchorKind.Edge || GearGrammar.EdgeTakesModules(DetailBuilder.EdgeClassOf(a))));
                if (anchor is null) continue;
                foreach (var variant in row.VariantWords)
                {
                    var call = DetailFixture.Call(id, module, variant, DetailBuilder.FullName(anchor), CallParams(module, held, anchor.Kind));
                    var o = DetailBuilder.Build(host, [call], Lib, null);
                    var first = o.Instances.FirstOrDefault(i => i.Parts.Count > 0);
                    if (first is null) { lines.Add($"{id} {module}/{variant}: no geometry"); continue; }
                    var counts = MeshCounts(first.Parts, held);
                    // JF (request F2b-2): the row's budget is PER UNIT (a rivet head, a roll station, a flute, an edge
                    // profile's tab: ModuleInstance.Units), so the per-unit figure is printed beside the instance's, and
                    // the re-typed perInstance rows of gear-details.json trace to this line.
                    var u = Math.Max(1, first.Units);
                    string PerUnit(int c) => (c / (double)u).ToString("0.#", CultureInfo.InvariantCulture);
                    lines.Add($"{(held ? "held" : "worn")} {module}/{variant}: measured {counts[0]} / {counts[1]} / {counts[2]} (at {(held ? "V" : "LOD-H")} {counts[3]}); units {u}, per unit {PerUnit(counts[0])} / {PerUnit(counts[1])} / {PerUnit(counts[2])}; row says {row.Budget.Lod0} / {row.Budget.Lod1} / {row.Budget.Lod2} (lods {first.Lods})");
                    Assert.True(counts[0] > 0 || !first.Lods.Contains('0'), $"{id} {module}/{variant}: masked at LOD0 and meshed nothing");
                }
            }
        }
        foreach (var l in lines) _out.WriteLine(l);
        Assert.NotEmpty(lines);
    }

    /// <summary>
    /// T-D3, the host halves of T49 and T55 (spec 3.7.3 items 1 and 4, 3.7.8 Q4 and Q5). A pitched rivet row on the
    /// plate's lower edge, on two host lengths (0.20 and 0.29 plan), at gearScale 1 and 1.1, at every tier: the run's
    /// pitch is pitch1 x gearScale / d(t) exactly; its count is floor((L - 2m) / p) + 1 (m = 0); the mean spacing is
    /// within 5% of the pitch from T2 (where the precision law's jitter can move it at most 2 x jitter / (n - 1)); every
    /// instance lies within jitter(t) x p of its slot (T4: exactly on it); a closed rim takes round(L / p) at L / n; and
    /// an engraved border's INK period is borderPeriod x gearScale / d(t), in chart tiles.
    /// </summary>
    [Fact]
    [Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void PitchRunsFollowTheLaw()
    {
        var pitch1 = Num(Lib.Modules["rivet"].Worn!["pitch1"]);
        foreach (var (id, length) in new[] { ("fix.plate.slab", 0.20), ("fix.plate.long", 0.29) })
            foreach (var scale in new[] { 1.0f, 1.1f })
                for (var tier = 1; tier <= 4; tier++)
                {
                    var host = DetailFixture.Host(id, tier, scale);
                    var o = DetailBuilder.Build(host, [DetailFixture.Call(id, "rivet", "dome", "edge.lower")], Lib, null);
                    Assert.Empty(o.Notices);
                    var d = TierQuality.Number("density", tier, Lib);
                    var p = pitch1 * scale / d;
                    var run = Assert.Single(o.Runs);
                    Assert.Equal("pitch", run.Rule);
                    Assert.Equal(p, run.Pitch, 9);
                    var n = (int)Math.Floor(length / p + 1e-6) + 1;
                    Assert.True(n == run.Count && n == o.Instances.Count,
                                $"{id} x{scale} T{tier}: {o.Instances.Count} rivets, the law says floor({length} / {p:0.#####}) + 1 = {n}");
                    // Slots along the edge (a plane: the line's x runs from +L/2 to -L/2 as the edge runs).
                    var xs = o.Instances.Select(i => (double)i.P.X).ToList();
                    var jitter = TierQuality.Number("jitter", tier, Lib);
                    var start = (length - (n - 1) * p) / 2;
                    var from = n > 1 && xs[0] < xs[^1] ? -length / 2 : length / 2;   // the end the edge runs from
                    for (var k = 0; k < n; k++)
                    {
                        var arc = Math.Abs(xs[k] - from);
                        var off = Math.Abs(arc - (start + k * p));
                        Assert.True(off <= jitter * p + 1e-5, $"{id} x{scale} T{tier} #{k}: {off:0.#####} off its slot, the precision law allows {jitter * p:0.#####}");
                    }
                    if (tier >= 2 && n > 1)
                    {
                        var mean = Math.Abs(xs[^1] - xs[0]) / (n - 1);
                        Assert.True(Math.Abs(mean - p) <= 0.05 * p, $"{id} x{scale} T{tier}: mean spacing {mean:0.#####} vs pitch {p:0.#####}");
                    }
                    // T-D3's INK half: the border's period follows d(t) and gearScale (chart tiles = host units x unitTiles).
                    var e = DetailBuilder.Build(host, [DetailFixture.Call(id, "engrave", "border", "edge.lower")], Lib, null);
                    var record = Assert.Single(e.Ink);
                    var bp = Num(Lib.Modules["engrave"].Worn!["borderPeriod"]![0]);
                    Assert.Equal(bp * scale / d * 1.475, record.Period, 4);
                }

        // The precision law over a FACE too (Q5 is about the craft, not the anchor kind): a stud grid on the plate keeps
        // each stagger row's height exactly and moves its studs along the row - at T1 the gaps of a row differ (each
        // within the pitch +- 2 x jitter x p), at T4 every gap is the pitch.
        foreach (var tier in new[] { 1, 4 })
        {
            var host = DetailFixture.Host("fix.plate.slab", tier);
            var face = host.Anchors.Anchors.Single(a => a.Kind == GearGrammar.AnchorKind.Face);
            var uDir = (face.Samples[1].P - face.Samples[0].P).Normalized();
            var vDir = (face.Samples[face.Columns].P - face.Samples[0].P).Normalized();
            var o = DetailBuilder.Build(host, [DetailFixture.Call(host.Id, "rivet", "stud", "face.outer")], Lib, null);
            Assert.Empty(o.Notices);
            var p = pitch1 / TierQuality.Number("density", tier, Lib);
            var jitter = TierQuality.Number("jitter", tier, Lib);
            var rows = o.Instances.GroupBy(i => Math.Round(i.P.Dot(vDir), 5)).ToList();
            Assert.True(rows.Count >= 2, $"plate T{tier}: the stud grid has {rows.Count} row(s)");
            var spreads = new List<double>();
            foreach (var row in rows)
            {
                var us = row.Select(i => (double)i.P.Dot(uDir)).OrderBy(u => u).ToList();
                var gaps = us.Zip(us.Skip(1), (a, b) => b - a).ToList();
                Assert.All(gaps, g => Assert.True(Math.Abs(g - p) <= 2 * jitter * p + 1e-5, $"plate T{tier}: a stud gap {g:0.#####} vs pitch {p:0.#####}"));
                if (gaps.Count > 1) spreads.Add(gaps.Max() - gaps.Min());
            }
            Assert.NotEmpty(spreads);
            if (tier == 4) Assert.All(spreads, sp => Assert.True(sp < 1e-5, $"plate T4: a stud row's gaps spread {sp:0.######}"));
            else Assert.Contains(spreads, sp => sp > 1e-4);
        }

        // A closed rim: the pad's lower edge takes round(L / p) rivets at exactly L / n (symmetry is an operator).
        for (var tier = 1; tier <= 4; tier++)
        {
            var host = DetailFixture.Host("fix.pad", tier);
            var o = DetailBuilder.Build(host, [DetailFixture.Call("fix.pad", "rivet", "dome", "edge.lower")], Lib, null);
            Assert.Empty(o.Notices);
            var rim = host.Anchors.Anchors.Single(a => DetailBuilder.FullName(a) == "edge.lower");
            var L = DetailBuilder.TotalArc(rim);   // the rivet row's inset moves it up the dome, so measure the run itself
            var run = Assert.Single(o.Runs);
            var placed = o.Instances.Count;
            var p = pitch1 / TierQuality.Number("density", tier, Lib);
            Assert.True(placed >= 3 && Math.Abs(placed - L / p) <= Math.Max(1, L / p * 0.25),
                        $"pad T{tier}: {placed} rivets round a rim of {L:0.####} at pitch {p:0.####}");
            Assert.Equal(placed, run.Count);
            if (tier == 4)
            {
                // No jitter at T4: an exact even step round the loop, every chord equal.
                var chords = Enumerable.Range(0, placed).Select(k => (o.Instances[(k + 1) % placed].P - o.Instances[k].P).Length()).ToList();
                Assert.True(chords.Max() - chords.Min() < 1e-4f, $"pad T4: chords {chords.Min():0.#####}..{chords.Max():0.#####}");
            }
        }
    }

    /// <summary>
    /// T-D4, T45's relief-seat half (spec 3.7.3 item 5, 3.8.5 C-5's rule for details): every instance that is geometry
    /// at some level stands on the outermost present surface - its base within 0.002 of it, never sunk deeper - on every
    /// host, for the shared kits at T4 and a staggered stud grid; also when the host published its anchors 0.008 off
    /// its surface (the builder seats, it does not trust the publisher). A builder that seated on a surface 0.01 out
    /// (the fixture StandoffSeat) is red on every such instance.
    /// </summary>
    [Fact]
    [Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void ReliefSeatsOnItsSurface()
    {
        // W9: the shipped rivet, roll and setting paint at LOD0 (rivet and roll stand only the stop-gap's capped relief
        // at LOD-H, QUESTIONS 10 (b)); the seat law is tested on their relief form (DetailFixture.ReliefLib, request
        // W9-2 item 2).
        var Lib = DetailFixture.ReliefLib.Value;
        foreach (var id in DetailFixture.HostIds)
        {
            var truth = DetailFixture.Seat(id);
            var calls = SeatWorkload(id);
            foreach (var lift in new[] { 0f, 0.008f })
            {
                var o = DetailBuilder.Build(DetailFixture.Host(id, 4, anchorLift: lift), calls, Lib, null);
                Assert.True(o.Instances.Any(i => i.Lods.Length > 0), $"{id}: the seat workload placed no geometry");
                var problems = DetailBuilder.SeatProblems(o, truth);
                Assert.True(problems.Count == 0, $"{id} (anchors lifted {lift}):\n" + string.Join("\n", problems));
            }
            var off = DetailBuilder.Build(DetailFixture.Host(id, 4, wrapSeat: s => new DetailFixture.StandoffSeat(s, 0.01f)), calls, Lib, null);
            var red = DetailBuilder.SeatProblems(off, truth);
            Assert.Equal(off.Instances.Count(i => i.Lods.Length > 0), red.Count);
        }
    }

    /// <summary>The seat workload of a host: the edge kit its edges take at T4 and a stud grid over its face, or the
    /// held fittings, so every host carries points, lines and faces.</summary>
    private static List<DetailCall> SeatWorkload(string id)
    {
        var host = DetailFixture.Host(id, 4);
        var calls = new List<DetailCall>();
        foreach (var a in host.Anchors.Anchors)
        {
            var full = DetailBuilder.FullName(a);
            switch (a.Kind)
            {
                case GearGrammar.AnchorKind.Edge when GearGrammar.EdgeTakesModules(DetailBuilder.EdgeClassOf(a)):
                    calls.AddRange(DetailFixture.Kit(Lib, "edge.metal", 4, id, full));
                    if (host.Block == GearGrammar.SizeBlock.Held)
                        calls.Add(DetailFixture.Call(id, "rivet", "dome", full, new JsonObject { ["n"] = 8 }));
                    break;
                case GearGrammar.AnchorKind.Ring:
                    calls.AddRange(DetailFixture.Kit(Lib, "fitting.end", 4, id, full));
                    break;
                case GearGrammar.AnchorKind.Face:
                    calls.Add(DetailFixture.Call(id, "rivet", "stud", full, host.Block == GearGrammar.SizeBlock.Held ? new JsonObject { ["n"] = 5 } : null));
                    break;
                case GearGrammar.AnchorKind.Point:
                    calls.Add(DetailFixture.Call(id, "setting", "cabochon", full, host.Block == GearGrammar.SizeBlock.Held ? null : new JsonObject { ["R"] = 0.010 }));
                    break;
                case GearGrammar.AnchorKind.Seam or GearGrammar.AnchorKind.Path:
                    calls.Add(DetailFixture.Call(id, "strap", "strap", full));
                    break;
            }
        }
        return calls;
    }

    /// <summary>
    /// T-D2, T53's byte half (spec 3.7.3 item 8: no RNG, no time; T53): one workload - every host, every tier, its edge
    /// kits, fittings, studs and settings - gives one canonical text at 1 and at 8 threads, and the same SHA-256 in a
    /// second process (a child test host running <see cref="TwinProcessWritesTheBytes"/> on the same assembly).
    /// </summary>
    [Fact]
    [Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void TheBytesAreEqualAcrossThreadsAndProcesses()
    {
        var one = WorkloadHash(1);
        var eight = WorkloadHash(8);
        Assert.Equal(one, eight);
        _out.WriteLine($"[details] workload sha256 {one}");

        var outFile = Path.Combine(Path.GetTempPath(), $"g1-detail-twin-{System.Environment.ProcessId}-{Guid.NewGuid():N}.txt");
        try
        {
            var dll = typeof(DetailBuilderTests).Assembly.Location;
            var psi = new ProcessStartInfo("dotnet")
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(dll)!,
            };
            foreach (var a in new[] { "test", dll, "--nologo", "--filter",
                                      $"FullyQualifiedName={typeof(DetailBuilderTests).FullName}.{nameof(TwinProcessWritesTheBytes)}" })
                psi.ArgumentList.Add(a);
            psi.Environment[TwinVariable] = outFile;
            // Both streams drained by events, so a chatty child never blocks on a full pipe (and no test thread waits
            // on a task, xUnit1031).
            var log = new StringBuilder();
            using var p = new Process { StartInfo = psi };
            p.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (log) log.AppendLine(e.Data); };
            p.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (log) log.AppendLine(e.Data); };
            Assert.True(p.Start(), "could not start the twin test host");
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            Assert.True(p.WaitForExit(300_000), "the twin test host did not finish in 300 s");
            p.WaitForExit();
            Assert.True(p.ExitCode == 0 && File.Exists(outFile), $"the twin process failed (exit {p.ExitCode}):\n{log}");
            Assert.Equal(one, File.ReadAllText(outFile).Trim());
        }
        finally
        {
            if (File.Exists(outFile)) File.Delete(outFile);
        }
    }

    /// <summary>The environment variable naming the file a twin process writes its workload hash to.</summary>
    private const string TwinVariable = "G1_DETAIL_TWIN_OUT";

    /// <summary>
    /// The second process of T-D2: run by <see cref="TheBytesAreEqualAcrossThreadsAndProcesses"/> in a child test host,
    /// it writes the workload's hash to the file its parent named. Run on its own (no variable set) it checks the
    /// workload is deterministic within its process, so it is never a silent pass.
    /// </summary>
    [Fact]
    [Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void TwinProcessWritesTheBytes()
    {
        var hash = WorkloadHash(4);
        var target = System.Environment.GetEnvironmentVariable(TwinVariable);
        if (string.IsNullOrEmpty(target)) Assert.Equal(hash, WorkloadHash(1));
        else File.WriteAllText(target, hash);
    }

    private static string WorkloadHash(int threads)
    {
        var jobs = DetailFixture.HostIds.SelectMany(id => Enumerable.Range(1, 4).Select(t => (id, t))).ToList();
        var texts = new string[jobs.Count];
        Parallel.For(0, jobs.Count, new ParallelOptions { MaxDegreeOfParallelism = threads }, k =>
        {
            var (id, tier) = jobs[k];
            var calls = SeatWorkload(id);
            var o = DetailBuilder.Build(DetailFixture.Host(id, tier), calls, Lib,
                                        new DetailBuilder.BudgetShare(400, 120, 40) { LodH = 600 });
            texts[k] = DetailBuilder.CanonicalText(o);
        });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(texts))));
    }

    /// <summary>
    /// Keep-outs (spec 3.7.3 item 7, 3.7.9.2 C3): an instance whose footprint enters one is SKIPPED AND COUNTED, never
    /// moved. A T2 stud grid over the cuirass span (pitch 0.04: 9 rows at s 0.415 + 0.04 k; even rows 14 studs every
    /// 14.33 degrees from -93.1, odd rows 13 between them, by hand; each stud then moved by T2's precision jitter along
    /// its row, 0.08 of the pitch at most) meets the chest glyph reserve (s 0.62-0.74, theta -40..40, grown by each
    /// stud's head radius R). Which studs it takes is worked out here from the free grid's own positions on the 0.16
    /// cylinder (theta = atan2(z, x), s = 0.40 + y), independently of the builder's canonical samples; those are
    /// skipped and counted, the grid's one far record (its LOD1 dot field over the face, the TINT the bake reads since
    /// W9) is cut round the reserve, one more, and no placed stud was moved off its slot to dodge it. W9: on its relief
    /// form and pre-W9 head radius (DetailFixture.ReliefLib, request W9-2 item 2), the vehicle this count was worked on.
    /// </summary>
    [Fact]
    [Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void KeepOutsAreSkippedAndCounted()
    {
        var Lib = DetailFixture.ReliefLib.Value;
        var host = DetailFixture.Host("fix.shell.span", 2);
        var o = DetailBuilder.Build(host, [DetailFixture.Call(host.Id, "rivet", "stud", "face.outer")], Lib, null);
        Assert.Empty(o.Notices);
        var free = DetailBuilder.Build(host with { KeepOuts = [] }, [DetailFixture.Call(host.Id, "rivet", "stud", "face.outer")], Lib, null);
        // The free grid itself, by hand: five even rows of 14 and four odd rows of 13 between them.
        Assert.Equal(5 * 14 + 4 * 13, free.Instances.Count);
        // The studs the reserve takes, from their positions: the chart converts a head radius R (plan) to s by
        // unitTiles / lengthTiles and to degrees by unitTiles / turnTiles x 360 (0.78, 1.48, 1.475 in the fixture).
        var margin = double.MaxValue;
        var taken = free.Instances.Where(i =>
        {
            var theta = Math.Atan2(i.P.Z, i.P.X) * 180 / Math.PI;
            var sAt = 0.40 + i.P.Y;
            var (ds, dth) = (i.Size * 1.475 / 0.78, i.Size * 1.475 / 1.48 * 360);
            // How far outside the grown rectangle, in plan units (negative: inside it).
            var outside = Math.Max(Math.Max(0.62 - ds - sAt, sAt - 0.74 - ds) * 0.78 / 1.475,
                                   (Math.Abs(theta) - 40 - dth) / 360 * 1.48 / 1.475);
            margin = Math.Min(margin, Math.Abs(outside));
            return outside <= 0;
        }).ToList();
        _out.WriteLine($"T2 stud grid: {taken.Count} of {free.Instances.Count} studs in the grown reserve; the closest stud is {margin:0.#####} plan from its edge");
        Assert.True(margin > 1e-4, "a stud sits on the reserve's edge, so the count would rest on rounding");
        Assert.InRange(taken.Count, 20, 30);
        Assert.Equal(taken.Count + 1, o.SkippedByKeepOut);
        Assert.Equal([("glyph.chest", taken.Count + 1)], o.SkippedByReason);
        Assert.Equal(free.Instances.Count, o.Instances.Count + taken.Count);
        // Every placed stud is one of the free grid's NOT taken, at the same place (skipped, never moved).
        var keptAt = free.Instances.Except(taken).Select(i => i.P).ToList();
        Assert.All(o.Instances, i => Assert.Contains(keptAt, p => (p - i.P).Length() < 1e-6f));

        // A line through the reserve is CUT, not skipped whole: the stitched closure seam (s 0.40-0.75 at theta 0) keeps
        // its run below the reserve (s 0.40-0.62) and its short run above it (s 0.74-0.75), each stopping AT the
        // reserve's edge (the line is tested along its length, ASparseLineIsCutAtTheReserve), one cut: the records'
        // half-width pads trimmed at that edge are the same crossing, not more of them.
        var seam = DetailBuilder.Build(host, [DetailFixture.Call(host.Id, "stitch", "row", "seam.closure")], Lib, null);
        Assert.Empty(seam.Notices);
        Assert.Equal([("glyph.chest", 1)], seam.SkippedByReason);
        Assert.Equal(2, seam.Instances.Count);
        var below = Assert.Single(seam.Instances[0].Ink);
        var above = Assert.Single(seam.Instances[1].Ink);
        Assert.True(below.V1 <= 0.62f * 0.78f + 1e-5f && below.V1 >= 0.62f * 0.78f - 0.005f,
                    $"the stitch row below ends at v {below.V1}, not at the reserve's edge (v {0.62f * 0.78f})");
        Assert.True(above.V0 >= 0.74f * 0.78f - 1e-5f && above.V0 <= 0.74f * 0.78f + 0.005f,
                    $"the stitch row above starts at v {above.V0}, not at the reserve's edge (v {0.74f * 0.78f})");

        // An engraved field over the whole face keeps its ornament round the reserve: its one record becomes the four
        // rectangles about the glyph's (C3), the cut counted once, and none of them covers the reserve.
        var field = DetailBuilder.Build(host, [DetailFixture.Call(host.Id, "engrave", "field", "face.outer")], Lib, null);
        Assert.Empty(field.Notices);
        Assert.Equal([("glyph.chest", 1)], field.SkippedByReason);
        Assert.Equal(4, field.Ink.Count);
        var turn = 1.48f;
        foreach (var r in field.Ink)
        {
            var (ru0, ru1) = (r.U0 % turn, r.U0 % turn + (r.U1 - r.U0));   // the record in [0, turn) + its width
            var insideV = r.V0 < 0.74f * 0.78f - 1e-5f && r.V1 > 0.62f * 0.78f + 1e-5f;
            bool OverlapsU(double a, double b) => ru0 < b - 1e-5 && ru1 > a + 1e-5;
            var insideU = OverlapsU(-40.0 / 360 * turn + turn, 40.0 / 360 * turn + turn) || OverlapsU(-40.0 / 360 * turn, 40.0 / 360 * turn);
            Assert.False(insideU && insideV, $"a field record {r.U0}..{r.U1} x {r.V0}..{r.V1} still covers the reserve");
        }

        // C3's one exception is the T2 border exactly (Q6: a `line` border in ink.mid): it crosses the reserve whole and
        // nothing is counted; the same border in any other role (ink.dark here, as a T3 kit writes it) is cut round it.
        var t2 = DetailBuilder.Build(host, [DetailFixture.Call(host.Id, "engrave", "border", "face.outer", new JsonObject { ["role"] = "ink.mid" })], Lib, null);
        Assert.Empty(t2.Notices);
        Assert.Empty(t2.SkippedByReason);
        Assert.Equal("ink.mid", Assert.Single(t2.Ink).Role);
        var dark = DetailBuilder.Build(host, [DetailFixture.Call(host.Id, "engrave", "border", "face.outer", new JsonObject { ["role"] = "ink.dark" })], Lib, null);
        Assert.Empty(dark.Notices);
        Assert.Equal([("glyph.chest", 1)], dark.SkippedByReason);
        Assert.True(dark.Ink.Count > 1, $"the ink.dark border was not cut round the reserve ({dark.Ink.Count} record)");
    }

    /// <summary>
    /// Keep-outs test a line along its LENGTH, not only at its publisher's samples (spec 3.7.3 item 7, 3.7.9.2 C3; the
    /// F2b review's keep-out finding): a strap PATH published as just two points, at s 0.68 from theta -60 to +60 over
    /// the cuirass span, crosses the chest reserve between its samples (neither lies in it). It is CUT, once, into its
    /// two ends; every control point of both straps lies outside the reserve grown by the strap's half width (0.010 plan
    /// = 3.58 degrees on the 0.16 cylinder), on the surface it crosses (seated, never sunk along the chord), and each end
    /// stops AT that edge as the line's own canonical coordinates place it, not a re-sampling step short of it. Between
    /// two samples a line's (s, theta) are interpolated while its point is the seated chord's, so the end lies where the
    /// chord crosses the canonical edge: theta_lin(t) = -60 + 120 t meets -43.59 at t = 0.137, where the chord's own angle
    /// is atan(tan 60 x (2t - 1)) = -51.47 degrees (a publisher that wants the strap to meet the reserve exactly samples
    /// its line at its grid's density, as FieldOf does).
    /// </summary>
    [Fact]
    [Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void ASparseLineIsCutAtTheReserve()
    {
        // W9: the strap's relief form, the vehicle whose control points this case reads (DetailFixture.ReliefLib).
        var Lib = DetailFixture.ReliefLib.Value;
        var id = "fix.shell.span";
        var host = DetailFixture.Host(id, 2);
        var (grid, _) = DetailFixture.Shape(DetailFixture.Row(id));
        var ring = Assert.Single(DetailBuilder.FieldOf(id, grid, new DetailBuilder.FieldSpec(
            [], [], [new DetailBuilder.GridLoop(GearGrammar.AnchorKind.Ring, "probe", 0.68f)], [], null)).Anchors);
        // Columns every 5 degrees from -100: column 8 is theta -60 (published wrapped, 300), column 32 is +60.
        var (a, b) = (ring.Samples[8], ring.Samples[32]);
        Assert.Equal(300f, a.Theta, 2);
        Assert.Equal(60f, b.Theta, 2);
        var cross = new DetailBuilder.FieldAnchor(GearGrammar.AnchorKind.Path, "cross", null, false, 0,
                                                  [a with { Arc = 0 }, b with { Arc = (b.P - a.P).Length() }]);
        var sparse = host with { Anchors = new DetailBuilder.Field(id, [.. host.Anchors.Anchors, cross]) };
        var o = DetailBuilder.Build(sparse, [DetailFixture.Call(id, "strap", "strap", "path.cross")], Lib, null);
        Assert.Empty(o.Notices);
        Assert.Equal([("glyph.chest", 1)], o.SkippedByReason);
        Assert.Equal(2, o.Instances.Count);
        var grown = 40 + 0.010 * 1.475 / 1.48 * 360;   // the reserve's theta half width + the strap's footprint
        var nearest = double.MaxValue;
        foreach (var inst in o.Instances)
        {
            var part = Assert.Single(inst.Parts);
            foreach (var c in (part["ctrl"] as JsonArray)!)
            {
                var p = DetailFixture.V(c);
                var theta = Math.Atan2(p.Z, p.X) * 180 / Math.PI;
                Assert.True(Math.Abs(theta) >= grown - 1e-3, $"a strap control point at theta {theta:0.###} is inside the reserve (grown to {grown:0.###})");
                Assert.True(Math.Abs(new Vector2(p.X, p.Z).Length() - 0.16f) < 0.01f, $"a strap control point at radius {new Vector2(p.X, p.Z).Length():0.####} is off the surface it crosses");
                nearest = Math.Min(nearest, Math.Abs(theta));
            }
        }
        var tEdge = (60 - grown) / 120;
        var chordEdge = Math.Abs(Math.Atan(Math.Tan(Math.PI / 3) * (2 * tEdge - 1)) * 180 / Math.PI);
        Assert.True(Math.Abs(nearest - chordEdge) <= 0.5, $"the cut stops at theta {nearest:0.###}, not at the reserve's edge on the line ({chordEdge:0.###})");
    }

    /// <summary>
    /// Misses are loud (D21, T54; the F2b review's major finding): a geometry instance whose host rides no joint where it
    /// sits draws nothing, and that is SAID - one notice per run naming the part - never a silent empty instance that the
    /// budget still counts. <see cref="DetailBuilder.PlacedForm.Rides"/> is init-only and defaults to empty, so a
    /// publisher that builds the record positionally and forgets it is told. The run is still placed (the manifest
    /// keeps it), its instances carry no level mask and no part, and the vertex estimate counts none of them; a span for
    /// another part only is the same miss; the marked module of a miss on such a host says it cannot draw either. A
    /// variant row that draws no geometry (a crest row with no template, merged as a toy row: the loader lets a row
    /// leave its form out) is the other cause, said the same.
    /// </summary>
    [Fact]
    [Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void AGeometryInstanceThatRidesNoJointIsSaid()
    {
        // W9: a rivet row that IS geometry at LOD-H and LOD0, its relief form (DetailFixture.ReliefLib).
        var Lib = DetailFixture.ReliefLib.Value;
        var id = "fix.plate.slab";
        var host = DetailFixture.Host(id, 3);
        var rivets = DetailFixture.Call(id, "rivet", "dome", "edge.lower");
        var ok = DetailBuilder.Build(host, [rivets], Lib, null);
        Assert.Empty(ok.Notices);
        Assert.All(ok.Instances, i => Assert.True(i.Lods.Length > 0 && i.Parts.Count > 0));

        foreach (var rides in new IReadOnlyList<DetailBuilder.RideSpan>[] { [], [new DetailBuilder.RideSpan("torso", 1f, "chest")] })
        {
            var bare = DetailBuilder.Build(host with { Rides = rides }, [rivets], Lib, null);
            var notice = Assert.Single(bare.Notices);
            Assert.Contains("rides no joint on part arm.R", notice, StringComparison.Ordinal);
            Assert.Equal(ok.Instances.Count, bare.Instances.Count);
            Assert.All(bare.Instances, i => Assert.True(i.Lods.Length == 0 && i.Parts.Count == 0, $"#{i.Index}: '{i.Lods}', {i.Parts.Count} parts"));
            Assert.Equal(ok.Runs.Select(r => r.Count), bare.Runs.Select(r => r.Count));
            Assert.Equal(0, bare.Vertices.Lod0);
            Assert.Equal(0, bare.Vertices.LodH);
        }

        var miss = DetailBuilder.Build(host with { Rides = [] }, [DetailFixture.Call(id, "rivet", "nosuchhead", "edge.lower")], Lib, null);
        Assert.Contains("not even the marked module draws", Assert.Single(miss.Notices), StringComparison.Ordinal);
        Assert.Equal("", Assert.Single(miss.Instances).Lods);

        var toy = new JsonObject
        {
            ["variants"] = new JsonObject { ["crest"] = new JsonObject { ["toyNoForm"] = new JsonObject() } },
            ["trimKits"] = new JsonObject(),
        };
        var root = Path.Combine(Path.GetTempPath(), $"g1-undrawn-{System.Environment.ProcessId}-{Guid.NewGuid():N}");
        try
        {
            var cfg = LoadMerged(root, toy, dropWord: null, out var warning, out var notices);
            Assert.True(cfg is not null, $"the toy library did not load: {warning}; {string.Join("; ", notices)}");
            var undrawn = DetailBuilder.Build(host, [DetailFixture.Call(id, "crest", "toyNoForm", "point.apex", new JsonObject { ["height"] = 0.05 })], cfg!, null);
            Assert.Contains("drew no part", Assert.Single(undrawn.Notices), StringComparison.Ordinal);
            Assert.All(undrawn.Instances, i => Assert.Equal("", i.Lods));
            Assert.Equal(0, undrawn.Vertices.Lod0);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// A value-only kind called in a SURFACE role. Request F2b-3, answered by FW1: edge.leather's T3 contrast stitching in
    /// the FIXED role <c>thread</c> (spec 3.7.4) draws its records in the stitch holes' ink.dark with the thread riding the
    /// record as its surface (InkRegion.Surface), so the detail shader paints the dash in the thread swatch: nothing is lost
    /// and nothing is said. A surface role with no fixed swatch (a material's own, <c>leather</c>) has nothing a record can
    /// carry, so it still draws value-only and the swap is said once per host, module and role (never silent).
    /// Mutation (FW1's records): the stitch emitter writing no surface turns the thread half red.
    /// </summary>
    [Fact]
    [Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void ASurfaceRoleOnAnInkKindIsSaid()
    {
        var id = "fix.plate.slab";
        var host = DetailFixture.Host(id, 3);
        var thread = new JsonObject { ["role"] = "thread" };
        var o = DetailBuilder.Build(host, [DetailFixture.Call(id, "stitch", "row", "edge.lower", thread),
                                           DetailFixture.Call(id, "stitch", "row", "edge.upper", (JsonObject)thread.DeepClone())], Lib, null);
        Assert.Empty(o.Notices);
        Assert.Equal(2, o.Ink.Count);
        Assert.All(o.Ink, r => Assert.Equal(("ink.dark", "thread"), (r.Role, r.Surface)));
        Assert.All(InkRegions.Pack(o.Ink).Chunk(InkRegions.FloatsPerRecord).Take(2), f => Assert.Equal(1f, f[InkRegions.OffSurface]));

        var leather = new JsonObject { ["role"] = "leather" };
        var said = DetailBuilder.Build(host, [DetailFixture.Call(id, "stitch", "row", "edge.lower", leather),
                                              DetailFixture.Call(id, "stitch", "row", "edge.upper", (JsonObject)leather.DeepClone())], Lib, null);
        var notice = Assert.Single(said.Notices);
        Assert.Contains("surface role 'leather'", notice, StringComparison.Ordinal);
        Assert.Equal(2, said.Ink.Count);
        Assert.All(said.Ink, r => Assert.Equal(("ink.dark", (string?)null), (r.Role, r.Surface)));

        var plain = DetailBuilder.Build(host, [DetailFixture.Call(id, "stitch", "row", "edge.lower")], Lib, null);
        Assert.Empty(plain.Notices);
        Assert.All(plain.Ink, r => Assert.Null(r.Surface));
    }

    /// <summary>The line's total turning, in degrees, from its samples' tangents.</summary>
    private static double TurningDeg(DetailBuilder.FieldAnchor a)
    {
        var turn = 0.0;
        for (var k = 1; k < a.Samples.Count; k++)
            turn += Math.Acos(Math.Clamp(a.Samples[k - 1].T.Dot(a.Samples[k].T), -1f, 1f)) * 180 / Math.PI;
        return turn;
    }

    /// <summary>The distance from a point to a polyline (the line's samples, closed when the line is).</summary>
    private static float DistanceToLine(Vector3 p, DetailBuilder.FieldAnchor a)
    {
        var best = float.MaxValue;
        var n = a.Samples.Count;
        for (var k = 0; k < (a.Closed ? n : n - 1); k++)
        {
            var s0 = a.Samples[k].P;
            var s1 = a.Samples[(k + 1) % n].P;
            var d = s1 - s0;
            var t = d.LengthSquared() > 0 ? Math.Clamp((p - s0).Dot(d) / d.LengthSquared(), 0f, 1f) : 0f;
            best = Math.Min(best, (p - (s0 + d * t)).Length());
        }
        return best;
    }

    /// <summary>
    /// FW1 (JF's flag 4: "crests run tangent on curved edges"). A crest that spans a CURVED line bends with it: the
    /// shell span's hem turns 200 degrees round the torso, and a comb along it (spec 3.7.5's comb, a fin along a helm's
    /// meridian or a brow band) placed rigidly on the middle sample's tangent would leave the hem by the span's sagitta
    /// (about 0.16 here) at both ends - a straight plank standing off the curve. Each part whose rigid placement would
    /// leave its line by more than the seat gap is swept along it instead: one loft whose stations take the line's own
    /// frame at their own arc, so every station sits within the crest's own height of the hem. A haute on the same hem - a
    /// plate thin along the run, hanging from it - departs by less than its root is sunk, so it stays the rigid slab it was
    /// drawn as (its taper and bevel kept; FW1's second pass swept it into a block). Mutations (FW1's records): the sweep
    /// never taken (the seat gap raised past any departure) leaves the comb a rigid slab, and the root depth left out of
    /// the float test sweeps the haute: each turns this red.
    /// </summary>
    [Fact]
    [Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void ACrestBendsWithItsCurvedLine()
    {
        var id = "fix.shell.span";
        var host = DetailFixture.Host(id, 4);
        var line = host.Anchors.Anchors.Where(a => a.Kind == GearGrammar.AnchorKind.Edge && GearGrammar.EdgeTakesModules(DetailBuilder.EdgeClassOf(a)))
                       .OrderByDescending(TurningDeg).ThenBy(a => a.Name, StringComparer.Ordinal).First();
        _out.WriteLine($"line {DetailBuilder.FullName(line)}: {line.Samples.Count} samples, turning {TurningDeg(line):0.#} degrees");
        Assert.True(TurningDeg(line) > 90, $"the fixture's curved edge turns only {TurningDeg(line):0.#} degrees");
        const double height = 0.05;
        var o = DetailBuilder.Build(host, [DetailFixture.Call(id, "crest", "comb", DetailBuilder.FullName(line), new JsonObject { ["height"] = height })], Lib, null);
        Assert.Empty(o.Notices);
        var parts = o.Instances.SelectMany(i => i.Parts).ToList();
        Assert.NotEmpty(parts);
        var stations = 0;
        foreach (var part in parts)
        {
            var kind = part["kind"]?.GetValue<string>();
            Assert.True(kind == "loft", $"a comb part spanning a {TurningDeg(line):0}-degree hem is a rigid {kind}: it cannot follow the curve");
            var ctrl = part["ctrl"]!.AsArray().Select(DetailFixture.V).ToList();
            Assert.True(ctrl.Count >= 4, $"a swept comb has {ctrl.Count} stations");
            foreach (var p in ctrl)
            {
                var d = DistanceToLine(p, line);
                Assert.True(d <= height + 0.002, $"a comb station stands {d:0.####} from the hem (its height is {height})");
                stations++;
            }
        }
        _out.WriteLine($"{parts.Count} part(s), {stations} stations, every one within {height + 0.002} of the hem");

        var haute = DetailBuilder.Build(host, [DetailFixture.Call(id, "crest", "haute", DetailBuilder.FullName(line), new JsonObject { ["height"] = height })], Lib, null);
        Assert.Empty(haute.Notices);
        var plate = Assert.Single(haute.Instances.SelectMany(i => i.Parts));
        Assert.Equal("slab", plate["kind"]?.GetValue<string>());
        Assert.NotNull(plate["taper"]);
    }

    /// <summary>
    /// FW3a (the owner's answer "crest-ring-or-repeat", 2026-10-16): a POINT ornament called along a whole CLOSED edge
    /// repeats at a spacing round the rim, like rivets - "each copy keeps its own shape (a crown of points, a row of
    /// acorns, a ring of horns). The spacing comes from the same tier rule the rivets use, so a higher tier sets copies
    /// closer and sharper, not bigger." On a worn band's closed cuff and a held shield's rim, every variant whose row
    /// says <c>"along": "repeat"</c> places at least three copies at T1 and more at T4, its pitch exactly the density law
    /// on 3 copy footprints (the bead's and the point's footprint is their height: independent arithmetic here), the count
    /// round(arc / pitch); every copy is its own rigid template (never one swept ring: the bead stays a blob), the same
    /// size at T4 as its call's height says (not bigger), and the point is sharper by the tip ratio AT THE SAME OUTWARD
    /// EXTENT (FW5, note N20: height = size x length[t], base half = 0.5 x size / r, at a point anchor too; FW3a read
    /// the ratio as a height, twice as tall at T4, which is now the red fixture). The comb (an edge form) still runs as
    /// one instance, and a point form on an OPEN line still runs along it. Mutations (FW3a's records): the repeat branch
    /// off (one ring again), the pitch read without the density law (T1 and T4 equal), the copies swept, and the base
    /// read from the lengthened height each turn this red.
    /// </summary>
    [Fact]
    [Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void APointFormRepeatsRoundAClosedRim()
    {
        var crest = Lib.Modules["crest"];
        var repeating = crest.VariantWords.Where(w => DetailBuilder.RepeatsAlong(crest.Variants[w])).ToList();
        Assert.Equal(["point", "finial.bead", "finial.scroll", "finial.acorn", "plume", "horn", "gadling", "spur", "liripipe"], repeating);
        foreach (var (id, edge) in new[] { ("fix.band.R", "edge.cuff.0"), ("fix.shield", "edge.rim") })
        {
            var held = DetailFixture.Host(id, 1).Block == GearGrammar.SizeBlock.Held;
            var call = held ? new JsonObject() : new JsonObject { ["height"] = 0.02 };
            foreach (var variant in repeating)
            {
                var counts = new int[5];
                for (var tier = 1; tier <= 4; tier++)
                {
                    var host = DetailFixture.Host(id, tier);
                    var line = host.Anchors.Anchors.Single(a => DetailBuilder.FullName(a) == edge);
                    Assert.True(line.Closed, $"{id} {edge} is not closed");
                    var o = DetailBuilder.Build(host, [DetailFixture.Call(id, "crest", variant, edge, (JsonObject)call.DeepClone())], Lib, null);
                    var where = $"{id} T{tier} crest/{variant}@{edge}";
                    Assert.True(o.Notices.Count == 0, $"{where}: {string.Join("; ", o.Notices)}");
                    var run = Assert.Single(o.Runs);
                    Assert.Equal("pitch", run.Rule);
                    counts[tier] = o.Instances.Count;
                    var size = held ? 2 * 0.006 : 0.02 * host.Scale;
                    if (variant is "point" or "finial.bead")
                    {
                        // Their footprint along the rim is their height (template z from -0.5 to 0.5): the density law
                        // on 3 footprints, and the closed loop's count round(arc / pitch).
                        var pitch = TierQuality.Pitch(3.0 * size, tier, Lib);
                        Assert.Equal(pitch, run.Pitch, 6);
                        Assert.Equal(Math.Max(1, (int)Math.Round(DetailBuilder.TotalArc(line) / pitch)), o.Instances.Count);
                    }
                    var kinds = o.Instances.Select(i => string.Join(",", i.Parts.Select(p => p["kind"]?.GetValue<string>()))).Distinct().ToList();
                    Assert.True(kinds.Count == 1, $"{where}: copies draw different templates ({string.Join(" | ", kinds)})");
                    var template = crest.Variants[variant]["parts"]!.AsArray().Select(p => p!["kind"]!.GetValue<string>());
                    Assert.Equal(string.Join(",", template), kinds[0]);
                    foreach (var inst in o.Instances.Where(_ => variant == "finial.bead"))
                    {
                        var r = inst.Parts[0]["radii"]!.AsArray().Select(x => x!.GetValue<double>()).ToArray();
                        // The part's numbers are written to 6 decimals (R6), so they are held to 2e-6.
                        Assert.True(Math.Abs(0.5 * inst.Size - r[0]) < 2e-6, $"{where}: a bead {r[0]} tall for its size {inst.Size}");
                        Assert.True(Math.Abs(0.5 * inst.Size - r[2]) < 2e-6, $"{where}: a bead {r[2]} along the rim for its size {inst.Size}: its own size, never the run's arc");
                        if (tier == 4) Assert.True(Math.Abs(size - inst.Size) < 2e-6, $"{where}: a T4 copy of size {inst.Size}, the call's {size}: T4 is exact (no jitter) and never bigger");
                    }
                    foreach (var inst in o.Instances.Where(_ => variant == "point"))
                        AssertSharperNotBigger(inst, tier, where);
                }
                Assert.True(counts[1] >= 3 && counts[4] > counts[1] && counts.Skip(2).Zip(counts.Skip(1)).All(z => z.First >= z.Second),
                            $"{id} crest/{variant}@{edge}: {string.Join("/", counts.Skip(1))} copies at T1-T4");
                _out.WriteLine($"{id} crest/{variant}@{edge}: {string.Join("/", counts.Skip(1))} copies at T1-T4");
            }

            // The comb is an EDGE form: it keeps running round the rim as one instance.
            var comb = DetailBuilder.Build(DetailFixture.Host(id, 4), [DetailFixture.Call(id, "crest", "comb", edge, (JsonObject)call.DeepClone())], Lib, null);
            Assert.Equal("span", Assert.Single(comb.Runs).Rule);
            Assert.Single(comb.Instances);
        }

        // An OPEN line keeps a point form running along it (the owner's rule is for a whole closed edge).
        var plate = DetailFixture.Host("fix.plate.slab", 4);
        var open = plate.Anchors.Anchors.First(a => a.Kind == GearGrammar.AnchorKind.Edge && !a.Closed && GearGrammar.EdgeTakesModules(DetailBuilder.EdgeClassOf(a)));
        var one = DetailBuilder.Build(plate, [DetailFixture.Call(plate.Id, "crest", "horn", DetailBuilder.FullName(open), new JsonObject { ["height"] = 0.02 })], Lib, null);
        Assert.Equal("span", Assert.Single(one.Runs).Rule);
        Assert.Single(one.Instances);

        // At a POINT the same law: the tip ratio narrows the point's base under a constant height (FW5, N20).
        for (var tier = 1; tier <= 4; tier++)
        {
            var at = DetailBuilder.Build(DetailFixture.Host("fix.plate.slab", tier), [DetailFixture.Call("fix.plate.slab", "crest", "point", "point.apex", new JsonObject { ["height"] = 0.05 })], Lib, null);
            AssertSharperNotBigger(Assert.Single(at.Instances), tier, $"fix.plate.slab T{tier} crest/point@point.apex");
        }
    }

    /// <summary>
    /// A crest point's loft under FW5's law (review-2 note N20; D190 "closer and sharper, not bigger", D120's length law):
    /// its height is its size x <c>length</c>[t] (Q7's 1.00-1.06, the one tier row that may lengthen a form), and the tip
    /// ratio r = <c>tipRatio.crest</c>[t] / [T1] NARROWS its base: base half = 0.5 x size / r on both axes, within 2% (the
    /// parts are written to 6 decimals). Its outward extent from the host along the anchor normal is that height above its
    /// sunk root. FW3a's law (height = tipRatio x size on an unchanged base, "twice as tall at T4") is the red fixture:
    /// restored, it reads as <see cref="Fw3aTwiceAsTall"/>, which must be FALSE above T1 (at T1 both ratios are 1 and the
    /// laws agree).
    /// </summary>
    private static void AssertSharperNotBigger(DetailBuilder.ModuleInstance inst, int tier, string where)
    {
        var pt = Assert.Single(inst.Parts);
        Assert.Equal("loft", pt["kind"]?.GetValue<string>());
        var ctrl = pt["ctrl"]!.AsArray().Select(DetailFixture.V).ToList();
        var height = (ctrl[^1] - ctrl[0]).Length();
        var length = TierQuality.Number(DetailBuilder.LengthRow, tier, Lib);
        Assert.True(Math.Abs(height - length * inst.Size) < 1e-4, $"{where}: the point is {height:0.#####} tall; its size {inst.Size:0.#####} x length[T{tier}] {length:0.###} says {length * inst.Size:0.#####} (sharper never lengthens a point, N20)");
        // Its outward extent is that height less the root it is sunk by (C-4's rootIn x L, so nothing floats): the root
        // sits at or under the host surface, and the tip stands straight out along the anchor normal from it.
        var sink = (ctrl[0] - inst.P).Dot(inst.N);
        Assert.True(sink <= 1e-6, $"{where}: the point's root stands {sink:0.#####} off the host (it must be sunk into it, never float)");
        var reach = (ctrl[^1] - inst.P).Dot(inst.N);
        Assert.True(Math.Abs(reach - (sink + length * inst.Size)) < 1e-4, $"{where}: the point reaches {reach:0.#####} out along the anchor normal, not its height {length * inst.Size:0.#####} above its root at {sink:0.#####}");
        var r = TierQuality.Number("tipRatio.crest", tier, Lib) / TierQuality.Number("tipRatio.crest", GearGrammar.MinTier, Lib);
        var want = 0.5 * inst.Size / r;
        var baseRow = pt["prof"]!.AsArray()[0]!.AsArray();
        var (by, bz) = (baseRow[1]!.GetValue<double>(), baseRow[2]!.GetValue<double>());
        Assert.True(Math.Abs(by - want) <= 0.02 * want && Math.Abs(bz - want) <= 0.02 * want,
                    $"{where}: the point's base half is {by} x {bz}, not 0.5 x its size {inst.Size:0.#####} / r {r:0.###} = {want:0.#####} within 2% (sharpness narrows the base, N20)");
        Assert.False(tier > GearGrammar.MinTier && Fw3aTwiceAsTall(inst, tier), $"{where}: FW3a's law is back - the point stands tipRatio x its size tall ({height:0.#####}), bigger at T{tier}, not sharper");
    }

    /// <summary>FW3a's superseded law, kept as the fixture N20 names ("FW3a's 2x-tall copy restored ... is red"): a point
    /// whose height is <c>tipRatio.crest</c>[t] x its size. True of a FW3a-built point above T1, false of a FW5 one.</summary>
    private static bool Fw3aTwiceAsTall(DetailBuilder.ModuleInstance inst, int tier)
    {
        var pt = inst.Parts[0];
        var ctrl = pt["ctrl"]!.AsArray().Select(DetailFixture.V).ToList();
        var height = (ctrl[^1] - ctrl[0]).Length();
        return Math.Abs(height - TierQuality.Number("tipRatio.crest", tier, Lib) * inst.Size) < 1e-4;
    }

    /// <summary>
    /// How far an instance's parts reach from the host surface along the anchor normal (host units): the farthest point
    /// of any part from the instance's anchor sample along its normal. A SWEPT loft's control line runs along the edge
    /// at the part's centre height, so its profile half is added. A RIGID loft reaches to its farthest control station
    /// plus, at each station, the profile's half there times how far the profile disc tilts toward the normal
    /// (sqrt(1 - (t.N)^2), t the line's tangent): a crest point stands straight out (t = N), so its profile adds nothing,
    /// as before; a fringe strand leans out and down off its edge (DetailBuilder.Armor's EmitFringe), so its profile
    /// adds the part that faces outward. A slab reaches its centre plus its box's support along the normal, sum of
    /// half[i] x |R e[i] . N| with R its <c>rot</c> (a crest box's x is the normal, so that is its x half, as before; a
    /// fringe slab's x runs along the leaning strand); a blob its centre plus its ellipsoid's support,
    /// sqrt(sum (radii[i] x R e[i] . N)^2) (a crest bead's x radius, as before); a facet its centre plus its tip height.
    /// Request FW5-2 (row P0-9): the rule must size every SIL module's parts in ITS orientation, not the crest box's, or
    /// a second module's extent is read from the wrong axis. Any other kind is a throw: a part this cannot size would
    /// pass the extent law for free.
    /// </summary>
    private static double OutwardExtent(DetailBuilder.ModuleInstance inst, bool swept)
    {
        var best = double.MinValue;
        foreach (var part in inst.Parts)
        {
            var kind = part["kind"]?.GetValue<string>() ?? "";
            double Along(JsonNode? p) => (DetailFixture.V(p) - inst.P).Dot(inst.N);
            // The part's local axes in host space: rot is the body system's Euler degrees (R = Rz Ry Rx, PlaceTemplate's
            // Euler); a part written without one is axis-aligned.
            Vector3 Axis(Vector3 e) => part["rot"] is JsonArray r
                ? PieceRotation.FromEulerDegrees(r[0]!.GetValue<double>(), r[1]!.GetValue<double>(), r[2]!.GetValue<double>()).Apply(e)
                : e;
            double Support(Vector3 h) => Math.Abs(h.X * Axis(new Vector3(1, 0, 0)).Dot(inst.N)) + Math.Abs(h.Y * Axis(new Vector3(0, 1, 0)).Dot(inst.N))
                                         + Math.Abs(h.Z * Axis(new Vector3(0, 0, 1)).Dot(inst.N));
            double Ellipsoid(Vector3 r) => Math.Sqrt(Math.Pow(r.X * Axis(new Vector3(1, 0, 0)).Dot(inst.N), 2) + Math.Pow(r.Y * Axis(new Vector3(0, 1, 0)).Dot(inst.N), 2)
                                                     + Math.Pow(r.Z * Axis(new Vector3(0, 0, 1)).Dot(inst.N), 2));
            double e = kind switch
            {
                "loft" when swept => part["ctrl"]!.AsArray().Max(Along)
                                     + part["prof"]!.AsArray().Max(q => Math.Max(q![1]!.GetValue<double>(), q[2]!.GetValue<double>())),
                "loft" => RigidLoftReach(part, inst),
                "slab" => Along(part["center"]) + Support(DetailFixture.V(part["half"])),
                "blob" => Along(part["center"]) + Ellipsoid(DetailFixture.V(part["radii"])),
                "facet" => Along(part["center"]) + part["tip"]![0]!.GetValue<double>(),
                _ => throw new InvalidOperationException($"{inst.Module}/{inst.Variant}: a {kind} part, which OutwardExtent cannot size"),
            };
            best = Math.Max(best, e);
        }
        return best;
    }

    /// <summary>
    /// A rigid loft's reach along the anchor normal: at every control station, its height along the normal plus the
    /// profile's half there (the rows' [u, y, z], u the arc fraction, read between rows by straight lines; the larger of
    /// y and z, an upper bound on an elliptical disc) times the disc's tilt toward the normal, sqrt(1 - (t.N)^2), t the
    /// line's tangent at the station (central difference; one-sided at the ends). A station on a line that runs along N
    /// adds nothing, so a crest point measures as before.
    /// </summary>
    private static double RigidLoftReach(JsonObject part, DetailBuilder.ModuleInstance inst)
    {
        var ctrl = part["ctrl"]!.AsArray().Select(DetailFixture.V).ToList();
        var prof = part["prof"]!.AsArray().Select(q => (U: q![0]!.GetValue<double>(), H: Math.Max(q[1]!.GetValue<double>(), q[2]!.GetValue<double>()))).ToList();
        var arc = new double[ctrl.Count];
        for (var j = 1; j < ctrl.Count; j++) arc[j] = arc[j - 1] + (ctrl[j] - ctrl[j - 1]).Length();
        double HalfAt(double u)
        {
            if (u <= prof[0].U) return prof[0].H;
            for (var q = 1; q < prof.Count; q++)
                if (u <= prof[q].U)
                    return prof[q - 1].H + (prof[q].H - prof[q - 1].H) * (u - prof[q - 1].U) / Math.Max(1e-12, prof[q].U - prof[q - 1].U);
            return prof[^1].H;
        }
        var best = double.MinValue;
        for (var j = 0; j < ctrl.Count; j++)
        {
            var d = ctrl[Math.Min(j + 1, ctrl.Count - 1)] - ctrl[Math.Max(j - 1, 0)];
            var tn = d.LengthSquared() > 1e-16f ? d.Normalized().Dot(inst.N) : 1f;
            var u = arc[^1] > 0 ? arc[j] / arc[^1] : 0;
            best = Math.Max(best, (ctrl[j] - inst.P).Dot(inst.N) + HalfAt(u) * Math.Sqrt(Math.Max(0, 1 - tn * tn)));
        }
        return best;
    }

    /// <summary>
    /// T48 (a)'s module-extent clause, the one place it is decided: tier t's outward extent over T1's is at most
    /// length[t] (Q7's gentle law, the one tier row that may lengthen a form) and never under 1 (tier is quality, not
    /// bulk, and not a cut). <paramref name="reach"/> is indexed by tier (1-4; [0] unused), in whatever unit the caller
    /// measured (<paramref name="unit"/> names it in the message).
    /// </summary>
    private static void AssertExtentLaw(double[] reach, double[] length, string label, string unit)
    {
        for (var tier = 2; tier <= 4; tier++)
        {
            var ratio = reach[tier] / reach[1];
            Assert.True(ratio <= length[tier] + 1e-3 && ratio >= 1 - 1e-3,
                        $"{label}: reaches {reach[tier]:0.#####} {unit} out at T{tier} against {reach[1]:0.#####} at T1 (x{ratio:0.###}); the law allows at most length[T{tier}] {length[tier]:0.###}, and never less (tier is quality, not bulk, not a cut)");
        }
    }

    /// <summary>
    /// FW5 (review of FW5w, minor 3): THE EXTENT LAW'S RATIO CLAUSE IS RED ON ITS OWN. In the module test the point form
    /// meets <see cref="AssertSharperNotBigger"/> first, so FW3a's law restored there never reaches the ratio clause;
    /// these are its own fixtures, in the shipped rows' numbers: a form whose reach follows Q7's length row is green, one
    /// that grows by the crest's tip ratio (FW3a's law on any form, 2x at T4) is red at the top, and one that shrinks by it
    /// (a tier read as a cut) is red at the bottom.
    /// </summary>
    [Fact]
    [Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void TheExtentLawIsRedOnAFormThatGrowsOrShrinksWithTier()
    {
        var length = Enumerable.Range(0, 5).Select(t => t == 0 ? 1.0 : TierQuality.Number(DetailBuilder.LengthRow, t, Lib)).ToArray();
        var tip = Enumerable.Range(0, 5).Select(t => t == 0 ? 1.0 : TierQuality.Number("tipRatio.crest", t, Lib) / TierQuality.Number("tipRatio.crest", GearGrammar.MinTier, Lib)).ToArray();
        Assert.True(tip[4] > length[4] + 0.1, $"the fixture needs a tip ratio well above the length row (T4: {tip[4]} against {length[4]})");
        AssertExtentLaw(length.Select(l => 0.7 * l).ToArray(), length, "fixture.lengthRow", "sizes");
        var grows = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertExtentLaw(tip.Select(r => 0.7 * r).ToArray(), length, "fixture.grows", "sizes"));
        Assert.Contains("the law allows at most length[T2]", grows.Message);
        _out.WriteLine($"red as it must be: {grows.Message.Split('\n')[^1]}");
        var shrinks = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => AssertExtentLaw(tip.Select(r => 0.7 / r).ToArray(), length, "fixture.shrinks", "sizes"));
        Assert.Contains("fixture.shrinks", shrinks.Message);
        _out.WriteLine($"red as it must be: {shrinks.Message.Split('\n')[^1]}");
    }

    /// <summary>
    /// FW5 (review-2 note N20; T48 (a)'s module-extent clause, first green here): ACROSS T1-T4 EVERY SIL MODULE
    /// PLACEMENT'S OUTWARD EXTENT CHANGES BY AT MOST length[t]. Every module whose depth ladder is sil at some level is
    /// measured (request FW5-2, row P0-9: the crest on the real tree today, and track `a`'s a.fringe beside it; the test
    /// once asserted the list was the crest alone and measured nothing else). Each one's every variant is placed on
    /// each fixture placement its bind and its size blocks admit - a point anchor of the plate, and the two closed rims
    /// FW3a's sheet uses (a worn cuff and a held shield's rim; a module with no params.held never binds a held host) -
    /// and a SIL module none admits, or a variant that draws nothing, is a red with its name, never a skip. Each tier's
    /// farthest reach along the anchor normal (<see cref="OutwardExtent"/>, per unit of each copy's placed size, so the
    /// precision axis's T1 size jitter is not read as extent) is within length[t] of T1's - never shorter either: tier is
    /// quality, not bulk, and not a cut. The point form narrows its base by the tip ratio instead
    /// (<see cref="AssertSharperNotBigger"/>); FW3a's law restored (the height x the ratio, twice as tall at T4) is red
    /// there. THE RIVET'S POINT HEAD follows the same rule (hOverR naming the row): its height is R0 x row[T1] at every
    /// tier, R0 the placed size (a worn rivet's is rOverPitch x the pitch, so the density law already makes a T4 row's
    /// heads smaller as it sets them closer - that is the density law's, measured by the rivet tests, not the tip
    /// ratio's), its radius R = H / row[t], so H / R is the row at every tier and H / R0 never moves; the dome (a
    /// numeric hOverR) is the shape it was, H = 0.55 R, at every tier. The rim pitch is the density law's as before (the repeat test), so a higher tier is
    /// copies closer and sharper on the same rim at the same height - D190's "closer and sharper, not bigger".
    /// </summary>
    [Fact]
    [Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void ASilModulesOutwardExtentIsConstantAcrossTiers()
    {
        var sil = Lib.Modules.Where(m => new[] { m.Value.Depth.V, m.Value.Depth.LodH, m.Value.Depth.Lod0, m.Value.Depth.Lod1, m.Value.Depth.Lod2 }
                                                .Any(l => l.Contains("sil"))).Select(m => m.Key).ToList();
        // Request FW5-2 (row P0-9, FX0): EVERY SIL module is measured, not the crest alone (track `a`'s a.fringe is SIL at
        // every LOD, and the old trip-wire, the list asserted equal to ["crest"], turned red there without measuring
        // it). The crest must still be among them: it is the law's first subject and the point form's sharper-not-bigger
        // clause below is its own.
        Assert.Contains("crest", sil);
        var length = Enumerable.Range(0, 5).Select(t => t == 0 ? 1.0 : TierQuality.Number(DetailBuilder.LengthRow, t, Lib)).ToArray();
        Assert.True(length[4] > length[1] && length[4] <= 1.1, $"length[T4] {length[4]} is not Q7's gentle law");
        // The fixture's placements, one per anchor kind a SIL module may bind today: a point (the plate's apex) and two
        // closed edges (a worn cuff and a held shield's rim, FW3a's sheet). A module is placed on every one whose anchor
        // kind its bind admits AND whose size block it carries: a row with no params.held block "never binds a held
        // host" (ModuleRow.Held, D173; the builder marks such a call with a notice), so an armor-only module such as
        // a.fringe (params.worn alone) is measured on the worn cuff and not on the shield.
        var placements = new (string Id, string At, double? Height)[]
        {
            ("fix.plate.slab", "point.apex", 0.05), ("fix.band.R", "edge.cuff.0", 0.02), ("fix.shield", "edge.rim", null),
        };
        var kindOf = placements.ToDictionary(pl => (pl.Id, pl.At),
                                             pl => DetailFixture.Host(pl.Id, 1).Anchors.Anchors.Single(a => DetailBuilder.FullName(a) == pl.At).Kind);
        var heldOf = placements.ToDictionary(pl => (pl.Id, pl.At), pl => DetailFixture.Host(pl.Id, 1).Block == GearGrammar.SizeBlock.Held);
        var rows = 0;
        var perModule = new Dictionary<string, int>();
        foreach (var module in sil)
        {
            var mrow = Lib.Modules[module];
            var admitted = placements.Where(pl => mrow.Bind.Contains(kindOf[(pl.Id, pl.At)])
                                                  && (heldOf[(pl.Id, pl.At)] ? mrow.Held is not null : mrow.Worn is not null)).ToList();
            // One guard: a SIL module the fixture cannot place is a red WITH ITS NAME, never a silent skip (a module
            // bound only to a face, a seam or a path needs a fixture placement of that kind added here first).
            Assert.True(admitted.Count > 0,
                        $"SIL module '{module}' binds {string.Join(", ", mrow.Bind.Select(GearGrammar.Word))} ({(mrow.Worn is null ? "" : "worn")}{(mrow.Worn is not null && mrow.Held is not null ? " and " : "")}{(mrow.Held is null ? "" : "held")}): no fixture placement admits it, so its extent is unmeasured (request FW5-2)");
            perModule[module] = 0;
            foreach (var (id, at, height) in admitted)
            foreach (var variant in mrow.VariantWords)
            {
                var reach = new double[5];
                var raw = new double[5];
                var anchorIsPoint = false;
                var (spreadSized, spreadRaw) = (0.0, 0.0);
                for (var tier = 1; tier <= 4; tier++)
                {
                    var host = DetailFixture.Host(id, tier);
                    var p = height is { } h ? new JsonObject { ["height"] = h } : new JsonObject();
                    var o = DetailBuilder.Build(host, [DetailFixture.Call(id, module, variant, at, p)], Lib, null);
                    var where = $"{id} T{tier} {module}/{variant}@{at}";
                    Assert.True(o.Notices.Count == 0, $"{where}: {string.Join("; ", o.Notices)}");
                    var drawn = o.Instances.Where(i => i.Parts.Count > 0).ToList();
                    // A variant that draws nothing here is a red with its name too: a SIL form with no parts has no
                    // extent to hold to the law, and passing it would be the silent skip the guard above forbids.
                    Assert.True(drawn.Count > 0, $"{where}: draws no part, so its extent is unmeasured");
                    var anchor = host.Anchors.Anchors.Single(a => DetailBuilder.FullName(a) == at);
                    var swept = anchor.Kind != GearGrammar.AnchorKind.Point && o.Runs.Count > 0 && o.Runs[0].Rule == "span";
                    // In units of each copy's own placed size: the precision axis jitters a regular copy's size by up to
                    // 12% at T1 and none at T4 (tiers.jitter), so a raw maximum over the copies of a rim would read that
                    // hand-made spread as a change of extent. Per unit of size, only the shape's own law is measured -
                    // for a form drawn at its placed size; one drawn at its row's own size is measured raw (below).
                    var copies = drawn.Select(i => (Raw: OutwardExtent(i, swept), Sized: OutwardExtent(i, swept) / i.Size)).ToList();
                    reach[tier] = copies.Max(x => x.Sized);
                    raw[tier] = copies.Max(x => x.Raw);
                    // T1's copies carry the most jitter: how far they spread among themselves in each unit says which
                    // unit the form is drawn in (below).
                    if (tier == GearGrammar.MinTier)
                        (spreadSized, spreadRaw) = (1 - copies.Min(x => x.Sized) / reach[tier], 1 - copies.Min(x => x.Raw) / raw[tier]);
                    anchorIsPoint = anchor.Kind == GearGrammar.AnchorKind.Point;
                    Assert.True(reach[tier] > 0, $"{where}: reaches {reach[tier]} out");
                    if (module == "crest" && variant == "point") foreach (var inst in drawn) AssertSharperNotBigger(inst, tier, where);
                }
                // THE UNIT A FORM IS DRAWN IN (request FW5-2, row P0-9). A crest copy is a template scaled by its own placed
                // size, so per unit of size its T1 copies agree and a raw maximum would read their jitter as extent. A
                // fringe strand is sized by its row's params.length (EmitFringe) and ignores the jittered placed size, so
                // there the RAW reach is what its T1 copies agree in, and dividing by the jittered size reads the same
                // jitter the other way (measured in p09a with a constant strand: raw 0.059274 at every tier, per-size
                // 1.66 at T1 falling to 1.48 at T4). The law is held in the unit in which T1's copies spread the least -
                // the unit the jitter does not enter; a single copy (a point) ties and keeps the per-size unit, with the
                // raw clause below as before.
                var bySize = spreadSized <= spreadRaw;
                if (bySize) AssertExtentLaw(reach, length, $"{id} {module}/{variant}@{at}", "sizes");
                else AssertExtentLaw(raw, length, $"{id} {module}/{variant}@{at}", "host units (its copies are drawn at their row's size, not their placed size)");
                // AT A POINT NOTHING JITTERS (EmitRun jitters a regular run's pitch, even or count slots; a point is
                // one slot that never moves or resizes), so there the RAW extent, in host units, is held to the same
                // law: a form that grew with tier THROUGH ITS PLACED SIZE (a tier law in SizeOf) divides out of the
                // per-size reach above and would pass it, and is red here. Round a rim, where T1's copies jitter, the
                // same SizeOf sets the size and APointFormRepeatsRoundAClosedRim's same-size clause (a T4 copy is the
                // call's own size) holds it.
                if (anchorIsPoint) AssertExtentLaw(raw, length, $"{id} {module}/{variant}@{at} (raw)", "host units");
                _out.WriteLine(bySize
                    ? $"{id} {module}/{variant}@{at}: reach (in sizes) {string.Join("/", reach.Skip(1).Select(r => r.ToString("0.#####")))} at T1-T4 (length {string.Join("/", length.Skip(1).Select(l => l.ToString("0.###")))})"
                    : $"{id} {module}/{variant}@{at}: reach (in host units; T1 copies spread {spreadRaw:0.###} raw, {spreadSized:0.###} per size) {string.Join("/", raw.Skip(1).Select(r => r.ToString("0.######")))} at T1-T4 (length {string.Join("/", length.Skip(1).Select(l => l.ToString("0.###")))})");
                rows++;
                perModule[module]++;
            }
        }
        // The crest's own floor as before (its 14 variants at three placements today), and every SIL module measured
        // at least once per admitted placement.
        Assert.True(perModule["crest"] >= 3 * 10, $"{perModule["crest"]} crest rows measured");
        _out.WriteLine($"{rows} rows over {sil.Count} SIL module(s): {string.Join(", ", perModule.Select(kv => $"{kv.Key} {kv.Value}"))}");

        // The rivet's point head: the same row as a shape ratio at a constant height; the dome a shape as before.
        var row = TierQuality.Number("tipRatio.crest", GearGrammar.MinTier, Lib);
        var hAtT1 = new Dictionary<string, double>();
        foreach (var head in new[] { "point", "dome" })
            for (var tier = 1; tier <= 4; tier++)
            {
                var o = DetailBuilder.Build(DetailFixture.Host("fix.plate.slab", tier), [DetailFixture.Call("fix.plate.slab", "rivet", head, "point.apex")], Lib, null);
                var where = $"fix.plate.slab T{tier} rivet/{head}@point.apex";
                Assert.True(o.Notices.Count == 0, $"{where}: {string.Join("; ", o.Notices)}");
                var inst = Assert.Single(o.Instances.Where(i => i.Parts.Count > 0));
                var pt = Assert.Single(inst.Parts);
                Assert.Equal("loft", pt["kind"]?.GetValue<string>());
                var ctrl = pt["ctrl"]!.AsArray().Select(DetailFixture.V).ToList();
                var H = (ctrl[^1] - inst.P).Dot(inst.N);
                var R = pt["prof"]!.AsArray()[0]!.AsArray()[1]!.GetValue<double>();   // the profile's first row is the full radius (r 1.0)
                if (head == "point")
                {
                    // H = R0 x row[T1] (R0 the placed size), the same at every tier; R = H / row[t].
                    Assert.True(Math.Abs(H - row * inst.Size) < 1e-5, $"{where}: the head is {H:0.#####} tall, not row[T1] {row} x its size {inst.Size:0.#####}");
                    var wantR = H / TierQuality.Number("tipRatio.crest", tier, Lib);
                    Assert.True(Math.Abs(R - wantR) <= 0.02 * wantR, $"{where}: the head's radius is {R:0.#####}, not H / row[T{tier}] = {wantR:0.#####} within 2%");
                    Assert.False(tier > GearGrammar.MinTier && Math.Abs(H - TierQuality.Number("tipRatio.crest", tier, Lib) * inst.Size) < 1e-5,
                                 $"{where}: FW3a's law is back - the head stands row[T{tier}] x its size tall");
                }
                else Assert.True(Math.Abs(H - 0.55 * R) < 1e-5, $"{where}: a dome is {H:0.#####} tall on a radius {R:0.#####}, not 0.55 R (a numeric hOverR is a shape, unchanged)");
                // Per unit of the placed size: the tip ratio never lengthens a head (the size itself is the density law's).
                if (tier == 1) hAtT1[head] = H / inst.Size;
                else Assert.True(Math.Abs(H / inst.Size - hAtT1[head]) < 1e-4, $"{where}: the head is {H / inst.Size:0.#####} of its placed size tall at T{tier} against {hAtT1[head]:0.#####} at T1");
                _out.WriteLine($"{where}: H {H:0.#####} R {R:0.#####} H/R {H / R:0.###}");
            }
    }

    /// <summary>
    /// Mirrored copies stay mirrored (spec 3.7.3 items 4 and 8; the F2b review's mirror finding). A .R plate and a .R
    /// band (open edges, closed cuffs, a stud grid over each face) are built at T1, where the precision law moves every
    /// rivet up to 0.12 of its spacing, and their .L twins are built ON THEIR OWN from the reflected grid (z to -z, the
    /// body's mirror; FieldOf derives the reflected edges, which run the other way, face on their left). Every .L instance
    /// is the reflection of a .R instance of the same anchor, at the same size: the .L edge slots read their twins'
    /// seeds through MirrorSlot, the closed cuffs start at the mirror of their twins' start, and the face grids are
    /// indexed in canonical (s, theta) order on both sides.
    /// </summary>
    [Fact]
    [Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void MirroredTwinsDrawMirroredDetails()
    {
        foreach (var id in new[] { "fix.plate.slab", "fix.band.R" })
        {
            var (right, left) = MirroredPair(id, 1);
            List<DetailCall> Calls(DetailBuilder.PlacedForm h)
            {
                var calls = new List<DetailCall>();
                foreach (var a in h.Anchors.Anchors)
                {
                    if (a.Kind == GearGrammar.AnchorKind.Edge && GearGrammar.EdgeTakesModules(DetailBuilder.EdgeClassOf(a)))
                        calls.Add(DetailFixture.Call(h.Id, "rivet", "dome", DetailBuilder.FullName(a)));
                    if (a.Kind == GearGrammar.AnchorKind.Face)
                        calls.Add(DetailFixture.Call(h.Id, "rivet", "stud", DetailBuilder.FullName(a)));
                }
                return calls;
            }
            var r = DetailBuilder.Build(right, Calls(right), Lib, null);
            var l = DetailBuilder.Build(left, Calls(left), Lib, null);
            Assert.Empty(r.Notices);
            Assert.Empty(l.Notices);
            Assert.Equal(r.Runs.Select(x => (x.Anchor, x.Count)), l.Runs.Select(x => (x.Anchor, x.Count)));
            Assert.Contains(r.Instances, i => i.Anchor.StartsWith("edge.", StringComparison.Ordinal));
            var unmatched = r.Instances.ToList();
            foreach (var li in l.Instances)
            {
                var m = Mirror(li.P);
                var twin = unmatched.FirstOrDefault(ri => ri.Anchor == li.Anchor && (ri.P - m).Length() < 1e-4f && Math.Abs(ri.Size - li.Size) < 1e-6f);
                Assert.True(twin is not null, $"{left.Id} {li.Module}@{li.Anchor}#{li.Index} at {m} (mirrored), size {li.Size:0.######}, has no .R twin there");
                unmatched.Remove(twin!);
            }
            Assert.Empty(unmatched);
        }
    }

    private static Vector3 Mirror(Vector3 v) => new(v.X, v.Y, -v.Z);

    /// <summary>A fixture host as its .R copy and its .L twin built from the reflected grid (the body's mirror, z to -z;
    /// canonical s and theta kept, theta being mirrored for .L on a limb, spec 3.8.1), with the reflected seat and the
    /// .L part's joint and chart.</summary>
    private static (DetailBuilder.PlacedForm Right, DetailBuilder.PlacedForm Left) MirroredPair(string id, int tier)
    {
        var row = DetailFixture.Row(id);
        var (grid, seat) = DetailFixture.Shape(row);
        var host = DetailFixture.Host(id, tier);
        var stem = id.EndsWith(".R", StringComparison.Ordinal) ? id[..^2] : id;
        static string Side(string s) => s.Replace(".R", ".L", StringComparison.Ordinal);
        var leftGrid = grid with { Part = Side(grid.Part), P = grid.P.Select(Mirror).ToList(), N = grid.N.Select(Mirror).ToList() };
        var left = host with
        {
            Id = stem + ".L",
            Anchors = DetailBuilder.FieldOf(stem + ".L", leftGrid, DetailFixture.Spec(row)),
            Seat = new MirrorSeat(seat),
            Rides = host.Rides.Select(x => x with { Part = Side(x.Part), Joint = Side(x.Joint) }).ToList(),
            Charts = host.Charts.Select(c => c with { Part = Side(c.Part) }).ToList(),
        };
        return (host with { Id = stem + ".R" }, left);
    }

    /// <summary>A seat reflected through the body's mirror (z to -z).</summary>
    private sealed class MirrorSeat(DetailBuilder.ISeatSurface inner) : DetailBuilder.ISeatSurface
    {
        public float Distance(Vector3 p) => inner.Distance(Mirror(p));
        public Vector3 Normal(Vector3 p) => Mirror(inner.Normal(Mirror(p)));
    }

    /// <summary>
    /// JF: every INK record the builder writes carries its chart's turn (InkRegion.Wrap = the host chart's TurnTiles), a
    /// band along a line and a field round a point alike, so a record the unwrapped frame puts across theta 0 is drawn on
    /// both sides of the chart's seam (SurfaceChartTests.ARecordAcrossTheThetaSeamReachesBothSides). Mutation (records):
    /// InkAlong and InkAround writing no wrap.
    /// </summary>
    [Fact]
    public void InkRecordsCarryTheirChartsTurn()
    {
        var band = DetailFixture.Host("fix.band.R", 4);
        var plate = DetailFixture.Host("fix.plate.slab", 4);
        var a = DetailBuilder.Build(band, [DetailFixture.Call(band.Id, "engrave", "band", "seam.back")], Lib, null);
        var b = DetailBuilder.Build(plate, [DetailFixture.Call(plate.Id, "inlay", "niello", "point.apex", new JsonObject { ["R"] = 0.012 })], Lib, null);
        Assert.NotEmpty(a.Ink);
        Assert.NotEmpty(b.Ink);
        Assert.All(a.Ink, r => Assert.Equal((float)band.Charts[0].TurnTiles, r.Wrap));
        Assert.All(b.Ink, r => Assert.Equal((float)plate.Charts[0].TurnTiles, r.Wrap));
    }

    /// <summary>
    /// Degrade, never delete (spec 3.7.7, D119, D129; T82's rule): over a budget share the modules step down their own
    /// ladders in the spec's order, each step printed as <c>[details] degraded &lt;module&gt;@&lt;anchor&gt; &lt;from&gt;-&gt;&lt;to&gt;</c>,
    /// and every module kind and variant that was placed is still placed after (only its depth or density moved). On the
    /// plate slab at T4 with edge.metal on the lower edge and both leads and a stud grid over its face (by hand, at the
    /// rows' LOD0 numbers as JF re-typed them from F2b's measurement, request F2b-2: the rolls 11 per station, 11 + 9 + 9
    /// stations at 0.02 plan along 0.20, 0.16 and 0.16 = 319; edge rivets 9 + 7 + 7 at 65 = 1,495; studs 4 x 9 + 3 x 8 =
    /// 60 at 65 = 3,900; 5,714), a share of 3,700 LOD0 vertices takes step 1 (the back-facing lead.1's roll and rivets
    /// become INK: 5,714 - 99 - 455 = 5,160) and step 3 (every pitched rivet row takes T3's pitch: 7 + 6 edge rivets and
    /// 3 x 7 + 3 x 6 = 39 studs, the lead.1 row coarsening too, as INK: 220 + 845 + 2,535 = 3,600) and stops there,
    /// fitting; step 5 is never reached. (The rows' first numbers, 8 and 16, gave 1,560 and 992 at a share of 1,000: the
    /// same two steps, the arithmetic scaled.) A share nothing can meet runs the
    /// whole ladder and says so (T52), with nothing dropped. A held host halves an even echo to its divisors
    /// (8 -> 4 -> 2) before any relief steps down.
    /// </summary>
    [Fact]
    [Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void DegradeStepsDownNeverDeletes()
    {
        // W9: the degrade ladder steps RELIEF to INK, so it is tested on the relief forms its numbers were worked on
        // (DetailFixture.ReliefLib, request W9-2 item 2).
        var Lib = DetailFixture.ReliefLib.Value;
        var id = "fix.plate.slab";
        var host = DetailFixture.Host(id, 4);
        var calls = new List<DetailCall>();
        foreach (var edge in new[] { "edge.lower", "edge.lead.0", "edge.lead.1" })
            calls.AddRange(DetailFixture.Kit(Lib, "edge.metal", 4, id, edge));
        calls.Add(DetailFixture.Call(id, "rivet", "stud", "face.outer"));
        var free = DetailBuilder.Build(host, calls, Lib, null);
        Assert.Empty(free.Notices);
        Assert.Empty(free.Degraded);
        _out.WriteLine($"free: LOD0 {free.Vertices.Lod0}, LOD1 {free.Vertices.Lod1}, LOD-H {free.Vertices.LodH}");

        Assert.Equal(5714, free.Vertices.Lod0);
        var tight = DetailBuilder.Build(host, calls, Lib, new DetailBuilder.BudgetShare(3700, free.Vertices.Lod1, free.Vertices.Lod2));
        foreach (var line in tight.Degraded) _out.WriteLine(line);
        Assert.Equal(
        [
            "[details] degraded roll@edge.lead.1 relief->ink",
            "[details] degraded rivet@edge.lead.1 relief->ink",
            "[details] degraded rivet@edge.lower pitch T4->T3",
            "[details] degraded rivet@edge.lead.0 pitch T4->T3",
            "[details] degraded rivet@edge.lead.1 pitch T4->T3",
            "[details] degraded rivet@face.outer pitch T4->T3",
        ], tight.Degraded);
        Assert.Equal(3600, tight.Vertices.Lod0);
        Assert.Empty(tight.Notices);
        // Never delete: every (module, variant, anchor) run is still there, with instances.
        var before = free.Runs.Select(r => $"{r.Module}/{r.Variant}@{r.Anchor}").Distinct().OrderBy(s => s, StringComparer.Ordinal).ToList();
        var after = tight.Runs.Where(r => r.Count > 0).Select(r => $"{r.Module}/{r.Variant}@{r.Anchor}").Distinct().OrderBy(s => s, StringComparer.Ordinal).ToList();
        Assert.Equal(before, after);
        // A share nothing can meet: the whole ladder runs, the host stays over, a notice says so, nothing is dropped.
        var hopeless = DetailBuilder.Build(host, calls, Lib, new DetailBuilder.BudgetShare(1, 1, 1));
        Assert.Contains(hopeless.Notices, n => n.Contains("T52", StringComparison.Ordinal));
        Assert.Equal(before, hopeless.Runs.Where(r => r.Count > 0).Select(r => $"{r.Module}/{r.Variant}@{r.Anchor}").Distinct().OrderBy(s => s, StringComparer.Ordinal).ToList());

        // Held: symmetric or not at all. An 8-rivet rim echo halves to 4, then 2, never to an odd count.
        var shield = DetailFixture.Host("fix.shield", 4);
        var rim = new List<DetailCall> { DetailFixture.Call("fix.shield", "rivet", "boss", "edge.rim", new JsonObject { ["n"] = 8, ["R"] = 0.012 }) };
        var whole = DetailBuilder.Build(shield, rim, Lib, null);
        Assert.Equal(8, whole.Instances.Count);
        // FW1 (JF's flag 8): a held host counts by the row's HELD numbers (budget.held: V, LOD0, LOD1, LOD2 per unit). A
        // held rivet meshes at V only (65 a head; at LOD0 it is under the cell, 0), where the worn row would have said 65
        // at LOD0 too: so the share that halves an echo is V's, and the LOD0 count is the held row's.
        var heldRow = Lib.Modules["rivet"].Budget.Held!;
        Assert.Equal(8 * heldRow.V, whole.Vertices.V);
        Assert.Equal(8 * heldRow.Lod0, whole.Vertices.Lod0);
        Assert.Equal(0, heldRow.Lod0);
        var halved = DetailBuilder.Build(shield, rim, Lib, new DetailBuilder.BudgetShare(9999, 9999, 9999) { V = whole.Vertices.V!.Value / 2 });
        Assert.Equal(4, halved.Instances.Count);
        Assert.Equal(["[details] degraded rivet@edge.rim n 8->4"], halved.Degraded);
        var quarter = DetailBuilder.Build(shield, rim, Lib, new DetailBuilder.BudgetShare(9999, 9999, 9999) { V = whole.Vertices.V!.Value / 4 });
        Assert.Equal(2, quarter.Instances.Count);
        Assert.Equal(["[details] degraded rivet@edge.rim n 8->4", "[details] degraded rivet@edge.rim n 4->2"], quarter.Degraded);
    }

    /// <summary>
    /// Spec 3.7.3 item 9 and the F2b row: a selector that names nothing ANY publisher could publish (no such anchor kind,
    /// no such edge class, a malformed selector) is an error - one notice and the marked module (magenta, D21) where the
    /// call would have sat, never a silent nothing; a valid selector that finds nothing on THIS host is an absence (the
    /// plate idiom's gadlings on a chest with no gauntlet): no instance, no notice. An unknown module and a variant word
    /// with no row are misses too.
    /// </summary>
    [Fact]
    [Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void ASelectorWithNoAnchorIsAnError()
    {
        var id = "fix.plate.slab";
        var host = DetailFixture.Host(id, 3);
        foreach (var bad in new[] { "edge.nonsense", "wing.lower", "edge", "point.end.[0..1,0..1" })
        {
            var o = DetailBuilder.Build(host, [DetailFixture.Call(id, "rivet", "dome", bad)], Lib, null);
            Assert.Single(o.Notices);
            var miss = Assert.Single(o.Instances);
            Assert.Equal(PieceBuilder.MissSwatch, miss.Role);
            Assert.All(miss.Parts, p => Assert.Equal(PieceBuilder.MissSwatch, p["swatch"]!.GetValue<string>()));
        }
        var absent = DetailBuilder.Build(host, [DetailFixture.Call(id, "rivet", "dome", "point.knuckle.*")], Lib, null);
        Assert.Empty(absent.Notices);
        Assert.Empty(absent.Instances);
        foreach (var (module, variant) in new[] { ("bogus", "dome"), ("rivet", "nosuchhead") })
        {
            var o = DetailBuilder.Build(host, [DetailFixture.Call(id, module, variant, "edge.lower")], Lib, null);
            Assert.Single(o.Notices);
            Assert.Equal(PieceBuilder.MissSwatch, Assert.Single(o.Instances).Role);
        }
        // The exposure rule: a covered or inner edge takes nothing (an absence), even when a call names it.
        var row = DetailFixture.Row(id);
        var (grid, seat) = DetailFixture.Shape(row);
        var spec = DetailFixture.Spec(row);
        spec = spec with { Edges = spec.Edges.Select(e => (e.Side, e.Flags with { Covered = e.Side == DetailBuilder.GridSide.S0 })).ToList() };
        var covered = host with { Anchors = DetailBuilder.FieldOf(id, grid, spec), Seat = seat };
        var none = DetailBuilder.Build(covered, [DetailFixture.Call(id, "roll", "round", "edge.covered")], Lib, null);
        Assert.Empty(none.Notices);
        Assert.Empty(none.Instances);
    }

    /// <summary>
    /// Children (spec 3.7.3 item 6): a stitch row is a child of the roll beside it, bound to the anchor the roll
    /// PUBLISHES (its inner side), one child run per parent instance, its Parent index pointing backwards, its depth one
    /// deeper, and drawn only where its parent draws (their level masks intersect). Rolls nested in rolls (each publishes
    /// its inner side) go two deep and no further: the third level is refused with a notice.
    /// </summary>
    [Fact]
    [Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void ChildrenBindToTheirParentsAnchors()
    {
        var id = "fix.plate.slab";
        var host = DetailFixture.Host(id, 3);
        var stitch = DetailFixture.Call(id, "stitch", "row", "");
        var roll = DetailFixture.Call(id, "roll", "round", "edge.lower") with { Children = [stitch] };
        var o = DetailBuilder.Build(host, [roll], Lib, null);
        Assert.Empty(o.Notices);
        Assert.Equal(2, o.Instances.Count);
        var (parent, child) = (o.Instances[0], o.Instances[1]);
        Assert.Equal("roll", parent.Module);
        Assert.Equal("stitch", child.Module);
        Assert.Equal(0, child.Parent);
        Assert.Equal(1, child.ChildDepth);
        Assert.Equal("edge.lower.inner", child.Anchor);
        Assert.All(child.Lods, c => Assert.Contains(c, parent.Lods));
        Assert.NotEmpty(child.Ink);

        // Depth: roll > roll > roll > roll is one level too deep (GearGrammar.MaxChildDepth 2).
        var inner = DetailFixture.Call(id, "roll", "flat", "");
        var nest = roll with { Children = [inner with { Children = [inner with { Children = [inner] }] }] };
        var deep = DetailBuilder.Build(host, [nest], Lib, null);
        Assert.Equal(new[] { 0, 1, 2 }, deep.Instances.Select(i => i.ChildDepth).ToArray());
        Assert.Contains(deep.Notices, n => n.Contains("deeper than 2", StringComparison.Ordinal));
    }

    /// <summary>
    /// T92, VariantIsData (D172): a toy edge profile, rivet head and crest that exist only as rows of
    /// fixtures/gear-details-toyvariants.json are merged into a copy of the shipped gear-details.json (with a toy kit
    /// naming two of them) and loaded through GearDetailsConfig.Load: the kit builds and binds on the plate slab and on
    /// the blade, the crest at the plate's apex, all at LOD-H (V held) and LOD0, with no notice and no C# change.
    /// Deleting the toy rivet's row from the merged file makes the LOAD fail by name - a word with no row is a load
    /// error, never a fallback shape.
    /// </summary>
    [Fact]
    [Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void TheToyVariantsBuildFromRowsAlone()
    {
        var toy = JsonNode.Parse(File.ReadAllText(Path.Combine(DetailFixture.FixtureDir, "gear-details-toyvariants.json")))!.AsObject();
        var root = Path.Combine(Path.GetTempPath(), $"g1-toyvariants-{System.Environment.ProcessId}-{Guid.NewGuid():N}");
        try
        {
            var cfg = LoadMerged(root, toy, dropWord: null, out var warning, out var notices);
            Assert.True(cfg is not null, $"the toy library did not load: {warning}; {string.Join("; ", notices)}");
            // W9: the toy rivet head is a rivet ROW, which paints at LOD0 since W9 (at LOD-H the stop-gap's capped
            // relief, QUESTIONS 10 (b)); its relief form is what this
            // case builds from rows alone (DetailFixture.WithRelief over the merged library, request W9-2 item 2).
            cfg = DetailFixture.WithRelief(cfg!);
            foreach (var (m, w) in new[] { ("edgeProfile", "toyOgee"), ("rivet", "toyKnurl"), ("crest", "toyFinial") })
                Assert.Contains(w, cfg!.Modules[m].VariantWords);

            foreach (var (id, at, level) in new[] { ("fix.plate.slab", "edge.lower", 'h'), ("fix.blade", "edge.blade.L", 'v') })
            {
                var host = DetailFixture.Host(id, 2);
                var calls = cfg!.TrimKits["toy.kit"].Calls.Select(c => DetailFixture.Resolve(c, 2, id, at)).OfType<DetailCall>().ToList();
                if (host.Block == GearGrammar.SizeBlock.Held) calls = calls.Select(c => c.Module == "rivet" ? c with { Params = new JsonObject { ["n"] = 6 } } : c).ToList();
                var o = DetailBuilder.Build(host, calls, cfg, null);
                Assert.True(o.Notices.Count == 0, $"{id}: " + string.Join("; ", o.Notices));
                foreach (var variant in new[] { "toyOgee", "toyKnurl" })
                {
                    var mine = o.Instances.Where(i => i.Variant == variant).ToList();
                    Assert.NotEmpty(mine);
                    Assert.Contains(mine, i => i.Lods.Contains(level) && i.Parts.Count > 0);
                    Assert.Contains(mine, i => i.Lods.Contains('0') || i.Ink.Count > 0);
                }
            }
            var plate = DetailFixture.Host("fix.plate.slab", 2);
            var crest = DetailBuilder.Build(plate, [DetailFixture.Call(plate.Id, "crest", "toyFinial", "point.apex", new JsonObject { ["height"] = 0.05 })], cfg!, null);
            Assert.Empty(crest.Notices);
            var finial = Assert.Single(crest.Instances);
            Assert.Equal("hv012", finial.Lods);
            Assert.Equal(2, finial.Parts.Count);   // the toy row's two template parts, stem and knob

            // The row deleted: the toy kit now names a word with no row, and the load fails naming it.
            Directory.Delete(root, recursive: true);
            var broken = LoadMerged(root, toy, dropWord: ("rivet", "toyKnurl"), out var why, out var whyNotices);
            var said = (why ?? "") + " " + string.Join(" ", whyNotices);
            Assert.True(broken is null || !broken.Modules["rivet"].VariantWords.Contains("toyKnurl"), "the deleted row is still a row");
            Assert.Contains("toyKnurl", said, StringComparison.Ordinal);
            Assert.True(broken is null || broken.TrimKits.ContainsKey("toy.kit") == false,
                        "a kit naming a word with no row loaded as if whole: " + said);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>A content root holding the shipped gear-details*.json and material-palette.json (the byMaterial lint
    /// reads it), with the toy rows merged into gear-details.json, optionally minus one variant row.</summary>
    private static GearDetailsConfig? LoadMerged(string root, JsonObject toy, (string Module, string Word)? dropWord,
                                                 out string? warning, out IReadOnlyList<string> notices)
    {
        var defs = Path.Combine(root, "Definitions.JSON");
        Directory.CreateDirectory(defs);
        var shipped = Path.Combine(Env.Root, "Definitions.JSON");
        foreach (var f in Directory.GetFiles(shipped, "*.json"))
            File.Copy(f, Path.Combine(defs, Path.GetFileName(f)));
        var path = Path.Combine(defs, "gear-details.json");
        var lib = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        foreach (var (module, byWord) in toy["variants"]!.AsObject())
            foreach (var (word, row) in byWord!.AsObject())
                if (dropWord is not { } d || d.Module != module || d.Word != word)
                    lib["modules"]![module]!["variants"]![word] = row!.DeepClone();
        foreach (var (kit, row) in toy["trimKits"]!.AsObject())
            lib["trimKits"]![kit] = row!.DeepClone();
        File.WriteAllText(path, lib.ToJsonString());
        var (cfg, w, n) = GearDetailsConfig.Load(root);
        warning = w;
        notices = n;
        return cfg;
    }

    /// <summary>
    /// T93's fixture half, OneEdgeLaw (D173): one shared kit at one material and tier gives the same module manifest -
    /// kinds, variants, first tiers, placement rules, insets as the kit writes them, ladders as the rows write them,
    /// roles - on a worn host and on a held host, each read through its own size block: <c>edge.metal</c> on the plate
    /// slab's <c>edge.lower</c> (a pauldron's edge) and on the shield's <c>edge.rim</c>, and <c>fitting.end</c> on the
    /// grip's top ring and on the haft's throat ring, at every tier. A rim that typed its own rivets, or an edge whose
    /// roll variant were typed apart, would differ here.
    /// </summary>
    [Fact]
    [Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void OneKitOneManifestOnWornAndHeld()
    {
        var failures = new List<string>();
        foreach (var (kit, a, aAt, b, bAt) in new[]
                 {
                     ("edge.metal", "fix.plate.slab", "edge.lower", "fix.shield", "edge.rim"),
                     ("fitting.end", "fix.grip", "ring.grip.top", "fix.haft", "ring.throat"),
                 })
            for (var tier = 1; tier <= 4; tier++)
            {
                var ha = DetailFixture.Host(a, tier);
                var hb = DetailFixture.Host(b, tier);
                var oa = DetailBuilder.Build(ha, DetailFixture.Kit(Lib, kit, tier, a, aAt), Lib, null);
                var ob = DetailBuilder.Build(hb, DetailFixture.Kit(Lib, kit, tier, b, bAt), Lib, null);
                var ma = DetailBuilder.Manifest(oa, ha);
                var mb = DetailBuilder.Manifest(ob, hb);
                _out.WriteLine($"{kit} T{tier} {a}: {string.Join(" | ", ma)}");
                _out.WriteLine($"{kit} T{tier} {b}: {string.Join(" | ", mb)}");
                failures.AddRange(oa.Notices.Concat(ob.Notices).Select(n => $"{kit} T{tier}: {n}"));
                if (!ma.SequenceEqual(mb))
                    failures.Add($"{kit} T{tier}: the manifests differ\n  {a}: {string.Join(" | ", ma)}\n  {b}: {string.Join(" | ", mb)}");
                // Each host read its own size block: a held roll is the held block's d where the kit gives none.
                if (kit == "fitting.end" && tier >= 2)
                    Assert.Equal(Num(Lib.Modules["roll"].Held!["d"]), ob.Instances.First(i => i.Module == "roll").Size, 6);
            }
        Assert.True(failures.Count == 0,
                    "one kit, two manifests (T93; D173). If the held rivet line reads 'rule=single', the held rivet block has no " +
                    "pitch law (params.held.pitch1): F2b's request scratchpad/w19/requests/F2b-1.md.\n" + string.Join("\n", failures));
    }

    private static double Num(JsonNode? n) => n is null ? double.NaN : n.GetValue<double>();
}
