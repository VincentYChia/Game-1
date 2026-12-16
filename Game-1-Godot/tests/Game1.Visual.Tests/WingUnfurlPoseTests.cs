using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;
using static Game1.Godot.BodyPoseMath;

namespace Game1.Visual.Tests;

/// <summary>
/// THE ANGEL UNFURL ON THE SHIPPED SOLTERIA (LC10; the owner, 2026-10-16: "the wings shouldn't unfurl like an insect but
/// like an angel"). WingUnfurlTests (Core) holds the timing grammar and the animator's checks on the stages; this file
/// holds what only a posed body shows, on the shipped kit's Solteria at every build, bare (spec 9.4's look):
///   * EVERY FRAME REACHES ITS STAGED TURN. At progress 0, 0.05, ..., 1 every wing joint's turn is the one its stage
///     writes (its spread angles times the stage's out and back fractions at that progress), within T41's 0.1 degrees
///     after the solver's clamp: a stage whose overshoot crossed the Wing limit (cone 80, twist 30, fact 110) would be
///     cut silently mid-unfurl, the follow-through flattened where nobody looks. A holdParent joint (the tail) is
///     measured in body space, against spine.2, so the Wing cone checks its turn RELATIVE to the blade it hangs from
///     (a secondary that keeps hanging while the arm rises 66 degrees has turned about 66 against it). A fixture whose
///     primaries (wing.vane5, riding the blade, staged "tips") open 75 degrees (its 1.12 overshoot is 84) must fail.
///   * NO FRAME OF THE UNFURL TOUCHES. T41 checks contacts at spread 0 and 1 only; the gather, the sweep and the
///     overshoot happen between. At progress 0.1, ..., 0.9, in rest, walk8 and run8, no vertex of one wing is inside the
///     other wing, nor any wing part inside the torso, an arm or a hand, both ways (T41's own measure: RaceRigid.Depth
///     over posed triangle sets, grouped by wing bone). A fixture whose elbow gathers inward (its out key -1 at 0.15:
///     the blades cross behind the head) must fail.
///   * THE SPREAD IS AN ANGEL'S, NOT AN INSECT'S. At spread 1 the wing tips stand at least TipsOverCrown (0.15 tiles)
///     above the crown, both placed by the solver's BodyLocal (lifted, "tips high"), and the wings reach at least
///     BroadOverRest (1.5) times their rest half-width (broad). Revision 3's D94 spread (75 out and 18 back at the
///     root, the tail folded 30 back, every joint on the linear blend), the flat sideways opening the owner rejected,
///     must fail the first.
///   * THE WING SINKS BEFORE IT RISES (LC10-fix; the review: LC10's 7 degree dip on a strut the blade hides did not
///     read; rule 4, "move with anticipation"). The wings' mass centre (the mean of every wing vertex, through
///     BodyLocal) drops at least SinkFloor (0.05 tiles) under its rest height somewhere in progress (0, 0.4], and the
///     spread lifts it above the rest. A fixture with the gather keys flattened (the shoulder's and the elbow's first
///     out keys at 0) must fail.
///   * THE OVERSHOOT STAYS WITHIN ONE STEP OF THE STORED REACH (LC10-fix; review 2 N28: the stored unfurled hitboxes are
///     the owner's, D196, and T39 holds the SETTLED spread to them). The follow-through frames reach past the settled
///     spread for a moment; RaceTree.HitRadius of the largest reach over the whole unfurl must be at most one 0.02 step
///     over the stored hit.unfurled.radius, so the later combat engine, which reads the settled radius, is never more
///     than 0.02 tiles short of what is drawn (D199's stated rule). A fixture whose fourth group overshoots 1.3 must
///     fail.
///
/// Mutations that turn this file red (each run once, seen red, restored with cp; scratchpad/w13/appendixA/LC10.md): the
/// solver's out fraction replaced by the progress (BodyPose.People.cs: fo = s) - EveryFrameReachesItsStagedTurn;
/// PeopleRace.Wings' root rule back to ".0 and no holdParent" - TheRestYieldTurnsOnlyTheChainsRoot. The three fixtures
/// above are each file's own red twin, run every time.
/// </summary>
public class WingUnfurlPoseTests
{
    private readonly ITestOutputHelper _out;
    public WingUnfurlPoseTests(ITestOutputHelper output) => _out = output;

    private const float AngleTol = 0.1f;            // T41's "within 0.1 degrees after the solver's clamp"
    private const double TipsOverCrown = 0.15;      // tiles: spread, the tips stand clear above the head
    private const double BroadOverRest = 1.5;       // spread half-width over rest half-width
    private const double SinkFloor = 0.05;          // tiles: the gather lowers the wings' mass centre at least this much
    private const double OvershootStep = 0.02;      // the hit grid's step: the transient's radius is at most one over the stored
    private const string Race = "solteria";

    private static PeopleWorld Shipped => PeopleWorld.Shipped.Value;

    // ---- posing --------------------------------------------------------------------------------------------------

    private static (BodyPoseSolver Solver, BodyRig Rig) Pose(PeopleWorld w, string build, float spread)
    {
        var head = RaceHit.HeadOf(w, Race);
        var (splay, _) = RaceHit.WidestSplay(w, Race);
        var b = w.Base(Race, build, head);
        var rig = w.Rig(Race, build, head);
        var s = new BodyPoseSolver(rig, b.Recipe, PeopleWorld.Cfg, 0f, SpawnReason.Streamed);
        var input = new PoseInput
        {
            Dt = 1f / 60f, CameraDistance = 5f, SpeedNominal = 6f, HpFrac = 1f, Alive = true, Ai = BodyAiState.Idle,
            Phase = BodyAttackPhase.Idle, StrikeU = float.NaN, StatusHue = Colors.White,
            People = new PeopleInput
            {
                Motion = PeopleMotion.From(RaceTree.MotionFor(w.Kit, Race)), BindSplayDeg = (float)w.Kit.BindSplayDeg,
                ArmSplayDeg = (float)splay, FacingOverrideDeg = 0f, Wings = PeopleRace.Wings(w.Kit, Race, 0f, 0f), WingSpread01 = spread,
            },
        };
        for (var t = 1; t <= 30; t++) { input.Tick = t; s.Solve(input, (_, _) => 0f); }
        return (s, rig);
    }

    private static Quaternion Turn(float side, float outDeg, float backDeg)
        => Norm(Mul(AxisDeg(Vector3.Up, -side * backDeg), AxisDeg(Vector3.Right, side * outDeg)));

    private static float DegBetween(Quaternion a, Quaternion b) => Mathf.RadToDeg(Angle(Norm(Mul(Inv(a), b))));

    private static Quaternion RelativeTo(BodyPoseSolver s, int ancestor, int j)
        => Norm(Mul(Inv(RotOf(s.JointGlobals[ancestor].Basis)), RotOf(s.JointGlobals[j].Basis)));

    /// <summary>Every miss of one world's staged turns at every sampled progress and build, one line each.</summary>
    private IEnumerable<string> TurnFails(PeopleWorld w)
    {
        var spread = RaceTree.WingsFor(w.Kit, Race);
        var stages = w.Kit.Motion.WingUnfurl.Stages;
        var worst = 0f;
        foreach (var build in RaceTree.BuildsOf(w.Kit, Race).Keys)
            for (var k = 0; k <= 20; k++)
            {
                var p = k / 20f;
                var (s, rig) = Pose(w, build, p);
                var spine2 = rig.IndexOf("spine.2");
                foreach (var (key, row) in spread)
                    foreach (var (side, sign) in new[] { ("R", 1f), ("L", -1f) })
                    {
                        var id = key.Replace(".X.", $".{side}.", StringComparison.Ordinal);
                        var j = rig.IndexOf(id);
                        if (j <= 0) { yield return $"{build}: the rig has no joint {id}"; continue; }
                        var st = row.Stage is { } n && stages.TryGetValue(n, out var x) ? x : null;
                        var fo = (float)WingUnfurl.Evaluate(st?.Out, p);
                        var fb = (float)WingUnfurl.Evaluate(st?.Back, p);
                        var want = Turn(sign, (float)row.OutDeg * fo, (float)row.BackDeg * fb);
                        var got = row.HoldParent ? RelativeTo(s, spine2, j) : RelativeTo(s, rig.Parents[j], j);
                        var err = DegBetween(want, got);
                        worst = MathF.Max(worst, err);
                        if (!(err < AngleTol))
                            yield return $"{build} progress {p:0.00}: {id} misses its staged turn ({row.OutDeg * fo:0.##} out, {row.BackDeg * fb:0.##} back) by {err:0.###} degrees";
                    }
            }
        _out.WriteLine($"{w.Name}: the largest miss of a staged turn over every frame: {worst:0.#####} degrees");
    }

    [Fact]
    public void EveryFrameReachesItsStagedTurn()
    {
        var fails = TurnFails(Shipped).ToList();
        Assert.True(fails.Count == 0, string.Join("\n", fails.Take(20)));

        // The fixture: the primaries opened to 75 degrees against the blade, whose 1.12 overshoot (84) crosses the Wing cone.
        var past = Shipped.Derive("primaries-past-the-cone", j => j["races"]![Race]!["motion"]!["wings"]!["spread"]!["wing.vane5.X.0"]!["outDeg"] = 75);
        var red = TurnFails(past).ToList();
        _out.WriteLine($"fixture (the primaries at 75): {red.Count} misses; first: {red.FirstOrDefault()}");
        Assert.NotEmpty(red);
    }

    /// <summary>
    /// The pauldron's rest yield (fit.wingYield, D94) reaches each wing CHAIN's root only: with a yield of (8, 6) the
    /// blade's root rests at (8, 6) and every other wing joint - the blade's elbow, the tail, and LC10's vanes, whose
    /// keys also end ".0" but whose bones hang from the blade or the tail - rests at the bind, so the folded vanes stay
    /// inside the arch whatever the look wears. The ".0" rule alone (revision 3's) gives every vane the yield too.
    /// </summary>
    [Fact]
    public void TheRestYieldTurnsOnlyTheChainsRoot()
    {
        var wings = PeopleRace.Wings(Shipped.Kit, Race, 8f, 6f);
        var vanes = wings.Joints.Keys.Where(k => k.StartsWith("wing.vane", StringComparison.Ordinal)).ToList();
        Assert.True(vanes.Count >= 2, $"the Solteria wing has {vanes.Count} vane joints");
        foreach (var (key, j) in wings.Joints.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            _out.WriteLine($"{key}: rest ({j.RestOutDeg}, {j.RestBackDeg}), spread ({j.SpreadOutDeg}, {j.SpreadBackDeg}), holdParent {j.HoldParent}, staged {j.Stage is not null}");
            var root = key == "wing.X.0";
            Assert.True((j.RestOutDeg, j.RestBackDeg) == (root ? (8f, 6f) : (0f, 0f)),
                        $"{key} rests at ({j.RestOutDeg}, {j.RestBackDeg}); only the chain's root, wing.X.0, takes the yield");
        }
    }

    /// <summary>
    /// LC10-fix (the review: PeopleRace.Wings found a key's bone by replacing ".X" anywhere in it): a side-free wing key
    /// names its right-side bone SEGMENT by segment, the first side segment after the first replaced, the joint index
    /// dropped, so an id that holds ".X" inside another segment is never rewritten; a key with no side segment or no index
    /// names none. The raw Replace would turn "fin.Xtra.X.0" into "fin.Rtra.R", the first case below.
    /// </summary>
    [Theory]
    [InlineData("fin.Xtra.X.0", "fin.Xtra.R")]
    [InlineData("wing.vane2.X.0", "wing.vane2.R")]
    [InlineData("wing.X.1", "wing.R")]
    [InlineData("wing.R.1", "wing.R")]
    [InlineData("wingtail.L.0", "wingtail.R")]
    [InlineData("wing.0", null)]
    [InlineData("crest.top.0", null)]
    public void AWingKeyNamesItsBoneBySegment(string key, string? bone)
        => Assert.Equal(bone, PeopleRace.BoneOfWingKey(key));

    // ---- contacts over the unfurl --------------------------------------------------------------------------------

    /// <summary>T41's contact measure (RaceHit.Wings) over the given progresses and every hard pose of one build: every
    /// pair of wing bone groups that are twins, and every wing group against the torso, the arms and the hands.</summary>
    private static List<string> Contacts(PeopleWorld w, string build, IEnumerable<float> progresses)
    {
        var head = RaceHit.HeadOf(w, Race);
        var (splay, _) = RaceHit.WidestSplay(w, Race);
        var f = w.Assemble(RaceHit.Bare(w, Race, build, head, splay), 0);
        var b = f.Base;
        var lod0 = b.Lod(0);
        var parts = f.BaseParts;
        var anatomy = RaceFeatures.AnatomyParts(f);
        var wingParts = RaceHit.WingParts(b.Recipe);
        var boneOf = b.Recipe.Parts.Where(p => wingParts.Contains(p.Id))
                      .ToDictionary(p => p.Id, p => BodyRules.TryParseJoint(p.Rides!, out var bone, out _) ? bone : "", StringComparer.Ordinal);
        bool IsWing(int v) => wingParts.Contains(parts[v]);
        bool IsBody(int v) => !IsWing(v) && !anatomy.Contains(parts[v]);
        var kinds = b.Kinds[0]!;
        var tris = lod0.IndicesCcw.Concat(lod0.FlameIndicesCcw).ToArray();
        int[] TrisOf(Func<int, bool> keep)
        {
            var list = new List<int>();
            for (var t = 0; t + 2 < tris.Length; t += 3)
                if (keep(tris[t]) && keep(tris[t + 1]) && keep(tris[t + 2])) list.AddRange(new[] { tris[t], tris[t + 1], tris[t + 2] });
            return list.ToArray();
        }
        var groups = wingParts.Select(id => boneOf[id]).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal)
                              .ToDictionary(bone => bone, bone => TrisOf(v => IsWing(v) && boneOf[parts[v]] == bone), StringComparer.Ordinal);
        var regions = new (string Name, PeopleVertexKind Kind, int Side)[]
        {
            ("torso", PeopleVertexKind.Torso, 0), ("arm.R", PeopleVertexKind.Arm, 1), ("arm.L", PeopleVertexKind.Arm, -1),
            ("hand.R", PeopleVertexKind.Hand, 1), ("hand.L", PeopleVertexKind.Hand, -1),
        }.Select(r => (r.Name, Tris: TrisOf(v => IsBody(v) && kinds[v] == (byte)r.Kind && (r.Side == 0 || Math.Sign(lod0.Positions[v].Z) == r.Side)))).ToArray();
        var pairs = new List<(string A, int[] TA, string B, int[] TB)>();
        foreach (var (bone, t) in groups)
        {
            if (bone.EndsWith(".R", StringComparison.Ordinal) && groups.TryGetValue(bone[..^1] + "L", out var twin)) pairs.Add((bone, t, bone[..^1] + "L", twin));
            foreach (var (name, rt) in regions) pairs.Add((bone, t, name, rt));
        }
        var contacts = new List<string>();
        foreach (var spread in progresses)
            foreach (var pose in w.HardPoses(Race, build, head, (float)splay, 0f, 0f, spread))
            {
                var (pp, nn) = CpuSkin.Apply(lod0, pose.Skin);
                foreach (var (a, ta, bb, tb) in pairs)
                {
                    if (ta.Length == 0 || tb.Length == 0) continue;
                    var bvhA = new TriBvh(pp, nn, ta);
                    var bvhB = new TriBvh(pp, nn, tb);
                    if (!bvhA.BoxesOverlap(bvhB, 0f)) continue;
                    var depth = Math.Max(RaceRigid.Depth(ta.Distinct().Select(v => pp[v]), bvhB, f.Unit), RaceRigid.Depth(tb.Distinct().Select(v => pp[v]), bvhA, f.Unit));
                    if (depth > 0) contacts.Add($"{build} progress {spread:0.0} {pose.Name}: {a} and {bb} meet, {depth:0.0000} plan units deep");
                }
            }
        return contacts;
    }

    private static readonly float[] Between = Enumerable.Range(1, 9).Select(k => k / 10f).ToArray();

    [Fact]
    public void NoFrameOfTheUnfurlTouches()
    {
        var w = Shipped;
        var all = RaceTree.BuildsOf(w.Kit, Race).Keys.SelectMany(b => Contacts(w, b, Between)).ToList();
        _out.WriteLine($"shipped: {all.Count} contacts over progress 0.1..0.9 in every hard pose of every build");
        Assert.True(all.Count == 0, string.Join("\n", all.Take(20)));

        // The fixture: the elbow gathers inward before it opens (out key -1 at 0.15), so the blades cross behind the head.
        var gathered = w.Derive("elbow-gathers-inward", j => j["motion"]!["wingUnfurl"]!["stages"]!["elbow"]!["out"] =
            JsonNode.Parse("[[0, 0], [0.15, -1], [0.64, 1.1], [0.84, 1], [1, 1]]"));
        var red = Contacts(gathered, "standard", new[] { 0.1f, 0.15f, 0.2f });
        _out.WriteLine($"fixture (the elbow gathers inward): {red.Count} contacts; first: {red.FirstOrDefault()}");
        Assert.NotEmpty(red);
    }

    // ---- the spread's shape --------------------------------------------------------------------------------------

    internal sealed record SpreadRow(string Build, double Crown, double TipY, double RestHalf, double SpreadHalf, double SpreadReach, double MaxReach, double MaxReachAt,
                                     double RestCentre, double LowCentre, double LowAt, double SpreadCentre, double Stored, double TransientRadius);

    /// <summary>One build's spread measures (tiles): the crown (the body's top, no wing), the wing tips' top at spread 1
    /// (both through BodyLocal), the wings' lateral half-width at rest and spread (largest |z|), the wings' horizontal
    /// reach at spread 1 and its largest over the sampled unfurl; the wings' mass-centre height at rest, its lowest over
    /// progress (0, 0.4] and at spread (through BodyLocal); the stored hit.unfurled.radius and the hit radius of the
    /// largest reach (RaceTree.HitRadius against <paramref name="reference"/>, T39's R_ref(Planoman, standard)).</summary>
    private static SpreadRow Measure(PeopleWorld w, string build, double reference)
    {
        var head = RaceHit.HeadOf(w, Race);
        var (splay, _) = RaceHit.WidestSplay(w, Race);
        var f = w.Assemble(RaceHit.Bare(w, Race, build, head, splay), 0);
        var lod0 = f.Base.Lod(0);
        var parts = f.BaseParts;
        var wingParts = RaceHit.WingParts(f.Base.Recipe);
        var anatomy = RaceFeatures.AnatomyParts(f);
        var wingVerts = Enumerable.Range(0, parts.Length).Where(v => wingParts.Contains(parts[v])).ToArray();
        var bodyVerts = Enumerable.Range(0, parts.Length).Where(v => !wingParts.Contains(parts[v]) && !anatomy.Contains(parts[v])).ToArray();
        (Vector3[] P, Transform3D Local) At(float spread)
        {
            var (skin, local) = RaceHit.RestWithLocal(w, Race, build, head, splay, spread);
            return (CpuSkin.Apply(lod0, skin).Item1, local);
        }
        var (p0, l0) = At(0f);
        var (p1, l1) = At(1f);
        var crown = bodyVerts.Max(v => (l0 * p0[v]).Y);
        var tipY = wingVerts.Max(v => (l1 * p1[v]).Y);
        double Half(Vector3[] p) => wingVerts.Max(v => Math.Abs(p[v].Z));
        double Reach(Vector3[] p) => wingVerts.Max(v => Math.Sqrt(p[v].X * p[v].X + p[v].Z * p[v].Z));
        double Centre(Vector3[] p, Transform3D l) => wingVerts.Average(v => (double)(l * p[v]).Y);
        var max = 0.0;
        var maxAt = 0.0;
        for (var k = 1; k <= 20; k++)
        {
            var (pk, _) = At(k / 20f);
            var r = Reach(pk);
            if (r > max) { max = r; maxAt = k / 20.0; }
        }
        var low = double.MaxValue;
        var lowAt = 0.0;
        for (var k = 1; k <= 16; k++)
        {
            var (pk, lk) = At(k / 40f);
            var c = Centre(pk, lk);
            if (c < low) { low = c; lowAt = k / 40.0; }
        }
        var stored = RaceTree.HitOf(w.Kit, Race, build).UnfurledRadius ?? double.NaN;
        return new SpreadRow(build, crown, tipY, Half(p0), Half(p1), Reach(p1), max, maxAt,
                             Centre(p0, l0), low, lowAt, Centre(p1, l1), stored, RaceTree.HitRadius(max, reference));
    }

    private static IEnumerable<string> ShapeFails(SpreadRow r)
    {
        if (!(r.TipY - r.Crown >= TipsOverCrown))
            yield return $"{r.Build}: spread, the wing tips stand {r.TipY - r.Crown:0.000} tiles over the crown, under {TipsOverCrown} (not lifted: the insect's sideways opening)";
        if (!(r.SpreadHalf >= BroadOverRest * r.RestHalf))
            yield return $"{r.Build}: spread, the wings reach {r.SpreadHalf:0.000} to a side, under {BroadOverRest} x the rest {r.RestHalf:0.000} (not broad)";
        if (!(r.RestCentre - r.LowCentre >= SinkFloor))
            yield return $"{r.Build}: the wings' mass centre sinks only {r.RestCentre - r.LowCentre:0.000} tiles before it rises, under {SinkFloor} (no anticipation)";
        if (!(r.SpreadCentre > r.RestCentre))
            yield return $"{r.Build}: spread, the wings' mass centre {r.SpreadCentre:0.000} is not above the rest {r.RestCentre:0.000} (the wing does not rise)";
        if (!(r.TransientRadius <= r.Stored + OvershootStep + 1e-9))
            yield return $"{r.Build}: the unfurl's largest reach {r.MaxReach:0.0000} (progress {r.MaxReachAt:0.00}) is hit radius {r.TransientRadius:0.00}, more than one {OvershootStep} step over the stored {r.Stored:0.00} (the overshoot outruns the hitbox)";
    }

    [Fact]
    public void TheSpreadIsAnAngelsNotAnInsects()
    {
        var w = Shipped;
        var reference = RaceHit.Measure(w, KitCatalog.Planoman, "standard").RRef;
        var fails = new List<string>();
        foreach (var build in RaceTree.BuildsOf(w.Kit, Race).Keys)
        {
            var r = Measure(w, build, reference);
            _out.WriteLine($"{build}: crown {r.Crown:0.0000}, spread tips {r.TipY:0.0000} (+{r.TipY - r.Crown:0.0000}); half-width rest {r.RestHalf:0.0000} spread {r.SpreadHalf:0.0000} (x{r.SpreadHalf / r.RestHalf:0.00}); reach spread {r.SpreadReach:0.0000}, over the unfurl {r.MaxReach:0.0000} at progress {r.MaxReachAt:0.00} = hit radius {r.TransientRadius:0.00} (stored unfurled.radius {r.Stored:0.00}); mass centre rest {r.RestCentre:0.0000}, lowest {r.LowCentre:0.0000} at {r.LowAt:0.000} (sinks {r.RestCentre - r.LowCentre:0.0000}), spread {r.SpreadCentre:0.0000}");
            fails.AddRange(ShapeFails(r));
        }
        Assert.True(fails.Count == 0, string.Join("\n", fails));

        // The flat gather: the shoulder's and the elbow's first out keys at 0, so the wing only rises.
        var flat = w.Derive("no-gather", j =>
        {
            var st = j["motion"]!["wingUnfurl"]!["stages"]!;
            st["shoulder"]!["out"]![1]![1] = 0;
            st["elbow"]!["out"]![1]![1] = 0;
        });
        var rf = Measure(flat, "standard", reference);
        var redFlat = ShapeFails(rf).ToList();
        _out.WriteLine($"fixture (no gather): sinks {rf.RestCentre - rf.LowCentre:0.0000}; {string.Join(" | ", redFlat)}");
        Assert.Contains(redFlat, x => x.Contains("no anticipation", StringComparison.Ordinal));

        // The runaway follow-through: the fourth group overshoots 1.3, past the stored reach by more than a step.
        var runaway = w.Derive("vane4-overshoots", j => j["motion"]!["wingUnfurl"]!["stages"]!["vane4"]!["out"]![2]![1] = 1.3);
        var ro = Measure(runaway, "standard", reference);
        var redRun = ShapeFails(ro).ToList();
        _out.WriteLine($"fixture (vane4 overshoots 1.3): transient {ro.MaxReach:0.0000} = {ro.TransientRadius:0.00}; {string.Join(" | ", redRun)}");
        Assert.Contains(redRun, x => x.Contains("outruns the hitbox", StringComparison.Ordinal));

        // The insect: revision 3's D94 spread on the linear blend (and none of LC10's vanes turning).
        var insect = w.Derive("d94-insect", j =>
        {
            var spread = j["races"]![Race]!["motion"]!["wings"]!["spread"]!.AsObject();
            foreach (var (_, row) in spread) { row!["outDeg"] = 0; row["backDeg"] = 0; row.AsObject().Remove("stage"); }
            spread["wing.X.0"]!["outDeg"] = 75; spread["wing.X.0"]!["backDeg"] = 18;
            spread["wingtail.X.0"]!["backDeg"] = 30;
        });
        var r0 = Measure(insect, "standard", reference);
        var red = ShapeFails(r0).ToList();
        _out.WriteLine($"fixture (D94's insect opening): tips +{r0.TipY - r0.Crown:0.0000} over the crown; {string.Join(" | ", red)}");
        Assert.Contains(red, x => x.Contains("not lifted", StringComparison.Ordinal));
    }
}
