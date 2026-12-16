using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// T54's shared half (people spec 3.7, 3.7.10, 11.4.1; T-D1, T-D7, the one-law and namespace lints; F2a), the shared
/// library's typed values (<c>GearDetailsDefaultsEqualTheFile</c>), and TierQuality, FinishRow and IdiomResolver typed
/// for every row, class and tier. The armor rows of T54 are AR1a's (<c>GearDetailsArmorTests</c>) and the held rows WE1's
/// (<c>WeaponPartsConfigTests</c>): each task owns its own file (RV4-R26).
///
/// gear-details.json is STRICT, with no built-in copy (spec 3.8.19.1; CBS D20: a second copy of a table is the
/// failure, not the fallback). So <c>GearDetailsDefaultsEqualTheFile</c> holds the shipped file to the numbers spec
/// 3.7.10 prints, TYPED HERE: an edit of the file that moves a number turns it red, and so does a loader that reads one
/// wrong. Thresholds and expected values are typed in the tests, never read from config (spec 11's rule).
///
/// The mutations that turn each red (each fixture below is one, and must be refused by name):
/// - <see cref="EachLintIsRedOnItsFixture"/>: one fixture per law; delete the lint and its row passes when it must not;
/// - delete a shared variant row and the kit that names it is refused (T92's load half);
/// - change any typed number in gear-details.json: <see cref="GearDetailsDefaultsEqualTheFile"/> goes red;
/// - add, drop or rename a shared module, tier, kit or variant word, with or without the extensions' rows loaded beside
///   it: <see cref="GearDetailsDefaultsEqualTheFile"/> goes red (FW2: it reads the shared rows by owner);
/// - file a track row as shared or a shared row as a track's, let an extension drop or rename a shared row or drop,
///   rename or reorder a shared module's own variant words, or carry an idiom, a tag row or held budgets from the wrong
///   file: <see cref="TheShippedLibraryLoadsWithZeroNotices"/> goes red whatever the extensions hold (FW2);
/// - break TierQuality's lerp or the gated progress: <see cref="TierQualityIsTypedForEveryRowAndTier"/> goes red;
/// - key FinishRow by anything but (class, tier): <see cref="FinishRowIsTypedForEveryClassAndTier"/> goes red;
/// - let the one-law scan read a module's size range as a tier ladder, or skip more than the module schema's sizes:
///   <see cref="AModuleSizeRangeIsNotASecondTierConstant"/> goes red;
/// - parse a gear file lazily anywhere (the library's root or the cross-file scan), so a duplicate key throws on its
///   first read: <see cref="ADuplicateKeyIsAnUnparseableFileNeverAThrow"/> goes red.
/// </summary>
public class GearDetailsConfigTests
{
    private static string Root => LookConfigTests.Root;

    private static string ShippedText(string file) => File.ReadAllText(LookConfigTests.ShippedPath(file));

    private static JsonObject Shipped(string file) => JsonNode.Parse(ShippedText(file))!.AsObject();

    /// <summary>
    /// The surface families the engine packs (SurfaceChart.SubClasses, RF's fix 1), TYPED for the Core tests because Core
    /// cannot see the engine file. The game's own load passes the real list (PeopleConfigs.Load), and the Visual suite's
    /// PeopleConfigsTests holds the shipped tree to zero notices through it; this copy is a fixture input only.
    /// </summary>
    private static readonly string[] Families12 =
        ["metal", "mail", "leather", "cloth", "quilted", "wool", "fur", "wood", "horn", "crystal", "bare", "skin"];

    private static readonly Lazy<DetailLintContext> Lint = new(() => DetailLintContext.FromRoot(Root, Families12));

    private static readonly Lazy<GearDetailsConfig> Cfg = new(() =>
        GearDetailsConfig.Load(Root, Families12).Config ?? throw new InvalidOperationException("the shipped library did not load"));

    /// <summary>Parses the three files, each the shipped one unless a mutation of it (or its replacement) is given.</summary>
    private static (GearDetailsConfig? Config, string? Warning, IReadOnlyList<string> Notices) With(
        Action<JsonObject>? shared = null, Action<JsonObject>? armor = null, Action<JsonObject>? weapons = null,
        string? armorText = null, string? weaponsText = null, DetailLintContext? lint = null)
    {
        string Edit(string file, Action<JsonObject>? edit)
        {
            var o = Shipped(file);
            edit?.Invoke(o);
            return o.ToJsonString();
        }
        return GearDetailsConfig.Parse(Edit(GearDetailsConfig.FileName, shared),
                                       armorText ?? Edit(GearDetailsConfig.ArmorFileName, armor),
                                       weaponsText ?? Edit(GearDetailsConfig.WeaponsFileName, weapons), lint ?? Lint.Value);
    }

    private static JsonObject J(string json) => JsonNode.Parse(json)!.AsObject();

    private static JsonObject Module(JsonObject file, string id) => file["modules"]![id]!.AsObject();

    private static JsonArray KitCalls(JsonObject file, string kit) => file["trimKits"]![kit]!["calls"]!.AsArray();

    // ---- the shipped library ------------------------------------------------------------------------------------

    [Fact]
    public void TheShippedLibraryLoadsWithZeroNotices()
    {
        foreach (var families in new IReadOnlyList<string>?[] { null, Families12 })
        {
            var (cfg, warning, notices) = GearDetailsConfig.Load(Root, families);
            Assert.NotNull(cfg);
            Assert.Null(warning);
            Assert.Empty(notices);
            Assert.Empty(cfg!.Notices);
        }
        Assert.Empty(GearDetailsConfig.LintGearFiles(Root));
        // FW2 (requests AR1a-1 and WE1-1). F2a shipped the two extensions valid and EMPTY and pinned the emptiness here, so
        // AR1a's first armor row and WE1's first held row turned this case red although the library loaded them with zero
        // notices. What it holds on the shipped tree is OWNERSHIP, never emptiness, so it stays true whatever the tracks
        // have written: every row sits in the file its namespace names, and each extension only ADDS rows to the one
        // library, never moves a shared one. The shared rows' own numbers and words are GearDetailsDefaultsEqualTheFile's;
        // each extension's rows are typed by their owner (AR1a's GearDetailsArmorTests, WE1's WeaponPartsConfigTests).
        var cfgShipped = Cfg.Value;
        // The namespace law (spec 3.7.10), typed: a loader that files a track row as shared, or a shared row as a
        // track's, is red here even when every file is clean.
        Assert.All(cfgShipped.Modules.Values, m => Assert.Equal(OwnerOfId(m.Id), m.Owner));
        Assert.All(cfgShipped.Tiers.Values, t => Assert.Equal(OwnerOfId(t.Id), t.Owner));
        Assert.All(cfgShipped.TrimKits.Values, k => Assert.Equal(OwnerOfId(k.Id), k.Owner));
        // Withhold an extension (its rows replaced by none) and exactly its own rows leave, its prefixed variant words on
        // the shared modules with them; withhold both and what remains is the shared file alone. Two loads of the same
        // files are compared, so nothing here is read from config as an expected value (spec 11's rule): the shared
        // rows that remain are typed in GearDetailsDefaultsEqualTheFile.
        var sharedOnly = Clean(With(armorText: NoRows, weaponsText: NoRows));
        var noArmor = Clean(With(armorText: NoRows));
        var noHeld = Clean(With(weaponsText: NoRows));
        AssertOnlyAdds(cfgShipped, sharedOnly, GearGrammar.ModuleOwner.Armor, GearGrammar.ModuleOwner.Held);
        AssertOnlyAdds(cfgShipped, noArmor, GearGrammar.ModuleOwner.Armor);
        AssertOnlyAdds(cfgShipped, noHeld, GearGrammar.ModuleOwner.Held);
        // Idioms and tag rows are the armor file's alone, the held budgets the held file's alone (spec 3.8.19.3, 3.9.12.4;
        // the loader refuses either block in any other file, idiomInWeapons below): without the armor file there is no
        // idiom and no tag row, without the held file no budget, and withholding the other file moves neither.
        Assert.Empty(sharedOnly.Idioms);
        Assert.Empty(sharedOnly.TagDetails);
        Assert.Null(sharedOnly.HeldBudgets);
        Assert.Empty(noArmor.Idioms);
        Assert.Empty(noArmor.TagDetails);
        Assert.Equal(cfgShipped.HeldBudgets, noArmor.HeldBudgets);
        Assert.Null(noHeld.HeldBudgets);
        Assert.Equal(cfgShipped.Idioms.Keys.OrderBy(k => k, StringComparer.Ordinal), noHeld.Idioms.Keys.OrderBy(k => k, StringComparer.Ordinal));
        static string TagText(TagDetailRow t) => $"{t.Match} {t.Type} {t.Host} {t.Call?.Module}:{t.Call?.Variant} {t.Param} {t.Add}";
        Assert.Equal(cfgShipped.TagDetails.Select(TagText), noHeld.TagDetails.Select(TagText));
        foreach (var f in new[] { GearDetailsConfig.ArmorFileName, GearDetailsConfig.WeaponsFileName })
            Assert.True(File.Exists(LookConfigTests.ShippedPath(f)), f);
    }

    /// <summary>FW2: an extension carrying the four blocks both extensions may carry, each empty: a withheld file's
    /// stand-in. Parsed beside either file it must give zero notices (<see cref="Clean"/>).</summary>
    private const string NoRows = """{ "modules": {}, "moduleVariants": {}, "tiers": {}, "trimKits": {} }""";

    /// <summary>FW2: the namespace law of spec 3.7.10, typed here rather than read from GearGrammar's prefixes, so a moved
    /// prefix is red: "a." is the armor file's, "w." the held file's, an id with neither the shared file's.</summary>
    private static GearGrammar.ModuleOwner OwnerOfId(string id)
        => id.StartsWith("a.", StringComparison.Ordinal) ? GearGrammar.ModuleOwner.Armor
         : id.StartsWith("w.", StringComparison.Ordinal) ? GearGrammar.ModuleOwner.Held
         : GearGrammar.ModuleOwner.Shared;

    /// <summary>FW2: the ids the loader filed as SHARED, sorted: the rows GearDetailsDefaultsEqualTheFile types. Read by
    /// the row's owner, not its prefix, so a track row the loader files as shared is in the list (red), and a shared row
    /// it files as a track's leaves it (red).</summary>
    private static string[] SharedIds(IEnumerable<(string Id, GearGrammar.ModuleOwner Owner)> rows)
        => rows.Where(r => r.Owner == GearGrammar.ModuleOwner.Shared).Select(r => r.Id).OrderBy(x => x, StringComparer.Ordinal).ToArray();

    /// <summary>FW2: a library that loaded with no warning and no notice, or the reason it did not.</summary>
    private static GearDetailsConfig Clean((GearDetailsConfig? Config, string? Warning, IReadOnlyList<string> Notices) parsed)
    {
        Assert.Null(parsed.Warning);
        Assert.Empty(parsed.Notices);
        return parsed.Config!;
    }

    /// <summary>
    /// FW2: <paramref name="without"/> is the shipped library with the <paramref name="withheld"/> owners' files replaced
    /// by <see cref="NoRows"/>. Every module, tier and kit id it keeps is the shipped library's minus exactly the withheld
    /// owners' rows, and every module it keeps carries the shipped variant words minus exactly the withheld owners'
    /// prefixed words, in the shipped order (D182: an extension adds a prefixed word to a shared module and never
    /// redefines one). A loader that let an extension drop or rename a shared row, or drop, rename or reorder a shared
    /// module's own words, is red here.
    /// </summary>
    private static void AssertOnlyAdds(GearDetailsConfig shipped, GearDetailsConfig without, params GearGrammar.ModuleOwner[] withheld)
    {
        bool Kept(GearGrammar.ModuleOwner o) => Array.IndexOf(withheld, o) < 0;
        static string[] Sorted(IEnumerable<string> ids) => ids.OrderBy(x => x, StringComparer.Ordinal).ToArray();
        Assert.Equal(Sorted(shipped.Modules.Values.Where(m => Kept(m.Owner)).Select(m => m.Id)), Sorted(without.Modules.Keys));
        Assert.Equal(Sorted(shipped.Tiers.Values.Where(t => Kept(t.Owner)).Select(t => t.Id)), Sorted(without.Tiers.Keys));
        Assert.Equal(Sorted(shipped.TrimKits.Values.Where(k => Kept(k.Owner)).Select(k => k.Id)), Sorted(without.TrimKits.Keys));
        foreach (var m in without.Modules.Values)
            Assert.Equal(shipped.Modules[m.Id].VariantWords.Where(w => Kept(OwnerOfId(w))), m.VariantWords);
    }

    /// <summary>
    /// Spec 3.7.10, typed: every block of the shipped gear-details.json read back as the numbers and words the spec
    /// prints. There is no built-in copy to compare against (strict posture, D54/CBS D20); the spec's table, typed here,
    /// is the second side, so neither the file nor the loader can drift from it unseen.
    /// FW2 (requests AR1a-1, WE1-1): it types the SHARED rows. The tier, module and kit lists are the rows the loader
    /// filed as shared, and a shared module's variant words are its own (the unprefixed ones), because the extensions
    /// add prefixed rows and words that their owners type (AR1a, WE1); every shared assertion is kept whole.
    /// </summary>
    [Fact]
    public void GearDetailsDefaultsEqualTheFile()
    {
        var c = Cfg.Value;
        Assert.Equal(1, c.DetailVersion);
        Assert.Equal(new DepthThresholds(2.0, 1.5, 3.0, 6.0, 0.032), c.Depths);

        // The one tier table (spec 3.7.8): each row's axis, type and numbers, words or gate.
        var tiers = new (string Id, string Axis, string Type, double[]? Numbers, string[]? Words, int? From)[]
        {
            ("bevel", "sharpness", "lerp", [0.45, 0.15], null, null),
            ("cornerE", "sharpness", "lerp", [2.6, 3.8], null, null),
            ("tipRatio.crest", "sharpness", "lerp", [1.0, 2.0], null, null),
            ("edgeHighlight", "sharpness", "gated", null, null, 2),
            ("jitter", "precision", "lerp", [0.12, 0.0], null, null),
            ("density", "density", "lerp", [1.0, 2.5], null, null),
            ("length", "length", "lerp", [1.00, 1.06], null, null),
            ("ornament", "ornament", "rung", null, ["none", "border", "band", "field"], null),
            ("inkBright", "ornament", "gated", null, null, 4),
            ("thread", "elaboration", "gated", null, null, 3),
            ("rowEdge", "elaboration", "gated", null, null, 3),
            ("eyelets", "elaboration", "gated", null, null, 4),
            ("buckle", "elaboration", "rung", null, ["square", "D", "double", "oval"], null),
            ("stamp", "ornament", "rung", null, ["line", "ring", "frame", "brightcut"], null),
        };
        // FW2: the SHARED rows, by the loader's owner (the held file adds w. rows of the sharpness axis, WE1's to type);
        // a shared row added, dropped or filed as a track's is still red here.
        Assert.Equal(tiers.Select(t => t.Id).OrderBy(x => x, StringComparer.Ordinal), SharedIds(c.Tiers.Values.Select(t => (t.Id, t.Owner))));
        foreach (var t in tiers)
        {
            var row = c.Tiers[t.Id];
            Assert.Equal((t.Axis, t.Type, t.From), (row.Axis, GearGrammar.TierRowTypes[(int)row.Type], row.From));
            Assert.Equal(t.Numbers, row.Numbers?.ToArray());
            Assert.Equal(t.Words, row.Words?.ToArray());
            Assert.Equal(GearGrammar.ModuleOwner.Shared, row.Owner);
        }
        var eh = c.Tiers["edgeHighlight"].Quantities;
        Assert.Equal(new[] { "value", "width", "widthHeld" }, eh.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(new[] { 0.004, 0.002 }, eh["width"]);
        Assert.Equal(new[] { 0.006, 0.003 }, eh["widthHeld"]);
        Assert.Equal(new[] { 1.10, 1.30 }, eh["value"]);

        // Q3: the finish rows (D121), as FW1 re-typed them (the joint window's item 3: polish holds or lifts value with
        // tier, measured one cylinder at a time from four views; FinishRow's doc and FW1's records hold the numbers), the
        // dielectrics gaining specular without a roughness that would darken them (matte keeps 0.92: cloth does not
        // polish). FW3b (the owner's CP1 answer "polished-metal-sky": real metal plus a ground reflection): metal is real
        // metal again and RISES with polish, 0.85 to 1.00, since the people shaders now give a metal the sunlit ground to
        // mirror below the horizon (material-palette.json groundReflection), so a polished plate no longer turns into a
        // dark mirror of the grey lower sky (PeopleLab's gear sheet measures it rising in all four views).
        var finish = new (string Class, float[] Raw, float[] Polished)[]
        {
            ("metal", [0.58f, 0.40f, 0.85f], [0.24f, 0.64f, 1.00f]),
            ("vinyl", [0.72f, 0.28f, 0.00f], [0.55f, 0.50f, 0.00f]),
            ("matte", [0.92f, 0.15f, 0.00f], [0.92f, 0.26f, 0.00f]),
            ("gloss", [0.40f, 0.50f, 0.00f], [0.30f, 0.70f, 0.00f]),
            ("crystal", [0.20f, 0.65f, 0.00f], [0.10f, 0.75f, 0.00f]),
        };
        Assert.Equal(finish.Length, c.Finish.Count);
        foreach (var f in finish)
            Assert.Equal(new FinishClassRow(f.Class, new FinishTriple(f.Raw[0], f.Raw[1], f.Raw[2]),
                                            new FinishTriple(f.Polished[0], f.Polished[1], f.Polished[2])), c.Finish[f.Class]);
        // FW1 (item 4): the one family row, mail's own response (spec 5.12.7: roughness 0.45, metal 0.85 at every tier; its
        // specular rises with tier as the class row's does), which B2 reads mail apart from plate by.
        Assert.Equal(new[] { new FinishFamilyRow("mail", new FinishTriple(0.45f, 0.40f, 0.85f), new FinishTriple(0.45f, 0.64f, 0.85f)) },
                     c.FinishByFamily.Values.ToArray());

        // The seven ink roles (spec 3.7.4): six factors, ink.edge read from the edge highlight's value, the bright cap.
        Assert.Equal(new Dictionary<string, double>
        {
            ["ink.dark"] = 0.55, ["ink.mid"] = 0.60, ["ink.low"] = 0.80, ["ink.channel"] = 0.88, ["ink.lift"] = 1.15, ["ink.bright"] = 1.25,
        }.OrderBy(kv => kv.Key, StringComparer.Ordinal), c.InkRoles.Factors.OrderBy(kv => kv.Key, StringComparer.Ordinal));
        Assert.Equal("edgeHighlight", c.InkRoles.EdgeRow);
        Assert.Equal(0.45, c.InkRoles.BrightLumaCap);
        Assert.Equal(new[] { "ink.bright", "ink.edge" }, c.InkRoles.BrightRoles);

        // byMaterial: every palette key once (review 2, RV4R2-8), each to its family.
        var byMaterial = new Dictionary<string, string>
        {
            ["copper"] = "metal", ["bronze"] = "metal", ["iron"] = "metal", ["steel"] = "metal", ["mithril"] = "metal", ["adamantine"] = "metal",
            ["leather"] = "leather", ["hide"] = "leather", ["chitin"] = "horn", ["bone"] = "horn", ["crystal"] = "crystal",
            ["cloth"] = "cloth", ["cloth_padded"] = "quilted", ["wood_light"] = "wood", ["wood_dark"] = "wood", ["bamboo"] = "wood",
            ["unknown"] = "bare",
        };
        Assert.Equal(byMaterial.OrderBy(kv => kv.Key, StringComparer.Ordinal), c.ByMaterial.OrderBy(kv => kv.Key, StringComparer.Ordinal));
        var palette = MaterialPaletteConfig.Load(Root).Config;
        Assert.Equal(palette.Materials.Keys.OrderBy(k => k, StringComparer.Ordinal), c.ByMaterial.Keys.OrderBy(k => k, StringComparer.Ordinal));

        // Q3's one substitutive row, per family.
        var surfaces = new Dictionary<string, string[]>
        {
            // H6 (request H6-1): T4 metal stays metal.brushed, the finest grain; a T4 reads by finish and effects, and a
            // bare plain field at the top rung would read as LESS worked than T3.
            ["metal"] = ["metal.planished", "metal.ground", "metal.brushed", "metal.brushed"],
            ["mail"] = ["mail.butted", "mail.riveted", "mail.riveted", "mail.riveted"],
            ["leather"] = ["leather.grain", "leather.grain", "leather.grain", "leather.grain"],
            ["cloth"] = ["cloth.plain", "cloth.plain", "cloth.twill", "cloth.twill"],
            ["quilted"] = ["quilt.channel", "quilt.diamond", "quilt.diamond", "quilt.diamond"],
            ["wool"] = ["wool.felt", "wool.felt", "wool.felt", "wool.felt"],
            ["fur"] = ["fur.strand", "fur.strand", "fur.strand", "fur.strand"],
            ["wood"] = ["wood.grain", "wood.grain", "wood.grain", "wood.grain"],
            ["horn"] = ["plain", "plain", "plain", "plain"],
            ["crystal"] = ["plain", "plain", "plain", "plain"],
            ["bare"] = ["plain", "plain", "plain", "plain"],
        };
        Assert.Equal(surfaces.Keys.OrderBy(k => k, StringComparer.Ordinal), c.Surfaces.Keys.OrderBy(k => k, StringComparer.Ordinal));
        foreach (var (fam, ladder) in surfaces) Assert.Equal(ladder, c.Surfaces[fam]);

        // The 17 field patterns (spec 3.7.6), the atlas flags equal to the atlas's own layers.
        var patterns = new (string Id, bool Atlas, double Period, double Contrast, double? Aniso)[]
        {
            ("plain", false, 0, 0, null), ("mail.riveted", true, 0.020, 0.45, null), ("mail.butted", true, 0.020, 0.45, null),
            ("mail.scale", true, 0.024, 0.40, null), ("mail.lamellar", true, 0.030, 0.35, null),
            ("quilt.channel", false, 0.060, 0.25, null), ("quilt.diamond", false, 0.060, 0.25, null),
            ("leather.grain", true, 0.012, 0.10, null), ("cloth.plain", true, 0.010, 0.08, null),
            ("cloth.twill", true, 0.008, 0.08, 0.3), ("wool.felt", true, 0.010, 0.06, null), ("fur.strand", true, 0.008, 0.20, 0.4),
            ("metal.planished", true, 0.030, 0.12, null), ("metal.ground", true, 0.010, 0.06, 0.5),
            ("metal.brushed", true, 0.006, 0.03, 0.5), ("wood.grain", true, 0.020, 0.12, 0.3), ("stitch.row", false, 0.012, 0.45, null),
        };
        Assert.Equal(patterns.Length, c.Patterns.Count);
        foreach (var p in patterns) Assert.Equal(new PatternRow(p.Id, p.Atlas, p.Period, p.Contrast, p.Aniso), c.Patterns[p.Id]);
        Assert.Equal(GearGrammar.FieldPatterns.OrderBy(x => x, StringComparer.Ordinal), c.Patterns.Keys.OrderBy(x => x, StringComparer.Ordinal));
        Assert.Equal(GearGrammar.Motifs, c.Motifs);

        // The ten shared modules in the one schema (D173): bind, ladder, axes, variant words in file order, both size
        // blocks' keys, budget, role. Rivet, roll and strap stand relief at lodH and carry a worn reliefMax: the owner's
        // DATED STOP-GAP of 2026-11-28 (QUESTIONS 10 (b), review2 N-S2-24 (3)) until W11 makes film draw, when both go.
        var modules = new (string Id, string Bind, string Ladder, string Axes, string Variants, string Worn, string Held, int[] Budget, string Role)[]
        {
            ("rivet", "edge seam point path face", "relief relief film tint none", "density precision sharpness",
             "dome flat pyramid point rosette eyelet breath stud boss", "pitch1 rOverPitch inset reliefMin reliefMax", "R reliefMin pitch1", [65, 0, 0, 96], "trim"),
            ("roll", "edge ring", "relief relief film tint none", "sharpness", "round flat roped double",
             "d proudMin stationPlan stationTurnDeg reliefMax", "d proudMin", [11, 0, 0, 10], "trim"),
            ("ridge", "face point seam path", "relief relief relief tint none", "density sharpness", "medial flute comb meridian",
             "fluteHeight combHeight pitch1", "proud", [160, 0, 0, 24], "body"),
            ("edgeProfile", "edge", "byDepth byDepth byDepth byDepth byDepth", "sharpness",
             "scallop cusp dag vandyke crenel undulate pinked", "shellPitchMin panelPitch taper silDepthMin", "silDepthMin", [252, 132, 132, 4], "body"),
            ("engrave", "edge ring seam face point path", "ink ink ink none none", "ornament density", "border band field radial",
             "borderPeriod fieldPeriod line inset roughAdd", "line period inset roughAdd", [0, 0, 0, 0], "ink.dark"),
            ("inlay", "face point", "relief ink ink none none", "ornament", "niello bright", "", "wire", [0, 0, 0, 0], "ink.dark"),
            ("strap", "seam ring point path", "relief relief film tint none", "elaboration",
             "strap buckle.square buckle.D buckle.double buckle.oval chape keeper", "width thick holePitch reliefMax", "width thick", [51, 0, 0, 8], "leather"),
            ("stitch", "edge seam path", "ink ink ink none none", "sharpness precision", "row quilt", "dash inset", "dash inset", [0, 0, 0, 0], "ink.dark"),
            // FW3a: the crest reads precision too (its repeated copies jitter by the precision row at T1, exact at T4, as
            // a rivet row does), and both size blocks carry the copies' spacing in copy footprints.
            ("crest", "point edge path", "sil sil sil sil sil", "sharpness precision",
             "comb point finial.bead finial.scroll finial.acorn haute plume horn gadling spur cheekplate nasal liripipe wing",
             "rootIn repeatPitch1 sizeOfHost", "rootIn beadR silLod1Min repeatPitch1", [101, 47, 47, 12], "body"),
            ("setting", "point", "relief film film none none", "elaboration", "bezel cabochon", "", "rMin", [52, 0, 0, 4], "trim"),
        };
        // FW2: the ten SHARED modules by the loader's owner (the a. and w. modules are AR1a's and WE1's to type), and each
        // one's OWN variant words: an extension appends only prefixed words to a shared module (D182, the
        // moduleVariantsUnprefixed lint), and TheShippedLibraryLoadsWithZeroNotices holds those to their files.
        Assert.Equal(modules.Select(m => m.Id).OrderBy(x => x, StringComparer.Ordinal), SharedIds(c.Modules.Values.Select(m => (m.Id, m.Owner))));
        foreach (var m in modules)
        {
            var row = c.Modules[m.Id];
            Assert.Equal(m.Bind, string.Join(' ', row.Bind.Select(GearGrammar.Word)));
            Assert.Equal(m.Ladder, string.Join(' ', new[] { row.Depth.V, row.Depth.LodH, row.Depth.Lod0, row.Depth.Lod1, row.Depth.Lod2 }.Select(x => string.Join('+', x))));
            Assert.Equal(m.Axes, string.Join(' ', row.Axes));
            Assert.Equal(m.Variants, string.Join(' ', row.VariantWords.Where(w => OwnerOfId(w) == GearGrammar.ModuleOwner.Shared)));
            Assert.Equal(m.Worn, string.Join(' ', row.Worn!.Select(kv => kv.Key)));
            Assert.Equal(m.Held, string.Join(' ', row.Held!.Select(kv => kv.Key)));
            Assert.Equal(new ModuleBudget(m.Budget[0], m.Budget[1], m.Budget[2], m.Budget[3]) { Held = HeldBudgets[m.Id], RepeatCap = RepeatCaps.GetValueOrDefault(m.Id) }, row.Budget);
            Assert.Equal(m.Role, row.Role);
            Assert.Equal(GearGrammar.ModuleOwner.Shared, row.Owner);
            Assert.DoesNotContain(row.VariantWords, w => w.StartsWith('_'));
        }
        // A few numbers the builders read, typed (one per block form): a revolve profile, a periodic profile, a part.
        // The text is the file's own literal (System.Text.Json keeps a parsed number's spelling, so "1.0" stays "1.0"):
        // the assertion pins the row as the spec prints it, not a normalized copy.
        Assert.Equal("[[0,1.0],[0.5,0.86],[0.8,0.55],[1,0]]", c.Modules["rivet"].Variants["dome"]["revolve"]!.ToJsonString());
        Assert.Equal(0.060, c.Modules["rivet"].Worn!["pitch1"]!.GetValue<double>());
        // JF (request F2b-1): the held block's own pitch law, in tiles, read through the one density law as the worn
        // pitch1 is - without it a held rim's kit rivets collapse to one instance and T93 is red.
        Assert.Equal(0.20, c.Modules["rivet"].Held!["pitch1"]!.GetValue<double>());
        Assert.Equal("[[0,1],[0.5,0],[1,1]]", c.Modules["edgeProfile"].Variants["vandyke"]["profile"]!.ToJsonString());
        Assert.Equal("tipRatio.crest", c.Modules["crest"].Variants["point"]["lengthBy"]!.GetValue<string>());
        // FW3a (the owner's answer "crest-ring-or-repeat"): the point forms repeat round a closed edge, the edge forms
        // and tabs never; their spacing at T1 is 3 copy footprints in both blocks, read through the one density law.
        Assert.Equal("point finial.bead finial.scroll finial.acorn plume horn gadling spur liripipe",
                     string.Join(' ', c.Modules["crest"].VariantWords.Where(w => c.Modules["crest"].Variants[w]["along"]?.GetValue<string>() == "repeat")));
        Assert.Equal(new[] { "crest" }, c.Modules.Values.Where(m => m.VariantWords.Any(w => m.Variants[w]["along"] is not null)).Select(m => m.Id));
        Assert.Equal(3.0, c.Modules["crest"].Worn!["repeatPitch1"]!.GetValue<double>());
        Assert.Equal(3.0, c.Modules["crest"].Held!["repeatPitch1"]!.GetValue<double>());

        // The four shared trim kits (D173): their material and calls, each "module:variant-or-rung@from[at]".
        static string CallText(ModuleCall k)
            => $"{k.Module}:{k.Variant ?? string.Join("/", k.VariantByTier!.OrderBy(x => x.Key).Select(x => $"{x.Key}={x.Value}"))}@{k.FromTier}" +
               (k.At.Length > 0 ? $"[{k.At}]" : "");
        var kits = new Dictionary<string, (string Material, string Calls)>
        {
            ["edge.metal"] = ("metal", "roll:2=flat/3=round/4=roped@2 engrave:border@3 rivet:dome@3 engrave:border@4"),
            ["edge.metal.lower"] = ("metal", "roll:2=flat/3=round/4=roped@2 rivet:dome@3[point.end.*] engrave:border@4"),
            ["edge.leather"] = ("leather", "roll:flat@2 stitch:row@2 rivet:3=flat/4=rosette@3 engrave:border@4"),
            ["fitting.end"] = ("metal", "roll:2=round/3=round/4=roped@2 engrave:band@3 engrave:band@4"),
        };
        // FW2: the four SHARED kits by the loader's owner (the armor file's a.edge.* kits are AR1a's to type).
        Assert.Equal(kits.Keys.OrderBy(k => k, StringComparer.Ordinal), SharedIds(c.TrimKits.Values.Select(k => (k.Id, k.Owner))));
        foreach (var (id, (material, calls)) in kits)
            Assert.Equal((material, calls), (c.TrimKits[id].Material, string.Join(' ', c.TrimKits[id].Calls.Select(CallText))));

        Assert.Equal(new[] { new GlyphReserve("chest", 0.62, 0.74, -40, 40), new GlyphReserve("forearm", 0.60, 0.80, 60, 120) },
                     c.KeepOuts.GlyphReserves);
        Assert.Equal(0.010, c.KeepOuts.FeaturePad);
        // FW1: the sharp-rim angle (item 1; the crease emitter's 35). The INK table: FW1's 64 records (review-2 note N16),
        // raised to 252 by FW5 (note N19: a layered heavy T4 figure wants about 171 records).
        Assert.Equal(new DetailLevels(6, 2, 4, 8, 7, 0.5) { SharpDeg = 35 }, c.Levels);
        Assert.Equal(new DetailBudgets(2, 252), c.Budgets);
        Assert.Equal(InkRegions.MaxRecords, c.Budgets.InkRegionsPerLook);
    }

    /// <summary>FW1 (JF's flag 8): every shared module's held budget per unit [V, LOD0, LOD1, LOD2], typed from
    /// DetailBuilderTests.MeasuresTheSharedBudgets on the held shield host (the median variant per unit, rounded up; FW1's
    /// sweeps/budgets_measured_held.log). A held rivet meshes only at V (at LOD0 a held rivet is under the cell and reads
    /// as INK); a held ridge flute is eleven times a worn one's count; engrave and stitch are INK at every level.</summary>
    private static readonly Dictionary<string, HeldModuleBudget> HeldBudgets = new(StringComparer.Ordinal)
    {
        ["rivet"] = new(65, 0, 0, 0), ["roll"] = new(3, 3, 0, 0), ["ridge"] = new(1812, 856, 0, 0),
        ["edgeProfile"] = new(420, 252, 132, 132), ["engrave"] = new(0, 0, 0, 0), ["inlay"] = new(51, 0, 0, 0),
        ["strap"] = new(51, 51, 0, 0), ["stitch"] = new(0, 0, 0, 0), ["crest"] = new(401, 401, 185, 117), ["setting"] = new(52, 52, 0, 0),
    };

    /// <summary>FW3a: the allowance of repeated copies per look (budget.repeatCap), on the one module whose variants
    /// repeat; reported against, never a cap that drops a copy (the owner's rule 1, 2026-10-16).</summary>
    private static readonly Dictionary<string, int?> RepeatCaps = new(StringComparer.Ordinal) { ["crest"] = 96 };

    // ---- the tier law, typed -------------------------------------------------------------------------------------

    /// <summary>Spec 3.7.8's table, row by row and tier by tier (the "fancy knife"): every numeric row, every gated
    /// quantity, every word rung and every gate, plus the density law's two readings.</summary>
    [Fact]
    public void TierQualityIsTypedForEveryRowAndTier()
    {
        var c = Cfg.Value;
        const double eps = 1e-12;
        var numbers = new (string Row, double[] AtTier)[]
        {
            ("bevel", [0.45, 0.35, 0.25, 0.15]),
            ("cornerE", [2.6, 3.0, 3.4, 3.8]),
            ("tipRatio.crest", [1.0, 4.0 / 3.0, 5.0 / 3.0, 2.0]),
            ("jitter", [0.12, 0.08, 0.04, 0.0]),
            ("density", [1.0, 1.5, 2.0, 2.5]),
            ("length", [1.00, 1.02, 1.04, 1.06]),
        };
        foreach (var (row, at) in numbers)
            for (var t = 1; t <= 4; t++) Assert.InRange(TierQuality.Number(row, t, c), at[t - 1] - eps, at[t - 1] + eps);
        // The ends are EXACT (the lerp is written (1 - q) a + q b): the spec's T1 and T4 are the game's numbers.
        foreach (var (row, at) in numbers)
        {
            Assert.Equal(at[0], TierQuality.Number(row, 1, c));
            Assert.Equal(at[3], TierQuality.Number(row, 4, c));
        }

        var gated = new (string Quantity, double[] AtTier)[]
        {
            ("width", [0, 0.004, 0.003, 0.002]),
            ("widthHeld", [0, 0.006, 0.0045, 0.003]),
            ("value", [0, 1.10, 1.20, 1.30]),
        };
        foreach (var (q, at) in gated)
            for (var t = 1; t <= 4; t++) Assert.InRange(TierQuality.Number("edgeHighlight", q, t, c), at[t - 1] - eps, at[t - 1] + eps);

        var words = new (string Row, string[] AtTier)[]
        {
            ("ornament", ["none", "border", "band", "field"]),
            ("buckle", ["square", "D", "double", "oval"]),
            ("stamp", ["line", "ring", "frame", "brightcut"]),
        };
        foreach (var (row, at) in words)
            for (var t = 1; t <= 4; t++) Assert.Equal(at[t - 1], TierQuality.Word(row, t, c));

        var gates = new (string Row, bool[] AtTier)[]
        {
            ("edgeHighlight", [false, true, true, true]),
            ("thread", [false, false, true, true]),
            ("rowEdge", [false, false, true, true]),
            ("eyelets", [false, false, false, true]),
            ("inkBright", [false, false, false, true]),
        };
        foreach (var (row, at) in gates)
            for (var t = 1; t <= 4; t++) Assert.Equal(at[t - 1], TierQuality.On(row, t, c));

        // Pitch, not count (spec 3.7.3): the rivet's 0.060 is 0.024 at T4; echoes round half up: gores 4, 6, 8, 10.
        Assert.Equal(new[] { 0.060, 0.040, 0.030, 0.024 }, Enumerable.Range(1, 4).Select(t => Math.Round(TierQuality.Pitch(0.060, t, c), 12)));
        Assert.Equal(new[] { 4, 6, 8, 10 }, Enumerable.Range(1, 4).Select(t => TierQuality.Count(4, t, c)));
        Assert.Equal(new[] { 3, 5, 6, 8 }, Enumerable.Range(1, 4).Select(t => TierQuality.Count(3, t, c)));   // 4.5 rounds up to 5
        Assert.Equal(new[] { 0.0, 1.0 / 3.0, 2.0 / 3.0, 1.0 }, Enumerable.Range(1, 4).Select(TierQuality.Q));
    }

    /// <summary>A tier number that is not there, or read as the wrong type, throws by name: never a plausible default.</summary>
    [Fact]
    public void TierQualityRefusesWhatIsNotThere()
    {
        var c = Cfg.Value;
        Assert.Throws<KeyNotFoundException>(() => TierQuality.Number("sharpnessOfDoom", 2, c));
        Assert.Throws<InvalidOperationException>(() => TierQuality.Number("ornament", 2, c));
        Assert.Throws<InvalidOperationException>(() => TierQuality.Number("edgeHighlight", 2, c));
        Assert.Throws<KeyNotFoundException>(() => TierQuality.Number("edgeHighlight", "glow", 2, c));
        Assert.Throws<InvalidOperationException>(() => TierQuality.Number("bevel", "width", 2, c));
        Assert.Throws<InvalidOperationException>(() => TierQuality.Word("bevel", 2, c));
        Assert.Throws<InvalidOperationException>(() => TierQuality.On("bevel", 2, c));
        Assert.Throws<ArgumentOutOfRangeException>(() => TierQuality.Number("bevel", 0, c));
        Assert.Throws<ArgumentOutOfRangeException>(() => TierQuality.Number("bevel", 5, c));
        Assert.Throws<KeyNotFoundException>(() => FinishRow.For("velvet", 2, c));
        Assert.Throws<ArgumentOutOfRangeException>(() => FinishRow.For("metal", 0, c));
    }

    /// <summary>Q3 (D121): every class at every tier, lerp(raw, polished, q), the spec's rounded table within half a
    /// hundredth and the ends exact; tier is polish only, so no material, grade or rarity enters the call.</summary>
    [Fact]
    public void FinishRowIsTypedForEveryClassAndTier()
    {
        var c = Cfg.Value;
        var table = new (string Class, float[][] AtTier)[]
        {
            ("metal", [[0.58f, 0.40f, 0.85f], [0.4667f, 0.48f, 0.90f], [0.3533f, 0.56f, 0.95f], [0.24f, 0.64f, 1.00f]]),
            ("vinyl", [[0.72f, 0.28f, 0f], [0.6633f, 0.3533f, 0f], [0.6067f, 0.4267f, 0f], [0.55f, 0.50f, 0f]]),
            ("matte", [[0.92f, 0.15f, 0f], [0.92f, 0.1867f, 0f], [0.92f, 0.2233f, 0f], [0.92f, 0.26f, 0f]]),
            ("gloss", [[0.40f, 0.50f, 0f], [0.3667f, 0.5667f, 0f], [0.3333f, 0.6333f, 0f], [0.30f, 0.70f, 0f]]),
            ("crystal", [[0.20f, 0.65f, 0f], [0.1667f, 0.6833f, 0f], [0.1333f, 0.7167f, 0f], [0.10f, 0.75f, 0f]]),
        };
        foreach (var (cls, at) in table)
            for (var t = 1; t <= 4; t++)
            {
                var (r, s, m) = FinishRow.For(cls, t, c);
                Assert.InRange(r, at[t - 1][0] - 1e-4f, at[t - 1][0] + 1e-4f);
                Assert.InRange(s, at[t - 1][1] - 1e-4f, at[t - 1][1] + 1e-4f);
                Assert.InRange(m, at[t - 1][2] - 1e-4f, at[t - 1][2] + 1e-4f);
            }
        Assert.Equal((0.58f, 0.40f, 0.85f), FinishRow.For("metal", 1, c));
        Assert.Equal((0.24f, 0.64f, 1.00f), FinishRow.For("metal", 4, c));
        // Spec 3.9.5's printed steel_longsword (T2), as FW3b re-types it (FW1's 0.47 / 0.48 / 0.73): roughness 0.47 / 0.48 /
        // 0.90, two decimals (T97 holds the sentence; spec 14.1.2.8's re-measure: WE1's steel_longsword sentence fixture and
        // HeldGrammarTests' line move with it, flagged in FW3b's records).
        var (r2, s2, m2) = FinishRow.For("metal", 2, c);
        Assert.Equal((0.47, 0.48, 0.90), (Math.Round(r2, 2), Math.Round(s2, 2), Math.Round(m2, 2)));
        // Polish rises with tier for every class (T49's finish row): specular rises and roughness never rises. FW1: cloth
        // (matte) keeps its roughness - a smoother matte read darker from above and at eye8 (FW1's sweep 3), and cloth
        // does not polish; its tier is its weave and its ornament - so "falls" became "never rises". Whether the value a
        // row gives holds or rises with tier is a picture's question: PeopleLab's FinishValueByTier reads it.
        foreach (var cls in c.Finish.Keys)
            for (var t = 1; t < 4; t++)
            {
                Assert.True(FinishRow.For(cls, t + 1, c).Rough <= FinishRow.For(cls, t, c).Rough, cls);
                Assert.True(FinishRow.For(cls, t + 1, c).Spec > FinishRow.For(cls, t, c).Spec, cls);
            }
        // FW1 (item 4): a family with its own row (mail) takes it whatever its class, by the same lerp; a family with none,
        // and no family at all, take the class row.
        var mailRows = new (float R, float S, float M)[] { (0.45f, 0.40f, 0.85f), (0.45f, 0.48f, 0.85f), (0.45f, 0.56f, 0.85f), (0.45f, 0.64f, 0.85f) };
        for (var t = 1; t <= 4; t++)
        {
            var (r, s, m) = FinishRow.For("metal", t, c, "mail");
            Assert.InRange(r, mailRows[t - 1].R - 1e-4f, mailRows[t - 1].R + 1e-4f);
            Assert.InRange(s, mailRows[t - 1].S - 1e-4f, mailRows[t - 1].S + 1e-4f);
            Assert.InRange(m, mailRows[t - 1].M - 1e-4f, mailRows[t - 1].M + 1e-4f);
            Assert.Equal(FinishRow.For("metal", t, c), FinishRow.For("metal", t, c, "metal"));
            Assert.Equal(FinishRow.For("metal", t, c), FinishRow.For("metal", t, c, null));
        }
    }

    // ---- calls, kits and idioms ----------------------------------------------------------------------------------

    /// <summary>
    /// The shared kits resolved per tier (ModuleCall.ResolveAt; T49's kit half on the shared rows): a module enters at
    /// its from and stays (Q1: each tier's kit is the previous tier's plus modules), a form changes only by the rung of
    /// its own call, and a param rung reads per tier (edge.leather's stitch: ink.dark at T2, the thread role from T3).
    /// </summary>
    [Fact]
    public void TheTrimKitsResolvePerTier()
    {
        var c = Cfg.Value;
        IReadOnlyList<string> At(string kit, int tier)
            => c.TrimKits[kit].Calls.Select(k => k.ResolveAt(tier, "host", "edge.hem")).OfType<DetailCall>()
                .Select(d => $"{d.Module}:{d.Variant}[{d.Selector}]").ToArray();
        Assert.Empty(At("edge.metal", 1));
        Assert.Equal(new[] { "roll:flat[edge.hem]" }, At("edge.metal", 2));
        Assert.Equal(new[] { "roll:round[edge.hem]", "engrave:border[edge.hem]", "rivet:dome[edge.hem]" }, At("edge.metal", 3));
        Assert.Equal(new[] { "roll:roped[edge.hem]", "engrave:border[edge.hem]", "rivet:dome[edge.hem]", "engrave:border[edge.hem]" }, At("edge.metal", 4));
        // A call that names its own anchor keeps it (the lower kit's end rivets), whatever edge the kit is placed on.
        Assert.Contains("rivet:dome[point.end.*]", At("edge.metal.lower", 3));
        // Prefix law (Q1): each tier's manifest contains the previous tier's modules.
        foreach (var kit in c.TrimKits.Keys)
            for (var t = 1; t < 4; t++)
            {
                var lo = At(kit, t).Select(x => x.Split(':')[0]).GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
                var hi = At(kit, t + 1).Select(x => x.Split(':')[0]).GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
                Assert.All(lo, kv => Assert.True(hi.GetValueOrDefault(kv.Key) >= kv.Value, $"{kit} T{t + 1} dropped {kv.Key}"));
            }
        var stitch = c.TrimKits["edge.leather"].Calls.Single(k => k.Module == "stitch");
        Assert.Equal("ink.dark", stitch.ResolveAt(2, "h", "edge.hem")!.Params["role"]!.GetValue<string>());
        Assert.Equal("thread", stitch.ResolveAt(3, "h", "edge.hem")!.Params["role"]!.GetValue<string>());
        Assert.Equal("thread", stitch.ResolveAt(4, "h", "edge.hem")!.Params["role"]!.GetValue<string>());
        Assert.Null(stitch.ResolveAt(1, "h", "edge.hem"));
        Assert.Equal("h", stitch.ResolveAt(2, "h", "edge.hem")!.HostId);
    }

    /// <summary>An armor fixture in the extension's shape (spec 3.8.19.3, a subset with no reserved word): it loads into
    /// the one library beside the shared rows, its prefixed variant is merged into the shared module after the shared
    /// words (D182), and IdiomResolver dresses an edge from its idiom's kit.</summary>
    private const string ArmorFixture = """
        {
          "metadata": { "purpose": "fixture" },
          "modules": {
            "a.mail":   { "bind": ["edge"], "depth": { "v": "none", "lodH": "ink", "lod0": "ink", "lod1": "tint", "lod2": "none" }, "axes": ["elaboration"],
                          "variants": { "rowEdge": { "rows": 2 } }, "params": { "worn": { "rows": 2 } },
                          "budget": { "perInstance": [0, 0, 0], "lookCap": 0 }, "role": "ink.lift" },
            "a.fringe": { "bind": ["edge"], "depth": { "v": "none", "lodH": "sil", "lod0": "sil", "lod1": "sil", "lod2": "sil" }, "axes": ["density", "precision"],
                          "variants": { "fur": { "strand": { "kind": "loft", "ctrl": [[0, 0, 0], [1, 0, 0]], "prof": [[0, 0.5, 0.5], [1, 0.1, 0.1]], "caps": ["flat", "point"] }, "role": "fur_dark" } },
                          "params": { "worn": { "length": [0.040, 0.070], "pitch1": 0.030 } }, "budget": { "perInstance": [28, 14, 6], "lookCap": 32 }, "role": "fur_dark" }
          },
          "moduleVariants": { "edgeProfile": { "a.ogee": { "profile": [[0, 1], [0.3, 0.8], [0.5, 0], [0.7, 0.8], [1, 1]] } } },
          "tiers": { "a.tuftLength": { "axis": "length", "type": "rung", "v": [1.0, 0.95, 0.9, 0.85] } },
          "trimKits": {
            "a.edge.mail": { "material": "mail", "calls": [
                               { "m": "roll", "variant": "flat", "from": 2, "params": { "d": 0.010, "role": "leather" } },
                               { "m": "a.mail", "variant": "rowEdge", "from": 3 } ] }
          },
          "idioms": {
            "mail": { "edges": { "hem": "a.edge.mail", "lower": "a.edge.mail", "cuff": "a.edge.mail", "collar": "a.edge.mail" },
                      "surface": [],
                      "sil3": [ { "m": "edgeProfile", "variant": "vandyke", "host": { "stratum": "mail" }, "at": "edge.hem", "params": { "depth": 0.040, "pitch": 0.090 } } ],
                      "sig4": [ { "asset": "mail.standard", "slot": "chestplate" },
                                { "m": "edgeProfile", "variant": "a.ogee", "host": { "asset": "mail.standard" }, "at": "edge.upper", "params": { "depth": 0.020, "pitch": 0.060 } } ],
                      "miss": "edge" }
          },
          "tagDetails": [
            { "match": "token:studded", "type": "module", "host": { "material": "leather" },
              "call": { "m": "rivet", "variant": "stud", "at": "face.outer", "params": { "grid": true, "pitch1": 0.040 } } },
            { "match": "tag:flexible", "type": "paramShift", "host": { "kind": "lames" }, "param": "n1", "add": 1 }
          ]
        }
        """;

    /// <summary>The held fixture in the extension's shape (spec 3.9.12.4, a subset): held modules, held tier rows, the
    /// held budgets and a prefixed crest variant.</summary>
    private const string WeaponsFixture = """
        {
          "metadata": { "purpose": "fixture" },
          "modules": {
            "w.fuller": { "bind": ["path"], "depth": { "v": ["relief", "ink"], "lodH": "none", "lod0": "ink", "lod1": "none", "lod2": "none" }, "axes": ["elaboration"],
                          "variants": { "single": { "count": 1 }, "double": { "count": 2 } },
                          "params": { "held": { "ribProud": 0.0015, "channelRough": -0.08 } }, "budget": { "perInstance": [0, 0, 0], "lookCap": 0 }, "role": "ink.channel" }
          },
          "moduleVariants": { "crest": { "w.finial.trefoil": { "parts": [ { "id": "lobe", "kind": "blob", "center": [0.5, 0, 0], "radii": [0.3, 0.3, 0.3] } ] } } },
          "tiers": {
            "w.tipWidth": { "axis": "sharpness", "type": "rung", "v": [0.129, 0.097, 0.065, 0.043] },
            "w.crease":   { "axis": "sharpness", "type": "rung", "v": ["none", "none", "ridge", "ridge+edges"] }
          },
          "trimKits": {
            "w.edge.rim": { "material": "metal", "calls": [ { "m": "rivet", "variant": "boss", "from": 3, "params": { "R": 0.004 } } ] }
          },
          "budgets": { "v": 6000, "lod0": 2500, "lod1": 700, "lod2": 200 }
        }
        """;

    [Fact]
    public void ExtensionsLoadIntoTheOneLibrary()
    {
        var (cfg, warning, notices) = With(armorText: ArmorFixture, weaponsText: WeaponsFixture);
        Assert.Null(warning);
        Assert.Empty(notices);
        var c = cfg!;
        Assert.Equal(GearGrammar.ModuleOwner.Armor, c.Modules["a.mail"].Owner);
        Assert.Equal(GearGrammar.ModuleOwner.Held, c.Modules["w.fuller"].Owner);
        Assert.Equal(GearGrammar.ModuleOwner.Armor, c.Tiers["a.tuftLength"].Owner);
        Assert.Equal("ridge", TierQuality.Word("w.crease", 3, c));
        Assert.Equal(0.065, TierQuality.Number("w.tipWidth", 3, c));
        Assert.Equal(new HeldBudgets(6000, 2500, 700, 200), c.HeldBudgets);
        // D182: the extension's variant joins the shared module after the shared words, one map for the builders.
        Assert.Equal(new[] { "scallop", "cusp", "dag", "vandyke", "crenel", "undulate", "pinked", "a.ogee" }, c.Modules["edgeProfile"].VariantWords);
        Assert.True(c.Modules["edgeProfile"].Variants.ContainsKey("a.ogee"));
        Assert.Equal("w.finial.trefoil", c.Modules["crest"].VariantWords[^1]);
        Assert.Equal(2, c.TagDetails.Count);
        Assert.Equal(("material", "leather"), c.TagDetails[0].Host);
        Assert.Equal(("paramShift", "n1", 1), (c.TagDetails[1].Type, c.TagDetails[1].Param, c.TagDetails[1].Add));
        Assert.Equal(2, c.Idioms["mail"].Sig4.Count);
        Assert.NotNull(c.Idioms["mail"].Sig4[0].Asset);
        // The shipped library is untouched by a fixture (Parse is pure).
        Assert.DoesNotContain("a.ogee", Cfg.Value.Modules["edgeProfile"].VariantWords);
    }

    private sealed class StubLayers : IGearLayers
    {
        public string? StratumIdiom(string stratum, string materialFamily, string kind)
            => (stratum, materialFamily, kind) switch
            {
                ("mail", _, _) => "mail",
                ("rigid", "metal", _) => "plate",
                _ => null,
            };
    }

    /// <summary>D123: an idiom resolves per asset (its own, else its stratum's by material), and dresses an edge with
    /// its kit at the tier; an inner or covered edge takes nothing (spec 3.8.4); an undressed edge class is an absence;
    /// an unknown idiom is a caller's bug and throws.</summary>
    [Fact]
    public void IdiomResolverDressesAnEdgeFromItsKit()
    {
        var layers = new StubLayers();
        Assert.Equal("mail", IdiomResolver.IdiomOf("mail", "mail", "shell", null, layers));
        Assert.Equal("plate", IdiomResolver.IdiomOf("rigid", "metal", "patch", null, layers));
        Assert.Equal("padded", IdiomResolver.IdiomOf("rigid", "metal", "patch", "padded", layers));
        Assert.Null(IdiomResolver.IdiomOf("over", "cloth", "drape", null, layers));

        var c = With(armorText: ArmorFixture).Config!;
        string Dress(string cls, int t) => string.Join(' ', IdiomResolver.For("mail", cls, t, c).Select(d => $"{d.Module}:{d.Variant}[{d.Selector}]"));
        Assert.Equal("", Dress("hem", 1));
        Assert.Equal("roll:flat[edge.hem]", Dress("hem", 2));
        Assert.Equal("roll:flat[edge.hem] a.mail:rowEdge[edge.hem]", Dress("hem", 3));
        Assert.Equal("roll:flat[edge.cuff] a.mail:rowEdge[edge.cuff]", Dress("cuff", 4));
        Assert.Equal("", Dress("lead", 4));      // the mail idiom does not dress a front edge: an absence
        Assert.Equal("", Dress("inner", 4));     // the exposure rule
        Assert.Equal("", Dress("covered", 4));
        Assert.Equal("leather", IdiomResolver.For("mail", "hem", 2, c)[0].Params["role"]!.GetValue<string>());
        Assert.Throws<KeyNotFoundException>(() => IdiomResolver.For("velvet", "hem", 2, c));
    }

    // ---- the lints, each red on its fixture (T54's shared half) --------------------------------------------------

    /// <summary>One fixture per law: the file it breaks, the edit, and the words the error must say.</summary>
    public static TheoryData<string> LintNames => new()
    {
        "callShape", "callUnknownModule", "bindsNothingKind", "bindsNothingCovered", "bindsNothingEdgeClass", "kitSil",
        "variantWithNoRow", "heldCallReadsWorn", "wornCallReadsHeld", "callNamesSizeBlock",
        "motifReserved", "variantGlyph", "variantShapeWord", "extensionVariantReserved",
        "tierNoAxis", "tierNotAnAxis", "extensionRepeatsSharedTier", "moduleAxisNoRow", "rungNotMonotone",
        "moduleNoLadder", "moduleLadderColumnMissing",
        "ladderInkAtLod1", "ladderFilmAtLod2", "ladderArmorInkAtLod1", "ladderHeldFilmAtLod1", "ladderHeldInkAtLod1",
        "ladderTintAtLod0", "ladderTintAtV",
        "extensionNoPrefix", "extensionWrongPrefix", "sharedWithPrefix", "extensionTierNoPrefix",
        "paletteKeyNoRow", "rowNamesNoPaletteKey", "familyNotPacked", "surfaceFamilyNotPacked",
        "moduleVariantsRedefinesShared", "moduleVariantsUnprefixed",
        "valueFactorOutsideInkRoles", "inkRoleUnknown", "levelsLeaveBelowEnter", "levelsStealNegative",
        "atlasFlag", "patternNotClosed", "extensionPattern", "finishClassMissing", "kindNotOneOfTwenty",
        "sharedBlockInExtension", "idiomInWeapons", "idiomKitMissing", "idiomEdgeInner", "duplicateId",
        "finishFamilyNotAFamily", "finishFamilyOutOfRange", "sharpDegOutOfRange", "heldBudgetMissing", "heldBudgetWithoutHeldBlock",
        "alongNotAWord", "repeatWithoutPitch", "repeatWithoutCap", "repeatCapWithoutRepeat",
        "budgetsModeNotAWord",
    };

    private static readonly IReadOnlyDictionary<string, (string File, Func<(GearDetailsConfig?, string?, IReadOnlyList<string>)> Run, string Says)> Lints =
        new Dictionary<string, (string, Func<(GearDetailsConfig?, string?, IReadOnlyList<string>)>, string)>
        {
            // T-D1: a call in another shape, and a selector no anchor kind can bind.
            ["callShape"] = ("gear-details.json", () => With(shared: f => KitCalls(f, "edge.metal")[0]!.AsObject()["mm"] = "roll"), "a call in another shape"),
            ["callUnknownModule"] = ("gear-details.json", () => With(shared: f => KitCalls(f, "edge.metal")[0]!.AsObject()["m"] = "rollz"), "no module 'rollz'"),
            ["bindsNothingKind"] = ("gear-details.json", () => With(shared: f => KitCalls(f, "edge.metal")[0]!.AsObject()["at"] = "point.apex"), "binds nothing"),
            ["bindsNothingCovered"] = ("gear-details.json", () => With(shared: f => KitCalls(f, "edge.metal")[1]!.AsObject()["at"] = "edge.covered"), "takes no module"),
            ["bindsNothingEdgeClass"] = ("gear-details.json", () => With(shared: f => KitCalls(f, "edge.metal")[1]!.AsObject()["at"] = "edge.hemline"), "is not one of the 13 edge classes"),
            ["kitSil"] = ("gear-details.json", () => With(shared: f => KitCalls(f, "edge.metal").Add(J("""{ "m": "crest", "variant": "comb", "from": 4 }"""))), "a trim kit is RELIEF and INK only"),
            // D172: a variant word with no row (T92's load half).
            ["variantWithNoRow"] = ("gear-details.json", () => With(shared: f => KitCalls(f, "edge.metal")[2]!.AsObject()["variant"] = "domed"), "has no row"),
            // D173: a call reads only its host's size block.
            ["heldCallReadsWorn"] = ("gear-details.weapons.json", () => With(weapons: f => f["trimKits"] = J("""
                { "w.edge.x": { "material": "metal", "calls": [ { "m": "rivet", "variant": "dome", "from": 2, "params": { "rOverPitch": 0.3 } } ] } }
                """)), "a held call reads params.worn"),
            ["wornCallReadsHeld"] = ("gear-details.armor.json", () => With(armor: f => f["trimKits"] = J("""
                { "a.edge.x": { "material": "metal", "calls": [ { "m": "rivet", "variant": "dome", "from": 2, "params": { "R": 0.003 } } ] } }
                """)), "a worn call reads params.held"),
            ["callNamesSizeBlock"] = ("gear-details.json", () => With(shared: f => KitCalls(f, "edge.metal")[0]!["params"]!.AsObject()["worn"] = J("""{ "d": 0.1 }""")), "never names a size block"),
            // T-D7 / C2: motifs, kinds and variants are disjoint from every reserved word, case-insensitively.
            ["motifReserved"] = ("gear-details.json", () => With(shared: f => f["motifs"]!.AsArray()[0] = "chevron"), "the glyph 'Chevron'"),
            ["variantGlyph"] = ("gear-details.json", () => With(shared: f => RenameVariant(Module(f, "crest"), "spur", "Fork")), "the glyph 'Fork'"),
            ["variantShapeWord"] = ("gear-details.json", () => With(shared: f => RenameVariant(Module(f, "edgeProfile"), "undulate", "wave")), "the element shape word 'wave'"),
            ["extensionVariantReserved"] = ("gear-details.weapons.json", () => With(weapons: f => f["moduleVariants"] = J("""
                { "crest": { "w.jagged": { "parts": [ { "id": "c", "kind": "loft" } ] } } }
                """)), "the element shape word 'jagged'"),
            // The one tier law (spec 3.7.8): typed rows, one per (axis, quantity).
            ["tierNoAxis"] = ("gear-details.json", () => With(shared: f => f["tiers"]!["bevel"]!.AsObject().Remove("axis")), "a tier row with no axis"),
            ["tierNotAnAxis"] = ("gear-details.json", () => With(shared: f => f["tiers"]!["bevel"]!["axis"] = "size"), "is not a tier axis"),
            ["extensionRepeatsSharedTier"] = ("gear-details.weapons.json", () => With(weapons: f => f["tiers"] = J("""
                { "w.length": { "axis": "length", "type": "lerp", "v": [1.0, 1.08] } }
                """)), "repeats the shared tier row 'length'"),
            ["moduleAxisNoRow"] = ("gear-details.json", () => With(shared: f => Module(f, "roll")["axes"] = new JsonArray("sharpness", "finish")), "the axis 'finish' has no tier row"),
            ["rungNotMonotone"] = ("gear-details.weapons.json", () => With(weapons: f => f["tiers"] = J("""
                { "w.tipWidth": { "axis": "sharpness", "type": "rung", "v": [0.129, 0.097, 0.110, 0.043] } }
                """)), "monotone"),
            // A module with no LOD ladder (D173, D175).
            ["moduleNoLadder"] = ("gear-details.json", () => With(shared: f => Module(f, "ridge").Remove("depth")), "a module with no LOD ladder"),
            ["moduleLadderColumnMissing"] = ("gear-details.json", () => With(shared: f => Module(f, "rivet")["depth"]!.AsObject().Remove("lod2")), "a module with no LOD ladder"),
            // W9 (the plan's lint table: "a detail rung that says ink at a level without a chart is a load error"; D168):
            // LOD1 and LOD2 carry no surface chart, so ink or film there is refused in every file (the held file too: its
            // w.wrap and w.lamination write tint at lod1 since request W9-3, review2 N-S2-16 (5), and its exemption is
            // gone), and tint, the chartless levels' form, is refused at the chart levels.
            ["ladderInkAtLod1"] = ("gear-details.json", () => With(shared: f => Module(f, "rivet")["depth"]!["lod1"] = "ink"), "a level with no surface chart (D168) cannot draw INK"),
            ["ladderFilmAtLod2"] = ("gear-details.json", () => With(shared: f => Module(f, "roll")["depth"]!["lod2"] = new JsonArray("relief", "film")), "a level with no surface chart (D168) cannot draw INK"),
            ["ladderArmorInkAtLod1"] = ("gear-details.armor.json", () => With(armor: f => Module(f, "a.quilt")["depth"]!["lod1"] = "ink"), "a level with no surface chart (D168) cannot draw INK"),
            ["ladderHeldInkAtLod1"] = ("gear-details.weapons.json", () => With(weapons: f => Module(f, "w.wrap")["depth"]!["lod1"] = "ink"), "a level with no surface chart (D168) cannot draw INK"),
            ["ladderHeldFilmAtLod1"] = ("gear-details.weapons.json", () => With(weapons: f => Module(f, "w.fuller")["depth"]!["lod1"] = "film"), "a level with no surface chart (D168) cannot draw INK"),
            ["ladderTintAtLod0"] = ("gear-details.json", () => With(shared: f => Module(f, "strap")["depth"]!["lod0"] = "tint"), "'tint' is the chartless levels' form"),
            ["ladderTintAtV"] = ("gear-details.weapons.json", () => With(weapons: f => Module(f, "w.fuller")["depth"]!["v"] = "tint"), "'tint' is the chartless levels' form"),
            // Namespaces (spec 3.7.10): an extension row carries its prefix, a shared row none.
            ["extensionNoPrefix"] = ("gear-details.armor.json", () => With(armor: f => f["modules"] = J("""
                { "mail": { "bind": ["edge"], "depth": { "v": "none", "lodH": "ink", "lod0": "ink", "lod1": "tint", "lod2": "none" }, "axes": ["elaboration"],
                            "variants": { "rowEdge": {} }, "params": { "worn": {} }, "budget": { "perInstance": [0, 0, 0], "lookCap": 0 }, "role": "ink.lift" } }
                """)), "carries no 'a.' prefix"),
            ["extensionWrongPrefix"] = ("gear-details.weapons.json", () => With(weapons: f => f["trimKits"] = J("""
                { "a.edge.x": { "material": "metal", "calls": [ { "m": "roll", "variant": "flat", "from": 2 } ] } }
                """)), "carries the armor prefix in the held file"),
            ["sharedWithPrefix"] = ("gear-details.json", () => With(shared: f => f["tiers"]!.AsObject()["w.bevel2"] = J("""{ "axis": "sharpness", "type": "lerp", "v": [0.4, 0.1] }""")), "a shared row carries no prefix"),
            ["extensionTierNoPrefix"] = ("gear-details.weapons.json", () => With(weapons: f => f["tiers"] = J("""
                { "tipWidth": { "axis": "sharpness", "type": "rung", "v": [0.129, 0.097, 0.065, 0.043] } }
                """)), "carries no 'w.' prefix"),
            // byMaterial: every palette key, only palette keys (review 2, RV4R2-8), each to a packed family (RF's fix 1).
            ["paletteKeyNoRow"] = ("gear-details.json", () => With(shared: f => f["byMaterial"]!.AsObject().Remove("bone")), "the palette key 'bone' has no row"),
            ["rowNamesNoPaletteKey"] = ("gear-details.json", () => With(shared: f => f["byMaterial"]!.AsObject()["wool"] = "wool"), "'wool' is not a material-palette.json key"),
            ["familyNotPacked"] = ("gear-details.json", () => With(lint: Lint.Value with { SurfaceFamilies = Families12.Where(x => x != "horn").ToArray() }),
                                   "'horn' is not a family the channel layout packs"),
            ["surfaceFamilyNotPacked"] = ("gear-details.json", () => With(shared: f => f["surfaces"]!.AsObject()["velvet"] = new JsonArray("plain", "plain", "plain", "plain")),
                                          "'velvet' is not a family the channel layout packs"),
            // D182: an extension adds prefixed variants and never redefines a shared word.
            ["moduleVariantsRedefinesShared"] = ("gear-details.armor.json", () => With(armor: f => f["moduleVariants"] = J("""
                { "roll": { "flat": { "superN": 9.0, "aspect": 0.5 } } }
                """)), "redefines the shared variant 'roll.flat'"),
            ["moduleVariantsUnprefixed"] = ("gear-details.armor.json", () => With(armor: f => f["moduleVariants"] = J("""
                { "roll": { "squashed": { "superN": 9.0, "aspect": 0.5 } } }
                """)), "carries no 'a.' prefix"),
            // Every INK value factor is an ink role (spec 3.7.4).
            ["valueFactorOutsideInkRoles"] = ("gear-details.armor.json", () => With(armor: f => f["modules"] = J("""
                { "a.fringe": { "bind": ["edge"], "depth": { "v": "none", "lodH": "sil", "lod0": "sil", "lod1": "sil", "lod2": "sil" }, "axes": ["density"],
                                "variants": { "fringe": { "strand": { "kind": "slab" }, "value": 0.70 } }, "params": { "worn": { "pitch1": 0.03 } },
                                "budget": { "perInstance": [28, 14, 6], "lookCap": 32 }, "role": "leather" } }
                """)), "a value factor typed outside inkRoles"),
            ["inkRoleUnknown"] = ("gear-details.json", () => With(shared: f => f["inkRoles"]!.AsObject()["ink.fringe"] = 0.70), "'ink.fringe' is not an ink role"),
            // levels (RF's fix 2): leave beyond enter, a non-negative steal margin.
            ["levelsLeaveBelowEnter"] = ("gear-details.json", () => With(shared: f => f["levels"]!["hLeaveTiles"] = 5), "hLeaveTiles 5 is below hTiles 6"),
            ["levelsStealNegative"] = ("gear-details.json", () => With(shared: f => f["levels"]!["hStealTiles"] = -0.5), "the steal margin is 0 or more"),
            // The closed pattern vocabulary and the atlas's own layer list.
            ["atlasFlag"] = ("gear-details.json", () => With(shared: f => f["patterns"]!["metal.brushed"]!["atlas"] = false), "DetailAtlas.LayerIds"),
            ["patternNotClosed"] = ("gear-details.json", () => With(shared: f => f["patterns"]!.AsObject()["metal.hammered"] = J("""{ "atlas": false, "period": 0.02, "contrast": 0.1 }""")), "is not one of the 17 field patterns"),
            ["extensionPattern"] = ("gear-details.armor.json", () => With(armor: f => f["patterns"] = J("""{ "a.chainweave": { "atlas": false, "period": 0.02, "contrast": 0.1 } }""")), "an extension adds none"),
            ["finishClassMissing"] = ("gear-details.json", () => With(shared: f => f["finish"]!.AsObject().Remove("gloss")), "shading class 'gloss' has no finish row"),
            ["kindNotOneOfTwenty"] = ("gear-details.armor.json", () => With(armor: f => f["modules"] = J("""
                { "a.chainmailRing": { "bind": ["face"], "depth": { "v": "none", "lodH": "ink", "lod0": "ink", "lod1": "none", "lod2": "none" }, "axes": ["density"],
                                       "variants": { "ring": {} }, "params": { "worn": {} }, "budget": { "perInstance": [0, 0, 0], "lookCap": 0 }, "role": "ink.dark" } }
                """)), "is not one of the 20 module kinds"),
            ["sharedBlockInExtension"] = ("gear-details.weapons.json", () => With(weapons: f => f["finish"] = J("""{ "metal": { "raw": [0.5, 0.4, 0.7], "polished": [0.2, 0.6, 0.9] } }""")), "a shared-only block"),
            ["idiomInWeapons"] = ("gear-details.weapons.json", () => With(weapons: f => f["idioms"] = J("{}")), "idioms and tagDetails are the armor file's blocks"),
            ["idiomKitMissing"] = ("gear-details.armor.json", () => With(armor: f => f["idioms"] = J("""
                { "plate": { "edges": { "hem": "edge.gold" }, "surface": [], "sil3": [], "sig4": [], "miss": "edge" } }
                """)), "no trim kit 'edge.gold'"),
            ["idiomEdgeInner"] = ("gear-details.armor.json", () => With(armor: f => f["idioms"] = J("""
                { "plate": { "edges": { "inner": "edge.metal" }, "surface": [], "sil3": [], "sig4": [], "miss": "edge" } }
                """)), "takes no module"),
            ["duplicateId"] = ("gear-details.armor.json", () => With(armor: f => f["idioms"] = J("""
                { "edge.metal": { "edges": {}, "surface": [], "sil3": [], "sig4": [], "miss": "edge" } }
                """)), "ids are global across the gear files"),
            // FW1: a family finish row names a surface family and is 0-1; the sharp-rim angle is a crease angle; a shared
            // module a held host draws carries its held budget, and only such a module does.
            ["finishFamilyNotAFamily"] = ("gear-details.json", () => With(shared: f => f["finishByFamily"]!.AsObject()["steel"] = J("""{ "raw": [0.5, 0.4, 0.8], "polished": [0.3, 0.6, 0.8] }""")), "'steel' is not a surface family"),
            ["finishFamilyOutOfRange"] = ("gear-details.json", () => With(shared: f => f["finishByFamily"]!["mail"]!["polished"] = new JsonArray(0.45, 0.64, 1.2)), "roughness, specular and metal are each 0-1"),
            ["sharpDegOutOfRange"] = ("gear-details.json", () => With(shared: f => f["levels"]!["sharpDeg"] = 180), "the sharp-rim angle lies strictly between 0 and 180 degrees"),
            ["heldBudgetMissing"] = ("gear-details.json", () => With(shared: f => Module(f, "roll")["budget"]!.AsObject().Remove("held")), "carries budget.held"),
            ["heldBudgetWithoutHeldBlock"] = ("gear-details.json", () => With(shared: f => Module(f, "inlay")["params"]!.AsObject().Remove("held")), "a held budget on a module with no params.held"),
            // FW3a: how a form goes along a line is one closed word; a repeating module carries its spacing in every size
            // block and its allowance of copies, and an allowance with nothing repeating is a number nothing reads.
            ["alongNotAWord"] = ("gear-details.json", () => With(shared: f => Module(f, "crest")["variants"]!["horn"]!["along"] = "ring"), "'ring' is not how a form goes along a line"),
            ["repeatWithoutPitch"] = ("gear-details.json", () => With(shared: f => Module(f, "crest")["params"]!["held"]!.AsObject().Remove("repeatPitch1")), "params.held carries repeatPitch1"),
            ["repeatWithoutCap"] = ("gear-details.json", () => With(shared: f => Module(f, "crest")["budget"]!.AsObject().Remove("repeatCap")), "the budget carries repeatCap"),
            ["repeatCapWithoutRepeat"] = ("gear-details.json", () => With(shared: f => Module(f, "roll")["budget"]!["repeatCap"] = 8), "a repeat allowance on a module with no variant that repeats"),
            // FW4w (D187): the budgets mode is one closed word; a misspelt "enforce" must never read as either mode.
            ["budgetsModeNotAWord"] = ("gear-details.json", () => With(shared: f => f["budgets"]!["mode"] = "enforced"), "'enforced' is not a budgets mode"),
        };

    /// <summary>
    /// FW4w (the owner's rule 1 of 2026-10-16, D187; spec 13.2; SCANS-5 / ANS-14): <c>budgets.mode</c>'s parse, its
    /// default and its fixtures. The shipped file says report; a file with no mode is report (so every library written
    /// before the row is report-only by construction); enforce parses and arms; the tests' override (PEOPLE_BUDGETS)
    /// wins over the file when it names a mode and is ignored, and said, when it does not. Red when the default is
    /// flipped to enforce, when the shipped row is changed, or when the resolver accepts a word outside the closed set.
    /// </summary>
    [Fact]
    public void BudgetsAreReportOnlyByDefault()
    {
        var shipped = Cfg.Value.Budgets;
        Assert.Equal(DetailBudgets.Report, shipped.Mode);
        Assert.False(shipped.Enforced);
        Assert.Equal("report", Shipped(GearDetailsConfig.FileName)["budgets"]!["mode"]!.GetValue<string>());

        var (absent, w0, n0) = With(shared: f => f["budgets"]!.AsObject().Remove("mode"));
        Assert.Null(w0);
        Assert.Empty(n0);
        Assert.Equal(DetailBudgets.Report, absent!.Budgets.Mode);
        Assert.Equal(new DetailBudgets(2, 252), absent.Budgets);   // FW5 (N19): the shipped table, 252 records

        var (enforced, w1, n1) = With(shared: f => f["budgets"]!["mode"] = "enforce");
        Assert.Null(w1);
        Assert.Empty(n1);
        Assert.True(enforced!.Budgets.Enforced);
        Assert.NotEqual(shipped, enforced.Budgets);

        // A record built positionally (a fake, the built-in rows) is report-only by construction.
        Assert.False(new DetailBudgets(2, 64).Enforced);

        Assert.Equal(("report", (string?)null), DetailBudgets.ResolveMode("report", null));
        Assert.Equal(("enforce", (string?)null), DetailBudgets.ResolveMode("report", "enforce"));
        Assert.Equal(("enforce", (string?)null), DetailBudgets.ResolveMode("report", " Enforce "));
        Assert.Equal(("report", (string?)null), DetailBudgets.ResolveMode("enforce", "report"));
        Assert.Equal(("report", "enforced"), DetailBudgets.ResolveMode("report", "enforced"));
        Assert.Equal(("report", (string?)null), DetailBudgets.ResolveMode("bogus", ""));
    }

    private static void RenameVariant(JsonObject module, string from, string to)
    {
        var variants = module["variants"]!.AsObject();
        var row = variants[from]!.DeepClone();
        variants.Remove(from);
        variants[to] = row;
    }

    /// <summary>
    /// Each law of T54's shared half refuses its fixture BY NAME (an <c>error:</c> line naming the file and the words
    /// below), and the posture follows: a broken shared file leaves no library and one warning; a broken extension is
    /// refused whole (one warning, none of its rows merged) while the shared library still loads.
    /// </summary>
    [Theory]
    [MemberData(nameof(LintNames))]
    public void EachLintIsRedOnItsFixture(string name)
    {
        var (file, run, says) = Lints[name];
        var (cfg, warning, notices) = run();
        Assert.Contains(notices, n => n.StartsWith($"error: {file} ", StringComparison.Ordinal) && n.Contains(says, StringComparison.Ordinal));
        Assert.NotNull(warning);
        if (file == GearDetailsConfig.FileName)
        {
            Assert.Null(cfg);
            Assert.Contains("would not load", warning, StringComparison.Ordinal);
        }
        else
        {
            Assert.NotNull(cfg);
            Assert.Contains($"{file} was refused whole", warning, StringComparison.Ordinal);
            Assert.DoesNotContain(cfg!.Modules.Keys, k => k.StartsWith(file == GearDetailsConfig.ArmorFileName ? "a." : "w.", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void EveryLintHasItsFixture() => Assert.Equal(Lints.Keys.OrderBy(k => k, StringComparer.Ordinal),
                                                         LintNames.Select(r => (string)r[0]).OrderBy(k => k, StringComparer.Ordinal));

    /// <summary>The posture of a missing file (spec 3.8.19.1): no shared file is no library and one warning; a missing
    /// extension is one warning and its rows absent while the library loads; an unknown key is a notice, not an error,
    /// and a prose key is silent.</summary>
    [Fact]
    public void MissingFilesAndUnknownKeysFollowThePosture()
    {
        var shared = ShippedText(GearDetailsConfig.FileName);
        var (none, w0, _) = GearDetailsConfig.Parse("{ not json", null, null, Lint.Value);
        Assert.Null(none);
        Assert.Contains("would not load", w0, StringComparison.Ordinal);
        var (cfg, w1, n1) = GearDetailsConfig.Parse(shared, null, null, Lint.Value);
        Assert.NotNull(cfg);
        Assert.Contains("gear-details.armor.json is missing", w1, StringComparison.Ordinal);
        Assert.Contains("gear-details.weapons.json is missing", w1, StringComparison.Ordinal);
        Assert.Empty(n1);
        var (cfg2, w2, n2) = With(shared: f => { Module(f, "roll")["colour"] = "red"; Module(f, "roll")["_why"] = "prose"; });
        Assert.NotNull(cfg2);
        Assert.Null(w2);
        Assert.Equal(new[] { "gear-details.json modules.roll.colour: unknown key, ignored" }, n2);
        var (gone, w3, _) = GearDetailsConfig.Load(Path.Combine(Path.GetTempPath(), "no-such-root-" + Guid.NewGuid().ToString("N")));
        Assert.Null(gone);
        Assert.Contains("missing or unreadable", w3, StringComparison.Ordinal);
        Assert.Null(GearDetailsConfig.Load(null).Config);
    }

    /// <summary>
    /// The one-law and one-key lints over the OTHER gear files (T54; spec 3.7.8, 3.7.10): a fixture weapon-models.json
    /// carrying a tier length row, and a gear-layers.json typing a fact the library owns, are each red; the shipped tree is
    /// clean (<see cref="TheShippedLibraryLoadsWithZeroNotices"/>).
    /// </summary>
    [Fact]
    public void ASecondTierConstantOrASecondFactKeyIsRed()
    {
        var dir = Directory.CreateTempSubdirectory("geardetails_");
        try
        {
            var defs = Directory.CreateDirectory(Path.Combine(dir.FullName, "Definitions.JSON"));
            var models = Shipped("weapon-models.json");
            models["tiers"] = J("""{ "length": { "axis": "length", "type": "lerp", "v": [1.0, 1.06] } }""");
            models["bladeLength"] = J("""{ "length": [1.00, 1.02, 1.04, 1.06] }""");
            File.WriteAllText(Path.Combine(defs.FullName, "weapon-models.json"), models.ToJsonString());
            File.WriteAllText(Path.Combine(defs.FullName, "gear-layers.json"), """{ "noFloat": { "hTiles": 6, "proudMin": 0.015 }, "strata": { "trim": { "delta": "modules.roll.params.worn.proudMin" } } }""");
            File.WriteAllText(Path.Combine(defs.FullName, "weapon-parts-flail.json"), """{ "classes": { "flail": { "density": [1.0, 2.5] } } }""");
            var errors = GearDetailsConfig.LintGearFiles(dir.FullName);
            Assert.Contains(errors, e => e.StartsWith("error: weapon-models.json tiers.length: a tier row outside", StringComparison.Ordinal));
            Assert.Contains(errors, e => e.StartsWith("error: weapon-models.json tiers.length: a second tier constant", StringComparison.Ordinal));
            Assert.Contains(errors, e => e.StartsWith("error: weapon-models.json bladeLength.length: a second tier constant", StringComparison.Ordinal));
            Assert.Contains(errors, e => e.StartsWith("error: gear-layers.json noFloat.hTiles: 'hTiles' is the detail library's fact", StringComparison.Ordinal));
            Assert.Contains(errors, e => e.StartsWith("error: gear-layers.json noFloat.proudMin:", StringComparison.Ordinal));
            Assert.Contains(errors, e => e.StartsWith("error: weapon-parts-flail.json classes.flail.density: a second tier constant", StringComparison.Ordinal));
            // A reference by name is the one-key law kept, never broken: the delta that NAMES proudMin is not a line.
            Assert.DoesNotContain(errors, e => e.Contains("strata.trim.delta", StringComparison.Ordinal));
            Assert.Equal(6, errors.Count);
        }
        finally { dir.Delete(recursive: true); }
    }

    /// <summary>
    /// The armor block's literal <c>a.fringe</c> row (people spec 3.8.19.3), as the spec prints it. Its worn size block's
    /// <c>length</c> [0.040, 0.070] is a strand-length RANGE (spec 3.7.5's row: "length 0.040-0.070 ... T1 long, T4
    /// shorter"), not a [t1, t4] ladder: read as one, T1 would be the SHORT end, the opposite of the row's own words.
    /// </summary>
    private const string SpecFringeRow = """
        { "bind": ["edge"], "depth": { "v": "none", "lodH": "sil", "lod0": "sil", "lod1": "sil", "lod2": "sil" }, "axes": ["density", "precision"],
                       "variants": { "fur":     { "strand": { "kind": "loft", "ctrl": [[0, 0, 0], [1, 0, 0]], "prof": [[0, 0.5, 0.5], [1, 0.1, 0.1]], "caps": ["flat", "point"] }, "role": "fur_dark" },
                                     "fringe":  { "strand": { "kind": "slab", "center": [0.5, 0, 0], "half": [0.5, 0.15, 0.04] }, "role": "leather" },
                                     "feather": { "strand": { "kind": "loft", "ctrl": [[0, 0, 0], [1, 0, 0]], "prof": [[0, 0.15, 0.45], [0.7, 0.20, 0.50], [1, 0.02, 0.10]], "caps": ["flat", "point"] }, "role": "fur_light" } },
                       "params": { "worn": { "length": [0.040, 0.070], "pitch1": 0.030, "lod2": "furRoll" } },
                       "budget": { "perInstance": [28, 14, 6], "lookCap": 32 }, "role": "fur_dark" }
        """;

    /// <summary>A scratch content root holding a copy of every shipped Definitions.JSON file, so a test can replace one
    /// gear file and run the game's own <see cref="GearDetailsConfig.Load(string?, IReadOnlyList{string}?)"/> (the
    /// library's parse AND the cross-file scan) against otherwise shipped bytes.</summary>
    private static DirectoryInfo ShippedCopy()
    {
        var dir = Directory.CreateTempSubdirectory("geardetails_");
        var defs = Directory.CreateDirectory(Path.Combine(dir.FullName, "Definitions.JSON"));
        foreach (var file in Directory.GetFiles(Path.Combine(Root, "Definitions.JSON")))
            File.Copy(file, Path.Combine(defs.FullName, Path.GetFileName(file)));
        return dir;
    }

    /// <summary>
    /// Review of F2a (the one-law scan's false positive): the spec's literal <c>a.fringe</c> row, loaded through the game's
    /// whole <c>Load(root)</c>, gives ZERO notices. A module row's size block (and a call's <c>params</c>) is the module
    /// schema's own sizes, linted per module by the extension loader; a two-number list there is a range, so the cross-file
    /// scan's "second tier constant" shape test never reads one. The scan stays narrow, never blind: in the same extension a
    /// tier-named list OUTSIDE a module row and a call's params, a typed tier row inside a size block, and a library fact
    /// typed in a size block are each still one line, by path.
    /// </summary>
    [Fact]
    public void AModuleSizeRangeIsNotASecondTierConstant()
    {
        var dir = ShippedCopy();
        try
        {
            var armorPath = Path.Combine(dir.FullName, "Definitions.JSON", GearDetailsConfig.ArmorFileName);
            File.WriteAllText(armorPath, $$"""{ "modules": { "a.fringe": {{SpecFringeRow}} } }""");
            var (cfg, warning, notices) = GearDetailsConfig.Load(dir.FullName, Families12);
            Assert.NotNull(cfg);
            Assert.Null(warning);
            Assert.Empty(notices);
            Assert.True(cfg!.Modules.ContainsKey("a.fringe"));
            Assert.Equal(new[] { 0.040, 0.070 }, cfg.Modules["a.fringe"].Worn!["length"]!.AsArray().Select(n => n!.GetValue<double>()));
            Assert.Empty(GearDetailsConfig.LintGearFiles(dir.FullName));

            // Narrow, never blind: the same file with three real breaks beside two legitimate ranges.
            var fringe = J(SpecFringeRow);
            var worn = fringe["params"]!["worn"]!.AsObject();
            worn["proudMin"] = 0.015;                                                              // a library fact
            worn["curl"] = J("""{ "axis": "density", "type": "lerp", "v": [1.0, 2.5] }""");     // a tier row
            var ext = new JsonObject
            {
                ["modules"] = new JsonObject { ["a.fringe"] = fringe },
                ["trimKits"] = J("""
                    { "a.edge.fur": { "density": [1.0, 2.5], "material": "fur",
                                      "calls": [ { "m": "a.fringe", "variant": "fur", "params": { "length": [0.040, 0.060] } } ] } }
                    """),
            };
            File.WriteAllText(armorPath, ext.ToJsonString());
            var errors = GearDetailsConfig.LintGearFiles(dir.FullName);
            Assert.Collection(errors,
                e => Assert.StartsWith("error: gear-details.armor.json modules.a.fringe.params.worn.proudMin: 'proudMin' is the detail library's fact", e),
                e => Assert.StartsWith("error: gear-details.armor.json modules.a.fringe.params.worn.curl: a tier row outside", e),
                e => Assert.StartsWith("error: gear-details.armor.json trimKits.a.edge.fur.density: a second tier constant", e));
            Assert.DoesNotContain(errors, e => e.Contains(".length", StringComparison.Ordinal));
        }
        finally { dir.Delete(recursive: true); }
    }

    /// <summary>
    /// Review of F2a (the duplicate-key throw): .NET builds a parsed JsonObject's dictionary lazily, so a key written
    /// twice parses without complaint and throws ArgumentException on the first read, past any <c>catch (JsonException)</c>.
    /// The loader's contract is "errors are returned, never thrown" (spec 4.6), and gear-details.json is strict (spec
    /// 3.8.19.1): a duplicate key, at any depth, is an unparseable file. The shared file gives no library and one warning;
    /// an extension is refused whole; another gear file is skipped by the cross-file scan (its own loader reports it).
    /// None of them throws, through Parse, through LintGearFiles or through the game's Load(root).
    /// </summary>
    [Fact]
    public void ADuplicateKeyIsAnUnparseableFileNeverAThrow()
    {
        var shared = ShippedText(GearDetailsConfig.FileName);
        const string levels = "\"levels\": { \"hTiles\": 6,";
        Assert.Contains(levels, shared, StringComparison.Ordinal);
        var sharedDup = shared.Replace(levels, "\"levels\": { \"hTiles\": 6, \"hTiles\": 6,", StringComparison.Ordinal);
        const string armorDup = """{ "modules": {}, "trimKits": { "a.edge.x": { "material": "mail", "material": "mail", "calls": [] } } }""";

        var (none, w0, n0) = GearDetailsConfig.Parse(sharedDup, null, null, Lint.Value);
        Assert.Null(none);
        Assert.Contains("would not load", w0, StringComparison.Ordinal);
        Assert.Contains(n0, e => e.StartsWith("error: gear-details.json (root): not valid JSON", StringComparison.Ordinal)
                                 && e.Contains("hTiles", StringComparison.Ordinal));

        var (cfg, w1, n1) = With(armorText: armorDup);
        Assert.NotNull(cfg);
        Assert.Contains("gear-details.armor.json was refused whole", w1, StringComparison.Ordinal);
        var only = Assert.Single(n1);
        Assert.StartsWith("error: gear-details.armor.json (root): not valid JSON", only, StringComparison.Ordinal);
        Assert.Contains("material", only, StringComparison.Ordinal);

        var dir = ShippedCopy();
        try
        {
            var defs = Path.Combine(dir.FullName, "Definitions.JSON");
            var models = File.ReadAllText(Path.Combine(defs, "weapon-models.json"));
            File.WriteAllText(Path.Combine(defs, "weapon-models.json"), "{ \"zz\": { \"hold\": 1, \"hold\": 1 }," + models.TrimStart()[1..]);
            Assert.Empty(GearDetailsConfig.LintGearFiles(dir.FullName));
            var (ok, w2, n2) = GearDetailsConfig.Load(dir.FullName, Families12);
            Assert.NotNull(ok);
            Assert.Null(w2);
            Assert.Empty(n2);

            File.WriteAllText(Path.Combine(defs, GearDetailsConfig.ArmorFileName), armorDup);
            var (kept, w3, _) = GearDetailsConfig.Load(dir.FullName, Families12);
            Assert.NotNull(kept);
            Assert.Contains("gear-details.armor.json was refused whole", w3, StringComparison.Ordinal);

            File.WriteAllText(Path.Combine(defs, GearDetailsConfig.FileName), sharedDup);
            var (gone, w4, _) = GearDetailsConfig.Load(dir.FullName, Families12);
            Assert.Null(gone);
            Assert.Contains("would not load", w4, StringComparison.Ordinal);
        }
        finally { dir.Delete(recursive: true); }
    }

    // ---- the reserved words and the frozen vocabularies ---------------------------------------------------------

    /// <summary>
    /// The words gear must never wear (T-D7, C2), read from the shipped tables and typed here: the 18 glyph names
    /// (the engine's DecorGlyphs.Glyph, which Core cannot see: the gear-looks table's 17 values and its miss glyph must
    /// be exactly these), the 17 glyph families, the 8 emblem shapes, the 26 element shape words and the 20 sibling
    /// words. Then every frozen word the Foundation itself owns (the 20 module kinds, the 9 layer kinds, the 12 motifs)
    /// is free of all of them, so no fixed vocabulary can ever trip the lint the tracks' rows are held to.
    /// </summary>
    [Fact]
    public void TheReservedWordsAreTheShippedTables()
    {
        var r = Lint.Value.Reserved;
        Assert.Equal(new[] { "Chevron", "Clot", "Comma", "Curl", "Dash", "Flake", "Fork", "Hoop", "Orb", "Petal", "Plate", "Puff",
                             "Shard", "Star", "Strand", "Teardrop", "Tongue", "Zigzag" }, r.Glyphs);
        Assert.Equal(17, r.GlyphFamilies.Count);
        Assert.Equal(new[] { "chevron", "circle", "crescent", "cross", "diamond", "square", "star", "triangle" }, r.EmblemShapes);
        Assert.Equal(26, r.ShapeWords.Count);
        Assert.Contains("wave", r.ShapeWords);
        Assert.Contains("crescent", r.ShapeWords);
        Assert.Equal(new[] { "bloom", "bolt", "crack", "crystal", "drip", "dust", "flame", "glow", "hexshell", "mist", "none", "ripple",
                             "rot", "sediment", "stars", "streak", "swirl", "vines", "wake", "wisp" }, r.SiblingWords);
        foreach (var word in GearGrammar.ModuleKinds.Concat(GearGrammar.LayerKinds).Concat(GearGrammar.Motifs))
            Assert.Null(r.Collision(word));
        Assert.Equal("the glyph 'Chevron'", r.Collision("CHEVRON"));
        Assert.Equal("the emblem shape 'crescent'", r.Collision("w.crescent"));
        Assert.Equal("the element shape word 'jagged'", r.Collision("w.jagged"));
        Assert.Equal("the sibling word 'flame'", r.Collision("a.Flame"));
    }

    /// <summary>T53's library half: two loads give the same rows and the same notices, and the rows read the same from
    /// eight threads at once (every JSON node is materialised at load, so no lazy first read races).</summary>
    [Fact]
    public void TheLibraryIsDeterministicAcrossLoadsAndThreads()
    {
        static string Text(GearDetailsConfig c)
            => string.Join("\n", c.Modules.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv =>
                   kv.Key + "|" + string.Join(",", kv.Value.VariantWords.Select(w => w + "=" + kv.Value.Variants[w].ToJsonString()))
                   + "|" + kv.Value.Worn?.ToJsonString() + "|" + kv.Value.Held?.ToJsonString()));
        var a = GearDetailsConfig.Load(Root, Families12).Config!;
        var b = GearDetailsConfig.Load(Root, Families12).Config!;
        Assert.Equal(Text(a), Text(b));
        var reads = new string[8];
        Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i => reads[i] = Text(b));
        Assert.All(reads, r => Assert.Equal(Text(a), r));
    }
}
