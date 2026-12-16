using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// Pins PythonRandom.Reseed (build spec §9.1, W0B.3a): a stream reseeded in place replays a fresh
/// stream of the same seed exactly. The combat parity trace leans on this - it reseeds the AI, spawn
/// and orchestrator streams in place before it hashes anything - so a reseed that kept one word of
/// the old state would read as a combat nondeterminism rather than as the seeding defect it was.
/// </summary>
public class PythonRandomReseedTests
{
    private const int Draws = 1000;

    /// <summary>
    /// Both reused instances start from a DIFFERENT seed and draw 1,000 times first, so the reseed
    /// overwrites a state that is nothing like its target and has already twisted at least once.
    ///
    /// Two histories, because one alone could pass by luck. The mixed history exercises every draw
    /// kind, but how many 32-bit words it consumed is data-dependent (RandBelow rejects), so it could
    /// land exactly on a block boundary where a reseed that forgot _mti still looks right. The
    /// one-word history cannot: 1,000 GenrandUInt32 calls leave the block index at 376, part-way
    /// through a block.
    ///
    /// 0 exercises the one-word zero key, -7 the absolute value CPython takes, and 2^40 a two-word
    /// key - the three shapes InitByArray is fed.
    /// </summary>
    [Theory]
    [InlineData(0L)]
    [InlineData(1L)]
    [InlineData(-7L)]
    [InlineData(1L << 40)]
    public void ReseedAfterDrawsReplaysTheFreshStream(long seed)
    {
        var afterMixed = new PythonRandom(20260923);
        Sequence(afterMixed);
        afterMixed.Reseed(seed);

        var afterWords = new PythonRandom(20260923);
        for (var i = 0; i < Draws; i++) afterWords.GenrandUInt32();
        afterWords.Reseed(seed);

        var fresh = Sequence(new PythonRandom(seed));
        Assert.Equal(fresh, Sequence(afterMixed));
        Assert.Equal(fresh, Sequence(afterWords));
    }

    /// <summary>The same call sequence on any stream: raw words, the 53-bit double (compared by its
    /// bits, so equality is exact rather than to a tolerance), wide and narrow getrandbits, and
    /// rejection-sampled RandBelow over bounds that are not powers of two.</summary>
    private static ulong[] Sequence(PythonRandom rng)
    {
        var values = new ulong[Draws];
        for (var i = 0; i < Draws; i++)
            values[i] = (i % 4) switch
            {
                0 => rng.GenrandUInt32(),
                1 => (ulong)BitConverter.DoubleToInt64Bits(rng.NextDouble()),
                2 => rng.GetRandBits(1 + i % 64),
                _ => (ulong)rng.RandBelow(3 + i * 7919L),
            };
        return values;
    }
}
