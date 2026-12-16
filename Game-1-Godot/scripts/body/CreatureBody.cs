using Godot;

namespace Game1.Godot;

// Engine-bound (spec 10, wave 2): a Node3D script (the Godot source generators need the partial class), so it
// is NOT linked into either test project. It applies what wave 1's BodyPoseSolver produced - the pose itself
// is never computed here (D2) - and it reads the simulation only through the PoseInput it is handed (9.4: the
// adapter lives in CombatWorld.Bodies.cs). Every decision below is the solver's (LOD and its hysteresis, the
// posed-tick schedule, the tint, the dither flag, death Hidden); this node only turns them into engine writes,
// and only when the value changed (5.12, 5.13), because at 150 bodies the writes ARE the per-frame cost (8).

/// <summary>
/// One enemy's body (spec 7.0): a Skeleton3D and ONE MeshInstance3D whose Mesh is swapped on a LOD change
/// (D28), the per-instance solver, the tint ledger's uniform writes (5.12) and the socket source the renderer
/// is handed (D46, 6.6). Created by <see cref="BodyLibrary.Create"/> and added under the enemy's root node.
/// <para>
/// Node layout: this node carries the solver's <c>BodyLocal</c> (5.11); its one child is the Skeleton3D at
/// identity, whose one child is the MeshInstance3D at identity (the skinned-mesh layout Godot's skinning
/// expects: bone poses are skeleton space and the instance transform is applied on top). So skeleton space is
/// the solver's body space and <c>Skeleton.GetBoneGlobalPose(j)</c> equals <c>Solver.JointGlobals[j]</c>.
/// </para>
/// <para>
/// Ownership of the node's own properties: <c>Transform</c> belongs to <see cref="Tick"/> (5.11, D15: one
/// composer; any other write trips the external-write guard). <c>Visible</c> belongs to the caller (7.3's
/// Activate / Deactivate): the body hides for its own reasons (LOD Hidden and the finished death dissolve,
/// 8 and 5.10) on its MeshInstance3D only, so the two never fight over one flag.
/// </para>
/// <para>
/// Before Ready nothing here throws (the BODY_VERBOSE printer, BODY_DUMP and F12 walk bodies in every state):
/// <see cref="Recipe"/> and <see cref="GroundAt"/> are live; <see cref="Apex"/> is 0; <see cref="Publishes"/> is
/// false and <see cref="SocketWorld"/> null (6.6: a body that is not Ready is never asked, so neither counts);
/// <see cref="Tick"/>, <see cref="Hit"/>, <see cref="DotTick"/> and <see cref="BeginDeath"/> do nothing;
/// <see cref="Lod"/> is A0 and <see cref="Hidden"/> false; <see cref="Stats"/> is an all-zero LocomotionStats,
/// never null; <see cref="Asset"/>, <see cref="Solver"/>, <see cref="Skeleton"/> and <see cref="MeshInstance"/>
/// are null.
/// </para>
/// </summary>
public partial class CreatureBody : Node3D, IBodySocketSource
{
    // 5.12: a uniform is rewritten only when one of its components moved by more than 1/512 since the value last
    // written, which is below one step of an 8-bit channel, so no skipped write is ever visible.
    private const float UniformEpsilon = 1f / 512f;

    // The window BODY_VERBOSE's printer takes with TakeCounters (8). Static because the printer reports the whole
    // population, and bodies are created lazily and freed with their enemy (7.3), so no list of them is kept here.
    private static BodyCounters _counters = new();

    private readonly bool _inert;
    private readonly SpawnReason _reason;
    private readonly float _phaseSeed;
    private BodyRecipe _recipe;
    private bool _ready;
    private bool _attachFailed;

    private BodyAsset? _asset;
    private BodyPoseSolver? _solver;
    private Skeleton3D? _skeleton;
    private MeshInstance3D? _mesh;
    private bool _legged;

    // What the engine currently holds, so every write is a change (5.12, 5.13) and a Mesh swap can re-apply the
    // uniforms (D28): the local rotation last handed to SetBonePose per joint, the node transform last written,
    // the five instance uniforms in TintState order, the LOD index on the MeshInstance and its flags.
    private Quaternion[] _bones = [];
    private Transform3D _nodeWritten = Transform3D.Identity;
    private bool _externalWarned;
    private readonly Vector4[] _uniforms = new Vector4[5];
    private bool _uniformsWritten;
    private int _meshLod;
    private bool _ditherOn;
    // The BodyShell look on the MeshInstance's MaterialOverlay (5.9, 3.8). None means the overlay is null: a body
    // with no frost or phase draws once, so the shell costs a second pass only while a status shows it.
    private BodyShellKind _shellKind;
    private bool _meshShown = true;
    private GeometryInstance3D.ShadowCastingSetting _shadow = GeometryInstance3D.ShadowCastingSetting.On;
    private bool[] _stanceLast = [];
    // The root at the solver's previous posed tick (its private _lastRoot: seeded by the first Solve, moved on
    // every posed tick), so Aggregate sees the 5.4 reset jump that makes the solver drop its HasPosed feet.
    private Vector3 _lastPosedRoot;
    private bool _rootSeen;

    // 7.0: Stats is never null, also before Ready. Per instance, because LocomotionStats has public fields and a
    // shared zero object could be written through by any reader.
    private readonly LocomotionStats _zeroStats = new();

    private Func<double, double, float>? _groundAt;
    private GroundTile _tile;

    /// <summary>
    /// Godot instantiates script classes through a parameterless constructor (on assembly reload it re-creates
    /// live instances that way), so one must exist. It builds an inert body that never becomes Ready; this is
    /// why it, alone in the wave-2 scaffold, does not throw. Its <see cref="Recipe"/> is a MISS placeholder that
    /// says so, never null.
    /// </summary>
    public CreatureBody()
    {
        _inert = true;
        _recipe = InertRecipe("inert CreatureBody: made by the parameterless constructor, never attached");
    }

    /// <summary>
    /// The one construction path <see cref="BodyLibrary.Create"/> uses (7.0). The recipe is resolved at once
    /// (it is cheap and cached; <see cref="Recipe"/> is readable before Ready); the asset is looked up by
    /// <c>recipe.EnemyId</c> through <see cref="BodyLibrary.TryGetAsset"/> in <see cref="TryFinishAttach"/>.
    /// <paramref name="phaseSeed"/> is 4.2's per-instance phase, handed to the solver unchanged.
    /// </summary>
    internal CreatureBody(BodyRecipe recipe, SpawnReason reason, float phaseSeed)
    {
        // 7.0 promises no member throws; a null recipe is a caller bug, so the body stays inert (never Ready: the
        // enemy keeps its sprite or cube, D43) and says why through its Recipe instead of throwing at spawn.
        _inert = recipe is null;
        _recipe = recipe ?? InertRecipe("inert CreatureBody: BodyLibrary.Create passed no recipe");
        _reason = reason;
        _phaseSeed = phaseSeed;
    }

    /// <summary>Asset built and nodes attached (7.0). Hides Node.Ready, the engine's "ready" signal event: 7.0
    /// names the flag, and a subscriber to the signal must go through a Node reference.</summary>
    public new bool Ready => _ready;

    /// <summary>Attaches once the asset is built; true when Ready (7.0). Called every BodyPass tick until then (7.1).
    /// Main thread; works whether or not the node is in the scene tree yet (BodyLab and BODY_DUMP attach before
    /// they parent). If the attach itself throws, the error is pushed once and the body stays not Ready for good:
    /// its enemy keeps the sprite or cube (D43), which is visible, where a half-built body might not be.</summary>
    public bool TryFinishAttach()
    {
        if (_ready) return true;
        if (_inert || _attachFailed) return false;
        if (!BodyLibrary.TryGetAsset(_recipe.EnemyId, out var asset)) return false;
        try
        {
            Attach(asset);
        }
        catch (Exception ex)
        {
            _attachFailed = true;
            GD.PushError($"[body] attach failed for '{_recipe.EnemyId}'; the enemy keeps its sprite or cube (D43): {ex.Message}");
            return false;
        }
        return _ready;
    }

    private void Attach(BodyAsset asset)
    {
        var rig = asset.Rig;
        // The solver first: it is pure and the likeliest to reject its inputs, and nothing is parented until every
        // piece exists, so a throw leaves no half-attached node under the enemy.
        var solver = new BodyPoseSolver(rig, asset.Recipe, asset.Config, _phaseSeed, _reason);
        var n = rig.JointCount;

        var skeleton = new Skeleton3D { Name = "Skeleton" };
        MeshInstance3D? mesh = null;
        try
        {
            // 5.1: joint j is bone j (the Skin's binds are by index, W2b's ToSkin), rest orientation identity and
            // rest translation pivot - parentPivot. Joint 0 is the root, at identity: BodyRig.Fk pins global[0].
            for (var j = 0; j < n; j++)
            {
                var index = skeleton.AddBone(rig.JointIds[j]);
                if (index != j)
                    throw new InvalidOperationException($"Skeleton3D.AddBone('{rig.JointIds[j]}') returned {index}, expected {j}");
            }
            for (var j = 0; j < n; j++)
            {
                if (rig.Parents[j] >= 0) skeleton.SetBoneParent(j, rig.Parents[j]);
                skeleton.SetBoneRest(j, RestOf(rig, j));
            }
            // Pose every bone once with the solver's crouched rest (5.1 restPose): a fresh Skeleton3D's poses are
            // identity transforms, not its rests, so without this the first frame would draw every joint at the
            // origin. These count as bone writes: they are SetBonePose calls.
            var locals = solver.LocalRotations;
            _bones = new Quaternion[n];
            for (var j = 0; j < n; j++)
            {
                _bones[j] = locals[j];
                skeleton.SetBonePose(j, PoseOf(rig, j, locals[j]));
            }
            _counters.BoneWrites += n;

            mesh = new MeshInstance3D
            {
                Name = "Mesh",
                Mesh = asset.Lods[0],
                Skin = asset.Skin,
                Skeleton = new NodePath(".."),
                // 8: a fixed box, so Godot never recomputes a skinned AABB per frame and the body never pops at a
                // frustum edge while a limb swings out.
                CustomAabb = CullBox(rig.Rest.Bounds),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.On,
            };
            // 8: "Hidden, d > 90: VisibilityRangeEnd = 90", the A2 threshold. The stand-in config of a MISS body with
            // no config loaded (open issue A) sets it to +infinity, meaning never hidden; 0 is the engine's "no range
            // check", so a non-finite or non-positive threshold leaves the range off rather than handing the
            // renderer an infinity.
            var end = asset.Config.Animation.Lod.A2Tiles;
            if (float.IsFinite(end) && end > 0f) mesh.VisibilityRangeEnd = end;
            skeleton.AddChild(mesh);
        }
        catch
        {
            if (mesh is not null && mesh.GetParent() is null) mesh.Free();
            skeleton.Free();
            throw;
        }
        AddChild(skeleton);

        _asset = asset;
        _solver = solver;
        _skeleton = skeleton;
        _mesh = mesh;
        // The asset's recipe from now on: after a BodyLibrary.Init that replaced the config, the asset looked up by
        // EnemyId can come from a newer resolve than the recipe handed to the constructor, and Recipe, the rig and
        // the solver must describe one body.
        _recipe = asset.Recipe;
        _legged = BodyRig.IsLeggedGait(asset.Recipe.Gait.Kind) && solver.LegCount > 0;
        _stanceLast = new bool[solver.LegCount];
        _meshLod = 0;
        _ready = true;
    }

    /// <summary>One solver step, then the node, bone and uniform writes (7.0, 5.11, 5.12, 8).</summary>
    public void Tick(in PoseInput input)
    {
        if (!_ready || !IsInstanceValid(this)) return;
        var solver = _solver!;
        var c = _counters;

        // 5.11 / D15: warn once if anything but this method wrote the node since the last Tick. The expectation is
        // re-based on what was found, so one foreign write counts once, a Tween fighting every frame counts every
        // tick, and the next posed tick writes the composed transform back over it.
        var found = Transform;
        if (!SameBits(found, _nodeWritten))
        {
            c.ExternalWrites++;
            if (!_externalWarned)
            {
                _externalWarned = true;
                GD.PushWarning($"[body] external write to body transform: {_recipe.EnemyId}");
            }
            _nodeWritten = found;
        }

        if (!_rootSeen)
        {
            _lastPosedRoot = input.RootWorld;
            _rootSeen = true;
        }
        var before = solver.PosedTicks;
        solver.Solve(input, _groundAt);
        // The solver decides the schedule (5.6: A1 every a1Every ticks staggered, A2 every a2Every, Hidden never,
        // every LOD every tick while attacking); a skipped tick changed no output, so nothing is written for it.
        var posed = solver.PosedTicks != before;
        // Any tick away from A0, skipped ones included, re-seats the solver's plants when it comes back (UpdateLod
        // clears _plantsInit on entering A0, and StepFeetA0 then clears HasPosed), so the plant sampler forgets too.
        if (solver.Lod != BodyLod.A0) Array.Clear(_stanceLast);

        if (posed)
        {
            WriteNode(solver.BodyLocal);
            WriteBones(solver);
            Aggregate(solver, c, input.RootWorld);
        }

        // D28: LOD follows the solver, whose ladder carries the hysteresis and holds still through windup, active
        // and recovery; the swap re-applies what the new mesh's instance may have lost (the surface-0 dither
        // override and the five instance uniforms).
        var swapped = SwapLod(solver.Lod, c);
        if (swapped && _ditherOn) _mesh!.SetSurfaceOverrideMaterial(0, BodyShaders.Dither);
        if (posed) WriteTint(solver.Tint, force: swapped || !_uniformsWritten, c);
        else if (swapped && _uniformsWritten) ReapplyTint(c);

        // D29: the dither shader only while dissolving or ghosted, on surface 0 only; the Flame surface keeps its
        // own material, which fades by itself. null restores the mesh's own surface material.
        var dither = solver.UseDither;
        if (dither != _ditherOn)
        {
            _mesh!.SetSurfaceOverrideMaterial(0, dither ? BodyShaders.Dither : null);
            _ditherOn = dither;
        }

        // 5.9 / 3.8 BodyShell: the overlay follows the status, and is written only when its look changes. A LOD
        // swap keeps it: MaterialOverlay belongs to the instance, not to the mesh.
        var shell = ShellKindFor(input, solver);
        if (shell != _shellKind)
        {
            _mesh!.MaterialOverlay = BodyShaders.ShellFor(shell, ShellUnit(_recipe));
            _shellKind = shell;
        }

        // 8: A0 and A1 cast shadows, A2 does not; 5.9: an Invisible body casts none either (a dead body reads no
        // status, fact 8, so a corpse's stale flag is ignored).
        var lod = solver.Lod;
        var casts = (lod == BodyLod.A0 || lod == BodyLod.A1) && !(input.Invisible && !solver.IsDead);
        var shadow = casts ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
        if (shadow != _shadow)
        {
            _mesh!.CastShadow = shadow;
            _shadow = shadow;
        }

        var show = !(solver.Hidden || lod == BodyLod.Hidden);
        if (show != _meshShown)
        {
            _mesh!.Visible = show;
            _meshShown = show;
        }
    }

    /// <summary>
    /// Which shell this tick shows (5.9). Alive: Phased shows the hex lattice and Frozen the frost film; Phased
    /// wins when both hold, because the phased body is also ghost-dithered (5.9) and a frost film over a
    /// half-discarded body would read as a broken frost rather than as a phase. Invisible shows none: a shell
    /// would outline the body the ghost dither is hiding (invisibleGhost 0.85). Dead: the sim's flags are masked
    /// false for a corpse (5.2, fact 8), but the solver fades the corpse's status rim over fallSec from its last
    /// live value (5.12), so the look the body died with is kept while that rim is still above one 8-bit step,
    /// and the shell thaws with the status lean instead of popping off on the killing blow. A rim of zero shows
    /// none in either case: the shell's alpha is scaled by rim.a, so it would be an invisible second pass.
    /// </summary>
    private BodyShellKind ShellKindFor(in PoseInput input, BodyPoseSolver solver)
    {
        var rimOn = solver.Tint.Rim.W > UniformEpsilon;
        if (!rimOn) return BodyShellKind.None;
        if (solver.IsDead) return _shellKind;
        if (input.Invisible) return BodyShellKind.None;
        if (input.Phased) return BodyShellKind.Phase;
        if (input.Frozen) return BodyShellKind.Frost;
        return BodyShellKind.None;
    }

    /// <summary>3.8's Unit for the shell push: the recipe's tiles per plan unit (2.1). The MISS recipe carries
    /// one too (1 x visual size, BodyResolver.Miss); a recipe without it falls back to its visual size, so a frozen
    /// marker still gets a shell scaled to what is drawn.</summary>
    private static float ShellUnit(BodyRecipe r) => r.Unit > 0f && float.IsFinite(r.Unit) ? r.Unit : r.VisualSize;

    private void WriteNode(Transform3D bodyLocal)
    {
        // 5.11: written once per posed tick; an unchanged transform is not rewritten (a standing A0 body's node is
        // still between hits, and each Node3D transform write fans out notifications to its subtree).
        if (SameBits(bodyLocal, _nodeWritten)) return;
        Transform = bodyLocal;
        _nodeWritten = bodyLocal;
    }

    private void WriteBones(BodyPoseSolver solver)
    {
        // 5.13: only changed joints go to SetBonePose. The solver already counts them; a tick with none skips the
        // walk. Joint 0 is never rewritten: BodyRig.Fk pins global[0] to identity whatever its local says, and the
        // skeleton must agree with the solver's globals (9.2 readback).
        if (solver.JointsChangedThisTick == 0) return;
        var rig = _asset!.Rig;
        var locals = solver.LocalRotations;
        var writes = 0;
        for (var j = 1; j < _bones.Length; j++)
        {
            var q = locals[j];
            if (SameBits(q, _bones[j])) continue;
            _skeleton!.SetBonePose(j, PoseOf(rig, j, q));
            _bones[j] = q;
            writes++;
        }
        _counters.BoneWrites += writes;
    }

    private bool SwapLod(BodyLod lod, BodyCounters c)
    {
        // Hidden keeps the mesh it had: nothing is drawn, so no swap (and no skin-buffer reallocation, 8) is spent
        // on a mesh nobody sees; the first visible LOD after it swaps only if it differs.
        if (lod == BodyLod.Hidden) return false;
        var index = (int)lod;
        var lods = _asset!.Lods;
        if (index == _meshLod || index >= lods.Length) return false;
        // The MISS asset holds its one mesh in all three slots (W2.0 decision 8). MeshInstance3D.set_mesh returns
        // early for the mesh it already has, so nothing was lost and nothing is re-applied or counted as a swap.
        if (ReferenceEquals(lods[index], lods[_meshLod]))
        {
            _meshLod = index;
            return false;
        }
        _mesh!.Mesh = lods[index];
        _meshLod = index;
        c.MeshSwaps++;
        return true;
    }

    private void WriteTint(in TintState tint, bool force, BodyCounters c)
    {
        WriteUniform(0, BodyShaders.PLean, tint.Lean, force, c);
        WriteUniform(1, BodyShaders.PFlash, tint.Flash, force, c);
        WriteUniform(2, BodyShaders.PRim, tint.Rim, force, c);
        WriteUniform(3, BodyShaders.PState, tint.State, force, c);
        WriteUniform(4, BodyShaders.PFx, tint.Fx, force, c);
        _uniformsWritten = true;
    }

    private void WriteUniform(int slot, StringName name, Vector4 value, bool force, BodyCounters c)
    {
        if (!force && !Differs(value, _uniforms[slot])) return;
        _mesh!.SetInstanceShaderParameter(name, value);
        _uniforms[slot] = value;
        c.UniformWrites++;
    }

    private void ReapplyTint(BodyCounters c)
    {
        // D28 on a tick the solver skipped: the cached values are what the ledger last wanted, so they go back on
        // unchanged. Counted: they are SetInstanceShaderParameter calls like any other.
        _mesh!.SetInstanceShaderParameter(BodyShaders.PLean, _uniforms[0]);
        _mesh.SetInstanceShaderParameter(BodyShaders.PFlash, _uniforms[1]);
        _mesh.SetInstanceShaderParameter(BodyShaders.PRim, _uniforms[2]);
        _mesh.SetInstanceShaderParameter(BodyShaders.PState, _uniforms[3]);
        _mesh.SetInstanceShaderParameter(BodyShaders.PFx, _uniforms[4]);
        c.UniformWrites += 5;
    }

    private void Aggregate(BodyPoseSolver solver, BodyCounters c, Vector3 root)
    {
        var s = solver.Stats;
        // 5.4: a jump larger than feet.resetJump resets the gait, and the solver's ResetGait clears every foot's
        // HasPosed, so that tick measures no foot. The same Vector2 test on the same floats as the solver's
        // Integrate, so the two agree bit for bit; without it the teleport tick would add a zero sample.
        var d = new Vector2(root.X - _lastPosedRoot.X, root.Z - _lastPosedRoot.Z);
        if (!d.IsFinite()) d = Vector2.Zero;
        var jumped = d.Length() > _asset!.Config.Animation.Feet.ResetJump;
        _lastPosedRoot = root;
        c.PosedTicks++;
        c.ForcedSlides += s.ForcedSlides;
        c.CatchUpSteps += s.CatchUpSteps;
        c.WhipClearanceFixes += s.WhipClearanceFixes;
        c.ScaleClamps += s.ScaleClamps;
        c.SlideMax = MathF.Max(c.SlideMax, s.SlideMax);
        c.UnderMax = MathF.Max(c.UnderMax, s.Under);

        // "plants mean" (8) averages the ticks that measured a stance foot. The solver reports 0 both for "no
        // stance foot measured" and for "stance feet that did not move" (every standing body), so the sample is
        // decided here by the solver's own rule (5.6 measured slide: an A0, legged, living body, a foot in stance
        // this posed tick and the one before, and no reset since). Without it the mean would drop every standing
        // body's zeros and overstate the slide.
        if (!_legged || solver.IsDead || solver.Lod != BodyLod.A0)
        {
            Array.Clear(_stanceLast);
            return;
        }
        // The jump tick itself measures nothing but still records its stance, as the solver's Measure does.
        if (jumped) Array.Clear(_stanceLast);
        var measured = false;
        for (var i = 0; i < _stanceLast.Length; i++)
        {
            var stance = solver.LegMode(i) == "Stance";
            if (stance && _stanceLast[i]) measured = true;
            _stanceLast[i] = stance;
        }
        if (!measured) return;
        c.SlideSum += s.SlideMean;
        c.SlideSamples++;
    }

    /// <summary>APEX height above the root, tiles (6.1: Rest.ApexY − crouch). 0 before Ready.</summary>
    public float Apex => _ready ? _asset!.Rig.Rest.ApexY - _asset.Rig.Crouch : 0f;

    /// <summary>The solver's plan-level answer (6.6, D46); false before Ready.</summary>
    public bool Publishes(BodySocket s) => _ready && _solver!.Publishes(s);

    /// <summary>
    /// This tick's world point (6.6): the posed corpse too; null only for a freed body, or for a socket this body
    /// does not publish, which also counts in <see cref="BodyCounters.UnboundSocketCalls"/>. Computed from the
    /// solver's own arrays, never read back from the Skeleton3D, whose poses the engine applies deferred (5.2).
    /// </summary>
    public Vector3? SocketWorld(BodySocket s)
    {
        if (!IsInstanceValid(this) || !_ready) return null;
        if (!_solver!.Publishes(s))
        {
            _counters.UnboundSocketCalls++;
            return null;
        }
        return _solver.SocketWorld(s);
    }

    /// <summary>5.8: a weapon or skill hit; <paramref name="dirWorld"/> points away from the attacker.</summary>
    public void Hit(Vector3 dirWorld, float dmgFrac, bool crit, Color hue)
    {
        if (_ready) _solver!.Hit(dirWorld, dmgFrac, crit, hue);
    }

    /// <summary>5.8: a damage-over-time tick, a status-hue flash and a spine shiver.</summary>
    public void DotTick(Color hue)
    {
        if (_ready) _solver!.DotTick(hue);
    }

    /// <summary>5.10: called once at the IsAlive edge with killer − body.</summary>
    public void BeginDeath(Vector3 killerDirWorld)
    {
        if (_ready) _solver!.BeginDeath(killerDirWorld);
    }

    /// <summary>The solver's LOD (8, D28); A0 before Ready.</summary>
    public BodyLod Lod => _ready ? _solver!.Lod : BodyLod.A0;

    /// <summary>
    /// True while the body draws nothing for its own reasons: the LOD ladder put it past the A2 threshold (8), or
    /// its death dissolve finished (5.10). Either way its MeshInstance3D is hidden and the solver does not pose it.
    /// Never the caller's <c>Visible</c> (7.3). False before Ready.
    /// </summary>
    public bool Hidden => _ready && (_solver!.Hidden || _solver.Lod == BodyLod.Hidden);

    /// <summary>The solver's per-tick locomotion stats (7.0); an all-zero object before Ready, never null.</summary>
    public LocomotionStats Stats => _ready ? _solver!.Stats : _zeroStats;

    /// <summary>The resolved recipe (7.0), readable before Ready; once Ready, the attached asset's own.</summary>
    public BodyRecipe Recipe => _recipe;

    /// <summary>
    /// The HMesh sampler handed to <see cref="BodyPoseSolver.Solve"/> (5.2: groundAt, world x and z in tiles,
    /// TerrainHeightField.HMesh's signature). Not in 7.0's block: 7.0's <c>Tick(in PoseInput)</c> has no slot
    /// for it and PoseInput carries only GroundOffset, yet foot plants (5.6), slope tilt and the corpse ground
    /// clamp (5.10) all read the ground. Set once by whoever creates the body (CombatWorld: HMesh; BodyLab: its
    /// flat stage); null means flat ground at the solver's fallback. Setting it drops the tile cache.
    /// </summary>
    public Func<double, double, float>? GroundAt
    {
        get => _groundAt;
        set
        {
            _groundAt = value;
            _tile = default;
        }
    }

    /// <summary>
    /// <c>HMesh(root) − H(root)</c> for <see cref="PoseInput.GroundOffset"/>, through this body's tile cache (5.2
    /// names the cache CreatureBody's; BodyInputs, 7.1, is its one caller). <paramref name="rootWorld"/> is the
    /// root node position just written, <c>(x, H(x, y), y)</c> (7.1), so H(root) is its Y and HMesh comes from
    /// <see cref="GroundAt"/> at world (X, Z); 0 when GroundAt is null. Not in 7.0's block. Valid before Ready.
    /// <para>
    /// The cache holds the four corner heights of the tile the root stands on. HMesh is H interpolated bilinearly
    /// between integer corners (TerrainHeightField.HMesh) and equals H exactly at a corner, so four GroundAt reads
    /// per tile entered (sixteen H calls) replace four H calls per tick, and the interpolation below repeats
    /// HMesh's own expression, so the answer is bit-identical. The cache therefore assumes what decision 21 of the
    /// wave-2 API states: GroundAt is bilinear on the integer tile grid, as HMesh and a flat stage are.
    /// </para>
    /// </summary>
    public float GroundOffsetAt(Vector3 rootWorld)
    {
        var ground = _groundAt;
        if (ground is null) return 0f;
        double x = rootWorld.X, y = rootWorld.Z;
        if (!double.IsFinite(x) || !double.IsFinite(y)) return 0f;
        return GroundTile.Sample(ref _tile, ground, x, y) - rootWorld.Y;
    }

    /// <summary>
    /// The attached asset, null before Ready. Not in 7.0's block: BodyLab and BODY_DUMP read the rig and the
    /// per-LOD build stats of the body they are looking at (9.2, 9.3).
    /// </summary>
    public BodyAsset? Asset => _asset;

    /// <summary>
    /// The per-instance solver, null before Ready. Not in 7.0's block: BodyLab's readback compares its
    /// JointGlobals with <see cref="Skeleton"/> (9.2), PG_SELFTEST's aim lock reads the effector (9.4), and
    /// BODY_DUMP prints its substitutions and ignored verb keys (9.3). Read it; never call Solve on it.
    /// </summary>
    public BodyPoseSolver? Solver => _solver;

    /// <summary>
    /// The body's Skeleton3D, null before Ready: a child of this node at identity, so that its skeleton space is
    /// the solver's body space and <c>Skeleton.GetBoneGlobalPose(j)</c> equals <c>Solver.JointGlobals[j]</c>
    /// once the engine has applied the pose (9.2 readback, ≤ 1e-4 tiles after two frames). Read it; the bone
    /// poses are this node's to write.
    /// </summary>
    public Skeleton3D? Skeleton => _skeleton;

    /// <summary>
    /// The one MeshInstance3D (D28), null before Ready. BodyLab puts its mask override on it (9.2: BodyMask as
    /// MaterialOverride, which covers the Flame surface too) and the criterion-9 probes of spec 11 toggle
    /// surface 1 through it. Game code never touches it: surface 0's override belongs to the dither swap (D29).
    /// </summary>
    public MeshInstance3D? MeshInstance => _mesh;

    /// <summary>The BodyShell look on the MeshInstance's overlay right now (5.9); None before Ready and whenever
    /// the overlay is null. BodyLab's status captures check it against the status they pose.</summary>
    public BodyShellKind Shell => _shellKind;

    // ---- the Portrait arm (7.3) ---------------------------------------------------------------------------

    /// <summary>7.3: the portrait is 0.8 tiles tall (PixelSize = 0.8 / texture height) ...</summary>
    public const float PortraitHeight = 0.8f;

    /// <summary>... and its centre sits 1.05 tiles above APEX, over the nameplate at APEX + 0.35.</summary>
    public const float PortraitLift = 1.05f;

    // One mipmapped copy per figure texture, shared by every portrait of that species (IconCache keeps one figure
    // per icon path for the whole run, so keying on the texture object is keying on the species art). Main
    // thread only, like every node this class builds.
    private static readonly Dictionary<Texture2D, (Texture2D Tex, bool Mipped)> PortraitTextures = new();

    /// <summary>
    /// The Portrait arm's figure for this body (7.3), built in one place for the game (CombatWorld.SyncPortrait)
    /// and for BodyLab's ab_portrait capture, so the lab photographs what the game draws. The caller parents it
    /// under the ENEMY ROOT, not under this node: this node carries BodyLocal (5.11), so a portrait below it would
    /// bob with the idle, lean into every telegraph and topple with the corpse. It is returned hidden; 7.3 shows
    /// it exactly when the nameplate is shown.
    /// <para>
    /// 7.3's numbers are kept as written (billboard, unshaded, PixelSize = 0.8 / height, centre at APEX + 1.05).
    /// The polish is in how it is drawn:
    /// </para>
    /// <list type="bullet">
    /// <item>Mipmapped, trilinear. IconCache's figure is up to 256 px tall and has no mipmaps; at the player's
    /// 8-tile camera the 0.8-tile portrait covers about 50 px, a 5x minification that a plain linear sample turns
    /// into shimmer as the camera moves. A mip chain (generated once per species, on the main thread) filters it.
    /// The figure is a straight-alpha RGBA8 image whose faded rim keeps its painted colour (IconCache's radial
    /// mask scales alpha only), so averaging it into mips adds no dark fringe.</item>
    /// <item>No shadow, said explicitly. A Sprite3D's CastShadow defaults to On; with today's alpha-blended draw
    /// the figure printed no shadow (BodyLab, Godot 4.4.1: 0 pixels changed below it), but that rests on the
    /// transparency mode, and a portrait switched to alpha-scissor or opaque-prepass would print a detached disc
    /// a tile from its creature. Off keeps the nameplate art out of the shadow pass whatever its mode.</item>
    /// </list>
    /// A texture that cannot be mipmapped (compressed, empty, or not readable) is used as it is, with plain
    /// linear filtering, so a portrait is never lost to the polish.
    /// </summary>
    public Sprite3D MakePortrait(Texture2D figure)
    {
        var (tex, mipped) = PortraitTexture(figure);
        return new Sprite3D
        {
            Name = "Portrait",
            Texture = tex,
            Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
            Shaded = false,
            TextureFilter = mipped ? BaseMaterial3D.TextureFilterEnum.LinearWithMipmaps : BaseMaterial3D.TextureFilterEnum.Linear,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            PixelSize = PortraitHeight / Math.Max(1, figure.GetHeight()),
            Position = new Vector3(0f, Apex + PortraitLift, 0f),
            Visible = false,
        };
    }

    private static (Texture2D Tex, bool Mipped) PortraitTexture(Texture2D figure)
    {
        if (PortraitTextures.TryGetValue(figure, out var cached)) return cached;
        var result = (Tex: figure, Mipped: false);
        try
        {
            // Texture2D says nothing about mipmaps in 4.4's API; its Image does (a copy read back from the
            // texture, so a figure that already carries mips is used as it is).
            var img = figure.GetImage();
            if (img is not null && !img.IsEmpty())
            {
                if (img.HasMipmaps()) result = (figure, true);
                else if (!img.IsCompressed() && img.GenerateMipmaps() == Error.Ok)
                    result = (ImageTexture.CreateFromImage(img), true);
            }
        }
        catch (Exception ex)
        {
            // Presentation must not fail a spawn; say once, per figure, why this portrait is unfiltered.
            GD.PushWarning($"[body] portrait mipmaps failed; drawing the figure unfiltered: {ex.Message}");
        }
        PortraitTextures[figure] = result;
        return result;
    }

    /// <summary>
    /// The BODY_VERBOSE statistics (8) accumulated by every body since the previous call, handed over and reset
    /// in one step so a 2 s printer reports its own window. The counts the printer can read off the bodies
    /// themselves (live, A0/A1/A2, hidden, notReady, miss, derived) and the ones owned elsewhere (pose ms,
    /// unpublishedPrefs, planlessStrikes) are not here. Main thread only, like Tick.
    /// </summary>
    public static BodyCounters TakeCounters()
    {
        var window = _counters;
        _counters = new BodyCounters();
        return window;
    }

    private static BodyRecipe InertRecipe(string reason)
        => new() { IsMiss = true, MissReason = reason, Route = "miss" };

    /// <summary>5.1: rest orientation identity, rest translation pivot − parentPivot; the root at identity.</summary>
    private static Transform3D RestOf(BodyRig rig, int joint)
        => joint == 0 ? Transform3D.Identity : new Transform3D(Basis.Identity, rig.RestLocal[joint]);

    /// <summary>
    /// The bone pose the engine composes exactly as BodyRig.Fk does, <c>Transform3D(Basis(Norm(local)), restLocal)</c>,
    /// with the same normalisation, so the skeleton's globals are the solver's (9.2 readback ≤ 1e-4).
    /// </summary>
    private static Transform3D PoseOf(BodyRig rig, int joint, Quaternion local)
        => joint == 0 ? Transform3D.Identity : new Transform3D(new Basis(BodyPoseMath.Norm(local)), rig.RestLocal[joint]);

    /// <summary>
    /// 8's CustomAabb: the rest bounds grown by 0.6 × the bounding radius on every side (the posed limbs, the whip,
    /// the lean) and down by a further 0.5 × the rest height (a topple). The bounding radius is the rest box's
    /// half-diagonal. The box is in the MeshInstance's own space, which is body space under this node's BodyLocal,
    /// so the ground offset, crouch, lean, hit offset and the death transform all reach it through the node
    /// transform the renderer applies to it.
    /// </summary>
    private static Aabb CullBox(Aabb rest)
    {
        var grown = rest.Grow(0.6f * 0.5f * rest.Size.Length());
        var drop = 0.5f * rest.Size.Y;
        return new Aabb(grown.Position - new Vector3(0f, drop, 0f), grown.Size + new Vector3(0f, drop, 0f));
    }

    /// <summary>5.12: a component moved by more than 1/512. A NaN component always differs, so a broken value is
    /// written (and shows up in uniformWrites) rather than silently held back.</summary>
    private static bool Differs(Vector4 a, Vector4 b)
        => !(MathF.Abs(a.X - b.X) <= UniformEpsilon) || !(MathF.Abs(a.Y - b.Y) <= UniformEpsilon)
        || !(MathF.Abs(a.Z - b.Z) <= UniformEpsilon) || !(MathF.Abs(a.W - b.W) <= UniformEpsilon);

    // Bit-exact comparisons. Node3D stores a set transform verbatim and returns it verbatim, so a transform read
    // back unchanged has the same bits; float == would call a NaN transform an external write every tick and a
    // NaN rotation changed every tick.
    private static bool SameBits(float a, float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);

    private static bool SameBits(Vector3 a, Vector3 b) => SameBits(a.X, b.X) && SameBits(a.Y, b.Y) && SameBits(a.Z, b.Z);

    private static bool SameBits(Quaternion a, Quaternion b)
        => SameBits(a.X, b.X) && SameBits(a.Y, b.Y) && SameBits(a.Z, b.Z) && SameBits(a.W, b.W);

    private static bool SameBits(Transform3D a, Transform3D b)
        => SameBits(a.Basis.X, b.Basis.X) && SameBits(a.Basis.Y, b.Basis.Y) && SameBits(a.Basis.Z, b.Basis.Z)
        && SameBits(a.Origin, b.Origin);

    /// <summary>One tile of 5.2's CreatureBody tile cache: its integer corner and HMesh's four corner heights.</summary>
    private struct GroundTile
    {
        private bool _valid;
        private double _x0, _y0;
        private float _h00, _h10, _h01, _h11;

        /// <summary>HMesh at (x, y) (sim y = world Z), refilling the cache when (x, y) left its tile. The expression
        /// is TerrainHeightField.HMesh's, term for term, so a cached answer is the direct answer's bits.</summary>
        public static float Sample(ref GroundTile t, Func<double, double, float> ground, double x, double y)
        {
            var x0 = Math.Floor(x);
            var y0 = Math.Floor(y);
            if (!t._valid || t._x0 != x0 || t._y0 != y0)
            {
                t._h00 = ground(x0, y0);
                t._h10 = ground(x0 + 1, y0);
                t._h01 = ground(x0, y0 + 1);
                t._h11 = ground(x0 + 1, y0 + 1);
                t._x0 = x0;
                t._y0 = y0;
                t._valid = true;
            }
            var tx = (float)(x - x0);
            var ty = (float)(y - y0);
            return (t._h00 * (1 - tx) + t._h10 * tx) * (1 - ty)
                 + (t._h01 * (1 - tx) + t._h11 * tx) * ty;
        }
    }
}

/// <summary>
/// The per-window BODY_VERBOSE aggregates CreatureBody owns (spec 8's line: boneWrites, uniformWrites,
/// unboundSocketCalls, and the plant block aggregated from each posed tick's <see cref="LocomotionStats"/>).
/// </summary>
public sealed class BodyCounters
{
    /// <summary>Ticks on which a body ran its solver.</summary>
    public long PosedTicks;
    /// <summary>Skeleton3D.SetBonePose calls (changed joints only, 5.13; plus one per joint at attach).</summary>
    public long BoneWrites;
    /// <summary>SetInstanceShaderParameter calls (5.12: only on a change above 1/512, plus the five a first posed
    /// tick or a LOD mesh swap writes unconditionally).</summary>
    public long UniformWrites;
    /// <summary>SocketWorld asked for a socket the body does not publish (6.6; 12.1 requires 0).</summary>
    public long UnboundSocketCalls;
    /// <summary>LOD mesh swaps (D28, 8).</summary>
    public long MeshSwaps;
    /// <summary>External-write guard firings (5.11).</summary>
    public long ExternalWrites;
    /// <summary>Sum of each posed tick's LocomotionStats.SlideMean over the ticks that had a stance foot, and
    /// that tick count: "plants mean" is SlideSum / SlideSamples.</summary>
    public double SlideSum;
    public long SlideSamples;
    /// <summary>Largest LocomotionStats.SlideMax and Under seen in the window ("plants max", "under").</summary>
    public float SlideMax, UnderMax;
    /// <summary>Window sums of the LocomotionStats counters ("forcedSlides", "catchUps", "whipFixes", "scaleClamps").</summary>
    public long ForcedSlides, CatchUpSteps, WhipClearanceFixes, ScaleClamps;
}
