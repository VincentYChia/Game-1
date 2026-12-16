using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Godot;

namespace Game1.Godot;

// Engine-free (PEOPLE_AND_GEAR_BUILD_SPEC revision 4, 5.13.1): Godot math types only, no GD.* call, no Node, no clock, no
// RNG. Linked into both visual test projects by the scripts/people/*.cs wildcard.
//
// ROW W1 (second-pass PLAN review4 section 3, route (c), chosen by the owner at checkpoint A, w24/decisions/A.md; seeded
// from SPIKE-W, P1-1, and re-reviewed: checkpoints/people/S2.P1-1/RESULT.md). THE VISIBLE SURFACE OF A THIN CONFORMAL LAYER. Today a shell, patch or band is a SOLID - the base part inflated by t - meshed
// by Surface Nets on the build's lattice, so at LOD0 it is lumpy at the cops, its cut edge is linear inside 0.022 cells,
// and at the finer cells the composed body's join (the hip bulge, the leg fused into the torso by k 0.04) stands through
// it (review4/worn.md 2.3). This emitter keeps that solid as the LOGICAL layer (coverage, masks, AO, anchors and seats
// read it unchanged) and makes the visible surface instead from the composed base body's own LOD mesh:
//   1. every base vertex is read on its host parts - the mesher's dominant part and its second part (the other side of
//      a join), each through its shellWith companion - as (part, canonical s, body theta), the probe's nearest-axis rule;
//   2. per asset, the coverage is the SIGNED DISTANCE to the union of its (keep-out-trimmed) cells (ConformalCover below,
//      plan units, + inside), the largest over the host parts, and t is THE ONE FORMULA, StrataPlacer.TEff over
//      StrataPlacer.TClear (what the placement stands on), taken as the largest over the host parts that hold the vertex,
//      so a layer over a join stands on the outermost reading of the stack there and an outer layer never sinks under
//      an inner one that one host part alone would miss;
//   3. near the coverage edge the layer's OWN copy of the triangles is split 1-2 levels (red-green: an edge is split
//      when its ends sit within the rim band or straddle the edge, and each triangle splits by its count of split edges,
//      so no crack opens), each new vertex left on the facet it splits (so every layer stays a parallel offset of one
//      faceted base and none can stand through another) and read afresh;
//   4. it is cut at c = 0 by marching triangles, the cut point of each crossed edge found by bisection on the exact c
//      and shared by the two triangles of that edge (the layer is watertight), and pushed out by t along the OFFSET
//      DIRECTION, the base normal at a base copy and its parents' linear blend at a new point (Build's Work.D);
//   5. the cut is closed by a rim wall from the layer's outer face down to the surface beneath (StrataPlacer.TClear under
//      the asset, less a 0.0005 tuck), the edge rule "crisp" (one wall; chamfer, roll and bead are W2's rows);
//   6. AT A JUNCTION NOTHING IS CUT (W1-fix, measured): the base body is not one sheet. A DETAIL limb (the arm tube, the
//      deltoid cap) is its own sheet that runs into the mass, so the offset of the sheet that runs inside lies inside the
//      offset of the sheet that covers it, and at a concave crease (the arm leaving the deltoid) vertex-normal offsetting
//      folds a little. Both are INSIDE the layer: the spike's "pokes" there were its nearest-triangle reading picking that
//      interior flap. A rule that buried and clipped those flaps (W1-fix runs 3-9) only opened cracks along the crossing
//      curve, where the two sheets' clip lines never meet: the ray reading (a ray along the inner point's normal must meet
//      the outer face) went from 0 pokes without it to 32 with it at LOD0 (w19/w1fix/gates10 against gates10j0), so the
//      rule is not kept. The per-region fallback the owner allowed "as a stop-gap until W1's junction handling" (decision
//      1) is therefore not needed for the arm root, the neck or the crotch on Planoman; the gates of every people say
//      where it would be.
//      THE DRAPE (W1-fix): the stack beneath is read DILATED by ConformalOptions.DrapeEdges, so an outer layer stays on an
//      inner layer's height until past the inner's cut; without it an outer facet spanned the inner's edge and the inner's
//      neck edge stood through the slope (the arming's collar out through the hauberk by 0.002-0.005).
//      THE JOIN RULE (W1-fix): the mesher's second part is read only when it is the other side of a JOIN
//      (ConformalBase.OtherSideOfAJoin), never a neighbour across a gap (the other knee, the torso flank by the arm).
//   7. A level whose body has no vertex under a covered part (request AR3-5: the LOD2 base body has no forearm) builds that
//      part's share from the nearest finer level that has one, and says so once (LookAssembler.Conformal).
// Skin weights are blended from the base vertices (the four largest kept), so the layer rides the very joints the skin
// rides. Pure and deterministic: no RNG, no clock; parallel loops write disjoint slots only.

/// <summary>One base-body level read for the conformal layers: its vertices in plan units and normals, and their host-part
/// readings. (No field: the subdivision leaves every new point on the facet it splits, step 3 above, so nothing projects.)</summary>
internal sealed class ConformalBase
{
    /// <summary>One reading of a point on a host part: canonical s (extrapolated past an end along the tangent), body
    /// theta (degrees), the part's length and the radius at the point (plan units), and the point's distance off the
    /// part's own bare surface.</summary>
    public readonly record struct Reading(string Part, double S, double Theta, double Length, double Radius, double DSurf)
    {
        /// <summary>Read through a shellWith companion (a trapezius vertex on the torso, a deltoid vertex on the arm): its s
        /// is CLAMPED into the host's span, because the companion is shelled with its host by D110's rule and lies past the
        /// host's end (the trapezius sits above torso s 1), so an extrapolated s would read it as uncovered (spike run s1:
        /// the hauberk left the trapezius and the neck base bare; the probe's "ragged neck band").</summary>
        public bool Companion { get; init; }

        /// <summary>Read on a BLOB (row FX-3): its S is a height off the blob's centre, never a canonical s, so the reading
        /// is never past an end; a blob holds every point it reads (ConformalLayer.PastEndReach).</summary>
        public bool Blob { get; init; }
    }

    public required PeopleKit Kit { get; init; }
    public required LayerBody Body { get; init; }
    public required LayeredLook Look { get; init; }
    public required PieceBuilder.BaseGeometry Geo { get; init; }
    public required CanonMap Canon { get; init; }
    public required BodyArrays Arrays { get; init; }
    public required float Unit { get; init; }
    /// <summary>Plan-unit positions and unit normals of the base vertices.</summary>
    public required Vector3[] P { get; init; }
    public required Vector3[] N { get; init; }
    /// <summary>The host parts each vertex is read on (one or two, companion-resolved).</summary>
    public required string[][] Hosts { get; init; }
    public required Reading[][] Readings { get; init; }
    /// <summary>The level's mean edge length (plan): the rim band is measured in it.</summary>
    public required double MeanEdge { get; init; }
    /// <summary>Whether each vertex lies on a DETAIL sheet (the mesher's own split: vertices from massVertexCount on are the
    /// detail sheets, meshed apart and run into the mass, never fused into it).</summary>
    public bool[] Detail { get; init; } = [];
    /// <summary>The mesher parts that own at least one DETAIL vertex (Fuse.Detail parts and parts demoted for thinness).</summary>
    public IReadOnlySet<string> DetailParts { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// Reads one base level: <paramref name="arrays"/> as the mesher built it from <paramref name="recipe"/>, with the
    /// mesher's per-vertex dominant and second part (indices into the recipe's parts; -1 for none).
    /// </summary>
    public static ConformalBase Read(PeopleKit kit, LayerBody body, LayeredLook look, BodyRecipe recipe, BodyArrays arrays,
                                     int[] vertexPart, int[] vertexSecond, int massVertexCount, BodyConfig cfg, ParallelOptions par)
    {
        var geo = LayerGeometry.Base(kit, body.Race, body.Build, body.Head);
        var canon = LayerGeometry.Canon(kit, body.Race, body.Build, body.Head);
        var u = recipe.Unit;
        var n = arrays.Positions.Length;
        var p = new Vector3[n];
        var nn = new Vector3[n];
        var hosts = new string[n][];
        var readings = new Reading[n][];
        Parallel.For(0, n, par, v =>
        {
            p[v] = arrays.Positions[v] / u;
            nn[v] = arrays.Normals[v].Normalized();
            readings[v] = ReadingsOf(kit, body.Race, geo, canon, recipe, v < vertexPart.Length ? vertexPart[v] : -1,
                                     v < vertexSecond.Length ? vertexSecond[v] : -1, p[v]);
            hosts[v] = readings[v].Select(r => r.Part).ToArray();
        });
        var tris = arrays.IndicesCcw;
        double sum = 0;
        for (var i = 0; i + 2 < tris.Length; i += 3)
            sum += (p[tris[i]] - p[tris[i + 1]]).Length() + (p[tris[i + 1]] - p[tris[i + 2]]).Length() + (p[tris[i + 2]] - p[tris[i]]).Length();
        // cfg is the mesher's config as W1's emitter will take it; nothing reads it since fix (i) stopped projecting midpoints
        // onto the MASS field (S2.P1-1-fix). massVertexCount splits the sheets for the hidden-point test (W1-fix).
        _ = cfg;
        return new ConformalBase
        {
            Kit = kit, Body = body, Look = look, Geo = geo, Canon = canon, Arrays = arrays, Unit = u, P = p, N = nn, Hosts = hosts, Reach = new ConformalReach(geo),
            Readings = readings, MeanEdge = tris.Length > 0 ? sum / tris.Length : 0.02,
            Detail = Enumerable.Range(0, n).Select(v => v >= massVertexCount).ToArray(),
            DetailParts = Enumerable.Range(Math.Max(0, massVertexCount), Math.Max(0, Math.Min(n, vertexPart.Length) - massVertexCount))
                                    .Select(v => vertexPart[v]).Where(i => i >= 0 && i < recipe.Parts.Length)
                                    .Select(i => recipe.Parts[i].Id).ToHashSet(StringComparer.Ordinal),
        };
    }

    /// <summary>
    /// The readings of one mesher vertex (plan point <paramref name="p"/>, with its dominant part <paramref name="first"/>
    /// and second part <paramref name="second"/>, indices into the recipe's parts): the dominant part's shell host, and the
    /// second's when it is the other side of a join (OtherSideOfAJoin),
    /// each read through its companion clamp when reached through one. THE one reading of a base vertex: the surface and
    /// the coverage mask both read it here, so they cover and mask the same vertices.
    /// </summary>
    internal static Reading[] ReadingsOf(PeopleKit kit, string race, PieceBuilder.BaseGeometry geo, CanonMap canon, BodyRecipe recipe,
                                         int first, int second, Vector3 p)
    {
        var list = new List<string>(3);
        var companion = new List<string>(2);
        void Add(int idx)
        {
            if (idx < 0 || idx >= recipe.Parts.Length) return;
            var id = recipe.Parts[idx].Id;
            var host = LayerGeometry.CompanionOf(kit, race, id) ?? JoinHostOf(kit, geo, id) ?? id;
            if (host != id && !companion.Contains(host)) companion.Add(host);
            // Only a loft or a blob is a host a coverage cell can name (a Solteria wing vane is a membrane: no host).
            if (geo.Parts.TryGetValue(host, out var hd) && hd is LoftDef or BlobDef && !list.Contains(host)) list.Add(host);
            // ROW W2 (request W2-1 item 3, review2 N-S2-11): a companion vertex is ALSO read on the companion part itself,
            // with its own s, so a cover cell written on the companion (traps.*@-30..30, deltoid.X) holds the vertices it
            // names. Read on the host alone (clamped into the host's span), a companion was covered exactly when its host's
            // cells held s 0 or 1 there, never by its own cells, so `traps.*` in a do's cover drew nothing of its own and a
            // layer covering only the trapezius stood on no reading at all. The host reading stays first and unchanged (a
            // torso-only coverage still carries the trapezius by D110's clamp); the stack beneath (ConformalLayer.Eval, the
            // largest over every reading) now also sees a layer that covers the companion alone, so an outer layer cannot
            // sink under it there.
            if (host != id && geo.Parts.TryGetValue(id, out var cd) && cd is LoftDef or BlobDef && !list.Contains(id) && !companion.Contains(id))
                list.Add(id);
        }
        Add(first);
        if (OtherSideOfAJoin(kit, race, geo, canon, recipe, first, second, p)) Add(second);
        return list.Select(h => On(geo, canon, h, p, companion.Contains(h))).ToArray();
    }

    /// <summary>
    /// Row FX-3 (audit S1-031, request FX-3-2, NOTES N-S2-59): the part a people's OWN part is read on when no coverage cell
    /// can name it. The region table (gear-layers.json <c>regions</c>) is written over the general humanoid's parts alone
    /// (the kit's <c>base</c>: torso, neck, trapezius, head, jaw, arm, deltoid, hand, leg, foot), so a part a people adds
    /// (the Versyn toes, the Arval cranium) was read on itself, where no cell lies, and every layer over its host left it
    /// bare: a boot stopped where the Versyn toes began. Such a part that is JOINED to a general part is read on that part,
    /// as a shellWith companion is (the trapezius on the torso), so whatever covers the foot covers the toes that grow
    /// from it, on any people, with no per-race row. A people's fit still cuts it where it keeps the part out (the
    /// Nerrus and Solteria toes trim, the Versyn talons stop: LayerKeepOuts.Trim on the coverage, unchanged). Null for
    /// a general part, an unjoined part, or a part joined to another added part.
    /// </summary>
    internal static string? JoinHostOf(PeopleKit kit, PieceBuilder.BaseGeometry geo, string part)
    {
        var general = GeneralParts.GetValue(kit.Catalog, GeneralOf);
        if (general.Contains(part) || !geo.Parts.TryGetValue(part, out var d) || d.JoinPart is not { } join) return null;
        return general.Contains(join) && geo.Parts.TryGetValue(join, out var jd) && jd is LoftDef or BlobDef ? join : null;
    }

    /// <summary>The general humanoid's part ids, both sides (a mirrored <c>.R</c> part is also its <c>.L</c>), once per kit.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<KitCatalog, HashSet<string>> GeneralParts = new();

    private static HashSet<string> GeneralOf(KitCatalog kit)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (kit.Base["parts"] is JsonArray parts)
            foreach (var n in parts)
                if (n is JsonObject o && o["id"] is JsonValue v && v.TryGetValue<string>(out var id))
                {
                    ids.Add(id);
                    if (id.EndsWith(".R", StringComparison.Ordinal)) ids.Add(id[..^1] + "L");
                }
        return ids;
    }

    /// <summary>Row FX-3 (NOTES N-S2-65): the parts joined to the body across end <paramref name="end"/> (0 its root, 1 its
    /// tip) of loft <paramref name="part"/>, from the kit's own joins (each part's <c>JoinPart</c>): at its root, the part it
    /// is joined to; at either end, every part joined to it at that end (the end nearer the child's root, a loft's s 0 or a
    /// blob's centre, read on this part). So the torso's bottom holds the legs, a leg's top the torso, a leg's tip the foot,
    /// on any people, with no table of parts. Cached per geometry.</summary>
    internal static IReadOnlyList<string> JoinedAcross(PieceBuilder.BaseGeometry geo, CanonMap canon, string part, int end)
        => Across.GetValue(geo, g => AcrossOf(g, canon)).TryGetValue($"{part}:{end}", out var list) ? list : [];

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PieceBuilder.BaseGeometry, Dictionary<string, List<string>>> Across = new();

    private static Dictionary<string, List<string>> AcrossOf(PieceBuilder.BaseGeometry geo, CanonMap canon)
    {
        var map = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        void Add(string part, int end, string other)
        {
            var key = $"{part}:{end}";
            if (!map.TryGetValue(key, out var list)) map[key] = list = [];
            if (!list.Contains(other)) list.Add(other);
        }
        foreach (var (id, d) in geo.Parts.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (d.Op == PartOp.Subtract || d is not (LoftDef or BlobDef) || d.JoinPart is not { } j
                || !geo.Parts.TryGetValue(j, out var jd) || jd.Op == PartOp.Subtract || jd is not (LoftDef or BlobDef)) continue;
            if (d is LoftDef) Add(id, 0, j);
            if (jd is not LoftDef) continue;
            var root = d is LoftDef l ? geo.LoftSpline(l).PointAt(0f) : ((BlobDef)d).Center;
            Add(j, On(geo, canon, j, root).S < 0.5 ? 0 : 1, id);
        }
        return map;
    }

    /// <summary>How far along a joined child part (canonical s from its root) a vertex still counts as at the join.</summary>
    public const double JoinBandS = 0.25;

    /// <summary>
    /// Whether the mesher's SECOND part of a vertex is the other side of a JOIN, so the vertex is read on it too (W1-fix). The
    /// second part is only the next-nearest part, and away from a join that is a neighbour across a gap: the other leg at
    /// the inner knee, the torso flank beside the hanging arm. Read there, a vertex took the neighbour's coverage (W1-fix
    /// measurement 6: the left greave's cells held the right knee's inner face, a cuisse paired with the other leg's
    /// chausses). So it counts only when the two parts are companions of one shell host, or one is joined to the other
    /// (its join names the other or the other's host) and the vertex lies within JoinBandS of the child's root; a blob child
    /// (a hand, a deltoid cap) is at its join everywhere.
    /// </summary>
    internal static bool OtherSideOfAJoin(PeopleKit kit, string race, PieceBuilder.BaseGeometry geo, CanonMap canon, BodyRecipe recipe,
                                          int first, int second, Vector3 p)
    {
        if (first < 0 || second < 0 || first >= recipe.Parts.Length || second >= recipe.Parts.Length) return false;
        return OtherSideOfAJoin(kit, race, geo, canon, recipe.Parts[first].Id, recipe.Parts[second].Id, p);
    }

    /// <summary>The join rule on two part ids (the coverage mask's reading).</summary>
    internal static bool OtherSideOfAJoin(PeopleKit kit, string race, PieceBuilder.BaseGeometry geo, CanonMap canon, string x, string y, Vector3 p)
    {
        var hx = LayerGeometry.CompanionOf(kit, race, x) ?? x;
        var hy = LayerGeometry.CompanionOf(kit, race, y) ?? y;
        if (hx == hy) return true;
        string? JoinOf(string id) => geo.Parts.TryGetValue(id, out var d) ? d.JoinPart : null;
        bool JoinedTo(string c, string hc, string q, string hq) => JoinOf(c) is { } j && (j == q || j == hq) || JoinOf(hc) is { } jh && (jh == q || jh == hq);
        string child;
        if (JoinedTo(x, hx, y, hy)) child = hx;
        else if (JoinedTo(y, hy, x, hx)) child = hy;
        else return false;
        if (!geo.Parts.TryGetValue(child, out var cd) || cd is not LoftDef) return true;
        return On(geo, canon, child, p).S <= JoinBandS;
    }

    /// <summary>The cheap reach bound of every part of <see cref="Geo"/> (<see cref="ConformalReach"/>).</summary>
    public required ConformalReach Reach { get; init; }

    /// <summary>
    /// A plan point read on a host part. A loft: the nearest of 400 samples of its spline, s extrapolated past an end
    /// along the end's tangent (so a hip vertex below the torso's bottom reads s below 0, outside every torso cell), then
    /// carried to canonical s (the inverse of LayerGeometry.BodyS); theta from LayerGeometry.Dir's frame (0 the front, 90
    /// the right or outer side); the radius the point's distance from the axis. A blob: its height over the centre as s
    /// and its longitude as theta, the length 1.
    /// </summary>
    public static Reading On(PieceBuilder.BaseGeometry geo, CanonMap canon, string part, Vector3 p, bool companion)
    {
        var r = On(geo, canon, part, p);
        // Row FX-3: a BLOB host (the foot a joined toe is read on) keeps its height: a blob reading's S is y off the blob's
        // centre, not a canonical s, so the companion clamp (into the host's span) is a loft host's only.
        if (companion && geo.Parts[part] is BlobDef) return r with { Companion = true };
        return companion ? r with { S = Math.Clamp(r.S, 0, 1), Companion = true } : r;
    }

    /// <summary>A new point (a midpoint, a cut point) read on its parents' host parts, each clamped as its parent's was.</summary>
    public static Reading[] Reread(PieceBuilder.BaseGeometry geo, CanonMap canon, IEnumerable<Reading> parents, Vector3 p)
        => parents.GroupBy(r => r.Part, StringComparer.Ordinal).Select(g => On(geo, canon, g.Key, p, g.Any(r => r.Companion))).ToArray();

    public static Reading On(PieceBuilder.BaseGeometry geo, CanonMap canon, string part, Vector3 p)
    {
        var def = geo.Parts[part];
        if (def is BlobDef blob)
        {
            var w0 = p - blob.Center;
            var phi = Math.Atan2(LayerGeometry.IsLeft(part) ? -w0.Z : w0.Z, w0.X) * 180 / Math.PI;
            var dirn = w0.Length() > 1e-6f ? w0 / w0.Length() : new Vector3(1, 0, 0);
            var surf = geo.Surface(part, 0, dirn, 0);
            return new Reading(part, w0.Y, (phi + 360) % 360, 1, w0.Length(), w0.Length() - (surf - blob.Center).Length()) { Blob = true };
        }
        var spline = geo.LoftSpline(geo.Loft(part));
        var best = 0.0;
        var bd = double.MaxValue;
        for (var k = 0; k <= 400; k++)
        {
            var d = (spline.PointAt(k / 400f) - p).LengthSquared();
            if (d < bd) { bd = d; best = k / 400.0; }
        }
        // Refine between the neighbouring samples (golden-free ternary, 20 steps), so s is not quantised to 1/400.
        double lo = Math.Max(0, best - 1 / 400.0), hi = Math.Min(1, best + 1 / 400.0);
        for (var i = 0; i < 20; i++)
        {
            var m1 = lo + (hi - lo) / 3;
            var m2 = hi - (hi - lo) / 3;
            if ((spline.PointAt((float)m1) - p).LengthSquared() < (spline.PointAt((float)m2) - p).LengthSquared()) hi = m2; else lo = m1;
        }
        best = (lo + hi) / 2;
        var len = Math.Max(1e-6, spline.Length);
        var sOut = best;
        if (best <= 1e-6 || best >= 1 - 1e-6)
        {
            var e = best <= 1e-6 ? 0f : 1f;
            var fr = spline.FrameAt(e);
            var along = (p - spline.PointAt(e)).Dot(fr.T.Normalized());
            if (e == 0f && along < 0) sOut = along / len;
            if (e == 1f && along > 0) sOut = 1 + along / len;
        }
        var sc = Math.Clamp(best, 0, 1);
        var axis = spline.PointAt((float)sc);
        var w = p - axis;
        var d0 = LayerGeometry.Dir(geo, part, sc, 0);
        var d90 = LayerGeometry.Dir(geo, part, sc, 90);
        var theta = (Math.Atan2(w.Dot(d90), w.Dot(d0)) * 180 / Math.PI + 360) % 360;
        var radial = LayerGeometry.Dir(geo, part, sc, theta);
        var surfP = geo.Surface(part, sc, radial, 0);
        var dsurf = w.Dot(radial) - (surfP - axis).Dot(radial);
        return new Reading(part, CanonS(canon, part, sOut), theta, len, w.Length(), dsurf);
    }

    /// <summary>Canonical s of a body s (LayerGeometry.BodyS inverted by bisection); outside [0, 1] the overshoot is kept.</summary>
    public static double CanonS(CanonMap canon, string part, double sBody)
    {
        if (!double.IsFinite(sBody) || sBody < 0 || sBody > 1) return sBody;
        double lo = 0, hi = 1;
        for (var i = 0; i < 40; i++)
        {
            var m = (lo + hi) / 2;
            if (LayerGeometry.BodyS(canon, part, m) < sBody) lo = m; else hi = m;
        }
        return (lo + hi) / 2;
    }
}

/// <summary>
/// A cheap bound before an exact reading (the coverage mask reads every inner vertex on every loft part, and the hidden-point
/// test every part): <see cref="Near"/> is false when a point is farther from every one of 33 axis samples
/// of a loft than the part's largest radius (9 x 8 surface samples) plus the larger of one axis step and a quarter of that
/// radius, so it cannot be inside or on the part. Never false for a point that is (the bound is loose by construction).
/// Cached per part; thread-safe (one value per part, computed from the geometry alone).
/// </summary>
internal sealed class ConformalReach(PieceBuilder.BaseGeometry geo)
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (Vector3[] Axis, float Reach)> _reach = new(StringComparer.Ordinal);

    public bool Near(string part, Vector3 p)
    {
        var (axis, reach) = _reach.GetOrAdd(part, id =>
        {
            // A blob (a deltoid cap, read by the hidden-point test) is bounded by its centre and largest radius (the
            // superellipse never reaches past its radii), plus the same quarter-radius slack.
            if (geo.Parts[id] is BlobDef blob)
            {
                var rb = Math.Max(blob.Radii.X, Math.Max(blob.Radii.Y, blob.Radii.Z));
                return (new[] { blob.Center }, rb * 1.25f + 0.002f);
            }
            var spline = geo.LoftSpline(geo.Loft(id));
            var pts = Enumerable.Range(0, 33).Select(k => spline.PointAt(k / 32f)).ToArray();
            var rmax = 0f;
            for (var k = 0; k <= 8; k++)
                for (var j = 0; j < 8; j++)
                {
                    var sc = k / 8.0;
                    var dir = LayerGeometry.Dir(geo, id, sc, j * 45.0);
                    rmax = Math.Max(rmax, (geo.Surface(id, sc, dir, 0) - spline.PointAt((float)sc)).Length());
                }
            var step = (float)spline.Length / 32f;
            return (pts, rmax + Math.Max(step, 0.25f * Math.Max(rmax, 0.01f)));
        });
        var r2 = reach * reach;
        foreach (var q in axis) if ((q - p).LengthSquared() <= r2) return true;
        return false;
    }
}

/// <summary>What a conformal piece mesh carries for the coverage mask it casts (LookAssembler.CutCoverageMask): its asset,
/// the look whose stack its t stands on, its trimmed coverage as a signed distance, and the geometry it is read on.</summary>
internal sealed record ConformalSource(LayerInstance Asset, LayeredLook Look, ConformalCover Cover, PieceBuilder.BaseGeometry Geo, CanonMap Canon)
{
    /// <summary>The coverage with the ends open to its asset (row FX-3, ConformalCover.Opened), so the coverage
    /// mask reads a point past a part's end exactly as the drawn surface does.</summary>
    public ConformalCover Cover { get; init; } = Cover.Opened(Asset, Look, Geo, Canon);

    public ConformalReach Reach { get; } = new(Geo);

    /// <summary>The kit and race the surface was read on (the mask's join rule, ConformalBase.OtherSideOfAJoin).</summary>
    public PeopleKit? Kit { get; init; }
    public string Race { get; init; } = "";

    /// <summary>The asset's built surface at each level index (null where the level was not built): the measuring gates read
    /// its face triangles apart from its rim walls, as the spike's gate (1) did. Never serialised (a disk-loaded piece has no
    /// source at all: PeopleDiskCache files a conformal piece under its ConformalKey and rebuilds it through Conformal).</summary>
    public IReadOnlyList<ConformalMesh?> Surfaces { get; init; } = [];
}

/// <summary>A uniform grid over a point set for nearest-point queries (deterministic: ties to the lower index): the bytes of
/// a conformal vertex are read off the formed piece's nearest vertex (LookAssembler.Share).</summary>
internal sealed class ConformalNearest
{
    private readonly Vector3[] _p;
    private readonly float _cell;
    private readonly Dictionary<(int, int, int), List<int>> _bins = new();

    public ConformalNearest(Vector3[] points, float cell)
    {
        _p = points;
        _cell = Math.Max(1e-6f, cell);
        for (var i = 0; i < points.Length; i++)
        {
            var k = Key(points[i]);
            if (!_bins.TryGetValue(k, out var l)) _bins[k] = l = new List<int>();
            l.Add(i);
        }
    }

    private (int, int, int) Key(Vector3 p) => ((int)Math.Floor(p.X / _cell), (int)Math.Floor(p.Y / _cell), (int)Math.Floor(p.Z / _cell));

    /// <summary>The index of the nearest point (exact: rings are searched until no unsearched point can be nearer), or -1.</summary>
    public int Nearest(Vector3 q)
    {
        if (_p.Length == 0) return -1;
        var (x, y, z) = Key(q);
        var best = -1;
        var bd = float.MaxValue;
        for (var r = 0; r < 4096; r++)
        {
            for (var i = -r; i <= r; i++)
                for (var j = -r; j <= r; j++)
                    for (var k = -r; k <= r; k++)
                    {
                        if (Math.Max(Math.Abs(i), Math.Max(Math.Abs(j), Math.Abs(k))) != r) continue;
                        if (!_bins.TryGetValue((x + i, y + j, z + k), out var l)) continue;
                        foreach (var idx in l)
                        {
                            var d = (_p[idx] - q).LengthSquared();
                            if (d < bd || (d == bd && idx < best)) { bd = d; best = idx; }
                        }
                    }
            // Every point outside ring r lies at least r cells away, so once the best is within r cells nothing farther out
            // can beat it.
            if (best >= 0 && Math.Sqrt(bd) <= r * _cell) break;
        }
        return best;
    }
}

/// <summary>A cut-line profile on a coverage edge (PROPOSAL 3.2's vocabulary; the spike draws one: a scallop): the hem of
/// <see cref="Part"/> at canonical s <see cref="SEdge"/>, dipping toward the uncovered side by up to
/// <see cref="DepthPlan"/> in lobes of <see cref="PeriodDeg"/>. c becomes min(c, (s - s_hem(theta)) x length).</summary>
public sealed record ConformalCutLine(string Part, double SEdge, double DepthPlan, double PeriodDeg)
{
    /// <summary>The hem's canonical s at theta (the lobes peak toward +s at their centres: scallops, cusps between).</summary>
    public double HemS(double thetaDeg, double length)
        => SEdge + DepthPlan * (0.5 + 0.5 * Math.Cos(thetaDeg * Math.PI / 180 * (360 / PeriodDeg))) / Math.Max(1e-6, length);
}

/// <summary>
/// The SIGNED DISTANCE, in plan units and positive inside, from a canonical point (part, s, theta) to the boundary of the
/// UNION of a coverage's cells on that part (PLAN section 3, "a coverage signed-distance evaluator"; the spike's
/// CoverDistance, kept beside its one reader until W5 moves the evaluator into Core's LayerCoverage, which W5 owns). WHY A
/// UNION, NOT THE CELLS ONE BY ONE: a coverage is a tiling (the arming coat's torso is six cells meeting at s 0.28, 0.38,
/// 0.55, 0.62 and at theta 75, 105, 255, 285), so the largest of the per-cell distances is near zero on every shared edge
/// and a conformal layer would be cut along each seam of its own tiling. Only the boundary that separates covered from
/// uncovered is kept: every cell edge is sampled (s every <see cref="StepS"/>, theta every <see cref="StepDeg"/>), and a
/// sample is kept when the union holds the point just inside the edge and not the point just outside it. A part's end (s 0
/// or 1) is an edge like any other, so a point past the end (an s extrapolated along the part's tangent, the hip vertex below
/// the torso's bottom) reads as outside. Membership is Core's own rule (<see cref="LayerCoverage.Contains"/>), so the
/// surface and the logical layer can never disagree on which cell holds a point. Deterministic: samples in cell order, the
/// distance a minimum.
/// </summary>
public sealed class ConformalCover
{
    /// <summary>The sampling step along s of an edge (canonical s; 0.004 of a 0.42-plan torso is 0.0017 plan).</summary>
    public const double StepS = 0.004;

    /// <summary>The sampling step round theta (degrees; 1 degree of a 0.085 torso radius is 0.0015 plan).</summary>
    public const double StepDeg = 1.0;

    private const double Probe = 1e-4;
    private readonly Dictionary<string, (List<CoverCell> Cells, List<(double S, double Th)> Edge)> _parts = new(StringComparer.Ordinal);

    /// <summary>The loft parts (every cell a part cell): their readings carry canonical s, which <see cref="Signed"/> judges
    /// at the part's end when it lies past it.</summary>
    private readonly HashSet<string> _lofts = new(StringComparer.Ordinal);

    /// <summary>Row FX-3: the loft ends ("part:0", "part:1") a reading past which is a member at that end (Opened). Empty for
    /// a bare cover.</summary>
    private readonly HashSet<string> _open = new(StringComparer.Ordinal);

    private ConformalCover(ConformalCover from, IEnumerable<string> open)
    {
        _parts = from._parts;
        _lofts = from._lofts;
        _open = new HashSet<string>(open, StringComparer.Ordinal);
    }

    /// <summary>
    /// Row FX-3 (NOTES N-S2-65, narrowed by N-S2-71): this coverage with its OPEN ends: an end of a covered loft is open
    /// to <paramref name="asset"/> only where ANOTHER present layer of the asset's own equipment slot covers a part joined
    /// to the body across that end (<see cref="ConformalBase.JoinedAcross"/>) and the asset itself covers none of them.
    /// The open end is the seam between two garments of one outfit that meet at a join and neither of which spans it:
    /// the trousers' seat on the torso and the hose on the legs open the torso's bottom and the legs' tops, so the crease
    /// between the leg roots and the pelvis the legs own past their start are closed. Nothing else reaches past a part's
    /// end:
    /// <list type="bullet">
    /// <item>a chest covers no leg, so its hem stays cut at the torso's end, as before the row (measured with every end
    /// open, the arming coat of a chest worn alone hung a stair-stepped hem over the crease);</item>
    /// <item>with a chest worn over the trousers the seat lies under it (StrataPlacer.ResolveSlots), so the hose's start
    /// closes and the chest keeps the hips (measured with every end open, the light hose climbed over the jerkin's belly
    /// on all five peoples);</item>
    /// <item>a garment that spans its own join (the arming coat, the jerkin, the gambeson and the hauberk over the torso
    /// and the arms; the helm's mail standard over the gorget and the throat; a boot's shell over the shaft on the leg and
    /// the foot) keeps the cut it had before the row at every seam it spans. Measured with the ends open to any layer of
    /// the slot (the asset included), the chest's own shells opened the arms' roots and the torso's top: the arming coat
    /// and the hauberk poked through the shoulder cops on four peoples, the cops' hole guard went blind, and every
    /// neckline closed to the neck (W1's conformal gates, request MG-S2.FX-3-2). Mail at the throat is row FX-4's.</item>
    /// </list>
    /// A paint layer is no cover here (it draws nothing over the body; ConformalLayer.PastEndReach reads it the same way).
    /// </summary>
    internal ConformalCover Opened(LayerInstance asset, LayeredLook look, PieceBuilder.BaseGeometry geo, CanonMap canon)
    {
        var own = new HashSet<string>(asset.Cover.Select(c => c.Part), StringComparer.Ordinal);
        var others = new HashSet<string>(look.Layers.Where(l => l.EquipSlot == asset.EquipSlot && !StrataPlacer.IsPaint(l)
                                                                && !string.Equals(l.PieceId, asset.PieceId, StringComparison.Ordinal))
                                                    .SelectMany(l => l.Cover).Select(c => c.Part), StringComparer.Ordinal);
        var open = new List<string>();
        foreach (var part in _lofts.OrderBy(k => k, StringComparer.Ordinal))
            for (var end = 0; end <= 1; end++)
            {
                var across = ConformalBase.JoinedAcross(geo, canon, part, end);
                if (across.Any(others.Contains) && !across.Any(own.Contains)) open.Add($"{part}:{end}");
            }
        return new ConformalCover(this, open);
    }

    public ConformalCover(IEnumerable<CoverCell> cover)
    {
        ArgumentNullException.ThrowIfNull(cover);
        foreach (var g in cover.GroupBy(c => c.Part, StringComparer.Ordinal))
        {
            var cells = g.ToList();
            var part = g.Key;
            var loft = cells.All(c => !c.Blob);
            if (loft) _lofts.Add(part);
            var edge = new List<(double, double)>();
            bool In(double s, double th) => LayerCoverage.Contains(cells, part, s, th);
            foreach (var c in cells)
            {
                var full = c.Th1 - c.Th0 >= 360 - 1e-9;
                var th0 = full ? 0 : c.Th0;
                var th1 = full ? 360 : c.Th1;
                var s0 = double.IsFinite(c.S0) ? c.S0 : -1;
                var s1 = double.IsFinite(c.S1) ? c.S1 : 2;
                var ns = Math.Max(1, (int)Math.Ceiling((s1 - s0) / StepS));
                var nt = Math.Max(1, (int)Math.Ceiling((th1 - th0) / StepDeg));
                // The two s edges (each across the arc) and, on a partial arc, the two theta edges (each along the span).
                for (var k = 0; k <= nt; k++)
                {
                    var th = th0 + (th1 - th0) * k / nt;
                    if (double.IsFinite(c.S0) && In(s0 + Probe, th) && !In(s0 - Probe, th)) edge.Add((s0, th));
                    if (double.IsFinite(c.S1) && In(s1 - Probe, th) && !In(s1 + Probe, th)) edge.Add((s1, th));
                }
                if (full) continue;
                for (var k = 0; k <= ns; k++)
                {
                    var s = s0 + (s1 - s0) * k / ns;
                    if (In(s, th0 + 0.01) && !In(s, th0 - 0.01)) edge.Add((s, th0));
                    if (In(s, th1 - 0.01) && !In(s, th1 + 0.01)) edge.Add((s, th1));
                }
            }
            _parts[part] = (cells, edge);
        }
    }

    /// <summary>Whether the coverage holds any cell on <paramref name="part"/>.</summary>
    public bool Covers(string part) => _parts.ContainsKey(part);

    /// <summary>The parts the coverage holds cells on, in ordinal order (so every loop over them runs one order).</summary>
    public IEnumerable<string> Parts => _parts.Keys.OrderBy(k => k, StringComparer.Ordinal);

    /// <summary>
    /// The signed distance (plan, + inside) from (s, theta) on <paramref name="part"/> to the union's boundary there, with
    /// <paramref name="lengthPlan"/> the part's length and <paramref name="radiusPlan"/> the radius at the point. Negative
    /// infinity on a part the coverage does not touch. A blob cell (no s) measures round its arc only.
    /// <paramref name="pastEnd"/> (row FX-3): how far past its loft's end (canonical s) a reading is still judged a member at
    /// that end when the end is open (<see cref="Opened"/>; the drawn surface's rule, ConformalLayer.PastEndReach: the
    /// join's band, or any depth where no part's span holds the point); 0, or a bare cover with no open end, keeps the
    /// plain membership a caller outside the surface asks for.
    /// </summary>
    public double Signed(string part, double s, double thetaDeg, double lengthPlan, double radiusPlan, double pastEnd = 0)
    {
        if (!_parts.TryGetValue(part, out var p)) return double.NegativeInfinity;
        // Row FX-3 (audit S1-030, request FX-3-1, NOTES N-S2-65): a reading PAST a loft's end (ConformalBase.On extrapolates
        // s along the end's tangent) is a member AT that end when the end is OPEN to this coverage's asset (Opened: another
        // layer of its slot covers the part joined across it, and the asset covers none of those parts itself) and
        // <paramref name="pastEnd"/> is set (the drawn surface's own Eval, unless
        // another layer already holds the point through its other reading: ConformalLayer.PastEndReach). The
        // mesher gives the torso the vertices between the leg roots, and they read s -0.04 to -0.27 on it alone (no leg is
        // joined there); the legs own the pelvis front past their own start (leg s below 0, their torso reading above the
        // seat's 0.12). A cell can never start below 0, so every coverage of the hips and the legs, the leggings' seat and
        // hose and every chest's torso alike, left the crotch and the pelvis between the hip creases bare on all five
        // peoples: the base suit's "briefs" triangle the owner saw. The end cap belongs to the span that reaches it, as a
        // sleeve run to the wrist holds its last station. (Tried and measured: honouring only a vertex's LONE reading kept
        // the pelvis triangle bare in the strips, because those vertices are also read on the torso above the seat.)
        // Only MEMBERSHIP is read at the end: the distance below is still measured from the raw s, so a point past the end
        // stands further inside the further past it lies (no new cut there), and every point within the part keeps its old
        // distance, edges and rim.
        // THE REACH IS BOUNDED (review rv-S2.FX-3 finding 1): a member at the end only while it lies at most
        // <paramref name="pastEnd"/> past it. Unbounded (with the ends then open to any layer of the slot, the asset
        // included), the neck's root (open to a helm whose slot also covers the torso's gorget) held every chest vertex the join rule reads on the neck, down to neck s -2.05 on Arval, Nerrus
        // and Versyn: the heavy helm's mail standard hung a flat grey bib to mid-sternum, cut straight where the readings
        // stopped. Past the bound the point is outside, and its distance is capped by the bound's own line on both sides,
        // so c falls through zero AT the bound and the cut lands there, crisp, never at the next edge or reading out.
        var end = s < 0 ? "0" : s > 1 ? "1" : null;
        var reach = pastEnd > 0 && end is not null && _lofts.Contains(part) && _open.Contains(part + ":" + end) ? pastEnd : 0;
        var over = s < 0 ? -s : s - 1;
        var atEnd = reach > 0 && LayerCoverage.Contains(p.Cells, part, Math.Clamp(s, 0, 1), thetaDeg);
        var inside = atEnd ? over <= reach : LayerCoverage.Contains(p.Cells, part, s, thetaDeg);
        var best = double.PositiveInfinity;
        var arc = Math.PI / 180 * Math.Max(1e-6, radiusPlan);
        foreach (var (es, eth) in p.Edge)
        {
            var dth = Math.Abs(thetaDeg - eth) % 360;
            if (dth > 180) dth = 360 - dth;
            var ds = double.IsFinite(es) ? (s - es) * lengthPlan : 0;
            var d2 = ds * ds + dth * arc * (dth * arc);
            if (d2 < best) best = d2;
        }
        // A coverage with no boundary on this part (a whole part, end to end, every theta) is inside by its part's size.
        var d = double.IsPositiveInfinity(best) ? lengthPlan : Math.Sqrt(best);
        if (atEnd && double.IsFinite(reach)) d = Math.Min(d, Math.Abs(reach - over) * lengthPlan);
        return inside ? d : -d;
    }
}

/// <summary>The emitter's knobs (the spike's values; W2 reads the per-kind ones from the kind rows).</summary>
public sealed record ConformalOptions
{
    /// <summary>Levels of local subdivision near the coverage edge (the PLAN's 1-2).</summary>
    public int Subdivide { get; init; } = 2;
    /// <summary>The rim band, in mean edges of the level: edges within it of the cut are split.</summary>
    public double BandEdges { get; init; } = 1.5;
    /// <summary>How far under the surface beneath the rim wall tucks (plan).</summary>
    public double TuckPlan { get; init; } = 0.0005;
    /// <summary>One cut-line profile (the spike's scallop), or none.</summary>
    public ConformalCutLine? CutLine { get; init; }
    /// <summary>Bisection steps on a crossed edge (each halves the cut point's error along the edge).</summary>
    public int CutSteps { get; init; } = 8;
    /// <summary>
    /// THE DRAPE (W1-fix), in mean edges of the level: a layer's stack beneath is read as the highest of the stack at the
    /// point and at points this far along s and around theta, so an outer layer stays on an inner layer's height until it
    /// is past the inner's cut and only then steps down to the body. Without it an outer triangle spanned the inner's edge
    /// (one corner on the inner at t 0.026, the next off it at 0.010) and the inner's cut edge stood through the slope (W1-fix
    /// measurement 2: the arming's neck edge out through the hauberk by 0.002-0.005). Two mean edges: a facet is at most
    /// about that long, so no outer facet both starts on the inner and ends on the floor. Every layer of a level drapes by
    /// the same distance, so an outer's dilated stack always contains its draped inner's height (the step floor holds).
    /// </summary>
    public double DrapeEdges { get; init; } = 2.0;
}

/// <summary>One conformal layer's visible surface at one level (plan units).</summary>
internal sealed class ConformalMesh
{
    public required string PieceId { get; init; }
    public required Vector3[] P { get; init; }
    public required Vector3[] N { get; init; }
    public required int[] Tris { get; init; }
    public required int[] Bones { get; init; }
    public required float[] Weights { get; init; }
    /// <summary>Per vertex: the layer's t over the skin, the stack under it, the coverage distance and the host part read.</summary>
    public required float[] T { get; init; }
    public required float[] Under { get; init; }
    public required float[] C { get; init; }
    public required string[] Host { get; init; }
    /// <summary>The first rim vertex (vertices before it are the layer's outer face).</summary>
    public required int RimStart { get; init; }
    /// <summary>The outer face's cut segments (pairs of vertex indices on the rim's top).</summary>
    public required List<(int A, int B)> Cut { get; init; }
    /// <summary>The (s, theta, length) a cut vertex was read at on its host (for the cut-line metric).</summary>
    public required Dictionary<int, ConformalBase.Reading> CutReading { get; init; }
    /// <summary>Each vertex's own host readings (the ones it was cut and pushed out on: a base copy's, a midpoint's or cut
    /// point's re-read; a rim corner carries its face corner's). Never baked into bytes; the gates read an inner layer's
    /// point on it, so a point is paired with an outer layer through ITS OWN host parts, not a neighbour's (W1-fix attempt 4:
    /// the nearest base vertex at the crotch is the other leg's, which paired the right mail with the left cuisse).</summary>
    public required ConformalBase.Reading[][] Readings { get; init; }
    /// <summary>Each vertex's offset direction (Build's Work.D: a base copy's unit normal, a new point's linear blend, not
    /// renormalised; a rim corner carries its face corner's): a face vertex's base point is P - Offset * T exactly.</summary>
    public required Vector3[] Offset { get; init; }
    public required List<string> Notices { get; init; }
    public double BuildMs { get; set; }
}

/// <summary>The emitter (SPIKE-W route (c)).</summary>
internal static class ConformalLayer
{
    /// <summary>The kind's own default seat for a head shell: the round bucket, the host blob's own exponent
    /// (<see cref="HeadShapeExponent"/>'s fallback). Named so a caller can tell "no shape asked for" from the three
    /// named shapes below without a magic string.</summary>
    public const string RoundSeat = "blob";

    /// <summary>The seats of the conformal path whose kinds keep their own build (row W2's kinds rows): a head shell is
    /// seated by its <see cref="RoundSeat"/> (a bucket sized to the head, not a coverage region of the surface beneath),
    /// or, row D3b (PLAN review4 D3b; AR3-6 item 1's "a shape parameter of the head-shell family"), by one of three named
    /// shapes (<c>bucket</c>, <c>cone</c>, <c>sallet</c>: gear-layers.json kinds.headShell.shapes) that read a DIFFERENT
    /// exponent on the SAME blob - never a coverage region of the surface beneath either, so all four stay off this
    /// emitter and the emitter leaves every one of them to LayerBuilder.HeadShell.</summary>
    public static readonly IReadOnlySet<string> KeptSeats = new HashSet<string>(StringComparer.Ordinal)
        { RoundSeat, "bucket", "cone", "sallet" };

    /// <summary>How deep inside another part's BARE surface a point must lie to count as hidden in the body (plan): gate 1's
    /// poke tolerance (<see cref="InsideBody"/>).</summary>
    public const double HiddenInsidePlan = 0.0005;

    /// <summary>
    /// Whether <paramref name="a"/> is drawn by this emitter: its kind's row puts it on the CONFORMAL path
    /// (LayerBuilder.RouteOf: gear-layers.json kinds.&lt;kind&gt;.path, one source for which kinds are conformal; row W2,
    /// request W2-1 item 2) at any seat but one of <see cref="KeptSeats"/>, with coverage on at least one loft part (a free
    /// plate keeps its path). So a shell, a patch, a band and the COVERED cop (kinds.cop: conformal / region) draw here, and
    /// a kind a new row moves onto the conformal path draws here with no list to edit; lames and hangs are on the echo path
    /// by their rows (W8's). Until row W2 this was a kind list of its own (shell, patch, band), a second copy of the routing
    /// that could drift from the rows.
    /// </summary>
    public static bool Routes(LayerInstance a, PieceBuilder.BaseGeometry geo, GearLayersConfig cfg)
        => LayerBuilder.RouteOf(a.Kind, cfg, out _) is { Path: "conformal" } route && !KeptSeats.Contains(route.Seat)
           && a.Cover.Any(c => geo.Parts.TryGetValue(c.Part, out var d) && d is LoftDef);

    /// <summary>
    /// ROW D3b (PLAN review4 D3b; AR3-6 item 1's own recommendation, "a shape parameter of the head-shell family, so a
    /// spangenhelm keeps its cone and a sallet its tail"): the one exponent a head shell's blob JSON builds with.
    /// <paramref name="seat"/> is <see cref="RoundSeat"/> (no shape asked for) or one of the three named shapes
    /// (<see cref="KeptSeats"/>, less <see cref="RoundSeat"/>); either way LayerBuilder.PathSeats and
    /// LayerBuilder.Build's own override check have already proven it is one of the two before this runs. ROUND keeps
    /// <paramref name="hostE"/>, the HOST BLOB's own exponent, exactly as every head shell built before this row (D21-safe
    /// by construction: there is no vocabulary to miss). A named shape reads <paramref name="kindRow"/>'s own
    /// <c>shapes.&lt;seat&gt;.e</c> - a DATA ROW (gear-layers.json kinds.headShell.shapes), never a hardcoded table here,
    /// so a new profile is a row, not a recompile (VAS 2.1: "a new style is a design-family row"). A shape the kind's own
    /// row names in PathSeats but never defines in <c>shapes</c> (a row left for a later permutation) is the loud miss
    /// (D21): the host's own exponent is kept, never a silent 2.0 the SILENT PLAUSIBLE DEFAULT the 2026-09-18 audit found.
    /// THE BOUNDING BOX NEVER MOVES: a superquadric of ANY exponent lies inside the box its own radii set (BodyGeometry.
    /// BlobPart's own comment, "the superellipsoid lies inside its local box for every exponent"), so this is a READ of
    /// the same radii and centre HeadShell already computed, never a bigger or smaller bucket - exactly AR3-6's own
    /// distinction ("a shape parameter", not a size one) and why every extent, rest and keep-out gate tuned to an
    /// existing archetype's box (rigid.greathelm, rigid.spangenhelm) still measures that same box once it names a shape.
    /// </summary>
    public static float HeadShapeExponent(string seat, float hostE, JsonObject? kindRow, string pieceId, List<string> notices)
    {
        if (seat == RoundSeat) return hostE;
        if (kindRow?["shapes"] is JsonObject shapes && shapes[seat] is JsonObject row
            && row["e"] is JsonValue ev && ev.TryGetValue<double>(out var e) && e > 0)
            return (float)e;
        notices.Add($"[layers] {pieceId}: kinds.headShell.shapes.{seat}.e is missing or not a positive number; the head's own exponent {hostE:0.####} is used (D21)");
        return hostE;
    }

    /// <summary>The coverage of <paramref name="a"/> as the visible surface reads it: the compiled cells after the race's
    /// keep-outs (the very trim LayerBuilder's shells cut, LayerKeepOuts.Trim), part by part.</summary>
    public static IReadOnlyList<CoverCell> TrimmedCover(LayerInstance a, ConformalBase b, RaceLayerFit? fit, GearLayersConfig cfg, List<string> notices)
    {
        var list = new List<CoverCell>();
        foreach (var g in a.Cover.GroupBy(c => c.Part, StringComparer.Ordinal))
        {
            var cells = LayerGeometry.OnPart(b.Geo, g);
            // Row FX-3: a BLOB's cells are cut by the keep-outs of the people's own parts joined to it (the toes on the
            // foot, read there since ConformalBase.JoinHostOf), through the kit and the race those features resolve by;
            // every other blob cell, and every loft, is trimmed exactly as before.
            list.AddRange(b.Geo.Parts.TryGetValue(g.Key, out var d) && d is LoftDef
                ? LayerKeepOuts.Trim(a, g.Key, cells, fit, cfg, b.Geo, b.Canon, notices)
                : d is BlobDef ? LayerKeepOuts.Trim(a, g.Key, cells, fit, cfg, b.Geo, b.Canon, notices, b.Kit, b.Body.Race) : cells);
        }
        return list;
    }

    /// <summary>
    /// A point's (c, t, t beneath, host) for one asset: the coverage distance and the formula's t, each the largest over the
    /// readings that hold the point (all readings when none does, so c and t stay continuous to the cut). THE STACK BENEATH
    /// is the outermost reading of it over EVERY host reading of the point, covered by this asset or not (row W1; the spike
    /// read it on the asset's own covered readings only): at a junction an inner layer may hold the point through one host
    /// (the trapezius companion, the neck) and this layer through another (the torso), and a layer that stood on its own
    /// host's stack alone sank under the inner one there (W1's first measurement: 70 and 222 disagreeing vertices at LOD-H
    /// and LOD-V, and the arming coat out through the hauberk at the neck band).
    /// </summary>
    internal static (double C, double T, double Under, int Host) Eval(LayerInstance a, ConformalBase b, ConformalCover cover,
                                                                       ConformalCutLine? cut, ConformalBase.Reading[] rs, double drape = 0)
        => Eval(a, b.Look, cover, cut, rs, drape);

    /// <summary>The drape distance of level <paramref name="b"/> (plan units): <see cref="ConformalOptions.DrapeEdges"/> mean
    /// edges. The gates read the drawn surface's t with it.</summary>
    internal static double DrapeOf(ConformalBase b, ConformalOptions o) => o.DrapeEdges * b.MeanEdge;

    /// <summary>The same reading on the look alone (the coverage mask reads an inner vertex this way, so the mask and the
    /// drawn surface share one rule; LookAssembler.CutCoverageMask). <paramref name="drape"/> (plan units) dilates the stack
    /// beneath (<see cref="ConformalOptions.DrapeEdges"/>); 0 reads the stack at the point alone.</summary>
    internal static (double C, double T, double Under, int Host) Eval(LayerInstance a, LayeredLook look, ConformalCover cover,
                                                                       ConformalCutLine? cut, ConformalBase.Reading[] rs, double drape = 0)
    {
        double bestC = double.NegativeInfinity, tIn = double.NegativeInfinity, uIn = 0, tAll = double.NegativeInfinity, uAll = 0;
        var host = -1;
        var beneath = 0.0;
        for (var i = 0; i < rs.Length; i++)
        {
            var r = rs[i];
            var s0 = Math.Clamp(r.S, 0, 1);
            beneath = Math.Max(beneath, StrataPlacer.TClear(look, r.Part, s0, r.Theta, a.Ord, a.Ply));
            if (drape <= 0) continue;
            // The drape: the stack at four points one drape away (along the part's s and around it), so the reading is the
            // highest stack within the band. s steps in the part's length, theta in its radius at the point.
            var ds = drape / Math.Max(1e-6, r.Length);
            var dth = drape / Math.Max(1e-3, r.Radius) * 180 / Math.PI;
            beneath = Math.Max(beneath, StrataPlacer.TClear(look, r.Part, Math.Clamp(r.S - ds, 0, 1), r.Theta, a.Ord, a.Ply));
            beneath = Math.Max(beneath, StrataPlacer.TClear(look, r.Part, Math.Clamp(r.S + ds, 0, 1), r.Theta, a.Ord, a.Ply));
            beneath = Math.Max(beneath, StrataPlacer.TClear(look, r.Part, s0, (r.Theta - dth + 360) % 360, a.Ord, a.Ply));
            beneath = Math.Max(beneath, StrataPlacer.TClear(look, r.Part, s0, (r.Theta + dth) % 360, a.Ord, a.Ply));
        }
        for (var i = 0; i < rs.Length; i++)
        {
            var r = rs[i];
            if (!cover.Covers(r.Part)) continue;
            var c = cover.Signed(r.Part, r.S, r.Theta, r.Length, r.Radius, pastEnd: PastEndReach(a, look, rs, i));
            if (cut is not null && cut.Part == r.Part) c = Math.Min(c, (r.S - cut.HemS(r.Theta, r.Length)) * r.Length);
            var sc = Math.Clamp(r.S, 0, 1);
            var under = beneath;
            var t = StrataPlacer.TEff(a, r.Part, sc, r.Theta, under);
            if (c > bestC) { bestC = c; host = i; }
            if (t > tAll) { tAll = t; uAll = under; }
            if (c >= 0 && t > tIn) { tIn = t; uIn = under; }
        }
        return double.IsFinite(tIn) ? (bestC, tIn, uIn, host) : (bestC, double.IsFinite(tAll) ? tAll : 0, uAll, host);
    }

    /// <summary>
    /// Row FX-3: how far past its loft's end reading <paramref name="i"/> of a point may still be a member at that end
    /// (canonical s; <see cref="ConformalCover.Signed"/>, which applies it only at an end open to the layer).
    /// <list type="bullet">
    /// <item>0 where ANOTHER present layer of the look already covers the point through one of the point's OTHER readings:
    /// the reach fills what nothing covers, so the trousers never climb over a jerkin or an arming coat at the hips ("hems
    /// come from the chest", spec 3.8.18.3: measured with every reading honoured, the light hose stood over the jerkin's
    /// belly on all five peoples). Paint is no cover here (it draws nothing over the body).</item>
    /// <item><see cref="ConformalBase.JoinBandS"/> where another reading of the point lies inside its own part's span (a
    /// blob, or a loft at s 0-1): the seam the garment closes is the join's own band, the band in which a vertex still
    /// counts as at a join (ConformalBase.OtherSideOfAJoin); past it the point belongs to that other part's span, and that
    /// part's cover decides it. The pelvis the legs own past their start (leg s to -0.14, read on the torso above the
    /// seat) lies inside the band, as did every end's reach measured under the wider ends (the torso's top to 0.22, an
    /// arm's root to 0.14, the wrist and the ankle); the chest the join rule reads on the neck lies far past it (neck s
    /// -0.14 to -2.05), so no layer an open neck root ever reaches can hang a bib over it (review rv-S2.FX-3 finding 1:
    /// the heavy helm's mail standard did, before the band).</item>
    /// <item>Any depth where no other reading lies inside its part's span: no part's span holds the point, so the end cap
    /// is the gap itself (the crease between the leg roots, which the mesher gives the torso alone, to s -0.27 on Arval).</item>
    /// </list>
    /// </summary>
    private static double PastEndReach(LayerInstance a, LayeredLook look, ConformalBase.Reading[] rs, int i)
    {
        var lone = true;
        for (var j = 0; j < rs.Length; j++)
        {
            if (j == i) continue;
            var r = rs[j];
            foreach (var l in look.Layers)
                if (!string.Equals(l.PieceId, a.PieceId, StringComparison.Ordinal) && !StrataPlacer.IsPaint(l)
                    && LayerCoverage.Contains(l.Cover, r.Part, r.S, r.Theta))
                    return 0;
            // A blob reading's S is a height off its centre, never past an end: a blob always holds the point it reads.
            if (r.Blob || r.S is >= 0 and <= 1) lone = false;
        }
        return lone ? double.PositiveInfinity : ConformalBase.JoinBandS;
    }

    private sealed class Work
    {
        public readonly List<Vector3> P = new(), N = new();
        // The OFFSET DIRECTION (W1-fix attempt 4): a base copy's unit normal, and at a new point the plain linear blend of its
        // parents' directions, never renormalised (N is the renormalised shading normal). Every layer then sits at
        // p + t * D(p) on ONE linear direction field over each base facet, so an inner layer subdivided where an outer one is
        // not still lies under the outer's chord: with renormalised directions a mid-facet point of the inner went out by its
        // full t where the outer's chord, between corner normals 60-120 degrees apart at LOD2, stood only t cos(half the
        // angle) out (gates17: the arming 0.0025 through the hauberk on Solteria's LOD2 shoulder).
        public readonly List<Vector3> D = new();
        public readonly List<ConformalBase.Reading[]> R = new();
        public readonly List<(double C, double T, double U, int H)> E = new();
        public readonly List<(int B0, int B1, int B2, int B3, float W0, float W1, float W2, float W3)> Skin = new();
    }

    /// <summary>Builds asset <paramref name="a"/>'s visible surface on base level <paramref name="b"/> (route (c)).</summary>
    public static ConformalMesh Build(LayerInstance a, ConformalBase b, IReadOnlyList<CoverCell> cover, ConformalOptions o, ParallelOptions par)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var notices = new List<string>();
        var dist = new ConformalCover(cover).Opened(a, b.Look, b.Geo, b.Canon);
        var nb = b.P.Length;
        var w = new Work();
        var baseE = new (double C, double T, double U, int H)[nb];
        var drape = DrapeOf(b, o);
        Parallel.For(0, nb, par, v => baseE[v] = Eval(a, b, dist, o.CutLine, b.Readings[v], drape));
        var band = o.BandEdges * b.MeanEdge;
        // The working copy: only the triangles that reach into the coverage (any corner within one band of it).
        var map = new int[nb];
        Array.Fill(map, -1);
        var tris = new List<int>();
        var src = b.Arrays.IndicesCcw;
        int Take(int v)
        {
            if (map[v] >= 0) return map[v];
            map[v] = w.P.Count;
            w.P.Add(b.P[v]); w.N.Add(b.N[v]); w.D.Add(b.N[v]); w.R.Add(b.Readings[v]); w.E.Add(baseE[v]);
            var k = v * 4;
            var bw = b.Arrays.Weights;
            var bb = b.Arrays.Bones;
            w.Skin.Add((bb[k], bb[k + 1], bb[k + 2], bb[k + 3], bw[k], bw[k + 1], bw[k + 2], bw[k + 3]));
            return map[v];
        }
        for (var i = 0; i + 2 < src.Length; i += 3)
        {
            var (x, y, z) = (src[i], src[i + 1], src[i + 2]);
            if (Math.Max(baseE[x].C, Math.Max(baseE[y].C, baseE[z].C)) < -band) continue;
            tris.Add(Take(x)); tris.Add(Take(y)); tris.Add(Take(z));
        }
        // ---- local subdivision near the cut (red-green, crack free) --------------------------------------------------
        for (var level = 0; level < o.Subdivide; level++)
        {
            var bandL = band / (1 << level);
            var split = new Dictionary<(int, int), int>();
            bool Near(int q) => Math.Abs(w.E[q].C) < bandL;
            for (var i = 0; i < tris.Count; i += 3)
                for (var k = 0; k < 3; k++)
                {
                    var (p0, p1) = (tris[i + k], tris[i + (k + 1) % 3]);
                    var key = p0 < p1 ? (p0, p1) : (p1, p0);
                    if (split.ContainsKey(key)) continue;
                    if ((Near(p0) && Near(p1)) || (w.E[p0].C >= 0) != (w.E[p1].C >= 0)) split[key] = -1;
                }
            if (split.Count == 0) break;
            // New midpoints, made in a fixed order (sorted keys) so the vertex order never depends on a hash order.
            var keys = split.Keys.OrderBy(k => k.Item1).ThenBy(k => k.Item2).ToList();
            var first = w.P.Count;
            foreach (var key in keys)
            {
                split[key] = w.P.Count;
                var (p0, p1) = key;
                var m = (w.P[p0] + w.P[p1]) * 0.5f;
                var nm = (w.N[p0] + w.N[p1]).Normalized();
                w.P.Add(m); w.N.Add(nm); w.D.Add((w.D[p0] + w.D[p1]) * 0.5f); w.R.Add([]); w.E.Add(default);
                w.Skin.Add(BlendSkin(w.Skin[p0], w.Skin[p1], 0.5f));
            }
            Parallel.For(first, w.P.Count, par, q =>
            {
                // The midpoint STAYS ON THE FACET it splits (no projection onto the smooth field): every layer is then a
                // parallel offset of the one faceted base, so a subdivided inner layer can never stand outside an outer
                // layer's unsubdivided chord there (spike run 1: projecting put the arming coat 0.006 through the hauberk
                // at LOD1, whose facets sag that much). Smoothness near a rim comes from the normals, which are blended.
                var pt = w.P[q];
                var key = keys[q - first];
                var rs = ConformalBase.Reread(b.Geo, b.Canon, w.R[key.Item1].Concat(w.R[key.Item2]), pt);
                w.R[q] = rs;
                w.E[q] = Eval(a, b, dist, o.CutLine, rs, drape);
            });
            var next = new List<int>(tris.Count * 2);
            for (var i = 0; i < tris.Count; i += 3)
            {
                int A = tris[i], B = tris[i + 1], C = tris[i + 2];
                int M(int x, int y) => split.TryGetValue(x < y ? (x, y) : (y, x), out var m) ? m : -1;
                int ab = M(A, B), bc = M(B, C), ca = M(C, A);
                var count = (ab >= 0 ? 1 : 0) + (bc >= 0 ? 1 : 0) + (ca >= 0 ? 1 : 0);
                void T(int x, int y, int z) { next.Add(x); next.Add(y); next.Add(z); }
                switch (count)
                {
                    case 0: T(A, B, C); break;
                    case 3: T(A, ab, ca); T(ab, B, bc); T(ca, bc, C); T(ab, bc, ca); break;
                    case 1:
                        if (ab >= 0) { T(A, ab, C); T(ab, B, C); }
                        else if (bc >= 0) { T(A, B, bc); T(A, bc, C); }
                        else { T(A, B, ca); T(ca, B, C); }
                        break;
                    default:
                        // Two split edges: the corner they share is cut off, and the quad left is split on its shorter diagonal.
                        if (ab < 0) { T(ca, bc, C); Quad(A, B, bc, ca); }
                        else if (bc < 0) { T(A, ab, ca); Quad(ab, B, C, ca); }
                        else { T(ab, B, bc); Quad(A, ab, bc, C); }
                        break;
                }
                void Quad(int q0, int q1, int q2, int q3)
                {
                    if ((w.P[q0] - w.P[q2]).LengthSquared() <= (w.P[q1] - w.P[q3]).LengthSquared()) { T(q0, q1, q2); T(q0, q2, q3); }
                    else { T(q0, q1, q3); T(q1, q2, q3); }
                }
            }
            tris = next;
        }
        // ---- the cut (marching triangles on c >= 0, cut points shared and bisected) --------------------------------
        var nw = w.P.Count;
        var outP = new List<Vector3>();
        var outN = new List<Vector3>();
        var outD = new List<Vector3>();
        var outT = new List<float>();
        var outU = new List<float>();
        var outC = new List<float>();
        var outH = new List<string>();
        var outR = new List<ConformalBase.Reading[]>();
        var outSkin = new List<(int, int, int, int, float, float, float, float)>();
        var outTris = new List<int>();
        var vmap = new int[nw];
        Array.Fill(vmap, -1);
        var cutAt = new Dictionary<(int, int), int>();
        var cutReading = new Dictionary<int, ConformalBase.Reading>();
        var segs = new List<(int A, int B, int Inside)>();
        int Keep(int q)
        {
            if (vmap[q] >= 0) return vmap[q];
            vmap[q] = outP.Count;
            var e = w.E[q];
            outP.Add(w.P[q]); outN.Add(w.N[q]); outD.Add(w.D[q]); outT.Add((float)e.T); outU.Add((float)e.U); outC.Add((float)e.C);
            outH.Add(e.H >= 0 && e.H < w.R[q].Length ? w.R[q][e.H].Part : "");
            outR.Add(w.R[q]);
            outSkin.Add(w.Skin[q]);
            return vmap[q];
        }
        int Cross(int qa, int qb)
        {
            var key = qa < qb ? (qa, qb) : (qb, qa);
            if (cutAt.TryGetValue(key, out var id)) return id;
            var (inQ, outQ) = w.E[key.Item1].C >= 0 ? (key.Item1, key.Item2) : (key.Item2, key.Item1);
            double lo = 0, hi = 1;     // 0 at the inside end, 1 at the outside end
            var parents = w.R[inQ].Concat(w.R[outQ]).ToArray();
            (double C, double T, double U, int H) e = w.E[inQ];
            ConformalBase.Reading[] rs = w.R[inQ];
            Vector3 P(double f) => w.P[inQ].Lerp(w.P[outQ], (float)f);
            // Start from the linear estimate, then bisect on the exact c.
            var ci = w.E[inQ].C;
            var co = w.E[outQ].C;
            var f0 = double.IsFinite(ci) && double.IsFinite(co) && ci - co > 1e-12 ? ci / (ci - co) : 0.5;
            for (var it = 0; it < o.CutSteps; it++)
            {
                var m = it == 0 ? Math.Clamp(f0, 0.02, 0.98) : (lo + hi) / 2;
                var rm = ConformalBase.Reread(b.Geo, b.Canon, parents, P(m));
                var em = Eval(a, b, dist, o.CutLine, rm, drape);
                if (em.C >= 0) { lo = m; e = em; rs = rm; } else hi = m;
            }
            var f = lo;
            var pos = P(f);
            var nrm = w.N[inQ].Lerp(w.N[outQ], (float)f).Normalized();
            id = outP.Count;
            outP.Add(pos); outN.Add(nrm); outD.Add(w.D[inQ].Lerp(w.D[outQ], (float)f)); outT.Add((float)e.T); outU.Add((float)e.U); outC.Add(0f);
            outH.Add(e.H >= 0 && e.H < rs.Length ? rs[e.H].Part : "");
            outR.Add(rs);
            outSkin.Add(BlendSkin(w.Skin[inQ], w.Skin[outQ], (float)f));
            if (e.H >= 0 && e.H < rs.Length) cutReading[id] = rs[e.H];
            cutAt[key] = id;
            return id;
        }
        for (var i = 0; i < tris.Count; i += 3)
        {
            int[] t = [tris[i], tris[i + 1], tris[i + 2]];
            var ins = t.Select(q => w.E[q].C >= 0).ToArray();
            if (ins.All(x => x)) { outTris.Add(Keep(t[0])); outTris.Add(Keep(t[1])); outTris.Add(Keep(t[2])); continue; }
            if (!ins.Any(x => x)) continue;
            var poly = new List<int>();
            var xs = new List<int>();
            var inside = -1;
            for (var k = 0; k < 3; k++)
            {
                var (qa, qb) = (t[k], t[(k + 1) % 3]);
                if (ins[k]) { poly.Add(Keep(qa)); inside = Keep(qa); }
                if (ins[k] != ins[(k + 1) % 3]) { var x = Cross(qa, qb); poly.Add(x); xs.Add(x); }
            }
            for (var k = 1; k + 1 < poly.Count; k++) { outTris.Add(poly[0]); outTris.Add(poly[k]); outTris.Add(poly[k + 1]); }
            if (xs.Count == 2) segs.Add((xs[0], xs[1], inside));
        }
        // ---- offset ------------------------------------------------------------------------------------------------
        var faceCount = outP.Count;
        for (var v = 0; v < faceCount; v++) outP[v] += outD[v] * outT[v];
        // ---- zero-area facets out: a cut point that bisection lands ON a kept corner (the crossing sits at the vertex
        // itself) leaves a triangle with no area; it draws nothing, so leaving it out moves no pixel, and it no
        // longer feeds a NaN normal to the INK and AO passes or a division by zero to a distance query (W1-fix).
        {
            var keptTris = new List<int>(outTris.Count);
            for (var i = 0; i + 2 < outTris.Count; i += 3)
            {
                var (x0, x1, x2) = (outTris[i], outTris[i + 1], outTris[i + 2]);
                if (x0 == x1 || x1 == x2 || x0 == x2) continue;
                if ((outP[x1] - outP[x0]).Cross(outP[x2] - outP[x0]).LengthSquared() < 1e-18f) continue;
                keptTris.Add(x0); keptTris.Add(x1); keptTris.Add(x2);
            }
            outTris = keptTris;
        }
        // ---- the rim: one crisp wall per cut segment, from the outer face down to the surface beneath ---------------
        var rimStart = outP.Count;
        foreach (var (sa, sb, inside) in segs)
        {
            var baseA = outP[sa] - outD[sa] * outT[sa];
            var baseB = outP[sb] - outD[sb] * outT[sb];
            var downA = baseA + outD[sa] * (float)Math.Max(0, outU[sa] - o.TuckPlan);
            var downB = baseB + outD[sb] * (float)Math.Max(0, outU[sb] - o.TuckPlan);
            // The wall faces away from the covered side: its normal is the segment crossed with the surface normal,
            // turned to point from the triangle's inside corner toward the cut.
            var seg = outP[sb] - outP[sa];
            var nAvg = (outN[sa] + outN[sb]).Normalized();
            var wallN = seg.Cross(nAvg).Normalized();
            var toCut = (outP[sa] + outP[sb]) * 0.5f - outP[inside];
            if (wallN.Dot(toCut) < 0) wallN = -wallN;
            var i0 = outP.Count;
            foreach (var (pt, src2) in new[] { (outP[sa], sa), (outP[sb], sb), (downB, sb), (downA, sa) })
            {
                outP.Add(pt); outN.Add(wallN); outD.Add(outD[src2]); outT.Add(outT[src2]); outU.Add(outU[src2]); outC.Add(0f); outH.Add(outH[src2]); outSkin.Add(outSkin[src2]);
                outR.Add(outR[src2]);
            }
            // Wind each wall triangle so its counter-clockwise normal agrees with wallN (the mesher's outward winding).
            void Tri(int x, int y, int z)
            {
                var cr = (outP[y] - outP[x]).Cross(outP[z] - outP[x]);
                if (cr.Dot(wallN) < 0) (y, z) = (z, y);
                outTris.Add(x); outTris.Add(y); outTris.Add(z);
            }
            Tri(i0, i0 + 1, i0 + 2);
            Tri(i0, i0 + 2, i0 + 3);
        }
        var bones = new int[outP.Count * 4];
        var weights = new float[outP.Count * 4];
        for (var v = 0; v < outP.Count; v++)
        {
            var s = outSkin[v];
            bones[v * 4] = s.Item1; bones[v * 4 + 1] = s.Item2; bones[v * 4 + 2] = s.Item3; bones[v * 4 + 3] = s.Item4;
            weights[v * 4] = s.Item5; weights[v * 4 + 1] = s.Item6; weights[v * 4 + 2] = s.Item7; weights[v * 4 + 3] = s.Item8;
        }
        if (outTris.Count == 0) notices.Add($"[conformal] {a.PieceId}: no triangle of the base level lies in its coverage; the level draws nothing for it");
        return new ConformalMesh
        {
            PieceId = a.PieceId, P = outP.ToArray(), N = outN.ToArray(), Tris = outTris.ToArray(), Bones = bones, Weights = weights,
            T = outT.ToArray(), Under = outU.ToArray(), C = outC.ToArray(), Host = outH.ToArray(), RimStart = rimStart,
            Cut = segs.Select(s => (s.A, s.B)).ToList(), CutReading = cutReading, Readings = outR.ToArray(), Offset = outD.ToArray(), Notices = notices, BuildMs = sw.Elapsed.TotalMilliseconds,
        };
    }

    /// <summary>Whether plan point <paramref name="p"/> lies deeper than <paramref name="inside"/> inside the bare surface of
    /// some loft or blob mesher part of the base (so the composed body hides it): a base vertex on a sheet that crosses into
    /// another part (<paramref name="detail"/>: the point is on a DETAIL sheet). Only a CROSSING hides: a DETAIL-sheet point
    /// inside any part, or a MASS-sheet point inside a DETAIL part; two MASS parts are one fused sheet whose surface stands
    /// outside both (a smooth union), so a mass point that reads inside a mass part is the layer geometry's small difference
    /// from the mesher's field. The gates read it to leave hidden points out of "the visible inner surface".</summary>
    internal static bool InsideBody(ConformalBase b, Vector3 p, double inside, bool detail)
    {
        foreach (var (id, d) in b.Geo.Parts)
        {
            if (d is not (LoftDef or BlobDef) || !b.Reach.Near(id, p)) continue;
            if (!detail && !b.DetailParts.Contains(id)) continue;
            var r = ConformalBase.On(b.Geo, b.Canon, id, p);
            var depth = d is BlobDef ? r.DSurf
                : Math.Max(r.DSurf, r.S < 0 ? -r.S * r.Length : r.S > 1 ? (r.S - 1) * r.Length : 0);
            if (depth < -inside) return true;
        }
        return false;
    }

    /// <summary>Two skin sets blended (1 - f, f), each joint's weights summed, the four largest kept and renormalised; ties
    /// by joint index, so the result never depends on the input order.</summary>
    internal static (int, int, int, int, float, float, float, float) BlendSkin((int, int, int, int, float, float, float, float) x,
                                                                                (int, int, int, int, float, float, float, float) y, float f)
    {
        var acc = new SortedDictionary<int, float>();
        void Add(int j, float wt) { if (wt > 0) acc[j] = acc.GetValueOrDefault(j) + wt; }
        Add(x.Item1, x.Item5 * (1 - f)); Add(x.Item2, x.Item6 * (1 - f)); Add(x.Item3, x.Item7 * (1 - f)); Add(x.Item4, x.Item8 * (1 - f));
        Add(y.Item1, y.Item5 * f); Add(y.Item2, y.Item6 * f); Add(y.Item3, y.Item7 * f); Add(y.Item4, y.Item8 * f);
        var top = acc.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key).Take(4).ToList();
        var sum = top.Sum(kv => kv.Value);
        if (sum <= 0) return x;
        while (top.Count < 4) top.Add(new KeyValuePair<int, float>(0, 0));
        return (top[0].Key, top[1].Key, top[2].Key, top[3].Key, top[0].Value / sum, top[1].Value / sum, top[2].Value / sum, top[3].Value / sum);
    }
}
