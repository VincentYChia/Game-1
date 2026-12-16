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
/// Revision 4 (section 2.5.1, 3.7.9; C1, C4, D121; T-D10; F2a): the table gains four rows, typed in Section23 after
/// geometry: the finish (one row on the pseudo-surface "gear": body, trim, grip and haft, worn and held, written by one
/// law), INK's value modulation ("albedoValue", never a hue), INK's normal (detail only) and the held sign (shape). The
/// lint gains the stack's laws, each red on its fixture below: ink never emits, flair never darkens or polishes, the
/// finish is tier and the glint is grade, and a tier on a non-shape channel names geometry as its partner. The finish's
/// value side is typed too: two materials of one shading class at one tier get one finish (FinishRow reads the class
/// and the tier, nothing else), so they differ only by their class baselines.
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
        R("gear", "finish", new[] { "tier" }, "geometry.shape", "gearDetails.finish"),
        R("ink", "albedoValue", new[] { "tier" }, "geometry.shape", "gearDetails.inkRoles"),
        R("ink", "normal", Array.Empty<string>(), null, "gearDetails.patterns"),
        R("sign", "shape", new[] { "element" }, null, "visualRows.shape"),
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

    // ---- revision 4: the stack's laws (section 2.5.1, 3.7.9; C1, C4, D121; T-D10) --------------------------------

    /// <summary>The four rows section 2.5.1 adds are the shipped table's last four, and none is a hue: INK's value is a
    /// value factor inside the material's own hue (D18), so the material's albedo row stays the only hue on gear.</summary>
    [Fact]
    public void SectionTwoFiveOneRowsAreTyped()
    {
        Assert.Equal(new[] { "gear.finish", "ink.albedoValue", "ink.normal", "sign.shape" },
                     Shipped.TakeLast(4).Select(r => $"{r.Surface}.{r.Channel}"));
        Assert.DoesNotContain(Shipped.TakeLast(4), r => ChannelLint.HueChannels.Contains(r.Channel));
        Assert.Equal("geometry.shape", Shipped.Single(r => r.Channel == "finish").Partner);
    }

    /// <summary>C1: INK writes the value, the finish and the normal only (stages 2-4), never emission.</summary>
    [Fact]
    public void InkNeverEmits()
    {
        var emits = With(rows => { rows.Add(R("ink", "emissive", new[] { "tier" }, "geometry.shape", "gearDetails.inkRoles")); return rows; });
        Assert.Contains(emits, e => e.Contains("(ink, emissive)") && e.Contains("never emits"));
        var albedo = With(rows => { rows.Add(R("ink", "albedo", new[] { "tier" }, "geometry.shape", "gearDetails.inkRoles")); return rows; });
        Assert.Contains(albedo, e => e.Contains("(ink, albedo)") && e.Contains("never emits"));
    }

    /// <summary>C1 and T-D10: a flair fact (element, enchantment, grade, player, team) never rides albedo, a value, a
    /// finish or a normal: flair never darkens and never polishes, and a villager never wears it.</summary>
    [Fact]
    public void FlairNeverDarkensOrPolishes()
    {
        var hum = With(rows => rows.Select(r => r.Surface == "hum" && r.Channel == "albedo" ? r with { Facts = new[] { "element" }, Partner = "geometry.shape" } : r).ToList());
        Assert.Contains(hum, e => e.Contains("(hum, albedo)") && e.Contains("flair fact element"));
        var ink = With(rows => rows.Select(r => r.Channel == "albedoValue" ? r with { Facts = new[] { "enchantment" } } : r).ToList());
        Assert.Contains(ink, e => e.Contains("(ink, albedoValue)") && e.Contains("flair fact enchantment"));
    }

    /// <summary>C4, D121: the finish is tier and only tier, and the glint is grade and only grade, so grade never polishes
    /// and the tier never glints. The amended T14's fixture: a finish row keyed by rarity.</summary>
    [Fact]
    public void TheFinishIsTierAndTheGlintIsGrade()
    {
        var rarity = With(rows => rows.Select(r => r.Channel == "finish" ? r with { Facts = new[] { "rarity" } } : r).ToList());
        Assert.Contains(rarity, e => e.Contains("(gear, finish)") && e.Contains("the finish is tier and only tier"));
        var grade = With(rows => rows.Select(r => r.Channel == "finish" ? r with { Facts = new[] { "grade" } } : r).ToList());
        Assert.Contains(grade, e => e.Contains("(gear, finish)") && e.Contains("the finish is tier and only tier"));
        var glint = With(rows => rows.Select(r => r.Surface == "glint" ? r with { Facts = new[] { "tier" } } : r).ToList());
        Assert.Contains(glint, e => e.Contains("(glint, emissiveBand)") && e.Contains("the glint is grade and only grade"));
    }

    /// <summary>D120: tier is primary in shape, so a tier on a non-shape channel names geometry as its partner (the
    /// finish row's partner is geometry, amended T14).</summary>
    [Fact]
    public void ATierOnAValueChannelNamesGeometry()
    {
        var none = With(rows => rows.Select(r => r.Channel == "finish" ? r with { Partner = null } : r).ToList());
        Assert.Contains(none, e => e.Contains("(gear, finish)") && e.Contains("its partner is geometry.shape"));
        var emblem = With(rows => rows.Select(r => r.Channel == "albedoValue" ? r with { Partner = "emblem.shape" } : r).ToList());
        Assert.Contains(emblem, e => e.Contains("(ink, albedoValue)") && e.Contains("its partner is geometry.shape"));
    }

    // ---- FW3b (D196, amending D96): the energy membrane is the one race role that emits ------------------------------

    /// <summary>
    /// D96 as D196 amends it, the table half: no emissive channel (the hum's glow, the glyph's silhouette, the glint's
    /// band) may sit on a race's identity surface (skin, hair, accent, fixed, eye), while the membrane, its own surface,
    /// may. Each fixture adds one row to section 2.3 and must turn the lint red; the membrane's row must not.
    /// </summary>
    [Fact]
    public void ARaceSurfaceEmitsOnlyAsTheMembrane()
    {
        foreach (var surface in new[] { "skin", "hair", "accent", "fixed", "eye" })
            foreach (var channel in new[] { "emissive", "emissiveShape", "emissiveBand" })
            {
                var errors = With(rows => { rows.Add(R(surface, channel, Array.Empty<string>(), null, "racePalette")); return rows; });
                Assert.Contains(errors, e => e.Contains($"({surface}, {channel})") && e.Contains("D196"));
            }
        Assert.Empty(With(rows => { rows.Add(R(ChannelLint.MembraneRole, "emissive", Array.Empty<string>(), null, "membranes")); return rows; }));
    }

    /// <summary>
    /// D96 as D196 amends it, the swatch half: RaceGlowRefusal, the predicate KitCatalog's race palette lint calls. A
    /// swatch that does not emit always stands; the swatch word "membrane" on the shading class flame (the film surface,
    /// drawn by the membrane material) may emit; an emitting claw, eye, skin key or armature is refused, and so is an
    /// emitting "membrane" on any other class (it would glow as a lit solid surface). Every swatch of every race in the
    /// shipped humanoid-kit.json stands, so the predicate refuses nothing the kit ships.
    /// </summary>
    [Fact]
    public void OnlyTheMembraneSwatchMayEmit()
    {
        Assert.Null(ChannelLint.RaceGlowRefusal("claw", "chitin", null));
        Assert.Null(ChannelLint.RaceGlowRefusal("claw", "chitin", 0));
        Assert.Null(ChannelLint.RaceGlowRefusal("membrane", "flame", 0.5));
        Assert.Null(ChannelLint.RaceGlowRefusal("membrane", "cloth", null));
        foreach (var (name, mat) in new[] { ("claw", "chitin"), ("eye", "skin"), ("skin", "skin"), ("armature", "metal"), ("veil", "flame") })
        {
            var why = ChannelLint.RaceGlowRefusal(name, mat, 0.5);
            Assert.NotNull(why);
            Assert.Contains("D96", why);
            Assert.Contains("D196", why);
        }
        var solid = ChannelLint.RaceGlowRefusal("membrane", "cloth", 0.5);
        Assert.NotNull(solid);
        Assert.Contains("solid surface", solid);

        var kit = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(LookConfigTests.ShippedPath("humanoid-kit.json")))!;
        var swatches = 0;
        foreach (var (race, node) in kit["races"]!.AsObject())
            if (node?["palette"] is System.Text.Json.Nodes.JsonObject palette)
                foreach (var (name, sw) in palette)
                {
                    double? emit = sw!["emit"] is { } e ? e.GetValue<double>() : null;
                    Assert.True(ChannelLint.RaceGlowRefusal(name, sw["mat"]!.GetValue<string>(), emit) is null, $"races.{race}.palette.{name}");
                    swatches++;
                }
        Assert.True(swatches > 0, "the shipped kit's race palettes were read");
    }

    /// <summary>
    /// The amended T14's value half: two materials of one shading class at one tier differ in roughness only by their
    /// class baselines, i.e. not at all within a class, because the finish is read by (class, tier) and nothing else;
    /// across classes the difference is exactly the class rows' lerps. Every palette material, every tier.
    /// </summary>
    [Fact]
    public void TwoMaterialsOfOneClassShareOneFinish()
    {
        var details = GearDetailsConfig.Load(LookConfigTests.Root).Config!;
        var palette = MaterialPaletteConfig.Load(LookConfigTests.Root).Config;
        for (var t = 1; t <= 4; t++)
            foreach (var group in palette.Materials.GroupBy(kv => kv.Value.Mat, StringComparer.Ordinal))
            {
                var finishes = group.Select(kv => FinishRow.For(kv.Value.Mat, t, details)).Distinct().ToList();
                Assert.Single(finishes);
                var row = details.Finish[group.Key];
                var q = TierQuality.Q(t);
                Assert.Equal((float)TierQuality.Lerp(row.Raw.Rough, row.Polished.Rough, q), finishes[0].Rough);
            }
    }
}
