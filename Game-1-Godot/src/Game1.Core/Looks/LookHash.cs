namespace Game1.Core.Looks;

/// <summary>
/// The ONE hash of the look functions (people spec 4.1). Every variation a look makes - which family of a
/// two-family weight, which variant, which build or head a villager wears - is a value of this hash over a
/// readable key, never an RNG and never string.GetHashCode (which .NET randomises per process), so a look is a
/// pure function of its data on every machine (spec 10.1, T18).
///
/// It is FNV-1a 64 over the UTF-16 code units of the string, the same algorithm as BodyRecipe.Fnv1a64
/// (scripts/body/BodyRecipe.cs:278). That one lives in the engine-side body scripts, which Game1.Core cannot
/// reference, so the algorithm is written again here; LookHashTests (Game1.Visual.Tests, which links both)
/// holds the two equal on 200 strings, so they cannot drift apart unseen.
/// </summary>
public static class LookHash
{
    private const ulong Offset = 14695981039346656037UL;
    private const ulong Prime = 1099511628211UL;

    /// <summary>FNV-1a 64: each whole 16-bit code unit XORed in, then multiplied by the FNV prime. For ASCII text
    /// this equals FNV-1a 64 over the ASCII bytes, which is what lets a test pin it to the published vectors.</summary>
    public static ulong Fnv1a64(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var h = Offset;
        foreach (var ch in text) { h ^= ch; h *= Prime; }
        return h;
    }

    /// <summary>
    /// (Fnv1a64(key) &gt;&gt; 40) / 2^24: a uniform double in [0, 1), exact in a double. The top 24 bits are the
    /// best-mixed bits of FNV-1a, and 24 bits divide by a power of two without rounding, so
    /// floor(Hash01(k) x n) is the same integer on every CPU for every n a look uses (at most a few dozen).
    /// </summary>
    public static double Hash01(string key) => (Fnv1a64(key) >> 40) / 16777216.0;

    /// <summary>floor(Hash01(key) x count), the one way a look picks among <paramref name="count"/> options; -1
    /// when there is nothing to pick from, so a caller can never index an empty list.</summary>
    public static int Pick(string key, int count) => count <= 0 ? -1 : Math.Min(count - 1, (int)Math.Floor(Hash01(key) * count));
}
