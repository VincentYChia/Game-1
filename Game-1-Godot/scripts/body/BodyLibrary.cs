using System.Collections;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Game1.Core.Combat;
using Game1.Core.Data;
using Godot;

namespace Game1.Godot;

// Engine-bound (spec 10, wave 2): it owns ArrayMesh / Skin assets and creates CreatureBody nodes, so it is NOT
// linked into either test project. It is the one place a body build is timed (wave-1 API decision 13: the
// engine-free mesher reads no clock, whoever calls it fills BodyMeshStats.BuildMs); that clock is diagnostic
// only and reaches no recipe, mesh or hash.
//
// Threading. The expensive half of a body (resolve, three mesher builds, the rig) is engine-free and runs on the
// worker pool: pump threads take species off one queue, and the mesher fans each build out over the thread pool
// at spec 8's 8 threads. One species at a time leaves most of a 20-core machine idle (the mesher's emission and
// assembly are sequential), so a machine with 16 or more cores builds two species side by side. Measured on the
// three probe species on a quiet machine, 12 builds took 1.21 s serially and 0.78 s two at a time; 16 species
// built serially would miss spec 8's 1.2 s boot. The price is that an in-game [body] line times a build that
// shares the machine (and, for the first species, the JIT); the isolated, warmed number spec 8 gates on is the
// headless probe's.
//
// The engine half (ArrayMesh, Skin) is created on the MAIN thread, lazily, by the first TryGetAsset or GetOrBuild
// that needs it. Godot 4.4's thread-safety page allows building a resource on a thread and handing it over, but
// AddSurfaceFromArrays hands every surface to the RenderingServer, and whether that call is safe off the main
// thread depends on the project's rendering thread model, which nothing here can check. The materials are not the
// reason: BodyShaders locks its lazy creation and Init's Configure builds all six on the main thread first. The
// main-thread conversion costs one copy of the arrays and one AddSurfaceFromArrays per surface, once per species.
//
// The disk cache (spec 10, W6b). Spec 10 builds it only if the boot build exceeds 1.5 s, and it does: on a fully
// Release stack (optimised game assemblies and the Release GodotSharp), the 16 shipped species read
// "[body] built 16 species in 4580 / 4756 / 4700 ms" over three headless boots, against 5405 ms on the stock Debug
// stack. The build itself is not the slow part. The cold JIT and a world build running beside it are, and no
// optimisation of the mesher removes those. So a species whose exact build is already on disk is read back instead
// of meshed. With every species cached, the same Release boot reads 872 / 869 ms. Each file loads in 2 to 9 ms;
// the rest of that time is the resolves, the rigs and their JIT. The Debug stack reads 838 ms alone and 1.7 s with
// three game processes booting at once. The file is user://body_cache/<EnemyId>_<recipeHash>_<MesherVersion>_<configHash>.bin (DiskCache
// below), and the key holds every input that decides the three LOD arrays:
//   * recipeHash: the resolved recipe, i.e. the species row, its plan, its modules, the visual rows (spec 2.2).
//   * MesherVersion: the mesher's declared output version (spec 2.2).
//   * configHash: every config block except the two that only reach the mesh through the recipe (Species, Plans),
//     plus the identity of the compiled code (the module version ids of Game1.Godot, Game1.Core and GodotSharp).
//     The config half is required. Earlier gates proved that a mesher config edit changes the mesh without
//     changing the recipe hash or MesherVersion (owner decision 13). The code half closes the same trap for code: a
//     mesher edit that forgets to bump MesherVersion would otherwise be served stale meshes, silently. Builds are
//     deterministic, so the ids change only when the compiled code does.
// A file is trusted only once all of these hold: its header repeats the key, a SHA-256 over the payload matches,
// every index is in range, and each LOD's mesh hash (spec 4.4, recomputed on the decoded arrays) equals the hash
// recorded when it was built. Anything less is reported, deleted and rebuilt, never used. The rig is not cached:
// it is rebuilt from the cached LOD0 rest geometry exactly as a fresh build builds it, so nothing the pose solver
// reads can come from a stale file. BODY_CACHE=0 turns the cache off, for an in-engine reading of the real build.

/// <summary>
/// The per-process body cache (spec 7.0): the loaded config, one recipe per EnemyId, one <see cref="BodyAsset"/>
/// per species built on the worker pool, and the factory for per-instance <see cref="CreatureBody"/> nodes.
/// </summary>
public static class BodyLibrary
{
    // Decision 20 of the W2.0 review: Warning is never null while Available is false, before Init included.
    private const string NotInitialisedWarning = "[body] BodyLibrary.Init has not run; no creature-body config is loaded";
    private const string NotInitialisedMiss = "body library not initialised (BodyLibrary.Init has not run)";

    // One generation per Init (7.0: "a second call replaces the config and clears every cache"). Every cache
    // lives in the generation, and every job carries the generation it was queued in, so a build still running
    // when Init swaps the config finishes into a generation nobody reads: no body ever gets an asset built from
    // one config with a rig or solver config from another.
    private static volatile State _state = new(false, null, NotInitialisedWarning, null);

    // The pumps drain one queue (see the file comment for why there are at most two).
    private static readonly object QueueGate = new();
    private static readonly Queue<(State St, Slot Slot)> Pending = new();
    private static int _pumps;

    // Spec 8's measurement is 8 threads; a smaller machine gets what it has. The mesh is bit-identical at any
    // thread count (4.4), so this changes only the time.
    private static readonly int MesherThreads = Math.Min(8, System.Environment.ProcessorCount);
    private static readonly ParallelOptions Par = new() { MaxDegreeOfParallelism = MesherThreads };
    private static readonly int MaxPumps = Math.Clamp(System.Environment.ProcessorCount / 8, 1, 2);

    private static readonly Lazy<BodyConfig> StandIn = new(MakeStandIn, LazyThreadSafetyMode.ExecutionAndPublication);

    // One resolve at a time, process-wide. The resolver reads the shared config, including the raw JsonObject
    // patches of "set" blocks (BodyConfig.PatchBone / PatchPart read them at resolve time, wave-1 decision 11),
    // and a parsed JsonObject builds its property table lazily on first read with no lock: two threads reading
    // one patch for the first time can throw inside the resolver, which it would turn into a MISS that depends
    // on thread timing. A resolve is a few milliseconds once per species, so serialising it costs nothing
    // measurable; the mesher and the rig read only plain config fields and still run side by side.
    private static readonly object ResolveGate = new();

    /// <summary>
    /// Takes <c>BodyConfig.Load(...)</c>'s result as it stands (7.1: CombatWorld.Build passes
    /// <c>BodyConfig.Load(root)</c>; BodyLab passes the overload with the probe fixtures, 9.2) and the shared
    /// visual rows the resolver reads. Also configures <see cref="BodyShaders"/>. A second call replaces the
    /// config and clears every cache.
    /// <para>
    /// Init itself pushes the load warning and every notice (GD.PushWarning), once per call: 7.1's "(push warning
    /// and notices)" sits in CombatWorld's row, but BodyLab and BODY_DUMP init too, and one printer means neither
    /// caller re-prints nor forgets them.
    /// </para>
    /// </summary>
    public static void Init((BodyConfig? Cfg, string? Warning, IReadOnlyList<string> Notices) load, VisualRows rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var cfg = load.Cfg;
        // The loader always names a reason when it returns no config; if it ever does not, F12's
        // "bodies unavailable: <warning>" (7.3) must still say something true.
        var warning = load.Warning ?? (cfg is null ? "[body] creature-body config unavailable (the loader gave no reason)" : null);
        // Shaders first: if configuring them fails, Init fails with the previous generation still intact
        // rather than half-swapped.
        BodyShaders.Configure(cfg);
        // The cache is opened here, on the caller's (main) thread, for two reasons. user:// can only be resolved
        // through ProjectSettings, which the workers must not touch. And the config hash must be taken before
        // any resolve can read the config: a hash taken later, by whichever job got there first, could depend
        // on that timing, and then two processes would never agree on a key.
        var cache = cfg is null ? null : DiskCache.Open(cfg);
        _state = new State(true, cfg, warning, rows, cache);
        if (warning is not null) GD.PushWarning(warning);
        // 2.3: "each distinct notice exactly once".
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var n in load.Notices ?? Array.Empty<string>())
            if (n is not null && seen.Add(n)) GD.PushWarning(n);
    }

    /// <summary>
    /// The body disk cache's config hash of <paramref name="cfg"/> (fact 55): every config block but Species and Plans,
    /// plus the identity of the compiled code. The people disk cache keys its files by it too (people spec 5.5, W2b),
    /// because a people piece is meshed by the same mesher under the same config, so an edit that must miss the body
    /// cache must miss the people cache as well. A forwarder, because the hash lives in the private DiskCache and one
    /// copy of it is the point: a second hash could forget a block the first one covers. It takes the resolver's gate,
    /// as DiskCache.Open does: the hash walks the raw JsonObject patches a body resolve on a pump thread may be reading
    /// for the first time (see ResolveGate), and two readers of a fresh JsonObject can throw.
    /// </summary>
    internal static ulong ConfigHash(BodyConfig cfg)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        lock (ResolveGate) return DiskCache.ConfigHash(cfg);
    }

    /// <summary>The config loaded (7.0). False forces the Sprite arm and gives art-less enemies the MISS body (7.3, D20).
    /// False before the first Init.</summary>
    public static bool Available => _state.Cfg is not null;

    /// <summary>The load warning, printed by F12 as "bodies unavailable: &lt;warning&gt;" (7.3). Non-null whenever
    /// <see cref="Available"/> is false, including before the first Init (a fixed "not initialised" text), so
    /// that line never prints an empty reason.</summary>
    public static string? Warning
    {
        get
        {
            var st = _state;
            return st.Cfg is null ? st.Warning ?? NotInitialisedWarning : st.Warning;
        }
    }

    /// <summary>
    /// The loaded config, or null when it failed to load. Not in 7.0's block: BODY_DUMP (9.3) and BodyLab (9.2)
    /// read config values (verbs, the LOD ladder, caps) and must see the same object the assets were built
    /// from, not a second load.
    /// </summary>
    public static BodyConfig? Config => _state.Cfg;

    /// <summary>Resolves and builds every LOD of each definition on the worker pool (7.0, 8: boot ≤ 1.2 s
    /// overlapping the world build) and prints the per-build and "[body] built N species in N ms" lines (8).</summary>
    public static void Prewarm(IEnumerable<EnemyDefinition> defs)
    {
        if (defs is null) return;
        var st = _state;
        // Read the caller's collection here, on the caller's thread: CombatWorld hands over the enemy database's
        // live Values, which nothing may enumerate from a worker while the main thread can still add to it.
        var batch = new Batch(Stopwatch.StartNew());
        var mine = new List<Slot>();
        foreach (var def in defs)
        {
            if (def is null) continue;
            var (slot, created) = Request(st, def, batch);
            if (created) mine.Add(slot);
        }
        // "built N species" counts the species this call started; one already requested (by an earlier
        // Prewarm, Create or GetOrBuild) is that request's build and is not counted twice.
        batch.Total = batch.Remaining = mine.Count;
        if (mine.Count == 0)
        {
            GD.Print("[body] built 0 species in 0 ms");
            return;
        }
        foreach (var slot in mine) Enqueue(st, slot);
    }

    /// <summary>Cached by EnemyId; a MISS recipe on any failure (D19); never throws (7.0).</summary>
    public static BodyRecipe Resolve(EnemyDefinition def)
    {
        // A null definition names no EnemyId to cache or key a MISS by; it is a caller defect, not a resolve
        // failure, and the parameter is non-nullable.
        ArgumentNullException.ThrowIfNull(def);
        return ResolveIn(_state, def);
    }

    /// <summary>
    /// A new per-instance body, never null, not yet Ready (7.0): its asset may still be building on the worker
    /// pool, and <see cref="CreatureBody.TryFinishAttach"/> attaches it once it is (D43). The caller adds the
    /// node under the enemy's root at an identity transform (7.1).
    /// <para>
    /// Create REQUESTS the species' build on the worker pool when neither <see cref="Prewarm"/> nor
    /// <see cref="GetOrBuild"/> has: ProvingGround's synthetic <c>proving_&lt;category&gt;</c> markers (7.2), the
    /// ATTACKFX probe definition and any definition built in code are not in the enemy database Prewarm walks,
    /// and a body whose build nobody requested would never become Ready.
    /// </para>
    /// </summary>
    public static CreatureBody Create(EnemyDefinition def, SpawnReason reason, float phaseSeed)
    {
        ArgumentNullException.ThrowIfNull(def);
        var st = _state;
        var recipe = ResolveIn(st, def);
        var (slot, created) = Request(st, def, null);
        if (created) Enqueue(st, slot);
        return new CreatureBody(recipe, reason, phaseSeed);
    }

    /// <summary>The built asset for an EnemyId, false while it is still building or was never requested. A MISS
    /// recipe's EnemyId maps to a MISS asset (3.8), so a body always finds one once it is built.</summary>
    public static bool TryGetAsset(string enemyId, [MaybeNullWhen(false)] out BodyAsset asset)
    {
        asset = null;
        if (enemyId is null) return false;
        var st = _state;
        Slot? slot;
        lock (st)
        {
            if (!st.Slots.TryGetValue(enemyId, out slot)) return false;
            if (slot.Asset is { } built) { asset = built; return true; }
        }
        // The worker's half is done; the engine half is made here, on the main thread only (file comment). A
        // caller off the main thread sees "still building" rather than handing surfaces to the RenderingServer
        // from a thread the project's thread model may not allow.
        if (!slot.Build.IsValueCreated || !OnMainThread()) return false;
        asset = Materialise(st, slot);
        return true;
    }

    /// <summary>
    /// The asset for a definition now: resolved and built on the calling thread, or awaited if a prewarm job is
    /// already building it; cached exactly as a prewarm build; a MISS asset on any failure, never throws. Not in
    /// 7.0's block: BODY_DUMP "builds and instantiates every body" in one pass (9.3) and BodyLab captures a set
    /// it chose itself (9.2), and neither can wait on a pool it did not start.
    /// </summary>
    public static BodyAsset GetOrBuild(EnemyDefinition def)
    {
        ArgumentNullException.ThrowIfNull(def);
        var st = _state;
        try
        {
            // Not enqueued: this thread builds it. Lazy's ExecutionAndPublication makes the two cases one call:
            // a job the pump has not reached is built right here (and the pump later finds it done), and a job
            // the pump is building is waited for. The meshes are made on this thread too; both callers (BodyLab,
            // BODY_DUMP) are on the main thread, where TryGetAsset also makes them.
            var (slot, _) = Request(st, def, null);
            _ = slot.Build.Value;
            return Materialise(st, slot);
        }
        catch (Exception e)
        {
            // Build and Materialise already turn every failure they know into a MISS; reaching here is a defect
            // in that net. The MISS is built from C# alone (D19, D20), so the one thing left that can throw is
            // the engine itself, and that is allowed to surface.
            var miss = BodyResolver.Miss($"library: {e.GetType().Name}: {e.Message}", def);
            WarnMiss(st, miss);
            return ToAsset(MissProduct(miss, st.Cfg));
        }
    }

    private static BodyRecipe ResolveIn(State st, EnemyDefinition def)
    {
        var id = def.EnemyId;
        lock (st)
            if (st.Recipes.TryGetValue(id, out var cached)) return cached;

        BodyRecipe fresh;
        if (!st.Initialized)
            fresh = BodyResolver.Miss(NotInitialisedMiss, def);
        else
        {
            try
            {
                lock (ResolveGate) fresh = BodyResolver.Resolve(def, st.Cfg, st.Rows!);
            }
            catch (Exception e)
            {
                // The resolver catches its own layers (D19); this is the library's promise (7.0: never throws)
                // not depending on that.
                fresh = BodyResolver.Miss($"resolver: {e.GetType().Name}: {e.Message}", def);
            }
        }

        // Two threads may resolve one id at once (Create on the main thread, the pump on its own); the first
        // stored recipe wins and both callers return that same object, so a body and its asset always share
        // one recipe instance.
        lock (st)
        {
            if (st.Recipes.TryGetValue(id, out var raced)) return raced;
            st.Recipes[id] = fresh;
        }
        if (fresh.IsMiss) WarnMiss(st, fresh);
        return fresh;
    }

    /// <summary>
    /// The slot's factory, total. Make already turns every resolver, mesher and rig exception into a MISS (D19);
    /// this catches what is left (its own printing, a defect in that net). A Lazy whose factory throws caches the
    /// exception and never reports IsValueCreated, so TryGetAsset would answer "still building" for that id
    /// forever and its body would never become Ready (D43), while GetOrBuild handed out a MISS: two answers for
    /// one id. The fallback is the MISS product, built from C# alone (3.8).
    /// </summary>
    private static Product MakeOrMiss(State st, EnemyDefinition def)
    {
        try
        {
            return Make(st, def);
        }
        catch (Exception e)
        {
            var miss = BodyResolver.Miss($"library: {e.GetType().Name}: {e.Message}", def);
            var p = MissProduct(miss, st.Cfg);
            p.Failure = miss.MissReason;
            lock (st) st.Recipes[def.EnemyId] = miss;
            WarnMiss(st, miss);
            return p;
        }
    }

    /// <summary>The build proper: resolve, build, record a build failure as the id's recipe, print.</summary>
    private static Product Make(State st, EnemyDefinition def)
    {
        var recipe = ResolveIn(st, def);
        var p = BuildProduct(def, recipe, st.Cfg, st.Cache);
        if (p.CacheWarning is not null && ReferenceEquals(st, _state)) GD.PushWarning(p.CacheWarning);
        if (p.Failure is not null)
        {
            // D19: an exception in the mesher or the rig is a MISS. The cache takes the MISS recipe so every later
            // Resolve and Create agrees with the asset this id now has.
            lock (st) st.Recipes[def.EnemyId] = p.Recipe;
            WarnMiss(st, p.Recipe);
        }
        if (ReferenceEquals(st, _state))
        {
            GD.Print(BuildLine(p));
            foreach (var n in p.Notices) GD.Print($"[bodynotice] {n}");
        }
        return p;
    }

    /// <summary>
    /// Everything but the engine resources, from a resolved recipe (engine-free: no GD, no Node, no resource;
    /// it is what the worker runs). A mesher or rig exception becomes the MISS product with
    /// <see cref="Product.Failure"/> set (D19), so this never throws for a recipe the resolver produced.
    /// </summary>
    private static Product BuildProduct(EnemyDefinition def, BodyRecipe recipe, BodyConfig? cfg, DiskCache? cache)
    {
        if (!recipe.IsMiss && cfg is not null)
        {
            try
            {
                // A cached build stands in for the three mesher calls and nothing else: the arrays, their stats
                // (with the build times measured when they were built, so every reader of BuildMs still sees a
                // real build cost) and the original total. The cache reports why it refused a file.
                string? cacheWarning = null;
                var hit = cache?.TryLoad(recipe, out cacheWarning);
                BodyArrays[] arrays;
                BodyMeshStats[] stats;
                double total;
                if (hit is not null)
                {
                    arrays = hit.Arrays;
                    stats = hit.Stats;
                    total = hit.BuildMs;
                }
                else
                {
                    arrays = new BodyArrays[3];
                    stats = new BodyMeshStats[3];
                    total = 0.0;
                    for (var lod = 0; lod < 3; lod++)
                    {
                        var sw = Stopwatch.StartNew();
                        arrays[lod] = BodyMesher.Build(recipe, cfg, lod, Par);
                        var ms = sw.Elapsed.TotalMilliseconds;
                        total += ms;
                        stats[lod] = arrays[lod].Stats with { BuildMs = (float)ms };
                    }
                }
                // 5.1: the rig takes the LOD0 build's rest geometry; it throws over the 48-joint budget, which
                // is a MISS for an authored row (the resolver thins derived rows before this). A cache hit
                // rebuilds it here too, from the same rest geometry, so the rig never comes from a file.
                var rig = BodyRig.Build(recipe, arrays[0].Rest, cfg);
                var notices = new List<string>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                // Every LOD's notices: LOD1 and LOD2 have no budget loop, so their over-budget notice exists
                // only on their own build (3.1, 8).
                foreach (var n in stats.SelectMany(s => s.Notices).Concat(rig.Notices))
                    if (seen.Add(n)) notices.Add(n);
                // Stored only after the rig accepted the arrays: a build that ends as a MISS is never written,
                // so the cache can only ever hand back arrays that once made a working body.
                var note = hit is not null ? hit.Note : cache?.Store(recipe, arrays, stats, total);
                return new Product
                {
                    Recipe = recipe, Rig = rig, Config = cfg, Arrays = arrays, Stats = stats, Ms = total,
                    Notices = notices, CacheNote = note, CacheWarning = cacheWarning,
                };
            }
            catch (Exception e)
            {
                var failure = $"build: {e.GetType().Name}: {e.Message}";
                var miss = MissProduct(BodyResolver.Miss(failure, def), cfg);
                miss.Failure = failure;
                return miss;
            }
        }
        // A non-MISS recipe with no config cannot come from the resolver (its gate MISSes first); treat it as
        // the MISS it would have been rather than meshing without a config.
        return MissProduct(recipe.IsMiss ? recipe : BodyResolver.Miss("body config unavailable", def), cfg);
    }

    /// <summary>
    /// The MISS product (3.8): BodyMissMesh in all three LOD slots and a root-only rig. Under a loaded config the
    /// rig and every solver of this asset run on that config; with none (D20) they run on the stand-in.
    /// </summary>
    private static Product MissProduct(BodyRecipe miss, BodyConfig? cfg)
    {
        var sw = Stopwatch.StartNew();
        var arrays = BodyMissMesh.Build(miss.VisualSize);
        var runCfg = cfg ?? StandIn.Value;
        var rig = BodyRig.Build(miss, arrays.Rest, runCfg);
        var ms = sw.Elapsed.TotalMilliseconds;
        var s = arrays.Stats with { BuildMs = (float)ms };
        return new Product
        {
            Recipe = miss, Rig = rig, Config = runCfg, Arrays = [arrays, arrays, arrays], Stats = [s, s, s], Ms = ms,
            Notices = rig.Notices.Distinct(StringComparer.Ordinal).ToList(),
        };
    }

    /// <summary>
    /// The config a MISS asset runs on when none loaded (open issue A of the W2.0 API; D20). A fresh BodyConfig
    /// has every number at 0 (wave-1 decision 9), which would make the solver's LOD ladder 0/0/0 and hide the
    /// marker at any camera distance above 0: an invisible enemy that still attacks, the failure D27 and D43
    /// exist to prevent. So the ladder is +infinity at every rung and BossScale is 1 (LodThresholds multiplies
    /// A0Tiles by BossScale when VS >= 3, and 0 * infinity is NaN), and the marker is A0 at every finite
    /// distance. Everything else stays 0 on purpose: the spawn materialize floors at 1e-4 s (it appears at
    /// once), the Shrink death is instant, the Wobble idle is still, and a scaleClamp of [0, 0] is "no clamp"
    /// to the solver (hi <= lo), not a squash to nothing. Used only with no config; a MISS under a loaded
    /// config runs on that config.
    /// </summary>
    private static BodyConfig MakeStandIn()
    {
        var c = new BodyConfig();
        c.Animation.Lod = new BodyConfig.LodParams
        {
            A0Tiles = float.PositiveInfinity, A1Tiles = float.PositiveInfinity, A2Tiles = float.PositiveInfinity,
            BossScale = 1f, Hysteresis = 0f, A1Every = 1, A2Every = 1,
        };
        return c;
    }

    /// <summary>
    /// Spec 8's build line, field for field: <c>[body] golem_stone plan=biped/heavy route=species lod0
    /// 9.4k/18.6k v/t (grid 72) lod1 3.1k lod2 1.0k parts mass17/detail24 joints15 build 84.2ms hash=… apex
    /// 1.21VS reach 1.52hb crouch 0.060 stance 0.75 clamps none rim 0.30</c>. Two additions only where the
    /// printed example has nothing to say: a species with Flame parts adds <c>/flame&lt;n&gt;</c> after its detail
    /// count (the mesher counts Flame parts apart from detail, D37, and a line that dropped them would hide an
    /// aura), and a MISS adds <c>MISS &lt;reason&gt;</c> (D19: loud by construction). "build" is the three LOD
    /// builds, as spec 8 times it; hash is the recipe hash; rim is the one LOD0's build used (the rig's).
    /// </summary>
    private static string BuildLine(Product p)
    {
        static string K(int n) => (n / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + "k";
        static string N(double v, string f) => v.ToString(f, CultureInfo.InvariantCulture);
        var r = p.Recipe;
        var s0 = p.Stats[0];
        var rig = p.Rig;
        var capReach = p.Config.Caps.ReachHurtbox;
        var over = capReach > 0f && s0.ReachHb > capReach ? " OVER" : "";
        var clamps = s0.Clamps.Count == 0 ? "none" : string.Join(";", s0.Clamps);
        var flame = s0.FlameParts > 0 ? $"/flame{s0.FlameParts}" : "";
        var crouch = rig.LegLength > 0f ? rig.Crouch / rig.LegLength : 0f;
        var line = $"[body] {r.EnemyId} plan={r.Plan}/{r.Stance} route={r.Route} lod0 {K(s0.Verts)}/{K(s0.Tris)} v/t (grid {s0.Grid}) " +
                   $"lod1 {K(p.Stats[1].Verts)} lod2 {K(p.Stats[2].Verts)} parts mass{s0.MassParts}/detail{s0.DetailParts}{flame} " +
                   $"joints{s0.Joints} build {N(p.Ms, "0.0")}ms hash={r.Hash:x16} apex {N(s0.ApexVS, "0.00")}VS " +
                   $"reach {N(s0.ReachHb, "0.00")}hb{over} crouch {N(crouch, "0.000")} stance {N(rig.StanceStrain, "0.00")}" +
                   $"{(rig.CrouchFound ? "" : " NOSLACK")} clamps {clamps} rim {N(rig.Rest.Rim, "0.00")}";
        // The cache's word comes last, so every field spec 8 names keeps its place: " cache=hit mesh=<lod0>/<lod1>/
        // <lod2> load <ms>ms" (build is then the time measured when the arrays were built) or " cache=new mesh=..."
        // (built now and written). The mesh hashes are spec 4.4's, the ones the headless probe prints as
        // [bodyhash], so a hit can be checked against a fresh build from the log alone.
        line += p.CacheNote ?? "";
        return r.IsMiss ? $"{line} MISS {r.MissReason}" : line;
    }

    private static BodyAsset Materialise(State st, Slot slot)
    {
        lock (st)
            if (slot.Asset is { } done) return done;
        var p = slot.Build.Value;
        BodyAsset asset;
        try
        {
            asset = ToAsset(p);
        }
        catch (Exception e)
        {
            // D19: a failure turning arrays into resources (a layout the conversion rejects) is still a MISS,
            // never a body that stays not-Ready forever.
            var miss = BodyResolver.Miss($"assets: {e.GetType().Name}: {e.Message}", slot.Def);
            lock (st) st.Recipes[slot.Id] = miss;
            WarnMiss(st, miss);
            asset = ToAsset(MissProduct(miss, st.Cfg));
        }
        lock (st)
        {
            slot.Asset ??= asset;
            // The engine holds its own copy of every vertex now, so the managed arrays (spec 8: about 0.7 MB a
            // species) have no reader left.
            p.Arrays = null;
            return slot.Asset;
        }
    }

    private static BodyAsset ToAsset(Product p)
    {
        var a = p.Arrays ?? throw new InvalidOperationException($"[body] {p.Recipe.EnemyId}: arrays already released");
        ArrayMesh[] lods;
        if (p.Recipe.IsMiss)
        {
            var one = BodyAssets.ToArrayMesh(a[0], miss: true);
            lods = [one, one, one];
        }
        else
        {
            lods = [BodyAssets.ToArrayMesh(a[0]), BodyAssets.ToArrayMesh(a[1]), BodyAssets.ToArrayMesh(a[2])];
        }
        return new BodyAsset
        {
            Recipe = p.Recipe, Rig = p.Rig, Lods = lods, Skin = BodyAssets.ToSkin(p.Rig), Stats = p.Stats,
            Config = p.Config,
        };
    }

    private static bool OnMainThread() => OS.GetThreadCallerId() == OS.GetMainThreadId();

    private static (Slot Slot, bool Created) Request(State st, EnemyDefinition def, Batch? batch)
    {
        lock (st)
        {
            if (st.Slots.TryGetValue(def.EnemyId, out var have)) return (have, false);
            var slot = new Slot(def, batch, new Lazy<Product>(() => MakeOrMiss(st, def), LazyThreadSafetyMode.ExecutionAndPublication));
            st.Slots[def.EnemyId] = slot;
            return (slot, true);
        }
    }

    private static void Enqueue(State st, Slot slot)
    {
        lock (QueueGate)
        {
            Pending.Enqueue((st, slot));
            if (_pumps >= MaxPumps) return;
            _pumps++;
        }
        // A dedicated background thread (LongRunning): the pump blocks for whole builds, and a pool thread held
        // that long is one fewer for the mesher's own Parallel.For. Background, so it never holds the game open.
        Task.Factory.StartNew(Pump, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    private static void Pump()
    {
        while (true)
        {
            (State St, Slot Slot) item;
            lock (QueueGate)
            {
                if (Pending.Count == 0) { _pumps--; return; }
                item = Pending.Dequeue();
            }
            // A job queued before the latest Init belongs to a config nobody reads any more.
            if (!ReferenceEquals(item.St, _state)) continue;
            Exception? failed = null;
            try { _ = item.Slot.Build.Value; }
            catch (Exception e) { failed = e; }
            // MakeOrMiss is total unless the MISS fallback itself throws; this is the net under that net. A pump
            // that died here would leave its count taken and every species queued behind this one never built (a
            // body that never becomes Ready, D43), so it reports and carries on. The species is counted either
            // way, so one failure cannot swallow its batch's "built N species" line (8).
            try
            {
                if (failed is not null) GD.PushError($"[body] build of '{item.Slot.Id}' failed outside the MISS path: {failed}");
                item.Slot.Batch?.Done(item.St);
            }
            catch (Exception) { }
        }
    }

    private static void WarnMiss(State st, BodyRecipe miss)
    {
        // D19: "one deduplicated warning is logged". Deduplicated by reason: with the config missing every
        // art-less species MISSes for the same reason, and one line says it; a reason that names its row
        // (a bad species row, a failed build) is its own line. The [body] build line lists every MISS id.
        //
        // With NO config the one line is Init's load warning, and this one stays silent. D20 and 12.1 B ask a
        // renamed or broken creature-bodies.json for exactly one warning, and the load warning already names
        // the cause and the consequence ("every art-less enemy draws the MISS body"). Without this, Prewarm's
        // MISS resolve of the first species added a second line saying the same thing ("MISS body for
        // 'wolf_grey': body config unavailable"). Every MISS under a missing config has that one reason
        // (BodyResolver answers "body config unavailable" before reading anything), so nothing else is
        // silenced. A MISS under a LOADED config is a row or build failure and still warns (D19).
        if (st.Cfg is null) return;
        var reason = miss.MissReason ?? "";
        lock (st)
            if (!st.MissWarned.Add(reason)) return;
        if (ReferenceEquals(st, _state))
            GD.PushWarning($"[body] MISS body for '{miss.EnemyId}': {reason}");
    }

    private sealed class State(bool initialized, BodyConfig? cfg, string? warning, VisualRows? rows, DiskCache? cache = null)
    {
        public readonly bool Initialized = initialized;
        public readonly BodyConfig? Cfg = cfg;
        public readonly string? Warning = warning;
        public readonly VisualRows? Rows = rows;
        /// <summary>The disk cache for this config, or null (no config, BODY_CACHE=0, or it could not open).
        /// Per generation, because its key holds this config's hash.</summary>
        public readonly DiskCache? Cache = cache;
        public readonly Dictionary<string, BodyRecipe> Recipes = new(StringComparer.Ordinal);
        public readonly Dictionary<string, Slot> Slots = new(StringComparer.Ordinal);
        public readonly HashSet<string> MissWarned = new(StringComparer.Ordinal);
    }

    /// <summary>One species: its build (run once, by the pump or by GetOrBuild's caller) and, once the main
    /// thread has made it, its asset.</summary>
    private sealed class Slot(EnemyDefinition def, Batch? batch, Lazy<Product> build)
    {
        public readonly EnemyDefinition Def = def;
        public readonly string Id = def.EnemyId;
        public readonly Batch? Batch = batch;
        public readonly Lazy<Product> Build = build;
        public BodyAsset? Asset;
    }

    /// <summary>The engine-free result of one species build.</summary>
    private sealed class Product
    {
        public required BodyRecipe Recipe;
        public required BodyRig Rig;
        public required BodyConfig Config;
        /// <summary>LOD0..2 (a MISS holds its one build three times); released once the meshes exist.</summary>
        public BodyArrays[]? Arrays;
        public required BodyMeshStats[] Stats;
        /// <summary>The three LOD builds, ms (spec 8's "build").</summary>
        public required double Ms;
        public required List<string> Notices;
        /// <summary>Why a recipe that resolved became a MISS in the build (mesher or rig), else null.</summary>
        public string? Failure;
        /// <summary>The disk cache's suffix for the build line (hit or new, with the mesh hashes), else null.</summary>
        public string? CacheNote;
        /// <summary>A cache file this build refused (corrupt, truncated, another key), pushed as a warning.</summary>
        public string? CacheWarning;
    }

    /// <summary>One Prewarm call's species, for its "[body] built N species in N ms" line (8).</summary>
    private sealed class Batch(Stopwatch sw)
    {
        public int Total, Remaining;

        public void Done(State st)
        {
            if (Interlocked.Decrement(ref Remaining) != 0) return;
            if (!ReferenceEquals(st, _state)) return;
            GD.Print($"[body] built {Total} species in {sw.Elapsed.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture)} ms");
        }
    }

    /// <summary>
    /// The on-disk copy of finished builds (spec 10, W6b; see the file comment for why it exists and what its key
    /// holds). One file per species and key: the header (magic, format, byte order, the key in full, the payload
    /// length and its SHA-256), then for each LOD its arrays, its stats, its rest geometry and its spec 4.4 mesh
    /// hash, then the original three-LOD build time. Every method is total: a cache that cannot read, write or
    /// trust a file reports it and the species is built, exactly as with no cache at all.
    /// </summary>
    private sealed class DiskCache
    {
        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("G1BODYC1");
        private const int Format = 1;
        private const int ByteOrderMark = 0x01020304;
        // About 1.6 MB per shipped species; a file far past that is not one this code wrote.
        private const long MaxFileBytes = 64L << 20;

        private readonly string _dir;
        private readonly ulong _configHash;

        private DiskCache(string dir, ulong configHash)
        {
            _dir = dir;
            _configHash = configHash;
        }

        /// <summary>The run's cache, or null when it is off (BODY_CACHE=0) or cannot work here; says which.
        /// Main thread only (user:// and the pre-resolve config hash, see Init).</summary>
        public static DiskCache? Open(BodyConfig cfg)
        {
            if (System.Environment.GetEnvironmentVariable("BODY_CACHE") == "0")
            {
                GD.Print("[body] disk cache off (BODY_CACHE=0)");
                return null;
            }
            // The arrays are stored as their in-memory image. That is portable between machines that lay them out
            // alike, which is every target this game ships on (little-endian, a 12-byte Vector3, a 16-byte Color).
            // A machine that differs gets no cache. A misread file would also fail the mesh-hash check below, but
            // it would then be rebuilt on every boot.
            if (!BitConverter.IsLittleEndian || Unsafe.SizeOf<Vector3>() != 12 || Unsafe.SizeOf<Color>() != 16)
            {
                GD.PushWarning("[body] disk cache off: this machine's vector layout is not the one the cache stores");
                return null;
            }
            try
            {
                var sw = Stopwatch.StartNew();
                var dir = ProjectSettings.GlobalizePath("user://body_cache");
                Directory.CreateDirectory(dir);
                ulong h;
                // The resolver reads the same config objects, including raw JsonObject patches that build their
                // property tables lazily and without a lock (see ResolveGate). A job left over from the previous
                // Init could still be resolving, so the hash takes the resolver's gate.
                lock (ResolveGate) h = ConfigHash(cfg);
                GD.Print($"[body] disk cache {dir} configHash={h:x16} " +
                         $"({sw.Elapsed.TotalMilliseconds.ToString("0.0", CultureInfo.InvariantCulture)} ms to open)");
                return new DiskCache(dir, h);
            }
            catch (Exception e)
            {
                GD.PushWarning($"[body] disk cache off: {e.GetType().Name}: {e.Message}");
                return null;
            }
        }

        /// <summary>A cached build: the three LODs' arrays and stats, the time they took to build, and the line
        /// suffix that says so.</summary>
        public sealed class Hit
        {
            public required BodyArrays[] Arrays;
            public required BodyMeshStats[] Stats;
            public required double BuildMs;
            public required string Note;
        }

        /// <summary>
        /// The cached build for this recipe under this config and code, or null (none, or refused). A file that
        /// fails any check is deleted, and <paramref name="warning"/> says why. A file that cannot be opened is
        /// left alone and named in the warning: another process may be replacing it at this moment, and an
        /// unreadable file is not evidence of a bad one.
        /// </summary>
        public Hit? TryLoad(BodyRecipe r, out string? warning)
        {
            warning = null;
            var stem = Stem(r);
            if (stem is null) return null;
            var path = Path.Combine(_dir, stem + ".bin");
            var sw = Stopwatch.StartNew();
            byte[] bytes;
            try
            {
                // ReadWrite | Delete sharing, so a writer in another process can still rename a new file over this one.
                using var fs = new FileStream(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                if (fs.Length > MaxFileBytes)
                    return Reject(path, stem, $"{fs.Length} bytes, over the {MaxFileBytes}-byte limit", out warning);
                bytes = new byte[fs.Length];
                fs.ReadExactly(bytes);
            }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
            catch (Exception e)
            {
                warning = $"[body] cache {stem}.bin unreadable ({e.GetType().Name}: {e.Message}); building it instead";
                return null;
            }
            try
            {
                var (arrays, stats, ms, hashes) = Decode(bytes, stem, r);
                var load = sw.Elapsed.TotalMilliseconds.ToString("0.0", CultureInfo.InvariantCulture);
                return new Hit { Arrays = arrays, Stats = stats, BuildMs = ms, Note = $" cache=hit mesh={Hashes(hashes)} load {load}ms" };
            }
            catch (Exception e)
            {
                // Any failure while decoding counts as corruption, a defect in Decode included: the species is
                // rebuilt either way, and the warning carries the exception.
                return Reject(path, stem, $"{e.GetType().Name}: {e.Message}", out warning);
            }
        }

        /// <summary>
        /// Writes a finished build under its key, returning the line suffix: " cache=new mesh=..." when written,
        /// " cache=unwritten ..." with the reason when not. Never throws. The build is already in hand, so a
        /// failed write costs only the next boot's rebuild.
        /// </summary>
        public string Store(BodyRecipe r, BodyArrays[] arrays, BodyMeshStats[] stats, double ms)
        {
            var stem = Stem(r);
            if (stem is null) return " cache=skipped (EnemyId is not a plain file name)";
            var hashes = new ulong[3];
            string? tmp = null;
            try
            {
                var payloadStream = new MemoryStream();
                using (var bw = new BinaryWriter(payloadStream, Encoding.UTF8, leaveOpen: true))
                {
                    for (var lod = 0; lod < 3; lod++)
                    {
                        hashes[lod] = arrays[lod].ComputeHash();
                        WriteLod(bw, arrays[lod], stats[lod]);
                        bw.Write(hashes[lod]);
                    }
                    bw.Write(ms);
                }
                var payload = payloadStream.GetBuffer().AsSpan(0, (int)payloadStream.Length);
                var final = Path.Combine(_dir, stem + ".bin");
                tmp = $"{final}.{Guid.NewGuid():N}.tmp";
                using (var fs = new FileStream(tmp, FileMode.CreateNew, System.IO.FileAccess.Write, FileShare.None))
                using (var bw = new BinaryWriter(fs, Encoding.UTF8))
                {
                    bw.Write(Magic);
                    bw.Write(Format);
                    bw.Write(ByteOrderMark);
                    bw.Write(stem);
                    bw.Write(r.Hash);
                    bw.Write(BodyMesher.MesherVersion);
                    bw.Write(BodyMesher.LayoutVersion);
                    bw.Write(_configHash);
                    bw.Write((long)payload.Length);
                    bw.Write(SHA256.HashData(payload));
                    bw.Write(payload);
                }
                // Written whole under a private name, then renamed into place. A reader (another game process booting
                // beside this one, as the parallel trace runs do) sees the old file or the new one, never part of one.
                File.Move(tmp, final, overwrite: true);
                tmp = null;
                Prune(r.EnemyId, Path.GetFileName(final));
                return $" cache=new mesh={Hashes(hashes)}";
            }
            catch (Exception e)
            {
                if (tmp is not null)
                    try { File.Delete(tmp); } catch (Exception) { /* an abandoned temp file is pruned by a later write */ }
                return $" cache=unwritten mesh={Hashes(hashes)} ({e.GetType().Name}: {e.Message})";
            }
        }

        /// <summary>
        /// The file name without its extension, or null for an EnemyId that is not a plain file name. Such an id is
        /// never cached: escaping it could make two ids share a file, and ids are plain words in every shipped row.
        /// </summary>
        private string? Stem(BodyRecipe r)
        {
            var id = r.EnemyId;
            if (id.Length is 0 or > 100) return null;
            foreach (var c in id)
                if (!(char.IsAsciiLetterOrDigit(c) || c is '_' or '-')) return null;
            return $"{id}_{r.Hash:x16}_{BodyMesher.MesherVersion.ToString(CultureInfo.InvariantCulture)}_{_configHash:x16}";
        }

        private static Hit? Reject(string path, string stem, string why, out string? warning)
        {
            // Deleted so that a file this run cannot replace (the write fails too) is not read and refused again on
            // every boot. If even the delete fails, the next boot refuses the file again. It is never used.
            try { File.Delete(path); } catch (Exception) { }
            warning = $"[body] cache {stem}.bin REJECTED ({why}); deleted, rebuilding";
            return null;
        }

        /// <summary>
        /// Deletes this species' files under any other key. "Invalidated when any part changes" means the old key is
        /// never asked for again, and without this every edit would leave about 1.6 MB per species behind for good.
        /// The pattern is exact, so "wolf" never deletes "wolf_grey". Temp files go only once they are clearly
        /// abandoned, because a young one may be another process's write in flight.
        /// </summary>
        private void Prune(string enemyId, string keep)
        {
            try
            {
                var pattern = new Regex("^" + Regex.Escape(enemyId) + @"_[0-9a-f]{16}_[0-9]+_[0-9a-f]{16}\.bin(\.[0-9a-f]{32}\.tmp)?$",
                                        RegexOptions.CultureInvariant);
                foreach (var f in Directory.EnumerateFiles(_dir, enemyId + "_*"))
                {
                    var name = Path.GetFileName(f);
                    if (name == keep || !pattern.IsMatch(name)) continue;
                    if (name.EndsWith(".tmp", StringComparison.Ordinal) && File.GetLastWriteTimeUtc(f) > DateTime.UtcNow.AddMinutes(-10)) continue;
                    try { File.Delete(f); } catch (Exception) { /* in use by another process: the next write retries */ }
                }
            }
            catch (Exception) { /* pruning is housekeeping; the file just written is already in place */ }
        }

        private static string Hashes(ulong[] h) => $"{h[0]:x16}/{h[1]:x16}/{h[2]:x16}";

        private (BodyArrays[] Arrays, BodyMeshStats[] Stats, double Ms, ulong[] Hashes) Decode(byte[] bytes, string stem, BodyRecipe r)
        {
            using var br = new BinaryReader(new MemoryStream(bytes, writable: false), Encoding.UTF8);
            if (!br.ReadBytes(Magic.Length).AsSpan().SequenceEqual(Magic)) throw new InvalidDataException("not a body cache file");
            var format = br.ReadInt32();
            if (format != Format) throw new InvalidDataException($"format {format}, this build reads {Format}");
            if (br.ReadInt32() != ByteOrderMark) throw new InvalidDataException("written with another byte order");
            // The header repeats the key, so a file copied or renamed onto another key's name is refused.
            var key = br.ReadString();
            if (key != stem) throw new InvalidDataException($"its header holds the key '{key}'");
            var recipeHash = br.ReadUInt64();
            var mesherVersion = br.ReadInt32();
            var layoutVersion = br.ReadInt32();
            var configHash = br.ReadUInt64();
            if (recipeHash != r.Hash || mesherVersion != BodyMesher.MesherVersion || layoutVersion != BodyMesher.LayoutVersion || configHash != _configHash)
                throw new InvalidDataException("its header key fields differ from its name");
            var len = br.ReadInt64();
            var sha = br.ReadBytes(32);
            var start = br.BaseStream.Position;
            if (sha.Length != 32 || len < 0 || len != bytes.Length - start)
                throw new InvalidDataException($"the header says {len} payload bytes, the file holds {bytes.Length - start}");
            if (!SHA256.HashData(bytes.AsSpan((int)start, (int)len)).AsSpan().SequenceEqual(sha))
                throw new InvalidDataException("payload checksum mismatch");
            var arrays = new BodyArrays[3];
            var stats = new BodyMeshStats[3];
            var hashes = new ulong[3];
            for (var lod = 0; lod < 3; lod++)
            {
                var (a, s) = ReadLod(br);
                hashes[lod] = br.ReadUInt64();
                // The checksum proves the bytes are the ones written. This proves those bytes decode to the arrays
                // that were built: spec 4.4's hash over every array, equal to the one taken on the fresh build.
                var actual = a.ComputeHash();
                if (actual != hashes[lod]) throw new InvalidDataException($"lod{lod} mesh hash {actual:x16}, recorded {hashes[lod]:x16}");
                arrays[lod] = a;
                stats[lod] = s;
            }
            var ms = br.ReadDouble();
            if (br.BaseStream.Position != bytes.Length) throw new InvalidDataException("bytes after the last LOD");
            return (arrays, stats, ms, hashes);
        }

        private static void WriteLod(BinaryWriter bw, BodyArrays a, BodyMeshStats s)
        {
            bw.Write(a.Version);
            WriteArr(bw, a.Positions);
            WriteArr(bw, a.Normals);
            WriteArr(bw, a.Colors);
            WriteArr(bw, a.Custom0);
            WriteArr(bw, a.Custom1);
            WriteArr(bw, a.Bones);
            WriteArr(bw, a.Weights);
            WriteArr(bw, a.IndicesCcw);
            WriteArr(bw, a.FlameIndicesCcw);
            // The product's stats, which carry the measured BuildMs; the arrays' own copy is the mesher's (BuildMs 0)
            // and is restored from these on read.
            bw.Write(s.Verts);
            bw.Write(s.Tris);
            bw.Write(s.Grid);
            bw.Write(s.MassParts);
            bw.Write(s.DetailParts);
            bw.Write(s.FlameParts);
            bw.Write(s.Joints);
            bw.Write(s.BuildMs);
            bw.Write(s.ApexVS);
            bw.Write(s.ReachHb);
            WriteStrings(bw, s.Clamps);
            WriteStrings(bw, s.Notices);
            var rest = a.Rest;
            bw.Write(rest.ApexY);
            WriteAabb(bw, rest.Bounds);
            WriteAabb(bw, rest.MassBounds);
            WriteAabb(bw, rest.NonTailMassBounds);
            bw.Write(rest.Support.Length);
            foreach (var p in rest.Support)
            {
                WriteV(bw, p.Pos);
                bw.Write(p.B0); bw.Write(p.B1); bw.Write(p.B2); bw.Write(p.B3);
                bw.Write(p.W0); bw.Write(p.W1); bw.Write(p.W2); bw.Write(p.W3);
            }
            bw.Write(rest.Rim);
        }

        private static (BodyArrays Arrays, BodyMeshStats Stats) ReadLod(BinaryReader br)
        {
            var version = br.ReadInt32();
            if (version != BodyMesher.LayoutVersion) throw new InvalidDataException($"layout version {version}");
            var pos = ReadArr<Vector3>(br);
            var nor = ReadArr<Vector3>(br);
            var col = ReadArr<Color>(br);
            var c0 = ReadArr<byte>(br);
            var c1 = ReadArr<byte>(br);
            var bones = ReadArr<int>(br);
            var weights = ReadArr<float>(br);
            var idx = ReadArr<int>(br);
            var flame = ReadArr<int>(br);
            // Spec 3.8's layout, so a file whose checksum holds but whose arrays could still index past the vertex
            // buffer (a defect in this writer, say) never reaches the RenderingServer.
            var n = pos.Length;
            if (nor.Length != n || col.Length != n || c0.Length != 4 * n || c1.Length != 4 * n || bones.Length != 4 * n || weights.Length != 4 * n)
                throw new InvalidDataException("array lengths disagree with the vertex count");
            if (idx.Length % 3 != 0 || flame.Length % 3 != 0) throw new InvalidDataException("an index list is not whole triangles");
            foreach (var i in idx) if ((uint)i >= (uint)n) throw new InvalidDataException($"index {i} past {n} vertices");
            foreach (var i in flame) if ((uint)i >= (uint)n) throw new InvalidDataException($"flame index {i} past {n} vertices");
            var stats = new BodyMeshStats(br.ReadInt32(), br.ReadInt32(), br.ReadInt32(), br.ReadInt32(), br.ReadInt32(), br.ReadInt32(),
                                          br.ReadInt32(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), ReadStrings(br), ReadStrings(br));
            var apexY = br.ReadSingle();
            var bounds = ReadAabb(br);
            var massBounds = ReadAabb(br);
            var nonTail = ReadAabb(br);
            var count = ReadCount(br, 12 + 16 + 16);
            var support = new SupportSample[count];
            for (var i = 0; i < count; i++)
                support[i] = new SupportSample(ReadV(br), br.ReadInt32(), br.ReadInt32(), br.ReadInt32(), br.ReadInt32(),
                                               br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
            var rim = br.ReadSingle();
            var arrays = new BodyArrays
            {
                Positions = pos, Normals = nor, Colors = col, Custom0 = c0, Custom1 = c1, Bones = bones, Weights = weights,
                IndicesCcw = idx, FlameIndicesCcw = flame, Version = version,
                Stats = stats with { BuildMs = 0f },
                Rest = new BodyRestGeometry(apexY, bounds, massBounds, nonTail, support, rim),
            };
            return (arrays, stats);
        }

        private static void WriteArr<T>(BinaryWriter bw, T[] a) where T : unmanaged
        {
            bw.Write(a.Length);
            bw.Write(MemoryMarshal.AsBytes(a.AsSpan()));
        }

        private static T[] ReadArr<T>(BinaryReader br) where T : unmanaged
        {
            var a = new T[ReadCount(br, Unsafe.SizeOf<T>())];
            br.BaseStream.ReadExactly(MemoryMarshal.AsBytes(a.AsSpan()));
            return a;
        }

        /// <summary>A length prefix, refused when the elements it announces would run past the end of the file
        /// (so a damaged length can never ask for a huge allocation).</summary>
        private static int ReadCount(BinaryReader br, int elementBytes)
        {
            var n = br.ReadInt32();
            var left = br.BaseStream.Length - br.BaseStream.Position;
            if (n < 0 || (long)n * elementBytes > left) throw new InvalidDataException($"a count of {n} runs past the end of the file");
            return n;
        }

        private static void WriteStrings(BinaryWriter bw, IReadOnlyList<string> list)
        {
            bw.Write(list.Count);
            foreach (var s in list) bw.Write(s);
        }

        private static string[] ReadStrings(BinaryReader br)
        {
            var list = new string[ReadCount(br, 1)];
            for (var i = 0; i < list.Length; i++) list[i] = br.ReadString();
            return list;
        }

        private static void WriteV(BinaryWriter bw, Vector3 v) { bw.Write(v.X); bw.Write(v.Y); bw.Write(v.Z); }

        private static Vector3 ReadV(BinaryReader br) => new(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());

        private static void WriteAabb(BinaryWriter bw, Aabb b) { WriteV(bw, b.Position); WriteV(bw, b.Size); }

        private static Aabb ReadAabb(BinaryReader br) => new(ReadV(br), ReadV(br));

        /// <summary>
        /// The config half of the key: every public block of the config except Species and Plans, plus the code's
        /// identity. Species and Plans are left out because they reach a mesh only through the resolver, so the
        /// recipe hash already carries them. They are also the only blocks BodyLab's fixture files add to, so
        /// leaving them out lets BodyLab and the game share one entry per species instead of each pruning the
        /// other's. Every other block is hashed, not just the three the mesher reads today (Mesher, Shading,
        /// Animation). A block the mesher starts reading tomorrow is then already in the key.
        /// </summary>
        internal static ulong ConfigHash(BodyConfig cfg)
        {
            var f = new Fnv();
            foreach (var field in typeof(BodyConfig).GetFields(BindingFlags.Public | BindingFlags.Instance).OrderBy(x => x.Name, StringComparer.Ordinal))
            {
                if (field.Name is nameof(BodyConfig.Species) or nameof(BodyConfig.Plans)) continue;
                f.Str(field.Name);
                f.U64(HashOf(field.GetValue(cfg), 0));
            }
            // Deterministic builds give a module the same version id for the same compiled code, so this changes
            // exactly when the code does. GodotSharp is included because the mesher's vector maths runs in it.
            foreach (var asm in new[] { typeof(BodyMesher).Assembly, typeof(EnemyDefinition).Assembly, typeof(Vector3).Assembly })
            {
                f.Str(asm.GetName().Name ?? "");
                f.Bytes(asm.ManifestModule.ModuleVersionId.ToByteArray());
            }
            return f.H;
        }

        /// <summary>
        /// A structural hash of one config value, the same in every process. Floats enter as their bits. Lists keep
        /// their order. Dictionaries and sets are sorted by hash, because a set's order follows string hash codes,
        /// which .NET randomises per process. An object enters as its runtime type (a GenSpec list hashes each
        /// subclass's own fields) and its public fields, plus its public properties for this game's own types (its
        /// records keep their data in properties). A type with nothing public to read throws rather than hashing
        /// as empty: a value that silently drops out of the key is the stale-cache bug this hash exists to prevent.
        /// </summary>
        private static ulong HashOf(object? o, int depth)
        {
            if (depth > 64) throw new InvalidOperationException("config hash: nested deeper than 64 levels (a cycle?)");
            var f = new Fnv();
            switch (o)
            {
                case null:
                    f.Byte(0);
                    break;
                case string s:
                    f.Byte(1);
                    f.Str(s);
                    break;
                case float x:
                    f.Byte(2);
                    f.I32(BitConverter.SingleToInt32Bits(x));
                    break;
                case double d:
                    f.Byte(3);
                    f.I64(BitConverter.DoubleToInt64Bits(d));
                    break;
                case Enum e:
                    f.Byte(4);
                    f.Str(e.GetType().FullName ?? "");
                    f.Str(e.ToString("D"));
                    break;
                case JsonNode node:
                    f.Byte(5);
                    f.Str(node.ToJsonString());
                    break;
                case IDictionary dict:
                {
                    var pairs = new List<(ulong K, ulong V)>();
                    foreach (DictionaryEntry e in dict) pairs.Add((HashOf(e.Key, depth + 1), HashOf(e.Value, depth + 1)));
                    pairs.Sort();
                    f.Byte(6);
                    f.I32(pairs.Count);
                    foreach (var (k, v) in pairs) { f.U64(k); f.U64(v); }
                    break;
                }
                case IList list:
                    f.Byte(7);
                    f.I32(list.Count);
                    foreach (var item in list) f.U64(HashOf(item, depth + 1));
                    break;
                case IEnumerable seq:
                {
                    var items = new List<ulong>();
                    foreach (var item in seq) items.Add(HashOf(item, depth + 1));
                    items.Sort();
                    f.Byte(8);
                    f.I32(items.Count);
                    foreach (var h in items) f.U64(h);
                    break;
                }
                default:
                {
                    var t = o.GetType();
                    if (t.IsPrimitive || o is decimal)
                    {
                        f.Byte(9);
                        f.Str(t.FullName ?? "");
                        f.Str(Convert.ToString(o, CultureInfo.InvariantCulture) ?? "");
                        break;
                    }
                    f.Byte(10);
                    f.Str(t.FullName ?? "");
                    var members = 0;
                    foreach (var fi in t.GetFields(BindingFlags.Public | BindingFlags.Instance).OrderBy(x => x.Name, StringComparer.Ordinal))
                    {
                        f.Str(fi.Name);
                        f.U64(HashOf(fi.GetValue(o), depth + 1));
                        members++;
                    }
                    if (t.Namespace?.StartsWith("Game1", StringComparison.Ordinal) == true)
                        foreach (var pi in t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
                                            .Where(p => p.CanRead && p.GetIndexParameters().Length == 0)
                                            .OrderBy(x => x.Name, StringComparer.Ordinal))
                        {
                            f.Str(pi.Name);
                            f.U64(HashOf(pi.GetValue(o), depth + 1));
                            members++;
                        }
                    if (members == 0) throw new NotSupportedException($"config hash: {t.FullName} has nothing public to hash");
                    break;
                }
            }
            return f.H;
        }

        /// <summary>FNV-1a 64, the hash the recipe and mesh hashes already use (spec 2.2, 4.4).</summary>
        private sealed class Fnv
        {
            public ulong H = 14695981039346656037UL;
            public void Byte(byte b) { H ^= b; H *= 1099511628211UL; }
            public void Bytes(ReadOnlySpan<byte> s) { foreach (var b in s) Byte(b); }
            public void I32(int x) { Byte((byte)x); Byte((byte)(x >> 8)); Byte((byte)(x >> 16)); Byte((byte)(x >> 24)); }
            public void I64(long x) { I32((int)x); I32((int)(x >> 32)); }
            public void U64(ulong x) => I64((long)x);
            public void Str(string s) { I32(s.Length); Bytes(Encoding.UTF8.GetBytes(s)); }
        }
    }
}
