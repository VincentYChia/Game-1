using Game1.Core.Looks;
using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// T14's channel half (people spec 2.3, R2, R7, D15, D16; W0e): the section 2.3 table, typed here row by row,
/// equals what gear-looks.json ships in "channels", and the lint holds on it. The signature half (no family borrows
/// another's signature) is KitCatalogTests.NoBorrowing (W0d).
///
/// Revision 3 (S3, D99, D103): the race joins the facts geometry carries (typed in Section23). Section 2.3 also
/// gained two identity surfaces a race brings, "accent" (the race's accent tone) and "fixed" (its anatomy colours).
/// S3 typed them and held them back, because no code baked either and PieceBuilderTests.SurfacesBakeTheirSource
/// refuses an albedo row nobody bakes; S4 taught the builder and the assembler both, and FX-2S ships them, in section
/// 2.3's order (after hair), in Section23, in gear-looks.json and in the built-in copy, with that test's lists.
///
/// The mutation that turns each red: edit any shipped channel row (a fact, a partner, a source) and
/// TheShippedTableIsSection23 goes red (so does dropping "race" from geometry in the file or the built-in copy); drop a ChannelLint rule and its fixture below passes when it must not
/// (a duplicate (trim, albedo) row; a hue row carrying faction with no partner; a partner that is itself a hue;
/// a partner that is not a row; two facts on one non-shape row).
/// </summary>
public class ChannelLintTests
{
    private static ChannelRow R(string surface, string channel, string[] facts, string? partner, string source, bool reserved = false)
        => new(surface, channel, facts, partner, source, reserved);

    /// <summary>Section 2.3, typed, in its order, in the encoding W0c gave the file (partner "&lt;surface&gt;.&lt;channel&gt;";
    /// the fixed colours carry no fact).</summary>
    public static readonly ChannelRow[] Section23 =
    {
        R("skin", "albedo", new[] { "identity" }, null, "skinTone"),
        R("hair", "albedo", new[] { "identity" }, null, "hairTone"),
        R("accent", "albedo", new[] { "identity" }, null, "accentTone"),
        R("fixed", "albedo", new[] { "identity" }, null, "racePalette"),
        R("eye", "albedo", Array.Empty<string>(), null, "baseRow"),
        R("under", "albedo", new[] { "role" }, "geometry.shape", "roleTint"),
        R("shoe", "albedo", Array.Empty<string>(), null, "palette.leather"),
        R("body", "albedo", new[] { "material" }, null, "familyOrPiece"),
        R("trim", "albedo", new[] { "material" }, null, "item"),
        R("hum", "albedo", new[] { "material" }, null, "item"),
        R("hum", "emissive", new[] { "element" }, "geometry.shape", "weaponLook"),
        R("grip", "albedo", Array.Empty<string>(), null, "weaponModels"),
        R("haft", "albedo", Array.Empty<string>(), null, "weaponModels"),
        R("void", "albedo", Array.Empty<string>(), null, "palette.void"),
        R("tabard", "albedo", new[] { "faction" }, "emblem.shape", "emblemTable"),
        R("emblem", "albedo", new[] { "faction" }, "emblem.shape", "emblemTable"),
        R("emblem", "shape", new[] { "faction" }, null, "emblemTable"),
        R("glyph", "emissiveShape", new[] { "enchantment" }, null, "gearLooks.glyphs"),
        R("glint", "emissiveBand", new[] { "grade" }, null, "gradeRung"),
        R("mark", "rimPresence", new[] { "player" }, null, "player"),
        R("mark", "rimHue", new[] { "team" }, null, "team", reserved: true),
        R("nameplate", "text", new[] { "who" }, null, "name"),
        R("geometry", "shape", new[] { "weight", "class", "tier", "coverage", "role", "build", "identity", "race" }, null, "kit"),
    };

    private static IReadOnlyList<ChannelRow> Shipped => GearLooksConfig.Load(LookConfigTests.Root).Config.Channels;

    private static string Text(ChannelRow r)
        => $"{r.Surface}|{r.Channel}|{string.Join("+", r.Facts)}|{r.Partner ?? "-"}|{r.Source}|{r.Reserved}";

    [Fact]
    public void TheShippedTableIsSection23()
    {
        Assert.Equal(Section23.Select(Text), Shipped.Select(Text));
        Assert.Empty(ChannelLint.Check(Shipped));
        Assert.Empty(ChannelLint.Check(Section23));
    }

    private static IReadOnlyList<string> With(Func<List<ChannelRow>, List<ChannelRow>> edit) => ChannelLint.Check(edit(Section23.ToList()));

    /// <summary>
    /// The two revision-3 rows are what section 2.3 says - identity (no fact a viewer must read, so no partner), one
    /// fact each, shipped right after hair - and the lint holds them like every row: a race colour that took a second
    /// fact (a faction riding the accent) or a fact needing a partner is caught. The race is one of geometry's facts in
    /// the shipped table.
    /// </summary>
    [Fact]
    public void TheRaceSurfacesAreIdentityRows()
    {
        Assert.Contains("race", Shipped.Single(r => r.Surface == "geometry").Facts);
        Assert.Equal(new[] { "skin", "hair", "accent", "fixed", "eye" }, Shipped.Take(5).Select(r => r.Surface));
        Assert.All(Shipped.Where(r => r.Surface is "accent" or "fixed"),
                   r => Assert.Equal(("albedo", "identity", (string?)null), (r.Channel, string.Join("+", r.Facts), r.Partner)));
        var two = With(rows => rows.Select(r => r.Surface == "accent" ? r with { Facts = new[] { "identity", "faction" } } : r).ToList());
        Assert.Contains(two, e => e.Contains("(accent, albedo)") && e.Contains("2 facts"));
        var hue = With(rows => rows.Select(r => r.Surface == "fixed" ? r with { Facts = new[] { "faction" } } : r).ToList());
        Assert.Contains(hue, e => e.Contains("(fixed, albedo)") && e.Contains("no non-hue partner"));
    }

    [Fact]
    public void ADuplicateSurfaceChannelIsSeen()
    {
        var errors = With(rows => { rows.Add(R("trim", "albedo", new[] { "tier" }, null, "item")); return rows; });
        Assert.Contains(errors, e => e.Contains("(trim, albedo)") && e.Contains("two rows"));
    }

    [Fact]
    public void AHueWithNoPartnerIsSeenUnlessReserved()
    {
        var missing = With(rows => rows.Select(r => r.Surface == "tabard" ? r with { Partner = null } : r).ToList());
        Assert.Contains(missing, e => e.Contains("(tabard, albedo)") && e.Contains("no non-hue partner"));
        var reserved = With(rows => rows.Select(r => r.Surface == "tabard" ? r with { Partner = null, Reserved = true } : r).ToList());
        Assert.Empty(reserved);
        // The live team row is caught the day it goes live without a partner.
        var team = With(rows => rows.Select(r => r.Channel == "rimHue" ? r with { Reserved = false } : r).ToList());
        Assert.Contains(team, e => e.Contains("(mark, rimHue)"));
    }

    [Fact]
    public void APartnerMustBeANonHueRow()
    {
        var hue = With(rows => rows.Select(r => r.Surface == "under" ? r with { Partner = "tabard.albedo" } : r).ToList());
        Assert.Contains(hue, e => e.Contains("(under, albedo)") && e.Contains("itself a hue"));
        var nowhere = With(rows => rows.Select(r => r.Surface == "under" ? r with { Partner = "cape.shape" } : r).ToList());
        Assert.Contains(nowhere, e => e.Contains("(under, albedo)") && e.Contains("not a row"));
    }

    [Fact]
    public void ANonShapeRowCarriesOneFact()
    {
        // Revision 0's collision: tier and material both on albedo.
        var two = With(rows => rows.Select(r => r.Surface == "body" ? r with { Facts = new[] { "material", "tier" } } : r).ToList());
        Assert.Contains(two, e => e.Contains("(body, albedo)") && e.Contains("2 facts"));
        // Shape may carry several, partitioned by part.
        Assert.DoesNotContain(two, e => e.Contains("(geometry, shape)"));
    }
}
