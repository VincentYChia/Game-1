using System.Text;
using Game1.Core.Looks;
using Game1.Godot;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// THE ONE HOLDER OF THE PEOPLE CONFIGS (PEOPLE_AND_GEAR_BUILD_SPEC 3.0, D54, D61, task W2b).
///
/// PeopleConfigs.Load reads the six files from a root, never throwing; <c>Available</c> is false exactly when a strict file
/// (humanoid-kit.json, weapon-models.json) failed, and PeopleModeRule then resolves a requested mesh mode to capsule, which
/// is the degrade path D61 promises: a broken kit runs today's game, never a captured mouse with no body to show. The cases
/// build fixture roots in a temporary directory from the shipped files, breaking one file at a time.
///
/// HOW IT FAILS: make PeopleConfigSet.Available read only <c>Weapons is not null</c> and ABrokenKitMakesThePeopleUnavailable
/// turns red; drop the CRLF fold from PeopleConfigs.CanonicalBytes and CrlfAndLfGiveOneKey turns red.
/// </summary>
public class PeopleConfigsTests
{
    private static readonly string[] SixFiles =
    {
        GearLooksConfig.FileName, NpcLooksConfig.FileName, MaterialPaletteConfig.FileName, ViewmodelConfig.FileName,
        KitCatalog.FileName, WeaponModelsCatalog.FileName,
    };

    /// <summary>A fixture root whose Definitions.JSON holds the six shipped files, with <paramref name="edit"/> applied to
    /// one of them (null text: the file left out). village-config.JSON is copied too: the role tints read it.</summary>
    private static DirectoryInfo FixtureRoot(string? file = null, Func<string, string?>? edit = null)
    {
        var dir = Directory.CreateTempSubdirectory("peopleconfigs_");
        var defs = Directory.CreateDirectory(Path.Combine(dir.FullName, "Definitions.JSON"));
        foreach (var name in SixFiles.Append("village-config.JSON"))
        {
            var src = Path.Combine(Env.Root, "Definitions.JSON", name);
            var text = File.ReadAllText(src);
            if (name == file && edit is not null)
            {
                var edited = edit(text);
                if (edited is null) continue;
                text = edited;
            }
            File.WriteAllText(Path.Combine(defs.FullName, name), text);
        }
        return dir;
    }

    [Fact]
    public void TheShippedTreeIsAvailableAndQuiet()
    {
        var set = PeopleConfigs.Load(Env.Root);
        Assert.True(set.Available, string.Join("\n", set.Warnings));
        Assert.Empty(set.Warnings);
        Assert.Empty(set.Notices);
        Assert.NotNull(set.Kit);
        Assert.NotNull(set.Weapons);
        Assert.NotEmpty(set.KitBytes);
        Assert.NotEmpty(set.WeaponBytes);
        Assert.NotEmpty(set.PaletteBytes);
        // Canonical bytes carry no CR whatever the checkout wrote.
        Assert.DoesNotContain((byte)'\r', set.KitBytes);
        Assert.Equal(Env.Root, set.Root);
    }

    [Fact]
    public void ABrokenKitMakesThePeopleUnavailable()
    {
        // A truncated humanoid-kit.json: unparseable, the strict file's failure (D54).
        var root = FixtureRoot(KitCatalog.FileName, t => t[..(t.Length / 2)]);
        try
        {
            var set = PeopleConfigs.Load(root.FullName);
            Assert.False(set.Available);
            Assert.Null(set.Kit);
            Assert.NotNull(set.Weapons);
            // One warning, naming the file and the consequence; the four small files still load (their own posture).
            var warning = Assert.Single(set.Warnings);
            Assert.Contains(KitCatalog.FileName, warning, StringComparison.Ordinal);
            Assert.Contains("capsules", warning, StringComparison.Ordinal);
            Assert.NotNull(set.Gear);
            Assert.NotNull(set.Viewmodel);
            // D61: with the configs unavailable a requested mesh mode runs capsule, and the trace header names it so.
            var mode = PeopleModeRule.Resolve("mesh", set.Available);
            Assert.False(mode.Enabled);
            Assert.Equal("capsule", mode.Name);
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public void AMissingWeaponFileMakesThePeopleUnavailable()
    {
        var root = FixtureRoot(WeaponModelsCatalog.FileName, _ => null);
        try
        {
            var set = PeopleConfigs.Load(root.FullName);
            Assert.False(set.Available);
            Assert.Null(set.Weapons);
            Assert.Contains(WeaponModelsCatalog.FileName, Assert.Single(set.Warnings), StringComparison.Ordinal);
            Assert.Empty(set.WeaponBytes);
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public void ABrokenSmallFileRunsItsDefaultsAndStaysAvailable()
    {
        // D54: a small file that will not load is one warning and its built-in defaults; the people still build.
        var root = FixtureRoot(GearLooksConfig.FileName, _ => "{ not json");
        try
        {
            var set = PeopleConfigs.Load(root.FullName);
            Assert.True(set.Available);
            Assert.Contains(GearLooksConfig.FileName, Assert.Single(set.Warnings), StringComparison.Ordinal);
            Assert.Equal(GearLooksConfig.BuiltIn.SlotCodes, set.Gear.SlotCodes);
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public void NoRootIsUnavailableAndNeverThrows()
    {
        var set = PeopleConfigs.Load(null);
        Assert.False(set.Available);
        Assert.Equal(6, set.Warnings.Count);
        Assert.Empty(set.KitBytes);
        Assert.Equal("capsule", PeopleModeRule.Resolve("mesh", set.Available).Name);
    }

    [Fact]
    public void CrlfAndLfGiveOneKey()
    {
        var lf = FixtureRoot(KitCatalog.FileName, t => t.Replace("\r\n", "\n", StringComparison.Ordinal));
        var crlf = FixtureRoot(KitCatalog.FileName, t => t.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", "\r\n", StringComparison.Ordinal));
        try
        {
            var a = PeopleConfigs.CanonicalBytes(lf.FullName, KitCatalog.FileName);
            var b = PeopleConfigs.CanonicalBytes(crlf.FullName, KitCatalog.FileName);
            Assert.NotEqual(File.ReadAllBytes(Path.Combine(lf.FullName, "Definitions.JSON", KitCatalog.FileName)).Length,
                            File.ReadAllBytes(Path.Combine(crlf.FullName, "Definitions.JSON", KitCatalog.FileName)).Length);
            Assert.Equal(a, b);
            Assert.Equal(PeopleCacheKey.Compose(1, 1, 1, a, Array.Empty<byte>(), Array.Empty<byte>()),
                         PeopleCacheKey.Compose(1, 1, 1, b, Array.Empty<byte>(), Array.Empty<byte>()));
            // And an edit inside the file is not folded away: the bytes, so the key, move. The edit is matched to the
            // version the file holds (S7a moved it from 1 to 2 with the heroic body), and the token must be there, so a
            // replace that finds nothing cannot pass as "an edit" by leaving the bytes alone.
            var text = Encoding.UTF8.GetString(a);
            var token = $"\"kitVersion\": {PeopleShipped.Catalog.Value.KitVersion}";
            Assert.Contains(token, text, StringComparison.Ordinal);
            var edited = Encoding.UTF8.GetBytes(text.Replace(token, token + " ", StringComparison.Ordinal));
            Assert.NotEqual(a, edited);
        }
        finally
        {
            lf.Delete(recursive: true);
            crlf.Delete(recursive: true);
        }
    }
}
