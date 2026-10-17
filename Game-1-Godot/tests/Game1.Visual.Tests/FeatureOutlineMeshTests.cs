using System.Globalization;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// THE FAR OUTLINES AS THE MESHER DRAWS THEM (PEOPLE_AND_GEAR_BUILD_SPEC revision 4, 14.1.6, task LC6b; D109, D129, D175).
///
/// FeatureOutlineTests (Core) proves the builder's paths; these cases prove what the engine makes of the baked parts, on
/// every shipped race, every option of every detail layer and every look state, bare, at LOD2:
///   * POINTS SURVIVE: every tip an outline keeps (a point of its path, recorded as a member's tip) owns a vertex of the
///     outline's LOD2 mesh within <see cref="TipTolerance"/> plan units. A ring that fell beside the tip (a path longer than
///     LOD2's 7-ring floor, or legs the builder failed to balance) blunts the point and is red here;
///   * SEATED: every valley point of the path (the members' roots, pushed SeatDepth into the body) owns a vertex within
///     that valley's own radius plus SeatDepth, so the outline reaches down past its roots in the mesh, not only in the data;
///   * THE RING FLOOR: a zigzag outline's LOD2 mesh is exactly 7 rings of 5 vertices and its two poles (37): the cost the
///     budget was planned on (D129's body share), and the proof the rings sit on the path's points;
///   * MEMBERS LEAVE WHERE THEIR OUTLINE ARRIVES: every member an outline stands in for owns no vertex at LOD2, and at LOD1
///     it is drawn exactly when its outline is not (a zigzag is LOD2-only; a sheet twin or converging fronds also LOD1):
///     D175's masks honoured end to end, the granted "lods" key reaching the mesher.
///   * THE FULL SPAN (D193, LC9, EveryFarOutlineKeepsTheFullSpanOfItsFeature): every outlined feature's outlines together at
///     LOD2 reach exactly as far as its parts at LOD0 on every side of the feature's own frame (height, width, depth), never
///     short (a point, a flank or the band lost), and past them only inside the body (the seat), with one named, measured
///     exception.
/// Mutations that turn this file red (each run once, seen red and restored; scratchpad/w13/appendixA/LC6b.md and LC9.md): the
/// builder's MaxPathLength raised to 2.0 and the kit re-baked (more tips, longer paths: more than 7 rings, tips off rings) -
/// EveryOutlineKeepsItsPointsOnItsRoots; LC9's, each re-baked: LC6b's valley seat restored (a spire's valleys 0.025 off
/// the body), LC6b's six-spoke runs restored (a visor's points 0.054 short, a crown's valleys off the body), the band-end
/// rule off (a crest's front spine 0.029 short), three-tip zigzags allowed (the named exception goes stale) -
/// EveryFarOutlineKeepsTheFullSpanOfItsFeature.
/// </summary>
public class FeatureOutlineMeshTests
{
    /// <summary>How near (plan units) an outline vertex must be to a kept tip or a valley point: under a tenth of LOD2's
    /// ring spacing (0.146) and under the thinnest member's root radius (0.0104), so a point cut by a ring falling beside it
    /// fails (such a ring lands half a leg, 0.03-0.08, away), while the few thousandths by which the mesher's spline differs
    /// from the builder's straight legs pass.</summary>
    public const double TipTolerance = 0.01;

    private readonly ITestOutputHelper _out;

    public FeatureOutlineMeshTests(ITestOutputHelper output) => _out = output;

    /// <summary>Every bare figure the races can draw at the standard build and first head: the default look, every other
    /// option of every detail layer, and every look state (T37's list: the Nerrus visor).</summary>
    internal static IEnumerable<(string Name, LookRecipe Look)> Figures(PeopleWorld w)
    {
        foreach (var race in w.Races.Where(r => r != KitCatalog.Planoman))
        {
            var block = w.Kit.Races[race];
            yield return ($"{race} default", w.WearRace(race, "standard", Array.Empty<Outfit>()));
            foreach (var (name, layer) in block.Features)
                foreach (var option in layer.Options.Keys.Where(o => o != layer.Default))
                    yield return ($"{race} {name}={option}", w.WearRace(race, "standard", Array.Empty<Outfit>(), null,
                                  new Dictionary<string, string>(StringComparer.Ordinal) { [name] = option }));
            if (RaceSilhouette.Rungs.TryGetValue(race, out var rung))
                foreach (var state in rung.States)
                {
                    var notices = new List<string>();
                    var extra = CoreLooks.RacePieces(KitCatalog.Expand(state), $"outline state {state}", w.Ctx, notices).ToArray();
                    Assert.True(notices.Count == 0, string.Join("; ", notices));
                    yield return ($"{race} state={state}", w.WearRace(race, "standard", Array.Empty<Outfit>(), null, null, extra));
                }
        }
    }

    [Fact]
    public void EveryOutlineKeepsItsPointsOnItsRoots()
    {
        var w = PeopleWorld.Shipped.Value;
        var fails = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var outlines = 0;
        foreach (var (name, look) in Figures(w))
        {
            var f2 = w.Assemble(look, 2);
            var f1 = w.Assemble(look, 1);
            for (var i = 0; i < look.Pieces.Count; i++)
            {
                var lp = look.Pieces[i];
                if (!w.Kit.Pieces.TryGetValue(lp.PieceId, out var kp) || !kp.Forms.Any(x => x.Id.StartsWith(FeatureOutline.IdPrefix, StringComparison.Ordinal)))
                    continue;
                var key = $"{look.Race}|{lp.PieceId}";
                if (!seen.Add(key)) continue;
                var recipe = w.PieceRecipe(look, lp);
                var ids2 = f2.PieceParts(i);
                var pos2 = f2.Meshes[i].Lod(2).Positions;
                var ids1 = f1.PieceParts(i);
                for (var n = 0; n < kp.Forms.Count; n++)
                {
                    var form = kp.Forms[n];
                    if (!form.Id.StartsWith(FeatureOutline.IdPrefix, StringComparison.Ordinal)) continue;
                    outlines++;
                    var mine = Enumerable.Range(0, pos2.Length).Where(v => ids2[v] == form.Id).Select(v => pos2[v]).ToArray();
                    var tag = $"{name}: {lp.PieceId} {form.Id}";
                    if (mine.Length == 0) { fails.Add($"{tag} owns no vertex at LOD2"); continue; }
                    var def = recipe.Parts.Single(p => p.Id == form.Id);
                    var members = form.Json[FeatureOutline.MembersKey]!.AsArray().Select(x => x!.GetValue<int>()).ToArray();
                    // members leave LOD2 only
                    foreach (var m in members)
                    {
                        var mid = recipe.Parts.FirstOrDefault(p => !p.Id.StartsWith(FeatureOutline.IdPrefix, StringComparison.Ordinal) && p.Id.EndsWith("." + m.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal))?.Id;
                        if (mid is null) { fails.Add($"{tag}: member {m} is not in the built recipe"); continue; }
                        if (ids2.Contains(mid)) fails.Add($"{tag}: member {mid} still owns a vertex at LOD2 (its mask did not reach the mesher)");
                        // At LOD1 a member is drawn exactly when its outline is not (D175's masks are complements).
                        var outlineAt1 = ((string)form.Json["lods"]!).Contains('1');
                        if (ids1.Contains(mid) == outlineAt1)
                            fails.Add($"{tag}: member {mid} {(outlineAt1 ? "still owns" : "owns no")} vertex at LOD1, where its outline is {(outlineAt1 ? "" : "not ")}drawn");
                    }
                    if (def is not LoftDef loft) { _out.WriteLine($"{tag}: {def.Kind}, {mine.Length} vertices at LOD2"); continue; }
                    // The piece's mesh is in metres-of-figure: plan units times the recipe's Unit (the build's fit), so the path
                    // points and the radii are scaled by it, and the distances are reported back in plan units.
                    var unit = (double)recipe.Unit;
                    double Near(Vector3 q) => mine.Min(v => (double)(v - q * recipe.Unit).Length()) / unit;
                    // A zigzag starts and ends on a tip; converging fronds start and end on roots (their tips are the
                    // shared point, passed between). The prof's tip keys are the ones at the members' tip radius.
                    var prof = form.Json["prof"]!.AsArray().Select(k => k!.AsArray().Select(x => x!.GetValue<double>()).ToArray()).ToArray();
                    var thin = prof.Min(k => k[1]);
                    var worstTip = 0.0;
                    var worstSeat = 0.0;
                    for (var j = 0; j < loft.Ctrl.Length; j++)
                    {
                        var d = Near(loft.Ctrl[j]);
                        if (prof[j][1] <= thin + 1e-9)
                        {
                            worstTip = Math.Max(worstTip, d);
                            if (d > TipTolerance) fails.Add(FormattableString.Invariant($"{tag}: path point {j} (a tip) is {d:0.0000} from the nearest LOD2 vertex (over {TipTolerance}): the point is cut"));
                        }
                        else
                        {
                            // Only the tips are pinned to rings (equal pair paths); the ring standing for a valley may lie up to a
                            // seat depth along the path from it, which is what the valley was pushed past the roots for, so the
                            // outline still reaches down past its roots when its nearest vertex is within radius + SeatDepth.
                            worstSeat = Math.Max(worstSeat, d - prof[j][1]);
                            if (d > prof[j][1] + FeatureOutline.SeatDepth)
                                fails.Add(FormattableString.Invariant($"{tag}: path point {j} (a valley, radius {prof[j][1]:0.0000}) is {d:0.0000} from the nearest LOD2 vertex: the outline does not reach its roots"));
                        }
                    }
                    var zigzag = loft.Ctrl.Length > 2 && (string)form.Json["lods"]! == FeatureOutline.OutlineLevels;
                    if (zigzag && mine.Length != 37)
                        fails.Add($"{tag}: {mine.Length} LOD2 vertices, not the 7-ring floor's 37 (a path longer than the floor puts rings beside its points)");
                    _out.WriteLine(FormattableString.Invariant($"{tag}: {mine.Length} vertices at LOD2, {members.Length} members, worst tip {worstTip:0.0000}, worst seat overshoot {worstSeat:0.0000}"));
                }
            }
        }
        _out.WriteLine($"{outlines} outlines checked");
        Assert.True(outlines > 0, "no outline in any shipped race piece: the kit is not baked");
        Assert.True(fails.Count == 0, string.Join("\n", fails));
    }

    /// <summary>How far (plan units) a feature's far outlines may differ from the full feature's own extent along each of the
    /// feature's axes (D193): a root radius of a crown blade (0.019). LC6b's rule missed it by 0.036 (the Nerrus spire's
    /// tallest blade, not among the tips kept) and stood 0.07 proud in front of the brow (the valleys slid off the band).</summary>
    public const double SpanTolerance = 0.02;

    /// <summary>
    /// The one measured place where a far outline stands past the body by more than <see cref="SpanTolerance"/>, written down
    /// with its size so it can only be accepted as measured (red when it grows past <c>Upto</c>, and red when it no longer
    /// occurs: a stale exception). The Versyn's shoulder plume tuft is seven plumes from one root on the shoulder's top; its
    /// twins are seated toward the shoulder joint, but LOD2's thin-part inflation widens each twin's buried end ring to about
    /// 0.037 against the Versyn's thin shoulder (about 0.04), and the front of that ring stands 0.023 past the shoulder:
    /// at the 40 tiles and more LOD2 is drawn at, under a pixel. A thinner buried ring would thin the plume where it leaves
    /// the shoulder, which is the part that reads.
    /// </summary>
    internal sealed record ProudException(string Piece, string Side, double Upto, string Why);

    internal static readonly ProudException[] ProudExceptions =
    {
        new("versyn.trailer.plumes.R", "height -", 0.026,
            "LOD2's thin-part inflation widens the shoulder plume twins' buried end rings past the thin Versyn shoulder (0.023, LC9)"),
    };

    /// <summary>
    /// D193, "an outline keeps the full span of the parts it replaces", measured on the meshes: for every outlined feature of
    /// every race (every option and state, the standard build, bare), the feature's outlines together at LOD2 against its
    /// members at LOD0, in the feature's own frame - its height (the members' mean root-to-tip axis), its width (the widest
    /// spread across that axis) and its depth (across both): at the tips' end and on both sides of the width and the depth
    /// the outlines reach exactly as far as the members (within <see cref="SpanTolerance"/>), never short of them (a point
    /// or a flank lost) and never past them (a lump standing off the body); at the root end they reach down at least to the
    /// members' base (the band kept), deeper being the seat. A mirrored piece's L twin is measured as its R.
    /// </summary>
    [Fact]
    public void EveryFarOutlineKeepsTheFullSpanOfItsFeature()
    {
        var w = PeopleWorld.Shipped.Value;
        var kit = JsonNode.Parse(File.ReadAllText(Path.Combine(Env.Root, "Definitions.JSON", KitCatalog.FileName)))!.AsObject();
        var fails = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var features = 0;
        var usedExceptions = new HashSet<ProudException>();
        foreach (var (name, look) in Figures(w))
        {
            var f2 = w.Assemble(look, 2);
            var f0 = w.Assemble(look, 0);
            for (var i = 0; i < look.Pieces.Count; i++)
            {
                var lp = look.Pieces[i];
                if (lp.PieceId.EndsWith(".L", StringComparison.Ordinal)) continue;
                if (!w.Kit.Pieces.TryGetValue(lp.PieceId, out var kp) || !kp.Forms.Any(x => x.Id.StartsWith(FeatureOutline.IdPrefix, StringComparison.Ordinal)))
                    continue;
                if (!seen.Add($"{look.Race}|{lp.PieceId}")) continue;
                var recipe = w.PieceRecipe(look, lp);
                var unit = (double)recipe.Unit;
                var ids2 = f2.PieceParts(i);
                var pos2 = f2.Meshes[i].Lod(2).Positions;
                var ids0 = f0.PieceParts(i);
                var pos0 = f0.Meshes[i].Lod(0).Positions;
                var b0 = f0.Base.Lod(0);
                var b2 = f2.Base.Lod(2);
                var bvh0 = new TriBvh(b0.Positions, b0.Normals, b0.IndicesCcw);
                var bvh2 = new TriBvh(b2.Positions, b2.Normals, b2.IndicesCcw);
                // The builder's own grouping of the piece's outlines into features (planning a baked piece gives its bake).
                var piece = new JsonObject { ["parts"] = new JsonArray(kp.Forms.Select(x => (JsonNode)x.Json.DeepClone()).ToArray()) };
                var plan = FeatureOutline.Plan(piece, 0, FeatureOutline.BonesOf(kit, look.Race));
                Assert.Equal(kp.Forms.Count(x => x.Id.StartsWith(FeatureOutline.IdPrefix, StringComparison.Ordinal)), plan.Count);
                foreach (var g in plan.Select((o, n) => (o, n)).GroupBy(x => x.o.Feature))
                {
                    features++;
                    var members = g.SelectMany(x => x.o.Members).Distinct().OrderBy(m => m).ToArray();
                    var outlineIds = g.Select(x => $"{FeatureOutline.IdPrefix}{x.n.ToString(CultureInfo.InvariantCulture)}").ToHashSet(StringComparer.Ordinal);
                    var memberIds = members.Select(m => recipe.Parts.First(p => !p.Id.StartsWith(FeatureOutline.IdPrefix, StringComparison.Ordinal)
                                                                             && p.Id.EndsWith("." + m.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)).Id)
                                           .ToHashSet(StringComparer.Ordinal);
                    var mv = Enumerable.Range(0, pos0.Length).Where(v => memberIds.Contains(ids0[v])).Select(v => pos0[v] / (float)unit).ToArray();
                    var ovAt = Enumerable.Range(0, pos2.Length).Where(v => outlineIds.Contains(ids2[v])).ToArray();
                    var ov = ovAt.Select(v => pos2[v] / (float)unit).ToArray();
                    var tag = $"{name}: {lp.PieceId} feature {g.Key} ({members.Length} parts, {outlineIds.Count} outlines)";
                    if (mv.Length == 0 || ov.Length == 0) { fails.Add($"{tag}: no vertices to measure (members {mv.Length}, outlines {ov.Length})"); continue; }
                    // The feature's frame from its members' authored roots and tips.
                    var up = Vector3.Zero;
                    foreach (var m in members)
                    {
                        // a spoke's root to tip, or a sheet's spars from their shared root to their ends
                        var j = kp.Forms[m].Json;
                        var lines = j["ctrl"] is JsonArray c ? new[] { c } : j["spars"]!.AsArray().Select(x => x!.AsArray()).ToArray();
                        foreach (var line in lines) up += (V3((JsonArray)line[^1]!) - V3((JsonArray)line[0]!)).Normalized();
                    }
                    up = up.Normalized();
                    var e0 = Math.Abs(up.X) < 0.9f ? up.Cross(new Vector3(1, 0, 0)).Normalized() : up.Cross(new Vector3(0, 1, 0)).Normalized();
                    var e1 = up.Cross(e0).Normalized();
                    var width = e0;
                    var widest = -1.0;
                    for (var t = 0; t < 180; t++)
                    {
                        var a = Mathf.DegToRad(t);
                        var d = (e0 * Mathf.Cos(a) + e1 * Mathf.Sin(a)).Normalized();
                        var spread = mv.Max(v => v.Dot(d)) - mv.Min(v => v.Dot(d));
                        if (spread > widest + 1e-9) { widest = spread; width = d; }
                    }
                    var depth = up.Cross(width).Normalized();
                    var rows = new List<string>();
                    foreach (var (axis, label) in new[] { (up, "height"), (width, "width"), (depth, "depth") })
                        foreach (var sign in new[] { 1f, -1f })
                        {
                            var d = axis * sign;
                            double reachM = mv.Max(v => v.Dot(d)), reachO = ov.Max(v => v.Dot(d));
                            var side = $"{label} {(sign > 0 ? "+" : "-")}";
                            // Past the parts is allowed only INSIDE the body (the seat): every outline vertex beyond the parts'
                            // reach must be inside the bare body, at LOD2 (the body it is drawn with) or at LOD0 (the body
                            // its members stand on), within the tolerance - never standing off it.
                            var beyond = Enumerable.Range(0, ov.Length).Where(k => ov[k].Dot(d) > reachM + SpanTolerance).ToArray();
                            var proud = 0.0;
                            var proudAt = "";
                            foreach (var k in beyond)
                            {
                                var o = Math.Min(OutsideBy(bvh2, ov[k] * (float)unit), OutsideBy(bvh0, ov[k] * (float)unit)) / unit;
                                if (o > proud) { proud = o; proudAt = FormattableString.Invariant($" ({ids2[ovAt[k]]} at [{ov[k].X:0.000}, {ov[k].Y:0.000}, {ov[k].Z:0.000}])"); }
                            }
                            rows.Add(FormattableString.Invariant($"{side} {reachM:0.000}/{reachO:0.000}{(beyond.Length > 0 ? $" (past by {reachO - reachM:0.000}, worst {proud:+0.000;-0.000} outside the body)" : "")}"));
                            if (reachM - reachO > SpanTolerance)
                                fails.Add(FormattableString.Invariant($"{tag}: its outlines fall {reachM - reachO:0.000} short of its parts at its {side} side (a point, a flank or the band lost)"));
                            var excepted = ProudExceptions.FirstOrDefault(x => x.Piece == lp.PieceId && x.Side == side);
                            if (excepted is not null && proud > SpanTolerance) usedExceptions.Add(excepted);
                            if (proud > (excepted?.Upto ?? SpanTolerance))
                                fails.Add(FormattableString.Invariant($"{tag}: its outlines stand {reachO - reachM:0.000} past its parts at its {side} side, {proud:0.000} off the body{proudAt}"));
                        }
                    _out.WriteLine($"{tag}: {string.Join("; ", rows)}");
                }
            }
        }
        _out.WriteLine($"{features} features measured");
        foreach (var x in ProudExceptions.Except(usedExceptions))
            fails.Add($"the named exception {x.Piece} {x.Side} no longer occurs: remove it ({x.Why})");
        Assert.True(features > 0, "no outlined feature in any shipped race piece: the kit is not baked");
        Assert.True(fails.Count == 0, string.Join("\n", fails));
    }

    /// <summary>How far outside a closed body a point is (figure units; 0 or less inside).</summary>
    private static double OutsideBy(TriBvh body, Vector3 q) => body.Signed(q).Signed;

    private static Vector3 V3(JsonArray a) => new((float)a[0]!.GetValue<double>(), (float)a[1]!.GetValue<double>(), (float)a[2]!.GetValue<double>());
}
