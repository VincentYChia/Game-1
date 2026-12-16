using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Game1.Core.Looks;

/// <summary>
/// THE FAR OUTLINE OF A MULTI-PART FEATURE (PEOPLE_AND_GEAR_BUILD_SPEC revision 4, 14.1.6, tasks LC6b and LC9; D109, D129,
/// D175, D193).
///
/// Why it exists. D109 keeps every part of a name feature at LOD2, and a loft at LOD2 costs its ring floor whatever its size:
/// seven rings of five vertices plus its caps, about 67 vertices for a crest spike that is two pixels at 40 tiles. A Versyn
/// with a frilled crest and plumed trailers draws 41 such spikes, so its bare body was 3,225 LOD2 vertices against 13.1's
/// body share of 1,000 (fact 176). Dropping the spikes would break the owner's tenet and the read ladder (the far rung IS the
/// spiked silhouette); keeping them all costs three times the share. The fix is the one a sculptor makes for a distant
/// statue: the spikes that ride one joint become low-ring lofts that zigzag through their tips and down between them, so
/// the far silhouette keeps the points, sits on the roots, and costs one ring floor per run of spikes instead of one each.
///
/// THE SHARED RULE (D193, the owner's CP1 answer "nerrus-crown-distance", 2026-10-16): "an outline keeps the full span of the
/// parts it replaces". LC6b's first outline was narrower than its parts in two ways. Its valleys were seated "away from the
/// tips", which on a fan (a crown whose blades splay from a band) points ACROSS the band toward the fan's middle and off the
/// head, so a Nerrus crown's valleys slid together into one lump on the brow: the band of packed blade roots was gone and
/// at 56 tiles the crown read narrow and two-horned where the full one is a wide cap. And a run of six blades kept four
/// evenly spaced tips, so a crown lost blades unevenly (its left second blade, a spire its tallest). Now, for every people's
/// spines, crests and fans alike (never a per-race case):
/// <list type="bullet">
/// <item>THE BAND: a valley is seated INTO THE BODY (toward the ridden joint's bone, <see cref="Inward"/>) and held between
///   its own two roots along the band (<see cref="OnBand"/>), so the outline's foot runs along the roots where the members
///   stand, as wide as the band, never across the face nor out in front of it; and on a feature whose roots run along a
///   band, each end of the band is kept: the end run is a seated twin or a two-tip run that carries the end member's root
///   (root, tip, valley, tip), so the outermost member keeps its outer flank;</item>
/// <item>EVERY POINT, OUT TO THE OUTERMOST TIPS: a feature is cut into runs that each keep EVERY one of their tips on LOD2's
///   ring floor (two or four tips, <see cref="RingExactTips"/>; the cut chosen symmetric first, then fewest, so a sunburst
///   stays symmetric), so the zigzags stretch to the outermost tips and no blade between is lost; a run of one is a seated
///   twin. A downgrade, should the owner ever want one, is <see cref="Plan(JsonObject, int)"/>'s fixed runs and a re-bake:
///   a longer run then keeps its first, its last and its most prominent tips (the ones standing furthest off the path so
///   far: a crown's tallest), so even the downgrade keeps the feature's width and height.</item>
/// </list>
/// FeatureOutlineMeshTests measures the rule on the meshes (EveryFarOutlineKeepsTheFullSpanOfItsFeature).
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
/// <item>A spoke that stands alone gets a LOD2 twin seated in the body with flat caps (37 vertices instead of 47-67); its seat
///   (and a root end's) lies between its own axis and the ridden bone (<see cref="SeatedRoot"/>).</item>
/// <item>A feature is ordered round the best-fit plane of its points (the widest angular gap opens the order) and cut along
///   that order into runs (see EVERY POINT); each run is ONE loft zigzagging tip, valley, tip, through up to
///   <see cref="MaxTips"/> tips: a loft at LOD2 has 7 rings (spec 3.2's floor of 6 segments), and a zigzag of k tips has
///   2k - 1 points.</item>
/// <item>Between two kept tips the path dips to a VALLEY at the midpoint of the two spokes' roots, seated
///   <see cref="SeatDepth"/> into the body toward the ridden bone, held on the band (see THE BAND).
///   Every tip-valley-tip pair is given the same path length (the longest pair's; a shorter pair's valley is pushed on
///   along its inward axis into the body, never lifted off its roots), which puts the tips at equal arc fractions, the very
///   fractions LOD2's 7 rings sit at: no point is cut by a ring falling beside it.</item>
/// <item>A group whose spokes CONVERGE on one tip (the Solteria veil's fronds) is the mirror case: the path runs from the
///   outermost frond's root to the shared tip and back to the other outermost root, so both outer roots and the tip are
///   points of the outline and the fronds between are inside it (the full span already).</item>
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
    /// veil drawn this way from LOD1 it is under it. A zigzag stays LOD2-only: at LOD1 (8-28 tiles) the blades' own
    /// bodies between the points still read, and D109's LOD1 area rows hold them to it.</summary>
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

    /// <summary>The most tips one zigzag keeps: a LOD2 loft has 7 rings (spec 3.2: at least 6 segments), and a zigzag of k tips
    /// has 2k - 1 points, so 4 tips is the most whose every tip and valley owns a ring.</summary>
    public const int MaxTips = 4;

    /// <summary>
    /// The tip counts a zigzag may carry: those whose every point owns one of LOD2's 7 rings (fractions 0, 1/6, ..., 1).
    /// With equal legs a k-tip zigzag has its points at fractions j / (2k - 2): two tips put their valley at 1/2 and four
    /// put all seven points on the rings, but THREE put their two valleys at 1/4 and 3/4, between rings, so the mesher cuts
    /// both valley bottoms and the outline stands above its roots instead of on them (LC9 measured it: a three-tip crown
    /// run owned no LOD2 vertex near its band). So a run is two or four spokes, or a seated twin; never three. A two-tip
    /// run at a FEATURE'S END also carries that end's root (root, tip, valley, tip: three equal legs, points at thirds, on
    /// the rings again), see <see cref="Zigzag"/>.
    /// </summary>
    public static readonly IReadOnlyList<int> RingExactTips = new[] { 2, 4 };

    /// <summary>The longest zigzag (plan units) still meshed on LOD2's 7-ring floor: the rings are spaced max(0.02, 1.4 cell)
    /// for a DETAIL loft and the races' LOD2 cell is 0.104-0.114 (the bare-race lattice), so a path over 6 x 0.146 = 0.87
    /// would get more rings than points and the rings would fall between them. 0.80 keeps a margin; a feature whose legs are
    /// too long for k tips in one run is cut into more runs (or, downgraded, keeps fewer tips). FeatureOutlineMeshTests
    /// measures the real rings.</summary>
    public const double MaxPathLength = 0.80;

    /// <summary>One outline: the member part indices it stands in for (in its piece's parts), the indices of the members whose
    /// tips it keeps as points (a subset, in path order), the part itself (kit JSON, ready to append), and the number of the
    /// FEATURE (in its piece, in the order the features are found) it is one outline of: a feature cut into runs is several
    /// outlines of one feature, and D193's span rule is measured over a feature's outlines together.</summary>
    public sealed record Outline(IReadOnlyList<int> Members, IReadOnlyList<int> Tips, JsonObject Part, int Feature);

    // ==================================================================================================================
    // The builder
    // ==================================================================================================================

    /// <summary>
    /// The outlines of one race piece, from its parts as authored (a baked piece's outline parts and member masks are
    /// ignored, so planning a baked piece gives the same answer as planning its unbaked text). Empty when the piece has no
    /// multi-part feature. Outline ids are numbered in the order the groups first appear in the parts. Every member's tip is
    /// a point of some outline (D193).
    /// </summary>
    public static IReadOnlyList<Outline> Plan(JsonObject piece) => Plan(piece, 0, null);

    /// <summary><see cref="Plan(JsonObject, int, IReadOnlyDictionary{string, JsonArray})"/> with no bones.</summary>
    public static IReadOnlyList<Outline> Plan(JsonObject piece, int runSpokes) => Plan(piece, runSpokes, null);

    /// <summary>
    /// <see cref="Plan(JsonObject)"/>, or with <paramref name="runSpokes"/> &gt; 0 the DOWNGRADE (LC6b's fixed runs): a
    /// feature cut into ceil(n / runSpokes) runs, each keeping at most <see cref="MaxTips"/> of its tips - its first, its last
    /// and then its most prominent - and fewer where its zigzag would outgrow <see cref="MaxPathLength"/>. LC6b shipped six
    /// (D129's body share); D193 and the owner's fidelity-first rule ship 0, every point kept. A downgrade is this one
    /// argument at the bake and a re-bake, so the LOD machinery stays one step from a cheaper far model.
    /// <paramref name="bones"/> (bone id to its control points, plan units, as the kit writes them; see <see cref="BonesOf"/>)
    /// gives each joint group the axis of the bone it rides, which is where "into the body" is: a valley is seated toward
    /// that axis (<see cref="Inward"/>). Without it (a fixture, a piece with no race) the spokes' own axes stand in.
    /// </summary>
    public static IReadOnlyList<Outline> Plan(JsonObject piece, int runSpokes, IReadOnlyDictionary<string, JsonArray>? bones)
    {
        ArgumentNullException.ThrowIfNull(piece);
        ArgumentOutOfRangeException.ThrowIfNegative(runSpokes);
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
        var feature = 0;
        foreach (var (_, members) in groups)
        {
            var axis = BoneAxis(bones, Str((JsonObject)parts[members[0]]!, "rides"));
            foreach (var cluster in Clusters(parts, members))
            {
                var f = feature++;
                if (cluster.Length == 1) { made.Add((cluster[0], n => SingleTwin(parts, cluster[0], axis, n, f))); continue; }
                if (Converging(parts, cluster)) { made.Add((cluster[0], n => FrondOutline(parts, cluster, n, f))); continue; }
                if (runSpokes > 0)
                {
                    foreach (var run in FixedRuns(parts, cluster, runSpokes))
                        made.Add((run.Min(), n => run.Length == 1 ? SingleTwin(parts, run[0], axis, n, f) : DowngradedZigzag(parts, run, axis, n, f)));
                    continue;
                }
                foreach (var (run, rootFirst, rootLast) in EveryTipRuns(parts, cluster, axis))
                    made.Add((run.Min(), n => run.Length == 1 ? SingleTwin(parts, run[0], axis, n, f) : Zigzag(parts, run, rootFirst, rootLast, axis, n, f)));
            }
        }
        foreach (var i in membranes) { var f = feature++; made.Add((i, n => SheetTwin(parts, i, n, f))); }
        return made.OrderBy(x => x.First).Select((x, n) => x.Make(n)).ToArray();
    }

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

    /// <summary>A feature's spokes in the angular order of their tips round the best-fit plane (opened at the widest gap).</summary>
    private static int[] FeatureOrder(JsonArray parts, int[] members)
    {
        var s = members.Select(i => Spoke((JsonObject)parts[i]!)!.Value).ToArray();
        var normal = PlaneNormal(s.SelectMany(x => new[] { x.Root, x.Tip }).ToArray());
        return AngularOrder(s.Select(x => x.Tip).ToArray(), Mean(s.Select(x => x.Root).ToArray()), normal);
    }

    /// <summary>
    /// D193's runs: the feature cut along its angular order into runs that each keep EVERY one of their tips on LOD2's ring
    /// floor - a ring-exact zigzag of <see cref="RingExactTips"/> spokes whose path fits <see cref="MaxPathLength"/>, or a
    /// seated twin of one - and whose two OUTERMOST members keep their outer flanks: on a feature whose roots run along a
    /// band (not a fan from one root), the run at each end is a twin (both flanks) or a two-tip run that starts (or ends) at
    /// that member's root (root, tip, valley, tip), never a zigzag ending at the outermost tip, whose leg runs inward from
    /// the tip beside the root and leaves the outermost member's outer side, and the band's end with it, undrawn (LC9
    /// measured it: a Versyn crest's front spine 0.023 short of the band). Among
    /// every such cut the one that reads best and costs least: a cut whose run sizes are not a palindrome (an asymmetric
    /// cut of a symmetric sunburst) counts one and a half outlines more, then the fewest outlines, then the sizes in order
    /// (smallest first), so the choice is one cut, deterministic. A seven-blade crown whose long middle blades cannot share
    /// a four-tip run is cut one, two, one, two, one. Each run's members in the feature's order, with whether its first and
    /// its last member carry their root.
    /// </summary>
    private static List<(int[] Run, bool RootFirst, bool RootLast)> EveryTipRuns(JsonArray parts, int[] members, V[]? axis)
    {
        var s = members.Select(i => Spoke((JsonObject)parts[i]!)!.Value).ToArray();
        var order = FeatureOrder(parts, members);
        var n = members.Length;
        // Does the feature have a BAND with two ends to keep? A row of roots (a crest along the head, a crown's band across
        // the brow) does: a zigzag ending at an end member's tip runs its last leg inward from the tip, beside that member's
        // root, and leaves the end of the band undrawn, so each end is a twin or a two-tip run carrying that member's root.
        // A fan from one root (every root within twice the root radius of every other: trailer plates, a plume tuft) has
        // its valleys under every root and no band end to lose.
        var band = MaxPairDistance(s.Select(x => x.Root).ToArray()) > 2 * s.Max(x => x.R0);
        var needFirst = n > 1 && band;
        var needLast = n > 1 && band;
        bool Fits(int at, int size)
        {
            if (size == 1) return true;
            var rootFirst = at == 0 && needFirst;
            var rootLast = at + size == n && needLast;
            // a root end is drawn only on a two-tip run (root, tip, valley, tip: three legs, on the rings), and on one end
            if ((rootFirst || rootLast) && (size != 2 || (rootFirst && rootLast))) return false;
            var run = order.Skip(at).Take(size).ToList();
            if (ZigzagLength(run, s, axis, rootFirst, rootLast) > MaxPathLength) return false;
            // A valley pushed on past its seat to meet the shared pair path goes deeper into the body; past one more seat
            // depth it may come out of the body's far side (a short pair beside a long root-ended one), so such a run is
            // not drawn as one zigzag: the cut takes shorter runs or twins instead.
            var pair = ZigzagPair(run, s, axis, rootFirst, rootLast);
            for (var j = 0; j + 1 < run.Count; j++)
            {
                var a = s[run[j]];
                var b = s[run[j + 1]];
                var seat = Seat(a, b, axis);
                if ((Valley(a, b, seat, Inward(a, b, axis), pair) - seat).Length > SeatDepth + 1e-9) return false;
            }
            return true;
        }
        List<int>? best = null;
        var bestScore = double.MaxValue;
        var sizes = new List<int>();
        void Walk(int at)
        {
            if (at == n)
            {
                var pal = sizes.SequenceEqual(Enumerable.Reverse(sizes));
                var score = sizes.Count + (pal ? 0 : 1.5);
                if (score < bestScore - 1e-9 || (Math.Abs(score - bestScore) < 1e-9 && Earlier(sizes, best!)))
                {
                    bestScore = score;
                    best = sizes.ToList();
                }
                return;
            }
            foreach (var size in new[] { 1 }.Concat(RingExactTips))
            {
                if (at + size > n || !Fits(at, size)) continue;
                sizes.Add(size);
                Walk(at + size);
                sizes.RemoveAt(sizes.Count - 1);
            }
        }
        Walk(0);
        var runs = new List<(int[] Run, bool RootFirst, bool RootLast)>();
        var pos = 0;
        foreach (var size in best!)
        {
            runs.Add((order.Skip(pos).Take(size).Select(k => members[k]).ToArray(), size > 1 && pos == 0 && needFirst, size > 1 && pos + size == n && needLast));
            pos += size;
        }
        return runs;
    }

    /// <summary>The path length of a run's zigzag through every one of its tips (spoke indices in path order), with a root end
    /// before its first tip and/or after its last: the pair path (<see cref="ZigzagPair"/>) once per pair, half of it per
    /// root end.</summary>
    private static double ZigzagLength(IReadOnlyList<int> run, (V Root, V Tip, double R0, double R1)[] s, V[]? axis, bool rootFirst, bool rootLast)
        => ZigzagPair(run, s, axis, rootFirst, rootLast) * (run.Count - 1 + 0.5 * ((rootFirst ? 1 : 0) + (rootLast ? 1 : 0)));

    /// <summary>The one pair path a zigzag's legs share: the longest tip-valley-tip pair through its seat (<see cref="PairPath"/>),
    /// and, for a run that carries a root end, at least twice the end leg (from the end member's tip to its seated root), so
    /// the end leg, half the pair path long, reaches its seat.</summary>
    private static double ZigzagPair(IReadOnlyList<int> run, (V Root, V Tip, double R0, double R1)[] s, V[]? axis, bool rootFirst, bool rootLast)
    {
        var pair = PairPath(run, s, axis);
        if (rootFirst) pair = Math.Max(pair, 2 * (s[run[0]].Tip - SeatedRoot(s[run[0]], axis)).Length);
        if (rootLast) pair = Math.Max(pair, 2 * (s[run[^1]].Tip - SeatedRoot(s[run[^1]], axis)).Length);
        return pair;
    }

    /// <summary>The tie-break of two equal cuts: fewer outlines first, then the sizes compared in order, smallest first.</summary>
    private static bool Earlier(List<int> a, List<int> b)
    {
        if (a.Count != b.Count) return a.Count < b.Count;
        for (var i = 0; i < a.Count; i++)
            if (a[i] != b[i]) return a[i] < b[i];
        return false;
    }

    /// <summary>The downgrade's runs (LC6b's): ceil(n / runSpokes) contiguous runs of the angular order, sizes differing by at
    /// most one (the larger first), each run's members in part order.</summary>
    private static IEnumerable<int[]> FixedRuns(JsonArray parts, int[] members, int runSpokes)
    {
        var order = FeatureOrder(parts, members);
        var runs = (members.Length + runSpokes - 1) / runSpokes;
        var at = 0;
        for (var r = 0; r < runs; r++)
        {
            var size = members.Length / runs + (r < members.Length % runs ? 1 : 0);
            yield return order.Skip(at).Take(size).Select(k => members[k]).OrderBy(i => i).ToArray();
            at += size;
        }
    }

    /// <summary>
    /// A spoke that stands alone (a neck spine, a crown's rear spike, a beak, a run of one): its LOD2 twin is the same spoke
    /// from its root, seated <see cref="SeatDepth"/> into the body (<see cref="SeatedRoot"/>), to its tip, with flat caps -
    /// its whole span, both flanks and its point. A round or point cap costs four or two more rings at LOD2 (67 or 47 vertices against the ring floor's
    /// 37) for an end that is buried or already a point.
    /// </summary>
    private static Outline SingleTwin(JsonArray parts, int i, V[]? axis, int n, int feature)
    {
        var q = (JsonObject)parts[i]!;
        var sp = Spoke(q)!.Value;
        var root = SeatedRoot(sp, axis);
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
        return new Outline(new[] { i }, new[] { i }, part, feature);
    }

    /// <summary>Converging fronds (the mirror case of the class summary): outer root, the shared tip, the other outer root,
    /// the fronds between lying inside it - the full span already. Drawn from LOD1 (it loses no point), its members then
    /// LOD0 and nearer.</summary>
    private static Outline FrondOutline(JsonArray parts, int[] members, int n, int feature)
    {
        var s = members.Select(i => Spoke((JsonObject)parts[i]!)!.Value).ToArray();
        var normal = PlaneNormal(s.SelectMany(x => new[] { x.Root, x.Tip }).ToArray());
        var hub = Mean(s.Select(x => x.Tip).ToArray());
        var order = AngularOrder(s.Select(x => x.Root).ToArray(), hub, normal);
        // root, tip, root: the outermost fronds (the first and last round the shared tip), the others lying between them.
        // Their roots are points of the path, the shared tip is passed once.
        var kept = new List<int> { order[0], order[^1] };
        var tip = Mean(s.Select(x => x.Tip).ToArray());
        var r1 = s.Max(x => x.R1);
        var ctrl = new List<V>();
        var keys = new List<(double A, double B, double MemberS)>();
        for (var j = 0; j < kept.Count; j++)
        {
            if (j > 0) { ctrl.Add(tip); keys.Add((r1, r1, 1.0)); }
            var sp = s[kept[j]];
            ctrl.Add(sp.Root); keys.Add((sp.R0, sp.R0, 0.0));
        }
        return OutlinePart((JsonObject)parts[members[0]]!, members, kept.Select(k => members[k]).ToArray(), ctrl, keys, WholeLevels, n, feature);
    }

    /// <summary>
    /// One run's zigzag (D193): its members' tips in the feature's order, every one of them; between each two a valley on the
    /// band, seated along the pair's <see cref="Inward"/> direction and pushed on until every tip-valley-tip pair has one path
    /// length, so the tips sit at equal arc fractions (LOD2's ring fractions); and, at a feature's end
    /// (<paramref name="rootFirst"/> / <paramref name="rootLast"/>), that member's root: the path starts (ends) half a pair
    /// path down the member's own axis from its tip, SeatDepth or more past its root, so the outermost member keeps its outer
    /// flank and the band reaches its end.
    /// </summary>
    private static Outline Zigzag(JsonArray parts, int[] run, bool rootFirst, bool rootLast, V[]? axis, int n, int feature)
    {
        var s = run.Select(i => Spoke((JsonObject)parts[i]!)!.Value).ToArray();
        var kept = Enumerable.Range(0, run.Length).ToList();
        return ZigzagThrough(parts, run, s, kept, ZigzagPair(kept, s, axis, rootFirst, rootLast), rootFirst, rootLast, axis, n, feature);
    }

    /// <summary>The downgrade's zigzag (LC6b's, ring-exact): the run in its own angular order, <see cref="KeptTips"/>'s tips, no
    /// root ends.</summary>
    private static Outline DowngradedZigzag(JsonArray parts, int[] members, V[]? axis, int n, int feature)
    {
        var order = FeatureOrder(parts, members);
        var inOrder = order.Select(k => members[k]).ToArray();
        var s = inOrder.Select(i => Spoke((JsonObject)parts[i]!)!.Value).ToArray();
        var kept = KeptTips(Enumerable.Range(0, inOrder.Length).ToArray(), s, axis);
        return ZigzagThrough(parts, inOrder, s, kept, PairPath(kept, s, axis), false, false, axis, n, feature);
    }

    private static Outline ZigzagThrough(JsonArray parts, int[] run, (V Root, V Tip, double R0, double R1)[] s, List<int> kept, double pair,
                                         bool rootFirst, bool rootLast, V[]? axis, int n, int feature)
    {
        var ctrl = new List<V>();
        var keys = new List<(double A, double B, double MemberS)>();
        if (rootFirst) { var a = s[kept[0]]; ctrl.Add(EndPoint(a, pair, axis)); var r = EndRadius(a, pair); keys.Add((r, r, 0.0)); }
        var firstTip = ctrl.Count;
        for (var j = 0; j < kept.Count; j++)
        {
            var a = s[kept[j]];
            ctrl.Add(a.Tip); keys.Add((a.R1, a.R1, 1.0));
            if (j == kept.Count - 1) break;
            var b = s[kept[j + 1]];
            ctrl.Add(Valley(a, b, Seat(a, b, axis), Inward(a, b, axis), pair));
            keys.Add((0, 0, 0.0));   // the valley's section, set below
        }
        if (rootLast) { var a = s[kept[^1]]; ctrl.Add(EndPoint(a, pair, axis)); var r = EndRadius(a, pair); keys.Add((r, r, 0.0)); }
        // The valley sections: round, as the members are, and as bold as the turn allows. At a valley the path turns by
        // nearly half a circle, and the mesher's curvature guard (spec 3.2) shrinks any ring whose radius times the
        // discrete curvature (turn angle over the mean of its two segments) passes 0.9, with a notice; so each valley is
        // given 0.6 of that bound (the rings sit on the path's points, so the bound is computed from them), never less
        // than the members' own root radius. A bolder base is what the far silhouette needs: at 40-80 tiles the
        // members' packed roots read as one band on the body's edge, and a valley at their own thin radius would not.
        for (var j = firstTip + 1; j < firstTip + 2 * kept.Count - 1; j += 2)
        {
            var at = (j - firstTip - 1) / 2;
            var r0 = Math.Max(s[kept[at]].R0, s[kept[at + 1]].R0);
            var d1 = ctrl[j] - ctrl[j - 1];
            var d2 = ctrl[j + 1] - ctrl[j];
            var turn = Math.Atan2(d1.Cross(d2).Length, d1.Dot(d2));
            var kappa = turn / (0.5 * (d1.Length + d2.Length));
            var bold = kappa > 1e-9 ? 0.6 * 0.9 / kappa : r0 * ValleyBoldMax;
            var r = Math.Clamp(bold, r0, r0 * ValleyBoldMax);
            keys[j] = (r, r, 0.0);
        }
        var members = run.OrderBy(i => i).ToArray();
        var first = (JsonObject)parts[members[0]]!;
        return OutlinePart(first, members, kept.Select(k => run[k]).ToArray(), ctrl, keys, OutlineLevels, n, feature);
    }

    /// <summary>A path's root end (D193): from the outermost member's tip through its seated root (<see cref="SeatedRoot"/>) to
    /// half the pair path (the pair path is at least twice that reach, see <see cref="ZigzagPair"/>), so the end leg is that
    /// member's outer flank and ends inside the body.</summary>
    private static V EndPoint((V Root, V Tip, double R0, double R1) a, double pair, V[]? axis)
        => a.Tip + (SeatedRoot(a, axis) - a.Tip).Unit() * (0.5 * pair);

    /// <summary>
    /// A member's root seated <see cref="SeatDepth"/> into the body for a twin or a root end: along the bisector of the member's
    /// own axis (on past its root) and the direction to the ridden bone (<see cref="InnerNearest"/>). LC9 measured both
    /// halves alone: along the axis only (LC6b's twin seat) a member leaving the body at a slant - a neck spine, a cheek
    /// blade - had its seat come out of the body again beside its root, up to 0.031 proud; toward the bone only, a crest's
    /// front spine's seat moved back along the crest and its root 0.02 off the leg. Halfway, the root stays on the leg (its
    /// band end kept) and the seat stays in the body. With no bone, along the axis.
    /// </summary>
    private static V SeatedRoot((V Root, V Tip, double R0, double R1) a, V[]? axis)
    {
        var along = (a.Root - a.Tip).Unit();
        if (axis is { Length: >= 2 })
        {
            var d = InnerNearest(axis, a.Root) - a.Root;
            if (d.Length > 1e-6) return a.Root + (along + d.Unit()).Unit() * SeatDepth;
        }
        return a.Root + along * SeatDepth;
    }

    /// <summary>A root end's section: the member's root radius carried on down past its root, so that the end leg's section AT
    /// the root (it falls linearly from the end to the tip) is the member's own - the band at its own width there, never
    /// thinner (at most <see cref="ValleyBoldMax"/> times the root radius).</summary>
    private static double EndRadius((V Root, V Tip, double R0, double R1) a, double pair)
    {
        var len = (a.Tip - a.Root).Length;
        if (len < 1e-9) return a.R0;
        var atRoot = len / (0.5 * pair);          // how far down the end leg, from the tip, the root lies (0..1)
        var r = a.R1 + (a.R0 - a.R1) / Math.Max(atRoot, 1e-9);
        return Math.Clamp(r, a.R0, a.R0 * ValleyBoldMax);
    }

    /// <summary>An outline loft through <paramref name="ctrl"/> with its section keys at the points' chord fractions (equal
    /// legs make them the ring fractions), flat caps, the first member's joint, swatch and gradient laid along its legs.</summary>
    private static Outline OutlinePart(JsonObject first, int[] members, int[] tips, List<V> ctrl, List<(double A, double B, double MemberS)> keys,
                                       string levels, int n, int feature)
    {
        // Arc-length stand-in: the chord fractions of the path's points.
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
            // Flat caps: the path ends at a tip whose ring is already a point (the member's tip radius), or at a frond's root
            // inside the body, so a cap would only add rings past it.
            ["caps"] = new JsonArray("flat", "flat"),
        };
        if (first["rides"] is { } rides) part["rides"] = rides.DeepClone();
        if (first["swatch"] is { } sw) part["swatch"] = sw.DeepClone();
        if (LegGradient(first, cum, total, keys.Select(k => k.MemberS).ToArray()) is { } regions) part["regions"] = regions;
        part["lod2"] = true;
        part["lods"] = levels;
        part[MembersKey] = new JsonArray(members.Select(i => (JsonNode)JsonValue.Create(i)).ToArray());
        return new Outline(members, tips, part, feature);
    }

    /// <summary>The downgrade's kept tips, as spoke indices in path order: all of them up to <see cref="MaxTips"/>; for a
    /// longer run the first and the last (the feature's extent along its order) and then, one at a time, the tip standing
    /// furthest from the kept path so far (its height or depth: a crown's tallest blade), so the downgrade keeps the
    /// feature's span in every direction; fewer, dropping the last added first, when the zigzag through them would outgrow
    /// LOD2's 7-ring floor or would be three (a count whose valleys miss the rings; the first and last always kept).</summary>
    private static List<int> KeptTips(int[] order, (V Root, V Tip, double R0, double R1)[] s, V[]? axis)
    {
        var keptAt = new List<int> { 0, order.Length - 1 };
        var added = new List<int>();
        while (keptAt.Count < Math.Min(MaxTips, order.Length))
        {
            var best = -1;
            var far = -1.0;
            for (var k = 1; k < order.Length - 1; k++)
            {
                if (keptAt.Contains(k)) continue;
                var lo = keptAt.Where(x => x < k).Max();
                var hi = keptAt.Where(x => x > k).Min();
                var d = SegmentDistance(s[order[k]].Tip, s[order[lo]].Tip, s[order[hi]].Tip);
                if (d > far + 1e-12) { far = d; best = k; }
            }
            keptAt.Add(best);
            added.Add(best);
            keptAt.Sort();
        }
        // A ring-exact count (RingExactTips: never three), and fewer, dropping the last added first, when the zigzag
        // through them would outgrow LOD2's 7-ring floor.
        while (keptAt.Count > 2 && (!RingExactTips.Contains(keptAt.Count)
                                    || (keptAt.Count - 1) * PairPath(keptAt.Select(k => order[k]).ToList(), s, axis) > MaxPathLength))
        {
            keptAt.Remove(added[^1]);
            added.RemoveAt(added.Count - 1);
        }
        return keptAt.Select(k => order[k]).ToList();
    }

    /// <summary>The distance from <paramref name="p"/> to the segment <paramref name="a"/>-<paramref name="b"/>.</summary>
    private static double SegmentDistance(V p, V a, V b)
    {
        var ab = b - a;
        var t = ab.Dot(ab) > 1e-18 ? Math.Clamp((p - a).Dot(ab) / ab.Dot(ab), 0, 1) : 0;
        return (p - (a + ab * t)).Length;
    }

    /// <summary>The one path length every tip-to-tip pair of a zigzag shares (tip, valley, next tip): the longest pair's path
    /// through its own seat (<see cref="Seat"/>), so that pair's valley sits exactly at its seat, SeatDepth into the body,
    /// and every other pair's valley lies at or beyond its own (seated, never floating). Equal pair paths put the kept tips
    /// at equal arc fractions of the outline (0, 1/3, 2/3, 1 for four tips; a root end at half a pair), which are exactly
    /// LOD2's ring fractions: no point is cut.</summary>
    private static double PairPath(IReadOnlyList<int> kept, (V Root, V Tip, double R0, double R1)[] s, V[]? axis)
    {
        var best = 0.0;
        for (var j = 0; j + 1 < kept.Count; j++)
        {
            var a = s[kept[j]];
            var b = s[kept[j + 1]];
            var m = Seat(a, b, axis);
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

    /// <summary>
    /// The direction a pair's valley is seated along (D193): INTO THE BODY, toward the bone of the joint the feature rides:
    /// to the nearest point of the joint's INNER half (from the joint's own start to the middle of its segment), which is
    /// radially inward beside a limb (plumes at the elbow go into the forearm, not down it) and downward on a crown (the
    /// head bone runs on past the top of the head, so its nearest point there was level with a crest's roots and "inward"
    /// came out sideways along the crest; its centre, tried next, pulled elbow plumes' valleys down the arm and off their
    /// roots - LC9 measured both). LC6b seated it from the tips' midpoint toward the
    /// roots' midpoint, which on a fan points across the band toward the fan's middle and slid every valley of a crown into
    /// one lump on the brow; the spokes' own axes (the first fix tried) point down the blades, which on a crown leaning back
    /// over the head stood the valleys out in front of the brow. Where "into the body" has a part along the band (a crown's
    /// side blades stand where the head curves away, so inward there is sideways), <see cref="OnBand"/> keeps the valley
    /// between its own two roots. With no bone (a fixture, or roots on the bone itself) the spokes' mean tip-to-root axis
    /// with its part along the band removed stands in; when that is degenerate too, the tips-to-roots direction.
    /// </summary>
    private static V Inward((V Root, V Tip, double R0, double R1) a, (V Root, V Tip, double R0, double R1) b, V[]? axis)
    {
        var m = Mid(a.Root, b.Root);
        if (axis is { Length: >= 2 })
        {
            var d = InnerNearest(axis, m) - m;
            if (d.Length > 1e-6) return d.Unit();
        }
        var band = b.Root - a.Root;
        var e = (a.Root - a.Tip).Unit() + (b.Root - b.Tip).Unit();
        if (band.Length > 1e-6) { var u = band.Unit(); e -= u * e.Dot(u); }
        if (e.Length < 1e-9) e = m - Mid(a.Tip, b.Tip);
        return e.Unit();
    }

    /// <summary>A point held on the band between a pair's two roots (D193): its coordinate along the line from one root to the
    /// other clamped to the segment between them, everything else kept. A valley may go into the body, never past its own
    /// roots along the band (where it would join its neighbours' and the band would be lost again).</summary>
    private static V OnBand(V p, (V Root, V Tip, double R0, double R1) a, (V Root, V Tip, double R0, double R1) b)
    {
        var band = b.Root - a.Root;
        var len = band.Length;
        if (len < 1e-9) return p;
        var u = band * (1.0 / len);
        var c = (p - a.Root).Dot(u);
        return p + u * (Math.Clamp(c, 0, len) - c);
    }

    /// <summary>Where a valley wants to be: the two roots' midpoint, moved <see cref="SeatDepth"/> along the pair's
    /// <see cref="Inward"/> direction (into the body the members stand on), held between its roots (<see cref="OnBand"/>).</summary>
    private static V Seat((V Root, V Tip, double R0, double R1) a, (V Root, V Tip, double R0, double R1) b, V[]? axis)
        => OnBand(Mid(a.Root, b.Root) + Inward(a, b, axis) * SeatDepth, a, b);

    /// <summary>The nearest point to <paramref name="p"/> on the inner half of a joint segment: from its start (the joint, at
    /// the parent's end) to its middle.</summary>
    private static V InnerNearest(V[] segment, V p)
    {
        var a = segment[0];
        var b = Mid(segment[0], segment[^1]);
        var ab = b - a;
        var t = ab.Dot(ab) > 1e-18 ? Math.Clamp((p - a).Dot(ab) / ab.Dot(ab), 0, 1) : 0;
        return a + ab * t;
    }

    /// <summary>
    /// The segment of the joint a joint name rides ("head.0" the head bone's first, "arm.X.1" the arm's second), from
    /// <paramref name="bones"/>: the authored side for "X" (the kit authors a mirrored piece on its R side), R's points with z
    /// negated for an explicit "L". Null when there are no bones or the bone is not among them.
    /// </summary>
    private static V[]? BoneAxis(IReadOnlyDictionary<string, JsonArray>? bones, string rides)
    {
        if (bones is null || rides.Length == 0) return null;
        var dot = rides.LastIndexOf('.');
        var name = dot > 0 && rides[(dot + 1)..].All(char.IsAsciiDigit) ? rides[..dot] : rides;
        var flip = false;
        if (name.EndsWith(".X", StringComparison.Ordinal)) name = name[..^1] + "R";
        else if (name.EndsWith(".L", StringComparison.Ordinal)) { name = name[..^1] + "R"; flip = true; }
        if (!bones.TryGetValue(name, out var ctrl)) return null;
        var pts = ctrl.Select(TryVec).ToArray();
        if (pts.Length < 2 || pts.Any(x => x is null)) return null;
        var all = pts.Select(x => flip ? new V(x!.Value.X, x.Value.Y, -x.Value.Z) : x!.Value).ToArray();
        // the joint's own segment (control points j and j + 1) when the name carries its index; the whole bone otherwise
        if (dot > 0 && int.TryParse(rides[(dot + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var j) && j + 1 < all.Length)
            return new[] { all[j], all[j + 1] };
        return all;
    }

    /// <summary>The joint segment a joint name rides (<see cref="BoneAxis"/>) as plain points, for the tests that measure "into
    /// the body" as the builder does (toward its centre). Null when the bone is not among <paramref name="bones"/>.</summary>
    public static IReadOnlyList<double[]>? AxisOf(IReadOnlyDictionary<string, JsonArray>? bones, string rides)
        => BoneAxis(bones, rides)?.Select(v => new[] { v.X, v.Y, v.Z }).ToArray();

    /// <summary>
    /// A race's bones as its pieces are authored on them (plan units): the base body's bones, each overridden by the race's
    /// <c>set.bones</c>, the race's own <c>addBones</c> (the Solteria wings), and its arm as it HANGS (<c>arms.hangCtrl</c>,
    /// the pose the race's arm pieces are authored in, not the base's splayed bind). Read from the kit's text, so the bake
    /// stays a function of the file.
    /// </summary>
    public static IReadOnlyDictionary<string, JsonArray> BonesOf(JsonObject kit, string race)
    {
        ArgumentNullException.ThrowIfNull(kit);
        var map = new Dictionary<string, JsonArray>(StringComparer.Ordinal);
        if (kit["base"]?["bones"] is JsonArray baseBones)
            foreach (var b in baseBones.OfType<JsonObject>())
                if (b["id"] is JsonValue id && b["ctrl"] is JsonArray c) map[id.GetValue<string>()] = c;
        if (kit["races"]?[race] is JsonObject r)
        {
            if (r["set"]?["bones"] is JsonObject set)
                foreach (var (name, v) in set)
                    if (v?["ctrl"] is JsonArray c) map[name] = c;
            if (r["addBones"] is JsonArray add)
                foreach (var b in add.OfType<JsonObject>())
                    if (b["id"] is JsonValue id && b["ctrl"] is JsonArray c) map[id.GetValue<string>()] = c;
            if (r["arms"]?["hangCtrl"] is JsonArray hang) map["arm.R"] = hang;
        }
        return map;
    }

    /// <summary>The valley between two spokes' tips for a pair path of <paramref name="path"/>: the seat <paramref name="ideal"/>
    /// when its own path is already that long, else the point beyond it along <paramref name="away"/> (into the body), held
    /// between the pair's roots (<see cref="OnBand"/>), where the path tip-valley-tip is exactly that long, found by a fixed
    /// 60-step bisection (deterministic).</summary>
    private static V Valley((V Root, V Tip, double R0, double R1) sa, (V Root, V Tip, double R0, double R1) sb, V ideal, V away, double path)
    {
        V a = sa.Tip, b = sb.Tip;
        double Len(V v) => (a - v).Length + (b - v).Length;
        if (Len(ideal) >= path - 1e-12) return ideal;
        if (away.Length < 0.5) away = (b - a).AnyPerpendicular();
        V At(double t) => OnBand(ideal + away * t, sa, sb);
        double lo = 0, hi = path;
        for (var it = 0; it < 60; it++)
        {
            var t = 0.5 * (lo + hi);
            if (Len(At(t)) < path) lo = t; else hi = t;
        }
        return At(0.5 * (lo + hi));
    }

    /// <summary>The members' gradient along their own length (root s=0 to tip s=1), laid along each leg of the outline: a
    /// leg from a valley or a root end (member s 0) to a tip (member s 1) carries the member's stops scaled into its span,
    /// and a leg from a tip down to a valley carries them reversed. Null when the members carry no gradient along s.</summary>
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

    private static Outline SheetTwin(JsonArray parts, int i, int n, int feature)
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
        return new Outline(new[] { i }, new[] { i }, part, feature);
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
    /// Line-ending independent (<see cref="InTheFilesOwnEnding"/>): a CRLF kit is baked exactly as its LF form and comes back
    /// CRLF, so the drift case means the same thing on every checkout.
    /// </summary>
    public static string Bake(string kitText)
    {
        ArgumentNullException.ThrowIfNull(kitText);
        return InTheFilesOwnEnding(kitText, BakeLf);
    }

    /// <summary>
    /// Runs one of the bake's two doors on the LF form of the kit text and hands the result back in the file's own line
    /// ending (review-2 note N17, 2026-10-16). Why: the repo has core.autocrlf=true and no .gitattributes, so a fresh Windows
    /// checkout writes humanoid-kit.json with CRLF while a sandbox copy, a Linux checkout or the bake's own output has LF.
    /// The doors find a part's line by its '\n' and write ",\n" before each outline line, so on a CRLF text Bake used to
    /// insert LF lines into a CRLF file and the drift case (Bake(shipped) == shipped) went red on a clean clone with no
    /// outline changed. Now: the text is CRLF if it holds any "\r\n" (a kit is one or the other; a mixed one is written back
    /// all CRLF, the ending its checkout chose), the door works on the text with every "\r\n" as "\n" (JSON allows no raw line
    /// break inside a string, so this can only touch the whitespace between values), and the result goes back to CRLF when
    /// the input was. A text the door leaves unchanged comes back as the very string it was given, so an LF kit is untouched
    /// byte for byte, and Bake(Bake(t)) == Bake(t) on either ending.
    /// </summary>
    private static string InTheFilesOwnEnding(string kitText, Func<string, string> onLf)
    {
        var crlf = kitText.Contains("\r\n", StringComparison.Ordinal);
        var lf = crlf ? kitText.Replace("\r\n", "\n", StringComparison.Ordinal) : kitText;
        var result = onLf(lf);
        if (result == lf) return kitText;
        return crlf ? result.Replace("\n", "\r\n", StringComparison.Ordinal) : result;
    }

    /// <summary><see cref="Bake"/> on a text whose line breaks are all "\n".</summary>
    private static string BakeLf(string kitText)
    {
        var text = UnbakeLf(kitText);
        var root = JsonNode.Parse(text)!.AsObject();
        var tree = Span.Parse(text);
        var pieceSpans = tree.Get("pieces")!.Items;
        var pieces = root["pieces"]!.AsArray();
        var edits = new List<(int At, int Remove, string Insert)>();
        for (var p = 0; p < pieces.Count; p++)
        {
            if (pieces[p] is not JsonObject piece || piece["race"] is not JsonValue raceName) continue;
            var outlines = Plan(piece, 0, BonesOf(root, raceName.GetValue<string>()));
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
    /// any text Bake wrote; a text with no outline comes back byte for byte. Line-ending independent, as Bake is
    /// (<see cref="InTheFilesOwnEnding"/>).</summary>
    public static string Unbake(string kitText)
    {
        ArgumentNullException.ThrowIfNull(kitText);
        return InTheFilesOwnEnding(kitText, UnbakeLf);
    }

    /// <summary><see cref="Unbake"/> on a text whose line breaks are all "\n".</summary>
    private static string UnbakeLf(string kitText)
    {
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
