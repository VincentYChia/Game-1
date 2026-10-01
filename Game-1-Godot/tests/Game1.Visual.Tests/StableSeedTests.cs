using Game1.Godot;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// StableSeed replaces two private copies of one stream (SkillGrammar's and AttackRig's Seed), and
/// every shipped skill shape and strike silhouette is drawn from that stream. The characteristic
/// failure of such an extraction is a stream that differs in the last bit - a reordered float
/// expression, a signed shift - which still yields plausible numbers, so nothing looks wrong while
/// every skill and strike quietly changes. So these tests compare RAW FLOAT BITS against an inline
/// reference copy of the old private algorithm, never values within a tolerance.
///
/// The reference copy alone could drift together with the source if both were edited at once, so the
/// first draws are also pinned as literal 24-bit integers computed independently (outside C#) from
/// the FNV-1a + xorshift32 definition.
/// </summary>
public class StableSeedTests
{
    /// <summary>The old private Seed, verbatim, as it stood in SkillGrammar.cs and AttackRig.cs before
    /// the extraction. It is the oracle; it must never be "tidied".</summary>
    private struct ReferenceSeed
    {
        private uint _h;

        public ReferenceSeed(string key)
        {
            _h = 2166136261u;
            foreach (var ch in key) { _h ^= ch; _h *= 16777619u; }
            if (_h == 0) _h = 0x9E3779B9u;
        }

        public float Next()
        {
            _h ^= _h << 13; _h ^= _h >> 17; _h ^= _h << 5;
            return (_h & 0xFFFFFF) / (float)0x1000000;
        }

        public float Range(float lo, float hi) => lo + (hi - lo) * Next();
        public int Int(int lo, int hiInclusive) => lo + (int)(Next() * (hiInclusive - lo + 1)) % (hiInclusive - lo + 1);
        public bool Chance(float p) => Next() < p;
        public int Sign() => Next() < 0.5f ? -1 : 1;
    }

    // The empty key matters: it never enters the loop, so it exercises the bare FNV offset basis.
    public static readonly TheoryData<string> Keys = new() { "beast_bite:wolf_grey", "fireball", "" };

    private static void SameBits(float expected, float actual, string what) =>
        Assert.True(BitConverter.SingleToInt32Bits(expected) == BitConverter.SingleToInt32Bits(actual),
            $"{what}: expected {expected:R}, got {actual:R}");

    [Theory, MemberData(nameof(Keys))]
    public void First16NextValuesAreBitIdentical(string key)
    {
        var r = new ReferenceSeed(key);
        var s = new StableSeed(key);
        for (int i = 0; i < 16; i++) SameBits(r.Next(), s.Next(), $"'{key}' Next #{i}");
    }

    [Theory, MemberData(nameof(Keys))]
    public void Int3To4Times8IsIdentical(string key)
    {
        var r = new ReferenceSeed(key);
        var s = new StableSeed(key);
        for (int i = 0; i < 8; i++)
        {
            int got = s.Int(3, 4);
            Assert.Equal(r.Int(3, 4), got);
            Assert.InRange(got, 3, 4);
        }
    }

    [Theory, MemberData(nameof(Keys))]
    public void SignTimes8IsIdentical(string key)
    {
        var r = new ReferenceSeed(key);
        var s = new StableSeed(key);
        for (int i = 0; i < 8; i++) Assert.Equal(r.Sign(), s.Sign());
    }

    /// <summary>The callers interleave draws of different kinds on ONE stream (a skill picks a count,
    /// then ranges, then a side), so the members must also agree when mixed, not only in isolation.</summary>
    [Theory, MemberData(nameof(Keys))]
    public void InterleavedDrawsStayInLockstep(string key)
    {
        var r = new ReferenceSeed(key);
        var s = new StableSeed(key);
        for (int i = 0; i < 16; i++)
        {
            SameBits(r.Next(), s.Next(), $"'{key}' Next @{i}");
            Assert.Equal(r.Int(3, 4), s.Int(3, 4));
            Assert.Equal(r.Sign(), s.Sign());
            SameBits(r.Range(-0.35f, 1.9f), s.Range(-0.35f, 1.9f), $"'{key}' Range @{i}");
            Assert.Equal(r.Chance(0.3f), s.Chance(0.3f));
            Assert.Equal(r.Int(-2, 7), s.Int(-2, 7));
        }
    }

    [Theory, MemberData(nameof(Keys))]
    public void Hash01IsTheFirstDrawOfTheStream(string key)
    {
        var r = new ReferenceSeed(key);
        SameBits(r.Next(), StableSeed.Hash01(key), $"'{key}' Hash01");
        SameBits(new StableSeed(key).Next(), StableSeed.Hash01(key), $"'{key}' Hash01 vs Next");
    }

    /// <summary>First four draws as the low-24-bit integer they encode (value * 2^24 is exact in a
    /// float), computed from the algorithm's definition outside this codebase.</summary>
    [Theory]
    [InlineData("beast_bite:wolf_grey", 278325, 12539204, 15078703, 3960142)]
    [InlineData("fireball", 3869246, 15687168, 12614391, 4312760)]
    [InlineData("", 2270839, 6663969, 12566081, 8499130)]
    public void FirstDrawsMatchThePinnedValues(string key, int a, int b, int c, int d)
    {
        var s = new StableSeed(key);
        foreach (var want in new[] { a, b, c, d })
        {
            float v = s.Next();
            Assert.Equal(want, (int)(v * 16777216f));
            Assert.True(v >= 0f && v < 1f, $"'{key}' draw {v:R} outside [0,1)");
        }
    }

    [Fact]
    public void ACopyIsAnIndependentStreamThatReplaysFromTheCopyPoint()
    {
        var s = new StableSeed("fireball");
        s.Next();
        var copy = s;
        float a = s.Next(), b = copy.Next();
        SameBits(a, b, "copy replay");
    }
}

/// <summary>
/// The socket vocabulary is parsed out of rig rows and species rows, so a misspelt name in the C#
/// table would turn every row that writes it into a load error - or, worse, a match on the wrong
/// socket. These pin the spellings of spec 6.1, the case-sensitivity, and the picker's contract.
/// </summary>
public class BodySocketsTests
{
    [Fact]
    public void NamesAreTheSpecSpellingsAndRoundTrip()
    {
        var expected = new Dictionary<BodySocket, string>
        {
            [BodySocket.Maw] = "MAW", [BodySocket.HandR] = "HAND.R", [BodySocket.HandL] = "HAND.L",
            [BodySocket.Base] = "BASE", [BodySocket.Core] = "CORE", [BodySocket.Tail] = "TAIL",
            [BodySocket.LimbF] = "LIMB.F", [BodySocket.LimbR] = "LIMB.R", [BodySocket.Apex] = "APEX",
        };
        Assert.Equal(expected.Count, Enum.GetValues<BodySocket>().Length);
        foreach (var s in Enum.GetValues<BodySocket>())
        {
            Assert.Equal(expected[s], BodySockets.Name(s));
            Assert.True(BodySockets.TryParse(BodySockets.Name(s), out var back));
            Assert.Equal(s, back);
        }
    }

    [Theory]
    [InlineData("maw")]
    [InlineData("Hand.R")]
    [InlineData("HandR")]
    [InlineData("HAND_R")]
    [InlineData(" MAW")]
    [InlineData("")]
    public void ParseIsExactAndCaseSensitive(string name) =>
        Assert.False(BodySockets.TryParse(name, out _));

    [Fact]
    public void NameRejectsAValueOutsideTheEnum() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => BodySockets.Name((BodySocket)99));

    [Fact]
    public void UniversalIsMawCoreBase() =>
        Assert.Equal(new[] { BodySocket.Maw, BodySocket.Core, BodySocket.Base }, BodySockets.Universal);

    [Fact]
    public void PickTakesTheFirstPublishedPreferenceInOrder()
    {
        BodySocket[] prefs = { BodySocket.HandR, BodySocket.LimbF, BodySocket.Maw, BodySocket.Core };
        Assert.Equal(BodySocket.LimbF, BodySockets.Pick(prefs, s => s is BodySocket.LimbF or BodySocket.Maw));
        Assert.Equal(BodySocket.HandR, BodySockets.Pick(prefs, _ => true));
    }

    [Fact]
    public void PickAnswersNullRatherThanInventingASocket()
    {
        BodySocket[] prefs = { BodySocket.HandR, BodySocket.Tail };
        Assert.Null(BodySockets.Pick(prefs, _ => false));
        Assert.Null(BodySockets.Pick(ReadOnlySpan<BodySocket>.Empty, _ => true));
    }
}
