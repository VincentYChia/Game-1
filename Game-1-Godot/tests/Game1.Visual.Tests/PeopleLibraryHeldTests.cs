using System.Globalization;
using System.Text.RegularExpressions;
using Game1.Core.Looks;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// FW5 (review-2 note N21; RV4R2-77): THE HELD CACHE SERVES EVERY LEVEL OF A HELD ITEM. F2f's library cached a held
/// item once, static, under its mesh key, and its V level under <c>HeldKeyV</c> (<c>|lod=v</c> appended and hashed);
/// WE2a builds LOD0-LOD2 and V, and D168 puts the people channels on LOD0, held items included, so WE5 had no entry for a
/// channelled LOD0 or for LOD1 and LOD2. FW5 adds <c>HeldKeyAt(key, level)</c> and <c>HeldMeshAt(key, level, build)</c>
/// for the four levels '0', '1', '2' and 'v' (spec 5.12.9), with <c>HeldKeyAt(k, 'v')</c> byte-equal to <c>HeldKeyV(k)</c>
/// so the V key never moves.
///
/// WHY THIS SHAPE. <c>PeopleLibrary.cs</c> is the engine half (scripts/people/godot/: the scene-tree library, ArrayMesh
/// uploads, the disk cache under user://), which this project cannot link (its csproj: "only files free of Node-derived
/// types and engine services"), so the key law is checked here in TWO halves that together leave no gap:
/// <list type="bullet">
/// <item>the DERIVATION, run: one spelling, <c>"{key:x16}|lod={level}"</c> through <see cref="LookHash.Fnv1a64"/>
///   (WE0's erratum in owners/ERRATA.md: every derived held key has one spelling, derived from <c>HeldLook.MeshKey</c>,
///   never from a second copy of the held text), gives four distinct keys per item, none the item's own key, and its
///   'v' key equals F2f's <c>|lod=v</c> spelling, pinned to the published FNV-1a value so a respelling of either is red;</item>
/// <item>the SOURCE, pinned: the library's <c>HeldKeyAt</c> carries exactly that spelling once, <c>HeldKeyV</c> and
///   <c>HeldMeshV</c> are its V cases, the four level letters are the constants, a level outside the four is refused
///   with a throw before the library is touched, <c>HeldMeshAt</c> dispatches the detail upload for '0' and 'v' and the
///   static upload for '1' and '2', and the legacy <c>HeldMesh</c> stays until WE9.</item>
/// </list>
/// The engine-run half of "a level outside the four throws" is <c>PeopleLibrary.CacheSelfTest</c>'s <c>heldlevels</c>
/// word (PEOPLE_CACHE_SELFTEST=1 in PeopleLab), which calls the real members; the guard pinned here is the one it hits.
/// Red once (FW5w's record): the guard line removed from the library turns <see cref="ALevelOutsideTheFourIsRefused"/>
/// red here and the self-test's verdict FAIL in the engine.
/// </summary>
public class PeopleLibraryHeldTests
{
    private static string LibraryPath => Path.Combine(BodyTestGates.GodotRoot, "scripts", "people", "godot", "PeopleLibrary.cs");
    private static string Source => File.ReadAllText(LibraryPath);

    /// <summary>The four levels a held item is cached at, as the library spells them (spec 5.12.9, FW5).</summary>
    private static readonly char[] Levels = ['0', '1', '2', 'v'];

    /// <summary>The one derivation, as <c>PeopleLibrary.HeldKeyAt</c> writes it (pinned to the source below).</summary>
    private static ulong KeyAt(ulong heldKey, char level)
        => LookHash.Fnv1a64(string.Create(CultureInfo.InvariantCulture, $"{heldKey:x16}|lod={level}"));

    [Fact]
    public void TheFourLevelsOfOneItemHaveFourKeys()
    {
        foreach (var item in new ulong[] { 0x0123456789abcdefUL, 1UL, ulong.MaxValue, LookHash.Fnv1a64("sword_1h|steel|T4") })
        {
            var keys = Levels.Select(l => KeyAt(item, l)).ToList();
            Assert.Equal(4, keys.Distinct().Count());
            Assert.DoesNotContain(item, keys);   // never the item's own (legacy HeldMesh) entry
        }
        // Two items never share a level key.
        Assert.NotEqual(KeyAt(1UL, '0'), KeyAt(2UL, '0'));
    }

    /// <summary>The V key does not move: FW5's 'v' case is F2f's <c>|lod=v</c> spelling byte for byte, pinned to the
    /// FNV-1a 64 of the exact text (computed independently of the library), so neither side can drift alone.</summary>
    [Fact]
    public void TheVKeyDoesNotMove()
    {
        const ulong item = 0x0123456789abcdefUL;
        Assert.Equal(LookHash.Fnv1a64("0123456789abcdef|lod=v"), KeyAt(item, 'v'));
        Assert.Equal(0xe46e47adbca94bd5UL, KeyAt(item, 'v'));
        Assert.Equal(0xe46e01adbca8d4e3UL, KeyAt(item, '0'));
        Assert.Equal(0xe46e00adbca8d330UL, KeyAt(item, '1'));
        Assert.Equal(0xe46e03adbca8d849UL, KeyAt(item, '2'));
        Assert.Equal(0xe7467f741837c9aeUL, KeyAt(1UL, 'v'));
    }

    [Fact]
    public void TheLibraryDerivesEveryHeldKeyFromOneSpelling()
    {
        var src = Source;
        // The one spelling, once, inside HeldKeyAt; no second copy of the V spelling anywhere in the library.
        Assert.Single(Regex.Matches(src, Regex.Escape("$\"{heldKey:x16}|lod={level}\"")));
        Assert.DoesNotContain("|lod=v\"", src, StringComparison.Ordinal);
        Assert.Contains("public static ulong HeldKeyAt(ulong heldKey, char level)", src, StringComparison.Ordinal);
        Assert.Contains("public static ulong HeldKeyV(ulong heldKey) => HeldKeyAt(heldKey, HeldLevelV);", src, StringComparison.Ordinal);
        Assert.Contains("public const char HeldLevel0 = '0', HeldLevel1 = '1', HeldLevel2 = '2', HeldLevelV = 'v';", src, StringComparison.Ordinal);
        Assert.Contains("return LookHash.Fnv1a64(string.Create(CultureInfo.InvariantCulture, $\"{heldKey:x16}|lod={level}\"));", src, StringComparison.Ordinal);
    }

    /// <summary>A level outside the four is refused before the library is touched: the guard in <c>HeldKeyAt</c> (the
    /// member every held key goes through) throws <c>ArgumentOutOfRangeException</c>. The engine runs this guard in
    /// <c>CacheSelfTest</c> (its <c>heldlevels</c> word). The fixture: the guard removed, red here and FAIL there.</summary>
    [Fact]
    public void ALevelOutsideTheFourIsRefused()
    {
        var src = Source;
        var guard = Regex.Match(src,
            @"if \(level is not \(HeldLevel0 or HeldLevel1 or HeldLevel2 or HeldLevelV\)\)\s*\r?\n\s*throw new ArgumentOutOfRangeException\(nameof\(level\), level,");
        Assert.True(guard.Success, "HeldKeyAt has no guard refusing a level outside '0', '1', '2' and 'v'");
        // The guard precedes the derivation, so a bad level never reaches the hash, and HeldMeshAt keys through HeldKeyAt
        // first, so a bad level never reaches the LRU either.
        var at = src.IndexOf("public static ulong HeldKeyAt(ulong heldKey, char level)", StringComparison.Ordinal);
        var hash = src.IndexOf("return LookHash.Fnv1a64(string.Create(CultureInfo.InvariantCulture, $\"{heldKey:x16}|lod={level}\"));", StringComparison.Ordinal);
        Assert.True(at >= 0 && at < guard.Index && guard.Index < hash, "the guard is not between HeldKeyAt's head and its hash");
        Assert.Contains("var key = HeldKeyAt(heldKey, level);", src, StringComparison.Ordinal);
        // The self-test exercises the guard in the engine with a letter outside the four.
        Assert.Contains("HeldKeyAt(probe, '3')", src, StringComparison.Ordinal);
    }

    /// <summary>The four levels are served by one member in one LRU: '0' and 'v' through the detail upload (the people
    /// channels ride LOD0 and V, D168), '1' and '2' as static meshes of the body arrays; HeldMeshV is the 'v' case; the
    /// legacy HeldMesh (BodyArrays, no level) stays for the legacy path until WE9.</summary>
    [Fact]
    public void HeldMeshAtServesTheFourLevelsInOneCache()
    {
        var src = Source;
        Assert.Contains("public static ArrayMesh? HeldMeshAt(ulong heldKey, char level, Func<PeopleArrays> build)", src, StringComparison.Ordinal);
        Assert.Contains("public static ArrayMesh? HeldMeshV(ulong heldKey, Func<PeopleArrays> build) => HeldMeshAt(heldKey, HeldLevelV, build);", src, StringComparison.Ordinal);
        Assert.Contains("return level is HeldLevel1 or HeldLevel2", src, StringComparison.Ordinal);
        Assert.Contains("? HeldEntry(key, () => PeopleAssets.ToStaticMesh(build().Core))", src, StringComparison.Ordinal);
        Assert.Contains(": HeldEntry(key, () => PeopleAssets.ToHeldDetailMesh(build()));", src, StringComparison.Ordinal);
        Assert.Contains("public static ArrayMesh? HeldMesh(ulong heldKey, Func<BodyArrays> build)", src, StringComparison.Ordinal);
        // One LRU for every held entry: HeldEntry is the only writer of st.Held.
        Assert.Single(Regex.Matches(src, Regex.Escape("st.Held[heldKey] = new HeldSlot(mesh)")));
    }
}
