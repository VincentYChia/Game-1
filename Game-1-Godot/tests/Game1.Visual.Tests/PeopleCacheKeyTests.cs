using Game1.Godot;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// THE PEOPLE DISK CACHE'S CONFIG KEY (PEOPLE_AND_GEAR_BUILD_SPEC 5.5 "The key", T27; task W1c).
///
/// <c>peopleConfigHash = PeopleCacheKey.Compose(bodyConfigHash, kitVersion, MaskVersion, kitBytes, weaponBytes,
/// paletteBytes)</c>. A cached piece is valid only while every one of those is unchanged, so a key that ignored any
/// one input would serve a stale mesh or mask. These cases inject each input as a plain value (the body-config hash as
/// a number: the game's real one lives in an engine-bound file no test links, fact 73) and prove:
///   * each of the six inputs, changed alone, moves the key;
///   * moving one byte across the boundary of two files moves it (the lengths are hashed);
///   * the key is FNV-1a 64 over the documented byte stream, pinned against an independent copy of that stream here, so
///     a reordered input or a changed constant cannot pass;
///   * the same inputs give the same key (no clock, no RNG, no process seed).
///
/// Mutations that turn this file red: drop any one input from Compose (EveryInputMovesTheKey); hash the files without
/// their lengths (AByteMovedAcrossAFileBoundaryMovesTheKey); reorder two inputs (TheKeyIsFnv1aOverTheDocumentedStream).
/// </summary>
public class PeopleCacheKeyTests
{
    private static readonly byte[] KitBytes = { 0x7B, 0x22, 0x61, 0x22, 0x3A, 0x31, 0x7D };
    private static readonly byte[] WeaponBytes = { 0x7B, 0x7D };
    private static readonly byte[] PaletteBytes = { 0x5B, 0x30, 0x2C, 0x31, 0x5D };

    private static ulong Key(ulong body = 0x0123456789ABCDEFUL, int kit = 1, int mask = 1,
                             byte[]? kitBytes = null, byte[]? weapon = null, byte[]? palette = null)
        => PeopleCacheKey.Compose(body, kit, mask, kitBytes ?? KitBytes, weapon ?? WeaponBytes, palette ?? PaletteBytes);

    private static byte[] Flip(byte[] b, int at)
    {
        var c = (byte[])b.Clone();
        c[at] ^= 0x01;
        return c;
    }

    [Fact]
    public void EveryInputMovesTheKey()
    {
        var basis = Key();
        Assert.Equal(basis, Key());                                              // deterministic
        Assert.NotEqual(basis, Key(body: 0x0123456789ABCDEEUL));                 // a mesher or shading edit (one bit)
        Assert.NotEqual(basis, Key(body: 0x8123456789ABCDEFUL));                 // the high byte reaches the key too
        Assert.NotEqual(basis, Key(kit: 2));                                     // kitVersion
        Assert.NotEqual(basis, Key(mask: 2));                                    // MaskVersion
        Assert.NotEqual(basis, Key(kitBytes: Flip(KitBytes, 3)));                // humanoid-kit.json
        Assert.NotEqual(basis, Key(weapon: Flip(WeaponBytes, 1)));               // weapon-models.json
        Assert.NotEqual(basis, Key(palette: Flip(PaletteBytes, 0)));             // material-palette.json
        // kitVersion and MaskVersion are separate inputs, not one sum: swapping them moves the key.
        Assert.NotEqual(Key(kit: 1, mask: 2), Key(kit: 2, mask: 1));
    }

    [Fact]
    public void AByteMovedAcrossAFileBoundaryMovesTheKey()
    {
        // The same byte stream split differently between two files is a different set of configs.
        var a = PeopleCacheKey.Compose(7, 1, 1, new byte[] { 1, 2, 3 }, new byte[] { 4 }, Array.Empty<byte>());
        var b = PeopleCacheKey.Compose(7, 1, 1, new byte[] { 1, 2 }, new byte[] { 3, 4 }, Array.Empty<byte>());
        var c = PeopleCacheKey.Compose(7, 1, 1, new byte[] { 1, 2 }, new byte[] { 3 }, new byte[] { 4 });
        Assert.NotEqual(a, b);
        Assert.NotEqual(b, c);
        Assert.NotEqual(a, c);
    }

    [Fact]
    public void TheKeyIsFnv1aOverTheDocumentedStream()
    {
        // An independent copy of the stream PeopleCacheKey documents: the body-config hash (8 bytes, least significant
        // first), kitVersion and MaskVersion (4 bytes each), then each file behind its 4-byte length.
        static ulong Reference(ulong body, int kit, int mask, byte[] k, byte[] w, byte[] p)
        {
            var stream = new List<byte>();
            stream.AddRange(BitConverter.GetBytes(body));
            if (!BitConverter.IsLittleEndian) throw new InvalidOperationException("the reference assumes a little-endian host");
            stream.AddRange(BitConverter.GetBytes(kit));
            stream.AddRange(BitConverter.GetBytes(mask));
            foreach (var file in new[] { k, w, p })
            {
                stream.AddRange(BitConverter.GetBytes(file.Length));
                stream.AddRange(file);
            }
            var h = 14695981039346656037UL;
            foreach (var b in stream) { h ^= b; h *= 1099511628211UL; }
            return h;
        }
        Assert.Equal(Reference(0x0123456789ABCDEFUL, 1, 1, KitBytes, WeaponBytes, PaletteBytes), Key());
        Assert.Equal(Reference(42, 3, 9, Array.Empty<byte>(), new byte[] { 255 }, KitBytes),
                     PeopleCacheKey.Compose(42, 3, 9, Array.Empty<byte>(), new byte[] { 255 }, KitBytes));
        // The empty configs: FNV-1a 64 over 28 zero bytes (8 + 4 + 4 + three empty files' lengths), never the bare
        // offset basis, because the lengths are hashed even when the files are empty.
        var empty = PeopleCacheKey.Compose(0, 0, 0, Array.Empty<byte>(), Array.Empty<byte>(), Array.Empty<byte>());
        Assert.Equal(Reference(0, 0, 0, Array.Empty<byte>(), Array.Empty<byte>(), Array.Empty<byte>()), empty);
        Assert.NotEqual(14695981039346656037UL, empty);
    }
}
