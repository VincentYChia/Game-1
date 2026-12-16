using Game1.Core.Combat;
using Game1.Core.Combat.Sweep;
using Game1.Core.Data;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;
using static Game1.Godot.BodyConfig;

namespace Game1.Visual.Tests;

/// <summary>
/// THE POSE SOLVER, HELD TO NUMBERS IT DID NOT PRODUCE (spec 9.1 BodyPoseTests).
///
/// Every case carries its 9.1 marker. [SYN] cases build their recipes, configs and rest geometry here, from the
/// spec's own numbers: the leg geometry of wolf_grey (Appendix B), golem_stone (Appendix A) and beetle_brown (2.9)
/// is typed in, and so is the 2.4 animation block. [GATE] cases need a sibling wave-1 task (the loader, resolver or
/// mesher) and run at the wave gate. [LIB] cases need wave-5 data and are attribute-skipped (BodyTestGates).
///
/// Expected values come from the spec (the rest crouch fractions 0.105 / 0.06 / 0.13 and golem's build-line stance
/// 0.75 of 5.1 and 8, the 5.12 ledger), from hand formulas written out here (the Arc front, the Gather jaw, the
/// Descend fist), or from an independent formulation (a second forward kinematics for the socket). Nothing here
/// derives an expectation by calling the code under test a second way.
/// </summary>
public class BodyPoseTests
{
    private readonly ITestOutputHelper _out;
    public BodyPoseTests(ITestOutputHelper output) => _out = output;

    private const float Dt = 1f / 60f;

    // =========================================================================================================
    // The config: spec 2.4's shipped numbers, typed in
    // =========================================================================================================

    private static JointLimit Cone(float cone, float twist) => new(cone, twist, null, 0f, 0f);
    private static JointLimit Hinge(float lo, float hi, Vector3 axis) => new(0f, 0f, axis, lo, hi);

    private static BodyConfig Config()
    {
        var c = new BodyConfig();
        var a = c.Animation;
        a.Turn = new TurnParams { DegPerSec = 540, MinDegPerSec = 180, WindupLockAt = 0.6f };
        a.Heading = new HeadingParams { Tau = 0.12f, MoveFrac = 0.15f };
        a.SlopeTiltMaxDeg = 10; a.SlopeTiltGain = 0.5f;
        a.Lod = new LodParams { A0Tiles = 20, BossScale = 1.5f, A1Tiles = 48, A2Tiles = 90, Hysteresis = 0.10f, A1Every = 2, A2Every = 4 };
        a.Gaits[GaitKind.Quad] = new GaitTable { Stride = 0.55f, Duty = 0.65f, Lift = 0.08f, TrotStride = 0.85f, TrotDuty = 0.50f, WalkBelow = 0.55f, TrotAbove = 0.75f };
        a.Gaits[GaitKind.Multipod6] = new GaitTable { Stride = 0.40f, Duty = 0.55f, Lift = 0.12f };
        a.Gaits[GaitKind.Multipod8] = new GaitTable { Stride = 0.36f, Duty = 0.60f, Lift = 0.10f, Wave = 0.125f };
        a.Gaits[GaitKind.Biped] = new GaitTable { Stride = 0.34f, Duty = 0.60f, Lift = 0.06f, ArmSwingDeg = 18, PelvisRollDeg = 4 };
        a.Gaits[GaitKind.Hop] = new GaitTable { Every = 0.5f, Squash = (0.86f, 1.07f), Stretch = (1.08f, 0.96f), Height = 0.10f };
        a.Gaits[GaitKind.Slither] = new GaitTable { Wavelength = 0.6f, AmplitudeDeg = 16 };
        a.Gaits[GaitKind.Hover] = new GaitTable { LeanDegPerUnit = 6, LeanMaxDeg = 12, DangleDeg = 10 };
        a.Feet = new FeetParams
        {
            SettleSec = 0.25f, SettleStepSec = 0.15f, PelvisDropMax = 0.25f, PelvisRiseMax = 0.10f, PelvisGain = 0.6f,
            ResetJump = 1.0f, StepErr = 0.45f, SettleErr = 0.10f, StrainMax = 0.95f, StanceStrain = 0.80f,
            CrouchMax = 0.15f, CrouchStep = 0.005f, SwingMinTicks = 3, CatchUpLift = 0.5f, SkidTiltDeg = 8,
        };
        a.Idle[IdleVerb.Breathe] = new IdleParams { SpinePitchDeg = 1.5f, Hz = 0.30f, BreathScale = 0.012f, TailSwayDeg = 6, TailHz = 0.5f };
        a.Idle[IdleVerb.Pulse] = new IdleParams { Scale = 0.03f, Hz = 0.6f };
        a.Idle[IdleVerb.Twitch] = new IdleParams { Deg = 8, EverySec = 1.7f, Chance = 0.35f, FlickFrac = 0.25f };
        a.Idle[IdleVerb.CorePulse] = new IdleParams { Emit = 0.2f, Hz = 0.4f };
        a.Idle[IdleVerb.Sway] = new IdleParams { RollDeg = 3, Hz = 0.35f };
        a.Idle[IdleVerb.HoverBob] = new IdleParams { Amp = 0.03f, Hz = 0.5f };
        a.Idle[IdleVerb.Writhe] = new IdleParams { Deg = 12, Hz = 0.4f };
        a.Idle[IdleVerb.WeightShift] = new IdleParams { Shift = 0.02f, Hz = 0.15f };
        a.Idle[IdleVerb.Wobble] = new IdleParams { YawDeg = 15, Hz = 0.5f };
        a.CoilDepth[WindupBand.Unclaimed] = 0.5f; a.CoilDepth[WindupBand.Flick] = 0.35f; a.CoilDepth[WindupBand.Swing] = 0.60f;
        a.CoilDepth[WindupBand.Heave] = 0.85f; a.CoilDepth[WindupBand.Commit] = 1.0f;
        a.Hit = new HitParams
        {
            FlashMs = 80, CritFlashMs = 160, InSec = 0.05f, OutSec = 0.14f, Squash = (0.90f, 1.05f), CritSquash = (0.85f, 1.08f),
            OffsetVS = (0.04f, 0.10f), OffsetInSec = 0.08f, OffsetOutSec = 0.18f, StingMs = 40, CritStingMs = 70, DotFlashMs = 40,
            ShiverDeg = 3, ShiverHz = 30, ShiverSec = 0.12f, FlinchDeg = 8,
        };
        a.Death = new DeathParams { FallSec = 0.6f, GreySec = 1.0f, HoldSec = 5.0f, DissolveSec = 0.8f, SupportSamples = 48 };
        a.DeathVerbs[DeathVerb.ToppleSide] = new DeathVerbParams { Sec = 0.6f, Deg = 80, KneeDeg = 20, NeckDeg = -20 };
        a.DeathVerbs[DeathVerb.ToppleBack] = new DeathVerbParams { Sec = 0.6f, Deg = 75, KneeDeg = 30 };
        a.DeathVerbs[DeathVerb.Melt] = new DeathVerbParams { Sec = 0.8f, Y = 0.35f, XZ = 1.25f };
        a.DeathVerbs[DeathVerb.Curl] = new DeathVerbParams { Sec = 0.7f, RollDeg = 180, KneeDeg = 120 };
        a.DeathVerbs[DeathVerb.Crumble] = new DeathVerbParams { Sec = 0.6f, PitchDeg = 20, Sink = 0.2f };
        a.DeathVerbs[DeathVerb.Collapse] = new DeathVerbParams { Sec = 0.6f, KneeDeg = 60, SpinePitchDeg = 40, DissolveAt = 2.0f };
        a.DeathVerbs[DeathVerb.Disperse] = new DeathVerbParams { Sec = 0.6f, Rise = 0.1f, DissolveAt = 0.3f, DissolveSec = 1.2f };
        a.DeathVerbs[DeathVerb.Unravel] = new DeathVerbParams { Sec = 0.6f, TendrilPitchDeg = -60, ToppleDeg = 45 };
        a.DeathVerbs[DeathVerb.Shrink] = new DeathVerbParams { Sec = 0.3f };
        a.Spawn = new SpawnParams { MaterializeSec = 0.4f, RiseRef = 0.1f };
        a.Status = new StatusParams { InvisibleGhost = 0.85f, PhasedGhost = 0.5f, StunDroopDeg = 15 };
        a.Flee = new FleeParams { TiltDeg = 10, HeadDeg = -10, TailDeg = -20 };
        var leg = new[] { Cone(70, 20), Cone(150, 10), Cone(40, 10) };
        a.Limits[BoneRole.Spine] = [Cone(25, 15)];
        a.Limits[BoneRole.Neck] = [Cone(45, 30)];
        a.Limits[BoneRole.Head] = [Cone(50, 40)];
        a.Limits[BoneRole.Jaw] = [Hinge(0, 40, new Vector3(0, 0, -1))];
        a.Limits[BoneRole.Tail] = [Cone(50, 20)];
        a.Limits[BoneRole.LegFore] = leg; a.Limits[BoneRole.LegMid] = leg; a.Limits[BoneRole.LegHind] = leg; a.Limits[BoneRole.Leg] = leg;
        a.Limits[BoneRole.Arm] = [Cone(110, 40), Cone(150, 10), Cone(50, 30)];
        a.Limits[BoneRole.Wing] = [Cone(80, 30)];
        a.Limits[BoneRole.Antenna] = [Cone(40, 20)];
        a.Limits[BoneRole.Mandible] = [Hinge(0, 45, new Vector3(0, -1, 0))];
        a.Limits[BoneRole.Tendril] = [Cone(80, 30)];
        a.Limits[BoneRole.Tentacle] = [Cone(90, 30)];
        a.Limits[BoneRole.Stinger] = [Cone(70, 20)];
        a.Limits[BoneRole.Core] = [Cone(0, 0)];
        a.ScaleClamp = (0.8f, 1.25f); a.LungeTiles = (0.15f, 0.55f); a.LungeVS = 0.3f;
        a.CoilMinWindupMs = 150; a.RecoveryOvershootDegPerLag = 60;

        c.StrikeStyles[StrikeStyle.Aim] = new StrikeParams { ReachCocked = 0.55f, ReachStruck = 1.0f, Raise = 0.0f, CoilPull = 0.12f, Lean = 0.0f, JawOpenDeg = 0 };
        c.StrikeStyles[StrikeStyle.AimBoth] = new StrikeParams { ReachCocked = 0.55f, ReachStruck = 1.0f, Raise = 0.25f, CoilPull = 0.12f, Lean = 0.1f, Gap = 0.35f };
        c.StrikeStyles[StrikeStyle.WhipOver] = new StrikeParams { CurlDeg = 110, UpDeg = 25, DipDeg = 20, Clearance = 0.06f, CoilPull = 0.08f, Lean = 0.1f };
        c.StrikeStyles[StrikeStyle.Spin] = new StrikeParams { LagDeg = 25, CoilPull = 0.05f, Lean = 0.0f };
        c.StrikeStyles[StrikeStyle.Stomp] = new StrikeParams { Lift = 0.10f, PitchDeg = 8, LandSquash = (0.92f, 1.05f), LandSec = 0.12f, Lean = 0.0f };
        c.StrikeStyles[StrikeStyle.Surge] = new StrikeParams { Lift = 0.12f, Drop = 0.3f, Lean = 0.0f };
        c.StrikeStyles[StrikeStyle.Brace] = new StrikeParams { LeanBackDeg = 8, ThrustDeg = 6, ArmSpreadDeg = 35, EmitPulse = 0.8f, Lean = 0.0f };
        c.StrikeStyles[StrikeStyle.Bulge] = new StrikeParams { XZ = 0.22f, Y = -0.12f, CoilXZ = 0.05f, CoilY = -0.10f, Lean = 0.0f };

        void V(string k, StrikeParams p) => c.Verbs[k] = p;
        V("beast_bite", new() { Lean = 0.4f, JawOpenDeg = 35 }); V("beast_claw", new() { Lean = 0.2f, Raise = 0.35f });
        V("beast_lunge", new() { Lean = 1.0f, JawOpenDeg = 25 }); V("ooze_engulf", new() { XZ = 0.22f, Y = -0.12f });
        V("ooze_splash", new() { XZ = 0.16f, Y = -0.08f }); V("ooze_dissolve", new() { XZ = 0.25f, Y = -0.18f });
        V("insect_mandible", new() { Lean = 0.3f, JawOpenDeg = 40 }); V("insect_sting", new() { Lean = 0.2f });
        V("insect_charge", new() { Lean = 1.0f }); V("construct_slam", new() { Raise = 0.45f, Lean = 0.15f });
        V("construct_sweep", new() { Raise = 0.10f, Lean = 0.10f }); V("construct_smash", new() { Raise = 0.55f, Lean = 0.20f, Gap = 0.15f });
        V("undead_swipe", new() { Raise = 0.15f, Lean = 0.15f }); V("undead_grab", new() { Raise = 0.10f, Lean = 0.25f, Gap = 0.35f });
        V("undead_rend", new() { Raise = 0.20f, Lean = 0.20f, Gap = 0.45f }); V("elemental_pulse", new());
        V("elemental_blast", new() { Raise = 0.10f }); V("elemental_eruption", new() { Lift = 0.10f });
        V("aberration_lash", new() { Lean = 0.1f }); V("aberration_warp_strike", new() { Lift = 0.08f });
        V("aberration_devour", new() { Lean = 0.6f, JawOpenDeg = 30 }); V("dragon_bite", new() { Lean = 0.5f, JawOpenDeg = 40 });
        V("dragon_breath", new() { Lean = 0.1f, JawOpenDeg = 30 }); V("dragon_tail_sweep", new());
        V("humanoid_swing", new() { Raise = 0.20f }); V("humanoid_thrust", new() { Lean = 0.40f });
        V("humanoid_overhead", new() { Raise = 0.60f, Lean = 0.15f, Gap = 0.12f });

        c.Shading.Ledger = new LedgerParams { Telegraph = 0.35f, Status = 0.25f, Corpse = 0.70f, RecoveryDesat = 0.30f };
        c.Shading.TelegraphLean = new Color(1.0f, 0.38f, 0.30f);
        c.Shading.CorpseGrey = new Color(0.30f, 0.30f, 0.30f);
        c.Shading.TierGlow = [0.0f, 0.15f, 0.35f, 0.60f];

        // 2.7 defaultStrike, from each category's primary verb.
        void Cat(string id, StrikeStyle st, params BodySocket[] prefs)
            => c.Categories[id] = new CategoryDef { DefaultStrike = new StrikeDefault { Prefs = prefs, Style = st } };
        Cat("beast", StrikeStyle.Aim, BodySocket.Maw);
        Cat("ooze", StrikeStyle.Bulge, BodySocket.Base);
        Cat("insect", StrikeStyle.Aim, BodySocket.Maw);
        Cat("construct", StrikeStyle.Aim, BodySocket.HandR, BodySocket.Core);
        Cat("undead", StrikeStyle.Aim, BodySocket.HandR, BodySocket.Maw);
        Cat("elemental", StrikeStyle.Brace, BodySocket.Core);
        Cat("aberration", StrikeStyle.WhipOver, BodySocket.Tail, BodySocket.HandR, BodySocket.Maw);
        Cat("dragon", StrikeStyle.Aim, BodySocket.Maw);
        Cat("humanoid", StrikeStyle.Aim, BodySocket.HandR, BodySocket.Maw);
        return c;
    }

    // =========================================================================================================
    // In-memory bodies: the leg geometry of wolf_grey, golem_stone and beetle_brown, typed in (plan units)
    // =========================================================================================================

    private static Vector3 P(float x, float y, float z = 0f) => new(x, y, z);

    private static BoneDef Bone(string id, BoneRole role, string? parent, int pj, Vector3[] ctrl, int[] joints, Vector3? foot = null)
        => new(id, role, parent, pj, ctrl, joints, FrameMode.Sagittal, new Vector3(1, 0, 0), foot, null, null);

    private static IEnumerable<BoneDef> Both(BoneDef right) => [right, BodyRules.Mirror(right)];

    private sealed record Body(BodyRecipe Recipe, BodyRestGeometry Rest);

    private static BodyRecipe Recipe(string id, string plan, string category, float unit, float vs, IEnumerable<BoneDef> bones,
                                     SocketBinding[] sockets, GaitSpec gait, IdleVerb idle, DeathVerb death)
        => new()
        {
            EnemyId = id, Plan = plan, Category = category, Unit = unit, VisualSize = vs, HurtboxRadius = MathF.Max(0.4f, 0.4f * vs),
            Tier = 1, Bones = bones.ToArray(), Sockets = sockets, Gait = gait, Idle = idle, Death = death,
        };

    private static Dictionary<string, float> Ph(params (string, float)[] kv) => kv.ToDictionary(p => p.Item1, p => p.Item2, StringComparer.Ordinal);

    /// <summary>A hand-built rest geometry (tiles): a box of MASS, the non-tail part of it, and support samples on
    /// every joint - its pivot plus four offsets riding it at weight 1 - which is what the death ground clamp poses.</summary>
    private static BodyRestGeometry Rest(BodyRecipe r, Vector3 massMin, Vector3 massMax, Vector3 ntMin, Vector3 ntMax, float apexY)
    {
        var u = r.Unit;
        var order = BodyRules.JointOrder(r);
        var pivots = new Dictionary<string, Vector3>(StringComparer.Ordinal) { ["root"] = Vector3.Zero };
        foreach (var b in r.Bones) foreach (var j in b.Joints) pivots[BodyRules.JointId(b.Id, j)] = b.Ctrl[j] * u;
        var support = new List<SupportSample>();
        for (var i = 1; i < order.Count; i++)
        {
            var p = pivots[order[i]];
            foreach (var o in new[] { P(0.06f, -0.06f, 0.06f), P(-0.06f, -0.06f, -0.06f), P(0.06f, 0.06f, -0.06f), P(-0.06f, 0.06f, 0.06f) })
                support.Add(new SupportSample(p + o * u, i, 0, 0, 0, 1f, 0f, 0f, 0f));
        }
        foreach (var b in r.Bones)
            if (b.Foot is { } f)
                support.Add(new SupportSample(f * u, order.ToList().IndexOf(BodyRules.JointId(b.Id, b.Joints[^1])), 0, 0, 0, 1f, 0f, 0f, 0f));
        return new BodyRestGeometry(apexY * u, new Aabb(massMin * u, (massMax - massMin) * u), new Aabb(massMin * u, (massMax - massMin) * u),
                                    new Aabb(ntMin * u, (ntMax - ntMin) * u), support.ToArray(), 0.3f);
    }

    private static Body Wolf(float vs = 1.0f, IdleVerb idle = IdleVerb.Breathe, DeathVerb death = DeathVerb.ToppleSide)
    {
        var unit = 0.70f * vs;
        var bones = new List<BoneDef>
        {
            Bone("spine", BoneRole.Spine, null, 0, [P(-0.34f, 0.78f), P(-0.16f, 0.775f), P(0.04f, 0.765f), P(0.20f, 0.77f), P(0.32f, 0.80f)], [1, 3]),
            Bone("neck", BoneRole.Neck, "spine", 3, [P(0.22f, 0.86f), P(0.36f, 0.99f), P(0.46f, 1.11f)], [0, 1]),
            Bone("head", BoneRole.Head, "neck", 1, [P(0.48f, 1.14f), P(0.93f, 1.08f)], [0]),
            Bone("jaw", BoneRole.Jaw, "head", 0, [P(0.64f, 1.10f), P(0.90f, 1.05f)], [0]),
            Bone("tail", BoneRole.Tail, "spine", 1, [P(-0.42f, 0.86f), P(-0.60f, 0.78f), P(-0.72f, 0.58f), P(-0.79f, 0.40f), P(-0.88f, 0.30f)], [0, 1, 2, 3]),
        };
        bones.AddRange(Both(Bone("legF.R", BoneRole.LegFore, "spine", 3,
            [P(0.22f, 0.72f, 0.125f), P(0.25f, 0.47f, 0.135f), P(0.24f, 0.24f, 0.14f), P(0.26f, 0.09f, 0.14f)], [0, 1, 2], P(0.30f, 0f, 0.14f))));
        bones.AddRange(Both(Bone("legH.R", BoneRole.LegHind, "spine", 1,
            [P(-0.24f, 0.74f, 0.12f), P(-0.12f, 0.50f, 0.135f), P(-0.27f, 0.27f, 0.14f), P(-0.235f, 0.09f, 0.14f)], [0, 1, 2], P(-0.20f, 0f, 0.14f))));
        var gait = new GaitSpec(GaitKind.Quad, 0.55f, 0.65f, 0.08f, 0.85f, 0.50f,
            Ph(("legH.L", 0.00f), ("legF.L", 0.25f), ("legH.R", 0.50f), ("legF.R", 0.75f)),
            Ph(("legF.L", 0.00f), ("legH.R", 0.00f), ("legF.R", 0.50f), ("legH.L", 0.50f)));
        SocketBinding[] sockets =
        [
            new(BodySocket.Maw, "head.0", P(0.93f, 1.07f)), new(BodySocket.LimbF, "legF.R.2", P(0.30f, 0f, 0.14f)),
            new(BodySocket.LimbR, "legH.R.2", P(-0.20f, 0f, 0.14f)), new(BodySocket.Tail, "tail.3", P(-0.88f, 0.30f)),
            new(BodySocket.Core, "spine.3", P(0.12f, 0.76f)), new(BodySocket.Base, "root", P(0, 0)),
        ];
        var r = Recipe("wolf_grey", "quadruped", "beast", unit, vs, bones, sockets, gait, idle, death);
        return new Body(r, Rest(r, P(-0.95f, 0f, -0.3f), P(1.0f, 1.4f, 0.3f), P(-0.55f, 0.55f, -0.25f), P(1.0f, 1.4f, 0.25f), 1.64f));
    }

    private static Body Golem(float vs = 1.0f, IdleVerb idle = IdleVerb.CorePulse, DeathVerb death = DeathVerb.Crumble)
    {
        var unit = 0.85f * vs;
        var bones = new List<BoneDef> { Bone("spine", BoneRole.Spine, null, 0, [P(0, 0.40f), P(0, 0.52f), P(0, 0.68f)], [0, 1]) };
        bones.AddRange(Both(Bone("arm.R", BoneRole.Arm, "spine", 1,
            [P(0, 0.80f, 0.31f), P(0.012f, 0.66f, 0.355f), P(0.03f, 0.54f, 0.375f), P(0.085f, 0.315f, 0.392f), P(0.10f, 0.265f, 0.40f)], [0, 2, 3])));
        bones.AddRange(Both(Bone("leg.R", BoneRole.Leg, "spine", 0,
            [P(0, 0.40f, 0.10f), P(0.02f, 0.26f, 0.145f), P(0, 0.10f, 0.165f), P(0.10f, 0.035f, 0.17f)], [0, 1, 2], P(0.035f, 0f, 0.17f))));
        var gait = new GaitSpec(GaitKind.Biped, 0.30f, 0.65f, 0.05f, 0f, 0f, Ph(("leg.L", 0f), ("leg.R", 0.5f)), Ph());
        SocketBinding[] sockets =
        [
            new(BodySocket.HandR, "arm.R.3", P(0.10f, 0.265f, 0.40f)), new(BodySocket.HandL, "arm.L.3", P(0.10f, 0.265f, -0.40f)),
            new(BodySocket.Maw, "spine.1", P(0.26f, 0.655f)), new(BodySocket.Core, "spine.1", P(0.12f, 0.66f)),
            new(BodySocket.LimbR, "leg.R.2", P(0.035f, 0f, 0.17f)), new(BodySocket.Base, "root", P(0, 0)),
        ];
        var r = Recipe("golem_stone", "biped", "construct", unit, vs, bones, sockets, gait, idle, death);
        return new Body(r, Rest(r, P(-0.3f, 0f, -0.5f), P(0.3f, 1.1f, 0.5f), P(-0.3f, 0f, -0.5f), P(0.3f, 1.1f, 0.5f), 1.07f));
    }

    private static Body Beetle(float vs = 1.0f, IdleVerb idle = IdleVerb.Twitch, DeathVerb death = DeathVerb.Curl)
    {
        var unit = 0.75f * vs;
        var bones = new List<BoneDef>
        {
            Bone("spine", BoneRole.Spine, null, 0, [P(-0.30f, 0.62f), P(0.05f, 0.64f), P(0.30f, 0.66f)], [0, 1]),
            Bone("head", BoneRole.Head, "spine", 1, [P(0.36f, 0.62f), P(0.58f, 0.60f)], [0]),
        };
        bones.AddRange(Both(Bone("antenna.R", BoneRole.Antenna, "head", 0, [P(0.46f, 0.72f, 0.05f), P(0.50f, 0.92f, 0.08f), P(0.53f, 1.14f, 0.15f), P(0.50f, 1.34f, 0.22f)], [0, 1])));
        bones.AddRange(Both(Bone("legF.R", BoneRole.LegFore, "spine", 1, [P(0.20f, 0.52f, 0.18f), P(0.34f, 0.42f, 0.50f), P(0.45f, 0.20f, 0.62f), P(0.50f, 0.02f, 0.66f)], [0, 1, 2], P(0.50f, 0, 0.66f))));
        bones.AddRange(Both(Bone("legM.R", BoneRole.LegMid, "spine", 1, [P(0, 0.50f, 0.20f), P(0.02f, 0.42f, 0.54f), P(0.04f, 0.20f, 0.68f), P(0.06f, 0.02f, 0.72f)], [0, 1, 2], P(0.06f, 0, 0.72f))));
        bones.AddRange(Both(Bone("legH.R", BoneRole.LegHind, "spine", 0, [P(-0.20f, 0.50f, 0.18f), P(-0.35f, 0.42f, 0.52f), P(-0.49f, 0.20f, 0.62f), P(-0.55f, 0.02f, 0.66f)], [0, 1, 2], P(-0.55f, 0, 0.66f))));
        var gait = new GaitSpec(GaitKind.Multipod6, 0.40f, 0.55f, 0.12f, 0f, 0f,
            Ph(("legF.R", 0f), ("legM.L", 0f), ("legH.R", 0f), ("legF.L", 0.5f), ("legM.R", 0.5f), ("legH.L", 0.5f)), Ph());
        SocketBinding[] sockets =
        [
            new(BodySocket.Maw, "head.0", P(0.58f, 0.60f)), new(BodySocket.LimbF, "legF.R.2", P(0.50f, 0f, 0.66f)),
            new(BodySocket.LimbR, "legH.R.2", P(-0.55f, 0f, 0.66f)), new(BodySocket.Core, "spine.1", P(0.05f, 0.66f)),
            new(BodySocket.Base, "root", P(0, 0)),
        ];
        var r = Recipe("beetle_brown", "multipod6", "insect", unit, vs, bones, sockets, gait, idle, death);
        return new Body(r, Rest(r, P(-0.5f, 0.3f, -0.4f), P(0.6f, 1.0f, 0.4f), P(-0.5f, 0.3f, -0.4f), P(0.6f, 1.0f, 0.4f), 1.34f));
    }

    private static Body Serpent()
    {
        var bones = new List<BoneDef>
        {
            Bone("body", BoneRole.Spine, null, 0, [P(0, 0.08f), P(0.14f, 0.09f, 0.04f), P(0.26f, 0.12f)], [0, 1]),
            Bone("tail", BoneRole.Tail, "body", 0, [P(0, 0.08f), P(-0.14f, 0.07f, -0.05f), P(-0.28f, 0.06f, 0.03f), P(-0.42f, 0.05f, -0.02f), P(-0.54f, 0.05f)], [0, 1, 2, 3]),
            Bone("head", BoneRole.Head, "body", 1, [P(0.26f, 0.12f), P(0.40f, 0.14f)], [0]),
            Bone("jaw", BoneRole.Jaw, "head", 0, [P(0.30f, 0.11f), P(0.40f, 0.11f)], [0]),
        };
        SocketBinding[] sockets =
        [
            new(BodySocket.Maw, "head.0", P(0.42f, 0.11f)), new(BodySocket.Tail, "tail.3", P(-0.54f, 0.05f)),
            new(BodySocket.Core, "body.0", P(0.05f, 0.09f)), new(BodySocket.Base, "root", P(0, 0)),
        ];
        var r = Recipe("serpent_probe", "serpent", "beast", 1.0f, 1.0f, bones, sockets,
                       new GaitSpec(GaitKind.Slither, 0f, 0f, 0f, 0f, 0f, Ph(), Ph()), IdleVerb.Breathe, DeathVerb.Curl);
        return new Body(r, Rest(r, P(-0.6f, 0f, -0.1f), P(0.45f, 0.2f, 0.1f), P(-0.05f, 0f, -0.1f), P(0.45f, 0.2f, 0.1f), 0.2f));
    }

    private static Body Blob()
    {
        var bones = new List<BoneDef> { Bone("core", BoneRole.Core, null, 0, [P(0, 0.2f), P(0, 0.8f)], [0]) };
        SocketBinding[] sockets =
        [
            new(BodySocket.Maw, "core.0", P(0.35f, 0.45f)), new(BodySocket.Core, "core.0", P(0, 0.45f)), new(BodySocket.Base, "root", P(0, 0)),
        ];
        var r = Recipe("blob_probe", "blob", "ooze", 0.85f, 1.0f, bones, sockets,
                       new GaitSpec(GaitKind.Hop, 0f, 0f, 0f, 0f, 0f, Ph(), Ph()), IdleVerb.Pulse, DeathVerb.Melt);
        return new Body(r, Rest(r, P(-0.5f, 0f, -0.5f), P(0.5f, 0.95f, 0.5f), P(-0.5f, 0f, -0.5f), P(0.5f, 0.95f, 0.5f), 0.95f));
    }

    private static Body Floater(IdleVerb idle = IdleVerb.HoverBob)
    {
        var bones = new List<BoneDef>
        {
            Bone("spine", BoneRole.Spine, null, 0, [P(0, 0.40f), P(0, 0.58f), P(0.01f, 0.76f), P(0.02f, 0.88f)], [0, 1, 2]),
            Bone("neck", BoneRole.Neck, "spine", 2, [P(0.02f, 0.90f), P(0.03f, 0.98f)], [0]),
            Bone("head", BoneRole.Head, "neck", 0, [P(0.03f, 0.98f), P(0.06f, 1.20f)], [0]),
        };
        bones.AddRange(Both(Bone("arm.R", BoneRole.Arm, "spine", 2, [P(0, 0.84f, 0.20f), P(0.02f, 0.66f, 0.26f), P(0.06f, 0.52f, 0.28f), P(0.08f, 0.46f, 0.28f)], [0, 1, 2])));
        bones.Add(Bone("wisp", BoneRole.Tail, "spine", 0, [P(0, 0.40f), P(-0.04f, 0.26f), P(-0.10f, 0.14f), P(-0.18f, 0.08f)], [0, 1, 2]));
        SocketBinding[] sockets =
        [
            new(BodySocket.Maw, "head.0", P(0.097f, 1.148f)), new(BodySocket.HandR, "arm.R.2", P(0.08f, 0.46f, 0.28f)),
            new(BodySocket.HandL, "arm.L.2", P(0.08f, 0.46f, -0.28f)), new(BodySocket.Core, "spine.2", P(0.08f, 0.72f)),
            new(BodySocket.Tail, "wisp.2", P(-0.18f, 0.08f)), new(BodySocket.Base, "root", P(0, 0)),
        ];
        var r = Recipe("floater_probe", "floater", "elemental", 0.85f, 1.0f, bones, sockets,
                       new GaitSpec(GaitKind.Hover, 0f, 0f, 0f, 0f, 0f, Ph(), Ph()), idle, DeathVerb.Disperse);
        return new Body(r, Rest(r, P(-0.2f, 0.1f, -0.3f), P(0.2f, 1.2f, 0.3f), P(-0.2f, 0.3f, -0.3f), P(0.2f, 1.2f, 0.3f), 1.2f));
    }

    /// <summary>A legless body with every chain the idle verbs address: spine, tail, head, an antenna, a tendril.</summary>
    private static Body Idler(IdleVerb idle, GaitKind gait = GaitKind.None)
    {
        var bones = new List<BoneDef>
        {
            Bone("spine", BoneRole.Spine, null, 0, [P(-0.3f, 0.6f), P(0f, 0.62f), P(0.3f, 0.64f)], [0, 1]),
            Bone("tail", BoneRole.Tail, "spine", 0, [P(-0.35f, 0.6f), P(-0.5f, 0.55f), P(-0.65f, 0.5f), P(-0.8f, 0.45f)], [0, 1, 2]),
            Bone("head", BoneRole.Head, "spine", 1, [P(0.35f, 0.66f), P(0.6f, 0.66f)], [0]),
            Bone("antenna.R", BoneRole.Antenna, "head", 0, [P(0.5f, 0.7f, 0.05f), P(0.55f, 0.9f, 0.1f), P(0.6f, 1.1f, 0.15f)], [0, 1]),
            Bone("tendril.R", BoneRole.Tendril, "spine", 1, [P(0.1f, 0.7f, 0.1f), P(0.1f, 0.9f, 0.2f), P(0.1f, 1.1f, 0.3f), P(0.1f, 1.3f, 0.4f)], [0, 1, 2]),
        };
        SocketBinding[] sockets = [new(BodySocket.Maw, "head.0", P(0.6f, 0.66f)), new(BodySocket.Core, "spine.1", P(0, 0.62f)), new(BodySocket.Base, "root", P(0, 0))];
        var r = Recipe("idler_" + idle, "biped", "aberration", 0.8f, 1.0f, bones, sockets,
                       new GaitSpec(gait, 0f, 0f, 0f, 0f, 0f, Ph(), Ph()), idle, DeathVerb.ToppleBack);
        return new Body(r, Rest(r, P(-0.9f, 0f, -0.3f), P(0.7f, 1.4f, 0.3f), P(-0.4f, 0f, -0.3f), P(0.7f, 1.4f, 0.3f), 1.4f));
    }

    /// <summary>A box torso (the analytic MASS field of WhipClearsTheTorso) with a 5-joint TAIL rising from its back.</summary>
    private static Body Whipper()
    {
        var bones = new List<BoneDef>
        {
            Bone("spine", BoneRole.Spine, null, 0, [P(-0.4f, 0.5f), P(0f, 0.5f), P(0.4f, 0.5f)], [0, 1]),
            Bone("tail", BoneRole.Tail, "spine", 0, [P(-0.45f, 0.6f), P(-0.6f, 0.75f), P(-0.7f, 0.95f), P(-0.72f, 1.15f), P(-0.7f, 1.35f), P(-0.65f, 1.55f)], [0, 1, 2, 3, 4]),
        };
        SocketBinding[] sockets =
        [
            new(BodySocket.Maw, "spine.1", P(0.45f, 0.55f)), new(BodySocket.Tail, "tail.4", P(-0.65f, 1.55f)),
            new(BodySocket.Core, "spine.1", P(0, 0.5f)), new(BodySocket.Base, "root", P(0, 0)),
        ];
        var r = Recipe("whip_probe", "multipod6", "insect", 1.0f, 1.0f, bones, sockets,
                       new GaitSpec(GaitKind.None, 0f, 0f, 0f, 0f, 0f, Ph(), Ph()), IdleVerb.CorePulse, DeathVerb.Curl);
        return new Body(r, Rest(r, P(-0.8f, 0f, -0.3f), P(0.5f, 1.7f, 0.3f), WhipBoxMin, WhipBoxMax, 1.7f));
    }

    private static readonly Vector3 WhipBoxMin = P(-0.45f, 0.25f, -0.3f), WhipBoxMax = P(0.45f, 0.75f, 0.3f);

    private static Body Miss()
    {
        var r = new BodyRecipe
        {
            EnemyId = "miss_probe", IsMiss = true, Category = "critter", Unit = 1f, VisualSize = 1f, Units = "VS",
            Sockets = [new(BodySocket.Maw, "root", P(0, 0.55f)), new(BodySocket.Core, "root", P(0, 0.55f)), new(BodySocket.Base, "root", P(0, 0))],
            Idle = IdleVerb.Wobble, Death = DeathVerb.Shrink,
        };
        return new Body(r, new BodyRestGeometry(0.85f, new Aabb(P(-0.3f, 0, -0.3f), P(0.6f, 0.85f, 0.6f)), new Aabb(P(-0.3f, 0, -0.3f), P(0.6f, 0.85f, 0.6f)),
                                                new Aabb(P(-0.3f, 0, -0.3f), P(0.6f, 0.85f, 0.6f)), [], 0f));
    }

    // =========================================================================================================
    // Attacks: built exactly as AttackRigTests builds them (a shipped probe enemy, BeginEnemySweep's carrier)
    // =========================================================================================================

    private sealed record Atk(string Key, RigPlan Plan, SweepSpec Spec, ForceProfile Force, float WindupMs, float ActiveMs, float RecoveryMs);

    private static EnemyDefinition Probe(string category, string salt) => new()
    {
        EnemyId = salt, Name = "Pose Probe", Tier = 4, Category = category, Behavior = "territorial", Defense = 10, Speed = 1.0,
        Ai = new AiPattern("wander", true, true, 0.0, 0.0, false, new List<string>()),
    };

    private static Atk Attack(string key, string salt = "pose_probe")
    {
        foreach (var category in AttackProfileGenerator.Categories)
            foreach (var a in AttackProfileGenerator.Generate(Probe(category, salt)))
            {
                if (a.AttackId != key) continue;
                var carrier = SweepCompiler.FromFootprint(a.Shape, a.Range + 0.6, a.Arc, 1.0, 0.5, a.Range + 0.6, 0.0, 0.0, a.Active,
                    ownerId: "pose_probe", attackerX: 0.0, attackerY: 0.0, attackerZ: 0.0, facingDeg: 0.0);
                var id = new StrikeIdentity(Key: a.AttackId, Family: category, IdentitySalt: salt, BodyRadius: 0.4, VisualSize: 1.0,
                    Tier: 4, Weight: a.Weight, DamageMult: a.DamageMultiplier, ShippedWindupMs: a.Windup, ActiveMs: a.Active,
                    RecoveryMs: a.Recovery, Claimed: true);
                var force = ForceProfile.From(id, carrier, AttackRig.Tuning);
                var row = Env.Rows.Resolve(a.Tags);
                var plan = AttackRig.For(id, carrier, force, row, Env.Rows.ShapeFor(row.Shape));
                return new Atk(key, plan, carrier, force, (float)a.Windup, (float)a.Active, (float)a.Recovery);
            }
        throw new InvalidOperationException($"no shipped attack '{key}'");
    }

    /// <summary>The ten player rows and the 27 enemy rows, each on the carrier its source compiles. A player row's
    /// carrier and identity numbers are its class's own attack, resolved through PlayerStrikes from the one
    /// WeaponProfiles row the game swings (WEAPON_INTEGRATION_SPEC section 4.9); they used to be the unarmed attack at a
    /// hand-kept reach for every class, which was a second copy of the reach. The bow's row rides its release stub,
    /// the only carrier its gesture is measured on (the arrow draws no rig, D6).</summary>
    private static IEnumerable<RigPlan> AllRows()
    {
        foreach (var key in AttackRig.GestureKeys.OrderBy(k => k, StringComparer.Ordinal))
        {
            if (!key.StartsWith("weapon:", StringComparison.Ordinal)) { yield return Attack(key).Plan; continue; }
            var atk = PlayerStrikes.ForClass(key["weapon:".Length..], new CombatDataLoader()).Attack;
            var carrier = SweepCompiler.FromAttack(atk, "player", 0.0, 0.0, 0.0, 0.0);
            var id = new StrikeIdentity(Key: key, Family: "player", IdentitySalt: "pose_item", BodyRadius: 0.35, VisualSize: 1.0, Tier: 1,
                Weight: 2, DamageMult: atk.DamageMultiplier, ShippedWindupMs: atk.WindupMs, ActiveMs: atk.ActiveMs,
                RecoveryMs: atk.RecoveryMs, Claimed: true);
            var row = Env.Rows.Resolve(new[] { "physical" });
            yield return AttackRig.For(id, carrier, ForceProfile.From(id, carrier, AttackRig.Tuning), row, Env.Rows.ShapeFor(row.Shape));
        }
    }

    private static SweepSpec Facing(SweepSpec s, float deg) { var c = s.Clone(); c.FacingDeg = deg; return c; }

    // =========================================================================================================
    // The driver: one solver, one mutable PoseInput, one tick at a time
    // =========================================================================================================

    private sealed class Driver
    {
        public readonly BodyRecipe R;
        public readonly BodyRig Rig;
        public readonly BodyConfig Cfg;
        public readonly BodyPoseSolver S;
        public PoseInput In;
        public int Tick;
        public Func<double, double, float>? Ground = (_, _) => 0f;

        public Driver(Body b, BodyConfig? cfg = null, float phase = 0f, SpawnReason reason = SpawnReason.Streamed, float camera = 5f)
        {
            R = b.Recipe;
            Cfg = cfg ?? Config();
            Rig = BodyRig.Build(b.Recipe, b.Rest, Cfg);
            S = new BodyPoseSolver(Rig, b.Recipe, Cfg, phase, reason);
            In = new PoseInput
            {
                Dt = Dt, Alive = true, Ai = BodyAiState.Idle, Phase = BodyAttackPhase.Idle, CameraDistance = camera,
                SpeedNominal = 2f, StrikeU = float.NaN, HpFrac = 1f,
            };
        }

        public void Step(int n = 1)
        {
            for (var i = 0; i < n; i++)
            {
                Tick++;
                In.Tick = Tick;
                S.Solve(In, Ground);
            }
        }

        /// <summary>Walk: move the root along <paramref name="deg"/> (sim degrees) at <paramref name="speed"/> tiles/s.</summary>
        public void Walk(float deg, float speed, int n, Action? each = null)
        {
            var r = Mathf.DegToRad(deg);
            for (var i = 0; i < n; i++)
            {
                In.RootWorld += new Vector3(MathF.Cos(r), 0f, MathF.Sin(r)) * speed * Dt;
                Step();
                each?.Invoke();
            }
        }

        public Vector3 World(int joint, Vector3 restPoint)
            => In.RootWorld + S.BodyLocal * (S.JointGlobals[joint] * (restPoint - Rig.Pivots[joint]));

        public Vector3 JointWorld(int joint) => In.RootWorld + S.BodyLocal * S.JointGlobals[joint].Origin;

        /// <summary>Run one attack: windup w 0 → 1, active u 0 → 1 (StrikeU eased by the spec, fact 20), recovery r 0 → 1,
        /// then one idle tick. <paramref name="each"/> sees every tick with its phase and parameter.</summary>
        public void Run(Atk a, float angle, Action<BodyAttackPhase, float>? each = null, SweepSpec? spec = null, float? windupMs = null,
                        bool withPlan = true, int? activeTicks = null)
        {
            var sp = spec ?? Facing(a.Spec, angle);
            var wms = windupMs ?? a.WindupMs;
            In.Plan = withPlan ? a.Plan : null; In.Spec = withPlan ? sp : null; In.Force = a.Force;
            In.AttackAngleDeg = angle; In.WindupMs = wms; In.ActiveMs = a.ActiveMs; In.RecoveryMs = a.RecoveryMs;
            In.Ai = BodyAiState.Attack;
            var nw = Math.Max(1, (int)MathF.Ceiling(wms / 1000f / Dt));
            for (var i = 1; i <= nw; i++)
            {
                In.Phase = BodyAttackPhase.Windup; In.Windup01 = (float)i / nw; In.StrikeU = float.NaN; In.PhaseTimerMs = wms * (1f - (float)i / nw);
                Step(); each?.Invoke(BodyAttackPhase.Windup, In.Windup01);
            }
            var na = activeTicks ?? Math.Max(2, (int)MathF.Ceiling(a.ActiveMs / 1000f / Dt));
            for (var i = 0; i <= na; i++)
            {
                var lin = (float)i / na;
                In.Phase = BodyAttackPhase.Active; In.Windup01 = 1f;
                In.StrikeU = withPlan ? (float)SweepTiming.Shape(lin, sp.Ease) : float.NaN;
                In.PhaseTimerMs = a.ActiveMs * (1f - lin);
                Step(); each?.Invoke(BodyAttackPhase.Active, withPlan ? In.StrikeU : lin);
            }
            var nr = Math.Max(2, (int)MathF.Ceiling(a.RecoveryMs / 1000f / Dt));
            for (var i = 1; i <= nr; i++)
            {
                In.Phase = BodyAttackPhase.Recovery; In.StrikeU = float.NaN; In.PhaseTimerMs = a.RecoveryMs * (1f - (float)i / nr);
                Step(); each?.Invoke(BodyAttackPhase.Recovery, (float)i / nr);
            }
            In.Phase = BodyAttackPhase.Idle; In.Windup01 = 0f; In.Plan = null; In.Spec = null; In.Force = null; In.Ai = BodyAiState.Idle;
            Step(); each?.Invoke(BodyAttackPhase.Idle, 0f);
        }
    }

    /// <summary>The rotation angle between two unit quaternions, 2·atan2(|v|, |w|) of a⁻¹·b: exact near zero, where
    /// 2·acos(|a·b|) reads 0.04° between two identical quaternions (the dot rounds to 1 − 6e-8).</summary>
    private static float AngleBetween(Quaternion a, Quaternion b)
    {
        // a⁻¹·b, written out (conjugate of a times b).
        float x = a.W * b.X - a.X * b.W - a.Y * b.Z + a.Z * b.Y;
        float y = a.W * b.Y + a.X * b.Z - a.Y * b.W - a.Z * b.X;
        float z = a.W * b.Z - a.X * b.Y + a.Y * b.X - a.Z * b.W;
        float w = a.W * b.W + a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        return 2f * MathF.Atan2(MathF.Sqrt(x * x + y * y + z * z), MathF.Abs(w));
    }

    private static float Bearing(Vector3 v) => Mathf.RadToDeg(MathF.Atan2(v.Z, v.X));

    private static float DeltaDeg(float a, float b)
    {
        var d = (a - b) % 360f;
        if (d > 180f) d -= 360f;
        if (d < -180f) d += 360f;
        return MathF.Abs(d);
    }

    // =========================================================================================================
    // 5.7: the attack layer
    // =========================================================================================================

    /// <summary>[SYN] CoilIsMonotonic: through the windup the effector only closes on its cocked target.</summary>
    [Fact]
    public void CoilIsMonotonic()
    {
        foreach (var (body, key, joint) in new[] { (Golem(), "construct_sweep", "arm.R.3"), (Wolf(idle: IdleVerb.CorePulse), "beast_bite", "head.0") })
        {
            var d = new Driver(body);
            d.Step(2);
            var a = Attack(key);
            var j = d.Rig.IndexOf(joint);
            var track = new List<Vector3>();
            d.Run(a, 0f, (ph, _) => { if (ph == BodyAttackPhase.Windup) track.Add(d.S.JointGlobals[j].Origin); }, windupMs: 600f);
            var cocked = track[^1];
            Assert.True((track[0] - cocked).Length() > 1e-3f, $"{key}: the windup moved the effector {(track[0] - cocked).Length()} - nothing to test");
            for (var i = 1; i < track.Count; i++)
                Assert.True((track[i] - cocked).Length() <= (track[i - 1] - cocked).Length() + 1e-5f,
                    $"{key}: the effector moved away from its cocked target at windup tick {i}");
        }
    }

    /// <summary>[SYN] WindupEndEqualsStrikeStart within 1e-5 per joint.</summary>
    [Fact]
    public void WindupEndEqualsStrikeStart()
    {
        foreach (var (body, key) in new[] { (Golem(), "construct_slam"), (Golem(), "construct_smash"), (Wolf(idle: IdleVerb.CorePulse), "beast_bite"),
                                            (Wolf(idle: IdleVerb.CorePulse), "insect_sting"), (Beetle(idle: IdleVerb.CorePulse), "insect_mandible") })
        {
            var d = new Driver(body);
            d.Step(3);
            Quaternion[]? windEnd = null, strikeStart = null;
            var a = Attack(key);
            // Attack angle = the standing facing: a turn would walk the feet (fact 10), and a catch-up step is
            // legitimately mid-flight across the boundary; the claim is about the attack pose.
            d.Run(a, 0f, (ph, p) =>
            {
                if (ph == BodyAttackPhase.Windup && p >= 1f) windEnd = d.S.LocalRotations.ToArray();
                if (ph == BodyAttackPhase.Active && strikeStart is null) strikeStart = d.S.LocalRotations.ToArray();
            });
            Assert.NotNull(windEnd); Assert.NotNull(strikeStart);
            for (var j = 0; j < windEnd!.Length; j++)
                Assert.True(AngleBetween(windEnd[j], strikeStart![j]) < 1e-5f,
                    $"{key}: joint {d.Rig.JointIds[j]} jumps {Mathf.RadToDeg(AngleBetween(windEnd[j], strikeStart[j]))} deg at the windup/active boundary");
        }
    }

    /// <summary>[SYN] YawLockedFromPointSix (±0.01°) through recovery, for every style but Spin.</summary>
    [Fact]
    public void YawLockedFromPointSix()
    {
        var cases = new (Body Body, string Key, StrikeStyle Style)[]
        {
            (Wolf(), "beast_bite", StrikeStyle.Aim), (Golem(), "construct_smash", StrikeStyle.AimBoth), (Wolf(), "insect_sting", StrikeStyle.WhipOver),
            (Wolf(), "elemental_eruption", StrikeStyle.Stomp), (Golem(), "elemental_pulse", StrikeStyle.Brace), (Blob(), "ooze_engulf", StrikeStyle.Bulge),
            (Floater(), "elemental_eruption", StrikeStyle.Surge),
        };
        foreach (var (body, key, style) in cases)
        {
            var d = new Driver(body);
            d.Step(2);
            var a = Attack(key);
            const float angle = 170f;
            var checkedTicks = 0; var moved = false;
            d.Run(a, angle, (ph, p) =>
            {
                if (ph == BodyAttackPhase.Idle) return;
                if (ph == BodyAttackPhase.Windup && p < 0.6f) return;
                var want = d.In.AttackAngleDeg;
                Assert.True(DeltaDeg(d.S.Psi, want) <= 0.01f, $"{key} ({style}): yaw {d.S.Psi} is not locked on {want} at {ph} {p}");
                checkedTicks++;
                // Locked means ψ = ψ* exactly with no rate limit (5.5): a target that moves 60° in one tick is met
                // that tick, which no rate-limited turn (ω·Dt = 9° at VS 1) could do.
                if (ph == BodyAttackPhase.Active && p >= 0.5f && !moved) { d.In.AttackAngleDeg = angle + 60f; moved = true; }
            }, windupMs: 60f);
            Assert.True(moved);
            Assert.Equal(style, d.S.Attack?.Style ?? style);
            Assert.True(checkedTicks > 10, $"{key}: only {checkedTicks} locked ticks checked");
        }
    }

    /// <summary>[SYN] SpinYawIsContinuousAcrossPhases: every per-tick |Δψ| ≤ max(ω·Dt, |Δψ*|) across the Windup→Active and
    /// Active→Recovery boundaries of a 180° dragon_tail_sweep. ψ* is computed here from the kernel's BladeAngle (5.5).</summary>
    [Fact]
    public void SpinYawIsContinuousAcrossPhases()
    {
        var d = new Driver(Wolf());
        d.Step(2);
        var a = Attack("dragon_tail_sweep");
        var spec = a.Spec.Clone();
        spec.ArcDegrees = 180.0;
        var primary = a.Plan.Strokes.First(s => s.Primary);
        var omega = MathF.Max(180f, 540f / MathF.Sqrt(1f));
        var prevPsi = d.S.Psi;
        float? prevTarget = null;
        var prevPhase = BodyAttackPhase.Idle;
        var boundaryChecks = 0;
        d.Run(a, 0f, (ph, p) =>
        {
            float target = ph switch
            {
                BodyAttackPhase.Windup => (float)SweepSystem.BladeAngle(spec, 0.0) + 180f,
                BodyAttackPhase.Active => (float)SweepSystem.BladeAngle(spec, a.Plan.MountParam(primary, p, 0f)) + 180f,
                BodyAttackPhase.Recovery => Blend((float)SweepSystem.BladeAngle(spec, 1.0) + 180f, 0f, p * p * (3f - 2f * p)),
                _ => float.NaN,
            };
            if (ph == BodyAttackPhase.Idle) return;
            Assert.Equal(StrikeStyle.Spin, d.S.Attack!.Value.Style);
            var dpsi = MathF.Abs(d.S.Psi - prevPsi);
            var dstar = prevTarget is { } pt ? DeltaDeg(target, pt) : 0f;
            Assert.True(dpsi <= MathF.Max(omega * Dt, dstar) + 1e-3f,
                    $"{ph} {p}: |dpsi| {dpsi} exceeds max(omega dt {omega * Dt}, |dpsi*| {dstar})");
            if (ph != prevPhase && prevPhase != BodyAttackPhase.Idle) boundaryChecks++;
            prevPsi = d.S.Psi; prevTarget = target; prevPhase = ph;
        }, spec: spec);
        Assert.Equal(2, boundaryChecks);

        static float Blend(float from, float to, float s)
        {
            var diff = (to - from) % 360f;
            if (diff > 180f) diff -= 360f;
            if (diff <= -180f) diff += 360f;
            return from + diff * s;
        }
    }

    /// <summary>[SYN] MawAlongFacingAtFourCardinals: at the arc midpoint (δ = 0) the MAW's bearing from the root is
    /// AttackAngleDeg within 1°, at 0, 90, 180 and 270. This is the check that catches a yaw sign flip.</summary>
    [Fact]
    public void MawAlongFacingAtFourCardinals()
    {
        var a = Attack("beast_bite");
        var primary = a.Plan.Strokes.First(s => s.Primary);
        foreach (var angle in new[] { 0f, 90f, 180f, 270f })
        {
            var d = new Driver(Wolf());
            d.In.FacingDeg = angle;
            d.Step(2);
            var maw = d.Rig.IndexOf("head.0");
            var seen = false;
            d.Run(a, angle, (ph, u) =>
            {
                if (ph != BodyAttackPhase.Active || seen) return;
                if (a.Plan.MountParam(primary, u, 0f) < 0.5) return;
                seen = true;
                var w = d.World(maw, P(0.93f, 1.07f) * d.R.Unit) - d.In.RootWorld;
                Assert.True(DeltaDeg(Bearing(w), angle) <= 1f, $"MAW bearing {Bearing(w)} at attack angle {angle}");
            }, activeTicks: 200);
            Assert.True(seen);
        }
    }

    /// <summary>[SYN] FrontMatchesTheRenderer: F(u) is the front of the frame the renderer maps the primary with, for Arc,
    /// Line, Point and Disc, at 50 values of u, within 1e-6. The expectation is spec 5.7.2's table, written out.</summary>
    [Fact]
    public void FrontMatchesTheRenderer()
    {
        var plan = Attack("construct_sweep").Plan;          // a Wake primary with lag: p(u) ≠ u
        var primary = plan.Strokes.First(s => s.Primary);
        var specs = new List<SweepSpec>();
        foreach (var (kind, dir) in new[] { (SweepKind.Arc, 1), (SweepKind.Arc, -1), (SweepKind.Line, 1), (SweepKind.Point, 1), (SweepKind.Disc, 1) })
            specs.Add(new SweepSpec { Kind = kind, SweepDir = dir, FacingDeg = 33.0, Radius = 1.7, ArcDegrees = 120.0 });
        foreach (var spec in specs)
            for (var i = 0; i < 50; i++)
            {
                var u = i / 49f;
                var got = BodyPoseSolver.FrontBody(spec, plan, u);
                var p = plan.MountParam(primary, u, 0f);
                Vector3 want;
                if (spec.Kind == SweepKind.Arc)
                {
                    var delta = (SweepSystem.BladeAngle(spec, p) - spec.FacingDeg) * Math.PI / 180.0;
                    want = new Vector3((float)(spec.Radius * Math.Cos(delta)), 0f, (float)(spec.Radius * Math.Sin(delta)));
                }
                else want = new Vector3((float)(spec.Radius * p), 0f, 0f);
                Assert.True((got - want).Length() <= 1e-6f, $"{spec.Kind} dir {spec.SweepDir} u {u}: {got} vs {want}");
            }
        Assert.Equal(new Vector3(1f, 0f, 0f), BodyPoseSolver.FrontBody(null, null, 0.5f));
    }

    private static IEnumerable<(Func<Body> Make, string Key)> AimRows()
    {
        // Every row whose style is Aim, on a body that publishes its preferred socket (MAW rows on a quadruped,
        // HAND and LIMB rows where they resolve).
        foreach (var key in new[] { "beast_bite", "beast_lunge", "insect_mandible", "insect_charge", "aberration_devour", "dragon_bite", "dragon_breath" })
            yield return (() => Wolf(idle: IdleVerb.CorePulse), key);
        yield return (() => Wolf(idle: IdleVerb.CorePulse), "beast_claw");
        foreach (var key in new[] { "construct_slam", "construct_sweep", "undead_swipe", "elemental_blast", "humanoid_swing", "humanoid_thrust" })
            yield return (() => Golem(), key);
    }

    /// <summary>[SYN] EffectorAimsAtTheFront: for every Aim row the bearing of effector − joint0 equals the bearing of
    /// F(u) − joint0 within 2° at u ∈ {.25, .5, .75} whenever no limit clamps; clamped cases are listed.</summary>
    [Fact]
    public void EffectorAimsAtTheFront()
    {
        var checkedN = 0; var clampedN = 0;
        foreach (var (make, key) in AimRows())
        {
            var body = make();
            var d = new Driver(body);
            d.Step(2);
            var a = Attack(key);
            const float angle = 25f;
            var spec = Facing(a.Spec, angle);
            var chain0 = -1; var eff = (Joint: -1, Point: Vector3.Zero);
            var targets = new[] { 0.25f, 0.5f, 0.75f };
            var ti = 0;
            d.Run(a, angle, (ph, u) =>
            {
                if (ph != BodyAttackPhase.Active || ti >= targets.Length || u < targets[ti]) return;
                ti++;
                var (sock, style) = d.S.Attack!.Value;
                Assert.Equal(StrikeStyle.Aim, style);
                if (sock == BodySocket.Maw)
                {
                    chain0 = d.S.MawChain[0];
                    var b = body.Recipe.Sockets.First(s => s.Socket == BodySocket.Maw);
                    eff = (d.Rig.IndexOf(b.Joint), b.RestPoint * d.R.Unit);
                }
                else
                {
                    var b = body.Recipe.Sockets.First(s => s.Socket == sock);
                    var chain = d.Rig.Chains[d.Rig.Chains.ToList().FindIndex(c => c.Joints.Contains(d.Rig.IndexOf(b.Joint)))];
                    chain0 = chain.Joints[0];
                    eff = (chain.Joints[Math.Min(2, chain.Joints.Length - 1)], d.Rig.Pivots[chain.Joints[Math.Min(2, chain.Joints.Length - 1)]]);
                }
                // Both bearings in the carrier's frame (+X along the spec's facing): the body is locked on it.
                var yaw = Mathf.DegToRad(angle);
                Vector3 ToBody(Vector3 w) => new(w.X * MathF.Cos(yaw) + w.Z * MathF.Sin(yaw), w.Y, -w.X * MathF.Sin(yaw) + w.Z * MathF.Cos(yaw));
                var j0 = ToBody(d.JointWorld(chain0) - d.In.RootWorld);
                var e = ToBody(d.World(eff.Joint, eff.Point) - d.In.RootWorld);
                var f = BodyPoseSolver.FrontBody(spec, a.Plan, u);
                var err = DeltaDeg(Bearing(e - j0), Bearing(f - j0));
                if (d.S.AimClamped || d.S.LimitHit)
                {
                    clampedN++;
                    _out.WriteLine($"clamped: {key} at u {u:0.00} ({(d.S.AimClamped ? "front at the root" : "joint limit")}), bearing error {err:0.0} deg");
                    return;
                }
                checkedN++;
                Assert.True(err <= 2f, $"{key} at u {u}: effector bearing is {err} deg off the front");
            });
        }
        _out.WriteLine($"checked {checkedN}, clamped {clampedN}");
        Assert.True(checkedN >= 20, $"only {checkedN} unclamped aim cases were checked");
    }

    /// <summary>[SYN] MawAimChainIsDefinedOnEveryPlan: the chain 5.7.3 names on a quadruped, a multipod6, a serpent and a
    /// body whose MAW rides a spine joint; MAW Aim runs finite and within limits on each.</summary>
    [Fact]
    public void MawAimChainIsDefinedOnEveryPlan()
    {
        var cases = new (Body Body, string[] Chain)[]
        {
            (Wolf(), ["neck.0", "neck.1", "head.0"]), (Beetle(), ["head.0"]), (Serpent(), ["head.0"]), (Golem(), ["spine.1"]),
        };
        var cfg = Config();
        foreach (var (body, chain) in cases)
        {
            var d = new Driver(body, cfg);
            Assert.Equal(chain, d.S.MawChain.Select(j => d.Rig.JointIds[j]).ToArray());
            d.Step(2);
            var a = Attack("beast_bite");
            d.Run(a, 40f, (ph, _) =>
            {
                if (ph == BodyAttackPhase.Idle) return;
                foreach (var j in d.S.MawChain)
                {
                    var q = d.S.LocalRotations[j];
                    Assert.True(float.IsFinite(q.X) && float.IsFinite(q.W), $"{body.Recipe.EnemyId} {d.Rig.JointIds[j]} not finite");
                    var lim = d.Rig.Limits[j]!;
                    Assert.True(SwingDeg(q, d.Rig, j) <= lim.Cone + 0.01f, $"{body.Recipe.EnemyId} {d.Rig.JointIds[j]} swing {SwingDeg(q, d.Rig, j)} over cone {lim.Cone}");
                }
            });
        }
    }

    /// <summary>The swing angle of a local rotation away from its segment's rest direction, measured independently of
    /// the solver's clamp: the angle between the rest direction and its image.</summary>
    private static float SwingDeg(Quaternion q, BodyRig rig, int j)
    {
        var chain = rig.Chains.First(c => c.Joints.Contains(j));
        var k = Array.IndexOf(chain.Joints, j);
        var to = k + 1 < chain.Joints.Length ? rig.Pivots[chain.Joints[k + 1]] : chain.Tip;
        var dir = (to - rig.Pivots[j]).Normalized();
        var img = new Basis(q) * dir;
        return Mathf.RadToDeg(MathF.Acos(Math.Clamp(dir.Dot(img), -1f, 1f)));
    }

    /// <summary>[SYN] VerbParametersMergeKeyByKey (5.7.1).</summary>
    [Fact]
    public void VerbParametersMergeKeyByKey()
    {
        // elemental_pulse (an empty entry) braces with the Brace defaults.
        var d = new Driver(Golem());
        d.Step();
        var pulse = Attack("elemental_pulse");
        d.In.Plan = pulse.Plan; d.In.Spec = pulse.Spec; d.In.Force = pulse.Force; d.In.Phase = BodyAttackPhase.Windup; d.In.Windup01 = 0.1f; d.In.WindupMs = 300;
        d.Step();
        Assert.Equal((BodySocket.Core, StrikeStyle.Brace), d.S.Attack!.Value);
        Assert.Equal(8f, d.S.StrikeParams.LeanBackDeg);
        Assert.Equal(35f, d.S.StrikeParams.ArmSpreadDeg);
        Assert.Empty(d.S.IgnoredVerbKeys);

        // elemental_eruption on a hovering body substitutes Stomp -> Surge, keeping its lift 0.10 and Surge's drop 0.3.
        var f = new Driver(Floater());
        f.Step();
        var erupt = Attack("elemental_eruption");
        f.In.Plan = erupt.Plan; f.In.Spec = erupt.Spec; f.In.Force = erupt.Force; f.In.Phase = BodyAttackPhase.Windup; f.In.Windup01 = 0.1f; f.In.WindupMs = 300;
        f.Step();
        Assert.Equal((BodySocket.Base, StrikeStyle.Surge), f.S.Attack!.Value);
        Assert.Equal(0.10f, f.S.StrikeParams.Lift);
        Assert.Equal(0.3f, f.S.StrikeParams.Drop);

        // An ooze verb substituted to Brace ignores its xz and y and counts them.
        var g = new Driver(Golem());
        g.Step();
        var splash = Attack("ooze_splash");
        g.In.Plan = splash.Plan; g.In.Spec = splash.Spec; g.In.Force = splash.Force; g.In.Phase = BodyAttackPhase.Windup; g.In.Windup01 = 0.1f; g.In.WindupMs = 300;
        g.Step();
        Assert.Equal(StrikeStyle.Brace, g.S.Attack!.Value.Style);
        Assert.Equal(new[] { "xz", "y" }, g.S.IgnoredVerbKeys.OrderBy(k => k, StringComparer.Ordinal).ToArray());
        Assert.Equal(8f, g.S.StrikeParams.LeanBackDeg);

        // The MISS body braces from CORE whatever the rig asked for, and says so as a substitution (5.7.1).
        var m = new Driver(Miss());
        m.Step();
        var bite = Attack("beast_bite");
        m.In.Plan = bite.Plan; m.In.Spec = bite.Spec; m.In.Force = bite.Force; m.In.Phase = BodyAttackPhase.Windup; m.In.Windup01 = 0.1f; m.In.WindupMs = 300;
        m.Step();
        Assert.Equal((BodySocket.Core, StrikeStyle.Brace), m.S.Attack!.Value);
        Assert.Contains(m.S.Substitutions, l => l.Contains("[MAW] Aim -> [CORE] Brace", StringComparison.Ordinal));
        Assert.Empty(m.S.IgnoredVerbKeys);   // no plan parameters reach a MISS body: the Brace defaults alone
    }

    /// <summary>[SYN] SpikeKFollowsTheSting: insect_sting's Spike (tPeak 0.30): k(0) = 0, k(0.30) = 1, k(1) = 0, and the
    /// whip tip's forward extent rises and falls with the drive.</summary>
    [Fact]
    public void SpikeKFollowsTheSting()
    {
        var a = Attack("insect_sting");
        var primary = a.Plan.Strokes.First(s => s.Primary);
        Assert.Equal(RigUFunc.Spike, primary.Drive.Func);
        Assert.InRange(BodyPoseSolver.KOf(a.Plan, primary, 0f), -0.02f, 0.02f);
        Assert.InRange(BodyPoseSolver.KOf(a.Plan, primary, 0.30f), 0.98f, 1.02f);
        Assert.InRange(BodyPoseSolver.KOf(a.Plan, primary, 1f), -0.02f, 0.02f);

        var d = new Driver(Wolf(idle: IdleVerb.CorePulse));
        d.Step(2);
        var tip = d.Rig.IndexOf("tail.3");
        var ext = new List<(float U, float X)>();
        d.Run(a, 0f, (ph, u) =>
        {
            if (ph != BodyAttackPhase.Active) return;
            Assert.Equal(StrikeStyle.WhipOver, d.S.Attack!.Value.Style);
            ext.Add((u, (d.World(tip, P(-0.88f, 0.30f) * d.R.Unit) - d.In.RootWorld).X));
        }, activeTicks: 60);
        var start = ext[0].X; var end = ext[^1].X;
        var peak = ext.OrderByDescending(e => e.X).First();
        Assert.True(peak.X > start + 0.05f && peak.X > end + 0.05f, $"tip forward extent does not rise and fall: start {start} peak {peak.X} at u {peak.U} end {end}");
        Assert.InRange(peak.U, 0.2f, 0.6f);
    }

    /// <summary>[SYN] FrozenStillStrikes: the idle clock holds, and the strike pose at u = .5 is not the rest pose.</summary>
    [Fact]
    public void FrozenStillStrikes()
    {
        var d = new Driver(Golem());
        d.Step(2);
        d.In.Frozen = true;
        var clock = d.S.BodyClock;
        var a = Attack("construct_sweep");
        var arm = d.Rig.IndexOf("arm.R.0");
        var moved = 0f;
        d.Run(a, 0f, (ph, u) =>
        {
            Assert.Equal(clock, d.S.BodyClock);
            if (ph == BodyAttackPhase.Active && u >= 0.5f && moved == 0f) moved = AngleBetween(d.S.LocalRotations[arm], d.S.RestPose[arm]);
        });
        Assert.True(moved > Mathf.DegToRad(5f), $"a frozen construct's shoulder moved only {Mathf.RadToDeg(moved)} deg at u .5");
    }

    /// <summary>[SYN] SlowAndHasteChangeNoJoint: a status that only tints (slow, haste) changes no joint and no transform.</summary>
    [Fact]
    public void SlowAndHasteChangeNoJoint()
    {
        var plain = new Driver(Wolf());
        var slowed = new Driver(Wolf());
        slowed.In.StatusHue = new Color(0.2f, 0.4f, 1f); slowed.In.StatusStrength = 0.8f;
        for (var i = 0; i < 90; i++)
        {
            plain.In.RootWorld += new Vector3(2f * Dt, 0, 0); slowed.In.RootWorld += new Vector3(2f * Dt, 0, 0);
            plain.Step(); slowed.Step();
            Assert.True(plain.S.LocalRotations.SequenceEqual(slowed.S.LocalRotations), $"tick {i}: a slow changed a joint");
            Assert.Equal(plain.S.BodyLocal, slowed.S.BodyLocal);
        }
        Assert.NotEqual(plain.S.Tint.Lean, slowed.S.Tint.Lean);
    }

    /// <summary>[SYN] FleeFacesVelocity: a fleeing body faces where it runs, not the stale FacingAngle.</summary>
    [Fact]
    public void FleeFacesVelocity()
    {
        var d = new Driver(Wolf());
        d.In.FacingDeg = 0f;
        d.Step();
        d.In.Ai = BodyAiState.Flee;
        d.Walk(200f, 2.5f, 120);
        Assert.True(DeltaDeg(d.S.Psi, 200f) <= 2f, $"fleeing body faces {d.S.Psi}, not its motion 200");
    }

    /// <summary>[SYN] StaleFacingIgnoredWhileWandering: FacingAngle is stale outside Chase/Attack (fact 10).</summary>
    [Fact]
    public void StaleFacingIgnoredWhileWandering()
    {
        var d = new Driver(Wolf());
        d.In.FacingDeg = 0f;
        d.Step();
        d.In.Ai = BodyAiState.Wander;
        d.In.FacingDeg = 120f;
        d.Step(60);
        Assert.True(DeltaDeg(d.S.Psi, 0f) <= 1e-3f, $"a standing wanderer turned to its stale facing: {d.S.Psi}");
        d.Walk(45f, 2f, 120);
        Assert.True(DeltaDeg(d.S.Psi, 45f) <= 2f, $"a walking wanderer faces {d.S.Psi}, not its motion 45");
        d.In.Ai = BodyAiState.Chase;
        d.Step(120);
        Assert.True(DeltaDeg(d.S.Psi, 120f) <= 1e-2f, $"a standing chaser faces {d.S.Psi}, not FacingDeg 120");
    }

    // =========================================================================================================
    // 5.4a: idle verbs
    // =========================================================================================================

    /// <summary>[SYN] IdleVerbsAreDriven: each verb moves the joints or the channel 5.4a names and nothing else; Twitch
    /// is identical over two runs; a Hover body with HoverBob bobs exactly once, with amplitude amp·Unit.</summary>
    [Fact]
    public void IdleVerbsAreDriven()
    {
        foreach (var verb in Enum.GetValues<IdleVerb>())
        {
            var body = Idler(verb);
            var d = new Driver(body);
            var joints = new HashSet<string>();
            var channels = new HashSet<string>();
            var rest = d.S.RestPose.ToArray();
            for (var i = 0; i < 60 * 12; i++)
            {
                d.Step();
                for (var j = 1; j < d.Rig.JointCount; j++)
                    if (AngleBetween(d.S.LocalRotations[j], rest[j]) > 1e-4f) joints.Add(d.Rig.JointIds[j]);
                var c = d.S.Channels;
                if (MathF.Abs(c.Bob) > 1e-6f) channels.Add("bob");
                if (MathF.Abs(c.Shift) > 1e-6f) channels.Add("shift");
                if (MathF.Abs(c.Wobble) > 1e-6f) channels.Add("wobble");
                if (MathF.Abs(c.Roll) > 1e-6f) channels.Add("roll");
                if (MathF.Abs(c.BreathY - 1f) > 1e-6f) channels.Add("breath");
                if (MathF.Abs(c.PulseY - 1f) > 1e-6f || MathF.Abs(c.PulseXZ - 1f) > 1e-6f) channels.Add("pulse");
                if (MathF.Abs(c.IdleEmit) > 1e-6f) channels.Add("emit");
            }
            var (wantJ, wantC) = verb switch
            {
                IdleVerb.Breathe => (new[] { "spine.0", "spine.1", "tail.0", "tail.1", "tail.2" }, new[] { "breath" }),
                IdleVerb.Pulse => (Array.Empty<string>(), new[] { "pulse" }),
                IdleVerb.Twitch => (new[] { "antenna.R.0" }, Array.Empty<string>()),
                IdleVerb.CorePulse => (Array.Empty<string>(), new[] { "emit" }),
                IdleVerb.Sway => (Array.Empty<string>(), new[] { "roll" }),
                IdleVerb.HoverBob => (Array.Empty<string>(), new[] { "bob" }),
                IdleVerb.Writhe => (new[] { "tendril.R.0", "tendril.R.1", "tendril.R.2" }, Array.Empty<string>()),
                IdleVerb.WeightShift => (Array.Empty<string>(), new[] { "shift" }),
                IdleVerb.Wobble => (Array.Empty<string>(), new[] { "wobble" }),
                _ => throw new InvalidOperationException(),
            };
            Assert.True(wantJ.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(joints.OrderBy(x => x, StringComparer.Ordinal)),
                $"{verb} moved [{string.Join(", ", joints.OrderBy(x => x, StringComparer.Ordinal))}], wants [{string.Join(", ", wantJ)}]");
            Assert.True(wantC.OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(channels.OrderBy(x => x, StringComparer.Ordinal)),
                $"{verb} drove channels [{string.Join(", ", channels)}], wants [{string.Join(", ", wantC)}]");
        }

        // Twitch is seeded: two runs are identical.
        var t1 = new Driver(Idler(IdleVerb.Twitch)); var t2 = new Driver(Idler(IdleVerb.Twitch));
        for (var i = 0; i < 600; i++)
        {
            t1.Step(); t2.Step();
            Assert.True(t1.S.LocalRotations.SequenceEqual(t2.S.LocalRotations), $"Twitch differs between two runs at tick {i}");
        }

        // A Hover body with HoverBob bobs exactly once: its body y ranges ±amp·Unit around the rest height.
        var h = new Driver(Idler(IdleVerb.HoverBob, GaitKind.Hover));
        float lo = float.MaxValue, hi = float.MinValue;
        for (var i = 0; i < 60 * 5; i++)
        {
            h.Step();
            lo = MathF.Min(lo, h.S.BodyLocal.Origin.Y); hi = MathF.Max(hi, h.S.BodyLocal.Origin.Y);
        }
        var amp = 0.03f * h.R.Unit;
        Assert.InRange((hi - lo) * 0.5f, amp * 0.99f, amp * 1.001f);
    }

    // =========================================================================================================
    // 5.4 integrators and 5.6 locomotion
    // =========================================================================================================

    /// <summary>[SYN] IntegratorsUseElapsedTime: an A1 body posed every second tick reports the same v_s as A0 within 1%.</summary>
    [Fact]
    public void IntegratorsUseElapsedTime()
    {
        var a0 = new Driver(Wolf(), camera: 5f);
        var a1 = new Driver(Wolf(), camera: 30f);
        a0.Step(); a1.Step();
        Assert.Equal(BodyLod.A1, a1.S.Lod);
        var posed = a1.S.PosedTicks;
        for (var i = 0; i < 40; i++)
        {
            foreach (var d in new[] { a0, a1 }) { d.In.RootWorld += new Vector3(1.6f * Dt, 0, 0); d.Step(); }
        }
        Assert.InRange(a1.S.PosedTicks - posed, 19, 21);
        // Compare on a tick where A1 was posed: step both until it is.
        var before = a1.S.PosedTicks;
        do
        {
            before = a1.S.PosedTicks;
            foreach (var d in new[] { a0, a1 }) { d.In.RootWorld += new Vector3(1.6f * Dt, 0, 0); d.Step(); }
        } while (a1.S.PosedTicks == before);
        Assert.True(MathF.Abs(a1.S.SpeedSmoothed - a0.S.SpeedSmoothed) <= 0.01f * a0.S.SpeedSmoothed,
            $"A1 v_s {a1.S.SpeedSmoothed} vs A0 {a0.S.SpeedSmoothed}");
        Assert.True(a0.S.SpeedSmoothed > 1.0f);
    }

    /// <summary>[SYN] GaitAdvancesByFootTravelNotTime: walking, and turning in place (fact 10).</summary>
    [Fact]
    public void GaitAdvancesByFootTravelNotTime()
    {
        var d = new Driver(Wolf());
        d.In.SpeedNominal = 10f;                 // keeps v_s/SpeedNominal under walkBelow: the walk table stays latched
        d.Step();
        var phi0 = d.S.GaitPhase;
        d.Step(120);
        Assert.Equal(phi0, d.S.GaitPhase);       // time alone does not move the gait

        const float dist = 0.15f;
        d.Walk(0f, 1.2f, (int)(dist / (1.2f * Dt)));
        var travelled = (int)(dist / (1.2f * Dt)) * 1.2f * Dt;
        var stride = 0.55f * d.R.Unit;
        Assert.True(Math.Abs(d.S.GaitPhase - phi0 - travelled / stride) < 1e-3, $"walk: dphi {d.S.GaitPhase - phi0} vs travel/stride {travelled / stride}");

        // Turning in place: dphi = |dpsi|·r_turn / (stride·Unit), r_turn the largest horizontal |footRest| (wolf: legF.R).
        var t = new Driver(Wolf());
        t.In.SpeedNominal = 10f;
        t.In.Ai = BodyAiState.Chase;
        t.Step();
        var p0 = t.S.GaitPhase; var psi0 = t.S.Psi;
        t.In.FacingDeg = 40f;
        t.Step(30);
        var rTurn = MathF.Sqrt(0.30f * 0.30f + 0.14f * 0.14f) * t.R.Unit;
        var turned = Mathf.DegToRad(MathF.Abs(t.S.Psi - psi0));
        Assert.True(turned > 0.5f);
        Assert.True(Math.Abs(t.S.GaitPhase - p0 - turned * rTurn / (0.55f * t.R.Unit)) < 1e-3,
            $"turn: dphi {t.S.GaitPhase - p0} vs {turned * rTurn / (0.55f * t.R.Unit)}");
    }

    /// <summary>[SYN] (5.4, reviewer addition) ResetJumpResetsTheGait: a displacement over feet.resetJump resets "the
    /// gait state and plants", not the plants alone - φ back to 0, the walk table latched again, every foot planted
    /// at its new home - and the jump is neither travel nor a foot slide.</summary>
    [Fact]
    public void ResetJumpResetsTheGait()
    {
        var d = new Driver(Wolf());
        d.In.SpeedNominal = 2f;
        d.Step();
        d.Walk(0f, 2f, 50);                      // at SpeedNominal: the trot table is latched by now
        Assert.True(d.S.LatchedTrot, "the walk never latched trot; the reset would have nothing to undo");
        Assert.True(d.S.GaitPhase > 1.0, $"phi {d.S.GaitPhase}: nothing to reset");
        d.In.RootWorld += new Vector3(3f, 0f, 2f);   // 3.6 tiles in one tick > resetJump 1.0
        d.Step();
        Assert.Equal(0.0, d.S.GaitPhase);
        Assert.False(d.S.LatchedTrot);
        Assert.Equal(0.55f, d.S.LatchedStride);   // 2.4 quad walk table
        Assert.Equal(0.65f, d.S.LatchedDuty);
        Assert.Equal(0f, d.S.Stats.SlideMax);
        var psi = Mathf.DegToRad(d.S.Psi);
        for (var i = 0; i < d.S.LegCount; i++)
        {
            Assert.Equal("Stance", d.S.LegMode(i));
            var fr = d.Rig.Legs[i].FootRest;
            var home = d.In.RootWorld + new Vector3(fr.X * MathF.Cos(psi) - fr.Z * MathF.Sin(psi), 0f, fr.X * MathF.Sin(psi) + fr.Z * MathF.Cos(psi));
            var plant = d.S.LegPlant(i);
            Assert.True(new Vector2(plant.X - home.X, plant.Z - home.Z).Length() < 1e-4f, $"leg {i} was not re-planted at its new home");
        }
    }

    /// <summary>[SYN] (5.6, reviewer addition) QuadTableSelectionIsContinuous: walk or trot is SELECTED by hysteresis every
    /// tick and LATCHED at the next wrap. v_s crosses trotAbove before φ wraps and falls back between the thresholds;
    /// the wrap must still latch trot ("otherwise keep the current table" is the selection's memory, not the latch's).</summary>
    [Fact]
    public void QuadTableSelectionIsContinuous()
    {
        var d = new Driver(Wolf());
        d.In.SpeedNominal = 2f;
        d.Step();
        var n = 0;
        while (d.S.SpeedSmoothed < 0.75f * 2f && n++ < 200) d.Walk(0f, 2f, 1);
        Assert.True(d.S.GaitPhase < 1.0, $"phi {d.S.GaitPhase} wrapped before v_s crossed trotAbove; the premise failed");
        Assert.False(d.S.LatchedTrot);
        var wrapRatio = float.NaN;
        n = 0;
        while (Math.Floor(d.S.GaitPhase) < 1.0 && n++ < 200)
        {
            d.Walk(0f, 1.2f, 1);                 // v_s decays toward 1.2: ratio 0.6, between walkBelow 0.55 and trotAbove 0.75
            wrapRatio = d.S.SpeedSmoothed / 2f;
        }
        Assert.InRange(wrapRatio, 0.56f, 0.7499f);
        Assert.True(d.S.LatchedTrot, $"the wrap at ratio {wrapRatio} latched walk: the trot selection was forgotten");
        Assert.Equal(0.85f, d.S.LatchedStride);
    }

    /// <summary>[SYN] KnockbackFreezesGait.</summary>
    [Fact]
    public void KnockbackFreezesGait()
    {
        var d = new Driver(Wolf());
        d.Step();
        d.Walk(0f, 2f, 20);
        var phi = d.S.GaitPhase;
        d.In.Knockback = true;
        // Skidding AND turning: the skid zeroes d_loco, and the turn would still walk the feet (fact 10) if the gait
        // clock were not frozen outright (5.4).
        d.In.Ai = BodyAiState.Chase; d.In.FacingDeg = 90f;
        d.In.SpeedNominal = 100f;   // v_s under moveFrac·SpeedNominal: a chaser faces FacingDeg (5.5), so it turns
        d.Walk(180f, 3f, 12);
        Assert.True(DeltaDeg(d.S.Psi, 0f) > 20f, "the body did not turn during the skid; nothing was tested");
        Assert.Equal(phi, d.S.GaitPhase);
    }

    /// <summary>[SYN] KnockbackKeepsFeetUnderBody: strain ≤ strainMax through a skid, and every foot re-planted after it.</summary>
    [Fact]
    public void KnockbackKeepsFeetUnderBody()
    {
        foreach (var body in new[] { Wolf(), Beetle() })
        {
            var d = new Driver(body);
            d.Step(5);
            d.In.Knockback = true;
            d.Walk(180f, 4f, 10, () =>
            {
                for (var i = 0; i < d.S.LegCount; i++)
                    if (d.S.LegMode(i) == "Stance")
                        Assert.True(d.S.LegStrain(i) <= 0.95f, $"{body.Recipe.EnemyId} leg {i} strain {d.S.LegStrain(i)} in the skid");
            });
            d.In.Knockback = false;
            var steps = 0;
            for (var i = 0; i < 90; i++) { d.Step(); steps += d.S.Stats.CatchUpSteps; }
            Assert.True(steps > 0, $"{body.Recipe.EnemyId}: no catch-up step re-planted the skidded feet");
            // Re-planted: every foot stands at its home RootWorld + R(ψ)·footRest (5.6), written out here.
            var psi = Mathf.DegToRad(d.S.Psi);
            for (var i = 0; i < d.S.LegCount; i++)
            {
                Assert.Equal("Stance", d.S.LegMode(i));
                var fr = d.Rig.Legs[i].FootRest;
                var home = d.In.RootWorld + new Vector3(fr.X * MathF.Cos(psi) - fr.Z * MathF.Sin(psi), 0f, fr.X * MathF.Sin(psi) + fr.Z * MathF.Cos(psi));
                var plant = d.S.LegPlant(i);
                Assert.True(new Vector2(plant.X - home.X, plant.Z - home.Z).Length() < 1e-4f, $"{body.Recipe.EnemyId} leg {i} was not re-planted at home");
            }
        }
    }

    private static IEnumerable<(string Name, Body Body, float CrouchFrac, float? Stance)> LegSets()
    {
        // Spec 5.1 computes the crouch on the shipped rows (wolf_grey 0.105, golem_stone 0.06, beetle_brown 0.13) and
        // spec 8's build line prints golem_stone's "crouch 0.060 stance 0.75".
        yield return ("wolf_grey", Wolf(), 0.105f, null);
        yield return ("golem_stone", Golem(), 0.060f, 0.75f);
        yield return ("beetle_brown", Beetle(), 0.13f, null);
    }

    /// <summary>[SYN] RestStrainIsZero: every leg's strain is 0 within 1e-6 at rest on flat ground, and 600 idle ticks
    /// (with the row's own idle verb) queue no catch-up step.</summary>
    [Fact]
    public void RestStrainIsZero()
    {
        foreach (var (name, _, _, _) in LegSets())
        {
            var still = new Driver(name switch { "wolf_grey" => Wolf(idle: IdleVerb.CorePulse), "golem_stone" => Golem(), _ => Beetle(idle: IdleVerb.CorePulse) });
            still.Step(2);
            for (var i = 0; i < still.S.LegCount; i++)
                Assert.True(still.S.LegStrain(i) <= 1e-6f, $"{name} leg {i} rest strain {still.S.LegStrain(i)}");
            var idle = new Driver(name switch { "wolf_grey" => Wolf(), "golem_stone" => Golem(), _ => Beetle() });
            var steps = 0;
            for (var i = 0; i < 600; i++) { idle.Step(); steps += idle.S.Stats.CatchUpSteps; }
            Assert.Equal(0, steps);
        }
    }

    /// <summary>[LIB] RestStrainIsZero on every shipped legged row and plan default.</summary>
    [Fact(Skip = BodyTestGates.LibrarySkip)]
    public void RestStrainIsZeroOnTheLibrary()
    {
        foreach (var (recipe, rig, cfg) in ShippedLegged())
        {
            // The rest pose is the pose without the idle layer, measured as the SYN twin measures it: with the CorePulse
            // idle, which moves no joint (5.4a). A Breathe, WeightShift or Sway row lifts its hips off the rest distance
            // by design (wolf_grey 0.011, inferno_drake 0.013 at tick 2). The 600 idle ticks then run the row's own idle,
            // which must queue no catch-up step.
            var idle = recipe.Idle;
            recipe.Idle = IdleVerb.CorePulse;
            var still = new Driver(new Body(recipe, rig.Rest), cfg);
            still.Step(2);
            recipe.Idle = idle;
            for (var i = 0; i < still.S.LegCount; i++) Assert.True(still.S.LegStrain(i) <= 1e-6f, $"{recipe.EnemyId} leg {i}");
            var d = new Driver(new Body(recipe, rig.Rest), cfg);
            d.Step(2);
            var steps = 0;
            for (var i = 0; i < 600; i++) { d.Step(); steps += d.S.Stats.CatchUpSteps; }
            Assert.Equal(0, steps);
        }
    }

    /// <summary>[SYN] LegsHaveStanceSlack: the rest crouch is found, no notice, at the spec's computed fraction, and every
    /// stance excursion's strain is within stanceStrain.</summary>
    [Fact]
    public void LegsHaveStanceSlack()
    {
        foreach (var (name, body, frac, stance) in LegSets())
        {
            var rig = BodyRig.Build(body.Recipe, body.Rest, Config());
            Assert.True(rig.CrouchFound, $"{name}: {string.Join("; ", rig.Notices)}");
            Assert.DoesNotContain(rig.Notices, n => n.Contains("NOSLACK", StringComparison.Ordinal));
            Assert.True(MathF.Abs(rig.Crouch / rig.LegLength - frac) < 1e-4f, $"{name}: crouch {rig.Crouch / rig.LegLength} of leg length, spec {frac}");
            Assert.True(rig.StanceStrain <= 0.80f, $"{name}: stance strain {rig.StanceStrain}");
            if (stance is { } s) Assert.True(MathF.Abs(rig.StanceStrain - s) < 0.005f, $"{name}: stance {rig.StanceStrain}, build line {s}");
            // legLen is the mean hip height of the leg chains (5.1), recomputed here from the typed control points.
            var hips = body.Recipe.Bones.Where(b => BodyRules.IsLegRole(b.Role)).Select(b => b.Ctrl[b.Joints[0]].Y * body.Recipe.Unit).Average();
            Assert.True(MathF.Abs(rig.LegLength - hips) < 1e-6f);
        }
    }

    /// <summary>[LIB] LegsHaveStanceSlack on every shipped legged row.</summary>
    [Fact(Skip = BodyTestGates.LibrarySkip)]
    public void LegsHaveStanceSlackOnTheLibrary()
    {
        foreach (var (recipe, rig, _) in ShippedLegged())
        {
            Assert.True(rig.CrouchFound, $"{recipe.EnemyId}: {string.Join("; ", rig.Notices)}");
            Assert.True(rig.StanceStrain <= 0.80f, $"{recipe.EnemyId}: stance {rig.StanceStrain}");
        }
    }

    /// <summary>[SYN] TurnInPlace180KeepsFeetWithinReach: a standing quadruped and hexapod turning 180° at the full turn
    /// rate, at each of eight instance phases, keep every stance foot's strain below 1, slide no posed foot more than
    /// 0.005 tiles, and record no forced slide (9.1 as amended, review flg-turn-strain).</summary>
    [Fact]
    public void TurnInPlace180KeepsFeetWithinReach()
    {
        // The hexapod turns at VS 9, where ω = minDegPerSec: at beetle_brown's own VS 1, ω = 540°/s needs a
        // gait advance of 0.33 per tick against the cap (1 − duty)/swingMinTicks = 0.15, so a full-rate turn
        // cannot keep its feet in reach under the spec's own cap (spec_errata). The quadruped turns at VS 1.
        foreach (var body in new[] { Wolf(), Beetle(vs: 9f) }) TurnInPlace(body, Config());
    }

    /// <summary>The instance phases TurnInPlace runs: eight, the count the airborne and slide tests use (k / 8).</summary>
    private const int TurnPhases = 8;

    /// <summary>
    /// 9.1 as amended by the owner (review flg-turn-strain, 2026-10-01): at EVERY instance phase, stance strain stays
    /// below 1 and no foot is force-slid; the posed-foot slide bound is unchanged. WHY the amendment: the test used
    /// to run instance phase 0 only, where every shipped row stays <= 0.905; across eight phases five rows reach
    /// 0.96-0.997 (golem_crystal, void_archon, void_wraith, wolf_elder, beetle_titan) with no visible slide. 5.6 lets
    /// a foot that waits for an airborne slot strain up to 1 before it steps (the carried bypass, AD-35), so strainMax
    /// (0.95) is the QUEUE threshold, not a ceiling; strain 1 is the bound a stance foot must never reach, because at
    /// 1 its IK can no longer hold the plant. All phases are checked before the verdict, so a failure names each
    /// row and phase it happens at instead of the first one.
    /// </summary>
    private void TurnInPlace(Body body, BodyConfig cfg)
    {
        var bad = new List<string>();
        for (var k = 0; k < TurnPhases; k++)
        {
            var phase = k / (float)TurnPhases;
            var d = new Driver(body, cfg, phase);
            d.In.Ai = BodyAiState.Chase;
            d.Step(10);
            d.In.FacingDeg = 180f;
            var maxSlide = 0f; var forced = 0; var maxStrain = 0f;
            for (var i = 0; i < 120; i++)
            {
                d.Step();
                maxSlide = MathF.Max(maxSlide, d.S.Stats.SlideMax);
                forced += d.S.Stats.ForcedSlides;
                for (var l = 0; l < d.S.LegCount; l++)
                    if (d.S.LegMode(l) == "Stance") maxStrain = MathF.Max(maxStrain, d.S.LegStrain(l));
            }
            var at = $"{body.Recipe.EnemyId} phase {phase:0.000}";
            _out.WriteLine($"{at}: max strain {maxStrain:0.000}, max slide {maxSlide:0.00000}, forced {forced}");
            if (DeltaDeg(d.S.Psi, 180f) >= 0.01f) bad.Add($"{at} did not finish the turn: {d.S.Psi}");
            if (!(maxStrain < 1f)) bad.Add($"{at}: stance strain {maxStrain}");
            if (!(maxSlide <= 0.005f)) bad.Add($"{at}: posed foot slid {maxSlide}");
            if (forced != 0) bad.Add($"{at}: {forced} forced slides");
        }
        Assert.True(bad.Count == 0, string.Join("; ", bad));
    }

    /// <summary>[LIB] TurnInPlace180KeepsFeetWithinReach on every shipped legged row.</summary>
    [Fact(Skip = BodyTestGates.LibrarySkip)]
    public void TurnInPlace180KeepsFeetWithinReachOnTheLibrary()
    {
        foreach (var (recipe, rig, cfg) in ShippedLegged()) TurnInPlace(new Body(recipe, rig.Rest), cfg);
    }

    /// <summary>[SYN] PhaseAdvanceIsCapped: a 180° yaw snap advances φ by at most (1 − duty)/swingMinTicks in one tick, and
    /// no leg skips its swing.</summary>
    [Fact]
    public void PhaseAdvanceIsCapped()
    {
        var d = new Driver(Wolf());
        d.Step(5);
        var a = Attack("beast_bite");
        var cap = (1.0 - 0.65) / 3;
        var prevPhi = d.S.GaitPhase;
        var prevU = Enumerable.Range(0, d.S.LegCount).Select(d.S.LegPhase).ToArray();
        var maxStep = 0.0;
        d.Run(a, 180f, (ph, _) =>
        {
            var step = d.S.GaitPhase - prevPhi;
            maxStep = Math.Max(maxStep, step);
            Assert.True(step <= cap + 1e-6, $"dphi {step} exceeds the cap {cap}");
            for (var l = 0; l < d.S.LegCount; l++)
            {
                var u = d.S.LegPhase(l);
                // A foot whose phase crossed into its swing window this tick is not planted this tick.
                if (Math.Floor(u - 0.65) > Math.Floor(prevU[l] - 0.65))
                    Assert.NotEqual("Stance", d.S.LegMode(l));
                Assert.True(u - prevU[l] < 1.0 - 0.65, $"leg {l} skipped its swing window");
                prevU[l] = u;
            }
            prevPhi = d.S.GaitPhase;
        }, windupMs: 60f);
        Assert.True(maxStep >= cap - 1e-6, $"the snap never hit the cap (max dphi {maxStep}); nothing was tested");
    }

    /// <summary>[SYN] LeanNeverDetachesAFoot: through beast_lunge's full lean at A0, no stance foot's strain exceeds strainMax.</summary>
    [Fact]
    public void LeanNeverDetachesAFoot()
    {
        var d = new Driver(Wolf());
        d.Step(5);
        var a = Attack("beast_lunge");
        var maxLean = 0f; var maxStrain = 0f; var maxWant = 0f;
        d.Run(a, 0f, (ph, _) =>
        {
            maxLean = MathF.Max(maxLean, d.S.Channels.Lean);
            maxWant = MathF.Max(maxWant, d.S.LeanWanted);
            for (var l = 0; l < d.S.LegCount; l++)
                if (d.S.LegMode(l) == "Stance")
                {
                    maxStrain = MathF.Max(maxStrain, d.S.LegStrain(l));
                    Assert.True(d.S.LegStrain(l) <= 0.95f, $"{ph}: stance leg {l} strain {d.S.LegStrain(l)}");
                }
        });
        // The wanted lean is 5.7.3's lean·clamp(lungeVS·VS, lungeTiles): 1.0 × clamp(0.3 × 1, 0.15, 0.55) = 0.3 tiles
        // (Extent drive: k reaches 1). The drawn lean is what the planted feet reach, and must still be a lunge.
        _out.WriteLine($"wanted lean {maxWant}, drawn lean {maxLean}, max stance strain {maxStrain}");
        Assert.True(MathF.Abs(maxWant - 0.3f) < 1e-4f, $"beast_lunge wanted {maxWant} tiles of lean, the formula gives 0.3");
        Assert.True(maxLean > 0.5f * maxWant, $"beast_lunge drew only {maxLean} of its {maxWant}-tile lean");
    }

    /// <summary>[SYN] StingDoesNotSkate: walking through a crit sting, the posed-foot slide stays under 0.005 tiles.</summary>
    [Fact]
    public void StingDoesNotSkate()
    {
        var d = new Driver(Wolf());
        d.In.SpeedNominal = 10f;
        d.Step();
        d.Walk(0f, 1.5f, 40);
        d.S.Hit(new Vector3(1, 0, 0), 0.5f, crit: true, Colors.White);
        var max = 0f;
        d.Walk(0f, 1.5f, 20, () => max = MathF.Max(max, d.S.Stats.SlideMax));
        Assert.True(max < 0.005f, $"posed foot slid {max} through a crit sting");
    }

    /// <summary>[SYN] FootPlantsHoldAtA0: each stance foot's posed position moves under 0.005 tiles while walking flat.</summary>
    [Fact]
    public void FootPlantsHoldAtA0()
    {
        foreach (var body in new[] { Wolf(), Golem(), Beetle() })
        {
            var d = new Driver(body);
            d.In.SpeedNominal = 2f;
            d.Step();
            // Measured from the third gait cycle: a Quad latches walk -> trot at the first wrap after a start, and
            // the latch re-phases every leg at once (spec_errata); the transient is printed, not asserted.
            var max = 0f; var measured = 0; var startup = 0f;
            d.Walk(30f, 2f, 240, () =>
            {
                if (d.S.GaitPhase < 2.0) { startup = MathF.Max(startup, d.S.Stats.SlideMax); return; }
                max = MathF.Max(max, d.S.Stats.SlideMax);
                if (d.S.Stats.SlideMean > 0f) measured++;
            });
            _out.WriteLine($"{body.Recipe.EnemyId}: start-up transient slide {startup}");
            Assert.True(measured > 40, $"{body.Recipe.EnemyId}: slide measured on only {measured} ticks");
            _out.WriteLine($"{body.Recipe.EnemyId}: max posed-foot slide {max}");
            Assert.True(max < 0.005f, $"{body.Recipe.EnemyId}: posed foot slid {max}");
        }
    }

    /// <summary>[SYN] SquareWalkForcesNoSlide (GolemProbe criterion 5; the 5.6 deviation in SolveLegs): a biped with
    /// golem_stone's legs at its VS 2.4 and a quadruped with wolf_grey's walk one lap of a square at A0 from a standing
    /// start, at four instance phases each. The start (feet planted at home, not at the mid-stance prediction) and
    /// every 90° corner (plants predicted for the old heading) strain a stance foot to 1 while another foot is in its
    /// gait swing - the case 5.6's airborne cap, which counts gait swings, turned into forced slides. No tick may drag
    /// a foot off its plant, on either plan and at any phase; the posed-foot slide stays within criterion 5's max.</summary>
    [Fact]
    public void SquareWalkForcesNoSlide()
    {
        // Both plans, so the rule cannot be bought for the biped with a quadruped's feet. Four phases, because the
        // phase decides which foot is mid-swing when the strain peaks; the old rule left most phases dragging.
        var bad = new List<string>();
        foreach (var (make, speed) in new (Func<Body>, float)[] { (() => Golem(2.4f), 1.0f), (() => Wolf(), 2.4f) })
        {
            var n = 0; var slide = 0f; var id = "";
            for (var k = 0; k < 4; k++)
            {
                var b = make(); id = b.Recipe.EnemyId;
                var (f, sl) = SquareWalk(b, speed, StableSeed.Hash01($"square_walk:{k}"));
                n += f; slide = MathF.Max(slide, sl);
            }
            if (n != 0) bad.Add($"{id}: {n} forced slides");
            if (!(slide <= 0.05f)) bad.Add($"{id}: posed foot slid {slide:0.0000} (criterion 5's max is 0.05)");
        }
        // Both plans reported in one verdict, so a failure shows whether the biped, the quadruped or both drag.
        Assert.True(bad.Count == 0, string.Join("; ", bad));
    }

    /// <summary>One lap of a square with 4-tile sides, the heading snapping 90° at each corner as PG_PLANTS' loop
    /// does; returns the forced slides and the largest posed-foot slide, and asserts the corners queued catch-up steps.</summary>
    private (int Forced, float Slide) SquareWalk(Body body, float speed, float phase)
    {
        const float half = 2f, side = 2f * half;
        static (Vector3 P, float H) At(float s)
        {
            var d = s % (4f * side); var leg = Math.Min(3, (int)(d / side)); var f = d - leg * side;
            return leg switch
            {
                0 => (new Vector3(-half + f, 0f, -half), 0f), 1 => (new Vector3(half, 0f, -half + f), 90f),
                2 => (new Vector3(half - f, 0f, half), 180f), _ => (new Vector3(-half, 0f, half - f), 270f),
            };
        }
        var d = new Driver(body, Config(), phase);
        d.In.SpeedNominal = speed; d.In.Ai = BodyAiState.Wander;
        d.In.RootWorld = At(0f).P;
        d.Step();
        int forced = 0, catchUps = 0, noneDown = 0; var slide = 0f; var peak = 0f;
        var ticks = (int)MathF.Ceiling(4f * side / speed / Dt) + 30;   // the start, four corners, and the last corner settling
        for (var i = 1; i <= ticks; i++)
        {
            var (p, h) = At(speed * Dt * i);
            d.In.RootWorld = p; d.In.FacingDeg = h; d.In.AttackAngleDeg = h;
            d.Step();
            forced += d.S.Stats.ForcedSlides; catchUps += d.S.Stats.CatchUpSteps;
            slide = MathF.Max(slide, d.S.Stats.SlideMax);
            var down = 0;
            for (var l = 0; l < d.S.LegCount; l++)
                if (d.S.LegMode(l) == "Stance") { down++; peak = MathF.Max(peak, d.S.LegStrain(l)); }
            if (down == 0) noneDown++;
        }
        // The deviation's cost, for the owner: ticks with no foot on the ground.
        _out.WriteLine($"{body.Recipe.EnemyId} phase {phase:0.000}: forced {forced}, catch-ups {catchUps}, peak stance strain {peak:0.000}, " +
                       $"max slide {slide:0.0000}, ticks with every foot airborne {noneDown}");
        // The walk must have exercised the case: the corners queued catch-up steps. The printed peak is not asserted:
        // a foot that reaches strain 1 steps that tick, and a stepping foot reports no strain, so the peak a stance
        // foot shows is below 1 by construction (between strainMax and 1 it may still wait for a slot, as 5.6 says).
        Assert.True(catchUps > 0, $"{body.Recipe.EnemyId}: no catch-up step; nothing was tested");
        return (forced, slide);
    }

    /// <summary>[SYN] EveryFootUpOnlyAtADisturbance (5.6's airborne cap, the airborne task): the PG_PLANTS scenario - 60 s
    /// round the 8-tile square at SpeedNominal, then 30 s standing in the Attack state turning at the full rate - at A0
    /// on golem_stone's legs (VS 2.4), wolf_grey's and beetle_brown's, at eight instance phases each. 5.6 lets at most
    /// ⌈legs/2⌉ feet be airborne, gait swings included; the one sanctioned exception is a stance foot at strain 1
    /// stepping past the cap (probefix5). A foot strains that far only after a disturbance the gait did not plan for:
    /// the standing start (plants at home, not at the mid-stance prediction), a 90° corner (plants predicted for the old
    /// heading) or the switch to the standing turn. So every foot may be off the ground together only within a second
    /// of one of those, never on a straight or in the steady turn, for at most 30 ticks a run (the exception cost 24 at
    /// the PG seed) and at most 12 ticks in a row: the all-feet-up criterion the owner asked for (review
    /// dec-airborne-bypass), whose bounds and measurements are on <see cref="AllAirTotalMax"/>. The old solver kept both golem feet up in every step at phases 0.75 (859 ticks) and 0.875
    /// (280): a gait swing lifted whatever a catch-up step had left in the air, and the pelvis roll ran on bare φ, a
    /// quarter cycle out of step with the legs, so every plant landed strained and was re-stepped at once.</summary>
    [Fact]
    public void EveryFootUpOnlyAtADisturbance()
    {
        // All three plans in one verdict, so a failure shows which plan and phase leave the ground; the golem is the
        // plan the defect was found on, the quadruped and hexapod hold the same rule with a cap of 2 and 3.
        var bad = new List<string>();
        foreach (var (make, speed) in new (Func<Body>, float)[] { (() => Golem(2.4f), 1.0f), (() => Wolf(), 2.4f), (() => Beetle(), 1.6f) })
            for (var k = 0; k < 8; k++)
            {
                var body = make();
                var (total, steady, firstSteady, longest) = PlantsScenario(body, speed, k / 8f);
                bad.AddRange(AllAirProblems(body.Recipe.EnemyId, k / 8f, total, steady, firstSteady, longest));
            }
        Assert.True(bad.Count == 0, string.Join("; ", bad));
    }

    /// <summary>
    /// The all-feet-up criterion (review dec-airborne-bypass: "consider gating both-feet-up ticks as a new criterion",
    /// the owner's choice; spec 11 criterion 5 gains it, PG_PLANTS gates it with the same numbers). In the PG_PLANTS
    /// scenario a run may have every foot off the ground together for at most <see cref="AllAirTotalMax"/> ticks in
    /// all, for at most <see cref="AllAirRunMax"/> ticks in a row, and never more than a second after a disturbance
    /// (the start, a corner, the switch to the standing turn). WHY these numbers: measured on every shipped legged row
    /// (12) at 16 instance phases each at PG_PLANTS' own speed (definition speed x 2), review 2026-10-01: worst total
    /// 22 (void_archon, phase 0.875), worst stretch 8 ticks (golem_stone and golem_crystal), 0 ticks away from a
    /// disturbance on all 192 runs; the synthetic golem (VS 2.4) peaks at 21 / 8. The bounds keep a third over the
    /// worst total (22 -> 30, which is also the bound the airborne task set from the golem alone) and half over the
    /// worst stretch (8 -> 12 ticks = 0.2 s, the length of a step's own lift at the fastest shipped gait, so a longer
    /// all-feet-up stretch would read as a jump, not a stumble). Each hop costs a step's lift height only (0.02-0.10
    /// tiles, the review picture), which is why the cap exception's hops are allowed at all.
    /// </summary>
    private const int AllAirTotalMax = 30, AllAirRunMax = 12;

    /// <summary>[LIB] EveryFootUpOnlyAtADisturbance on every shipped legged row, at PG_PLANTS' speed for that row
    /// (definition speed x 2) and eight instance phases: total all-feet-up ticks within <see cref="AllAirTotalMax"/>,
    /// the longest stretch within <see cref="AllAirRunMax"/>, none away from a disturbance. One verdict naming every
    /// row and phase that fails.</summary>
    [Fact(Skip = BodyTestGates.LibrarySkip)]
    public void EveryFootUpOnlyAtADisturbanceOnTheLibrary()
    {
        var bad = new List<string>();
        var rows = 0;
        foreach (var (recipe, rig, cfg, speed) in ShippedLeggedAtPlantsSpeed())
        {
            rows++;
            for (var k = 0; k < 8; k++)
            {
                var (total, steady, firstSteady, longest) = PlantsScenario(new Body(recipe, rig.Rest), speed, k / 8f, cfg);
                bad.AddRange(AllAirProblems(recipe.EnemyId, k / 8f, total, steady, firstSteady, longest));
            }
        }
        // Every shipped legged row was measured (the golems, wolves, beetles, the drake and the void trio's legged
        // bodies); a loader change that dropped rows would otherwise pass on an empty loop.
        Assert.True(rows >= 12, $"only {rows} shipped legged rows");
        Assert.True(bad.Count == 0, string.Join("; ", bad));
    }

    /// <summary>The all-feet-up criterion's verdict for one run (see <see cref="AllAirTotalMax"/>).</summary>
    private static IEnumerable<string> AllAirProblems(string id, float phase, int total, int steady, int firstSteady, int longest)
    {
        if (total > AllAirTotalMax) yield return $"{id} phase {phase:0.000}: every foot up for {total} ticks (> {AllAirTotalMax})";
        if (longest > AllAirRunMax) yield return $"{id} phase {phase:0.000}: every foot up for {longest} ticks in a row (> {AllAirRunMax})";
        if (steady > 0) yield return $"{id} phase {phase:0.000}: every foot up for {steady} ticks away from any disturbance (first at tick {firstSteady})";
    }

    /// <summary>PG_PLANTS' scripted scenario (ProvingGround.PlantsTick): the same square, speed, turn rate and clocks,
    /// driven through the solver alone. Returns the ticks with no foot in stance, those more than a second after the
    /// last disturbance (the start, a corner, the switch to the standing turn), and the first of those.</summary>
    private (int Total, int Steady, int FirstSteady, int Longest) PlantsScenario(Body body, float speed, float phase, BodyConfig? config = null)
    {
        const float half = 4f, side = 2f * half, walkSec = 60f, standSec = 30f;
        const int settleTicks = 60;
        static (Vector3 P, float H) At(float s)
        {
            var d = s % (4f * side); var leg = Math.Min(3, (int)(d / side)); var f = d - leg * side;
            return leg switch
            {
                0 => (new Vector3(-half + f, 0f, -half), 0f), 1 => (new Vector3(half, 0f, -half + f), 90f),
                2 => (new Vector3(half - f, 0f, half), 180f), _ => (new Vector3(-half, 0f, half - f), 270f),
            };
        }
        var cfg = config ?? Config();
        var drv = new Driver(body, cfg, phase);
        // 5.5's full turn rate, as PG_PLANTS computes it from the config and the recipe's VS.
        var omega = MathF.Max(cfg.Animation.Turn.MinDegPerSec, cfg.Animation.Turn.DegPerSec / MathF.Sqrt(MathF.Max(body.Recipe.VisualSize, 1e-3f)));
        drv.In.SpeedNominal = speed; drv.In.Ai = BodyAiState.Wander;
        drv.In.RootWorld = At(0f).P;
        // PG_PLANTS' own clocks, float sums included: T and the loop distance accumulate one tick at a time, the walk
        // lasts while T <= 60 s and the run while T < 90 s.
        float t = 0f, s = 0f, standH = 0f;
        int tick = 0, total = 0, steady = 0, firstSteady = -1, lastDisturbance = 0, sideNow = 0, catchUps = 0, run = 0, longest = 0;
        var wasWalking = true;
        while (!(t >= walkSec + standSec))
        {
            t += Dt;
            tick++;
            var walking = t <= walkSec;
            float facing;
            if (walking)
            {
                s += speed * Dt;
                var (p, h) = At(s);
                drv.In.RootWorld = p; facing = h; standH = h;
                var sideOf = (int)(s / side);
                if (sideOf != sideNow) { sideNow = sideOf; lastDisturbance = tick; }   // a 90° corner
            }
            else
            {
                if (wasWalking) lastDisturbance = tick;                                  // the switch to the standing turn
                facing = standH + omega * (t - walkSec);
            }
            wasWalking = walking;
            drv.In.FacingDeg = facing; drv.In.AttackAngleDeg = facing;
            drv.In.Ai = walking ? BodyAiState.Wander : BodyAiState.Attack;
            drv.Step();
            catchUps += drv.S.Stats.CatchUpSteps;
            var down = false;
            for (var l = 0; l < drv.S.LegCount && !down; l++) down = drv.S.LegMode(l) == "Stance";
            if (down) { run = 0; continue; }
            total++;
            longest = Math.Max(longest, ++run);
            if (tick - lastDisturbance > settleTicks) { steady++; if (firstSteady < 0) firstSteady = tick; }
        }
        _out.WriteLine($"{body.Recipe.EnemyId} phase {phase:0.000}: every foot up {total} ticks, longest {longest} ({steady} away from a disturbance), catch-ups {catchUps}");
        return (total, steady, firstSteady, longest);
    }

    /// <summary>[SYN] AirborneCapHoldsWhenTheRatesJump (5.6's airborne cap on every path, the airborne task): the queue
    /// admits a catch-up step only when the gait will not need its slot before the step lands, predicted at this tick's
    /// rates; when the rates jump mid-step the gait's own lift waits for a slot instead (LiftDueSwings). Two scripts make
    /// them jump, on golem_stone's legs (VS 2.4), wolf_grey's and beetle_brown's at eight instance phases: a shove on a
    /// settled body (a crit hit's offset moves every home, so feet step while φ stands still) followed at once by a walk
    /// at SpeedNominal, and a stop-and-go at SpeedNominal (the stopped-dead finish and the settle steps are in the air
    /// when the walk resumes). On every tick the feet in the air, less those flying past the cap on the one sanctioned
    /// exception (a stance foot at strain 1 with no slot), number at most ⌈legs/2⌉: through gait swings, catch-up
    /// steps, the handover between them and the stopped-dead finish. With the gait's lift not waiting, the shove alone
    /// breaks it for all three plans.</summary>
    [Fact]
    public void AirborneCapHoldsWhenTheRatesJump()
    {
        var bad = new List<string>();
        foreach (var (make, speed) in new (Func<Body>, float)[] { (() => Golem(2.4f), 1.0f), (() => Wolf(), 2.4f), (() => Beetle(), 1.6f) })
        {
            int over = 0, runs = 0, pastCap = 0; var id = ""; var first = "";
            for (var k = 0; k < 8; k++)
            {
                // The shove: along and across the walk, the walk starting on the shove's tick or a few ticks into
                // the steps it queued.
                foreach (var deg in new[] { 0f, 90f })
                    foreach (var wait in new[] { 0, 2, 4 })
                    {
                        var d = new Driver(make(), Config(), k / 8f);
                        id = d.R.EnemyId;
                        d.In.SpeedNominal = speed; d.In.Ai = BodyAiState.Wander;
                        d.Step(60);
                        var r = Mathf.DegToRad(deg);
                        d.S.Hit(new Vector3(MathF.Cos(r), 0f, MathF.Sin(r)), 1f, true, Colors.White);
                        for (var i = 0; i < wait + 150; i++)
                        {
                            if (i >= wait) d.In.RootWorld += new Vector3(speed * Dt, 0f, 0f);
                            d.Step();
                            var (n, oc) = OverCapTick(d);
                            if (n > 0 && over++ == 0) first = $"phase {k / 8f:0.000} shove {deg}° wait {wait} tick {d.Tick}: {n} over";
                            pastCap += oc;
                        }
                        runs++;
                    }
                // The stop-and-go: 2 s walking, a stop of 10 to 34 ticks, 2 s walking.
                for (var stop = 10; stop <= 34; stop += 8)
                {
                    var d = new Driver(make(), Config(), k / 8f);
                    d.In.SpeedNominal = speed; d.In.Ai = BodyAiState.Wander;
                    d.Step();
                    for (var i = 0; i < 240 + stop; i++)
                    {
                        if (i < 120 || i >= 120 + stop) d.In.RootWorld += new Vector3(speed * Dt, 0f, 0f);
                        d.Step();
                        var (n, oc) = OverCapTick(d);
                        if (n > 0 && over++ == 0) first = $"phase {k / 8f:0.000} stop {stop} tick {d.Tick}: {n} over";
                        pastCap += oc;
                    }
                    runs++;
                }
            }
            _out.WriteLine($"{id}: {runs} runs, {over} ticks over the cap outside the exception, {pastCap} foot-ticks flown past the cap on it");
            if (over > 0) bad.Add($"{id}: {over} ticks with more than ⌈legs/2⌉ feet airborne outside the strain-1 exception (first: {first})");
        }
        Assert.True(bad.Count == 0, string.Join("; ", bad));
    }

    /// <summary>This tick: how many feet the airborne cap is exceeded by, not counting feet flying past it on the
    /// strain-1 exception, and how many of those there are.</summary>
    private static (int Over, int PastCap) OverCapTick(Driver d)
    {
        int air = 0, pastCap = 0;
        for (var l = 0; l < d.S.LegCount; l++)
        {
            if (d.S.LegMode(l) is not ("Swing" or "CatchUp")) continue;
            if (d.S.LegOverCap(l)) pastCap++; else air++;
        }
        return (Math.Max(0, air - (int)Math.Ceiling(d.S.LegCount / 2.0)), pastCap);
    }

    /// <summary>[SYN] RandomStressHoldsEveryPlant (5.6's plants under 5.6's cap, the hexfix task): the airborne verifier's
    /// randomized stress (AirvStress), kept. golem_stone's legs at VS 2.4 and at VS 1, wolf_grey's and beetle_brown's,
    /// each at 16 instance phases x 3 seeds, 1800 ticks of random segments: a walk, a heading snap, a curving walk, a stop,
    /// a standing turn at the full rate, a crit shove while walking, and a fast knockback skid. The cap work (probefix5,
    /// airborne) must not have bought its airborne count with plants: per body, the ticks whose posed-foot slide exceeds
    /// criterion 5's 0.05 (a) more than a second away from the spawn, a shove and a skid and (b) in standing turns, may be
    /// no more than the pre-airborne solver had on this exact script, and the worst slide outside the skid itself (whose
    /// stance feet ride the body by 5.6's rule) is held to criterion 5's max or the pre-airborne worst, whichever is
    /// larger. The same run holds the cap outside the sanctioned exception on every tick and keeps every-foot-up stretches
    /// short. The pre-airborne solver let the beetle's feet keep their plants by breaking the cap; the airborne one kept a
    /// hexapod foot waiting for a slot while its IK, stopped by its joint limits below strain 1, drew it 0.3 tiles off its
    /// plant (0.2371 in one tick, just after spawn).</summary>
    [Fact]
    public void RandomStressHoldsEveryPlant()
    {
        // The pre-airborne solver's numbers on this script (BodyPose.cs md5 fe1d2040, the verifier's sb_old run,
        // airv/logs/stress3_old.log): ticks > 0.05 away from a disturbance, ticks > 0.05 in a standing turn, and the
        // worst slide over every segment kind but the skid. They are the reference, not a tolerance chosen here.
        var bodies = new (string Name, Func<Body> Make, float Speed, int Calm, int Turn, float Worst)[]
        {
            ("golem VS 2.4", () => Golem(2.4f), 1.0f, 0, 0, 0.0004f),
            ("golem VS 1", () => Golem(1.0f), 1.0f, 0, 0, 0.0003f),
            ("wolf", () => Wolf(), 2.4f, 0, 0, 0.0324f),
            ("beetle", () => Beetle(), 1.6f, 1, 1, 0.0590f),
        };
        const float SlideLimit = 0.05f;   // criterion 5's max posed-foot slide (PG_PLANTS), the line a tick "slides" past
        const int RunLimit = 30;          // EveryFootUpOnlyAtADisturbance's per-run bound, here per stretch
        string[] kinds = ["walk", "snap", "curve", "stop", "stand-turn", "shove", "skid"];
        var bad = new List<string>();
        foreach (var (name, make, speed, calmRef, turnRef, worstRef) in bodies)
        {
            long ticks = 0, allAir = 0, overCap = 0, catchUps = 0;
            int maxRun = 0, calm = 0; var maxRunAt = ""; var calmAt = ""; var firstOver = "";
            var over = new int[7]; var worst = new float[7]; var worstAt = new string[7];
            for (var k = 0; k < 16; k++)
                for (var seed = 0; seed < 3; seed++)
                {
                    // AirvStress's script, draw for draw: the reference numbers above were measured on exactly this.
                    var rng = new Random(1000 * k + seed + 7);
                    var b = make();
                    var cfg = Config();
                    var d = new Driver(b, cfg, k / 16f);
                    var omega = MathF.Max(cfg.Animation.Turn.MinDegPerSec, cfg.Animation.Turn.DegPerSec / MathF.Sqrt(MathF.Max(b.Recipe.VisualSize, 1e-3f)));
                    d.In.SpeedNominal = speed; d.In.Ai = BodyAiState.Wander;
                    d.Step();
                    var n = d.S.LegCount;
                    float heading = 0f; int run = 0, lastRough = -1000, total = 0;
                    while (total < 1800)
                    {
                        var kind = rng.Next(7);
                        var len = 20 + rng.Next(220);
                        var v = speed * (0.3f + 1.2f * (float)rng.NextDouble());
                        var w = omega * (float)(rng.NextDouble() * 2 - 1);
                        if (kind == 1) heading += (rng.Next(2) == 0 ? -1 : 1) * (15f + 165f * (float)rng.NextDouble());
                        if (kind == 5) { var r0 = (float)(rng.NextDouble() * Math.PI * 2); d.S.Hit(new Vector3(MathF.Cos(r0), 0f, MathF.Sin(r0)), 1f, true, Colors.White); len = 5 + rng.Next(40); }
                        if (kind == 6) len = 8 + rng.Next(25);
                        for (var i = 0; i < len && total < 1800; i++, total++)
                        {
                            var moving = kind is 0 or 1 or 2 or 5 or 6;
                            if (kind is 2 or 4) heading += w * Dt;            // a curving walk, a standing turn
                            var r = Mathf.DegToRad(heading);
                            var vv = kind == 6 ? speed * 3f : v;              // the skid: fast, stance feet riding the body
                            if (moving) d.In.RootWorld += new Vector3(MathF.Cos(r), 0f, MathF.Sin(r)) * vv * Dt;
                            d.In.Knockback = kind == 6;
                            d.In.FacingDeg = heading; d.In.AttackAngleDeg = heading;
                            d.In.Ai = kind == 4 ? BodyAiState.Attack : BodyAiState.Wander;
                            d.Step();
                            ticks++;
                            catchUps += d.S.Stats.CatchUpSteps;
                            var slide = d.S.Stats.SlideMax;
                            if (kind is 5 or 6) lastRough = d.Tick;
                            if (slide > SlideLimit) over[kind]++;
                            if (slide > worst[kind]) { worst[kind] = slide; worstAt[kind] = $"phase {k / 16f:0.0000} seed {seed} tick {d.Tick}"; }
                            if (kind < 5 && d.Tick > 60 && d.Tick - lastRough > 60 && slide > SlideLimit && calm++ == 0)
                                calmAt = $"phase {k / 16f:0.0000} seed {seed} tick {d.Tick} ({kinds[kind]}, {slide:0.0000})";
                            var (oc, _) = OverCapTick(d);
                            if (oc > 0 && overCap++ == 0) firstOver = $"phase {k / 16f:0.0000} seed {seed} tick {d.Tick} ({kinds[kind]})";
                            var down = false;
                            for (var l = 0; l < n && !down; l++) down = d.S.LegMode(l) == "Stance";
                            if (!down) { allAir++; if (++run > maxRun) { maxRun = run; maxRunAt = $"phase {k / 16f:0.0000} seed {seed} tick {d.Tick} ({kinds[kind]})"; } }
                            else run = 0;
                        }
                    }
                    d.In.Knockback = false;
                }
            var worstNoSkid = worst.Take(6).Max();
            var worstKind = Array.IndexOf(worst, worstNoSkid);
            _out.WriteLine($"{name}: {ticks} ticks, catch-ups {catchUps}; slide > {SlideLimit} away from a disturbance {calm} (ref {calmRef}{(calm > 0 ? ", first " + calmAt : "")}), " +
                           $"in standing turns {over[4]} (ref {turnRef}); worst outside the skid {worstNoSkid:0.0000} ({kinds[worstKind]}, {worstAt[worstKind]}; ref {worstRef:0.0000}); " +
                           $"every foot up {allAir} ticks, longest {maxRun} ({maxRunAt}); over the cap outside the exception {overCap}");
            _out.WriteLine($"{name}: slide > {SlideLimit} by kind {string.Join(", ", kinds.Select((s, i) => $"{s} {over[i]}"))}; worst by kind " +
                           string.Join(", ", kinds.Select((s, i) => $"{s} {worst[i]:0.0000}")));
            if (calm > calmRef) bad.Add($"{name}: {calm} ticks slid more than {SlideLimit} away from a disturbance, the pre-airborne solver {calmRef} (first: {calmAt})");
            if (over[4] > turnRef) bad.Add($"{name}: {over[4]} standing-turn ticks slid more than {SlideLimit}, the pre-airborne solver {turnRef}");
            if (!(worstNoSkid <= MathF.Max(SlideLimit, worstRef)))
                bad.Add($"{name}: a posed foot slid {worstNoSkid:0.0000} in one tick ({kinds[worstKind]}, {worstAt[worstKind]}); the bound is {MathF.Max(SlideLimit, worstRef):0.0000}");
            if (overCap > 0) bad.Add($"{name}: {overCap} ticks over ⌈legs/2⌉ airborne outside the exception (first: {firstOver})");
            if (maxRun > RunLimit) bad.Add($"{name}: every foot up for {maxRun} ticks in a row ({maxRunAt})");
        }
        Assert.True(bad.Count == 0, string.Join("; ", bad));
    }

    /// <summary>[SYN] SkidReplantIsNotRepeated (5.6's knockback skid, the hexfix task): "when the skid ends, every foot is
    /// re-planted by catch-up steps", and the flag that asks for the step waits on each foot for a slot. A foot whose gait
    /// swing comes first is re-planted by that swing (it lands at the stance plant rule's plant), so it owes no step. Held
    /// here in behaviour: a settled body is shoved (a crit, so its feet step), walks on, is knocked back for a few ticks
    /// at various moments of those steps, walks straight at SpeedNominal for two seconds and stops. On a straight flat
    /// walk no standing foot is queued (5.6: "plain walking and turning trigger neither"), and in the first settleSec of
    /// the stop the only steps are swings finishing as catch-ups (the stopped-dead finish) - so a standing foot that
    /// steps there is stepping on a stale flag. Before the flag was cleared at the gait lift it survived every later
    /// gait swing, and a walking wolf spent it at the stop: 79 such steps over this sweep (the golem and the beetle had
    /// none, their flagged feet always found a slot first; they are here because the rule is every plan's).</summary>
    [Fact]
    public void SkidReplantIsNotRepeated()
    {
        var bad = new List<string>();
        foreach (var (make, speed) in new (Func<Body>, float)[] { (() => Wolf(), 2.4f), (() => Golem(2.4f), 1.0f), (() => Beetle(), 1.6f) })
        {
            int runs = 0, stale = 0, replantedBySwing = 0, finishes = 0; var id = ""; var first = "";
            for (var k = 0; k < 16; k++)
                for (var wait = 0; wait <= 10; wait += 2)
                    for (var len = 1; len <= 9; len += 2)
                    {
                        var d = new Driver(make(), Config(), k / 16f);
                        id = d.R.EnemyId;
                        d.In.SpeedNominal = speed; d.In.Ai = BodyAiState.Wander;
                        d.Step(60);
                        d.S.Hit(new Vector3(0f, 0f, 1f), 1f, true, Colors.White);   // across the walk
                        var n = d.S.LegCount;
                        var prev = Enumerable.Range(0, n).Select(d.S.LegMode).ToArray();
                        var standingAtEnd = new bool[n]; var swungFirst = false;
                        var skidEnd = wait + len; var stopAt = skidEnd + 120;
                        for (var i = 0; i < stopAt + 15; i++)
                        {
                            var knock = i >= wait && i < skidEnd;
                            d.In.Knockback = knock;
                            if (i < stopAt) d.In.RootWorld += new Vector3((knock ? -3f : 1f) * speed * Dt, 0f, 0f);
                            d.Step();
                            for (var l = 0; l < n; l++)
                            {
                                var m = d.S.LegMode(l);
                                if (i == skidEnd) standingAtEnd[l] = m == "Stance";
                                else if (i > skidEnd && standingAtEnd[l])
                                {
                                    // The first thing a foot left standing (and so flagged) at the skid's end does: its
                                    // catch-up (the flag spent), or its gait swing (the case this test is about).
                                    if (m == "Swing" && prev[l] == "Stance") { swungFirst = true; standingAtEnd[l] = false; }
                                    else if (m == "CatchUp") standingAtEnd[l] = false;
                                }
                                if (i >= stopAt && m == "CatchUp" && prev[l] != "CatchUp")
                                {
                                    if (prev[l] == "Swing") finishes++;
                                    else if (stale++ == 0) first = $"phase {k / 16f:0.000} wait {wait} skid {len}: leg {l} stepped from stance {i - stopAt} ticks into the stop";
                                }
                                prev[l] = m;
                            }
                        }
                        if (swungFirst) replantedBySwing++;
                        runs++;
                    }
            _out.WriteLine($"{id}: {runs} runs; a foot standing at the skid's end re-planted by its gait swing in {replantedBySwing}; " +
                           $"steps in the stop's first settleSec: {finishes} swings finished, {stale} from a standing foot");
            if (stale > 0) bad.Add($"{id}: {stale} catch-up steps from standing feet at a straight walk's stop (first: {first})");
            // The scenario must have happened: flagged feet re-planted by a gait swing, and stops with swings to finish.
            if (replantedBySwing == 0) bad.Add($"{id}: no flagged foot was re-planted by its gait swing; nothing was tested");
            if (finishes == 0) bad.Add($"{id}: no swing was finished at a stop; the stop was not exercised");
        }
        Assert.True(bad.Count == 0, string.Join("; ", bad));
    }

    /// <summary>[SYN] SkidExitDoesNotReseat (5.6's knockback skid and 5.6's posed-foot slide, the skidfix task): through a
    /// skid the stance feet are body-locked at their A1 targets and solved with the lower segment level, so a strained
    /// foot is DRAWN off that plant (its IK cannot reach it: golem 0.015-0.023 tiles, wolf 0.087 in the hexfix
    /// verifier's traces). When the skid ends the IK holds the plant again, so a foot that does not win one of the
    /// post-skid catch-up slots used to snap onto its plant in one stance tick - a posed-foot slide criterion 5 counts:
    /// wolf 0.1046, beetle legs at VS 2.4 0.1050 tiles on this script, against criterion 5's per-tick 0.05. The skid's
    /// end now re-plants every stance foot where it is drawn. Held here on the skid-exit tick (the first tick after a
    /// knockback segment) of the verifier's own randomized stress (HvStress, hexfix-verify section 5), kept draw for draw
    /// in its two configurations that reach the re-seat: seed base 9001, phase offset 0.81, 5 seeds x 2400 ticks; seed
    /// base 777, phase offset 0.59, 6 seeds x 3000 ticks; 16 instance phases each, a random spawn heading, and eight
    /// segment kinds (RandomStressHoldsEveryPlant's seven plus a heading snap while standing). Its script never reaches
    /// the re-seat, which is why this one exists. Golem legs at VS 2.4 and 1, wolf legs, beetle legs at VS 1 and 2.4.
    /// The run also asserts it tested something: skid exits happened, and at some of them a stance foot sat more than
    /// 0.005 tiles (spec 9.1's plant-hold line) off its plant on the skid's last tick - the precondition of the re-seat,
    /// which the fix does not remove (it acts at the exit).</summary>
    [Fact]
    public void SkidExitDoesNotReseat()
    {
        const float SlideLimit = 0.05f;   // criterion 5's max posed-foot slide in one tick (PG_PLANTS)
        const float HoldLine = 0.005f;    // spec 9.1's plant-hold tolerance: a foot this far off its plant is not held
        var bodies = new (string Name, Func<Body> Make, float Speed)[]
        {
            ("golem VS 2.4", () => Golem(2.4f), 1.0f), ("golem VS 1", () => Golem(1.0f), 1.0f), ("wolf", () => Wolf(), 2.4f),
            ("beetle VS 1", () => Beetle(), 1.6f), ("beetle VS 2.4", () => Beetle(2.4f), 1.6f),
        };
        // HvStress configurations 2 and 4 (hexfix-verify logs hv_N2 / hv_N4): the two where the re-seat went past 0.05.
        var scripts = new (int SeedBase, float PhaseOffset, int Seeds, int Ticks)[] { (9001, 0.81f, 5, 2400), (777, 0.59f, 6, 3000) };
        string[] kinds = ["walk", "snap", "curve", "stop", "stand-turn", "shove", "skid", "stand-snap"];
        // One job per (body, configuration, phase, seed): 880 runs, 2.4 M solver ticks. Every run owns its body,
        // rig, config and RNG (BodyPoseSolver keeps no mutable static state), so the runs go in parallel; each writes
        // only its own result slot and the reduction below walks the slots in job order, so the numbers, the "worst"
        // chosen on a tie and the output are the same as a serial run's whatever the scheduling.
        var jobs = new List<(int Body, int SeedBase, int K, float Phase, int Seed, int Ticks)>();
        for (var bi = 0; bi < bodies.Length; bi++)
            foreach (var (seedBase, phaseOffset, seeds, ticks) in scripts)
                for (var k = 0; k < 16; k++)
                    for (var seed = 0; seed < seeds; seed++)
                    {
                        var phase = (k + phaseOffset) / 16f; phase -= MathF.Floor(phase);
                        jobs.Add((bi, seedBase, k, phase, seed, ticks));
                    }
        var results = new (int Exits, int OffAtEnd, int Reseats, float Worst, float WorstOff, string WorstAt)[jobs.Count];
        System.Threading.Tasks.Parallel.For(0, jobs.Count, ji =>
        {
            var (bi, seedBase, k, phase, seed, ticks) = jobs[ji];
            var (_, make, speed) = bodies[bi];
            int exits = 0, offAtEnd = 0, reseats = 0; float worst = 0f, worstOff = 0f; var worstAt = "";
            var rng = new Random(seedBase + 7919 * k + 104729 * seed);   // HvStress's seeds
            var b = make();
            var cfg = Config();
            var d = new Driver(b, cfg, phase);
            var omega = MathF.Max(cfg.Animation.Turn.MinDegPerSec, cfg.Animation.Turn.DegPerSec / MathF.Sqrt(MathF.Max(b.Recipe.VisualSize, 1e-3f)));
            var heading = (float)(rng.NextDouble() * 360.0);
            d.In.SpeedNominal = speed; d.In.Ai = BodyAiState.Wander; d.In.FacingDeg = heading; d.In.AttackAngleDeg = heading;
            d.Step();
            var n = d.S.LegCount;
            int total = 0, prevKind = -1; var lastSkidOff = 0f;
            while (total < ticks)
            {
                var kind = rng.Next(8);
                var len = 20 + rng.Next(220);
                var v = speed * (0.3f + 1.2f * (float)rng.NextDouble());
                var w = omega * (float)(rng.NextDouble() * 2 - 1);
                if (kind is 1 or 7) heading += (rng.Next(2) == 0 ? -1 : 1) * (15f + 165f * (float)rng.NextDouble());
                if (kind == 5) { var r0 = (float)(rng.NextDouble() * Math.PI * 2); d.S.Hit(new Vector3(MathF.Cos(r0), 0f, MathF.Sin(r0)), 1f, true, Colors.White); len = 5 + rng.Next(40); }
                if (kind == 6) len = 8 + rng.Next(25);
                if (kind == 7) len = 10 + rng.Next(80);
                for (var i = 0; i < len && total < ticks; i++, total++)
                {
                    var moving = kind is 0 or 1 or 2 or 5 or 6;
                    if (kind is 2 or 4) heading += w * Dt;            // a curving walk, a standing turn
                    var r = Mathf.DegToRad(heading);
                    var vv = kind == 6 ? speed * 3f : v;              // the skid: fast, stance feet riding the body
                    if (moving) d.In.RootWorld += new Vector3(MathF.Cos(r), 0f, MathF.Sin(r)) * vv * Dt;
                    d.In.Knockback = kind == 6;
                    d.In.FacingDeg = heading; d.In.AttackAngleDeg = heading;
                    d.In.Ai = kind == 4 ? BodyAiState.Attack : BodyAiState.Wander;
                    d.Step();
                    if (kind == 6)
                    {
                        // How far this skid tick's drawn stance feet sit off their body-locked plants; the value of
                        // the skid's last tick is the one the exit inherits.
                        lastSkidOff = 0f;
                        for (var l = 0; l < n; l++)
                            if (d.S.LegMode(l) == "Stance")
                                lastSkidOff = MathF.Max(lastSkidOff, (d.S.PosedFoot(l) - d.S.LegPlant(l)).Length());
                    }
                    else if (prevKind == 6)
                    {
                        exits++;
                        if (lastSkidOff > HoldLine) offAtEnd++;
                        worstOff = MathF.Max(worstOff, lastSkidOff);
                        var slide = d.S.Stats.SlideMax;
                        if (slide > HoldLine) reseats++;
                        if (slide > worst) { worst = slide; worstAt = $"seed base {seedBase}, phase {phase:0.0000}, seed {seed}, tick {d.Tick} ({kinds[kind]} after a skid)"; }
                    }
                    prevKind = kind;
                }
            }
            results[ji] = (exits, offAtEnd, reseats, worst, worstOff, worstAt);
        });
        var bad = new List<string>();
        for (var bi = 0; bi < bodies.Length; bi++)
        {
            var name = bodies[bi].Name;
            int exits = 0, offAtEnd = 0, reseats = 0; float worst = 0f, worstOff = 0f; var worstAt = "";
            for (var ji = 0; ji < jobs.Count; ji++)
            {
                if (jobs[ji].Body != bi) continue;
                var res = results[ji];
                exits += res.Exits; offAtEnd += res.OffAtEnd; reseats += res.Reseats;
                worstOff = MathF.Max(worstOff, res.WorstOff);
                if (res.Worst > worst) { worst = res.Worst; worstAt = res.WorstAt; }
            }
            _out.WriteLine($"{name}: {exits} skid exits, {offAtEnd} with a stance foot more than {HoldLine} off its plant on the skid's last tick " +
                           $"(worst {worstOff:0.0000}); exit ticks sliding more than {HoldLine}: {reseats}; worst exit slide {worst:0.0000}{(worstAt.Length > 0 ? " (" + worstAt + ")" : "")}");
            if (!(worst <= SlideLimit)) bad.Add($"{name}: a posed foot slid {worst:0.0000} on a skid's exit tick ({worstAt}); criterion 5's bound is {SlideLimit}");
            // The scenario must have happened, or a pass means nothing.
            if (exits == 0) bad.Add($"{name}: the script never ended a skid; nothing was tested");
            else if (offAtEnd == 0) bad.Add($"{name}: no skid ended with a stance foot off its plant; the re-seat's precondition was not reached");
        }
        Assert.True(bad.Count == 0, string.Join("; ", bad));
    }

    /// <summary>[SYN] StartStopNoPlantPop: over 20 start/stop cycles no foot changes between stance and swing except when
    /// its phase crosses the stance/swing boundary, at a table latch, or through a catch-up step.</summary>
    [Fact]
    public void StartStopNoPlantPop()
    {
        var d = new Driver(Wolf());
        d.Step();
        var modes = Enumerable.Range(0, d.S.LegCount).Select(d.S.LegMode).ToArray();
        var us = Enumerable.Range(0, d.S.LegCount).Select(d.S.LegPhase).ToArray();
        var transitions = 0;
        for (var cycle = 0; cycle < 20; cycle++)
        {
            for (var i = 0; i < 60; i++)
            {
                if (i < 30) d.In.RootWorld += new Vector3(2f * Dt, 0, 0);
                d.Step();
                for (var l = 0; l < d.S.LegCount; l++)
                {
                    var m = d.S.LegMode(l); var u = d.S.LegPhase(l);
                    if (m != modes[l])
                    {
                        transitions++;
                        var crossedSwing = Math.Floor(u - d.S.LatchedDuty) > Math.Floor(us[l] - d.S.LatchedDuty);
                        var wrapped = Math.Floor(u) > Math.Floor(us[l]);
                        var ok = (modes[l], m) switch
                        {
                            ("Stance", "Swing") => crossedSwing,
                            ("Swing", "Stance") => wrapped,
                            ("Stance", "CatchUp") or ("CatchUp", "Stance") or ("Swing", "CatchUp") => true,
                            ("CatchUp", "Swing") => crossedSwing,       // the gait outranks a catch-up step
                            _ => false,
                        } || d.S.LatchedThisTick;
                        Assert.True(ok, $"cycle {cycle} tick {i}: leg {l} popped {modes[l]} -> {m} (u {us[l]} -> {u})");
                    }
                    modes[l] = m; us[l] = u;
                }
            }
        }
        Assert.True(transitions > 40, $"only {transitions} transitions in 20 start/stop cycles; nothing was tested");
    }

    /// <summary>[SYN] A1FootDoesNotSkate: at A1 a stance foot moves back in body space at the body's speed within 1%.</summary>
    [Fact]
    public void A1FootDoesNotSkate()
    {
        var d = new Driver(Wolf(), camera: 30f);
        d.In.SpeedNominal = 10f;
        d.Step();
        Assert.Equal(BodyLod.A1, d.S.Lod);
        var checkedN = 0;
        Vector3[]? last = null; string[]? lastModes = null; var lastRoot = d.In.RootWorld; var lastPosed = d.S.PosedTicks;
        for (var i = 0; i < 120; i++)
        {
            d.In.RootWorld += new Vector3(1.2f * Dt, 0, 0);
            d.Step();
            if (d.S.PosedTicks == lastPosed) continue;
            lastPosed = d.S.PosedTicks;
            if (d.S.LatchedThisTick) { last = null; continue; }   // a table latch re-phases the feet (5.6)
            // Body-space foot x: the posed foot in the ground frame (the body faces +X and walks +X).
            var feet = Enumerable.Range(0, d.S.LegCount).Select(l => FootBody(d, l)).ToArray();
            var modes = Enumerable.Range(0, d.S.LegCount).Select(d.S.LegMode).ToArray();
            if (last is not null)
            {
                var travel = d.In.RootWorld.X - lastRoot.X;
                for (var l = 0; l < feet.Length; l++)
                {
                    if (modes[l] != "Stance" || lastModes![l] != "Stance") continue;
                    var back = last[l].X - feet[l].X;
                    Assert.True(MathF.Abs(back - travel) <= 0.01f * travel, $"leg {l}: stance foot moved back {back} in body space, body travelled {travel}");
                    checkedN++;
                }
            }
            last = feet; lastModes = modes; lastRoot = d.In.RootWorld;
        }
        Assert.True(checkedN > 50, $"only {checkedN} stance intervals checked");
    }

    private static Vector3 FootBody(Driver d, int leg)
    {
        var l = d.Rig.Legs[leg];
        return d.S.BodyLocal * (d.S.JointGlobals[l.Ankle] * (l.FootRest - d.Rig.Pivots[l.Ankle]));
    }

    /// <summary>[SYN] StoppedBlobLands: a blob stopping mid-hop reaches λ = 0 within one hop period of sim time and holds,
    /// including while Frozen, while Stunned and through a crit STING.</summary>
    [Fact]
    public void StoppedBlobLands()
    {
        foreach (var variant in new[] { "plain", "frozen", "stunned", "sting" })
        {
            var d = new Driver(Blob());
            d.Step();
            // Hop until mid-hop: λ ≈ 0.4.
            var every = 0.5f * d.R.Unit;
            var n = (int)MathF.Round(0.4f * every / (2f * Dt));
            d.Walk(0f, 2f, n);
            Assert.InRange(d.S.HopLambda, 0.2f, 0.6f);
            if (variant == "frozen") d.In.Frozen = true;
            if (variant == "stunned") d.In.Stunned = true;
            var period = every / d.In.SpeedNominal;
            var ticks = (int)MathF.Ceiling(period / Dt) + 12;   // v_s decays over a few τ before settling begins
            for (var i = 0; i < ticks; i++)
            {
                if (variant == "sting" && i == 2) d.S.Hit(new Vector3(1, 0, 0), 0.5f, true, Colors.White);
                d.Step();
            }
            Assert.True(d.S.HopLambda < 1e-6f, $"{variant}: stopped blob hangs at hop phase {d.S.HopLambda}");
            d.Step(60);
            Assert.True(d.S.HopLambda < 1e-6f, $"{variant}: blob did not hold its landing");
        }
    }

    /// <summary>[SYN] StompLiftsOneLeg (biped, quadruped).</summary>
    [Fact]
    public void StompLiftsOneLeg()
    {
        foreach (var body in new[] { Golem(), Wolf(idle: IdleVerb.CorePulse) })
        {
            var d = new Driver(body);
            d.Step(5);
            var a = Attack("elemental_eruption");
            var y0 = d.S.BodyLocal.Origin.Y;
            var maxLift = new float[d.S.LegCount];
            var bodyRise = 0f;
            d.Run(a, 0f, (ph, w) =>
            {
                if (ph != BodyAttackPhase.Windup) return;
                Assert.Equal(StrikeStyle.Stomp, d.S.Attack!.Value.Style);
                for (var l = 0; l < d.S.LegCount; l++)
                    maxLift[l] = MathF.Max(maxLift[l], (d.In.RootWorld + FootBody(d, l)).Y);
                bodyRise = MathF.Max(bodyRise, d.S.BodyLocal.Origin.Y - y0);
            });
            var lifted = maxLift.Count(m => m > 0.02f);
            _out.WriteLine($"{body.Recipe.EnemyId}: foot heights [{string.Join(", ", maxLift.Select(m => m.ToString("0.000")))}], body rise {bodyRise}");
            Assert.Equal(1, lifted);
            Assert.True(maxLift.Where(m => m <= 0.02f).All(m => m < 1e-3f), "a planted foot left the ground");
            Assert.True(bodyRise < 1e-4f, $"a legged stomp lifted the body {bodyRise}");
        }
    }

    /// <summary>[SYN] StompLiftsTheBody (blob): a legless stomp lifts the body lift·refDim·Unit·c_b at the end of the windup.</summary>
    [Fact]
    public void StompLiftsTheBody()
    {
        var d = new Driver(Blob());
        d.Step(5);
        var a = Attack("elemental_eruption");
        var cb = Config().Animation.CoilDepth[a.Force.Band] * MathF.Min(1f, a.WindupMs / 150f);
        var atEnd = float.NaN;
        d.Run(a, 0f, (ph, w) =>
        {
            if (ph == BodyAttackPhase.Windup) Assert.Equal((BodySocket.Base, StrikeStyle.Stomp), d.S.Attack!.Value);
            if (ph == BodyAttackPhase.Windup && w >= 1f) atEnd = d.S.Channels.AttackY;
        });
        var want = 0.10f * d.R.Unit * cb - 0.04f * d.R.Unit * cb;   // stomp lift, less the coil crouch every style takes
        Assert.True(MathF.Abs(atEnd - want) < 1e-5f, $"blob stomp y {atEnd}, want {want}");
    }

    // =========================================================================================================
    // 5.10 spawn and death
    // =========================================================================================================

    /// <summary>[SYN] StreamedSpawnIsSilent.</summary>
    [Fact]
    public void StreamedSpawnIsSilent()
    {
        var d = new Driver(Golem(), reason: SpawnReason.Streamed);
        d.Step();
        Assert.Equal(0f, d.S.Tint.State.Z);
        Assert.False(d.S.UseDither);
        Assert.True(MathF.Abs(d.S.BodyLocal.Origin.Y - (0f - d.Rig.Crouch)) < 1e-6f, $"streamed body rose from {d.S.BodyLocal.Origin.Y}");
    }

    /// <summary>[SYN] SandboxSpawnMaterializes: dissolve 1 → 0 over materializeSec, rising from −riseRef·refDim·Unit.</summary>
    [Fact]
    public void SandboxSpawnMaterializes()
    {
        var d = new Driver(Golem(), reason: SpawnReason.Sandbox);
        d.Step();
        Assert.True(d.S.Tint.State.Z >= 1f - Dt / 0.4f - 1e-5f, $"first-tick dissolve {d.S.Tint.State.Z}");
        Assert.True(d.S.UseDither);
        var rise = d.S.BodyLocal.Origin.Y + d.Rig.Crouch;
        Assert.True(MathF.Abs(rise - (-0.1f * d.R.Unit * (1f - Dt / 0.4f))) < 1e-5f, $"first-tick rise {rise}");
        d.Step((int)MathF.Ceiling(0.4f / Dt));
        Assert.Equal(0f, d.S.Tint.State.Z);
        Assert.False(d.S.UseDither);
    }

    private static Vector3 Centroid(Driver d)
    {
        var spine = d.Rig.Chains.Where(c => c.Role == BoneRole.Spine).SelectMany(c => c.Joints).ToArray();
        var sum = Vector3.Zero;
        foreach (var j in spine) sum += d.JointWorld(j);
        return sum / spine.Length;
    }

    /// <summary>The horizontal fall displacement of the torso centroid after death from killer direction
    /// <paramref name="kbBody"/> (body frame), with the body facing <paramref name="psi"/>.</summary>
    private static Vector3 Fall(Func<Body> make, float psi, Vector3 kbBody, out Driver d)
    {
        d = new Driver(make());
        d.In.FacingDeg = psi;
        d.Step(3);
        var c0 = Centroid(d);
        var r = Mathf.DegToRad(psi);
        var kbWorld = new Vector3(kbBody.X * MathF.Cos(r) - kbBody.Z * MathF.Sin(r), 0f, kbBody.X * MathF.Sin(r) + kbBody.Z * MathF.Cos(r));
        d.S.BeginDeath(kbWorld);
        d.In.Alive = false;
        for (var i = 1; i <= 60; i++) { d.In.TimeSinceDeath = i * Dt; d.Step(); }
        var c1 = Centroid(d);
        var fall = c1 - c0;
        return new Vector3(fall.X, 0f, fall.Z);
    }

    private static Vector3 ToWorld(Vector3 body, float psi)
    {
        var r = Mathf.DegToRad(psi);
        return new Vector3(body.X * MathF.Cos(r) - body.Z * MathF.Sin(r), 0f, body.X * MathF.Sin(r) + body.Z * MathF.Cos(r));
    }

    /// <summary>[SYN] ToppleIsRelativeToFacing: the fall turns with the body.</summary>
    [Fact]
    public void ToppleIsRelativeToFacing()
    {
        var left = new Vector3(0, 0, -1);
        var f0 = Fall(() => Wolf(), 0f, left, out _);
        var f90 = Fall(() => Wolf(), 90f, left, out _);
        Assert.True(f0.Length() > 0.05f);
        var rotated = ToWorld(f0, 90f);
        Assert.True(DeltaDeg(Bearing(rotated), Bearing(f90)) < 3f, $"fall at psi 0 {Bearing(f0)} turned 90 is {Bearing(rotated)}, fall at psi 90 is {Bearing(f90)}");
    }

    /// <summary>[SYN] ToppleFallsAwayFromKiller, per verb, on the torso centroid's fall displacement.</summary>
    [Fact]
    public void ToppleFallsAwayFromKiller()
    {
        var left = new Vector3(0, 0, -1); var right = new Vector3(0, 0, 1); var front = new Vector3(1, 0, 0); var back = new Vector3(-1, 0, 0);
        const float psi = 30f;
        foreach (var verb in new[] { DeathVerb.ToppleSide, DeathVerb.ToppleBack, DeathVerb.Unravel })
        {
            Func<Body> make = () => Wolf(death: verb);
            foreach (var kb in new[] { left, right, front, back })
            {
                var fall = Fall(make, psi, kb, out _);
                var kbw = ToWorld(kb, psi);
                var dot = fall.Normalized().Dot(kbw);
                var sideways = kb.Z != 0f;
                var falls = verb == DeathVerb.ToppleSide ? sideways : !sideways;
                Assert.True(fall.Length() > 0.03f, $"{verb} kb {kb}: fell only {fall.Length()}");
                if (falls) Assert.True(dot < -0.9f, $"{verb} killer {kb}: fall·kb {dot}, not away");
                else Assert.True(MathF.Abs(dot) <= 0.02f, $"{verb} killer {kb}: fall·kb {dot}, should fall perpendicular");
            }
            // kb = 0 falls to +Z (ToppleSide) or −X (ToppleBack, Unravel), never nowhere.
            var none = Fall(make, psi, Vector3.Zero, out _);
            var want = ToWorld(verb == DeathVerb.ToppleSide ? right : back, psi);
            Assert.True(none.Normalized().Dot(want) > 0.9f, $"{verb} with no killer fell toward {Bearing(none)}");
        }
    }

    /// <summary>[SYN] (5.10, reviewer addition) DeathPivotsArePinned: ToppleSide and ToppleBack pivot on the support edge on
    /// the fall side - the ground line through (0, 0, ±W) or (±L, 0, 0), W and L the largest |footRest.z| / |footRest.x|
    /// of the legs on that side - so that line stays where it stood; every other verb (Unravel included, though it
    /// topples by ToppleBack's sign rule) pivots about the root, which stays put instead. Curl has no sign rule: its
    /// roll does not depend on where the killer stood. The ground clamp is out of the picture (no support samples).</summary>
    [Fact]
    public void DeathPivotsArePinned()
    {
        const float psi = 30f;
        Driver Dead(DeathVerb verb, Vector3 kbBody, float seconds)
        {
            var w = Wolf(death: verb);
            var d = new Driver(new Body(w.Recipe, w.Rest with { Support = [] }));
            d.In.FacingDeg = psi;
            d.Step(3);
            d.S.BeginDeath(ToWorld(kbBody, psi));
            d.In.Alive = false;
            for (var i = 1; i * Dt <= seconds + 1e-6f; i++) { d.In.TimeSinceDeath = i * Dt; d.Step(); }
            return d;
        }
        // Wolf leg geometry (tiles, Unit 0.70): feet at z ±0.14 x 0.70 = ±0.098; fore feet x +0.30 x 0.70, hind x −0.20 x 0.70.
        var cases = new (DeathVerb Verb, Vector3 Kb, Vector3 PivotGround)[]
        {
            (DeathVerb.ToppleSide, new Vector3(0, 0, -1), new Vector3(0f, 0f, 0.14f * 0.70f)),     // killer left: falls to +Z
            (DeathVerb.ToppleSide, new Vector3(0, 0, 1), new Vector3(0f, 0f, -0.14f * 0.70f)),     // killer right: falls to −Z
            (DeathVerb.ToppleBack, new Vector3(1, 0, 0), new Vector3(-0.20f * 0.70f, 0f, 0f)),     // killer ahead: falls back
            (DeathVerb.ToppleBack, new Vector3(-1, 0, 0), new Vector3(0.30f * 0.70f, 0f, 0f)),     // killer behind: falls forward
        };
        foreach (var (verb, kb, pivot) in cases)
        {
            var d = Dead(verb, kb, 1.0f);
            var crouch = d.Rig.Crouch;
            // The pivot line's ground point, in the joint frame the body is lowered into (ground at y = +crouch).
            var got = d.In.RootWorld + d.S.BodyLocal * new Vector3(pivot.X, crouch, pivot.Z);
            var want = d.In.RootWorld + ToWorld(pivot, psi);
            Assert.True((got - want).Length() < 1e-5f, $"{verb} kb {kb}: the support edge moved from {want} to {got}");
            Assert.True(d.S.BodyLocal.Basis.Column1.Y < 0.35f, $"{verb}: the body did not topple (up.y {d.S.BodyLocal.Basis.Column1.Y})");
        }
        foreach (var kb in new[] { new Vector3(1, 0, 0), new Vector3(-1, 0, 0) })
        {
            var d = Dead(DeathVerb.Unravel, kb, 1.0f);
            var got = d.In.RootWorld + d.S.BodyLocal * Vector3.Zero;
            var want = d.In.RootWorld + new Vector3(0f, -d.Rig.Crouch, 0f);
            Assert.True((got - want).Length() < 1e-5f, $"Unravel kb {kb}: the root moved from {want} to {got}; it is not a support-edge topple");
            Assert.True(d.S.BodyLocal.Basis.Column1.Y < MathF.Cos(Mathf.DegToRad(45f)) + 1e-4f, "Unravel did not topple its 45 degrees");
        }
        var left = Dead(DeathVerb.Curl, new Vector3(0, 0, -1), 0.35f);
        var right = Dead(DeathVerb.Curl, new Vector3(0, 0, 1), 0.35f);
        Assert.True((left.S.BodyLocal.Basis.Column1 - right.S.BodyLocal.Basis.Column1).Length() < 1e-5f,
            "Curl's mid-fall roll depends on the killer's side, but 5.10 gives it no sign rule");
        Assert.True(left.S.BodyLocal.Basis.Column1.Y < 0.9f, "Curl had not started rolling at 0.35 s");
    }

    /// <summary>[SYN] CorpseRestsOnTheGround: after every ToppleSide, ToppleBack, Curl, Collapse and Unravel the lowest
    /// support sample is at or above the ground (a hand-built support set, flat and sloped ground).</summary>
    [Fact]
    public void CorpseRestsOnTheGround()
    {
        foreach (var verb in new[] { DeathVerb.ToppleSide, DeathVerb.ToppleBack, DeathVerb.Curl, DeathVerb.Collapse, DeathVerb.Unravel })
            foreach (var slope in new[] { 0f, 0.15f })
                CorpseOnGround(Wolf(death: verb), slope, Config());
    }

    private void CorpseOnGround(Body body, float slope, BodyConfig cfg)
    {
        var d = new Driver(body, cfg);
        d.Ground = (x, _) => (float)x * slope;
        d.Step(3);
        d.S.BeginDeath(new Vector3(1, 0, 0.3f));
        d.In.Alive = false;
        var lowest = float.MaxValue;
        for (var i = 1; i <= 120; i++)
        {
            d.In.TimeSinceDeath = i * Dt; d.Step();
            foreach (var s in body.Rest.Support)
            {
                var w = d.S.PoseSample(s);
                lowest = MathF.Min(lowest, w.Y - d.Ground!(w.X, w.Z));
            }
        }
        Assert.True(lowest >= -1e-3f, $"{body.Recipe.EnemyId} {body.Recipe.Death} slope {slope}: a support sample ends {lowest} below ground");
    }

    /// <summary>[GATE] CorpseRestsOnTheGround with the mesher's support set, on golem_stone resolved from the shipped data.</summary>
    [Fact, Trait(BodyTestGates.Trait, BodyTestGates.Gate)]
    public void CorpseRestsOnTheGroundWithTheMeshersSupport()
    {
        var (cfg, _, _) = BodyConfig.Load(Env.Root);
        Assert.NotNull(cfg);
        var recipe = BodyResolver.Resolve(BodyFixtures.Synthetic("construct", 1, "golem_stone"), cfg, Env.Rows);
        Assert.False(recipe.IsMiss, recipe.MissReason);
        var arrays = BodyMesher.Build(recipe, cfg!, 0, null);
        foreach (var verb in new[] { DeathVerb.ToppleSide, DeathVerb.ToppleBack, DeathVerb.Curl, DeathVerb.Collapse, DeathVerb.Unravel })
        {
            recipe.Death = verb;
            CorpseOnGround(new Body(recipe, arrays.Rest), 0f, cfg!);
        }
    }

    /// <summary>[SYN] (D28, 5.6, 8; reviewer addition) CorpseFollowsTheCameraLod: a corpse's Phase is Idle, so its LOD keeps
    /// following the camera. At A1 it poses every second tick, at A2 its bones are frozen while the node transform
    /// (the topple) still moves, and Hidden stops ticking.</summary>
    [Fact]
    public void CorpseFollowsTheCameraLod()
    {
        var a1 = new Driver(Wolf(), camera: 30f);
        a1.Step(4);
        Assert.Equal(BodyLod.A1, a1.S.Lod);
        a1.S.BeginDeath(new Vector3(0, 0, -1)); a1.In.Alive = false;
        var posed = a1.S.PosedTicks;
        for (var i = 1; i <= 40; i++) { a1.In.TimeSinceDeath = i * Dt; a1.Step(); }
        Assert.InRange(a1.S.PosedTicks - posed, 19, 21);
        a1.In.CameraDistance = 200f;
        a1.In.TimeSinceDeath += Dt; a1.Step();
        Assert.Equal(BodyLod.Hidden, a1.S.Lod);
        posed = a1.S.PosedTicks;
        for (var i = 1; i <= 20; i++) { a1.In.TimeSinceDeath += Dt; a1.Step(); }
        Assert.Equal(posed, a1.S.PosedTicks);

        var a2 = new Driver(Wolf(), camera: 60f);
        a2.Step(8);
        Assert.Equal(BodyLod.A2, a2.S.Lod);
        var bones = a2.S.LocalRotations.ToArray();
        var node0 = a2.S.BodyLocal;
        a2.S.BeginDeath(new Vector3(0, 0, -1)); a2.In.Alive = false;
        for (var i = 1; i <= 40; i++) { a2.In.TimeSinceDeath = i * Dt; a2.Step(); }
        Assert.True(a2.S.LocalRotations.SequenceEqual(bones), "an A2 corpse moved its bones");
        Assert.True((a2.S.BodyLocal.Basis.Column1 - node0.Basis.Column1).Length() > 0.3f, "an A2 corpse's node did not topple");
    }

    /// <summary>[SYN] DeathMidWindupReleasesAttackAndTint: killed at w = 0.8 with the runtime still reading "windup", the coil
    /// and the telegraph lean blend to zero within death.fallSec.</summary>
    [Fact]
    public void DeathMidWindupReleasesAttackAndTint()
    {
        var a = Attack("beast_bite");
        var d = new Driver(Wolf(idle: IdleVerb.CorePulse));
        var reference = new Driver(Wolf(idle: IdleVerb.CorePulse));
        d.Step(3); reference.Step(3);
        d.In.Plan = a.Plan; d.In.Spec = a.Spec; d.In.Force = a.Force; d.In.AttackAngleDeg = 0f; d.In.WindupMs = 500; d.In.Phase = BodyAttackPhase.Windup;
        for (var i = 1; i <= 8; i++) { d.In.Windup01 = i / 10f; d.Step(); }
        Assert.True(d.S.Tint.Lean.W > 0.2f, "no telegraph lean before death");
        var coil = d.S.Channels.AttackY;
        Assert.True(coil < -1e-4f, "no coil before death");
        // Death: the runtime's phase and windup stay stale forever (fact 8); the adapter would mask them, the solver must not need it.
        d.S.BeginDeath(new Vector3(1, 0, 0)); reference.S.BeginDeath(new Vector3(1, 0, 0));
        d.In.Alive = false; reference.In.Alive = false;
        var fallTicks = (int)MathF.Ceiling(0.6f / Dt);
        for (var i = 1; i <= fallTicks; i++)
        {
            d.In.TimeSinceDeath = i * Dt; reference.In.TimeSinceDeath = i * Dt;
            d.Step(); reference.Step();
        }
        // At fallSec the grey is α = corpse·t/greySec, in corpseGrey, and nothing else leans the body.
        var g = fallTicks * Dt / 1.0f;
        var grey = SrgbToLinear(0.30f);
        Assert.True(MathF.Abs(d.S.Tint.Lean.W - 0.70f * g) < 1e-4f, $"lean alpha {d.S.Tint.Lean.W}, want corpse only {0.70f * g}");
        Assert.True(MathF.Abs(d.S.Tint.Lean.X - grey) < 1e-4f && MathF.Abs(d.S.Tint.Lean.Y - grey) < 1e-4f, $"lean colour {d.S.Tint.Lean}");
        Assert.Equal(0f, d.S.Channels.AttackY);
        for (var j = 0; j < d.Rig.JointCount; j++)
            Assert.True(AngleBetween(d.S.LocalRotations[j], reference.S.LocalRotations[j]) < 1e-4f,
                $"joint {d.Rig.JointIds[j]} still carries the coil after fallSec");
    }

    private static float SrgbToLinear(float c) => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);

    // =========================================================================================================
    // 5.8 hit, 5.11 transform, 5.12 ledger
    // =========================================================================================================

    /// <summary>[SYN] FlashDiffersFromRestAndDecays (80 / 160 ms).</summary>
    [Fact]
    public void FlashDiffersFromRestAndDecays()
    {
        foreach (var (crit, ms) in new[] { (false, 80f), (true, 160f) })
        {
            var d = new Driver(Golem());
            d.Step(2);
            Assert.Equal(0f, d.S.Tint.Flash.W);
            var hue = new Color(1f, 0.2f, 0.1f);
            d.S.Hit(new Vector3(1, 0, 0), 0.3f, crit, hue);
            for (var i = 1; i * Dt * 1000f < ms + 40f; i++)
            {
                d.Step();
                var t = i * Dt * 1000f;
                var want = MathF.Max(0f, 1f - t / ms);
                Assert.True(MathF.Abs(d.S.Tint.Flash.W - want) < 1e-3f, $"crit {crit} at {t} ms: flash {d.S.Tint.Flash.W}, want {want}");
                if (want > 0f)
                {
                    var f = t / ms;
                    Assert.True(MathF.Abs(d.S.Tint.Flash.Y - (1f + (0.2f - 1f) * f)) < 1e-3f, "flash colour is not lerp(white, hue, t/flashMs)");
                }
            }
            Assert.Equal(0f, d.S.Tint.Flash.W);
        }
    }

    /// <summary>[SYN] (5.8, 5.11; reviewer addition) HitOffsetCarriesItsVerticalPart: the offset runs along the hit's own
    /// direction, lerp(offsetVS)·VS times the 0.08 / 0.18 s envelope, and 5.11 adds its y to the body height
    /// (hitOffset.y). Suppressed while Knockback. Expected values are the 5.8 formula written out.</summary>
    [Fact]
    public void HitOffsetCarriesItsVerticalPart()
    {
        static float Smooth(float a, float b, float x) { var t = Math.Clamp((x - a) / (b - a), 0f, 1f); return t * t * (3f - 2f * t); }
        foreach (var knock in new[] { false, true })
        {
            var hit = new Driver(Golem()); var reference = new Driver(Golem());
            hit.In.Knockback = knock; reference.In.Knockback = knock;
            hit.Step(3); reference.Step(3);
            var dir = new Vector3(1f, 1f, 0f).Normalized();
            hit.S.Hit(dir, 0.25f, false, Colors.White);   // clamp01(4 x 0.25) = 1: offsetVS[1] = 0.10 VS
            // Under knockback the reference takes the same hit, level: the squash and flinch (horizontal) then match,
            // and with both offsets suppressed the two bodies must agree exactly.
            if (knock) reference.S.Hit(new Vector3(1f, 0f, 0f), 0.25f, false, Colors.White);
            for (var i = 1; i <= 12; i++)
            {
                hit.Step(); reference.Step();
                var t = i * Dt;
                var env = t < 0.08f ? Smooth(0f, 0.08f, t) : 1f - Smooth(0.08f, 0.18f, t);
                var want = knock ? 0f : 0.10f * 1.0f * env * dir.Y;
                var dy = hit.S.BodyLocal.Origin.Y - reference.S.BodyLocal.Origin.Y;
                var dx = hit.S.BodyLocal.Origin.X - reference.S.BodyLocal.Origin.X;
                Assert.True(MathF.Abs(dy - want) < 1e-5f, $"knockback {knock} t {t}: hit offset y {dy}, want {want}");
                Assert.True(MathF.Abs(dx - (knock ? 0f : 0.10f * env * dir.X)) < 1e-5f, $"knockback {knock} t {t}: hit offset x {dx}");
            }
        }
    }

    /// <summary>[SYN] LedgerSumAtMostOne with every channel active.</summary>
    [Fact]
    public void LedgerSumAtMostOne()
    {
        // Alive: telegraph at w = 1 and a full-strength status, shipped weights: Σα = 0.6, no normalisation.
        var a = Attack("beast_bite");
        var d = new Driver(Wolf());
        d.Step();
        var hue = new Color(0.1f, 0.8f, 0.3f);
        d.In.StatusHue = hue; d.In.StatusStrength = 1f;
        d.In.Plan = a.Plan; d.In.Spec = a.Spec; d.In.Force = a.Force; d.In.WindupMs = 400; d.In.Phase = BodyAttackPhase.Windup; d.In.Windup01 = 1f;
        d.Step();
        var ct = new Vector3(SrgbToLinear(1.0f), SrgbToLinear(0.38f), SrgbToLinear(0.30f));
        var cs = new Vector3(hue.R, hue.G, hue.B);
        var want = (0.35f * ct + 0.25f * cs) / 0.6f;
        Assert.True(MathF.Abs(d.S.Tint.Lean.W - 0.6f) < 1e-5f);
        Assert.True((new Vector3(d.S.Tint.Lean.X, d.S.Tint.Lean.Y, d.S.Tint.Lean.Z) - want).Length() < 1e-5f);

        // Dead, with weights that sum past one: the three alphas are divided by their sum.
        var cfg = Config();
        cfg.Shading.Ledger = new LedgerParams { Telegraph = 0.9f, Status = 0.8f, Corpse = 0.9f, RecoveryDesat = 0.3f };
        var e = new Driver(Wolf(), cfg);
        e.Step();
        e.In.StatusHue = hue; e.In.StatusStrength = 1f;
        e.In.Plan = a.Plan; e.In.Spec = a.Spec; e.In.Force = a.Force; e.In.WindupMs = 400; e.In.Phase = BodyAttackPhase.Windup; e.In.Windup01 = 1f;
        e.Step();
        e.S.BeginDeath(new Vector3(1, 0, 0));
        e.In.Alive = false; e.In.TimeSinceDeath = 0.3f;
        e.Step();
        var x = 0.3f / 0.6f; var fade = 1f - x * x * (3f - 2f * x);
        float at = 0.9f * fade, aS = 0.8f * fade, ac = 0.9f * 0.3f;
        var sum = at + aS + ac;
        Assert.True(sum > 1f);
        var cc = new Vector3(SrgbToLinear(0.3f), SrgbToLinear(0.3f), SrgbToLinear(0.3f));
        var wantDead = (at * ct + aS * cs + ac * cc) / sum;
        Assert.Equal(1f, e.S.Tint.Lean.W);
        Assert.True((new Vector3(e.S.Tint.Lean.X, e.S.Tint.Lean.Y, e.S.Tint.Lean.Z) - wantDead).Length() < 1e-4f, $"dead lean {e.S.Tint.Lean} vs {wantDead}");
    }

    /// <summary>[SYN] ScaleProductClamped: the live channels are clamped to [0.8, 1.25] per axis; Melt reaches y 0.35 and
    /// Shrink reaches 0, unclamped.</summary>
    [Fact]
    public void ScaleProductClamped()
    {
        var cfg = Config();
        cfg.Verbs["ooze_engulf"] = new StrikeParams { XZ = 0.40f, Y = -0.30f };   // a bulge past the clamp on its own
        var d = new Driver(Blob(), cfg);
        d.Step(2);
        var a = Attack("ooze_engulf");
        var clamps = 0; var maxAxis = 0f; var minAxis = 9f;
        d.S.Hit(new Vector3(1, 0, 0), 1f, true, Colors.White);
        d.Run(a, 0f, (ph, _) =>
        {
            clamps += d.S.Stats.ScaleClamps;
            var b = d.S.BodyLocal.Basis;
            foreach (var col in new[] { b.Column0, b.Column1, b.Column2 })
            {
                maxAxis = MathF.Max(maxAxis, col.Length()); minAxis = MathF.Min(minAxis, col.Length());
            }
        });
        Assert.True(clamps > 0, "a 1.40 bulge was never clamped");
        Assert.True(maxAxis <= 1.25f + 1e-4f && minAxis >= 0.8f - 1e-4f, $"live scale left [0.8, 1.25]: {minAxis}..{maxAxis}");

        foreach (var (verb, wantY, wantXZ) in new[] { (DeathVerb.Melt, 0.35f, 1.25f), (DeathVerb.Shrink, 0f, 0f) })
        {
            var b = Blob();
            b.Recipe.Death = verb;
            var m = new Driver(b, cfg);
            m.Step(2);
            m.S.BeginDeath(new Vector3(1, 0, 0));
            m.In.Alive = false;
            for (var i = 1; i <= 90; i++) { m.In.TimeSinceDeath = i * Dt; m.Step(); }
            var basis = m.S.BodyLocal.Basis;
            Assert.True(MathF.Abs(basis.Column1.Length() - wantY) < 1e-4f, $"{verb} y scale {basis.Column1.Length()}");
            Assert.True(MathF.Abs(basis.Column0.Length() - wantXZ) < 1e-4f, $"{verb} xz scale {basis.Column0.Length()}");
        }
    }

    /// <summary>[SYN] CoilScalesWithShortWindups: a 60 ms windup coils to 0.4 of a 150 ms one.</summary>
    [Fact]
    public void CoilScalesWithShortWindups()
    {
        var a = Attack("construct_sweep");
        float CoilAt(float ms)
        {
            var d = new Driver(Golem());
            d.Step(2);
            var y = float.NaN;
            d.Run(a, 0f, (ph, w) => { if (ph == BodyAttackPhase.Windup && w >= 1f) y = d.S.Channels.AttackY; }, windupMs: ms);
            return y;
        }
        var shortC = CoilAt(60f); var fullC = CoilAt(150f);
        Assert.True(fullC < -1e-4f);
        Assert.True(MathF.Abs(shortC / fullC - 0.4f) < 1e-4f, $"60 ms coils {shortC / fullC} of 150 ms");
    }

    /// <summary>[SYN] EaseIsNotAppliedTwice: with a non-linear-ease spec, an undriven stroke's k(u) equals u.</summary>
    [Fact]
    public void EaseIsNotAppliedTwice()
    {
        var a = Attack("construct_sweep");
        var primary = a.Plan.Strokes.First(s => s.Primary);
        Assert.False(primary.Drive.Active);
        var spec = a.Spec.Clone();
        spec.Ease = SweepEase.In;
        var d = new Driver(Golem());
        d.Step(2);
        var n = 0;
        d.Run(a, 0f, (ph, u) =>
        {
            if (ph != BodyAttackPhase.Active) return;
            Assert.True(MathF.Abs(d.S.CurrentK - u) < 1e-6f, $"k {d.S.CurrentK} at u {u}");
            n++;
        }, spec: spec);
        Assert.True(n > 3);
    }

    /// <summary>[SYN] EveryLodPosesEveryTickWhileAttacking.</summary>
    [Fact]
    public void EveryLodPosesEveryTickWhileAttacking()
    {
        foreach (var cam in new[] { 30f, 60f, 200f })
        {
            var d = new Driver(Wolf(), camera: cam);
            d.Step();
            var idleBefore = d.S.PosedTicks;
            d.Step(8);
            Assert.True(d.S.PosedTicks - idleBefore < 8, $"camera {cam}: an idle far body posed every tick");
            var a = Attack("beast_bite");
            var last = d.S.PosedTicks; var ticks = 0;
            d.Run(a, 0f, (ph, _) =>
            {
                if (ph == BodyAttackPhase.Idle) return;
                Assert.Equal(last + 1, d.S.PosedTicks);
                last = d.S.PosedTicks;
                ticks++;
            });
            Assert.True(ticks > 20, $"camera {cam}: {ticks} attack ticks");
        }
    }

    /// <summary>[SYN] LodNeverChangesMidAttack.</summary>
    [Fact]
    public void LodNeverChangesMidAttack()
    {
        var d = new Driver(Wolf(), camera: 5f);
        d.Step();
        var a = Attack("beast_bite");
        d.Run(a, 0f, (ph, _) =>
        {
            d.In.CameraDistance = 100f;
            if (ph != BodyAttackPhase.Idle) Assert.Equal(BodyLod.A0, d.S.Lod);
        });
        d.Step();
        Assert.Equal(BodyLod.Hidden, d.S.Lod);
    }

    /// <summary>[SYN] IkFiniteWhenUnreachableOrDegenerate.</summary>
    [Fact]
    public void IkFiniteWhenUnreachableOrDegenerate()
    {
        var j0 = P(0, 1); var j1 = P(0.1f, 0.5f); var j2 = P(0, 0.05f);
        var l1 = (j1 - j0).Length(); var l2 = (j2 - j1).Length();
        foreach (var target in new[] { j0, j0 + P(0, -(l1 + l2) * 10f), j0 + P(5f, 3f, -2f), j0 + P(1e-7f, 0, 0), P(0.1f, 0.5f) })
            foreach (var pole in new[] { P(1, 0), P(0, -1), Vector3.Zero })
            {
                var (r0, r1, dist) = BodyPoseMath.TwoBone(j0, target, pole, j0, j1, j2);
                foreach (var q in new[] { r0, r1 })
                    Assert.True(float.IsFinite(q.X) && float.IsFinite(q.Y) && float.IsFinite(q.Z) && float.IsFinite(q.W), $"IK not finite for {target}, pole {pole}");
                Assert.InRange(dist, MathF.Abs(l1 - l2), l1 + l2);
                // The end joint lands at A + ê·d when the target is reachable along ê (independent FK of the two rotations).
                var knee = j0 + new Basis(r0) * (j1 - j0);
                var end = knee + new Basis(r1) * (j2 - j1);
                Assert.True(float.IsFinite(end.X) && float.IsFinite(end.Y) && float.IsFinite(end.Z));
                if ((target - j0).Length() > 1e-3f)
                    Assert.True(MathF.Abs((end - j0).Length() - dist) < 1e-3f, $"end joint at {(end - j0).Length()} from the root, want {dist}");
            }
    }

    /// <summary>[SYN] SocketWorldMatchesIndependentFk within 1e-6: a second forward kinematics, written here, from the
    /// solver's local rotations and the rig's rest offsets.</summary>
    [Fact]
    public void SocketWorldMatchesIndependentFk()
    {
        var body = Golem();
        var d = new Driver(body);
        d.In.RootWorld = P(0.4f, 0.1f, -0.3f);
        d.Step(2);
        // 9.2's ground rule, in the rest pose: BASE on the ground although 5.11 lowers root by the crouch (the
        // wave-2 BodyLab finding; BASE rides root lifted by the crouch). A second body stands on its ground here,
        // because the one above floats 0.1 over the Driver's flat ground and its pelvis sinks toward its feet.
        // The body must be crouched for this to test anything.
        var g = new Driver(body);
        g.Step(2);
        Assert.True(g.Rig.Crouch > 0.01f, $"synthetic golem crouch {g.Rig.Crouch}");
        var baseY = g.S.SocketWorld(BodySocket.Base)!.Value.Y;
        Assert.True(MathF.Abs(baseY) <= 1e-3f, $"BASE at {baseY}, ground 0, crouch {g.Rig.Crouch}");
        var a = Attack("construct_smash");
        var checkedN = 0;
        d.Run(a, 60f, (ph, _) =>
        {
            var n = d.Rig.JointCount;
            var rot = new Basis[n]; var pos = new Vector3[n];
            rot[0] = Basis.Identity; pos[0] = Vector3.Zero;
            for (var j = 1; j < n; j++)
            {
                var p = d.Rig.Parents[j];
                pos[j] = pos[p] + rot[p] * (d.Rig.Pivots[j] - d.Rig.Pivots[p]);
                rot[j] = rot[p] * new Basis(d.S.LocalRotations[j]);
            }
            foreach (var s in body.Recipe.Sockets)
            {
                var j = s.Joint == "root" ? 0 : d.Rig.IndexOf(s.Joint);
                var lift = s.Socket == BodySocket.Base ? new Vector3(0f, d.Rig.Crouch, 0f) : Vector3.Zero;
                var local = pos[j] + rot[j] * (s.RestPoint * body.Recipe.Unit - d.Rig.Pivots[j] + lift);
                var want = d.In.RootWorld + d.S.BodyLocal * local;
                // BASE: the ground point under the posed root (owner decision 9), whatever lifts the body.
                if (s.Socket == BodySocket.Base) want = new Vector3(want.X, d.In.RootWorld.Y + d.In.GroundOffset, want.Z);
                var got = d.S.SocketWorld(s.Socket)!.Value;
                Assert.True((got - want).Length() < 1e-6f, $"{BodySockets.Name(s.Socket)}: {got} vs {want}");
                checkedN++;
            }
        });
        Assert.True(checkedN > 30);
        // A hovering body's HoverBob lifts the body and never BASE (storm_titan, the wave-5 gate): through two bob
        // periods BASE stays on the ground while the body's own height swings by the bob.
        var f = new Driver(Floater());
        var lo = float.PositiveInfinity; var hi = float.NegativeInfinity;
        for (var i = 0; i < 240; i++)
        {
            f.Step();
            lo = MathF.Min(lo, f.S.BodyLocal.Origin.Y); hi = MathF.Max(hi, f.S.BodyLocal.Origin.Y);
            var by = f.S.SocketWorld(BodySocket.Base)!.Value.Y;
            Assert.True(MathF.Abs(by - (f.In.RootWorld.Y + f.In.GroundOffset)) <= 1e-6f, $"tick {i}: BASE at {by}, the body at {f.S.BodyLocal.Origin.Y}");
        }
        Assert.True(hi - lo > 1e-3f, $"the floater never bobbed ({lo}..{hi}): nothing was tested");
        Assert.Null(d.S.SocketWorld(BodySocket.Tail));
        Assert.False(d.S.Publishes(BodySocket.Tail));
        Assert.True(d.S.Publishes(BodySocket.Apex));
    }

    /// <summary>[SYN] JawFollowsTheRigDriveExactly: beast_bite on a quadruped: jaw / open_max equals the normalised
    /// RigU.Gather(u, 1.4) = (1 − u)^1.4 at u ∈ {0, .25, .5, .75, 1}.</summary>
    [Fact]
    public void JawFollowsTheRigDriveExactly()
    {
        var a = Attack("beast_bite");
        var d = new Driver(Wolf(idle: IdleVerb.CorePulse));
        d.Step(2);
        var jaw = d.Rig.IndexOf("jaw.0");
        var want = new[] { 0f, 0.25f, 0.5f, 0.75f, 1f };
        var got = new Dictionary<float, float>();
        var spec = a.Spec.Clone(); spec.Ease = SweepEase.Linear;
        d.Run(a, 0f, (ph, u) =>
        {
            if (ph != BodyAttackPhase.Active) return;
            foreach (var w in want)
                if (MathF.Abs(u - w) < 1e-6f) got[w] = Mathf.RadToDeg(2f * MathF.Acos(Math.Clamp(MathF.Abs(d.S.LocalRotations[jaw].W), 0f, 1f))) / 35f;
        }, spec: spec, activeTicks: 4);
        foreach (var w in want)
        {
            Assert.True(got.ContainsKey(w), $"no tick at u {w}");
            var expect = MathF.Pow(1f - w, 1.4f);
            Assert.True(MathF.Abs(got[w] - expect) < 1e-3f, $"jaw at u {w}: {got[w]} of open, Gather gives {expect}");
        }
    }

    /// <summary>[SYN] SlamFistFollowsDescend: construct_slam on a heavy biped: the normalised fist height equals
    /// 1 − ŝ_lift(u) within 0.02, ŝ_lift the Descend drive 0.6·(1 − u²) normalised. The fist is the Aim target of
    /// 5.7.3 (the point the two-bone IK reaches for): the struck target sits 0.1 tiles above the ground at a full
    /// chain length out, which neither golem_stone's arm nor the biped heavy stance's can reach from the
    /// shoulder, so the posed wrist stops on the reach sphere (spec_errata); its descent is printed.</summary>
    [Fact]
    public void SlamFistFollowsDescend()
    {
        var a = Attack("construct_slam");
        var primary = a.Plan.Strokes.First(s => s.Primary);
        Assert.Equal(RigUFunc.Descend, primary.Drive.Func);
        var d = new Driver(Golem());
        d.Step(2);
        var wrist = d.Rig.IndexOf("arm.R.3");
        var spec = a.Spec.Clone(); spec.Ease = SweepEase.Linear;
        var ys = new List<(float U, float Target, float Wrist)>();
        d.Run(a, 0f, (ph, u) =>
        {
            if (ph != BodyAttackPhase.Active) return;
            Assert.Equal((BodySocket.HandR, StrikeStyle.Aim), d.S.Attack!.Value);
            ys.Add((u, d.S.LimbTargetBody.Y, d.JointWorld(wrist).Y));
        }, spec: spec, activeTicks: 20);
        var t0 = ys[0].Target; var t1 = ys[^1].Target;
        Assert.True(MathF.Abs(t1 - 0.1f) < 0.05f, $"the struck fist target is at {t1} tiles, not near 0.1");
        foreach (var (u, t, w) in ys)
        {
            var sLift = 1f - u * u;                    // Descend(u, h)/h = 1 − Shape(u, In) = 1 − u²
            var norm = (t0 - t) / (t0 - t1);
            _out.WriteLine($"u {u:0.00}: target descent {norm:0.000}, 1 − ŝ_lift {1f - sLift:0.000}, wrist y {w:0.000}");
            Assert.True(MathF.Abs(norm - (1f - sLift)) <= 0.02f, $"u {u}: fist descent {norm}, 1 − ŝ_lift {1f - sLift}");
        }
    }

    /// <summary>[SYN] WhipJointsUseTheRigLagLaw: p_j == Plan.MountParam(primary, u, s_j), s_j = (j/(n−1))^1.6.</summary>
    [Fact]
    public void WhipJointsUseTheRigLagLaw()
    {
        foreach (var key in new[] { "insect_sting", "aberration_lash" })
        {
            var a = Attack(key);
            var primary = a.Plan.Strokes.First(s => s.Primary);
            var d = new Driver(Wolf(idle: IdleVerb.CorePulse));
            d.Step(2);
            var n = 0;
            d.Run(a, 0f, (ph, u) =>
            {
                if (ph != BodyAttackPhase.Active) return;
                var p = d.S.LastWhipP;
                Assert.Equal(4, p.Count);
                for (var j = 0; j < 4; j++)
                {
                    var s = MathF.Pow(j / 3f, 1.6f);
                    Assert.Equal((float)a.Plan.MountParam(primary, u, s), p[j]);
                }
                n++;
            });
            Assert.True(n > 3);
            if (key == "aberration_lash") Assert.True(primary.LagSpan > 0f, "aberration_lash's primary carries no lag: the lag law is not exercised");
        }
    }

    /// <summary>[SYN] WhipClearsTheTorso: with lean disabled, no posed tail segment midpoint lies inside the non-tail MASS
    /// (an analytic box) through insect_sting and aberration_lash.</summary>
    [Fact]
    public void WhipClearsTheTorso()
    {
        var cfg = Config();
        cfg.StrikeStyles[StrikeStyle.WhipOver].Lean = 0f;
        cfg.Verbs["insect_sting"].Lean = 0f; cfg.Verbs["aberration_lash"].Lean = 0f;
        var body = Whipper();
        var box = new Aabb(WhipBoxMin * body.Recipe.Unit, (WhipBoxMax - WhipBoxMin) * body.Recipe.Unit);
        float Field(Vector3 p)
        {
            var c = box.Position + box.Size * 0.5f; var h = box.Size * 0.5f;
            var q = (p - c).Abs() - h;
            return MathF.Max(q.X, MathF.Max(q.Y, q.Z));
        }
        WhipClears(body, cfg, Field);
    }

    private void WhipClears(Body body, BodyConfig cfg, Func<Vector3, float> field)
    {
        foreach (var key in new[] { "insect_sting", "aberration_lash" })
        {
            var d = new Driver(body, cfg);
            d.Step(2);
            var a = Attack(key);
            // The whip is the chain the TAIL socket binds, the chain WhipOver drives (5.7.3; the solver's ChainOf(TAIL)):
            // a Tail bone on the SYN body, the stinger module's Stinger bone on dune_scorpion (2.8) and a Tendril bone
            // on entity_primordial (2.9). The first Tail-role chain is not it on the last two, and there is none on F16.
            var tailJoint = d.R.Sockets.Single(s => s.Socket == BodySocket.Tail).Joint;
            var tail = d.Rig.Chains[d.Rig.ChainOfJoint(d.Rig.IndexOf(tailJoint))];
            var fixes = 0; var n = 0;
            d.Run(a, 0f, (ph, _) =>
            {
                if (ph == BodyAttackPhase.Idle) return;
                Assert.Equal(StrikeStyle.WhipOver, d.S.Attack!.Value.Style);
                fixes += d.S.Stats.WhipClearanceFixes;
                for (var j = 0; j < tail.Joints.Length; j++)
                {
                    var p0 = d.S.JointGlobals[tail.Joints[j]].Origin;
                    var p1 = j + 1 < tail.Joints.Length ? d.S.JointGlobals[tail.Joints[j + 1]].Origin
                                                        : d.S.JointGlobals[tail.Joints[j]] * (tail.Tip - d.Rig.Pivots[tail.Joints[j]]);
                    var mid = (p0 + p1) * 0.5f;
                    Assert.True(field(mid) > 0f, $"{key} {ph}: tail segment {j} midpoint {mid} is inside the torso");
                    n++;
                }
            });
            _out.WriteLine($"{key}: {n} midpoints, {fixes} clearance fixes");
        }
    }

    /// <summary>[GATE] WhipClearsTheTorso through BodyMesher.MassField(…, excludeTail: true) on the same recipe with parts.</summary>
    [Fact, Trait(BodyTestGates.Trait, BodyTestGates.Gate)]
    public void WhipClearsTheTorsoAgainstTheMassField()
    {
        var cfg = Config();
        var (loaded, _, _) = BodyConfig.Load(Env.Root);
        Assert.NotNull(loaded);
        cfg.StrikeStyles[StrikeStyle.WhipOver].Lean = 0f;
        cfg.Verbs["insect_sting"].Lean = 0f; cfg.Verbs["aberration_lash"].Lean = 0f;
        var body = Whipper();
        var r = body.Recipe;
        var c = (WhipBoxMin + WhipBoxMax) * 0.5f; var h = (WhipBoxMax - WhipBoxMin) * 0.5f;
        BoneDef? ById(string id) => r.Bones.FirstOrDefault(b => b.Id == id);
        r.Palette = new Dictionary<string, SwatchDef>(StringComparer.Ordinal)
        {
            ["body"] = new("body", new Color(0.5f, 0.4f, 0.3f), MatClass.Matte, 0.86f, 0.2f, 0f, 0f, 0f),
        };
        r.BodySwatch = "body";
        r.Parts =
        [
            BodyRules.ToDef(new SlabSpec { Id = "torso", Swatch = "body", Rides = "spine.1", Center = c, Half = h, Bevel = 0.02f }, ById),
            BodyRules.ToDef(new LoftSpec { Id = "tail", Swatch = "body", Bone = "tail", Prof = [new(0f, 0.05f, 0.05f), new(1f, 0.02f, 0.02f)] }, ById),
        ];
        r.Hash = r.ComputeHash();
        // The mesher reads the shipped mesher and shading blocks; the pose reads this file's typed animation.
        var rest = BodyMesher.Build(r, loaded!, 0, null).Rest;
        var mass = BodyMesher.MassField(r, loaded!, excludeTail: true);
        WhipClears(new Body(r, rest), cfg, mass);
    }

    /// <summary>[LIB] WhipClearsTheTorso on dune_scorpion (F16) and entity_primordial.</summary>
    [Fact(Skip = BodyTestGates.LibrarySkip)]
    public void WhipClearsTheTorsoOnTheLibrary()
    {
        var (cfg, _, _) = BodyConfig.Load(Env.Root);
        Assert.NotNull(cfg);
        // Spec 9.1: "with lean disabled" - on every variant, as the SYN and GATE twins do. The field is the REST MASS,
        // and a lean turns the torso with the tail, so a leaned whip read against the unleaned torso proves nothing.
        cfg!.StrikeStyles[StrikeStyle.WhipOver].Lean = 0f;
        cfg.Verbs["insect_sting"].Lean = 0f; cfg.Verbs["aberration_lash"].Lean = 0f;
        var defs = new[] { BodyFixtures.Fixtures[15] };
        foreach (var def in defs.Append(BodyFixtures.Synthetic("aberration", 4, "entity_primordial")))
        {
            var r = BodyResolver.Resolve(def, cfg, Env.Rows);
            Assert.False(r.IsMiss, r.MissReason);
            var rest = BodyMesher.Build(r, cfg!, 0, null).Rest;
            WhipClears(new Body(r, rest), cfg!, BodyMesher.MassField(r, cfg!, excludeTail: true));
        }
    }

    // =========================================================================================================
    // 5.7.4: the substitution table
    // =========================================================================================================

    /// <summary>Spec 2.6's publication table, typed in: plan → (gait, published sockets).</summary>
    private static readonly (string Plan, GaitKind Gait, BodySocket[] Published)[] Plans =
    [
        ("quadruped", GaitKind.Quad, [BodySocket.Maw, BodySocket.LimbF, BodySocket.LimbR, BodySocket.Tail, BodySocket.Core, BodySocket.Base, BodySocket.Apex]),
        ("dragon", GaitKind.Quad, [BodySocket.Maw, BodySocket.LimbF, BodySocket.LimbR, BodySocket.Tail, BodySocket.Core, BodySocket.Base, BodySocket.Apex]),
        ("multipod6", GaitKind.Multipod6, [BodySocket.Maw, BodySocket.LimbF, BodySocket.LimbR, BodySocket.Core, BodySocket.Base, BodySocket.Apex]),
        ("multipod8", GaitKind.Multipod8, [BodySocket.Maw, BodySocket.LimbF, BodySocket.LimbR, BodySocket.Core, BodySocket.Base, BodySocket.Apex]),
        ("blob", GaitKind.Hop, [BodySocket.Maw, BodySocket.Core, BodySocket.Base, BodySocket.Apex]),
        ("biped", GaitKind.Biped, [BodySocket.Maw, BodySocket.HandR, BodySocket.HandL, BodySocket.LimbR, BodySocket.Core, BodySocket.Base, BodySocket.Apex]),
        ("serpent", GaitKind.Slither, [BodySocket.Maw, BodySocket.Tail, BodySocket.Core, BodySocket.Base, BodySocket.Apex]),
        ("floater", GaitKind.Hover, [BodySocket.Maw, BodySocket.Core, BodySocket.Base, BodySocket.Tail, BodySocket.Apex]),
    ];

    /// <summary>[SYN] SubstitutionTableIsTotal: every (plan × 37 rows) pair, the Miss rig and the None plan yield a
    /// non-None style, and a second pass changes no pair; the outcomes are recorded.</summary>
    [Fact]
    public void SubstitutionTableIsTotal()
    {
        var rows = AllRows().ToList();
        Assert.Equal(37, rows.Count);
        var outcomes = new SortedSet<string>(StringComparer.Ordinal);
        var cfg = Config();
        foreach (var (plan, gait, published) in Plans)
        {
            bool Pub(BodySocket s) => published.Contains(s);
            var cases = rows.Select(r => (r.Key, Prefs: r.SocketPrefs, r.Style, Miss: r.IsMiss)).ToList();
            cases.Add(("miss rig", [BodySocket.Core], StrikeStyle.None, true));
            foreach (var (cat, def) in cfg.Categories) cases.Add(($"none plan ({cat} defaultStrike)", def.DefaultStrike.Prefs, def.DefaultStrike.Style, false));
            foreach (var (key, prefs, style, miss) in cases)
            {
                var picked = BodySockets.Pick(prefs, Pub) ?? BodySocket.Core;
                var log = new List<string>();
                var (s1, st1) = BodyPoseSolver.Substitute(picked, style, miss, plan, gait, Pub, log);
                Assert.NotEqual(StrikeStyle.None, st1);
                Assert.True(Pub(s1), $"{plan} {key}: substituted to an unpublished socket {BodySockets.Name(s1)}");
                var again = new List<string>();
                var second = BodyPoseSolver.Substitute(s1, st1, miss, plan, gait, Pub, again);
                Assert.Equal((s1, st1), second);
                Assert.Empty(again);
                Assert.DoesNotContain(log, l => l.Contains("fixed point", StringComparison.Ordinal));
                // What the 5.7.4 table exists to guarantee, stated from its rows rather than recomputed through them.
                var what = $"{plan} {key}: [{BodySockets.Name(s1)}] {st1}";
                if (miss) Assert.True((s1, st1) == (BodySocket.Core, StrikeStyle.Brace), what);
                if (st1 == StrikeStyle.Bulge) Assert.True(plan == "blob", what);
                if (st1 is StrikeStyle.Aim or StrikeStyle.AimBoth or StrikeStyle.WhipOver or StrikeStyle.Spin)
                    Assert.True(s1 is not (BodySocket.Core or BodySocket.Base), what);
                if (s1 == BodySocket.Base) Assert.True(st1 is StrikeStyle.Stomp or StrikeStyle.Surge or StrikeStyle.Bulge, what);
                if (st1 == StrikeStyle.Stomp) Assert.True(gait != GaitKind.Hover, what);
                if (st1 is StrikeStyle.WhipOver or StrikeStyle.Spin) Assert.Equal(BodySocket.Tail, s1);
                if (st1 == StrikeStyle.AimBoth) Assert.True(Pub(BodySocket.HandL), what);
                if (plan == "blob") Assert.True(st1 is not (StrikeStyle.Aim or StrikeStyle.AimBoth), what);
                outcomes.Add($"[{BodySockets.Name(s1)}] {st1}");
            }
        }
        _out.WriteLine("outcomes: " + string.Join(", ", outcomes));
        foreach (var st in new[] { StrikeStyle.Aim, StrikeStyle.AimBoth, StrikeStyle.WhipOver, StrikeStyle.Spin, StrikeStyle.Stomp, StrikeStyle.Surge, StrikeStyle.Brace, StrikeStyle.Bulge })
            Assert.Contains(outcomes, o => o.EndsWith("] " + st, StringComparison.Ordinal));

        // The two spec-stated walks: an ooze verb's [BASE] Bulge on a serpent becomes Brace then Stomp; on a hovering
        // floater it goes on to Surge.
        Assert.Equal((BodySocket.Base, StrikeStyle.Stomp),
            BodyPoseSolver.Substitute(BodySocket.Base, StrikeStyle.Bulge, false, "serpent", GaitKind.Slither, _ => true, null));
        Assert.Equal((BodySocket.Base, StrikeStyle.Surge),
            BodyPoseSolver.Substitute(BodySocket.Base, StrikeStyle.Bulge, false, "floater", GaitKind.Hover, _ => true, null));
        Assert.Equal((BodySocket.Core, StrikeStyle.Brace),
            BodyPoseSolver.Substitute(BodySocket.Maw, StrikeStyle.Aim, true, "quadruped", GaitKind.Quad, _ => true, null));
    }

    /// <summary>[LIB] SubstitutionTableIsTotal over the loaded plans.</summary>
    [Fact(Skip = BodyTestGates.LibrarySkip)]
    public void SubstitutionTableIsTotalOnTheLoadedPlans()
    {
        var (cfg, _, _) = BodyConfig.Load(Env.Root);
        Assert.NotNull(cfg);
        var rows = AllRows().ToList();
        foreach (var (plan, def) in cfg!.Plans)
        {
            bool Pub(BodySocket s) => s == BodySocket.Apex || def.Sockets.ContainsKey(s);
            foreach (var row in rows)
            {
                var picked = BodySockets.Pick(row.SocketPrefs, Pub) ?? BodySocket.Core;
                var first = BodyPoseSolver.Substitute(picked, row.Style, row.IsMiss, plan, def.Gait, Pub, null);
                Assert.NotEqual(StrikeStyle.None, first.Style);
                Assert.Equal(first, BodyPoseSolver.Substitute(first.Socket, first.Style, row.IsMiss, plan, def.Gait, Pub, null));
            }
        }
    }

    // =========================================================================================================
    // [LIB] helpers: the shipped legged rows through the real pipeline
    // =========================================================================================================

    /// <summary>ShippedLegged with the speed PG_PLANTS walks each row at: SpeedNominal = the definition's speed x 2
    /// (ProvingGround.StartPlants, the same conversion every BODY input uses).</summary>
    private static IEnumerable<(BodyRecipe Recipe, BodyRig Rig, BodyConfig Cfg, float Speed)> ShippedLeggedAtPlantsSpeed()
    {
        var db = new EnemyDatabase();
        db.LoadFromFiles(Env.Root);
        foreach (var (recipe, rig, cfg) in ShippedLegged())
            yield return (recipe, rig, cfg, (float)(db.Enemies[recipe.EnemyId].Speed * 2.0));
    }

    private static IEnumerable<(BodyRecipe Recipe, BodyRig Rig, BodyConfig Cfg)> ShippedLegged()
    {
        var (cfg, _, _) = BodyConfig.Load(Env.Root);
        Assert.NotNull(cfg);
        var db = new EnemyDatabase();
        db.LoadFromFiles(Env.Root);
        foreach (var id in cfg!.Species.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            if (!db.Enemies.TryGetValue(id, out var def)) continue;
            var r = BodyResolver.Resolve(def, cfg, Env.Rows);
            if (r.IsMiss || !BodyRig.IsLeggedGait(r.Gait.Kind)) continue;
            var rest = BodyMesher.Build(r, cfg, 0, null).Rest;
            yield return (r, BodyRig.Build(r, rest, cfg), cfg);
        }
    }
}
