using Game1.Core.Looks;
using Godot;
using static Game1.Godot.BodyPoseMath;

namespace Game1.Godot;

// Engine-free, as BodyPose.cs (spec 2.2): Godot math types only, no GD.* call, no Node, no RNG, no clock. Time
// arrives as the tick's Dt (folded into the body clock) and as PeopleInput.GestureT; every variation is a pure
// function of the input. Linked into both visual test projects beside BodyPose.cs, in the same position in both
// body lists (W1a).

/// <summary>A person's gait mode (PEOPLE_AND_GEAR_BUILD_SPEC 5.7, D35). The caller picks Run above
/// <c>motion.walkToRunSpeed</c>; the solver never decides it, so a villager can stroll at any speed.</summary>
public enum PeopleGait { Walk, Run }

/// <summary>How the hands hold the main item (spec 3.3 <c>twoHand</c>, 5.6): nothing, one hand, both hands on the
/// item's own axis (Hilt, Spaced: the off hand at <see cref="PeopleInput.OffGripX"/>), or the bow (D12: the bow in
/// the LEFT hand, the right hand at the nock).</summary>
public enum PeopleGrip { None, One, Hilt, Spaced, Bow }

/// <summary>
/// THE ONE SEAM THROUGH WHICH A PERSON REACHES THE POSE SOLVER (spec 5.7, D33). <see cref="PoseInput.People"/> is
/// null for every enemy, and every people layer runs only inside an <c>if (input.People is { } p)</c> block, so
/// with it null the solver executes exactly the statements it executed before this file had a body (the enemy pose
/// golden, T17, proves it bit for bit).
///
/// Every field but the last two is spec 5.7's list (revision 3 added WingSpread01 and Wings to it). Angles are
/// degrees, positions tiles, world space unless named.
/// </summary>
public sealed class PeopleInput
{
    /// <summary>The body's target yaw, sim degrees (atan2(z, x), fact 66), outside an attack; NaN keeps the enemy
    /// rule (move heading, else the AI facing). During windup, active and recovery the committed attack angle wins
    /// (D34), so the body is honest to its carrier. <see cref="BodyPoseSolver.FacingFromCameraYaw"/> converts a
    /// camera yaw.</summary>
    public float FacingOverrideDeg = float.NaN;

    /// <summary>The head's and the aim's pitch and yaw relative to the body: pitch positive up (the camera's own
    /// sign), yaw positive toward the body's right (+Z, the sim-degree sense). Spread over the look joints by
    /// <c>motion.look.split</c> and clamped by <c>pitchClampDeg</c> / <c>yawClampDeg</c>.</summary>
    public float LookPitchDeg, LookYawDeg;

    public PeopleGait Gait;

    /// <summary>The controller's planar velocity, tiles/s. It steers the plant prediction (a strafe steps sideways,
    /// a backpedal backwards) and its length sets the run's lean.</summary>
    public Vector3 TravelWorld;

    public PeopleGrip Grip;

    /// <summary>Item-frame x of the off hand: the hilt or haft point for Hilt and Spaced; for Bow, the nock's x,
    /// <c>-0.06 - draw01 * drawLength</c> (spec 5.6), which the caller computes from viewmodel.json so the solver
    /// types no draw length.</summary>
    public float OffGripX;

    /// <summary>The main item's orientation, world: the carrier rule in the active window, the held family's
    /// <c>hold</c> (or <c>holdVillager</c>) row otherwise (D86). Null: nothing held, no grip.</summary>
    public Quaternion? HeldOrientationWorld;

    /// <summary>The main hand's grip-point height in the active window (the swing ribbon's plane, D11); null
    /// outside it. The caller blends it over <c>swing.inPlaneBlend</c>; the solver places the grip at it.</summary>
    public float? HeldHeightWorld;

    /// <summary>0..1 through the bow's draw. The bow's attack reaches the solver as Phase idle (spec 5.9: the
    /// attack layer never runs for the bow), so this is the aim pose's weight then (D86).</summary>
    public float BowDraw01;

    public bool Airborne;

    /// <summary>A <c>humanoid-kit.json motion.gestures</c> key, or null. An unknown key draws nothing and is
    /// reported once (a miss is visible, D21).</summary>
    public string? Gesture;

    /// <summary>0..1 through a one-shot gesture (cast, chop, nod). Looping gestures run on the body clock.</summary>
    public float GestureT;

    /// <summary>The worn chest family's rest splay (robes and light 6, medium 8, heavy 10; D31).</summary>
    public float ArmSplayDeg;

    /// <summary><c>humanoid-kit.json arms.bindSplayDeg</c> (40): the A-pose the base arms are bound in (D78).</summary>
    public float BindSplayDeg;

    /// <summary>When set, the look's pitch and yaw come from the direction from <c>head.0</c> to this point.</summary>
    public Vector3? LookTargetWorld;

    /// <summary><c>humanoid-kit.json motion</c>, parsed once (<see cref="PeopleMotion.From"/>). Null makes every
    /// layer that needs a number skip; the facing override, the rest splay and the wings need none.</summary>
    public PeopleMotion Motion = null!;

    /// <summary>Revision 3 (D94, spec 5.7's wing layer): how far the wings are unfurled, 0..1. 0 is the rest arch
    /// (every v1 villager: villagers never fight), 1 the combat spread. Each of <see cref="Wings"/>' angles is
    /// interpolated linearly between its rest and its spread value by this number; outside 0..1 it is clamped and a
    /// non-finite value reads 0, so a bad caller draws the rest arch, never a broken wing.</summary>
    public float WingSpread01;

    /// <summary>Revision 3 (D94): the wing joints' turns, rest and spread, per joint (<see cref="PeopleWings"/>).
    /// <see cref="PeopleWings.None"/>, the default, turns nothing, so every body that is not a winged race, and every
    /// caller written before revision 3, poses exactly as it did.</summary>
    public PeopleWings Wings = PeopleWings.None;

    /// <summary>ADDED to spec 5.7's list (W1b record, departure 1): <c>weapon-models.json grip.offset</c>, the grip
    /// point relative to the HAND socket in the wrist's frame (spec 5.6). Zero: the grip point is the socket.</summary>
    public Vector3 GripOffset;

    /// <summary>ADDED to spec 5.7's list (W1b record, departure 1): <c>weapon-models.json grip.pitchDeg</c>, the
    /// fixed turn about the hand's lateral (+Z) axis from the wrist frame to the item frame (spec 5.6). The arm's
    /// end rotation is <c>item x inverse(grip)</c>, which the solver cannot form without it.</summary>
    public float GripPitchDeg;
}

/// <summary>One gesture's numbers as the solver reads them (floats); a key the file does not carry reads 0, so a
/// gesture with no numbers ("point", "salute", "stand") still resolves.</summary>
public sealed class PeopleGesture
{
    public IReadOnlyDictionary<string, float> Values { get; init; } = new Dictionary<string, float>();
    public IReadOnlyDictionary<string, float[]> Vectors { get; init; } = new Dictionary<string, float[]>();
    public float Num(string key) => Values.TryGetValue(key, out var v) ? v : 0f;
    public float Vec(string key, int i) => Vectors.TryGetValue(key, out var v) && i < v.Length ? v[i] : 0f;
}

/// <summary>
/// <c>humanoid-kit.json motion</c> in the solver's units (floats, degrees, tiles, Hz): every gait, look, airborne,
/// wrist and gesture number the people layers use (D35, D53; spec 3.1.2). Built once from W0d's strict catalog,
/// so the solver never parses JSON and never types a number the file holds.
/// </summary>
public sealed class PeopleMotion
{
    public float WalkToRunSpeed;
    public float WalkArmSwingDeg, WalkLeanDeg;
    public float RunStride, RunDuty, RunLift, RunArmPumpDeg, RunLeanDeg, RunLeanSprintDeg, RunSprintSpeed;
    /// <summary>Joint id and share, in ordinal joint-id order (the order the file's dictionary does not promise).</summary>
    public IReadOnlyList<(string Joint, float Share)> LookSplit = Array.Empty<(string, float)>();
    public float LookPitchClampDeg, LookYawClampDeg;
    public float AirborneKneeDeg, AirborneArmRaiseDeg;
    public float WristCone, WristTwist;
    public IReadOnlyDictionary<string, PeopleGesture> Gestures = new Dictionary<string, PeopleGesture>();

    public static PeopleMotion From(KitMotion m)
    {
        ArgumentNullException.ThrowIfNull(m);
        return new PeopleMotion
        {
            WalkToRunSpeed = (float)m.WalkToRunSpeed,
            WalkArmSwingDeg = (float)m.Walk.ArmSwingDeg, WalkLeanDeg = (float)m.Walk.LeanDeg,
            RunStride = (float)m.Run.Stride, RunDuty = (float)m.Run.Duty, RunLift = (float)m.Run.Lift,
            RunArmPumpDeg = (float)m.Run.ArmPumpDeg, RunLeanDeg = (float)m.Run.LeanDeg,
            RunLeanSprintDeg = (float)m.Run.LeanSprintDeg, RunSprintSpeed = (float)m.Run.SprintSpeed,
            LookSplit = m.Look.Split.OrderBy(kv => kv.Key, StringComparer.Ordinal)
                                    .Select(kv => (kv.Key, (float)kv.Value)).ToArray(),
            LookPitchClampDeg = (float)m.Look.PitchClampDeg, LookYawClampDeg = (float)m.Look.YawClampDeg,
            AirborneKneeDeg = (float)m.Airborne.KneeDeg, AirborneArmRaiseDeg = (float)m.Airborne.ArmRaiseDeg,
            WristCone = (float)m.WristLimit.Cone, WristTwist = (float)m.WristLimit.Twist,
            Gestures = m.Gestures.ToDictionary(
                kv => kv.Key,
                kv => new PeopleGesture
                {
                    Values = kv.Value.Values.ToDictionary(v => v.Key, v => (float)v.Value, StringComparer.Ordinal),
                    Vectors = kv.Value.Vectors.ToDictionary(v => v.Key, v => v.Value.Select(x => (float)x).ToArray(),
                                                            StringComparer.Ordinal),
                },
                StringComparer.Ordinal),
        };
    }
}

/// <summary>
/// One wing joint's turns (revision 3, D94, spec 5.7's wing layer), degrees, authored for the RIGHT wing: "out"
/// about the body's forward axis (+X), positive tipping the up-standing blade toward the body's right (+Z), and
/// "back" about the vertical (+Y), positive turning the outspread chain backward (-X). The left wing takes both
/// angles mirrored. Rest is the turn at <see cref="PeopleInput.WingSpread01"/> 0 (the look's yield, fit.wingYield:
/// zero unless a pauldron needs the blades out of its way); Spread is the turn at 1 (the race's
/// motion.wings.spread). Both are measured from the bind: the base row is authored at the rest arch.
/// <see cref="HoldParent"/> (the Solteria tail) makes the joint first undo every turn this layer gave its parent
/// joints, so its own angles are in body space: a tail hung under a blade that spreads 75 degrees out would
/// otherwise swing across the back into its mirror (review finding RV3R-18).
/// <para>LC10 (the angel unfurl): <see cref="Stage"/> is the joint's timing, the shared <c>motion.wingUnfurl</c> stage
/// its race's spread row names (shoulder, elbow, tips: WingUnfurl.cs). WingSpread01 is then the unfurl's PROGRESS and
/// each angle moves by its stage's fraction at that progress, out and back on their own keys, so the shoulder leads,
/// the elbow follows and the tips trail, gather and overshoot; at progress 0 and 1 the fraction is exactly 0 and 1, so
/// rest and spread are the poses they always were. Null: the linear blend of revision 3 (every fixture, every joint a
/// race leaves unstaged).</para>
/// </summary>
public readonly record struct PeopleWingJoint(float RestOutDeg, float RestBackDeg, float SpreadOutDeg, float SpreadBackDeg,
                                              bool HoldParent = false, KitWingStage? Stage = null);

/// <summary>
/// THE WINGS' POSE NUMBERS FOR ONE BODY (revision 3, D94; <see cref="PeopleInput.Wings"/>). A map from a wing
/// joint's id to its <see cref="PeopleWingJoint"/>. A key is written side-free, with the segment "X" where the
/// side goes ("wing.X.0", "wingtail.X.0"), exactly as humanoid-kit.json's motion.wings.spread writes it, and then
/// reaches both the ".R" joint and its ".L" mirror; a key with an explicit side ("wing.R.0") reaches that joint
/// only and wins over the side-free key. A key that names a joint the rig lacks reaches nothing and never throws
/// (spec 5.7's missing-joint rule), so one PeopleWings can ride any body. The caller (S5's PeopleLibrary) builds
/// it once per look from RaceTree.MotionFor and the look's yield; the solver reads it, never edits it, and
/// resolves it against its rig once per instance, so a PeopleWings is immutable: it copies what it is given.
/// </summary>
public sealed class PeopleWings
{
    /// <summary>No wing joint turns: the default on every PeopleInput, and every wingless race's.</summary>
    public static readonly PeopleWings None = new(new Dictionary<string, PeopleWingJoint>());

    public PeopleWings(IReadOnlyDictionary<string, PeopleWingJoint> joints)
    {
        ArgumentNullException.ThrowIfNull(joints);
        Joints = new System.Collections.ObjectModel.ReadOnlyDictionary<string, PeopleWingJoint>(
            joints.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal));
    }

    /// <summary>The turns by joint key (side-free "X" or an explicit side). Ordinal keys; no order is promised,
    /// and none is needed: the solver walks its own rig's joints, parents first.</summary>
    public IReadOnlyDictionary<string, PeopleWingJoint> Joints { get; }
}

/// <summary>
/// THE PEOPLE HALF OF THE POSE SOLVER (PEOPLE_AND_GEAR_BUILD_SPEC 5.7; W1a opened the seam, W1b fills it).
///
/// The player's and the villagers' pose layers live here so that BodyPose.cs, the enemy solver, gains only the
/// guarded call sites that reach them. Every such line carries the marker comment "// people-layer" and sits in an
/// "if (input.People is { } p)" block (or its "t.In" spelling inside a tick stage); PeopleLayersAreGated reads the
/// markers. Enemies never set PoseInput.People, so every one of those blocks is skipped for them and the enemy
/// pose golden (section 10.4) cannot move.
///
/// The layers, by their point in the tick (CBS 5.4a order):
///   * Face: a finite FacingOverrideDeg is the target outside an attack; the attack keeps its committed angle.
///   * Gait: Run latches motion.run's stride and duty at the phase wrap (as the quad's trot does), lifts the feet
///     motion.run.lift, lifts the biped's one-foot airborne cap so both feet can fly (the 24% flight of a 0.38
///     duty), pumps the arms run.armPumpDeg and leans the body forward with speed. The plant prediction leads along
///     TravelWorld. Walk reads motion.walk's swing and lean.
///   * Rest composition: the wings (revision 3, D94) turn from the rest arch toward the spread by WingSpread01,
///     then the A-pose bind is lowered to the family's splay, both before the gait swing (D78).
///   * After the attack layer (and after the legs, so nothing later re-clamps a wrist with the creature limit):
///     the look on the spine, neck and head; airborne knees and arms; then the arms, whose targets come from a
///     gesture, the active window's grip height, the off hand's grip on the item, or the bow's aim, each wrist
///     clamped by motion.wristLimit (D79) instead of the plan's third Arm row.
///
/// A layer that names a joint the body lacks (an armless, legless or headless rig) skips it and never throws
/// (PeoplePoseTests.LayersSkipMissingJoints).
/// </summary>
public sealed partial class BodyPoseSolver
{
    /// <summary>The speed the run's lean is keyed from: the player's move speed, 6 tiles/s (fact 13, spec 5.7's
    /// formula "(speed - 6)/(sprintSpeed - 6)"). Below it the lean is run.leanDeg.</summary>
    private const float PeopleRunSpeed = 6f;

    /// <summary>Spec 5.7's bow aim: the left hand at the shoulder plus the aim times 0.85 of the arm's length.</summary>
    private const float PeopleBowReach = 0.85f;

    /// <summary>The gestures this solver acts out (spec 5.7's list). A motion key outside it is reported once.</summary>
    private static readonly HashSet<string> PeopleKnownGestures = new(StringComparer.Ordinal)
    {
        "cast", "chop", "hoe", "hammer", "ledger", "read", "wave", "point", "nod", "salute", "stand",
    };

    // The run table the gait latched at its last wrap (Locomote): the flag and the stride and duty it latched. A
    // teleport resets the latched table to the walk (ResetGait) without passing through here, so "run is latched"
    // is the flag AND the latched numbers still being the run's; that keeps ResetGait free of people code.
    private bool _peopleRunLatched;
    private float _peopleRunStride = float.NaN, _peopleRunDuty = float.NaN;

    private readonly HashSet<string> _peopleNoticed = new(StringComparer.Ordinal);

    /// <summary>
    /// D34's camera rule: the camera yaw psi (radians, OrbitCamera's Rotation.Y) as the sim degrees the body faces.
    /// The camera looks along (-sin psi, 0, -cos psi) (fact 66) and sim degrees are atan2(z, x), so the facing is
    /// degrees(atan2(-cos psi, -sin psi)). Written once here because a sign slip turns the body 90 or 180 degrees
    /// and nothing else would catch it (PeoplePoseTests.CameraYawZeroFacesMinusZ).
    /// </summary>
    public static float FacingFromCameraYaw(float yawRad)
        => Mathf.RadToDeg(MathF.Atan2(-MathF.Cos(yawRad), -MathF.Sin(yawRad)));

    // =========================================================================================================
    // Gait (called from Locomote, LiftDueSwings, SwingTarget, StepFeetA1, NextPlant, GaitJoints, GaitChannels)
    // =========================================================================================================

    /// <summary>At the phase wrap: Run swaps in motion.run's stride and duty for the table the plan would latch.
    /// Latching at the wrap (never mid-cycle) is the trot's own rule (5.6), so a walk-run switch never jumps a foot.</summary>
    private void PeopleLatch(PeopleInput p, ref float stride, ref float duty)
    {
        _peopleRunLatched = p.Motion is not null && p.Gait == PeopleGait.Run;
        if (!_peopleRunLatched) return;
        stride = p.Motion!.RunStride;
        duty = p.Motion.RunDuty;
        _peopleRunStride = stride;
        _peopleRunDuty = duty;
    }

    private bool PeopleRunLatched()
        => _peopleRunLatched && _latStride == _peopleRunStride && _latDuty == _peopleRunDuty;

    /// <summary>The swing lift, plan units: the run's while the run table is latched, else the plan's.</summary>
    private float PeopleLift(PeopleInput p, float lift)
        => PeopleRunLatched() && p.Motion is { } m ? m.RunLift : lift;

    /// <summary>
    /// The airborne cap for the gait's own lifts. A biped's cap is one foot (ceil(2/2)), which forbids the very
    /// thing a run is: at duty 0.38 both feet are in their swing for 24% of the cycle ("no foot planted"). While
    /// the run table is latched every leg may fly; the catch-up queue (SolveLegs) keeps the plan's cap.
    /// </summary>
    private int PeopleMaxAir(int maxAir) => PeopleRunLatched() ? _legs.Length : maxAir;

    /// <summary>The plant prediction's lead along TravelWorld (5.7 Gait): the same length the enemy rule gives
    /// (half the stance, scaled by how much of the tick's foot travel is translation), turned onto the
    /// controller's velocity, so a strafe plants sideways and a backpedal backwards. No velocity: the enemy rule.</summary>
    private static Vector3 PeopleLead(PeopleInput p, Vector3 lead)
    {
        var v = new Vector3(p.TravelWorld.X, 0f, p.TravelWorld.Z);
        var s = v.Length();
        if (!(s > 1e-4f) || !float.IsFinite(s)) return lead;
        return v / s * lead.Length();
    }

    /// <summary>The biped arm swing's amplitude: motion.run.armPumpDeg while the run is latched, else
    /// motion.walk.armSwingDeg (the walk's own number lives in the kit too, D35).</summary>
    private float PeopleArmSwing(PeopleInput p, float amp)
    {
        if (p.Motion is not { } m) return amp;
        return PeopleRunLatched() ? m.RunArmPumpDeg : m.WalkArmSwingDeg;
    }

    /// <summary>
    /// The forward lean, degrees (a positive number pitches the body forward: the caller subtracts it from the
    /// pitch channel, whose positive sense tips the front up). Run: leanDeg + (leanSprintDeg - leanDeg) *
    /// clamp((speed - 6)/(sprintSpeed - 6), 0, 1) at the controller's speed; walk: motion.walk.leanDeg.
    /// </summary>
    private static float PeopleLeanDeg(PeopleInput p)
    {
        if (p.Motion is not { } m) return 0f;
        if (p.Gait != PeopleGait.Run) return m.WalkLeanDeg;
        var speed = new Vector3(p.TravelWorld.X, 0f, p.TravelWorld.Z).Length();
        var span = m.RunSprintSpeed - PeopleRunSpeed;
        var f = span > 1e-6f && float.IsFinite(speed) ? Math.Clamp((speed - PeopleRunSpeed) / span, 0f, 1f) : 0f;
        return m.RunLeanDeg + (m.RunLeanSprintDeg - m.RunLeanDeg) * f;
    }

    // =========================================================================================================
    // Rest composition (called from ComposeJoints, before the gait's swing)
    // =========================================================================================================

    /// <summary>
    /// D78: the base arms are bound in an A-pose, bindSplayDeg out; the rest layer turns arm.R.0 and arm.L.0 (spec
    /// 5.7 names the joints, so a body is reached by its joint ids, whatever role its bone carries) by
    /// ArmSplayDeg - BindSplayDeg about the body's forward axis (+X), outward positive, mirrored for the left, so
    /// at rest the arm hangs at the family's splay (robes -34 degrees from the bind). It is the FIRST factor of the
    /// shoulder's local rotation: the gait's swing is posted after it. A positive turn about +X carries a hanging
    /// arm toward -Z, so for the right arm (+Z) outward is the negative turn, as the Brace spread writes it.
    ///
    /// Revision 3: the wing layer is this method's FIRST statement, ahead of the splay's early return (fact 110).
    /// The splay returns when ArmSplayDeg equals BindSplayDeg, which a family whose splay is the bind (or a caller
    /// that sets neither) does; a wing layer written after that return would silently leave a Solteria's wings at
    /// rest in exactly those looks. The rest composition is reached from BodyPose.cs's existing marked line, so
    /// the wings need no new call site there and BodyPose.cs is not edited (S2).
    /// </summary>
    private void PeopleRestSplay(PeopleInput p)
    {
        PeopleWingSpread(p);
        var d = p.ArmSplayDeg - p.BindSplayDeg;
        if (!float.IsFinite(d) || d == 0f) return;
        foreach (var (id, side) in PeopleShoulders)
        {
            var j = _rig.IndexOf(id);
            if (j > 0) Post(_base, j, AxisDeg(Vector3.Right, -side * d));
        }
    }

    private static readonly (string Id, float Side)[] PeopleShoulders = [("arm.R.0", 1f), ("arm.L.0", -1f)];

    // The wing plan: p.Wings resolved against this rig once per PeopleWings instance (it is immutable, so the
    // reference names its content), as (joint index, side, turns) in joint order, which is parents first (the rig
    // places every joint after its parent, BodyRig.Fill), so a holdParent joint always finds its parents' turns
    // already made. The two scratch arrays are per joint: the turn this tick's layer made, and whether it made one.
    private PeopleWings? _peopleWingsResolved;
    private (int Joint, float Side, PeopleWingJoint Turn)[] _peopleWingPlan = [];
    private Quaternion[]? _peopleWingTurn;
    private bool[]? _peopleWingTurned;

    /// <summary>
    /// Revision 3's wing layer (D94, spec 5.7), the first statement of the rest composition. For every joint of the
    /// rig that p.Wings names (wing.X.0, wing.X.1 and wingtail.X.0 on a Solteria, both sides), each angle is
    /// interpolated linearly from its rest to its spread value by WingSpread01, and the turn is composed as "out"
    /// about the body's forward axis (+X) THEN "back" about the vertical (+Y): back x out, both about the fixed
    /// axes of the joint's parent frame, which at rest is the body's (every joint's rest orientation is identity,
    /// fact 18). Out first then a turn about the fixed vertical is what "tip the blade out, then swing it back"
    /// means, and it is also the order that keeps the design spread inside the Wing limit: 75 out and 18 back
    /// compose to 76.8 degrees, a swing of 76.1 and a twist of 11.3 on the Solteria blade (72.1 and 28.6 on
    /// void_archon's), where the other order twists 36.6 (45.5) past the limit's 30 and would be cut. Right is
    /// written, left mirrored (both angles' signs flip; PeopleWingJoint has the convention).
    ///
    /// The turn is the joint's FIRST local factor (posted onto the rest, as the arm splay is). A holdParent joint
    /// first undoes its parents' turns from this layer: its local is inverse(T_top x ... x T_parent) x T_own, so its
    /// rotation in the frame of its first unturned ancestor (spine.2: the body) is exactly T_own, and the tail
    /// stays on its own side, folding back. The solver's clamp, after the rest composition, then holds every wing
    /// joint inside the Wing limit (cone 80, twist 30; fact 110): a turn configured past it is cut silently, so 80
    /// is the tuning ceiling and PeopleWingPoseTests asserts the configured angles are reached. The solver files
    /// no Wing chain (fact 97), so nothing before or after this layer turns these joints, and void_archon and
    /// inferno_drake, enemies with wing bones, never get here: they never set People.
    /// </summary>
    private void PeopleWingSpread(PeopleInput p)
    {
        var wings = p.Wings;
        if (wings is null || wings.Joints.Count == 0) return;
        if (!ReferenceEquals(wings, _peopleWingsResolved)) PeopleResolveWings(wings);
        if (_peopleWingPlan.Length == 0) return;

        var s = float.IsFinite(p.WingSpread01) ? Math.Clamp(p.WingSpread01, 0f, 1f) : 0f;
        var turn = _peopleWingTurn!;
        var turned = _peopleWingTurned!;
        foreach (var (j, _, _) in _peopleWingPlan) { turn[j] = Id; turned[j] = false; }
        foreach (var (j, side, w) in _peopleWingPlan)
        {
            // LC10: a staged joint takes its stage's fraction of the turn at this progress (WingUnfurl.Evaluate: the
            // smoothstep between the stage's keys, exactly 0 at 0 and 1 at 1); an unstaged joint the progress itself.
            var fo = w.Stage is { } st ? (float)WingUnfurl.Evaluate(st.Out, s) : s;
            var fb = w.Stage is { } sb ? (float)WingUnfurl.Evaluate(sb.Back, s) : s;
            var outDeg = w.RestOutDeg + (w.SpreadOutDeg - w.RestOutDeg) * fo;
            var backDeg = w.RestBackDeg + (w.SpreadBackDeg - w.RestBackDeg) * fb;
            // A zero turn stays the exact identity (no normalised product), so a joint at the bind keeps its bits.
            var own = outDeg == 0f && backDeg == 0f
                ? Id
                : Norm(Mul(AxisDeg(Vector3.Up, -side * backDeg), AxisDeg(Vector3.Right, side * outDeg)));
            turn[j] = own;
            turned[j] = true;

            var post = own;
            if (w.HoldParent)
            {
                // The parents' turns, top first: T_top x ... x T_parent, the rotation this layer added above j.
                var above = Id;
                var any = false;
                for (var a = _rig.Parents[j]; a > 0; a = _rig.Parents[a])
                {
                    if (!turned[a] || turn[a] == Id) continue;
                    above = Norm(Mul(turn[a], above));
                    any = true;
                }
                if (any) post = Norm(Mul(Inv(above), own));
            }
            if (post != Id) Post(_base, j, post);
        }
    }

    /// <summary>Resolves a PeopleWings against this rig: every joint whose id has a side segment ("R" or "L") and
    /// whose explicit-side key, else whose side-free "X" key, the map holds, in joint order.</summary>
    private void PeopleResolveWings(PeopleWings wings)
    {
        var plan = new List<(int, float, PeopleWingJoint)>();
        var ids = _rig.JointIds;
        for (var j = 1; j < ids.Count; j++)
        {
            var segs = ids[j].Split('.');
            var at = Array.FindIndex(segs, 1, x => x is "R" or "L");
            if (at < 0) continue;
            var side = segs[at] == "R" ? 1f : -1f;
            if (!wings.Joints.TryGetValue(ids[j], out var w))
            {
                segs[at] = "X";
                if (!wings.Joints.TryGetValue(string.Join('.', segs), out w)) continue;
            }
            plan.Add((j, side, w));
        }
        _peopleWingPlan = plan.ToArray();
        _peopleWingTurn ??= new Quaternion[ids.Count];
        _peopleWingTurned ??= new bool[ids.Count];
        _peopleWingsResolved = wings;
    }

    // =========================================================================================================
    // After the attack layer (called once from ComposeJoints, after the legs and the final clamp)
    // =========================================================================================================

    /// <summary>
    /// The post-attack people layers, in an order that keeps each from undoing the last: the look first, because
    /// spine.2 is the arms' parent and an arm solved before it would be carried off its target; airborne next;
    /// then the arms (gesture, grip, bow), each solved against the posture above it. They run after the legs and
    /// after ComposeJoints' final clamp, so the people wrist limit (D79) is the last word on a gripping wrist.
    /// </summary>
    private void PeoplePost(in Tick t, PeopleInput p)
    {
        if (p.Motion is not { } m) return;
        var gesture = PeopleGestureOf(p, m);
        if (PeopleLook(t, p, m)) _rig.Fk(_local, _global);
        if (gesture is { } g && PeopleGestureHead(p.Gesture!, g, p)) _rig.Fk(_local, _global);
        if (p.Airborne && PeopleAirborne(m)) _rig.Fk(_local, _global);
        PeopleArms(t, p, m, gesture);
        _rig.Fk(_local, _global);
    }

    /// <summary>
    /// The look: LookPitchDeg and LookYawDeg (or the direction from head.0 to LookTargetWorld) clamped to the
    /// kit's limits and spread over motion.look.split's joints. Each joint takes its share as a yaw about its up
    /// axis then a pitch about its lateral axis (pitch first in the joint's frame, so a turned head nods about its
    /// own ear-to-ear line), and stays within its own joint limit. A joint the attack layer drives is left alone.
    /// </summary>
    private bool PeopleLook(in Tick t, PeopleInput p, PeopleMotion m)
    {
        var pitch = p.LookPitchDeg;
        var yaw = p.LookYawDeg;
        if (p.LookTargetWorld is { } target)
        {
            var hj = _rig.IndexOf("head.0");
            if (hj > 0)
            {
                var d = Rot(Inv(YawQ(_psi)), target - JsToWorld(t, _global[hj].Origin));
                var flat = MathF.Sqrt(d.X * d.X + d.Z * d.Z);
                if (d.LengthSquared() > 1e-12f)
                {
                    yaw = Mathf.RadToDeg(MathF.Atan2(d.Z, d.X));
                    pitch = Mathf.RadToDeg(MathF.Atan2(d.Y, flat));
                }
            }
        }
        if (!float.IsFinite(pitch)) pitch = 0f;
        if (!float.IsFinite(yaw)) yaw = 0f;
        pitch = Math.Clamp(pitch, -MathF.Abs(m.LookPitchClampDeg), MathF.Abs(m.LookPitchClampDeg));
        yaw = Math.Clamp(yaw, -MathF.Abs(m.LookYawClampDeg), MathF.Abs(m.LookYawClampDeg));
        if (pitch == 0f && yaw == 0f) return false;
        var any = false;
        foreach (var (joint, share) in m.LookSplit)
        {
            var j = _rig.IndexOf(joint);
            if (j <= 0 || _owned[j]) continue;
            Post(_local, j, Axis(Vector3.Up, -Mathf.DegToRad(share * yaw)));
            Post(_local, j, AxisDeg(Vector3.Back, share * pitch));
            _local[j] = ClampTrack(_local[j], j);
            any = true;
        }
        return any;
    }

    /// <summary>
    /// Airborne: the legs leave their plants (a jump is not a stance) and hang at the rest crouch with the knees
    /// bent airborne.kneeDeg more about each knee's own bend axis, as the death layer bends them; the free arms
    /// rise airborne.armRaiseDeg outward. Legs an attack released and arms an attack drives are left alone.
    /// </summary>
    private bool PeopleAirborne(PeopleMotion m)
    {
        var any = false;
        foreach (var leg in _legs)
        {
            if (leg.Mode == FootMode.Released) continue;
            var l = leg.Leg;
            _local[l.Hip] = _rest[l.Hip]; _local[l.Knee] = _rest[l.Knee]; _local[l.Ankle] = _rest[l.Ankle];
            Post(_local, l.Knee, AxisDeg(leg.KneeAxis, m.AirborneKneeDeg));
            _local[l.Knee] = ClampTrack(_local[l.Knee], l.Knee);
            any = true;
        }
        foreach (var c in _armChains)
        {
            var ch = _rig.Chains[c];
            if (ch.Joints.Length == 0 || _owned[ch.Joints[0]]) continue;
            var side = ch.Tip.Z < 0f ? -1f : 1f;
            Post(_local, ch.Joints[0], AxisDeg(Vector3.Right, -side * m.AirborneArmRaiseDeg));
            _local[ch.Joints[0]] = ClampTrack(_local[ch.Joints[0]], ch.Joints[0]);
            any = true;
        }
        return any;
    }

    // ---- the arms ------------------------------------------------------------------------------------------

    /// <summary>The arm chain of one side: the chain the HAND socket rides when it is an arm of three joints,
    /// else the Arm-role chain on that side (tip z, the gait swing's rule); -1 when the body has none.</summary>
    internal int PeopleArmChain(bool right)
    {
        if (_sockets.TryGetValue(right ? BodySocket.HandR : BodySocket.HandL, out var s) && s.Joint > 0)
        {
            var c = _rig.ChainOfJoint(s.Joint);
            if (c >= 0 && _rig.Chains[c].Role == BoneRole.Arm && _rig.Chains[c].Joints.Length >= 3) return c;
        }
        foreach (var c in _armChains)
        {
            var ch = _rig.Chains[c];
            if (ch.Joints.Length >= 3 && (ch.Tip.Z < 0f) != right) return c;
        }
        return -1;
    }

    /// <summary>The hand point of an arm chain in its wrist joint's frame: the HAND socket when it rides the
    /// wrist, else the chain's tip (the fist's far end).</summary>
    private Vector3 PeopleHandLocal(int chain, bool right)
    {
        var ch = _rig.Chains[chain];
        var j2 = ch.Joints[2];
        if (_sockets.TryGetValue(right ? BodySocket.HandR : BodySocket.HandL, out var s) && s.Joint == j2) return s.Local;
        return ch.Tip - _rig.Pivots[j2];
    }

    /// <summary>The grip offset in the wrist frame: grip.offset turned by the grip pitch, its z mirrored for the
    /// left hand (the offset is authored for the right).</summary>
    private static Vector3 PeopleGripExtent(PeopleInput p, bool right)
    {
        var o = p.GripOffset;
        if (!right) o = new Vector3(o.X, o.Y, -o.Z);
        return Rot(AxisDeg(Vector3.Back, p.GripPitchDeg), o);
    }

    /// <summary>The body's rotation, world from joint space: BodyLocal's basis with its live scale removed.</summary>
    private Quaternion PeopleBodyRot() => RotOf(_bodyLocal.Basis.Orthonormalized());

    private bool PeopleChainOwned(int chain)
    {
        if (chain < 0) return false;
        foreach (var j in _rig.Chains[chain].Joints) if (_owned[j]) return true;
        return false;
    }

    /// <summary>The grip point of one hand, joint space, for the wrist as it is posed now.</summary>
    private Vector3 PeopleGripJs(int chain, bool right, Vector3 extent)
    {
        var j2 = _rig.Chains[chain].Joints[2];
        return _global[j2] * (PeopleHandLocal(chain, right) + extent);
    }

    /// <summary>
    /// Two-bone IK of one arm so its grip point (the hand point plus <paramref name="extent"/>, in the wrist
    /// frame) reaches <paramref name="targetJs"/>, with the wrist's global rotation <paramref name="endJs"/> (null:
    /// a straight wrist). The shoulder and elbow are clamped to the rig's limits and the wrist to
    /// motion.wristLimit (D79). Because the clamped wrist and elbow land the grip point a little off, the wrist's
    /// own target is corrected by the residual and the solve repeated, as the leg IK re-aims its ankle.
    /// </summary>
    private void PeopleSolveArm(int chain, bool right, Vector3 targetJs, Quaternion? endJs, Vector3 extent,
                                PeopleMotion m)
    {
        var js = _rig.Chains[chain].Joints;
        int j0 = js[0], j1 = js[1], j2 = js[2];
        var ext = PeopleHandLocal(chain, right) + extent;
        var parent = _rig.Parents[j0];
        var pv = _rig.Pivots;
        // Elbows back and down, the pole LimbAim gives an attacking arm, so a held weapon's elbow agrees with it.
        var pole = new Vector3(-1f, -1f, 0f).Normalized();
        var wrist = targetJs - Rot(endJs ?? RotOf(_global[j2].Basis), ext);
        for (var it = 0; it < 4; it++)
        {
            var pg = parent >= 0 ? RotOf(_global[parent].Basis) : Id;
            var a = parent >= 0 ? _global[parent] * _rig.RestLocal[j0] : _rig.RestLocal[j0];
            var (r0, r1, _) = TwoBone(a, wrist, pole, pv[j0], pv[j1], pv[j2]);
            _local[j0] = ClampTrack(Norm(Mul(Inv(pg), r0)), j0);
            _local[j1] = ClampTrack(Norm(Mul(Inv(r0), r1)), j1);
            var g0 = (parent >= 0 ? _global[parent] : Transform3D.Identity) * new Transform3D(new Basis(_local[j0]), _rig.RestLocal[j0]);
            var g1 = g0 * new Transform3D(new Basis(_local[j1]), _rig.RestLocal[j1]);
            // The wrist's local from the elbow as CLAMPED, so the hand turns to the item whatever the elbow allowed.
            _local[j2] = endJs is { } e ? PeopleClampWrist(Norm(Mul(Inv(RotOf(g1.Basis)), e)), j2, m) : Id;
            _global[j0] = g0; _global[j1] = g1;
            _global[j2] = g1 * new Transform3D(new Basis(_local[j2]), _rig.RestLocal[j2]);
            var got = _global[j2] * ext;
            var miss = targetJs - got;
            if (miss.LengthSquared() < 1e-12f) break;
            wrist += miss;
        }
    }

    /// <summary>Only the wrist: the arm stays where the layers above put it and the hand turns to the item.</summary>
    private void PeopleTurnWrist(int chain, Quaternion endJs, PeopleMotion m)
    {
        var js = _rig.Chains[chain].Joints;
        var j2 = js[2];
        _local[j2] = PeopleClampWrist(Norm(Mul(Inv(RotOf(_global[js[1]].Basis)), endJs)), j2, m);
        _global[j2] = _global[js[1]] * new Transform3D(new Basis(_local[j2]), _rig.RestLocal[j2]);
    }

    private Quaternion PeopleClampWrist(Quaternion q, int j2, PeopleMotion m)
        => Clamp(q, new JointLimit(m.WristCone, m.WristTwist, null, 0f, 0f), _rig.TwistAxis(j2));

    /// <summary>
    /// The arms. Targets, by precedence: a gesture (on an arm no attack drives); the active window's grip height
    /// for the main hand; the bow's aim and nock; the off hand on the item for Hilt and Spaced. A hand that holds
    /// the item turns to it (end rotation item x inverse(grip)) whether or not its position is driven.
    /// </summary>
    private void PeopleArms(in Tick t, PeopleInput p, PeopleMotion m, PeopleGesture? gesture)
    {
        var right = PeopleArmChain(true);
        var left = PeopleArmChain(false);
        if (right < 0 && left < 0) return;
        var rb = PeopleBodyRot();
        var inv = Inv(rb);
        var gripInv = Inv(AxisDeg(Vector3.Back, p.GripPitchDeg));
        Quaternion? itemJs = p.HeldOrientationWorld is { } h && h.LengthSquared() > 1e-12f ? Norm(Mul(inv, Norm(h))) : null;
        var extR = PeopleGripExtent(p, true);
        var extL = PeopleGripExtent(p, false);

        // The main hand's grip extent counts only while it holds the item, so a gesture moves the hand it draws.
        Quaternion? endR = p.Grip is not (PeopleGrip.None or PeopleGrip.Bow) && itemJs is { } ij ? Norm(Mul(ij, gripInv)) : null;
        var (gestR, gestL, waveDeg) = gesture is { } g
            ? PeopleGestureTargets(t, p, p.Gesture!, g, right, left, endR is null ? Vector3.Zero : extR, Vector3.Zero)
            : (null, null, 0f);

        if (p.Grip == PeopleGrip.Bow)
        {
            PeopleBow(t, p, m, right, left, itemJs, gripInv, extR, extL, gestR, gestL);
            return;
        }

        // The main (right) hand.
        if (right >= 0)
        {
            Vector3? target = gestR;
            if (target is null && endR is { } e && p.HeldHeightWorld is { } hy && float.IsFinite(hy))
            {
                // The active window (D11): the grip point keeps its plan position and moves to the ribbon's height.
                var js = _rig.Chains[right].Joints;
                var at = JsToWorld(t, _global[js[2]].Origin + Rot(e, PeopleHandLocal(right, true) + extR));
                target = WorldToJs(t, new Vector3(at.X, hy, at.Z));
            }
            if (target is { } tg) PeopleSolveArm(right, true, tg, endR, endR is null ? Vector3.Zero : extR, m);
            else if (endR is { } e2) PeopleTurnWrist(right, e2, m);
            if (waveDeg != 0f) PeopleWave(right, waveDeg);
        }

        // The off (left) hand: on the item's own axis for a two-hand grip, else its gesture.
        if (left < 0) return;
        if (p.Grip is PeopleGrip.Hilt or PeopleGrip.Spaced && itemJs is { } item && endR is { } end && right >= 0)
        {
            var grip = PeopleGripJs(right, true, extR);
            var off = grip + Rot(item, new Vector3(p.OffGripX, 0f, 0f));
            PeopleSolveArm(left, false, off, end, extL, m);
        }
        else if (gestL is { } gl) PeopleSolveArm(left, false, gl, null, Vector3.Zero, m);
    }

    // ---- read-only views for the tests (PeoplePoseTests), in world space ------------------------------------

    /// <summary>A joint's posed pivot in world space this tick; null when the rig has no such joint.</summary>
    internal Vector3? PeopleJointWorld(string jointId)
    {
        var j = _rig.IndexOf(jointId);
        return j < 0 ? null : _rootNow + _bodyLocal * _global[j].Origin;
    }

    /// <summary>One hand's grip point in world space as posed this tick, with <paramref name="p"/>'s grip offset and
    /// pitch: the point the layers above aim. Null when that side has no three-joint arm.</summary>
    internal Vector3? PeopleGripWorld(bool right, PeopleInput p)
    {
        var c = PeopleArmChain(right);
        return c < 0 ? null : _rootNow + _bodyLocal * PeopleGripJs(c, right, PeopleGripExtent(p, right));
    }

    /// <summary>The wrist's local rotation of one side's arm (the angle a wrist limit clamps).</summary>
    internal Quaternion? PeopleWristLocal(bool right)
    {
        var c = PeopleArmChain(right);
        return c < 0 ? null : _local[_rig.Chains[c].Joints[2]];
    }

    /// <summary>The wave's forearm: the elbow turned about the forward axis after the arm is solved up and out.</summary>
    private void PeopleWave(int chain, float deg)
    {
        var j1 = _rig.Chains[chain].Joints[1];
        Post(_local, j1, AxisDeg(Vector3.Right, deg));
        _local[j1] = ClampTrack(_local[j1], j1);
        _rig.Fk(_local, _global);
    }

    /// <summary>
    /// The bow (D12, D86): the bow in the LEFT hand. Its aim pose (the left grip point at the shoulder plus the
    /// facing times 0.85 of the arm's length, at shoulder height, the bow's +X along the facing and +Y up; the
    /// right grip point at the nock, item-frame x = OffGripX) is blended over the hold with w_aim: BowDraw01 while
    /// the phase reads windup or idle (the bow's attack arrives as idle, spec 5.9), 1 in the active window,
    /// easing out over the recovery. At w_aim 0 no arm moves: the left hand is at its hold, only turned to the bow.
    /// </summary>
    private void PeopleBow(in Tick t, PeopleInput p, PeopleMotion m, int right, int left, Quaternion? itemJs,
                           Quaternion gripInv, Vector3 extR, Vector3 extL, Vector3? gestR, Vector3? gestL)
    {
        var w = t.Phase switch
        {
            BodyAttackPhase.Active => 1f,
            BodyAttackPhase.Recovery => 1f - Smooth01(t.R),
            _ => float.IsFinite(p.BowDraw01) ? Math.Clamp(p.BowDraw01, 0f, 1f) : 0f,
        };
        if (left < 0)
        {
            if (right >= 0 && gestR is { } gr0) PeopleSolveArm(right, true, gr0, null, Vector3.Zero, m);
            return;
        }
        var aimJs = Norm(Mul(Inv(PeopleBodyRot()), YawQ(_psi)));
        var hold = itemJs ?? Norm(Mul(RotOf(_global[_rig.Chains[left].Joints[2]].Basis), Inv(gripInv)));
        var bow = w > 0f ? Slerp(hold, aimJs, w) : hold;
        var endL = Norm(Mul(bow, gripInv));

        if (w > 0f)
        {
            var ch = _rig.Chains[left];
            var shoulder = _global[ch.Joints[0]].Origin;
            var fwd = Rot(aimJs, Vector3.Right);
            var aim = shoulder + fwd * (PeopleBowReach * ch.L);
            var now = _global[ch.Joints[2]] * (PeopleHandLocal(left, false) + extL);
            PeopleSolveArm(left, false, now.Lerp(aim, w), endL, extL, m);
            if (right >= 0)
            {
                var nock = PeopleGripJs(left, false, extL) + Rot(bow, new Vector3(p.OffGripX, 0f, 0f));
                var nowR = PeopleGripJs(right, true, extR);
                PeopleSolveArm(right, true, nowR.Lerp(nock, w), endL, extR, m);
            }
            return;
        }
        if (gestL is { } gl) PeopleSolveArm(left, false, gl, endL, extL, m);
        else if (itemJs is not null) PeopleTurnWrist(left, endL, m);
        if (right >= 0 && gestR is { } gr) PeopleSolveArm(right, true, gr, null, Vector3.Zero, m);
    }

    // ---- gestures ------------------------------------------------------------------------------------------

    /// <summary>The gesture this tick, or null: none, "stand", or a key that is not both in motion.gestures and
    /// one this solver acts out. Such a key draws nothing and is reported once per body (a miss is visible, D21),
    /// on any body, armed or not.</summary>
    private PeopleGesture? PeopleGestureOf(PeopleInput p, PeopleMotion m)
    {
        var key = p.Gesture;
        if (string.IsNullOrEmpty(key) || key == "stand") return null;
        if (m.Gestures.TryGetValue(key, out var g) && PeopleKnownGestures.Contains(key)) return g;
        if (_peopleNoticed.Add(key))
            _notices.Add($"[people] {_r.EnemyId}: gesture '{key}' is not a motion.gestures key this solver acts out; nothing is drawn (D21)");
        return null;
    }

    /// <summary>The gestures' head motion on head.0: ledger and read look down headDownDeg; nod pitches
    /// -ampDeg x sin(2 pi GestureT), down then up, once.</summary>
    private bool PeopleGestureHead(string key, PeopleGesture g, PeopleInput p)
    {
        var deg = key switch
        {
            "ledger" or "read" => -g.Num("headDownDeg"),
            "nod" => -g.Num("ampDeg") * MathF.Sin(2f * MathF.PI * (float.IsFinite(p.GestureT) ? Math.Clamp(p.GestureT, 0f, 1f) : 0f)),
            _ => 0f,
        };
        var hj = _rig.IndexOf("head.0");
        if (hj <= 0 || _owned[hj] || deg == 0f) return false;
        Post(_local, hj, AxisDeg(Vector3.Back, deg));
        _local[hj] = ClampTrack(_local[hj], hj);
        return true;
    }

    /// <summary>
    /// Spec 5.7's gestures as grip-point targets (joint space) for the arms no attack drives, plus their head
    /// motion (PeopleGestureHead). Timings and amplitudes are motion.gestures' numbers; the places are the rig's own:
    /// "overhead" is the shoulder plus the arm's length straight up, "in front" the shoulder plus its length along
    /// the facing, "down-front" half the arm's length down and half forward (the bisector a hand rests on when it
    /// holds a tool or a book), "the brow" the point between head.0 and APEX pushed forward by half that span.
    /// Looping gestures (hoe, hammer, wave) run on the body clock, which a freeze or a stun holds (D14).
    /// </summary>
    private (Vector3? Right, Vector3? Left, float WaveDeg) PeopleGestureTargets(in Tick t, PeopleInput p, string key,
        PeopleGesture g, int right, int left, Vector3 extR, Vector3 extL)
    {
        var gt = float.IsFinite(p.GestureT) ? Math.Clamp(p.GestureT, 0f, 1f) : 0f;
        var rb = PeopleBodyRot();
        var fwd = Rot(Inv(rb), Rot(YawQ(_psi), Vector3.Right));     // the facing, joint space (level)
        var up = Rot(Inv(rb), Vector3.Up);
        var side = Rot(Inv(rb), Rot(YawQ(_psi), Vector3.Back));     // the body's right, level
        bool Free(int c) => c >= 0 && !PeopleChainOwned(c);

        Vector3 Shoulder(int c) => _global[_rig.Chains[c].Joints[0]].Origin;
        float Len(int c) => _rig.Chains[c].L;
        Vector3 Hand(int c, bool r) => _global[_rig.Chains[c].Joints[2]] * (PeopleHandLocal(c, r) + (r ? extR : extL));
        Vector3 DownFront(int c) => Shoulder(c) + (fwd - up) * (0.5f * Len(c));

        Vector3? r = null, l = null;
        switch (key)
        {
            case "cast":
            {
                // In over inMs, held holdMs, out over outMs; GestureT runs over the three together.
                float i = g.Num("inMs"), h = g.Num("holdMs"), o = g.Num("outMs");
                var total = i + h + o;
                var ms = gt * total;
                var w = total <= 0f ? 0f
                      : ms < i ? Smooth01(ms / MathF.Max(i, 1e-3f))
                      : ms < i + h ? 1f
                      : 1f - Smooth01((ms - i - h) / MathF.Max(o, 1e-3f));
                if (w <= 0f) break;
                var reach = fwd * g.Vec("hand", 0) + up * g.Vec("hand", 1);
                if (Free(right)) r = Hand(right, true).Lerp(Shoulder(right) + reach, w);
                if (Free(left)) l = Hand(left, false).Lerp(Shoulder(left) + reach, w);
                break;
            }
            case "chop":
            {
                // The right hand overhead over the first half of chop.ms, then down to the down-front point.
                if (!Free(right)) break;
                var over = Shoulder(right) + up * Len(right);
                r = gt < 0.5f ? Hand(right, true).Lerp(over, Smooth01(gt / 0.5f))
                              : over.Lerp(DownFront(right), Smooth01((gt - 0.5f) / 0.5f));
                break;
            }
            case "hoe":
            case "hammer":
            {
                // Both hands on a loop in the body's forward-up plane around the down-front point.
                var ph = 2f * MathF.PI * g.Num("hz") * _clock;
                var loop = (fwd * MathF.Cos(ph) + up * MathF.Sin(ph)) * g.Num("amp");
                if (Free(right)) r = DownFront(right) + loop;
                if (Free(left)) l = DownFront(left) + loop;
                break;
            }
            case "ledger":
            case "read":
                if (Free(right)) r = DownFront(right);
                if (Free(left)) l = DownFront(left);
                break;
            case "wave":
                // The right arm raised up and out; the forearm waves about the forward axis after the solve.
                if (Free(right)) r = Shoulder(right) + (up + side) * (Len(right) * MathF.Sqrt(0.5f));
                break;
            case "point":
            {
                if (!Free(right)) break;
                var dir = fwd;
                if (p.LookTargetWorld is { } tw)
                {
                    var d = WorldToJs(t, tw) - Shoulder(right);
                    if (d.LengthSquared() > 1e-12f) dir = d.Normalized();
                }
                r = Shoulder(right) + dir * Len(right);
                break;
            }
            case "salute":
            {
                if (!Free(right)) break;
                var hj = _rig.IndexOf("head.0");
                if (hj <= 0 || !_sockets.TryGetValue(BodySocket.Apex, out var apex)) break;
                var head = _global[hj].Origin;
                var top = _global[apex.Joint] * apex.Local;
                var span = (top - head).Length();
                r = (head + top) * 0.5f + fwd * (0.5f * span);
                break;
            }
        }
        var wave = key == "wave" && r is not null ? g.Num("ampDeg") * MathF.Sin(2f * MathF.PI * g.Num("hz") * _clock) : 0f;
        return (r, l, wave);
    }
}
