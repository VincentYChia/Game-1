using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Nodes;
using Game1.Core.Content;

namespace Game1.Godot;

/// <summary>
/// Global VFX budget arbiter (Modular Visual Theory backlog [0], finding F1).
///
/// Every procedural effect in the game is <c>new Material + new Mesh/Label + new Tween</c>
/// with no pooling and no ceiling. A real fight is N bodies + M auras + skill VFX + a live
/// minigame overlay all spawning at once, so the binding constraint is not colour
/// (per-anchor Σα≤1 handles that) — it is unbounded per-frame instance creation.
///
/// This autoload owns the counters that matter — live-instance count (alive across frames) and
/// spawns-this-frame — <b>per scope</b> (Combat / Crafting / Screen), so the modal crafting
/// overlay can never starve combat and vice-versa (the D2 "one service, many surfaces" split).
/// Every spawner reserves through <see cref="TryReserve"/> BEFORE it allocates. Reservations are
/// prioritised (player-facing tells beat ambient sparkle), so under pressure the important things
/// still draw and the cosmetic things drop or spill to a later frame.
///
/// The ceilings themselves are DATA (<c>Definitions.JSON/vfx-limits.json</c>), not literals: the
/// project's standard is that visual parameters live in configuration, and a cap nobody can tune
/// without a rebuild is a cap nobody ever measures. The literals below are the fallback, so a
/// missing file changes nothing but the one warning it prints.
///
/// Degrades gracefully: if the autoload is absent (e.g. headless unit tests), <see cref="TryReserve"/>
/// returns <c>true</c> and nothing changes. Registered as an autoload in project.godot; access is
/// via the static API. Set <c>VFX_VERBOSE=1</c> for the periodic <c>[vfx]</c> diagnostic line.
/// </summary>
public partial class VfxBudget : Node
{
    /// <summary>Higher wins under contention. Cosmetic sparkle is Ambient; damage numbers are PlayerTell.
    ///
    /// Critical is the NEVER-REFUSED class, and it exists for a fairness reason rather than a visual one:
    /// an attack's own telegraph and strike root are how the player reads an incoming hit. If the budget
    /// could refuse those under load, heavy combat — exactly when load peaks — would silently become
    /// unfair. Critical reservations are accounted (the budget still sees the cost, so diagnostics stay
    /// honest) but never denied. Everything decorative stays on the ladder below.
    ///
    /// Its callers are now live: every enemy telegraph and strike in CombatWorld takes Critical, which
    /// is why the class had to become VISIBLE to the leak check (see <see cref="LiveInstances"/>). It
    /// was tracked so carefully apart from everyone else's ceiling that the one node class rebuilding
    /// a mesh every frame was also the one node class a leak detector could not see.</summary>
    public enum Priority { Ambient = 0, BodyDetail = 1, EnemyTell = 2, PlayerTell = 3, Critical = 4 }

    /// <summary>Independent sub-budgets so one surface can't starve another (the D2 split).</summary>
    public enum Scope { Combat = 0, Crafting = 1, Screen = 2 }

    private const int ScopeCount = 3;
    private const int PriorityCount = 5;

    /// <summary>Keys in vfx-limits.json, in <see cref="Scope"/> order.</summary>
    private static readonly string[] ScopeKeys = { "combat", "crafting", "screen" };

    // Per-scope ceilings. These literals are the DEFAULTS; vfx-limits.json overwrites them in place
    // at startup. Index by (int)Scope.
    private static readonly int[] SoftLive     = { 140, 80, 40 };
    private static readonly int[] HardLive     = { 220, 120, 60 };
    private static readonly int[] SoftPerFrame = {  40, 30, 16 };
    private static readonly int[] HardPerFrame = {  80, 50, 24 };

    private static int SpillCap = 96;      // max deferred spawns held before dropping oldest
    private static int DrainPerFrame = 12; // deferred spawns replayed per frame
    private static double DiagWindow = 2.0;

    /// <summary>One load attempt, one warning, whatever the outcome — a warning per frame would be
    /// worse than the missing file it is reporting.</summary>
    private static bool _limitsLoaded;

    private static VfxBudget? _instance;

    private readonly int[] _live = new int[ScopeCount];
    private readonly int[] _frame = new int[ScopeCount];
    /// <summary>Never-refused traffic, tracked apart so it cannot consume anyone else's ceiling.</summary>
    private readonly int[] _critical = new int[ScopeCount];
    private readonly Queue<Action> _spill = new();

    // Diagnostics (exposed via Snapshot; printed on the [vfx] line when Verbose).
    private int _peakLive;
    /// <summary>Refusals that OPENED a saturation run — genuine new pressure.</summary>
    private int _refusedNewThisWindow;
    /// <summary>Refusals inside a run already open — the same caller asking again next frame.</summary>
    private int _refusedRepeatThisWindow;
    private int _spilledThisWindow;
    private int _spawnedThisWindow;
    private double _diagTimer;

    /// <summary>
    /// Frame counter behind the first-refusal / repeat split. Callers do not pass an identity, so the
    /// arbiter cannot name who was refused; what it CAN see is that a (scope, priority) bucket stayed
    /// saturated across consecutive frames, which is exactly the shape of a held effect re-asking
    /// every frame it is visible.
    /// </summary>
    private long _frameIndex;

    /// <summary>Last frame each (scope, priority) bucket refused anything, and the frame the current
    /// unbroken run of refusals began on. A gap of a full frame closes the run.</summary>
    private readonly long[] _lastRefuseFrame = new long[ScopeCount * PriorityCount];
    private readonly long[] _refuseRunStart = new long[ScopeCount * PriorityCount];

    /// <summary>
    /// Total instances currently alive across all scopes, INCLUDING the never-refused Critical class.
    ///
    /// Critical used to be excluded here as well as from the ceilings, which is a different question
    /// with a different answer: keeping it out of the ceiling is fairness, keeping it out of the
    /// readout is blindness. The proving ground's only pass/fail assertion is "live == 0 after
    /// everything settled", and every swept attack's telegraph and strike take Critical — so the sole
    /// leak detector in the visual stack could not see the sole node class that rebuilds a mesh every
    /// frame. The ceiling arithmetic reads <c>_live</c> directly and is untouched by this.
    /// </summary>
    public int LiveInstances =>
        _live[0] + _live[1] + _live[2] + _critical[0] + _critical[1] + _critical[2];

    /// <summary>The never-refused share of <see cref="LiveInstances"/>, for a readout that wants to
    /// separate "held telegraphs" from "budgeted decoration".</summary>
    public int CriticalInstances => _critical[0] + _critical[1] + _critical[2];

    /// <summary>Total reservations granted so far this frame across all scopes.</summary>
    public int SpawnedThisFrame => _frame[0] + _frame[1] + _frame[2];

    /// <summary>Set from the VFX_VERBOSE env var at startup; prints a periodic [vfx] diagnostic line.</summary>
    public bool Verbose { get; set; }

    public override void _EnterTree()
    {
        // Before _instance is published, so the very first reservation of the session is already
        // measured against the configured ceilings rather than the literals.
        LoadLimits();
        // -2 rather than the default 0: at frame 1 a zero would read as "this bucket refused last
        // frame", and the session's genuinely-first refusal would be filed as a retry.
        Array.Fill(_lastRefuseFrame, -2L);
        Array.Fill(_refuseRunStart, -2L);
        _instance = this;
    }

    public override void _ExitTree()
    {
        if (_instance == this) _instance = null;
    }

    public override void _Ready()
    {
        // System.Environment (Godot shadows the bare `Environment` type).
        var v = System.Environment.GetEnvironmentVariable("VFX_VERBOSE");
        Verbose = !string.IsNullOrEmpty(v) && v != "0";
        ProcessMode = ProcessModeEnum.Always;   // keep the budget honest even while paused
    }

    public override void _Process(double delta)
    {
        // New frame: clear the per-frame allowance, then replay a bounded number of deferred spawns.
        _frameIndex++;
        for (var s = 0; s < ScopeCount; s++) _frame[s] = 0;

        var drained = 0;
        while (drained < DrainPerFrame && _spill.Count > 0)
        {
            _spill.Dequeue()?.Invoke();
            drained++;
        }

        _diagTimer += delta;
        if (_diagTimer >= DiagWindow)
        {
            if (Verbose)
                GD.Print($"[vfx] live={LiveInstances} budgeted C/K/S={_live[0]}/{_live[1]}/{_live[2]} " +
                         $"crit={_critical[0]}/{_critical[1]}/{_critical[2]} peak={_peakLive} " +
                         $"spawned~{_spawnedThisWindow / _diagTimer:F0}/s " +
                         $"refused={_refusedNewThisWindow}(+{_refusedRepeatThisWindow} retried) " +
                         $"spilled={_spilledThisWindow} queue={_spill.Count}");
            _peakLive = LiveInstances;
            _refusedNewThisWindow = _refusedRepeatThisWindow = _spilledThisWindow = _spawnedThisWindow = 0;
            _diagTimer = 0;
        }
    }

    // ---- Static API (all null-safe so the game runs identically with no autoload) --------------

    /// <summary>
    /// Reserve <paramref name="cost"/> instances at <paramref name="prio"/> in <paramref name="scope"/>.
    /// Returns false if that scope's budget is full for that priority — the caller must then NOT
    /// allocate. On success the caller owns the reservation and must call <see cref="Release"/> exactly
    /// once (wire it to the spawned node's <c>TreeExiting</c> so it can never leak).
    /// </summary>
    public static bool TryReserve(int cost, Priority prio, Scope scope = Scope.Combat)
        => _instance?.ReserveImpl(cost, prio, scope) ?? true;

    /// <summary>Return <paramref name="cost"/> instances to <paramref name="scope"/> (call on TreeExiting).</summary>
    public static void Release(int cost, Scope scope = Scope.Combat)
        => _instance?.ReleaseImpl(cost, scope, Priority.Ambient);

    /// <summary>
    /// A granted reservation. Releasing through the token returns the cost to the SAME scope and
    /// class it was taken from — a plain Release(cost) defaults to Combat, so one Crafting caller
    /// using it would decrement a pool it never borrowed from and corrupt both counters for the rest
    /// of the session. Prefer this everywhere a reservation outlives the call.
    /// </summary>
    public readonly struct Reservation
    {
        private readonly int _cost;
        private readonly Scope _scope;
        private readonly Priority _prio;
        private readonly bool _granted;

        internal Reservation(int cost, Scope scope, Priority prio, bool granted)
        { _cost = cost; _scope = scope; _prio = prio; _granted = granted; }

        public bool Granted => _granted;

        public void Release()
        {
            if (_granted) _instance?.ReleaseImpl(_cost, _scope, _prio);
        }
    }

    /// <summary>Reserve and receive a token that knows how to give the cost back correctly.</summary>
    public static Reservation Take(int cost, Priority prio, Scope scope = Scope.Combat)
    {
        if (_instance is null) return new Reservation(cost, scope, prio, true);
        return new Reservation(cost, scope, prio, _instance.ReserveImpl(cost, prio, scope));
    }

    /// <summary>
    /// How much a reservation at <paramref name="prio"/> in <paramref name="scope"/> could still take
    /// right now: (live slots, per-frame slots) left under that priority's ceilings, floored at 0.
    ///
    /// READ-ONLY. It reserves nothing, moves no counter and books no refusal, so asking is free and
    /// asking twice is the same as asking once. It exists for a caller that must leave room for
    /// someone ELSE: the arbiter has no rung between Ambient and BodyDetail (see <see cref="Limits"/>),
    /// so "the cosmetic thing yields to the impact" cannot be expressed as a priority, only as the
    /// cosmetic caller declining to take the last N slots of the ceiling they share. WeaponProcFx is
    /// that caller (spec D28): an on-hit proc draws only while this leaves more than its configured
    /// headroom, so a crowd's procs stop before its impacts are refused.
    ///
    /// Critical, and every priority when no arbiter is running (headless tests, a tool scene without
    /// the autoload), answer int.MaxValue for both, because <see cref="Take"/> grants everything in
    /// exactly those cases and a probe must never report less room than the arbiter would give.
    /// </summary>
    public static (int Live, int Frame) Room(Priority prio, Scope scope = Scope.Combat)
    {
        if (_instance is null || prio >= Priority.Critical) return (int.MaxValue, int.MaxValue);
        var s = (int)scope;
        var (live, frame) = Limits(prio, s);
        return (Math.Max(0, live - _instance._live[s]), Math.Max(0, frame - _instance._frame[s]));
    }

    /// <summary>
    /// Spike smoothing: if there's no frame headroom for <paramref name="prio"/> in
    /// <paramref name="scope"/>, defer <paramref name="spawn"/> to a later frame instead of dropping it
    /// (bounded queue; the spawn action does its own TryReserve/Release when it finally runs). Runs
    /// immediately when headroom exists.
    ///
    /// The deferred action runs OUT of its original call stack, so it must re-check that whatever it
    /// was going to parent itself to is still alive — see CraftFx's burst spawner, which is the
    /// caller this mechanism was built for (a Legendary result banner fires two large bursts in one
    /// frame, which is precisely the spike that would otherwise be dropped rather than delayed).
    /// </summary>
    public static void RequestSpawn(Priority prio, Action spawn, Scope scope = Scope.Combat,
                                    int cost = 1)
    {
        if (spawn == null) return;
        if (_instance == null) { spawn(); return; }
        _instance.RequestImpl(prio, spawn, scope, Mathf.Max(1, cost));
    }

    /// <summary>
    /// Per-cast multiplicative decoration bound (F1): split a single cast's total decoration
    /// allowance across its anchors proportionally to their weights, so a chain+radial+aura costs the
    /// same at the ceiling as one line — not O(lines × samples × decorators). Pure/testable.
    /// </summary>
    public static int[] AllocateAcrossAnchors(int castAllowance, IReadOnlyList<int>? weights)
    {
        var n = weights?.Count ?? 0;
        var outc = new int[n];
        if (weights == null || n == 0 || castAllowance <= 0) return outc;

        var totalW = 0;
        for (var i = 0; i < n; i++) totalW += Mathf.Max(1, weights[i]);

        var used = 0;
        for (var i = 0; i < n; i++)
        {
            var w = Mathf.Max(1, weights[i]);
            outc[i] = (int)Mathf.Floor((float)castAllowance * w / totalW);
            used += outc[i];
        }
        // hand out the rounding remainder round-robin
        var rem = castAllowance - used;
        var idx = 0;
        while (rem > 0) { outc[idx % n]++; rem--; idx++; }
        return outc;
    }

    /// <summary>(totalLive, totalThisFrame, spillQueued) for a debug overlay / the VFX Lab HUD.
    /// <c>live</c> includes Critical, so the proving ground's "clean" assertion covers every class.</summary>
    public static (int live, int frame, int queued) Snapshot()
        => _instance == null ? (0, 0, 0) : (_instance.LiveInstances, _instance.SpawnedThisFrame, _instance._spill.Count);

    /// <summary>Per-scope live counts for a debug overlay. Each includes that scope's Critical share,
    /// so the three add up to <see cref="Snapshot"/>'s <c>live</c> instead of quietly disagreeing
    /// with it by exactly the amount of traffic nobody was watching.</summary>
    public static (int combat, int crafting, int screen) ScopeSnapshot()
        => _instance == null
            ? (0, 0, 0)
            : (_instance._live[0] + _instance._critical[0],
               _instance._live[1] + _instance._critical[1],
               _instance._live[2] + _instance._critical[2]);

    // ---- Configuration -------------------------------------------------------------------------

    /// <summary>
    /// Pull the ceilings out of Definitions.JSON/vfx-limits.json. Missing or malformed file keeps the
    /// literals above and says so ONCE — loud enough to notice in the log, quiet enough that a
    /// headless test (which never starts this autoload, and so never gets here) is unaffected.
    /// </summary>
    private static void LoadLimits()
    {
        if (_limitsLoaded) return;
        _limitsLoaded = true;

        var path = ContentPaths.TryGetResource("Definitions.JSON/vfx-limits.json");
        if (path is null)
        {
            GD.PushWarning("[vfx] vfx-limits.json not found - running on the built-in literal " +
                           "ceilings. Check GAME1_CONTENT_ROOT.");
            return;
        }

        try
        {
            var root = JsonNode.Parse(File.ReadAllText(path))!.AsObject();

            if (root.TryGetPropertyValue("scopes", out var sc) && sc is JsonObject scopes)
                for (var s = 0; s < ScopeCount; s++)
                {
                    if (!scopes.TryGetPropertyValue(ScopeKeys[s], out var node) || node is not JsonObject o)
                        continue;
                    SoftLive[s]     = ReadInt(o, "softLive", SoftLive[s]);
                    HardLive[s]     = ReadInt(o, "hardLive", HardLive[s]);
                    SoftPerFrame[s] = ReadInt(o, "softPerFrame", SoftPerFrame[s]);
                    HardPerFrame[s] = ReadInt(o, "hardPerFrame", HardPerFrame[s]);
                    // A hard ceiling authored below its soft counterpart inverts the whole ladder: the
                    // PLAYER-FACING class would become the first thing refused. A typo may cost frames,
                    // never correctness, so clamp rather than trust.
                    if (HardLive[s] < SoftLive[s]) HardLive[s] = SoftLive[s];
                    if (HardPerFrame[s] < SoftPerFrame[s]) HardPerFrame[s] = SoftPerFrame[s];
                }

            if (root.TryGetPropertyValue("spill", out var sp) && sp is JsonObject spill)
            {
                SpillCap = ReadInt(spill, "cap", SpillCap);
                DrainPerFrame = ReadInt(spill, "drainPerFrame", DrainPerFrame);
            }

            if (root.TryGetPropertyValue("diagnostics", out var dg) && dg is JsonObject diag)
                DiagWindow = ReadDouble(diag, "windowSeconds", DiagWindow);
        }
        catch (Exception e)
        {
            // Parse failure must not take the game down over a cosmetic ceiling.
            GD.PushWarning($"[vfx] vfx-limits.json could not be read ({e.Message}) - keeping the " +
                           "built-in literal ceilings.");
        }
    }

    /// <summary>A ceiling of zero would silently disable an entire priority class, so every number
    /// floors at one; a non-numeric entry falls back to the shipped literal.</summary>
    private static int ReadInt(JsonObject o, string key, int fallback)
        => o.TryGetPropertyValue(key, out var v) && v is JsonValue jv && jv.TryGetValue<int>(out var i)
            ? Math.Max(1, i)
            : fallback;

    private static double ReadDouble(JsonObject o, string key, double fallback)
        => o.TryGetPropertyValue(key, out var v) && v is JsonValue jv && jv.TryGetValue<double>(out var d)
            ? Math.Max(0.25, d)
            : fallback;

    // ---- Implementation ------------------------------------------------------------------------

    /// <summary>
    /// The ceilings a reservation at <paramref name="prio"/> in scope index <paramref name="s"/> is held
    /// to: (live, per-frame).
    ///
    /// ONE copy, because there used to be two - <see cref="ReserveImpl"/> and <see cref="RequestImpl"/>
    /// each spelled the same ternaries out, differing only in line order - and <see cref="Room"/> makes
    /// a third reader. A headroom probe that computed its ceiling from a private copy could drift from
    /// the ceiling the arbiter actually enforces and report room that a real Take would then refuse;
    /// sharing the expression is what makes "Room says yes" mean "Take would say yes". Note what it
    /// says about the bottom of the ladder: Ambient and BodyDetail get the SAME ceilings (3/4 of soft
    /// live, the soft per-frame allowance), first come first served, so there is no rung between them.
    /// Critical never reaches this from ReserveImpl (it is never refused and returns before asking) or
    /// from Room (which reports it unbounded for the same reason); RequestImpl still probes it at the
    /// PlayerTell ceilings, exactly as its own copy of the expression always did.
    /// </summary>
    private static (int Live, int Frame) Limits(Priority prio, int s)
    {
        // Player-facing tells get the hard ceiling and a doubled per-frame allowance; everything
        // below tightens: enemy tells at the soft ceiling, body/ambient at 3/4 of it.
        var liveLimit = prio >= Priority.PlayerTell ? HardLive[s]
                      : prio >= Priority.EnemyTell ? SoftLive[s]
                      : SoftLive[s] * 3 / 4;
        var frameLimit = prio >= Priority.PlayerTell ? HardPerFrame[s] : SoftPerFrame[s];
        return (liveLimit, frameLimit);
    }

    private bool ReserveImpl(int cost, Priority prio, Scope scope)
    {
        if (cost < 1) cost = 1;
        var s = (int)scope;

        // Never refused — but accounted SEPARATELY, so it cannot starve the classes below it.
        // Counting Critical into the same _live total that everything else is tested against would
        // mean a burst of un-refusable tells silently pushed every aura and spark off the screen:
        // the fairness class would have become a denial-of-service on the rest of the frame.
        // It still moves the peak and the live readout, because those are measurements, not budgets.
        if (prio >= Priority.Critical)
        {
            _critical[s] += cost;
            _spawnedThisWindow += cost;
            if (LiveInstances > _peakLive) _peakLive = LiveInstances;
            return true;
        }

        var (liveLimit, frameLimit) = Limits(prio, s);

        if (_live[s] + cost > liveLimit || _frame[s] + cost > frameLimit)
        {
            CountRefusal(s, prio);
            return false;
        }

        _live[s] += cost;
        _frame[s] += cost;
        _spawnedThisWindow += cost;
        if (LiveInstances > _peakLive) _peakLive = LiveInstances;
        return true;
    }

    /// <summary>
    /// Split a refusal into "new pressure" and "the same request again".
    ///
    /// StatusAura re-asks for a refused ring every frame the status is visible, so one saturated aura
    /// contributed sixty refusals a second and the counter stopped meaning anything: a single
    /// long-lived effect outweighed a genuine hundred-caller pile-up. The arbiter has no caller
    /// identity to key on (nobody passes one, and a retry is indistinguishable from a fresh request at
    /// the API), so it keys on the only thing it can observe: a (scope, priority) bucket that has
    /// stayed saturated across CONSECUTIVE frames is one run. The frame that opens a run counts as new
    /// pressure; every later frame of the same run counts as a retry. A full frame without a refusal
    /// in that bucket closes the run, so a burst that genuinely recurs still registers.
    /// </summary>
    private void CountRefusal(int scopeIndex, Priority prio)
    {
        var b = scopeIndex * PriorityCount + (int)prio;
        if (_lastRefuseFrame[b] < _frameIndex - 1) _refuseRunStart[b] = _frameIndex;
        _lastRefuseFrame[b] = _frameIndex;

        if (_refuseRunStart[b] == _frameIndex) _refusedNewThisWindow++;
        else _refusedRepeatThisWindow++;
    }

    private void ReleaseImpl(int cost, Scope scope, Priority prio)
    {
        var s = (int)scope;
        if (prio >= Priority.Critical)
        {
            _critical[s] -= cost;
            if (_critical[s] < 0) _critical[s] = 0;
            return;
        }
        _live[s] -= cost;
        if (_live[s] < 0) _live[s] = 0;
    }

    private void RequestImpl(Priority prio, Action spawn, Scope scope, int cost)
    {
        // Headroom probe for the COST ACTUALLY COMING, not for one instance.
        //
        // It used to ask whether a single slot was free. A caller deferring an eight-unit burst was
        // therefore told to go ahead with one slot left, reserved for real, was refused, and dropped
        // the burst — booking two refusals on the way. The queue exists so a spike arrives a frame
        // late instead of never, and probing with the wrong number is how it quietly did neither.
        // Both ceilings are tested, because a burst that clears the frame allowance and then fails
        // the live one is the same dropped burst.
        var s = (int)scope;
        var (liveLimit, frameLimit) = Limits(prio, s);
        if (_frame[s] + cost <= frameLimit && _live[s] + cost <= liveLimit) { spawn(); return; }

        if (_spill.Count >= SpillCap) _spill.Dequeue();   // drop oldest under sustained overload
        _spill.Enqueue(spawn);
        _spilledThisWindow++;
    }
}
