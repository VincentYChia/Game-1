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

    // The pump: one dedicated thread, one queue (see the file comment).
    private static readonly object QueueGate = new();
    private static readonly Queue<Action> Pending = new();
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
        if (created) Enqueue(() => { _ = slot.Build.Value; });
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
        if (created) Enqueue(() => { _ = slot.Build.Value; });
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
        if (created) Enqueue(() => { _ = slot.Build.Value; });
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
            mesh = PeopleAssets.ToStaticMesh(build());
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
            for (var lod = 0; lod < 3; lod++)
            {
                arrays[lod] = st.Assembler.Assemble(look, baseMesh, pieces, lod, out var notices);
                foreach (var n in notices) Notice(st, n);
            }
            Interlocked.Increment(ref _assembleCount);
            // The masks this assembly cut are part of the meshes' files (spec 5.5); a mesh whose mask set grew is written
            // again, whole, so the next process cuts none of them.
            PersistMasks(st, baseMesh);
            foreach (var p in pieces) PersistMasks(st, p);
            var rig = st.Assembler.Rig(baseMesh);
            var (head, headJoint) = HeadCentre(baseMesh, rig);
            return new LookProduct
            {
                Arrays = arrays, Rig = rig, BaseRecipe = baseMesh.Recipe, Rest = arrays[0].Rest,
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
        if (!recipe.IsMiss && st.Disk is { } disk && disk.TryLoad(recipe.Hash, out cacheWarning) is { } hit)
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
        if (st.Disk is { } disk && disk.TryLoad(built.Recipe.Hash, out cacheWarning) is { } hit)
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
        st.StoredMasks[m] = m.Masks.Count;
    }

    private static void Store(State st, PeopleMesh m)
    {
        st.StoredMasks[m] = m.Masks.Count;
        if (st.Disk is not { } disk) return;
        var note = disk.Store(m.Recipe.Hash, PeopleCacheEntry.Of(m));
        if (!note.StartsWith("cache=new", StringComparison.Ordinal)) Notice(st, $"[people] {m.Recipe.EnemyId} {note}");
    }

    private static void PersistMasks(State st, PeopleMesh m)
    {
        var now = m.Masks.Count;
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
            Lods = [PeopleAssets.ToLookMesh(a[0]), PeopleAssets.ToLookMesh(a[1]), PeopleAssets.ToLookMesh(a[2])],
            Skin = PeopleAssets.ToSkin(p.Rig!), Config = st.Cfg, Rest = p.Rest!, HeadRest = p.HeadRest, HeadJoint = p.HeadJoint,
            Stats = p.Stats!,
        };
        if (Verbose)
            GD.Print($"[people] upload ms={sw.Elapsed.TotalMilliseconds.ToString("0.00", CultureInfo.InvariantCulture)} key={slot.Key:x16}");
        lock (st)
        {
            slot.Asset ??= asset;
            // The engine holds its own copy of every vertex now, so the managed arrays have no reader left.
            p.Arrays = null;
            return slot.Asset;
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

    private static void Enqueue(Action job)
    {
        lock (QueueGate)
        {
            Pending.Enqueue(job);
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
                job = Pending.Dequeue();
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
            }
            catch (Exception e)
            {
                // D56: without the recipes an item no other route names reads "unknown" and is drawn marked (D21), which
                // is visible; the people still build.
                GD.PushWarning($"[people] recipes unavailable for material hints ({e.GetType().Name}: {e.Message})");
                recipes = null;
            }
        }
        var (ctx, ctxNotices) = LookContext.Create(configs.Gear, kit, weapons, configs.Palette, configs.Npc, VisualTheme.Rows,
                                                   WeaponFxConfig.Current, recipes, root);
        var peopleKit = new PeopleKit(kit, cfg, VisualTheme.Rows, Par);
        var builder = new PieceBuilder(peopleKit, configs.Palette, configs.Npc.Muted);
        var assembler = new LookAssembler(kit, cfg, configs.Palette, configs.Npc.Muted, configs.Gear.SlotCodes, Par);
        PeopleShaders.Configure(cfg, configs.Palette, configs.Gear, kit);
        var configHash = PeopleCacheKey.Compose(BodyLibrary.ConfigHash(cfg), kit.KitVersion, LookAssembler.MaskVersion,
                                                configs.KitBytes, configs.WeaponBytes, configs.PaletteBytes);
        var st = new State(cfg, ctx, peopleKit, builder, assembler, OpenDisk(configHash, kit.KitVersion), configHash);
        foreach (var n in ctxNotices) Notice(st, n);
        return st;
    }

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
            if (Verbose)
            {
                var (files, bytes) = disk.Census();
                GD.Print($"[people] cache files={files} bytes={bytes}");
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
                     PeopleDiskCache? disk, ulong configHash)
        {
            Cfg = cfg; Context = ctx; Kit = kit; Builder = builder; Assembler = assembler; Disk = disk; ConfigHash = configHash;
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
        public readonly ConcurrentDictionary<string, Lazy<BaseMesh>> Bases = new(StringComparer.Ordinal);
        public readonly ConcurrentDictionary<(ulong Hash, LookPiece Piece, bool Muted), Lazy<PieceMesh>> Pieces = new();
        public readonly ConcurrentDictionary<PeopleMesh, int> StoredMasks = new(ReferenceEqualityComparer.Instance);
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

    private sealed class HeldSlot(ArrayMesh? mesh)
    {
        public readonly ArrayMesh? Mesh = mesh;
        public long LastUse;
    }

    /// <summary>The engine-free result of one look's build.</summary>
    private sealed class LookProduct
    {
        public BodyArrays[]? Arrays;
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
            var configs = PeopleConfigs.Current;
            ulong Key(BodyConfig c) => PeopleCacheKey.Compose(BodyLibrary.ConfigHash(c), kit.KitVersion, LookAssembler.MaskVersion,
                                                              configs.KitBytes, configs.WeaponBytes, configs.PaletteBytes);
            var before = Key(copy);
            copy.Mesher.NewtonSteps += 1;
            var after = Key(copy);
            // The reloaded copy, unedited, must give the library's own key: otherwise "moved" could be the reload, not the edit.
            var moves = before == st.ConfigHash && after != before;

            var line = Head + $"corrupt={(reported ? "reported" : "missed")} deleted={(deleted ? "yes" : "no")} " +
                       $"rebuilt={(rebuilt ? "yes" : "no")} confighash-moves={(moves ? "yes" : "no")}";
            var pass = reported && deleted && rebuilt && moves;
            return line + (pass ? " RESULT PASS" : $" RESULT FAIL piece={piece.PieceId} warning={warning ?? "none"} reload={againWarning ?? "ok"} key={st.ConfigHash:x16}/{before:x16}/{after:x16}");
        }
        catch (Exception e)
        {
            return Head + $"RESULT FAIL {e.GetType().Name}: {e.Message}";
        }
    }
}
