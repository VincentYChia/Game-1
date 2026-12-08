using System.Text.Json.Nodes;
using Game1.Core.Content;
using Game1.Core.Looks;
using Game1.Core.Looks.Modifiers;
using Game1.Core.Tags;
using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// F9 ("One SurfaceColour resolver and one ItemFacts adapter, before W7"; audit MOD-A): <see cref="ItemFacts"/> is
/// the ONE reading of an item's JSON fields into <see cref="EntityFacts"/>, for whatever domain the caller names.
/// Before this row, H3's held path (<c>HeldFacts</c>) and F5's test-side fixture reader (<c>GearStackRowsTests
/// .ItemFields</c>) each carried their own copy, and W7's future worn adapter (LayerStack) would have been a third;
/// <see cref="Game1.Core.Tests.Modifiers.GearStackRowsTests"/>'s <c>ItemFields</c> now calls this class rather than
/// reading the fields itself (see <see cref="NoSecondItemFactsAdapter"/>).
/// </summary>
public class ItemFactsTests
{
    private static string Root => ContentPaths.TryGetContentRoot()!;
    private static ModifierCatalog Catalog() => ModifierCatalog.Load(Root, Modifiers.ModFixture.Rows);
    private static ItemFacts.Library Library() => new(TagRegistry.LoadFrom(Root));

    private static JsonObject Item(int tier, string rarity = "common", string[]? tags = null) => new()
    {
        ["itemId"] = "fixture", ["tier"] = tier, ["rarity"] = rarity,
        ["metadata"] = new JsonObject { ["tags"] = new JsonArray((tags ?? Array.Empty<string>()).Select(t => (JsonNode)t).ToArray()) },
    };

    [Fact]
    public void DomainIsTheCallersWordNeverHardcoded()
    {
        // The same Fields and Library, read at two different domains: only EntityFacts.Domain differs, proving the
        // domain is a parameter of ItemFacts.Of, never a constant one caller's name bakes in.
        var fields = ItemFacts.FieldsOf(Item(2));
        var lib = Library();
        var rows = Modifiers.ModFixture.Rows;
        var c = Catalog();
        var (held, _) = ItemFacts.Of("held", fields, lib, rows, c);
        var (worn, _) = ItemFacts.Of("worn", fields, lib, rows, c);
        var (placed, _) = ItemFacts.Of("placed", fields, lib, rows, c);
        Assert.Equal("held", held.Domain);
        Assert.Equal("worn", worn.Domain);
        Assert.Equal("placed", placed.Domain);
        // Every other fact (tier, grade, seed) is domain-blind: it comes from the fields alone.
        Assert.Equal(held.Tier, worn.Tier);
        Assert.Equal(held.GradeRung, worn.GradeRung);
        Assert.Equal(held.SeedKey, worn.SeedKey);
    }

    [Fact]
    public void TierReadsFromAHandBuiltFixtureAndFromParsedJsonAlike()
    {
        // Regression (found writing this row): a JsonObject built with an object initializer (`["tier"] = 3`, a C#
        // int) boxes a JsonValue<int>, which TryGetValue<double> alone does NOT read (it is not a parsed JsonElement
        // number, which supports either); FieldsOf tries int first, so a hand-built test fixture and a parsed item
        // record both carry their tier.
        var handBuilt = ItemFacts.FieldsOf(Item(3));
        Assert.Equal(3, handBuilt.Tier);
        var parsed = ItemFacts.FieldsOf(JsonNode.Parse("""{ "itemId": "fixture", "tier": 3, "rarity": "common" }""")!.AsObject());
        Assert.Equal(3, parsed.Tier);
        var parsedFloatLike = ItemFacts.FieldsOf(JsonNode.Parse("""{ "itemId": "fixture", "tier": 3.0, "rarity": "common" }""")!.AsObject());
        Assert.Equal(3, parsedFloatLike.Tier);
    }

    [Fact]
    public void AWeightWordComesFromTheTagLibraryNeverAHandList()
    {
        // The library's armor_type category is today exactly robes/light/medium/heavy (tag-definitions.JSON); every
        // one of them, not just the three a hand-written list might remember, becomes EntityFacts.Weight.
        var lib = Library();
        var tags = TagRegistry.LoadFrom(Root);
        var words = tags.Categories[ItemFacts.WeightCategory];
        Assert.NotEmpty(words);
        foreach (var w in words)
        {
            Assert.True(lib.IsWeight(w), $"'{w}' (armor_type) is not read as a weight word");
            var (facts, notices) = ItemFacts.Of("armor", ItemFacts.FieldsOf(Item(1, tags: new[] { w })), lib, Modifiers.ModFixture.Rows, Catalog());
            Assert.Equal(w, facts.Weight);
            Assert.DoesNotContain(notices, n => n.Contains("weight", StringComparison.OrdinalIgnoreCase));
        }
        Assert.False(lib.IsWeight("fire"), "a damage-type word must not read as a weight word");
    }

    [Fact]
    public void AddingAWordToAFixtureLibrarysWeightCategoryNeedsNoCodeChangeHere()
    {
        // A fixture tag library with an extra armor_type word: Library (ItemFacts's, not a hand list) picks it up
        // with no line of this file or of ItemFacts.cs touched.
        var dir = Path.Combine(Path.GetTempPath(), "f9_weight_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "Definitions.JSON"));
        try
        {
            var original = JsonNode.Parse(File.ReadAllText(Path.Combine(Root, "Definitions.JSON", "tag-definitions.JSON")))!.AsObject();
            var armor = (JsonArray)original["categories"]!["armor_type"]!.DeepClone();
            armor.Add("featherweight");
            original["categories"]!["armor_type"] = armor;
            File.WriteAllText(Path.Combine(dir, "Definitions.JSON", "tag-definitions.JSON"), original.ToJsonString());
            var lib = new ItemFacts.Library(TagRegistry.LoadFrom(dir));
            Assert.True(lib.IsWeight("featherweight"));
            Assert.True(lib.IsWeight("light"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void TheEquipmentItemOverloadReadsTheSameShapeOfFacts()
    {
        var item = new Game1.Core.Data.EquipmentItem
        {
            ItemId = "fx_equip", Name = "Fixture Equipment", Tier = 3, Rarity = "rare", Slot = "weapon",
            Tags = new List<string> { "weapon", "heavy" },
        };
        var fields = ItemFacts.FieldsOf(item);
        Assert.Equal("fx_equip", fields.ItemId);
        Assert.Equal(3, fields.Tier);
        Assert.Equal("rare", fields.Rarity);
        Assert.Contains("heavy", fields.MetadataTags);
        Assert.Empty(fields.AttributeElements);
        var (facts, _) = ItemFacts.Of("held", fields, Library(), Modifiers.ModFixture.Rows, Catalog());
        Assert.Equal("heavy", facts.Weight);
        Assert.Equal("fx_equip", facts.SeedKey);
    }

    // ---- no second adapter, enforced by source text ---------------------------------------------------------------

    private static readonly Lazy<string> GodotRoot = new(() =>
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "Game1.Godot.csproj")) && File.Exists(Path.Combine(d.FullName, "project.godot")))
                return d.FullName;
        throw new InvalidOperationException("the Game-1-Godot root (Game1.Godot.csproj + project.godot) was not found above " +
                                            AppContext.BaseDirectory);
    });

    [Fact]
    public void NoSecondItemFactsAdapter()
    {
        // The notice this adapter alone WRITES when a status word stands aside beside a presentation element
        // (F5-5): a second hand-written loop that collects element/status words from attributes[].element,
        // effectTags and metadata.tags and classifies them against the tag library would have to reinvent this
        // exact sentence to behave the same way, so its presence in PRODUCTION code (src/, scripts/) outside
        // ItemFacts.cs is the "third adapter" tell. tests/ is not scanned: a test legitimately ASSERTS this text
        // against the one adapter's output (GearStackRowsTests, ItemFactsTests itself), which is not a second build
        // of it.
        const string tell = "status.mark stands aside, so it shows nothing of its own";
        var hits = new List<string>();
        foreach (var sub in new[] { "src", "scripts" })
            foreach (var f in Directory.EnumerateFiles(Path.Combine(GodotRoot.Value, sub), "*.cs", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(GodotRoot.Value, f).Replace('\\', '/');
                if (rel.Contains("/bin/") || rel.Contains("/obj/") || rel.EndsWith("ItemFacts.cs", StringComparison.Ordinal)) continue;
                if (File.ReadAllText(f).Contains(tell, StringComparison.Ordinal)) hits.Add(rel);
            }
        Assert.True(hits.Count == 0, "a second reading of the status-beside-element rule outside ItemFacts.cs: " + string.Join(", ", hits));
    }
}
