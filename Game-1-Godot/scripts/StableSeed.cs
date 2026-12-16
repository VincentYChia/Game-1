namespace Game1.Godot;

/// <summary>
/// THE seed stream: FNV-1a (32-bit) over a string key, then xorshift32. Every deterministic
/// micro-variation in the Godot layer - a skill's shape, a creature's strike, a body's generator
/// placement and hue jitter - draws from this one struct.
///
/// Why it exists as a type: SkillGrammar and AttackRig each carried a private, byte-identical copy
/// of this stream, and creature bodies needed a third. Two copies of one algorithm is the project's
/// named failure (they agree the day they are written and drift silently after), so the stream was
/// extracted here and both copies point at it (spec D33). It is BIT-IDENTICAL to those copies:
/// StableSeedTests holds an inline reference copy of the old private algorithm and compares the raw
/// float bits, because a stream that drifted by one ULP would still look plausible and would quietly
/// change every shipped skill and strike.
///
/// Why a hash and not a random source: the same key must produce the same numbers every cast, every
/// session, every machine and every headless dump. string.GetHashCode is randomised per process in
/// .NET, so it is never used; the key's UTF-16 code units are hashed directly. No RNG, no clock.
///
/// Engine-free on purpose (no `using Godot`): it is linked into both visual test projects, and
/// nothing here may reach a GD.* call or an engine service.
///
/// A mutable struct: Next() advances the state in place, so a copy is an independent stream that
/// replays from the copy point. Pass it by ref if a callee must advance the caller's stream.
/// </summary>
public struct StableSeed
{
    private uint _h;

    public StableSeed(string key)
    {
        _h = 2166136261u;
        foreach (var ch in key) { _h ^= ch; _h *= 16777619u; }
        // xorshift has a fixed point at zero: a key hashing to 0 would emit 0 forever. The golden-ratio
        // constant is the replacement both original copies used, kept so the stream stays identical.
        if (_h == 0) _h = 0x9E3779B9u;
    }

    /// <summary>xorshift32 step - next value in [0,1). The low 24 bits over 2^24 is exact in a float,
    /// so the result never rounds up to 1.</summary>
    public float Next()
    {
        _h ^= _h << 13; _h ^= _h >> 17; _h ^= _h << 5;
        return (_h & 0xFFFFFF) / (float)0x1000000;
    }

    // Each expression below is copied verbatim from the originals, operand order included: floating
    // point is not associative, and "lo + Next() * (hi - lo)" would be a different stream in the last bit.
    public float Range(float lo, float hi) => lo + (hi - lo) * Next();

    /// <summary>An int in [lo, hiInclusive]. The modulo is the original's guard against Next()*n
    /// reaching n; it never fires (Next() &lt; 1) but is kept so the arithmetic stays the same.</summary>
    public int Int(int lo, int hiInclusive) => lo + (int)(Next() * (hiInclusive - lo + 1)) % (hiInclusive - lo + 1);

    public bool Chance(float p) => Next() < p;

    public int Sign() => Next() < 0.5f ? -1 : 1;

    /// <summary>The first value of the key's stream: a one-shot [0,1) hash for callers that need a
    /// single number (a part's PieceHash, an instance's animation phase) rather than a stream.</summary>
    public static float Hash01(string key) => new StableSeed(key).Next();
}
