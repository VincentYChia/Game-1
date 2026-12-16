using System.Linq;
using Game1.Core.Looks;
using Godot;

namespace Game1.Godot;

/// <summary>
/// CR3 (plan delta section 4): the people half of the body pass that CombatWorld.Bodies.cs already runs for
/// every enemy, kept in its own file on purpose (that file is frozen to enemies, build spec 7.1/7.3's own
/// scope, and a people pass belongs beside it, not inside it). Two jobs:
///
///  1. <see cref="PeopleBodyPass"/>: give every canonical NPC a live <see cref="PersonBody"/> under its
///     existing node (BuildNpcs' capsule and nameplate are untouched as nodes — the body is an extra child,
///     exactly as CombatWorld.Bodies.cs adds a CreatureBody under an enemy's own root) and tick it every
///     physics frame from that NPC's own position, mirroring BodyInputs. The body is attached hidden
///     (AttachBody's own W2c contract) and swapped for the capsule only once it is <see cref="PersonBody.Ready"/>
///     (ActivateBody's contract: "its caller keeps the capsule it replaces" — PersonBody.cs's own doc on
///     <see cref="PersonBody.SetLook"/> — so the two are never both visible at once, S2.CR3-fix2). A
///     village-template villager (no NpcDefinition, so no NpcFacts to draw a look from) is left as its plain
///     capsule; CR3's done-when needs one live NPC archetype, not every spawner rewritten, and widening to
///     template villagers is a request, not this row. The player's own body is PlayerController's (CR3 keeps
///     that file "the one call site that constructs and owns" it); this file never touches it except to read
///     it for the self-test below.
///
///  2. <see cref="PumpPeopleSelfTest"/>: COMBAT_SELFTEST's people-body stage. RunCombatSelfTest already proves
///     the enemy path is live by exercising a real swing in the real scene; this proves the same thing for a
///     person by sampling a joint of the player's body, walking the player a few tiles with the same direct
///     repositioning BODY_DUMP's own gallery proof uses for an enemy (PoseInGallery: "pos.X += speed * dt"),
///     and sampling again — a body that was frozen (never ticked, or ticked with a frozen root) would read
///     the same joint twice; a live one, posed from a root that is actually moving, does not. It never writes
///     sim truth, same rule CombatWorld.Bodies.cs's body pass holds to: TeleportTo is the player's own public
///     method (used by the F5/F6 landscape tour), not a new write surface.
/// </summary>
public partial class CombatWorld
{
    // ---- 1. The NPC body pass ------------------------------------------------------------------------

    /// <summary>
    /// One tick for every registered NPC (step 8's company to BodyPass, 5.3): attach a canonical NPC's body
    /// the first tick it is missing, swap it in for the placeholder capsule the first tick it is Ready
    /// (<see cref="ActivateNpcBody"/>), then pose every attached body from this NPC's own node position, the
    /// way BodyInputs reads an enemy's RootWorld. A village-template villager (Def null) is skipped — see the
    /// file comment — and costs nothing here; its existing capsule is unaffected.
    /// </summary>
    private void PeopleBodyPass(double delta)
    {
        if (_npcs.Count == 0) return;
        var ctx = PeopleLibrary.Context;
        if (ctx is null) return;   // the people library failed to load; BodyLibrary.Init already warned once

        var cam = GetViewport()?.GetCamera3D();
        Vector3? camPos = cam is not null ? cam.GlobalPosition : null;
        var tick = unchecked((int)Engine.GetPhysicsFrames());
        var frame = new PersonFrame(camPos, FirstPersonCell.Show, 0f, 60);
        EmblemTable? emblems = null;

        foreach (var npc in _npcs)
        {
            if (npc.Def is not { } def) continue;   // no NpcFacts to draw from (file comment); stays a capsule
            var body = npc.Body;
            if (body is null)
            {
                emblems ??= EmblemTable.Build(System.Array.Empty<string>(), System.Array.Empty<string>(), ctx.Npc);
                var look = NpcLook.For(NpcLook.FactsOf(def), ctx, emblems, devMarkersOn: false);
                body = PersonBody.Create(look, PersonKind.Villager, StableSeed.Hash01(def.NpcId));
                // AttachBody's own W2c contract (CombatWorld.Bodies.cs): hidden until the capsule swap below,
                // never both visible at once (S2.CR3-fix2's finding).
                body.Visible = false;
                body.GroundAt = TerrainHeightField.HMesh;
                npc.Node.AddChild(body);
                npc.Body = body;
            }
            if (!npc.BodyActive && body.Ready) ActivateNpcBody(npc, body);

            var root = npc.Node.GlobalPosition;
            var input = new PoseInput
            {
                Dt = (float)delta,
                Tick = tick,
                RootWorld = root,
                GroundOffset = (float)TerrainHeightField.HMesh(root.X, root.Z) - root.Y,
                CameraDistance = camPos is { } c ? c.DistanceTo(root) : float.PositiveInfinity,
                FacingDeg = 0f,
                AttackAngleDeg = 0f,
                Ai = BodyAiState.Idle,
                Phase = BodyAttackPhase.Idle,
                StrikeU = float.NaN,
                Alive = true,
                SpeedNominal = 6f,
                HpFrac = 1f,
                StatusHue = Colors.White,
                People = new PeopleInput
                {
                    BindSplayDeg = (float)ctx.Kit.BindSplayDeg,
                    ArmSplayDeg = body.Look?.ArmSplayDeg ?? 0f,
                },
            };
            body.Tick(input, frame);
        }
    }

    /// <summary>
    /// ActivateBody's NPC mirror (CombatWorld.Bodies.cs 7.3), called the first tick a given NPC's body goes
    /// Ready: hide the placeholder <see cref="MeshInstance3D"/> capsule BuildNpcs added under this NPC's node
    /// (there is exactly one, added before the nameplate; a village-template villager never reaches here, so
    /// this never touches one that has no body to show in its place) and show the body, so the two are never
    /// drawn at once (S2.CR3-fix2's finding — PersonBody.cs's own look-swap doc: "its caller keeps the
    /// capsule it replaces"). The nameplate (Label3D) is untouched; it already reads correctly over either.
    /// </summary>
    private static void ActivateNpcBody(LiveNpc npc, PersonBody body)
    {
        foreach (var child in npc.Node.GetChildren())
        {
            if (child is MeshInstance3D capsule) { capsule.Visible = false; break; }
        }
        body.Visible = true;
        npc.BodyActive = true;
    }

    // ---- 2. COMBAT_SELFTEST's people-body stage --------------------------------------------------------

    private int _peopleSelfTestStep;
    private double _peopleSelfTestAt;
    private Vector3 _peopleSelfTestOrigin;
    private Vector3[] _peopleSelfTestPlayerBaseline = System.Array.Empty<Vector3>();
    private Vector3[]? _peopleSelfTestNpcBaseline;
    private LiveNpc? _peopleSelfTestNpc;

    /// <summary>Every joint's origin, in the rig's own frame (BodyPoseSolver.JointGlobals is NOT world space —
    /// see the Driver.World helper in BodyPoseTests, which adds RootWorld and BodyLocal on top of it — so a
    /// walk that only translates the root moves none of these by itself). What DOES move a joint's own entry
    /// is the gait and idle layers rotating it relative to its parent (BodyPose.cs's Locomote/idle sway), and
    /// the solver derives the gait itself from how the fed RootWorld moves tick to tick (BodyPose.cs's
    /// _lastRoot) — so sampling every joint, not guessing which one the walk cycle happens to touch, is the
    /// only way this proof cannot pick the one bone (often index 1, the spine root) a given rig's gait leaves
    /// alone while the legs do the walking.</summary>
    private static Vector3[] SampleRig(PersonBody b)
    {
        var s = b.Solver;
        if (s is null) return System.Array.Empty<Vector3>();
        var g = s.JointGlobals;
        var a = new Vector3[g.Length];
        for (var j = 0; j < g.Length; j++) a[j] = g[j].Origin;
        return a;
    }

    /// <summary>The largest single joint's movement between two samples of the same rig; 0 if either sample
    /// is empty (not yet Ready) or the joint counts disagree (a mid-sample re-attach, D30).</summary>
    private static float MaxJointDelta(Vector3[] a, Vector3[] b)
    {
        if (a.Length == 0 || a.Length != b.Length) return 0f;
        var max = 0f;
        for (var j = 0; j < a.Length; j++) max = Mathf.Max(max, (a[j] - b[j]).Length());
        return max;
    }

    /// <summary>
    /// COMBAT_SELFTEST's people-body stage (CR3 done-when #4): baseline the whole rig of the player's body
    /// (and an NPC's, if one is attached), walk the player a few tiles by direct repositioning — TeleportTo,
    /// the player's own public method, never a new write path — over half a second, then sample again. PASS
    /// means some joint of the player's body actually moved; the NPC's is reported but does not gate the
    /// verdict (CR3 only promises one live NPC archetype exists, step 1 above; whether one happens to be in
    /// range of THIS run's spawn is incidental, and gating on it would make the self-test flaky by map seed).
    /// </summary>
    private void PumpPeopleSelfTest()
    {
        if (_peopleSelfTestDone || !AskedCombatSelfTest || _player is null) return;
        // Give both passes a head start: the player's body and (if any canonical NPC is in window) its body
        // are built lazily on their first tick, and an unready body samples as an empty rig (D30), which
        // would misread as "no movement" for the wrong reason.
        if (_now < 3.5) return;

        switch (_peopleSelfTestStep)
        {
            case 0:
                if (_player.Body is not { Ready: true } pb) return;
                _peopleSelfTestNpc = _npcs.FirstOrDefault(n => n.Body is { Ready: true });
                _peopleSelfTestOrigin = _player.Position;
                _peopleSelfTestPlayerBaseline = SampleRig(pb);
                _peopleSelfTestNpcBaseline = _peopleSelfTestNpc?.Body is { } nb ? SampleRig(nb) : null;
                _peopleSelfTestAt = _now + 0.6;
                _peopleSelfTestStep = 1;
                return;
            case 1:
                // The same direct-repositioning proof BODY_DUMP's PoseInGallery already gives an enemy
                // ("pos.X += speed * dt"); TeleportTo never writes sim truth, only this node's own transform.
                var t = 1f - (float)System.Math.Clamp((_peopleSelfTestAt - _now) / 0.6, 0.0, 1.0);
                _player.TeleportTo(_peopleSelfTestOrigin + new Vector3(0f, 0f, -3f * t));
                if (_now < _peopleSelfTestAt) return;
                _peopleSelfTestStep = 2;
                return;
            case 2:
                var playerDelta = _player.Body is { Ready: true } pb2 ? MaxJointDelta(SampleRig(pb2), _peopleSelfTestPlayerBaseline) : -1f;
                var npcBody = _peopleSelfTestNpc?.Body;
                var npcDelta = npcBody is { Ready: true } nb2 && _peopleSelfTestNpcBaseline is { } nbase
                    ? MaxJointDelta(SampleRig(nb2), nbase) : -1f;
                var playerMoved = playerDelta > 1e-4f;
                GD.Print($"[selftest] people-body player-joint-delta={playerDelta:F4} " +
                         $"npc={(npcBody is null ? "none in window" : npcBody.Ready ? $"delta={npcDelta:F4}" : "not ready")} " +
                         $"verdict={(playerMoved ? "PASS" : "FAIL")}");
                if (!playerMoved) _peopleSelfTestHealthy = false;
                _peopleSelfTestDone = true;
                return;
        }
    }
}
