using System.Diagnostics;
using System.Globalization;
using System.Text;
using Game1.Core.Combat;
using Game1.Core.Combat.Sweep;
using Game1.Core.Vfx;
using Godot;

namespace Game1.Godot;

/// <summary>
/// The creature bodies in combat (build spec 7.1, 7.3, 8, 9.3, 9.4): the A/B arms, the per-tick BodyPass,
/// the PoseInput adapter, the socket lock and the BODY_DUMP / BODY_VERBOSE diagnostics.
///
/// THE PRIME RULE (decision E, 12.1): a body is presentation only. Everything here reads the runtime and
/// writes nodes; nothing writes a position, a health value, a timer, a hitbox or a random draw, and nothing
/// the parity trace hashes may depend on which arm is shown. This file is also the only body-side file
/// that reads the runtime at all (9.4's structural guard keeps scripts/body/ blind to it), and it only
/// reads.
/// </summary>
public partial class CombatWorld
{
    /// <summary>The A/B arm (7.3, D24). Nested so the name cannot collide with anything else in the
    /// assembly; F12 cycles Sprite, Portrait, Mesh.</summary>
    public enum BodyMode { Sprite, Portrait, Mesh }

    /// <summary>The arm an unset BODY_MODE starts in. Mesh since the owner's review (2026-10-01): spec 12.3 flips the
    /// default to Mesh when the owner's blind naming scores Mesh at least as well as Sprite, and the owner judged the mesh
    /// set "visually distinct enough and representative" and called the naming aced. Sprite stays one F12 press away, and
    /// a config that fails to load still forces the Sprite arm.</summary>
    public const BodyMode DefaultArm = BodyMode.Mesh;

    /// <summary>The arm every enemy is drawn in (7.3). Set once in Build from BODY_MODE, then by F12.</summary>
    public static BodyMode Mode = DefaultArm;

    private static readonly string BodyModeAsked =
        (global::System.Environment.GetEnvironmentVariable("BODY_MODE") ?? "").Trim().ToLowerInvariant();
    private static readonly bool AskedBodyDump =
        global::System.Environment.GetEnvironmentVariable("BODY_DUMP") == "1";
    private static readonly bool BodyVerbose =
        global::System.Environment.GetEnvironmentVariable("BODY_VERBOSE") == "1";
    private static readonly bool AskedBodyCycle =
        global::System.Environment.GetEnvironmentVariable("BODY_CYCLE") == "1";

    private sealed partial class LiveEnemy
    {
        /// <summary>Created lazily (7.3) and freed only with the enemy's root; null until an arm shows one.</summary>
        public CreatureBody? Body;

        /// <summary>
        /// Whether THIS enemy is drawn as its body. Every Sprite-arm behaviour (lunge, punch, flash, tint, the
        /// telegraph's socket source) gates on this flag and never on whether a body object exists, because
        /// bodies are never removed: one F12 cycle would otherwise strip the Sprite arm of all of them (D24).
        /// It changes only while the enemy is alive and idle, so an attack keeps the source it started with
        /// and a corpse finishes in the arm it died in.
        /// </summary>
        public bool BodyActive;

        /// <summary>The Portrait arm's figure over the body (7.3); null until that arm first needs it.</summary>
        public Sprite3D? Portrait;

        /// <summary>How the enemy arrived (4.2, 5.10): a body made lazily later still materializes, or not,
        /// the way the enemy itself arrived.</summary>
        public SpawnReason Spawn;

        /// <summary>ApplyPlayerHit already told the body this tick, so BodyPass's health watch must not
        /// replay the same drop as a second, anonymous hit (7.1).</summary>
        public bool BodyHitThisTick;

        /// <summary>Health at the last BodyPass: the health watch's baseline (5.8).</summary>
        public double BodyLastHp;

        /// <summary>The status snapshot the aura drew this tick (fact 26); null with no effects or dead.</summary>
        public StatusVisualSnapshot? StatusSnap;

        /// <summary>
        /// The species' figure art, or null. Not in 7.1's field list: 7.3's <c>ModeShowsBody</c> and the Portrait
        /// arm both need it, and SpawnEnemy already loads it, so it is kept rather than looked up twice.
        /// </summary>
        public Texture2D? Art;

        /// <summary>When this body last took over from the sprite (physics seconds). Read only by COMBAT_SHOT,
        /// which waits out the 0.4 s materialize (5.10) before it calls a frame "idle".</summary>
        public double BodyActiveSince;
    }

    // Presentation-only tallies (8, 7.1, 9.4). None of them is read by anything but a printer.
    private long _planlessStrikes;
    private long _unboundSocketCallsTotal;
    private readonly Dictionary<string, Color> _statusHueLinear = new(StringComparer.Ordinal);

    // BODY_VERBOSE (8): the 2 s window and the BodyPass cost inside it.
    private double _bodyVerboseAt = 2.0;
    private double _bodyPassMs;
    private long _bodyPasses;

    // ---- boot, spawn and the arms (7.1 Build / SpawnEnemy rows, 7.3) -------------------------------

    /// <summary>
    /// 7.1's Build row: load the body config, start the worker-pool builds, pick the starting arm.
    /// <see cref="BodyLibrary.Init"/> pushes the load warning and its notices itself (W2 decision 19), so this
    /// prints neither. A config that failed to load forces the Sprite arm (7.3), silently unless BODY_MODE asked for
    /// another arm (12.1 B: one warning): art-less enemies still get the MISS body, which is built from C# alone and
    /// needs no config (D19, D20).
    /// </summary>
    private void InitBodies(string contentRoot, EnemyDatabase enemyDb)
    {
        BodyLibrary.Init(BodyConfig.Load(contentRoot), VisualTheme.Rows);
        BodyLibrary.Prewarm(enemyDb.Enemies.Values);

        // The arm an unset or unreadable BODY_MODE starts in: the default arm, or Sprite when the body config failed
        // to load. WHY the fallback is silent here: 12.1 B allows exactly one warning when creature-bodies.json is
        // missing, and BodyLibrary.Init has already pushed it, naming the cause. While the default was Sprite nothing
        // else could print; once DefaultArm became Mesh (owner, 2026-10-01) the arm fallback below fired for an unset
        // BODY_MODE too, a second warning saying the same thing (spec AD-98, measured at the fold-in gate: 2 lines).
        // The boot line below still says "arm SPRITE (bodies unavailable)", as information. The unreadable-value
        // warning names this start arm, so it no longer promises a Mesh arm that the missing config then refuses.
        var start = BodyLibrary.Available ? DefaultArm : BodyMode.Sprite;
        var asked = ParseBodyMode(BodyModeAsked);
        if (asked is null && BodyModeAsked.Length > 0)
            GD.PushWarning($"[body] BODY_MODE='{BodyModeAsked}' is not sprite, portrait or mesh - starting in the {ModeName(start)} arm");
        Mode = asked ?? start;
        if (!BodyLibrary.Available && Mode != BodyMode.Sprite)
        {
            // Only an explicit BODY_MODE=portrait|mesh reaches this: the request itself is refused, which is worth its
            // own line (AD-59, kept by the owner in review dfy-nocfg-warning).
            GD.PushWarning($"[body] bodies unavailable, the {ModeName(Mode)} arm falls back to SPRITE: {BodyLibrary.Warning}");
            Mode = BodyMode.Sprite;
        }
        GD.Print($"[body] arm {ModeName(Mode)}" + (BodyLibrary.Available ? "" : " (bodies unavailable)"));
    }

    private static BodyMode? ParseBodyMode(string s) => s switch
    {
        "sprite" => BodyMode.Sprite,
        "portrait" => BodyMode.Portrait,
        "mesh" => BodyMode.Mesh,
        _ => null,
    };

    private static string ModeName(BodyMode m) => m switch
    {
        BodyMode.Portrait => "PORTRAIT",
        BodyMode.Mesh => "MESH",
        _ => "SPRITE",
    };

    /// <summary>7.3: the arm shows this enemy a body. An art-less species has no sprite to fall back on, so
    /// the mesh is its floor in every arm (D24).</summary>
    private static bool ModeShowsBody(LiveEnemy e) => Mode != BodyMode.Sprite || e.Art is null;

    /// <summary>
    /// 7.1's AttachBody: create the enemy's body under its root, hidden (the W2c contract: Visible stays false
    /// until ActivateBody). Its transform is the body's own to write (D15), so it is added at identity and
    /// never touched here. The per-instance phase is 4.2's, keyed on the spawn tile, never on the entity id,
    /// which a reaped roster reuses.
    /// </summary>
    private void AttachBody(LiveEnemy e)
    {
        var def = e.Runtime.Definition;
        var sp = e.Runtime.SpawnPosition;
        var phase = StableSeed.Hash01(string.Create(CultureInfo.InvariantCulture,
            $"{def.EnemyId}:{(long)Math.Floor(sp[0])}:{(long)Math.Floor(sp[1])}"));
        var body = BodyLibrary.Create(def, e.Spawn, phase);
        body.Name = "Body";
        body.Visible = false;
        // HMesh, the surface the player and the stations stand on (fact 12): feet plant on what is drawn.
        body.GroundAt = TerrainHeightField.HMesh;
        e.Node.AddChild(body);
        e.Body = body;
    }

    /// <summary>
    /// 7.3 ActivateBody, only ever called for a Ready body on a living, idle enemy. The health baseline is
    /// taken now, so damage the sprite took never replays as a hit on the body.
    /// </summary>
    private void ActivateBody(LiveEnemy e)
    {
        var body = e.Body!;
        if (e.Visual is not null) e.Visual.Visible = false;
        body.Visible = true;
        e.BodyActive = true;
        e.BodyActiveSince = _now;
        e.BodyLastHp = e.Runtime.CurrentHealth;
        e.BodyHitThisTick = false;
        e.Label.Position = new Vector3(0, body.Apex + 0.35f, 0);
        SyncPortrait(e);
    }

    /// <summary>
    /// 7.3 DeactivateBody: back to the sprite while alive and idle. The body is hidden and no longer ticked;
    /// lunge, punch, flash, tint and the telegraph root belong to the Sprite arm again from the next attack.
    /// </summary>
    private void DeactivateBody(LiveEnemy e)
    {
        e.Body!.Visible = false;
        if (e.Visual is not null) e.Visual.Visible = true;
        e.BodyActive = false;
        var size = (float)e.Runtime.Definition.VisualSize;
        e.Label.Position = new Vector3(0, 1.2f * size + 0.55f, 0);   // SpawnEnemy's own nameplate height
        SyncPortrait(e);
    }

    /// <summary>
    /// The Portrait arm (7.3): the species' figure over the body, billboarded and unshaded, shown exactly when
    /// the nameplate is. Mesh is Portrait without it. Made the first time the arm needs it and kept.
    /// </summary>
    private void SyncPortrait(LiveEnemy e)
    {
        var want = e.BodyActive && Mode == BodyMode.Portrait && e.Art is not null;
        if (want && e.Portrait is null)
        {
            // The body builds it (W6a: one construction for the game and BodyLab's ab_portrait, mipmapped and
            // shadowless); it hangs under the enemy root, never under the body, whose node carries BodyLocal.
            e.Portrait = e.Body!.MakePortrait(e.Art!);
            e.Node.AddChild(e.Portrait);
        }
        if (e.Portrait is not null) e.Portrait.Visible = want && e.Label.Visible;
    }

    /// <summary>
    /// F12 (7.3): Sprite, Portrait, Mesh, Sprite. A switch never swaps anyone on the spot: BodyPass flips each
    /// enemy when it is next alive and idle. Bodies are created here for every living enemy the new arm shows
    /// one for (about 60 us each, 8). With no config the arm is pinned to Sprite and the key says why.
    /// </summary>
    private void CycleBodyMode()
    {
        if (!BodyLibrary.Available)
        {
            _lastEvent = Ascii($"bodies unavailable: {BodyLibrary.Warning}");
            // The HUD line is gone in a second; the log keeps the reason the key did nothing.
            GD.Print($"[body] F12: {_lastEvent}");
            return;
        }
        Mode = Mode switch
        {
            BodyMode.Sprite => BodyMode.Portrait,
            BodyMode.Portrait => BodyMode.Mesh,
            _ => BodyMode.Sprite,
        };
        foreach (var e in _enemies)
            if (e.Body is null && e.Runtime.IsAlive && ModeShowsBody(e)) AttachBody(e);
        _lastEvent = $"DEBUG: body mode {ModeName(Mode)}";
    }

    /// <summary>Rendered strings are ASCII: a loader warning is shown on the HUD as it stands otherwise.</summary>
    private static string Ascii(string s)
    {
        var b = new StringBuilder(s.Length);
        foreach (var c in s) b.Append(c is >= ' ' and <= '~' ? c : '?');
        return b.ToString();
    }

    // ---- the per-tick pass (5.3 step 8, 7.1) --------------------------------------------------------

    /// <summary>
    /// 5.3 step 8: after the kernel, the static hitboxes, the enemy loop and the trace, and before DrawPass,
    /// so a renderer that reads a socket reads this tick's pose (D7, 6.7). Every Ready, active body is ticked
    /// every physics tick; the solver decides which ticks it poses (8).
    /// </summary>
    private void BodyPass(double delta)
    {
        var t0 = BodyVerbose ? Stopwatch.GetTimestamp() : 0L;
        // Once per frame (7.1): the camera the LOD ladder measures from.
        var cam = GetViewport()?.GetCamera3D();
        Vector3? camPos = cam is not null ? cam.GlobalPosition : null;
        var tick = unchecked((int)Engine.GetPhysicsFrames());

        foreach (var e in _enemies)
        {
            var rt = e.Runtime;
            var alive = rt.IsAlive;
            // A corpse's phase is stale (fact 8): it never reads idle.
            var idle = alive && rt.AttackPhase == "idle";

            // 7.1 BodyInputs: "it clears StrikeInst and StrikeVis when the phase is idle". Done for every
            // enemy, here, rather than only for the bodies that reach BodyInputs: a Sprite-arm enemy would
            // otherwise keep its last strike's renderer referenced long after that node freed itself.
            if (idle)
            {
                e.StrikeInst = null;
                e.StrikeVis = null;
            }

            if (e.Body is not { } body) continue;
            if (!body.Ready)
            {
                // D43: the sprite or cube is still drawn; the body takes over on a later idle tick.
                body.TryFinishAttach();
                continue;
            }
            if (!e.BodyActive)
            {
                if (idle && ModeShowsBody(e)) ActivateBody(e);
                else continue;
            }
            else if (idle && !ModeShowsBody(e))
            {
                DeactivateBody(e);
                continue;
            }
            SyncPortrait(e);

            try
            {
                // 5.8's health watch: a drop nobody reported. A drop inside UpdateAi was a status tick; one
                // outside it was a blow that bypassed ApplyPlayerHit (a skill), pushed from the player out.
                if (alive && rt.CurrentHealth < e.BodyLastHp - 1e-6 && !e.BodyHitThisTick)
                {
                    var inside = e.HpBeforeAi - rt.CurrentHealth > 1e-6;
                    if (inside)
                        body.DotTick(StrongestStatus(e.StatusSnap) is { } st ? st.Hue : Colors.White);
                    else
                    {
                        var frac = rt.MaxHealth > 0 ? (float)((e.BodyLastHp - rt.CurrentHealth) / rt.MaxHealth) : 0f;
                        body.Hit(AwayFromPlayer(e), frac, false, Colors.White);
                    }
                }

                var input = BodyInputs(e, delta, camPos, tick);
                // 12.1 requires 0: an active body striking on the swept path with no rig plan is a broken hand-off.
                if (alive && input.Phase != BodyAttackPhase.Idle && SweptAttacksEnabled && input.Plan is null)
                    _planlessStrikes++;
                body.Tick(input);
            }
            catch (Exception ex)
            {
                BodyFault(e, "pose", ex);
            }
            e.BodyLastHp = rt.CurrentHealth;
            e.BodyHitThisTick = false;
        }

        if (VisibilityCheckOn) CheckBodyVisibility();
        if (!BodyVerbose) return;
        _bodyPassMs += (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
        _bodyPasses++;
        if (_now >= _bodyVerboseAt)
        {
            _bodyVerboseAt = _now + 2.0;
            PrintBodyVerbose();
        }
    }

    /// <summary>
    /// 7.1's PoseInput adapter, the one place a body reads the runtime (9.4 structural guard). It only reads.
    /// A dead enemy's phase, statuses, knockback and strike fields are masked, because they freeze at their
    /// last live values (5.2, fact 8).
    /// </summary>
    private PoseInput BodyInputs(LiveEnemy e, double delta, Vector3? camPos, int tick)
    {
        var rt = e.Runtime;
        var alive = rt.IsAlive;
        var phase = alive ? PhaseOf(rt.AttackPhase) : BodyAttackPhase.Idle;

        RigPlan? plan = null;
        SweepSpec? spec = null;
        ForceProfile? force = null;
        if (phase == BodyAttackPhase.Windup)
        {
            plan = e.Telegraph?.Plan;
            force = e.Telegraph?.Force;
            spec = e.PendingSweep;
        }
        else if (phase is BodyAttackPhase.Active or BodyAttackPhase.Recovery)
        {
            plan = e.StrikeVis?.Plan;
            force = e.StrikeVis?.Force;
            spec = e.StrikeInst?.Spec;
        }

        var status = alive ? StrongestStatus(e.StatusSnap) : null;
        return new PoseInput
        {
            Dt = (float)delta,
            Tick = tick,
            RootWorld = e.RootWorld,
            GroundOffset = e.Body!.GroundOffsetAt(e.RootWorld),
            CameraDistance = camPos is { } c ? c.DistanceTo(e.RootWorld) : float.PositiveInfinity,
            FacingDeg = (float)rt.FacingAngle,
            AttackAngleDeg = (float)rt.AttackAnimAngle,
            Ai = AiOf(rt.State),
            Phase = phase,
            Windup01 = alive ? (float)(e.TelegraphW >= 0 ? e.TelegraphW : rt.WindupProgress) : 0f,
            PhaseTimerMs = (float)rt.AttackPhaseTimer,
            WindupMs = (float)rt.AttackWindupMs,
            ActiveMs = (float)rt.AttackActiveMs,
            RecoveryMs = (float)rt.AttackRecoveryMs,
            StrikeU = alive && e.StrikeInst is { } si ? (float)si.UNow : float.NaN,
            Plan = plan,
            Spec = spec,
            Force = force,
            // UpdateKnockback zeroes the timer on the tick it applies the last push; the sample taken before
            // UpdateAi keeps that tick a skid.
            Knockback = alive && (e.KnockbackBeforeAi || rt.KnockbackDurationRemaining > 0),
            Alive = alive,
            Frozen = alive && rt.IsFrozen,
            Stunned = alive && rt.IsStunned,
            Immobilized = alive && rt.IsImmobilized(),
            Invisible = alive && rt.IsInvisible,
            Phased = alive && rt.IsPhased,
            TimeSinceDeath = (float)rt.TimeSinceDeath,
            // 7.1: "Both are 0 when StatusSnap is null" - a zero hue, not white, so the rim uniform
            // (StatusHue, 0.5 * StatusStrength) rests at exactly zero instead of a white film at strength 0.
            StatusHue = status?.Hue ?? new Color(0f, 0f, 0f, 0f),
            StatusStrength = status?.Strength ?? 0f,
            SpeedNominal = (float)(rt.Definition.Speed * 2.0),
            HpFrac = rt.MaxHealth > 0 ? (float)Math.Clamp(rt.CurrentHealth / rt.MaxHealth, 0.0, 1.0) : 0f,
        };
    }

    /// <summary>AiState to the body's vocabulary, by name; the tenth sim state, Corpse, is Dead (fact 8).</summary>
    private static BodyAiState AiOf(AiState s) => s switch
    {
        AiState.Idle => BodyAiState.Idle,
        AiState.Wander => BodyAiState.Wander,
        AiState.Patrol => BodyAiState.Patrol,
        AiState.Guard => BodyAiState.Guard,
        AiState.Chase => BodyAiState.Chase,
        AiState.Attack => BodyAiState.Attack,
        AiState.Flee => BodyAiState.Flee,
        AiState.Dead or AiState.Corpse => BodyAiState.Dead,
        _ => BodyAiState.Idle,
    };

    /// <summary>The runtime's four phase words (EnemyRuntime.UpdateAttackPhase).</summary>
    private static BodyAttackPhase PhaseOf(string phase) => phase switch
    {
        "windup" => BodyAttackPhase.Windup,
        "active" => BodyAttackPhase.Active,
        "recovery" => BodyAttackPhase.Recovery,
        _ => BodyAttackPhase.Idle,
    };

    /// <summary>
    /// 7.1: the status with the highest Remaining01, its row hue converted to linear once (D17), and that
    /// Remaining01. A tie goes to the ordinally first tag, so the lean never flickers between two statuses
    /// applied on the same tick.
    /// </summary>
    private (Color Hue, float Strength)? StrongestStatus(StatusVisualSnapshot? snap)
    {
        if (snap is null || snap.Count == 0) return null;
        string? best = null;
        var bestR = double.NegativeInfinity;
        foreach (var (tag, state) in snap.ByTag)
            if (state.Remaining01 > bestR || (state.Remaining01 == bestR && string.CompareOrdinal(tag, best) < 0))
            {
                best = tag;
                bestR = state.Remaining01;
            }
        if (best is null) return null;
        if (!_statusHueLinear.TryGetValue(best, out var hue))
            _statusHueLinear[best] = hue = VisualTheme.ColorFor(best).SrgbToLinear();
        return (hue, (float)bestR);
    }

    /// <summary>enemy - player (5.8): the direction a blow pushes a body when no contact normal says.</summary>
    private Vector3 AwayFromPlayer(LiveEnemy e)
        => _player is null ? Vector3.Zero : e.Node.Position - _player.Position;

    /// <summary>
    /// The body half of 7.1's PunchScale row: <c>Hit(dir, dmgFrac, crit, hue)</c> and the flag that keeps the
    /// health watch from replaying the same drop. dir is the contact normal when the carrier supplied one,
    /// else enemy - player; dmgFrac is this blow's health delta over max health. The hue is the damage number's
    /// sRGB colour converted to linear, the space the flash uniform is in (5.12, D17).
    /// </summary>
    private void BodyHitFromPlayer(LiveEnemy e, double hpBefore, Vector3? outward, bool crit, Color hue)
    {
        var rt = e.Runtime;
        var dir = outward is { } o && o.LengthSquared() > 1e-12f ? o : AwayFromPlayer(e);
        var frac = rt.MaxHealth > 0 ? (float)(Math.Max(0.0, hpBefore - Math.Max(0.0, rt.CurrentHealth)) / rt.MaxHealth) : 0f;
        e.BodyHitThisTick = true;
        try { e.Body!.Hit(dir, frac, crit, hue.SrgbToLinear()); }
        catch (Exception ex) { BodyFault(e, "hit", ex); }
    }

    /// <summary>7.1's death row for an active body: it falls away from the killer (5.10). Called from inside the
    /// enemy loop, so it is guarded like every body call made from a sim loop.</summary>
    private void BodyBeginDeath(LiveEnemy e)
    {
        try { e.Body!.BeginDeath(_player!.Position - e.Node.Position); }
        catch (Exception ex) { BodyFault(e, "death", ex); }
    }

    // ---- the presentation-only guarantee under failure ---------------------------------------------

    private long _bodyFaults;
    private readonly HashSet<string> _bodyFaultsReported = new(StringComparer.Ordinal);

    /// <summary>
    /// A body call threw. Hit and BeginDeath are made from inside the kernel's contact loop and the enemy loop,
    /// and BodyPass runs before the tick's resource respawns: an exception let through would skip the rest of
    /// that sim work in the body arms only, which is exactly the parity break decision E forbids. So the body
    /// eats it, loudly (once per species and call), and the sim finishes its tick. A self-test that saw one
    /// fails.
    /// </summary>
    private void BodyFault(LiveEnemy e, string call, Exception ex)
    {
        _bodyFaults++;
        if (AskedCombatSelfTest) _selfTestHealthy = false;
        if (_bodyFaultsReported.Add($"{e.Runtime.Definition.EnemyId}:{call}"))
            GD.PushError($"[body] {call} threw for {e.EntityId}: {ex.GetType().Name}: {ex.Message} " +
                         "- the sim finished its tick; this body's pose may be stale");
    }

    /// <summary>
    /// 7.1's contact-impact row: an impact on an active body lands at half its drawn height, clamped to the
    /// range a sprite's 0.9 sits inside; anything else keeps the old H + 0.9 exactly. Only the impact burst
    /// reads it.
    /// </summary>
    private float ImpactHeight(string? targetId, double x, double y)
    {
        if (targetId is not null && _byId.TryGetValue(targetId, out var e) && e.BodyActive)
            return e.Node.Position.Y + Math.Clamp(0.5f * e.Body!.Apex, 0.3f, 1.8f);
        return TerrainHeightField.H(x, y) + 0.9f;
    }

    /// <summary>
    /// 6.4's root class of a rig row, from its primary stroke at u = 0: what a socket can move. FIELD is
    /// decided by the mount first, because PrimaryRoot answers NaN for a rim precisely so a rim's negative x
    /// is never mistaken for a root. MISS and NONE are not classes, and are printed as what they are.
    /// ProvingGround's anchor lock asks this same classifier which rows are ROOTED.
    /// </summary>
    internal static string RootClass(RigPlan plan)
    {
        if (plan.IsMiss) return "MISS";
        if (plan.IsNone || plan.Strokes.Length == 0) return "NONE";
        var primary = plan.Strokes[0];
        foreach (var s in plan.Strokes)
            if (s.Primary) { primary = s; break; }
        if (primary.Mount == RigMount.Field) return "FIELD";
        var (xMin, zero) = plan.PrimaryRoot();
        if (float.IsNaN(xMin)) return "NONE";
        if (xMin <= 0.02f && zero) return "ROOTED";
        return xMin <= 0.4f ? "NEAR" : "FRONT";
    }

    // ---- BODY_VERBOSE (8) ---------------------------------------------------------------------------

    /// <summary>
    /// Spec 8's line, every 2 s of physics time. The population counts are this instant's; boneWrites,
    /// uniformWrites, the plant block and the step counters are the 2 s window's (CreatureBody.TakeCounters);
    /// pose is BodyPass's mean cost per tick over the window. The three counters 12.1 requires to stay 0
    /// (unboundSocketCalls, unpublishedPrefs, planlessStrikes) are session totals, so one bad tick cannot
    /// scroll out of view.
    /// </summary>
    private void PrintBodyVerbose()
    {
        int live = 0, a0 = 0, a1 = 0, a2 = 0, hidden = 0, notReady = 0, miss = 0, derived = 0;
        foreach (var e in _enemies)
        {
            if (e.Body is not { } b) continue;
            if (!b.Ready) { notReady++; continue; }
            if (!e.BodyActive) continue;
            live++;
            if (b.Hidden) hidden++;
            else if (b.Lod == BodyLod.A0) a0++;
            else if (b.Lod == BodyLod.A1) a1++;
            else a2++;
            if (b.Recipe.IsMiss) miss++;
            else if (b.Recipe.Route != "species") derived++;
        }
        var c = CreatureBody.TakeCounters();
        _unboundSocketCallsTotal += c.UnboundSocketCalls;
        var pose = _bodyPasses > 0 ? _bodyPassMs / _bodyPasses : 0.0;
        _bodyPassMs = 0;
        _bodyPasses = 0;
        var mean = c.SlideSamples > 0 ? c.SlideSum / c.SlideSamples : 0.0;
        GD.Print(string.Create(CultureInfo.InvariantCulture,
            $"[body] live={live} A0={a0} A1={a1} A2={a2} hidden={hidden} notReady={notReady} pose={pose:0.00}ms " +
            $"boneWrites={c.BoneWrites} uniformWrites={c.UniformWrites} miss={miss} derived={derived} " +
            $"unboundSocketCalls={_unboundSocketCallsTotal} unpublishedPrefs={SweptAttack.Stats.UnpublishedPrefs} " +
            $"planlessStrikes={_planlessStrikes} plants mean={mean:0.000} max={c.SlideMax:0.000} under={c.UnderMax:0.000} " +
            $"forcedSlides={c.ForcedSlides} catchUps={c.CatchUpSteps} whipFixes={c.WhipClearanceFixes} " +
            $"scaleClamps={c.ScaleClamps}"));
    }

    // ---- the CombatWorld tick lock (9.4, D41) -------------------------------------------------------

    // The renderers DrawPass is about to draw on this tick with a body as their socket source. Noted BEFORE
    // DrawPass, because a strike whose carrier finishes this tick draws its terminal pose and leaves
    // _sweptVisuals in the same pass: afterwards there would be no telling it drew.
    private readonly List<(LiveEnemy E, SweptAttack Vis)> _lockDraws = new();
    private long _socketLockChecked, _socketLockTraced, _socketLockFailures;

    /// <summary>The lock runs under COMBAT_SELFTEST and COMBAT_TRACE (9.4), and under COMBAT_SHOT, whose
    /// windowed frames are only worth looking at if the limbs in them were drawn on this tick's pose. It
    /// checks only what drew with a socket, and nothing does in an arm that shows no body, so running it in
    /// every arm costs nothing and can only catch more.</summary>
    private static bool SocketLockOn => AskedCombatSelfTest || TraceRequested || CombatShotDir is not null;

    private void CollectSocketLockDraws()
    {
        _lockDraws.Clear();
        if (!SocketLockOn) return;
        foreach (var e in _enemies)
        {
            // A socket source is handed over only while BodyActive, and BodyActive changes only at idle,
            // when this enemy holds no tell and no live strike: so these are exactly the socketed draws.
            if (!e.BodyActive || e.Body is not { Ready: true }) continue;
            if (e.Telegraph is { } tell && e.TelegraphW >= 0) _lockDraws.Add((e, tell));
            if (e.StrikeVis is { } strike && e.StrikeInst is { } inst && IsDrawnThisTick(inst))
                _lockDraws.Add((e, strike));
        }
    }

    private bool IsDrawnThisTick(SweepInstance inst)
    {
        foreach (var (i, _) in _sweptVisuals)
            if (ReferenceEquals(i, inst)) return true;
        return false;
    }

    /// <summary>
    /// 9.4: for every renderer that drew this tick with a socket choice, the socket it drew with was read on
    /// THIS physics frame and equals the body's own answer now, at the end of the tick, within 1e-6 tiles.
    /// A draw that ran before the body was posed reads last tick's pose and misses by up to a tick of
    /// movement. The choice itself is asked of the one picker both sides use (D9), and it must match the one
    /// the renderer recorded, so a renderer rooted on the wrong socket fails too.
    /// </summary>
    private void CheckSocketLocks()
    {
        if (_lockDraws.Count == 0) return;
        var frame = Engine.GetPhysicsFrames();
        var failedNow = 0;
        foreach (var (e, vis) in _lockDraws)
        {
            var body = e.Body!;
            var plan = vis.Plan;
            if (plan.IsNone || plan.IsMiss || plan.SocketPrefs.Length == 0) continue;
            // No published preference means no choice was made: that is SweptAttack.Stats.UnpublishedPrefs's
            // to count, not a lock case.
            if (BodySockets.Pick(plan.SocketPrefs, body.Publishes) is not { } socket) continue;

            _socketLockChecked++;
            if (TraceRequested && _traceTick >= 0) _socketLockTraced++;
            var answer = body.SocketWorld(socket);
            string? error = null;
            if (vis.LastSocketTick != frame) error = $"read on frame {vis.LastSocketTick}, not {frame}";
            else if (vis.LastSocketChoice != socket) error = $"drew on {(vis.LastSocketChoice is { } d ? BodySockets.Name(d) : "none")}";
            else if (vis.LastSocket is not { } drawn || answer is not { } now) error = "no socket point";
            else
            {
                var err = (drawn - now).Length();
                if (!(err <= 1e-6f)) error = err.ToString("0.000000", CultureInfo.InvariantCulture);
            }
            if (error is null) continue;
            _socketLockFailures++;
            failedNow++;
            GD.PrintErr($"[selftest] socket-lock FAIL {e.EntityId} {BodySockets.Name(socket)} {error}");
            if (AskedCombatSelfTest) _selfTestHealthy = false;
        }
        _lockDraws.Clear();

        // 9.4: a failure "fails the run" on every tick. The trace's verdict is taken inside TraceTick, which
        // 5.3 places BEFORE this tick's BodyPass and DrawPass, so the FINAL tick's own draws are checked only
        // here, after the verdict and after TraceTick has already asked to quit with 0. SceneTree.Quit takes
        // effect at the end of the iteration with the last exit code asked for, so a quit with 1 here still
        // wins; without it a lock broken on exactly the last tick would pass the trace.
        if (failedNow > 0 && TraceRequested && _traceDone && _traceTick >= 0 && !_traceLockLateFailed)
        {
            _traceLockLateFailed = true;
            GD.PrintErr($"[trace] FAIL socket-lock failed {failedNow} checks after the FINAL verdict");
            if (TraceQuits) GetTree().Quit(1);
        }
    }

    private bool _traceLockLateFailed;

    private bool _selfTestLockPrinted;

    /// <summary>The run's tally, once: the settle check can run again on a later physics step of the frame
    /// in which it asked to quit, and a second copy of the line would read as a second run.</summary>
    private void PrintSelfTestSocketLock()
    {
        if (_selfTestLockPrinted) return;
        _selfTestLockPrinted = true;
        GD.Print($"[selftest] socket-lock checked={_socketLockChecked} failed={_socketLockFailures} (arm {ModeName(Mode)})");
        GD.Print($"[selftest] visibility checked={_visibilityChecks} failed={_visibilityFailures} " +
                 $"(living enemies drawn exactly once, D43; arm {ModeName(Mode)}) bodyFaults={_bodyFaults}");
    }

    // ---- D43: every living enemy is drawn exactly once ----------------------------------------------

    private long _visibilityChecks, _visibilityFailures;
    private readonly HashSet<string> _visibilityReported = new(StringComparer.Ordinal);

    private static bool VisibilityCheckOn => AskedCombatSelfTest || CombatShotDir is not null;

    /// <summary>
    /// D43 and D24 as an invariant, checked after BodyPass has made this tick's arm switches: a living enemy
    /// shows its sprite (or category cube) or its body, never both and never neither. Both would draw the
    /// creature twice; neither is the invisible enemy that still attacks, the failure D27 and D43 exist to
    /// prevent. It reads node visibility only. A body the LOD ladder hides past a2Tiles is still shown by
    /// its caller (VisibilityRangeEnd, 8) and passes, as does a materializing spawn (5.10), whose dither
    /// is the arrival itself.
    /// </summary>
    private void CheckBodyVisibility()
    {
        foreach (var e in _enemies)
        {
            if (!e.Runtime.IsAlive) continue;
            var sprite = e.Visual is { Visible: true };
            var body = e.BodyActive && e.Body is { Ready: true, Visible: true };
            _visibilityChecks++;
            if (sprite != body) continue;
            _visibilityFailures++;
            if (AskedCombatSelfTest) _selfTestHealthy = false;
            // One line per entity: a broken arm switch would otherwise print on every tick it lasts.
            if (_visibilityReported.Add(e.EntityId))
                GD.PrintErr($"[selftest] visibility FAIL {e.EntityId} " +
                            (sprite ? "sprite AND body drawn" : "neither sprite nor body drawn") +
                            $" (arm {ModeName(Mode)}, body {(e.Body is null ? "none" : e.Body.Ready ? "ready" : "not ready")})");
        }
    }

    /// <summary>
    /// The trace's socket-lock line (9.4), called once at FINAL: a trace that ran in the Mesh arm, or asked for it,
    /// prints <c>[trace] socket-lock checked=&lt;n&gt;</c> over the hashed window and fails when n = 0, so the lock
    /// cannot pass by checking nothing. Any failure fails the trace in every arm. Returns the failure, or
    /// null. The FINAL tick's own draws are checked after this call, and CheckSocketLocks fails the run for
    /// them itself.
    /// </summary>
    private string? TraceSocketLockVerdict()
    {
        // WHY the arm that ran, not only the request: this keyed on BODY_MODE as asked, which named the same arm while
        // the default was Sprite. With DefaultArm = Mesh an unset BODY_MODE runs the whole trace in Mesh, and the
        // guard skipped it: no line, and a lock that checked nothing passed (measured at the fold-in gate: the
        // default-arm trace printed no socket-lock line; with the traced count forced to 0 it still exited 0).
        // The arm that ran is Mode at FINAL: a headless trace takes no input, and BODY_CYCLE's three F12 presses end
        // in the arm they started from.
        // WHY the request still counts: BODY_MODE=mesh with no body config runs in the Sprite arm (7.3), where nothing
        // can be checked. A gate that asked for the mesh trace must not read that run as a mesh pass, so it fails as
        // it always did, and the message now names the arm that ran.
        var ranMesh = Mode == BodyMode.Mesh;
        var askedMesh = ParseBodyMode(BodyModeAsked) == BodyMode.Mesh;
        if (ranMesh || askedMesh || _socketLockFailures > 0)
            GD.Print($"[trace] socket-lock checked={_socketLockTraced}");
        if (_socketLockFailures > 0) return $"socket-lock failed {_socketLockFailures} of {_socketLockChecked} checks";
        if (askedMesh && !ranMesh)
            return $"BODY_MODE=mesh was asked but the trace ran in the {ModeName(Mode)} arm, so socket-lock checked nothing";
        if (ranMesh && _socketLockTraced == 0) return "socket-lock checked nothing in the mesh-mode trace";
        return null;
    }

    // ---- BODY_CYCLE=1: a scripted F12 cycle ---------------------------------------------------------

    private int _bodyCycleStep;
    private double _bodyCyclePressedAt;

    /// <summary>True once the scripted cycle (if asked) has pressed F12 three times.</summary>
    private bool BodyCycleSettled => !AskedBodyCycle || _bodyCycleStep >= 3;

    /// <summary>
    /// Three F12 presses, the first at 1 s. Each later press waits until the arm it left has actually been
    /// shown (every living enemy drawn the way the arm says), with a 0.5 s floor and a 4 s ceiling: bodies build
    /// on the worker pool, and a press before any body is Ready would exercise nothing.
    /// </summary>
    private void PumpBodyCycle()
    {
        if (BodyCycleSettled || _now < 1.0) return;
        if (_bodyCycleStep > 0)
        {
            var dwell = _now - _bodyCyclePressedAt;
            if (dwell < 0.5 || (dwell < 4.0 && !ArmShown())) return;
        }
        // What the arm being left actually showed, so the log proves the cycle exercised bodies rather
        // than pressing F12 over an empty roster: a press with 0 living enemies proves nothing.
        var (living, asArm, bodies) = ArmTally();
        var left = ModeName(Mode);
        CycleBodyMode();
        _bodyCycleStep++;
        _bodyCyclePressedAt = _now;
        GD.Print($"[body] BODY_CYCLE press {_bodyCycleStep}/3 -> {ModeName(Mode)} (left {left}: {asArm}/{living} " +
                 $"living enemies drawn as that arm says, {bodies} drawn as bodies)");
    }

    private bool ArmShown()
    {
        foreach (var e in _enemies)
            if (e.Runtime.IsAlive && ModeShowsBody(e) != e.BodyActive) return false;
        return true;
    }

    private (int Living, int AsArm, int Bodies) ArmTally()
    {
        int living = 0, asArm = 0, bodies = 0;
        foreach (var e in _enemies)
        {
            if (!e.Runtime.IsAlive) continue;
            living++;
            if (ModeShowsBody(e) == e.BodyActive) asArm++;
            if (e.BodyActive) bodies++;
        }
        return (living, asArm, bodies);
    }

    // ---- BODY_DUMP=1 (9.3) --------------------------------------------------------------------------

    private const float GalleryY = -500f;
    private bool _bodyDumpDone;
    private List<(EnemyDefinition Def, bool Fixture)>? _bodyDumpQueue;
    private int _bodyDumpIndex;
    private Node3D? _bodyDumpGallery;
    private BodyDumpTally? _bodyDumpTally;

    /// <summary>What the dump's closing lines are computed from.</summary>
    private sealed class BodyDumpTally
    {
        public readonly Dictionary<string, SortedSet<ulong>> Hashes = new(StringComparer.Ordinal);
        public readonly SortedDictionary<string, string> ShippedKeys = new(StringComparer.Ordinal);
        public readonly List<(string Id, string Key)> FixtureKeys = new();
        public readonly SortedDictionary<string, int> Unmapped = new(StringComparer.Ordinal);
        public int Definitions, Fixtures, PoseFailures;
    }

    /// <summary>
    /// 9.3, one definition per physics tick so the building (synchronous on this thread when the pool has not
    /// reached a species yet) never stalls one frame for the whole catalogue. Touches no sim: no enemy is
    /// spawned, and the bodies it poses live under a hidden gallery far below the world.
    /// </summary>
    private void PumpBodyDump()
    {
        if (_bodyDumpDone) return;
        if (_bodyDumpQueue is null)
        {
            StartBodyDump();
            return;
        }
        if (_bodyDumpIndex < _bodyDumpQueue.Count)
        {
            var (def, fixture) = _bodyDumpQueue[_bodyDumpIndex++];
            try { DumpOneBody(def, fixture); }
            catch (Exception ex)
            {
                _bodyDumpTally!.PoseFailures++;
                GD.PrintErr($"[bodyfx] {def.EnemyId} DUMP FAILED: {ex.GetType().Name}: {ex.Message}");
            }
            return;
        }
        FinishBodyDump();
    }

    private void StartBodyDump()
    {
        // Every definition object, not every id: the three enemies loaded twice (fact 3) must both be
        // resolved to show they agree (MULTI-RECIPE). Enemies holds the survivor of each id; EnemiesByTier
        // holds both copies but drops tiers outside 1..4, which are exactly the ones the gate MISSes.
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var defs = new List<EnemyDefinition>();
        if (_enemyDb is not null)
        {
            foreach (var d in _enemyDb.Enemies.Values)
                if (seen.Add(d)) defs.Add(d);
            foreach (var list in _enemyDb.EnemiesByTier.Values)
                foreach (var d in list)
                    if (seen.Add(d)) defs.Add(d);
        }
        // A STABLE order: the doubly loaded three share both their id and their file name (one copy from
        // Definitions.JSON, one from Update-1), and List.Sort is unstable, so it could print the pair in either
        // order from run to run. OrderBy keeps ties in the collection order above.
        defs = defs.OrderBy(d => d.EnemyId, StringComparer.Ordinal)
                   .ThenBy(d => d.SourceFile, StringComparer.Ordinal).ToList();
        _bodyDumpQueue = defs.Select(d => (d, false)).Concat(BodyFixtures.Fixtures.Select(d => (d, true))).ToList();
        _bodyDumpTally = new BodyDumpTally();
        GD.Print($"[bodyfx] BODY_DUMP: {defs.Count} definitions + {BodyFixtures.Fixtures.Count} fixtures; config " +
                 (BodyLibrary.Available ? "loaded" : "UNAVAILABLE: " + BodyLibrary.Warning));
        // 9.1's thresholds, stated before a single row prints, so none can be chosen after the numbers.
        GD.Print("[bodyfx] THRESHOLDS, stated up front: 16 of 16 shipped species structurally distinct; the void " +
                 "trio (void_wraith, void_archon, entity_primordial) pairwise distinct; >= 12 of the 14 non-MISS " +
                 "fixtures distinct from each other; UNAUTHORED = 0; MULTI-RECIPE = 0");
    }

    private void DumpOneBody(EnemyDefinition def, bool fixture)
    {
        var t = _bodyDumpTally!;
        var id = def.EnemyId;
        // Resolved directly, per object: the library caches by id, and a cache would hide an id whose two
        // objects resolve to different recipes.
        BodyRecipe r;
        try { r = BodyResolver.Resolve(def, BodyLibrary.Config, VisualTheme.Rows); }
        catch (Exception ex) { r = BodyResolver.Miss($"resolver: {ex.GetType().Name}: {ex.Message}", def); }

        if (fixture)
        {
            t.Fixtures++;
            if (!r.IsMiss) t.FixtureKeys.Add((id, r.StructureKey));
        }
        else
        {
            t.Definitions++;
            if (!t.Hashes.TryGetValue(id, out var hashes)) t.Hashes[id] = hashes = new SortedSet<ulong>();
            hashes.Add(r.Hash);
            // The same test, case and all, ProvingGround and BodyLab use to set generated rows apart.
            if (!def.SourceFile.StartsWith("hostiles-generated", StringComparison.OrdinalIgnoreCase))
                t.ShippedKeys.TryAdd(id, r.StructureKey);
        }
        const string unmapped = "[body] unmapped ability '";
        foreach (var n in r.Notices)
            if (n.StartsWith(unmapped, StringComparison.Ordinal) && n.EndsWith('\''))
            {
                var ability = n[unmapped.Length..^1];
                t.Unmapped[ability] = t.Unmapped.GetValueOrDefault(ability) + 1;
            }

        var asset = BodyLibrary.GetOrBuild(def);
        var attacks = AttackProfileGenerator.Generate(def);
        var roots = attacks.Count == 0 ? "none"
            : string.Join(", ", attacks.Select(a => $"{a.AttackId}={RootClass(ProbeAttack(def, a, 0, 0, 0).Plan)}"));
        var (subs, ignored, poseError) = PoseInGallery(def, attacks);
        if (poseError is not null) t.PoseFailures++;

        var s0 = asset.Stats[0];
        var rig = asset.Rig;
        var crouch = rig.LegLength > 0f ? rig.Crouch / rig.LegLength : 0f;
        var buildMs = asset.Stats.Sum(s => s.BuildMs);
        var flame = s0.FlameParts > 0 ? $"/flame{s0.FlameParts}" : "";
        var clamps = s0.Clamps.Count == 0 ? "none" : string.Join("; ", s0.Clamps);
        var notices = r.Notices.Concat(asset.Stats.SelectMany(s => s.Notices)).Concat(rig.Notices)
                               .Distinct(StringComparer.Ordinal).ToList();
        // Joint counts come from the built rig, never from a hand-stated table (9.3).
        GD.Print(string.Create(CultureInfo.InvariantCulture,
            $"[bodyfx] {id} {r.Route} {r.Sentence.Replace('\n', ' ')} | parts mass{s0.MassParts}/detail{s0.DetailParts}{flame} " +
            $"| joints {rig.JointCount} | crouch {crouch:0.000}{(rig.CrouchFound ? "" : " NOSLACK")} " +
            $"| verts {asset.Stats[0].Verts}/{asset.Stats[1].Verts}/{asset.Stats[2].Verts} | build {buildMs:0.0}ms " +
            $"| apex {s0.ApexVS:0.00}VS reach {s0.ReachHb:0.00}hb | clamps {clamps} | notices {notices.Count} " +
            $"| subs {(subs.Count == 0 ? "none" : string.Join(", ", subs))} " +
            $"| ignoredVerbKeys {(ignored.Count == 0 ? "none" : string.Join(", ", ignored))} | attacks {roots}"));
        foreach (var n in notices) GD.Print($"[bodyfx]   notice {n}");
        if (poseError is not null) GD.PrintErr($"[bodyfx] {id} POSE FAILED: {poseError}");
    }

    /// <summary>
    /// A shipped attack compiled the way BeginEnemySweep compiles it, at the table's own numbers, with the
    /// plan and force the renderer would derive (the same derivation as ATTACKFX_DUMP's ProbeRig).
    /// </summary>
    private static (SweepSpec Spec, RigPlan Plan, ForceProfile Force) ProbeAttack(
        EnemyDefinition def, EnemyAttackDef atk, double x, double y, double z)
    {
        var reach = atk.Range + 0.6;
        var arc = atk.Shape == "arc" ? atk.Arc : 360.0;
        var spec = SweepCompiler.FromFootprint(atk.Shape, reach, arc, 1.0, 0.5, reach, 0.0, 0.0, atk.Active,
                                               "bodyfx_probe", x, y, z, 0.0);
        var id = new StrikeIdentity(
            Key: atk.AttackId, Family: def.Category, IdentitySalt: def.EnemyId,
            BodyRadius: def.HurtboxRadius, VisualSize: def.VisualSize, Tier: def.Tier,
            Weight: atk.Weight, DamageMult: atk.DamageMultiplier,
            ShippedWindupMs: atk.Windup, ActiveMs: atk.Active, RecoveryMs: atk.Recovery, Claimed: true);
        spec.Strike = id;
        var row = VisualTheme.RowFor(atk.Tags);
        var shape = VisualTheme.Rows.ShapeFor(row.Shape);
        var force = ForceProfile.From(id, spec, AttackRig.Tuning);
        return (spec, AttackRig.For(id, spec, force, row, shape), force);
    }

    /// <summary>
    /// 9.3's 60 synthetic ticks under the hidden gallery: 10 idle, 15 walking, 20 of the first attack
    /// (8 windup, 6 active, 6 recovery), 15 dead. It exercises the geometry, skin, rig and material of every
    /// body without a single sim call, then frees the body. Returns the solver's substitutions and ignored
    /// verb keys, or why posing failed.
    /// </summary>
    private (IReadOnlyList<string> Subs, IReadOnlyList<string> Ignored, string? Error) PoseInGallery(
        EnemyDefinition def, IReadOnlyList<EnemyAttackDef> attacks)
    {
        if (_bodyDumpGallery is null)
        {
            _bodyDumpGallery = new Node3D { Name = "BodyDumpGallery", Position = new Vector3(0, GalleryY, 0), Visible = false };
            AddChild(_bodyDumpGallery);
        }
        var root = new Node3D { Name = "Specimen" };
        _bodyDumpGallery.AddChild(root);
        try
        {
            var body = BodyLibrary.Create(def, SpawnReason.Debug, 0f);
            body.Visible = false;
            body.GroundAt = (_, _) => GalleryY;
            root.AddChild(body);
            if (!body.TryFinishAttach()) return (Array.Empty<string>(), Array.Empty<string>(), "not Ready after its build");

            (SweepSpec Spec, RigPlan Plan, ForceProfile Force)? probe =
                attacks.Count > 0 ? ProbeAttack(def, attacks[0], 0.0, 0.0, GalleryY) : null;
            var atk = attacks.Count > 0 ? attacks[0] : null;
            var speed = (float)Math.Max(0.5, def.Speed * 2.0);
            const float dt = 1f / 60f;
            var pos = new Vector3(0, GalleryY, 0);
            for (var k = 0; k < 60; k++)
            {
                var input = new PoseInput
                {
                    Dt = dt, Tick = k, CameraDistance = 6f, SpeedNominal = speed, HpFrac = 1f, Alive = true,
                    Ai = BodyAiState.Idle, Phase = BodyAttackPhase.Idle, StrikeU = float.NaN, StatusHue = Colors.White,
                };
                if (k is >= 10 and < 25)
                {
                    pos.X += speed * dt;
                    input.Ai = BodyAiState.Chase;
                }
                else if (k is >= 25 and < 45 && probe is { } p && atk is not null)
                {
                    input.Ai = BodyAiState.Attack;
                    input.Plan = p.Plan;
                    input.Spec = p.Spec;
                    input.Force = p.Force;
                    input.WindupMs = (float)atk.Windup;
                    input.ActiveMs = (float)atk.Active;
                    input.RecoveryMs = (float)atk.Recovery;
                    if (k < 33)
                    {
                        input.Phase = BodyAttackPhase.Windup;
                        input.Windup01 = (k - 24) / 8f;
                        input.PhaseTimerMs = input.WindupMs * (1f - input.Windup01);
                    }
                    else if (k < 39)
                    {
                        input.Phase = BodyAttackPhase.Active;
                        input.StrikeU = (k - 32) / 6f;
                        input.PhaseTimerMs = input.ActiveMs * (1f - input.StrikeU);
                    }
                    else
                    {
                        input.Phase = BodyAttackPhase.Recovery;
                        input.StrikeU = 1f;
                        input.PhaseTimerMs = input.RecoveryMs * (44 - k) / 6f;
                    }
                }
                else if (k >= 45)
                {
                    if (k == 45) body.BeginDeath(new Vector3(-1f, 0f, 0f));
                    input.Alive = false;
                    input.Ai = BodyAiState.Dead;
                    input.TimeSinceDeath = (k - 44) * dt;
                }
                root.Position = new Vector3(pos.X, 0, pos.Z);
                input.RootWorld = pos;
                body.Tick(input);
            }
            var solver = body.Solver!;
            return (solver.Substitutions.ToList(), solver.IgnoredVerbKeys.ToList(), null);
        }
        catch (Exception ex)
        {
            return (Array.Empty<string>(), Array.Empty<string>(), $"{ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            root.QueueFree();
        }
    }

    private void FinishBodyDump()
    {
        var t = _bodyDumpTally!;
        _bodyDumpDone = true;
        _bodyDumpGallery?.QueueFree();
        _bodyDumpGallery = null;

        // Distinctness (9.1): the resolver's structure key, which is computed before generator expansion
        // and so cannot be moved by the seed.
        var shipped = t.ShippedKeys;
        var shippedDistinct = shipped.Values.Distinct(StringComparer.Ordinal).Count();
        var shippedPass = shipped.Count == 16 && shippedDistinct == 16;
        GD.Print($"[bodyfx] DISTINCT shipped: {shippedDistinct} structures over {shipped.Count} species " +
                 $"(threshold 16 of 16) -> {(shippedPass ? "PASS" : "FAIL")}");
        PrintKeyCollisions("shipped", shipped.Select(kv => (kv.Key, kv.Value)));

        var trio = new[] { "void_wraith", "void_archon", "entity_primordial" };
        var trioKeys = trio.Select(id => shipped.GetValueOrDefault(id)).ToList();
        var trioPass = trioKeys.All(k => k is not null) && trioKeys.Distinct(StringComparer.Ordinal).Count() == 3;
        GD.Print($"[bodyfx] DISTINCT void trio: {(trioPass ? "PASS" : "FAIL")} " +
                 $"({string.Join(", ", trio.Select((id, i) => trioKeys[i] is null ? id + " missing" : id))})");

        var fixtureDistinct = t.FixtureKeys.Select(f => f.Key).Distinct(StringComparer.Ordinal).Count();
        GD.Print($"[bodyfx] DISTINCT fixtures: {fixtureDistinct} structures over {t.FixtureKeys.Count} non-MISS " +
                 $"fixtures (threshold >= 12 of 14) -> {(fixtureDistinct >= 12 ? "PASS" : "FAIL")}");
        PrintKeyCollisions("fixture", t.FixtureKeys);
        // A fixture sharing a shipped key is printed, never failed (9.1): a template route shares most of its
        // template's key by design.
        var shippedByKey = shipped.GroupBy(kv => kv.Value, StringComparer.Ordinal)
                                  .ToDictionary(g => g.Key, g => string.Join(", ", g.Select(kv => kv.Key)), StringComparer.Ordinal);
        foreach (var (id, key) in t.FixtureKeys)
            if (shippedByKey.TryGetValue(key, out var ids))
                GD.Print($"[bodyfx] fixture {id} shares a structure with shipped {ids}");

        foreach (var (ability, count) in t.Unmapped)
            GD.Print($"[bodyfx] unmapped ability '{ability}' x{count}");
        GD.Print($"[bodyfx] unmapped ability ids: {t.Unmapped.Count}");

        var rows = BodyLibrary.Config?.Species;
        var unauthored = shipped.Keys.Where(id => rows is null || !rows.ContainsKey(id)).ToList();
        foreach (var id in unauthored) GD.Print($"[bodyfx] UNAUTHORED {id}");
        var multi = t.Hashes.Where(kv => kv.Value.Count > 1).ToList();
        foreach (var (id, hashes) in multi)
            GD.Print($"[bodyfx] MULTI-RECIPE {id}: {string.Join(", ", hashes.Select(h => h.ToString("x16")))}");

        GD.Print($"[bodyfx] done: {t.Definitions} definitions and {t.Fixtures} fixtures built and posed; " +
                 $"UNAUTHORED={unauthored.Count} MULTI-RECIPE={multi.Count} poseFailures={t.PoseFailures}");
    }

    private static void PrintKeyCollisions(string what, IEnumerable<(string Id, string Key)> keys)
    {
        foreach (var g in keys.GroupBy(k => k.Key, StringComparer.Ordinal)
                              .Where(g => g.Count() > 1)
                              .OrderBy(g => g.Key, StringComparer.Ordinal))
            GD.Print($"[bodyfx] {what} COLLISION: {string.Join(", ", g.Select(k => k.Id))} share one structure [{g.Key}]");
    }

    // ---- COMBAT_SHOT=<dir>: the windowed look at bodies in the combat sandbox --------------------------

    /// <summary>
    /// COMBAT_SHOT=&lt;dir&gt; plays the combat sandbox through the F11 path and saves what it shows: an arena
    /// overview every few seconds, the player's own view, and close-ups of every non-MISS body (idle, deep in
    /// its windup, mid-strike per attack, and falling). BodyLab judges one body on a clean stage; this is the
    /// same body among the rest of the game - the roster, the terrain, the HUD, the other arm's leftovers -
    /// which is where a double-drawn or invisible enemy would show. Nothing here is read by the sim. The only
    /// inputs it adds are the F11 key's own path and the parity trace's scripted swing, so the roster keeps
    /// cycling to the tier-3 and tier-4 species as a player's kills would make it. The exit code carries the
    /// visibility invariant and the socket lock over the whole run; the frames are for a person to look at.
    /// </summary>
    private static readonly string? CombatShotDir =
        global::System.Environment.GetEnvironmentVariable("COMBAT_SHOT") is { Length: > 0 } d ? d : null;

    private const int ShotSettleTicks = 5;
    private const double ShotArenaEvery = 4.0;
    private const int ShotArenaMax = 6;
    private const double ShotGiveUpSeconds = 150.0;

    private bool _shotStarted, _shotFinished, _shotSandboxAsked;
    private string? _shotPath;
    private Camera3D? _shotCamera;
    private Camera3D? _shotReturnTo;
    private double _shotArenaAt = 7.0;
    private int _shotArenaCount;
    private long _shotSwingTick;
    private readonly HashSet<string> _shotTaken = new(StringComparer.Ordinal);
    private readonly List<string> _shotSaved = new();
    private readonly HashSet<string> _shotSubjects = new(StringComparer.Ordinal);

    /// <summary>The shot being framed: the camera follows its subject for a few ticks so the frame that
    /// is saved was rendered from where the subject now is.</summary>
    private sealed class PendingShot
    {
        public required string Name;
        public required Func<(Vector3 Eye, Vector3 Look)?> Frame;
        public required Func<string> Note;
        public int Ticks;
        public bool OwnCamera;
    }

    private PendingShot? _shotPending;
    private Vector2I? _shotImageSize;

    private void PumpCombatShot()
    {
        if (CombatShotDir is null || _shotFinished) return;
        if (!_shotStarted && !StartCombatShot()) return;

        if (!_sandbox && !TraceRequested && _now >= 3.0 && !_shotSandboxAsked)
        {
            _shotSandboxAsked = true;
            ToggleCombatSandbox();
            return;
        }
        if (!_sandbox) return;

        // The trace swings for itself when it is also running; otherwise the same scripted swing, so the
        // roster cycles through the pool the way a fighting player's kills make it.
        if (!TraceRequested && ++_shotSwingTick % TraceSwingEvery == 0) TraceSwing();

        if (_shotPending is { } p)
        {
            if (p.Frame() is { } f) AimShotCamera(f.Eye, f.Look);
            if (++p.Ticks < ShotSettleTicks) return;
            SaveShot(p);
            return;
        }

        if (NextShot() is { } next)
        {
            _shotPending = next;
            if (next.OwnCamera) return;
            _shotReturnTo ??= GetViewport().GetCamera3D();
            if (next.Frame() is { } f) AimShotCamera(f.Eye, f.Look);
            return;
        }

        var golemsDone = _shotSubjects.Count > 0 && _shotSubjects.All(s =>
            _shotTaken.Contains($"{s}_idle") && _shotTaken.Contains($"{s}_windup") &&
            _shotTaken.Any(t => t.StartsWith(s + "_strike_", StringComparison.Ordinal)) &&
            _shotTaken.Contains($"{s}_death"));
        if ((golemsDone && _shotSubjects.Count >= 2 && _shotArenaCount >= ShotArenaMax) || _now > ShotGiveUpSeconds)
            FinishCombatShot();
    }

    private bool StartCombatShot()
    {
        _shotStarted = true;
        // Fact 13: the dummy renderer returns no image, so a headless run would save blank files.
        if (DisplayServer.GetName() == "headless")
        {
            GD.PrintErr("[bodyshot] COMBAT_SHOT needs a windowed run: the headless renderer returns no image (fact 13)");
            _shotFinished = true;
            return false;
        }
        var dir = Path.GetFullPath(CombatShotDir!);
        var project = Path.GetFullPath(ProjectSettings.GlobalizePath("res://"));
        // A PNG written inside the project is imported by the editor on its next start (9.2's BodyLab rule).
        if (dir.StartsWith(project, StringComparison.OrdinalIgnoreCase))
        {
            GD.PrintErr($"[bodyshot] refusing COMBAT_SHOT={dir}: it is inside the Godot project, whose editor would import every PNG");
            _shotFinished = true;
            return false;
        }
        Directory.CreateDirectory(dir);
        _shotPath = dir;
        // The mandatory class picker covers the whole screen and nothing in this run picks a class; it is
        // hidden, not freed, so the game's own state is exactly what it would be with the picker open.
        if (GetTree().Root.FindChild("ClassSelect", true, false) is CanvasLayer picker) picker.Visible = false;
        GD.Print($"[bodyshot] COMBAT_SHOT={dir} arm {ModeName(Mode)}");
        return true;
    }

    /// <summary>
    /// The next frame worth keeping. Close-ups first, while their moment lasts: a non-MISS body idle, deep
    /// in a windup (w &gt;= 0.55, where the coil is plainly visible), in the middle of each of its strikes, and
    /// just after it dies. Then the arena overview on its clock, alternating with the player's own view.
    /// </summary>
    private PendingShot? NextShot()
    {
        foreach (var e in _enemies)
        {
            if (!e.BodyActive || e.Body is not { Ready: true } body || body.Recipe.IsMiss) continue;
            var rt = e.Runtime;
            var id = rt.Definition.EnemyId;
            _shotSubjects.Add(id);
            string? key = null;
            if (!rt.IsAlive)
            {
                if (rt.TimeSinceDeath is >= 0.45 and <= 1.2) key = $"{id}_death";
            }
            else if (rt.AttackPhase == "idle" && _now - e.BodyActiveSince >= 1.0) key = $"{id}_idle";
            else if (rt.AttackPhase == "windup" && e.TelegraphW >= 0.55) key = $"{id}_windup";
            else if (rt.AttackPhase == "active" && e.StrikeInst is { UNow: >= 0.35 and <= 0.65 } && e.StrikeVis is { } sv)
                key = $"{id}_strike_{sv.Plan.Key}";
            if (key is null || _shotTaken.Contains(key)) continue;
            _shotTaken.Add(key);
            var subject = e;
            // A strike is framed from high up: the carrier lies on the ground plane, and from 20 degrees
            // down the other attackers stand between the camera and the hand it leaves.
            var high = rt.AttackPhase == "active";
            return new PendingShot
            {
                Name = key,
                Frame = () => CloseUp(subject, high),
                Note = () => SubjectNote(subject),
            };
        }

        if (_now < _shotArenaAt || _shotArenaCount >= ShotArenaMax) return null;
        _shotArenaAt = _now + ShotArenaEvery;
        var k = _shotArenaCount++;
        if (k % 2 == 1)
            return new PendingShot { Name = $"player_{k / 2}", Frame = () => null, Note = ArenaNote, OwnCamera = true };
        return new PendingShot { Name = $"arena_{k / 2}", Frame = ArenaFrame, Note = ArenaNote };
    }

    /// <summary>A 3/4 view of one body: 40 degrees off its facing, at 20 degrees down (55 for a strike), far
    /// enough to hold the whole figure and the ground it stands on, looking at half its drawn height.</summary>
    private (Vector3 Eye, Vector3 Look)? CloseUp(LiveEnemy e, bool high)
    {
        if (e.Body is not { Ready: true } body || !GodotObject.IsInstanceValid(e.Node)) return null;
        var root = e.Node.Position;
        var look = root + Vector3.Up * (0.45f * body.Apex);
        var dist = Math.Max(3.5f, 3.2f * body.Apex);
        var bearing = Mathf.DegToRad((float)e.Runtime.FacingAngle + 40f);
        var pitch = Mathf.DegToRad(high ? 55f : 20f);
        var flat = new Vector3(Mathf.Cos(bearing), 0f, Mathf.Sin(bearing)) * (dist * Mathf.Cos(pitch));
        return (look + flat + Vector3.Up * (dist * Mathf.Sin(pitch)), look);
    }

    /// <summary>The arena from 14 tiles out at 35 degrees down, centred on the player: every sandbox enemy in
    /// one frame, so a sprite left standing beside its body, or a gap where an enemy should be, shows.</summary>
    private (Vector3 Eye, Vector3 Look)? ArenaFrame()
    {
        if (_player is null) return null;
        var c = _player.Position;
        var pitch = Mathf.DegToRad(35f);
        var flat = new Vector3(-0.7071f, 0f, 0.7071f) * (14f * Mathf.Cos(pitch));
        return (c + flat + Vector3.Up * (14f * Mathf.Sin(pitch)), c);
    }

    private void AimShotCamera(Vector3 eye, Vector3 look)
    {
        if (_shotCamera is null)
        {
            _shotCamera = new Camera3D { Name = "BodyShotCamera", Fov = 60f, Near = 0.05f, Far = 400f };
            AddChild(_shotCamera);
        }
        _shotCamera.GlobalPosition = eye;
        _shotCamera.LookAt(look, Vector3.Up);
        if (!_shotCamera.Current) _shotCamera.MakeCurrent();
    }

    private void SaveShot(PendingShot p)
    {
        _shotPending = null;
        var file = $"{_shotSaved.Count:00}_{p.Name.Replace(':', '-')}.png";
        var img = GetViewport().GetTexture().GetImage();
        img.SavePng(Path.Combine(_shotPath!, file));
        _shotImageSize = new Vector2I(img.GetWidth(), img.GetHeight());
        _shotSaved.Add(file);
        GD.Print($"[bodyshot] saved {file}: {p.Note()}");
        if (_shotReturnTo is { } cam && GodotObject.IsInstanceValid(cam)) cam.MakeCurrent();
    }

    /// <summary>What the frame claims, in numbers: where the body stands against the drawn ground, and for a
    /// strike whose row is ROOTED, how far the drawn root sits from the socket the body answers now.</summary>
    private string SubjectNote(LiveEnemy e)
    {
        var rt = e.Runtime;
        var sb = new StringBuilder(string.Create(CultureInfo.InvariantCulture,
            $"{e.EntityId} phase={rt.AttackPhase} alive={rt.IsAlive} facing={rt.FacingAngle:0}"));
        if (e.Body is not { Ready: true } body) return sb.Append(" body not ready").ToString();
        var root = e.Node.Position;
        var ground = TerrainHeightField.HMesh(root.X, root.Z);
        if (body.SocketWorld(BodySocket.Base) is { } baseAt)
            sb.Append(string.Create(CultureInfo.InvariantCulture, $" BASE-HMesh={baseAt.Y - ground:0.000}"));
        sb.Append(string.Create(CultureInfo.InvariantCulture, $" apex={body.Apex:0.00} lod={body.Lod}"));
        if (e.StrikeVis is { } vis && rt.AttackPhase != "idle")
        {
            sb.Append($" rig={vis.Plan.Key} root={RootClass(vis.Plan)} socket={SocketName(vis.LastSocketChoice)}");
            if (vis.LastSocketChoice is { } s && body.SocketWorld(s) is { } now)
            {
                if (vis.LastPrimaryAnchor is { } anchor)
                    sb.Append(string.Create(CultureInfo.InvariantCulture, $" anchorToSocket={(anchor - now).Length():0.000000}"));
                // Where that socket lands in the saved frame, so the image can be checked at that pixel. Projected
                // with the camera's own matrices onto the saved image's own pixel size: under the canvas stretch
                // (project.godot: a 1920x1080 base) neither UnprojectPosition's 2D space nor the viewport
                // texture's reported width is the size of the image GetImage returns.
                if (GetViewport().GetCamera3D() is { } cam && _shotImageSize is { } size)
                {
                    var eye = cam.GetCameraTransform().AffineInverse() * now;
                    var clip = cam.GetCameraProjection() * new Vector4(eye.X, eye.Y, eye.Z, 1f);
                    if (clip.W > 1e-6f)
                    {
                        var x = (clip.X / clip.W + 1f) * 0.5f * size.X;
                        var y = (1f - clip.Y / clip.W) * 0.5f * size.Y;
                        sb.Append(string.Create(CultureInfo.InvariantCulture, $" socketPx=({x:0},{y:0})"));
                    }
                }
            }
        }
        return sb.ToString();
    }

    private static string SocketName(BodySocket? s) => s is { } v ? BodySockets.Name(v) : "none";

    private string ArenaNote()
    {
        int living = 0, bodies = 0, sprites = 0, misses = 0;
        foreach (var e in _enemies)
        {
            if (!e.Runtime.IsAlive) continue;
            living++;
            if (e.Visual is { Visible: true }) sprites++;
            if (e.BodyActive && e.Body is { Ready: true, Visible: true } b)
            {
                bodies++;
                if (b.Recipe.IsMiss) misses++;
            }
        }
        return $"living={living} drawnAsBody={bodies} (MISS {misses}) drawnAsSprite={sprites} " +
               $"visibilityFailures={_visibilityFailures}";
    }

    private void FinishCombatShot()
    {
        _shotFinished = true;
        if (_shotReturnTo is { } cam && GodotObject.IsInstanceValid(cam)) cam.MakeCurrent();
        GD.Print($"[bodyshot] done: {_shotSaved.Count} images in {_shotPath}; subjects " +
                 $"{(_shotSubjects.Count == 0 ? "none" : string.Join(", ", _shotSubjects.OrderBy(s => s, StringComparer.Ordinal)))}; " +
                 $"visibility checked={_visibilityChecks} failed={_visibilityFailures}; " +
                 $"socket-lock checked={_socketLockChecked} failed={_socketLockFailures}");
        GetTree().Quit(_visibilityFailures == 0 && _socketLockFailures == 0 ? 0 : 1);
    }
}
