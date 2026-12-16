using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// IT8d (PLAN row IT8d, the lab drill: a mana potion; PLAN_DELTA rev 3 sections 2 and 3): the vessel chassis
/// (weapon-parts-vessel.json, with its chassis row in weapon-models.json and its role rows in material-palette.json,
/// request IT8d-1) judged on the composer by text gates whose thresholds were fixed before anything was measured
/// (checkpoints/people/S2.IT8d/PROGRESS.md). The drill is the phial form row: a mana potion reaches it by its
/// subtype word alone, and its two kinds are rows, so adding it touched no code. The builder's half (the levels,
/// nothing floats, tier as finish rather than bulk, the role colours) is <c>Game1.Visual.Tests.VesselDrillBuildTests</c>.
/// The checks these gates rest on are shown able to fail by their own fixtures: G1's lint and its refusal of the composed
/// path by <see cref="WeaponPartsConfigTests.EachLawIsRedOnItsFixture"/> and
/// <see cref="WeaponPartsConfigTests.AnOrphanFileAndABrokenFileRefuseOnlyTheGrammar"/> (the orphan parts file IT8d-1 is
/// about); G6's colourway notices by <see cref="ColourModelTests.EachColourLintIsRedOnItsFixture"/> and
/// <see cref="ColourModelTests.ARoleReadPassesOnOnlyItsOwnNotices"/>.
/// </summary>
public sealed class VesselDrillTests(ITestOutputHelper output)
{
    /// <summary>The drill's one class and its chassis.</summary>
    public const string Class = "flask";
    public const string Chassis = "vessel";

    /// <summary>The material the lab keys a vessel with: the derived colourway's glass is crystal, and its liquid the
    /// item's own material (the effect row that tints the liquid is request IT8d-2's).</summary>
    public const string Material = "crystal";

    private static WeaponPartsConfig Parts => HeldKit.Weapons.Value.Parts!;

    /// <summary>Every composition of the class: each non-latent form, T1-T4, both grip spans, styles 0 and 3, player
    /// and villager (the vessel chassis has no traits).</summary>
    public static IEnumerable<HeldKey> Keys()
    {
        foreach (var form in Parts.Files.SelectMany(f => f.Forms).Where(f => f.Class == Class).Select(f => f.Id))
            for (var tier = 1; tier <= 4; tier++)
                foreach (var span in HeldGrammar.GripSpans)
                    foreach (var style in new[] { 0, 3 })
                        foreach (var muted in new[] { false, true })
                            yield return new HeldKey(Class, form, span, tier, "", "crescent", Material, style, muted);
    }

    // ---- G1 -------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheVesselComposesWithNoNotice()
    {
        Assert.Equal(Chassis, Parts.ClassOf(Class)?.Chassis);
        var lint = HeldGrammar.LintGrammar(HeldKit.Weapons.Value);
        foreach (var l in lint) output.WriteLine("  [it8dlint] " + l);
        var refused = HeldGrammar.FormsRefusedAlone(HeldKit.Weapons.Value);
        foreach (var l in refused) output.WriteLine("  [it8drefused] " + l);
        var notices = new List<string>();
        var n = 0;
        foreach (var k in Keys())
        {
            n++;
            foreach (var x in HeldKit.Compose(k).Notices)
                notices.Add($"{k.Form} T{k.Tier} {k.GripSpan} s{k.Style}{(k.Muted ? " muted" : "")}: {x}");
        }
        foreach (var form in new[] { "flask", "phial" })
            for (var tier = 1; tier <= 4; tier++)
            {
                var spec = HeldKit.Compose(new HeldKey(Class, form, HeldGrammar.GripSpanOne, tier, "", "crescent", Material, 0, false));
                output.WriteLine($"[it8d] G1 {form} T{tier}: {string.Join(" ", spec.Parts.Select(p => p.Slot + "." + p.Kind + "/" + p.Id).Distinct())}");
            }
        output.WriteLine($"[it8d] G1: {n} compositions, {notices.Count} notice(s); grammar lint {lint.Count} line(s); forms refused alone {refused.Count}");
        foreach (var x in notices.Distinct().Take(40)) output.WriteLine("  " + x);
        Assert.Empty(lint);
        Assert.Empty(refused);
        Assert.Empty(notices);
    }

    // ---- G2 -------------------------------------------------------------------------------------------------------

    /// <summary>The drill's form row is keyed on the item's SUBTYPE word, never an item id: a mana potion (subtype
    /// <c>mana</c>) is the phial, and every potion subtype the content writes today is the flask.</summary>
    [Fact]
    public void AManaPotionIsThePhialByItsSubtypeWord()
    {
        var cases = new (string Word, string Form)[] { ("mana", "phial"), ("healing", "flask"), ("buff", "flask"), ("resistance", "flask") };
        foreach (var (word, form) in cases)
        {
            var got = Parts.FormOf(Class, word)?.Id;
            output.WriteLine($"[it8d] G2 subtype '{word}' -> {got ?? "(none)"} (expected {form})");
            Assert.Equal(form, got);
        }
        // The phial's two kinds are absent from the chassis ladder, so they replace the base at EVERY tier (the form
        // law's step 4) while the fittings of each tier still arrive on its neck.
        foreach (var tier in new[] { 1, 4 })
        {
            var spec = HeldKit.Compose(new HeldKey(Class, "phial", HeldGrammar.GripSpanOne, tier, "", "crescent", Material, 0, false));
            Assert.Contains(spec.Parts, p => p.Slot == "glass" && p.Kind == "phial");
            Assert.Contains(spec.Parts, p => p.Slot == "liquid" && p.Kind == "slim");
        }
    }

    // ---- G6 (the Core half) ------------------------------------------------------------------------------------------

    /// <summary>The roles of the vessel: T1 carries the liquid, the glass, the cork's wood and the neck tie's leather (the
    /// strap role: the swatch-sourced cord has no surface family, so the detail shader drew it in the miss magenta; S2.IT8d-fix,
    /// request IT8d-5); T3 adds the fittings' metal cap and the nameplate; every role the class draws resolves in the derived colourway with no
    /// colourway notice.</summary>
    [Fact]
    public void EveryVesselRoleResolvesInTheDerivedColourway()
    {
        static IReadOnlySet<string> Roles(int tier)
            => HeldKit.Compose(new HeldKey(Class, "flask", HeldGrammar.GripSpanOne, tier, "", "crescent", Material, 0, false))
                      .Parts.Select(p => (string?)p.Part["swatch"] ?? "").ToHashSet(StringComparer.Ordinal);
        var t1 = Roles(1);
        var t3 = Roles(3);
        output.WriteLine($"[it8d] G6 T1 swatches: {string.Join(" ", t1.OrderBy(x => x, StringComparer.Ordinal))}");
        output.WriteLine($"[it8d] G6 T3 swatches: {string.Join(" ", t3.OrderBy(x => x, StringComparer.Ordinal))}");
        foreach (var r in new[] { "liquid", "glass", "haft", "strap" }) Assert.Contains(r, t1);
        foreach (var r in new[] { "accentMetal", "plaque" }) Assert.Contains(r, t3);
        var palette = HeldKit.Palette;
        var cw = palette.ColourwayFor(Material);
        foreach (var role in new[] { "liquid", "glass", "accentMetal", "plaque", "strap", "haft" })
        {
            var rc = cw[role];
            var notices = cw.NoticesFor(role).ToArray();
            output.WriteLine($"[it8d] G6 role {role}: {(rc is null ? "(unresolved)" : rc.Source)}, {notices.Length} notice(s){(notices.Length > 0 ? ": " + string.Join("; ", notices) : "")}");
            Assert.NotNull(rc);
            Assert.Empty(notices);
        }
    }
}
