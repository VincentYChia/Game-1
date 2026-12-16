using System.Text.Json.Nodes;
using Game1.Core.Data;
using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// weapon-models.json (people spec 3.3, D54 strict; W0d): the held-model catalog and its lints, on the shipped
/// file and on fixtures made from it by one edit each.
///
/// What these hold, and the mutation that turns each red:
/// - The shipped file loads with zero notices; the nine modelled classes, three shields and four tools are there,
///   each with steps 1-4, every step changing the model (empty a step: red).
/// - EveryElementShapeHasAFocus: every shape word of every visual-rows.json row with rank &gt;= gear-looks.json
///   hum.minRank has a staff focus (fixture: delete "cracked": red), and the miss focus is the marked one.
/// - A hold row for every held family (D86): fixture, delete hold.tool: red.
/// - The ladder (D11): the typed lengths, each main step at least 1.30 x the last (fixture: a 1.80 spear: red).
/// - Tools never hum (section 4.3): fixture, a hummed pickaxe head: red.
/// - The grips, two-hand modes and holsters parse to the spec's numbers.
/// - A missing or broken file is ONE warning and no catalog; a family missing a key or defining a part twice is
///   invalid with one notice (T19's strict half).
/// </summary>
public class WeaponModelsCatalogTests
{
    private readonly ITestOutputHelper _out;

    public WeaponModelsCatalogTests(ITestOutputHelper output) => _out = output;

    private static WeaponModelsCatalog Shipped
    {
        get
        {
            var (cat, warning, _) = WeaponModelsCatalog.Load(LookConfigTests.Root);
            Assert.Null(warning);
            return cat!;
        }
    }

    private static WeaponModelsCatalog Fixture(Action<JsonObject> edit)
    {
        var json = LookConfigTests.ShippedJson(WeaponModelsCatalog.FileName);
        edit(json);
        return WeaponModelsCatalog.Parse(json.ToJsonString());
    }

    private void AssertNoticeLike(WeaponModelsCatalog cat, string fragment)
    {
        foreach (var n in cat.Notices) _out.WriteLine(n);
        Assert.Contains(cat.Notices, n => n.Contains(fragment, StringComparison.Ordinal));
    }

    [Fact]
    public void ShippedFileLoadsWithNoNotices()
    {
        var (cat, warning, notices) = WeaponModelsCatalog.Load(LookConfigTests.Root);
        foreach (var n in notices) _out.WriteLine(n);
        Assert.Null(warning);
        Assert.NotNull(cat);
        Assert.Empty(notices);
    }

    [Fact]
    public void EveryHeldFamilyHasStepsOneToFour()
    {
        var cat = Shipped;
        Assert.Equal(new[] { "sword_1h", "sword_2h", "dagger", "axe", "mace", "hammer_2h", "spear", "staff", "bow" },
                     cat.Families.Values.Where(f => f.Kind == HeldKind.Weapon).Select(f => f.Name));
        Assert.Equal(new[] { "buckler", "kite", "tower" }, cat.Families.Values.Where(f => f.Kind == HeldKind.Shield).Select(f => f.Name));
        Assert.Equal(new[] { "pickaxe", "axe_tool", "sickle", "fishing_rod" }, cat.Families.Values.Where(f => f.Kind == HeldKind.Tool).Select(f => f.Name));
        foreach (var f in cat.Families.Values)
        {
            Assert.Null(f.InvalidReason);
            Assert.Equal(new[] { 1, 2, 3, 4 }, f.Steps.Keys.OrderBy(k => k));
            for (var k = 2; k <= 4; k++)
                Assert.False(WeaponModelsCatalog.PartsAt(f, k - 1).SequenceEqual(WeaponModelsCatalog.PartsAt(f, k)), $"{f.Name} step {k}");
            Assert.Equal(1, cat.VariantCount(f.Name, 4));
        }
        Assert.Equal(new[] { "prop.pitchfork", "prop.ledger", "prop.book", "prop.broom" }, cat.Props.Keys);
        Assert.All(cat.Props.Values, p => Assert.False(string.IsNullOrEmpty(p.Material)));
    }

    [Fact]
    public void PartsAtAppliesReplacements()
    {
        var cat = Shipped;
        Assert.Equal(new[] { "pommel", "grip", "guard", "blade" }, cat.PartsAt("sword_1h", 1));
        Assert.Equal(new[] { "pommel.disc", "grip", "quillon.R", "quillon.L", "blade" }, cat.PartsAt("sword_1h", 2));
        // Step 4: both quillons become the one crescent guard (the signature).
        Assert.Equal(new[] { "pommel.disc", "grip", "crescent", "blade", "ricasso.R", "ricasso.L", "spine" }, cat.PartsAt("sword_1h", 4));
        Assert.DoesNotContain("poll", cat.PartsAt("axe", 3));
        Assert.Contains("bit2", cat.PartsAt("axe", 3));
        Assert.DoesNotContain("flange.2", cat.PartsAt("mace", 3));
        Assert.Contains("flange.great.2", cat.PartsAt("mace", 3));
        Assert.Equal(new[] { "haft", "head" }, cat.PartsAt("hammer_2h", 1));
    }

    [Fact]
    public void EveryElementShapeHasAFocus()
    {
        var rows = new VisualRows();
        rows.Load(LookConfigTests.Root);
        Assert.True(rows.Loaded);
        var minRank = GearLooksConfig.Load(LookConfigTests.Root).Config.Hum.MinRank;
        var words = rows.Keys.Select(k => rows.TryGet(k, out var r) ? r : null).Where(r => r is { IsMiss: false } && r.Rank >= minRank)
                        .Select(r => r!.Shape).Distinct().OrderBy(w => w, StringComparer.Ordinal).ToArray();
        _out.WriteLine($"{words.Length} shape words at rank >= {minRank}: {string.Join(", ", words)}");
        // Fact 61: 15 element words and 6 status words.
        Assert.Equal(21, words.Length);
        var cat = Shipped;
        Assert.Empty(cat.MissingFocusWords(words));
        // The fixture: a word whose focus is deleted draws the marked focus, and the check sees it.
        var cut = Fixture(j => j["focus"]!["shapes"]!.AsObject().Remove("cracked"));
        Assert.Equal(new[] { "cracked" }, cut.MissingFocusWords(words));
        // The miss focus is the marked one (D21): magenta-banded, never a plausible orb.
        Assert.Equal("miss", (string?)cat.Focus.Miss[0]!["swatch"]);
        Assert.Equal(new KitVec(0.97, 0, 0), cat.Focus.Center);
    }

    [Fact]
    public void AHoldRowForEveryHeldFamily()
    {
        var cat = Shipped;
        Assert.Equal("sword_1h", cat.HoldRowFor("sword_1h"));
        Assert.Equal("shield", cat.HoldRowFor("tower"));
        Assert.Equal("tool", cat.HoldRowFor("fishing_rod"));
        Assert.Equal("prop", cat.HoldRowFor("prop.broom"));
        Assert.Equal("tool", cat.HoldRowFor("placeholder"));
        Assert.Equal(new HoldRow(78, 8), cat.HoldFor("spear", villager: false));
        Assert.Equal(new HoldRow(88, 0), cat.HoldFor("spear", villager: true));     // order arms (D86)
        Assert.Equal(new HoldRow(-60, 0), cat.HoldFor("bow", villager: true));
        var fixture = Fixture(j => j["hold"]!.AsObject().Remove("tool"));
        AssertNoticeLike(fixture, "hold: no row 'tool' for the held family pickaxe");
    }

    [Fact]
    public void TheLadderClimbs()
    {
        var cat = Shipped;
        var expected = new Dictionary<string, double>
        {
            ["dagger"] = 0.43, ["sword_1h"] = 0.95, ["axe"] = 0.80, ["mace"] = 0.75, ["sword_2h"] = 1.50,
            ["hammer_2h"] = 1.35, ["staff"] = 1.75, ["spear"] = 2.10, ["bow"] = 1.30,
        };
        Assert.Equal(expected.OrderBy(kv => kv.Key), cat.Ladder.Lengths.OrderBy(kv => kv.Key));
        Assert.Equal("y", cat.Ladder.AxisOf("bow"));
        Assert.Equal("x", cat.Ladder.AxisOf("spear"));
        Assert.Equal(new[] { "dagger", "sword_1h", "sword_2h", "spear" }, cat.Ladder.Main);
        // D11: each main step at least 1.30 x the last (2.21, 1.58, 1.40).
        var ratios = cat.Ladder.Main.Zip(cat.Ladder.Main.Skip(1), (a, b) => cat.Ladder.Lengths[b] / cat.Ladder.Lengths[a]).ToArray();
        Assert.Equal(new[] { 2.21, 1.58, 1.40 }, ratios.Select(r => Math.Round(r, 2)));
        var fixture = Fixture(j => j["ladder"]!["lengths"]!["spear"] = 1.80);
        AssertNoticeLike(fixture, "ladder.main: spear (1.8) is under 1.3 x sword_2h (1.5)");
    }

    [Fact]
    public void ToolsNeverHum()
    {
        var fixture = Fixture(j => j["tools"]!["pickaxe"]!["parts"]![1]!["swatch"] = "hum");
        AssertNoticeLike(fixture, "tools never hum");
        Assert.NotNull(fixture.Families["pickaxe"].InvalidReason);
        // The weapons do hum: a blade's tip region, a head, the spear's point, the bow's grip.
        var cat = Shipped;
        Assert.Equal("hum", (string?)cat.Families["mace"].Parts["head"]["swatch"]);
        Assert.Equal("hum", (string?)cat.Families["bow"].Parts["grip"]["swatch"]);
        Assert.Equal("hum", (string?)cat.Families["sword_1h"].Parts["blade"]["regions"]![0]!["swatch"]);
    }

    [Fact]
    public void GripsTwoHandsAndHolstersParse()
    {
        var cat = Shipped;
        Assert.Equal(new GripFrame(new KitVec(0.02, -0.01, 0.0), -70), cat.Grip);
        Assert.Equal(new TwoHandGrip("hilt", -0.12), cat.TwoHand["sword_1h"]);
        Assert.Equal(new TwoHandGrip("spaced", -0.45), cat.TwoHand["spear"]);
        Assert.Equal(new TwoHandGrip("bow", 0), cat.TwoHand["bow"]);
        Assert.False(cat.TwoHand.ContainsKey("dagger"));
        Assert.Equal(2, cat.DefaultHands("hammer_2h"));
        Assert.Equal(1, cat.DefaultHands("dagger"));          // the "*" row
        Assert.Equal(new HolsterPoint("spine.0", new KitVec(-0.02, -0.02, -0.11), new KitVec(0, 0, -110)), cat.Holster.HipAt);
        Assert.Equal(new HolsterPoint("spine.2", new KitVec(-0.10, 0.02, 0), new KitVec(0, 0, -150)), cat.Holster.BackAt);
        Assert.Equal(new[] { 0.010, 0.025, 0.050 }, cat.Cells);
        var fixture = Fixture(j => j["holster"]!["back"]!.AsArray().Add("dagger"));
        AssertNoticeLike(fixture, "holster: dagger is in 2 holster lists");
    }

    [Fact]
    public void AMissingOrBrokenFileIsOneWarningAndNoCatalog()
    {
        Assert.Null(WeaponModelsCatalog.Load(null).Config);
        var dir = Directory.CreateTempSubdirectory("held-test");
        try
        {
            var (a, wa, _) = WeaponModelsCatalog.Load(dir.FullName);
            Assert.Null(a);
            Assert.Contains("capsules", wa);
            Directory.CreateDirectory(Path.Combine(dir.FullName, "Definitions.JSON"));
            var path = Path.Combine(dir.FullName, "Definitions.JSON", WeaponModelsCatalog.FileName);
            File.WriteAllText(path, "[]");
            Assert.Null(WeaponModelsCatalog.Load(dir.FullName).Config);
            var noHold = LookConfigTests.ShippedJson(WeaponModelsCatalog.FileName);
            noHold.Remove("hold");
            File.WriteAllText(path, noHold.ToJsonString());
            var (c, wc, _) = WeaponModelsCatalog.Load(dir.FullName);
            Assert.Null(c);
            Assert.Contains("hold", wc);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public void ABrokenFamilyIsInvalidNotFatal()
    {
        var missing = Fixture(j => j["weapons"]!["dagger"]!.AsObject().Remove("signature"));
        Assert.NotNull(missing.Families["dagger"].InvalidReason);
        Assert.Null(missing.Families["sword_1h"].InvalidReason);
        AssertNoticeLike(missing, "weapons.dagger: invalid");
        // A part defined twice in one family is an error: the family is invalid (spec 3.0).
        var twice = Fixture(j => j["weapons"]!["dagger"]!["parts"]!.AsArray().Add(JsonNode.Parse("""{ "id": "grip", "kind": "blob", "center": [0, 0, 0], "radii": [0.01, 0.01, 0.01], "swatch": "grip" }""")));
        AssertNoticeLike(twice, "'grip' defined more than once");
        Assert.NotNull(twice.Families["dagger"].InvalidReason);
    }

    [Fact]
    public void AStepThatChangesNothingOrAPartNoStepAddsIsSeen()
    {
        var empty = Fixture(j => j["weapons"]!["spear"]!["steps"]!["2"] = new JsonArray());
        AssertNoticeLike(empty, "weapons.spear: step 2 adds and replaces nothing");
        AssertNoticeLike(empty, "weapons.spear.parts: 'socket' is never added");
        var signature = Fixture(j => j["weapons"]!["spear"]!["signature"] = new JsonArray("socket", "nothing"));
        AssertNoticeLike(signature, "weapons.spear: 'nothing' is not one of its parts");
    }
}
