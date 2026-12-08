using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// Request P1-1-2 (row W12, PLAN_DELTA's inherited W12 list): PROPOSAL 3.3's gap gate ("the armpit, chest-side, thigh
/// and shin gaps are at least 60% open") was derived in the BIND pose (arms splayed ~45 degrees out) and asked to be
/// re-measured at REST before it is judged. At rest (BodyPose.People's idle splay, applied by linear blend skinning,
/// the pose the game actually shows) the BARE body's own gap at the torso's s 0.70 side ray (the armpit) and its s
/// 0.60 side ray (the chest side) is mostly closed on the body alone - S2.P1-1's own measurement
/// (checkpoints/people/S2.P1-1/RESULT.md gate (4); the FINAL set, w19/spw/out6, re-pointed by S2.P1-1-fix): "no armour
/// can leave 60% of a gap the bare body does not have."
/// <para>THE FIX, as the request's own smallest fix: read the row at the pose the gap is SEEN in (the game's own rest
/// splay, never a bespoke approximation), and keep the one invariant the old 60%-open gate protected even though its
/// own number cannot be met here - a declared gap's bare depth (the distance a ray from the part's own axis travels
/// while still inside the body's own flesh, first exit less first entry, Moller-Trumbore on the REST-posed base
/// mesh) is a GENUINE finding, not a measurement fault, so it is read and bounded, never silently dropped. The bound
/// (<see cref="RestGapCeiling"/>) is fixed from S2.P1-1's own five-race figures (armpit 0-0.0037, chest-side
/// 0.0035-0.0229), comfortably over every one of them, so a future growth of this pinch - not today's near-zero
/// reading - is what turns the row red.</para>
/// <para>Mutations that turn this file red (recorded for the record, scratchpad/w13/appendixA/S2.W12.md): the BIND
/// splay used in place of the look's own rest splay (the chest-side gap on Planoman then reads about 0.0825, far
/// over the ceiling); the ray's direction negated (the measured depth then reads as a large positive number on the
/// body's FAR side, also over the ceiling).</para>
/// </summary>
public class GapAtRestTests
{
    private readonly ITestOutputHelper _out;

    public GapAtRestTests(ITestOutputHelper output) => _out = output;

    /// <summary>S2.P1-1's own five-race figures (armpit 0-0.0037 plan, chest-side 0.0035-0.0229 plan) bound this
    /// comfortably; fixed before this file's first run, never adjusted to whatever a later run reads.</summary>
    private const double RestGapCeiling = 0.03;

    /// <summary>Every race with ONE of its own head shapes (humanoid-kit.json: Planoman's generic "round"; Arval
    /// "teardrop"; Nerrus "stone"; Solteria "dome"; Versyn's two weighted options, "blunt" at the greater weight).
    /// A race has no "default" head word of its own, so this file names one explicitly rather than guessing "round"
    /// for every race, which is what threw here first (Arval has no "round" head at all).</summary>
    private static readonly (string Race, string Head)[] Races =
    [
        (KitCatalog.Planoman, "round"), ("arval", "teardrop"), ("nerrus", "stone"), ("solteria", "dome"), ("versyn", "blunt"),
    ];

    /// <summary>One declared ray of PROPOSAL 3.3's gap gate: a part, its canonical s and the side theta (degrees).</summary>
    private static readonly (string Name, string Part, double S, double Theta)[] Rays =
    [
        ("armpit", "torso", 0.70, 90), ("chest.side", "torso", 0.60, 90),
    ];

    /// <summary>The axis point and body-theta direction of a canonical (part, s, theta) on one race's own geometry
    /// (plan units, the same reading <see cref="LayerBuilderTests.Axis"/> wraps for the bench's single Planoman
    /// body); never the bench's body for a race other than Planoman.</summary>
    private static (Vector3 Origin, Vector3 Dir) Axis(string race, string head, string part, double s, double theta)
    {
        var kit = PeopleShipped.Kit.Value;
        var geo = LayerGeometry.Base(kit, race, "standard", head);
        var canon = LayerGeometry.Canon(kit, race, "standard", head);
        var sb = LayerGeometry.BodyS(canon, part, s);
        return (geo.Centre(part, sb), LayerGeometry.Dir(geo, part, sb, theta));
    }

    /// <summary>A ray's crossings of a triangle soup (Moller-Trumbore, plan-unit coordinates), each t with whether it
    /// is an EXIT (the triangle's outward-facing normal shares the ray's direction): sorted, adjacent near-duplicates
    /// collapsed. <paramref name="p"/> and <paramref name="tris"/> are plan-unit mesh data (already divided by the
    /// recipe's own unit, as <see cref="Posed"/> provides).</summary>
    private static List<(double T, bool Exit)> Hits(Vector3[] p, int[] tris, Vector3 o, Vector3 d)
    {
        var list = new List<(double T, bool Exit)>();
        for (var i = 0; i + 2 < tris.Length; i += 3)
        {
            var a = p[tris[i]];
            var e1 = p[tris[i + 1]] - a;
            var e2 = p[tris[i + 2]] - a;
            var pv = d.Cross(e2);
            var det = e1.Dot(pv);
            if (Math.Abs(det) < 1e-9) continue;
            var inv = 1.0 / det;
            var s = o - a;
            var u = s.Dot(pv) * inv;
            if (u < -1e-6 || u > 1 + 1e-6) continue;
            var qv = s.Cross(e1);
            var v = d.Dot(qv) * inv;
            if (v < -1e-6 || u + v > 1 + 1e-6) continue;
            var t = e2.Dot(qv) * inv;
            if (t <= 1e-6) continue;
            var normal = e1.Cross(e2);
            list.Add((t, normal.Dot(d) > 0));
        }
        list.Sort((x, y) => x.T != y.T ? x.T.CompareTo(y.T) : x.Exit.CompareTo(y.Exit));
        var dedup = new List<(double T, bool Exit)>(list.Count);
        foreach (var h in list)
            if (dedup.Count == 0 || Math.Abs(dedup[^1].T - h.T) >= 1e-6 || dedup[^1].Exit != h.Exit) dedup.Add(h);
        return dedup;
    }

    /// <summary>The bare body's own AIR GAP along the ray (ZzSpikeW's SkinAndNext/GapRow formula, S2.P1-1, ported
    /// exactly): the body's own skin (the first EXIT crossing: the ray starts inside the torso's flesh at its own
    /// axis and leaves it) to the NEXT surface it meets after that (the first ENTRY past the skin: the nearby limb,
    /// at the armpit the arm's own mesh). This is "the gap" PROPOSAL 3.3 means at a side ray - the open air between
    /// two close body parts, never the torso's own half-width (which the skin-to-entry-BEFORE reading would give
    /// instead, wrongly, whenever nothing else sits close enough to read as a second surface). Null when the ray
    /// never enters, or never meets a second surface after its skin.</summary>
    private static double? BareDepth(Vector3[] p, int[] tris, Vector3 o, Vector3 d)
    {
        var hits = Hits(p, tris, o, d);
        var exit = hits.FindIndex(h => h.Exit);
        if (exit < 0) return null;
        var skin = hits[exit].T;
        var next = hits.Skip(exit + 1).Where(h => !h.Exit && h.T > skin + 1e-6).Select(h => h.T).DefaultIfEmpty(double.PositiveInfinity).First();
        return double.IsPositiveInfinity(next) ? null : next - skin;
    }

    /// <summary>One race's base body, posed at its OWN rest splay (the game's idle pose, never the bind splay),
    /// LOD0, in plan units (positions divided by the recipe's own unit, matching every other axis reading here).</summary>
    private static (Vector3[] P, int[] Tris) Posed(string race, string head)
    {
        var world = PeopleWorld.Shipped.Value;
        var baseMesh = world.Base(race, "standard", head);
        var unit = baseMesh.Recipe.Unit;
        var splay = PlayerLook.DefaultSplayDeg;
        var pose = world.Rest(race, "standard", head, splay, 0f, 0f, 0f);
        var lod0 = baseMesh.Lod(0);
        var (p, _) = CpuSkin.Apply(lod0, pose.Skin);
        var plan = new Vector3[p.Length];
        for (var i = 0; i < p.Length; i++) plan[i] = p[i] / unit;
        return (plan, lod0.IndicesCcw);
    }

    /// <summary>
    /// The one gate this file keeps: on every race, the bare body's REST-pose depth at the armpit and chest-side
    /// rays is read and printed; a ray meeting NO second surface (null) is the gap CLOSED (S2.P1-1's own finding,
    /// "gone on four of the five peoples" - the expected, good outcome at rest, never a fault), and a ray that does
    /// meet one (a thin pinch still open, as Solteria's chest side reads) must stay under <see cref="RestGapCeiling"/>,
    /// fixed from S2.P1-1's own prior figures (0-0.0229). The point of the gate is negative: it records that the OLD
    /// "60% open" reading cannot hold here (the body itself has almost nothing to be open), so a later gate that
    /// tries to re-impose it on these two rays without first widening the body is wrong, not the test. A sanity
    /// check guards the measurement itself: if EVERY race read null, the ray logic could be silently missing every
    /// second surface rather than genuinely finding none, so at least one race must read a finite depth.
    /// </summary>
    [Fact]
    public void TheBareBodysRestPoseGapIsNearlyClosedOnEveryRace()
    {
        var bad = new List<string>();
        var finite = 0;
        foreach (var (race, head) in Races)
        {
            var (p, tris) = Posed(race, head);
            foreach (var (name, part, s, theta) in Rays)
            {
                var (o, d) = Axis(race, head, part, s, theta);
                var depth = BareDepth(p, tris, o, d);
                _out.WriteLine($"{race} {name} (rest {PlayerLook.DefaultSplayDeg:0}deg): bare depth {(depth is { } v ? v.ToString("0.0000") : "closed (no second surface)")}");
                if (depth is not { } dv) continue;
                finite++;
                if (dv > RestGapCeiling) bad.Add($"{race} {name}: bare depth {dv:0.0000} exceeds the ceiling {RestGapCeiling:0.000} (S2.P1-1's own figures were 0-0.0229)");
            }
        }
        Assert.True(finite > 0, "every race read a closed gap: the ray logic may be missing the second surface rather than genuinely finding none");
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    /// <summary>The mutation named in this file's own header: reading the BIND splay in place of the look's rest
    /// splay reopens the gap (S2.P1-1's own figure for Planoman's chest side, 0.0825, well over the ceiling), so the
    /// gate above is not vacuously green regardless of pose.</summary>
    [Fact]
    public void TheBindSplayVersionIsOverTheCeiling()
    {
        var world = PeopleWorld.Shipped.Value;
        var baseMesh = world.Base(KitCatalog.Planoman, "standard", "round");
        var unit = baseMesh.Recipe.Unit;
        var bind = (float)PeopleShipped.Catalog.Value.BindSplayDeg;
        var pose = world.Rest(KitCatalog.Planoman, "standard", "round", bind, 0f, 0f, 0f);
        var lod0 = baseMesh.Lod(0);
        var (p, _) = CpuSkin.Apply(lod0, pose.Skin);
        var plan = new Vector3[p.Length];
        for (var i = 0; i < p.Length; i++) plan[i] = p[i] / unit;
        var (o, d) = Axis(KitCatalog.Planoman, "round", "torso", 0.60, 90);
        var depth = BareDepth(plan, lod0.IndicesCcw, o, d);
        _out.WriteLine($"planoman chest.side at bind {bind:0}deg: bare depth {(depth is { } v ? v.ToString("0.0000") : "no entry")}");
        Assert.True(depth is { } dv && dv > RestGapCeiling, "the bind-pose chest-side gap must read over the ceiling, or the mutation cannot be shown");
    }
}
