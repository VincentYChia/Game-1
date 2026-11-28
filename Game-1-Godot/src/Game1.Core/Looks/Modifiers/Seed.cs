namespace Game1.Core.Looks.Modifiers;

/// <summary>
/// THE seed function of the stack (VISUAL_ASSET_SYSTEM.md R13, 4.9 item 3; FOLD_IN 3.1 Seed.cs), BIT-EQUAL to
/// <c>Game1.Godot.StableSeed</c> (scripts/StableSeed.cs: FNV-1a 32 over the key's UTF-16 code units, the golden-ratio
/// replacement of a zero state, then xorshift32 with the low 24 bits over 2^24 as a float) and to
/// <c>BodyRecipe.Fnv1a64</c> / <see cref="LookHash.Fnv1a64"/> (FNV-1a 64 over the code units).
///
/// WHY a second copy exists at all: StableSeed lives in namespace Game1.Godot under scripts/, which Game1.Core may not
/// reference (Core never references Godot), and the stack's seed stage must reproduce today's creature hue jitter,
/// <c>new StableSeed(EnemyId + ":hue").Range(-8f, 8f)</c>, to the bit. Two copies of one algorithm drift silently, so
/// SeedTests pins this one to the shipped stream over a corpus of keys and ranges, raw float bits compared, and pins
/// the source text of scripts/StableSeed.cs so a change there turns the test red instead of passing on stale goldens.
/// Every expression below keeps the original's operand order: floating point is not associative.
/// </summary>
public struct Seed
{
    private uint _h;

    public Seed(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        _h = 2166136261u;
        foreach (var ch in key) { _h ^= ch; _h *= 16777619u; }
        if (_h == 0) _h = 0x9E3779B9u;
    }

    /// <summary>xorshift32 step: the next value in [0, 1), exact in a float.</summary>
    public float Next()
    {
        _h ^= _h << 13; _h ^= _h >> 17; _h ^= _h << 5;
        return (_h & 0xFFFFFF) / (float)0x1000000;
    }

    public float Range(float lo, float hi) => lo + (hi - lo) * Next();

    public int Int(int lo, int hiInclusive) => lo + (int)(Next() * (hiInclusive - lo + 1)) % (hiInclusive - lo + 1);

    public static float Hash01(string key) => new Seed(key).Next();

    /// <summary>One draw of <paramref name="key"/>'s stream in [lo, hi]: the seed stage's amount for a seeded add.</summary>
    public static float Range(string key, float lo, float hi) => new Seed(key).Range(lo, hi);

    /// <summary>FNV-1a 64 over the UTF-16 code units: the hash of every canonical text (recipe, look, modifiers).</summary>
    public static ulong Fnv1a64(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var h = 14695981039346656037UL;
        foreach (var ch in text) { h ^= ch; h *= 1099511628211UL; }
        return h;
    }
}
