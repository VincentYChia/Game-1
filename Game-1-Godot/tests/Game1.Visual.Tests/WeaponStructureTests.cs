using System.Text.RegularExpressions;
using Xunit;

namespace Game1.Visual.Tests;

/// <summary>
/// The park for the repository scan below (WEAPON_INTEGRATION_SPEC section 6, section 9 W2c; the precedent is
/// BodyTestGates.LibrarySkip). The scan forbids the old reach sites, and those are removed by W2a-ii
/// (CombatWorld.cs) and W2b (ProvingGround.cs), which land beside or after this file - so inside W2c the scan is
/// red by construction and says nothing. The wave-2 gate sets this to null in a one-line gate commit once both
/// have landed; from then on the scan is a verdict. A Trait filter was not used instead (Appendix D, R2-C8):
/// it would leave a plain `dotnet test` red between W2c and the gate. TheGuardCanFail is never parked, so the
/// guard's logic is proven from the first run.
/// </summary>
public static class WeaponStructureGate
{
    public const string? ScanSkip = "red until W2a-ii and W2b land (spec section 9, W2c)";
}

/// <summary>
/// ONE SOURCE OF REACH, ENFORCED (spec section 4.9, acceptance F and G).
///
/// Before the weapon integration the number 1.8 lived in nine places: a constant in CombatWorld, a boot-time
/// unarmed binding the swing compiled from whatever was equipped, a constant in ProvingGround, a bare literal
/// there, and five copies in tests. Nine copies of one number is how a weapon ends up gated at one reach,
/// swung at another and drawn at a third, and nothing notices because each copy renders plausibly. After the
/// change every consumer reads reach, arc and timing through PlayerStrikes from one WeaponProfiles row, and
/// this file is what keeps a tenth copy from being born quietly.
///
/// What it walks: every *.cs under scripts/, src/ and tests/ of the Game-1-Godot root (found the way
/// BodyStructureTests finds it), skipping any path with a bin or obj segment (generated code) and this file by
/// name. What it reads: each line with its // comment stripped by BodyStructureTests.StripLineComment, the
/// same rule as the body guard, so a comment may still explain history while a string literal counts as code.
///
/// The rules (section 6):
///   (1) No old reach form anywhere: the weaponRange: 1.8 literal, the MeleeReach and PlayerMeleeReach
///       constants, or the _unarmed binding.
///   (2) No file but EquipmentManager.cs and EquipmentManagerTests.cs calls GetWeaponRange( or
///       GetWeaponAttackSpeed( - both are golden-tested and have no swing-path caller (fact 7, D1, D11).
///   (3) PlayerStrike.cs and CombatWorld.Weapons.cs contain no .Range at all; CombatWorld.cs and
///       CombatWorld.Trace.cs contain no .Range on an EquipmentItem receiver (weapon, eq, item, main, w,
///       optionally null-conditional). The enemy's own atk.Range + 0.6 is legitimate and does not match.
///
/// This file names none of its forbidden tokens as a literal: each is built by concatenation, so the guard
/// cannot match its own source whether or not the self-skip holds (Appendix D, C5 and T2 - a guard red on
/// itself is red for the wrong reason, forever).
///
/// Mutations that turn it red: deleting any entry of OldReachTokens, either call token, or either rule-(3)
/// pattern makes TheGuardCanFail fail at the planted case naming it; making StripLineComment return the
/// whole line makes its comment cases fail; and setting WeaponStructureGate.ScanSkip to null on the wave-1C
/// tree makes NoOldReachSiteSurvives fail listing CombatWorld.cs, ProvingGround.cs, AttackRigTests.cs and
/// BodyPoseTests.cs sites (the W2c falsification run, recorded for Appendix A).
/// </summary>
public class WeaponStructureTests
{
    private const string SelfName = nameof(WeaponStructureTests) + ".cs";

    /// <summary>Rule (1)'s plain tokens. PlayerMeleeReach contains MeleeReach, which ReachTokensOn accounts for so
    /// one ProvingGround constant is not reported twice.</summary>
    internal static readonly string[] OldReachTokens =
    {
        "Melee" + "Reach",
        "PlayerMelee" + "Reach",
        "_un" + "armed",
    };

    /// <summary>Rule (1)'s literal, as a pattern so whitespace around the colon and a trailing zero cannot
    /// smuggle the number past the guard; 1.85 or 1.81 is a different number and does not match.</summary>
    internal static readonly string OldReachLiteralName = "weapon" + "Range: 1.8";
    private static readonly Regex OldReachLiteral =
        new("weapon" + "Range" + @"\s*:\s*1\.80*(?![0-9])", RegexOptions.CultureInvariant);

    /// <summary>Rule (2): the two golden-tested EquipmentManager reads no swing path may call.</summary>
    internal static readonly string[] EquipmentReadCalls =
    {
        "GetWeapon" + "Range(",
        "GetWeapon" + "AttackSpeed(",
    };

    private static readonly HashSet<string> EquipmentReadOwners = new(StringComparer.Ordinal)
    {
        "EquipmentManager.cs", "EquipmentManagerTests.cs",
    };

    /// <summary>Rule (3), first half: files that must not contain .Range at all.</summary>
    private static readonly HashSet<string> NoRangeAtAll = new(StringComparer.OrdinalIgnoreCase)
    {
        "src/Game1.Core/Combat/PlayerStrike.cs", "scripts/CombatWorld.Weapons.cs",
    };

    /// <summary>Rule (3), second half: files that must not read .Range off an item receiver.</summary>
    private static readonly HashSet<string> NoItemRange = new(StringComparer.OrdinalIgnoreCase)
    {
        "scripts/CombatWorld.cs", "scripts/CombatWorld.Trace.cs",
    };

    private static readonly string AnyRange = "." + "Range";
    private static readonly Regex ItemRange =
        new(@"\b(weapon|eq|item|main|w)\??\." + "Range" + @"\b", RegexOptions.CultureInvariant);

    /// <summary>The files the rules are keyed on. A scan that did not see them is guarding the wrong tree and
    /// would pass forever, so the repository fact asserts it walked each one.</summary>
    private static readonly string[] MustSee =
    {
        "scripts/CombatWorld.cs", "scripts/CombatWorld.Trace.cs", "scripts/CombatWorld.Weapons.cs",
        "src/Game1.Core/Combat/PlayerStrike.cs", "src/Game1.Core/Data/EquipmentManager.cs",
        "tests/Game1.Visual.Tests/AttackRigTests.cs", "tests/Game1.Visual.Tests/BodyPoseTests.cs",
    };

    // ---- the repository scan (parked until W2a-ii and W2b land) -------------------------------------------------

    [Fact(Skip = WeaponStructureGate.ScanSkip)]
    public void NoOldReachSiteSurvives()
    {
        var (violations, seen) = Scan(BodyTestGates.GodotRoot);
        foreach (var path in MustSee)
            Assert.True(seen.Contains(path), $"the guard did not see {path} under {BodyTestGates.GodotRoot}; it would be guarding the wrong tree");
        Assert.DoesNotContain(seen, p => p.EndsWith("/" + SelfName, StringComparison.Ordinal));
        Assert.True(violations.Count == 0,
            "an old reach site survives (spec section 4.9; reach, arc and timing come from PlayerStrikes only):\n  "
            + string.Join("\n  ", violations));
    }

    // ---- the guard can fail -------------------------------------------------------------------------------------

    [Fact]
    public void TheGuardCanFail()
    {
        var dir = Directory.CreateTempSubdirectory("weaponguard_");
        try
        {
            void Plant(string rel, string text)
            {
                var full = Path.Combine(dir.FullName, rel.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllText(full, text);
            }

            // Rule (1): one planted file per token, each also carrying the same token inside a // comment on its
            // own line (which must not be reported), so every hit below is the code line, line 3.
            for (var i = 0; i < OldReachTokens.Length; i++)
                Plant($"scripts/Reach{i}.cs", $"namespace X;\n// {OldReachTokens[i]} was the old reach\nclass R{i} {{ double r = {OldReachTokens[i]}; }}\n");
            Plant("tests/Lit.cs", "namespace X;\n// GenerateWeaponAttack(\"unarmed\", weapon" + "Range: 1.8) was the old carrier\n"
                                + "class L { object a = Gen(\"unarmed\", weapon" + "Range: 1.8); }\n");
            Plant("tests/LitSpaced.cs", "namespace X;\nclass S { }\nclass L2 { object a = Gen(weapon" + "Range :1.80); object b = Gen(weapon" + "Range: 1.85); }\n");

            // Rule (2): a swing-path read in a planted CombatWorld.cs and an attack-speed read elsewhere; the
            // owners may call both.
            Plant("scripts/CombatWorld.cs", "namespace X;\n// " + EquipmentReadCalls[0] + ") is the golden read\n"
                                          + "class C { double r = eq." + EquipmentReadCalls[0] + "); double s = atk" + AnyRange + " + 0.6; }\n"
                                          + "class C2 { double r = weapon" + AnyRange + "; } // item" + AnyRange + " is the content range\n");
            Plant("src/Speed.cs", "namespace X;\nclass P { }\nclass Q { double s = em." + EquipmentReadCalls[1] + "); }\n");
            Plant("src/Game1.Core/Data/EquipmentManager.cs", "class E { double " + EquipmentReadCalls[0] + ") => 1; double " + EquipmentReadCalls[1] + ") => 1; }\n");
            Plant("tests/Game1.Core.Tests/EquipmentManagerTests.cs", "class T { void M() { em." + EquipmentReadCalls[0] + "); em." + EquipmentReadCalls[1] + "); } }\n");

            // Rule (3): any .Range in CombatWorld.Weapons.cs; an item-receiver .Range in CombatWorld.Trace.cs,
            // null-conditional included.
            Plant("scripts/CombatWorld.Weapons.cs", "namespace X;\n// def" + AnyRange + " is never read here\nclass W { double r = def" + AnyRange + "; }\n");
            Plant("scripts/CombatWorld.Trace.cs", "namespace X;\nclass T0 { }\nclass T { double r = main?" + AnyRange + " ?? 0; }\n");

            // Generated code and this file itself are not scanned, whatever they hold.
            Plant("tests/obj/Debug/Gen.cs", $"class G {{ double r = {OldReachTokens[0]}; }}\n");
            Plant("scripts/bin/Gen.cs", $"class G {{ double r = {OldReachTokens[2]}; }}\n");
            Plant("tests/Game1.Visual.Tests/" + SelfName, $"class Z {{ double r = {OldReachTokens[1]}; }}\n");

            var (violations, seen) = Scan(dir.FullName);
            var report = string.Join("\n  ", violations);

            for (var i = 0; i < OldReachTokens.Length; i++)
                Assert.True(violations.Contains($"scripts/Reach{i}.cs:3: {OldReachTokens[i]}"),
                    $"rule (1) missed the planted {OldReachTokens[i]}:\n  {report}");
            // PlayerMeleeReach contains MeleeReach: its line is one violation, not two.
            Assert.DoesNotContain($"scripts/Reach1.cs:3: {OldReachTokens[0]}", violations);
            Assert.Contains($"tests/Lit.cs:3: {OldReachLiteralName}", violations);
            Assert.Contains($"tests/LitSpaced.cs:3: {OldReachLiteralName}", violations);
            Assert.Contains($"scripts/CombatWorld.cs:3: {EquipmentReadCalls[0]}", violations);
            Assert.Contains($"src/Speed.cs:3: {EquipmentReadCalls[1]}", violations);
            Assert.Contains("scripts/CombatWorld.cs:4: item receiver" + AnyRange, violations);
            Assert.Contains("scripts/CombatWorld.Weapons.cs:3: " + AnyRange, violations);
            Assert.Contains("scripts/CombatWorld.Trace.cs:3: item receiver" + AnyRange, violations);

            // Nothing else: no comment line, no owner file, not the enemy's atk.Range, not 1.85, nothing generated,
            // not a file named like this one.
            Assert.True(violations.Count == OldReachTokens.Length + 7, "unexpected extra reports:\n  " + report);
            Assert.DoesNotContain(violations, v => v.Contains(":2:", StringComparison.Ordinal));
            Assert.DoesNotContain(violations, v => v.StartsWith("src/Game1.Core/Data/", StringComparison.Ordinal)
                                                 || v.StartsWith("tests/Game1.Core.Tests/", StringComparison.Ordinal));
            Assert.DoesNotContain(seen, p => p.Contains("/obj/", StringComparison.Ordinal) || p.Contains("/bin/", StringComparison.Ordinal));
            Assert.DoesNotContain(seen, p => p.EndsWith("/" + SelfName, StringComparison.Ordinal));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    // ---- the guard ----------------------------------------------------------------------------------------------

    /// <summary>
    /// Every rule violation under root's scripts/, src/ and tests/, as "relative/path.cs:line: what", plus the
    /// relative paths it read (forward slashes), so a caller can prove it walked the tree it meant to.
    /// </summary>
    internal static (List<string> Violations, HashSet<string> Seen) Scan(string root)
    {
        var violations = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var top in new[] { "scripts", "src", "tests" })
        {
            var dir = Path.Combine(root, top);
            if (!Directory.Exists(dir)) continue;
            foreach (var f in Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
            {
                var rel = Path.GetRelativePath(root, f).Replace('\\', '/');
                var segments = rel.Split('/');
                if (segments.Any(s => s.Equals("bin", StringComparison.OrdinalIgnoreCase) || s.Equals("obj", StringComparison.OrdinalIgnoreCase)))
                    continue;
                if (string.Equals(segments[^1], SelfName, StringComparison.Ordinal)) continue;
                seen.Add(rel);
                violations.AddRange(ScanText(rel, File.ReadAllText(f)));
            }
        }
        return (violations, seen);
    }

    /// <summary>The rules applied to one file's //-stripped lines; <paramref name="rel"/> is its path relative
    /// to the Game-1-Godot root with forward slashes, which is what rules (2) and (3) are keyed on.</summary>
    internal static List<string> ScanText(string rel, string source)
    {
        var name = rel[(rel.LastIndexOf('/') + 1)..];
        var callsAllowed = EquipmentReadOwners.Contains(name);
        var noRange = NoRangeAtAll.Contains(rel);
        var noItemRange = NoItemRange.Contains(rel);

        var violations = new List<string>();
        var lines = source.Replace("\r\n", "\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var code = BodyStructureTests.StripLineComment(lines[i]);
            var at = $"{rel}:{i + 1}: ";
            foreach (var token in ReachTokensOn(code)) violations.Add(at + token);
            if (OldReachLiteral.IsMatch(code)) violations.Add(at + OldReachLiteralName);
            if (!callsAllowed)
                foreach (var call in EquipmentReadCalls)
                    if (code.Contains(call, StringComparison.Ordinal)) violations.Add(at + call);
            if (noRange && code.Contains(AnyRange, StringComparison.Ordinal)) violations.Add(at + AnyRange);
            if (noItemRange && ItemRange.IsMatch(code)) violations.Add(at + "item receiver" + AnyRange);
        }
        return violations;
    }

    /// <summary>Rule (1)'s tokens on one code line. MeleeReach is reported only when it occurs outside
    /// PlayerMeleeReach, so the ProvingGround constant is one violation and a line holding both is two.</summary>
    private static IEnumerable<string> ReachTokensOn(string code)
    {
        foreach (var token in OldReachTokens)
        {
            var n = Count(code, token);
            if (token == OldReachTokens[0]) n -= Count(code, OldReachTokens[1]);
            if (n > 0) yield return token;
        }
    }

    private static int Count(string s, string token)
    {
        var n = 0;
        for (var at = s.IndexOf(token, StringComparison.Ordinal); at >= 0; at = s.IndexOf(token, at + token.Length, StringComparison.Ordinal)) n++;
        return n;
    }
}
