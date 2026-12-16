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
/// THE PEOPLE POSE LAYERS, HELD TO WHAT SPEC 5.7 SAYS THEY DO (PEOPLE_AND_GEAR_BUILD_SPEC 5.7, 11.2
/// PeoplePoseTests; task W1b).
///
/// PoseInput.People reaches the shared pose solver through guarded call sites only (PeopleLayersAreGated), and
/// the enemy pose golden proves the guard leaves every enemy untouched (T17). These cases prove the other half:
/// with People set, each layer does its job, measured in world or body space against numbers written here from
/// the spec (the camera rule, the splay, the clamps, the bow's aim point and nock), never against a second call
/// of the code under test.
///
/// Two groups:
///   * On enemy rigs, ungated: CameraYawZeroFacesMinusZ (D34's formula and the facing it gives),
///     LayersSkipMissingJoints (every layer on a quadruped, a blob and a root-only MISS rig: nothing throws, every
///     joint stays finite, an unknown gesture is reported once), LookPitchIsClamped (void_archon has the look
///     joints spine.2, neck.0 and head.0) and WristTakesThePeopleLimit (D79 on void_archon's right arm).
///   * On the people base body, carrying the gate trait (section 11: these need W1c's PeopleKit.BaseRecipe and
///     run at the wave-1 gate): RunHasAFlightPhase, StrafePlantsSideways, HiltGripLandsOnTheGrip,
///     BowHandAtTheNock, BowAimFollowsTheDraw, RestSplayHangsTheArm. They build the standard body with
///     PeopleKit.BaseRecipe("standard", "round") (W1c), which reaches W1a's seam (cfg.ParseSpeciesRow,
///     BodyResolver.ResolveRow); W1b first wrote them on the raw row (its record, departure 4) and the wave-1
///     gate switched them to the kit, as section 11 names.
///
/// Mutations that turn this file red (section 11; W1b's records hold the runs): the Face layer's override
/// skipped - CameraYawZeroFacesMinusZ; the run latch skipped (the walk table kept) - RunHasAFlightPhase; the
/// rest splay posted with the wrong sign - RestSplayHangsTheArm; the look clamp removed - LookPitchIsClamped;
/// the creature wrist limit used for a gripping wrist - WristTakesThePeopleLimit; the off hand's hilt target
/// dropped - HiltGripLandsOnTheGrip; the bow's aim weight forced to 1 - BowAimFollowsTheDraw.
/// </summary>
public class PeoplePoseTests
{
    private readonly ITestOutputHelper _out;
    public PeoplePoseTests(ITestOutputHelper output) => _out = output;

    private const float Dt = 1f / 60f;
    private static readonly ParallelOptions Par = new() { MaxDegreeOfParallelism = 8 };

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

    private static PeopleMotion Motion => PeopleMotion.From(Kit.Value.Motion);

    private static readonly Lazy<EnemyDatabase> Enemies = new(() =>
    {
        var db = new EnemyDatabase();
        db.LoadFromFiles(Env.Root);
        UpdateLoader.LoadEnemyUpdates(Env.Root, db);
        return db;
    });

    // =========================================================================================================
    // Bodies
    // =========================================================================================================

    /// <summary>An enemy's recipe and rig as BodyLibrary builds them (the LOD0 build's rest; a MISS on the MISS
    /// product's root-only rig), as the enemy pose golden does.</summary>
    private static (BodyRecipe Recipe, BodyRig Rig) Enemy(EnemyDefinition def)
    {
        var cfg = Cfg.Value;
        var recipe = BodyResolver.Resolve(def, cfg, Env.Rows);
        if (!recipe.IsMiss) return (recipe, BodyRig.Build(recipe, BodyMesher.Build(recipe, cfg, 0, Par).Rest, cfg));
        return (recipe, BodyRig.Build(recipe, BodyMissMesh.Build(recipe.VisualSize).Rest, cfg));
    }

    private static (BodyRecipe Recipe, BodyRig Rig) Enemy(string id)
    {
        if (id.StartsWith("fixture.", StringComparison.Ordinal))
            return Enemy(BodyFixtures.Fixtures.Single(d => d.EnemyId == id["fixture.".Length..]));
        Assert.True(Enemies.Value.Enemies.TryGetValue(id, out var def), $"no enemy '{id}'");
        return Enemy(def!);
    }

    /// <summary>The standard people base body exactly as the game builds it: PeopleKit.BaseRecipe("standard",
    /// "round") (W1c; spec 11 names it for these gated cases), i.e. humanoid-kit.json base with the standard build
    /// (fit 1.475; arm and leg shifts and limb thickness 1) and the round head, parsed by the loaded config and
    /// injected into the species route. The round head is the build's lattice head, so it meshes normally (no piece
    /// mode). Built through the kit rather than from the raw row so a change to the kit's build or head editing is
    /// in front of these cases too (wave-1 gate).</summary>
    private static readonly Lazy<(BodyRecipe Recipe, BodyRig Rig)> Base = new(() =>
    {
        var cfg = Cfg.Value;
        var recipe = new PeopleKit(Kit.Value, cfg, Env.Rows, Par).BaseRecipe("standard", "round", out var notices);
        Assert.False(recipe.IsMiss, recipe.MissReason);
        Assert.True(recipe.PieceCells is null, "the round head defines its build's lattice and must mesh normally");
        Assert.True(notices.Count == 0, "the base row parsed with notices: " + string.Join(" | ", notices));
        return (recipe, BodyRig.Build(recipe, BodyMesher.Build(recipe, cfg, 0, Par).Rest, cfg));
    });

    private static BodyPoseSolver Solver((BodyRecipe Recipe, BodyRig Rig) b, float phaseSeed = 0.25f)
        => new(b.Rig, b.Recipe, Cfg.Value, phaseSeed, SpawnReason.Streamed);

    private static PoseInput Input(PeopleInput? people, float speedNominal = 6f) => new()
    {
        Dt = Dt, CameraDistance = 5f, SpeedNominal = speedNominal, HpFrac = 1f, Alive = true, Ai = BodyAiState.Idle,
        Phase = BodyAttackPhase.Idle, StrikeU = float.NaN, StatusHue = Colors.White, People = people,
    };

    private static PeopleInput People(Action<PeopleInput>? set = null)
    {
        var p = new PeopleInput { Motion = Motion, BindSplayDeg = (float)Kit.Value.BindSplayDeg, ArmSplayDeg = 6f };
        set?.Invoke(p);
        return p;
    }

    private static float Ground(double x, double z) => 0f;

    /// <summary>Runs <paramref name="ticks"/> ticks; the root moves by <paramref name="velocity"/> (tiles/s).</summary>
    private static void Run(BodyPoseSolver s, ref PoseInput input, ref int tick, int ticks, Vector3 velocity,
                            Action<int>? each = null)
    {
        for (var i = 0; i < ticks; i++)
        {
            tick++;
            input.Tick = tick;
            input.RootWorld += velocity * Dt;
            s.Solve(input, Ground);
            each?.Invoke(i);
        }
    }

    private static Vector3 Forward(BodyPoseSolver s)
    {
        var f = s.BodyLocal.Basis * Vector3.Right;
        return new Vector3(f.X, 0f, f.Z).Normalized();
    }

    // =========================================================================================================
    // On enemy rigs (ungated)
    // =========================================================================================================

    /// <summary>
    /// D34: the camera at yaw psi looks along (-sin psi, 0, -cos psi) (fact 66), and the body must face exactly
    /// there. FacingFromCameraYaw is degrees(atan2(-cos psi, -sin psi)): yaw 0 is -90 sim degrees, the body's +X on
    /// world -Z. A sign slip in the formula turns the body 90 or 180 degrees, and a solver that ignored the
    /// override would keep facing its AI facing (here +X, sim 0).
    /// </summary>
    [Fact]
    public void CameraYawZeroFacesMinusZ()
    {
        Assert.Equal(-90f, BodyPoseSolver.FacingFromCameraYaw(0f), 3);
        foreach (var id in new[] { "void_archon", "wolf_grey" })
        {
            var b = Enemy(id);
            foreach (var yaw in new[] { 0f, MathF.PI / 2f, 2.5f, -1.2f })
            {
                var s = Solver(b);
                var input = Input(People(p => p.FacingOverrideDeg = BodyPoseSolver.FacingFromCameraYaw(yaw)));
                input.FacingDeg = 0f;
                var tick = 0;
                Run(s, ref input, ref tick, 90, Vector3.Zero);   // 180 degrees at the slowest turn rate is 1 s
                var look = new Vector3(-MathF.Sin(yaw), 0f, -MathF.Cos(yaw));
                var f = Forward(s);
                _out.WriteLine($"{id} camera yaw {yaw:0.###}: body forward ({f.X:0.####}, {f.Z:0.####}), camera ({look.X:0.####}, {look.Z:0.####})");
                Assert.True(f.Dot(look) > 0.9999f, $"{id} at camera yaw {yaw}: the body faces ({f.X}, {f.Z}), the camera looks ({look.X}, {look.Z})");
            }
        }
        // Yaw 0 named literally: world -Z.
        var w = Solver(Enemy("void_archon"));
        var inp = Input(People(p => p.FacingOverrideDeg = BodyPoseSolver.FacingFromCameraYaw(0f)));
        var tk = 0;
        Run(w, ref inp, ref tk, 90, Vector3.Zero);
        var fw = Forward(w);
        Assert.True(MathF.Abs(fw.X) < 1e-3f && fw.Z < -0.9999f, $"camera yaw 0 gave a body facing ({fw.X}, {fw.Z}), not -Z");
    }

    /// <summary>
    /// Spec 5.7: a layer that names a joint the body lacks skips it and never throws. Every layer at once (the run,
    /// a strafe, the look target, airborne, the bow grip at half draw, each gesture in turn and one unknown) on a
    /// quadruped (no arms, no spine.2), a blob (a core bone only) and a root-only MISS rig: no exception, every
    /// joint and the body transform finite, and the unknown gesture reported exactly once.
    /// </summary>
    [Fact]
    public void LayersSkipMissingJoints()
    {
        var gestures = Motion.Gestures.Keys.OrderBy(k => k, StringComparer.Ordinal).Append("no_such_gesture").ToArray();
        foreach (var id in new[] { "wolf_grey", "slime_green", "fixture.critter_x" })
        {
            var b = Enemy(id);
            var s = Solver(b);
            var people = People(p =>
            {
                p.FacingOverrideDeg = 30f; p.Gait = PeopleGait.Run; p.TravelWorld = new Vector3(0f, 0f, 6f);
                p.LookTargetWorld = new Vector3(3f, 2f, 1f); p.LookPitchDeg = 60f; p.LookYawDeg = 90f; p.Airborne = true;
                p.Grip = PeopleGrip.Bow; p.BowDraw01 = 0.5f; p.OffGripX = -0.3f;
                p.HeldOrientationWorld = Axis(Vector3.Up, 0.4f); p.HeldHeightWorld = 0.9f;
                p.GripOffset = new Vector3(0.02f, -0.01f, 0f); p.GripPitchDeg = -70f;
            });
            var input = Input(people);
            var tick = 0;
            foreach (var g in gestures)
            {
                people.Gesture = g;
                for (var k = 0; k < 20; k++)
                {
                    people.GestureT = k / 19f;
                    Run(s, ref input, ref tick, 1, new Vector3(0f, 0f, 6f));
                    foreach (var t in s.JointGlobals)
                        Assert.True(t.Origin.IsFinite() && t.Basis.X.IsFinite() && t.Basis.Y.IsFinite() && t.Basis.Z.IsFinite(),
                                    $"{id} gesture {g}: a joint is not finite");
                    Assert.True(s.BodyLocal.Origin.IsFinite(), $"{id} gesture {g}: the body transform is not finite");
                }
            }
            // The grips too, on each body: nothing, one hand, both hands.
            foreach (var grip in new[] { PeopleGrip.None, PeopleGrip.One, PeopleGrip.Hilt, PeopleGrip.Spaced })
            {
                people.Grip = grip;
                Run(s, ref input, ref tick, 5, new Vector3(0f, 0f, 6f));
            }
            var unknown = s.Notices.Count(n => n.Contains("no_such_gesture", StringComparison.Ordinal));
            Assert.Equal(1, unknown);
            _out.WriteLine($"{id}: {tick} ticks with every layer on, {s.JointGlobals.Length} joints, unknown gesture reported once");
        }
    }

    /// <summary>
    /// Spec 5.7 Look: LookPitchDeg spread over spine.2, neck.0 and head.0, the total clamped to motion.look's
    /// pitchClampDeg (45). On void_archon (WeightShift idle, so nothing else turns those joints) the head's posed
    /// rotation with the look on, against the same tick with it off, is the asked pitch up to 45 and 45 beyond it,
    /// up and down, about the body's lateral axis.
    /// </summary>
    [Fact]
    public void LookPitchIsClamped()
    {
        var b = Enemy("void_archon");
        var head = b.Rig.IndexOf("head.0");
        Assert.True(head > 0 && b.Rig.IndexOf("neck.0") > 0 && b.Rig.IndexOf("spine.2") > 0, "void_archon lost a look joint");
        var clamp = Motion.LookPitchClampDeg;
        Assert.Equal(45f, clamp);
        Quaternion HeadAfter(float pitch)
        {
            var s = Solver(b);
            var input = Input(People(p => p.LookPitchDeg = pitch));
            var tick = 0;
            Run(s, ref input, ref tick, 10, Vector3.Zero);
            return RotOf(s.JointGlobals[head].Basis);
        }
        var level = HeadAfter(0f);
        foreach (var (ask, want) in new[] { (30f, 30f), (80f, 45f), (-80f, -45f), (45f, 45f), (-20f, -20f) })
        {
            var rel = Norm(Mul(Inv(level), HeadAfter(ask)));
            // The signed turn about +Z (the lateral axis): positive tips the head's +X up.
            var got = Mathf.RadToDeg(2f * MathF.Atan2(rel.Z, rel.W));
            _out.WriteLine($"look pitch {ask}: head turned {got:0.###} degrees (want {want})");
            Assert.True(MathF.Abs(got - want) < 0.05f, $"look pitch {ask}: the head turned {got}, want {want}");
            Assert.True(MathF.Abs(rel.X) < 1e-4f && MathF.Abs(rel.Y) < 1e-4f, $"look pitch {ask}: the turn left the lateral axis ({rel})");
        }
    }

    /// <summary>
    /// D79: a gripping wrist is clamped by motion.wristLimit (cone 80), not the plan's third Arm row (cone 50). On
    /// void_archon's right arm, an item orientation that asks the wrist for a 70-degree bend away from the
    /// forearm gets about 70 (inside the people cone; the creature cone would stop it at 50), and one that asks
    /// for 110 stops at the people cone, 80.
    /// </summary>
    [Fact]
    public void WristTakesThePeopleLimit()
    {
        var b = Enemy("void_archon");
        var m = Motion;
        Assert.Equal(80f, m.WristCone);
        var j2 = b.Rig.Chains[b.Rig.ChainOfJoint(b.Rig.IndexOf("arm.R.3"))].Joints[2];
        foreach (var (ask, want) in new[] { (70f, 70f), (110f, 80f) })
        {
            // The forearm's world rotation with nothing held, then an item turned ask degrees from it about an axis
            // across the forearm (so the bend is all swing, no twist).
            var s0 = Solver(b);
            var i0 = Input(People());
            var t0 = 0;
            Run(s0, ref i0, ref t0, 10, Vector3.Zero);
            var forearm = RotOf(s0.JointGlobals[b.Rig.Parents[j2]].Basis);
            var body = RotOf(s0.BodyLocal.Basis.Orthonormalized());
            // The hand hangs near straight down, so the axis across it is taken against the body's forward (+X).
            var across = Rot(forearm, b.Rig.TwistAxis(j2)).Cross(Vector3.Right).Normalized();
            var item = Norm(Mul(body, Mul(AxisDeg(across, ask), forearm)));

            var s = Solver(b);
            var input = Input(People(p => { p.Grip = PeopleGrip.One; p.HeldOrientationWorld = item; }));
            var tick = 0;
            Run(s, ref input, ref tick, 10, Vector3.Zero);
            var wrist = s.PeopleWristLocal(true)!.Value;
            var got = Mathf.RadToDeg(Angle(wrist));
            _out.WriteLine($"asked {ask}: wrist bent {got:0.##} (people cone {m.WristCone}, creature cone 50)");
            Assert.True(MathF.Abs(got - want) < 1.0f, $"asked a {ask}-degree wrist: got {got}, want {want} (the people limit, D79)");
        }
    }

    // =========================================================================================================
    // On the people base body (gated: W1c's BaseRecipe, section 11)
    // =========================================================================================================

    /// <summary>
    /// D35: a run has a flight phase. At duty 0.38 each foot is planted 38% of the cycle, so with the feet half a
    /// cycle apart neither is planted for 24% of it. Running at 6 tiles/s with Gait = Run, after the run table has
    /// latched, both feet are in their swing on at least a tenth of the ticks (24% when nothing else interferes),
    /// and the latched table is motion.run's. The walk table's cap (one foot in the air for a biped) forbids it.
    /// </summary>
    [Fact, Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void RunHasAFlightPhase()
    {
        var s = Solver(Base.Value);
        var people = People(p => { p.Gait = PeopleGait.Run; p.TravelWorld = new Vector3(6f, 0f, 0f); p.FacingOverrideDeg = 0f; });
        var input = Input(people);
        var tick = 0;
        Run(s, ref input, ref tick, 60, new Vector3(6f, 0f, 0f));
        Assert.Equal(Motion.RunDuty, s.LatchedDuty);
        Assert.Equal(Motion.RunStride, s.LatchedStride);
        var both = 0;
        var overCap = 0;
        const int n = 180;
        Run(s, ref input, ref tick, n, new Vector3(6f, 0f, 0f), _ =>
        {
            if (s.LegMode(0) == "Swing" && s.LegMode(1) == "Swing") both++;
            if (s.LegOverCap(0) || s.LegOverCap(1)) overCap++;
        });
        var frac = (float)both / n;
        _out.WriteLine($"run at 6 tiles/s: both feet in their swing on {both} of {n} ticks ({frac:P1}); a foot past the cap on {overCap}; " +
                       $"duty {s.LatchedDuty}, stride {s.LatchedStride}");
        Assert.True(frac >= 0.10f, $"a run with no flight phase: both feet up on only {frac:P1} of the ticks");

        // The flight is the gait's own, not the saturation exception. On the shipped base the run's stance excursion
        // (0.38 x 0.75 x 1.475 / 2 = 0.21 tiles each way) is beyond the slack of the rest crouch, which BodyRig
        // searches over the plan's walk table only, so the stance legs saturate and lift past the cap whatever the
        // cap is (W1b records: flagged to W1c/W2c). A fixture run with the walk's stride (0.34, excursion 0.10)
        // keeps every leg inside its slack: then both feet fly on a quarter of the ticks with NO lift past the cap,
        // which the biped's one-foot cap would forbid (the layer that lifts it is what this half sees).
        var fixture = Motion;
        fixture.RunStride = 0.34f;
        var s2 = Solver(Base.Value);
        var p2 = People(p => { p.Motion = fixture; p.Gait = PeopleGait.Run; p.TravelWorld = new Vector3(3f, 0f, 0f); p.FacingOverrideDeg = 0f; });
        var in2 = Input(p2);
        var t2 = 0;
        Run(s2, ref in2, ref t2, 60, new Vector3(3f, 0f, 0f));
        Assert.Equal(0.34f, s2.LatchedStride);
        int both2 = 0, over2 = 0;
        Run(s2, ref in2, ref t2, n, new Vector3(3f, 0f, 0f), _ =>
        {
            if (s2.LegMode(0) == "Swing" && s2.LegMode(1) == "Swing") both2++;
            if (s2.LegOverCap(0) || s2.LegOverCap(1)) over2++;
        });
        _out.WriteLine($"fixture run (stride 0.34) at 3 tiles/s: both feet in their swing on {both2} of {n} ticks; a foot past the cap on {over2}");
        Assert.True(over2 == 0, $"the fixture run lifted a foot past the cap on {over2} ticks: its flight is not the gait's");
        Assert.True(both2 >= n / 10, $"the fixture run has no flight phase of its own: both feet up on {both2} of {n} ticks");
    }

    /// <summary>
    /// Spec 5.7 Gait: the plant prediction leads along TravelWorld, so a strafe plants the feet sideways. Facing
    /// +X and moving along +Z (the body's right) at 2 tiles/s, every foot that lands is planted ahead of its home
    /// along the travel (+Z) and close to its home along the facing; walking backwards, ahead along -X.
    /// </summary>
    [Fact, Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void StrafePlantsSideways()
    {
        foreach (var (travel, label) in new[] { (new Vector3(0f, 0f, 2f), "strafe right"), (new Vector3(-2f, 0f, 0f), "backpedal") })
        {
            var s = Solver(Base.Value);
            var people = People(p => { p.TravelWorld = travel; p.FacingOverrideDeg = 0f; });
            var input = Input(people);
            var tick = 0;
            Run(s, ref input, ref tick, 60, Vector3.Zero);   // turn to +X standing
            var dir = travel.Normalized();
            var landings = 0;
            var was = new[] { s.LegMode(0), s.LegMode(1) };
            var homes = Base.Value.Rig.Legs.Select(l => l.FootRest).ToArray();
            Run(s, ref input, ref tick, 120, travel, i =>
            {
                for (var leg = 0; leg < 2; leg++)
                {
                    // A gait landing: the swing ends in stance on the predicted plant. A catch-up step lands on the
                    // foot's current home instead (no lead), so it is not what this case measures.
                    var landed = was[leg] == "Swing" && s.LegMode(leg) == "Stance";
                    was[leg] = s.LegMode(leg);
                    if (i < 30 || !landed) continue;
                    var plant = s.LegPlant(leg);
                    // Facing +X with no tilt: the home is the root plus the foot's rest point as it stands.
                    var off = plant - (input.RootWorld + homes[leg]);
                    var along = off.Dot(dir);
                    var across = new Vector3(off.X, 0f, off.Z) - dir * along;
                    _out.WriteLine($"{label}: leg {leg} landed {along:0.###} along the travel, {across.Length():0.###} across");
                    Assert.True(along > 0.02f, $"{label}: leg {leg} landed {along} along the travel (not ahead of its home)");
                    Assert.True(across.Length() < along, $"{label}: leg {leg} landed {across.Length()} across against {along} along");
                    landings++;
                }
            });
            Assert.True(landings >= 4, $"{label}: only {landings} landings to measure");
        }
    }

    /// <summary>
    /// Spec 5.6, 5.7: with Grip = Hilt the off hand's grip point lands within 0.01 tiles of T_item x (OffGripX, 0, 0),
    /// the item frame placed at the main hand's grip point. The "read" gesture holds the right hand down and in
    /// front of its shoulder, and the item points forward, up and a little right (a two-handed guard), so the haft
    /// behind the main hand is where the left arm can reach it inside its shoulder cone.
    /// </summary>
    [Fact, Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void HiltGripLandsOnTheGrip()
    {
        foreach (var (grip, x) in new[] { (PeopleGrip.Hilt, -0.12f), (PeopleGrip.Spaced, -0.22f) })
        {
            var s = Solver(Base.Value);
            var item = FromTo(Vector3.Right, new Vector3(0.75f, 0.35f, 0.56f));   // facing sim 0 is world +X
            var people = People(p =>
            {
                p.FacingOverrideDeg = 0f; p.Grip = grip; p.OffGripX = x; p.HeldOrientationWorld = item;
                p.GripOffset = new Vector3(0.02f, -0.01f, 0f); p.GripPitchDeg = -70f;
                p.Gesture = "read";
            });
            var input = Input(people);
            var tick = 0;
            Run(s, ref input, ref tick, 60, Vector3.Zero);
            var main = s.PeopleGripWorld(true, people)!.Value;
            var off = s.PeopleGripWorld(false, people)!.Value;
            var want = main + Rot(item, new Vector3(x, 0f, 0f));
            var err = (off - want).Length();
            _out.WriteLine($"{grip} x {x}: off hand {err:0.#####} tiles from the off-grip point");
            Assert.True(err < 0.01f, $"{grip}: the off hand is {err} tiles from the off-grip point");
        }
    }

    /// <summary>
    /// D12, spec 5.6, 5.7: at full draw the bow (left hand) is at the left shoulder plus the facing times 0.85 of
    /// the arm's length, at shoulder height, its +X along the facing; and the right hand's grip point is at the
    /// nock, T_bow x (OffGripX, 0, 0), with OffGripX = -0.06 - 1 x 0.40 (viewmodel.json drawLength).
    /// </summary>
    [Fact, Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void BowHandAtTheNock()
    {
        var b = Base.Value;
        var s = Solver(b);
        const float nockX = -0.06f - 1f * 0.40f;
        var people = People(p =>
        {
            p.FacingOverrideDeg = 0f; p.Grip = PeopleGrip.Bow; p.BowDraw01 = 1f; p.OffGripX = nockX;
            p.HeldOrientationWorld = Axis(Vector3.Back, -MathF.PI / 2f);   // the bow's hold: +X down at the side
            p.GripOffset = new Vector3(0.02f, -0.01f, 0f); p.GripPitchDeg = -70f;
        });
        var input = Input(people);
        var tick = 0;
        Run(s, ref input, ref tick, 60, Vector3.Zero);
        var left = s.PeopleGripWorld(false, people)!.Value;
        var right = s.PeopleGripWorld(true, people)!.Value;
        var shoulder = s.PeopleJointWorld("arm.L.0")!.Value;
        var armL = b.Rig.Chains[b.Rig.ChainOfJoint(b.Rig.IndexOf("arm.L.0"))].L;
        var aim = shoulder + new Vector3(1f, 0f, 0f) * (0.85f * armL);   // facing sim 0 is world +X
        var nock = left + new Vector3(nockX, 0f, 0f);                    // the bow's +X along the facing
        _out.WriteLine($"bow hand {(left - aim).Length():0.#####} from the aim point; draw hand {(right - nock).Length():0.#####} from the nock");
        Assert.True((left - aim).Length() < 0.01f, $"the bow hand is {(left - aim).Length()} tiles from its aim point");
        Assert.True((right - nock).Length() < 0.01f, $"the drawing hand is {(right - nock).Length()} tiles from the nock");
    }

    /// <summary>
    /// D86: the bow's aim pose follows the draw. With Grip = Bow and BowDraw01 = 0 outside an attack the left hand
    /// stays at its hold (the wrist where it hangs with nothing held, only turned to the bow), well away from the
    /// aim point; at 0.5 it is between; at 1 it is on the aim point.
    /// </summary>
    [Fact, Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void BowAimFollowsTheDraw()
    {
        var b = Base.Value;
        var armL = b.Rig.Chains[b.Rig.ChainOfJoint(b.Rig.IndexOf("arm.L.0"))].L;
        (Vector3 Wrist, Vector3 Grip, Vector3 Aim) Pose(PeopleGrip grip, float draw)
        {
            var s = Solver(b);
            var people = People(p =>
            {
                p.FacingOverrideDeg = 0f; p.Grip = grip; p.BowDraw01 = draw; p.OffGripX = -0.06f - draw * 0.40f;
                p.HeldOrientationWorld = Axis(Vector3.Back, -MathF.PI / 2f);
            });
            var input = Input(people);
            var tick = 0;
            Run(s, ref input, ref tick, 60, Vector3.Zero);
            var shoulder = s.PeopleJointWorld("arm.L.0")!.Value;
            return (s.PeopleJointWorld(b.Rig.JointIds[b.Rig.Chains[b.Rig.ChainOfJoint(b.Rig.IndexOf("arm.L.0"))].Joints[2]])!.Value,
                    s.PeopleGripWorld(false, people)!.Value, shoulder + new Vector3(0.85f * armL, 0f, 0f));
        }
        var free = Pose(PeopleGrip.None, 0f);
        var rest = Pose(PeopleGrip.Bow, 0f);
        var half = Pose(PeopleGrip.Bow, 0.5f);
        var full = Pose(PeopleGrip.Bow, 1f);
        _out.WriteLine($"draw 0: wrist {(rest.Wrist - free.Wrist).Length():0.#####} from the free hang, grip {(rest.Grip - rest.Aim).Length():0.###} from the aim; " +
                       $"draw 0.5: {(half.Grip - half.Aim).Length():0.###}; draw 1: {(full.Grip - full.Aim).Length():0.#####}");
        Assert.True((rest.Wrist - free.Wrist).Length() < 1e-4f, "at draw 0 the bow hand left its hold");
        Assert.True((rest.Grip - rest.Aim).Length() > 0.2f, "at draw 0 the bow hand is already near the aim point");
        Assert.True((full.Grip - full.Aim).Length() < 0.01f, "at draw 1 the bow hand is not at the aim point");
        var dHalf = (half.Grip - half.Aim).Length();
        Assert.True(dHalf < (rest.Grip - rest.Aim).Length() && dHalf > (full.Grip - full.Aim).Length(),
                    "at draw 0.5 the bow hand is not between its hold and the aim");
    }

    /// <summary>
    /// D78, spec 5.7 Rest composition: the base arms are bound bindSplayDeg (45 since FX-2S, which departs from
    /// D101's 55 for the bow draw; revision 2 bound them at 40) out and the rest layer turns arm.X.0 by
    /// ArmSplayDeg - BindSplayDeg, so standing still the upper
    /// arm hangs at the family's splay in the body's frontal plane (the angle of shoulder-to-elbow from straight
    /// down, outward positive), both sides, for the robe, medium and heavy splays (6, 8, 10). Phase seed 0 puts the
    /// gait's counter-swing at sin(pi), zero. G's base row writes the bind at four decimals (elbow (0.008, 0.7790,
    /// 0.2785) from a shoulder at (0, 0.9216, 0.1359)), which is 45 degrees out to 0.001, so each arm hangs at its
    /// splay to the printed 0.001 (S7a's 55-degree row, typed 55.02, hung 0.02 over; revision 2's 39.88 hung 0.12
    /// under): a bind rounded to four decimals can miss by that much, which is why the tolerance is 0.5 degrees and
    /// not 1e-3. A sign slip in the rest layer lands 80-84 degrees out (twice the bind less the splay).
    /// </summary>
    [Fact, Trait(PeopleTestGates.Trait, PeopleTestGates.Gate)]
    public void RestSplayHangsTheArm()
    {
        var b = Base.Value;
        foreach (var splay in new[] { 6f, 8f, 10f })
        {
            var s = Solver(b, phaseSeed: 0f);
            var input = Input(People(p => p.ArmSplayDeg = splay));
            var tick = 0;
            Run(s, ref input, ref tick, 5, Vector3.Zero);
            foreach (var (side, sign) in new[] { ("R", 1f), ("L", -1f) })
            {
                var sh = s.JointGlobals[b.Rig.IndexOf($"arm.{side}.0")].Origin;
                var el = s.JointGlobals[b.Rig.Chains[b.Rig.ChainOfJoint(b.Rig.IndexOf($"arm.{side}.0"))].Joints[1]].Origin;
                var d = el - sh;
                var outward = Mathf.RadToDeg(MathF.Atan2(sign * d.Z, -d.Y));
                _out.WriteLine($"splay {splay}: arm.{side} hangs {outward:0.###} degrees out");
                Assert.True(MathF.Abs(outward - splay) < 0.5f, $"splay {splay}: arm.{side} hangs {outward} out");
            }
        }
    }
}
