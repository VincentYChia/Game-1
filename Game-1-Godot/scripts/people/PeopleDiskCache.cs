using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Godot;

namespace Game1.Godot;

// Engine-free (PEOPLE_AND_GEAR_BUILD_SPEC 5.5 "The file", task W2b): Godot math types only, no GD.* call, no Node, no
// ProjectSettings; it reads and writes an ABSOLUTE directory the caller hands it (the game passes the globalized
// user://people_cache/, PeopleDiskCacheTests a temporary directory). Linked into both visual test projects by the
// scripts/people/*.cs wildcard. It reads no clock except to leave a young temp file alone (housekeeping, never a mesh).

/// <summary>One mask a shell casts on the cached mesh (spec 5.3): its key (PieceBuilder.MaskKey: the outer piece's recipe
/// hash, the LOD, LookAssembler.MaskVersion), the LOD it was cut at, and one bit per triangle of that LOD.</summary>
public readonly record struct PeopleCachedMask(ulong Key, int Lod, ulong[] Bits);

/// <summary>
/// What one people cache file holds (spec 5.5): a base body's or a piece's three LODs' arrays (with their stats and rest
/// geometry, as the body cache stores them), the per-vertex kind and band bytes, the measured facet error at each LOD and
/// the mask bitsets other shells have cast on it. Exactly the fields <see cref="PeopleMesh"/> carries, so a hit rebuilds
/// the mesh without meshing; the recipe, the piece and its flags are not stored, because they are recomputed (cheaply,
/// without meshing) from the look, and the file is keyed by that recipe's hash.
/// </summary>
public sealed record PeopleCacheEntry(BodyArrays[] Lods, byte[][] Kinds, byte[][] Bands, float[] Epsilon,
                                      IReadOnlyList<PeopleCachedMask> Masks)
{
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
        // The masks a shell cut on this mesh, in key order so two writes of one mesh are byte-identical. A mask is put
        // back under its own key on a hit, and the key already names its LOD (PieceBuilder.MaskKey hashes it in), so
        // the LOD stored beside it serves one purpose: the reader checks the bitset's length against that LOD's
        // triangle count. The key cannot be decoded, so the LOD is the first whose word count the bitset fills; when
        // two LODs of a small piece need the same number of words, either one is a true statement of the length, and
        // the key still selects the right mask. A bitset that fits no LOD is a defect and is not written.
        var masks = new List<PeopleCachedMask>();
        foreach (var (key, bits) in mesh.Masks.OrderBy(kv => kv.Key))
        {
            var lod = -1;
            for (var l = 0; l < 3 && lod < 0; l++)
                if (bits.Length == PeopleDiskCache.MaskWords(lods[l])) lod = l;
            if (lod >= 0) masks.Add(new PeopleCachedMask(key, lod, bits));
        }
        return new PeopleCacheEntry(lods, kinds, bands, (float[])mesh.Epsilon.Clone(), masks);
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
/// </summary>
public sealed class PeopleDiskCache
{
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("G1PPLC01");
    private const int Format = 1;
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

    /// <summary>The number of finished cache files in the directory and their total size (PEOPLE_VERBOSE's boot line,
    /// spec 5.5). Temp files are not counted. Never throws: an unreadable directory counts as empty.</summary>
    public (int Files, long Bytes) Census()
    {
        var files = 0;
        long bytes = 0;
        try
        {
            if (!System.IO.Directory.Exists(Directory)) return (0, 0);
            foreach (var f in System.IO.Directory.EnumerateFiles(Directory, "*.bin"))
            {
                try { bytes += new FileInfo(f).Length; files++; }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return (files, bytes);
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
        try
        {
            return Decode(bytes, name, recipeHash);
        }
        catch (Exception e)
        {
            // Any failure while decoding counts as corruption, a defect in Decode included: the mesh is rebuilt either
            // way, and the warning carries the exception.
            return Reject(path, name, $"{e.GetType().Name}: {e.Message}", out warning);
        }
    }

    /// <summary>
    /// Writes an entry under its key and returns a note: <c>"cache=new mesh=&lt;lod0&gt;/&lt;lod1&gt;/&lt;lod2&gt;"</c> when written,
    /// <c>"cache=unwritten ..."</c> with the reason when not. Never throws: the mesh is already in hand, so a failed write
    /// costs only the next boot's rebuild. Written whole under a private name, then renamed into place, so a reader (a
    /// second game process booting beside this one) sees the old file or the new one, never part of one.
    /// </summary>
    public string Store(ulong recipeHash, PeopleCacheEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var hashes = new ulong[3];
        string? tmp = null;
        try
        {
            if (entry.Lods is not { Length: 3 } || entry.Kinds is not { Length: 3 } || entry.Bands is not { Length: 3 } || entry.Epsilon is not { Length: 3 })
                throw new ArgumentException("a people cache entry holds exactly three LODs");
            System.IO.Directory.CreateDirectory(Directory);
            var payloadStream = new MemoryStream();
            using (var bw = new BinaryWriter(payloadStream, Encoding.UTF8, leaveOpen: true))
            {
                for (var lod = 0; lod < 3; lod++)
                {
                    var a = entry.Lods[lod];
                    hashes[lod] = a.ComputeHash();
                    WriteLod(bw, a);
                    WriteArr(bw, entry.Kinds[lod]);
                    WriteArr(bw, entry.Bands[lod]);
                    bw.Write(entry.Epsilon[lod]);
                    bw.Write(hashes[lod]);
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
            Prune(recipeHash, name);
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
                try { File.Delete(f); } catch (Exception) { /* in use by another process: the next write retries */ }
            }
        }
        catch (Exception) { /* pruning is housekeeping; the file just written is already in place */ }
    }

    private static string Hashes(ulong[] h) => $"{h[0]:x16}/{h[1]:x16}/{h[2]:x16}";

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

        var lods = new BodyArrays[3];
        var kinds = new byte[3][];
        var bands = new byte[3][];
        var eps = new float[3];
        for (var lod = 0; lod < 3; lod++)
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
        }
        var count = ReadCount(br, 8 + 4 + 4);
        var masks = new List<PeopleCachedMask>(count);
        for (var i = 0; i < count; i++)
        {
            var mk = br.ReadUInt64();
            var ml = br.ReadInt32();
            var bits = ReadArr<ulong>(br);
            if (ml is < 0 or > 2) throw new InvalidDataException($"mask {mk:x16} names LOD{ml}");
            if (bits.Length != MaskWords(lods[ml]))
                throw new InvalidDataException($"mask {mk:x16} has {bits.Length} words, LOD{ml} needs {MaskWords(lods[ml])}");
            masks.Add(new PeopleCachedMask(mk, ml, bits));
        }
        if (br.BaseStream.Position != bytes.Length) throw new InvalidDataException("bytes after the last mask");
        return new PeopleCacheEntry(lods, kinds, bands, eps, masks);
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
