using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// F4 (review4 PLAN row F4, "the shader terms and tables"): THE PER-LOOK FINISH TABLES (Core's LookFinish, FinishSlot,
/// TierTerms), the role table's surface codes (InkRegions.SurfaceCode and Pack with a look's roles), the CPU mirrors of the
/// detail shaders' element hash and footprint fade (FinishTerms) and the dot (DetailAtlas.Dot). What the row's done-when
/// asks of Core, each a fact here:
/// <list type="bullet">
/// <item>IRREGULARITY PER ELEMENT (the owner's A3): neighbouring mail rings and neighbouring lames differ in value by
///   variation.amount within its tolerance; two seeds choose different rings; at T4 the difference is still at least 0.4
///   times T1's and never zero, and a tier row that would make it smaller is refused
///   (NeighbouringElementsDifferByTheAmount, TwoSeedsChooseDifferentRings, TheT4VariationIsAtLeastFourTenthsOfT1s); and
///   the ELEMENT is the ring, scale or plate the atlas draws, never a cell a ring straddles (TheElementIsTheDrawnRing,
///   the S2.F4 review's blocker);</item>
/// <item>THE TARNISH fades to its clamped mean, so open metal keeps it at range (TheTarnishKeepsItsMeanAtRange);</item>
/// <item>THE 40 PX FIGURE (the stated bound, fixed before measuring): toggling the sparkles, the glimmer line and the
///   variation moves a 40 px figure's mean sRGB luma by less than 1.0 level of 255 each (AFortyPixelFigureKeepsItsMean);</item>
/// <item>THE IDENTITY: every slot of LookFinish.Identity packs to zero, every tier factor to 1 with no sparkles, every
///   family to slot 0, so the detail shaders take no new branch (TheIdentityIsEveryTermOff);</item>
/// <item>THE ROLE TABLE: a record's surface is an index into its look's role table, whose first rows are FW1's fixed roles,
///   so every record packed before F4 keeps its code (ASurfaceIsAnIndexIntoTheLooksRoleTable).</item>
/// </list>
/// The mutations each fact is red on are applied in memory beside it (a fixture of the wrong table), so every check is
/// proven able to fail on every run.
/// </summary>
public class LookFinishTests
{
    private readonly ITestOutputHelper _out;

    public LookFinishTests(ITestOutputHelper output) => _out = output;

    private static FinishSlot Mail(float variation) => new() { Variation = variation };

    /// <summary>The mean absolute difference of U(-1, 1) neighbours, E|u1 - u2| = 2/3: what neighbouring elements at
    /// variation.amount a differ by on average (a x 2/3), the tolerance 10% of it (the sampling error over 4,032 pairs is
    /// about 1%).</summary>
    private const float MeanNeighbourShare = 2f / 3f;
    private const float Tolerance = 0.10f;

    private delegate float ValueOf(float piece, int cellU, int cellV, float phase, float amount);

    private static readonly ValueOf Shipped = (p, u, v, ph, a) => FinishTerms.ElementValue(p, u, v, ph, a);

    private static bool InBand(float mean, float amount, float tolerance)
        => mean >= amount * MeanNeighbourShare * (1f - tolerance) && mean <= amount * MeanNeighbourShare * (1f + tolerance);

    private static (float Mean, float Max) Neighbours(float piece, float phase, float amount, int n, bool alongV)
        => Neighbours(Shipped, piece, phase, amount, n, alongV);

    private static (float Mean, float Max) Neighbours(ValueOf value, float piece, float phase, float amount, int n, bool alongV)
    {
        double sum = 0;
        var max = 0f;
        var pairs = 0;
        for (var i = 0; i < n; i++)
            for (var j = 0; j < n - 1; j++)
            {
                var a = alongV ? value(piece, i, j, phase, amount) : value(piece, j, i, phase, amount);
                var b = alongV ? value(piece, i, j + 1, phase, amount) : value(piece, j + 1, i, phase, amount);
                sum += Math.Abs(a - b);
                max = Math.Max(max, Math.Max(Math.Abs(a - 1f), Math.Abs(b - 1f)));
                pairs++;
            }
        return ((float)(sum / pairs), max);
    }

    [Fact]
    public void NeighbouringElementsDifferByTheAmount()
    {
        const float amount = 0.08f;
        // Mail rings: the elements of the ring lattice (DetailAtlas.ElementOf's integer (column, row)), in u and in v.
        foreach (var alongV in new[] { false, true })
        {
            var (mean, max) = Neighbours(0.42f, 0.0f, amount, 64, alongV);
            _out.WriteLine($"[f4-a3] rings along {(alongV ? "v" : "u")}: mean |dvalue| {mean:0.00000} (expected {amount * MeanNeighbourShare:0.00000} +-{Tolerance:P0}), max |v - 1| {max:0.00000} (amount {amount})");
            Assert.True(InBand(mean, amount, Tolerance), $"neighbouring rings differ by {mean}, outside the band");
            Assert.True(max <= amount + 1e-6f, $"an element is {max} off its base, past the amount {amount}");
        }
        // Lames: on a surface with no field pattern the element is the PIECE (cell word 0, the shader's pd_ec = vec2(0)),
        // so neighbouring lames are neighbouring pieces (their pieceHash bytes). Lames inside one piece's stack share its
        // value until the mesh stream carries a lame index (request F4-3).
        double pieceSum = 0;
        var n = 0;
        for (var k = 0; k < 200; k++)
        {
            pieceSum += Math.Abs(FinishTerms.ElementValue(k / 255f, 0, 0, 0f, amount) - FinishTerms.ElementValue((k + 1) / 255f, 0, 0, 0f, amount));
            n++;
        }
        var piece = (float)(pieceSum / n);
        _out.WriteLine($"[f4-a3] lames (pieces) side by side: mean |dvalue| {piece:0.00000}");
        Assert.True(InBand(piece, amount, 2 * Tolerance), $"neighbouring lames differ by {piece}, outside the band");

        // The fixture: the band check itself on a CELL-BLIND hash (every ring of a piece alike) is red.
        ValueOf blind = (p, _, _, ph, a) => FinishTerms.ElementValue(p, 0, 0, ph, a);
        var (blindMean, _) = Neighbours(blind, 0.42f, 0.0f, amount, 64, alongV: false);
        Assert.Equal(0f, blindMean);
        Assert.False(InBand(blindMean, amount, Tolerance), "the band check passes a cell-blind hash: it cannot fail");
    }

    [Fact]
    public void TwoSeedsChooseDifferentRings()
    {
        const float amount = 0.08f;
        HashSet<(int, int)> Dark(float phase)
        {
            var dark = new HashSet<(int, int)>();
            for (var i = 0; i < 32; i++)
                for (var j = 0; j < 32; j++)
                    if (FinishTerms.ElementValue(0.42f, i, j, phase, amount) < 1f - amount / 2f) dark.Add((i, j));
            return dark;
        }
        var a = Dark(0.0f);
        var b = Dark(0.37f);
        var both = a.Intersect(b).Count();
        var jaccard = both / (float)a.Union(b).Count();
        _out.WriteLine($"[f4-a3] seeds 0.00 and 0.37: {a.Count} and {b.Count} dark rings of 1024, {both} in common, Jaccard {jaccard:0.000} (independent sets: about 0.14)");
        Assert.True(a.Count > 150 && b.Count > 150, "a quarter of the rings should be darker than half the amount");
        Assert.True(jaccard < 0.5f, $"two seeds chose nearly the same rings (Jaccard {jaccard})");
        // The fixture: the same Jaccard check on two EQUAL seeds is red (it reads 1, the same rings).
        var same = Dark(0.37f);
        var jSame = same.Intersect(b).Count() / (float)same.Union(b).Count();
        Assert.Equal(1f, jSame);
        Assert.False(jSame < 0.5f, "the Jaccard check passes two equal seeds: it cannot fail");
    }

    [Fact]
    public void TheT4VariationIsAtLeastFourTenthsOfT1s()
    {
        var tiers = new[] { new TierTerms(1f), new TierTerms(0.75f), new TierTerms(0.5f), new TierTerms(0.4f) };
        var look = LookFinish.Identity with { Slots = [FinishSlot.Identity, Mail(0.08f)], Tiers = tiers };
        look.Validate();
        var t1 = Neighbours(0.42f, 0f, 0.08f * tiers[0].Variation, 64, false).Mean;
        var t4 = Neighbours(0.42f, 0f, 0.08f * tiers[3].Variation, 64, false).Mean;
        _out.WriteLine($"[f4-a3] neighbouring rings: T1 {t1:0.00000}, T4 {t4:0.00000}, ratio {t4 / t1:0.0000} (floor {LookFinish.VariationTierFloor})");
        Assert.True(t4 > 0f, "the T4 rings are all alike");
        Assert.True(t4 / t1 >= LookFinish.VariationTierFloor - 1e-4f, $"T4's irregularity is {t4 / t1} of T1's, under {LookFinish.VariationTierFloor}");
        // The red rows: a T4 factor under the floor, and zero, are refused where the table is made.
        Assert.Throws<ArgumentException>(() => (look with { Tiers = [tiers[0], tiers[1], tiers[2], new TierTerms(0.3f)] }).Validate());
        Assert.Throws<ArgumentException>(() => (look with { Tiers = [tiers[0], tiers[1], tiers[2], new TierTerms(0f)] }).Validate());
        Assert.Throws<ArgumentException>(() => (look with { Tiers = [new TierTerms(0f), tiers[1], tiers[2], tiers[3]] }).Validate());
    }

    private static float Srgb(float lin) => lin <= 0.0031308f ? 12.92f * lin : 1.055f * MathF.Pow(lin, 1f / 2.4f) - 0.055f;
    private static float Lin(float s) => s <= 0.04045f ? s / 12.92f : MathF.Pow((s + 0.055f) / 1.055f, 2.4f);

    /// <summary>
    /// THE 40 PX FIGURE. STATED BOUND, fixed before measuring (2026-11-15, F4): toggling each of the sparkles, the glimmer
    /// line and the variation moves a 40 px figure's mean sRGB luma by LESS THAN 1.0 LEVEL OF 255. The figure: 1.7 tiles tall
    /// on 40 px (0.0425 tiles per pixel), 31 pieces (the real heavy T4's count) of one mid grey (sRGB 0.5), each 6 lame
    /// bands of the default element pitch along the bone plus a mail field of period 0.01; each term at the most it can show
    /// (variation.amount 0.08, T1's; glimmer 1; sparkle density 1). Each term's footprint is the shader's (fwidth of its
    /// own coordinate, one pixel of chart per pixel): the sparkle cell and the glimmer line are far under a pixel and fade
    /// to nothing; the lame bands are 1.4 px and keep about 0.6 of their deviation, which is zero-mean per element.
    /// </summary>
    /// <summary>The 40 px gate's computation: each term's mean sRGB luma shift (levels of 255) with the fades given (the
    /// shipped laws, or the identity for the red fixture) and the variation's element value (the shipped zero-mean one, or a
    /// biased one for the red fixture). The sparkle cell and the glimmer line take <see cref="FinishTerms.FootprintFade"/>,
    /// the variation <see cref="FinishTerms.VariationFade"/> (both the shader's: fwidth of the term's own coordinate).</summary>
    private static (float Sparkle, float Glimmer, float Variation, float SparkleFade, float GlimmerFade, float PieceFade, float RingFade)
        FortyPixelShifts(Func<float, float> bandFade, Func<float, float> stepFade, ValueOf value)
    {
        var look = LookFinish.Identity;
        const float tilesPerPixel = 1.7f / 40f;
        var baseLin = Lin(0.5f);
        // Sparkles: one possible disc per SparkleCell, both chart axes (length(fwidth(p)) = sqrt 2 x f / cell).
        var sparkleFade = bandFade(MathF.Sqrt(2f) * tilesPerPixel / look.SparkleCell);
        // The glimmer line: fwidth(z) / width, z one tile of distance per tile.
        var glimmerFade = bandFade(tilesPerPixel / look.GlimmerWidth);
        // A sparkle or the line at full strength lifts its pixel's value by at most a doubling (its specular at roughness
        // 0.03-0.06 under the noon sun, bounded here by 2x the base): the mean moves by fade x coverage x that.
        var sparkle = 255f * (Srgb(baseLin * (1f + sparkleFade)) - 0.5f);
        var glimmer = 255f * (Srgb(baseLin * (1f + glimmerFade)) - 0.5f);
        // The variation, at T1's amount (the largest any tier draws): each piece's own element (a surface with no field
        // pattern: the fade of length(fwidth(uv)) / the nominal ElementPitch, both chart axes) and its mail field's rings
        // (period 0.01 tiles: length(fwidth(q)) / U = sqrt 2 f / period), 4 x 6 rings a piece.
        const float amount = 0.08f;
        var pieceFade = stepFade(MathF.Sqrt(2f) * tilesPerPixel / look.ElementPitch);
        var ringFade = stepFade(MathF.Sqrt(2f) * tilesPerPixel / 0.01f);
        double on = 0, off = 0;
        var cells = 0;
        for (var p = 0; p < 31; p++)
        {
            var hash = (p * 37 + 11) % 256 / 255f;
            on += Srgb(baseLin * (1f + (value(hash, 0, 0, 0f, amount) - 1f) * pieceFade));
            off += 0.5;
            cells++;
            for (var k = 0; k < 6; k++)
                for (var r = 0; r < 4; r++)
                {
                    on += Srgb(baseLin * (1f + (value(hash, r, k, 0f, amount) - 1f) * ringFade));
                    off += 0.5;
                    cells++;
                }
        }
        return (sparkle, glimmer, (float)(255.0 * (on - off) / cells), sparkleFade, glimmerFade, pieceFade, ringFade);
    }

    [Fact]
    public void AFortyPixelFigureKeepsItsMean()
    {
        const float bound = 1.0f;
        var g = FortyPixelShifts(FinishTerms.FootprintFade, FinishTerms.VariationFade, Shipped);
        _out.WriteLine($"[f4-40px] footprint {1.7f / 40f:0.0000} tiles/px; fades: sparkle {g.SparkleFade:0.000}, glimmer {g.GlimmerFade:0.000}, piece variation {g.PieceFade:0.000}, ring variation {g.RingFade:0.000}");
        _out.WriteLine($"[f4-40px] mean sRGB luma moved: sparkle {g.Sparkle:0.000}, glimmer {g.Glimmer:0.000}, variation {g.Variation:0.000} levels of 255 (bound {bound:0.0})");
        Assert.True(Math.Abs(g.Sparkle) < bound, $"sparkles move the 40 px figure by {g.Sparkle} levels");
        Assert.True(Math.Abs(g.Glimmer) < bound, $"the glimmer moves the 40 px figure by {g.Glimmer} levels");
        Assert.True(Math.Abs(g.Variation) < bound, $"the variation moves the 40 px figure by {g.Variation} levels");
        // The fixtures: the SAME computation with the fade law removed (every fade 1) is over the bound for the sparkles
        // and the glimmer, and with a biased variation (1 + amount h, not zero-mean) also unfaded, over it for the
        // variation: each gate can fail.
        var red = FortyPixelShifts(_ => 1f, _ => 1f, (p, u, v, ph, a) => 1f + a * FinishTerms.Hash01(FinishTerms.PieceWord(p), FinishTerms.CellWord(u, v), FinishTerms.PhaseWord(ph)));
        _out.WriteLine($"[f4-40px] red fixture (no fade law; biased variation): sparkle {red.Sparkle:0.000}, glimmer {red.Glimmer:0.000}, variation {red.Variation:0.000}");
        Assert.False(Math.Abs(red.Sparkle) < bound, "the sparkle gate passes an unfaded sparkle field");
        Assert.False(Math.Abs(red.Glimmer) < bound, "the glimmer gate passes an unfaded glimmer line");
        Assert.False(Math.Abs(red.Variation) < bound, "the variation gate passes a biased, unfaded variation");
    }

    /// <summary>
    /// THE ELEMENT IS THE DRAWN RING (the S2.F4 review's blocker). For each lattice layer (riveted and butted mail, scale,
    /// lamellar), every texel of the tile the generator draws from a ring, scale or plate (its owner) gets that owner as
    /// its variation element (<see cref="DetailAtlas.ElementOf"/>, the CPU twin of the shader's pd_element), so no ring
    /// steps in value through its own wire; the lattice continues past the tile (a ring astride the tile edge is one
    /// element from both sides); neighbouring drawn rings differ by the amount. Red: the period cell the first pass used
    /// (floor(texel / U)) splits most rings.
    /// </summary>
    [Fact]
    public void TheElementIsTheDrawnRing()
    {
        foreach (var id in new[] { "mail.riveted", "mail.butted", "mail.scale", "mail.lamellar" })
        {
            var layer = DetailAtlas.LayerIndex(id);
            Assert.NotEqual(DetailAtlas.ElementCell, DetailAtlas.ElementKinds[layer]);
            var u = DetailAtlas.PeriodTexels[layer].U;
            var byOwner = new Dictionary<(int, int), HashSet<(int, int)>>();
            var bySquare = new Dictionary<(int, int), HashSet<(int, int)>>();
            var drawn = 0;
            var mismatched = 0;
            for (var y = 0; y < DetailAtlas.Size; y++)
                for (var x = 0; x < DetailAtlas.Size; x++)
                {
                    double px = x + 0.5, py = y + 0.5;
                    var owner = DetailAtlas.OwnerOf(layer, px, py);
                    if (owner.R == DetailAtlas.NoOwner) continue;
                    drawn++;
                    var element = DetailAtlas.ElementOf(layer, px, py);
                    if (element != owner) mismatched++;
                    if (!byOwner.TryGetValue(owner, out var set)) byOwner[owner] = set = [];
                    set.Add(element);
                    if (!bySquare.TryGetValue(owner, out var sq)) bySquare[owner] = sq = [];
                    sq.Add(((int)Math.Floor(px / u), (int)Math.Floor(py / u)));
                    // The lattice is not wrapped: one tile along u, the same ring is the element Size / U columns on (a
                    // ring astride the tile edge is one element from both sides, never two).
                    if (DetailAtlas.ElementOf(layer, px + DetailAtlas.Size, py) != (element.C + DetailAtlas.Size / u, element.R)) mismatched++;
                }
            var split = byOwner.Count(kv => kv.Value.Count > 1);
            var squareSplit = bySquare.Count(kv => kv.Value.Count > 1);
            _out.WriteLine($"[f4-element] {id}: {byOwner.Count} drawn elements over {drawn} texels; split by the element: {split} (mismatched texels {mismatched}); split by the period cell (the first pass): {squareSplit} ({100.0 * squareSplit / byOwner.Count:0}%)");
            Assert.Equal(0, mismatched);
            Assert.Equal(0, split);
            Assert.True(squareSplit * 2 > byOwner.Count, $"{id}: the period cell splits only {squareSplit} of {byOwner.Count} elements: the red fixture no longer shows the defect");

            // Neighbouring drawn elements (texel neighbours with different owners) differ by the amount.
            const float amount = 0.08f;
            var pairs = new HashSet<((int, int), (int, int))>();
            for (var y = 0; y < DetailAtlas.Size; y++)
                for (var x = 0; x + 1 < DetailAtlas.Size; x++)
                {
                    var a = DetailAtlas.OwnerOf(layer, x + 0.5, y + 0.5);
                    var b = DetailAtlas.OwnerOf(layer, x + 1.5, y + 0.5);
                    var c = DetailAtlas.OwnerOf(layer, x + 0.5, y + 1.5);
                    if (a.R != DetailAtlas.NoOwner && b.R != DetailAtlas.NoOwner && a != b) pairs.Add(a.CompareTo(b) < 0 ? (a, b) : (b, a));
                    if (a.R != DetailAtlas.NoOwner && c.R != DetailAtlas.NoOwner && a != c) pairs.Add(a.CompareTo(c) < 0 ? (a, c) : (c, a));
                }
            var mean = (float)pairs.Average(p => Math.Abs(FinishTerms.ElementValue(0.42f, p.Item1.Item1, p.Item1.Item2, 0f, amount)
                                                       - FinishTerms.ElementValue(0.42f, p.Item2.Item1, p.Item2.Item2, 0f, amount)));
            _out.WriteLine($"[f4-element] {id}: {pairs.Count} touching element pairs, mean |dvalue| {mean:0.00000} (expected {amount * MeanNeighbourShare:0.00000} +-{2 * Tolerance:P0})");
            Assert.True(InBand(mean, amount, 2 * Tolerance), $"{id}: touching elements differ by {mean}, outside the band");
        }
    }

    /// <summary>
    /// THE TARNISH KEEPS ITS MEAN AT RANGE (the S2.F4 review's finding 4): the far weight (FinishTerms.TarnishFar, GLSL
    /// pd_tfar) is the mean of the clamped near weight over the blot, within 0.002, on open metal (AO 1) and in a cavity;
    /// the first pass's far weight (the clamp of the blot's mean, 0.5) is red on open metal (it is 0 where the near mean is
    /// about amount / 8).
    /// </summary>
    [Fact]
    public void TheTarnishKeepsItsMeanAtRange()
    {
        foreach (var (ao, ta) in new[] { (1f, 0.5f), (1f, 1f), (0.7f, 0.5f), (0.3f, 0.8f), (0f, 0.2f) })
        {
            var s0 = 2f * (1f - ao) - 0.5f;
            double near = 0;
            const int n = 100_000;
            for (var i = 0; i < n; i++) near += Math.Clamp(ta * (s0 + (i + 0.5f) / n), 0f, 1f);
            near /= n;
            var far = FinishTerms.TarnishFar(s0, ta);
            var old = Math.Clamp(ta * (s0 + 0.5f), 0f, 1f);
            _out.WriteLine($"[f4-tarnish] AO {ao:0.0}, amount {ta:0.0}: near mean {near:0.00000}, far {far:0.00000}, first pass {old:0.00000}");
            Assert.InRange(far, near - 0.002, near + 0.002);
            if (ao >= 1f) Assert.False(Math.Abs(old - near) <= 0.002, "the first pass's far weight keeps the open-metal tarnish: the red fixture no longer shows the loss");
        }
    }

    [Fact]
    public void TheIdentityIsEveryTermOff()
    {
        var id = LookFinish.Identity;
        id.Validate();
        Assert.All(id.PackSlots(), x => Assert.Equal(0f, x));
        Assert.Equal(LookFinish.MaxSlots * LookFinish.Vec4sPerSlot * 4, id.PackSlots().Length);
        Assert.Equal(Enumerable.Range(0, 4).SelectMany(_ => new[] { 1f, 1f, 1f, 0f }), id.PackTiers());
        Assert.All(Enumerable.Range(0, LookFinish.Families), i => Assert.Equal(1f, id.FamilyPbrW(i)));
        Assert.Equal(0f, id.VariationPhase);
        Assert.Equal(0f, id.Iridescence);
        Assert.Equal(LookFinish.DefaultRoleWords, id.RoleWords);
        // The red fixtures: slot 0 that is not the identity, and too many slots or roles.
        Assert.Throws<ArgumentException>(() => (id with { Slots = [Mail(0.08f)] }).Validate());
        Assert.Throws<ArgumentException>(() => (id with { Slots = Enumerable.Repeat(FinishSlot.Identity, LookFinish.MaxSlots + 1).ToList() }).Validate());
        Assert.Throws<ArgumentException>(() => (id with { FamilySlots = new int[15] }).Validate());
        Assert.Throws<ArgumentException>(() => (id with { FamilySlots = Enumerable.Repeat(1, 16).ToList() }).Validate());
        Assert.Throws<ArgumentException>(() => (id with { VariationPhase = 1f }).Validate());
        Assert.Throws<ArgumentException>(() => (id with { Slots = [FinishSlot.Identity, new FinishSlot { Tarnish = -0.1f }] }).Validate());
        Assert.Throws<ArgumentException>(() => (id with { Tiers = [new(), new(), new(), new(Sparkle: 1.5f)] }).Validate());
        Assert.Throws<ArgumentException>(() => (id with { GlimmerWidth = 0f }).Validate());
    }

    [Fact]
    public void ASurfaceIsAnIndexIntoTheLooksRoleTable()
    {
        var dash = new InkRegion(0f, 1f, 0.10f, 0.12f, "band", "stitch.row", "ink.dark", 0.012f, 0.45f, 0.004f);
        var gold = dash with { Surface = "accentMetal" };
        // The default table is FW1's: the same floats as before F4, record for record.
        Assert.Equal(InkRegions.Pack([dash with { Surface = "thread" }, dash]), InkRegions.Pack([dash with { Surface = "thread" }, dash], MaterialPaletteConfig.FixedRoles));
        // A look's own table opens with the fixed roles, so a thread keeps code 1 and a new role takes the next.
        var words = new[] { "thread", "fur_dark", "fur_light", "base", "accentMetal" };
        var packed = InkRegions.Pack([gold, dash with { Surface = "thread" }], words);
        Assert.Equal(5f, packed[InkRegions.OffSurface]);
        Assert.Equal(1f, packed[InkRegions.FloatsPerRecord + InkRegions.OffSurface]);
        // Any colour role word is a record's surface; an ink role or a blank never is; a role the look lacks is refused at Pack.
        Assert.True(InkRegions.IsSurfaceRoleWord("accentMetal"));
        Assert.False(InkRegions.IsSurfaceRoleWord("ink.low"));
        Assert.False(InkRegions.IsSurfaceRoleWord("gold leaf"));
        Assert.False(InkRegions.IsSurfaceRoleWord(""));
        _ = InkRegions.Build([gold], 16);
        Assert.Throws<ArgumentException>(() => InkRegions.Build([dash with { Surface = "ink.low" }], 16));
        Assert.Throws<ArgumentException>(() => InkRegions.Pack([gold]));
        Assert.Throws<ArgumentException>(() => InkRegions.Pack([gold], Enumerable.Range(0, LookFinish.MaxRoles + 1).Select(i => "r" + i).ToList()));

        // A look's role table: it must open with the fixed roles, carry each word once and name real slots.
        var fixedRows = MaterialPaletteConfig.FixedRoles.Select(w => new SurfaceRole(w, 0.1f, 0.1f, 0.1f, 0)).ToList();
        var look = LookFinish.Identity with
        {
            Roles = [.. fixedRows, new SurfaceRole("accentMetal", 0.8f, 0.6f, 0.2f, 1)],
            Slots = [FinishSlot.Identity, new FinishSlot { Roughness = 0.2f, Specular = 0.5f, Metallic = 1f, Glimmer = 0.5f }],
        };
        look.Validate();
        Assert.Equal(words.Where(w => w != "base"), look.RoleWords);
        var roles = look.PackRoles();
        Assert.Equal(new[] { 0.8f, 0.6f, 0.2f, 2f }, roles.Skip(12).Take(4));
        Assert.All(roles.Skip(16), x => Assert.Equal(0f, x));
        Assert.Throws<ArgumentException>(() => (look with { Roles = [new SurfaceRole("accentMetal", 0.8f, 0.6f, 0.2f, 1)] }).Validate());
        Assert.Throws<ArgumentException>(() => (look with { Roles = [.. fixedRows, new SurfaceRole("thread", 0f, 0f, 0f, 0)] }).Validate());
        Assert.Throws<ArgumentException>(() => (look with { Roles = [.. fixedRows, new SurfaceRole("ink.edge", 0f, 0f, 0f, 0)] }).Validate());
        Assert.Throws<ArgumentException>(() => (look with { Roles = [.. fixedRows, new SurfaceRole("trim", 0f, 0f, 0f, 2)] }).Validate());
    }

    /// <summary>The fixed roles fill a look that has none (the engine's default table, FW1's swatches and their T1 finish):
    /// equal finishes share a slot, the identity finish keeps slot 0 (the host's), and when the slots run out the role keeps
    /// the host's finish with one notice.</summary>
    [Fact]
    public void TheFixedRolesFillALookWithNone()
    {
        var cloth = new FinishSlot { Roughness = 0.9f, Specular = 0.3f };
        var fur = new FinishSlot { Roughness = 0.8f, Specular = 0.2f };
        var colours = new (float, float, float)[] { (0.1f, 0.08f, 0.06f), (0.05f, 0.04f, 0.03f), (0.4f, 0.35f, 0.3f) };
        var full = LookFinish.Identity.WithDefaultRoles(colours, new FinishSlot?[] { cloth, fur, fur }, out var notices);
        Assert.Empty(notices);
        Assert.Equal(MaterialPaletteConfig.FixedRoles, full.RoleWords);
        Assert.Equal(new[] { 1, 2, 2 }, full.Roles.Select(r => r.Finish));
        Assert.Equal(3, full.Slots.Count);
        full.Validate();
        var host = LookFinish.Identity.WithDefaultRoles(colours, new FinishSlot?[] { null, FinishSlot.Identity, cloth }, out _);
        Assert.Equal(new[] { 0, 0, 1 }, host.Roles.Select(r => r.Finish));
        var crowded = LookFinish.Identity with { Slots = [FinishSlot.Identity, .. Enumerable.Range(1, LookFinish.MaxSlots - 1).Select(i => Mail(i / 100f))] };
        var over = crowded.WithDefaultRoles(colours, new FinishSlot?[] { cloth, fur, fur }, out var said);
        Assert.Equal(new[] { 0, 0, 0 }, over.Roles.Select(r => r.Finish));
        Assert.Equal(3, said.Count);
        over.Validate();
        // A look with its own roles is left as it is.
        Assert.Same(full, full.WithDefaultRoles(colours, new FinishSlot?[] { null, null, null }, out _));
    }

    /// <summary>The integer hash is the GLSL's to the bit (it is reproduced, not guessed; PeopleShaderTermsTests holds the
    /// shader's constants to this file's): 0 maps to 0, it is a bijection (no two cells collide), its output spreads over
    /// [0, 1), and the cell, piece and phase words are formed as the shader forms them.</summary>
    [Fact]
    public void TheHashIsTheShadersToTheBit()
    {
        Assert.Equal(0u, FinishTerms.Mix(0u));
        // lowbias32 is a bijection on uint, so distinct inputs never collide.
        var outs = Enumerable.Range(0, 4096).Select(i => FinishTerms.Mix((uint)i)).ToHashSet();
        Assert.Equal(4096, outs.Count);
        var h = Enumerable.Range(0, 4096).Select(i => FinishTerms.Hash01(7u, FinishTerms.CellWord(i % 64, i / 64), 0u)).ToList();
        Assert.All(h, x => Assert.InRange(x, 0f, 0.99999994f));
        Assert.InRange(h.Average(), 0.48, 0.52);
        Assert.Equal(unchecked((uint)-1), FinishTerms.CellWord(-1, 0));
        Assert.Equal(unchecked(2654435761u), FinishTerms.CellWord(0, 1));
        Assert.Equal(107u, FinishTerms.PieceWord(107f / 255f));
        Assert.Equal(0u, FinishTerms.PhaseWord(0f));
        Assert.Equal(32768u, FinishTerms.PhaseWord(0.5f));
        Assert.Equal(1f, FinishTerms.FootprintFade(0.5f));
        Assert.Equal(0f, FinishTerms.FootprintFade(1f));
    }

    /// <summary>The dot (PROPOSAL 3.2 step 6): a disc of DotRadius in its cell, a flat top at its centre, a dark ring at
    /// its rim, covering pi R^2 of the cell (what it fades to at distance).</summary>
    [Fact]
    public void TheDotIsADiscWithADomeAndARing()
    {
        var centre = DetailAtlas.Dot(0.5f, 0.5f);
        Assert.Equal((0f, 0f, 1f), (centre.GradX, centre.GradY, centre.Inside));
        Assert.Equal(1f, DetailAtlas.Dot(0.5f + DetailAtlas.DotRadius - 0.005f, 0.5f).Inside);
        Assert.Equal(0f, DetailAtlas.Dot(0.5f + DetailAtlas.DotRadius + 0.005f, 0.5f).Inside);
        Assert.True(DetailAtlas.Dot(0.5f + DetailAtlas.DotRadius - 0.05f, 0.5f).GradX < 0f, "the dome does not fall away from its centre");
        Assert.InRange(DetailAtlas.Dot(0.5f + DetailAtlas.DotRadius, 0.5f).Ring, 0.999f, 1f);
        Assert.Equal(0f, DetailAtlas.Dot(0.5f, 0.5f).Ring);
        var inside = 0;
        const int n = 512;
        for (var i = 0; i < n; i++)
            for (var j = 0; j < n; j++)
                inside += DetailAtlas.Dot((i + 0.5f) / n, (j + 0.5f) / n).Inside > 0.5f ? 1 : 0;
        Assert.InRange(inside / (float)(n * n), DetailAtlas.DotCoverage - 0.005f, DetailAtlas.DotCoverage + 0.005f);
        Assert.Equal(0.32169908f, DetailAtlas.DotCoverage, 6);
    }

    /// <summary>The detail shaders' F4 tables are sized from their one source each (InkRegions.ComposeShader): the pattern
    /// tables from the pattern vocabularies, the role table and the finish slots from LookFinish; no token is left.</summary>
    [Fact]
    public void TheFinishTablesAreSizedFromTheirSources()
    {
        const string code = "uniform vec4 pattern_rows[PD_PATTERNS];\nint c = clamp(x, 0, PD_PATTERN_LAST);\nuniform vec4 role_table[PD_ROLES];\n" +
                            "int r = clamp(y, 0, PD_ROLE_LAST);\nuniform vec4 finish_rows[PD_FINISH_VEC4S];\nint s = clamp(z, 0, PD_FINISH_LAST);\n";
        var text = InkRegions.ComposeShader(code, 26);
        Assert.Equal(GearGrammar.FieldPatterns.Count + GearGrammar.Motifs.Count, InkRegions.PatternCount);
        Assert.Contains($"pattern_rows[{InkRegions.PatternCount}]", text, StringComparison.Ordinal);
        Assert.Contains($"clamp(x, 0, {InkRegions.PatternCount - 1})", text, StringComparison.Ordinal);
        Assert.Contains($"role_table[{LookFinish.MaxRoles}]", text, StringComparison.Ordinal);
        Assert.Contains($"clamp(y, 0, {LookFinish.MaxRoles - 1})", text, StringComparison.Ordinal);
        Assert.Contains($"finish_rows[{LookFinish.MaxSlots * LookFinish.Vec4sPerSlot}]", text, StringComparison.Ordinal);
        Assert.Contains($"clamp(z, 0, {LookFinish.MaxSlots - 1})", text, StringComparison.Ordinal);
        Assert.DoesNotContain("PD_", text, StringComparison.Ordinal);
    }
}
