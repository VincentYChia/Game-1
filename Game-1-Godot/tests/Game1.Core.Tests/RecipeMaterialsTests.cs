using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Game1.Core.Content;
using Game1.Core.Data;
using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// F7 (PLAN_DELTA rev 3 row F7, section 3): every content material is a palette row, and an item's materials are read
/// from its RECIPE, never from its id. The done-when, one test each:
/// - every shipped equipment item's materials come from its recipe, with no notice (and iron_chestplate is an iron_ingot
///   field, a beetle_carapace second plate and a wolf_pelt strap);
/// - fire_crystal_staff reads mithril (the field) and fire_crystal (the gem);
/// - an item with no recipe falls back to its tier's default with exactly one notice;
/// - no code reads an item id for a look (a grep test, red on a fixture line);
/// plus the coverage lint (every one of the 77 content materials has a row whose swatch and finish are palette keys, red
/// on a removed row and a bad swatch), the invented item's placed materials (read exactly as a recipe's), and request
/// F3-5 (the palette's category table is bound at load: categoryRoles.metal spelt metall throws naming the row), and a
/// role two categories share going to the larger quantity (review rv-S2.F7 finding 8).
///
/// The mutation that turns each red: rank across categories instead of within (fire_crystal x8 would take the field from
/// mithril x2); read the item id's first token (fire_crystal_staff would be "fire", no material); drop the tier default's
/// notice; delete a row; skip BindCategories in the constructor.
/// </summary>
public class RecipeMaterialsTests
{
    private readonly ITestOutputHelper _out;

    public RecipeMaterialsTests(ITestOutputHelper output) => _out = output;

    private static string Root => LookConfigTests.Root;

    /// <summary>The content as the game boots it (CombatWorld, GameEquipment): the base files plus every installed
    /// update, so the five Update-1 weapons have their recipes.</summary>
    private static readonly Lazy<(MaterialDatabase Materials, RecipeDatabase Recipes)> Content = new(() =>
    {
        var materials = new MaterialDatabase();
        materials.LoadFromFiles(Root);
        var recipes = new RecipeDatabase();
        recipes.LoadFromFiles(Root);
        UpdateLoader.LoadAll(Root, new EquipmentDatabase(), new SkillDatabase(), materials, recipes, new TitleDatabase());
        return (materials, recipes);
    });

    private static MaterialPaletteConfig Palette => MaterialPaletteConfig.Load(Root).Config;

    private static RecipeMaterialsConfig Config()
    {
        var (cfg, warning, notices) = RecipeMaterialsConfig.Load(Root);
        Assert.Null(warning);
        Assert.Empty(notices);
        return cfg;
    }

    private static RecipeMaterials Reader(RecipeMaterialsConfig? cfg = null, MaterialPaletteConfig? palette = null)
        => new(Content.Value.Recipes, Content.Value.Materials.Materials.Values, palette ?? Palette, cfg ?? Config());

    private static IReadOnlyList<EquipmentItem> ShippedEquipment()
        => GameEquipment.Booted.Value.Items.Keys.OrderBy(k => k, StringComparer.Ordinal).Select(GameEquipment.Item).ToList();

    private static string Line(EquipmentItem item, ItemMaterials m)
        => $"[recipe] {item.ItemId,-26} {m.Source,-40} field {m.Field.MaterialId}->{m.Swatch} | " +
           string.Join(" ", m.Roles.Select(r => $"{r.Role}:{r.Material.MaterialId}->{r.Material.Swatch}"));

    // ---- the done-when ---------------------------------------------------------------------------------------------

    /// <summary>TEXT GATE (fixed before measuring): all 38 shipped equipment items (6 armour, 15 weapons, 1 shield, 13
    /// tools, 3 accessories) read their materials from a recipe, none from the tier default, with zero notices.</summary>
    [Fact]
    public void EveryShippedEquipmentItemReadsItsRecipe()
    {
        var reader = Reader();
        Assert.Empty(reader.LoadNotices);
        var items = ShippedEquipment();
        var fromRecipe = 0;
        foreach (var item in items)
        {
            var m = reader.For(item);
            _out.WriteLine(Line(item, m));
            Assert.StartsWith("recipe ", m.Source, StringComparison.Ordinal);
            Assert.False(m.FromTierDefault, item.ItemId);
            Assert.Empty(m.Notices);
            Assert.NotEqual("unknown", m.Swatch);
            Assert.All(m.Inputs, i => Assert.NotEqual("unknown", i.Swatch));
            fromRecipe++;
        }
        _out.WriteLine($"[gate] shipped equipment items {items.Count} (expected 38); read from a recipe {fromRecipe}; notices 0");
        Assert.Equal(38, items.Count);
        Assert.Equal(38, fromRecipe);
    }

    /// <summary>The delta's worked example: iron_chestplate is iron_ingot x7 (metal: the field), beetle_carapace x6
    /// (monster_drop with carapace: the second plate) and wolf_pelt x5 (monster_drop with leather: the strap).</summary>
    [Fact]
    public void IronChestplateIsAnIronFieldACarapacePlateAndAWolfPeltStrap()
    {
        var m = Reader().For(GameEquipment.Item("iron_chestplate"));
        _out.WriteLine(Line(GameEquipment.Item("iron_chestplate"), m));
        Assert.Equal(("iron_ingot", "iron"), (m.Field.MaterialId, m.Swatch));
        Assert.Equal(("beetle_carapace", "chitin"), (m.Top("second")!.MaterialId, m.Top("second")!.Swatch));
        Assert.Equal(("wolf_pelt", "leather"), (m.Top("strap")!.MaterialId, m.Top("strap")!.Swatch));
        Assert.Equal(new[] { "metal", "monster_drop", "monster_drop" }, m.Inputs.Select(i => i.Category));
        // Within monster_drop the inputs are ranked by quantity: the carapace (6) before the pelt (5).
        Assert.Equal(new[] { "beetle_carapace", "wolf_pelt" }, m.InCategory("monster_drop").Select(i => i.MaterialId));
    }

    /// <summary>fire_crystal_staff (fire_crystal x8, ironwood_plank x4, mithril_ingot x2, phoenix_ash x3): the field is
    /// the mithril, because the field is ranked within the metal category, never against the crystals; the gem is
    /// fire_crystal, the elemental the recipe uses most; the haft is the ironwood. Its id names no material at all.</summary>
    [Fact]
    public void FireCrystalStaffReadsMithrilAndFireCrystal()
    {
        var item = GameEquipment.Item("fire_crystal_staff");
        var m = Reader().For(item);
        _out.WriteLine(Line(item, m));
        Assert.Equal(("mithril_ingot", "mithril"), (m.Field.MaterialId, m.Swatch));
        Assert.Equal("fire_crystal", m.Top("gem")!.MaterialId);
        Assert.Equal(new[] { "fire_crystal", "phoenix_ash" }, m.InCategory("elemental").Select(i => i.MaterialId));
        Assert.Equal(("ironwood_plank", "wood_dark"), (m.Top("haft")!.MaterialId, m.Top("haft")!.Swatch));
        Assert.Equal(new[] { "fire", "elemental", "common" }.Order(), m.Top("gem")!.Tags.Order());
    }

    /// <summary>An item with no recipe is drawn in its tier's default material, with exactly ONE notice naming the
    /// item, the tier and the default; a fractional tier takes the floor (2.7 is tier 2), an out-of-range one the clamp.</summary>
    [Fact]
    public void AnItemWithNoRecipeFallsBackToItsTierDefaultWithOneNotice()
    {
        var reader = Reader();
        var cfg = Config();
        foreach (var (tier, step) in new[] { (1.0, 1), (2.7, 2), (3.0, 3), (4.0, 4), (9.0, 4), (0.0, 1) })
        {
            var item = new EquipmentItem { ItemId = "zz_no_recipe", Name = "zz", Tier = tier, Rarity = "common", Slot = "chestplate" };
            var m = reader.For(item);
            Assert.True(m.FromTierDefault);
            Assert.Equal("tier default", m.Source);
            Assert.Equal(cfg.TierDefaults[step], m.Field.MaterialId);
            var notice = Assert.Single(m.Notices);
            Assert.Contains("zz_no_recipe has no recipe", notice, StringComparison.Ordinal);
            Assert.Contains($"tier {step} default material '{cfg.TierDefaults[step]}'", notice, StringComparison.Ordinal);
            _out.WriteLine($"[default] tier {tier} -> {m.Field.MaterialId} ({m.Swatch}): {notice}");
        }
        // GearLook's no-recipe route reads the same rule: tier 3 is adamantine_ingot's swatch, with one notice.
        var notices = new List<string>();
        var swatch = GearLook.MaterialOf(new EquipmentItem { ItemId = "zz_no_recipe", Name = "zz", Tier = 3, Rarity = "common", Slot = "chestplate" },
                                         LookTestKit.Shipped.Value, notices);
        Assert.Equal(RecipeMaterials.TierDefault(cfg, Palette, 3).Swatch, swatch);
        Assert.Single(notices);
    }

    /// <summary>A recipe none of whose inputs takes a colour role (a fixture: only an unknown id) is the tier default
    /// too, with one notice for the input and one for the fallback; it never borrows a colour.</summary>
    [Fact]
    public void ARecipeThatRoutesNothingIsTheTierDefaultAndSaysSo()
    {
        var placed = new JsonArray { new JsonObject { ["materialId"] = "no_such_material", ["quantity"] = 3 } };
        var m = Reader().ForPlaced(placed, 2, "zz_invented");
        Assert.True(m.FromTierDefault);
        Assert.Equal(2, m.Notices.Count);
        Assert.Contains(m.Notices, n => n.Contains("'no_such_material' is not a content material", StringComparison.Ordinal));
    }

    /// <summary>An invented item (the LLM's JSON has no material either) colours by its placed materials, read exactly
    /// as a recipe's inputs are: the same inputs in another order give the same materials as the hand-written item.</summary>
    [Fact]
    public void AnInventedItemReadsItsPlacedMaterialsLikeARecipe()
    {
        var reader = Reader();
        var shipped = reader.For(GameEquipment.Item("iron_chestplate"));
        var placed = new JsonArray
        {
            new JsonObject { ["materialId"] = "wolf_pelt", ["quantity"] = 2 },
            new JsonObject { ["materialId"] = "iron_ingot", ["quantity"] = 7 },
            new JsonObject { ["materialId"] = "beetle_carapace", ["quantity"] = 6 },
            new JsonObject { ["materialId"] = "wolf_pelt", ["quantity"] = 3 },   // two placements of one material sum
        };
        var invented = reader.ForPlaced(placed, 2, "invented_frost_cuirass");
        Assert.Equal("placed", invented.Source);
        Assert.Empty(invented.Notices);
        Assert.Equal(shipped.Inputs.Select(i => (i.MaterialId, i.Quantity, i.Role, i.Swatch)),
                     invented.Inputs.Select(i => (i.MaterialId, i.Quantity, i.Role, i.Swatch)));
        // A metal the recipe swaps in recolours the field and nothing else (MOD-4's "a new material row recolours").
        placed[1]!["materialId"] = "steel_ingot";
        var steel = reader.ForPlaced(placed, 2, "invented_steel_cuirass");
        Assert.Equal("steel", steel.Swatch);
        Assert.Equal(shipped.Top("strap")!.Swatch, steel.Top("strap")!.Swatch);
    }

    /// <summary>A role two categories route to (gem: an elemental, or a monster_drop tagged ancient) is won by quantity
    /// across both, never by the category whose name sorts first: golem_core x5 beats fire_crystal x1, fire_crystal x8
    /// beats golem_core x3, and with no metal the field falls to that same top gem. The inputs themselves stay ranked
    /// within each category. Red if Top reads the category-first order (elemental would win both).</summary>
    [Fact]
    public void ARoleSharedByTwoCategoriesGoesToTheLargerQuantity()
    {
        var reader = Reader();
        JsonArray Placed(int crystal, int core) =>
        [
            new JsonObject { ["materialId"] = "fire_crystal", ["quantity"] = crystal },
            new JsonObject { ["materialId"] = "golem_core", ["quantity"] = core },
        ];
        var moreCore = reader.ForPlaced(Placed(1, 5), 3, "zz_core_amulet");
        var moreCrystal = reader.ForPlaced(Placed(8, 3), 3, "zz_crystal_amulet");
        _out.WriteLine($"[shared-role] gem x1 crystal / x5 core: {moreCore.Top("gem")!.MaterialId}; x8 / x3: {moreCrystal.Top("gem")!.MaterialId}");
        Assert.Equal(new[] { "elemental", "monster_drop" }, moreCore.Inputs.Select(i => i.Category));
        Assert.Equal("golem_core", moreCore.Top("gem")!.MaterialId);
        Assert.Equal("golem_core", moreCore.Field.MaterialId);
        Assert.Equal("fire_crystal", moreCrystal.Top("gem")!.MaterialId);
        Assert.Equal("fire_crystal", moreCrystal.Field.MaterialId);
        Assert.Equal(new[] { ("gem", "golem_core") }, moreCore.Roles.Select(r => (r.Role, r.Material.MaterialId)));
    }

    // ---- the coverage lint -----------------------------------------------------------------------------------------

    /// <summary>TEXT GATE (fixed before measuring): every one of the 77 content materials of items-materials-1.JSON has a
    /// row; every row's swatch is a palette materials key and its finish a named finish or class word; zero load notices.
    /// Red on a fixture with one row removed and one with a swatch no palette has.</summary>
    [Fact]
    public void EveryContentMaterialIsAPaletteRow()
    {
        var cfg = Config();
        var palette = Palette;
        var raw = JsonNode.Parse(File.ReadAllText(Path.Combine(Root, "items.JSON", "items-materials-1.JSON")))!.AsObject();
        var ids = raw.Where(kv => kv.Value is JsonArray).SelectMany(kv => kv.Value!.AsArray().OfType<JsonObject>())
                     .Select(o => (string?)o["materialId"]).Where(s => s is not null).Select(s => s!).ToHashSet(StringComparer.Ordinal);
        var missing = ids.Where(id => !cfg.Rows.ContainsKey(id)).ToList();
        var badSwatch = cfg.Rows.Values.Where(r => !palette.Materials.ContainsKey(r.Swatch)).Select(r => r.MaterialId).ToList();
        _out.WriteLine($"[gate] content materials {ids.Count} (expected 77); rows {cfg.Rows.Count}; missing {missing.Count}; " +
                       $"bad swatch {badSwatch.Count}; swatches used {cfg.Rows.Values.Select(r => r.Swatch).Distinct().Count()} of {palette.Materials.Count}");
        Assert.Equal(77, ids.Count);
        Assert.Empty(missing);
        Assert.Empty(badSwatch);
        Assert.Empty(Reader(cfg).LoadNotices);

        var rows = cfg.Rows.Where(kv => kv.Key != "etherion_ingot").ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        var removed = Reader(new RecipeMaterialsConfig { Rows = rows, FieldFallback = cfg.FieldFallback, TierDefaults = cfg.TierDefaults });
        Assert.Contains(removed.LoadNotices, n => n.Contains("'etherion_ingot' has no recipeMaterials row", StringComparison.Ordinal));
        var bad = new Dictionary<string, MaterialRow>(cfg.Rows, StringComparer.Ordinal) { ["iron_ingot"] = cfg.Rows["iron_ingot"] with { Swatch = "irn" } };
        var badReader = Reader(new RecipeMaterialsConfig { Rows = bad, FieldFallback = cfg.FieldFallback, TierDefaults = cfg.TierDefaults });
        Assert.Contains(badReader.LoadNotices, n => n.Contains("rows.iron_ingot.swatch 'irn'", StringComparison.Ordinal));
        // ...and an item made of the broken row draws the marked miss, never a borrowed colour.
        Assert.Equal("unknown", badReader.For(GameEquipment.Item("iron_boots")).Swatch);
    }

    /// <summary>The block reads strictly: an unknown key is a notice; a tier default missing for a tier, a wrong type
    /// and a palette with no block at all throw naming the key path (a missing block would leave every item to the
    /// tier defaults with nothing said).</summary>
    [Fact]
    public void TheBlockReadsStrictly()
    {
        JsonObject Shipped() => LookConfigTests.ShippedJson(MaterialPaletteConfig.FileName);
        var extra = Shipped();
        extra["recipeMaterials"]!["rows"]!["iron_ingot"]!["sheen"] = 0.5;
        Assert.Contains(RecipeMaterialsConfig.Parse(extra.ToJsonString()).Notices, n => n.StartsWith("recipeMaterials.rows.iron_ingot.sheen", StringComparison.Ordinal));
        var noTier = Shipped();
        noTier["recipeMaterials"]!["tierDefaults"]!.AsObject().Remove("3");
        Assert.Contains("tierDefaults.3", Assert.Throws<FormatException>(() => RecipeMaterialsConfig.Parse(noTier.ToJsonString())).Message, StringComparison.Ordinal);
        var badHex = Shipped();
        badHex["recipeMaterials"]!["rows"]!["iron_ingot"]!["tarnish"] = "rust";
        Assert.Contains("rows.iron_ingot.tarnish", Assert.Throws<FormatException>(() => RecipeMaterialsConfig.Parse(badHex.ToJsonString())).Message, StringComparison.Ordinal);
        var none = Shipped();
        none.Remove("recipeMaterials");
        Assert.Throws<FormatException>(() => RecipeMaterialsConfig.Parse(none.ToJsonString()));
        // The embedded copy is the shipped block (F0: a missing file draws what the shipped one does).
        Assert.Equal(Config().Rows.OrderBy(kv => kv.Key, StringComparer.Ordinal), RecipeMaterialsConfig.BuiltIn.Rows.OrderBy(kv => kv.Key, StringComparer.Ordinal));
        // ... all of it: GearLook's no-hint route reads the tier defaults from this embedded copy (it has no context block
        // yet, request F7-1), so they and the field fallback are held equal to the loaded file too.
        Assert.Equal(Config().TierDefaults, RecipeMaterialsConfig.BuiltIn.TierDefaults);
        Assert.Equal(Config().FieldFallback, RecipeMaterialsConfig.BuiltIn.FieldFallback);
    }

    // ---- request F3-5: the category table is bound where the material chain loads ---------------------------------

    /// <summary>Request F3-5: building the reader binds the palette's categoryRoles to the content, so a renamed category
    /// is a LOAD error naming the row (it would otherwise route nothing, silently); the shipped palette loads clean.</summary>
    [Fact]
    public void AMisspeltCategoryRowIsALoadErrorOfTheReader()
    {
        Assert.Empty(Reader().LoadNotices);
        var j = LookConfigTests.ShippedJson(MaterialPaletteConfig.FileName);
        var rows = j["categoryRoles"]!.AsObject();
        var metal = rows["metal"]!.DeepClone();
        rows.Remove("metal");
        rows["metall"] = metal;
        var mutated = MaterialPaletteConfig.Parse(j.ToJsonString());
        var e = Assert.Throws<InvalidDataException>(() => Reader(palette: mutated));
        _out.WriteLine("[F3-5] " + e.Message);
        Assert.Contains("categoryRoles.metall", e.Message, StringComparison.Ordinal);
    }

    // ---- the grep test: no code reads an item id for a look --------------------------------------------------------

    /// <summary>
    /// The patterns that read a material, a row or any look fact OUT OF an item id: splitting or searching the id
    /// (its first token was the material, its words were tag rows), and gear-looks.json's two id-word tables
    /// (materialOverrides is keyed by item ids; materialTokens maps an id's words to materials). What is NOT a read for a
    /// look: the recipe join (a recipe's outputId is the item's id, matched whole), a hash seed (LookHash.Pick of the id
    /// picks a variant, it reads no fact), a notice's text, and D66's preview protocol (a preview id is the loadout's
    /// encoding of family, tier and material, never an item's id; GearLook.TryPreview is its one parser).
    /// </summary>
    private const string IdOps =
        @"\s*(?:\.\s*(?:IndexOf|LastIndexOf|Split|Contains|EndsWith|StartsWith|Substring)\s*\(|\[\s*\.\.)";

    private static readonly Regex IdRead = new(
        @"(?:\bitem\.ItemId|\bItemId|\bitemId)" + IdOps +
        @"|Tokens\s*\(\s*item\.ItemId\s*\)" +
        @"|\.Gear\.MaterialOverrides\b|\.Gear\.MaterialTokens\b",
        RegexOptions.Compiled);

    /// <summary>
    /// A local that holds an item's id: <c>var id = item.ItemId;</c> (the removed first-token rule's own shape: it split
    /// <c>id</c>, never <c>item.ItemId</c>), <c>string s = itemId ?? ""</c>, or a copy of such a local. Group 1 is the new
    /// name, group 2 the last word of what it copies, which must be ItemId, itemId or a name already collected.
    /// </summary>
    private static readonly Regex AliasAssign = new(
        @"\b(?:var|string\??)\s+(\w+)\s*=\s*(?:\w+\s*\??\.\s*)*(\w+)\s*(?:;|\?\?|\+)", RegexOptions.Compiled);

    /// <summary>A parameter named id or itemId on a method that also takes an EquipmentItem (the item's id handed in
    /// beside it). <c>string itemId</c> anywhere is already caught by name.</summary>
    private static readonly Regex ItemParam = new(
        @"\bEquipmentItem\b[^)]*\bstring\s+(id|itemId)\b|\bstring\s+(id|itemId)\b[^)]*\bEquipmentItem\b", RegexOptions.Compiled);

    /// <summary>
    /// The id reads of one file's lines: <see cref="IdRead"/>, plus the split, search and slice patterns applied to
    /// every alias of an item id the file declares (<see cref="AliasAssign"/>, followed to a fixed point, and
    /// <see cref="ItemParam"/>). The aliases are collected per FILE, not per method: wider than the C# scope, so a
    /// name reused for something else can only add a line to look at, never hide a read.
    /// </summary>
    internal static List<string> ScanLines(IReadOnlyList<string> lines)
    {
        var code = lines.Select(l => l.Trim())
                        .Select(l => (Line: l, Code: l.StartsWith("//", StringComparison.Ordinal) ? "" : StripStrings(l)))
                        .ToList();
        var aliases = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (_, c) in code)
            foreach (Match m in ItemParam.Matches(c))
                aliases.Add(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
        for (var grew = true; grew;)
        {
            grew = false;
            foreach (var (_, c) in code)
                foreach (Match m in AliasAssign.Matches(c))
                {
                    var from = m.Groups[2].Value;
                    if ((from == "ItemId" || from == "itemId" || aliases.Contains(from)) && aliases.Add(m.Groups[1].Value)) grew = true;
                }
        }
        var aliased = aliases.Count == 0 ? null
            : new Regex(@"\b(?:" + string.Join("|", aliases.Select(Regex.Escape)) + @")\b" + IdOps);
        return code.Where(x => x.Code.Length > 0 && (IdRead.IsMatch(x.Code) || aliased?.IsMatch(x.Code) == true))
                   .Select(x => x.Line).ToList();
    }

    /// <summary>D66's preview protocol, the one id parse that is not a look read (see <see cref="IdRead"/>).</summary>
    private static readonly string[] PreviewProtocol =
    [
        "if (itemId is null || !itemId.StartsWith(\"preview:\", StringComparison.Ordinal)) return false;",
        "var f = itemId.Split(':');",
    ];

    /// <summary>
    /// The reads that remain OUTSIDE F7's files, each routed by request F7-1 to the row that owns its file. A ratchet:
    /// the test is red when a new read appears anywhere AND when one of these is removed without this list shrinking, so
    /// the list is always exactly the code that still reads an item id for a look.
    /// </summary>
    private static readonly (string File, string Line)[] Routed =
    [
        // gear-details.json tagDetails "token:<w>" rows match the words of an item's id (PLAN_DELTA section 3: "never
        // read an item id for a look"); TagDetails.cs is the layered armor's, owned by the armour rows (request F7-1).
        ("src/Game1.Core/Looks/Layers/TagDetails.cs", "var tokens = Tokens(item.ItemId);"),
        ("src/Game1.Core/Looks/Layers/TagDetails.cs", "var words = itemId.Split('_');"),
    ];

    private static string GodotRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Game1.Godot.csproj")) && File.Exists(Path.Combine(d.FullName, "project.godot")))
                return d.FullName;
        throw new InvalidOperationException("the Game-1-Godot root was not found above " + AppContext.BaseDirectory);
    }

    /// <summary>Every code line (comments and notice text stripped) of the look code that <see cref="ScanLines"/> flags.</summary>
    internal static List<(string File, string Line)> IdReads(string godotRoot)
    {
        var found = new List<(string, string)>();
        var dirs = new[] { "src/Game1.Core/Looks", "scripts/people" };
        foreach (var dir in dirs)
        {
            var full = Path.Combine(godotRoot, dir);
            if (!Directory.Exists(full)) continue;
            foreach (var path in Directory.GetFiles(full, "*.cs", SearchOption.AllDirectories).OrderBy(p => p, StringComparer.Ordinal))
            {
                var rel = Path.GetRelativePath(godotRoot, path).Replace('\\', '/');
                foreach (var line in ScanLines(File.ReadAllLines(path)).Where(l => !PreviewProtocol.Contains(l)))
                    found.Add((rel, line));
            }
        }
        return found;
    }

    /// <summary>The line with its interpolated and plain string literals emptied, so a notice that SAYS an id is never
    /// taken for code that reads one. A line comment after the code is dropped too.</summary>
    internal static string StripStrings(string line)
    {
        var s = Regex.Replace(line, "\\$?@?\"(?:[^\"\\\\]|\\\\.)*\"", "\"\"");
        var cut = s.IndexOf("//", StringComparison.Ordinal);
        return cut < 0 ? s : s[..cut];
    }

    [Fact]
    public void NoCodeReadsAnItemIdForALook()
    {
        var found = IdReads(GodotRoot());
        foreach (var (file, line) in found) _out.WriteLine($"[idread] {file}: {line}");
        var unrouted = found.Where(f => !Routed.Contains(f)).ToList();
        var stale = Routed.Where(r => !found.Contains(r)).ToList();
        _out.WriteLine($"[gate] id reads in the look code {found.Count}; routed (request F7-1) {found.Count - unrouted.Count}; " +
                       $"unrouted {unrouted.Count} (expected 0); stale routed entries {stale.Count} (expected 0)");
        Assert.Empty(unrouted);
        Assert.Empty(stale);
        // GearLook, the material chain F7 owns, reads none.
        Assert.DoesNotContain(found, f => f.File.EndsWith("/GearLook.cs", StringComparison.Ordinal) || f.File.EndsWith("/RecipeMaterials.cs", StringComparison.Ordinal));

        // Red on a fixture: the rule F7 removed, the override map, and an id-word tag row are each caught; the join, a
        // seed and a notice are not. The removed rule is held by its EXACT lines (GearLook.cs before F7, lines 261 and
        // 267-268): it split a local alias, never item.ItemId, so only the alias-following scan can see it.
        string[] removed =
        [
            "var id = item.ItemId;",
            "var cut = id.IndexOf('_');",
            "var token = cut < 0 ? id : id[..cut];",
        ];
        Assert.Equal(removed[1..], ScanLines(removed));
        // A copy of the alias, and an id handed in beside its item, are followed too.
        Assert.Equal(new[] { "var w = s.Split('_');" }, ScanLines(new[] { "string? s = id ?? \"\";", "var id = item.ItemId;", "var w = s.Split('_');" }));
        Assert.Equal(new[] { "var t = id[..3];" }, ScanLines(new[] { "static string Of(EquipmentItem item, string id)", "var t = id[..3];" }));
        // The same lines with an id that is not an item's are not flagged: the scan follows where the value came from.
        Assert.Empty(ScanLines(new[] { "var id = family;", "var cut = id.IndexOf('_');" }));
        Assert.Matches(IdRead, StripStrings("else if (ctx.Gear.MaterialOverrides.TryGetValue(id, out var over)) material = over;"));
        Assert.Matches(IdRead, StripStrings("var words = item.ItemId.Split('_');"));
        Assert.DoesNotMatch(IdRead, StripStrings("if (ctx.MaterialHints.TryGetValue(id, out var hint)) return PaletteKey(hint, id, ctx, notices);"));
        Assert.DoesNotMatch(IdRead, StripStrings("var variant = LookHash.Pick(item.ItemId + \":held\", 3);"));
        Assert.DoesNotMatch(IdRead, StripStrings("notices.Add($\"[looks] {item.ItemId.Split('_')[0]} ...\");"));
        // ... and stay unflagged with an alias in scope: the join through it, a seed of it, a notice naming it.
        Assert.Empty(ScanLines(new[]
        {
            "var id = item.ItemId;",
            "if (ctx.MaterialHints.TryGetValue(id, out var hint)) return PaletteKey(hint, id, ctx, notices);",
            "var variant = LookHash.Pick(id + \":held\", 3);",
            "notices?.Add($\"[looks] {id.Split('_')[0]} has no recipe\");",
        }));
    }
}
