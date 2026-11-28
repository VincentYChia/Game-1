using System.Globalization;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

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
///     (1, 0); SlopeVarianceOf is 1 - L^2; ToksvigRoughness is the identity at zero variance, monotone and capped at 1;
///   * F4b (patterns as rows): the layer list is gear-details.json's rows, the 21 built-in layers lead it byte-equal, the
///     atlas is pinned at 48 layers in the source, and every CELL layer (the shipped cell rows, whatever they are, and two
///     test-local fixtures that pin the parametric generator by golden) passes the cell gate: a figure on a ground that
///     still reads at the mip where its period draws fully, and repeats by its cell. No case names a shipped cell row, so
///     a new brocade or mon is rows with no test edit.
/// </summary>
public class DetailAtlasTests
{
    private static readonly Lazy<byte[][]> Atlas = new(() => DetailAtlas.Build(DetailAtlas.Version));

    private readonly ITestOutputHelper _out;

    public DetailAtlasTests(ITestOutputHelper output) => _out = output;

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

    /// <summary>The hash of the 21 built-in layers in order (DetailAtlas.Hash's law): the whole atlas's golden before F4b,
    /// so it still is the atlas's first 21 layers' after it, byte for byte.</summary>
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
        Assert.Equal(DetailAtlas.LayerIds.Count, DetailAtlas.ElementKinds.Count);
    }

    /// <summary>
    /// The 21 layers the atlas draws with its own generators are byte-equal to F2d's goldens and lead the layer list in
    /// their order (F4b's done-when: "the 21 existing layers are byte-equal"). F4b made the layer list DATA (gear-details.json
    /// rows), so a cell row the file appends is a 22nd layer and never moves these: the test names no appended id, which is
    /// what lets a new motif be rows only. Mutation (records): moving a generator constant names its layer; reordering two
    /// shipped atlas rows, or putting a new atlas row before the motifs' end, fails the order.
    /// </summary>
    [Fact]
    public void EveryLayerHasItsGoldenHash()
    {
        var atlas = Atlas.Value;
        Assert.Equal(Goldens.Select(g => g.Id), DetailAtlas.LayerIds.Take(Goldens.Length));
        Assert.Equal(Goldens.Select(g => g.Id), DetailAtlas.BuiltInLayerIds);
        var wrong = Goldens.Select((g, i) => (g.Id, Want: g.Hash, Got: DetailAtlas.LayerHash(atlas[i])))
                           .Where(r => r.Want != r.Got)
                           .Select(r => $"{r.Id}: golden 0x{r.Want:X16}, built 0x{r.Got:X16}").ToArray();
        Assert.True(wrong.Length == 0, "layers moved:\n" + string.Join("\n", wrong));
        Assert.Equal(AtlasGolden, DetailAtlas.Hash(atlas.Take(Goldens.Length).ToArray()));
        // Every layer after them is a cell row: the parametric generator's, never a 22nd C# generator.
        var vocab = PatternVocabulary.Shipped;
        for (var i = Goldens.Length; i < vocab.LayerIds.Count; i++)
            Assert.True(vocab.LayerCells[i] is not null, $"{vocab.LayerIds[i]}: an appended layer is a cell row");
    }

    /// <summary>
    /// F4b's source test: the atlas is pinned at 48 layers x 349,524 B = 16,777,152 B (16.8 MB of VRAM with every mip;
    /// PLAN section 6's risk row), in the source text as well as by value, so widening it is an edit a review sees, never a
    /// drive-by. A 49th layer is refused loudly by the vocabulary (PatternRowsTests.AFortyNinthLayerIsRefusedLoudly).
    /// </summary>
    [Fact]
    public void TheAtlasIsPinnedAtFortyEightLayers()
    {
        Assert.Equal(48, DetailAtlas.MaxLayers);
        Assert.Equal(349_524, DetailAtlas.BytesPerLayer);
        Assert.Equal(16_777_152L, (long)DetailAtlas.MaxLayers * DetailAtlas.BytesPerLayer);
        var src = File.ReadAllText(Path.Combine(HeldGlobAudit.FindSourceRoot(), "src", "Game1.Core", "Looks", "Details", "DetailAtlas.cs"));
        Assert.Contains("public const int MaxLayers = 48;", src, StringComparison.Ordinal);
        Assert.True(DetailAtlas.LayerIds.Count <= DetailAtlas.MaxLayers);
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

    // ---- F4b: the parametric cellular generator ---------------------------------------------------------------------
    //
    // Two FIXTURE cells (test-local rows, never shipped) cover all six shapes, both reliefs, the stagger, the jitter and the
    // turn, so the generator is pinned by its own goldens whatever the shipped file holds: a designer adding or tuning a
    // cell row in gear-details.json edits no test (the drill's empty *.cs diff), while a moved generator constant still
    // names itself here. The shipped cell rows are held by the data-driven gates below (read, repeat, equal to the atlas).

    /// <summary>The fixture cells as rows of the one reader (PatternCells.Read), by id.</summary>
    private static readonly (string Id, string Json)[] FixtureCells =
    [
        ("fixture.raised", """
            { "texels": [32, 16], "stagger": 0.5, "jitter": 0.08, "relief": "raised", "ground": 0.35, "line": 0.8,
              "figures": [ { "shape": "rosette", "r": 0.3, "lobes": 6, "lobeDepth": 0.4, "inner": 0.25 },
                           { "shape": "disc", "r": 0.06 },
                           { "shape": "lozenge", "r": 0.12, "width": 0.5, "at": [0, 0], "turn": 30 } ] }
            """),
        ("fixture.carved", """
            { "texels": [64, 64], "relief": "carved", "line": 1.5,
              "figures": [ { "shape": "ring", "r": 0.45, "inner": 0.85 },
                           { "shape": "cross", "r": 0.3, "width": 0.18, "turn": 45 },
                           { "shape": "scale", "r": 0.15, "width": 0.3, "at": [0.5, 0.75] } ] }
            """),
    ];

    /// <summary>The fixture layers' goldens, typed from a separate process's build (F4b, 2026-11-19).</summary>
    private static readonly (string Id, ulong Hash)[] FixtureGoldens =
    [
        ("fixture.raised", 0xEF58BB755183AE6A), ("fixture.carved", 0x80B5B9AEA89ADBB5),
    ];

    private static CellPattern Fixture(string id)
        => PatternCells.Read(id, JsonNode.Parse(FixtureCells.Single(f => f.Id == id).Json), "fixture");

    private static readonly Lazy<(string Id, CellPattern Cell, byte[] Layer)[]> FixtureLayers =
        new(() => FixtureCells.Select(f => (f.Id, Fixture(f.Id), DetailAtlas.BuildCellLayer(Fixture(f.Id)))).ToArray());

    /// <summary>Every cellular layer there is to judge: the shipped cell rows (from the vocabulary, whatever they are) and
    /// the two fixtures.</summary>
    private static IEnumerable<(string Id, CellPattern Cell, byte[] Layer)> CellLayers()
    {
        var vocab = PatternVocabulary.Shipped;
        for (var i = 0; i < vocab.LayerIds.Count; i++)
            if (vocab.LayerCells[i] is { } cell) yield return (vocab.LayerIds[i], cell, Atlas.Value[i]);
        foreach (var f in FixtureLayers.Value) yield return f;
    }

    [Fact]
    public void TheCellGeneratorHasItsGoldenHashes()
    {
        var got = FixtureLayers.Value.Select(f => (f.Id, Hash: DetailAtlas.LayerHash(f.Layer))).ToArray();
        foreach (var (id, h) in got) _out.WriteLine($"[cellgolden] {id} 0x{h:X16}");
        var wrong = FixtureGoldens.Zip(got).Where(p => p.First.Hash != p.Second.Hash)
                                  .Select(p => $"{p.First.Id}: golden 0x{p.First.Hash:X16}, built 0x{p.Second.Hash:X16}").ToArray();
        Assert.True(wrong.Length == 0, "the cell generator moved:\n" + string.Join("\n", wrong));
        // A second build of one cell is the same bytes (no state, no clock), and a shipped cell row's layer is exactly what
        // BuildCellLayer draws for it: one generator, one path.
        Assert.True(DetailAtlas.BuildCellLayer(Fixture("fixture.raised")).AsSpan().SequenceEqual(FixtureLayers.Value[0].Layer));
        var vocab = PatternVocabulary.Shipped;
        for (var i = 0; i < vocab.LayerIds.Count; i++)
            if (vocab.LayerCells[i] is { } cell)
                Assert.True(DetailAtlas.BuildCellLayer(cell).AsSpan().SequenceEqual(Atlas.Value[i]), vocab.LayerIds[i]);
    }

    /// <summary>
    /// THE CELL GATE (F4b; delta section 2: a text gate, its thresholds fixed in PROGRESS.md before the first measure): every
    /// cellular layer is a FIGURE ON A GROUND that still reads where its period draws fully. At mip 0: a height range of at
    /// least 48 and a slope energy above 0.02 (the bars every layer meets), and a figure share (the mask's mean) of 0.15-0.75,
    /// so both the ground and the figure are there for their colour roles. At the mip where one cell has shrunk to the
    /// depthsByPx <c>inkFullPeriodPx</c> footprint (the distance at which an INK pattern is drawn in full, from gear-details.json),
    /// the mask's and the height's spread keep at least 0.5 and 0.4 of their mip-0 spread: the figure has not dissolved into
    /// its mean where the INK law still promises it. This is the "draws at eye8" read as numbers: eye8 samples a layer at the
    /// mip its record's period and the pixel footprint select, and from that footprint on the pattern fades by law.
    /// </summary>
    [Fact]
    public void EveryCellularLayerReadsWhereItsPeriodDrawsFully()
    {
        var full = InkFullPeriodPx();
        var bad = new List<string>();
        foreach (var (id, cell, layer) in CellLayers())
        {
            var (line, pass) = CellGate(id, cell, layer, full);
            _out.WriteLine(line);
            if (!pass) bad.Add(line);
        }
        Assert.True(bad.Count == 0, "cellular layers outside the gate:\n" + string.Join("\n", bad));
    }

    private static double InkFullPeriodPx() => GearDetailsConfig.Load(LookConfigTests.Root).Config!.Depths.InkFullPeriodPx;

    /// <summary>The cell gate on one layer: its printed line and whether every bar holds (the thresholds above, fixed
    /// before F4b's first measure; one predicate, so the negative cases below judge exactly what the gate judges).</summary>
    private static (string Line, bool Pass) CellGate(string id, CellPattern cell, byte[] layer, double full)
    {
        var k = 0;
        while (k + 1 < DetailAtlas.MipLevels && (cell.U >> (k + 1)) >= full) k++;
        var (h0, m0, share, lo, hi) = Spread(layer, 0);
        var (hk, mk, _, _, _) = Spread(layer, k);
        var energy = DetailAtlas.SlopeEnergy(layer).Energy;
        var line = string.Create(CultureInfo.InvariantCulture,
            $"[cellgate] {id} U={cell.U} V={cell.V} height {lo}-{hi} energy {energy:F3} figure share {share:F3}; mip {k} (cell {cell.U >> k} texels, inkFullPeriodPx {full}): mask spread {mk / m0:F3} of mip 0, height spread {hk / h0:F3}");
        var pass = hi - lo >= 48 && energy > 0.02 && share is >= 0.15 and <= 0.75 && mk >= 0.5 * m0 && hk >= 0.4 * h0;
        return (line, pass);
    }

    /// <summary>
    /// F4b-fix (review minor): both new gates are shown able to fail, on cells built for it, so a green gate is a reading
    /// and not a tautology. The cell gate refuses a disc of radius 0.05 (a figure share far under its 0.15 floor: a speck
    /// on a ground, no figure for a colour role to bind). The repeat check refuses a staggered cell judged by one row
    /// (U, RowStep) instead of its true period (U, 2 x RowStep): the half-cell shift is a seam it must see.
    /// </summary>
    [Fact]
    public void TheCellGatesRefuseALayerBuiltToFailThem()
    {
        var speck = PatternCells.Read("negative.speck", JsonNode.Parse("""
            { "texels": [32, 32], "relief": "raised", "figures": [ { "shape": "disc", "r": 0.05 } ] }
            """), "negative");
        var (line, pass) = CellGate("negative.speck", speck, DetailAtlas.BuildCellLayer(speck), InkFullPeriodPx());
        _out.WriteLine(line);
        Assert.False(pass, "a speck of a figure passed the cell gate: " + line);
        Assert.True(Spread(DetailAtlas.BuildCellLayer(speck), 0).Share < 0.15, line);

        var staggered = PatternCells.Read("negative.stagger", JsonNode.Parse("""
            { "texels": [32, 32], "stagger": 0.5, "relief": "raised", "figures": [ { "shape": "disc", "r": 0.3 } ] }
            """), "negative");
        Assert.Equal(0, staggered.Jitter);
        Assert.Equal(2 * staggered.RowStep, staggered.V);
        var layer = DetailAtlas.BuildCellLayer(staggered);
        var (offTrue, worstTrue) = RepeatDiff(layer, staggered.U, staggered.V);
        var (offRow, worstRow) = RepeatDiff(layer, staggered.U, staggered.RowStep);
        _out.WriteLine($"[cellrepeat] negative.stagger by ({staggered.U}, {staggered.V}): {offTrue} differ, worst {worstTrue}; by one row ({staggered.U}, {staggered.RowStep}): {offRow} differ, worst {worstRow}");
        Assert.True(RepeatHolds(offTrue, worstTrue), "the staggered cell does not repeat by its true period");
        Assert.False(RepeatHolds(offRow, worstRow), "the repeat check passed a staggered cell judged by one row");
    }

    /// <summary>The spread (standard deviation, bytes) of the height (B) and the mask (A) over mip <paramref name="k"/>,
    /// the mask's mean as a share of 255, and mip 0's height range.</summary>
    private static (double Height, double Mask, double Share, int Lo, int Hi) Spread(byte[] layer, int k)
    {
        var size = DetailAtlas.Size >> k;
        var off = DetailAtlas.MipOffset(k);
        double sh = 0, shh = 0, sm = 0, smm = 0;
        int lo = 255, hi = 0, n = size * size;
        for (var t = 0; t < n; t++)
        {
            double h = layer[off + 4 * t + 2], m = layer[off + 4 * t + 3];
            sh += h; shh += h * h; sm += m; smm += m * m;
            lo = Math.Min(lo, (int)h);
            hi = Math.Max(hi, (int)h);
        }
        double mh = sh / n, mm = sm / n;
        return (Math.Sqrt(Math.Max(0, shh / n - mh * mh)), Math.Sqrt(Math.Max(0, smm / n - mm * mm)), mm / 255, lo, hi);
    }

    /// <summary>A cellular layer with no jitter repeats exactly by its cell (U, V): the lattice and its stagger wrap by the
    /// tile, so a wrong period would draw a seam where the shader wraps it. Data-driven over the shipped cell rows and the
    /// fixtures (a jittered layer wraps by the tile instead, which its cells' wrapped hash makes seamless).</summary>
    [Fact]
    public void EveryCellularLayerWithoutJitterRepeatsByItsCell()
    {
        foreach (var (id, cell, layer) in CellLayers())
        {
            if (cell.Jitter != 0) continue;
            var (off, worst) = RepeatDiff(layer, cell.U, cell.V);
            _out.WriteLine($"[cellrepeat] {id} by ({cell.U}, {cell.V}): {off} channel bytes differ, worst {worst}");
            Assert.True(RepeatHolds(off, worst), $"{id}: {off} channel bytes differ under its repeat, worst {worst}");
        }
    }

    /// <summary>How many mip-0 channel bytes differ from the byte (<paramref name="du"/>, <paramref name="dv"/>) texels on
    /// (wrapped by the tile), and the worst difference.</summary>
    private static (int Off, int Worst) RepeatDiff(byte[] layer, int du, int dv)
    {
        int worst = 0, off = 0;
        for (var y = 0; y < DetailAtlas.Size; y++)
            for (var x = 0; x < DetailAtlas.Size; x++)
                for (var c = 0; c < 4; c++)
                {
                    var d = Math.Abs(layer[4 * (y * DetailAtlas.Size + x) + c]
                                     - layer[4 * (((y + dv) % DetailAtlas.Size) * DetailAtlas.Size + (x + du) % DetailAtlas.Size) + c]);
                    worst = Math.Max(worst, d);
                    if (d != 0) off++;
                }
        return (off, worst);
    }

    /// <summary>The repeat bar: at most one step of rounding in at most 64 channel bytes of the tile.</summary>
    private static bool RepeatHolds(int off, int worst) => worst <= 1 && off <= 64;

    /// <summary>The generator's one trigonometric call is a fixed polynomial: equal to the platform's within 1e-14 over a
    /// full sweep, exact at zero (an unturned figure never meets it), and the same double whatever the call order.</summary>
    [Fact]
    public void TheTurnIsAFixedPolynomial()
    {
        Assert.Equal((1.0, 0.0), DetailAtlas.CosSinDegrees(0));
        for (var d = -360.0; d <= 360.0; d += 7.5)
        {
            var (c, s) = DetailAtlas.CosSinDegrees(d);
            Assert.InRange(c - Math.Cos(d * Math.PI / 180), -1e-14, 1e-14);
            Assert.InRange(s - Math.Sin(d * Math.PI / 180), -1e-14, 1e-14);
        }
        Assert.Equal(DetailAtlas.CosSinDegrees(30), DetailAtlas.CosSinDegrees(390));
    }
}
