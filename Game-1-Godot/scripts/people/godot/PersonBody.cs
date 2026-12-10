using Game1.Core.Looks;
using Godot;

namespace Game1.Godot;

// Engine-bound (PEOPLE_AND_GEAR_BUILD_SPEC 5.8, task W2b): a Node3D script (the Godot source generators need the partial
// class), so it lives in scripts/people/godot/ and is linked into no test project. Like CreatureBody it applies what the
// pose solver produced - it never computes a pose (CBS D2) - and it reads the simulation only through the PoseInput and
// PersonFrame it is handed (PeoplePass, W5a; NpcBody, W4f; PeopleLab). It names no sim system: nothing under
// scripts/people/ references CombatWorld (spec 5).
//
// What later tasks add to this file, so its seams are left where they will land: W3c the attach nodes (main, off,
// holster), the armor-glyph node, the bow string and the hold rows; W5c the mark, mark_light and flair uniforms through
// SetFlair (with their VfxBudget reservations). W2b builds the body itself: the skeleton, the one mesh, the LOD ladder, the
// first-person cells, the instance uniforms' storage and re-application, the sockets, the hand frame, the head point, the
// hit, the nameplate and the dev marker.
//
// Revision 3 (spec 5.8, D94, D92; task S5): a body is of its look's race. Its skeleton and solver are built from the race's
// base body (PeopleLibrary builds the look on BaseRecipe(look.Race, look.Build, look.Head), so a Solteria's rig carries
// its six wing joints and every other race's none); its pose numbers are the race's (PeopleLibrary.MotionFor) and its
// wings the race's spread table with the look's rest yield (PeopleLibrary.WingsFor), both handed to the solver on every
// tick with this body's own WingSpread01; its Apex leaves the wings out (LookAssembler's assembled rest, D68), so a
// Solteria's nameplate stands over her head, not over her arches. A body of a race other than Planoman is created only
// for a preview (PeopleLab, PEOPLE_RACE); the player's look is always Planoman (D92), and nothing here can change that.

/// <summary>Who a person is (spec 5.8): the local player, a villager, or a preview clone (the inventory turntable, another
/// player in a review capture, D65, T10).</summary>
public enum PersonKind { Player, Villager, Preview }

/// <summary>How a body is drawn in first person (D43, spec 6.8): drawn, drawn only into shadows (the local player's body
/// while the camera is in its head), or not at all.</summary>
public enum FirstPersonCell { Show, ShadowOnly, Hide }

/// <summary>
/// What a person's tick needs besides the sim (spec 5.8): the camera's world position (null: none, the LOD reads
/// PoseInput.CameraDistance), the first-person cell, the view switch's dither (0 drawn, 1 dithered away, D43) and the physics
/// rate the tick runs at (the villager A2 write rate is a number of hertz, D64).
/// </summary>
public readonly record struct PersonFrame(Vector3? CameraPos, FirstPersonCell Cell, float Dither01, int TickHz);

/// <summary>
/// One person's body (spec 5.8, D30): a Skeleton3D and ONE MeshInstance3D whose mesh is the assembled look at the current LOD
/// (fact 25: the body keeps the one-mesh contract, so it costs about two draws whatever is worn), the per-instance solver
/// running on the BASE body's rig (spec 5.5 step 6: a helm never moves a joint), the instance uniforms, the socket source the
/// renderer is handed, the nameplate and the dev marker. Created by <see cref="Create"/> and added under the person's root
/// node at an identity transform; this node then carries the solver's BodyLocal, exactly as a CreatureBody does.
/// <para>
/// THE LOOK SWAP (D30, CBS D43). <see cref="SetLook"/> queues the new look; the old one stays drawn until the new one is
/// assembled and uploaded, so a gear change never flashes a capsule. A body with no look yet is not <see cref="Ready"/>, and
/// its caller keeps the capsule it replaces.
/// </para>
/// <para>
/// Before Ready nothing here throws (probes walk bodies in every state): <see cref="Publishes"/> is false,
/// <see cref="SocketWorld"/> null, <see cref="Tick"/> and <see cref="Hit"/> do nothing but try to attach, <see cref="Apex"/>
/// is 0 and <see cref="HeadWorld"/> the node's own position.
/// </para>
/// </summary>
public partial class PersonBody : Node3D, IBodySocketSource
{
    // CBS 5.12: a uniform is rewritten only when a component moved by more than 1/512, below one 8-bit step.
    private const float UniformEpsilon = 1f / 512f;
    private const int DefaultTickHz = 60;

    // The instance uniforms in declaration order (PeopleShaders: Common's five, then the people three; span apart).
    private static readonly StringName[] UniformNames =
    {
        BodyShaders.PLean, BodyShaders.PFlash, BodyShaders.PRim, BodyShaders.PState, BodyShaders.PFx,
        PeopleShaders.PMark, PeopleShaders.PHum, PeopleShaders.PGlint,
    };

    private readonly bool _inert;
    private readonly PersonKind _kind;
    private readonly float _phaseSeed;
    private LookRecipe? _look;       // the look drawn now
    private LookRecipe? _pending;    // the look asked for, until it is drawn
    private bool _ready;
    private bool _attachFailed;
    private bool _pinned;

    private LookAsset? _asset;
    private BodyPoseSolver? _solver;
    private Skeleton3D? _skeleton;
    private MeshInstance3D? _mesh;
    private Label3D? _nameplate;
    private MeshInstance3D? _devMarker;
    private string? _nameplateText;

    // What the engine holds, so every write is a change (CBS 5.12, 5.13) and a mesh swap can re-apply the uniforms.
    private Quaternion[] _bones = [];
    private Transform3D _nodeWritten = Transform3D.Identity;
    private readonly Vector4[] _uniforms = new Vector4[8];
    private readonly Vector4[] _wanted = new Vector4[8];
    private float _span = -1f;
    private bool _uniformsWritten;
    private int _meshLod;
    private bool _ditherOn;
    private bool _meshShown = true;
    private GeometryInstance3D.ShadowCastingSetting _shadow = GeometryInstance3D.ShadowCastingSetting.On;
    private FirstPersonCell _cell = FirstPersonCell.Show;

    // The person's own LOD ladder (spec 5.8, 3.1.8, D64) and the villager A2 write rate.
    private BodyLod _lod = BodyLod.A0;
    private bool _lodInit;
    private int _ticksSinceWrite;
    private Vector3 _root;
    private float _distance;

    private Func<double, double, float>? _groundAt;

    // Revision 3 (spec 5.8): the drawn look's race pose numbers, shared instances from PeopleLibrary (so the solver resolves
    // the wings once, not once per tick), refreshed whenever the drawn look changes; and the unfurl this body asks for.
    private PeopleMotion? _raceMotion;
    private PeopleWings _raceWings = PeopleWings.None;
    private float _wingSpread01;

    // Revision 4 (spec 5.12.1, 5.12.7, D178; task F2e): the LOD-H rung and the material per LOD mesh. _onH: LOD-H is the
    // mesh drawn now (it replaces LOD0 at A0, within levels.hTiles, for a body that ranks). _lodNotified: the (LOD, rung)
    // the held partial last heard about, so OnLodChanged fires once per change, the LOD-H rung included.
    private bool _onH;
    private bool _lodHRanked;
    private (BodyLod Lod, bool H)? _lodNotified;

    // =================================================================================================================
    // The held partial's hooks (spec 5.8, review 2 RV4R2-18; task F2e)
    // =================================================================================================================
    //
    // WHY HOOKS. This file is the Foundation's and is frozen for both tracks (spec 14.1.2.4), while the weapons track must
    // attach the held items' nodes to the body, follow its LOD and first-person cell and pose them every tick (spec 5.14.2,
    // WE5, in PersonBody.Held.cs). Five partial methods, each declared here and CALLED ONCE at its site, give that file an
    // entry point at every moment it needs one without an edit here; until WE5 implements them, C# removes the calls, so the
    // body behaves exactly as before. PeopleHookSourceTests holds each declaration and its one call site.

    /// <summary>At the end of <see cref="Attach"/>: a look's skeleton and mesh exist and are parented (the first attach,
    /// and a re-attach onto another base body). A look swapped onto the SAME base body (TrySwapPending's mesh swap) and a
    /// look with the same MeshKey (SetLook) do not re-attach: the held partial sees those as a change of <see cref="Look"/>
    /// in <see cref="OnPosed"/>.</summary>
    partial void OnLookAttached(LookRecipe look, LookAsset asset);

    /// <summary>After every LOD swap, the LOD-H rung in or out included (<see cref="OnLodH"/> says which), and whenever the
    /// person's LOD changes (Hidden included), once per change.</summary>
    partial void OnLodChanged(BodyLod lod);

    /// <summary>In ApplyCell, when the first-person cell changes (D43: the held items take the body's shadow mode).</summary>
    partial void OnCellChanged(FirstPersonCell cell);

    /// <summary>After this tick's pose is written to the node and the bones (a tick that writes no pose, such as a villager
    /// between its A2 writes, calls nothing); <paramref name="dt"/> is the tick's physics delta.</summary>
    partial void OnPosed(double dt);

    /// <summary>Before a drawn look's nodes (the skeleton and everything under it) are freed for a re-attach.</summary>
    partial void OnDetached();

    /// <summary>Godot re-creates script instances through a parameterless constructor (on assembly reload), so one must
    /// exist. It builds an inert body that never becomes Ready.</summary>
    public PersonBody()
    {
        _inert = true;
    }

    private PersonBody(LookRecipe look, PersonKind kind, float phaseSeed)
    {
        _kind = kind;
        _phaseSeed = phaseSeed;
        _pending = look;
        // D178: the local player always ranks for LOD-H; a villager or preview ranks only when the LOD-H residency says so.
        _lodHRanked = kind == PersonKind.Player;
        Name = "PersonBody";
    }

    /// <summary>
    /// A new body, never null, not yet Ready (spec 5.8): its look is queued on the people pump now, and the body attaches on
    /// the first <see cref="Tick"/> after it is built (D30: the caller keeps the capsule it replaces until then).
    /// <paramref name="phaseSeed"/> is the solver's per-instance phase (CBS 4.2), so two villagers never step in time.
    /// </summary>
    public static PersonBody Create(LookRecipe look, PersonKind kind, float phaseSeed)
    {
        ArgumentNullException.ThrowIfNull(look);
        PeopleLibrary.Request(look);
        return new PersonBody(look, kind, phaseSeed);
    }

    /// <summary>A look is attached and drawn. Hides Node.Ready (the engine's signal event), as CreatureBody does.</summary>
    public new bool Ready => _ready;

    public PersonKind Kind => _kind;

    /// <summary>The look drawn now (null before Ready).</summary>
    public LookRecipe? Look => _look;

    /// <summary>
    /// Asks for another look (D30): queued at once, drawn when built; the old look stays until then. A look with the same
    /// MeshKey as the one drawn changes no mesh (only its flair, splay or held items differ: D55) and replaces the recipe
    /// at once.
    /// </summary>
    public void SetLook(LookRecipe look)
    {
        ArgumentNullException.ThrowIfNull(look);
        if (_inert) return;
        if (_look is not null && look.MeshKey == _look.MeshKey)
        {
            _look = look;
            _pending = null;
            TakeRacePose(look);
            return;
        }
        _pending = look;
        PeopleLibrary.Request(look);
    }

    /// <summary>The text of the nameplate (D68): "Player" for a player body (humanoid-kit.json player.nameplate.text); a
    /// villager's label text as it is today, set by whoever builds the villager. Null or empty hides a villager's plate.</summary>
    public string? NameplateText
    {
        get => _nameplateText;
        set
        {
            _nameplateText = value;
            if (_nameplate is not null) _nameplate.Text = value ?? "";
        }
    }

    /// <summary>
    /// How far this body's wings are unfurled (spec 5.8 revision 3, D94): 0 the rest arch, the default and every villager's
    /// (villagers never fight: NpcBody passes 0), 1 the combat spread; PeopleLab sets it to draw both. It is the body's own
    /// state, so it is what reaches the solver: every tick, <c>PeopleInput.WingSpread01</c> is this value, whatever the
    /// caller's PeopleInput held (the caller's own value is put back after the solve). A wingless race has no wing joint to
    /// turn, so on it this number moves nothing.
    /// </summary>
    public float WingSpread01
    {
        get => _wingSpread01;
        set => _wingSpread01 = value;
    }

    /// <summary>The ground sampler the solver plants feet on (HMesh's signature, CBS 5.2); null is flat ground.</summary>
    public Func<double, double, float>? GroundAt
    {
        get => _groundAt;
        set => _groundAt = value;
    }

    /// <summary>The first-person cell last applied (D43). Held items attached under this body (W3c) take the same shadow
    /// mode, so in first person the body's held items still cast the ground shadow (D76).</summary>
    public FirstPersonCell Cell => _cell;

    /// <summary>The person's LOD (spec 5.8): A0 before Ready.</summary>
    public BodyLod Lod => _lod;

    /// <summary>
    /// Revision 4 (spec 5.12.9, D178): this body may draw its look's LOD-H. True from the start for the local player (the
    /// player always holds LOD-H); for anyone else it is set by the LOD-H residency (F2f's LodHRanking: the nearest
    /// <c>hResident - 1</c> people within <c>hTiles</c>, with hysteresis), because the look's LOD-H mesh is shared by every
    /// body wearing it, and a village of one outfit must not all draw it because one of them ranks.
    /// </summary>
    public bool LodHRanked
    {
        get => _lodHRanked;
        set => _lodHRanked = value;
    }

    /// <summary>The LOD-H mesh is the one drawn now (spec 5.12.1).</summary>
    public bool OnLodH => _onH;

    public LookAsset? Asset => _asset;
    public BodyPoseSolver? Solver => _solver;
    public Skeleton3D? Skeleton => _skeleton;
    public MeshInstance3D? MeshInstance => _mesh;

    // =================================================================================================================
    // Attach and the look swap
    // =================================================================================================================

    private bool TryFinishAttach()
    {
        if (_ready) return true;
        if (_inert || _attachFailed || _pending is not { } want) return false;
        if (!PeopleLibrary.TryGetLook(want, out var asset)) return false;
        try
        {
            Attach(want, asset);
        }
        catch (Exception ex)
        {
            _attachFailed = true;
            GD.PushError($"[people] attach failed for look {want.MeshKey:x16}; the person keeps its capsule (D30): {ex.Message}");
            return false;
        }
        return _ready;
    }

    private void Attach(LookRecipe look, LookAsset asset)
    {
        var rig = asset.Rig;
        // The solver first: it is pure and the likeliest to reject its inputs, and nothing is parented until every piece
        // exists, so a throw leaves no half-attached node. Streamed: a person is simply there (no summon materialise).
        var solver = new BodyPoseSolver(rig, asset.BaseRecipe, asset.Config, _phaseSeed, SpawnReason.Streamed);
        var skeleton = new Skeleton3D { Name = "Skeleton" };
        MeshInstance3D? mesh = null;
        try
        {
            // CBS 5.1: joint j is bone j (the Skin binds by index), rest orientation identity, rest translation pivot -
            // parentPivot; then every bone posed once with the solver's rest, because a fresh Skeleton3D's poses are identity.
            var n = rig.JointCount;
            for (var j = 0; j < n; j++)
                if (skeleton.AddBone(rig.JointIds[j]) != j)
                    throw new InvalidOperationException($"Skeleton3D.AddBone('{rig.JointIds[j]}') did not return {j}");
            for (var j = 0; j < n; j++)
            {
                if (rig.Parents[j] >= 0) skeleton.SetBoneParent(j, rig.Parents[j]);
                skeleton.SetBoneRest(j, RestOf(rig, j));
            }
            var locals = solver.LocalRotations;
            _bones = new Quaternion[n];
            for (var j = 0; j < n; j++)
            {
                _bones[j] = locals[j];
                skeleton.SetBonePose(j, PoseOf(rig, j, locals[j]));
            }
            mesh = new MeshInstance3D
            {
                Name = "Mesh",
                Mesh = asset.Lods[0],
                Skin = asset.Skin,
                Skeleton = new NodePath(".."),
                // CBS 8: a fixed box, so Godot never recomputes a skinned AABB per frame and the body never pops at a frustum
                // edge; grown from the ASSEMBLED rest, so a plume or a great pauldron is inside it.
                CustomAabb = CullBox(asset.Rest.Bounds),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
            };
            skeleton.AddChild(mesh);
        }
        catch
        {
            if (mesh is not null && mesh.GetParent() is null) mesh.Free();
            skeleton.Free();
            throw;
        }
        AddChild(skeleton);
        BuildMarkers(look);

        _asset = asset;
        _solver = solver;
        _skeleton = skeleton;
        _mesh = mesh;
        _look = look;
        _pending = null;
        TakeRacePose(look);
        _meshLod = 0;
        _onH = false;
        _lodNotified = null;
        _ditherOn = false;
        _shadow = GeometryInstance3D.ShadowCastingSetting.On;
        _meshShown = true;
        _uniformsWritten = false;
        _span = -1f;
        _ready = true;
        ApplySurfaceMaterial();
        Pin(asset.MeshKey);
        OnLookAttached(look, asset);
    }

    /// <summary>
    /// The pending look, once built, replaces the drawn one (D30). A look on the same base body (the same build and head, so
    /// the same rig) swaps only the meshes and keeps the solver and skeleton, so the stride, the facing and the attack in
    /// flight carry on; a look on another base body re-attaches, because its joints sit elsewhere.
    /// </summary>
    private void TrySwapPending()
    {
        if (_pending is not { } want || _asset is not { } old) return;
        if (!PeopleLibrary.TryGetLook(want, out var asset)) return;
        if (asset.BaseRecipe.Hash == old.BaseRecipe.Hash)
        {
            Unpin();
            _asset = asset;
            _look = want;
            _pending = null;
            TakeRacePose(want);
            _mesh!.Skin = asset.Skin;
            // The new look's LOD-H is its own (resident or not); the rung is re-entered by the next tick's test.
            _onH = false;
            _mesh.Mesh = asset.Lods[Math.Clamp(_meshLod, 0, 2)];
            _mesh.CustomAabb = CullBox(asset.Rest.Bounds);
            ApplySurfaceMaterial();
            _uniformsWritten = false;
            _span = -1f;
            BuildMarkers(want);
            Pin(asset.MeshKey);
            return;
        }
        Unpin();
        OnDetached();
        _skeleton?.QueueFree();
        _skeleton = null;
        _mesh = null;
        _solver = null;
        _asset = null;
        _ready = false;
        _bones = [];
        Attach(want, asset);
    }

    /// <summary>
    /// The drawn look's race pose numbers (spec 5.8 revision 3): its race's motion and its wings (the race's spread table,
    /// the look's rest yield on each blade's root), as PeopleLibrary's shared instances. A look on another base body
    /// re-attaches with a new solver, which resolves the new wings on its first tick; a look on the same base keeps its
    /// solver, which re-resolves only if the wings' reference changed (a pauldron put on beside a blade).
    /// </summary>
    private void TakeRacePose(LookRecipe look)
    {
        _raceMotion = PeopleLibrary.MotionFor(look.Race);
        _raceWings = PeopleLibrary.WingsFor(look);
    }

    private void Pin(ulong key)
    {
        if (_pinned) return;
        PeopleLibrary.Pin(key);
        _pinned = true;
    }

    private void Unpin()
    {
        if (!_pinned || _asset is null) return;
        PeopleLibrary.Unpin(_asset.MeshKey);
        _pinned = false;
    }

    public override void _EnterTree()
    {
        // A body that leaves the tree and comes back (a re-parent) wears its look again.
        if (_ready && _asset is not null) Pin(_asset.MeshKey);
    }

    public override void _ExitTree()
    {
        // Spec 5.5: a look used by a live body is pinned; a body out of the tree is not live.
        Unpin();
    }

    // =================================================================================================================
    // The tick
    // =================================================================================================================

    /// <summary>
    /// One tick (spec 5.8): attach or swap when a look is ready, then the person's own LOD (by camera distance, with the
    /// ladder's hysteresis, never during an attack), one solver step, and the engine writes - node, bones, mesh, uniforms,
    /// shadow, visibility, dither and the markers - each only when its value changed.
    /// </summary>
    public void Tick(in PoseInput input, in PersonFrame frame)
    {
        if (_inert || !IsInstanceValid(this)) return;
        if (!_ready)
        {
            if (!TryFinishAttach()) return;
        }
        else
        {
            TrySwapPending();
        }
        if (!_ready) return;
        var solver = _solver!;
        var asset = _asset!;
        _root = input.RootWorld;

        var attacking = input.Phase != BodyAttackPhase.Idle;
        var distance = frame.CameraPos is { } cam ? cam.DistanceTo(input.RootWorld) : input.CameraDistance;
        _distance = distance;
        UpdateLod(distance, attacking);
        UpdateLodH(distance, attacking);

        // The solver keeps its own ladder (creature-bodies.json animation.lod), which is the enemies'. A person's ladder is
        // humanoid-kit.json's (D64: villagers drop to A1 at 20 and to A2 at 40), so the solver is handed a distance that
        // lands inside the band of the person's own LOD on the solver's ladder; with the person's hysteresis applied here,
        // the two ladders always name the same LOD, and the solver's posed-tick schedule follows it.
        var solverInput = input;
        solverInput.CameraDistance = SolverDistance(asset.Config, _lod);
        var before = solver.PosedTicks;
        // Spec 5.8 revision 3: the unfurl, the wings and the motion are this body's, not the caller's - a PoseInput is built
        // by a driver that knows the sim (PeoplePass, NpcBody, PeopleLab), the race is known only here. They are lent to the
        // caller's PeopleInput for the solve and the caller's own values put back after it, so a driver that reuses one
        // PeopleInput for several bodies, of several races, never sees one body's numbers leak into the next. An enemy
        // never reaches this class, and a caller with People null gets no people layer at all (spec 5.7), as before.
        var p = solverInput.People;
        var heldSpread = 0f;
        var heldWings = PeopleWings.None;
        PeopleMotion? heldMotion = null;
        if (p is not null)
        {
            heldSpread = p.WingSpread01;
            heldWings = p.Wings;
            heldMotion = p.Motion;
            p.WingSpread01 = _wingSpread01;
            p.Wings = _raceWings;
            // Null only while the people are unavailable, when no look can be Ready either; the caller's then stands.
            if (_raceMotion is not null) p.Motion = _raceMotion;
        }
        try
        {
            solver.Solve(solverInput, _groundAt);
        }
        finally
        {
            if (p is not null)
            {
                p.WingSpread01 = heldSpread;
                p.Wings = heldWings;
                p.Motion = heldMotion!;
            }
        }
        var posed = solver.PosedTicks != before;

        // D64: a villager at A2 is posed at a2Hz. The solver's A2 schedule is the enemies'; what costs at a crowd's scale is
        // the engine writes (CBS 8), so a villager's A2 writes are limited to a2Hz here, and the pose they write is the
        // solver's latest, so nothing is lost but the in-between frames nobody 40 tiles away can see.
        _ticksSinceWrite++;
        var writeNow = posed;
        if (writeNow && _kind == PersonKind.Villager && _lod == BodyLod.A2)
        {
            var ladder = Ladder();
            var hz = frame.TickHz > 0 ? frame.TickHz : DefaultTickHz;
            var every = ladder.A2Hz > 0 ? Math.Max(1, (int)Math.Round(hz / ladder.A2Hz)) : 1;
            writeNow = _ticksSinceWrite >= every;
        }
        if (writeNow)
        {
            WriteNode(solver.BodyLocal);
            WriteBones(solver);
            _ticksSinceWrite = 0;
            OnPosed(input.Dt);
        }

        var swapped = SwapLod();
        ApplyCell(frame);
        var tint = solver.Tint;
        _wanted[0] = tint.Lean;
        _wanted[1] = tint.Flash;
        _wanted[2] = tint.Rim;
        // D43: the view switch's ghost dither rides state.w with the solver's own ghost (an invisible status); the larger of
        // the two wins, so a status never makes a fading body more visible.
        var dither = frame.Cell == FirstPersonCell.Show ? Math.Clamp(frame.Dither01, 0f, 1f) : 0f;
        _wanted[3] = new Vector4(tint.State.X, tint.State.Y, tint.State.Z, Math.Max(tint.State.W, dither));
        _wanted[4] = tint.Fx;
        WriteUniforms(force: swapped || !_uniformsWritten);
        if (_span != asset.Rest.ApexY)
        {
            _mesh!.SetInstanceShaderParameter(PeopleShaders.PSpan, asset.Rest.ApexY);
            _span = asset.Rest.ApexY;
        }

        var useDither = solver.UseDither || dither > 0f;
        if (useDither != _ditherOn)
        {
            _ditherOn = useDither;
            ApplySurfaceMaterial();
        }
        PlaceMarkers();
    }

    /// <summary>
    /// The flair and mark instance uniforms (spec 5.8, 7.2-7.4): mark (rgb linear, strength), hum (rgb linear, strength) and
    /// glint (phase, echo flag, strength, slot code). Stored here and written with the tint on the next tick, re-applied on
    /// every mesh swap. Their driver is W5c's flair layer (with the VfxBudget reservations of spec 7.5); until it runs every
    /// value is zero, so a body draws no mark and no flair rather than a guessed one.
    /// </summary>
    internal void SetFlair(Vector4 mark, Vector4 hum, Vector4 glint)
    {
        _wanted[5] = mark;
        _wanted[6] = hum;
        _wanted[7] = glint;
    }

    private KitLodLadder Ladder()
    {
        var kit = PeopleLibrary.Context?.Kit;
        return _kind == PersonKind.Villager ? kit!.Lod.Villager : kit!.Lod.Player;
    }

    private void UpdateLod(float d, bool attacking)
    {
        var l = Ladder();
        var t = new[] { (float)l.A0, (float)l.A1, (float)l.A2 };
        BodyLod Raw(float x) => !float.IsFinite(x) ? (float.IsNaN(x) ? BodyLod.A0 : BodyLod.Hidden)
                                : x <= t[0] ? BodyLod.A0 : x <= t[1] ? BodyLod.A1 : x <= t[2] ? BodyLod.A2 : BodyLod.Hidden;
        if (!_lodInit) { _lod = Raw(d); _lodInit = true; return; }
        // CBS D28: never inside windup, active or recovery; +-hysteresis around each threshold.
        if (attacking || float.IsNaN(d)) return;
        var h = (float)l.Hysteresis;
        var cur = (int)_lod;
        while (cur < 3 && d > t[cur] * (1f + h)) cur++;
        while (cur > 0 && d < t[cur - 1] * (1f - h)) cur--;
        _lod = (BodyLod)cur;
    }

    /// <summary>A camera distance that the solver's own ladder reads as <paramref name="lod"/>: the middle of that LOD's band,
    /// far from both thresholds and their hysteresis.</summary>
    private static float SolverDistance(BodyConfig cfg, BodyLod lod)
    {
        var l = cfg.Animation.Lod;
        return lod switch
        {
            BodyLod.A0 => 0f,
            BodyLod.A1 => 0.5f * (l.A0Tiles + l.A1Tiles),
            BodyLod.A2 => 0.5f * (l.A1Tiles + l.A2Tiles),
            _ => float.PositiveInfinity,
        };
    }

    /// <summary>
    /// The LOD-H rung (spec 5.12.1, 5.12.9; D178): LOD-H replaces LOD0 for a body that ranks (<see cref="LodHRanked"/>),
    /// whose look has a resident LOD-H mesh, at A0 and within <c>levels.hTiles</c> (6: where LOD0's cell reaches 4 px); it
    /// leaves past <c>levels.hLeaveTiles</c> (7), the hysteresis that stops a person standing at 6 tiles from swapping every
    /// tick. Like every LOD change it never happens inside an attack (CBS D28) - except that it leaves at once when the
    /// residency itself goes (the body stops ranking, or the library drops the look's LOD-H), because then there is
    /// nothing to keep drawing. Without the detail library (no <c>levels</c>) there is no LOD-H.
    /// </summary>
    private void UpdateLodH(float d, bool attacking)
    {
        var levels = PeopleLibrary.Context?.Details?.Levels;
        var resident = _lodHRanked && levels is not null && _asset?.LodH is not null;
        if (!resident) { _onH = false; return; }
        if (attacking || float.IsNaN(d)) return;
        if (_onH)
            _onH = _lod == BodyLod.A0 && d <= levels!.HLeaveTiles;
        else
            _onH = _lod == BodyLod.A0 && d <= levels!.HTiles;
    }

    private bool SwapLod()
    {
        var swapped = false;
        // Hidden keeps the mesh it had: nothing is drawn, so no swap is spent on a mesh nobody sees.
        if (_lod != BodyLod.Hidden)
        {
            var index = (int)_lod;
            var want = _onH && _asset!.LodH is { } h ? h : _asset!.Lods[index];
            if (!ReferenceEquals(want, _mesh!.Mesh))
            {
                _mesh.Mesh = want;
                _meshLod = index;
                ApplySurfaceMaterial();
                swapped = true;
            }
        }
        var now = (_lod, _onH);
        if (_lodNotified != now)
        {
            _lodNotified = now;
            OnLodChanged(_lod);
        }
        return swapped;
    }

    /// <summary>
    /// THE MATERIAL PER LOD MESH (spec 5.12.7): a mesh that carries the people channels (LOD-H, LOD-V, LOD0 of a look the
    /// library uploaded with channels; PeopleAssets.HasDetailChannels) is drawn by the look's own detail material (its
    /// region table on its instance), or by the matching detail dither variant while the body dithers; a lite mesh (LOD1,
    /// LOD2, every look uploaded without channels) keeps its own PeopleSolid, or PeopleDither while dithering, exactly as
    /// before revision 4. The detail path off (headless, the dummy renderer, an atlas failure) is the lite path. The swap
    /// costs nothing at run time: the materials are made once per look and shared by every body wearing it.
    /// </summary>
    private void ApplySurfaceMaterial()
    {
        if (_mesh is null || _asset is null || _look is null) return;
        Material? m = null;
        if (PeopleAssets.HasDetailChannels(_mesh.Mesh) && PeopleShaders.DetailAvailable)
            m = DetailMaterialFor(_asset, _look, _ditherOn);
        _mesh.SetSurfaceOverrideMaterial(0, m ?? (_ditherOn ? PeopleShaders.Dither : null));
    }

    /// <summary>The look's own detail material (or its dither twin), made on first use and kept on the shared LookAsset:
    /// its INK region table, ink.bright for an unmuted (player or preview) look only (C6: villagers never draw it), and the
    /// tiles per worn plan unit (the base recipe's Unit times the race's gearScale).</summary>
    private static ShaderMaterial? DetailMaterialFor(LookAsset asset, LookRecipe look, bool dither)
    {
        var existing = dither ? asset.DetailDitherMaterial : asset.DetailMaterial;
        if (existing is not null) return existing;
        var kit = PeopleLibrary.Context?.Kit;
        var gearScale = kit is not null && kit.Races.TryGetValue(asset.Race, out var race) ? race.GearScale : 1.0;
        // FW3b's second pass: a villager's material is told its muted rule, so the family look (mail's tint, ring-hole colour
        // and grain) is muted after the tint and capped at 0.45 on the drawn pixel too (D20, D188, R6), as the bake does.
        var muted = look.Muted ? (PeopleLibrary.Context?.Npc ?? NpcLooksConfig.BuiltIn).Muted : null;
        // CR5 (the owner's 2026-12-09 catalog review): the look's own F4 finish tables, the same object HeldBuilder.cs
        // already threads for held items (its Ctx.Finish) - null until now for every worn mesh, so no plate, mail or
        // leather ever drew variation, edge wear, metal-lift, tarnish or glimmer, while the identical shader terms already
        // draw correctly once a look's material carries one (PeopleShaderTermsTests, LookFinishTests). CR5-fix
        // (independent review finding 2, minor): the method itself now lives in WornFinishBuilder.cs under
        // scripts/people/ (not this godot/ folder, which is linked into no test project), so it is under a real xunit
        // fixture (WornFinishBuilderTests.cs) instead of only a scratch console app.
        var finish = WornFinishBuilder.BuildWornFinish(look, PeopleLibrary.Context?.Palette);
        var made = PeopleShaders.DetailInstance(asset.InkTable, dither, brightInk: !look.Muted,
                                                wornUnitTiles: (float)(asset.BaseRecipe.Unit * gearScale), muted: muted,
                                                finish: finish);
        if (dither) asset.DetailDitherMaterial = made;
        else asset.DetailMaterial = made;
        return made;
    }

    // CR5-fix (independent review finding 2, minor): BuildWornFinish and SrgbToLinear moved to WornFinishBuilder.cs
    // under scripts/people/ (engine-free, linked into Game1.Visual.Tests by its `scripts\people\*.cs` wildcard), so
    // this method's math is under a real xunit fixture instead of unlinked, untestable code in this godot/ file.
    // DetailMaterialFor above calls WornFinishBuilder.BuildWornFinish directly; see that file for the full doc.

    private void ApplyCell(in PersonFrame frame)
    {
        if (frame.Cell != _cell)
        {
            _cell = frame.Cell;
            OnCellChanged(_cell);
        }
        // CBS 8: A0 and A1 cast shadows, A2 does not. D43/D76: the shadow-only body (the local player in first person)
        // casts the ground shadow and draws nothing.
        var shadow = frame.Cell == FirstPersonCell.ShadowOnly
            ? GeometryInstance3D.ShadowCastingSetting.ShadowsOnly
            : _lod is BodyLod.A0 or BodyLod.A1 ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
        if (shadow != _shadow)
        {
            _mesh!.CastShadow = shadow;
            _shadow = shadow;
        }
        var show = frame.Cell != FirstPersonCell.Hide && _lod != BodyLod.Hidden;
        if (show != _meshShown)
        {
            _mesh!.Visible = show;
            _meshShown = show;
        }
    }

    private void WriteUniforms(bool force)
    {
        for (var i = 0; i < UniformNames.Length; i++)
        {
            if (!force && !Differs(_wanted[i], _uniforms[i])) continue;
            _mesh!.SetInstanceShaderParameter(UniformNames[i], _wanted[i]);
            _uniforms[i] = _wanted[i];
        }
        _uniformsWritten = true;
    }

    private void WriteNode(Transform3D bodyLocal)
    {
        if (SameBits(bodyLocal, _nodeWritten)) return;
        Transform = bodyLocal;
        _nodeWritten = bodyLocal;
    }

    private void WriteBones(BodyPoseSolver solver)
    {
        // CBS 5.13: only changed joints go to SetBonePose; joint 0 is pinned to identity by the rig and never rewritten.
        if (solver.JointsChangedThisTick == 0) return;
        var rig = _asset!.Rig;
        var locals = solver.LocalRotations;
        for (var j = 1; j < _bones.Length; j++)
        {
            var q = locals[j];
            if (SameBits(q, _bones[j])) continue;
            _skeleton!.SetBonePose(j, PoseOf(rig, j, q));
            _bones[j] = q;
        }
    }

    // =================================================================================================================
    // The nameplate and the dev marker (D68, D59)
    // =================================================================================================================

    private void BuildMarkers(LookRecipe look)
    {
        var plate = PeopleLibrary.Context?.Kit.Player.Nameplate;
        if (_nameplate is null)
        {
            // Today's village label, kept (D68: villagers keep today's label text, now riding APEX). Top level, so the plate
            // stands upright over the head instead of leaning and bobbing with the body node's BodyLocal.
            _nameplate = new Label3D
            {
                Name = "Nameplate", TopLevel = true, FontSize = 38, OutlineSize = 10,
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, Modulate = new Color(1f, 0.95f, 0.7f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            AddChild(_nameplate);
        }
        if (_kind != PersonKind.Villager && string.IsNullOrEmpty(_nameplateText)) _nameplateText = plate?.Text ?? "Player";
        _nameplate.Text = _nameplateText ?? "";

        // D59: the dev marker shows a role fallthrough to the team (review captures, PEOPLE_DEV_MARKERS=1), never to players:
        // a look carries it only when the markers were on. A small magenta box over the plate, unshaded so it reads at night.
        if (look.DevMarker && _devMarker is null)
        {
            _devMarker = new MeshInstance3D
            {
                Name = "DevMarker", TopLevel = true,
                Mesh = new BoxMesh { Size = new Vector3(0.08f, 0.08f, 0.08f) },
                MaterialOverride = new StandardMaterial3D
                {
                    AlbedoColor = new Color(1f, 0f, 1f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                },
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            };
            AddChild(_devMarker);
        }
        else if (!look.DevMarker && _devMarker is not null)
        {
            _devMarker.QueueFree();
            _devMarker = null;
        }
    }

    private void PlaceMarkers()
    {
        var plate = PeopleLibrary.Context?.Kit.Player.Nameplate;
        var lift = (float)(plate?.Lift ?? 0.35);
        var top = _root + new Vector3(0f, Apex + lift, 0f);
        if (_nameplate is not null)
        {
            _nameplate.GlobalPosition = top;
            // D68: the local player's own plate is hidden (player.nameplate.own false); another player's (a Preview clone
            // stands in) is shown, and stays as the far marker to farTiles after the body hides (D64). A villager's plate
            // shows while its body does.
            var far = (float)(plate?.FarTiles ?? 160);
            var visible = _kind switch
            {
                PersonKind.Player => plate?.Own ?? false,
                PersonKind.Preview => _distance <= far,
                _ => _lod != BodyLod.Hidden && !string.IsNullOrEmpty(_nameplateText),
            };
            if (_nameplate.Visible != visible) _nameplate.Visible = visible;
        }
        if (_devMarker is not null) _devMarker.GlobalPosition = top + new Vector3(0f, 0.25f, 0f);
    }

    // =================================================================================================================
    // Sockets, the hand frame, the head, the hit (spec 5.6, 5.8, D43, D49)
    // =================================================================================================================

    /// <summary>The solver's plan-level answer (CBS 6.6); false before Ready.</summary>
    public bool Publishes(BodySocket s) => _ready && _solver!.Publishes(s);

    /// <summary>This tick's world point, from the solver's own arrays (fact 24), never read back from the Skeleton3D, whose
    /// poses the engine applies deferred. Null before Ready, for a freed body, or for a socket the body does not publish.</summary>
    public Vector3? SocketWorld(BodySocket s)
    {
        if (!IsInstanceValid(this) || !_ready) return null;
        return _solver!.Publishes(s) ? _solver.SocketWorld(s) : null;
    }

    /// <summary>
    /// The hand frame (spec 5.6): the HAND.R (or HAND.L) socket point and the wrist joint's global rotation from the solver's
    /// own arrays, turned by weapon-models.json <c>grip.pitchDeg</c> about the hand's lateral axis (the wrist frame's z: at
    /// rest every joint frame is the body's own axes, x forward, y up, z lateral). GripMath (W3c) adds the grip offset in
    /// this frame. Before Ready: the node's position and the identity.
    /// </summary>
    public (Vector3 Point, Basis Frame) HandFrame(bool right)
    {
        if (!_ready || _solver is not { } solver || _asset is not { } asset) return (GlobalPosition, Basis.Identity);
        var point = solver.SocketWorld(right ? BodySocket.HandR : BodySocket.HandL) ?? GlobalPosition;
        var wrist = IndexOf(asset.Rig, right ? "arm.R.2" : "arm.L.2");
        var basis = solver.BodyLocal.Basis * (wrist >= 0 ? solver.JointGlobals[wrist].Basis : Basis.Identity);
        var pitch = PeopleLibrary.Context?.Weapons.Grip.PitchDeg ?? 0.0;
        return (point, basis * new Basis(new Vector3(0f, 0f, 1f), Mathf.DegToRad((float)pitch)));
    }

    /// <summary>APEX above the root, tiles: the ASSEMBLED rest's apex less the rig's crouch (spec 5.5 step 6), so a plume
    /// lifts the nameplate. Revision 3 (spec 5.5, 5.8, D68): the wingless apex - the assembled rest's ApexY already leaves
    /// out every vertex weighted most to a Wing joint (LookAssembler), so a Solteria's arches, 0.30 tiles over her crown
    /// at rest and higher unfurled, never lift her name off her head; the cull box, by contrast, is grown from the whole
    /// rest bounds, wings included, so the arches are never culled at a frustum edge. 0 before Ready.</summary>
    public float Apex => _ready ? _asset!.Rest.ApexY - _asset.Rig.Crouch : 0f;

    /// <summary>
    /// The head blob's centre in world space (D43: the view switch measures the camera's distance to it): the base body's
    /// rest head centre carried by the head joint exactly as skinning carries a vertex (global x bind), under BodyLocal, at
    /// this tick's root. The node's position before Ready.
    /// </summary>
    public Vector3 HeadWorld
    {
        get
        {
            if (!_ready || _solver is not { } solver || _asset is not { } asset) return GlobalPosition;
            var j = asset.HeadJoint;
            var bodySpace = solver.JointGlobals[j] * (asset.Rig.Binds[j] * asset.HeadRest);
            return _root + solver.BodyLocal * bodySpace;
        }
    }

    /// <summary>
    /// A hit taken (spec 5.8, 5.9 item 5): the solver's existing hit layer (flash, flinch, CBS 5.8). The flash is white
    /// light: the player's damage carries no element hue the body should show. <paramref name="dmgFrac"/> is the damage over
    /// the maximum health. The player has no death verb (D67).
    /// </summary>
    public void Hit(Vector3 dirWorld, float dmgFrac)
    {
        if (_ready) _solver!.Hit(dirWorld, dmgFrac, false, new Color(1f, 1f, 1f));
    }

    private static int IndexOf(BodyRig rig, string joint)
    {
        var ids = rig.JointIds;
        for (var i = 0; i < ids.Count; i++) if (ids[i] == joint) return i;
        return -1;
    }

    /// <summary>CBS 5.1: rest orientation identity, rest translation pivot - parentPivot; the root at identity.</summary>
    private static Transform3D RestOf(BodyRig rig, int joint)
        => joint == 0 ? Transform3D.Identity : new Transform3D(Basis.Identity, rig.RestLocal[joint]);

    /// <summary>The bone pose composed exactly as BodyRig.Fk does, so the skeleton's globals are the solver's.</summary>
    private static Transform3D PoseOf(BodyRig rig, int joint, Quaternion local)
        => joint == 0 ? Transform3D.Identity : new Transform3D(new Basis(BodyPoseMath.Norm(local)), rig.RestLocal[joint]);

    /// <summary>CBS 8's cull box: the rest bounds grown by 0.6 x the half-diagonal on every side (the posed limbs, the lean,
    /// a held item's swing reaches past it but is its own node).</summary>
    private static Aabb CullBox(Aabb rest) => rest.Grow(0.6f * 0.5f * rest.Size.Length());

    private static bool Differs(Vector4 a, Vector4 b)
        => !(MathF.Abs(a.X - b.X) <= UniformEpsilon) || !(MathF.Abs(a.Y - b.Y) <= UniformEpsilon)
        || !(MathF.Abs(a.Z - b.Z) <= UniformEpsilon) || !(MathF.Abs(a.W - b.W) <= UniformEpsilon);

    private static bool SameBits(float a, float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);

    private static bool SameBits(Vector3 a, Vector3 b) => SameBits(a.X, b.X) && SameBits(a.Y, b.Y) && SameBits(a.Z, b.Z);

    private static bool SameBits(Quaternion a, Quaternion b)
        => SameBits(a.X, b.X) && SameBits(a.Y, b.Y) && SameBits(a.Z, b.Z) && SameBits(a.W, b.W);

    private static bool SameBits(Transform3D a, Transform3D b)
        => SameBits(a.Basis.X, b.Basis.X) && SameBits(a.Basis.Y, b.Basis.Y) && SameBits(a.Basis.Z, b.Basis.Z)
        && SameBits(a.Origin, b.Origin);
}
