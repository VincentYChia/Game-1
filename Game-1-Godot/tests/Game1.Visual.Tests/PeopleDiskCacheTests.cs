using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// THE PEOPLE DISK CACHE TRUSTS NOTHING IT HAS NOT RE-CHECKED (PEOPLE_AND_GEAR_BUILD_SPEC 5.5 "The file", task W2b).
///
/// Each case writes a real piece (the player's bare look's first piece, meshed at all three LODs by the shipped kit, with a
/// mask laid on it) into a temporary directory and reads it back through PeopleDiskCache, the code the game runs:
/// <list type="bullet">
/// <item>a clean file round-trips: the arrays (every LOD's mesh hash), the kind and band bytes, the facet errors and the
///   masks come back equal, under the documented name;</item>
/// <item>ONE CORRUPTED PAYLOAD BYTE is reported (REJECTED) and the file deleted, so the caller rebuilds (spec 5.5's named
///   case), whether the byte lies in the arrays (which the mesh hashes would also see) or in the masks (which only the
///   checksum covers);</item>
/// <item>a file copied onto another key's name is refused, a file whose indices run past its vertices is refused even
///   with a valid checksum, a missing file is silent, and a write prunes the same recipe's files under other keys.</item>
/// </list>
///
/// HOW IT FAILS: remove the SHA-256 comparison from PeopleDiskCache.Decode and AByteOnlyTheChecksumCoversIsRejected turns
/// red (a flipped mask bit decodes cleanly); make Reject skip its File.Delete and ACorruptedPayloadByteIsReportedAndDeleted
/// turns red (the corrupt file stays on disk); drop the index range check and AnIndexPastTheVerticesIsRefused turns red.
/// </summary>
public class PeopleDiskCacheTests
{
    private const ulong Config = 0x0123456789abcdefUL;

    private static readonly Lazy<PieceMesh> Piece = new(() =>
    {
        var ctx = PeopleShipped.Context.Value;
        var look = PlayerLook.For(new EquipmentManager(), default, ctx);
        Assert.NotEmpty(look.Pieces);
        var assembler = new LookAssembler(PeopleShipped.Catalog.Value, PeopleShipped.Config.Value, PeopleShipped.Palette.Value,
                                          PeopleShipped.Npc.Value.Muted, ctx.Gear.SlotCodes);
        var mesh = assembler.MeshPiece(PeopleShipped.Builder.Value, look.Build, look.Head, look.Pieces[0], look.Muted);
        // A mask laid on the mesh, as a shell would cut one (spec 5.3): every third triangle of LOD1 removed, under a key of
        // its own, so the masks' own bytes are in the file.
        var words = PeopleDiskCache.MaskWords(mesh.Lod(1));
        var bits = new ulong[words];
        var tris = (mesh.Lod(1).IndicesCcw.Length + mesh.Lod(1).FlameIndicesCcw.Length) / 3;
        for (var t = 0; t < tris; t += 3) bits[t >> 6] |= 1UL << (t & 63);
        mesh.Masks[PieceBuilder.MaskKey(0xfeedUL, 1, LookAssembler.MaskVersion)] = bits;
        return mesh;
    });

    private static DirectoryInfo TempDir() => Directory.CreateTempSubdirectory("peoplecache_");

    private static (PeopleDiskCache Cache, string Path) Written(DirectoryInfo dir, ulong config = Config)
    {
        var cache = new PeopleDiskCache(dir.FullName, config, 1);
        var note = cache.Store(Piece.Value.Recipe.Hash, PeopleCacheEntry.Of(Piece.Value));
        Assert.StartsWith("cache=new mesh=", note, StringComparison.Ordinal);
        var path = cache.PathOf(Piece.Value.Recipe.Hash);
        Assert.True(File.Exists(path), $"Store wrote no {path}");
        return (cache, path);
    }

    [Fact]
    public void ACleanFileRoundTrips()
    {
        var dir = TempDir();
        try
        {
            var (cache, path) = Written(dir);
            var mesh = Piece.Value;
            Assert.Equal($"{mesh.Recipe.Hash:x16}_1_{BodyMesher.MesherVersion}_{Config:x16}.bin", Path.GetFileName(path));
            var hit = cache.TryLoad(mesh.Recipe.Hash, out var warning);
            Assert.Null(warning);
            Assert.NotNull(hit);
            for (var l = 0; l < 3; l++)
            {
                Assert.Equal(mesh.Lod(l).ComputeHash(), hit!.Lods[l].ComputeHash());
                Assert.Equal(mesh.Kinds[l], hit.Kinds[l]);
                Assert.Equal(mesh.Bands[l], hit.Bands[l]);
                Assert.Equal(BitConverter.SingleToInt32Bits(mesh.Epsilon[l]), BitConverter.SingleToInt32Bits(hit.Epsilon[l]));
                Assert.Equal(mesh.Lod(l).Rest.ApexY, hit.Lods[l].Rest.ApexY);
                Assert.Equal(mesh.Lod(l).Stats.Verts, hit.Lods[l].Stats.Verts);
            }
            Assert.Single(hit!.Masks);
            Assert.Equal(mesh.Masks.Single().Value, hit.Masks[0].Bits);
            Assert.Equal(mesh.Masks.Single().Key, hit.Masks[0].Key);
            Assert.Equal((1, new FileInfo(path).Length), cache.Census());
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public void ACorruptedPayloadByteIsReportedAndDeleted()
    {
        var dir = TempDir();
        try
        {
            var (cache, path) = Written(dir);
            var bytes = File.ReadAllBytes(path);
            // A byte in the middle of the file: inside LOD0's arrays, well past the header.
            bytes[bytes.Length / 2] ^= 0x01;
            File.WriteAllBytes(path, bytes);
            var hit = cache.TryLoad(Piece.Value.Recipe.Hash, out var warning);
            Assert.Null(hit);
            Assert.NotNull(warning);
            Assert.Contains("REJECTED", warning!, StringComparison.Ordinal);
            Assert.Contains("deleted", warning, StringComparison.Ordinal);
            Assert.False(File.Exists(path), "a rejected file must be deleted, so it is rebuilt rather than refused on every boot");
            // Gone, so the next read is a plain miss: no warning, and the caller meshes and writes it again.
            Assert.Null(cache.TryLoad(Piece.Value.Recipe.Hash, out var again));
            Assert.Null(again);
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public void AByteOnlyTheChecksumCoversIsRejected()
    {
        var dir = TempDir();
        try
        {
            var (cache, path) = Written(dir);
            var bytes = File.ReadAllBytes(path);
            // The last byte is the mask's last word: no mesh hash covers it, so only the SHA-256 can see this flip.
            bytes[^1] ^= 0x80;
            File.WriteAllBytes(path, bytes);
            Assert.Null(cache.TryLoad(Piece.Value.Recipe.Hash, out var warning));
            Assert.Contains("payload checksum mismatch", warning!, StringComparison.Ordinal);
            Assert.False(File.Exists(path));
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public void AFileUnderAnotherKeyIsRefused()
    {
        var dir = TempDir();
        try
        {
            var (_, path) = Written(dir);
            // The same bytes renamed onto another config's name: the header still names the first key.
            var other = new PeopleDiskCache(dir.FullName, Config ^ 1UL, 1);
            var renamed = other.PathOf(Piece.Value.Recipe.Hash);
            File.Copy(path, renamed);
            Assert.Null(other.TryLoad(Piece.Value.Recipe.Hash, out var warning));
            Assert.Contains("its header holds the key", warning!, StringComparison.Ordinal);
            Assert.False(File.Exists(renamed));
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public void AnIndexPastTheVerticesIsRefused()
    {
        var dir = TempDir();
        try
        {
            // A writer defect: LOD2's first index points past its vertices. Store writes it faithfully (with a valid
            // checksum and the broken arrays' own mesh hash), and the reader must still never hand it to the RenderingServer.
            var good = PeopleCacheEntry.Of(Piece.Value);
            var lod2 = good.Lods[2];
            var broken = new BodyArrays
            {
                Positions = lod2.Positions, Normals = lod2.Normals, Colors = lod2.Colors, Custom0 = lod2.Custom0, Custom1 = lod2.Custom1,
                Bones = lod2.Bones, Weights = lod2.Weights, IndicesCcw = (int[])lod2.IndicesCcw.Clone(), FlameIndicesCcw = lod2.FlameIndicesCcw,
                Version = lod2.Version, Stats = lod2.Stats, Rest = lod2.Rest,
            };
            broken.IndicesCcw[0] = lod2.Positions.Length + 5;
            var entry = good with { Lods = new[] { good.Lods[0], good.Lods[1], broken } };
            var cache = new PeopleDiskCache(dir.FullName, Config, 1);
            Assert.StartsWith("cache=new", cache.Store(42UL, entry), StringComparison.Ordinal);
            Assert.Null(cache.TryLoad(42UL, out var warning));
            Assert.Contains("past", warning!, StringComparison.Ordinal);
            Assert.False(File.Exists(cache.PathOf(42UL)));
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public void AMissingFileIsAPlainMiss()
    {
        var dir = TempDir();
        try
        {
            var cache = new PeopleDiskCache(dir.FullName, Config, 1);
            Assert.Null(cache.TryLoad(7UL, out var warning));
            Assert.Null(warning);
            Assert.Equal((0, 0L), cache.Census());
            Assert.Throws<ArgumentException>(() => new PeopleDiskCache("relative/dir", Config, 1));
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public void AWritePrunesTheRecipeUnderOtherKeys()
    {
        var dir = TempDir();
        try
        {
            var (_, first) = Written(dir, Config);
            var (_, second) = Written(dir, Config ^ 0xffUL);
            Assert.False(File.Exists(first), "the same recipe under a superseded key is never asked for again and must not pile up");
            Assert.True(File.Exists(second));
        }
        finally { dir.Delete(recursive: true); }
    }
}
