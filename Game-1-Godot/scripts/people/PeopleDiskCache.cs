using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Godot;

namespace Game1.Godot;

// Engine-free (PEOPLE_AND_GEAR_BUILD_SPEC 5.5 "The file", task W2b): Godot math types only, no GD.* call, no Node, no
// ProjectSettings; it reads and writes an ABSOLUTE directory the caller hands it (the game passes the globalized
// user://people_cache/, PeopleDiskCacheTests a temporary directory). Linked into both visual test projects by the
// scripts/people/*.cs wildcard. It reads no clock except to leave a young temp file alone (housekeeping, never a mesh).
//
// REVISION 4 (spec 5.12.9, task F2f): the soft cap and its eviction order, the persisted use counter (cache.idx) and the
// census with its stale count. A piece with LOD-H and channels is about 150-250 KB, and every gear-file edit or code
// rebuild moves the key (BodyLibrary.ConfigHash folds the assemblies' module version ids, fact 173), so without a cap the
// directory only grows; without an order the cap would have nothing to order by (fact 173, review RV4R-30).

/// <summary>One mask a shell casts on the cached mesh (spec 5.3): its key (PieceBuilder.MaskKey: the outer piece's recipe
/// hash, the LOD, LookAssembler.MaskVersion), the LOD it was cut at, and one bit per triangle of that LOD.</summary>
public readonly record struct PeopleCachedMask(ulong Key, int Lod, ulong[] Bits);

/// <summary>
/// The mesher's per-vertex side of one cached level (revision 4, spec 5.12.3-5.12.4; task F2f), exactly as the cache
/// stores it: the owning part of each vertex, the second-nearest MASS part (-1 for none), the distances d1 and d2 to them
/// (plan units; NaN on DETAIL vertices), the first DETAIL vertex and the level's cell in plan units.
///
/// WHY THE CACHE KEEPS IT. The surface chart (the CUSTOM2/CUSTOM3 channels every LOD0 and LOD-H look now carries) is
/// built from these arrays, and the mesher is their only source: a mesh read back from disk without them would have to be
/// meshed AGAIN, once per process, just to recover them (the assembler's fallback), so the disk cache would save nothing
/// on exactly the boots it exists for. They are a few bytes per vertex beside arrays already stored, and a pure function
/// of the same recipe, so they are cached with it. Plain arrays here (not the assembler's own record), so this engine-free
/// file names no assembly type; the library converts at the one place it restores a mesh, and checks them there against
/// the recipe's part count.
/// </summary>
public sealed record PeopleCachedTopology(int[] VertexPart, int[] VertexSecond, float[] D1, float[] D2, int MassVertexCount,
                                          float CellPlan);

/// <summary>
/// What one people cache file holds (spec 5.5): a base body's or a piece's three LODs' arrays (with their stats and rest
/// geometry, as the body cache stores them), the per-vertex kind and band bytes, the measured facet error at each LOD and
/// the mask bitsets other shells have cast on it. Exactly the fields <see cref="PeopleMesh"/> carries, so a hit rebuilds
/// the mesh without meshing; the recipe, the piece and its flags are not stored, because they are recomputed (cheaply,
/// without meshing) from the look, and the file is keyed by that recipe's hash.
///
/// REVISION 4 (spec 5.12.1, 5.12.9; task F2f). An entry holds either the THREE LODs of a mesh, or ONE level: a LOD-H (or
/// LOD-V) variant, which is a recipe of its own (<c>PieceLevels = 1</c>, its id gaining <c>.h</c>, so its own hash and so
/// its own file; D175, the race segment's precedent D102). The LOD-H base body takes 160-470 ms to mesh (FP's probe 7),
/// so after the first boot it is read from here, never meshed on a look change (API.md B11). Each level may carry its
/// mesher topology (<see cref="Topology"/>), so its chart is built from the file alone.
/// </summary>
public sealed record PeopleCacheEntry(BodyArrays[] Lods, byte[][] Kinds, byte[][] Bands, float[] Epsilon,
                                      IReadOnlyList<PeopleCachedMask> Masks)
{
    /// <summary>The mesher topology of each level, in level order, null where it was not recorded; empty when no level
    /// carries one. A level without it still loads: its chart then re-meshes once (the assembler's fallback).</summary>
    public IReadOnlyList<PeopleCachedTopology?> Topology { get; init; } = [];

    /// <summary>A people mesh's cacheable fields (spec 5.5). Throws when a LOD was never meshed: a file holds all three
    /// (the body cache's discipline), so a partial mesh is never written as if it were whole.</summary>
    public static PeopleCacheEntry Of(PeopleMesh mesh)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        var lods = new BodyArrays[3];
        var kinds = new byte[3][];
        var bands = new byte[3][];
        for (var l = 0; l < 3; l++)
        {
            lods[l] = mesh.Lods[l] ?? throw new ArgumentException($"{mesh.Recipe.EnemyId} LOD{l} was never meshed; a cache file holds all three");
            kinds[l] = mesh.Kinds[l]!;
            bands[l] = mesh.Bands[l]!;
        }
        return new PeopleCacheEntry(lods, kinds, bands, (float[])mesh.Epsilon.Clone(), Fitting(mesh.Masks, lods));
    }

    /// <summary>
    /// A ONE-LEVEL entry (revision 4): a LOD-H or LOD-V variant mesh, its kind and band bytes, its facet error, the masks
    /// cut on it at that level and its topology. The masks are offered whole (one mesh keeps every level's masks in one
    /// table) and kept by <see cref="Fitting"/>: each key names its level, so a mask of another level whose word count
    /// happens to fit is stored as a true statement of its length and is never selected by the wrong key.
    /// </summary>
    public static PeopleCacheEntry OfLevel(BodyArrays arrays, byte[] kinds, byte[] bands, float epsilon,
                                           IEnumerable<KeyValuePair<ulong, ulong[]>> masks, PeopleCachedTopology? topology)
    {
        ArgumentNullException.ThrowIfNull(arrays);
        ArgumentNullException.ThrowIfNull(kinds);
        ArgumentNullException.ThrowIfNull(bands);
        ArgumentNullException.ThrowIfNull(masks);
        var levels = new[] { arrays };
        return new PeopleCacheEntry(levels, [kinds], [bands], [epsilon], Fitting(masks, levels)) { Topology = [topology] };
    }

    /// <summary>
    /// The masks a file over <paramref name="levels"/> keeps, in key order so two writes of one mesh are byte-identical.
    /// A mask is put back under its own key on a hit, and the key already names its LOD (PieceBuilder.MaskKey hashes it
    /// in), so the LOD stored beside it serves one purpose: the reader checks the bitset's length against that LOD's
    /// triangle count. The key cannot be decoded, so the LOD is the first whose word count the bitset fills; when two LODs
    /// of a small piece need the same number of words, either one is a true statement of the length, and the key still
    /// selects the right mask. A bitset that fits no level of this file (a mask of the mesh's other file, or a defect) is
    /// not written here.
    /// </summary>
    public static List<PeopleCachedMask> Fitting(IEnumerable<KeyValuePair<ulong, ulong[]>> masks, IReadOnlyList<BodyArrays> levels)
    {
        ArgumentNullException.ThrowIfNull(masks);
        ArgumentNullException.ThrowIfNull(levels);
        var kept = new List<PeopleCachedMask>();
        foreach (var (key, bits) in masks.OrderBy(kv => kv.Key))
        {
            var lod = -1;
            for (var l = 0; l < levels.Count && lod < 0; l++)
                if (bits.Length == PeopleDiskCache.MaskWords(levels[l])) lod = l;
            if (lod >= 0) kept.Add(new PeopleCachedMask(key, lod, bits));
        }
        return kept;
    }

    /// <summary>How many of <paramref name="masks"/> a file over <paramref name="levels"/> keeps (<see cref="Fitting"/>'s
    /// rule, without the copies): the library rewrites a file only when this grew, so a mask cut at another level, which
    /// lands in the same mask table, never rewrites a file it does not belong in.</summary>
    public static int CountFitting(IEnumerable<KeyValuePair<ulong, ulong[]>> masks, IReadOnlyList<BodyArrays> levels)
    {
        ArgumentNullException.ThrowIfNull(masks);
        ArgumentNullException.ThrowIfNull(levels);
        var words = levels.Select(PeopleDiskCache.MaskWords).ToHashSet();
        return masks.Count(kv => words.Contains(kv.Value.Length));
    }
}

/// <summary>
/// THE PEOPLE DISK CACHE (spec 5.5, D30; task W2b): one file per base body or piece and key, with the body cache's whole
/// discipline (fact 55, <c>BodyLibrary.cs</c> DiskCache): a file is used only after its header repeats the key, a SHA-256
/// over the payload matches, every index is in range and each LOD's recomputed mesh hash equals the one recorded when it
/// was built. Anything less is reported, deleted and rebuilt, never used.
///
/// THE NAME: <c>&lt;recipeHash:x16&gt;_&lt;kitVersion&gt;_&lt;MesherVersion&gt;_&lt;peopleConfigHash:x16&gt;.bin</c>. The recipe hash
/// covers the piece's own geometry and colours; kitVersion is the kit's declared version; MesherVersion the mesher's
/// declared output version; peopleConfigHash (PeopleCacheKey.Compose) everything else the file depends on - the body
/// config and compiled code (BodyLibrary.ConfigHash), the mask rule's version and the kit, weapon and palette bytes.
///
/// WHY the header repeats the key: a file copied or renamed onto another key's name is refused. WHY the checksum AND the
/// mesh hashes: the checksum proves the bytes are the ones written (it also covers the kind and band bytes, the facet
/// errors and the masks, which no mesh hash sees); the mesh hashes prove those bytes decode to the arrays that were built.
/// WHY every index is checked: a file whose checksum holds but whose arrays index past the vertex buffer (a defect in a
/// writer) must never reach the RenderingServer.
///
/// Every method is total: a cache that cannot read, write or trust a file reports it, and the caller meshes exactly as
/// with no cache at all.
///
/// THE SOFT CAP AND THE EVICTION ORDER (spec 5.12.9; RV4R-30): <see cref="SoftCapBytes"/> (256 MB), enforced at boot and
/// after a write that takes the directory over it. Victims go in <see cref="EvictionOrder"/>: FIRST every STALE file (one
/// whose name does not carry this cache's kitVersion, MesherVersion and peopleConfigHash, so no current request can ever
/// read it again), in name order; THEN current files by their USE COUNT (least used first, ties by name), the count kept in
/// <c>cache.idx</c> beside the files (<see cref="IndexFileName"/>), so it outlives the process. A current entry is never
/// evicted while a stale one remains, and the order reads no clock: two machines with the same files and counts evict the
/// same files. The cap is SOFT: eviction stops as soon as the directory is under it, and the file a write just stored is
/// never that write's own victim.
/// </summary>
public sealed class PeopleDiskCache
{
    /// <summary>The disk cache's soft cap (spec 5.12.9): 256 MB.</summary>
    public const long SoftCapBytes = 256L << 20;

    /// <summary>The persisted use counter's file, beside the cache files (spec 5.12.9). Not a <c>.bin</c>, so it is never
    /// counted, loaded or evicted as an entry.</summary>
    public const string IndexFileName = "cache.idx";

    // The index's first line: the format and its version. A file that does not start with it is not ours and is ignored
    // (reported once), so the order falls back to "every count 0", which is still the documented total order.
    private const string IndexHeader = "G1PPLIDX 1";

    // A cache file's name: the recipe hash (16 hex digits), kitVersion, MesherVersion and peopleConfigHash (16 hex digits).
    private static readonly Regex EntryName = new(@"^[0-9a-f]{16}_-?[0-9]+_-?[0-9]+_[0-9a-f]{16}\.bin$", RegexOptions.CultureInvariant);

    private readonly object _useGate = new();
    // name -> uses; loaded from cache.idx on first need. Guarded by _useGate.
    private Dictionary<string, long>? _uses;
    private bool _usesDirty;
    // The directory's size as last counted, plus what Store has added since (-1 before the first count). An estimate that
    // only decides WHEN to count again: every eviction decision re-counts the directory exactly.
    private long _knownBytes = -1;

    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("G1PPLC01");
    // Format 2 (revision 4, task F2f): the payload opens with its level count (3, or 1 for a LOD-H / LOD-V variant) and
    // each level carries its optional mesher topology. A format-1 file is refused by the header check and rebuilt once,
    // as any other mismatch is (and its key is stale anyway: revision 4's key folds the atlas and the gear registry).
    private const int Format = 2;
    private const int ByteOrderMark = 0x01020304;
    // A standard look's base body is about 0.4 MB on disk; a file far past that is not one this code wrote, and a
    // damaged length must never ask for a huge allocation.
    private const long MaxFileBytes = 64L << 20;

    public PeopleDiskCache(string directory, ulong peopleConfigHash, int kitVersion)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        if (!Path.IsPathRooted(directory))
            throw new ArgumentException($"the people cache needs an absolute directory, got '{directory}' (spec 5.5)", nameof(directory));
        Directory = directory;
        ConfigHash = peopleConfigHash;
        KitVersion = kitVersion;
    }

    /// <summary>The absolute directory the files live in.</summary>
    public string Directory { get; }

    /// <summary>peopleConfigHash, the fourth field of every file name (PeopleCacheKey.Compose).</summary>
    public ulong ConfigHash { get; }

    public int KitVersion { get; }

    /// <summary>Whether the arrays can be stored as their in-memory image on this machine (little-endian, a 12-byte
    /// Vector3 and a 16-byte Color), as the body cache stores them. A machine that differs gets no cache: a misread file
    /// would fail the mesh-hash check anyway, but it would then be rebuilt on every boot.</summary>
    public static bool LayoutSupported => BitConverter.IsLittleEndian && Unsafe.SizeOf<Vector3>() == 12 && Unsafe.SizeOf<Color>() == 16;

    /// <summary>The file name of a recipe under this cache's key (spec 5.5).</summary>
    public string FileName(ulong recipeHash)
        => string.Create(CultureInfo.InvariantCulture,
               $"{recipeHash:x16}_{KitVersion}_{BodyMesher.MesherVersion}_{ConfigHash:x16}.bin");

    /// <summary>The absolute path of a recipe's file under this cache's key.</summary>
    public string PathOf(ulong recipeHash) => Path.Combine(Directory, FileName(recipeHash));

    /// <summary>The 64-bit words of a mask over every triangle of <paramref name="a"/>, solid triangles first, then flame
    /// triangles (LookAssembler's bitset layout).</summary>
    public static int MaskWords(BodyArrays a) => ((a.IndicesCcw.Length + a.FlameIndicesCcw.Length) / 3 + 63) / 64;

    /// <summary>The number of finished cache files in the directory and their total size (spec 5.5). Temp files and the
    /// index are not counted. Never throws: an unreadable directory counts as empty.</summary>
    public (int Files, long Bytes) Census()
    {
        var c = Report();
        return (c.Files, c.Bytes);
    }

    /// <summary>The census with its stale half (spec 5.12.9's boot line, <c>[people] cache files=&lt;n&gt; bytes=&lt;b&gt;
    /// stale=&lt;s&gt;</c>): every finished file, and how many of them (and how many bytes) carry another key.</summary>
    public readonly record struct CacheCensus(int Files, long Bytes, int Stale, long StaleBytes);

    /// <summary>The census of the directory now (spec 5.12.9). Never throws: an unreadable directory counts as empty.</summary>
    public CacheCensus Report()
    {
        var suffix = CurrentSuffix;
        int files = 0, stale = 0;
        long bytes = 0, staleBytes = 0;
        foreach (var (name, size) in Listing())
        {
            files++;
            bytes += size;
            if (IsCurrent(name, suffix)) continue;
            stale++;
            staleBytes += size;
        }
        lock (_useGate) _knownBytes = bytes;
        return new CacheCensus(files, bytes, stale, staleBytes);
    }

    /// <summary>The ending of every CURRENT file name of this cache:
    /// <c>_&lt;kitVersion&gt;_&lt;MesherVersion&gt;_&lt;peopleConfigHash:x16&gt;.bin</c>. Any other <c>.bin</c> in the directory is
    /// stale.</summary>
    public string CurrentSuffix
        => string.Create(CultureInfo.InvariantCulture, $"_{KitVersion}_{BodyMesher.MesherVersion}_{ConfigHash:x16}.bin");

    /// <summary>Whether <paramref name="name"/> is a cache file under the key whose names end in
    /// <paramref name="currentSuffix"/>: the full documented shape (16 hex digits, the two version fields, 16 hex digits)
    /// AND that ending. A name of any other shape (a foreign file, an older format) is stale: no request reads it.</summary>
    public static bool IsCurrent(string name, string currentSuffix)
        => EntryName.IsMatch(name) && name.Length == 16 + currentSuffix.Length && name.EndsWith(currentSuffix, StringComparison.Ordinal);

    /// <summary>
    /// THE EVICTION ORDER (spec 5.12.9; RV4R-30), a pure function: every stale file (see <see cref="IsCurrent"/>) first, in
    /// name order (ordinal); then every current file by its use count, least used first (a name missing from
    /// <paramref name="uses"/> counts 0), ties by name. Total: two different names never compare equal, so the order is
    /// the same in every process and on every machine for the same files and counts.
    /// </summary>
    public static IReadOnlyList<string> EvictionOrder(IReadOnlyList<(string Name, long Bytes)> files,
                                                      IReadOnlyDictionary<string, long> uses, string currentSuffix)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(uses);
        long UsesOf(string n) => uses.TryGetValue(n, out var u) ? u : 0;
        var stale = files.Where(f => !IsCurrent(f.Name, currentSuffix)).Select(f => f.Name)
                         .OrderBy(n => n, StringComparer.Ordinal);
        var current = files.Where(f => IsCurrent(f.Name, currentSuffix)).Select(f => f.Name)
                           .OrderBy(UsesOf).ThenBy(n => n, StringComparer.Ordinal);
        return stale.Concat(current).ToList();
    }

    /// <summary>
    /// The files to evict to bring <paramref name="files"/> to at most <paramref name="capBytes"/>: the shortest prefix of
    /// <see cref="EvictionOrder"/> that does it, passing over <paramref name="keep"/> (the file a write just stored, never
    /// its own write's victim). Empty when the files are already at or under the cap. Pure.
    /// </summary>
    public static IReadOnlyList<string> PlanEviction(IReadOnlyList<(string Name, long Bytes)> files,
                                                     IReadOnlyDictionary<string, long> uses, string currentSuffix,
                                                     long capBytes, string? keep = null)
    {
        ArgumentNullException.ThrowIfNull(files);
        var total = files.Sum(f => f.Bytes);
        var plan = new List<string>();
        if (total <= capBytes) return plan;
        var size = files.ToDictionary(f => f.Name, f => f.Bytes, StringComparer.Ordinal);
        foreach (var name in EvictionOrder(files, uses, currentSuffix))
        {
            if (total <= capBytes) break;
            if (keep is not null && string.Equals(name, keep, StringComparison.Ordinal)) continue;
            plan.Add(name);
            total -= size[name];
        }
        return plan;
    }

    /// <summary>
    /// Brings the directory under <paramref name="capBytes"/> (the soft cap, spec 5.12.9) by <see cref="PlanEviction"/> on
    /// an exact count of the directory and the use counts, deleting each victim and forgetting its count. Returns what was
    /// evicted and one line per file (<c>[people] cache evicted &lt;name&gt; stale|uses=&lt;n&gt;</c>) for the caller to print.
    /// Never throws: a file another process holds open is skipped (its line says so) and the next enforcement retries.
    /// </summary>
    public (int Files, long Bytes, IReadOnlyList<string> Lines) Enforce(long capBytes = SoftCapBytes, string? keep = null)
    {
        var listing = Listing();
        var uses = UseSnapshot();
        var suffix = CurrentSuffix;
        var plan = PlanEviction(listing, uses, suffix, capBytes, keep);
        var lines = new List<string>();
        var files = 0;
        long bytes = 0;
        var size = listing.ToDictionary(f => f.Name, f => f.Bytes, StringComparer.Ordinal);
        foreach (var name in plan)
        {
            var why = IsCurrent(name, suffix)
                ? string.Create(CultureInfo.InvariantCulture, $"uses={(uses.TryGetValue(name, out var u) ? u : 0)}")
                : "stale";
            try
            {
                File.Delete(Path.Combine(Directory, name));
                files++;
                bytes += size[name];
                Forget(name);
                lines.Add($"[people] cache evicted {name} {why}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                lines.Add($"[people] cache could not evict {name} {why} ({e.GetType().Name}: {e.Message}); retried at the next enforcement");
            }
        }
        lock (_useGate) _knownBytes = listing.Sum(f => f.Bytes) - bytes;
        if (files > 0) FlushUses();
        return (files, bytes, lines);
    }

    /// <summary>The use count of every file this cache has counted (cache.idx as read, plus this process's uses), as a
    /// snapshot. A name with no entry counts 0.</summary>
    public IReadOnlyDictionary<string, long> UseSnapshot()
    {
        lock (_useGate) return new Dictionary<string, long>(LoadedUses(), StringComparer.Ordinal);
    }

    /// <summary>Why cache.idx was ignored when it was read (not ours, unreadable or malformed), or null. The caller reports
    /// it once; the counts then start from 0, which keeps the order total and only makes the first evictions by name.</summary>
    public string? IndexWarning
    {
        get { lock (_useGate) { LoadedUses(); return _indexWarning; } }
    }

    private string? _indexWarning;

    /// <summary>
    /// Writes the use counts to cache.idx when they changed since the last write: whole, under a private name, then renamed
    /// into place (as <see cref="Store"/> writes entries). A second game process sharing the directory may have written it
    /// meanwhile, so the file on disk is merged in first, each name taking the larger count: counts only grow, and neither
    /// process's uses are lost to the other's write (a name this process forgot, because its file is gone, is not taken
    /// back from the disk). Returns null, or a warning when the write failed (the counts stay in memory and the next flush
    /// retries). Housekeeping only: no mesh, key or hash reads it.
    /// </summary>
    public string? FlushUses()
    {
        string? tmp = null;
        try
        {
            Dictionary<string, long> merged;
            HashSet<string> forgotten;
            lock (_useGate)
            {
                if (!_usesDirty) return null;
                merged = new Dictionary<string, long>(LoadedUses(), StringComparer.Ordinal);
                forgotten = new HashSet<string>(_forgotten, StringComparer.Ordinal);
                _usesDirty = false;
            }
            var (onDisk, _) = ReadIndex(Path.Combine(Directory, IndexFileName));
            foreach (var (name, n) in onDisk)
                if (!forgotten.Contains(name) && (!merged.TryGetValue(name, out var mine) || n > mine)) merged[name] = n;
            var text = new StringBuilder();
            text.Append(IndexHeader).Append('\n');
            foreach (var (name, n) in merged.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                text.Append(name).Append(' ').Append(n.ToString(CultureInfo.InvariantCulture)).Append('\n');
            System.IO.Directory.CreateDirectory(Directory);
            var final = Path.Combine(Directory, IndexFileName);
            tmp = $"{final}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(tmp, text.ToString(), new UTF8Encoding(false));
            File.Move(tmp, final, overwrite: true);
            tmp = null;
            // The written index no longer holds the forgotten names, so they need no remembering past this write.
            lock (_useGate) _forgotten.ExceptWith(forgotten);
            return null;
        }
        catch (Exception e)
        {
            // An index temp file whose delete fails here is abandoned for good: Prune sweeps only <recipeHash>_* names and
            // the listing reads only .bin files (the review of F2f found the old comment's "pruned by a later write" untrue).
            // It is a few kilobytes, written only on this failure path, and never read.
            if (tmp is not null)
                try { File.Delete(tmp); } catch (Exception) { /* left behind; see above */ }
            lock (_useGate) _usesDirty = true;
            return $"[people] cache index unwritten ({e.GetType().Name}: {e.Message}); the use counts stay in memory";
        }
    }

    // Every finished cache file of the directory with its size, in name order (temp files and cache.idx are not .bin).
    private List<(string Name, long Bytes)> Listing()
    {
        var list = new List<(string Name, long Bytes)>();
        try
        {
            if (!System.IO.Directory.Exists(Directory)) return list;
            foreach (var f in System.IO.Directory.EnumerateFiles(Directory, "*.bin"))
            {
                // The cache's own rule is the name's ending, checked here, whatever a file system's pattern matching does
                // with a longer extension.
                var name = Path.GetFileName(f);
                if (!name.EndsWith(".bin", StringComparison.Ordinal)) continue;
                try { list.Add((name, new FileInfo(f).Length)); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        list.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        return list;
    }

    // Counts one use of a file: a hit, or a write (a freshly built entry was needed once already). Internal so that the
    // eviction tests (linked into the test assembly by the wildcard) count uses without a mesh; nothing else calls it.
    internal void Use(string name)
    {
        lock (_useGate)
        {
            var uses = LoadedUses();
            uses[name] = (uses.TryGetValue(name, out var n) ? n : 0) + 1;
            _forgotten.Remove(name);
            _usesDirty = true;
        }
    }

    // Forgets a file's count once the file is gone (evicted, pruned or rejected), so the index never grows with the dead.
    private void Forget(string name)
    {
        lock (_useGate)
        {
            LoadedUses().Remove(name);
            _forgotten.Add(name);
            _usesDirty = true;
        }
    }

    // Names this process saw deleted since the last flush, so a flush does not take their old counts back from the disk.
    private readonly HashSet<string> _forgotten = new(StringComparer.Ordinal);

    // Under _useGate. The counts, read from cache.idx on first need.
    private Dictionary<string, long> LoadedUses()
    {
        if (_uses is not null) return _uses;
        var (read, warning) = ReadIndex(Path.Combine(Directory, IndexFileName));
        _indexWarning = warning;
        _uses = new Dictionary<string, long>(read, StringComparer.Ordinal);
        return _uses;
    }

    // cache.idx: the header line, then one "<name> <count>" line per file, LF-separated, in name order. A missing file is no
    // counts and no warning; a file that is not ours, or has one bad line, is ignored WHOLE with a warning (a half-read
    // index would make the order a mix of two states).
    private static (Dictionary<string, long> Uses, string? Warning) ReadIndex(string path)
    {
        var uses = new Dictionary<string, long>(StringComparer.Ordinal);
        string[] lines;
        try
        {
            if (!File.Exists(path)) return (uses, null);
            lines = File.ReadAllLines(path, Encoding.UTF8);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return (uses, $"[people] cache index unreadable ({e.GetType().Name}: {e.Message}); use counts start at 0");
        }
        if (lines.Length == 0 || lines[0] != IndexHeader)
            return (uses, $"[people] cache index {IndexFileName} is not a {IndexHeader} file; ignored, use counts start at 0");
        for (var i = 1; i < lines.Length; i++)
        {
            if (lines[i].Length == 0) continue;
            var parts = lines[i].Split(' ');
            if (parts.Length != 2 || !parts[0].EndsWith(".bin", StringComparison.Ordinal)
                || !long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var n)
                || !uses.TryAdd(parts[0], n))
            {
                uses.Clear();
                return (uses, $"[people] cache index {IndexFileName} line {i + 1} is malformed; ignored, use counts start at 0");
            }
        }
        return (uses, null);
    }

    /// <summary>
    /// The cached entry for <paramref name="recipeHash"/> under this key, or null (none, or refused). A file that fails any
    /// check is deleted and <paramref name="warning"/> says why ("REJECTED"). A file that cannot be opened is left alone
    /// and named in the warning: another process may be replacing it at this moment, and an unreadable file is not
    /// evidence of a bad one.
    /// </summary>
    public PeopleCacheEntry? TryLoad(ulong recipeHash, out string? warning)
    {
        warning = null;
        var name = FileName(recipeHash);
        var path = Path.Combine(Directory, name);
        byte[] bytes;
        try
        {
            // ReadWrite | Delete sharing, so a writer in another process can still rename a new file over this one.
            using var fs = new FileStream(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length > MaxFileBytes)
                return Reject(path, name, $"{fs.Length} bytes, over the {MaxFileBytes}-byte limit", out warning);
            bytes = new byte[fs.Length];
            fs.ReadExactly(bytes);
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
        catch (Exception e)
        {
            warning = $"[people] cache {name} unreadable ({e.GetType().Name}: {e.Message}); building it instead";
            return null;
        }
        PeopleCacheEntry entry;
        try
        {
            entry = Decode(bytes, name, recipeHash);
        }
        catch (Exception e)
        {
            // Any failure while decoding counts as corruption, a defect in Decode included: the mesh is rebuilt either
            // way, and the warning carries the exception.
            Forget(name);
            return Reject(path, name, $"{e.GetType().Name}: {e.Message}", out warning);
        }
        Use(name);
        return entry;
    }

    /// <summary>
    /// Writes an entry under its key and returns a note: <c>"cache=new mesh=&lt;lod0&gt;/&lt;lod1&gt;/&lt;lod2&gt;"</c> (one hash for a
    /// one-level entry) when written, <c>"cache=unwritten ..."</c> with the reason when not. Never throws: the mesh is already
    /// in hand, so a failed write costs only the next boot's rebuild. Written whole under a private name, then renamed into
    /// place, so a reader (a second game process booting beside this one) sees the old file or the new one, never part of one.
    /// </summary>
    public string Store(ulong recipeHash, PeopleCacheEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var levels = entry.Lods?.Length ?? 0;
        var hashes = new ulong[Math.Max(1, levels)];
        string? tmp = null;
        try
        {
            // Three LODs (a mesh) or one level (a LOD-H / LOD-V variant), every per-level array the same length: a writer
            // that handed over a partial or ragged entry is refused here, never written as if it were whole.
            if (levels is not (1 or 3) || entry.Kinds is null || entry.Kinds.Length != levels || entry.Bands is null
                || entry.Bands.Length != levels || entry.Epsilon is null || entry.Epsilon.Length != levels)
                throw new ArgumentException("a people cache entry holds exactly three LODs or one level, with one kind, band and error array each");
            if (entry.Topology.Count is not 0 && entry.Topology.Count != levels)
                throw new ArgumentException($"a people cache entry's topology names {entry.Topology.Count} levels, its arrays {levels}");
            System.IO.Directory.CreateDirectory(Directory);
            var payloadStream = new MemoryStream();
            using (var bw = new BinaryWriter(payloadStream, Encoding.UTF8, leaveOpen: true))
            {
                bw.Write(levels);
                for (var lod = 0; lod < levels; lod++)
                {
                    var a = entry.Lods![lod];
                    hashes[lod] = a.ComputeHash();
                    WriteLod(bw, a);
                    WriteArr(bw, entry.Kinds[lod]);
                    WriteArr(bw, entry.Bands[lod]);
                    bw.Write(entry.Epsilon[lod]);
                    bw.Write(hashes[lod]);
                    WriteTopology(bw, entry.Topology.Count == 0 ? null : entry.Topology[lod], a.Positions.Length);
                }
                bw.Write(entry.Masks.Count);
                foreach (var m in entry.Masks)
                {
                    bw.Write(m.Key);
                    bw.Write(m.Lod);
                    WriteArr(bw, m.Bits);
                }
            }
            var payload = payloadStream.GetBuffer().AsSpan(0, (int)payloadStream.Length);
            var name = FileName(recipeHash);
            var final = Path.Combine(Directory, name);
            tmp = $"{final}.{Guid.NewGuid():N}.tmp";
            using (var fs = new FileStream(tmp, FileMode.CreateNew, System.IO.FileAccess.Write, FileShare.None))
            using (var bw = new BinaryWriter(fs, Encoding.UTF8))
            {
                bw.Write(Magic);
                bw.Write(Format);
                bw.Write(ByteOrderMark);
                bw.Write(name);
                bw.Write(recipeHash);
                bw.Write(KitVersion);
                bw.Write(BodyMesher.MesherVersion);
                bw.Write(BodyMesher.LayoutVersion);
                bw.Write(ConfigHash);
                bw.Write((long)payload.Length);
                bw.Write(SHA256.HashData(payload));
                bw.Write(payload);
            }
            File.Move(tmp, final, overwrite: true);
            tmp = null;
            Use(name);
            Prune(recipeHash, name);
            // The soft cap (spec 5.12.9): the running estimate decides when to count; the exact count decides what goes.
            // The file just written is kept: it is the one entry certain to be asked for again, by the look being built.
            bool over;
            lock (_useGate)
            {
                _knownBytes = _knownBytes < 0 ? Listing().Sum(f => f.Bytes) : _knownBytes + new FileInfo(final).Length;
                over = _knownBytes > SoftCapBytes;
            }
            if (over)
            {
                var (evicted, _, _) = Enforce(SoftCapBytes, keep: name);
                return string.Create(CultureInfo.InvariantCulture, $"cache=new mesh={Hashes(hashes)} evicted={evicted}");
            }
            return $"cache=new mesh={Hashes(hashes)}";
        }
        catch (Exception e)
        {
            if (tmp is not null)
                try { File.Delete(tmp); } catch (Exception) { /* an abandoned temp file is pruned by a later write */ }
            return $"cache=unwritten mesh={Hashes(hashes)} ({e.GetType().Name}: {e.Message})";
        }
    }

    private static PeopleCacheEntry? Reject(string path, string name, string why, out string? warning)
    {
        // Deleted so that a file this run cannot replace is not read and refused again on every boot. If even the delete
        // fails, the next boot refuses the file again. It is never used.
        try { File.Delete(path); } catch (Exception) { }
        warning = $"[people] cache {name} REJECTED ({why}); deleted, rebuilding";
        return null;
    }

    /// <summary>
    /// Deletes this recipe's files under any other key. "Invalidated when any input changes" means the old key is never
    /// asked for again, and without this every config edit would leave every piece behind for good. The pattern is exact
    /// (the recipe hash is a fixed 16 hex digits). Temp files go only once they are clearly abandoned, because a young one
    /// may be another process's write in flight.
    /// </summary>
    private void Prune(ulong recipeHash, string keep)
    {
        try
        {
            var prefix = recipeHash.ToString("x16", CultureInfo.InvariantCulture) + "_";
            foreach (var f in System.IO.Directory.EnumerateFiles(Directory, prefix + "*"))
            {
                var name = Path.GetFileName(f);
                if (name == keep) continue;
                if (name.EndsWith(".tmp", StringComparison.Ordinal) && File.GetLastWriteTimeUtc(f) > DateTime.UtcNow.AddMinutes(-10)) continue;
                try { File.Delete(f); Forget(name); } catch (Exception) { /* in use by another process: the next write retries */ }
            }
        }
        catch (Exception) { /* pruning is housekeeping; the file just written is already in place */ }
    }

    private static string Hashes(ulong[] h) => string.Join("/", h.Select(x => x.ToString("x16", CultureInfo.InvariantCulture)));

    private PeopleCacheEntry Decode(byte[] bytes, string name, ulong recipeHash)
    {
        using var br = new BinaryReader(new MemoryStream(bytes, writable: false), Encoding.UTF8);
        if (!br.ReadBytes(Magic.Length).AsSpan().SequenceEqual(Magic)) throw new InvalidDataException("not a people cache file");
        var format = br.ReadInt32();
        if (format != Format) throw new InvalidDataException($"format {format}, this build reads {Format}");
        if (br.ReadInt32() != ByteOrderMark) throw new InvalidDataException("written with another byte order");
        var key = br.ReadString();
        if (key != name) throw new InvalidDataException($"its header holds the key '{key}'");
        var hash = br.ReadUInt64();
        var kit = br.ReadInt32();
        var mesher = br.ReadInt32();
        var layout = br.ReadInt32();
        var cfg = br.ReadUInt64();
        if (hash != recipeHash || kit != KitVersion || mesher != BodyMesher.MesherVersion || layout != BodyMesher.LayoutVersion || cfg != ConfigHash)
            throw new InvalidDataException("its header key fields differ from its name");
        var len = br.ReadInt64();
        var sha = br.ReadBytes(32);
        var start = br.BaseStream.Position;
        if (sha.Length != 32 || len < 0 || len != bytes.Length - start)
            throw new InvalidDataException($"the header says {len} payload bytes, the file holds {bytes.Length - start}");
        if (!SHA256.HashData(bytes.AsSpan((int)start, (int)len)).AsSpan().SequenceEqual(sha))
            throw new InvalidDataException("payload checksum mismatch");

        var levels = br.ReadInt32();
        if (levels is not (1 or 3)) throw new InvalidDataException($"{levels} levels; a file holds three LODs or one level");
        var lods = new BodyArrays[levels];
        var kinds = new byte[levels][];
        var bands = new byte[levels][];
        var eps = new float[levels];
        var topology = new PeopleCachedTopology?[levels];
        for (var lod = 0; lod < levels; lod++)
        {
            var a = ReadLod(br);
            var k = ReadArr<byte>(br);
            var b = ReadArr<byte>(br);
            var e = br.ReadSingle();
            var recorded = br.ReadUInt64();
            if (k.Length != a.Positions.Length || b.Length != a.Positions.Length)
                throw new InvalidDataException($"lod{lod}: {k.Length} kind and {b.Length} band bytes for {a.Positions.Length} vertices");
            // The checksum proves the bytes are the ones written; this proves they decode to the arrays that were built.
            var actual = a.ComputeHash();
            if (actual != recorded) throw new InvalidDataException($"lod{lod} mesh hash {actual:x16}, recorded {recorded:x16}");
            lods[lod] = a;
            kinds[lod] = k;
            bands[lod] = b;
            eps[lod] = e;
            topology[lod] = ReadTopology(br, lod, a.Positions.Length);
        }
        var count = ReadCount(br, 8 + 4 + 4);
        var masks = new List<PeopleCachedMask>(count);
        for (var i = 0; i < count; i++)
        {
            var mk = br.ReadUInt64();
            var ml = br.ReadInt32();
            var bits = ReadArr<ulong>(br);
            if (ml < 0 || ml >= levels) throw new InvalidDataException($"mask {mk:x16} names LOD{ml} of a {levels}-level file");
            if (bits.Length != MaskWords(lods[ml]))
                throw new InvalidDataException($"mask {mk:x16} has {bits.Length} words, LOD{ml} needs {MaskWords(lods[ml])}");
            masks.Add(new PeopleCachedMask(mk, ml, bits));
        }
        if (br.BaseStream.Position != bytes.Length) throw new InvalidDataException("bytes after the last mask");
        return new PeopleCacheEntry(lods, kinds, bands, eps, masks)
        {
            Topology = topology.Any(t => t is not null) ? topology : [],
        };
    }

    // ---- the mesher topology of a level (revision 4, F2f): a presence byte, then the four per-vertex arrays, the first
    // DETAIL vertex and the cell. Every length is the level's vertex count and the counts are in range, so a file whose
    // checksum holds but whose topology a writer got wrong is refused here, like a bad index, never handed to the chart.

    private static void WriteTopology(BinaryWriter bw, PeopleCachedTopology? t, int vertices)
    {
        if (t is null)
        {
            bw.Write((byte)0);
            return;
        }
        if (t.VertexPart.Length != vertices || t.VertexSecond.Length != vertices || t.D1.Length != vertices || t.D2.Length != vertices)
            throw new ArgumentException($"a level's topology must have one entry per vertex ({vertices})");
        if (t.MassVertexCount < 0 || t.MassVertexCount > vertices || !(t.CellPlan > 0f) || !float.IsFinite(t.CellPlan))
            throw new ArgumentException($"a level's topology has MASS count {t.MassVertexCount} of {vertices} and cell {t.CellPlan}");
        bw.Write((byte)1);
        WriteArr(bw, t.VertexPart);
        WriteArr(bw, t.VertexSecond);
        WriteArr(bw, t.D1);
        WriteArr(bw, t.D2);
        bw.Write(t.MassVertexCount);
        bw.Write(t.CellPlan);
    }

    private static PeopleCachedTopology? ReadTopology(BinaryReader br, int lod, int vertices)
    {
        var present = br.ReadByte();
        if (present == 0) return null;
        if (present != 1) throw new InvalidDataException($"lod{lod}: topology marker {present}");
        var part = ReadArr<int>(br);
        var second = ReadArr<int>(br);
        var d1 = ReadArr<float>(br);
        var d2 = ReadArr<float>(br);
        var mass = br.ReadInt32();
        var cell = br.ReadSingle();
        if (part.Length != vertices || second.Length != vertices || d1.Length != vertices || d2.Length != vertices)
            throw new InvalidDataException($"lod{lod}: topology arrays {part.Length}/{second.Length}/{d1.Length}/{d2.Length} for {vertices} vertices");
        if (mass < 0 || mass > vertices || !(cell > 0f) || !float.IsFinite(cell))
            throw new InvalidDataException($"lod{lod}: topology MASS count {mass} of {vertices}, cell {cell}");
        // A part index is checked against the recipe by the library (this file does not know the recipe); here only the
        // one sentinel below zero is allowed, so no negative index can reach a part table.
        foreach (var p in part) if (p < -1) throw new InvalidDataException($"lod{lod}: topology part {p}");
        foreach (var p in second) if (p < -1) throw new InvalidDataException($"lod{lod}: topology second part {p}");
        return new PeopleCachedTopology(part, second, d1, d2, mass, cell);
    }

    // ---- the arrays, as the body cache stores them (BodyLibrary.cs DiskCache.WriteLod / ReadLod; a deliberate restatement,
    // because that class is private and engine-bound, and this file must be linkable into the tests) ---------------------

    private static void WriteLod(BinaryWriter bw, BodyArrays a)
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
        var s = a.Stats;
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

    private static BodyArrays ReadLod(BinaryReader br)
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
        return new BodyArrays
        {
            Positions = pos, Normals = nor, Colors = col, Custom0 = c0, Custom1 = c1, Bones = bones, Weights = weights,
            IndicesCcw = idx, FlameIndicesCcw = flame, Version = version, Stats = stats,
            Rest = new BodyRestGeometry(apexY, bounds, massBounds, nonTail, support, rim),
        };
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

    /// <summary>A length prefix, refused when the elements it announces would run past the end of the file (so a damaged
    /// length can never ask for a huge allocation).</summary>
    private static int ReadCount(BinaryReader br, int elementBytes)
    {
        var n = br.ReadInt32();
        var left = br.BaseStream.Length - br.BaseStream.Position;
        if (n < 0 || (long)n * Math.Max(1, elementBytes) > left) throw new InvalidDataException($"a count of {n} runs past the end of the file");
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
}
