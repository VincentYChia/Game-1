using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using Game1.Core.Content;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Core.Vfx;
using Godot;

namespace Game1.Godot;

// Engine-bound (PEOPLE_AND_GEAR_BUILD_SPEC 5.5, D30, task W2b): it owns ArrayMesh / Skin assets, resolves user://, and reads
// the Godot thread ids, so it lives in scripts/people/godot/ and is linked into no test project. The engine-free work it
// schedules - base recipes, pieces, masks, assembly, the disk file - is PeopleKit's, PieceBuilder's, LookAssembler's and
// PeopleDiskCache's, each tested on its own. The one clock read here (the PEOPLE_VERBOSE upload line) is diagnostic and
// reaches no mesh, key or hash.
//
// THREADS (spec 5.5 "Threads"). One pump thread drains the people queue and meshes with 4 mesher threads, apart from
// BodyLibrary's pumps and their 8, so people never starve the enemy prewarm (and an enemy prewarm never waits on a
// village). The engine half (ArrayMesh, Skin) is made on the MAIN thread, lazily, by the first TryGetLook that needs it,
// for BodyLibrary's reason: AddSurfaceFromArrays hands every surface to the RenderingServer, and whether that is safe off
// the main thread depends on the project's rendering thread model, which nothing here can check.
//
// CACHES (spec 5.5, D30). Three, all outside the node tree, so a village whose NPC nodes a recenter frees and rebuilds
// (fact 42) finds every look here and assembles nothing (T10):
//   * pieces and base bodies on disk, PeopleDiskCache's files under user://people_cache/ (PEOPLE_CACHE=0 turns them off),
//     and in memory for the process's life (a piece is shared by every look that wears it, with the masks cut on it);
//   * looks in memory by MeshKey, LRU, at most 48 resident, a look in use by a live body pinned;
//   * held items in memory by their mesh key (spec 4.1), LRU 64.
//
// RACES (spec 5.5 "Caches (revision 3, S5)", 5.8, D90, D102). A look's Race selects its base body, so the base bodies are
// keyed {race}.{build}.{head} in memory (a key, never a file name: on disk every mesh is keyed by its recipe hash, whose id
// carries the race segment for the four non-Planoman races, D102, so a Planoman file keeps the name it had) and every piece
// is built for the look's race, on that race's composed body and (race, build) lattice. The pose numbers a race changes -
// its motion scales and its wings - are built here once per race (and per wing yield) and handed out by reference, because
// the solver resolves a PeopleWings against its rig once per instance and would re-resolve a fresh copy every tick.
//
// REVISION 4 (spec 5.12.9, D178; task F2f). Four additions, each a rule the Foundation owns once:
//   * THE KEY is PeopleCacheKey's ordered registry of every gear config file plus the detail atlas's hash, so a new outfit,
//     fit or part file (data, never code) moves it; and the disk cache reports itself at boot
//     ([people] cache files=<n> bytes=<b> stale=<s>) and keeps under its 256 MB soft cap, stale files first.
//   * THE PUMP ORDER: one pending list picked by LodHRanking.ComparePump, so every LOD0 request runs before any LOD-H
//     request (a live body's LOD0 look is what it draws meanwhile, fact 172), LOD-H by rank.
//   * LOD-H BY PRIORITY: bodies submit themselves each frame (SubmitLodH); once per frame the ranking holds the player and
//     the nearest hResident - 1 people within hTiles, with hysteresis; a look's LOD-H is built while a body wearing it
//     ranks and released when none does (the never-evicted rule protects LOD0, not LOD-H), and at most one LOD-H mesh is
//     uploaded per frame.
//   * THE CONTEXT carries the shared detail library (PeopleConfigs.Details) and the layered armor's config (.Layers), with
//     both strangler paths left Legacy (D157; review 2, RV4R2-10).

/// <summary>
/// THE PEOPLE LIBRARY (spec 5.5, D30): the one <see cref="Context"/> every look is computed against, and the caches that turn
/// a <see cref="LookRecipe"/> into a shared <see cref="LookAsset"/> without ever building one look twice. Created lazily on
/// first use, on the main thread (the first call resolves user:// and configures the people shaders); unavailable, with a
/// reason, when the people configs or the body config failed to load - then <see cref="Available"/> is false and every
/// request answers "not ready", so a caller keeps the capsule it would have replaced (D61).
/// </summary>
public static class PeopleLibrary
{
    /// <summary>Spec 5.5's resident look budget: at most 48 looks in memory, a look used by a live body never evicted.</summary>
    public const int MaxLooks = 48;

    /// <summary>Spec 5.5's held-item budget: LRU 64.</summary>
    public const int MaxHeld = 64;

    /// <summary>Spec 5.5's mesher threads under the one people pump.</summary>
    public const int MesherThreads = 4;

    private static readonly ParallelOptions Par = new() { MaxDegreeOfParallelism = Math.Min(MesherThreads, System.Environment.ProcessorCount) };
    private static readonly bool Verbose = System.Environment.GetEnvironmentVariable("PEOPLE_VERBOSE") == "1";

    private static State? _state;
    private static readonly object StateGate = new();

    // The pump: one dedicated thread, one pending list (see the file comment), picked in LodHRanking.ComparePump's order:
    // every LOD0 request before any LOD-H request, LOD0 by arrival (today's FIFO, unchanged), LOD-H by rank.
    private static readonly object QueueGate = new();
    private static readonly List<(LodHRanking.PumpRequest Request, Action Job)> Pending = new();
    private static long _arrival;
    private static bool _pumping;

    private static long _assembleCount;
    // The LRU's order is a use counter, never a clock: two runs that request the same looks in the same order evict the
    // same ones.
    private static long _useCounter;

    /// <summary>How many looks this process has assembled (spec 5.5; W5b's <c>[people] recenter assembled=&lt;delta&gt;</c> and
    /// T10's "a recenter assembles nothing" read its change across a rebuild). Counts assemblies, never cache hits.</summary>
    public static long AssembleCount => Interlocked.Read(ref _assembleCount);

    /// <summary>The people can be built: the six configs and the creature-body config loaded. Creates the library on first
    /// read (main thread).</summary>
    public static bool Available => Ensure().Unavailable is null;

    /// <summary>Why the people cannot be built, or null when they can.</summary>
    public static string? Warning => Ensure().Unavailable;

    /// <summary>
    /// The one <see cref="LookContext"/> of the session (spec 3.0, 4.2), built on first use from PeopleConfigs.Current,
    /// VisualTheme.Rows, WeaponFxConfig.Current and a RecipeDatabase loaded from the content root (MaterialHints' fourth
    /// route, D56). Null when the people are unavailable. Every look of the session is computed against this instance, so a
    /// look is a pure function of (gear, role, seed).
    /// </summary>
    public static LookContext? Context => Ensure().Context;

    /// <summary>The body config people are meshed and posed under (BodyLibrary's when it is initialised, else the
    /// library's own load). Null when unavailable.</summary>
    public static BodyConfig? Config => Ensure().Cfg;

    // =================================================================================================================
    // Looks
    // =================================================================================================================

    /// <summary>
    /// Queues the look's assembly on the people pump if it is not built or building (spec 5.5). Returns at once. A look
    /// already resident is only marked used. Main thread or any thread; never throws for a look.
    /// </summary>
    public static void Request(LookRecipe look)
    {
        ArgumentNullException.ThrowIfNull(look);
        var st = Ensure();
        if (st.Unavailable is not null) return;
        var (slot, created) = SlotFor(st, look);
        if (created) Enqueue(() => { _ = slot.Build.Value; }, slot.Key);
    }

    /// <summary>Queues every look (spec 5.5 "Prewarm at boot": the player's look and every role preset's variant 0).</summary>
    public static void Prewarm(IEnumerable<LookRecipe> looks)
    {
        if (looks is null) return;
        foreach (var l in looks) if (l is not null) Request(l);
    }

    /// <summary>
    /// The boot prewarm's looks (spec 5.5): the player's look with nothing equipped, and for every role preset the look of the
    /// first seed (<c>"&lt;role&gt;:&lt;i&gt;"</c>, i from 0) whose variation index is 0, found through the role's own settlement-role
    /// (else template-name) word, as a village NPC of that role would be. Empty when the people are unavailable.
    /// <para>
    /// Revision 3 (spec 5.5, D93): those looks are Planoman, as every villager is while PEOPLE_RACE is unset, and NOTHING
    /// else is warmed then: a run that names no race meshes no other race's body (spec 13: "0 while PEOPLE_RACE is unset").
    /// While it is set (<see cref="PeopleRace.Current"/>, the one parser), the same role looks are added once more for every
    /// race other than Planoman that the override can draw (<see cref="PeopleRace.RacesOf"/>: the one race, or under "mix"
    /// every race of positive weight), with NpcFacts.Race set as BuildNpcs sets it (W5b), so each race's base bodies and
    /// its features are meshed before its first villager asks for them.
    /// </para>
    /// </summary>
    public static IReadOnlyList<LookRecipe> BootLooks()
    {
        var st = Ensure();
        if (st.Context is not { } ctx) return Array.Empty<LookRecipe>();
        var looks = new List<LookRecipe> { PlayerLook.For(new EquipmentManager(), default, ctx) };
        var npc = ctx.Npc;
        var emblems = EmblemTable.Build(Array.Empty<string>(), Array.Empty<string>(), npc);
        string? WordFor(string source, string role)
            => npc.RoleRules.FirstOrDefault(r => r.Source == source)?.Map.FirstOrDefault(kv => kv.Value == role).Key;
        var roleFacts = new List<NpcFacts>();
        foreach (var (role, preset) in npc.Presets.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            var settlement = WordFor("settlementRole", role);
            var template = settlement is null ? WordFor("templateName", role) : null;
            for (var i = 0; i < 400; i++)
            {
                var seed = string.Create(CultureInfo.InvariantCulture, $"{role}:{i}");
                if (LookHash.Pick(seed + ":v", Math.Max(1, preset.Variants)) != 0) continue;
                var facts = new NpcFacts { Id = seed, LookSeed = seed, SettlementRole = settlement, TemplateName = template };
                roleFacts.Add(facts);
                looks.Add(NpcLook.For(facts, ctx, emblems, devMarkersOn: false));
                break;
            }
        }
        foreach (var race in PeopleRace.RacesOf(PeopleRace.Current, ctx.Kit))
        {
            if (race == KitCatalog.Planoman) continue;
            foreach (var f in roleFacts)
                looks.Add(NpcLook.For(new NpcFacts { Id = f.Id, LookSeed = f.LookSeed, SettlementRole = f.SettlementRole,
                                                     TemplateName = f.TemplateName, Race = race },
                                      ctx, emblems, devMarkersOn: false));
        }
        return looks;
    }

    // =================================================================================================================
    // A race's pose numbers (spec 5.7, 5.8 revision 3, D94)
    // =================================================================================================================

    /// <summary>
    /// The people motion of a race (spec 5.8 revision 3): <c>RaceTree.MotionFor(kit, race)</c> (the root motion with the
    /// race's stride, arm-swing and run-lean changes) in the solver's units, built once per race and shared, so every
    /// body of a race hands the solver the same instance. Planoman's equals <c>PeopleMotion.From(kit.Motion)</c> number for
    /// number, because MotionFor returns the root motion itself for a race with no scales. Null when the people are
    /// unavailable.
    /// </summary>
    public static PeopleMotion? MotionFor(string race)
    {
        ArgumentNullException.ThrowIfNull(race);
        var st = Ensure();
        if (st.Context is not { } ctx) return null;
        return st.Motions.GetOrAdd(race, r => PeopleMotion.From(RaceTree.MotionFor(ctx.Kit, r)));
    }

    /// <summary>
    /// The wings of a look (spec 5.7's wing layer, 5.8 revision 3, D94): <see cref="PeopleRace.Wings"/> on the look's race
    /// and its rest yield (the race's spread table; the yield on each blade's root), <see cref="PeopleWings.None"/> for a
    /// wingless race. One instance per (race, yield), shared: the solver resolves a PeopleWings once per instance and
    /// re-resolves only when the reference changes (S2), so a fresh copy per tick would cost a resolve per tick.
    /// </summary>
    public static PeopleWings WingsFor(LookRecipe look)
    {
        ArgumentNullException.ThrowIfNull(look);
        var st = Ensure();
        if (st.Context is not { } ctx) return PeopleWings.None;
        return st.Wings.GetOrAdd((look.Race, look.WingOutDeg, look.WingBackDeg), k => PeopleRace.Wings(ctx.Kit, k.Race, k.Out, k.Back));
    }

    /// <summary>
    /// The look's asset when it is built (spec 5.5), queuing it when it was never requested. The engine half (meshes, Skin) is
    /// made here on the first call that finds the build done, on the main thread only; off the main thread, or while the look
    /// is still building, or when it failed, the answer is false and the caller keeps drawing what it drew (CBS D43: the old
    /// look, or the capsule a person replaces).
    /// </summary>
    public static bool TryGetLook(LookRecipe look, out LookAsset asset)
    {
        asset = null!;
        ArgumentNullException.ThrowIfNull(look);
        var st = Ensure();
        if (st.Unavailable is not null) return false;
        var (slot, created) = SlotFor(st, look);
        if (created) Enqueue(() => { _ = slot.Build.Value; }, slot.Key);
        lock (st)
        {
            slot.LastUse = Interlocked.Increment(ref _useCounter);
            if (slot.Asset is { } done) { asset = done; return true; }
        }
        if (!slot.Build.IsValueCreated || !OnMainThread()) return false;
        var product = slot.Build.Value;
        if (product.Failure is not null) return false;
        asset = Materialise(st, slot, product);
        return true;
    }

    /// <summary>A live body wears this look: it is never evicted while pinned (spec 5.5). Pins count; every Pin needs its
    /// Unpin.</summary>
    public static void Pin(ulong meshKey)
    {
        var st = Ensure();
        lock (st) if (st.Looks.TryGetValue(meshKey, out var slot)) slot.Pins++;
    }

    /// <summary>The body no longer wears the look (it changed looks or left the tree).</summary>
    public static void Unpin(ulong meshKey)
    {
        var st = Ensure();
        lock (st)
        {
            if (st.Looks.TryGetValue(meshKey, out var slot) && slot.Pins > 0) slot.Pins--;
            Evict(st);
        }
    }

    // =================================================================================================================
    // The first-person arm subset and held items
    // =================================================================================================================

    /// <summary>
    /// The first-person arm subset of a look at LOD0 (D37, spec 5.3's last paragraph), as a skinned mesh for the look's Skin,
    /// cached under the look's MeshKey plus ":arms". Built on the pump like a look; false until it is ready (main thread
    /// only). The viewmodel (W4b) draws it.
    /// </summary>
    public static bool TryGetArms(LookRecipe look, out ArrayMesh mesh)
    {
        mesh = null!;
        ArgumentNullException.ThrowIfNull(look);
        var st = Ensure();
        if (st.Unavailable is not null) return false;
        var key = string.Create(CultureInfo.InvariantCulture, $"{look.MeshKey:x16}:arms");
        ArmsSlot slot;
        var created = false;
        lock (st)
        {
            if (!st.Arms.TryGetValue(key, out slot!))
            {
                slot = new ArmsSlot(new Lazy<BodyArrays?>(() => BuildArms(st, look), LazyThreadSafetyMode.ExecutionAndPublication));
                st.Arms[key] = slot;
                created = true;
            }
            if (slot.Mesh is { } done) { mesh = done; return true; }
        }
        if (created) Enqueue(() => { _ = slot.Build.Value; }, look.MeshKey);
        if (!slot.Build.IsValueCreated || !OnMainThread()) return false;
        if (slot.Build.Value is not { } arrays) return false;
        var made = PeopleAssets.ToLookMesh(arrays);
        lock (st)
        {
            slot.Mesh ??= made;
            mesh = slot.Mesh;
        }
        return true;
    }

    /// <summary>
    /// A held item's static mesh by its mesh key (spec 4.1 <c>HeldLook.MeshKey</c>, spec 5.5 "Held items", LRU 64), built
    /// from <paramref name="build"/> on the first request and converted on the calling (main) thread. A held recipe meshes
    /// in a few milliseconds at one LOD, so it is not worth a round trip through the pump. Null when the people are
    /// unavailable or the build failed (logged once per key).
    /// </summary>
    public static ArrayMesh? HeldMesh(ulong heldKey, Func<BodyArrays> build)
    {
        ArgumentNullException.ThrowIfNull(build);
        return HeldEntry(heldKey, () => PeopleAssets.ToStaticMesh(build()));
    }

    /// <summary>
    /// The key of a held item's V level (spec 5.12.9): its mesh key with <c>|lod=v</c> appended, hashed as every look key is
    /// (<see cref="LookHash.Fnv1a64"/>). Derived from the LOD0 key rather than from a second copy of the held text, so the
    /// tokens the weapons track adds to <c>HeldLook.MeshKey</c> (WE0) reach the V key with no edit here, and the V mesh can
    /// never be served for another item or collide with the item's own LOD0 entry. FW5 (N21): the V case of
    /// <see cref="HeldKeyAt"/>, byte-equal to it (the V key does not move).
    /// </summary>
    public static ulong HeldKeyV(ulong heldKey) => HeldKeyAt(heldKey, HeldLevelV);

    /// <summary>FW5 (review-2 note N21): the four levels a held item is cached at - the channelled LOD0 and V (the
    /// detail upload) and the static LOD1 and LOD2 - as the <c>lods</c> mask letters a held recipe is built at (WE2a
    /// builds LOD0-LOD2 and V; D168 puts the people channels on LOD0, held items included).</summary>
    public const char HeldLevel0 = '0', HeldLevel1 = '1', HeldLevel2 = '2', HeldLevelV = 'v';

    /// <summary>
    /// FW5 (review-2 note N21; RV4R2-77): the key of a held item at one LEVEL: its mesh key with <c>|lod=&lt;level&gt;</c>
    /// appended and hashed (one spelling for every derived held key, WE0's erratum in owners/ERRATA.md: derived from
    /// <c>HeldLook.MeshKey</c>, never from a second copy of the held text), for <see cref="HeldLevel0"/>,
    /// <see cref="HeldLevel1"/>, <see cref="HeldLevel2"/> and <see cref="HeldLevelV"/>. <c>HeldKeyAt(k, 'v')</c> is
    /// <see cref="HeldKeyV"/>(k) byte for byte. Any other level is a throw: a key for a level nobody builds would cache a
    /// mesh nobody can ask for again.
    /// </summary>
    public static ulong HeldKeyAt(ulong heldKey, char level)
    {
        if (level is not (HeldLevel0 or HeldLevel1 or HeldLevel2 or HeldLevelV))
            throw new ArgumentOutOfRangeException(nameof(level), level, "a held item is cached at level '0', '1', '2' or 'v' (spec 5.12.9, FW5)");
        return LookHash.Fnv1a64(string.Create(CultureInfo.InvariantCulture, $"{heldKey:x16}|lod={level}"));
    }

    /// <summary>
    /// A held item at level V (spec 5.12.1, D144: the local player's held items and the inventory preview, cell 0.004, one
    /// level), uploaded with the people channels (<c>PeopleAssets.ToHeldDetailMesh</c>, F2e) and kept in the same 64-entry
    /// LRU as the LOD0 items, under <see cref="HeldKeyV"/>(<paramref name="heldKey"/>) (spec 5.12.9). <paramref name="build"/>
    /// is the weapons track's (HeldBuilder's V recipe and HeldBuilder's channels). Main thread; null when the people are
    /// unavailable or the build failed (logged once per key). FW5 (N21): the V case of <see cref="HeldMeshAt"/>.
    /// </summary>
    public static ArrayMesh? HeldMeshV(ulong heldKey, Func<PeopleArrays> build) => HeldMeshAt(heldKey, HeldLevelV, build);

    /// <summary>
    /// FW5 (review-2 note N21; RV4R2-77): a held item at one of its four levels, in the same LRU 64 as every held entry,
    /// under <see cref="HeldKeyAt"/>(<paramref name="heldKey"/>, <paramref name="level"/>): the detail upload with the
    /// people channels (<c>PeopleAssets.ToHeldDetailMesh</c>) for <see cref="HeldLevel0"/> and <see cref="HeldLevelV"/>
    /// (D168: the channels ride LOD0 and V), the static upload of the body arrays alone (<c>PeopleAssets.ToStaticMesh</c>
    /// of <see cref="PeopleArrays.Core"/>) for <see cref="HeldLevel1"/> and <see cref="HeldLevel2"/>, which carry no
    /// channels. <paramref name="build"/> is the weapons track's (HeldBuilder's recipe at that level and its channels);
    /// it is called once, on the calling (main) thread, on the first request of that level. Null when the people are
    /// unavailable or the build failed (logged once per key). <see cref="HeldMesh"/> stays for the legacy path until WE9.
    /// A level outside the four throws before the library is touched.
    /// </summary>
    public static ArrayMesh? HeldMeshAt(ulong heldKey, char level, Func<PeopleArrays> build)
    {
        ArgumentNullException.ThrowIfNull(build);
        var key = HeldKeyAt(heldKey, level);
        return level is HeldLevel1 or HeldLevel2
            ? HeldEntry(key, () => PeopleAssets.ToStaticMesh(build().Core))
            : HeldEntry(key, () => PeopleAssets.ToHeldDetailMesh(build()));
    }

    // One held entry of the LRU 64, by key: a hit is only marked used; a miss is made on the calling (main) thread.
    private static ArrayMesh? HeldEntry(ulong heldKey, Func<ArrayMesh> make)
    {
        var st = Ensure();
        if (st.Unavailable is not null) return null;
        lock (st)
        {
            if (st.Held.TryGetValue(heldKey, out var hit))
            {
                hit.LastUse = Interlocked.Increment(ref _useCounter);
                return hit.Mesh;
            }
        }
        ArrayMesh? mesh = null;
        try
        {
            mesh = make();
        }
        catch (Exception e)
        {
            Notice(st, $"[people] held item {heldKey:x16} could not be built ({e.GetType().Name}: {e.Message})");
        }
        lock (st)
        {
            st.Held[heldKey] = new HeldSlot(mesh) { LastUse = Interlocked.Increment(ref _useCounter) };
            while (st.Held.Count > MaxHeld)
            {
                var oldest = st.Held.MinBy(kv => kv.Value.LastUse).Key;
                st.Held.Remove(oldest);
            }
        }
        return mesh;
    }

    // =================================================================================================================
    // LOD-H by priority (spec 5.12.9, D178; RV4R-22; task F2f)
    // =================================================================================================================
    //
    // WHY HERE. The close level is 2.5-4 times a LOD0 look (probe 7: 53,488 vertices on the heaviest legacy stack), so it is
    // held by priority, never by everyone in range ("8, pinned while in range" broke in a market, fact 172): the player and
    // the nearest hResident - 1 people within hTiles, with hysteresis (LodHRanking, engine-free and tested, T100). The
    // library owns the ranking because it owns the looks: one LOD-H mesh serves every body wearing that look, so residency
    // is per look, and the ranking is per body. Bodies only submit and read back; PersonBody draws asset.LodH while its body
    // ranks (F2e) and LOD0 otherwise, so a look whose LOD-H is not yet built, or was just released, is never a hole.

    /// <summary>
    /// A body in range asks for its look's close level this frame (D178). Main thread, once per body per frame, by the
    /// body's owner (the player's body and NpcBody, LC4). <paramref name="personId"/> is the body's stable id (its look
    /// owner, never an object hash); <paramref name="distanceTiles"/> its distance from the camera's subject in tiles.
    /// The first call of each frame ranks the PREVIOUS frame's submissions (so the ranking never depends on the order the
    /// bodies' _Process ran in), schedules the looks that now rank and releases the ones that no longer do, and uploads at
    /// most one finished LOD-H mesh. Does nothing when the people or the ranking (gear-details.json's levels) are off.
    /// </summary>
    public static void SubmitLodH(long personId, LookRecipe look, float distanceTiles, bool isPlayer)
    {
        ArgumentNullException.ThrowIfNull(look);
        var st = Ensure();
        if (st.Unavailable is not null || st.Ranking is null) return;
        Tick(st);
        var candidate = new LodHRanking.Candidate(personId, distanceTiles, isPlayer);
        lock (st)
        {
            // One body, one candidate per frame (review of F2f): a body that submits from _PhysicsProcess runs several
            // physics ticks in one process frame (and Tick keys frames by Engine.GetProcessFrames), so its id can arrive
            // twice; the nearest submission stands. Without this the engine-free ranking - which refuses a duplicate id, as
            // T100 types it - would refuse the whole frame, and one caller's double call would freeze every body's rung.
            var at = st.Submitted.FindIndex(s => s.Candidate.Id == personId);
            if (at < 0) st.Submitted.Add((candidate, look));
            else if (distanceTiles < st.Submitted[at].Candidate.DistanceTiles) st.Submitted[at] = (candidate, look);
        }
    }

    /// <summary>Whether <paramref name="personId"/> holds a LOD-H slot in the current ranking (the last completed frame's).
    /// PersonBody shows LOD-H only while its body ranks (LC4; F2e's <c>LodHRanked</c>). False when LOD-H is off.</summary>
    public static bool HoldsLodH(long personId)
    {
        var st = Ensure();
        if (st.Unavailable is not null || st.Ranking is null) return false;
        Tick(st);
        lock (st) return st.Ranking.Holds(personId);
    }

    /// <summary>LOD-H looks resident now (uploaded and held), and LOD-H looks wanted but not yet uploaded (queued or built):
    /// I6's <c>[people-stress] resident lodh=&lt;n&gt; queue=&lt;q&gt;</c> (T100's crowd half).</summary>
    public static (int Resident, int Queued) LodHCounts
    {
        get
        {
            var st = Ensure();
            if (st.Unavailable is not null) return (0, 0);
            lock (st)
            {
                var resident = st.LodH.Values.Count(s => s.Mesh is not null);
                return (resident, st.LodH.Count - resident - st.LodH.Values.Count(s => s.Failed));
            }
        }
    }

    // Once per process frame, on the main thread (the first SubmitLodH or HoldsLodH of the frame): rank the frame that just
    // ended, then upload at most one LOD-H mesh.
    private static void Tick(State st)
    {
        if (!OnMainThread()) return;
        var frame = (long)Engine.GetProcessFrames();
        lock (st)
        {
            if (frame == st.SubmitFrame) return;
            if (st.SubmitFrame >= 0) Rank(st);
            st.Submitted.Clear();
            st.SubmitFrame = frame;
        }
        UploadOne(st, frame);
    }

    // Under the state lock. The ranking of the frame that just ended, then the looks it needs at LOD-H: each wanted look is
    // scheduled at its best body's rank, and every LOD-H look no ranked body wears is released at once (its mesh dropped
    // from the asset; the engine frees it with its last reference).
    private static void Rank(State st)
    {
        IReadOnlyList<long> ranked;
        try
        {
            ranked = st.Ranking!.Update(st.Submitted.Select(s => s.Candidate).ToList());
        }
        catch (ArgumentException e)
        {
            // A caller's defect (one id submitted twice, two players): said once, and last frame's ranking kept, so the
            // defect costs no flicker while it is fixed.
            Notice(st, $"[people] LOD-H ranking refused a frame ({e.Message}); the last ranking stands");
            return;
        }
        var lookOf = new Dictionary<long, LookRecipe>();
        foreach (var (c, look) in st.Submitted) lookOf.TryAdd(c.Id, look);
        var wanted = new Dictionary<ulong, (LookRecipe Look, int Rank)>();
        for (var r = 0; r < ranked.Count; r++)
        {
            var look = lookOf[ranked[r]];
            wanted.TryAdd(look.MeshKey, (look, r));
        }
        foreach (var key in st.LodH.Keys.Where(k => !wanted.ContainsKey(k)).ToList())
        {
            st.LodH.Remove(key);
            if (st.Looks.TryGetValue(key, out var held) && held.Asset is { } asset) asset.LodH = null;
        }
        foreach (var (key, (look, rank)) in wanted)
        {
            if (st.LodH.TryGetValue(key, out var have))
            {
                have.Rank = rank;
                continue;
            }
            var slot = new LodHSlot(key, rank);
            slot.Build = new Lazy<PeopleArrays?>(() => BuildLookH(st, look), LazyThreadSafetyMode.ExecutionAndPublication);
            st.LodH[key] = slot;
            // A job whose look stopped ranking before the pump reached it builds nothing: the slot it was made for is
            // gone, and a newer slot for the same look (if it ranks again) has a job of its own.
            Enqueue(() => { if (StillWanted(st, slot)) _ = slot.Build?.Value; }, key, lodH: true, rank: rank);
        }
    }

    /// <summary>
    /// One look's close level, engine-free, on the pump (spec 5.12.1): the base body and every piece at LOD-H, each from
    /// memory, else disk, else meshed from its one-level <c>.h</c> variant (F2c's makers; F2d's MeshLevel), then the look
    /// assembled at level "h" with the people channels (F2d's AssemblePeople). The LOD0 meshes come from the same caches
    /// the LOD0 look used, so a LOD-H build after the look's own build meshes only the close level. Total: a failure is
    /// one notice and null, and the look's bodies keep LOD0 (degrade, never a hole).
    /// </summary>
    private static PeopleArrays? BuildLookH(State st, LookRecipe look)
    {
        try
        {
            // The ranking exists only when the library loaded (RankingOf), so its levels are here; the divisor is the
            // file's (levels.hCellDiv), read through F2c's one mapping, never a 2 written here.
            var levels = st.Context!.Details?.Levels
                         ?? throw new InvalidOperationException("gear-details.json's levels are not loaded, so LOD-H has no cell");
            var variant = LevelVariant.For(GearGrammar.DetailLevel.LodH, levels);
            var baseMesh = GetBase(st, look.Race, look.Build, look.Head);
            EnsureLevel(st, baseMesh, variant, () =>
            {
                var recipe = st.Kit.BaseRecipe(look.Race, look.Build, look.Head, variant, out var parse);
                foreach (var n in parse) Notice(st, n);
                return recipe;
            });
            var pieces = look.Pieces.Select(p => GetPiece(st, look.Race, look.Build, look.Head, p, look.Muted)).ToArray();
            foreach (var piece in pieces)
                EnsureLevel(st, piece, variant, () =>
                {
                    var built = st.Builder.Build(look.Race, look.Build, look.Head, piece.Piece, look.Muted, variant);
                    foreach (var n in built.Notices) Notice(st, n);
                    return built.Recipe;
                });
            var arrays = st.Assembler.AssemblePeople(look, baseMesh, pieces, Letter(variant), out var notices);
            foreach (var n in notices) Notice(st, n);
            // The masks this assembly cut at LOD-H belong to the meshes' .h files (as LOD0's belong to theirs).
            PersistLevelMasks(st, baseMesh, variant);
            foreach (var p in pieces) PersistLevelMasks(st, p, variant);
            FlushUses(st);
            return arrays;
        }
        catch (Exception e)
        {
            Notice(st, $"[people] LOD-H of look {look.MeshKey:x16} could not be built ({e.GetType().Name}: {e.Message}); its bodies keep LOD0");
            return null;
        }
    }

    // A level variant's letter as the people mesh names its slots ("h", "v").
    private static string Letter(LevelVariant v) => v.Letter.ToString();

    /// <summary>
    /// A mesh's detail level, once per (mesh, level) for the process's life (the slot is filled once, PeopleMesh.SetLevel):
    /// the variant recipe is made, then read from disk under ITS OWN hash (a one-level file beside the mesh's LOD0 file:
    /// D175, "a separate cache entry with its own hash"), else meshed and written with its topology. A variant that resolves
    /// to MISS throws, so the look's close level fails loudly (its bodies keep LOD0) rather than drawing a placeholder up
    /// close that LOD0 never showed.
    /// </summary>
    private static void EnsureLevel(State st, PeopleMesh mesh, LevelVariant variant, Func<BodyRecipe> recipe)
    {
        var letter = Letter(variant);
        _ = st.Levels.GetOrAdd((mesh, letter), _ => new Lazy<bool>(() =>
        {
            var v = recipe();
            if (v.IsMiss) throw new InvalidOperationException($"{v.EnemyId} resolved to MISS ({v.MissReason}) at level {letter}");
            if (st.Disk is { } disk)
            {
                var hit = disk.TryLoad(v.Hash, out var warning);
                if (hit is not null && hit.Lods.Length == 1)
                {
                    mesh.SetLevel(letter, new PeopleMesh.LevelSlot(v, hit.Lods[0], hit.Kinds[0], hit.Bands[0], hit.Epsilon[0]));
                    RestoreTopology(st, mesh, letter, v, hit, 0);
                    foreach (var m in hit.Masks) mesh.Masks.TryAdd(m.Key, m.Bits);
                    st.StoredLevelMasks[(mesh, letter)] = PeopleCacheEntry.CountFitting(mesh.Masks, [hit.Lods[0]]);
                    return true;
                }
                // A three-LOD file under a variant's hash cannot happen (the .h id differs from every LOD0 id); it is a
                // foreign file, said and rebuilt over, never read as a level. (The review of F2f found the "said" half
                // missing for a file that decoded cleanly but held the wrong number of levels.)
                if (warning is not null) Notice(st, warning);
                else if (hit is not null)
                    Notice(st, string.Create(CultureInfo.InvariantCulture,
                        $"[people] {v.EnemyId}: the cache file under its level-{letter} hash holds {hit.Lods.Length} levels, not one; it is rebuilt over"));
            }
            st.Assembler.MeshLevel(mesh, letter, v);
            StoreLevel(st, mesh, letter);
            return true;
        }, LazyThreadSafetyMode.ExecutionAndPublication)).Value;
    }

    // Writes a mesh's one-level file (its variant's hash) with the masks cut on it at that level and its topology.
    private static void StoreLevel(State st, PeopleMesh mesh, string letter)
    {
        var slot = mesh.LevelOf(letter) ?? throw new InvalidOperationException($"{mesh.Recipe.EnemyId} has no level-{letter} mesh to store");
        st.StoredLevelMasks[(mesh, letter)] = PeopleCacheEntry.CountFitting(mesh.Masks, [slot.Arrays]);
        if (st.Disk is not { } disk) return;
        var entry = PeopleCacheEntry.OfLevel(slot.Arrays, slot.Kinds, slot.Bands, slot.Epsilon, mesh.Masks, ToCached(mesh.TopologyOf(letter)));
        var note = disk.Store(slot.Recipe.Hash, entry);
        if (!note.StartsWith("cache=new", StringComparison.Ordinal)) Notice(st, $"[people] {slot.Recipe.EnemyId} {note}");
    }

    private static void PersistLevelMasks(State st, PeopleMesh mesh, LevelVariant variant)
    {
        var letter = Letter(variant);
        if (mesh.LevelOf(letter) is not { } slot) return;
        var now = PeopleCacheEntry.CountFitting(mesh.Masks, [slot.Arrays]);
        if (st.StoredLevelMasks.TryGetValue((mesh, letter), out var stored) && stored >= now) return;
        StoreLevel(st, mesh, letter);
    }

    // The assembler's topology record as the cache stores it, and back (the two records hold the same six fields; the
    // cache's is its own so the engine-free file names no assembly type).
    private static PeopleCachedTopology? ToCached(PeopleMeshTopology? t)
        => t is null ? null : new PeopleCachedTopology(t.VertexPart, t.VertexSecond, t.D1, t.D2, t.MassVertexCount, t.CellPlan);

    /// <summary>
    /// Puts a cached level's topology back on the mesh, after checking it against the recipe it belongs to: every part
    /// index inside the recipe's parts (the file cannot know the recipe; the checksum proves only that the bytes are the
    /// ones written). A topology that fails is dropped with a notice: the chart then re-meshes that level once (the
    /// assembler's fallback), which costs time and never a wrong channel.
    /// </summary>
    private static void RestoreTopology(State st, PeopleMesh mesh, string letter, BodyRecipe recipe, PeopleCacheEntry hit, int index)
    {
        if (hit.Topology.Count <= index || hit.Topology[index] is not { } t) return;
        var parts = recipe.Parts.Length;
        if (t.VertexPart.Any(p => p >= parts) || t.VertexSecond.Any(p => p >= parts))
        {
            Notice(st, $"[people] cache {recipe.EnemyId} level {letter}: its topology names a part past the recipe's {parts}; the chart re-meshes it");
            return;
        }
        mesh.SetTopology(letter, new PeopleMeshTopology(t.VertexPart, t.VertexSecond, t.D1, t.D2, t.MassVertexCount, t.CellPlan));
    }

    private static bool StillWanted(State st, LodHSlot slot)
    {
        lock (st) return st.LodH.TryGetValue(slot.Key, out var now) && ReferenceEquals(now, slot);
    }

    // Main thread. The best-ranked LOD-H look that is built and whose LOD0 asset exists (the LOD-H mesh rides that asset,
    // and shares its Skin) is uploaded, if the frame's allowance (one, D178) is not spent.
    private static void UploadOne(State st, long frame)
    {
        LodHSlot? pick = null;
        LookAsset? asset = null;
        lock (st)
        {
            foreach (var s in st.LodH.Values)
            {
                if (s.Mesh is not null || s.Failed || s.Build is not { IsValueCreated: true }) continue;
                if (!st.Looks.TryGetValue(s.Key, out var held) || held.Asset is not { } a) continue;
                if (pick is null || s.Rank < pick.Rank || (s.Rank == pick.Rank && s.Key < pick.Key)) { pick = s; asset = a; }
            }
        }
        if (pick is null || asset is null) return;
        if (pick.Build!.Value is not { } arrays)
        {
            lock (st) pick.Failed = true;
            return;
        }
        // One detail material per look serves LOD0 and LOD-H (F2e: the region table rides the look's material instance),
        // so the close level must index the SAME table as LOD0. A level whose INK records differ (a builder that handed
        // the levels different records) would draw every region with another record's pattern: refused, said once, and
        // the bodies keep LOD0, which is right.
        if (!InkTableOf(arrays.Regions).AsSpan().SequenceEqual(asset.InkTable))
        {
            Notice(st, $"[people] LOD-H of look {pick.Key:x16} has another INK region table than its LOD0 ({arrays.Regions.Count} records against {asset.InkTable.Length / InkRegions.FloatsPerRecord}); its bodies keep LOD0");
            lock (st) pick.Failed = true;
            return;
        }
        if (!st.LodHGate.TryTake(frame)) return;
        ArrayMesh mesh;
        try
        {
            mesh = PeopleAssets.ToDetailLookMesh(arrays);
        }
        catch (Exception e)
        {
            Notice(st, $"[people] LOD-H of look {pick.Key:x16} could not be uploaded ({e.GetType().Name}: {e.Message}); its bodies keep LOD0");
            lock (st) pick.Failed = true;
            return;
        }
        lock (st)
        {
            if (!st.LodH.TryGetValue(pick.Key, out var now) || !ReferenceEquals(now, pick)) return;   // released meanwhile
            pick.Mesh = mesh;
            asset.LodH = mesh;
            // The engine holds its own copy of every vertex now (as Materialise lets LOD0's arrays go): a resident close
            // level is several MB of managed arrays (probe 7's heaviest stack is 53,488 vertices with float channels), and
            // eight of them would be held twice for nothing.
            pick.Build = null;
        }
    }

    /// <summary>A look's INK region table as its material carries it (F2e's <c>LookAsset.InkTable</c>): the packed records
    /// (InkRegions.Pack, 12 floats each), or empty for a look with none (every legacy look), whose vertices all carry the
    /// "no region" sentinels. One function, so LOD0's table and LOD-H's check compare like with like.</summary>
    private static float[] InkTableOf(IReadOnlyList<InkRegion> regions)
        => regions.Count == 0 ? [] : InkRegions.Pack(regions);

    // =================================================================================================================
    // The build (pump thread)
    // =================================================================================================================

    private static (LookSlot Slot, bool Created) SlotFor(State st, LookRecipe look)
    {
        var key = look.MeshKey;
        lock (st)
        {
            if (st.Looks.TryGetValue(key, out var have))
            {
                have.LastUse = Interlocked.Increment(ref _useCounter);
                return (have, false);
            }
            var slot = new LookSlot(key, new Lazy<LookProduct>(() => BuildLook(st, look), LazyThreadSafetyMode.ExecutionAndPublication))
            {
                LastUse = Interlocked.Increment(ref _useCounter),
            };
            st.Looks[key] = slot;
            Evict(st);
            return (slot, true);
        }
    }

    /// <summary>
    /// One look, engine-free (spec 5.5): the base body and every piece (from memory, else disk, else the mesher), the three
    /// LODs assembled, the rig from the base body's own rest. Total: an exception becomes the product's Failure, logged once,
    /// and the look never becomes an asset (the caller keeps its capsule; a miss is visible, D21).
    /// </summary>
    private static LookProduct BuildLook(State st, LookRecipe look)
    {
        try
        {
            foreach (var n in look.Notices) Notice(st, n);
            // The look's race selects its base body and every piece is built for it (spec 5.5 revision 3): a piece of
            // another race, build or head is refused by the assembler, so the two must agree, and they do by construction.
            var baseMesh = GetBase(st, look.Race, look.Build, look.Head);
            var pieces = look.Pieces.Select(p => GetPiece(st, look.Race, look.Build, look.Head, p, look.Muted)).ToArray();
            var arrays = new BodyArrays[3];
            var lod0 = AssembleLod0(st, look, baseMesh, pieces);
            arrays[0] = lod0?.Core ?? AssembleLite(st, look, baseMesh, pieces, 0);
            for (var lod = 1; lod < 3; lod++) arrays[lod] = AssembleLite(st, look, baseMesh, pieces, lod);
            Interlocked.Increment(ref _assembleCount);
            // The masks this assembly cut are part of the meshes' files (spec 5.5); a mesh whose mask set grew is written
            // again, whole, so the next process cuts none of them.
            PersistMasks(st, baseMesh);
            foreach (var p in pieces) PersistMasks(st, p);
            FlushUses(st);
            var rig = st.Assembler.Rig(baseMesh);
            var (head, headJoint) = HeadCentre(baseMesh, rig);
            return new LookProduct
            {
                Arrays = arrays, Lod0 = lod0, InkTable = lod0 is null ? [] : InkTableOf(lod0.Regions),
                Rig = rig, BaseRecipe = baseMesh.Recipe, Rest = arrays[0].Rest,
                Stats = arrays.Select(a => a.Stats).ToArray(), HeadRest = head, HeadJoint = headJoint,
                Race = look.Race, Build = look.Build, Head = look.Head,
            };
        }
        catch (Exception e)
        {
            var why = $"[people] look {look.MeshKey:x16} could not be built ({e.GetType().Name}: {e.Message}); the body keeps its capsule";
            Notice(st, why);
            return new LookProduct { Failure = why, Race = look.Race, Build = look.Build, Head = look.Head };
        }
    }

    /// <summary>
    /// LOD0 with the people channels (spec 5.12.4; F2d's AssemblePeople at level "0"): today's assembly as Core (the finish
    /// of every tiered piece written; a legacy piece untouched) and beside it CUSTOM2 (half), CUSTOM3, TANGENT and the
    /// look's INK region table, so PersonBody draws LOD0 with the look's detail material (F2e). Null, said once per look,
    /// when the channel assembly fails: LOD0 is then the lite arrays and the lite material, exactly today's look (degrade,
    /// never a capsule: a defect in the channel path must not take the people away).
    /// </summary>
    private static PeopleArrays? AssembleLod0(State st, LookRecipe look, BaseMesh baseMesh, IReadOnlyList<PieceMesh> pieces)
    {
        try
        {
            var p = st.Assembler.AssemblePeople(look, baseMesh, pieces, "0", out var notices);
            foreach (var n in notices) Notice(st, n);
            return p;
        }
        catch (Exception e)
        {
            Notice(st, $"[people] look {look.MeshKey:x16} LOD0 could not carry the detail channels ({e.GetType().Name}: {e.Message}); drawn lite");
            return null;
        }
    }

    // One LOD as today (the lite arrays: LOD1, LOD2, and LOD0 when its channels failed), its notices said.
    private static BodyArrays AssembleLite(State st, LookRecipe look, BaseMesh baseMesh, IReadOnlyList<PieceMesh> pieces, int lod)
    {
        var a = st.Assembler.Assemble(look, baseMesh, pieces, lod, out var notices);
        foreach (var n in notices) Notice(st, n);
        return a;
    }

    private static BodyArrays? BuildArms(State st, LookRecipe look)
    {
        try
        {
            var baseMesh = GetBase(st, look.Race, look.Build, look.Head);
            var pieces = look.Pieces.Select(p => GetPiece(st, look.Race, look.Build, look.Head, p, look.Muted)).ToArray();
            var arms = st.Assembler.ArmSubset(look, baseMesh, pieces, 0);
            foreach (var p in pieces) PersistMasks(st, p);
            PersistMasks(st, baseMesh);
            return arms;
        }
        catch (Exception e)
        {
            Notice(st, $"[people] arms of look {look.MeshKey:x16} could not be built ({e.GetType().Name}: {e.Message})");
            return null;
        }
    }

    /// <summary>The base body of a race, build and head (spec 5.5 revision 3: keyed <c>{race}.{build}.{head}</c>): memory,
    /// else disk, else meshed at all three LODs and written. A Planoman base reads and writes the very file it did before
    /// revision 3 (its recipe id, and so its hash, carries no race segment, D102).</summary>
    private static BaseMesh GetBase(State st, string race, string build, string head)
        => st.Bases.GetOrAdd($"{race}.{build}.{head}", k => new Lazy<BaseMesh>(() => LoadBase(st, race, build, head, out _),
                                                                                LazyThreadSafetyMode.ExecutionAndPublication)).Value;

    private static BaseMesh LoadBase(State st, string race, string build, string head, out string? cacheWarning)
    {
        cacheWarning = null;
        var recipe = st.Kit.BaseRecipe(race, build, head);
        if (!recipe.IsMiss && st.Disk is { } disk && disk.TryLoad(recipe.Hash, out cacheWarning) is { Lods.Length: 3 } hit)
        {
            var m = new BaseMesh(race, build, head, recipe, st.Cfg, hit.Lods, hit.Kinds, hit.Bands, hit.Epsilon);
            Restore(st, m, hit);
            return m;
        }
        if (cacheWarning is not null) Notice(st, cacheWarning);
        var meshed = st.Assembler.MeshBase(st.Kit, race, build, head);
        Store(st, meshed);
        return meshed;
    }

    /// <summary>One worn piece: memory (keyed by its recipe hash and the look's piece record, so two looks wearing it share
    /// the mesh and every mask cut on it), else disk, else meshed at all three LODs and written. Built for the look's race
    /// (spec 5.5 revision 3: "pieces built per race"): the race is in the recipe id and so in the hash, so one key never
    /// names two races' meshes, and a Planoman piece keeps the hash, and the file, it had.</summary>
    private static PieceMesh GetPiece(State st, string race, string build, string head, LookPiece piece, bool muted)
    {
        var built = st.Builder.Build(race, build, head, piece, muted);
        foreach (var n in built.Notices) Notice(st, n);
        return st.Pieces.GetOrAdd((built.Recipe.Hash, piece, muted),
                                  k => new Lazy<PieceMesh>(() => LoadPiece(st, race, build, head, piece, muted, built, out _),
                                                           LazyThreadSafetyMode.ExecutionAndPublication)).Value;
    }

    private static PieceMesh LoadPiece(State st, string race, string build, string head, LookPiece piece, bool muted,
                                       PieceResult built, out string? cacheWarning)
    {
        cacheWarning = null;
        if (st.Disk is { } disk && disk.TryLoad(built.Recipe.Hash, out cacheWarning) is { Lods.Length: 3 } hit)
        {
            // The flags the assembler reads are recomputed exactly as MeshPiece computes them, from the kit and the piece;
            // the file holds only what the mesher made.
            st.Context!.Kit.Pieces.TryGetValue(piece.PieceId, out var kp);
            var masks = built.InvalidReason is null && kp is { InvalidReason: null, Forms.Count: > 0 }
                        && kp.Forms.All(f => f.Kind is KitFormKind.Shell or KitFormKind.Band);
            var m = new PieceMesh(piece, muted, masks, FirstPersonOf(st, piece), built.Recipe, st.Cfg, hit.Lods, hit.Kinds, hit.Bands, hit.Epsilon);
            Restore(st, m, hit);
            return m;
        }
        if (cacheWarning is not null) Notice(st, cacheWarning);
        var meshed = st.Assembler.MeshPiece(st.Builder, race, build, head, piece, muted);
        Store(st, meshed);
        return meshed;
    }

    /// <summary>The piece's first-person cell (D37), read as LookAssembler reads it: the kit piece's own cell, the
    /// placeholder's slot default for a placeholder.</summary>
    private static bool FirstPersonOf(State st, LookPiece piece)
    {
        if (st.Context!.Kit.Pieces.TryGetValue(piece.PieceId, out var kp)) return kp.FirstPerson;
        return piece.Slot is "UPPER_ARMS" or "FOREARMS" or "HANDS" or "WRIST" or "FINGER" || piece.PieceId == "placeholder.wrist";
    }

    private static void Restore(State st, PeopleMesh m, PeopleCacheEntry hit)
    {
        foreach (var mask in hit.Masks) m.Masks.TryAdd(mask.Key, mask.Bits);
        // Revision 4: LOD0's topology, so the LOD0 chart is built from the file, not from a second meshing (LOD1 and LOD2
        // carry no channels and need none).
        RestoreTopology(st, m, "0", m.Recipe, hit, 0);
        st.StoredMasks[m] = LodMasks(m);
    }

    private static void Store(State st, PeopleMesh m)
    {
        st.StoredMasks[m] = LodMasks(m);
        if (st.Disk is not { } disk) return;
        var entry = PeopleCacheEntry.Of(m) with { Topology = [ToCached(m.TopologyOf("0")), null, null] };
        var note = disk.Store(m.Recipe.Hash, entry);
        if (!note.StartsWith("cache=new", StringComparison.Ordinal)) Notice(st, $"[people] {m.Recipe.EnemyId} {note}");
    }

    // The masks the mesh's LOD0-LOD2 file holds (PeopleCacheEntry.Fitting's rule): a mask cut at LOD-H lands in the same
    // table, and must not rewrite this file (it belongs in the .h file).
    private static int LodMasks(PeopleMesh m) => PeopleCacheEntry.CountFitting(m.Masks, [m.Lod(0), m.Lod(1), m.Lod(2)]);

    // The disk cache's use counts to cache.idx once per finished look (spec 5.12.9), off the main thread: the eviction
    // order of the next boot reads them, and one small write per look is the cost (a failed write is said once and retried
    // at the next look).
    private static void FlushUses(State st)
    {
        if (st.Disk?.FlushUses() is { } warning) Notice(st, warning);
    }

    private static void PersistMasks(State st, PeopleMesh m)
    {
        var now = LodMasks(m);
        if (st.StoredMasks.TryGetValue(m, out var stored) && stored >= now) return;
        Store(st, m);
    }

    /// <summary>The head blob's rest centre (D43's HeadWorld) as the centroid of the base body's LOD0 head vertices, in bind
    /// space, tiles, and the joint they ride (head.0). A pure function of the base mesh.</summary>
    private static (Vector3 Centre, int Joint) HeadCentre(BaseMesh b, BodyRig rig)
    {
        var a = b.Lod(0);
        var kinds = b.Kinds[0]!;
        var sum = Vector3.Zero;
        var n = 0;
        for (var v = 0; v < kinds.Length; v++)
        {
            if (kinds[v] != (byte)PeopleVertexKind.Head) continue;
            sum += a.Positions[v];
            n++;
        }
        var joint = rig.JointIds.ToList().IndexOf("head.0");
        return (n > 0 ? sum / n : new Vector3(0f, a.Rest.ApexY, 0f), Math.Max(0, joint));
    }

    // =================================================================================================================
    // The engine half (main thread)
    // =================================================================================================================

    private static LookAsset Materialise(State st, LookSlot slot, LookProduct p)
    {
        lock (st)
            if (slot.Asset is { } done) return done;
        var sw = Stopwatch.StartNew();
        var a = p.Arrays ?? throw new InvalidOperationException($"[people] look {slot.Key:x16}: arrays already released");
        var asset = new LookAsset
        {
            MeshKey = slot.Key, Race = p.Race, Build = p.Build, Head = p.Head, BaseRecipe = p.BaseRecipe!, Rig = p.Rig!,
            Lods = [Lod0Mesh(st, slot.Key, p, a[0]), PeopleAssets.ToLookMesh(a[1]), PeopleAssets.ToLookMesh(a[2])],
            Skin = PeopleAssets.ToSkin(p.Rig!), Config = st.Cfg, Rest = p.Rest!, HeadRest = p.HeadRest, HeadJoint = p.HeadJoint,
            Stats = p.Stats!, InkTable = p.InkTable,
        };
        if (Verbose)
            GD.Print($"[people] upload ms={sw.Elapsed.TotalMilliseconds.ToString("0.00", CultureInfo.InvariantCulture)} key={slot.Key:x16}");
        lock (st)
        {
            slot.Asset ??= asset;
            // The engine holds its own copy of every vertex now, so the managed arrays have no reader left.
            p.Arrays = null;
            p.Lod0 = null;
            // A look made again after an eviction while its close level is still resident (D178) gets that mesh back at
            // once: the LOD-H mesh rides the asset, and uploading it twice would spend a frame's allowance for nothing.
            if (st.LodH.TryGetValue(slot.Key, out var close) && close.Mesh is { } closeMesh) slot.Asset.LodH ??= closeMesh;
            return slot.Asset;
        }
    }

    /// <summary>
    /// LOD0's mesh (main thread): with the people channels when the look carries them (F2e's ToDetailLookMesh; PersonBody
    /// then draws it with the look's detail material), else the lite mesh. An upload that refuses the carrier (a channel
    /// array that breaks its level's contract) is said once and drawn lite from the same Core, so a channel defect costs
    /// the detail, never the person.
    /// </summary>
    private static ArrayMesh Lod0Mesh(State st, ulong key, LookProduct p, BodyArrays lite)
    {
        if (p.Lod0 is not { } channels) return PeopleAssets.ToLookMesh(lite);
        try
        {
            return PeopleAssets.ToDetailLookMesh(channels);
        }
        catch (Exception e)
        {
            Notice(st, $"[people] look {key:x16} LOD0 channels could not be uploaded ({e.GetType().Name}: {e.Message}); drawn lite");
            return PeopleAssets.ToLookMesh(channels.Core);
        }
    }

    private static void Evict(State st)
    {
        // Called under the state lock. Only finished, unpinned looks go, least recently used first; a look still building is
        // never dropped (its job would finish into nobody's slot and be built again on the next request).
        while (st.Looks.Count > MaxLooks)
        {
            LookSlot? victim = null;
            foreach (var s in st.Looks.Values)
                if (s.Pins == 0 && s.Build.IsValueCreated && (victim is null || s.LastUse < victim.LastUse)) victim = s;
            if (victim is null) return;
            st.Looks.Remove(victim.Key);
        }
    }

    private static bool OnMainThread() => OS.GetThreadCallerId() == OS.GetMainThreadId();

    /// <summary>Queues a job on the people pump. <paramref name="key"/> is the job's look (its MeshKey); a LOD-H job
    /// carries its look's rank (0 the player) so the nearest person's close level is built first.</summary>
    private static void Enqueue(Action job, ulong key, bool lodH = false, int rank = 0)
    {
        lock (QueueGate)
        {
            Pending.Add((new LodHRanking.PumpRequest(key, lodH, rank, ++_arrival), job));
            if (_pumping) return;
            _pumping = true;
        }
        // A dedicated background thread (LongRunning): the pump blocks for whole looks, and a pool thread held that long
        // is one fewer for the mesher's own Parallel.For. Background, so it never holds the game open.
        Task.Factory.StartNew(Pump, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    private static void Pump()
    {
        while (true)
        {
            Action job;
            lock (QueueGate)
            {
                if (Pending.Count == 0) { _pumping = false; return; }
                // The least pending request by the one pump order (D178): a LOD0 request queued while LOD-H requests wait
                // runs next, so a villager walking into view never waits behind a neighbour's close level. A linear scan:
                // the list holds a few dozen requests at most (a village's looks, then at most hResident LOD-H looks).
                var next = 0;
                for (var i = 1; i < Pending.Count; i++)
                    if (LodHRanking.ComparePump(Pending[i].Request, Pending[next].Request) < 0) next = i;
                job = Pending[next].Job;
                Pending.RemoveAt(next);
            }
            // Every job's own factory is total (BuildLook, BuildArms); this is the net under that net. A pump that died
            // here would leave every look queued behind this one unbuilt and its bodies capsules forever.
            try { job(); }
            catch (Exception e) { GD.PushError($"[people] a people build failed outside its own net: {e}"); }
        }
    }

    private static void Notice(State st, string text)
    {
        // Spec 4.6: each distinct notice once per process.
        if (st.Noticed.TryAdd(text, 0)) GD.PushWarning(text);
    }

    // =================================================================================================================
    // The state
    // =================================================================================================================

    private static State Ensure()
    {
        var st = Volatile.Read(ref _state);
        if (st is not null) return st;
        lock (StateGate)
        {
            if (_state is not null) return _state;
            _state = Open();
            return _state;
        }
    }

    /// <summary>
    /// Opens the library (main thread): the six configs through PeopleConfigs (the one holder), the creature-body config
    /// (BodyLibrary's when initialised, so people and enemies are meshed under one config and one key; else the library's
    /// own load, which is what PeopleLab gets, since the lab initialises no enemy library), the context, the kit, the
    /// builder, the assembler, the people shaders and the disk cache. Unavailable, with the reason, when any of the loads
    /// failed; nothing is ever half-open.
    /// </summary>
    private static State Open()
    {
        var configs = PeopleConfigs.Current;
        if (!configs.Available || configs.Kit is not { } kit || configs.Weapons is not { } weapons)
            return State.Off("people configs unavailable: " + string.Join("; ", configs.Warnings));
        var root = configs.Root;
        var cfg = BodyLibrary.Config;
        if (cfg is null)
        {
            if (root is null) return State.Off("no content root for the creature-body config");
            var (own, warning, _) = BodyConfig.Load(root);
            if (own is null) return State.Off($"creature-body config unavailable: {warning}");
            cfg = own;
        }
        RecipeDatabase? recipes = null;
        if (root is not null)
        {
            try
            {
                recipes = new RecipeDatabase();
                recipes.LoadFromFiles(root);
                // F7: the installed updates' recipes as well, as CombatWorld boots them, so an update's items read their
                // own recipes (RecipeMaterials) instead of their tier's default.
                UpdateLoader.LoadAll(root, new EquipmentDatabase(), new SkillDatabase(), new MaterialDatabase(), recipes, new TitleDatabase());
            }
            catch (Exception e)
            {
                // D56: without the recipes an item no other route names reads "unknown" and is drawn marked (D21), which
                // is visible; the people still build.
                GD.PushWarning($"[people] recipes unavailable for material hints ({e.GetType().Name}: {e.Message})");
                recipes = null;
            }
        }
        var (created, ctxNotices) = LookContext.Create(configs.Gear, kit, weapons, configs.Palette, configs.Npc, VisualTheme.Rows,
                                                       WeaponFxConfig.Current, recipes, root);
        // Review 2 (RV4R2-10, note N6): the game's context carries the shared detail library and the layered armor's
        // config, as PeopleLab's figures and the headless modes do, through WithPaths, with BOTH strangler paths left
        // Legacy (D157): the game draws today's looks until a cut-over (AR8, WE9) makes the new path the default. Details
        // is null exactly when gear-details.json did not load (PeopleConfigs printed why, once).
        // Layers is the holder's own member (PeopleConfigSet.Layers, declared null by JF so that this frozen file never
        // needs an edit): null until AR1a fills it with the layered files' load, which then reaches every game look here.
        var ctx = created.WithPaths(GearPathMode.Legacy, HeldPathMode.Legacy, configs.Details, configs.Layers);
        // VS2m (FOLD_IN 3.5): the modifier stack's catalog rides the one context, loaded ONCE here over the visual rows the
        // context already carries, so the armor and held adapters (VS3a, VS3h) resolve against the very catalog the cache
        // key hashes (PeopleCacheKey.Registry lists the same files) and never load their own. Carrying it changes no byte
        // today: nothing reads it yet, and an identity resolution writes no mods segment (LookRecipe.ModsHash). Its load
        // errors and review notices are the session's notices, printed once below; a refused row refuses only itself.
        var (mods, modsNotices) = LookContext.LoadMods(root, VisualTheme.Rows);
        ctx = ctx.WithMods(mods);
        var peopleKit = new PeopleKit(kit, cfg, VisualTheme.Rows, Par);
        var builder = new PieceBuilder(peopleKit, configs.Palette, configs.Npc.Muted);
        // The assembler reads the detail library for a tiered piece's finish, its field pattern and the look's INK region
        // cap (F2d); a legacy look assembles exactly as before whether or not it is set.
        var assembler = new LookAssembler(kit, cfg, configs.Palette, configs.Npc.Muted, configs.Gear.SlotCodes, Par) { Details = configs.Details };
        PeopleShaders.Configure(cfg, configs.Palette, configs.Gear, kit);
        // The detail library's numbers into the detail variants' tables (the ink role factors, the tier edge highlight,
        // the grain anisotropy; spec 3.7.4, 3.7.8, 3.7.6). Without this call every game look's INK and edge highlight draw
        // nothing - the details sheet was the only caller (review of F2e, major 3; wired by JF). A library that did not
        // load leaves the tables unset, and PeopleShaders says so once when the first detail material is made.
        if (configs.Details is { } details) PeopleShaders.ConfigureDetails(details);
        var (configHash, keyWarning) = ComposeKey(cfg, kit, root);
        var ranking = RankingOf(configs.Details, out var rankWarning);
        var disk = keyWarning is null ? OpenDisk(configHash, kit.KitVersion) : null;
        var st = new State(cfg, ctx, peopleKit, builder, assembler, disk, configHash, ranking);
        foreach (var n in ctxNotices) Notice(st, n);
        foreach (var n in modsNotices) Notice(st, n);
        if (keyWarning is not null) Notice(st, keyWarning);
        if (rankWarning is not null) Notice(st, rankWarning);
        return st;
    }

    // The detail atlas's hash, computed once per process over the process's one atlas (DetailAtlas.Current, which the GPU
    // texture and the assembler's tail bake read too: one build per session, JF), or the reason it could not be.
    private static readonly Lazy<(ulong Hash, string? Why)> AtlasHash = new(() =>
    {
        try { return (DetailAtlas.Hash(DetailAtlas.Current), null); }
        catch (Exception e) { return (0UL, $"{e.GetType().Name}: {e.Message}"); }
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>
    /// The people cache key of this session (spec 5.12.9): <see cref="PeopleCacheKey.Compose"/> over the body config's hash
    /// (<c>BodyLibrary.ConfigHash</c>: every config block and the compiled code), kitVersion, MaskVersion, the registry of
    /// gear config files under the content root (<see cref="PeopleCacheKey.Gather"/>) and the detail atlas's hash. When the
    /// atlas cannot be built the key cannot be formed, so the answer is a warning instead of a key: the disk cache is then
    /// OFF for the session (said once), never keyed without the atlas, because a key that silently skipped an input is the
    /// stale-cache bug the key exists to prevent (fact 55).
    /// </summary>
    private static (ulong Key, string? Warning) ComposeKey(BodyConfig cfg, KitCatalog kit, string? root)
    {
        var (atlas, why) = AtlasHash.Value;
        if (why is not null)
            return (0UL, $"[people] disk cache off: the detail atlas could not be built for the cache key ({why})");
        return (PeopleCacheKey.Compose(BodyLibrary.ConfigHash(cfg), kit.KitVersion, LookAssembler.MaskVersion,
                                       PeopleCacheKey.Gather(root), atlas), null);
    }

    /// <summary>
    /// The LOD-H ranking of this session from gear-details.json's <c>levels</c> (hResident, hTiles, hLeaveTiles,
    /// hStealTiles; API.md section 9 item 11): every number is the file's, none is written here. Null, with the reason,
    /// when the library did not load or its numbers are inconsistent: then no body ranks and every body draws LOD0, which
    /// is today's look, said once.
    /// </summary>
    private static LodHRanking? RankingOf(GearDetailsConfig? details, out string? warning)
    {
        warning = null;
        if (details is null)
        {
            warning = "[people] LOD-H off: gear-details.json did not load, so its levels are unknown; every body draws LOD0";
            return null;
        }
        var l = details.Levels;
        try
        {
            return new LodHRanking(l.HResident, (float)l.HTiles, (float)l.HLeaveTiles, (float)l.HStealTiles);
        }
        catch (ArgumentOutOfRangeException e)
        {
            warning = $"[people] LOD-H off: gear-details.json levels are inconsistent ({e.Message}); every body draws LOD0";
            return null;
        }
    }

    /// <summary>
    /// Opens the disk cache under user://people_cache/ (spec 5.5) and reports it (spec 5.12.9): one boot line,
    /// <c>[people] cache files=&lt;n&gt; bytes=&lt;b&gt; stale=&lt;s&gt;</c>, always (a cache that only grows is the failure the
    /// line exists to show), then the soft cap enforced once (stale files first, then the least used; one summary line when
    /// anything went, each file under PEOPLE_VERBOSE, and every file that could not be evicted as a warning).
    /// </summary>
    private static PeopleDiskCache? OpenDisk(ulong configHash, int kitVersion)
    {
        if (System.Environment.GetEnvironmentVariable("PEOPLE_CACHE") == "0")
        {
            GD.Print("[people] disk cache off (PEOPLE_CACHE=0)");
            return null;
        }
        if (!PeopleDiskCache.LayoutSupported)
        {
            GD.PushWarning("[people] disk cache off: this machine's vector layout is not the one the cache stores");
            return null;
        }
        try
        {
            var dir = ProjectSettings.GlobalizePath("user://people_cache");
            Directory.CreateDirectory(dir);
            var disk = new PeopleDiskCache(dir, configHash, kitVersion);
            var census = disk.Report();
            GD.Print(string.Create(CultureInfo.InvariantCulture,
                                   $"[people] cache files={census.Files} bytes={census.Bytes} stale={census.Stale}"));
            if (disk.IndexWarning is { } indexWarning) GD.PushWarning(indexWarning);
            var (evicted, freed, lines) = disk.Enforce(PeopleDiskCache.SoftCapBytes);
            if (evicted > 0)
                GD.Print(string.Create(CultureInfo.InvariantCulture,
                    $"[people] cache evicted files={evicted} bytes={freed} (soft cap {PeopleDiskCache.SoftCapBytes}: stale first, then least used)"));
            foreach (var line in lines)
            {
                if (!line.StartsWith("[people] cache evicted ", StringComparison.Ordinal)) GD.PushWarning(line);
                else if (Verbose) GD.Print(line);
            }
            return disk;
        }
        catch (Exception e)
        {
            GD.PushWarning($"[people] disk cache off: {e.GetType().Name}: {e.Message}");
            return null;
        }
    }

    private sealed class State
    {
        public State(BodyConfig cfg, LookContext ctx, PeopleKit kit, PieceBuilder builder, LookAssembler assembler,
                     PeopleDiskCache? disk, ulong configHash, LodHRanking? ranking)
        {
            Cfg = cfg; Context = ctx; Kit = kit; Builder = builder; Assembler = assembler; Disk = disk; ConfigHash = configHash;
            Ranking = ranking;
        }

        private State(string why)
        {
            Unavailable = why;
            Cfg = null!; Kit = null!; Builder = null!; Assembler = null!;
        }

        public static State Off(string why)
        {
            GD.PushWarning($"[people] people unavailable: {why}");
            return new State(why);
        }

        public readonly string? Unavailable;
        public readonly BodyConfig Cfg;
        public readonly LookContext? Context;
        public readonly PeopleKit Kit;
        public readonly PieceBuilder Builder;
        public readonly LookAssembler Assembler;
        public readonly PeopleDiskCache? Disk;
        public readonly ulong ConfigHash;
        // LOD-H by priority (D178): null when gear-details.json's levels are unavailable (then nobody ranks). The ranking,
        // this frame's submissions and the LOD-H slots (by look MeshKey) are guarded by the state's own lock; the
        // ranking and the uploads run on the main thread only.
        public readonly LodHRanking? Ranking;
        public readonly LodHRanking.UploadGate LodHGate = new();
        public readonly List<(LodHRanking.Candidate Candidate, LookRecipe Look)> Submitted = new();
        public long SubmitFrame = -1;
        public readonly Dictionary<ulong, LodHSlot> LodH = new();
        public readonly ConcurrentDictionary<string, Lazy<BaseMesh>> Bases = new(StringComparer.Ordinal);
        public readonly ConcurrentDictionary<(ulong Hash, LookPiece Piece, bool Muted), Lazy<PieceMesh>> Pieces = new();
        public readonly ConcurrentDictionary<PeopleMesh, int> StoredMasks = new(ReferenceEqualityComparer.Instance);
        // Revision 4 (F2f): each mesh's detail levels, filled once per (mesh, level letter) for the process's life (the
        // mesh's slot takes one fill, PeopleMesh.SetLevel), and the masks each level's file was last written with.
        public readonly ConcurrentDictionary<(PeopleMesh Mesh, string Level), Lazy<bool>> Levels = new();
        public readonly ConcurrentDictionary<(PeopleMesh Mesh, string Level), int> StoredLevelMasks = new();
        public readonly ConcurrentDictionary<string, byte> Noticed = new(StringComparer.Ordinal);
        // A race's pose numbers, built once and shared by reference (see the file comment).
        public readonly ConcurrentDictionary<string, PeopleMotion> Motions = new(StringComparer.Ordinal);
        public readonly ConcurrentDictionary<(string Race, float Out, float Back), PeopleWings> Wings = new();
        // Guarded by the state's own lock.
        public readonly Dictionary<ulong, LookSlot> Looks = new();
        public readonly Dictionary<string, ArmsSlot> Arms = new(StringComparer.Ordinal);
        public readonly Dictionary<ulong, HeldSlot> Held = new();
    }

    private sealed class LookSlot(ulong key, Lazy<LookProduct> build)
    {
        public readonly ulong Key = key;
        public readonly Lazy<LookProduct> Build = build;
        public LookAsset? Asset;
        public int Pins;
        public long LastUse;
    }

    private sealed class ArmsSlot(Lazy<BodyArrays?> build)
    {
        public readonly Lazy<BodyArrays?> Build = build;
        public ArrayMesh? Mesh;
    }

    /// <summary>One look's close level while a body wearing it ranks (D178): built on the pump at its best body's rank,
    /// uploaded once on the main thread, dropped the frame no ranked body wears it.</summary>
    private sealed class LodHSlot(ulong key, int rank)
    {
        public readonly ulong Key = key;
        public int Rank = rank;
        public Lazy<PeopleArrays?>? Build;
        public ArrayMesh? Mesh;
        // The build or the upload failed (said once): the look's bodies keep LOD0, and the slot is not retried while the
        // look keeps ranking, so a defect costs one notice, not one build per frame.
        public bool Failed;
    }

    private sealed class HeldSlot(ArrayMesh? mesh)
    {
        public readonly ArrayMesh? Mesh = mesh;
        public long LastUse;
    }

    /// <summary>The engine-free result of one look's build.</summary>
    private sealed class LookProduct
    {
        public BodyArrays[]? Arrays;
        // Revision 4 (F2f): LOD0 with the people channels (spec 5.12.4: CUSTOM2 half, CUSTOM3, TANGENT; F2d's carrier), or
        // null when the channel assembly failed and LOD0 is the lite arrays in Arrays[0]; and the look's INK region table
        // as its material carries it (empty for a look with none).
        public PeopleArrays? Lod0;
        public float[] InkTable = [];
        public BodyRig? Rig;
        public BodyRecipe? BaseRecipe;
        public BodyRestGeometry? Rest;
        public BodyMeshStats[]? Stats;
        public Vector3 HeadRest;
        public int HeadJoint;
        public required string Race;
        public required string Build;
        public required string Head;
        public string? Failure;
    }

    // =================================================================================================================
    // PEOPLE_CACHE_SELFTEST (spec 5.5 "The engine check", T27's engine half)
    // =================================================================================================================

    /// <summary>
    /// The engine check of the disk cache (spec 5.5), run by PeopleLab under PEOPLE_CACHE_SELFTEST=1, through the library's
    /// own load path and the real user:// directory and key:
    /// <list type="number">
    /// <item>builds one piece (the first piece of the player's bare look, freshly meshed) and writes it;</item>
    /// <item>flips one payload byte of the written file (its last byte, which lies in data no mesh hash covers, so only the
    ///   checksum can see it);</item>
    /// <item>reads it back through the library's own cache object, as LoadPiece does first: the corruption must be REPORTED
    ///   and the file DELETED at once; then LoadPiece, the path every look takes, must find the miss, REBUILD the piece and
    ///   write it again (a further load must hit and decode to the fresh mesh's hashes);</item>
    /// <item>edits one mesher config value (newtonSteps + 1) on a freshly loaded copy of the creature-body config and
    ///   recomputes the people key, which must MOVE.</item>
    /// <item>REVISION 4 (spec 5.12.9, task F2f): THE EVICTION ORDER on the engine path, in a scratch directory beside the real
    ///   files (user://people_cache/selftest_evict/, deleted after): the piece written under two current recipe names and
    ///   once under a superseded key; the first current name read back twice (two counted uses); the counts flushed to
    ///   cache.idx and read by a NEW cache object, as the next boot reads them; then the cap set to one file's size must
    ///   evict exactly the stale file first and the less used current file second, and keep the most used one.</item>
    /// <item>review 2 (RV4R2-10): the game's context carries the detail library whenever gear-details.json exists.</item>
    /// <item>VS2m (FOLD_IN 3.5): the game's context carries the modifier catalog whenever visual-designs.json exists, and
    ///   its player copy (<see cref="LookContext.AsPlayer"/>, which every player look reads) carries the SAME catalog
    ///   instance: <c>mods=loaded</c>, <c>MISSING</c> (the file is there and the context or its player copy lacks it, or
    ///   holds another copy) or <c>absent</c> (no file, nothing to carry).</item>
    /// <item>REVISION 4 (spec 5.12.1, 5.12.9; F2f): THE CLOSE LEVEL through the library's own path - the player's bare look
    ///   built at LOD-H exactly as a ranked body's job builds it (BuildLookH: the .h variants, the level meshes, the channel
    ///   assembly), its carrier checked against the float-channel contract, the base body's one-level .h file read back
    ///   from disk with its topology and its mesh hash, and the carrier uploaded through the detail upload on this (main)
    ///   thread. Off (and passing) only when gear-details.json is absent, so there is no LOD-H to test.</item>
    /// <item>FW5 (note N21): the held cache's four levels (<see cref="HeldLevelSelfTest"/>): four distinct keys per item,
    ///   the V key unmoved, a fifth level refused.</item>
    /// </list>
    /// Returns the verdict line; never throws (an exception is a FAIL naming it).
    /// </summary>
    internal static string CacheSelfTest()
    {
        const string Head = "[people-cache-selftest] ";
        try
        {
            var st = Ensure();
            if (st.Unavailable is { } why) return Head + "RESULT FAIL people unavailable: " + why;
            if (st.Disk is not { } disk) return Head + "RESULT FAIL the disk cache is off (PEOPLE_CACHE=0 or no user:// directory)";
            var ctx = st.Context!;
            var look = PlayerLook.For(new EquipmentManager(), default, ctx);
            if (look.Pieces.Count == 0) return Head + "RESULT FAIL the player's bare look has no piece to build";
            var piece = look.Pieces[0];
            var built = st.Builder.Build(look.Race, look.Build, look.Head, piece, look.Muted);
            var fresh = st.Assembler.MeshPiece(st.Builder, look.Race, look.Build, look.Head, piece, look.Muted);
            var hash = built.Recipe.Hash;
            var path = disk.PathOf(hash);
            var note = disk.Store(hash, PeopleCacheEntry.Of(fresh));
            if (!note.StartsWith("cache=new", StringComparison.Ordinal) || !File.Exists(path))
                return Head + $"RESULT FAIL the piece {piece.PieceId} was not written ({note})";

            var bytes = File.ReadAllBytes(path);
            bytes[^1] ^= 0x5A;
            File.WriteAllBytes(path, bytes);

            // The read LoadPiece makes first, on the library's own cache object: the flip must be reported and the file
            // gone at once - checked here, before anything can write the key again, so "deleted" cannot be mistaken for
            // the rebuild overwriting it.
            var refused = disk.TryLoad(hash, out var warning);
            var reported = refused is null && warning is not null && warning.Contains("REJECTED", StringComparison.Ordinal);
            var deleted = reported && !File.Exists(path);
            // Then the path every look takes: a miss now, so LoadPiece meshes the piece and writes it again, and the rebuilt
            // file must load and decode to the very meshes a fresh build gives.
            var reloaded = LoadPiece(st, look.Race, look.Build, look.Head, piece, look.Muted, built, out var rebuildWarning);
            var again = disk.TryLoad(hash, out var againWarning);
            var rebuilt = rebuildWarning is null && again is not null && againWarning is null
                          && Enumerable.Range(0, 3).All(l => again.Lods[l].ComputeHash() == fresh.Lod(l).ComputeHash()
                                                             && reloaded.Lod(l).ComputeHash() == fresh.Lod(l).ComputeHash());

            if (st.Context!.Kit is not { } kit || PeopleConfigs.Current.Root is not { } root)
                return Head + "RESULT FAIL no kit or content root to recompute the key";
            var (copy, cfgWarning, _) = BodyConfig.Load(root);
            if (copy is null) return Head + $"RESULT FAIL the creature-body config would not reload: {cfgWarning}";
            // The key exactly as Open composed it (the registry under the content root and the atlas hash), over the copy.
            ulong Key(BodyConfig c) => ComposeKey(c, kit, root).Key;
            var before = Key(copy);
            copy.Mesher.NewtonSteps += 1;
            var after = Key(copy);
            // The reloaded copy, unedited, must give the library's own key: otherwise "moved" could be the reload, not the edit.
            var moves = before == st.ConfigHash && after != before;

            var (order, orderWhy) = EvictionSelfTest(disk, hash, PeopleCacheEntry.Of(fresh));
            // Review 2: the context carries the detail library whenever its file is there (PeopleConfigs loads it, the
            // context takes it through WithPaths). A file present and a context without it is the defect this catches.
            var detailsFile = File.Exists(Path.Combine(root, "Definitions.JSON", GearDetailsConfig.FileName));
            var details = ctx.Details is not null ? "loaded" : detailsFile ? "MISSING" : "absent";
            // VS2m: the same check for the modifier catalog, on the context AND its player copy, by reference, because a
            // copy that rebuilt or dropped the catalog is exactly the defect (a player look resolved against another one).
            var designsFile = File.Exists(Path.Combine(root, "Definitions.JSON", Game1.Core.Looks.Modifiers.ModifierCatalog.DesignsFile));
            var mods = ctx.Mods is { } m && ReferenceEquals(ctx.AsPlayer.Mods, m) ? "loaded" : designsFile ? "MISSING" : "absent";

            var (closeOk, close, closeWhy) = LodHSelfTest(st, disk, look);
            var (levelsOk, levels, levelsWhy) = HeldLevelSelfTest();

            var line = Head + $"corrupt={(reported ? "reported" : "missed")} deleted={(deleted ? "yes" : "no")} " +
                       $"rebuilt={(rebuilt ? "yes" : "no")} confighash-moves={(moves ? "yes" : "no")} " +
                       $"evict-order={(order ? "stale,least-used" : "WRONG")} details={details} mods={mods} {close} {levels}";
            var pass = reported && deleted && rebuilt && moves && order && details != "MISSING" && mods != "MISSING" && closeOk && levelsOk;
            return line + (pass ? " RESULT PASS" : $" RESULT FAIL piece={piece.PieceId} warning={warning ?? "none"} reload={againWarning ?? "ok"} key={st.ConfigHash:x16}/{before:x16}/{after:x16} evict={orderWhy} lodh={closeWhy} heldlevels={levelsWhy}");
        }
        catch (Exception e)
        {
            return Head + $"RESULT FAIL {e.GetType().Name}: {e.Message}";
        }
    }

    /// <summary>
    /// FW5 (review-2 note N21): the held-level half of the self-test, run in the engine on the real members (the xunit
    /// half, PeopleLibraryHeldTests, cannot link this file and pins the source instead): one item's four level keys
    /// (<see cref="HeldKeyAt"/>) are four distinct keys, none the item's own; the 'v' key equals <see cref="HeldKeyV"/>
    /// byte for byte (the V key does not move); and a level outside the four is refused with the typed throw before any
    /// hash or cache is touched. Returns whether it held, the verdict word (<c>heldlevels=four,v-equal,refused</c>) and
    /// what failed. The fixture (red once, FW5w's record): the guard in HeldKeyAt removed makes the third word WRONG.
    /// </summary>
    private static (bool Ok, string Words, string Why) HeldLevelSelfTest()
    {
        const ulong probe = 0x0123456789abcdefUL;
        var keys = new[] { HeldKeyAt(probe, HeldLevel0), HeldKeyAt(probe, HeldLevel1), HeldKeyAt(probe, HeldLevel2), HeldKeyAt(probe, HeldLevelV) };
        var four = keys.Distinct().Count() == 4 && !keys.Contains(probe);
        var vEqual = HeldKeyAt(probe, HeldLevelV) == HeldKeyV(probe);
        bool refused;
        try { HeldKeyAt(probe, '3'); refused = false; }
        catch (ArgumentOutOfRangeException) { refused = true; }
        var words = $"heldlevels={(four ? "four" : "WRONG")},{(vEqual ? "v-equal" : "WRONG")},{(refused ? "refused" : "WRONG")}";
        var why = four && vEqual && refused ? "ok"
            : $"keys={string.Join("/", keys.Select(k => k.ToString("x16", CultureInfo.InvariantCulture)))} v={HeldKeyV(probe):x16} refused={refused}";
        return (four && vEqual && refused, words, why);
    }

    /// <summary>
    /// The LOD-H half of the self-test (spec 5.12.1, 5.12.9): the close level of <paramref name="look"/> through BuildLookH,
    /// the one path a ranked body's pump job takes; then its carrier, its base body's .h file and its upload. Returns
    /// whether it held, the verdict words for the line (<c>lodh=built verts=&lt;n&gt; file=yes upload=yes ms=&lt;t&gt;</c>; the
    /// time is diagnostic) and what failed. The build time is printed because B11 budgets it (the LOD-H base body takes
    /// 160-470 ms cold, and a second process must read it from the file instead).
    /// </summary>
    private static (bool Ok, string Words, string Why) LodHSelfTest(State st, PeopleDiskCache disk, LookRecipe look)
    {
        if (st.Ranking is null || st.Context!.Details is not { } details)
            return (st.Context?.Details is null, "lodh=off", "the ranking is off although the detail library loaded");
        try
        {
            var sw = Stopwatch.StartNew();
            var arrays = BuildLookH(st, look);
            var ms = sw.Elapsed.TotalMilliseconds;
            if (arrays is null) return (false, "lodh=FAILED", "BuildLookH gave nothing (its notice says why)");
            var n = arrays.Core.Positions.Length;
            var carrier = arrays.Level == "h" && n > 0 && arrays.Custom2.Length == 16 * n && arrays.Custom3.Length == 4 * n
                          && arrays.Uv.Length == 2 * n && arrays.Uv2.Length == 2 * n && arrays.Tangent.Length == 4 * n;
            var variant = LevelVariant.For(GearGrammar.DetailLevel.LodH, details.Levels);
            var baseH = st.Kit.BaseRecipe(look.Race, look.Build, look.Head, variant);
            var inMemory = GetBase(st, look.Race, look.Build, look.Head).LevelOf(Letter(variant));
            var file = disk.TryLoad(baseH.Hash, out var fileWarning) is { Lods.Length: 1 } hit
                       && hit.Topology.Count == 1 && hit.Topology[0] is not null
                       && inMemory is not null && hit.Lods[0].ComputeHash() == inMemory.Arrays.ComputeHash();
            var mesh = PeopleAssets.ToDetailLookMesh(arrays);
            var upload = PeopleAssets.HasDetailChannels(mesh) && mesh.GetSurfaceCount() == 1;
            var words = string.Create(CultureInfo.InvariantCulture,
                $"lodh=built verts={n} carrier={(carrier ? "ok" : "WRONG")} file={(file ? "yes" : "no")} upload={(upload ? "yes" : "no")} ms={ms:0}");
            return (carrier && file && upload, words, file ? "" : $"the base body's .h file did not read back ({fileWarning ?? "absent or another shape"})");
        }
        catch (Exception e)
        {
            return (false, "lodh=FAILED", $"{e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>
    /// The eviction half of the self-test (spec 5.12.9): in <c>selftest_evict/</c> beside the real cache files, with the
    /// real key, the real entry and the real file I/O. Returns whether the order held, and what was seen when it did not.
    /// The scratch directory is deleted after, whatever happened, so the real cache is never the test's subject.
    /// </summary>
    private static (bool Ok, string Why) EvictionSelfTest(PeopleDiskCache real, ulong hash, PeopleCacheEntry entry)
    {
        var dir = Path.Combine(real.Directory, "selftest_evict");
        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            Directory.CreateDirectory(dir);
            var cache = new PeopleDiskCache(dir, real.ConfigHash, real.KitVersion);
            var superseded = new PeopleDiskCache(dir, real.ConfigHash ^ 1UL, real.KitVersion);
            var (most, less, stale) = (hash, hash ^ 0x5555UL, hash ^ 0xAAAAUL);
            foreach (var (c, h) in new[] { (cache, most), (cache, less), (superseded, stale) })
                if (!c.Store(h, entry).StartsWith("cache=new", StringComparison.Ordinal))
                    return (false, $"could not write {c.FileName(h)}");
            // Two hits on the first current name: it is the most used (3 counts: its write and two reads); the other
            // current name has its write only (1); the stale one is never read again by this key.
            for (var i = 0; i < 2; i++)
                if (cache.TryLoad(most, out var w) is null) return (false, $"a hit missed ({w ?? "no warning"})");
            if (cache.FlushUses() is { } flush) return (false, flush);
            superseded.FlushUses();
            // A NEW cache object reads the counts from cache.idx, as the next boot would.
            var next = new PeopleDiskCache(dir, real.ConfigHash, real.KitVersion);
            if (next.IndexWarning is { } iw) return (false, iw);
            var size = new FileInfo(next.PathOf(most)).Length;
            var (evicted, _, lines) = next.Enforce(size);
            var want = new[]
            {
                $"[people] cache evicted {superseded.FileName(stale)} stale",
                $"[people] cache evicted {next.FileName(less)} uses=1",
            };
            var ok = evicted == 2 && lines.SequenceEqual(want) && File.Exists(next.PathOf(most));
            return (ok, ok ? "" : string.Join(" | ", lines));
        }
        catch (Exception e)
        {
            return (false, $"{e.GetType().Name}: {e.Message}");
        }
        finally
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
            catch (Exception) { /* a scratch directory left behind holds no current key's file the game reads */ }
        }
    }
}
