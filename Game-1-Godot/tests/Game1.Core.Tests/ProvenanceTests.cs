using Game1.Core.Data;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// MOD-1 (PLAN_DELTA rev 3, section 4): the provenance dump extends IT2's golden and runs as a text gate at every
/// later merge; zero per-item rows in the catalogue code (a grep and diff check).
///
/// The mutation that turns each red:
/// - a routes.*, categoryRoles or recipeMaterials row that changes what a shipped item is made of or reads as:
///   TodaysProvenanceByteEqual;
/// - a hardcoded per-item branch (an item id literal) added to the catalogue's own files: NoPerItemRowsInTheCatalogueCode.
/// </summary>
public class ProvenanceTests(ITestOutputHelper output)
{
    [Fact]
    public void TodaysProvenanceByteEqual()
    {
        var want = ProvenanceGolden.Fixture().Split('\n');
        var got = ProvenanceGolden.Text().Split('\n');
        var diffs = Enumerable.Range(0, Math.Max(want.Length, got.Length))
                              .Where(i => i >= want.Length || i >= got.Length || want[i] != got[i]).ToList();
        output.WriteLine($"[mod1] provenance golden lines {want.Length - 1}, now {got.Length - 1}, differing {diffs.Count}");
        foreach (var i in diffs.Take(10))
            output.WriteLine($"  line {i + 1}:\n    was {(i < want.Length ? want[i] : "(none)")}\n    now {(i < got.Length ? got[i] : "(none)")}");
        Assert.Empty(diffs);
    }

    /// <summary>
    /// MOD-1's own catalogue code (PeopleLab.Armor.cs's and PeopleLab.Weapons.cs's catalogue sets, and
    /// people_sheet_items.py) draws every shipped item from its JSON fields alone -- never a row keyed on one item's
    /// id, the same discipline IT2's NoRouteNamesAnItemId holds the route table to. Scans the SOURCE TEXT (comments
    /// included, since a per-item comment is still a per-item authoring habit the next item will copy) for any of
    /// today's 38 shipped item ids as a literal token.
    /// </summary>
    [Fact]
    public void NoPerItemRowsInTheCatalogueCode()
    {
        var ids = ItemRouteTests.ContentItemIds().Where(id => GameEquipment.Booted.Value.Items.ContainsKey(id)).ToHashSet(StringComparer.Ordinal);
        Assert.True(ids.Count >= 38, $"only {ids.Count} shipped equipment ids found (expected >= 38)");
        var root = LookTestKit.Root;
        // GodotDir: the content root is .../Game-1-modular; the Godot project (this file's own catalogue code) is the
        // sibling Game-1-Godot, found by walking up from AppContext.BaseDirectory as the goldens do.
        string? godot = null;
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var p = Path.Combine(dir.FullName, "scripts", "tools", "PeopleLab.Weapons.cs");
            if (File.Exists(p)) { godot = dir.FullName; break; }
        }
        Assert.NotNull(godot);
        var files = new[]
        {
            Path.Combine(godot!, "scripts", "tools", "PeopleLab.Armor.cs"),
            Path.Combine(godot!, "scripts", "tools", "PeopleLab.Weapons.cs"),
            Path.Combine(godot!, "tools", "people_sheet_items.py"),
        };
        var found = new List<string>();
        foreach (var file in files.Where(File.Exists))
        {
            var text = File.ReadAllText(file);
            foreach (var id in ids)
                // A word-ish match (not a substring of a longer identifier): the id surrounded by anything that is
                // not a letter, digit or underscore, or a file edge.
                if (System.Text.RegularExpressions.Regex.IsMatch(text, $@"(?<![A-Za-z0-9_]){System.Text.RegularExpressions.Regex.Escape(id)}(?![A-Za-z0-9_])"))
                    found.Add($"{Path.GetFileName(file)}: '{id}'");
        }
        output.WriteLine($"[mod1] {ids.Count} shipped item ids against {files.Count(File.Exists)} catalogue file(s): {found.Count} hit(s)");
        Assert.Empty(found);
    }
}
