using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using Game1.Core.Combat;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;
using static Game1.Godot.BodyPoseMath;

namespace Game1.Visual.Tests;

/// <summary>
/// THE WINGS STAND AND SPREAD: T41's POSE ROWS (PEOPLE_AND_GEAR_BUILD_SPEC revision 3, D94, 5.7's wing layer,
/// T41; task S2). The shipped-Solteria half of T41 (the arch over the head, the span, the blade-to-body distances,
/// the nameplate's apex) is W2e's, in RaceHitTests; this file proves the layer itself on rigs that exist today.
///
/// The winged rigs: void_archon, an enemy biped whose wing.R (role Wing, joints wing.R.0 and wing.R.1, parent
/// spine.2, mirrored) is the creature vocabulary the Solteria reuse (fact 99), resolved exactly as the game
/// resolves it; and a test-only copy of its species row with a wingtail.R bone added (a child of wing.R's joint 1,
/// mirrored, one joint), injected through BodyResolver.ResolveRow, the seam the people bases use (W1a). Both are
/// posed with PoseInput.People set, which no enemy ever does. The wingless rig is the Planoman standard base,
/// PeopleKit.BaseRecipe("standard", "round") (W1c).
///
/// Every expected number is written here from the spec, never read back from the code under test: a joint's turn
/// is "out" about the body's forward axis then "back" about the vertical, right written and left mirrored (5.7),
/// each angle interpolated linearly by WingSpread01; out tips an up-standing blade toward its own side and back
/// turns an outspread chain toward -X (checked as directions, not only as quaternions); a holdParent joint's turn
/// is in body space (measured against spine.2, its first unturned ancestor); the Wing limit is cone 80, twist 30
/// (fact 110, read from the rig and typed here). Angles are measured from the posed JointGlobals: a joint's local
/// rotation is inverse(parent global) x global, which is the clamped local the solver composed.
///
/// Mutations that turn this file red (S2's records hold the runs):
///   * the layer run on every body with People null and a spread of 1 (a BodyPose.cs call site handing
///     PeopleRestSplay a winged input when People is null) - PeopleNullPosesAsTheGolden (and T17);
///   * the out angle's sign flipped in the layer - SpreadOneReachesTheConfiguredTurn (the angle row) and
///     TheTurnsPointOutAndBack (the blade tips inward);
///   * the tail without holdParent (the flag ignored by the layer) - TheTailFoldsInBodySpace (the tails cross
///     behind the back: the distance row; and the body-space angle row);
///   * a spread of 85 degrees configured in the angle row - SpreadOneReachesTheConfiguredTurn (clamped to the
///     cone, the angle row misses by more than 0.1);
///   * the layer moved after the splay's early return - TheLayerRunsWithTheSplayAtTheBind.
/// </summary>
public class PeopleWingPoseTests
{
    private readonly ITestOutputHelper _out;
    public PeopleWingPoseTests(ITestOutputHelper output) => _out = output;

    private const float Dt = 1f / 60f;
    private const float AngleTol = 0.1f;                  // T41: "within 0.1 degrees after the solver's clamp"
    private const float WingCone = 80f, WingTwist = 30f;  // fact 110: creature-bodies.json animation.limits Wing
    private const string TailBodyId = "people.test.void_archon_wingtail";
    private static readonly ParallelOptions Par = new() { MaxDegreeOfParallelism = 8 };

    /// <summary>D94's design spread, as the Solteria row writes it (spec 3.1.10 motion.wings.spread): the blade's
    /// root 75 out and 18 back, its second joint still, the tail held in body space and folded 30 back.</summary>
    private static PeopleWings Design(float rootOut = 75f, float rootBack = 18f, bool tailHolds = true,
                                      float restOut = 0f, float restBack = 0f)
        => new(new Dictionary<string, PeopleWingJoint>
        {
            ["wing.X.0"] = new(restOut, restBack, rootOut, rootBack),
            ["wing.X.1"] = new(0f, 0f, 0f, 0f),
            ["wingtail.X.0"] = new(0f, 0f, 0f, 30f, tailHolds),
        });

    // =========================================================================================================
    // Bodies
    // =========================================================================================================

    private static readonly Lazy<BodyConfig> Cfg = new(() =>
    {
        var (cfg, warning, _) = BodyConfig.Load(Env.Root);
        Assert.True(cfg is not null, $"creature-bodies config did not load: {warning}");
        return cfg!;
    });

    private static readonly Lazy<KitCatalog> Kit = new(() =>
    {
        var (kit, warning, _) = KitCatalog.Load(Env.Root);
        Assert.True(kit is not null, $"humanoid-kit.json did not load: {warning}");
        return kit!;
    });

    private static readonly Lazy<EnemyDatabase> Enemies = new(() =>
    {
        var db = new EnemyDatabase();
        db.LoadFromFiles(Env.Root);
        UpdateLoader.LoadEnemyUpdates(Env.Root, db);
        return db;
    });

    private static (BodyRecipe Recipe, BodyRig Rig) Rigged(BodyRecipe recipe)
    {
        Assert.False(recipe.IsMiss, recipe.MissReason);
        return (recipe, BodyRig.Build(recipe, BodyMesher.Build(recipe, Cfg.Value, 0, Par).Rest, Cfg.Value));
    }

    private static EnemyDefinition Def(string id)
    {
        Assert.True(Enemies.Value.Enemies.TryGetValue(id, out var def), $"no enemy '{id}'");
        return def!;
    }

    /// <summary>void_archon as the game resolves it (its species row through BodyResolver.Resolve).</summary>
    private static readonly Lazy<(BodyRecipe Recipe, BodyRig Rig)> Archon
        = new(() => Rigged(BodyResolver.Resolve(Def("void_archon"), Cfg.Value, Env.Rows)));

    /// <summary>
    /// The test-only copy: void_archon's species row as creature-species-void.json holds it, with one bone added,
    /// wingtail.R (role Wing, parent wing.R at its joint 1, mirrored, one joint), hanging from the blade's joint
    /// down and a little back, as the Solteria tail hangs from its blade (spec 3.1.10 addBones). No part rides it:
    /// the pose is what is measured, and a part would only add a mesh. Parsed by the loaded config and injected
    /// into the species route, so cfg.Species is untouched.
    /// </summary>
    private static readonly Lazy<(BodyRecipe Recipe, BodyRig Rig)> Tailed = new(() =>
    {
        const string file = "creature-species-void.json";
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(Env.Root, "Definitions.JSON", file)))!.AsObject();
        var row = (JsonObject)root["species"]!["void_archon"]!.DeepClone();
        var wing = row["bones"]!.AsArray().Single(b => (string?)b!["id"] == "wing.R")!;
        var joint1 = wing["ctrl"]!.AsArray()[1]!.AsArray().Select(v => (double)v!).ToArray();
        // Written as JSON text and parsed, so its numbers are the loader's kind of node (a file's), never CLR ints.
        string P(double dx, double dy, double dz) => string.Create(CultureInfo.InvariantCulture,
            $"[{joint1[0] + dx:R}, {joint1[1] + dy:R}, {joint1[2] + dz:R}]");
        row["bones"]!.AsArray().Add(JsonNode.Parse(
            "{ \"id\": \"wingtail.R\", \"role\": \"Wing\", \"parent\": \"wing.R\", \"parentJoint\": 1, \"mirror\": true, " +
            $"\"joints\": [0], \"ctrl\": [{P(0, 0, 0)}, {P(-0.03, -0.20, 0.01)}, {P(-0.06, -0.42, 0)}] }}"));
        var notices = new List<string>();
        var parsed = Cfg.Value.ParseSpeciesRow(row, TailBodyId, file, notices);
        Assert.True(notices.Count == 0, "the tailed copy parsed with notices: " + string.Join(" | ", notices));
        return Rigged(BodyResolver.ResolveRow(TailBodyId, parsed, Cfg.Value, Env.Rows));
    });

    /// <summary>The wingless rig: the Planoman standard base exactly as the game builds it (W1c).</summary>
    private static readonly Lazy<(BodyRecipe Recipe, BodyRig Rig)> Planoman = new(() =>
    {
        var recipe = new PeopleKit(Kit.Value, Cfg.Value, Env.Rows, Par).BaseRecipe("standard", "round", out var notices);
        Assert.True(notices.Count == 0, "the base row parsed with notices: " + string.Join(" | ", notices));
        return Rigged(recipe);
    });

    private static BodyPoseSolver Solver((BodyRecipe Recipe, BodyRig Rig) b)
        => new(b.Rig, b.Recipe, Cfg.Value, 0.25f, SpawnReason.Streamed);

    private static PoseInput Input(PeopleInput? people) => new()
    {
        Dt = Dt, CameraDistance = 5f, SpeedNominal = 6f, HpFrac = 1f, Alive = true, Ai = BodyAiState.Idle,
        Phase = BodyAttackPhase.Idle, StrikeU = float.NaN, StatusHue = Colors.White, People = people,
    };

    /// <summary>A people input with the wings set and the arm splay away from the bind (the family's 6 against
    /// the kit's bind), so the splay's own statements run too, after the wing layer.</summary>
    private static PeopleInput Winged(PeopleWings wings, float spread, Action<PeopleInput>? set = null)
    {
        var p = new PeopleInput
        {
            Motion = PeopleMotion.From(Kit.Value.Motion), BindSplayDeg = (float)Kit.Value.BindSplayDeg, ArmSplayDeg = 6f,
            FacingOverrideDeg = 0f, Wings = wings, WingSpread01 = spread,
        };
        set?.Invoke(p);
        return p;
    }

    private static float Ground(double x, double z) => 0f;

    private static BodyPoseSolver Posed((BodyRecipe Recipe, BodyRig Rig) b, PeopleInput? people, int ticks = 20)
    {
        var s = Solver(b);
        var input = Input(people);
        for (var t = 1; t <= ticks; t++) { input.Tick = t; s.Solve(input, Ground); }
        return s;
    }

    // =========================================================================================================
    // Measures (all in joint space, the body's own frame)
    // =========================================================================================================

    private static int Joint(BodyRig rig, string id)
    {
        var j = rig.IndexOf(id);
        Assert.True(j > 0, $"{rig.Recipe.EnemyId} has no joint {id}");
        return j;
    }

    /// <summary>A joint's local rotation as posed: inverse(parent global) x its global.</summary>
    private static Quaternion LocalOf(BodyPoseSolver s, BodyRig rig, int j)
        => Norm(Mul(Inv(RotOf(s.JointGlobals[rig.Parents[j]].Basis)), RotOf(s.JointGlobals[j].Basis)));

    /// <summary>A joint's rotation relative to another (an ancestor): inverse(ancestor global) x its global.</summary>
    private static Quaternion RelativeTo(BodyPoseSolver s, int ancestor, int j)
        => Norm(Mul(Inv(RotOf(s.JointGlobals[ancestor].Basis)), RotOf(s.JointGlobals[j].Basis)));

    /// <summary>Spec 5.7's turn, typed from its words: "out" about the forward axis (+X), then "back" about the
    /// vertical (+Y), both fixed axes; right written (out tips +Y toward +Z, back carries +Z toward -X, so it is a
    /// negative turn about +Y), left mirrored (side -1 flips both).</summary>
    private static Quaternion Turn(float side, float outDeg, float backDeg)
        => Norm(Mul(AxisDeg(Vector3.Up, -side * backDeg), AxisDeg(Vector3.Right, side * outDeg)));

    private static float DegBetween(Quaternion a, Quaternion b) => Mathf.RadToDeg(Angle(Norm(Mul(Inv(a), b))));

    /// <summary>The swing (degrees) and signed twist (degrees) of a local about a twist axis, by the clamp's own
    /// split (BodyPoseMath.Clamp: twist = the rotation's projection on the axis, swing = q x inverse(twist)).</summary>
    private static (float Swing, float Twist) SwingTwist(Quaternion q, Vector3 axis)
    {
        q = Norm(q);
        var t = axis.Normalized();
        var p = q.X * t.X + q.Y * t.Y + q.Z * t.Z;
        var twist = Norm(new Quaternion(t.X * p, t.Y * p, t.Z * p, q.W));
        var swing = Norm(Mul(q, Inv(twist)));
        var tw = Mathf.RadToDeg(2f * MathF.Atan2(twist.X * t.X + twist.Y * t.Y + twist.Z * t.Z, twist.W));
        if (tw > 180f) tw -= 360f;
        if (tw < -180f) tw += 360f;
        return (Mathf.RadToDeg(Angle(swing)), tw);
    }

    /// <summary>The posed segment a one-joint bone draws: from its joint's pivot to its tip (the bone's last
    /// control point), both carried by the joint's global (skinning's rule: global x bind x rest point).</summary>
    private static (Vector3 A, Vector3 B) Segment(BodyPoseSolver s, BodyRig rig, int j)
    {
        var tip = rig.Chains[rig.ChainOfJoint(j)].Tip;
        return (s.JointGlobals[j].Origin, s.JointGlobals[j] * (rig.Binds[j] * tip));
    }

    /// <summary>The smallest distance between two segments (the closest-point solve of two lines, clamped).</summary>
    private static float SegmentDistance((Vector3 A, Vector3 B) p, (Vector3 A, Vector3 B) q)
    {
        var d1 = p.B - p.A; var d2 = q.B - q.A; var r = p.A - q.A;
        float a = d1.Dot(d1), e = d2.Dot(d2), f = d2.Dot(r);
        float sP, tQ;
        var c = d1.Dot(r);
        var bb = d1.Dot(d2);
        var den = a * e - bb * bb;
        sP = den > 1e-12f ? Math.Clamp((bb * f - c * e) / den, 0f, 1f) : 0f;
        tQ = (bb * sP + f) / e;
        if (tQ < 0f) { tQ = 0f; sP = Math.Clamp(-c / a, 0f, 1f); }
        else if (tQ > 1f) { tQ = 1f; sP = Math.Clamp((bb - c) / a, 0f, 1f); }
        return ((p.A + d1 * sP) - (q.A + d2 * tQ)).Length();
    }

    private static IEnumerable<(string Name, (BodyRecipe Recipe, BodyRig Rig) Body)> WingedRigs()
    {
        yield return ("void_archon", Archon.Value);
        yield return ("void_archon + wingtail", Tailed.Value);
    }

    // =========================================================================================================
    // The cases
    // =========================================================================================================

    /// <summary>
    /// T41: WingSpread01 = 0 leaves the wing joints at the bind. With the design wings set and no yield, every wing
    /// joint's posed local is the identity within 1e-4 degrees, and the whole pose is byte-equal to the same input
    /// with Wings = None (a zero turn is never posted, so the bind keeps its bits). Then the look's yield (8 out,
    /// 6 back on the root, fit.wingYield's pauldron numbers) is what spread 0 draws.
    /// </summary>
    [Fact]
    public void SpreadZeroLeavesTheBind()
    {
        foreach (var (name, b) in WingedRigs())
        {
            var with = Posed(b, Winged(Design(), 0f));
            var none = Posed(b, Winged(PeopleWings.None, 0f));
            Assert.True(with.JointGlobals.ToArray().SequenceEqual(none.JointGlobals.ToArray()),
                        $"{name}: spread 0 with no yield moved a joint");
            foreach (var side in new[] { "R", "L" })
                foreach (var id in new[] { $"wing.{side}.0", $"wing.{side}.1" })
                {
                    var got = Mathf.RadToDeg(Angle(LocalOf(with, b.Rig, Joint(b.Rig, id))));
                    _out.WriteLine($"{name} {id} at spread 0: {got:0.######} degrees from the bind");
                    Assert.True(got < 1e-4f, $"{name}: {id} is {got} degrees from the bind at spread 0");
                }

            var yielded = Posed(b, Winged(Design(restOut: 8f, restBack: 6f), 0f));
            foreach (var (side, sign) in new[] { ("R", 1f), ("L", -1f) })
            {
                var err = DegBetween(Turn(sign, 8f, 6f), LocalOf(yielded, b.Rig, Joint(b.Rig, $"wing.{side}.0")));
                Assert.True(err < AngleTol, $"{name}: wing.{side}.0 misses the yield (8 out, 6 back) by {err} degrees");
            }
        }
    }

    /// <summary>
    /// T41: WingSpread01 = 1 turns the wing joints by the configured out and back angles within 0.1 degrees after
    /// the solver's clamp: the root by (75, 18), both sides, mirrored; the blade's second joint (0, 0) stays at the
    /// identity; and between, each ANGLE is interpolated linearly (half way from a (8, 6) yield to (75, 18) is
    /// (41.5, 12), which a slerp of the two turns is not). The design turn sits inside the Wing limit: its swing and
    /// twist about the root's segment are under 80 and 30, so the clamp leaves it whole.
    /// </summary>
    [Fact]
    public void SpreadOneReachesTheConfiguredTurn()
    {
        const float outDeg = 75f, backDeg = 18f;   // D94 (mutation: 85 here, the cone cuts it, the row turns red)
        foreach (var (name, b) in WingedRigs())
        {
            var full = Posed(b, Winged(Design(outDeg, backDeg), 1f));
            var half = Posed(b, Winged(Design(outDeg, backDeg, restOut: 8f, restBack: 6f), 0.5f));
            foreach (var (side, sign) in new[] { ("R", 1f), ("L", -1f) })
            {
                var j0 = Joint(b.Rig, $"wing.{side}.0");
                var got = LocalOf(full, b.Rig, j0);
                var err = DegBetween(Turn(sign, outDeg, backDeg), got);
                var (sw, tw) = SwingTwist(got, b.Rig.TwistAxis(j0));
                _out.WriteLine($"{name} wing.{side}.0 at spread 1: {err:0.#####} degrees from ({outDeg}, {backDeg}); swing {sw:0.##}, twist {tw:0.##}");
                Assert.True(err < AngleTol, $"{name}: wing.{side}.0 misses ({outDeg} out, {backDeg} back) by {err} degrees");
                Assert.True(sw < WingCone && MathF.Abs(tw) < WingTwist, $"{name}: the design turn of wing.{side}.0 is on the Wing limit (swing {sw}, twist {tw})");

                var j1 = Joint(b.Rig, $"wing.{side}.1");
                var still = Mathf.RadToDeg(Angle(LocalOf(full, b.Rig, j1)));
                Assert.True(still < AngleTol, $"{name}: wing.{side}.1 (configured 0, 0) turned {still} degrees");

                var mid = DegBetween(Turn(sign, 41.5f, 12f), LocalOf(half, b.Rig, j0));
                _out.WriteLine($"{name} wing.{side}.0 at spread 0.5 from a (8, 6) yield: {mid:0.#####} degrees from (41.5, 12)");
                Assert.True(mid < AngleTol, $"{name}: wing.{side}.0 at spread 0.5 misses (41.5, 12) by {mid} degrees");
            }
        }
    }

    /// <summary>
    /// The turn's sense, read as directions rather than against a quaternion typed with the same convention: at
    /// spread 1 with out only (60, 0), the root's local carries the up axis toward the joint's own side (+Z for R,
    /// -Z for L: the blade tips outward); with back only (0, 40), it carries the side axis (+Z for R) toward -X
    /// (the chain turns backward). A flipped out or back sign points the other way.
    /// </summary>
    [Fact]
    public void TheTurnsPointOutAndBack()
    {
        var b = Archon.Value;
        foreach (var (side, sign) in new[] { ("R", 1f), ("L", -1f) })
        {
            var j0 = Joint(b.Rig, $"wing.{side}.0");
            var tipped = Rot(LocalOf(Posed(b, Winged(Design(60f, 0f), 1f)), b.Rig, j0), Vector3.Up);
            var turned = Rot(LocalOf(Posed(b, Winged(Design(0f, 40f), 1f)), b.Rig, j0), new Vector3(0f, 0f, sign));
            _out.WriteLine($"wing.{side}.0: out 60 carries up to {tipped}; back 40 carries its side to {turned}");
            Assert.True(sign * tipped.Z > 0.8f, $"wing.{side}.0: out 60 tipped the up axis to {tipped}, not toward its side");
            Assert.True(turned.X < -0.6f, $"wing.{side}.0: back 40 turned its side axis to {turned}, not backward");
        }
    }

    /// <summary>
    /// T41's row "the layer runs with ArmSplayDeg == BindSplayDeg": the wing layer sits before the splay's early
    /// return (fact 110), so with the splay at the bind (and with both zero, a caller that sets neither) the root
    /// still reaches (75, 18).
    /// </summary>
    [Fact]
    public void TheLayerRunsWithTheSplayAtTheBind()
    {
        var bind = (float)Kit.Value.BindSplayDeg;
        foreach (var (name, b) in WingedRigs())
            foreach (var splay in new[] { bind, 0f })
            {
                var s = Posed(b, Winged(Design(), 1f, p => { p.ArmSplayDeg = splay; p.BindSplayDeg = splay; }));
                foreach (var (side, sign) in new[] { ("R", 1f), ("L", -1f) })
                {
                    var err = DegBetween(Turn(sign, 75f, 18f), LocalOf(s, b.Rig, Joint(b.Rig, $"wing.{side}.0")));
                    _out.WriteLine($"{name} splay {splay} = bind: wing.{side}.0 {err:0.#####} degrees from (75, 18)");
                    Assert.True(err < AngleTol, $"{name} with ArmSplayDeg == BindSplayDeg ({splay}): wing.{side}.0 misses (75, 18) by {err} degrees");
                }
            }
    }

    /// <summary>
    /// T41's tail row: a holdParent joint's angles are in body space. At spread 1 the tail's rotation relative to
    /// spine.2 (its first unturned ancestor) is (0 out, 30 back) within 0.1, both sides; and over a stand, a walk
    /// and a run (WingSpread01 1 throughout) each tail stays on its own side of the spine (its tip's z in
    /// spine.2's frame keeps its side's sign) and the two tails never meet (their smallest distance above 0.05
    /// tiles, against several tenths with the design). The same measure on a fixture whose tail does NOT hold its
    /// parent shows what it is for: the 75-degree out-turn swings each tail across the back into its mirror, the
    /// tips cross the midline and the two segments meet.
    /// </summary>
    [Fact]
    public void TheTailFoldsInBodySpace()
    {
        var b = Tailed.Value;
        var spine = Joint(b.Rig, "spine.2");
        var tails = new[] { ("R", 1f, Joint(b.Rig, "wingtail.R.0")), ("L", -1f, Joint(b.Rig, "wingtail.L.0")) };
        foreach (var (side, _, j) in tails)
            Assert.Equal(Joint(b.Rig, $"wing.{side}.1"), b.Rig.Parents[j]);

        // Apart, standing, walking and running.
        (float MinDistance, float WorstSide) Track(PeopleWings wings)
        {
            var s = Solver(b);
            var people = Winged(wings, 1f);
            var input = Input(people);
            var tick = 0;
            var min = float.MaxValue;
            var worst = float.MaxValue;
            void Leg(int ticks, PeopleGait gait, float speed)
            {
                people.Gait = gait;
                people.TravelWorld = new Vector3(speed, 0f, 0f);
                for (var i = 0; i < ticks; i++)
                {
                    tick++;
                    input.Tick = tick;
                    input.RootWorld += people.TravelWorld * Dt;
                    s.Solve(input, Ground);
                    var toSpine = s.JointGlobals[spine].AffineInverse();
                    var segR = Segment(s, b.Rig, tails[0].Item3);
                    var segL = Segment(s, b.Rig, tails[1].Item3);
                    min = MathF.Min(min, SegmentDistance(segR, segL));
                    worst = MathF.Min(worst, MathF.Min((toSpine * segR.B).Z, -(toSpine * segL.B).Z));
                }
            }
            Leg(30, PeopleGait.Walk, 0f);    // rest
            Leg(60, PeopleGait.Walk, 2f);    // walk
            Leg(60, PeopleGait.Run, 6f);     // run
            return (min, worst);
        }
        var (apart, onSide) = Track(Design());
        _out.WriteLine($"holdParent: the tails' smallest distance {apart:0.####} tiles; the tips' smallest own-side z {onSide:0.####}");
        Assert.True(apart > 0.05f, $"the two tails came within {apart} tiles of each other");
        Assert.True(onSide > 0f, $"a tail tip crossed the spine's midline (own-side z {onSide})");

        var (crossed, wrongSide) = Track(Design(tailHolds: false));
        _out.WriteLine($"fixture without holdParent: the tails' smallest distance {crossed:0.####} tiles; own-side z {wrongSide:0.####}");
        Assert.True(crossed < 0.01f && wrongSide < 0f,
                    $"the no-holdParent fixture kept its tails apart ({crossed} tiles, own-side z {wrongSide}): the distance row would not see a crossing");

        // The angle, in body space (after the distances, so a tail that crosses is reported as the crossing).
        var held = Posed(b, Winged(Design(), 1f));
        foreach (var (side, sign, j) in tails)
        {
            var err = DegBetween(Turn(sign, 0f, 30f), RelativeTo(held, spine, j));
            var (sw, tw) = SwingTwist(LocalOf(held, b.Rig, j), b.Rig.TwistAxis(j));
            _out.WriteLine($"wingtail.{side}.0 at spread 1: {err:0.#####} degrees from (0, 30) in body space; its local swing {sw:0.##}, twist {tw:0.##}");
            Assert.True(err < AngleTol, $"wingtail.{side}.0 misses (0 out, 30 back) in body space by {err} degrees");
        }
    }

    /// <summary>
    /// T41's clamp row: the Wing limit (cone 80, twist 30, fact 110) is the tuning ceiling and cuts silently. The
    /// rig carries that limit on every wing joint; a root configured 85 out comes out ON the limit (its swing at
    /// the cone or its twist at the range, within 0.05), inside it, and more than 0.1 degrees short of the
    /// configured turn, which is why the angle rows above assert the configured turn is reached.
    /// </summary>
    [Fact]
    public void TheClampIsTheCeiling()
    {
        foreach (var (name, b) in WingedRigs())
        {
            foreach (var id in b.Rig.JointIds.Where(i => i.StartsWith("wing", StringComparison.Ordinal)))
            {
                var lim = b.Rig.Limits[b.Rig.IndexOf(id)];
                Assert.True(lim is { HingeAxis: null } && lim.Cone == WingCone && lim.Twist == WingTwist,
                            $"{name}: {id}'s limit is {lim}, not the Wing cone {WingCone} / twist {WingTwist}");
            }
            var s = Posed(b, Winged(Design(85f, 0f), 1f));
            foreach (var (side, sign) in new[] { ("R", 1f), ("L", -1f) })
            {
                var j0 = Joint(b.Rig, $"wing.{side}.0");
                var got = LocalOf(s, b.Rig, j0);
                var (sw, tw) = SwingTwist(got, b.Rig.TwistAxis(j0));
                var miss = DegBetween(Turn(sign, 85f, 0f), got);
                _out.WriteLine($"{name} wing.{side}.0 configured 85 out: swing {sw:0.###}, twist {tw:0.###}, {miss:0.###} degrees short");
                Assert.True(sw <= WingCone + 0.05f && MathF.Abs(tw) <= WingTwist + 0.05f, $"{name}: wing.{side}.0 left the Wing limit (swing {sw}, twist {tw})");
                Assert.True(sw >= WingCone - 0.05f || MathF.Abs(tw) >= WingTwist - 0.05f, $"{name}: an 85-degree turn is not on the limit (swing {sw}, twist {tw})");
                Assert.True(miss > AngleTol, $"{name}: an 85-degree turn was reached ({miss} short): the clamp did not cut it");
            }
        }
    }

    /// <summary>
    /// T41: a wingless rig is unchanged and nothing throws. The Planoman base, a quadruped and a blob, posed with
    /// the design wings fully spread, are byte-equal joint for joint to the same input with Wings = None; and on
    /// void_archon a spread of 1 with no wing table moves nothing either (the spread alone names no joint).
    /// </summary>
    [Fact]
    public void WinglessRigIsUnchanged()
    {
        var bodies = new List<(string, (BodyRecipe, BodyRig))> { ("planoman standard", Planoman.Value) };
        foreach (var id in new[] { "wolf_grey", "slime_green" })
            bodies.Add((id, Rigged(BodyResolver.Resolve(Def(id), Cfg.Value, Env.Rows))));
        foreach (var (name, b) in bodies)
        {
            Assert.DoesNotContain(b.Item2.JointIds, i => i.StartsWith("wing", StringComparison.Ordinal));
            var with = Posed(b, Winged(Design(), 1f, p => { p.Gait = PeopleGait.Run; p.TravelWorld = new Vector3(6f, 0f, 0f); }), 60);
            var none = Posed(b, Winged(PeopleWings.None, 1f, p => { p.Gait = PeopleGait.Run; p.TravelWorld = new Vector3(6f, 0f, 0f); }), 60);
            Assert.True(with.JointGlobals.ToArray().SequenceEqual(none.JointGlobals.ToArray()) && with.BodyLocal == none.BodyLocal,
                        $"{name}: the wing layer moved a wingless body");
            _out.WriteLine($"{name}: {b.Item2.JointCount} joints, unchanged by the wings");
        }
        var a = Archon.Value;
        Assert.True(Posed(a, Winged(PeopleWings.None, 1f)).JointGlobals.ToArray()
                        .SequenceEqual(Posed(a, Winged(PeopleWings.None, 0f)).JointGlobals.ToArray()),
                    "void_archon: a spread with no wing table moved a joint");
    }

    /// <summary>
    /// T41: with People null, void_archon and inferno_drake (the enemies with wing bones) pose byte-equal to the
    /// enemy pose golden: their lines are recomputed through EnemyPoseGoldenTests' own builder and 300-tick script
    /// (called by reflection, so the script exists once) and compared with fixtures/enemy-pose-golden.txt. The same
    /// script with People set moves both hashes again when the design wings are spread (against the same input with
    /// Wings = None), so the measure this row uses sees the wing layer: it is untouched because it never runs.
    /// </summary>
    [Fact]
    public void PeopleNullPosesAsTheGolden()
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var build = typeof(EnemyPoseGoldenTests).GetMethod("Build", flags);
        var pose = typeof(EnemyPoseGoldenTests).GetMethod("Pose", flags);
        Assert.True(build is not null && pose is not null, "EnemyPoseGoldenTests no longer has Build and Pose");
        var golden = File.ReadAllLines(Path.Combine(BodyTestGates.GodotRoot, "tests", "Game1.Visual.Tests", "fixtures", "enemy-pose-golden.txt"))
                         .Select(l => l.Split(' '))
                         .Where(f => f.Length == 3)
                         .ToDictionary(f => f[0], f => f[2], StringComparer.Ordinal);
        foreach (var id in new[] { "void_archon", "inferno_drake" })
        {
            var def = Def(id);
            var (recipe, rig) = ((BodyRecipe, BodyRig))build!.Invoke(null, [def, Cfg.Value])!;
            Assert.Contains(rig.JointIds, i => i.StartsWith("wing.", StringComparison.Ordinal));
            var hash = ((ulong)pose!.Invoke(null, [def, recipe, rig, Cfg.Value, null])!).ToString("x16", CultureInfo.InvariantCulture);
            string Hash(PeopleWings wings) => ((ulong)pose.Invoke(null, [def, recipe, rig, Cfg.Value, Winged(wings, 1f)])!)
                                                  .ToString("x16", CultureInfo.InvariantCulture);
            var bare = Hash(PeopleWings.None);
            var winged = Hash(Design());
            _out.WriteLine($"{id}: People null {hash} (golden {golden.GetValueOrDefault(id)}); People set {bare}, with the wings spread {winged}");
            Assert.True(golden.TryGetValue(id, out var want), $"{id} is not in the enemy pose golden");
            Assert.Equal(want, hash);
            Assert.NotEqual(bare, winged);
        }
    }
}
