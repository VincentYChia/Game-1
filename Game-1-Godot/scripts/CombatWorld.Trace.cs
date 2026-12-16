using Game1.Core;
using Game1.Core.Combat;
using Godot;

namespace Game1.Godot;

/// <summary>
/// COMBAT_TRACE=1 (optionally COMBAT_TRACE_QUIT=1): the parity trace of build spec §9.4.
///
/// It exists so a presentation change can PROVE it moved no hit. The creature-body work reorders the
/// combat hot path (the renderer half of the sweep step moves after the enemy loop, telegraph draws
/// are deferred, bodies are posed in between) and swaps what an enemy is drawn as; the claim that none
/// of it touches the sim is only worth something if the sim's own state can be compared across two
/// runs, tick by tick. So this hashes that state and nothing drawn.
///
/// THE RESET IS THE WHOLE DESIGN (fact 21, D42). Combat state at any given tick depends on frame
/// pacing: every enemy draws from one shared AI stream, resources stream in a few steps per RENDERED
/// frame and feed enemy walkability, and the sandbox drops the player six tiles onto the arena. A trace
/// that simply started "when things settled" would start from a different state at a different frame
/// rate and fail parity for reasons that have nothing to do with the change under test. So once the
/// world is still - streaming idle, the player on the floor for 30 ticks - every carrier and hitbox is
/// dropped, every combat stream is reseeded in place to its Build seed, the roster is respawned from
/// those streams, and the player is restored. Tick 0 is that tick, and everything hashed after it is
/// either reset there or derived from something that was.
///
/// The control pair (the same arm uncapped and at --max-fps 30) is what proves the reset worked; two
/// arms are never compared on a failing control.
/// </summary>
public partial class CombatWorld
{
    private static readonly bool TraceRequested =
        global::System.Environment.GetEnvironmentVariable("COMBAT_TRACE") == "1";
    private static readonly bool TraceQuits =
        global::System.Environment.GetEnvironmentVariable("COMBAT_TRACE_QUIT") == "1";
    /// <summary>COMBAT_TRACE_WEAPON=&lt;loadout spec&gt; (weapon spec 4.7 item 3): the trace arm's hands, in the
    /// grammar of CombatWorld.Weapons.cs. Trimmed; blank is UNSET, so a harness that exports the variable
    /// empty still runs the bare A0 arm untouched rather than a "cleared hands" arm.</summary>
    private static readonly string TraceWeapon =
        (global::System.Environment.GetEnvironmentVariable("COMBAT_TRACE_WEAPON") ?? "").Trim();

    private const double TraceSandboxAtSeconds = 3.0;
    private const int TraceSettleTicks = 30;
    private const int TraceLineEvery = 60;
    private const int TraceSwingEvery = 45;
    private const int TraceFinalTick = 1200;   // 20 s at the 60 Hz physics tick

    private const ulong FnvOffset64 = 14695981039346656037UL;
    private const ulong FnvPrime64 = 1099511628211UL;

    private bool _traceAnnounced;
    private bool _traceSandboxAsked;
    private int _traceFloorRun;
    private int _traceTick = -1;   // -1 until the reset: nothing is hashed before it
    private ulong _traceHash;
    private bool _traceDone;

    /// <summary>
    /// True for every input event CombatWorld must not act on while a trace runs: all of them but
    /// Escape. The trace scripts the only combat input, and it covers the whole run rather than only
    /// the hashed window - a click before the reset could leave the player's state machine mid-swing,
    /// which the reset asserts against rather than silently clearing.
    /// </summary>
    private bool TraceIgnores(InputEvent @event)
        => TraceRequested && !_traceDone
           && @event is not InputEventKey { PhysicalKeycode: Key.Escape };

    /// <summary>
    /// One trace step, called once per physics tick after the enemy loop, when every combat mutation
    /// of the tick is done. Enters the sandbox at t = 3 s, waits for a still world, resets, then folds
    /// the tick's state into a running FNV-1a 64 hash.
    ///
    /// RUNNING, not per tick: the hash at tick T covers every tick from 0 to T, so the first 60-tick
    /// line that differs between two runs localises the divergence to that second, and a divergence
    /// that later converges back cannot hide from FINAL.
    /// </summary>
    private void TraceTick()
    {
        if (!TraceRequested || _traceDone || _player is null || _pc is null) return;

        if (!_traceAnnounced)
        {
            _traceAnnounced = true;
            // The arm that RAN, then what was asked, then the hands (weapon spec fact 40, 4.7 item 3). This
            // printed the request alone, and "sprite" for an unset one, which was true while the default arm
            // was Sprite; since the default became Mesh a default run drew meshes under a "mode=sprite" header,
            // and a trace baseline is only worth its header. Mode is the arm InitBodies actually chose
            // (fallbacks included). ModeName says SPRITE/PORTRAIT/MESH, so it is lower-cased here: every gate
            // and every Appendix B cell requires the literal "mode=mesh". Both runs of a comparison must also
            // share the world seed, so it is printed where the comparison will see it. The profiles= suffix
            // (weapon spec D31, W2a-ii) names whether the weapon swap was on: a WEAPON_PROFILES=0 baseline is
            // only valid from a log that says profiles=off, so the header has to be able to say it. The people=
            // suffix (people spec D61, 10.2) is PeopleMode.Name: the people mode that RESOLVED, capsule or mesh,
            // never the PEOPLE_MODE that was asked for, for the reason above. From W4 every gate runs each arm in
            // both people modes, and a mesh cell is only worth a log whose header says people=mesh.
            var requested = BodyModeAsked.Length > 0 ? BodyModeAsked : "unset";
            var weapon = TraceWeapon.Length > 0 ? TraceWeapon : "none";
            GD.Print($"[trace] seed={_worldSeed} mode={ModeName(Mode).ToLowerInvariant()} requested={requested} weapon={weapon} profiles={(WeaponProfilesEnabled ? "on" : "off")} people={PeopleMode.Name}");
        }

        if (!_sandbox)
        {
            // Asked once. A sandbox that did not come up, or went away, is a harness failure: waiting
            // for it forever would print nothing, which reads as a hang rather than as a cause.
            if (_traceSandboxAsked)
            {
                TraceFail("the combat sandbox is not running");
                return;
            }
            if (_now < TraceSandboxAtSeconds) return;
            _traceSandboxAsked = true;
            ToggleCombatSandbox();   // the F11 path itself
            return;
        }

        if (_traceTick < 0)
        {
            _traceFloorRun = _player.IsOnFloor() ? _traceFloorRun + 1 : 0;
            if (_traceFloorRun < TraceSettleTicks || !TraceStreamingIdle()) return;
            if (!TraceReset()) return;
            _traceTick = 0;
            _traceHash = FnvOffset64;
        }
        else _traceTick++;

        _traceHash = TraceFold(_traceHash);
        if (_traceTick % TraceLineEvery == 0)
            GD.Print($"[trace] T={_traceTick} hash={_traceHash:x16}");

        // Health <= 0 cannot be observed under today's minimal death port (TakeDamageFull heals a
        // fatal blow on the spot) and the sandbox pins health every tick; the check stays so a real
        // death, the day one exists, ends the trace instead of hashing a respawn.
        if (_traceTick >= TraceFinalTick || _pc.Health <= 0)
        {
            GD.Print($"[trace] FINAL hash={_traceHash:x16} ticks={_traceTick}");
            if (TraceSocketLockVerdict() is { } socketLockFailure) { TraceFail(socketLockFailure); return; }
            _traceDone = true;
            if (TraceQuits) GetTree().Quit(0);
            return;
        }

        if (_traceTick % TraceSwingEvery == 0) TraceSwing();
    }

    /// <summary>
    /// The deterministic reset (§9.4, D42), in the spec's order. Returns false, having failed the
    /// trace loudly, when the player's attack state machine is not idle: its timers are not reset
    /// here, so a swing in flight would carry pre-reset state straight into tick 0.
    /// </summary>
    private bool TraceReset()
    {
        if (_player is null || _pc is null) return false;

        // Every live carrier, its renderer, the pending player sweep and every telegraph (fact 23:
        // clearing the roster alone leaves carriers in flight, and a respawned roster reuses entity
        // ids, so a stale carrier could resolve to a new enemy). Then the static hitboxes. Both
        // before the roster, because ClearSweeps retires telegraphs through the enemy list.
        ClearSweeps();
        _hitboxes.Clear();
        ClearStreamedEnemies();

        _rng.Reseed(_combatSeeds.Ai);
        _spawnRng.Reseed(_combatSeeds.Spawn);
        _orchManagerRng.Reseed(_combatSeeds.OrchManager);
        _orchGlobalRng.Reseed(_combatSeeds.OrchGlobal);

        _sandboxCycle = 0;
        _sandboxRestockIn = 0;
        _swingParity = 1;

        // The player has no status manager (fact 23), so health is the whole of its combat state.
        _pc.Health = _pc.MaxHealthValue;
        if (_playerAttack.Phase != AttackPhase.Idle)
        {
            TraceFail($"the player's attack state machine is {_playerAttack.Phase} at the reset, not Idle");
            return false;
        }
        _bufferedClick = null;   // weapon spec 4.5 item 7: no remembered click survives into tick 0, by construction

        // The arm's hands (weapon spec 4.7 item 3), inside the reset so they are part of tick 0's state and
        // land identically however the frames were paced before it. Only when an arm was asked: with
        // COMBAT_TRACE_WEAPON unset no slot is touched, which is what keeps the bare A0 arm the same trace it
        // has always been. A refused spec fails the trace by name rather than hashing a bare-handed run
        // under a weapon arm's header.
        if (TraceWeapon.Length > 0 && !ApplyLoadout(TraceWeapon, out var loadoutError))
        {
            TraceFail($"loadout: {loadoutError}");
            return false;
        }

        // It has already landed at the arena centre, where the sandbox teleport dropped it; nothing
        // moves it from here on, and nothing streams, so walkability is frozen for the whole trace.
        _player.Velocity = Vector3.Zero;

        RestockSandbox();
        return true;
    }

    /// <summary>
    /// Whether the world has stopped building. Streaming steps run on rendered frames, so until the
    /// queue drains, resources - and the enemy walkability they feed - are still arriving at a rate
    /// that depends on the frame rate. Outside a WorldBootstrap nothing streams at all.
    /// </summary>
    private bool TraceStreamingIdle() => GetParent() is not WorldBootstrap world || world.StreamingIdle;

    /// <summary>
    /// The scripted input: face the nearest live enemy and swing at it, behind the click path's own
    /// reach guard. The facing is set before the guard, exactly as a click sets it before refusing an
    /// out-of-reach target.
    /// </summary>
    private void TraceSwing()
    {
        if (_player is null) return;
        var playerSim = (X: (double)_player.Position.X, Y: (double)_player.Position.Z);

        LiveEnemy? nearest = null;
        var best = double.MaxValue;
        foreach (var e in _enemies)
        {
            if (!e.Runtime.IsAlive) continue;
            var d = e.Runtime.DistanceTo(playerSim);
            if (d < best) { best = d; nearest = e; }
        }
        if (nearest is null) return;

        _playerFacingDeg = PyMath.Degrees(Math.Atan2(nearest.Runtime.Position[1] - playerSim.Y,
                                                     nearest.Runtime.Position[0] - playerSim.X));
        if (OutOfSwingReach(nearest, playerSim)) return;
        StartMeleeSwing(nearest, playerSim);
    }

    /// <summary>
    /// Fold this tick into the running hash: the tick index since the reset, the player's health, and
    /// for each enemy in list order its id, position, health, AI state, attack phase and phase timer
    /// and whether it lives; then the live carriers and each one's progress.
    ///
    /// Doubles go in by their bits, so equal means bit-identical rather than close. Every quantity is
    /// sim state; nothing drawn is read, which is what lets two presentation arms be compared at all.
    /// The enemy and carrier counts are folded ahead of their lists so two lists cannot trade entries
    /// across the boundary and still hash the same.
    /// </summary>
    private ulong TraceFold(ulong h)
    {
        h = Fnv(h, (ulong)_traceTick);
        h = Fnv(h, Bits(_pc!.Health));
        h = Fnv(h, (ulong)_enemies.Count);
        foreach (var e in _enemies)
        {
            var rt = e.Runtime;
            h = Fnv(h, e.EntityId);
            h = Fnv(h, Bits(rt.Position[0]));
            h = Fnv(h, Bits(rt.Position[1]));
            h = Fnv(h, Bits(rt.CurrentHealth));
            h = Fnv(h, (ulong)(int)rt.State);
            h = Fnv(h, rt.AttackPhase);
            h = Fnv(h, Bits(rt.AttackPhaseTimer));
            h = Fnv(h, rt.IsAlive ? 1UL : 0UL);
        }
        h = Fnv(h, (ulong)_sweeps.Active.Count);
        foreach (var inst in _sweeps.Active) h = Fnv(h, Bits(inst.UNow));
        return h;
    }

    private static ulong Bits(double v) => (ulong)BitConverter.DoubleToInt64Bits(v);

    /// <summary>FNV-1a 64 over the value's 8 bytes, little-endian. Unchecked on purpose: the hash is
    /// defined by wrap-around multiplication.</summary>
    private static ulong Fnv(ulong h, ulong v)
    {
        unchecked
        {
            for (var i = 0; i < 8; i++)
                h = (h ^ (byte)(v >> (8 * i))) * FnvPrime64;
        }
        return h;
    }

    /// <summary>FNV-1a 64 over the length and then each UTF-16 code unit's two bytes. Never
    /// string.GetHashCode, which .NET randomises per process: two runs could not be compared.</summary>
    private static ulong Fnv(ulong h, string s)
    {
        h = Fnv(h, (ulong)s.Length);
        unchecked
        {
            foreach (var c in s)
            {
                h = (h ^ (byte)c) * FnvPrime64;
                h = (h ^ (byte)(c >> 8)) * FnvPrime64;
            }
        }
        return h;
    }

    /// <summary>End the trace with a reason that names itself, and a non-zero exit when the harness
    /// asked to quit: a trace that cannot run must never look like one that ran and matched.</summary>
    private void TraceFail(string why)
    {
        GD.PrintErr($"[trace] FAIL {why}");
        _traceDone = true;
        if (TraceQuits) GetTree().Quit(1);
    }
}
