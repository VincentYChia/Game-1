using Game1.Core.Data;
using Game1.Godot;
using Godot;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// THE RESONANCE. The most valuable test in this suite, because the defect it guards is silent, was
/// shipped, and re-arms itself every time somebody edits a row.
///
/// A closed ring samples its rim wave at t = i/n, so sample i is displaced by sin(2 pi f i/n) - and
/// that is EXACTLY zero at EVERY sample whenever 2f is a multiple of n. The ripple does not get
/// small, it disappears: the ring draws as a plain regular polygon, the element loses its entire
/// silhouette channel, and nothing anywhere reports it. Four shipped elements sat precisely on it -
/// spike (12 facets, freq 12), radiant (24/12), forked (10/5), shattered (5/5) - plus starburst
/// (16/16), which the shapes block added later.
///
/// So this reads the SHIPPED rows rather than a copied list. A designer who edits a facet count into
/// resonance with its own ripple frequency fails here, which is the only place that mistake can be
/// caught before a player fails to notice an element.
/// </summary>
public class RimRippleTests
{
    /// <summary>
    /// The concrete ring resolutions a shape word can end up drawn at. Facets of 0 means SMOOTH by
    /// the table's own convention and each consumer substitutes its own number, so every substitute
    /// in the tree is covered: the Assembler's 48, StatusAura's 40, ImpactBurst's 16.
    /// </summary>
    private static IEnumerable<int> ResolutionsFor(ShapeProfile p)
        => p.Facets > 2 ? new[] { p.Facets } : new[] { 48, 40, 16 };

    public static TheoryData<string> RippledShapes()
    {
        var d = new TheoryData<string>();
        foreach (var (name, p) in Env.Rows.Shapes)
            if (p.Ripple > 0f && p.RippleFreq > 0)
                d.Add(name);
        return d;
    }

    /// <summary>
    /// Every rippled shape the rows ship must actually ripple, at every resolution a consumer can
    /// draw it at. "Meaningful" is a quarter of the authored amplitude: a ripple the guard had to
    /// step far from its authored frequency could legitimately come out smaller than asked for, but
    /// never so small that the silhouette channel is gone.
    /// </summary>
    [Theory]
    [MemberData(nameof(RippledShapes))]
    public void EveryShippedRippleActuallyDisplacesTheRim(string shapeName)
    {
        var p = Env.Rows.ShapeFor(shapeName);
        foreach (var n in ResolutionsFor(p))
        {
            var s = Gen.Circle(1f, n);
            var before = new List<Vector3>(s.Curves[0].Pts);
            Deform.Wave(s, p.Ripple, p.RippleFreq, Vector3.Up);

            var moved = Geometry.MaxDisplacement(before, s.Curves[0].Pts);
            Assert.True(moved >= p.Ripple * 0.25f,
                $"shape '{shapeName}' (facets {p.Facets}, ripple {p.Ripple} x freq {p.RippleFreq}) drawn at {n} " +
                $"segments displaced its rim by {moved:0.0000} - the wave is sampling its own zeros, so this " +
                "element ships with a loud hue and no silhouette at all");
        }
    }

    /// <summary>
    /// The guard has to move the frequency and nothing else. A ripple asked for at a frequency that
    /// is NOT in resonance must come out at exactly that frequency, or the guard is quietly
    /// rewriting rows that were never broken - and every element's authored character with them.
    /// </summary>
    [Fact]
    public void ANonResonantFrequencyIsLeftExactlyAsAuthored()
    {
        const int n = 48;
        const float amp = 0.2f;
        const int freq = 7;                       // 2*7 = 14, which 48 does not divide
        var s = Gen.Circle(1f, n);
        Deform.Wave(s, amp, freq, Vector3.Up);

        for (var i = 0; i < n; i++)
        {
            var expected = amp * Mathf.Sin(Mathf.Tau * freq * i / n);
            Assert.True(Mathf.Abs(s.Curves[0].Pts[i].Y - expected) < 1e-5f,
                $"sample {i} was displaced by {s.Curves[0].Pts[i].Y:0.0000}, not the authored {expected:0.0000}");
        }
    }

    /// <summary>
    /// Names the defect directly: at a resonant pair the UNGUARDED wave is identically zero at every
    /// single sample - not small, zero - and the guarded one is not. Without this, a future
    /// "simplification" that drops the guard would leave the suite green, because the rows might by
    /// then have drifted off the resonance on their own.
    /// </summary>
    [Theory]
    [InlineData(12, 12)]      // spike
    [InlineData(24, 12)]      // radiant
    [InlineData(10, 5)]       // forked
    [InlineData(5, 5)]        // shattered
    [InlineData(16, 16)]      // starburst
    public void TheUnguardedWaveWouldVanishEntirelyAtTheseKnownPairs(int facets, int freq)
    {
        for (var i = 0; i < facets; i++)
        {
            var raw = Mathf.Sin(Mathf.Tau * freq * i / (float)facets);
            Assert.True(Mathf.Abs(raw) < 1e-4f,
                $"sample {i} of a {facets}-gon at freq {freq} is not on a zero; this pair is no longer the " +
                "resonance the guard was written for and the InlineData is stale");
        }

        var s = Gen.Circle(1f, facets);
        Deform.Wave(s, 0.2f, freq, Vector3.Up);
        Assert.True(s.Curves[0].Pts.Max(q => Mathf.Abs(q.Y)) > 0.05f,
            $"the guard did not save the {facets}/{freq} resonance: this ring is a flat polygon");
    }

    /// <summary>
    /// A guarded ring is still a RING. Stepping the frequency off the resonance must keep it an
    /// integer, because a fractional one leaves the rim discontinuous at t = 0 - trading a silent
    /// flat ring for a visible torn one.
    /// </summary>
    [Theory]
    [InlineData(12, 12)]
    [InlineData(24, 12)]
    [InlineData(10, 5)]
    [InlineData(5, 5)]
    [InlineData(16, 16)]
    public void AGuardedRippleLeavesTheSeamIntact(int facets, int freq)
    {
        var s = Gen.Circle(1f, facets);
        Deform.Wave(s, 0.2f, freq, Vector3.Up);
        var ratio = Geometry.SeamRatio(s.Curves[0]);
        Assert.True(ratio < 1.5f, $"the guarded {facets}/{freq} ripple tore the seam ({ratio:0.00}x the widest gap)");
    }
}
