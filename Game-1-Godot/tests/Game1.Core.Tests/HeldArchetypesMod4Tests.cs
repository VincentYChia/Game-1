using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// S2.MOD-4 (PLAN_DELTA rev 3, row MOD-4: "new permutations, by rows only"). This is the COMPOSER half of the three
/// held permutations this row adds as rows (no <c>*.cs</c> change): a new guard family and a rapier form on the bladed
/// chassis (PLAN H8), and the kite and tower shields on the board chassis (PLAN H9's heater-shield drill, moved here by
/// the delta; the carried gap named by request P0-8-3 and <c>HeldGrammarTests.EveryShippedWordHasAForm</c>, which prints
/// "kite_shield -&gt; kite" and "tower_shield -&gt; tower" until this row lands). The builder half (build with no notice,
/// nothing floats, tier is finish not bulk) is <see cref="Game1.Visual.Tests.HeldArchetypesMod4BuildTests"/>. Reuses
/// <c>HeldKit</c> (internal, <c>HeldGrammarTests.cs</c>) exactly as H9a/H9b's own test files do: no duplicate fixture
/// machinery.
/// </summary>
public sealed class HeldArchetypesMod4Tests(ITestOutputHelper output)
{
    /// <summary>MOD-4's three archetypes: the rapier is a FORM of the existing sword_1h class (its own guard family,
    /// never a new class); kite and tower are each their own class of the board chassis (FormOf keys a shield's class
    /// axis on the shieldSubtypes family word itself, WeaponModelLook.Route), reusing the shared board kinds (face.round,
    /// back.*, rim.*, boss.*) at a SQUARE box of their own size (W=T, as the buckler's own box already is - the shared
    /// rim.band/boss kinds assume it). A fourth row, the new kind bands.cross, grammar-lints clean and composes with no
    /// notice but is not yet wired to any class (request MOD-4-1: the builder's box-frame recovery cannot resolve its
    /// two oppositely-rotated slabs at every tier); both classes keep their bands departed to 'none', as the buckler's
    /// own already is.</summary>
    public static readonly (string Class, string Form, string Chassis)[] Archetypes =
    [
        ("sword_1h", "rapier", "bladed"),
        ("kite", "kite", "board"),
        ("tower", "tower", "board"),
    ];

    private static WeaponPartsConfig Parts => HeldKit.Weapons.Value.Parts!;

    private static HeldKey Key(string cls, string form, int tier, int style = 0, bool muted = false, string span = "")
        => new(cls, form, span.Length > 0 ? span : HeldGrammar.GripSpanOne, tier, "", "", "iron", style, muted);

    // ---- the item's own fields route here, never an id --------------------------------------------------------------

    [Fact]
    public void KiteAndTowerHaveExactlyOneLiveFormOfTheirClass()
    {
        // Kite and tower are each their OWN class (FormOf keys a shield's class axis on the shieldSubtypes family
        // word itself, WeaponModelLook.Route), reached live through gear-looks.json's existing shieldSubtypes row
        // (kite_shield -> kite, tower_shield -> tower; unchanged by this row, already shipped).
        foreach (var (cls, form, chassis) in Archetypes.Where(a => a.Class != "sword_1h"))
        {
            var word = cls + "_shield";
            var row = Parts.FormOf(cls, word);
            output.WriteLine($"[mod4] {word} -> {cls}: form {row?.Id ?? "(none)"} ({chassis})");
            Assert.NotNull(row);
            Assert.Equal(form, row!.Id);
            var count = Parts.Files.SelectMany(f => f.Forms).Count(f => f.Class == cls && f.Words.Contains(word));
            Assert.Equal(1, count);
            Assert.Equal(form, Parts.ClassOf(cls)!.Standard);
        }
    }

    /// <summary>
    /// The rapier is deliberately LATENT (request MOD-4-1): a real, reviewable, composable row (<see cref="FormById"/>
    /// finds it, <see cref="EveryCompositionComposesWithNoNotice"/> and <see cref="NeitherNewKindIsACapsuleAtHighTier"/>
    /// build it with no notice) that reaches no shipped item, because no map T61's word-coverage checks read
    /// (<c>WeaponClass.WordMap</c>, <c>shieldSubtypes</c>, <c>toolSubtypes</c>, station or device subtypes) names
    /// "rapier" - the one line that would (<c>Combat/WeaponClass.WordMap</c>) is outside this row's Files. Promoting it
    /// is request MOD-4-1's, not a content change: gear-looks.json's own <c>routes.synonyms</c> row ("rapier" -&gt;
    /// "sword_1h") is already in place and needs nothing further once the sim word lands. This test locks the two
    /// halves of that story so a future edit cannot silently break either: FormById (not FormOf) finds it, and the
    /// WHOLE-CATALOG checks the other MOD-4 test files, H9a's and H9b's own existing tests all call
    /// (<see cref="HeldGrammar"/>'s <c>FormsWithNoWord</c>/<c>WordsWithoutOneForm</c>, via <c>HeldKit</c>) stay clean
    /// with it in the file.
    /// </summary>
    [Fact]
    public void TheRapierIsLatentAndNeverPollutesTheWordCoverageChecks()
    {
        Assert.Null(Parts.FormOf("sword_1h", "rapier"));
        var byId = Parts.FormById("sword_1h", "rapier");
        Assert.NotNull(byId);
        Assert.True(byId!.Latent, "the rapier form must be read from latentForms, never forms");
        Assert.Equal(new Dictionary<string, string> { ["guard"] = "cup" }, byId.Kinds);
        output.WriteLine($"[mod4] rapier: FormOf=null (correct), FormById={byId.Id} latent={byId.Latent}");
        // The exact regression this test locks (found running the real suite after adding the row): a live "rapier"
        // form with no sim word turned four existing tests red (HeldGrammarTests.EveryWordHasAForm,
        // EveryWordHasAFormIsRedOnItsFixtures, H9a's and H9b's EveryWordOfTheseClassesHasOneForm), all of which call
        // these two functions over the WHOLE catalog.
        Assert.DoesNotContain("rapier", HeldKit.FormsWithNoWord(Parts));
        Assert.Empty(HeldKit.FormsWithNoWord(Parts));
        Assert.Empty(HeldKit.WordsWithoutOneForm(Parts));
    }

    // ---- G1: every composition, no notice --------------------------------------------------------------------------

    [Fact]
    public void EveryCompositionComposesWithNoNotice()
    {
        var notices = new List<string>();
        var n = 0;
        foreach (var (cls, form, _) in Archetypes)
            for (var tier = 1; tier <= 4; tier++)
                foreach (var style in new[] { 0, 1 })
                    foreach (var muted in new[] { false, true })
                    {
                        var spec = HeldKit.Compose(Key(cls, form, tier, style, muted));
                        n++;
                        foreach (var x in spec.Notices) notices.Add($"{cls}/{form} T{tier} s{style}{(muted ? " muted" : "")}: {x}");
                    }
        output.WriteLine($"[mod4] G1: {n} compositions, {notices.Count} notice(s)");
        foreach (var x in notices.Take(20)) output.WriteLine("  " + x);
        Assert.Empty(notices);
    }

    // ---- G5: no capsule at T3-T4 (the one new quality the two new kinds could introduce) ----------------------------

    [Fact]
    public void NeitherNewKindIsACapsuleAtHighTier()
    {
        var lines = new List<string>();
        foreach (var (cls, form, _) in Archetypes)
            for (var tier = HeldGrammar.CapsuleFreeTier; tier <= 4; tier++)
                lines.AddRange(HeldGrammar.LintCapsules(HeldKit.Compose(Key(cls, form, tier)), Parts, HeldKit.Details.Value));
        output.WriteLine($"[mod4] G5 capsules at T{HeldGrammar.CapsuleFreeTier}-T4: {lines.Count}");
        foreach (var l in lines.Distinct()) output.WriteLine("  " + l);
        Assert.Empty(lines);

        // Must fail: the rapier's cup guard with its quillons blunted to a constant-section round end (the lint's own
        // capsule shape), so the gate is proven to still catch one on this row's own kind.
        var cat = HeldArchetypesPoleLimbedBoardTests.WithChassis("bladed", b =>
        {
            var part = b["kinds"]!["guard.cup"]!["parts"]![1]!;
            part["prof"] = System.Text.Json.Nodes.JsonNode.Parse("[[0, 0.5, 0.5], [1, 0.5, 0.5]]");
            part["caps"] = System.Text.Json.Nodes.JsonNode.Parse("""["round", "round"]""");
        });
        var bad = HeldGrammar.LintCapsules(HeldGrammar.Compose(Key("sword_1h", "rapier", 3), cat, HeldKit.Details.Value, HeldKit.Rows, HeldKit.Palette), cat.Parts!, HeldKit.Details.Value);
        output.WriteLine($"[mod4] G5 fixture (guard.cup's quillon as a constant round tube): {bad.Count} line(s): {string.Join("; ", bad)}");
        Assert.NotEmpty(bad);
    }

    // ---- the grammar lint and the refused-forms list stay empty with these rows in -----------------------------------

    [Fact]
    public void TheGrammarLintAndRefusedFormsStayEmptyWithTheseRowsIn()
    {
        var lint = HeldGrammar.LintGrammar(HeldKit.Weapons.Value);
        var refused = HeldGrammar.FormsRefusedAlone(HeldKit.Weapons.Value);
        output.WriteLine($"[mod4] grammar lint {lint.Count}; forms refused alone {refused.Count}");
        foreach (var l in lint) output.WriteLine("  [lint] " + l);
        foreach (var l in refused) output.WriteLine("  [refused] " + l);
        Assert.Empty(lint);
        Assert.Empty(refused);
    }
}
