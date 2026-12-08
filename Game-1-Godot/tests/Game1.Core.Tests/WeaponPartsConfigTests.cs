using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// The held grammar's loaders and lints (people spec 3.9.12, 11.4.2 T77, 11.4.5; RW's [WE1] items, API.md section 8;
/// WE1): the shipped weapon-models.json v2 blocks and weapon-parts-*.json rows load into an AVAILABLE grammar with no
/// notice and no lint, the shipped detail library carries every held row WE1 typed, and every law is shown red on the
/// one-edit fixture the spec names for it. A fixture is the shipped file with ONE edit, loaded through the real loaders
/// (HeldKit.Catalog), so it is refused exactly where a designer's edit would be. Each refusal must NAME its cause.
/// </summary>
public class WeaponPartsConfigTests
{
    /// <summary>The shipped grammar loads: v2 present, the parts loaded, no lint (LintGrammar), every library reference a
    /// row (LintLibrary, with EveryHeldSurfaceClassHasAFinishRow over the palette), no notice on either loader.</summary>
    [Fact]
    public void TheShippedGrammarLoadsClean()
    {
        var w = HeldKit.Weapons.Value;
        Assert.True(w.GrammarAvailable, w.GrammarWarning);
        Assert.Equal(1, w.GrammarVersion);
        Assert.Empty(w.Notices);
        Assert.Empty(w.Parts!.Notices);
        Assert.Empty(HeldGrammar.LintGrammar(w));
        Assert.Empty(HeldGrammar.LintLibrary(w, HeldKit.Details.Value, MaterialPaletteConfig.Load(LookTestKit.Root).Config));
        // IT7 adds the placed chassis (the crafting stations' templates) after the five held ones, IT8d the vessel
        // chassis (weapon-parts-vessel.json, request IT8d-1) after it, and IT9d the placed device chassis (the turrets,
        // weapon-parts-device.json, request IT9d-1) after that: a chassis is a DATA row (D132), listed in file order.
        Assert.Equal(new[] { "bladed", "hafted", "pole", "limbed", "board", "station", "vessel", "device" }, w.ChassisRows.Select(c => c.Id));
        Assert.Equal(new HeldCellsV(0.004, 48, 4, 35), w.CellsV);
        Assert.Equal(new HeldHand(0.09, 0.01), w.Hand);
        var sword = w.Parts.ClassOf("sword_1h")!;
        Assert.Equal(("bladed", "sword", 1, 8, "thin"), (sword.Chassis, sword.Standard, sword.Hands, sword.Styles, sword.Distance));
        Assert.Equal(new HeldTwoHand("hilt", 0.10), sword.TwoHand);
        Assert.Equal(new[] { "fast", "precision", "bleed", "lifesteal" }.OrderBy(x => x, StringComparer.Ordinal), w.Parts.TraitTagsOf("bladed"));
    }

    /// <summary>
    /// The held rows WE1 wrote into gear-details.weapons.json (spec 3.9.12.4), typed: the five w. modules and the w. tier
    /// rows of the shared sharpness axis, loaded into the ONE library; and the shared rows the composer reads (length,
    /// edgeHighlight's widthHeld and value, stamp, ornament) read back at the numbers the spec prints.
    /// </summary>
    [Fact]
    public void TheHeldLibraryRowsAreTheSpecs()
    {
        var d = HeldKit.Details.Value;
        Assert.Equal(new[] { "w.bevel", "w.fuller", "w.lamination", "w.serration", "w.wrap" },
                     d.Modules.Keys.Where(k => k.StartsWith("w.", StringComparison.Ordinal)).OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(new[] { "plain", "spiral", "crisscross", "wire" }, d.Modules["w.wrap"].VariantWords);
        Assert.Equal(new[] { "grind", "bevel", "bevel2", "honed" }, d.Modules["w.bevel"].VariantWords);
        double[] Rung(string row) => [.. Enumerable.Range(1, 4).Select(t => TierQuality.Number(row, t, d))];
        Assert.Equal(new[] { 0.82, 0.75, 0.68, 0.62 }, Rung("w.pointStart"));   // WEdata2 (request WE/data-3 change 1): T66's 0.6 needs the START to move
        Assert.Equal(new[] { 0.129, 0.097, 0.065, 0.043 }, Rung("w.tipWidth"));
        Assert.Equal(new[] { 1.00, 0.91, 0.82, 0.73 }, Rung("w.rootThick"));
        Assert.Equal(new[] { 0.80, 0.65, 0.50, 0.40 }, Rung("w.distal"));
        Assert.Equal(new[] { 2.6, 2.0, 1.4, 1.15 }, Rung("w.superN"));
        Assert.Equal(new[] { 1.00, 0.85, 0.72, 0.62 }, Rung("w.cheek"));
        Assert.Equal(new[] { 0.00, 0.10, 0.18, 0.25 }, Rung("w.edgeCurve"));
        Assert.Equal(new[] { "none", "none", "ridge", "ridge+edges" }, Enumerable.Range(1, 4).Select(t => TierQuality.Word("w.crease", t, d)));
        Assert.Equal(new HeldBudgets(6000, 2500, 700, 200), d.HeldBudgets);
        Assert.Equal(1.02, TierQuality.Number("length", 2, d), 12);
        Assert.Equal((0.006, 1.10), (TierQuality.Number("edgeHighlight", "widthHeld", 2, d), TierQuality.Number("edgeHighlight", "value", 2, d)));
    }

    /// <summary>
    /// T77 and RW's [WE1] items, each on its one-edit fixture: the fixture is refused (the composed path off, the legacy
    /// models untouched), and the refusal names its cause. The first column names the law; the edit is the mutation the
    /// spec or RW names for it.
    /// </summary>
    [Theory]
    [InlineData("KindRotationsKeepAxes: a quillon turned 45 degrees about Y on a non-round slot", "KindRotationsKeepAxes")]
    [InlineData("at most 3 ladder cells per class (RW fix 3)", "departure cells")]
    [InlineData("a details call binds a published anchor", "binds no anchor")]
    [InlineData("every $style has a range (RW fix 6)", "has no style range")]
    [InlineData("a style range in a fourth shape (RW fix 6)", "a range is [min, max]")]
    [InlineData("a chassis row is well formed: no firstPerson", "firstPerson")]
    [InlineData("a trait row sets no rung (D139)", "rung")]
    [InlineData("a tag owns at most two rows (D139)", "one or two trait rows")]
    [InlineData("one law per axis: a tier constant in a chassis row", "one law per axis")]
    [InlineData("one law per axis: a tier block in weapon-models.json", "one law per axis")]
    [InlineData("a signature names a slot of its chassis (RW fix 1)", "is not a slot of chassis")]
    [InlineData("standard names a non-latent form (RW fix 4)", "is not a non-latent form")]
    [InlineData("a business end never scales the grip (RW fix 5)", "never scales")]
    [InlineData("a binding is a call or a kit, never both (RW fix 7)", "never both")]
    [InlineData("GripSpanTwoIsDerived (RW fix 16): spacing moved", "GripSpanTwoIsDerived")]
    [InlineData("LayerOrderHolds (RW fix 20): a kind seated on a later kind", "LayerOrderHolds")]
    [InlineData("LayerOrderHolds (RW fix 20): a binding on an outer layer", "OUTER layer")]
    [InlineData("a grammar word holds no separator (RW fix 24)", "grammar word")]
    [InlineData("a (class, word) pair in one form row (W3)", "one form per (class, word)")]
    [InlineData("a sign override only on a chassis with bounds (W4)", "no sign bounds")]
    [InlineData("a chassis row has its parts file (RW's answer 5)", "every chassis row has its file")]
    [InlineData("a floor kind is in its slot's ladder (RW fix 2)", "is not in the")]
    [InlineData("a kind with geometry is seated on a station anchor", "STATION anchor")]
    [InlineData("a placed anchor is a published one", "placed but not published")]
    [InlineData("a published point has a position", "has no position")]
    [InlineData("the over law: a covering kind keeps no profile of its own", "the over law writes it")]
    [InlineData("the over law: a covering kind's seat is 0", "its seat is 0")]
    [InlineData("the over law: it covers an earlier slot that places a loft", "places a loft")]
    [InlineData("the over law: a covering kind seats nothing", "a covering kind seats nothing")]
    [InlineData("a surface choice is at least two roles", "at least two different roles")]
    public void EachLawIsRedOnItsFixture(string law, string cause)
    {
        var (cat, warning) = Mutations[law]();
        Assert.False(cat?.GrammarAvailable ?? false, $"{law}: the fixture loaded");
        Assert.True(warning?.Contains(cause, StringComparison.Ordinal) == true, $"{law}: the refusal does not name '{cause}':\n{warning}");
        // The legacy catalog is never what a grammar refusal costs.
        Assert.True(cat is null || cat.Families.ContainsKey("sword_1h"));
    }

    private static readonly Dictionary<string, Func<(WeaponModelsCatalog?, string?)>> Mutations = new()
    {
        ["KindRotationsKeepAxes: a quillon turned 45 degrees about Y on a non-round slot"] = () => HeldKit.Catalog(bladed: b =>
            b["kinds"]!["guard.bar"]!["parts"]![0]!["rot"] = new JsonArray(0, 45, 0)),
        ["at most 3 ladder cells per class (RW fix 3)"] = () => HeldKit.Catalog(bladed: b =>
            b["classes"]!["sword_1h"]!["ladder"] = JsonNode.Parse("""{ "guard": { "2": "bar", "3": "quillons" }, "pommel": { "2": "sphere", "3": "wheel" } }""")),
        ["a details call binds a published anchor"] = () => HeldKit.Catalog(models: m =>
            m["chassis"]!["bladed"]!["details"]!.AsArray().Add(JsonNode.Parse("""{ "m": "roll", "variant": "flat", "at": "ring.nowhere", "from": 2 }"""))),
        ["every $style has a range (RW fix 6)"] = () => HeldKit.Catalog(bladed: b =>
            b["kinds"]!["guard.bar"]!["parts"]![0]!["taper"] = "$flare"),
        // The vehicle is the polygonal pommel's facets (request H6-5): H6 folded the quillons' droop style into the guard's
        // centreline, so the shipped row with a style block to corrupt is now the pommel's.
        ["a style range in a fourth shape (RW fix 6)"] = () => HeldKit.Catalog(bladed: b =>
            b["kinds"]!["pommel.polygonal"]!["style"]!["facets"] = new JsonArray(0, 5, 10)),
        ["a chassis row is well formed: no firstPerson"] = () => HeldKit.Catalog(models: m =>
            m["chassis"]!["hafted"]!.AsObject().Remove("firstPerson")),
        ["a trait row sets no rung (D139)"] = () => HeldKit.Catalog(bladed: b =>
            b["traits"]!["precision"]![0]!["rung"] = 3),
        ["a tag owns at most two rows (D139)"] = () => HeldKit.Catalog(bladed: b =>
            b["traits"]!["fast"]!.AsArray().Add(JsonNode.Parse("""{ "slot": "point", "kind": "needle" }"""))),
        ["one law per axis: a tier constant in a chassis row"] = () => HeldKit.Catalog(models: m =>
            m["chassis"]!["bladed"]!["length"] = new JsonArray(1.0, 1.02, 1.04, 1.06)),
        ["one law per axis: a tier block in weapon-models.json"] = () => HeldKit.Catalog(models: m =>
            m["tiers"] = JsonNode.Parse("""{ "length": { "axis": "length", "type": "lerp", "v": [1.0, 1.06] } }""")),
        ["a signature names a slot of its chassis (RW fix 1)"] = () => HeldKit.Catalog(bladed: b =>
            b["classes"]!["sword_1h"]!["signature"] = new JsonArray("head.crowned")),
        ["standard names a non-latent form (RW fix 4)"] = () => HeldKit.Catalog(bladed: b =>
            b["classes"]!["sword_1h"]!["standard"] = "sabre"),
        ["a business end never scales the grip (RW fix 5)"] = () => HeldKit.Catalog(models: m =>
            m["chassis"]!["bladed"]!["businessEnd"]!["slots"]!.AsArray().Add("grip")),
        ["a binding is a call or a kit, never both (RW fix 7)"] = () => HeldKit.Catalog(bladed: b =>
            b["kinds"]!["wrap.plain"]!["bindings"]![0]!["kit"] = "fitting.end"),
        ["GripSpanTwoIsDerived (RW fix 16): spacing moved"] = () => HeldKit.Catalog(bladed: b =>
            b["classes"]!["sword_1h"]!["twoHand"]!["spacing"] = 0.12),
        ["LayerOrderHolds (RW fix 20): a kind seated on a later kind"] = () => HeldKit.Catalog(bladed: b =>
            b["kinds"]!["guard.bar"]!["consumes"] = "face.ricasso"),
        ["LayerOrderHolds (RW fix 20): a binding on an outer layer"] = () => HeldKit.Catalog(bladed: b =>
            b["kinds"]!["blank.taper"]!["bindings"] = JsonNode.Parse("""[ { "m": "roll", "variant": "flat", "at": "ring.pommel.top" } ]""")),
        ["a grammar word holds no separator (RW fix 24)"] = () => HeldKit.Catalog(bladed: b =>
            b["forms"]!["sword"]!["kinds"]!["blank"] = "ta:per"),
        ["a (class, word) pair in one form row (W3)"] = () => HeldKit.Catalog(bladed: b =>
            b["forms"]!["sword"]!["words"] = new JsonArray("sword", "longsword")),
        ["a sign override only on a chassis with bounds (W4)"] = () => HeldKit.Catalog(bladed: b =>
            b["signs"] = JsonNode.Parse("""{ "crescent": { "depth": 1.0 } }""")),
        ["a chassis row has its parts file (RW's answer 5)"] = () => HeldKit.Catalog(models: m =>
            m["chassis"]!["flail"] = m["chassis"]!["board"]!.DeepClone()),
        ["a floor kind is in its slot's ladder (RW fix 2)"] = () => HeldKit.Catalog(bladed: b =>
        {
            b["traits"]!["fast"]![1]!["kind"] = "channel";
        }),
        ["a kind with geometry is seated on a station anchor"] = () => HeldKit.Catalog(bladed: b =>
            b["kinds"]!["pommel.sphere"]!["consumes"] = "ring.grip.bottom"),
        ["a placed anchor is a published one"] = () => HeldKit.Catalog(bladed: b =>
            b["kinds"]!["guard.bar"]!["anchors"]!["point.extra"] = new JsonArray(0, 0, 0)),
        ["a published point has a position"] = () => HeldKit.Catalog(bladed: b =>
            b["kinds"]!["guard.bar"]!["publishes"]!.AsArray().Add("point.extra")),
        ["the over law: a covering kind keeps no profile of its own"] = () => HeldKit.Catalog(bladed: b =>
            b["kinds"]!["sheath.scabbard"]!["parts"]![0]!["prof"] = JsonNode.Parse("[[0, 0.5, 0.5], [1, 0.42, 0.22]]")),
        ["the over law: a covering kind's seat is 0"] = () => HeldKit.Catalog(bladed: b =>
            b["kinds"]!["sheath.scabbard"]!["seat"] = "0.2R"),
        ["the over law: it covers an earlier slot that places a loft"] = () => HeldKit.Catalog(bladed: b =>
            b["kinds"]!["sheath.scabbard"]!["over"]!["slot"] = "pommel"),
        ["the over law: a covering kind seats nothing"] = () => HeldKit.Catalog(
            models: m => m["chassis"]!["bladed"]!["mountOrder"] = new JsonArray("grip", "guard", "blank", "point", "ricasso", "pommel", "edge", "fuller", "sheath", "wrap"),
            bladed: b => b["kinds"]!["wrap.plain"]!["consumes"] = "point.sheath.throat"),
        ["a surface choice is at least two roles"] = () => HeldKit.Catalog(bladed: b =>
            b["classes"]!["sword_1h"]!["surfaces"]!["sheath"] = JsonNode.Parse("""{ "of": ["leather"] }""")),
    };

    /// <summary>
    /// RW's answer 5's other way, the files against the chassis rows: a parts file with no chassis row is refused, and
    /// a parts file that will not load refuses the composed path with ITS warning while the legacy catalog loads (the
    /// strangler's posture: the legacy path never reads these files).
    /// </summary>
    [Fact]
    public void AnOrphanFileAndABrokenFileRefuseOnlyTheGrammar()
    {
        var (orphan, w1) = HeldKit.Catalog(models: m => m["chassis"]!.AsObject().Remove("board"));
        Assert.False(orphan!.GrammarAvailable);
        Assert.Contains("weapon-parts-board.json: no chassis row 'board'", w1);
        var (broken, w2) = HeldKit.Catalog(bladed: b => b["kinds"]!["guard.bar"]!["seat"] = "4mm");
        Assert.Null(broken!.Parts);
        Assert.Contains("seat", w2);
        Assert.True(broken.Families.ContainsKey("sword_1h"));
        Assert.Empty(broken.Notices);
    }

    /// <summary>
    /// H4b: the held joints' shared contact-shade strength row (<c>weapon-parts-shared.json</c> <c>jointShade</c>,
    /// <see cref="HeldJointShade"/>) is ONE object (never a per-word table), shared-file-only, strict, and bounded
    /// [1.0, 4.0] (<see cref="WeaponPartsConfig.ParseFile"/>); absent, <see cref="WeaponPartsConfig.JointShadeStrength"/>
    /// reads 1.0, the floor (today's bytes, so an older shared file with no row composes unchanged).
    /// </summary>
    [Theory]
    [InlineData("jointShade is shared-file-only (H4b)", "declares jointShade")]
    [InlineData("jointShade is strict: an unknown key", "unknown key inside a row")]
    [InlineData("jointShade.strength is required", "missing (a row must be complete)")]
    [InlineData("jointShade.strength below the 1.0 floor", "is not in [1.0, 4.0]")]
    [InlineData("jointShade.strength above the 4.0 ceiling", "is not in [1.0, 4.0]")]
    public void JointShadeIsRedOnItsFixture(string law, string cause)
    {
        var (cat, warning) = JointShadeMutations[law]();
        Assert.False(cat?.GrammarAvailable ?? false, $"{law}: the fixture loaded");
        Assert.True(warning?.Contains(cause, StringComparison.Ordinal) == true, $"{law}: the refusal does not name '{cause}':\n{warning}");
    }

    private static readonly Dictionary<string, Func<(WeaponModelsCatalog?, string?)>> JointShadeMutations = new()
    {
        ["jointShade is shared-file-only (H4b)"] = () => HeldKit.Catalog(bladed: b =>
            b["jointShade"] = JsonNode.Parse("""{ "strength": 1.2 }""")),
        ["jointShade is strict: an unknown key"] = () => HeldKit.Catalog(shared: s =>
            s["jointShade"]!["speed"] = 1.0),
        ["jointShade.strength is required"] = () => HeldKit.Catalog(shared: s =>
            s["jointShade"]!.AsObject().Remove("strength")),
        ["jointShade.strength below the 1.0 floor"] = () => HeldKit.Catalog(shared: s =>
            s["jointShade"]!["strength"] = 0.9),
        ["jointShade.strength above the 4.0 ceiling"] = () => HeldKit.Catalog(shared: s =>
            s["jointShade"]!["strength"] = 4.1),
    };

    /// <summary>The live side of H4b: the shipped row parses into <see cref="WeaponPartsConfig.JointShadeStrength"/>
    /// (above 1.0, so V actually strengthens), and a shared file with no row at all (a mutation clearing it) falls
    /// back to the floor, 1.0 -- byte-equal to before H4b (the property's own doc).</summary>
    [Fact]
    public void JointShadeStrengthReadsTheShippedRowAndFallsBackToTheFloor()
    {
        var shipped = HeldKit.Weapons.Value;
        Assert.True(shipped.Parts!.JointShadeStrength > 1.0, "the shipped row strengthens V (H4b's done-when)");
        var (cleared, warning) = HeldKit.Catalog(shared: s => s.Remove("jointShade"));
        Assert.True(cleared?.GrammarAvailable ?? false, warning);
        Assert.Equal(1.0, cleared!.Parts!.JointShadeStrength);
    }

    /// <summary>The library half of T77 (RW fix 7; EveryHeldSurfaceClassHasAFinishRow): a binding naming a module or a
    /// variant the library has not, a kit that is not one, and a palette material whose shading class has no finish row
    /// (the spec's "crystal staff with no crystal finish row").</summary>
    [Fact]
    public void TheLibraryLintIsRedOnItsFixtures()
    {
        var d = HeldKit.Details.Value;
        var (variant, _) = HeldKit.Catalog(bladed: b => b["kinds"]!["edge.bevel"]!["bindings"]![0]!["variant"] = "bevel3");
        Assert.Contains(HeldGrammar.LintLibrary(HeldKit.WithoutLints(variant!), d, null), x => x.Contains("'bevel3' is not a variant of w.bevel"));
        var (kit, _) = HeldKit.Catalog(bladed: b => b["kinds"]!["sheath.scabbard"]!["bindings"]![0]!["kit"] = "fitting.nowhere");
        Assert.Contains(HeldGrammar.LintLibrary(HeldKit.WithoutLints(kit!), d, null), x => x.Contains("'fitting.nowhere' is not a library trim kit"));
        var paletteText = File.ReadAllText(LookConfigTests.ShippedPath(MaterialPaletteConfig.FileName));
        var palette = MaterialPaletteConfig.Parse(paletteText.Replace("\"mat\": \"crystal\"", "\"mat\": \"velvet\""));
        Assert.Contains(HeldGrammar.LintLibrary(HeldKit.Weapons.Value, d, palette), x => x.Contains("EveryHeldSurfaceClassHasAFinishRow"));
    }

    /// <summary>ParseSeat (spec 3.9.6): tiles, or a fraction of the part's radius, depth or length; nothing else.</summary>
    [Fact]
    public void ASeatIsTilesOrAFractionOfRDOrL()
    {
        Assert.Equal(new HeldGrammar.HeldSeat(0.004, null), HeldGrammar.ParseSeat(JsonValue.Create(0.004), out _));
        Assert.Equal(new HeldGrammar.HeldSeat(0.2, "R"), HeldGrammar.ParseSeat(JsonValue.Create("0.2R"), out _));
        Assert.Equal(new HeldGrammar.HeldSeat(0.6, "L"), HeldGrammar.ParseSeat(JsonValue.Create("0.6L"), out _));
        foreach (var bad in new JsonNode?[] { JsonValue.Create(-0.001), JsonValue.Create("0.2X"), JsonValue.Create("R"), JsonValue.Create("4mm"), new JsonArray(), null })
        {
            Assert.Null(HeldGrammar.ParseSeat(bad, out var err));
            Assert.NotNull(err);
        }
    }
}
