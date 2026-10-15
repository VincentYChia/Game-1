using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Game1.Core.Looks;

/// <summary>
/// THE FAR OUTLINE OF A MULTI-PART FEATURE (PEOPLE_AND_GEAR_BUILD_SPEC revision 4, 14.1.6, task LC6b; D109, D129, D175).
///
/// Why it exists. D109 keeps every part of a name feature at LOD2, and a loft at LOD2 costs its ring floor whatever its size:
/// seven rings of five vertices plus its caps, about 67 vertices for a crest spike that is two pixels at 40 tiles. A Versyn
/// with a frilled crest and plumed trailers draws 41 such spikes, so its bare body was 3,225 LOD2 vertices against 13.1's
/// body share of 1,000 (fact 176). Dropping the spikes would break the owner's tenet and the read ladder (the far rung IS the
/// spiked silhouette); keeping them all costs three times the share. The fix is the one a sculptor makes for a distant
/// statue: the N spikes that ride one joint become ONE low-ring loft that zigzags through their tips and down between them,
/// so the far silhouette keeps the points, sits on the roots, and costs one ring floor instead of N.
///
/// What this class is. A generic, engine-free BUILDER over the kit's own JSON: it reads a race piece's parts, finds the
/// multi-part features in them by shape alone (never by race or piece id), and returns the outline parts with the members
/// each one stands in for. It never runs at load: <see cref="Bake"/> writes its output into humanoid-kit.json as data (each
/// member gets D175's level mask <see cref="MemberLevels"/>, each outline the mask <see cref="OutlineLevels"/> and a prose
/// key "_of" naming its members), and FeatureOutlineTests fails when the baked text and the builder disagree. A new people
/// or a new feature is therefore data plus a re-bake, never code. A runtime caller (PieceBuilder, "Option R") can later
/// call <see cref="Plan"/> on a piece's parts instead of reading the baked parts; the output is the same JSON.
///
/// The rules (each one generic):
/// <list type="bullet">
/// <item>A SPOKE is a two-point loft flagged lod2 whose profile tapers to its end (a spine, plume, plate or crown blade). Spokes
///   that ride the same joint with the same swatch, their roots chained within <see cref="ClusterGap"/>, are one feature:
///   one joint, so the outline is rigid exactly as its members are and never floats off them in a pose; chained roots, so
///   two features on one joint (a beak and the horns behind it) are never joined by a spar across the head.</item>
/// <item>A spoke that stands alone gets a LOD2 twin seated in the body with flat caps (37 vertices instead of 47-67); a
///   feature of more than <see cref="RunSpokes"/> spokes is cut into runs along its order, one outline each.</item>
/// <item>A group of two or more spokes is ordered round the best-fit plane of its points (the widest angular gap opens the
///   order), and up to <see cref="MaxTips"/> of its tips are kept as the outline's points, the first and last always (the
///   group's extent) and the others evenly between. Four is what LOD2 can draw: a loft there has 7 rings (spec 3.2's floor of
///   6 segments), one ring per tip and per valley of a T-V-T-V-T-V-T zigzag. Every member is still STOOD IN FOR (its extent
///   is inside the fan the kept tips span), and LOD0 and LOD1 draw every member as authored.</item>
/// <item>Between two kept tips the path dips to a VALLEY at the midpoint of the two spokes' roots, so the outline is seated
///   on the body exactly where its members are. Every tip-valley-tip pair is given the same path length (the longest pair's;
///   a shorter pair's valley is pushed on past its roots into the body, never lifted off them), which puts the tips at equal
///   arc fractions, the very fractions LOD2's 7 rings sit at: no point is cut by a ring falling beside it.</item>
/// <item>A group whose spokes CONVERGE on one tip (the Solteria veil's fronds) is the mirror case: the path runs from the
///   outermost frond's root to the shared tip and back to the other outermost root, so both outer roots and the tip are
///   points of the outline and the fronds between are inside it.</item>
/// <item>A MEMBRANE of three or more spars from one root (a veil sheet) gets a two-spar twin through its outer spars: the
///   sheet's extent at a third of its vertices.</item>
/// <item>The outline paints as its members paint: a member's gradient along its own length (root to tip) is laid along each
///   leg of the outline, so a skin-rooted, accent-tipped spike stays accent at the outline's points.</item>
/// </list>
/// Deterministic: no clock, no RNG, fixed iteration counts, invariant number text rounded to 4 decimals as the kit writes it.
/// </summary>
public static class FeatureOutline
{
    /// <summary>D175's mask a stood-in member carries: every level but LOD2 (LOD-H, LOD-V, LOD0 and LOD1 draw it as authored).</summary>
    public const string MemberLevels = "hv01";

    /// <summary>D175's mask an outline carries: LOD2 alone.</summary>
    public const string OutlineLevels = "2";

    /// <summary>The levels of an outline that loses no point of its feature's silhouette (a sheet's two-spar twin keeps the
    /// sheet's extent; converging fronds keep every outer root and the shared tip): LOD1 and LOD2, its members then carry
    /// <see cref="NearMemberLevels"/>. A veiled Solteria was 4,395 vertices at LOD1 against the look budget's 4,000; with its
    /// veil drawn this way from LOD1 it is under it. A zigzag that keeps four of six tips stays LOD2-only (D109's LOD1 rows).</summary>
    public const string WholeLevels = "12";

    /// <summary>The mask of a member whose outline carries <see cref="WholeLevels"/>: LOD-H, LOD-V and LOD0.</summary>
    public const string NearMemberLevels = "hv0";

    /// <summary>A member's mask for an outline's levels: every level of "hv012" the outline does not draw.</summary>
    public static string MemberMaskFor(string outlineLevels) => new("hv012".Where(c => !outlineLevels.Contains(c)).ToArray());

    /// <summary>True for a mask the bake writes on members (so planning a baked piece reads them as unmasked).</summary>
    private static bool BakedMemberMask(string mask) => mask == MemberLevels || mask == NearMemberLevels;

    /// <summary>The id prefix of every outline part (the bake's own parts; <see cref="Unbake"/> removes exactly these).</summary>
    public const string IdPrefix = "outline.";

    /// <summary>The prose key that lists, on an outline part, the indices (in its piece's parts) of the members it stands in for.
    /// Prose ("_") keys are silent to the kit's strict reader and stripped before the species parser, so the list is data for
    /// the tests (D109's presence row) and costs the engine nothing.</summary>
    public const string MembersKey = "_of";

    /// <summary>The most tips one outline keeps: a LOD2 loft has 7 rings (spec 3.2: at least 6 segments), and a zigzag of k tips
    /// has 2k - 1 points, so 4 tips is the most whose every tip and valley owns a ring.</summary>
    public const int MaxTips = 4;

    /// <summary>The longest zigzag (plan units) still meshed on LOD2's 7-ring floor: the rings are spaced max(0.02, 1.4 cell)
    /// for a DETAIL loft and the races' LOD2 cell is 0.104-0.114 (the bare-race lattice), so a path over 6 x 0.146 = 0.87
    /// would get more rings than points and the rings would fall between them. 0.80 keeps a margin; a group whose legs are
    /// too long for k tips keeps fewer (its first and last always). FeatureOutlineMeshTests measures the real rings.</summary>
    public const double MaxPathLength = 0.80;

    /// <summary>One outline: the member part indices it stands in for (in its piece's parts), the indices of the members whose
    /// tips it keeps as points (a subset, in path order), and the part itself (kit JSON, ready to append).</summary>
    public sealed record Outline(IReadOnlyList<int> Members, IReadOnlyList<int> Tips, JsonObject Part);

    // ==================================================================================================================
    // The builder
    // ==================================================================================================================

    /// <summary>
    /// The outlines of one race piece, from its parts as authored (a baked piece's outline parts and member masks are
    /// ignored, so planning a baked piece gives the same answer as planning its unbaked text). Empty when the piece has no
    /// multi-part feature. Outline ids are numbered in the order the groups first appear in the parts.
    /// </summary>
    public static IReadOnlyList<Outline> Plan(JsonObject piece)
    {
        ArgumentNullException.ThrowIfNull(piece);
        if (piece["parts"] is not JsonArray parts) return Array.Empty<Outline>();
        var groups = new List<(string Key, List<int> Members)>();
        var membranes = new List<int>();
        for (var i = 0; i < parts.Count; i++)
        {
            if (parts[i] is not JsonObject q || IsOutline(q)) continue;
            if (Spoke(q) is not null)
            {
                var key = $"{Str(q, "rides")}|{Str(q, "swatch")}";
                var g = groups.FirstOrDefault(x => x.Key == key);
                if (g.Members is null) groups.Add((key, new List<int> { i }));
                else g.Members.Add(i);
            }
            else if (SheetFan(q)) membranes.Add(i);
        }
        var made = new List<(int First, Func<int, Outline> Make)>();
        foreach (var (_, members) in groups)
            foreach (var cluster in Clusters(parts, members))
            {
                if (cluster.Length == 1) { made.Add((cluster[0], n => SingleTwin(parts, cluster[0], n))); continue; }
                if (Converging(parts, cluster)) { made.Add((cluster[0], n => SpokeOutline(parts, cluster, n))); continue; }
                foreach (var run in Runs(parts, cluster)) made.Add((run[0], n => SpokeOutline(parts, run, n)));
            }
        foreach (var i in membranes) made.Add((i, n => SheetTwin(parts, i, n)));
        return made.OrderBy(x => x.First).Select((x, n) => x.Make(n)).ToArray();
    }

    /// <summary>The most spokes one zigzag outline stands in for. A longer feature (a nine-spine crest, a seven-spike crown)
    /// is cut, in its own angular order, into ceil(n / 6) runs of as near equal size as can be, one outline each (each run
    /// keeps up to <see cref="MaxTips"/> tips, fewer where its zigzag would outgrow <see cref="MaxPathLength"/>), so a crown
    /// keeps its sunburst instead of three points. Six, not four, because each outline costs LOD2's ring floor (37 vertices):
    /// at four a plumed, frilled Versyn would need 1,093 vertices against its 1,000 body share (D129), at six it needs 922.</summary>
    public const int RunSpokes = 6;

    /// <summary>The largest gap (plan units) between neighbouring roots of one feature: spokes on one joint whose roots chain
    /// together at most this far apart are one feature (a crest row at 0.02-0.035, a fan from one root); a spoke rooted
    /// further from all of them is another feature on the same joint (a Nerrus visor's beak against its horns, 0.09 apart; a
    /// circlet's two rear spikes against its front sunburst, 0.075), which one zigzag would join by a spar across the head.</summary>
    public const double ClusterGap = 0.05;

    /// <summary>A joint group split into features by single-linkage on the spoke ends (<see cref="ClusterGap"/>): two spokes
    /// are linked when their roots are that close (a row, a fan) or their tips are (fronds converging on one point), each
    /// feature in part order, the features in the order of their first part.</summary>
    private static IEnumerable<int[]> Clusters(JsonArray parts, List<int> members)
    {
        var sp = members.Select(i => Spoke((JsonObject)parts[i]!)!.Value).ToArray();
        var label = Enumerable.Range(0, members.Count).ToArray();
        int Find(int x) { while (label[x] != x) x = label[x] = label[label[x]]; return x; }
        for (var a = 0; a < members.Count; a++)
            for (var b = a + 1; b < members.Count; b++)
                if ((sp[a].Root - sp[b].Root).Length <= ClusterGap || (sp[a].Tip - sp[b].Tip).Length <= ClusterGap)
                {
                    int ra = Find(a), rb = Find(b);
                    if (ra != rb) label[Math.Max(ra, rb)] = Math.Min(ra, rb);
                }
        return Enumerable.Range(0, members.Count).GroupBy(Find).OrderBy(g => g.Min())
                         .Select(g => g.OrderBy(i => i).Select(i => members[i]).ToArray());
    }

    /// <summary>True for a part the bake wrote (an outline), never planned as a member.</summary>
    public static bool IsOutline(JsonObject part)
        => part["id"] is JsonValue v && v.TryGetValue<string>(out var id) && id.StartsWith(IdPrefix, StringComparison.Ordinal);

    /// <summary>A spoke's root, tip and radii (max of a and b at its first and last profile key), or null when the part is not
    /// a spoke: a loft, exactly two control points, flagged lod2, its profile not widening to the end, no bone, and no level
    /// mask of its own other than the bake's (an authored mask is the author's decision, not ours to override).</summary>
    private static (V Root, V Tip, double R0, double R1)? Spoke(JsonObject q)
    {
        if (Str(q, "kind") != "loft" || q["bone"] is not null || !Flag(q, "lod2")) return null;
        if (q["lods"] is JsonValue lv && !BakedMemberMask(lv.GetValue<string>())) return null;
        if (q["ctrl"] is not JsonArray c || c.Count != 2 || q["prof"] is not JsonArray prof || prof.Count == 0) return null;
        // Only literal geometry is planned: a control point placed by a seat or an expression is resolved by the engine's
        // builder at build time, which a bake of the kit text cannot see, so such a part is never a member.
        if (TryVec(c[0]) is not { } root || TryVec(c[1]) is not { } tip || TryRadius(prof[0]) is not { } r0 || TryRadius(prof[^1]) is not { } r1)
            return null;
        if (!(r1 <= r0)) return null;
        return (root, tip, r0, r1);
    }

    /// <summary>A membrane flagged lod2 with three or more spars that all leave one root: a sheet fan (the veil).</summary>
    private static bool SheetFan(JsonObject q)
    {
        if (Str(q, "kind") != "membrane" || !Flag(q, "lod2")) return false;
        if (q["lods"] is JsonValue lv && !BakedMemberMask(lv.GetValue<string>())) return false;
        if (q["spars"] is not JsonArray spars || spars.Count < 3) return false;
        if (spars.Any(sp => sp is not JsonArray a || a.Count < 2 || a.Any(pt => TryVec(pt) is null))) return false;
        var roots = spars.Select(sp => TryVec(((JsonArray)sp!)[0])!.Value).ToArray();
        return roots.All(r => (r - roots[0]).Length < 1e-4);
    }

    /// <summary>True when a feature's spokes converge on one tip and fan out at their roots (the veil's fronds).</summary>
    private static bool Converging(JsonArray parts, int[] members)
    {
        var s = members.Select(i => Spoke((JsonObject)parts[i]!)!.Value).ToArray();
        return MaxPairDistance(s.Select(x => x.Tip).ToArray()) < 0.25 * MaxPairDistance(s.Select(x => x.Root).ToArray());
    }

    /// <summary>A feature cut into ceil(n / <see cref="RunSpokes"/>) contiguous runs of its angular order (sizes differing by
    /// at most one, the larger first), each run's members in part order.</summary>
    private static IEnumerable<int[]> Runs(JsonArray parts, int[] members)
    {
        var s = members.Select(i => Spoke((JsonObject)parts[i]!)!.Value).ToArray();
        var normal = PlaneNormal(s.SelectMany(x => new[] { x.Root, x.Tip }).ToArray());
        var order = AngularOrder(s.Select(x => x.Tip).ToArray(), Mean(s.Select(x => x.Root).ToArray()), normal);
        var runs = (members.Length + RunSpokes - 1) / RunSpokes;
        var at = 0;
        for (var r = 0; r < runs; r++)
        {
            var size = members.Length / runs + (r < members.Length % runs ? 1 : 0);
            yield return order.Skip(at).Take(size).Select(k => members[k]).OrderBy(i => i).ToArray();
            at += size;
        }
    }

    /// <summary>
    /// A spoke that stands alone (a neck spine, a crown's rear spike, a beak): its LOD2 twin is the same spoke from its root,
    /// pushed <see cref="SeatDepth"/> into the body, to its tip, with flat caps. A round or point cap costs four or two more
    /// rings at LOD2 (67 or 47 vertices against the ring floor's 37) for an end that is buried or already a point.
    /// </summary>
    private static Outline SingleTwin(JsonArray parts, int i, int n)
    {
        var q = (JsonObject)parts[i]!;
        var sp = Spoke(q)!.Value;
        var root = sp.Root + (sp.Root - sp.Tip).Unit() * SeatDepth;
        var cum = new[] { 0.0, (sp.Tip - root).Length };
        var part = new JsonObject
        {
            ["id"] = $"{IdPrefix}{n.ToString(CultureInfo.InvariantCulture)}",
            ["kind"] = "loft",
            ["ctrl"] = new JsonArray(root.Json(), sp.Tip.Json()),
            ["prof"] = new JsonArray(new JsonArray(Num(0), Num(sp.R0), Num(sp.R0)), new JsonArray(Num(1), Num(sp.R1), Num(sp.R1))),
            ["caps"] = new JsonArray("flat", "flat"),
        };
        if (q["rides"] is { } rides) part["rides"] = rides.DeepClone();
        if (q["swatch"] is { } sw) part["swatch"] = sw.DeepClone();
        if (LegGradient(q, cum, cum[1], new[] { 0.0, 1.0 }) is { } regions) part["regions"] = regions;
        part["lod2"] = true;
        part["lods"] = OutlineLevels;
        part[MembersKey] = new JsonArray(JsonValue.Create(i));
        return new Outline(new[] { i }, new[] { i }, part);
    }

    private static Outline SpokeOutline(JsonArray parts, int[] members, int n)
    {
        var first = (JsonObject)parts[members[0]]!;
        var s = members.Select(i => Spoke((JsonObject)parts[i]!)!.Value).ToArray();
        var allPts = s.SelectMany(x => new[] { x.Root, x.Tip }).ToArray();
        var normal = PlaneNormal(allPts);
        var tipSpread = MaxPairDistance(s.Select(x => x.Tip).ToArray());
        var rootSpread = MaxPairDistance(s.Select(x => x.Root).ToArray());
        // Converging fronds share one tip and fan out at the roots: the mirror case (see the class summary).
        var converging = tipSpread < 0.25 * rootSpread;
        var hub = Mean((converging ? s.Select(x => x.Tip) : s.Select(x => x.Root)).ToArray());
        var spokesEnd = converging ? s.Select(x => x.Root).ToArray() : s.Select(x => x.Tip).ToArray();
        var order = AngularOrder(spokesEnd, hub, normal);

        var ctrl = new List<V>();
        var keys = new List<(double A, double B, double MemberS)>();   // section half-axes and the member's own s there (0 root, 1 tip)
        List<int> kept;
        if (converging)
        {
            // root, tip, root: the outermost fronds (the first and last round the shared tip), the others lying between them.
            // Their roots are points of the path, the shared tip is passed once.
            kept = new List<int> { order[0], order[^1] };
            var tip = Mean(s.Select(x => x.Tip).ToArray());
            var r1 = s.Max(x => x.R1);
            for (var j = 0; j < kept.Count; j++)
            {
                if (j > 0) { ctrl.Add(tip); keys.Add((r1, r1, 1.0)); }
                var sp = s[kept[j]];
                ctrl.Add(sp.Root); keys.Add((sp.R0, sp.R0, 0.0));
            }
        }
        else
        {
            kept = KeptTips(order, s);
            var pair = PairPath(kept, s);
            for (var j = 0; j < kept.Count; j++)
            {
                var a = s[kept[j]];
                ctrl.Add(a.Tip); keys.Add((a.R1, a.R1, 1.0));
                if (j == kept.Count - 1) break;
                var b = s[kept[j + 1]];
                ctrl.Add(Valley(a.Tip, b.Tip, Seat(a, b), pair));
            }
            // The valley sections: round, as the members are, and as bold as the turn allows. At a valley the path turns by
            // nearly half a circle, and the mesher's curvature guard (spec 3.2) shrinks any ring whose radius times the
            // discrete curvature (turn angle over the mean of its two segments) passes 0.9, with a notice; so each valley is
            // given 0.6 of that bound (the rings sit on the path's points, so the bound is computed from them), never less
            // than the members' own root radius. A bolder base is what the far silhouette needs: at 40-80 tiles the
            // members' packed roots read as one band on the body's edge, and a valley at their own thin radius would not.
            for (var j = 1; j < ctrl.Count; j += 2)
            {
                var r0 = Math.Max(s[kept[(j - 1) / 2]].R0, s[kept[(j + 1) / 2]].R0);
                var d1 = ctrl[j] - ctrl[j - 1];
                var d2 = ctrl[j + 1] - ctrl[j];
                var turn = Math.Atan2(d1.Cross(d2).Length, d1.Dot(d2));
                var kappa = turn / (0.5 * (d1.Length + d2.Length));
                var bold = kappa > 1e-9 ? 0.6 * 0.9 / kappa : r0 * ValleyBoldMax;
                var r = Math.Clamp(bold, r0, r0 * ValleyBoldMax);
                keys.Insert(j, (r, r, 0.0));
            }
        }

        // Arc-length stand-in: the chord fractions of the path's points (equal legs make them the ring fractions).
        var cum = new double[ctrl.Count];
        for (var j = 1; j < ctrl.Count; j++) cum[j] = cum[j - 1] + (ctrl[j] - ctrl[j - 1]).Length;
        var total = cum[^1] > 0 ? cum[^1] : 1.0;
        var prof = new JsonArray();
        for (var j = 0; j < ctrl.Count; j++)
            prof.Add(new JsonArray(Num(cum[j] / total), Num(keys[j].A), Num(keys[j].B)));

        var part = new JsonObject
        {
            ["id"] = $"{IdPrefix}{n.ToString(CultureInfo.InvariantCulture)}",
            ["kind"] = "loft",
            ["ctrl"] = new JsonArray(ctrl.Select(p => (JsonNode)p.Json()).ToArray()),
            ["prof"] = prof,
            // Flat caps: the path ends at a tip whose ring is already a point (the member's tip radius), so a cap would only
            // add rings past the tip.
            ["caps"] = new JsonArray("flat", "flat"),
        };
        if (first["rides"] is { } rides) part["rides"] = rides.DeepClone();
        if (first["swatch"] is { } sw) part["swatch"] = sw.DeepClone();
        if (LegGradient(first, cum, total, keys.Select(k => k.MemberS).ToArray()) is { } regions) part["regions"] = regions;
        part["lod2"] = true;
        part["lods"] = converging ? WholeLevels : OutlineLevels;
        part[MembersKey] = new JsonArray(members.Select(i => (JsonNode)JsonValue.Create(i)).ToArray());
        return new Outline(members, kept.Select(k => members[k]).ToArray(), part);
    }

    /// <summary>The tips an outline keeps, in path order: all of them up to <see cref="MaxTips"/>, else the first, the last and
    /// evenly spaced ones between; fewer when the zigzag through them would outgrow LOD2's 7-ring floor.</summary>
    private static List<int> KeptTips(int[] order, (V Root, V Tip, double R0, double R1)[] s)
    {
        for (var k = Math.Min(MaxTips, order.Length); k >= 2; k--)
        {
            var pick = Enumerable.Range(0, k).Select(j => order[(int)Math.Round(j * (order.Length - 1) / (double)(k - 1), MidpointRounding.AwayFromZero)]).ToList();
            if ((k - 1) * PairPath(pick, s) <= MaxPathLength) return pick;
        }
        return new List<int> { order[0], order[^1] };
    }

    /// <summary>The one path length every tip-to-tip pair of a zigzag shares (tip, valley, next tip): the longest pair's
    /// path through its own roots' midpoint, so that pair's valley sits exactly on its roots and every other pair's valley
    /// lies at or below its roots (seated, never floating). Equal pair paths put the kept tips at equal arc fractions of the
    /// outline (0, 1/3, 2/3, 1 for four tips), which are exactly LOD2's ring fractions: no point is cut.</summary>
    private static double PairPath(IReadOnlyList<int> kept, (V Root, V Tip, double R0, double R1)[] s)
    {
        var best = 0.0;
        for (var j = 0; j + 1 < kept.Count; j++)
        {
            var a = s[kept[j]];
            var b = s[kept[j + 1]];
            var m = Seat(a, b);
            best = Math.Max(best, (a.Tip - m).Length + (b.Tip - m).Length);
        }
        return best;
    }

    /// <summary>How far (plan units) a valley is seated below its members' roots: half of LOD2's cell (0.104-0.114 on the
    /// races). The LOD2 body is the MASS field meshed on that lattice, whose surface stands up to half a cell inside the
    /// LOD0 surface the roots were authored on (a head at LOD2 is visibly narrower), so a valley exactly on the authored
    /// roots would leave the outline standing on air at LOD2. Seated this deep, every valley is inside the LOD2 body.</summary>
    public const double SeatDepth = 0.05;

    /// <summary>The most a valley's radius is lifted over its members' root radius (see the valley sections in the builder).</summary>
    public const double ValleyBoldMax = 2.5;

    /// <summary>Where a valley wants to be: the two roots' midpoint, moved <see cref="SeatDepth"/> on, away from the two tips
    /// (into the body the members stand on).</summary>
    private static V Seat((V Root, V Tip, double R0, double R1) a, (V Root, V Tip, double R0, double R1) b)
    {
        var m = Mid(a.Root, b.Root);
        var away = (m - Mid(a.Tip, b.Tip)).Unit();
        return m + away * SeatDepth;
    }

    /// <summary>The valley between two tips for a pair path of <paramref name="path"/>: the roots' midpoint
    /// <paramref name="ideal"/> when its own path is already that long, else the point beyond it (away from the tips, into the
    /// body) where the path tip-valley-tip is exactly that long, found by a fixed 60-step bisection (deterministic).</summary>
    private static V Valley(V a, V b, V ideal, double path)
    {
        double Len(V v) => (a - v).Length + (b - v).Length;
        if (Len(ideal) >= path - 1e-12) return ideal;
        var away = (ideal - Mid(a, b)).Unit();
        if (away.Length < 0.5) away = (b - a).AnyPerpendicular();
        double lo = 0, hi = path;
        for (var it = 0; it < 60; it++)
        {
            var t = 0.5 * (lo + hi);
            if (Len(ideal + away * t) < path) lo = t; else hi = t;
        }
        return ideal + away * (0.5 * (lo + hi));
    }

    /// <summary>The members' gradient along their own length (root s=0 to tip s=1), laid along each leg of the outline: a
    /// leg from a valley (member s 0) to a tip (member s 1) carries the member's stops scaled into its span, and a leg from a
    /// tip down to a valley carries them reversed. Null when the members carry no gradient along s.</summary>
    private static JsonArray? LegGradient(JsonObject member, double[] cum, double total, double[] memberS)
    {
        if (member["regions"] is not JsonArray regs || regs.Count != 1 || regs[0] is not JsonObject g) return null;
        if (Str(g, "kind") != "gradient" || Str(g, "axis") != "s" || g["stops"] is not JsonArray stops || stops.Count == 0) return null;
        var src = stops.Select(x => (S: ((JsonArray)x!)[0]!.GetValue<double>(), Sw: ((JsonArray)x!)[1]!.GetValue<string>())).ToArray();
        // The member's swatch at its own s: the stop at or below it, as a gradient's ends hold (before the first stop the first
        // swatch, after the last the last).
        var outStops = new List<(double S, string Sw)>();
        for (var j = 0; j + 1 < cum.Length; j++)
        {
            double s0 = cum[j] / total, s1 = cum[j + 1] / total;
            double m0 = memberS[j], m1 = memberS[j + 1];
            foreach (var st in m1 >= m0 ? src : src.Reverse())
            {
                var t = Math.Abs(m1 - m0) < 1e-12 ? 0 : (st.S - m0) / (m1 - m0);
                if (t < -1e-9 || t > 1 + 1e-9) continue;
                outStops.Add((s0 + (s1 - s0) * Math.Clamp(t, 0, 1), st.Sw));
            }
        }
        var arr = new JsonArray();
        var last = double.NegativeInfinity;
        foreach (var (s, sw) in outStops)
        {
            var r = Round(s);
            if (r < last) r = last;   // a stop never steps back (rounding of two stops a hair apart)
            last = r;
            arr.Add(new JsonArray(Num(r), sw));
        }
        if (arr.Count == 0) return null;
        return new JsonArray(new JsonObject { ["kind"] = "gradient", ["axis"] = "s", ["stops"] = arr });
    }

    private static Outline SheetTwin(JsonArray parts, int i, int n)
    {
        var q = (JsonObject)parts[i]!;
        var spars = (JsonArray)q["spars"]!;
        var part = new JsonObject
        {
            ["id"] = $"{IdPrefix}{n.ToString(CultureInfo.InvariantCulture)}",
            ["kind"] = "membrane",
            ["spars"] = new JsonArray(spars[0]!.DeepClone(), spars[^1]!.DeepClone()),
        };
        foreach (var key in new[] { "thickness", "sag", "rides", "swatch", "regions" })
            if (q[key] is { } v) part[key] = v.DeepClone();
        part["lod2"] = true;
        part["lods"] = WholeLevels;
        part[MembersKey] = new JsonArray(JsonValue.Create(i));
        return new Outline(new[] { i }, new[] { i }, part);
    }

    // ---- geometry helpers ----------------------------------------------------------------------------------------------

    /// <summary>The order of points round a hub in a plane (angles about the plane normal), opened at the widest gap so the
    /// order runs along the feature, not across its seam.</summary>
    private static int[] AngularOrder(V[] pts, V hub, V normal)
    {
        var e1 = Enumerable.Range(0, pts.Length).Select(i => pts[i] - hub).Select(d => d - normal * d.Dot(normal))
                           .FirstOrDefault(d => d.Length > 1e-9);
        if (e1.Length <= 1e-9) return Enumerable.Range(0, pts.Length).ToArray();
        e1 = e1.Unit();
        var e2 = normal.Cross(e1);
        var ang = pts.Select(p => { var d = p - hub; var a = Math.Atan2(d.Dot(e2), d.Dot(e1)); return a < 0 ? a + 2 * Math.PI : a; }).ToArray();
        var order = Enumerable.Range(0, pts.Length).OrderBy(i => ang[i]).ThenBy(i => i).ToArray();
        var widest = 0;
        var best = -1.0;
        for (var j = 0; j < order.Length; j++)
        {
            var gap = ang[order[(j + 1) % order.Length]] - ang[order[j]];
            if (gap < 0) gap += 2 * Math.PI;
            if (gap > best + 1e-12) { best = gap; widest = j; }
        }
        var start = (widest + 1) % order.Length;
        return order.Skip(start).Concat(order.Take(start)).ToArray();
    }

    /// <summary>The best-fit plane normal of a point set: the least-variance direction, by a fixed 200 steps of power
    /// iteration on (trace I - C) from a fixed start, turned to a fixed hemisphere (+Z, then +Y, then +X) so the answer is
    /// one vector, not two.</summary>
    private static V PlaneNormal(V[] pts)
    {
        var c = Mean(pts);
        var m = new double[3, 3];
        foreach (var p in pts)
        {
            var d = p - c;
            var a = new[] { d.X, d.Y, d.Z };
            for (var i = 0; i < 3; i++) for (var j = 0; j < 3; j++) m[i, j] += a[i] * a[j];
        }
        var tr = m[0, 0] + m[1, 1] + m[2, 2] + 1e-9;
        var v = new V(0.3, 0.5, 0.8).Unit();
        for (var it = 0; it < 200; it++)
        {
            var w = new V(tr * v.X - (m[0, 0] * v.X + m[0, 1] * v.Y + m[0, 2] * v.Z),
                          tr * v.Y - (m[1, 0] * v.X + m[1, 1] * v.Y + m[1, 2] * v.Z),
                          tr * v.Z - (m[2, 0] * v.X + m[2, 1] * v.Y + m[2, 2] * v.Z));
            if (w.Length < 1e-15) break;
            v = w.Unit();
        }
        if (Math.Abs(v.Z) > 1e-6 ? v.Z < 0 : Math.Abs(v.Y) > 1e-6 ? v.Y < 0 : v.X < 0) v = v * -1;
        return v;
    }

    private static double MaxPairDistance(V[] p)
    {
        var best = 0.0;
        for (var i = 0; i < p.Length; i++) for (var j = i + 1; j < p.Length; j++) best = Math.Max(best, (p[i] - p[j]).Length);
        return best;
    }

    private static V Mean(V[] p) => p.Aggregate(new V(0, 0, 0), (a, b) => a + b) * (1.0 / Math.Max(1, p.Length));
    private static V Mid(V a, V b) => (a + b) * 0.5;

    private static string Str(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
    private static bool Flag(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
    private static double? TryNum(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) ? d : null;
    private static double? TryRadius(JsonNode? key)
        => key is JsonArray k && k.Count >= 2 && TryNum(k[1]) is { } a ? Math.Max(a, k.Count > 2 && TryNum(k[2]) is { } b ? b : a) : null;
    private static V? TryVec(JsonNode? n)
        => n is JsonArray a && a.Count == 3 && TryNum(a[0]) is { } x && TryNum(a[1]) is { } y && TryNum(a[2]) is { } z ? new V(x, y, z) : null;

    /// <summary>A kit number: rounded to 4 decimals (the kit's own precision), never "-0".</summary>
    private static double Round(double x) => Math.Round(x, 4, MidpointRounding.AwayFromZero) + 0.0;
    private static JsonNode Num(double x) => JsonValue.Create(Round(x));

    private readonly record struct V(double X, double Y, double Z)
    {
        public static V operator +(V a, V b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static V operator -(V a, V b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static V operator *(V a, double s) => new(a.X * s, a.Y * s, a.Z * s);
        public double Dot(V b) => X * b.X + Y * b.Y + Z * b.Z;
        public V Cross(V b) => new(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
        public double Length => Math.Sqrt(Dot(this));
        public V Unit() { var l = Length; return l > 1e-15 ? this * (1.0 / l) : new V(0, 0, 0); }
        public V AnyPerpendicular() => Math.Abs(X) < 0.9 ? Cross(new V(1, 0, 0)).Unit() : Cross(new V(0, 1, 0)).Unit();
        public JsonArray Json() => new(Num(X), Num(Y), Num(Z));
    }

    // ==================================================================================================================
    // The bake (text in, text out: the kit is hand-formatted, so only the touched parts' text changes)
    // ==================================================================================================================

    /// <summary>
    /// humanoid-kit.json's text with every race piece's outlines baked: the bake's previous output removed (<see cref="Unbake"/>),
    /// then each member part gets its mask (<c>, "lods": "hv01"</c>, the complement of its outline's levels) before its closing brace and each outline is appended to its piece's
    /// parts as one line at the parts' own indentation. Every other byte of the text is kept, so the hand formatting and the
    /// number text the kit's own checks read (ShippedKitCarriesTheSchemaAndG) never move. Idempotent: Bake(Bake(t)) == Bake(t).
    /// </summary>
    public static string Bake(string kitText)
    {
        ArgumentNullException.ThrowIfNull(kitText);
        var text = Unbake(kitText);
        var root = JsonNode.Parse(text)!.AsObject();
        var tree = Span.Parse(text);
        var pieceSpans = tree.Get("pieces")!.Items;
        var pieces = root["pieces"]!.AsArray();
        var edits = new List<(int At, int Remove, string Insert)>();
        for (var p = 0; p < pieces.Count; p++)
        {
            if (pieces[p] is not JsonObject piece || piece["race"] is null) continue;
            var outlines = Plan(piece);
            if (outlines.Count == 0) continue;
            var partSpans = pieceSpans[p].Get("parts")!.Items;
            foreach (var o in outlines)
                foreach (var m in o.Members)
                {
                    var ps = partSpans[m];
                    var close = ps.End - 1;              // the part's closing brace
                    var at = close;
                    while (at > ps.Start && char.IsWhiteSpace(text[at - 1])) at--;
                    edits.Add((at, 0, $", \"lods\": \"{MemberMaskFor((string)o.Part["lods"]!)}\""));
                }
            var lastPart = partSpans[^1];
            var lineStart = text.LastIndexOf('\n', lastPart.Start) + 1;
            var indent = text[lineStart..lastPart.Start];
            var sb = new StringBuilder();
            foreach (var o in outlines) sb.Append(",\n").Append(indent).Append(Line(o.Part));
            edits.Add((lastPart.End, 0, sb.ToString()));
        }
        return Apply(text, edits);
    }

    /// <summary>The kit text with the bake's output removed: every outline part (and the comma and line break before it) and
    /// every member mask (<c>, "lods": "hv01"</c>, or "hv0" under a LOD1-and-LOD2 outline) on a part an outline names in its "_of". The inverse of <see cref="Bake"/> on
    /// any text Bake wrote; a text with no outline comes back byte for byte.</summary>
    public static string Unbake(string kitText)
    {
        ArgumentNullException.ThrowIfNull(kitText);
        var root = JsonNode.Parse(kitText)!.AsObject();
        if (root["pieces"] is not JsonArray pieces) return kitText;
        var tree = Span.Parse(kitText);
        var pieceSpans = tree.Get("pieces")!.Items;
        var edits = new List<(int At, int Remove, string Insert)>();
        for (var p = 0; p < pieces.Count; p++)
        {
            if (pieces[p] is not JsonObject piece || piece["parts"] is not JsonArray parts) continue;
            var partSpans = pieceSpans[p].Get("parts")!.Items;
            var members = new SortedDictionary<int, string>();
            for (var i = 0; i < parts.Count; i++)
            {
                if (parts[i] is not JsonObject q || !IsOutline(q)) continue;
                if (q[MembersKey] is JsonArray of)
                    foreach (var m in of) members[m!.GetValue<int>()] = $"\"lods\": \"{MemberMaskFor((string)q["lods"]!)}\"";
                // from the end of the previous element (its comma and the line break) to this element's end
                var prevEnd = partSpans[i - 1 >= 0 ? i - 1 : i].End;
                edits.Add(i > 0 ? (prevEnd, partSpans[i].End - prevEnd, "") : (partSpans[i].Start, partSpans[i].End - partSpans[i].Start, ""));
            }
            foreach (var (m, mask) in members)
            {
                if (m < 0 || m >= partSpans.Count) continue;
                var ps = partSpans[m];
                var body = kitText.AsSpan(ps.Start, ps.End - ps.Start);
                var k = body.IndexOf(mask, StringComparison.Ordinal);
                if (k < 0) continue;
                // the mask and the ", " that the bake put before it
                var start = ps.Start + k;
                var from = start;
                while (from > ps.Start && char.IsWhiteSpace(kitText[from - 1])) from--;
                if (from > ps.Start && kitText[from - 1] == ',') from--;
                edits.Add((from, start + mask.Length - from, ""));
            }
        }
        return Apply(kitText, edits);
    }

    /// <summary>One part as one line in the kit's style: "{ "key": value, ... }" with ", " between members and between array
    /// items, numbers in invariant text.</summary>
    public static string Line(JsonNode? n)
    {
        switch (n)
        {
            case null: return "null";
            case JsonObject o: return o.Count == 0 ? "{}" : "{ " + string.Join(", ", o.Select(kv => $"{Quote(kv.Key)}: {Line(kv.Value)}")) + " }";
            case JsonArray a: return "[" + string.Join(", ", a.Select(Line)) + "]";
            case JsonValue v when v.TryGetValue<string>(out var s): return Quote(s);
            case JsonValue v when v.TryGetValue<bool>(out var b): return b ? "true" : "false";
            case JsonValue v when v.TryGetValue<int>(out var i): return i.ToString(CultureInfo.InvariantCulture);
            case JsonValue v when v.TryGetValue<double>(out var d): return Round(d).ToString("0.####", CultureInfo.InvariantCulture);
            default: return n.ToJsonString();
        }
    }

    private static string Quote(string s) => JsonSerializer.Serialize(s);

    private static string Apply(string text, List<(int At, int Remove, string Insert)> edits)
    {
        if (edits.Count == 0) return text;
        var sb = new StringBuilder(text);
        foreach (var (at, remove, insert) in edits.OrderByDescending(e => e.At).ThenByDescending(e => e.Remove))
        {
            sb.Remove(at, remove);
            sb.Insert(at, insert);
        }
        return sb.ToString();
    }

    /// <summary>The text span of every JSON value (objects with their keys, arrays with their items), from a small strict
    /// scanner: enough to edit a value in place without re-serialising the hand-formatted file around it.</summary>
    private sealed class Span
    {
        public int Start, End;
        public readonly List<(string Key, Span Value)> Members = new();
        public readonly List<Span> Items = new();

        public Span? Get(string key) => Members.FirstOrDefault(m => m.Key == key).Value;

        public static Span Parse(string t)
        {
            var i = 0;
            var s = Value(t, ref i);
            return s;
        }

        private static void Ws(string t, ref int i) { while (i < t.Length && char.IsWhiteSpace(t[i])) i++; }

        private static Span Value(string t, ref int i)
        {
            Ws(t, ref i);
            var s = new Span { Start = i };
            switch (t[i])
            {
                case '{':
                    i++;
                    Ws(t, ref i);
                    if (t[i] == '}') { i++; break; }
                    while (true)
                    {
                        Ws(t, ref i);
                        var key = Str(t, ref i);
                        Ws(t, ref i);
                        i++; // ':'
                        s.Members.Add((key, Value(t, ref i)));
                        Ws(t, ref i);
                        if (t[i++] == '}') break;
                    }
                    break;
                case '[':
                    i++;
                    Ws(t, ref i);
                    if (t[i] == ']') { i++; break; }
                    while (true)
                    {
                        s.Items.Add(Value(t, ref i));
                        Ws(t, ref i);
                        if (t[i++] == ']') break;
                    }
                    break;
                case '"':
                    Str(t, ref i);
                    break;
                default:
                    while (i < t.Length && t[i] is not (',' or ']' or '}') && !char.IsWhiteSpace(t[i])) i++;
                    break;
            }
            s.End = i;
            return s;
        }

        private static string Str(string t, ref int i)
        {
            i++;
            var sb = new StringBuilder();
            while (t[i] != '"')
            {
                if (t[i] == '\\') { sb.Append(t[i]); i++; }
                sb.Append(t[i]);
                i++;
            }
            i++;
            return sb.ToString();
        }
    }
}
