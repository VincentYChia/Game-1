using Game1.Core.Data;
using Game1.Core.Tags;
using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// Request F5-3 item 2's "library lint" (S2.MOD-F, 2026-12-09, PLAN_DELTA rev 3 row MOD-F: "the sweep findings
/// only"). S2.MOD-2's own <see cref="FieldSweepTests.ElementTagSweepMeasuresTheTagLibraryAgainstVisualRows"/>
/// MEASURED the gap (six silent damage_type words: blunt, cold, electric, laser, necrotic, radiant) but could not
/// fix it (visual-rows.json is outside that row's globs; it is inside this one's). This file is the fix's own
/// standing gate: every word tag-definitions.JSON's damage_type, status_debuff and status_buff categories carry —
/// the canonical name AND every alias — must canonicalise through <see cref="VisualRows.Canonical"/> to a real row,
/// read GENERICALLY from the tag library (no per-word literal list), so a future tag-library addition with no
/// matching visual-rows.json alias fails HERE instead of shipping silent.
///
/// `special` is deliberately NOT swept: request F5-3 item 4, closed by the owner's 2026-11-20 answer
/// (w24/decisions/Q_2026-11-20.md), gives lifesteal/knockback/the other special words no visual rows "for now".
///
/// This checks RESOLUTION (every word moves something), not that an alias's row equals its own canonical tag's row:
/// `lightning.aliases` includes `shock`, but `shock` is ALSO its own separate status_debuff tag-definitions entry
/// and one of the 17 StatusEffect factory ids with its own dedicated row (VisualRowsTests.EveryStatusTheFactoryCanBuildHasARow).
/// Aliasing `shock` to `lightning` in visual-rows.json would have silently killed that dedicated status visual — the
/// exact class of bug visual-rows.json exists to end — so `shock` legitimately resolves to a DIFFERENT row than
/// `lightning` today, by design (visual-rows.json metadata.f5_3 records this). A same-row equality assertion would
/// be wrong for this one word; a resolves-to-something assertion is not, and is what F5-3's own text actually asks
/// for ("either moves something ... or is silently a miss").
/// </summary>
public class VisualRowsLibraryLintTests
{
    private static string Root => LookTestKit.Root;

    private static (TagRegistry Tags, VisualRows Rows) Load()
    {
        var tags = TagRegistry.LoadFrom(Root);
        var rows = new VisualRows();
        rows.Load(Root);
        Assert.True(rows.Loaded, "visual-rows.json must load from the content root");
        return (tags, rows);
    }

    /// <summary>Every canonical tag name plus every one of its aliases, for one tag-definitions.JSON category,
    /// read generically (never a literal word list) so a future addition to the tag library is swept too.</summary>
    private static List<string> WordsOf(TagRegistry tags, string category)
    {
        var words = new List<string>();
        if (tags.Categories.TryGetValue(category, out var names))
            foreach (var name in names)
            {
                words.Add(name);
                if (tags.Definitions.TryGetValue(name, out var def))
                    words.AddRange(def.Aliases);
            }
        return words.Distinct(System.StringComparer.OrdinalIgnoreCase).ToList();
    }

    [Theory]
    [InlineData("damage_type")]
    [InlineData("status_debuff")]
    [InlineData("status_buff")]
    public void EveryTagLibraryWordAndAliasOfThisCategoryCanonicalisesToARow(string category)
    {
        var (tags, rows) = Load();
        var words = WordsOf(tags, category);
        Assert.True(words.Count > 0, $"the tag library category '{category}' named no words to sweep");
        var silent = words.Where(w => rows.Canonical(w) is null).ToList();
        Assert.True(silent.Count == 0,
            $"{category}: {silent.Count} of {words.Count} tag-library word(s)/alias(es) move nothing in visual-rows.json: " +
            string.Join(", ", silent) + " (needs an aliases row, or a row of its own)");
    }

    /// <summary>The specific six request F5-3 measured by name (damage_type), now closed: each resolves, and to the
    /// row F5-3's own text named (not merely "some row"), since this category's words are few enough to pin exactly.</summary>
    [Fact]
    public void F5_3sSixSilentDamageTypeWordsNowResolveToTheRowItNamed()
    {
        var (_, rows) = Load();
        var expected = new (string Word, string Row)[]
        {
            ("blunt", "crushing"), ("cold", "frost"), ("electric", "lightning"),
            ("laser", "energy"), ("necrotic", "shadow"), ("radiant", "holy"),
        };
        foreach (var (word, row) in expected)
            Assert.Equal(row, rows.Canonical(word));
    }

    /// <summary>N-S2-5 (the owner's "void and chaos, try and unify them"): one element, named `chaos`; `void` is
    /// only an alias now, never its own row or precedence entry, and both words draw the identical look.</summary>
    [Fact]
    public void VoidAndChaosAreOneElementNamedChaos()
    {
        var (_, rows) = Load();
        Assert.Equal("chaos", rows.Canonical("void"));
        Assert.Equal("chaos", rows.Canonical("chaos"));
        Assert.DoesNotContain("void", rows.ElementKeys, System.StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("void", rows.Precedence, System.StringComparer.OrdinalIgnoreCase);
        Assert.Equal(rows.Resolve(new[] { "void" }).Hue, rows.Resolve(new[] { "chaos" }).Hue);
        Assert.False(rows.Resolve(new[] { "void" }).IsMiss, "'void' ships in content (void_essence, chaos_matrix) and needs a row");
    }

    /// <summary>The one word this file deliberately does not sweep for same-row equality (see the class doc):
    /// `shock` still resolves, to its OWN row, never `lightning`'s.</summary>
    [Fact]
    public void ShockStaysItsOwnStatusRowNotLightningsAlias()
    {
        var (_, rows) = Load();
        var shock = rows.Canonical("shock");
        Assert.NotNull(shock);
        Assert.NotEqual(rows.Canonical("lightning"), shock);
    }
}
