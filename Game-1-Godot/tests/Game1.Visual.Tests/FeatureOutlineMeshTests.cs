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
/// Mutations that turn this file red (each run once, seen red and restored; scratchpad/w13/appendixA/LC6b.md): the
/// builder's MaxPathLength raised to 2.0 and the kit re-baked (more tips, longer paths: more than 7 rings, tips off rings) -
/// EveryOutlineKeepsItsPointsOnItsRoots.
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
                    var zigzag = prof[0][1] <= thin + 1e-9;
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
}
