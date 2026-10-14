using Game1.Core.Looks;
using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// THE DETAIL ATLAS (people spec 5.12.5; F2d; API.md section 6, rules R3 and B4): the closed vocabulary of pattern
/// tiles generated in Core, and the one filtered-response law (TailOf, SlopeVarianceOf, ToksvigRoughness).
///
/// What these cases pin:
///   * every layer has its typed golden hash, and so has the whole atlas (the hash F2f folds into the people cache key):
///     the goldens were produced by another process, so equality here is the cross-process half of determinism, and
///     moving any one generator constant turns its layer's row red (F2d's done-when; shown by mutation in the records);
///   * the bytes are equal on 1 and 8 threads (T53's atlas half);
///   * every layer's cell is a power of two, so it divides the tile at every mip (R3, FP's probe 2), and the strictly
///     periodic layers really repeat by their cell (a wrong cell would draw a seam where the shader wraps it);
///   * every mip is the exact rounded box mean of mip 0, so the 1x1 mip IS the layer's mean and the value modulation is
///     centred on it (R3's mean-preserving rule); the gradient averages toward flat;
///   * each layer is a picture, not a blank: a full height range, a slope energy, and the mail layers' true cavities;
///     riveted and butted mail differ (the closure is drawn), and no two layers are one;
///   * the law: the tail of an atlas pattern comes from its 1x1 mip, an analytic pattern's from its contrast, plain's is
///     (1, 0); SlopeVarianceOf is 1 - L^2; ToksvigRoughness is the identity at zero variance, monotone and capped at 1.
/// </summary>
public class DetailAtlasTests
{
    private static readonly Lazy<byte[][]> Atlas = new(() => DetailAtlas.Build(DetailAtlas.Version));

    /// <summary>The goldens, one per layer in layer order, typed from a separate process's build (F2d, 2026-10-13).</summary>
    private static readonly (string Id, ulong Hash)[] Goldens =
    [
        ("mail.riveted", 0x5F210D7F34CC7B23), ("mail.butted", 0x5151D0E557B81B31), ("mail.scale", 0x1D726889CFA802D2),
        ("mail.lamellar", 0x0C1C72FD5C86812F), ("leather.grain", 0x782F56F284C63126), ("cloth.plain", 0x4A0CDC19E70C3E4D),
        ("cloth.twill", 0x35725687084B42CD), ("wool.felt", 0x2056E8EFD47427E9), ("fur.strand", 0xD344EC8E35C090AB),
        ("metal.planished", 0x002F2817C7FEBBD7), ("metal.ground", 0xAAF1D7166FAE55E9), ("metal.brushed", 0xDC05DF0A75EBC33C),
        ("wood.grain", 0x88AD212FA972BE29), ("pearl", 0xEB905495EE1AFA28), ("rope", 0x32304D5F2A5A96B8),
        ("runningScroll", 0xD2D9B95885C46690), ("interlace", 0xCEB317C9540CBE5E), ("meander", 0xE629ECFBAD66F91D),
        ("diaper", 0x32C0FDE37B252892), ("foliate", 0x08ADC5B8DD27F6F3), ("damask", 0xFBDFA13145E2BADE),
    ];

    private const ulong AtlasGolden = 0xF6283CC13FAFA746;

    [Fact]
    public void AtlasHasOneFullLayerPerId()
    {
        var atlas = Atlas.Value;
        Assert.Equal(DetailAtlas.LayerIds.Count, atlas.Length);
        Assert.True(atlas.Length <= DetailAtlas.MaxLayers);
        Assert.All(atlas, l => Assert.Equal(DetailAtlas.BytesPerLayer, l.Length));
        // The concatenated chain ends exactly at the 1x1 mip's four bytes (the layout Image.CreateFromData reads).
        Assert.Equal(DetailAtlas.BytesPerLayer, DetailAtlas.MipOffset(DetailAtlas.MipLevels - 1) + 4);
        Assert.Equal(DetailAtlas.LayerIds.Count, DetailAtlas.PeriodTexels.Count);
    }

    [Fact]
    public void EveryLayerHasItsGoldenHash()
    {
        var atlas = Atlas.Value;
        Assert.Equal(Goldens.Select(g => g.Id), DetailAtlas.LayerIds);
        var wrong = Goldens.Select((g, i) => (g.Id, Want: g.Hash, Got: DetailAtlas.LayerHash(atlas[i])))
                           .Where(r => r.Want != r.Got)
                           .Select(r => $"{r.Id}: golden 0x{r.Want:X16}, built 0x{r.Got:X16}").ToArray();
        Assert.True(wrong.Length == 0, "layers moved:\n" + string.Join("\n", wrong));
        Assert.Equal(AtlasGolden, DetailAtlas.Hash(atlas));
    }

    [Fact]
    public void AtlasIsEqualOnOneAndEightThreads()
    {
        var one = DetailAtlas.Build(DetailAtlas.Version, new ParallelOptions { MaxDegreeOfParallelism = 1 });
        var eight = DetailAtlas.Build(DetailAtlas.Version, new ParallelOptions { MaxDegreeOfParallelism = 8 });
        Assert.Equal(DetailAtlas.Hash(one), DetailAtlas.Hash(eight));
        for (var i = 0; i < one.Length; i++) Assert.True(one[i].AsSpan().SequenceEqual(eight[i]), DetailAtlas.LayerIds[i]);
    }

    /// <summary>JF (reviews of F2e and F2f: three builds per process): DetailAtlas.Current is ONE copy, made once and
    /// handed to every reader (the cache key's hash, the GPU texture, the tail bake), byte-equal to a fresh build. Mutation
    /// (records): Current building on every read turns this red.</summary>
    [Fact]
    public void TheCurrentAtlasIsOneSharedBuild()
    {
        var a = DetailAtlas.Current;
        Assert.Same(a, DetailAtlas.Current);
        Assert.Equal(DetailAtlas.Hash(DetailAtlas.Build(DetailAtlas.Version)), DetailAtlas.Hash(a));
    }

    [Fact]
    public void BuildRefusesAnUnknownVersion()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => DetailAtlas.Build(DetailAtlas.Version + 1));
        Assert.Equal(-1, DetailAtlas.LayerIndex("plain"));
        Assert.Equal(-1, DetailAtlas.LayerIndex("quilt.channel"));
        Assert.Equal(0, DetailAtlas.LayerIndex("mail.riveted"));
    }

    [Fact]
    public void EveryLayerPeriodDividesEveryMip()
    {
        foreach (var (u, v) in DetailAtlas.PeriodTexels)
            foreach (var p in new[] { u, v })
            {
                Assert.InRange(p, 1, DetailAtlas.Size);
                Assert.Equal(0, p & (p - 1));                      // a power of two
                for (var k = 0; k < DetailAtlas.MipLevels; k++)
                {
                    var size = DetailAtlas.Size >> k;
                    var period = Math.Max(1, p >> k);
                    Assert.Equal(0, size % period);
                }
            }
    }

    /// <summary>The strictly periodic layers' own translation repeats (a staggered or half-dropped pattern repeats after
    /// its stagger): the whole mip 0 must map onto itself under them, channel by channel. The jittered layers (leather,
    /// felt, fur, planish, ground, brushed, wood) wrap their cells by the tile instead, which the tile-wrap case checks.</summary>
    public static TheoryData<string, int, int> StrictRepeats => new()
    {
        { "mail.riveted", 32, 32 }, { "mail.butted", 32, 32 }, { "mail.scale", 32, 32 }, { "mail.lamellar", 16, 128 },
        { "cloth.plain", 32, 32 }, { "cloth.twill", 64, 64 }, { "pearl", 32, 32 }, { "rope", 16, 32 },
        { "runningScroll", 32, 32 }, { "interlace", 32, 32 }, { "meander", 32, 32 }, { "diaper", 32, 32 },
        { "foliate", 64, 64 }, { "damask", 128, 64 },
    };

    [Theory]
    [MemberData(nameof(StrictRepeats))]
    public void StrictLayersRepeatByTheirCell(string id, int du, int dv)
    {
        var layer = Atlas.Value[DetailAtlas.LayerIndex(id)];
        var (cu, cv) = DetailAtlas.PeriodTexels[DetailAtlas.LayerIndex(id)];
        Assert.True(du % cu == 0 && dv % cv == 0, $"{id}: its repeat ({du}, {dv}) is a whole number of cells ({cu}, {cv})");
        int worst = 0, off = 0;
        for (var y = 0; y < DetailAtlas.Size; y++)
            for (var x = 0; x < DetailAtlas.Size; x++)
                for (var c = 0; c < 4; c++)
                {
                    var a = layer[4 * (y * DetailAtlas.Size + x) + c];
                    var b = layer[4 * (((y + dv) % DetailAtlas.Size) * DetailAtlas.Size + (x + du) % DetailAtlas.Size) + c];
                    var d = Math.Abs(a - b);
                    worst = Math.Max(worst, d);
                    if (d != 0) off++;
                }
        // The generator is evaluated at x + 0.5 and x + du + 0.5, the same point of the cell in exact arithmetic; a
        // double's last bit may round one byte the other way, never more, and never on more than a few texels.
        Assert.True(worst <= 1 && off <= 64, $"{id}: {off} channel bytes differ under its repeat, worst {worst}");
    }

    [Fact]
    public void EveryMipIsTheRoundedMeanOfMipZero()
    {
        foreach (var (layer, i) in Atlas.Value.Select((l, i) => (l, i)))
        {
            // The 1x1 mip is the layer's mean, channel by channel: R3's centring is exact.
            var tail = DetailAtlas.MipOffset(DetailAtlas.MipLevels - 1);
            for (var c = 0; c < 4; c++)
            {
                long sum = 0;
                for (var t = 0; t < DetailAtlas.Size * DetailAtlas.Size; t++) sum += layer[4 * t + c];
                const int n = DetailAtlas.Size * DetailAtlas.Size;
                Assert.Equal((int)((sum + n / 2) / n), layer[tail + c]);
            }
            // The slopes cancel over a periodic tile: the 1x1 gradient is flat within a byte or two of rounding.
            Assert.InRange(layer[tail], 126, 130);
            Assert.InRange(layer[tail + 1], 126, 130);
            // A spot check of every mip: texel (1, 2) of mip k is the rounded mean of its block of mip 0.
            for (var k = 1; k <= 6; k++)   // texel (1, 2) exists down to the 4 x 4 mip
            {
                var block = 1 << k;
                var size = DetailAtlas.Size >> k;
                for (var c = 0; c < 4; c++)
                {
                    var sum = 0;
                    for (var y = 2 * block; y < 3 * block; y++)
                        for (var x = block; x < 2 * block; x++)
                            sum += layer[4 * (y * DetailAtlas.Size + x) + c];
                    Assert.Equal((sum + block * block / 2) / (block * block), layer[DetailAtlas.MipOffset(k) + 4 * (2 * size + 1) + c]);
                }
            }
            _ = i;
        }
    }

    [Fact]
    public void EveryLayerIsAPictureAndNoTwoAreOne()
    {
        var atlas = Atlas.Value;
        foreach (var (layer, i) in atlas.Select((l, i) => (l, i)))
        {
            int lo = 255, hi = 0;
            for (var t = 0; t < DetailAtlas.Size * DetailAtlas.Size; t++)
            {
                lo = Math.Min(lo, layer[4 * t + 2]);
                hi = Math.Max(hi, layer[4 * t + 2]);
            }
            Assert.True(hi - lo >= 48, $"{DetailAtlas.LayerIds[i]}: height range {lo}-{hi} is too flat to read");
            Assert.True(DetailAtlas.SlopeEnergy(layer).Energy > 0.02, $"{DetailAtlas.LayerIds[i]} has no slope to light");
        }
        Assert.Equal(atlas.Length, atlas.Select(DetailAtlas.LayerHash).Distinct().Count());
        // Mail is open work: its holes are true cavities with no wire in them.
        foreach (var id in new[] { "mail.riveted", "mail.butted" })
        {
            var layer = atlas[DetailAtlas.LayerIndex(id)];
            var holes = 0;
            for (var t = 0; t < DetailAtlas.Size * DetailAtlas.Size; t++)
                if (layer[4 * t + 2] == 0 && layer[4 * t + 3] == 0) holes++;
            Assert.InRange(holes / (double)(DetailAtlas.Size * DetailAtlas.Size), 0.10, 0.50);
        }
        // Riveted and butted mail differ where the ring closes (the riveted read at eye4) and nowhere it does not matter:
        // the closure stands proud on a riveted ring and is cut on a butted one.
        var r = atlas[DetailAtlas.LayerIndex("mail.riveted")];
        var b = atlas[DetailAtlas.LayerIndex("mail.butted")];
        // Ring (row 0, column 0) is centred at (16, 8); its closure is at (16 + 11.5, 8): texel (27, 8).
        var at = 4 * (8 * DetailAtlas.Size + 27) + 2;
        Assert.True(r[at] > b[at] + 60, $"the closure reads {r[at]} riveted and {b[at]} butted");
    }

    [Fact]
    public void TheTailComesFromTheOneByOneMipOrTheContrast()
    {
        var atlas = Atlas.Value;
        var mail = new PatternRow("mail.riveted", true, 0.020, 0.45, null);
        var tail = DetailAtlas.TailOf(mail, atlas);
        var layer = atlas[0];
        var b1 = layer[DetailAtlas.MipOffset(DetailAtlas.MipLevels - 1) + 2];
        Assert.Equal(1f - 0.45f * (1f - b1 / 255f), tail.Occlusion, 6);
        var energy = DetailAtlas.SlopeEnergy(layer).Energy;
        // The tile's slopes cancel almost entirely at 1x1, so nearly all of c^2 E|s|^2 is variance.
        Assert.InRange(tail.SlopeVariance, 0.45f * 0.45f * (float)energy * 0.98f, 0.45f * 0.45f * (float)energy * 1.0001f);
        Assert.True(tail.Occlusion < 1f);

        Assert.Equal(new DetailAtlas.TailResponse(1f, 0f), DetailAtlas.TailOf(new PatternRow("plain", false, 0, 0, null), atlas));
        var quilt = DetailAtlas.TailOf(new PatternRow("quilt.channel", false, 0.060, 0.25, null), atlas);
        Assert.Equal(1f - 0.25f * DetailAtlas.AnalyticCavity, quilt.Occlusion, 6);
        Assert.Equal(0.25f * 0.25f * DetailAtlas.AnalyticSlopeEnergy, quilt.SlopeVariance, 6);
        // A higher contrast is a stronger tail: the brushed T3 plate is quieter than the planished T1 plate.
        var planished = DetailAtlas.TailOf(new PatternRow("metal.planished", true, 0.030, 0.12, null), atlas);
        var brushed = DetailAtlas.TailOf(new PatternRow("metal.brushed", true, 0.006, 0.03, null), atlas);
        Assert.True(brushed.SlopeVariance < planished.SlopeVariance);

        // A row whose atlas flag disagrees with the layer list, or that names no layer, is refused: never guessed.
        Assert.Throws<ArgumentException>(() => DetailAtlas.TailOf(new PatternRow("mail.riveted", false, 0.02, 0.45, null), atlas));
        Assert.Throws<ArgumentException>(() => DetailAtlas.TailOf(new PatternRow("quilt.channel", true, 0.06, 0.25, null), atlas));
    }

    [Fact]
    public void TheToksvigLawIsTheIdentityAtZeroMonotoneAndCapped()
    {
        Assert.Equal(0f, DetailAtlas.SlopeVarianceOf(1f));
        Assert.Equal(1f, DetailAtlas.SlopeVarianceOf(0f));
        Assert.Equal(0.75f, DetailAtlas.SlopeVarianceOf(0.5f));
        Assert.Equal(1f, DetailAtlas.SlopeVarianceOf(-0.2f));
        Assert.Equal(0f, DetailAtlas.SlopeVarianceOf(1.3f));

        foreach (var r in new[] { 0.1f, 0.24f, 0.45f, 0.58f, 0.92f, 1f })
        {
            Assert.Equal(r, DetailAtlas.ToksvigRoughness(r, 0f));
            Assert.Equal(r, DetailAtlas.ToksvigRoughness(r, -1f));
            Assert.Equal(r, DetailAtlas.ToksvigRoughness(r, float.NaN));
            var last = r;
            foreach (var v in new[] { 0.001f, 0.01f, 0.05f, 0.2f, 1f, 10f })
            {
                var t = DetailAtlas.ToksvigRoughness(r, v);
                Assert.True(t >= last && t <= 1f, $"r {r} variance {v}: {t} after {last}");
                last = t;
            }
        }
        // Monotone in the roughness too, at a fixed variance.
        Assert.True(DetailAtlas.ToksvigRoughness(0.3f, 0.02f) < DetailAtlas.ToksvigRoughness(0.5f, 0.02f));
        // The worked number: mail at 0.45 with its tail reads rougher at range, never a mirror.
        Assert.Equal(MathF.Sqrt(MathF.Sqrt(0.45f * 0.45f * 0.45f * 0.45f + 0.04f)), DetailAtlas.ToksvigRoughness(0.45f, 0.04f));
    }
}
