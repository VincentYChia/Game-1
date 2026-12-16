using Game1.Core.Combat;
using Game1.Core.Combat.Sweep;
using Godot;
using static Game1.Godot.BodyPoseMath;

namespace Game1.Godot;

// Engine-free (spec 2.2): Godot math types only, no GD.* call, no Node, no RNG, no clock - time arrives as
// PoseInput.Dt and seeds as StableSeed. D2: this solver owns every joint; no shader and no Tween poses a body.
// Presentation only (decision E, spec 12.1): it reads a PoseInput and writes nothing back to the simulation.

public enum BodyAiState { Idle, Wander, Patrol, Guard, Chase, Attack, Flee, Dead }   // AiState.Corpse maps to Dead (fact 8)
public enum BodyAttackPhase { Idle, Windup, Active, Recovery }
public enum BodyLod { A0, A1, A2, Hidden }
public enum SpawnReason { Streamed, Sandbox, Summon, Debug }

/// <summary>
/// One tick of sim truth for one body (spec 5.2), filled by CombatWorld's adapter. A dead enemy's fields are
/// masked by the adapter (Alive false, Phase Idle, Windup01 0, StrikeU NaN, Plan/Spec/Force null, every status
/// false), whatever the runtime still says: a corpse's sim fields freeze at their last live values (fact 8).
/// </summary>
public struct PoseInput
{
    public float Dt; public int Tick;                  // physics delta; physics tick counter
    public Vector3 RootWorld;                          // exactly the enemy root node position written this tick (x, H(x,y), y)
    public float GroundOffset;                         // HMesh(root) − H(root) (CreatureBody tile cache)
    public float CameraDistance;                       // tiles; +inf when no camera
    public float FacingDeg, AttackAngleDeg;            // EnemyRuntime.FacingAngle, AttackAnimAngle
    public BodyAiState Ai; public BodyAttackPhase Phase;
    public float Windup01;                             // LiveEnemy.TelegraphW if >= 0 else rt.WindupProgress
    public float PhaseTimerMs, WindupMs, ActiveMs, RecoveryMs;   // rt.AttackPhaseTimer / AttackWindupMs / AttackActiveMs / AttackRecoveryMs
    public float StrikeU;                              // StrikeInst.UNow this tick, already eased (fact 20); NaN when no carrier
    public RigPlan? Plan; public SweepSpec? Spec; public ForceProfile? Force;   // swept path only
    public bool Knockback;                             // rt.KnockbackDurationRemaining > 0 || LiveEnemy.KnockbackBeforeAi (sampled before UpdateAi)
    public bool Alive, Frozen, Stunned, Immobilized, Invisible, Phased;
    public float TimeSinceDeath;
    public Color StatusHue; public float StatusStrength; // strongest active status row hue (linear), its Remaining01
    public float SpeedNominal;                         // Definition.Speed * 2
    public float HpFrac;
    public PeopleInput? People;                        // people-layer: the player's and villagers' pose layers (people spec 5.7, D33); null for every enemy
}

/// <summary>
/// The per-instance pose solver (spec 5.2 to 5.12): integrators, facing, locomotion, the attack, hit, status
/// and death layers, the body transform and the tint ledger. SocketWorld is computed from the solver's own
/// arrays and never read back from a Skeleton3D, which Godot updates one tick late.
/// </summary>
public sealed partial class BodyPoseSolver
{
    // ---- construction-time facts -------------------------------------------------------------------------
    private readonly BodyRig _rig;
    private readonly BodyRecipe _r;
    private readonly BodyConfig _cfg;
    private readonly BodyConfig.AnimationBlock _a;
    private readonly float _phaseSeed;
    private readonly SpawnReason _reason;
    private readonly int _n;
    private readonly float _unit;
    private readonly float _vs;
    private readonly GaitKind _gait;
    private readonly BodyConfig.GaitTable _table;
    private readonly bool _legged;
    private readonly float _rTurn;

    private readonly Quaternion[] _rest;      // the crouched rest pose (5.1 restPose); identity off the legs
    private readonly Quaternion[] _local;     // this tick's locals
    private readonly Quaternion[] _prev;      // the last posed tick's locals (JointsChangedThisTick)
    private readonly Quaternion[] _snap;      // the locals at BeginDeath (5.10: everything before death blends out)
    private readonly Quaternion[] _base;      // scratch: the non-attack composition (rest, gait, idle)
    private readonly Transform3D[] _global;
    private readonly bool[] _owned;           // joints the attack layer owns this tick (5.7.2)

    private readonly Dictionary<BodySocket, (int Joint, Vector3 Local)> _sockets = new();
    private readonly int[] _mawChain = [];
    private readonly Vector3 _mawRest;        // tiles, joint space
    private readonly float _mawL;
    private readonly int[] _jawJoints;
    private readonly int[] _spineJoints;
    private readonly List<int> _tailChains = new(), _writheChains = new(), _armChains = new(), _antennaChains = new(),
                               _mandibleChains = new(), _headChains = new(), _neckChains = new();
    private readonly LegState[] _legs;
    private readonly int[] _legOfChain;
    private readonly List<string> _notices = new();

    // ---- per-instance state ----------------------------------------------------------------------------
    private bool _init;
    private Vector3 _lastRoot;
    private Vector3 _rootNow;
    private float _groundNow;   // RootWorld.y + GroundOffset: the drawn ground (HMesh) under the root this tick
    private float _pendingDt;
    private float _vS;                       // smoothed speed v_s (5.4)
    private float _h;                        // motion heading, sim degrees
    private float _psi;                      // rendered yaw, sim degrees, continuous (never wrapped)
    private float _dPsi;                     // this tick's yaw change, degrees (Wobble excluded)
    private float _clock;                    // body clock c (5.4)
    private double _phi;                     // gait phase φ (5.4), unwrapped
    private float _dPhi;                     // this posed tick's Δφ (5.4): the rate 5.6's airborne cap predicts with
    private float _dist;                     // accumulated locomotion distance (hop, slither, hover dangle)
    private double _hop;                     // hop phase, unwrapped (5.6 Hop)
    private float _settleT;
    private bool _wasKnock;
    private bool _plantsInit;
    private float _latStride, _latDuty;
    private bool _latTrot;
    private bool _selTrot;                   // the Quad table the hysteresis currently selects; latched into _latTrot at a wrap
    private bool _latchedThisTick;
    private BodyLod _lod = BodyLod.A0;
    private bool _lodInit;
    private float _timeAlive;
    private Vector2 _skid;

    // attack
    private bool _attackActive;
    private (BodySocket Socket, StrikeStyle Style)? _attack;
    private BodyConfig.StrikeParams _params = new();
    private readonly List<string> _ignored = new();
    private readonly List<string> _subs = new();
    private int _attackChain = -1, _attackChain2 = -1, _stompLeg = -1;
    private bool _landed;
    private float _landT = -1f;
    private (float Y, float XZ) _landSquash = (1f, 1f);
    private float _lastW;                    // the windup w last seen alive (telegraph lean fade at death)

    // hit
    private float _hitT = 1e9f, _hitDmg; private bool _hitCrit; private Vector3 _hitDirWorld, _hitDir3;
    private float _flashT = 1e9f, _flashMs; private Color _flashHue = Colors.White;
    private float _sting;
    private float _shiverT = 1e9f;

    // death
    private bool _dead;
    private float _deathT;
    private Vector3 _kb;
    private float _psiDeath;
    private BodyCh _chSnap;
    private Color _lastStatusHue; private float _lastStatusStrength;
    private float _deathLift;

    // outputs
    private Transform3D _bodyLocal = Transform3D.Identity;
    private TintState _tint;
    private bool _hidden;
    private bool _dither;
    private int _changed;
    private readonly LocomotionStats _stats = new();
    private BodyCh _ch;                       // this tick's live body channels (5.11)
    private float _wobble;

    /// <summary>
    /// A body's per-instance solver (spec 5.2). <paramref name="phaseSeed"/> is 4.2's instance phase: the body
    /// clock starts at phaseSeed·10 s and the gait phase is offset by phaseSeed.
    /// </summary>
    public BodyPoseSolver(BodyRig rig, BodyRecipe recipe, BodyConfig cfg, float phaseSeed, SpawnReason reason)
    {
        _rig = rig ?? throw new ArgumentNullException(nameof(rig));
        _r = recipe ?? throw new ArgumentNullException(nameof(recipe));
        _cfg = cfg ?? throw new ArgumentNullException(nameof(cfg));
        _a = cfg.Animation;
        _phaseSeed = float.IsFinite(phaseSeed) ? phaseSeed : 0f;
        _reason = reason;
        _n = rig.JointCount;
        _unit = recipe.Unit;
        _vs = recipe.VisualSize;
        _gait = recipe.Gait.Kind;
        _table = _a.Gaits.TryGetValue(_gait, out var gt) ? gt : new BodyConfig.GaitTable();

        _rest = new Quaternion[_n];
        _local = new Quaternion[_n];
        _prev = new Quaternion[_n];
        _snap = new Quaternion[_n];
        _base = new Quaternion[_n];
        _global = new Transform3D[_n];
        _owned = new bool[_n];
        for (var i = 0; i < _n; i++) _rest[i] = _local[i] = _prev[i] = _snap[i] = _base[i] = Id;

        // Sockets (6.1, 6.2): each rides its joint at its rest point; APEX rides root at the rest apex.
        // BASE is the one socket 9.2 holds to the ground (|y - groundAt| <= 1e-3 in the rest pose), and 5.11 lowers
        // the whole body, root joint included, by the rest crouch. Every row binds BASE to root at the origin, so
        // without the lift below it sat exactly one crouch under the ground (golem_stone -0.049, wolf_grey -0.054
        // tiles, found by the wave-2 BodyLab ground check). The lift is BASE's alone: APEX is meant to drop with
        // the body (6.1 prints ApexY - crouch), and a part riding root drops with it too, so a general
        // root-socket rule would pull any other root-bound socket off its part. Feet need nothing: the IK keeps
        // them at footRest. Crouch is 0 on the MISS body and every unlegged plan.
        foreach (var s in recipe.Sockets)
        {
            var j = s.Joint == BodyRules.RootJoint ? 0 : rig.IndexOf(s.Joint);
            if (j < 0) { _notices.Add($"[body] {recipe.EnemyId}: socket {BodySockets.Name(s.Socket)} rides unknown joint '{s.Joint}'"); continue; }
            var lift = s.Socket == BodySocket.Base ? new Vector3(0f, rig.Crouch, 0f) : Vector3.Zero;
            _sockets[s.Socket] = (j, s.RestPoint * _unit - rig.Pivots[j] + lift);
        }
        if (!_sockets.ContainsKey(BodySocket.Apex))
            _sockets[BodySocket.Apex] = (0, new Vector3(0f, rig.Rest.ApexY, 0f));

        // Role groups the idle, status and death layers address (5.4a, 5.9, 5.10).
        var spine = new List<int>();
        var jaws = new List<int>();
        for (var c = 0; c < rig.Chains.Count; c++)
        {
            var ch = rig.Chains[c];
            switch (ch.Role)
            {
                case BoneRole.Spine: spine.AddRange(ch.Joints); break;
                case BoneRole.Tail: _tailChains.Add(c); break;
                case BoneRole.Tendril: case BoneRole.Tentacle: _writheChains.Add(c); break;
                case BoneRole.Arm: _armChains.Add(c); break;
                case BoneRole.Antenna: _antennaChains.Add(c); break;
                case BoneRole.Mandible: _mandibleChains.Add(c); jaws.AddRange(ch.Joints); break;
                case BoneRole.Jaw: jaws.AddRange(ch.Joints); break;
                case BoneRole.Head: _headChains.Add(c); break;
                case BoneRole.Neck: _neckChains.Add(c); break;
            }
        }
        _spineJoints = spine.ToArray();
        _jawJoints = jaws.ToArray();

        // The MAW chain (5.7.3): from the joint MAW rides up its parents to, and excluding, the first
        // Spine-role joint or root; a MAW riding a Spine joint is that joint alone.
        if (_sockets.TryGetValue(BodySocket.Maw, out var maw) && maw.Joint > 0)
        {
            var chain = new List<int>();
            if (IsSpine(maw.Joint)) chain.Add(maw.Joint);
            else
                for (var j = maw.Joint; j > 0 && !IsSpine(j); j = rig.Parents[j]) chain.Insert(0, j);
            _mawChain = chain.ToArray();
            _mawRest = maw.Local + rig.Pivots[maw.Joint];
            var len = 0f;
            for (var i = 0; i + 1 < _mawChain.Length; i++) len += (rig.Pivots[_mawChain[i + 1]] - rig.Pivots[_mawChain[i]]).Length();
            len += (_mawRest - rig.Pivots[_mawChain[^1]]).Length();
            _mawL = MathF.Max(len, 1e-4f);
        }

        _legs = new LegState[rig.Legs.Count];
        _legOfChain = Enumerable.Repeat(-1, rig.Chains.Count).ToArray();
        for (var i = 0; i < _legs.Length; i++)
        {
            var l = rig.Legs[i];
            _legs[i] = new LegState(l, l.FootRest.Z < 0f ? -1f : 1f,
                                    (rig.Pivots[l.Ankle] - (rig.Pivots[l.Hip] - new Vector3(0f, rig.Crouch, 0f))).Length());
            _legOfChain[l.Chain] = i;
            _rTurn = MathF.Max(_rTurn, MathF.Sqrt(l.FootRest.X * l.FootRest.X + l.FootRest.Z * l.FootRest.Z));
        }
        _legged = BodyRig.IsLeggedGait(_gait) && _legs.Length > 0;

        // restPose (5.1): the body stands in its crouch, knees bent by the IK to keep the feet at footRest.
        for (var i = 0; i < _n; i++) _global[i] = Transform3D.Identity;
        rig.Fk(_rest, _global);
        if (_legged)
            foreach (var leg in _legs)
            {
                var up = new Vector3(0f, rig.Crouch, 0f);
                SolveLegIk(_rest, leg, leg.Leg.FootRest + up, Id, clamp: false);
            }
        Array.Copy(_rest, _local, _n);
        Array.Copy(_rest, _prev, _n);
        rig.Fk(_local, _global);
        foreach (var leg in _legs) leg.KneeAxis = KneeAxisOf(leg);

        _latStride = recipe.Gait.Stride; _latDuty = recipe.Gait.Duty; _latTrot = false;
        _clock = _phaseSeed * 10f;
    }

    private bool IsSpine(int joint)
    {
        var c = _rig.ChainOfJoint(joint);
        return c >= 0 && _rig.Chains[c].Role == BoneRole.Spine;
    }

    // =========================================================================================================
    // Public surface (spec 5.2)
    // =========================================================================================================

    public ReadOnlySpan<Quaternion> LocalRotations => _local;

    /// <summary>Body space, this tick.</summary>
    public ReadOnlySpan<Transform3D> JointGlobals => _global;

    /// <summary>Relative to the enemy root node (spec 5.11).</summary>
    public Transform3D BodyLocal => _bodyLocal;

    /// <summary>lean, flash, rim, state, fx (spec 5.12). fx.w, spec 5.12's "Recipe.Rim", is the rim the LOD0
    /// build used, <c>rig.Rest.Rim</c>: Recipe.Rim is only the resolver's input and is NaN whenever the mesher
    /// decided the rim (see BodyRecipe and BodyRestGeometry).</summary>
    public TintState Tint => _tint;

    public BodyLod Lod => _lod;
    public bool Hidden => _hidden;
    public bool UseDither => _dither;

    /// <summary>The socket and style resolved for the current attack (spec 5.7.1); null between attacks.</summary>
    public (BodySocket Socket, StrikeStyle Style)? Attack => _attack;

    /// <summary>RootWorld + BodyLocal * JointGlobal[j] * local; also after death (the posed corpse). Null for a
    /// socket this body does not publish (spec 6.6).</summary>
    public Vector3? SocketWorld(BodySocket s)
    {
        if (!_sockets.TryGetValue(s, out var b)) return null;
        var w = _rootNow + _bodyLocal * (_global[b.Joint] * b.Local);
        // BASE is the ground point under the root (owner decision 9): x and z follow the posed root, the height is
        // the drawn ground under the root this tick. The body's vertical channels (the HoverBob idle, the Hop gait,
        // a Stomp or Surge lift, the pelvis) raise the body, never the ground under it: riding them, a hovering
        // storm_titan's BASE bobbed 0.004-0.084 tiles off the ground against 9.2's 1e-3 (wave-5 gate).
        return s == BodySocket.Base ? new Vector3(w.X, _groundNow, w.Z) : w;
    }

    /// <summary>Plan-level publication, fixed for the body's life (D46).</summary>
    public bool Publishes(BodySocket s) => _sockets.ContainsKey(s);

    /// <summary>5.8: a weapon or skill hit. <paramref name="dirWorld"/> points away from the attacker.</summary>
    public void Hit(Vector3 dirWorld, float dmgFrac, bool crit, Color hue)
    {
        if (_dead) return;
        // 5.11 carries the offset's vertical part (hitOffset.y in the first translation) as well as its xz, so the
        // offset keeps the full direction: a contact normal or enemyPos − playerPos between an HMesh player and an
        // H enemy is rarely level. The squash axis and the spine flinch are horizontal (a body-level xz channel
        // and a rotation "away from the hit" about a vertical-plane axis).
        var h = new Vector3(dirWorld.X, 0f, dirWorld.Z);
        _hitDirWorld = h.LengthSquared() > 1e-12f ? h.Normalized() : Vector3.Zero;
        _hitDir3 = dirWorld.IsFinite() && dirWorld.LengthSquared() > 1e-12f ? dirWorld.Normalized() : Vector3.Zero;
        _hitDmg = float.IsFinite(dmgFrac) ? Math.Clamp(dmgFrac, 0f, 1f) : 0f;
        _hitCrit = crit;
        _hitT = 0f;
        _flashT = 0f;
        _flashMs = crit ? _a.Hit.CritFlashMs : _a.Hit.FlashMs;
        _flashHue = hue;
        _sting = (crit ? _a.Hit.CritStingMs : _a.Hit.StingMs) / 1000f;
    }

    /// <summary>5.8: a damage-over-time tick - a status-hue flash and a spine shiver, no offset.</summary>
    public void DotTick(Color hue)
    {
        if (_dead) return;
        _flashT = 0f;
        _flashMs = _a.Hit.DotFlashMs;
        _flashHue = hue;
        _shiverT = 0f;
    }

    /// <summary>5.10: called once at the IsAlive edge with killer − body.</summary>
    public void BeginDeath(Vector3 killerDirWorld)
    {
        if (_dead) return;
        _dead = true;
        _deathT = 0f;
        _psiDeath = _psi;
        // kb: the horizontal direction toward the killer in body space, normalised; the fall is −kb.
        var h = new Vector3(killerDirWorld.X, 0f, killerDirWorld.Z);
        var body = Rot(Inv(YawQ(_psi)), h);
        _kb = body.LengthSquared() > 1e-12f ? body.Normalized() : Vector3.Zero;
        Array.Copy(_local, _snap, _n);
        _chSnap = _ch;
        foreach (var leg in _legs) leg.Mode = FootMode.Released;
        _attack = null;
        _attackActive = false;
    }

    public int JointsChangedThisTick => _changed;

    /// <summary>This tick's locomotion statistics (posed-foot slide and counters, spec 5.6); BODY_VERBOSE aggregates them.</summary>
    public LocomotionStats Stats => _stats;

    // =========================================================================================================
    // The tick (spec 5.3 step 8: BodyPass)
    // =========================================================================================================

    /// <summary>One posed (or skipped, by LOD) tick. <paramref name="groundAt"/> is the HMesh sampler (x, z) to height.</summary>
    public void Solve(in PoseInput input, Func<double, double, float>? groundAt)
    {
        _stats.SlideMean = _stats.SlideMax = _stats.Under = 0f;
        _stats.ForcedSlides = _stats.CatchUpSteps = _stats.WhipClearanceFixes = _stats.ScaleClamps = 0;
        _changed = 0;
        _latchedThisTick = false;
        if (_hidden) return;

        var dtIn = float.IsFinite(input.Dt) && input.Dt > 0f ? input.Dt : 0f;
        if (!_init)
        {
            _init = true;
            _lastRoot = input.RootWorld;
            _psi = input.Phase != BodyAttackPhase.Idle ? input.AttackAngleDeg : input.FacingDeg;
            if (!float.IsFinite(_psi)) _psi = 0f;
            _h = _psi;
            _lod = RawLod(input.CameraDistance);
            _lodInit = true;
        }
        if (!input.Alive && !_dead) BeginDeath(Vector3.Zero);
        // The body node sits under the root node, which the sim moves every tick; a tick LOD skips keeps its pose
        // RELATIVE to the root, so a socket read then is still at this tick's root (6.4).
        _rootNow = input.RootWorld;
        _groundNow = input.RootWorld.Y + input.GroundOffset;

        // A dead body reads no stale sim (5.2, fact 8): whatever the adapter sent, a corpse is not attacking.
        var phase = _dead ? BodyAttackPhase.Idle : input.Phase;
        var attacking = phase != BodyAttackPhase.Idle || _attackActive;
        // D28: LOD is a pure function of camera distance, frozen only through windup, active and recovery. A corpse
        // is in none of them (its Phase reads Idle), so it keeps following the camera: at A1 it poses every second
        // tick, at A2 only its node transform moves, and Hidden stops ticking (8). Its fall is timed by
        // TimeSinceDeath, so a skipped tick loses nothing.
        UpdateLod(input.CameraDistance, attacking);

        _pendingDt += dtIn;
        if (!IsPosedTick(input.Tick, phase))
        {
            // A skipped tick keeps the last pose. The root node moves under it, which is why the body transform
            // is relative to the root and the integrators take the summed Dt on the next posed tick (5.4).
            return;
        }
        var dt = _pendingDt;
        _pendingDt = 0f;
        var tick = new Tick(input, groundAt, dt, phase);
        _posedTicks++;

        _timeAlive += dt;
        // TimeSinceDeath is the sim's own clock (5.10); a caller that does not fill it still gets a corpse that
        // falls, on the summed posed Dt.
        if (_dead) _deathT = float.IsFinite(input.TimeSinceDeath) && input.TimeSinceDeath > 0f ? input.TimeSinceDeath : _deathT + dt;
        _deathLift = 0f;

        Integrate(ref tick);
        ResolveAttack(ref tick);
        Face(ref tick);
        AdvanceTimers(dt);
        Locomote(ref tick);

        // Body channels, then the body transform, then the joints that need it (the IK targets and the aim are
        // converted through BodyLocal), then the ground clamp of a corpse.
        ComposeChannels(ref tick);
        _bodyLocal = ComposeBodyLocal(ref tick, countClamps: true);
        LimitLean(ref tick);

        var bonesFrozen = _lod == BodyLod.A2 && !attacking;
        if (!bonesFrozen) ComposeJoints(ref tick);
        // The ground clamp lifts the node (5.10), so it runs at A2 as well, on the bones as they were last posed.
        if (_dead) GroundClamp(ref tick);
        Measure(ref tick, bonesFrozen);
        ComposeTint(ref tick);

        for (var j = 0; j < _n; j++)
        {
            if (_local[j] != _prev[j]) _changed++;
            _prev[j] = _local[j];
        }
        _lastRoot = input.RootWorld;
        _wasKnock = tick.Knock;
        if (!_dead)
        {
            _lastW = phase == BodyAttackPhase.Windup ? Math.Clamp(input.Windup01, 0f, 1f) : 0f;
            _lastStatusStrength = input.StatusStrength;
            _lastStatusHue = input.StatusHue;
        }
    }

    /// <summary>Everything one posed tick shares between its stages.</summary>
    private struct Tick
    {
        public PoseInput In;
        public Func<double, double, float>? Ground;
        public float Dt;
        public BodyAttackPhase Phase;
        public Vector2 D, DLoco;
        public bool Knock;
        public float M;                         // this tick's foot travel |d_loco| + |Δψ|·r_turn (5.4)
        public float U, W, R, K, SHat, SLift, CoilB;
        public bool HasPlan, HasDrive, Clamped;
        public Tick(in PoseInput input, Func<double, double, float>? ground, float dt, BodyAttackPhase phase)
        {
            In = input; Ground = ground; Dt = dt; Phase = phase;
            D = DLoco = Vector2.Zero; Knock = false; M = 0f;
            U = W = R = K = SHat = SLift = CoilB = 0f; HasPlan = HasDrive = Clamped = false;
        }
        public float DtSafe => MathF.Max(Dt, 1e-6f);
        public float GroundAt(float x, float z, float fallback)
        {
            if (Ground is null) return fallback;
            var g = Ground(x, z);
            return float.IsFinite(g) ? g : fallback;
        }
    }

    // =========================================================================================================
    // LOD (spec 5.6, 8, D28)
    // =========================================================================================================

    private float[] LodThresholds()
    {
        var l = _a.Lod;
        var k = _vs >= 3f ? l.BossScale : 1f;
        return [l.A0Tiles * k, l.A1Tiles, l.A2Tiles];
    }

    private BodyLod RawLod(float d)
    {
        if (!float.IsFinite(d)) return float.IsNaN(d) ? BodyLod.A0 : BodyLod.Hidden;
        var t = LodThresholds();
        return d <= t[0] ? BodyLod.A0 : d <= t[1] ? BodyLod.A1 : d <= t[2] ? BodyLod.A2 : BodyLod.Hidden;
    }

    private void UpdateLod(float d, bool attacking)
    {
        // D28: never inside windup, active or recovery; ±hysteresis around each threshold.
        if (!_lodInit) { _lod = RawLod(d); _lodInit = true; return; }
        if (attacking) return;
        if (float.IsNaN(d)) return;
        var t = LodThresholds();
        var h = _a.Lod.Hysteresis;
        var cur = (int)_lod;
        while (cur < 3 && d > t[cur] * (1f + h)) cur++;
        while (cur > 0 && d < t[cur - 1] * (1f - h)) cur--;
        if ((BodyLod)cur == BodyLod.A0 && _lod != BodyLod.A0) _plantsInit = false;   // world plants restart at home
        _lod = (BodyLod)cur;
    }

    private bool IsPosedTick(int tick, BodyAttackPhase phase)
    {
        // 5.6: every LOD poses every tick while Phase ≠ Idle, so a socket read is always this tick's (6.7).
        if (phase != BodyAttackPhase.Idle || _attackActive) return true;
        var stagger = tick + (int)(_phaseSeed * 997f);
        return _lod switch
        {
            BodyLod.A0 => true,
            BodyLod.A1 => Mod(stagger, Math.Max(1, _a.Lod.A1Every)) == 0,
            BodyLod.A2 => Mod(stagger, Math.Max(1, _a.Lod.A2Every)) == 0,
            _ => false,
        };
    }

    private static int Mod(int a, int n) => ((a % n) + n) % n;

    // =========================================================================================================
    // Integrators (spec 5.4)
    // =========================================================================================================

    private void Integrate(ref Tick t)
    {
        var root = t.In.RootWorld;
        var d = new Vector2(root.X - _lastRoot.X, root.Z - _lastRoot.Z);
        if (!d.IsFinite()) d = Vector2.Zero;
        if (d.Length() > _a.Feet.ResetJump)
        {
            // 5.4: a teleport resets the gait state and plants, and is not travel.
            ResetGait();
            d = Vector2.Zero;
        }
        t.D = d;
        t.Knock = t.In.Knockback && !_dead;
        t.DLoco = t.Knock || _dead ? Vector2.Zero : d;
        _skid = t.Knock ? d : Vector2.Zero;

        var tau = MathF.Max(_a.Heading.Tau, 1e-4f);
        var gain = 1f - MathF.Exp(-t.Dt / tau);
        var v = t.DLoco.Length() / t.DtSafe;
        _vS += (v - _vS) * gain;
        if (t.DLoco.Length() > 1e-4f)
        {
            // Sim degrees: world X is sim x and world Z is sim y (fact 10), so atan2(z, x).
            var target = Mathf.RadToDeg(MathF.Atan2(t.DLoco.Y, t.DLoco.X));
            _h += Shortest(target - _h) * gain;
        }
        // The body clock drives idle and the secondary sway only; freeze, stun and a STING hold it (D14).
        // A dead body reads no status (D14, fact 8), even if an adapter forgot to mask it.
        var rate = !_dead && (t.In.Frozen || t.In.Stunned) || _sting > 0f ? 0f : 1f;
        _clock += t.Dt * rate;
    }

    /// <summary>
    /// 5.4's reset on a jump larger than feet.resetJump: "the gait state and plants", not the plants alone. A body
    /// that kept φ, the latched table, a half-finished swing or catch-up step, a pending forced step or the settle
    /// clock across a teleport would finish, at the new place, a stride it began at the old one. So φ, the hop
    /// phase and the locomotion distance restart at 0 (the hop lands), the table re-latches from walk (the first
    /// cycle after a start, 5.6), the settle clock clears, and every foot not driving an attack is back in stance
    /// with no pending step; the A0 plants re-seat at their homes on this tick. The posed-foot slide skips the
    /// jump itself (HasPosed), because the teleport is not a foot sliding.
    /// </summary>
    private void ResetGait()
    {
        _phi = 0.0;
        _hop = 0.0;
        _dist = 0f;
        _settleT = 0f;
        _latStride = _r.Gait.Stride; _latDuty = _r.Gait.Duty; _latTrot = false; _selTrot = false;
        _plantsInit = false;
        foreach (var leg in _legs)
        {
            if (leg.Mode != FootMode.Released) leg.Mode = FootMode.Stance;
            leg.ForceStep = false;
            leg.SwingDue = leg.SwingLate = false;
            leg.OverCap = false;
            leg.StepT = 0f;
            leg.HasPosed = false;
        }
    }

    /// <summary>The shortest signed arc in degrees, in (−180, 180]; an exact half turn goes +ψ, toward the
    /// body's right (5.5 ties), so Chase-to-Flee reversals always turn the same way.</summary>
    internal static float Shortest(float deg)
    {
        if (!float.IsFinite(deg)) return 0f;
        var r = deg % 360f;
        if (r > 180f) r -= 360f;
        if (r <= -180f) r += 360f;
        if (MathF.Abs(r + 180f) < 1e-6f || MathF.Abs(r - 180f) < 1e-6f) r = 180f;
        return r;
    }

    // =========================================================================================================
    // Attack resolution and progress (spec 5.7.1, 5.7.2, 5.7.4)
    // =========================================================================================================

    private void ResolveAttack(ref Tick t)
    {
        if (_dead) return;
        if (t.Phase != BodyAttackPhase.Idle && !_attackActive)
        {
            _attackActive = true;
            _ignored.Clear();
            _subs.Clear();
            _landed = false;
            var plan = t.In.Plan;
            BodySocket[] prefs;
            StrikeStyle style;
            if (_r.IsMiss || plan is { IsMiss: true })
            {
                // What was asked for, so the substitution table's first row prints the [CORE] Brace it becomes (5.7.1).
                prefs = plan is { SocketPrefs.Length: > 0 } ? plan.SocketPrefs : [BodySocket.Core];
                style = plan?.Style ?? StrikeStyle.None;
            }
            else if (plan is not null && !plan.IsNone)
            {
                prefs = plan.SocketPrefs;
                style = plan.Style;
            }
            else if (_cfg.Categories.TryGetValue(_r.Category, out var cat))
            {
                prefs = cat.DefaultStrike.Prefs;
                style = cat.DefaultStrike.Style;
            }
            else
            {
                prefs = [BodySocket.Core];
                style = StrikeStyle.Brace;
                _subs.Add($"no category '{_r.Category}' defaultStrike: [CORE] Brace");
            }
            var picked = BodySockets.Pick(prefs, Publishes);
            if (picked is null)
            {
                _subs.Add($"no preferred socket published of [{string.Join(", ", prefs.Select(BodySockets.Name))}]: CORE");
                picked = BodySocket.Core;
            }
            var (sock, st) = Substitute(picked.Value, style, _r.IsMiss || plan is { IsMiss: true }, _r.Plan, _gait,
                                        Publishes, _subs);
            _attack = (sock, st);
            var verb = plan is null || plan.IsNone || plan.IsMiss || _r.IsMiss ? null
                     : _cfg.Verbs.TryGetValue(plan.Key, out var v) ? v : null;
            _params = _cfg.StrikeStyles.TryGetValue(st, out var sp) ? sp.MergedWith(verb, _ignored) : new BodyConfig.StrikeParams();
            BindAttackChains(sock, st);
        }
        else if (t.Phase == BodyAttackPhase.Idle && _attackActive)
        {
            // 5.6: legs that drove the attack take a catch-up step home when Phase returns to Idle, from where
            // the attack left them.
            _attackActive = false;
            _attack = null;
            foreach (var leg in _legs)
                if (leg.Mode == FootMode.Released)
                {
                    leg.Mode = FootMode.Stance;
                    leg.Plant = leg.HasPosed ? leg.Posed : Home(t, leg);
                    leg.ForceStep = true;
                }
            _attackChain = _attackChain2 = _stompLeg = -1;
        }

        Progress(ref t);
    }

    /// <summary>
    /// Spec 5.7.4's substitution table, applied in its order and repeated until no row changes the pair. The
    /// order makes one pass reach the fixed point (the Bulge row runs before the BASE row); a pair still
    /// changing after 3 passes is a table defect and falls back to [CORE] Brace with a counted line.
    /// </summary>
    internal static (BodySocket Socket, StrikeStyle Style) Substitute(BodySocket socket, StrikeStyle style, bool miss,
        string plan, GaitKind gait, Func<BodySocket, bool> publishes, List<string>? log)
    {
        for (var pass = 0; pass < 3; pass++)
        {
            var before = (socket, style);
            if (miss && (socket, style) != (BodySocket.Core, StrikeStyle.Brace))
                Say("the MISS body or a miss plan", BodySocket.Core, StrikeStyle.Brace);
            if (style == StrikeStyle.Bulge && plan != "blob") Say("Bulge off a blob", socket, StrikeStyle.Brace);
            if (socket == BodySocket.Core && style is StrikeStyle.Aim or StrikeStyle.AimBoth or StrikeStyle.WhipOver or StrikeStyle.Spin)
                Say("CORE cannot aim, whip or spin", socket, StrikeStyle.Brace);
            if (socket == BodySocket.Base && style is StrikeStyle.Aim or StrikeStyle.AimBoth or StrikeStyle.WhipOver or StrikeStyle.Spin or StrikeStyle.Brace)
                Say("BASE", socket, StrikeStyle.Stomp);
            if (style == StrikeStyle.Stomp && gait == GaitKind.Hover) Say("Stomp while hovering", socket, StrikeStyle.Surge);
            if (style is StrikeStyle.WhipOver or StrikeStyle.Spin && socket != BodySocket.Tail) Say("no TAIL", socket, StrikeStyle.Aim);
            if (style == StrikeStyle.AimBoth && !publishes(BodySocket.HandL)) Say("no HAND.L", socket, StrikeStyle.Aim);
            if (plan == "blob" && style is StrikeStyle.Aim or StrikeStyle.AimBoth) Say("a blob", socket, StrikeStyle.Bulge);
            // A style no row produces from None (a defaultStrike or rig that names none) is not a verb to act out.
            if (style == StrikeStyle.None) Say("style None", BodySocket.Core, StrikeStyle.Brace);
            if ((socket, style) == before) return (socket, style);
        }
        log?.Add("substitution table did not reach a fixed point in 3 passes: [CORE] Brace");
        return (BodySocket.Core, StrikeStyle.Brace);

        void Say(string why, BodySocket s, StrikeStyle st)
        {
            log?.Add($"[{BodySockets.Name(socket)}] {style} -> [{BodySockets.Name(s)}] {st} ({why})");
            socket = s; style = st;
        }
    }

    private void BindAttackChains(BodySocket sock, StrikeStyle st)
    {
        _attackChain = _attackChain2 = _stompLeg = -1;
        int ChainOf(BodySocket s) => _sockets.TryGetValue(s, out var b) && b.Joint > 0 ? _rig.ChainOfJoint(b.Joint) : -1;
        switch (st)
        {
            case StrikeStyle.Aim when sock != BodySocket.Maw:
                _attackChain = ChainOf(sock);
                break;
            case StrikeStyle.AimBoth:
                _attackChain = ChainOf(BodySocket.HandR);
                _attackChain2 = ChainOf(BodySocket.HandL);
                break;
            case StrikeStyle.WhipOver:
            case StrikeStyle.Spin:
                _attackChain = ChainOf(BodySocket.Tail);
                break;
            case StrikeStyle.Stomp when _legged:
                var c = Publishes(BodySocket.LimbR) ? ChainOf(BodySocket.LimbR) : -1;
                _stompLeg = c >= 0 ? _legOfChain[c] : -1;
                if (_stompLeg < 0)
                    for (var i = 0; i < _legs.Length && _stompLeg < 0; i++)
                        if (_legs[i].Leg.FootRest.Z > 0f) _stompLeg = i;
                break;
        }
        // 5.6: a leg that drives an attack is released from its plant on the attack's first non-idle tick.
        foreach (var ci in new[] { _attackChain, _attackChain2 })
            if (ci >= 0 && _legOfChain[ci] >= 0) _legs[_legOfChain[ci]].Mode = FootMode.Released;
        if (_stompLeg >= 0) _legs[_stompLeg].Mode = FootMode.Released;
    }

    private static int PrimaryIndex(RigPlan? plan)
    {
        if (plan is null || plan.IsNone || plan.Strokes.Length == 0) return -1;
        for (var i = 0; i < plan.Strokes.Length; i++) if (plan.Strokes[i].Primary) return i;
        return 0;
    }

    /// <summary>
    /// k(u) of 5.7.2: the normalised strike progress (0 cocked, 1 struck), read off the rig's own drive. The
    /// Spike test comes before the flat-drive test because a Spike starts and ends at P2 (|D(1) − D(0)| = 0).
    /// </summary>
    internal static float KOf(RigPlan plan, in RigStroke primary, float u)
    {
        var d = plan.DriveAt(primary, u);
        if (double.IsNaN(d)) return u;
        if (primary.Drive.Func == RigUFunc.Spike)
        {
            var p1 = primary.Drive.P1; var p2 = primary.Drive.P2;
            return MathF.Abs(p1 - p2) < 1e-6f ? u : Math.Clamp((float)((d - p2) / (p1 - p2)), 0f, 1f);
        }
        var d0 = plan.DriveAt(primary, 0.0);
        var d1 = plan.DriveAt(primary, 1.0);
        if (Math.Abs(d1 - d0) < 1e-6) return u;
        return Math.Clamp((float)((d - d0) / (d1 - d0)), 0f, 1f);
    }

    /// <summary>ŝ(u) of 5.7.2: the signed gap / jaw factor for Separate and Radial drives, else 1.</summary>
    internal static float SHatOf(RigPlan plan, in RigStroke primary, float u)
    {
        if (!primary.Drive.Active || primary.Drive.Channel is not (RigChannel.Separate or RigChannel.Radial)) return 1f;
        var d = plan.DriveAt(primary, u);
        var m = Math.Max(Math.Max(Math.Abs(plan.DriveAt(primary, 0.0)), Math.Abs(plan.DriveAt(primary, 1.0))), 1e-6);
        return (float)(d / m);
    }

    private void Progress(ref Tick t)
    {
        t.W = Math.Clamp(float.IsFinite(t.In.Windup01) ? t.In.Windup01 : 0f, 0f, 1f);
        if (!_attackActive) { t.U = t.K = 0f; t.SHat = 1f; t.SLift = 1f; t.CoilB = 0f; return; }
        var plan = t.In.Plan;
        var pi = PrimaryIndex(plan);
        t.HasPlan = plan is not null && !plan.IsNone;
        t.HasDrive = pi >= 0 && plan!.Strokes[pi].Drive.Active;
        switch (t.Phase)
        {
            case BodyAttackPhase.Active:
                t.U = t.HasPlan && float.IsFinite(t.In.StrikeU)
                    ? Math.Clamp(t.In.StrikeU, 0f, 1f)
                    : Math.Clamp(1f - t.In.PhaseTimerMs / MathF.Max(t.In.ActiveMs, 1e-3f), 0f, 1f);
                break;
            case BodyAttackPhase.Recovery:
                t.U = 0f;
                t.R = Math.Clamp(1f - t.In.PhaseTimerMs / MathF.Max(t.In.RecoveryMs, 1e-3f), 0f, 1f);
                break;
            default:
                t.U = 0f;
                break;
        }
        t.K = KAt(t.In, t.Phase == BodyAttackPhase.Recovery ? 1f : t.U);
        _curK = t.K; _curU = t.U;
        t.SHat = pi >= 0 ? SHatOf(plan!, plan!.Strokes[pi], t.Phase == BodyAttackPhase.Recovery ? 1f : t.U) : 1f;
        t.SLift = SLiftAt(t.In, t.Phase == BodyAttackPhase.Recovery ? 1f : t.U);
        var band = t.In.Force?.Band ?? WindupBand.Unclaimed;
        var depth = _a.CoilDepth.TryGetValue(band, out var cd) ? cd : 0f;
        t.CoilB = depth * MathF.Min(1f, t.In.WindupMs / MathF.Max(_a.CoilMinWindupMs, 1e-3f));
    }

    private static float KAt(in PoseInput input, float u)
    {
        var plan = input.Plan;
        var pi = PrimaryIndex(plan);
        if (plan is null || plan.IsNone || pi < 0) return u;
        return KOf(plan, plan.Strokes[pi], u);
    }

    /// <summary>ŝ_lift (5.7.3): a Lift drive normalised to [0, 1]; 1 (no descent) for every other drive.</summary>
    private static float SLiftAt(in PoseInput input, float u)
    {
        var plan = input.Plan;
        var pi = PrimaryIndex(plan);
        if (plan is null || pi < 0) return 1f;
        var s = plan.Strokes[pi];
        if (!s.Drive.Active || s.Drive.Channel != RigChannel.Lift) return 1f;
        var m = Math.Max(Math.Max(Math.Abs(plan.DriveAt(s, 0.0)), Math.Abs(plan.DriveAt(s, 1.0))), 1e-6);
        return Math.Clamp((float)(plan.DriveAt(s, u) / m), 0f, 1f);
    }

    private static bool LeanIsLinear(in PoseInput input)
    {
        var plan = input.Plan;
        var pi = PrimaryIndex(plan);
        if (plan is null || pi < 0) return false;
        var s = plan.Strokes[pi];
        return s.Drive.Active && s.Drive.Channel is RigChannel.Extent or RigChannel.Advance;
    }

    /// <summary>
    /// F(u) of 5.7.2 in body space, tiles: the front of <see cref="LiveCarrierField.FrontFrame"/> at p(u),
    /// measured from the carrier origin and turned into the spec's frame (+X along Spec.FacingDeg, +Z its
    /// right). No valid frame reads (R1, 0, 0) with R1 = Spec.Radius, or 1 tile with no spec.
    /// </summary>
    internal static Vector3 FrontBody(SweepSpec? spec, RigPlan? plan, float u)
    {
        if (spec is null) return new Vector3(1f, 0f, 0f);
        var p = MountP(plan, u, 0f);
        var f = LiveCarrierField.FrontFrame(spec, p, 0.0, 0.0);
        if (!f.Valid) return new Vector3((float)spec.Radius, 0f, 0f);
        var ex = f.Er.X * (float)f.R1;
        var ey = f.Er.Y * (float)f.R1;
        var fr = Mathf.DegToRad((float)spec.FacingDeg);
        var c = MathF.Cos(fr); var s = MathF.Sin(fr);
        return new Vector3(ex * c + ey * s, 0f, -ex * s + ey * c);
    }

    /// <summary>p(u) = Plan.MountParam(primary, u, s) - the rig's own mount formula; u itself with no primary.</summary>
    internal static float MountP(RigPlan? plan, float u, float s)
    {
        var pi = PrimaryIndex(plan);
        if (plan is null || pi < 0) return u;
        return (float)plan.MountParam(plan.Strokes[pi], u, s);
    }

    // =========================================================================================================
    // Facing (spec 5.5)
    // =========================================================================================================

    private void Face(ref Tick t)
    {
        var old = _psi;
        if (_dead) { _psi = _psiDeath; _dPsi = 0f; return; }
        float target;
        var spin = _attack is { Style: StrikeStyle.Spin } && t.In.Spec is not null;
        if (_attackActive && t.Phase != BodyAttackPhase.Idle)
        {
            if (spin)
            {
                var spec = t.In.Spec!;
                var b0 = (float)SweepSystem.BladeAngle(spec, 0.0) + 180f;
                target = t.Phase switch
                {
                    BodyAttackPhase.Windup => b0,
                    BodyAttackPhase.Active => (float)SweepSystem.BladeAngle(spec, MountP(t.In.Plan, t.U, 0f)) + 180f,
                    _ => BlendAngle((float)SweepSystem.BladeAngle(spec, 1.0) + 180f, t.In.AttackAngleDeg, Smooth01(t.R)),
                };
            }
            else target = t.In.AttackAngleDeg;
        }
        else if (t.In.People is { } p && float.IsFinite(p.FacingOverrideDeg)) target = p.FacingOverrideDeg;   // people-layer: D34, the camera's yaw outside an attack
        else if (_vS > _a.Heading.MoveFrac * t.In.SpeedNominal) target = _h;
        else if (t.In.Ai is BodyAiState.Chase or BodyAiState.Attack) target = t.In.FacingDeg;
        else target = _psi;
        if (!float.IsFinite(target)) target = _psi;

        var diff = Shortest(target - _psi);
        var omega = MathF.Max(_a.Turn.MinDegPerSec, _a.Turn.DegPerSec / MathF.Sqrt(MathF.Max(_vs, 1e-3f)));
        var locked = _attackActive && (t.Phase is BodyAttackPhase.Active or BodyAttackPhase.Recovery
                                       || (t.Phase == BodyAttackPhase.Windup && t.W >= _a.Turn.WindupLockAt));
        if (locked) _psi += diff;
        else
        {
            var w = omega;
            if (_attackActive && t.Phase == BodyAttackPhase.Windup)
                w = MathF.Max(omega, MathF.Abs(diff) / MathF.Max(t.DtSafe, (_a.Turn.WindupLockAt - t.W) * t.In.WindupMs / 1000f));
            var step = w * t.Dt;
            _psi += Math.Clamp(diff, -step, step);
        }
        _dPsi = _psi - old;
    }

    private static float BlendAngle(float from, float to, float s) => from + Shortest(to - from) * s;

    private static float Smooth01(float x)
    {
        x = Math.Clamp(x, 0f, 1f);
        return x * x * (3f - 2f * x);
    }

    // =========================================================================================================
    // Timers (5.8, 5.10)
    // =========================================================================================================

    private void AdvanceTimers(float dt)
    {
        _hitT += dt;
        _flashT += dt;
        _shiverT += dt;
        _sting = MathF.Max(0f, _sting - dt);
        if (_landT >= 0f) _landT += dt;
    }

    // =========================================================================================================
    // Locomotion (spec 5.6)
    // =========================================================================================================

    private enum FootMode { Stance, Swing, CatchUp, Released }

    private sealed class LegState
    {
        public readonly LegChain Leg;
        public readonly float Side;
        public readonly float D0;              // hip-to-ankle distance in the rest crouch (5.6 strain's d0)
        public FootMode Mode = FootMode.Stance;
        public Vector3 Plant, LiftOff, Target;  // world
        public bool TargetIsBody;               // A1: Target is in the ground frame, not world
        public float StepT;
        public double U;                        // unwrapped leg phase φ + phase_i + instance
        public bool ForceStep;
        // 5.6's airborne cap on the gait's own lift (SolveLegs has the reasoning): a stance foot whose phase has
        // entered its swing window while every slot is taken keeps its plant with SwingDue set, and lifts when a
        // slot frees. SwingLate marks a due swing that missed its own tick; SwingQ0 is the part of its window
        // already gone when it lifted, so the swing starts from its plant instead of jumping part-way along.
        public bool SwingDue, SwingLate;
        public float SwingQ0;
        // This foot's flight started past the cap - the one sanctioned exception: a stance foot that can no longer
        // hold its plant (strain 1, or its IK stopped short of the plant by a joint limit) with no slot, stepping
        // (SolveLegs) or lifting into its waiting gait swing. The whole flight, a catch-up handed
        // over to its gait swing included, flies outside the cap: it takes no slot from the other feet, so neither
        // the gait's lifts nor the other feet's steps wait for it. Cleared when the foot lands.
        public bool OverCap;
        public float Strain;
        public Vector3 Posed; public bool HasPosed; public bool StanceLast;
        public Vector3 KneeAxis = Vector3.Back;
        public LegState(LegChain leg, float side, float d0) { Leg = leg; Side = side; D0 = d0; }
    }

    private float PhaseOf(LegState leg, bool trot)
    {
        var map = trot ? _r.Gait.TrotPhases : _r.Gait.Phases;
        return map.TryGetValue(leg.Leg.Bone, out var p) ? p : 0f;
    }

    private static Quaternion YawQ(float psiDeg) => Axis(Vector3.Up, -Mathf.DegToRad(psiDeg));

    /// <summary>The body's horizontal offset from its root this tick (5.11's second translation): the lean the
    /// attack WANTS along the facing (so feet step toward it, see LimitLean), weight shift across it, and the hit
    /// offset.</summary>
    private Vector3 BodyOffsetWorld()
    {
        var lean = Rot(YawQ(_psi), new Vector3(_leanWant, 0f, _ch.Shift));
        return new Vector3(lean.X + _ch.HitOffsetWorld.X, 0f, lean.Z + _ch.HitOffsetWorld.Z);
    }

    private Vector3 Home(in Tick t, LegState leg)
    {
        // 5.6: a stance foot's home is RootWorld + R(ψ)·footRest at ground height, carried by the body's own
        // horizontal offsets (lean, hit offset, weight shift). 5.6 writes the root alone, but it also says the
        // catch-up step bounds every planted foot "whatever moved the body: lean, ... a hit offset": a step to a
        // home the hips have left behind lands the foot still over-reached (a 0.3-tile beast_lunge lean on a
        // 0.34-tile wolf leg), so it would step again at once and never bound anything.
        var p = t.In.RootWorld + BodyOffsetWorld() + Rot(YawQ(_psi), leg.Leg.FootRest);
        p.Y = t.GroundAt(p.X, p.Z, t.In.RootWorld.Y + t.In.GroundOffset) + leg.Leg.FootRest.Y;
        return p;
    }

    /// <summary>5.6's stance plant rule: the foot's home predicted for mid-stance at the current rates.</summary>
    private Vector3 NextPlant(in Tick t, LegState leg)
    {
        var h = _latDuty * _latStride * _unit * 0.5f;
        var n = t.M < 1e-6f ? 0f : h / t.M;
        var lead = new Vector3(t.DLoco.X * n, 0f, t.DLoco.Y * n);
        if (t.In.People is { } pp) lead = PeopleLead(pp, lead);   // people-layer: the lead along the controller's velocity
        var centre = t.In.RootWorld + BodyOffsetWorld() + lead;
        var p = centre + Rot(YawQ(_psi + _dPsi * n), leg.Leg.FootRest);
        p.Y = t.GroundAt(p.X, p.Z, t.In.RootWorld.Y + t.In.GroundOffset) + leg.Leg.FootRest.Y;
        return p;
    }

    private void Locomote(ref Tick t)
    {
        t.M = t.DLoco.Length() + MathF.Abs(Mathf.DegToRad(_dPsi)) * _rTurn;
        _dist += t.DLoco.Length();

        // Settle (5.6): slow and not turning, held for settleSec.
        var turnRate = MathF.Abs(_dPsi) / t.DtSafe;
        if (_vS < 0.05f * t.In.SpeedNominal && turnRate < 30f) _settleT += t.Dt; else _settleT = 0f;

        if (_gait == GaitKind.Hop && !_dead) StepHop(ref t);
        if (!_legged || _dead) return;

        var stride = MathF.Max(_latStride, 1e-4f);
        var duty = Math.Clamp(_latDuty, 0.01f, 0.99f);
        var cap = (1f - duty) / Math.Max(1, _a.Feet.SwingMinTicks);
        var dphi = t.Knock ? 0f : MathF.Min(t.M / (stride * _unit), cap);
        _dPhi = dphi;
        var newPhi = _phi + dphi;
        var wrapped = Math.Floor(newPhi) > Math.Floor(_phi);
        var oldTrot = _latTrot;
        // 5.6: Quad SELECTS walk or trot by hysteresis on v_s/SpeedNominal every posed tick ("otherwise keep the
        // current table" is the selection's own memory), and the selected table is LATCHED only when φ wraps. A
        // selection sampled only at the wrap would forget a crossing of trotAbove that v_s fell back from before it.
        if (_gait == GaitKind.Quad && t.In.SpeedNominal > 0f)
        {
            var ratio = _vS / t.In.SpeedNominal;
            if (ratio >= (_table.TrotAbove ?? float.PositiveInfinity)) _selTrot = true;
            else if (ratio <= (_table.WalkBelow ?? float.NegativeInfinity)) _selTrot = false;
        }
        if (wrapped)
        {
            var trot = _gait == GaitKind.Quad ? _selTrot : _latTrot;
            var ns = trot ? _r.Gait.TrotStride : _r.Gait.Stride;
            var nd = trot ? _r.Gait.TrotDuty : _r.Gait.Duty;
            if (t.In.People is { } p) PeopleLatch(p, ref ns, ref nd);   // people-layer: the run table latches at the wrap
            if (trot != _latTrot || ns != _latStride || nd != _latDuty) _latchedThisTick = true;
            _latTrot = trot; _latStride = ns; _latDuty = nd;
        }

        if (_lod == BodyLod.A0) StepFeetA0(ref t, newPhi, oldTrot);
        else StepFeetA1(ref t, newPhi);
        _phi = newPhi;
    }

    private void StepFeetA0(ref Tick t, double newPhi, bool oldTrot)
    {
        if (!_plantsInit)
        {
            foreach (var leg in _legs)
            {
                leg.Plant = Home(t, leg);
                if (leg.Mode != FootMode.Released) leg.Mode = FootMode.Stance;
                leg.SwingDue = leg.SwingLate = leg.OverCap = false;
                leg.U = _phi + PhaseOf(leg, _latTrot) + _phaseSeed;
                leg.HasPosed = false;
            }
            _plantsInit = true;
        }
        var duty = Math.Clamp(_latDuty, 0.01f, 0.99f);
        foreach (var leg in _legs)
        {
            var oldU = _latchedThisTick ? _phi + PhaseOf(leg, _latTrot) + _phaseSeed : leg.U;
            var newU = newPhi + PhaseOf(leg, _latTrot) + _phaseSeed;
            leg.U = newU;
            if (leg.Mode == FootMode.Released) { leg.SwingDue = leg.SwingLate = leg.OverCap = false; continue; }
            if (leg.Mode == FootMode.CatchUp)
            {
                // The gait outranks a catch-up step: a foot whose phase enters its swing window mid-step takes the
                // gait swing from where it is. Otherwise it would land into a stance a whole swing late, stay
                // planted for 1.5 cycles and over-extend - a leg permanently out of step with its table. The
                // handover keeps the foot airborne, so the airborne count does not change.
                if (Math.Floor(newU - duty) > Math.Floor(oldU - duty)) { leg.Mode = FootMode.Swing; leg.LiftOff = leg.Target; leg.SwingQ0 = 0f; }
                continue;
            }
            var lambda = newU - Math.Floor(newU);
            if (_latchedThisTick && oldTrot != _latTrot)
            {
                // A table latch moves every foot to its new offset at once: the one permitted jump (5.6). The jump
                // is in phase, not in the airborne cap: a stance foot the latch puts in its swing window is due to
                // lift like any other (LiftDueSwings), and one the latch puts back in stance is no longer due.
                if (leg.Mode == FootMode.Swing && lambda < duty) { leg.Mode = FootMode.Stance; leg.Plant = NextPlant(t, leg); leg.OverCap = false; }
                else if (leg.Mode == FootMode.Stance) { leg.SwingDue = lambda >= duty; leg.SwingLate = false; }
                continue;
            }
            if (leg.Mode == FootMode.Stance)
            {
                // A due swing still waiting when its phase wraps has lost its window: the foot stays in stance on
                // its old plant, and the catch-up queue re-plants it (the travel a skipped swing leaves uncovered is
                // picked up by catch-up steps, 5.4).
                if (leg.SwingDue && Math.Floor(newU) > Math.Floor(oldU)) leg.SwingDue = leg.SwingLate = false;
                if (Math.Floor(newU - duty) > Math.Floor(oldU - duty)) { leg.SwingDue = true; leg.SwingLate = false; }
            }
            else if (leg.Mode == FootMode.Swing && Math.Floor(newU) > Math.Floor(oldU))
            {
                leg.Mode = FootMode.Stance;
                leg.Plant = NextPlant(t, leg);
                leg.OverCap = false;
            }
        }

        // A body that has stopped dead (no foot travel this tick) finishes a hanging gait swing as a catch-up
        // step home: φ only advances with travel (D13), so the swing would otherwise hang mid-air. A foot still
        // waiting to lift has no swing to finish: φ is not moving, so it is simply a stance foot again, and the
        // catch-up queue (settle included) steps it like any other. Through a knockback skid φ is frozen and the
        // stance feet ride the body (SolveLegs), so a waiting foot keeps waiting rather than lift into a swing
        // that could not advance.
        if (t.M < 1e-6f && !t.Knock)
        {
            foreach (var leg in _legs)
            {
                if (leg.Mode == FootMode.Swing) StartCatchUp(leg, leg.Target, count: false);
                leg.SwingDue = leg.SwingLate = false;
            }
        }
        else if (!t.Knock) LiftDueSwings(t, duty);

        // 5.6: when the skid ends every foot is re-planted by a catch-up step; the flag stays on each foot until
        // it has had its step, since at most ⌈legs/2⌉ are airborne at once - or its gait swing, which re-plants it
        // as well (TryLiftSwing clears the flag).
        //
        // And until that step, each stance foot stands where it is DRAWN, not on the plant the skid locked it to.
        // Through the skid (5.6's knockback skid, the hit layer's knockback of 5.8) SolveLegs sets the plant to the
        // foot's A1 target and solves the leg with the lower segment level (Id); a strained leg's clamped IK does
        // not reach that target, so its posed foot - the point 5.6 measures every slide on - sits off the plant
        // (golem 0.015-0.023 tiles, wolf 0.087 in the hexfix verifier's traces). On the first tick after the skid
        // the ordinary stance IK holds the plant again, so a foot that did not win one of the ⌈legs/2⌉ catch-up
        // slots snapped onto it in one stance tick: a posed-foot slide of up to 0.105 tiles (wolf, beetle legs at
        // VS 2.4), over criterion 5's per-tick 0.05 (hexfix-verify section 5). The pre-airborne order happened to
        // give that foot the slot; the airborne task's admission prediction does not, and should not have to.
        // Leg.Posed is last tick's measured posed foot (Measure runs at the end of every solve), the skid's last
        // tick here, so a foot waiting for its step now holds exactly where it stood and the catch-up still carries
        // it home. HasPosed guards a foot with no measured posed position from last tick (A2's frozen bones, a reset
        // jump, the plants' first seat): it keeps the skid's plant, as before.
        if (_wasKnock && !t.Knock)
            foreach (var leg in _legs)
                if (leg.Mode == FootMode.Stance)
                {
                    leg.ForceStep = true;
                    if (leg.HasPosed) leg.Plant = leg.Posed;
                }

        foreach (var leg in _legs)
        {
            leg.TargetIsBody = false;
            switch (leg.Mode)
            {
                case FootMode.Stance:
                    leg.Target = leg.Plant;
                    break;
                case FootMode.Swing:
                    leg.Target = SwingTarget(t, leg, duty);
                    break;
                case FootMode.CatchUp:
                    AdvanceCatchUp(t, leg);
                    break;
            }
        }
    }

    /// <summary>5.6's swing target: lerp(liftOff, nextPlant, smoothstep(q)) + up·lift·Unit·sin(πq). A swing that
    /// lifted late (it waited for a slot, SwingQ0 &gt; 0) runs its q over what is left of its window from its own
    /// lift-off, so it starts on its plant and still lands when its phase wraps.</summary>
    private Vector3 SwingTarget(in Tick t, LegState leg, float duty)
    {
        var lambda = (float)(leg.U - Math.Floor(leg.U));
        var q = Math.Clamp((lambda - duty) / (1f - duty), 0f, 1f);
        if (leg.SwingQ0 > 0f) q = Math.Clamp((q - leg.SwingQ0) / (1f - leg.SwingQ0), 0f, 1f);
        var next = NextPlant(t, leg);
        var gaitLift = _r.Gait.Lift;
        if (t.In.People is { } p) gaitLift = PeopleLift(p, gaitLift);   // people-layer: the run's lift
        return leg.LiftOff.Lerp(next, Smooth01(q)) + Vector3.Up * (gaitLift * _unit * MathF.Sin(MathF.PI * q));
    }

    /// <summary>
    /// 5.6's airborne cap applied to the gait's own lifts ("at most ⌈legs/2⌉ feet are airborne at once, gait
    /// swings included"). The gait tables never lift more than the cap by themselves; what can fill it is a
    /// catch-up step admitted inside the cap and still in the air (a flight started past the cap, OverCap, holds
    /// no slot). SolveLegs admits a step only when the gait will not need its slot before it lands, predicted at
    /// this tick's rates, so this gate acts when the rates rise mid-step. A due foot that finds every slot taken
    /// is "a queued foot waiting for a slot": it keeps its plant and lifts the first tick a slot frees (SolveLegs
    /// lifts it earlier once it can no longer hold its plant, the one sanctioned exception). Before this gate a gait
    /// swing lifted whatever was airborne. Catch-ups that land this tick free their slot first.
    /// </summary>
    private void LiftDueSwings(in Tick t, float duty)
    {
        var maxAir = (int)Math.Ceiling(_legs.Length / 2.0);
        if (t.In.People is { } p) maxAir = PeopleMaxAir(maxAir);   // people-layer: a run's flight phase
        var airborne = 0;
        var anyDue = false;
        foreach (var leg in _legs)
        {
            if (!leg.OverCap && (leg.Mode == FootMode.Swing || (leg.Mode == FootMode.CatchUp && !CatchUpLandsThisTick(leg, t.Dt)))) airborne++;
            else if (leg.Mode == FootMode.Stance && leg.SwingDue) anyDue = true;
        }
        if (!anyDue) return;
        // The due foot deepest into its window goes first: it has the least of its window left. Few legs, rarely
        // more than one due: a selection pass per slot, no allocation.
        while (true)
        {
            LegState? pick = null;
            var best = double.NegativeInfinity;
            foreach (var leg in _legs)
            {
                if (leg.Mode != FootMode.Stance || !leg.SwingDue) continue;
                var lambda = leg.U - Math.Floor(leg.U);
                if (lambda > best) { best = lambda; pick = leg; }
            }
            if (pick is null) return;
            if (airborne >= maxAir)
            {
                // No slot: every due foot still waiting has missed its own tick.
                foreach (var leg in _legs) if (leg.Mode == FootMode.Stance && leg.SwingDue) leg.SwingLate = true;
                return;
            }
            if (TryLiftSwing(pick, duty, overCap: false)) airborne++;
        }
    }

    /// <summary>Lift a due foot into its gait swing from its plant. A late lift with fewer than swingMinTicks posed
    /// ticks of its window left at this tick's rate is not taken: that swing would cover a whole stride in a tick
    /// or two, the very pop 5.4's swingMinTicks exists to prevent. The foot stays in stance, no longer due, and
    /// the catch-up queue steps it over settleStepSec instead (5.4: travel a skipped swing leaves uncovered is
    /// picked up by catch-up steps).</summary>
    private bool TryLiftSwing(LegState leg, float duty, bool overCap)
    {
        var lambda = (float)(leg.U - Math.Floor(leg.U));
        var q0 = 0f;
        if (leg.SwingLate)
        {
            var left = (1f - lambda) / MathF.Max(_dPhi, 1e-9f);
            if (left < Math.Max(1, _a.Feet.SwingMinTicks))
            {
                leg.SwingDue = leg.SwingLate = false;
                return false;
            }
            q0 = Math.Clamp((lambda - duty) / (1f - duty), 0f, 0.999f);
        }
        leg.Mode = FootMode.Swing;
        leg.LiftOff = leg.Plant;
        leg.SwingQ0 = q0;
        leg.SwingDue = leg.SwingLate = false;
        // A pending forced step (the re-plant after a knockback skid, or after an attack released the leg) is
        // satisfied by this swing: it lands the foot at the stance plant rule's plant, a re-plant as good as the
        // catch-up's. Left set, the flag outlived every later gait swing and fired an unneeded catch-up at the
        // first free slot - on a walking wolf, at the next stop, from a foot standing on a good plant (hexfix).
        leg.ForceStep = false;
        leg.OverCap = overCap;
        return true;
    }

    /// <summary>Whether a catch-up step lands on this tick's advance: AdvanceCatchUp's own arithmetic, so the
    /// airborne count a gait lift sees is the count after this tick's landings.</summary>
    private bool CatchUpLandsThisTick(LegState leg, float dt)
    {
        var st = leg.StepT + dt;
        return Math.Clamp(st / MathF.Max(_a.Feet.SettleStepSec, 1e-3f), 0f, 1f) >= 1f;
    }

    private void StartCatchUp(LegState leg, Vector3 from, bool count)
    {
        leg.Mode = FootMode.CatchUp;
        leg.LiftOff = from;
        leg.StepT = 0f;
        leg.ForceStep = false;
        if (count) _stats.CatchUpSteps++;
    }

    private void AdvanceCatchUp(in Tick t, LegState leg)
    {
        // 5.6: a swing to the foot's CURRENT home over settleStepSec, lifted catchUpLift·lift.
        leg.StepT += t.Dt;
        var s = Math.Clamp(leg.StepT / MathF.Max(_a.Feet.SettleStepSec, 1e-3f), 0f, 1f);
        var home = Home(t, leg);
        leg.Target = leg.LiftOff.Lerp(home, Smooth01(s)) +
                     Vector3.Up * (_a.Feet.CatchUpLift * _r.Gait.Lift * _unit * MathF.Sin(MathF.PI * s));
        if (s >= 1f) { leg.Mode = FootMode.Stance; leg.Plant = home; leg.Target = home; leg.OverCap = false; }
    }

    private Vector3 A1Stance(LegState leg, float lambda)
        => leg.Leg.FootRest + new Vector3(_latStride * _unit * (_latDuty * 0.5f - lambda), 0f, 0f);

    private void StepFeetA1(ref Tick t, double newPhi)
    {
        // 5.6 A1: body-space targets only - no world plants, no catch-up queue, no pelvis adjust.
        _plantsInit = false;
        var duty = Math.Clamp(_latDuty, 0.01f, 0.99f);
        var gaitLift = _r.Gait.Lift;
        if (t.In.People is { } p) gaitLift = PeopleLift(p, gaitLift);   // people-layer: the run's lift
        foreach (var leg in _legs)
        {
            leg.U = newPhi + PhaseOf(leg, _latTrot) + _phaseSeed;
            leg.SwingDue = leg.SwingLate = leg.OverCap = false;   // A1 has no airborne cap: its feet follow their phase alone
            leg.SwingQ0 = 0f;
            if (leg.Mode == FootMode.Released) continue;
            if (leg.Mode == FootMode.CatchUp) leg.Mode = FootMode.Stance;
            var lambda = (float)(leg.U - Math.Floor(leg.U));
            leg.TargetIsBody = true;
            if (lambda < duty)
            {
                leg.Mode = FootMode.Stance;
                leg.Target = A1Stance(leg, lambda);
            }
            else
            {
                leg.Mode = FootMode.Swing;
                var q = (lambda - duty) / (1f - duty);
                var lift = leg.Leg.FootRest - new Vector3(_latStride * _unit * duty * 0.5f, 0f, 0f);
                var next = leg.Leg.FootRest + new Vector3(_latStride * _unit * duty * 0.5f, 0f, 0f);
                leg.Target = lift.Lerp(next, Smooth01(q)) + Vector3.Up * (gaitLift * _unit * MathF.Sin(MathF.PI * q));
            }
        }
    }

    private void StepHop(ref Tick t)
    {
        // 5.6 Hop: λ = frac(dist / (every·D·Unit)); a stopped blob keeps hopping on sim time (never the body
        // clock - the hop is gait, D14) at its SpeedNominal rate until the next landing, then holds 0.
        var every = MathF.Max((_table.Every ?? 0.5f) * _unit, 1e-4f);
        if (_vS < 0.05f * t.In.SpeedNominal)
        {
            var frac = _hop - Math.Floor(_hop);
            if (frac > 1e-9)
            {
                var next = _hop + t.Dt * t.In.SpeedNominal / every;
                _hop = Math.Floor(next) > Math.Floor(_hop) ? Math.Floor(next) : next;
            }
        }
        else _hop += t.DLoco.Length() / every;
    }

    /// <summary>The hop phase λ in [0, 1) (5.6 Hop).</summary>
    internal float HopLambda => (float)(_hop - Math.Floor(_hop));

    // =========================================================================================================
    // Body channels (5.4a idle, 5.6 hop / hover / pelvis, 5.7.3 attack body terms, 5.8 hit, 5.9, 5.10)
    // =========================================================================================================

    /// <summary>The body-level channels of 5.11, each in its own unit (tiles, degrees, scale factors).</summary>
    private struct BodyCh
    {
        public float Pelvis, Bob, Hop, AttackY, Lean, Shift, Pitch, Roll, Wobble;
        public float BreathY, PulseY, PulseXZ, HopY, HopXZ, BulgeY, BulgeXZ, LandY, LandXZ;
        public float IdleEmit, AttackEmit;
        public Vector3 HitOffsetWorld;
        public float HitAlong, HitAcross; public Vector3 HitAxisBody;
        public static BodyCh Neutral => new()
        {
            BreathY = 1f, PulseY = 1f, PulseXZ = 1f, HopY = 1f, HopXZ = 1f, BulgeY = 1f, BulgeXZ = 1f,
            LandY = 1f, LandXZ = 1f, HitAlong = 1f, HitAcross = 1f, HitAxisBody = Vector3.Right,
        };
    }

    /// <summary>The attack layer's body channels for one pose (5.7.3), before the timeline blend.</summary>
    private struct AttackCh
    {
        public float Lean, Pitch, Y, BulgeXZ, BulgeY, Emit;
        public static AttackCh Rest => new() { BulgeXZ = 1f, BulgeY = 1f };
        public static AttackCh Lerp(AttackCh a, AttackCh b, float t) => new()
        {
            Lean = a.Lean + (b.Lean - a.Lean) * t, Pitch = a.Pitch + (b.Pitch - a.Pitch) * t, Y = a.Y + (b.Y - a.Y) * t,
            BulgeXZ = a.BulgeXZ + (b.BulgeXZ - a.BulgeXZ) * t, BulgeY = a.BulgeY + (b.BulgeY - a.BulgeY) * t,
            Emit = a.Emit + (b.Emit - a.Emit) * t,
        };
    }

    private void ComposeChannels(ref Tick t)
    {
        var ch = BodyCh.Neutral;
        if (!_dead)
        {
            Idle(ref ch, t);
            GaitChannels(ref ch, t);
            var ac = AttackBody(ref t);
            ch.Lean = ac.Lean; _leanWant = ac.Lean; ch.AttackY = ac.Y; ch.Pitch += ac.Pitch; ch.BulgeXZ = ac.BulgeXZ; ch.BulgeY = ac.BulgeY;
            ch.AttackEmit = ac.Emit;
            if (_landT >= 0f)
            {
                var len = MathF.Max(_params.LandSec ?? 0f, 1e-3f);
                var f = 1f - Math.Clamp(_landT / len, 0f, 1f);
                ch.LandY = 1f + (_landSquash.Y - 1f) * f;
                ch.LandXZ = 1f + (_landSquash.XZ - 1f) * f;
                if (_landT > len) _landT = -1f;
            }
            HitChannels(ref ch, t);
            StatusChannels(ref ch, t);
            _ch = ch;
            return;
        }
        // 5.10: everything before death blends out over death.fallSec while the verb plays.
        var b = Smooth01(_deathT / MathF.Max(_a.Death.FallSec, 1e-3f));
        var s = _chSnap;
        var keep = 1f - b;
        ch.Pelvis = s.Pelvis * keep; ch.Bob = s.Bob * keep; ch.Hop = s.Hop * keep; ch.AttackY = s.AttackY * keep;
        ch.Lean = s.Lean * keep; ch.Shift = s.Shift * keep; ch.Pitch = s.Pitch * keep; ch.Roll = s.Roll * keep;
        ch.Wobble = s.Wobble * keep; ch.HitOffsetWorld = s.HitOffsetWorld * keep;
        ch.BreathY = 1f + (s.BreathY - 1f) * keep; ch.PulseY = 1f + (s.PulseY - 1f) * keep; ch.PulseXZ = 1f + (s.PulseXZ - 1f) * keep;
        ch.HopY = 1f + (s.HopY - 1f) * keep; ch.HopXZ = 1f + (s.HopXZ - 1f) * keep;
        ch.BulgeY = 1f + (s.BulgeY - 1f) * keep; ch.BulgeXZ = 1f + (s.BulgeXZ - 1f) * keep;
        ch.LandY = 1f + (s.LandY - 1f) * keep; ch.LandXZ = 1f + (s.LandXZ - 1f) * keep;
        ch.HitAlong = 1f + (s.HitAlong - 1f) * keep; ch.HitAcross = 1f + (s.HitAcross - 1f) * keep; ch.HitAxisBody = s.HitAxisBody;
        ch.IdleEmit = s.IdleEmit * keep; ch.AttackEmit = s.AttackEmit * keep;
        _ch = ch;
    }

    private float Wave(float hz) => MathF.Sin(2f * MathF.PI * hz * _clock);

    private BodyConfig.IdleParams IdleRow() => _a.Idle.TryGetValue(_r.Idle, out var p) ? p : new BodyConfig.IdleParams();

    private void Idle(ref BodyCh ch, in Tick t)
    {
        var p = IdleRow();
        var s = Wave(p.Hz);
        switch (_r.Idle)
        {
            case IdleVerb.Breathe: ch.BreathY = 1f + p.BreathScale * s; break;
            case IdleVerb.Pulse: ch.PulseY = 1f + p.Scale * s; ch.PulseXZ = 1f - 0.5f * p.Scale * s; break;
            case IdleVerb.CorePulse: ch.IdleEmit = p.Emit * (0.5f + 0.5f * s); break;
            case IdleVerb.Sway: ch.Roll += p.RollDeg * s; break;
            case IdleVerb.HoverBob: ch.Bob = p.Amp * _unit * s; break;
            case IdleVerb.WeightShift: ch.Shift = p.Shift * _unit * s; break;
            case IdleVerb.Wobble: ch.Wobble = p.YawDeg * s; break;
        }
    }

    private void GaitChannels(ref BodyCh ch, in Tick t)
    {
        switch (_gait)
        {
            case GaitKind.Hop:
            {
                // 5.6 Hop: stretch at λ = 0.5 with y offset height·Unit·sin(πλ); squash on [0, 0.12]; between them
                // the pair is interpolated, stretch back toward the next landing's squash.
                var l = HopLambda;
                var sq = _table.Squash ?? (1f, 1f);
                var st = _table.Stretch ?? (1f, 1f);
                (float Y, float XZ) sc;
                if (l <= 0.12f) sc = sq;
                else if (l <= 0.5f) sc = LerpPair(sq, st, (l - 0.12f) / 0.38f);
                else sc = LerpPair(st, sq, (l - 0.5f) / 0.5f);
                ch.HopY = sc.Y; ch.HopXZ = sc.XZ;
                ch.Hop = (_table.Height ?? 0f) * _unit * MathF.Sin(MathF.PI * l);
                break;
            }
            case GaitKind.Hover:
                ch.Pitch -= MathF.Min(_table.LeanMaxDeg ?? 0f, (_table.LeanDegPerUnit ?? 0f) * _vS / MathF.Max(_unit, 1e-4f));
                break;
            case GaitKind.Biped:
            {
                // 5.6's pelvis roll pelvisRollDeg·sin(2πφ), read in the legs' phase frame: φ + instancePhase, the
                // phase the phase-0 leg walks at (λ_i = frac(φ + phase_i + instancePhase)). The roll belongs to the
                // stride, so the instance phase that offsets every leg offsets it too (spec_errata). Read on bare
                // φ, the roll kept its phase-0 timing while the legs moved: at instance phase 0.75 the landing
                // foot's hip rode a full roll high, every mid-stance plant landed at strain 1.06 and was re-stepped
                // at once, and that step shared the air with the other foot's gait swing - both golem feet up in
                // every step.
                var ph = _phi + _phaseSeed;
                ch.Roll += (_table.PelvisRollDeg ?? 0f) * MathF.Sin(2f * MathF.PI * (float)(ph - Math.Floor(ph)));
                break;
            }
        }
        if (t.In.People is { } p) ch.Pitch -= PeopleLeanDeg(p);   // people-layer: the run's forward lean (a negative pitch tips the front down)
        // Pelvis (A0): the mean plant height difference over planted feet, clamped, times the gain.
        if (_legged && _lod == BodyLod.A0 && _plantsInit)
        {
            var sum = 0f; var cnt = 0;
            var rest = t.In.RootWorld.Y + t.In.GroundOffset;
            foreach (var leg in _legs)
                if (leg.Mode == FootMode.Stance) { sum += leg.Plant.Y - (rest + leg.Leg.FootRest.Y); cnt++; }
            if (cnt > 0)
            {
                var f = _a.Feet;
                ch.Pelvis = Math.Clamp(sum / cnt, -f.PelvisDropMax * _rig.LegLength, f.PelvisRiseMax * _rig.LegLength) * f.PelvisGain;
            }
        }
        // Slope tilt (5.6) from the HMesh gradient at the root, along the body's forward and right.
        if (t.Ground is not null)
        {
            var e = 0.25f;
            var fwd = Rot(YawQ(_psi), Vector3.Right);
            var right = Rot(YawQ(_psi), Vector3.Back);
            var r0 = t.In.RootWorld;
            var gf = (t.GroundAt(r0.X + fwd.X * e, r0.Z + fwd.Z * e, 0f) - t.GroundAt(r0.X - fwd.X * e, r0.Z - fwd.Z * e, 0f)) / (2f * e);
            var gr = (t.GroundAt(r0.X + right.X * e, r0.Z + right.Z * e, 0f) - t.GroundAt(r0.X - right.X * e, r0.Z - right.Z * e, 0f)) / (2f * e);
            var max = _a.SlopeTiltMaxDeg;
            ch.Pitch += Math.Clamp(Mathf.RadToDeg(MathF.Atan(gf)) * _a.SlopeTiltGain, -max, max);
            ch.Roll += Math.Clamp(-Mathf.RadToDeg(MathF.Atan(gr)) * _a.SlopeTiltGain, -max, max);
        }
        // Knockback skid (5.6): tilt away from the skid direction.
        if (t.Knock && _skid.LengthSquared() > 1e-12f)
        {
            var d = Rot(Inv(YawQ(_psi)), new Vector3(_skid.X, 0f, _skid.Y)).Normalized();
            ch.Pitch += d.X * _a.Feet.SkidTiltDeg;
            ch.Roll += -d.Z * _a.Feet.SkidTiltDeg;
        }
    }

    private static (float Y, float XZ) LerpPair((float Y, float XZ) a, (float Y, float XZ) b, float t)
        => (a.Y + (b.Y - a.Y) * t, a.XZ + (b.XZ - a.XZ) * t);

    /// <summary>The attack layer's body channels this tick, through 5.7.2's timeline.</summary>
    private AttackCh AttackBody(ref Tick t)
    {
        if (!_attackActive || _attack is null) return AttackCh.Rest;
        switch (t.Phase)
        {
            case BodyAttackPhase.Windup:
                return AttackCh.Lerp(AttackCh.Rest, StrikeBody(t, 0f, t.CoilB), (float)SweepTiming.Shape(t.W, SweepEase.InOut));
            case BodyAttackPhase.Active:
                return StrikeBody(t, t.U, t.CoilB * (1f - t.U));
            case BodyAttackPhase.Recovery:
                return AttackCh.Lerp(StrikeBody(t, 1f, 0f), AttackCh.Rest, Smooth01(t.R));
            default:
                return AttackCh.Rest;
        }
    }

    /// <summary>
    /// strikePose(u) + coil(c) for the body-level terms of 5.7.3. The coil crouch (0.04·refDim·Unit·c) applies
    /// to every style. Spin, Stomp and Brace "use their own cocked values, scaled by c_b": their (1 − k) terms
    /// are multiplied by c_b throughout, so a 60 ms windup cocks 0.4 as far and the windup-to-active boundary
    /// stays continuous (see spec_errata).
    /// </summary>
    private AttackCh StrikeBody(in Tick t, float u, float coil)
    {
        var p = _params;
        var k = KAt(t.In, u);
        var cb = t.CoilB;
        var ac = AttackCh.Rest;
        ac.Y = -0.04f * _unit * coil;
        var lunge = Math.Clamp(_a.LungeVS * _vs, _a.LungeTiles.Lo, _a.LungeTiles.Hi);
        ac.Lean = (p.Lean ?? 0f) * lunge * (LeanIsLinear(t.In) ? k : MathF.Sin(MathF.PI * k));
        switch (_attack!.Value.Style)
        {
            case StrikeStyle.Brace:
                ac.Pitch = (p.LeanBackDeg ?? 0f) * cb * (1f - k) - (p.ThrustDeg ?? 0f) * k;
                ac.Emit = (p.EmitPulse ?? 0f) * k * (1f - k) * 4f;
                break;
            case StrikeStyle.Stomp:
                if (_stompLeg >= 0) ac.Pitch = (p.PitchDeg ?? 0f) * cb * (1f - k);
                else ac.Y += (p.Lift ?? 0f) * _unit * cb * (1f - k);
                break;
            case StrikeStyle.Surge:
                ac.Y += (p.Lift ?? 0f) * _unit * (1f - k) - (p.Drop ?? 0f) * (p.Lift ?? 0f) * _unit * k;
                break;
            case StrikeStyle.Bulge:
                // Bulge's own coil compresses at w = 1: xz = 1 − coilXZ, y = 1 + coilY (scaled by the coil depth).
                ac.BulgeXZ = 1f + (p.XZ ?? 0f) * k - (p.CoilXZ ?? 0f) * coil;
                ac.BulgeY = 1f + (p.Y ?? 0f) * k + (p.CoilY ?? 0f) * coil;
                break;
        }
        // The landing (Stomp and Surge) triggers once, the tick k first reaches 0.95 in the active phase.
        if (t.Phase == BodyAttackPhase.Active && !_landed && k >= 0.95f && u == t.U
            && _attack.Value.Style is StrikeStyle.Stomp or StrikeStyle.Surge)
        {
            _landed = true;
            if (p.LandSquash is { } ls) { _landSquash = ls; _landT = 0f; }
            if (_stompLeg >= 0) { _legs[_stompLeg].Mode = FootMode.Stance; _legs[_stompLeg].Plant = Home(t, _legs[_stompLeg]); }
        }
        return ac;
    }

    private void HitChannels(ref BodyCh ch, in Tick t)
    {
        var h = _a.Hit;
        var tt = _hitT;
        if (tt < 10f && _hitDirWorld != Vector3.Zero)
        {
            // Squash along −dirBody: in over inSec, out over outSec.
            var e = tt < h.InSec ? tt / MathF.Max(h.InSec, 1e-4f) : MathF.Max(0f, 1f - (tt - h.InSec) / MathF.Max(h.OutSec, 1e-4f));
            var sq = _hitCrit ? h.CritSquash : h.Squash;
            ch.HitAlong = 1f + (sq.Along - 1f) * e;
            ch.HitAcross = 1f + (sq.Across - 1f) * e;
            ch.HitAxisBody = Rot(Inv(YawQ(_psi)), _hitDirWorld);
        }
        if (tt < 10f && _hitDir3 != Vector3.Zero && !t.Knock)
        {
            // Offset along dirBody, suppressed while Knockback (5.8); its y is 5.11's hitOffset.y.
            var off = (h.OffsetVS.Lo + (h.OffsetVS.Hi - h.OffsetVS.Lo) * Math.Clamp(4f * _hitDmg, 0f, 1f)) * _vs;
            ch.HitOffsetWorld = _hitDir3 * (off * HitEnvelope(tt));
        }
    }

    private float HitEnvelope(float tt)
    {
        var h = _a.Hit;
        if (tt < h.OffsetInSec) return SmoothStep(0f, h.OffsetInSec, tt);
        return 1f - SmoothStep(h.OffsetInSec, h.OffsetOutSec, tt);
    }

    private static float SmoothStep(float a, float b, float x)
    {
        if (b <= a) return x >= b ? 1f : 0f;
        return Smooth01((x - a) / (b - a));
    }

    private void StatusChannels(ref BodyCh ch, in Tick t)
    {
        if (t.In.Ai == BodyAiState.Flee) ch.Pitch -= _a.Flee.TiltDeg;
    }

    // =========================================================================================================
    // The body transform (spec 5.11)
    // =========================================================================================================

    private Quaternion TiltQ(in BodyCh ch) => Mul(AxisDeg(Vector3.Back, ch.Pitch), AxisDeg(Vector3.Right, ch.Roll));

    private Transform3D ComposeBodyLocal(ref Tick t, bool countClamps)
    {
        var ch = _ch;
        _wobble = ch.Wobble;
        var y = t.In.GroundOffset - _rig.Crouch + ch.Pelvis + ch.Bob + ch.Hop + ch.AttackY + ch.HitOffsetWorld.Y + DeathY() + SpawnRise();
        var yaw = YawQ(_psi + ch.Wobble);
        var lean = Rot(YawQ(_psi), new Vector3(ch.Lean, 0f, ch.Shift));   // the drawn lean (LimitLean)
        var trans = new Vector3(lean.X + ch.HitOffsetWorld.X, y, lean.Z + ch.HitOffsetWorld.Z);

        // S: the live channels multiply and are clamped per axis (along the hit axis, across it, vertical);
        // the death channels multiply after the clamp, unclamped (D6).
        var xz = ch.BulgeXZ * ch.HopXZ * ch.PulseXZ * ch.LandXZ;
        var yy = ch.BulgeY * ch.HopY * ch.BreathY * ch.PulseY * ch.LandY;
        var along = xz * ch.HitAlong;
        var across = xz * ch.HitAcross;
        var vert = yy * ch.HitAcross;
        along = ClampScale(along, countClamps); across = ClampScale(across, countClamps); vert = ClampScale(vert, countClamps);
        var (dy, dxz) = DeathScale();
        var ax = new Vector3(ch.HitAxisBody.X, 0f, ch.HitAxisBody.Z);
        ax = ax.LengthSquared() > 1e-12f ? ax.Normalized() : Vector3.Right;
        // Horizontal: across·(I − aaᵀ) + along·aaᵀ; vertical: vert.
        Basis s = new(
            new Vector3(across + (along - across) * ax.X * ax.X, 0f, (along - across) * ax.Z * ax.X) * dxz,
            new Vector3(0f, vert * dy, 0f),
            new Vector3((along - across) * ax.X * ax.Z, 0f, across + (along - across) * ax.Z * ax.Z) * dxz);

        var tilt = TiltQ(ch);
        var death = DeathAffine();
        return new Transform3D(new Basis(yaw), trans) * death * new Transform3D(new Basis(tilt) * s, Vector3.Zero);
    }

    private float _leanWant;

    /// <summary>
    /// 5.7.3's lean "moves the hips over planted feet; a foot the lean would over-reach takes a catch-up step, so
    /// no leg detaches". Stepping is rate-bound (settleStepSec per step, ⌈legs/2⌉ feet airborne): beast_lunge's
    /// 0.3-tile lean on a VS 1 wolf arrives in about 14 ticks, faster than four feet can re-plant, so the literal
    /// lean would pull stance feet off their plants. The drawn lean is therefore limited to what every planted
    /// foot can reach at strainMax, while the homes the catch-up steps aim for carry the full lean the attack
    /// wants (BodyOffsetWorld); the drawn body reaches it as the feet arrive. Presentation only: the carrier and
    /// the hurtbox never read it.
    /// </summary>
    private void LimitLean(ref Tick t)
    {
        if (!_legged || _dead || _lod != BodyLod.A0 || !_plantsInit || MathF.Abs(_ch.Lean) < 1e-7f) return;
        var want = _ch.Lean;
        var f = Rot(YawQ(_psi), Vector3.Right);
        float lo = float.NegativeInfinity, hi = float.PositiveInfinity;
        foreach (var leg in _legs)
        {
            if (leg.Mode != FootMode.Stance) continue;
            var a = leg.Plant + Rot(YawQ(_psi), leg.Leg.AnkleOffset);
            // The hip with no lean: this tick's hip (last posed pose) less the wanted lean along the facing.
            var h0 = JsToWorld(t, _global[leg.Leg.Hip].Origin) - f * want;
            // A hair inside strainMax: the hips here are last pose's, the queue measures this pose's.
            var r = leg.D0 + (_a.Feet.StrainMax - 0.005f) * (leg.Leg.IkReach - leg.D0);
            var w = a - h0;
            var b = w.Dot(f);
            var disc = b * b - w.LengthSquared() + r * r;
            if (disc < 0f) continue;              // already out of reach whatever the lean: stepping is its only fix
            var sq = MathF.Sqrt(disc);
            lo = MathF.Max(lo, b - sq); hi = MathF.Min(hi, b + sq);
        }
        if (!(lo <= hi)) return;
        var got = Math.Clamp(want, MathF.Min(lo, 0f), MathF.Max(hi, 0f));
        if (got == want) return;
        _ch.Lean = got;
        _bodyLocal = ComposeBodyLocal(ref t, countClamps: false);
    }

    private float ClampScale(float v, bool count)
    {
        var lo = _a.ScaleClamp.Lo; var hi = _a.ScaleClamp.Hi;
        if (hi <= lo) return v;
        if (v < lo - 1e-6f || v > hi + 1e-6f) { if (count) _stats.ScaleClamps++; return Math.Clamp(v, lo, hi); }
        return v;
    }

    private float SpawnRise()
    {
        if (_reason == SpawnReason.Streamed) return 0f;
        var m = Math.Clamp(_timeAlive / MathF.Max(_a.Spawn.MaterializeSec, 1e-4f), 0f, 1f);
        return -_a.Spawn.RiseRef * _unit * (1f - m);
    }

    private float SpawnDissolve()
    {
        if (_reason == SpawnReason.Streamed) return 0f;
        return 1f - Math.Clamp(_timeAlive / MathF.Max(_a.Spawn.MaterializeSec, 1e-4f), 0f, 1f);
    }

    // =========================================================================================================
    // Death (spec 5.10)
    // =========================================================================================================

    private BodyConfig.DeathVerbParams VerbRow() => _a.DeathVerbs.TryGetValue(_r.Death, out var p) ? p : new BodyConfig.DeathVerbParams();

    /// <summary>The verb's own progress: ease-out over deathVerbs.&lt;Verb&gt;.sec.</summary>
    private float VerbE()
    {
        if (!_dead) return 0f;
        var x = Math.Clamp(_deathT / MathF.Max(VerbRow().Sec, 1e-3f), 0f, 1f);
        return 1f - (1f - x) * (1f - x);
    }

    private static float Sign0(float v) => v < 0f ? -1f : 1f;   // sign(0) = +1 throughout (5.10)

    private float DeathY()
    {
        if (!_dead) return 0f;
        var v = VerbRow(); var e = VerbE();
        return _r.Death switch
        {
            DeathVerb.Crumble => -v.Sink * _unit * e,
            DeathVerb.Disperse => v.Rise * _unit * e,
            _ => 0f,
        } + _deathLift;
    }

    private (float Y, float XZ) DeathScale()
    {
        if (!_dead) return (1f, 1f);
        var v = VerbRow(); var e = VerbE();
        return _r.Death switch
        {
            DeathVerb.Melt => (1f + (v.Y - 1f) * e, 1f + (v.XZ - 1f) * e),
            DeathVerb.Shrink => (1f - e, 1f - e),
            _ => (1f, 1f),
        };
    }

    /// <summary>R_death of 5.11: a rotation about the support edge on the fall side (topples) or the root.</summary>
    private Transform3D DeathAffine()
    {
        var (pivot, q) = DeathPivotRot();
        return About(pivot, q);
    }

    private Quaternion DeathRot() => DeathPivotRot().Rot;

    private (Vector3 Pivot, Quaternion Rot) DeathPivotRot()
    {
        if (!_dead) return (Vector3.Zero, Id);
        var v = VerbRow(); var e = VerbE();
        var ground = _rig.Crouch;   // the ground in the joint-space frame the body is lowered into
        switch (_r.Death)
        {
            case DeathVerb.ToppleSide:
            {
                // Roll about body X by deg·sign(−kb.z): up tips toward −kb.z, and a killer straight ahead or
                // behind rolls it toward +Z (sign(0) = +1), pivoting on the support edge on that side.
                var s = Sign0(-_kb.Z);
                return (new Vector3(0f, ground, s * SideSupport(s)), AxisDeg(Vector3.Right, v.Deg * s * e));
            }
            case DeathVerb.ToppleBack:
            {
                // A positive rotation about body Z carries up toward −X, so a body killed from the front falls
                // backward; the pivot is the support edge on the fall side.
                var s = Sign0(_kb.X);
                return (new Vector3(-s * BackSupport(-s), ground, 0f), AxisDeg(Vector3.Back, v.Deg * s * e));
            }
            case DeathVerb.Unravel:
                // 5.10: Unravel topples back "by ToppleBack's sign rule", but only ToppleSide and ToppleBack pivot on
                // a support edge - "every other verb pivots about the root".
                return (Vector3.Zero, AxisDeg(Vector3.Back, v.ToppleDeg * Sign0(_kb.X) * e));
            case DeathVerb.Curl:
                // 5.10 writes Curl as "roll rollDeg" with no sign rule (it is not a topple, so "away from the
                // killer" does not bind it): a positive roll about body X, which tips up toward +Z.
                return (Vector3.Zero, AxisDeg(Vector3.Right, v.RollDeg * e));
            case DeathVerb.Crumble:
                return (Vector3.Zero, AxisDeg(Vector3.Back, -v.PitchDeg * e));
            default:
                return (Vector3.Zero, Id);
        }
    }

    private static Transform3D About(Vector3 pivot, Quaternion q)
        => new Transform3D(Basis.Identity, pivot) * new Transform3D(new Basis(q), Vector3.Zero) * new Transform3D(Basis.Identity, -pivot);

    /// <summary>W of ToppleSide: the largest |footRest.z| of the legs on the fall side; legless, half the MASS
    /// bounds' half-width (5.10, literally).</summary>
    private float SideSupport(float side)
    {
        var w = 0f; var any = false;
        foreach (var leg in _rig.Legs)
            if (Sign0(leg.FootRest.Z) == side) { w = MathF.Max(w, MathF.Abs(leg.FootRest.Z)); any = true; }
        return any ? w : 0.5f * (_rig.Rest.MassBounds.Size.Z * 0.5f);
    }

    /// <summary>L of ToppleBack: the largest |footRest.x| of the legs on the fall side; legless, half the MASS
    /// bounds' half-length.</summary>
    private float BackSupport(float side)
    {
        var l = 0f; var any = false;
        foreach (var leg in _rig.Legs)
            if (Sign0(leg.FootRest.X) == side) { l = MathF.Max(l, MathF.Abs(leg.FootRest.X)); any = true; }
        return any ? l : 0.5f * (_rig.Rest.MassBounds.Size.X * 0.5f);
    }

    private void GroundClamp(ref Tick t)
    {
        // 5.10: after the verb's transform the support samples are posed by CPU linear-blend skinning and the
        // body lifted by max(0, groundAt − lowestSample), so no part of a corpse ends below the terrain.
        if (_r.Death is not (DeathVerb.ToppleSide or DeathVerb.ToppleBack or DeathVerb.Curl or DeathVerb.Collapse or DeathVerb.Unravel)) return;
        if (_rig.Rest.Support.Length == 0) return;
        var lift = 0f;
        var fallback = t.In.RootWorld.Y + t.In.GroundOffset;
        foreach (var s in _rig.Rest.Support)
        {
            var w = PoseSample(s);
            var g = t.GroundAt(w.X, w.Z, fallback);
            lift = MathF.Max(lift, g - w.Y);
        }
        if (lift > 0f)
        {
            _deathLift = lift;
            _bodyLocal = ComposeBodyLocal(ref t, countClamps: false);
        }
    }

    /// <summary>A rest support sample posed by linear-blend skinning, world space.</summary>
    internal Vector3 PoseSample(SupportSample s)
    {
        var p = Vector3.Zero;
        p += Skin(s.B0, s.W0, s.Pos); p += Skin(s.B1, s.W1, s.Pos); p += Skin(s.B2, s.W2, s.Pos); p += Skin(s.B3, s.W3, s.Pos);
        return _rootNow + _bodyLocal * p;
    }

    private Vector3 Skin(int b, float w, Vector3 pos)
        => w == 0f || b < 0 || b >= _n ? Vector3.Zero : w * (_global[b] * (_rig.Binds[b] * pos));


    // =========================================================================================================
    // Joints (5.4a composition, 5.6 gait, 5.7 attack, 5.8, 5.9, 5.10)
    // =========================================================================================================

    private void ComposeJoints(ref Tick t)
    {
        if (_dead) { DeathJoints(); return; }

        // rest -> gait (non-leg) -> idle, on every joint; legs are solved after, from these parents.
        Array.Copy(_rest, _base, _n);
        if (t.In.People is { } p) PeopleRestSplay(p);   // people-layer: the A-pose lowered to the family's splay (D78), before the swing
        GaitJoints(t);
        IdleJoints();
        Array.Copy(_base, _local, _n);
        Array.Clear(_owned);

        if (_attackActive && _attack is not null) AttackJoints(ref t);
        HitStatusJoints(t);
        for (var j = 1; j < _n; j++)
            if (!IsLegJoint(j)) _local[j] = Clamp(_local[j], _rig.Limits[j], _rig.TwistAxis(j));
        _rig.Fk(_local, _global);

        if (_legged) SolveLegs(ref t);
        for (var j = 1; j < _n; j++) _local[j] = Clamp(_local[j], _rig.Limits[j], _rig.TwistAxis(j));
        _rig.Fk(_local, _global);
        if (t.In.People is { } pp) PeoplePost(t, pp);   // people-layer: look, airborne, arms (grip, bow, gestures), after the final clamp
    }

    private bool IsLegJoint(int j)
    {
        var c = _rig.ChainOfJoint(j);
        return c >= 0 && _legOfChain[c] >= 0 && _legged;
    }

    /// <summary>Rotation that tips joint <paramref name="j"/>'s segment up by <paramref name="deg"/> (negative:
    /// down), about the horizontal axis perpendicular to it; a vertical segment has no tip-up axis.</summary>
    private Quaternion TipPitch(int j, float deg)
    {
        var dir = _rig.TwistAxis(j);
        var ax = dir.Cross(Vector3.Up);
        return ax.LengthSquared() < 1e-8f ? Id : AxisDeg(ax, deg);
    }

    private void Post(Quaternion[] arr, int j, Quaternion q) => arr[j] = Norm(Mul(arr[j], q));

    private void GaitJoints(in Tick t)
    {
        switch (_gait)
        {
            case GaitKind.Biped:
            {
                // 5.6: arms counter-swing armSwingDeg·sin(2π(φ + 0.5)) about body Z at the shoulder, φ read in the
                // legs' phase frame like the pelvis roll (φ + instancePhase): arms counter-swing the legs they
                // belong to, so the instance phase that offsets the legs offsets the arms too.
                var amp = _table.ArmSwingDeg ?? 0f;
                if (t.In.People is { } p) amp = PeopleArmSwing(p, amp);   // people-layer: the walk's swing or the run's pump
                var sw = amp * MathF.Sin(2f * MathF.PI * (float)(_phi + _phaseSeed + 0.5));
                foreach (var c in _armChains)
                {
                    var ch = _rig.Chains[c];
                    if (ch.Joints.Length == 0) continue;
                    var side = ch.Tip.Z < 0f ? -1f : 1f;
                    Post(_base, ch.Joints[0], AxisDeg(Vector3.Back, sw * side));
                }
                break;
            }
            case GaitKind.Slither:
            {
                var joints = new List<int>();
                foreach (var ch in _rig.Chains) if (ch.Role == BoneRole.Spine) joints.AddRange(ch.Joints);
                foreach (var c in _tailChains) joints.AddRange(_rig.Chains[c].Joints);
                var n = Math.Max(1, joints.Count);
                var wl = MathF.Max((_table.Wavelength ?? 1f) * _unit, 1e-4f);
                var amp = _table.AmplitudeDeg ?? 0f;
                var sum = 0f;
                for (var k = 0; k < joints.Count; k++)
                {
                    var yaw = amp * MathF.Sin(2f * MathF.PI * (_dist / wl - (float)k / n));
                    Post(_base, joints[k], AxisDeg(Vector3.Up, yaw));
                    if (IsSpine(joints[k])) sum += yaw;
                }
                // The head counter-yaws by −50% to stay pointed.
                foreach (var c in _headChains)
                    if (_rig.Chains[c].Joints.Length > 0) Post(_base, _rig.Chains[c].Joints[0], AxisDeg(Vector3.Up, -0.5f * sum));
                break;
            }
            case GaitKind.Hover:
            {
                var i = 0;
                foreach (var ch in _rig.Chains)
                    if (BodyRules.IsLegRole(ch.Role) && ch.Joints.Length > 0)
                        Post(_base, ch.Joints[0], AxisDeg(Vector3.Back,
                            (_table.DangleDeg ?? 0f) * MathF.Sin(2f * MathF.PI * _dist / MathF.Max(_unit, 1e-4f) + MathF.PI * i++)));
                break;
            }
        }
    }

    private void IdleJoints()
    {
        var p = IdleRow();
        var s = Wave(p.Hz);
        switch (_r.Idle)
        {
            case IdleVerb.Breathe:
            {
                if (_spineJoints.Length > 0)
                {
                    var each = p.SpinePitchDeg * s / _spineJoints.Length;
                    foreach (var j in _spineJoints) Post(_base, j, AxisDeg(Vector3.Back, each));
                }
                foreach (var c in _tailChains)
                {
                    var js = _rig.Chains[c].Joints;
                    for (var k = 0; k < js.Length; k++)
                        Post(_base, js[k], AxisDeg(Vector3.Up,
                            p.TailSwayDeg * MathF.Sin(2f * MathF.PI * p.TailHz * _clock - MathF.PI * k / (2f * js.Length))));
                }
                break;
            }
            case IdleVerb.Twitch:
            {
                // 5.4a: windows of everySec on the body clock; a stream seeded per window decides and picks a side.
                var every = MathF.Max(p.EverySec, 1e-3f);
                var n = (long)MathF.Floor(_clock / every);
                var seed = new StableSeed($"{_r.EnemyId}:twitch:{n}");
                if (seed.Next() < p.Chance)
                {
                    var sign = seed.Sign();
                    var frac = _clock / every - n;
                    var f = Math.Clamp(frac / MathF.Max(p.FlickFrac, 1e-4f), 0f, 1f);
                    var yaw = sign * p.Deg * MathF.Sin(MathF.PI * f);
                    var chains = _antennaChains.Count > 0 ? _antennaChains : _mandibleChains.Count > 0 ? _mandibleChains : _headChains.Take(1).ToList();
                    foreach (var c in chains)
                        if (_rig.Chains[c].Joints.Length > 0) Post(_base, _rig.Chains[c].Joints[0], AxisDeg(Vector3.Up, yaw));
                }
                break;
            }
            case IdleVerb.Writhe:
            {
                var chains = _writheChains.Count > 0 ? _writheChains : _tailChains;
                foreach (var c in chains)
                {
                    var ch = _rig.Chains[c];
                    var off = 2f * MathF.PI * StableSeed.Hash01($"{_r.EnemyId}:{ch.Bone}");
                    for (var k = 0; k < ch.Joints.Length; k++)
                    {
                        var a = p.Deg * MathF.Sin(2f * MathF.PI * p.Hz * _clock + off + 0.9f * k);
                        Post(_base, ch.Joints[k], AxisDeg(k % 2 == 0 ? Vector3.Back : Vector3.Up, a));
                    }
                }
                break;
            }
        }
    }

    private void HitStatusJoints(in Tick t)
    {
        // 5.8 flinch and shiver, 5.9 stun droop and flee, on chains the attack layer does not own.
        if (_spineJoints.Length > 0)
        {
            if (_hitT < 10f && _hitDirWorld != Vector3.Zero)
            {
                var dirBody = Rot(Inv(YawQ(_psi)), _hitDirWorld);
                var ax = Vector3.Up.Cross(dirBody);
                var each = _a.Hit.FlinchDeg * HitEnvelope(_hitT) / _spineJoints.Length;
                foreach (var j in _spineJoints) if (!_owned[j]) Post(_local, j, AxisDeg(ax, each));
            }
            if (_shiverT < _a.Hit.ShiverSec)
            {
                var each = _a.Hit.ShiverDeg * MathF.Sin(2f * MathF.PI * _a.Hit.ShiverHz * _shiverT) / _spineJoints.Length;
                foreach (var j in _spineJoints) if (!_owned[j]) Post(_local, j, AxisDeg(Vector3.Right, each));
            }
        }
        if (t.In.Stunned)
        {
            foreach (var c in _headChains.Concat(_armChains))
            {
                var js = _rig.Chains[c].Joints;
                if (js.Length > 0 && !_owned[js[0]]) Post(_local, js[0], TipPitch(js[0], -_a.Status.StunDroopDeg));
            }
        }
        if (t.In.Ai == BodyAiState.Flee)
        {
            foreach (var c in _headChains)
            {
                var js = _rig.Chains[c].Joints;
                if (js.Length > 0 && !_owned[js[0]]) Post(_local, js[0], TipPitch(js[0], _a.Flee.HeadDeg));
            }
            foreach (var c in _tailChains)
            {
                var js = _rig.Chains[c].Joints;
                if (js.Length > 0 && !_owned[js[0]]) Post(_local, js[0], TipPitch(js[0], _a.Flee.TailDeg));
            }
        }
    }

    private Vector3 KneeAxisOf(LegState leg)
    {
        var h = _global[leg.Leg.Hip].Origin; var k = _global[leg.Leg.Knee].Origin; var a = _global[leg.Leg.Ankle].Origin;
        var n = (k - h).Cross(a - k);
        return n.LengthSquared() > 1e-10f ? n.Normalized() : new Vector3(0f, 0f, leg.Side);
    }

    private void DeathJoints()
    {
        // 5.10: the base is the rest pose plus the verb's joint angles (scaled by its eased progress); what was
        // posed at BeginDeath blends into it over fallSec. Plants and IK are released.
        var v = VerbRow(); var e = VerbE();
        Array.Copy(_rest, _base, _n);
        void Knees(float deg)
        {
            foreach (var leg in _legs) Post(_base, leg.Leg.Knee, AxisDeg(leg.KneeAxis, deg * e));
        }
        void SpinePitch(float deg)
        {
            if (_spineJoints.Length == 0) return;
            foreach (var j in _spineJoints) Post(_base, j, AxisDeg(Vector3.Back, -deg * e / _spineJoints.Length));
        }
        switch (_r.Death)
        {
            case DeathVerb.ToppleSide:
                Knees(v.KneeDeg);
                foreach (var c in _neckChains) if (_rig.Chains[c].Joints.Length > 0) Post(_base, _rig.Chains[c].Joints[0], TipPitch(_rig.Chains[c].Joints[0], v.NeckDeg * e));
                break;
            case DeathVerb.ToppleBack: Knees(v.KneeDeg); break;
            case DeathVerb.Curl: Knees(v.KneeDeg); break;
            case DeathVerb.Collapse: Knees(v.KneeDeg); SpinePitch(v.SpinePitchDeg); break;
            case DeathVerb.Unravel:
                foreach (var c in _writheChains)
                    foreach (var j in _rig.Chains[c].Joints) Post(_base, j, TipPitch(j, v.TendrilPitchDeg * e));
                break;
        }
        var b = Smooth01(_deathT / MathF.Max(_a.Death.FallSec, 1e-3f));
        for (var j = 0; j < _n; j++) _local[j] = Slerp(_snap[j], _base[j], b);
        for (var j = 1; j < _n; j++) _local[j] = Clamp(_local[j], _rig.Limits[j], _rig.TwistAxis(j));
        _rig.Fk(_local, _global);
    }

    // ---- frames -------------------------------------------------------------------------------------------

    private Vector3 JsToWorld(in Tick t, Vector3 p) => t.In.RootWorld + _bodyLocal * p;

    private Vector3 WorldToJs(in Tick t, Vector3 w) => AffineInverse(_bodyLocal) * (w - t.In.RootWorld);

    /// <summary>The ground frame: yaw-only at the root, lifted to the HMesh (GroundOffset). A1 targets, the
    /// body-frame aim and F(u) live here.</summary>
    private Vector3 GroundFrameToWorld(in Tick t, Vector3 p)
        => t.In.RootWorld + new Vector3(0f, t.In.GroundOffset, 0f) + Rot(YawQ(_psi + _wobble), p);

    private Vector3 WorldToGroundFrame(in Tick t, Vector3 w)
        => Rot(Inv(YawQ(_psi + _wobble)), w - t.In.RootWorld - new Vector3(0f, t.In.GroundOffset, 0f));

    private Vector3 JsToBf(in Tick t, Vector3 p) => WorldToGroundFrame(t, JsToWorld(t, p));
    private Vector3 BfToJs(in Tick t, Vector3 p) => WorldToJs(t, GroundFrameToWorld(t, p));
    private Vector3 BfDirToJs(in Tick t, Vector3 d) => BfToJs(t, d) - BfToJs(t, Vector3.Zero);

    private static Transform3D AffineInverse(Transform3D m)
    {
        var b = m.Basis;
        var det = b.Determinant();
        if (!(MathF.Abs(det) > 1e-12f)) return new Transform3D(Basis.Identity, -m.Origin);
        var inv = b.Inverse();
        return new Transform3D(inv, inv * -m.Origin);
    }

    /// <summary>The rotation inside BodyLocal after the yaw (R_death·R_tilt): a leveled lower segment's
    /// joint-space orientation is its inverse, so the foot stays level in the world (5.6 IK).</summary>
    private Quaternion LevelRot()
    {
        var tilt = TiltQ(_ch);
        return Inv(Norm(Mul(DeathRot(), tilt)));
    }

    // ---- legs --------------------------------------------------------------------------------------------

    private void SolveLegs(ref Tick t)
    {
        var level = LevelRot();
        if (t.Knock)
        {
            // Knockback skid (5.6): stance feet are body-locked at their A1 targets at their current λ and travel
            // with the body instead of stretching. Locked in the JOINT frame - the frame the skid tilt turns - so a
            // tilted body carries its feet rather than prying them off the ground: each leg then spans exactly what
            // it spans in the rest crouch at a stance excursion, within stanceStrain by the crouch's construction.
            // The world plant follows the target, but a strained leg's clamped IK (level Id) need not reach it, so
            // the skid's end re-seats each stance plant on the posed foot (Progress) before the stance IK holds it.
            foreach (var leg in _legs)
            {
                if (leg.Mode != FootMode.Stance) continue;
                var lambda = (float)(leg.U - Math.Floor(leg.U));
                var footJs = A1Stance(leg, lambda) + new Vector3(0f, _rig.Crouch, 0f);
                leg.Plant = JsToWorld(t, footJs);
                leg.Target = leg.Plant;
                leg.Strain = BodyRig.StrainOf((footJs + leg.Leg.AnkleOffset - _global[leg.Leg.Hip].Origin).Length(), leg.D0, leg.Leg.IkReach);
                SolveLegIk(_local, leg, footJs, Id, clamp: true);
            }
            foreach (var leg in _legs)
                if (leg.Mode is FootMode.Swing or FootMode.CatchUp)
                    SolveLegIk(_local, leg, WorldToJs(t, leg.TargetIsBody ? GroundFrameToWorld(t, leg.Target) : leg.Target), level, clamp: true);
            return;
        }
        // Catch-up queue (A0): strain and horizontal error of every stance foot against this tick's hips.
        if (_lod == BodyLod.A0 && _plantsInit)
        {
            var f = _a.Feet;
            var err = (_settleT >= f.SettleSec ? f.SettleErr : f.StepErr) * _latStride * _unit;
            // ⌈legs/2⌉ airborne, gait swings included. The settle rule walks feet back to rest ONE at a time, but
            // only the feet it queues (plain error against settleErr): a standing attacker is settled, and capping
            // its strained feet at one would leave a lean's other over-reached feet dragging off their plants.
            var maxAir = (int)Math.Ceiling(_legs.Length / 2.0);
            var settled = _settleT >= f.SettleSec;
            var duty = Math.Clamp(_latDuty, 0.01f, 0.99f);
            // Saturated: the foot cannot stay on its plant this tick - strain 1, or (HoldsPlant) an IK its joint
            // limits stop short of the plant below strain 1. It is the one condition that lets a foot past the cap.
            var queue = new List<(LegState Leg, float Err, float Strain, bool Saturated)>();
            foreach (var leg in _legs)
            {
                if (leg.Mode != FootMode.Stance) continue;
                var home = Home(t, leg);
                var e = Horizontal(leg.Plant - home);
                var s = StrainAt(t, leg, leg.Plant);
                leg.Strain = s;
                var saturated = s >= 1f;
                if (leg.SwingDue)
                {
                    // A foot waiting for a slot to lift into its gait swing (LiftDueSwings). The gait outranks a
                    // catch-up step, so it is never queued for one while it waits; on the tick it can no longer hold
                    // its plant - strain 1, or its IK stopped short of the plant by a joint limit (HoldsPlant) -
                    // it lifts anyway: the one sanctioned exception to the cap, the same condition the catch-up
                    // queue below uses. A swing too short to take (TryLiftSwing) is dropped instead, and the queue
                    // steps the foot this same tick (saturated, it is queued whatever its error).
                    if (!saturated && HoldsPlant(t, leg, level)) continue;
                    saturated = true;
                    leg.SwingLate = true;
                    if (TryLiftSwing(leg, duty, overCap: true)) { leg.Target = SwingTarget(t, leg, duty); continue; }
                }
                if (s > f.StrainMax || saturated || e > err || leg.ForceStep) queue.Add((leg, e, s, saturated));
            }
            queue.Sort((a, b) => b.Err.CompareTo(a.Err));
            foreach (var (leg, _, s, saturated) in queue)
            {
                var cap = settled && s <= f.StrainMax && !leg.ForceStep ? Math.Min(maxAir, 1) : maxAir;
                // 5.6's cap over the step's whole flight ("at most ⌈legs/2⌉ feet are airborne at once, gait swings
                // included"): the most OTHER feet in the air on any tick this step flies as a catch-up, not only
                // on this tick. A step admitted on this tick's count alone kept flying into the next gait swing:
                // the gait lifts on its phase, and at instance phases near 0.75 the golem then had both feet up in
                // every step (859 of 5400 PG_PLANTS ticks). Predicted at this tick's rates, like the plant rule;
                // when the rates change mid-step, LiftDueSwings still holds the cap by making the gait lift wait.
                var airborne = PeakAirborneDuring(t, leg, duty);
                // SPEC DEVIATION from 5.6, for the owner (GolemProbe criterion 5, probefix5). 5.6 caps airborne feet
                // at ⌈legs/2⌉ WITH the gait's own swings counted, and a queued foot with no slot is dragged off its
                // plant (a forcedSlide) until one frees. A biped's cap is 1, so its stance foot can never step while
                // the other foot is in its gait swing - and a standing start (feet planted at home, not at the
                // mid-stance prediction) or a 90° corner (plants predicted for the old heading) strains it past 1
                // inside that swing: 24 forced slides in PG_PLANTS=golem_stone. Gait data cannot avoid it: every
                // golem stride 0.20-0.50 x duty 0.55-0.90 x pelvis roll 4/0 forced slides on some instance phase.
                // The quad and hexapod hit the same wall (forced slides on every instance phase of the same walk).
                // So on exactly the tick the cap would force a slide - this foot's strain has reached 1 (read as
                // below) - the step starts anyway; short of that the cap rules as 5.6 writes it. The cost is feet
                // off the ground together for a few ticks (both of the golem's for 24 ticks of the 90 s PG_PLANTS
                // run).
                // The counter below is 5.6's forcedSlide, kept as written: it no longer fires, and reverting the
                // exception here and the saturated lift of a waiting gait foot above restores 5.6 exactly.
                //
                // "Reached 1" is read as "cannot hold its plant" (hexfix): 5.6 defines strain 1 as the point "where
                // the drawn foot would leave its plant" and counts a forced slide only while "the drawn foot [is]
                // pulled off its plant" - strain is its proxy, a hip-to-ankle distance that assumes the only thing
                // stopping the IK is full extension. A joint limit stops it sooner: a hexapod foot waiting through
                // a 540°/s yaw with every slot taken by the other tripod had its hip clamped 35° short at strain
                // 0.887, its drawn foot 0.31 tiles off the plant (0.237 of slide in one tick; see
                // RandomStressHoldsEveryPlant). So a queued foot with no slot whose strain is below 1 is asked the
                // question itself - does its IK, as it will be posed this tick, keep the drawn foot on the plant
                // (HoldsPlant) - and steps when it cannot. Evaluated only here and for a waiting gait foot: nowhere else does the answer change what
                // happens, and a foot with a slot steps anyway.
                if (airborne < cap || saturated || !HoldsPlant(t, leg, level))
                {
                    StartCatchUp(leg, leg.Plant, count: true);
                    leg.OverCap = !(airborne < cap);
                    AdvanceCatchUp(t, leg);
                }
                else if (s >= 1f) _stats.ForcedSlides++;
            }
        }

        foreach (var leg in _legs)
        {
            if (leg.Mode == FootMode.Released) continue;
            var world = leg.TargetIsBody ? GroundFrameToWorld(t, leg.Target) : leg.Target;
            var footJs = WorldToJs(t, world);
            SolveLegIk(_local, leg, footJs, level, clamp: true);
            if (leg.Mode != FootMode.Stance) leg.Strain = 0f;
        }
    }

    private static float Horizontal(Vector3 v) => MathF.Sqrt(v.X * v.X + v.Z * v.Z);

    // ---- 5.6's airborne cap, predicted over a catch-up step's flight -------------------------------------
    //
    // Tick offsets count posed ticks from this one (0). Every prediction runs at this tick's rates: Δφ for the
    // gait (the rate the plant rule predicts mid-stance with), settleStepSec for catch-up steps. Released legs are
    // posed by the attack layer and stay outside the cap, as they always have.

    private const int NeverTick = 1 << 20;
    private const int PredictHorizon = 600;

    /// <summary>The most feet other than <paramref name="cand"/> airborne on any tick of the extra flight a catch-up
    /// step started for it now would add, gait swings included.</summary>
    private int PeakAirborneDuring(in Tick t, LegState cand, float duty)
    {
        var settle = MathF.Max(_a.Feet.SettleStepSec, 1e-3f);
        double dphi = _dPhi;
        // AdvanceCatchUp runs on the tick the step starts, so the step flies from offset 0 until the offset it lands
        // on - or until its phase enters its swing window and StepFeetA0 hands it over to its gait swing. From the
        // handover on the foot flies in the slot its own gait table gives it: the tables never lift more than the
        // cap by themselves, so only the catch-up part of the flight needs a slot of its own.
        var end = Math.Min(LandOffset(0f, 0, t.Dt, settle), NextAt(cand.U, NextLift(cand.U, duty), dphi));
        end = Math.Min(end, PredictHorizon);
        var peak = 0;
        for (var j = 0; j < end; j++)
        {
            var n = 0;
            foreach (var o in _legs)
                if (!ReferenceEquals(o, cand) && AirborneAt(o, j, dphi, duty, t.Dt, settle)) n++;
            peak = Math.Max(peak, n);
        }
        return peak;
    }

    /// <summary>Whether leg <paramref name="o"/> is predicted in the air on offset <paramref name="j"/>: in the flight
    /// it is in now (a gait swing, a catch-up step, or the lift it is waiting for), or in a gait swing of its
    /// table after that.</summary>
    private static bool AirborneAt(LegState o, int j, double dphi, float duty, float dt, float settle)
    {
        int flightEnd;                                 // the offset the flight it is in now lands on (0: none)
        double lift;                                   // the phase of its next table lift after that flight
        switch (o.Mode)
        {
            case FootMode.Swing:
                flightEnd = NextAt(o.U, Math.Floor(o.U) + 1.0, dphi);                 // lands when its phase wraps
                lift = Math.Floor(o.U) + 1.0 + duty;
                break;
            case FootMode.CatchUp:
            {
                var land = LandOffset(o.StepT, 1, dt, settle);
                lift = NextLift(o.U, duty);
                var cross = NextAt(o.U, lift, dphi);
                if (cross < land)
                {
                    // Handed over to its gait swing, which flies on until the phase wraps: one flight.
                    flightEnd = NextAt(o.U, Math.Floor(lift) + 1.0, dphi);
                    lift += 1.0;
                }
                else flightEnd = land;
                break;
            }
            case FootMode.Stance:
                // A foot waiting to lift takes the first slot that frees, so its lift counts as airborne already.
                if (o.SwingDue)
                {
                    flightEnd = NextAt(o.U, Math.Floor(o.U) + 1.0, dphi);
                    lift = Math.Floor(o.U) + 1.0 + duty;
                }
                else { flightEnd = 0; lift = NextLift(o.U, duty); }
                break;
            default:
                return false;                          // Released: posed by the attack layer, outside the cap
        }
        // A flight started past the cap (OverCap) holds no slot, to its landing; every later flight does.
        if (j < flightEnd) return !o.OverCap;
        // Its table swings from there: [lift, wrap), one cycle apart, until one starts after offset j (each later
        // cycle starts later, and a phase that is not advancing never lifts).
        while (true)
        {
            if (j < NextAt(o.U, lift, dphi)) return false;
            if (j < NextAt(o.U, Math.Floor(lift) + 1.0, dphi)) return true;
            lift += 1.0;
        }
    }

    /// <summary>The unwrapped phase of a foot's next entry into its swing window: the level StepFeetA0's crossing
    /// test floor(U - duty) steps over.</summary>
    private static double NextLift(double u, float duty) => Math.Floor(u - duty) + 1.0 + duty;

    /// <summary>The first offset (at least 1) on which the unwrapped phase <paramref name="u"/> reaches
    /// <paramref name="level"/> at Δφ per tick; never when φ is not advancing (φ only moves with travel).</summary>
    private static int NextAt(double u, double level, double dphi)
    {
        if (!(dphi > 0.0)) return NeverTick;
        var j = Math.Ceiling((level - u) / dphi);
        return j >= NeverTick ? NeverTick : Math.Max(1, (int)j);
    }

    /// <summary>The offset a catch-up step with <paramref name="stepT"/> seconds flown lands on, counting from
    /// offset <paramref name="j0"/> for its next advance: AdvanceCatchUp's own arithmetic, repeated.</summary>
    private static int LandOffset(float stepT, int j0, float dt, float settle)
    {
        if (!(dt > 0f)) return NeverTick;
        var st = stepT;
        for (var j = j0; j < PredictHorizon; j++)
        {
            st += dt;
            if (Math.Clamp(st / settle, 0f, 1f) >= 1f) return j;
        }
        return NeverTick;
    }

    /// <summary>5.6's strain for a foot planted at <paramref name="plant"/> (world): the ankle target
    /// P + R(ψ)·ankleOffset against the hip's posed world position.</summary>
    private float StrainAt(in Tick t, LegState leg, Vector3 plant)
    {
        var a = plant + Rot(YawQ(_psi), leg.Leg.AnkleOffset);
        var hip = JsToWorld(t, _global[leg.Leg.Hip].Origin);
        return BodyRig.StrainOf((a - hip).Length(), leg.D0, leg.Leg.IkReach);
    }

    /// <summary>
    /// How far a drawn foot may sit from its plant and still be on it, in tiles: spec 9.1's own plant-hold line.
    /// FootPlantsHoldAtA0, TurnInPlace180KeepsFeetWithinReach and StingDoesNotSkate each hold a planted posed foot
    /// to under 0.005 tiles, so a foot the IK leaves further off than that is by the spec's measure not planted. It
    /// sits above what the IK leaves on feet it holds in ordinary walking (measured, hexfix: in the PG_PLANTS
    /// scenario every golem_stone stance foot is within 3.5e-4 tiles of its plant, and a wolf's within 1e-3 on all
    /// but two foot-ticks, at the switch to the standing turn), and far above float rounding at world coordinates.
    /// </summary>
    private const float PlantHoldTiles = 0.005f;

    /// <summary>
    /// Whether this tick's IK keeps the drawn foot of a stance leg on its plant (5.6: "its IK still reaches"). The
    /// leg is solved exactly as the final leg pass will solve it - its plant as the target, the lower segment level,
    /// every joint clamped to its limit - and the drawn foot (footRest carried by the posed ankle, the point every
    /// plant-slide number measures) is compared with the plant. Strain answers the same question from distance
    /// alone and misses a hip or knee stopped by its limit short of the plant. The solve writes this leg's locals
    /// and globals only, and the final leg pass re-solves every leg from the same parents, so asking changes no pose.
    /// </summary>
    private bool HoldsPlant(in Tick t, LegState leg, Quaternion level)
    {
        var l = leg.Leg;
        SolveLegIk(_local, leg, WorldToJs(t, leg.Plant), level, clamp: true);
        var drawn = JsToWorld(t, _global[l.Ankle] * (l.FootRest - _rig.Pivots[l.Ankle]));
        return (drawn - leg.Plant).Length() <= PlantHoldTiles;
    }

    /// <summary>
    /// Two-bone IK for one leg (5.6, 5.7.3): the foot at <paramref name="footJs"/> (joint space), the lower
    /// segment held at <paramref name="level"/>, so the ankle target is footJs + level·ankleOffset and the
    /// posed foot lands on the target exactly whatever the body's scale.
    /// </summary>
    private void SolveLegIk(Quaternion[] locals, LegState leg, Vector3 footJs, Quaternion level, bool clamp)
    {
        var l = leg.Leg;
        var ankle = footJs + Rot(level, l.AnkleOffset);
        var pole = _gait is GaitKind.Multipod6 or GaitKind.Multipod8
            ? new Vector3(0f, 1f, leg.Side).Normalized()
            : new Vector3(1f, 0f, 0.3f * leg.Side).Normalized();
        // The shipped ankle cone (40°) cannot hold the lower segment level once the shank tilts past it - a wolf
        // fore leg does at every trot plant - and a clamped ankle swings the foot off its plant. The plant wins
        // (D13: plants are world-locked): the ankle is re-aimed through the lower segment's CLAMPED orientation
        // and the two-bone solve repeated, so the foot stays on its target and every joint within its limit;
        // the segment is level whenever its limit allows.
        for (var it = 0; it < 4; it++)
        {
            SolveTwoBone(locals, l.Hip, l.Knee, l.Ankle, ankle, pole, level, clamp);
            if (!clamp) return;
            var next = footJs + Rot(RotOf(_global[l.Ankle].Basis), l.AnkleOffset);
            if ((next - ankle).LengthSquared() < 1e-12f) return;
            ankle = next;
        }
    }

    /// <summary>Writes locals for (j0, j1, j2) so j2 reaches <paramref name="target"/>; j2's global rotation
    /// becomes <paramref name="end"/> (the level foot, or the forearm's own for an arm).</summary>
    private void SolveTwoBone(Quaternion[] locals, int j0, int j1, int j2, Vector3 target, Vector3 pole,
                              Quaternion? end, bool clamp)
    {
        var parent = _rig.Parents[j0];
        var pg = parent >= 0 ? RotOf(_global[parent].Basis) : Id;
        var a = parent >= 0 ? _global[parent] * _rig.RestLocal[j0] : _rig.RestLocal[j0];
        var p = _rig.Pivots;
        var (r0, r1, _) = TwoBone(a, target, pole, p[j0], p[j1], p[j2]);
        var l0 = Norm(Mul(Inv(pg), r0));
        var l1 = Norm(Mul(Inv(r0), r1));
        var l2 = end is { } e ? Norm(Mul(Inv(r1), e)) : Id;
        if (clamp)
        {
            l0 = ClampTrack(l0, j0);
            l1 = ClampTrack(l1, j1);
            l2 = ClampTrack(l2, j2);
        }
        locals[j0] = l0; locals[j1] = l1; locals[j2] = l2;
        // Keep the globals of this chain current for any later reader this tick.
        var g0 = (parent >= 0 ? _global[parent] : Transform3D.Identity) * new Transform3D(new Basis(l0), _rig.RestLocal[j0]);
        var g1 = g0 * new Transform3D(new Basis(l1), _rig.RestLocal[j1]);
        _global[j0] = g0; _global[j1] = g1; _global[j2] = g1 * new Transform3D(new Basis(l2), _rig.RestLocal[j2]);
    }

    // ---- the attack layer ----------------------------------------------------------------------------------

    private void AttackJoints(ref Tick t)
    {
        var style = _attack!.Value.Style;
        var sock = _attack.Value.Socket;
        var owned = new List<int>();
        if (style == StrikeStyle.Aim && sock == BodySocket.Maw)
        {
            owned.AddRange(_mawChain);
            owned.AddRange(_jawJoints);
        }
        foreach (var c in new[] { _attackChain, _attackChain2 })
            if (c >= 0) owned.AddRange(_rig.Chains[c].Joints);
        if (style == StrikeStyle.Brace)
            foreach (var c in _armChains) if (_rig.Chains[c].Joints.Length > 0) owned.Add(_rig.Chains[c].Joints[0]);
        if (_stompLeg >= 0 && !_landed) owned.AddRange(_rig.Chains[_rig.Legs[_stompLeg].Chain].Joints);
        foreach (var j in owned) _owned[j] = true;
        if (owned.Count == 0) return;

        // The strike pose for this tick's timeline point (5.7.2), then the per-joint blend with the rest pose.
        var strike = new Quaternion[_n];
        float e; bool fromRest;
        switch (t.Phase)
        {
            case BodyAttackPhase.Windup:
                StrikeJoints(ref t, strike, 0f, t.CoilB);
                e = (float)SweepTiming.Shape(t.W, SweepEase.InOut); fromRest = true;
                break;
            case BodyAttackPhase.Active:
                StrikeJoints(ref t, strike, t.U, t.CoilB * (1f - t.U));
                e = 1f; fromRest = true;
                break;
            default:
                StrikeJoints(ref t, strike, 1f, 0f);
                e = Smooth01(t.R); fromRest = false;
                break;
        }
        foreach (var j in owned)
            _local[j] = fromRest ? Slerp(_rest[j], strike[j], e) : Slerp(strike[j], _rest[j], e);

        if (t.Phase == BodyAttackPhase.Recovery)
        {
            // Recovery overshoot: recoveryOvershootDegPerLag·LagK·sin(πr) on each driven chain's first joint,
            // about the axis its strike swing turned it (5.7.2).
            var deg = _a.RecoveryOvershootDegPerLag * (float)(t.In.Force?.LagK ?? 0.0) * MathF.Sin(MathF.PI * t.R);
            if (MathF.Abs(deg) > 1e-6f)
                foreach (var j0 in FirstJointsOfOwned())
                {
                    var q = strike[j0];
                    var ax = new Vector3(q.X, q.Y, q.Z);
                    if (ax.LengthSquared() > 1e-10f) Post(_local, j0, AxisDeg(q.W < 0f ? -ax : ax, deg));
                }
        }
        _rig.Fk(_local, _global);
    }

    private IEnumerable<int> FirstJointsOfOwned()
    {
        if (_attack is { Style: StrikeStyle.Aim, Socket: BodySocket.Maw } && _mawChain.Length > 0) yield return _mawChain[0];
        foreach (var c in new[] { _attackChain, _attackChain2 })
            if (c >= 0 && _rig.Chains[c].Joints.Length > 0) yield return _rig.Chains[c].Joints[0];
    }

    /// <summary>aim_c(u) of 5.7.2 in the ground frame: from chain root <paramref name="j0Bf"/> toward F(u),
    /// horizontal; within 0.25·L of the root it fades to +X and the tick counts as clamped.</summary>
    private Vector3 AimOf(in Tick t, float u, Vector3 j0Bf, float len, ref bool clamped)
    {
        if (!t.HasPlan) return Vector3.Right;
        var f = FrontBody(t.In.Spec, t.In.Plan, u);
        var h = new Vector3(f.X - j0Bf.X, 0f, f.Z - j0Bf.Z);
        var m = h.Length();
        var near = 0.25f * len;
        if (m >= near && m > 1e-9f) return h / m;
        clamped = true;
        var dir = m > 1e-9f ? h / m : Vector3.Right;
        var l = Vector3.Right.Lerp(dir, near > 1e-9f ? m / near : 0f);
        return l.LengthSquared() > 1e-12f ? l.Normalized() : Vector3.Right;
    }

    private void StrikeJoints(ref Tick t, Quaternion[] strike, float u, float coil)
    {
        Array.Copy(_local, strike, _n);
        for (var j = 0; j < _n; j++) if (_owned[j]) strike[j] = _rest[j];
        _rig.Fk(strike, _global);
        var p = _params;
        var k = KAt(t.In, u);
        var style = _attack!.Value.Style;
        var sock = _attack.Value.Socket;
        var clamped = false;
        var current = u == t.U || t.Phase != BodyAttackPhase.Active;
        if (current) _limitHit = false;
        switch (style)
        {
            case StrikeStyle.Aim when sock == BodySocket.Maw:
                MawAim(t, strike, u, k, coil, ref clamped);
                Jaw(t, strike, u, k);
                break;
            case StrikeStyle.Aim:
                if (_attackChain >= 0) LimbAim(t, strike, _attackChain, u, k, coil, 0f, ref clamped);
                break;
            case StrikeStyle.AimBoth:
            {
                var gapK = t.HasDrive && PrimaryChannel(t.In) == RigChannel.Separate ? SHatAt(t.In, u) : 1f - k;
                var gap = (p.Gap ?? 0f) * gapK;
                if (_attackChain >= 0) LimbAim(t, strike, _attackChain, u, k, coil, +gap, ref clamped);
                if (_attackChain2 >= 0) LimbAim(t, strike, _attackChain2, u, k, coil, -gap, ref clamped);
                break;
            }
            case StrikeStyle.WhipOver:
                if (_attackChain >= 0) Whip(ref t, strike, u, coil);
                break;
            case StrikeStyle.Spin:
                if (_attackChain >= 0)
                {
                    var js = _rig.Chains[_attackChain].Joints;
                    var dir = t.In.Spec?.SweepDir ?? 1;
                    var prev = 0f;
                    for (var i = 0; i < js.Length; i++)
                    {
                        var g = js.Length > 1 ? -dir * (p.LagDeg ?? 0f) * t.CoilB * ((float)i / (js.Length - 1)) : 0f;
                        strike[js[i]] = AxisDeg(Vector3.Up, g - prev);
                        prev = g;
                    }
                }
                break;
            case StrikeStyle.Brace:
            {
                var spread = (p.ArmSpreadDeg ?? 0f) * t.CoilB * (1f - k);
                foreach (var c in _armChains)
                {
                    var ch = _rig.Chains[c];
                    if (ch.Joints.Length == 0) continue;
                    var side = ch.Tip.Z < 0f ? -1f : 1f;
                    strike[ch.Joints[0]] = AxisDeg(Vector3.Right, -side * spread);
                }
                break;
            }
            case StrikeStyle.Stomp when _stompLeg >= 0 && !_landed:
            {
                var leg = _legs[_stompLeg];
                var foot = leg.Leg.FootRest + Vector3.Up * ((p.Lift ?? 0f) * _unit * t.CoilB * (1f - k));
                var fjs = BfToJs(t, foot);
                SolveLegIk(strike, leg, fjs, LevelRot(), clamp: true);
                break;
            }
        }
        if (current)
        {
            _aimClamped = clamped;
            // A limit "clamps" an aim when a driven chain joint ends ON its limit (EffectorAimsAtTheFront lists
            // such cases instead of failing them, 9.1). Directly driven jaws and mandibles are not aimed.
            foreach (var j in AimedJoints())
                if (OnLimit(strike[j], _rig.Limits[j], _rig.TwistAxis(j))) _limitHit = true;
        }
        _rig.Fk(_local, _global);
    }

    private bool _aimClamped;

    private IEnumerable<int> AimedJoints()
    {
        if (_attack is { Style: StrikeStyle.Aim, Socket: BodySocket.Maw }) foreach (var j in _mawChain) yield return j;
        foreach (var c in new[] { _attackChain, _attackChain2 })
            if (c >= 0) foreach (var j in _rig.Chains[c].Joints) yield return j;
    }
    private Vector3 _limbTarget;
    private bool _limitHit;
    private int _posedTicks;
    private float _curK, _curU;
    private float[] _whipP = [];

    private Quaternion ClampTrack(Quaternion q, int j) => Clamp(q, _rig.Limits[j], _rig.TwistAxis(j));

    private static RigChannel PrimaryChannel(in PoseInput input)
    {
        var pi = PrimaryIndex(input.Plan);
        return pi < 0 ? RigChannel.None : input.Plan!.Strokes[pi].Drive.Channel;
    }

    private static float SHatAt(in PoseInput input, float u)
    {
        var pi = PrimaryIndex(input.Plan);
        return pi < 0 ? 1f : SHatOf(input.Plan!, input.Plan!.Strokes[pi], u);
    }

    private void MawAim(in Tick t, Quaternion[] q, float u, float k, float coil, ref bool clamped)
    {
        if (_mawChain.Length == 0) return;
        var j0 = _mawChain[0];
        var j0Bf = JsToBf(t, _global[j0].Origin);
        var aim = AimOf(t, u, j0Bf, _mawL, ref clamped);
        var r1 = t.In.Spec is null ? 1f : (float)t.In.Spec.Radius;
        var mawY = _mawRest.Y;
        var pitchStruck = Math.Clamp(Mathf.RadToDeg(MathF.Atan2(0.9f - mawY, MathF.Max(0.3f, 0.5f * r1))), -35f, 10f);
        var pitch = Mathf.DegToRad(15f + (pitchStruck - 15f) * k);
        var v0 = (_mawRest - _rig.Pivots[j0]).Length();
        // The coil pull rides the current aim, as in LimbAim.
        var vStar = (MathF.Cos(pitch) * aim + MathF.Sin(pitch) * Vector3.Up) * v0
                  - aim * ((_params.CoilPull ?? 0f) * coil * _mawL);
        var targetJs = BfDirToJs(t, vStar);
        // 5.7.3 splits the total rotation over the chain with equal weights. Rotations about distinct pivots do
        // not land the effector on v* in one pass, so the equal split is repeated on the residual until it does.
        var n = _mawChain.Length;
        var mawJ = _sockets[BodySocket.Maw];
        for (var it = 0; it < 6; it++)
        {
            var eff = _global[mawJ.Joint] * mawJ.Local;
            var cur = eff - _global[j0].Origin;
            var rq = FromTo(cur, targetJs);
            var ang = Angle(rq);
            if (ang < 1e-5f) break;
            var axis = new Vector3(rq.X, rq.Y, rq.Z);
            if (rq.W < 0f) axis = -axis;
            if (axis.LengthSquared() < 1e-14f) break;
            axis = axis.Normalized();
            var parent = _rig.Parents[j0];
            var gp = parent >= 0 ? RotOf(_global[parent].Basis) : Id;
            var prevNew = gp;
            for (var i = 0; i < n; i++)
            {
                var j = _mawChain[i];
                var gOld = RotOf(_global[j].Basis);
                var gNew = Norm(Mul(Axis(axis, ang * (i + 1) / n), gOld));
                q[j] = ClampTrack(Norm(Mul(Inv(prevNew), gNew)), j);
                prevNew = Norm(Mul(prevNew, q[j]));
            }
            _rig.Fk(q, _global);
        }
    }

    private void Jaw(in Tick t, Quaternion[] q, float u, float k)
    {
        // 5.7.3 Jaw: every Jaw and Mandible joint opens jawOpenDeg·ŝ(u) on a Separate or Radial drive, else
        // jawOpenDeg·(1 − k), about its hinge axis (Jaw −Z, Mandible −Y mirrored per side).
        var ch = PrimaryChannel(t.In);
        var open = (_params.JawOpenDeg ?? 0f) * (t.HasDrive && ch is RigChannel.Separate or RigChannel.Radial ? SHatAt(t.In, u) : 1f - k);
        foreach (var j in _jawJoints)
        {
            var axis = _rig.Limits[j]?.HingeAxis ?? new Vector3(0f, 0f, -1f);
            q[j] = AxisDeg(axis, open);
        }
    }

    private void LimbAim(in Tick t, Quaternion[] q, int chain, float u, float k, float coil, float lateral, ref bool clamped)
    {
        var ch = _rig.Chains[chain];
        var js = ch.Joints;
        if (js.Length == 0) return;
        var p = _params;
        var j0Js = _global[js[0]].Origin;
        var j0Bf = JsToBf(t, j0Js);
        var aim = AimOf(t, u, j0Bf, ch.L, ref clamped);
        var reach = (p.ReachCocked ?? 0f) + ((p.ReachStruck ?? 0f) - (p.ReachCocked ?? 0f)) * k;
        var liftTerm = PrimaryChannel(t.In) == RigChannel.Lift && t.HasDrive
            ? (1f - SLiftAt(t.In, u)) * (j0Bf.Y - 0.1f) / MathF.Max(ch.L, 1e-4f) : 0f;
        // Coil (5.7.3) pulls the chain back along −aim(0). The pull is taken along the CURRENT aim: identical
        // through the windup (u = 0) and at the windup/active boundary, and in the active window it keeps the
        // effector's bearing on the front (EffectorAimsAtTheFront) instead of dragging it toward the stroke's
        // start while the coil unwinds (spec_errata).
        var target = j0Bf + aim * ch.L * reach
                   + Vector3.Up * (ch.L * ((p.Raise ?? 0f) * (1f - k) - liftTerm))
                   + Vector3.Back * (lateral * ch.L)
                   - aim * ((p.CoilPull ?? 0f) * coil * ch.L);
        if (u == t.U || t.Phase != BodyAttackPhase.Active) _limbTarget = target;
        var tJs = BfToJs(t, target);
        var legIdx = _legOfChain[chain];
        if (js.Length >= 3)
        {
            // Pole: elbows back-down; a LIMB leg bends its knee forward.
            var pole = legIdx >= 0 ? Vector3.Right : new Vector3(-1f, -1f, 0f).Normalized();
            var end = legIdx >= 0 ? LevelRot() : (Quaternion?)null;
            SolveTwoBone(q, js[0], js[1], js[2], tJs, pole, end, clamp: true);
        }
        else
        {
            var to = js.Length == 2 ? _rig.Pivots[js[1]] : ch.Tip;
            var parent = _rig.Parents[js[0]];
            var pg = parent >= 0 ? RotOf(_global[parent].Basis) : Id;
            var g = FromTo(to - _rig.Pivots[js[0]], tJs - _global[js[0]].Origin);
            q[js[0]] = ClampTrack(Norm(Mul(Inv(pg), g)), js[0]);
            _rig.Fk(q, _global);
        }
    }

    /// <summary>p_j of 5.7.3 WhipOver: segment j of n evaluates the rig's mount law at s_j = (j/(n−1))^1.6.</summary>
    internal static float WhipP(RigPlan? plan, float u, int j, int n)
        => MountP(plan, u, n > 1 ? MathF.Pow((float)j / (n - 1), 1.6f) : 0f);

    private void Whip(ref Tick t, Quaternion[] q, float u, float coil)
    {
        var ch = _rig.Chains[_attackChain];
        var js = ch.Joints;
        var n = js.Length;
        if (n == 0) return;
        var p = _params;
        var clamped = false;
        var j0Bf = JsToBf(t, _global[js[0]].Origin);
        var hHat = AimOf(t, u, j0Bf, ch.L, ref clamped);
        var alpha = new float[n];
        if (u == t.U || t.Phase != BodyAttackPhase.Active) _whipP = new float[n];
        for (var j = 0; j < n; j++)
        {
            var cocked = 45f + (p.UpDeg ?? 0f) + (p.CurlDeg ?? 0f) * (j + 1) / n;
            var struck = 90f + (90f + (p.DipDeg ?? 0f)) * MathF.Pow((float)(j + 1) / n, 1.6f);
            var pj = WhipP(t.In.Plan, u, j, n);
            if (_whipP.Length == n && (u == t.U || t.Phase != BodyAttackPhase.Active)) _whipP[j] = pj;
            var kj = KAt(t.In, pj);
            // Coil pulls the whip back along −aim(0): as extra curl toward the back (α toward 0), proportional
            // to coilPull·c and to the segment's place along the chain (see spec_errata).
            alpha[j] = cocked + (struck - cocked) * kj - Mathf.RadToDeg((p.CoilPull ?? 0f) * coil) * (j + 1) / n;
        }
        var clear = (p.Clearance ?? 0f) * _unit;
        var nt = _rig.Rest.NonTailMassBounds;
        for (var iter = 0; iter <= 8; iter++)
        {
            SetWhip(t, q, js, alpha, hHat);
            // Clearance (5.7.3): a segment midpoint over the non-tail MASS footprint sits clearance above its top.
            var offend = -1;
            for (var j = 0; j < n && offend < 0; j++)
            {
                var a = _global[js[j]].Origin;
                var b = j + 1 < n ? _global[js[j + 1]].Origin : _global[js[j]] * (ch.Tip - _rig.Pivots[js[j]]);
                var mid = (a + b) * 0.5f;
                var over = mid.X >= nt.Position.X && mid.X <= nt.End.X && mid.Z >= nt.Position.Z && mid.Z <= nt.End.Z;
                if (over && mid.Y < nt.End.Y + clear) offend = j;
            }
            if (offend < 0 || iter == 8) break;
            for (var j = offend; j < n; j++) alpha[j] += alpha[j] < 90f ? 5f : -5f;
            _stats.WhipClearanceFixes++;
        }
    }

    private void SetWhip(in Tick t, Quaternion[] q, int[] js, float[] alpha, Vector3 hHat)
    {
        var parent = _rig.Parents[js[0]];
        var gPrev = parent >= 0 ? RotOf(_global[parent].Basis) : Id;
        var hJs = BfDirToJs(t, hHat);
        var up = BfDirToJs(t, Vector3.Up);
        for (var j = 0; j < js.Length; j++)
        {
            var a = Mathf.DegToRad(alpha[j]);
            var v = -hJs * MathF.Cos(a) + up * MathF.Sin(a);
            var g = FromTo(_rig.TwistAxis(js[j]), v);
            q[js[j]] = Norm(Mul(Inv(gPrev), g));
            gPrev = g;
        }
        _rig.Fk(q, _global);
    }

    // =========================================================================================================
    // Stats and tint (spec 5.6, 5.12)
    // =========================================================================================================

    private void Measure(ref Tick t, bool frozen)
    {
        if (frozen || _dead || !_legged) { foreach (var l in _legs) l.HasPosed = false; return; }
        var sum = 0f; var cnt = 0; var max = 0f; var under = 0f;
        foreach (var leg in _legs)
        {
            var posed = JsToWorld(t, _global[leg.Leg.Ankle] * (leg.Leg.FootRest - _rig.Pivots[leg.Leg.Ankle]));
            var stance = leg.Mode == FootMode.Stance;
            if (stance && leg.StanceLast && leg.HasPosed && _lod == BodyLod.A0)
            {
                var s = (posed - leg.Posed).Length();
                sum += s; cnt++; max = MathF.Max(max, s);
            }
            var g = t.GroundAt(posed.X, posed.Z, t.In.RootWorld.Y + t.In.GroundOffset);
            under = MathF.Max(under, g - posed.Y);
            leg.Posed = posed; leg.HasPosed = true; leg.StanceLast = stance;
        }
        _stats.SlideMean = cnt > 0 ? sum / cnt : 0f;
        _stats.SlideMax = max;
        _stats.Under = MathF.Max(0f, under);
    }

    private static float SrgbToLinear(float c)
        => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);

    private static Vector3 Lin(Color c) => new(SrgbToLinear(c.R), SrgbToLinear(c.G), SrgbToLinear(c.B));

    private void ComposeTint(ref Tick t)
    {
        var sh = _cfg.Shading;
        var led = sh.Ledger;
        var g = _dead ? Math.Clamp(_deathT / MathF.Max(_a.Death.GreySec, 1e-4f), 0f, 1f) : 0f;
        var fade = _dead ? 1f - Smooth01(_deathT / MathF.Max(_a.Death.FallSec, 1e-3f)) : 1f;
        var w = _dead ? _lastW : t.Phase == BodyAttackPhase.Windup ? t.W : 0f;
        var statusStrength = _dead ? _lastStatusStrength : t.In.StatusStrength;
        var statusHue = _dead ? _lastStatusHue : t.In.StatusHue;

        // 5.12: telegraph lean, status lean and corpse grey, Σα ≤ 1. A corpse's telegraph and status leans fade
        // over fallSec from BeginDeath (5.2) while the grey ramps in.
        var at = led.Telegraph * w * fade;
        var aS = led.Status * statusStrength * fade;
        var ac = led.Corpse * g;
        var sum = at + aS + ac;
        if (sum > 1f) { at /= sum; aS /= sum; ac /= sum; sum = 1f; }
        var ct = Lin(sh.TelegraphLean); var cs = new Vector3(statusHue.R, statusHue.G, statusHue.B); var cc = Lin(sh.CorpseGrey);
        var rgb = (at * ct + aS * cs + ac * cc) / MathF.Max(sum, 1e-6f);
        var lean = new Vector4(rgb.X, rgb.Y, rgb.Z, MathF.Min(1f, sum));

        // Flash (5.8): lerp(white, hue, t/flashMs), alpha 1 − t/flashMs.
        var flash = new Vector4(0f, 0f, 0f, 0f);
        var ms = _flashT * 1000f;
        if (_flashMs > 0f && ms < _flashMs)
        {
            var f = ms / _flashMs;
            var c = Colors.White.Lerp(_flashHue, f);
            flash = new Vector4(c.R, c.G, c.B, 1f - f);
        }
        var rim = new Vector4(statusHue.R, statusHue.G, statusHue.B, 0.5f * statusStrength * fade);

        // Dissolve: spawn materialize, or the corpse after holdSec (or the verb's dissolveAt / dissolveSec).
        var dissolve = SpawnDissolve();
        if (_dead)
        {
            var v = VerbRow();
            var start = v.DissolveAt ?? _a.Death.HoldSec;
            var dur = MathF.Max(v.DissolveSec ?? _a.Death.DissolveSec, 1e-4f);
            dissolve = Math.Clamp((_deathT - start) / dur, 0f, 1f);
            if (_deathT >= start + dur) _hidden = true;
        }
        var ghost = 0f;
        if (!_dead && t.In.Invisible) ghost = MathF.Max(ghost, _a.Status.InvisibleGhost);
        if (!_dead && t.In.Phased) ghost = MathF.Max(ghost, _a.Status.PhasedGhost);
        var desat = !_dead && t.Phase == BodyAttackPhase.Recovery ? led.RecoveryDesat * (1f - t.R) : 0f;
        var state = new Vector4(desat, 0f, dissolve, ghost);

        var tier = _r.TierGlow;
        var emit = ((1f + tier) * (1f + 0.8f * w) + _ch.IdleEmit + _ch.AttackEmit) * (1f - g);
        var sway = _dead ? fade : 1f;
        var fx = new Vector4(emit, _clock, sway, _rig.Rest.Rim);
        _tint = new TintState(lean, flash, rim, state, fx);
        _dither = dissolve > 0f || ghost > 0f;
    }

    // =========================================================================================================
    // Diagnostics for BODY_DUMP and the headless tests (read-only views of solver state)
    // =========================================================================================================

    internal float Psi => _psi;
    internal int PosedTicks => _posedTicks;
    internal float CurrentK => _curK;
    internal float CurrentU => _curU;
    internal bool LimitHit => _limitHit;
    internal Vector3 LimbTargetBody => _limbTarget;
    internal float LeanWanted => _leanWant;
    internal IReadOnlyList<float> LastWhipP => _whipP;
    internal float Heading => _h;
    internal float SpeedSmoothed => _vS;
    internal float BodyClock => _clock;
    internal double GaitPhase => _phi;
    internal float LatchedStride => _latStride;
    internal float LatchedDuty => _latDuty;
    internal bool LatchedTrot => _latTrot;
    internal bool LatchedThisTick => _latchedThisTick;
    internal float Crouch => _rig.Crouch;
    internal BodyConfig.StrikeParams StrikeParams => _params;
    internal IReadOnlyList<string> IgnoredVerbKeys => _ignored;
    internal IReadOnlyList<string> Substitutions => _subs;
    internal IReadOnlyList<string> Notices => _notices;
    internal IReadOnlyList<int> MawChain => _mawChain;
    internal bool AimClamped => _aimClamped;
    internal ReadOnlySpan<Quaternion> RestPose => _rest;
    internal int LegCount => _legs.Length;
    internal string LegMode(int i) => _legs[i].Mode.ToString();
    internal float LegStrain(int i) => _legs[i].Strain;
    internal Vector3 LegPlant(int i) => _legs[i].Plant;
    internal Vector3 PosedFoot(int i) => _legs[i].Posed;
    internal double LegPhase(int i) => _legs[i].U;
    /// <summary>Whether leg <paramref name="i"/> is in a flight started past 5.6's airborne cap (the exception for a foot
    /// that can no longer hold its plant).</summary>
    internal bool LegOverCap(int i) => _legs[i].OverCap;
    internal bool IsDead => _dead;
    internal (float Bob, float Shift, float Wobble, float Roll, float BreathY, float PulseY, float PulseXZ, float IdleEmit, float AttackY, float Lean, float Pitch, float BulgeXZ, float BulgeY) Channels
        => (_ch.Bob, _ch.Shift, _ch.Wobble, _ch.Roll, _ch.BreathY, _ch.PulseY, _ch.PulseXZ, _ch.IdleEmit, _ch.AttackY, _ch.Lean, _ch.Pitch, _ch.BulgeXZ, _ch.BulgeY);
}

/// <summary>The five instance-uniform vec4s of spec 5.12: lean, flash, rim, state, fx.</summary>
public readonly record struct TintState(Vector4 Lean, Vector4 Flash, Vector4 Rim, Vector4 State, Vector4 Fx);   // §5.12

/// <summary>This tick's locomotion statistics (spec 7.0); BODY_VERBOSE aggregates them (spec 8).</summary>
public sealed class LocomotionStats
{
    public float SlideMean, SlideMax, Under;                       // posed-foot world slide of stance feet, deepest foot below HMesh (tiles)
    public int ForcedSlides, CatchUpSteps, WhipClearanceFixes, ScaleClamps;
}
