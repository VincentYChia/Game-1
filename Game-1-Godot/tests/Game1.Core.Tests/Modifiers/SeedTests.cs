using System.Security.Cryptography;
using System.Text;
using Game1.Core.Looks;
using Game1.Core.Looks.Modifiers;
using Xunit;

namespace Game1.Core.Tests.Modifiers;

/// <summary>
/// The stack's seed function is BIT-EQUAL to the shipped StableSeed (VISUAL_ASSET_SYSTEM.md R13; FOLD_IN 3.4
/// SeedTests). Game1.Core.Tests cannot compile scripts/StableSeed.cs (namespace Game1.Godot, outside Core), so the
/// corpus below was printed BY THE SHIPPED StableSeed (a scratch console linking scripts/StableSeed.cs, recorded in
/// VS1's API.md): raw float bits of the stream, of Range, of Int and of Hash01 for each key. And because a pinned
/// corpus would go stale silently if StableSeed changed, the test also pins the SHA-256 of scripts/StableSeed.cs: an
/// edit there turns this red until the corpus is re-printed from the new stream. Red on: a changed hash.
/// </summary>
public class SeedTests
{
    private sealed record Row(string Key, uint[] Next, uint[] Ranges, int Int06, uint Hash01);

    private static readonly (float Lo, float Hi)[] Ranges = { (0f, 1f), (-8f, 8f), (-0.1f, 0.1f), (3f, 12f) };

    private static readonly Row[] Corpus =
    {
        new("", new uint[] { 0x3E0A99DC, 0x3ECB5E42, 0x3F3FBE41, 0x3F01AFBA }, new uint[] { 0x3E0A99DC, 0xC0BAB312, 0xBD955C0E, 0x4086FB46 }, 0, 0x3E0A99DC),
        new("a", new uint[] { 0x3DD575C0, 0x3EF2DB3C, 0x3F1F401B, 0x3DEA07A8 }, new uint[] { 0x3DD575C0, 0xC0CAA290, 0xBDA21BA6, 0x407C091E }, 0, 0x3DD575C0),
        new("wolf_dire:hue", new uint[] { 0x3DF8BCD8, 0x3EC6889A, 0x3F3887B8, 0x3F33567F }, new uint[] { 0x3DF8BCD8, 0xC0C1D0CA, 0xBD9B0D6E, 0x4082FA8E }, 0, 0x3DF8BCD8),
        new("frost_wolf_fixture:hue", new uint[] { 0x3F5163D4, 0x3F5D7621, 0x3E52AE34, 0x3F6A6D4F }, new uint[] { 0x3F5163D4, 0x40A2C7A8, 0x3D823953, 0x4125C827 }, 5, 0x3F5163D4),
        new("beetle_titan:hue", new uint[] { 0x3F317D57, 0x3ECD0034, 0x3F566AA8, 0x3F6798C9 }, new uint[] { 0x3F317D57, 0x4045F55C, 0x3D1E5DE2, 0x4113D681 }, 4, 0x3F317D57),
        new("iron_shortsword", new uint[] { 0x3F4D3B5F, 0x3EE6DF18, 0x3F524FED, 0x3F5CC5BA }, new uint[] { 0x3F4D3B5F, 0x409A76BE, 0x3D772462, 0x41237166 }, 5, 0x3F4D3B5F),
        new("Glacier Wolf", new uint[] { 0x3F509633, 0x3F4002B8, 0x3EE27C26, 0x3F57EF0A }, new uint[] { 0x3F509633, 0x40A12C66, 0x3D80F051, 0x4125547C }, 5, 0x3F509633),
        new("\u00e9l\u00e8ve", new uint[] { 0x3D08BD80, 0x3D023C10, 0x3EF41BB2, 0x3F6E1C19 }, new uint[] { 0x3D08BD80, 0xC0EEE850, 0xBDBF2040, 0x40533AA6 }, 0, 0x3D08BD80),
        new("x:y:z:0123456789", new uint[] { 0x3EADC214, 0x3F0B5391, 0x3F5BB8CD, 0x3F015FAC }, new uint[] { 0x3EADC214, 0xC0247BD8, 0xBD039646, 0x40C1BD2B }, 2, 0x3EADC214),
        new("frost_wolf_fixture:len", new uint[] { 0x3E152680, 0x3E4D1EA0, 0x3D770AB0, 0x3EBD22CC }, new uint[] { 0x3E152680, 0xC0B56CC0, 0xBD9123CD, 0x4089F2D4 }, 1, 0x3E152680),
    };

    private static uint Bits(float f) => (uint)BitConverter.SingleToInt32Bits(f);

    [Fact]
    public void SeedEqualsStableSeedBitForBit()
    {
        foreach (var row in Corpus)
        {
            var s = new Seed(row.Key);
            for (var i = 0; i < row.Next.Length; i++)
                Assert.True(row.Next[i] == Bits(s.Next()), $"'{row.Key}' Next #{i}");
            for (var i = 0; i < Ranges.Length; i++)
                Assert.True(row.Ranges[i] == Bits(new Seed(row.Key).Range(Ranges[i].Lo, Ranges[i].Hi)), $"'{row.Key}' Range {Ranges[i]}");
            Assert.Equal(row.Int06, new Seed(row.Key).Int(0, 6));
            Assert.Equal(row.Hash01, Bits(Seed.Hash01(row.Key)));
            Assert.Equal(row.Ranges[1], Bits(Seed.Range(row.Key, -8f, 8f)));
        }
    }

    [Fact]
    public void TheStableSeedSourceIsTheOneTheCorpusWasPrintedFrom()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        string? file = null;
        for (; dir is not null && file is null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "scripts", "StableSeed.cs"))) file = Path.Combine(dir.FullName, "scripts", "StableSeed.cs");
        Assert.NotNull(file);
        var text = File.ReadAllText(file!).Replace("\r\n", "\n");
        var sha = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
        Assert.Equal("0b302f14f3828acfb049698d514352e0c40ddda754250d861b5638cd242b289e", sha);
    }

    [Fact]
    public void Fnv1a64EqualsTheLookHash()
    {
        // BodyRecipe.Fnv1a64 and LookHash.Fnv1a64 are one algorithm (LookHashTests holds them equal); the stack's
        // copy joins them. Published FNV-1a 64 vectors for ASCII, plus a non-ASCII key.
        Assert.Equal(0xcbf29ce484222325UL, Seed.Fnv1a64(""));
        Assert.Equal(0xaf63dc4c8601ec8cUL, Seed.Fnv1a64("a"));
        Assert.Equal(0x85944171f73967e8UL, Seed.Fnv1a64("foobar"));
        foreach (var k in new[] { "wolf", "\u00e9l\u00e8ve", "kit=7|race=versyn", "x:y:z" })
            Assert.Equal(LookHash.Fnv1a64(k), Seed.Fnv1a64(k));
    }
}
