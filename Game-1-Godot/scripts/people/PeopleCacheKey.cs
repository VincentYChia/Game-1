namespace Game1.Godot;

// Engine-free (PEOPLE_AND_GEAR_BUILD_SPEC 5.5, task W1c): no `using Godot`, no GD.* call, no clock, no RNG. Linked
// into both visual test projects by the scripts/people/*.cs wildcard, so T27 tests it with injected values.

/// <summary>
/// The people disk cache's config key (spec 5.5 "The key"): <c>peopleConfigHash</c>, the fourth field of every
/// <c>user://people_cache/&lt;recipeHash&gt;_&lt;kitVersion&gt;_&lt;MesherVersion&gt;_&lt;peopleConfigHash&gt;.bin</c> name.
///
/// WHY a key of its own beside the recipe hash. A piece's recipe hash covers the piece's own geometry and colours,
/// but a cached file also holds what that hash cannot see: the mesh the MESHER made of it (every mesher and
/// shading block of creature-bodies.json, plus the compiled code, which the body cache's configHash already covers),
/// the masks (whose rule is LookAssembler's MaskVersion), the kit the piece was expanded from (an edit to a form's
/// grammar that left one recipe's numbers alone would still be a different kit), the held models and the palette.
/// Any one of those changing must miss the cache, or a stale mesh is served as if it were current - the failure the
/// body cache's "trust nothing it has not re-checked" rule exists for (fact 55).
///
/// WHY a pure function of injected inputs. In the game <paramref name="bodyConfigHash"/> is
/// <c>BodyLibrary.ConfigHash(cfg)</c>, which lives in an engine-bound file no test can link (fact 73); taking it as a
/// number lets T27 prove that every input reaches the key without an engine, and W2b's PEOPLE_CACHE_SELFTEST proves
/// the game's real mesher-config edit moves it.
///
/// THE ALGORITHM: FNV-1a 64 over the BYTES of the inputs, in the spec's order - the body-config hash (8 bytes, least
/// significant first), kitVersion and MaskVersion (4 bytes each, least significant first), then the kit, weapon and
/// palette file bytes. Each byte array is preceded by its length (4 bytes): without that, moving one byte from the end
/// of the kit file to the start of the weapon file would hash the same stream, and two different config sets would
/// share one key. The length prefix is this file's one addition to "Fnv1a64 over the inputs in that order" (recorded
/// in W1c's records); BodyRecipe.Fnv1a64 hashes UTF-16 text, and these inputs are numbers and file bytes, so the byte
/// form is the faithful reading of the same FNV-1a 64 (the same offset basis and prime).
/// </summary>
public static class PeopleCacheKey
{
    private const ulong Offset = 14695981039346656037UL;
    private const ulong Prime = 1099511628211UL;

    /// <summary>The key (spec 5.5). Pure: the same inputs give the same key in every process and on every machine.</summary>
    public static ulong Compose(ulong bodyConfigHash, int kitVersion, int maskVersion,
                                ReadOnlySpan<byte> kitBytes, ReadOnlySpan<byte> weaponBytes, ReadOnlySpan<byte> paletteBytes)
    {
        var h = Offset;
        void Byte(byte b) { h ^= b; h *= Prime; }
        void Int(int v) { for (var i = 0; i < 4; i++) Byte((byte)(v >> (8 * i))); }
        for (var i = 0; i < 8; i++) Byte((byte)(bodyConfigHash >> (8 * i)));
        Int(kitVersion);
        Int(maskVersion);
        // A span cannot be captured by the local function above, so the three files are walked here, each behind
        // its length (see the summary for why the length is hashed).
        Int(kitBytes.Length);
        foreach (var b in kitBytes) Byte(b);
        Int(weaponBytes.Length);
        foreach (var b in weaponBytes) Byte(b);
        Int(paletteBytes.Length);
        foreach (var b in paletteBytes) Byte(b);
        return h;
    }
}
