using Godot;
using System;
using System.Collections.Generic;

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
    /// NO CALLER YET, deliberately: the roots that warrant it are the swept attack's telegraph and
    /// strike, which are not wired into combat yet (Combat/Sweep exists but CombatWorld still uses
    /// the static path). Promoting an existing effect to Critical now would be cargo-cult — the
    /// class is here so the sweep lands on a budget that can already express "this may not be
    /// dropped", rather than discovering that at the worst moment.</summary>
    public enum Priority { Ambient = 0, BodyDetail = 1, EnemyTell = 2, PlayerTell = 3, Critical = 4 }

    /// <summary>Independent sub-budgets so one surface can't starve another (the D2 split).</summary>
    public enum Scope { Combat = 0, Crafting = 1, Screen = 2 }

    private const int ScopeCount = 3;

    // Per-scope ceilings (named constants, per project philosophy). Index by (int)Scope.
    private static readonly int[] SoftLive     = { 140, 80, 40 };
    private static readonly int[] HardLive     = { 220, 120, 60 };
    private static readonly int[] SoftPerFrame = {  40, 30, 16 };
    private static readonly int[] HardPerFrame = {  80, 50, 24 };

    private const int SpillCap = 96;      // max deferred spawns held before dropping oldest
    private const int DrainPerFrame = 12; // deferred spawns replayed per frame

    private static VfxBudget? _instance;

    private readonly int[] _live = new int[ScopeCount];
    private readonly int[] _frame = new int[ScopeCount];
    /// <summary>Never-refused traffic, tracked apart so it cannot consume anyone else's ceiling.</summary>
    private readonly int[] _critical = new int[ScopeCount];
    private readonly Queue<Action> _spill = new();

    // Diagnostics (exposed via Snapshot; printed on the [vfx] line when Verbose).
    private int _peakLive;
    private int _refusedThisWindow;
    private int _spilledThisWindow;
    private int _spawnedThisWindow;
    private double _diagTimer;

    /// <summary>Total instances currently alive across all scopes.</summary>
    public int LiveInstances => _live[0] + _live[1] + _live[2];

    /// <summary>Total reservations granted so far this frame across all scopes.</summary>
    public int SpawnedThisFrame => _frame[0] + _frame[1] + _frame[2];

    /// <summary>Set from the VFX_VERBOSE env var at startup; prints a periodic [vfx] diagnostic line.</summary>
    public bool Verbose { get; set; }

    public override void _EnterTree() => _instance = this;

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
        for (var s = 0; s < ScopeCount; s++) _frame[s] = 0;

        var drained = 0;
        while (drained < DrainPerFrame && _spill.Count > 0)
        {
            _spill.Dequeue()?.Invoke();
            drained++;
        }

        _diagTimer += delta;
        if (_diagTimer >= 2.0)
        {
            if (Verbose)
                GD.Print($"[vfx] live C/K/S={_live[0]}/{_live[1]}/{_live[2]} " +
                         $"crit={_critical[0]}/{_critical[1]}/{_critical[2]} peak={_peakLive} " +
                         $"spawned~{_spawnedThisWindow / _diagTimer:F0}/s refused={_refusedThisWindow} " +
                         $"spilled={_spilledThisWindow} queue={_spill.Count}");
            _peakLive = LiveInstances;
            _refusedThisWindow = _spilledThisWindow = _spawnedThisWindow = 0;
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
    /// Spike smoothing: if there's no frame headroom for <paramref name="prio"/> in
    /// <paramref name="scope"/>, defer <paramref name="spawn"/> to a later frame instead of dropping it
    /// (bounded queue; the spawn action does its own TryReserve/Release when it finally runs). Runs
    /// immediately when headroom exists.
    /// </summary>
    public static void RequestSpawn(Priority prio, Action spawn, Scope scope = Scope.Combat)
    {
        if (spawn == null) return;
        if (_instance == null) { spawn(); return; }
        _instance.RequestImpl(prio, spawn, scope);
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

    /// <summary>(totalLive, totalThisFrame, spillQueued) for a debug overlay / the VFX Lab HUD.</summary>
    public static (int live, int frame, int queued) Snapshot()
        => _instance == null ? (0, 0, 0) : (_instance.LiveInstances, _instance.SpawnedThisFrame, _instance._spill.Count);

    /// <summary>Per-scope live counts for a debug overlay.</summary>
    public static (int combat, int crafting, int screen) ScopeSnapshot()
        => _instance == null ? (0, 0, 0) : (_instance._live[0], _instance._live[1], _instance._live[2]);

    // ---- Implementation ------------------------------------------------------------------------

    private bool ReserveImpl(int cost, Priority prio, Scope scope)
    {
        if (cost < 1) cost = 1;
        var s = (int)scope;

        // Never refused — but accounted SEPARATELY, so it cannot starve the classes below it.
        // Counting Critical into the same _live total that everything else is tested against would
        // mean a burst of un-refusable tells silently pushed every aura and spark off the screen:
        // the fairness class would have become a denial-of-service on the rest of the frame.
        if (prio >= Priority.Critical)
        {
            _critical[s] += cost;
            _spawnedThisWindow += cost;
            return true;
        }

        // Player-facing tells get the hard ceiling and a doubled per-frame allowance; everything
        // below tightens: enemy tells at the soft ceiling, body/ambient at 3/4 of it.
        var liveLimit = prio >= Priority.PlayerTell ? HardLive[s]
                      : prio >= Priority.EnemyTell ? SoftLive[s]
                      : SoftLive[s] * 3 / 4;
        var frameLimit = prio >= Priority.PlayerTell ? HardPerFrame[s] : SoftPerFrame[s];

        if (_live[s] + cost > liveLimit || _frame[s] + cost > frameLimit)
        {
            _refusedThisWindow++;
            return false;
        }

        _live[s] += cost;
        _frame[s] += cost;
        _spawnedThisWindow += cost;
        if (LiveInstances > _peakLive) _peakLive = LiveInstances;
        return true;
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

    private void RequestImpl(Priority prio, Action spawn, Scope scope)
    {
        // Cheap headroom probe (does not reserve — the spawn action reserves for real when it runs).
        var s = (int)scope;
        var frameLimit = prio >= Priority.PlayerTell ? HardPerFrame[s] : SoftPerFrame[s];
        if (_frame[s] < frameLimit) { spawn(); return; }

        if (_spill.Count >= SpillCap) _spill.Dequeue();   // drop oldest under sustained overload
        _spill.Enqueue(spawn);
        _spilledThisWindow++;
    }
}
