using System.Text.Json.Nodes;
using Game1.Core.Content;
using Game1.Core.Looks;
using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// F9 (PLAN_DELTA row F9's Files: "GearLayersConfig.cs (the copied Weights list deleted: worn weights read from the
/// tag library's armor_type)"): the <c>byWeight</c> lint's closed vocabulary is read from tag-definitions.JSON's
/// <c>armor_type</c> category at load (<see cref="GearLayersConfig.Load(string?,double)"/>'s own tag-registry read),
/// not from a hand-kept array that had to mirror it; <see cref="GearLayersConfig.Weights"/> is now only the
/// fallback a load that cannot reach the tag file keeps.
/// </summary>
public class GearLayersWeightWordsTests
{
    private static string ContentRoot => ContentPaths.TryGetContentRoot()
                                         ?? throw new InvalidOperationException("Game-1-modular content root not found");

    /// <summary>A temp content root with the shipped gear-layers.json and tag-definitions.JSON, so editing one leaves
    /// the other exactly as shipped.</summary>
    private static DirectoryInfo Root()
    {
        var root = Directory.CreateTempSubdirectory("f9-weight-");
        var dir = Directory.CreateDirectory(Path.Combine(root.FullName, "Definitions.JSON")).FullName;
        File.Copy(Path.Combine(ContentRoot, "Definitions.JSON", GearLayersConfig.LayersFile), Path.Combine(dir, GearLayersConfig.LayersFile));
        File.Copy(Path.Combine(ContentRoot, "Definitions.JSON", "tag-definitions.JSON"), Path.Combine(dir, "tag-definitions.JSON"));
        return root;
    }

    private static void AddWeightRow(string dir, string word)
    {
        var path = Path.Combine(dir, GearLayersConfig.LayersFile);
        var o = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        var underSuit = (JsonObject)o["assets"]!["under.suit"]!;
        var byWeight = (JsonObject)underSuit["byWeight"]!;
        // A plain clone of "light"'s row under the new word: only the closed-vocabulary check is under test.
        byWeight[word] = (JsonNode)byWeight["light"]!.DeepClone();
        File.WriteAllText(path, o.ToJsonString());
    }

    [Fact]
    public void AnUnknownByWeightWordIsOneNoticeAndTheArchetypeIsDropped()
    {
        var root = Root();
        try
        {
            AddWeightRow(Path.Combine(root.FullName, "Definitions.JSON"), "featherweight");
            var (cfg, warning, notices) = GearLayersConfig.Load(root.FullName);
            Assert.Null(warning);
            Assert.NotNull(cfg);
            Assert.Contains(notices, n => n.Contains("under.suit.byWeight") && n.Contains("featherweight") && n.Contains("not one of"));
            Assert.False(cfg!.Assets.ContainsKey("under.suit"), "a row with an unknown byWeight word must be dropped, not loaded with it silently ignored");
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void AWeightWordAddedToTheTagLibrarysArmorTypeCategoryNeedsNoCodeChangeHere()
    {
        var root = Root();
        try
        {
            var dir = Path.Combine(root.FullName, "Definitions.JSON");
            AddWeightRow(dir, "featherweight");
            var tagsPath = Path.Combine(dir, "tag-definitions.JSON");
            var tags = JsonNode.Parse(File.ReadAllText(tagsPath))!.AsObject();
            var armorType = (JsonArray)tags["categories"]!["armor_type"]!.DeepClone();
            armorType.Add("featherweight");
            tags["categories"]!["armor_type"] = armorType;
            File.WriteAllText(tagsPath, tags.ToJsonString());

            var (cfg, warning, notices) = GearLayersConfig.Load(root.FullName);
            Assert.Null(warning);
            Assert.NotNull(cfg);
            Assert.DoesNotContain(notices, n => n.Contains("featherweight"));
            Assert.True(cfg!.Assets.TryGetValue("under.suit", out var a) && a.ByWeight.ContainsKey("featherweight"),
                        "the new weight word should load as a worn weight with no code change here");
            // Every word the library already names (today's four) still loads too: the tag file drives the whole
            // vocabulary, not just the word this test added.
            Assert.True(a!.ByWeight.ContainsKey("light") && a.ByWeight.ContainsKey("robes"));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Fact]
    public void AMissingOrUnreadableTagFileFallsBackToTheFourWordsNeverAnEmptyVocabulary()
    {
        var root = Root();
        try
        {
            File.Delete(Path.Combine(root.FullName, "Definitions.JSON", "tag-definitions.JSON"));
            // The shipped byWeight words (light, medium, heavy, robes) still load clean: the fallback is the old
            // hand list, read when the tag file cannot be reached, never an empty closed vocabulary that would
            // reject every byWeight row.
            var (cfg, warning, notices) = GearLayersConfig.Load(root.FullName);
            Assert.Null(warning);
            Assert.NotNull(cfg);
            Assert.True(cfg!.Assets.TryGetValue("under.suit", out var a) && a.ByWeight.Count == 4);
            Assert.Empty(notices);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
