using Game1.Core.Combat;
using Game1.Core.Content;
using Game1.Core.Data;
using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// Pins the presentation-only fields the body resolver reads off an
/// EnemyDefinition (build spec §9.1, W0A.1): where the category came from, the
/// tags and ability ids gathered from both hostile schemas, and the source file.
/// None of these may move a gameplay field; EnemyTests' golden guards that.
/// </summary>
public class EnemyPresentationTests
{
    // A fixed per-test path rather than a random temp name: nothing in this
    // suite may draw from an RNG, and each test owns its own file name so the
    // tests never race each other on disk.
    private static EnemyDefinition ParseOne(string fileName, string json)
    {
        var dir = Path.Combine(Path.GetTempPath(), "game1_enemy_presentation_tests");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, fileName);
        File.WriteAllText(path, json);
        try
        {
            var db = new EnemyDatabase();
            db.LoadFromFile(path);
            return Assert.Single(db.Enemies.Values);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static EnemyDefinition CodeBuilt() => new()
    {
        EnemyId = "code_built", Name = "Code Built", Tier = 1,
        Category = "beast", Behavior = "aggressive",
        Ai = new AiPattern("wander", true, true, 0.0, 0.0, false, new()),
        Tags = new List<string> { "fire" },
    };

    [Fact]
    public void MissingCategoryKey_IsJsonMissing_AndStillParsesAsBeast()
    {
        var def = ParseOne("hostiles-presentation-missing.JSON", """
            { "enemies": [ { "enemyId": "no_category", "name": "No Category", "tier": 1 } ] }
            """);
        Assert.Equal(CategorySource.JsonMissing, def.CategorySource);
        // The gameplay default is unchanged; only its provenance is now visible.
        Assert.Equal("beast", def.Category);
    }

    [Fact]
    public void NonStringCategory_IsJsonMissing_BecauseItParsedToTheSameDefault()
    {
        var def = ParseOne("hostiles-presentation-nullcat.JSON", """
            { "enemies": [ { "enemyId": "null_category", "category": null, "tier": 1 } ] }
            """);
        Assert.Equal(CategorySource.JsonMissing, def.CategorySource);
        Assert.Equal("beast", def.Category);
    }

    [Fact]
    public void PresentCategoryKey_IsJson()
    {
        var def = ParseOne("hostiles-presentation-present.JSON", """
            { "enemies": [ { "enemyId": "has_category", "category": "beast", "tier": 1 } ] }
            """);
        Assert.Equal(CategorySource.Json, def.CategorySource);
        Assert.Equal("beast", def.Category);
    }

    [Fact]
    public void CodeBuiltDefinition_DefaultsToCode_WithEmptyPresentationLists()
    {
        var def = CodeBuilt();
        Assert.Equal(CategorySource.Code, def.CategorySource);
        Assert.Equal(0, (int)CategorySource.Code);
        // Tags is a gameplay field and stays separate; the presentation lists
        // are filled only by the loader.
        Assert.Empty(def.PresentationTags);
        Assert.Empty(def.PresentationAbilityIds);
        Assert.Equal("", def.SourceFile);
    }

    [Fact]
    public void PresentationLists_TakeBothSchemas_InOrder_Deduplicated()
    {
        // One object carrying both shapes at once: the hostiles-1 shape
        // (metadata.tags, aiPattern.specialAbilities) and the base-schema
        // per-enemy specialAbilities[] objects. Duplicates cross the two on
        // purpose so the first-occurrence rule is exercised across sources.
        var def = ParseOne("hostiles-presentation-lists.JSON", """
            {
              "enemies": [ {
                "enemyId": "both_schemas", "category": "undead", "tier": 2,
                "metadata": { "tags": ["wolf", "NEW:frost", "wolf", "pack-hunter"] },
                "aiPattern": { "specialAbilities": ["howl_buff", "void_beam", "howl_buff"] },
                "specialAbilities": [
                  { "abilityId": "void_beam", "tags": ["shadow", "wolf", "beam"] },
                  "not_an_object",
                  { "tags": ["shadow", "pull"] },
                  { "abilityId": "gravity_pull" }
                ]
              } ]
            }
            """);

        // Raw strings: the NEW: prefix and the hyphen are the resolver's to
        // strip and split (§2.10), not the loader's.
        Assert.Equal(
            new[] { "wolf", "NEW:frost", "pack-hunter", "shadow", "beam", "pull" },
            def.PresentationTags);
        // The entry with no abilityId contributes its tags but no empty id.
        Assert.Equal(
            new[] { "howl_buff", "void_beam", "gravity_pull" },
            def.PresentationAbilityIds);

        // The gameplay fields read exactly what they read before.
        Assert.Equal(new[] { "wolf", "NEW:frost", "wolf", "pack-hunter" }, def.Tags);
        Assert.Equal(new[] { "howl_buff", "void_beam", "howl_buff" }, def.Ai.SpecialAbilities);
        Assert.Empty(def.SpecialAbilities);
    }

    [Fact]
    public void SourceFile_IsTheFileNameWithoutDirectory()
    {
        var def = ParseOne("hostiles-presentation-source.JSON", """
            { "enemies": [ { "enemyId": "sourced", "category": "ooze", "tier": 1 } ] }
            """);
        Assert.Equal("hostiles-presentation-source.JSON", def.SourceFile);
    }

    [Fact]
    public void ShippedDoubleLoadedEnemies_ExposeTheSameAbilityIds_FromBothSchemas()
    {
        // Fact 3 of the build spec: void_archon, storm_titan and inferno_drake
        // load once from the base-schema file (abilities as top-level objects,
        // so Ai.SpecialAbilities is empty) and once from Update-1 (hostiles-1
        // schema). Both objects sit in EnemiesByTier; each must present the
        // same ability ids, or a body keyed off abilities would differ by
        // which copy it was handed.
        var root = ContentPaths.TryGetContentRoot()!;
        var db = new EnemyDatabase();
        db.LoadFromFiles(root);
        UpdateLoader.LoadEnemyUpdates(root, db);

        foreach (var id in new[] { "void_archon", "storm_titan", "inferno_drake" })
        {
            var copies = db.EnemiesByTier.Values.SelectMany(l => l)
                .Where(d => d.EnemyId == id).ToList();
            Assert.Equal(2, copies.Count);
            Assert.Contains(copies, d => d.Ai.SpecialAbilities.Count == 0);
            Assert.Equal(copies[0].PresentationAbilityIds, copies[1].PresentationAbilityIds);
            Assert.NotEmpty(copies[0].PresentationAbilityIds);
            Assert.All(copies, d =>
            {
                Assert.Equal("hostiles-testing-integration.JSON", d.SourceFile);
                Assert.Equal(CategorySource.Json, d.CategorySource);
            });
            // The base-schema copy has no metadata.tags; its presentation tags
            // come from its ability objects alone.
            var baseCopy = copies.Single(d => d.Ai.SpecialAbilities.Count == 0);
            Assert.Empty(baseCopy.Tags);
            Assert.NotEmpty(baseCopy.PresentationTags);
        }
    }
}
