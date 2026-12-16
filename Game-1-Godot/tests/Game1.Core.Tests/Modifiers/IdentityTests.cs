using System.Text.Json.Nodes;
using Game1.Core.Content;
using Game1.Core.Data;
using Game1.Core.Looks.Modifiers;
using Xunit;
using static Game1.Core.Tests.Modifiers.ModFixture;

namespace Game1.Core.Tests.Modifiers;

/// <summary>
/// Identity (FOLD_IN 3.3 item 4, 3.6 step 1; FOLD_IN 3.4 IdentityTests): with no row that moves anything, the stack
/// is identity and no key gains a `mods` segment, which is what lets every domain be wired inert with every golden,
/// sentence and key byte-equal. Red on: a segment written at identity.
/// </summary>
public class IdentityTests
{
    [Fact]
    public void AnEmptyCatalogIsIdentityAndWritesNoSegment()
    {
        // The fixture's designs and no modifier file at all: every family and template, no row.
        var empty = ModifierCatalog.Parse(Designs, Array.Empty<ModifierSource>(), Rows, Registries());
        Assert.Empty(empty.Errors);
        Assert.Empty(empty.Rows);
        Assert.Empty(ModifierCatalog.Empty(Rows).Rows);
        foreach (var tags in new[] { Array.Empty<string>(), new[] { "frost", "lightning" }, new[] { "physical" } })
        {
            var (set, errors) = ComponentSet.Build("beast", null, Templates(), empty);
            Assert.Empty(errors);
            var r = Stack.Resolve(Facts(tags: tags), set, empty);
            Assert.True(r.Identity);
            Assert.Equal("", r.CanonicalText);
            Assert.Equal("", ModifierHash.Segment(r));
            foreach (var c in r.Components)
                foreach (var (k, v) in c.Values) Assert.Equal(c.Bases[k], v);
        }
    }

    [Fact]
    public void TheShippedCatalogIsIdentityForACreature()
    {
        // VS1 shipped no rows; VS1b's first rows all act on items (they pin the armor and held domains, or the shared
        // colour roles no creature wears), so a creature still resolves to identity whatever its tier, element, role
        // and grade: wiring the creature domain stays inert until VS3c writes its own rows (FOLD_IN 3.6 step 1).
        var shipped = ModifierCatalog.Load(ContentPaths.TryGetContentRoot()!, Rows);
        Assert.Empty(shipped.Errors);
        var (set, errors) = ComponentSet.Build("beast", null, Templates(), shipped);
        Assert.Empty(errors);
        foreach (var tier in new[] { 1, 4 })
        {
            var r = Stack.Resolve(Facts(tier: tier, tags: new[] { "frost", "fire" }, with: f => f with { Role = "villager", GradeRung = 4, GradeProgress = 1 }), set, shipped);
            Assert.True(r.Identity);
            Assert.Equal("", ModifierHash.Segment(r));
        }
    }

    [Fact]
    public void AnInheritedColourIsNeverHiddenByIdentity()
    {
        // A lamp shade: a near-grey swatch that inherits the element hue and prints 8-bit hex. Identity must mean
        // "the declared look", or a key without a mods segment would share one mesh between two colours.
        var t = Templates();
        t["lamp"] = new TemplateDecl { Id = "lamp", Components = new[] { new ComponentDecl { Name = "shade", Swatch = "under", SwatchClass = "neutral",
            Colour = Swatch("#8f8080", true, false, "material", "element", "encode") } } };
        Resolution Lamp(ModifierCatalog cat, params string[] tags)
        {
            var (set, errors) = ComponentSet.Build("lamp", null, t, cat);
            Assert.Empty(errors);
            return Stack.Resolve(Facts(category: "lamp", species: "lamp", tags: tags), set, cat);
        }
        // Inheritance OFF (an empty catalog, and the shipped one): frost or no element, the shade keeps its declared
        // colour, and identity is honest because nothing differs.
        foreach (var off in new[] { ModifierCatalog.Empty(Rows), ModifierCatalog.Load(ContentPaths.TryGetContentRoot()!, Rows) })
        {
            Assert.False(off.InheritBase);
            var (plain, frost) = (Lamp(off), Lamp(off, "frost"));
            Assert.Equal("#8F8080", plain["shade"]!.Colour!.Hex, ignoreCase: true);
            Assert.Equal(plain["shade"]!.Colour!.Hex, frost["shade"]!.Colour!.Hex);
            Assert.True(plain.Identity && frost.Identity);
        }
        // Inheritance ON with no row: the frost shade takes the frost hue, so it is NOT identity and its colour is in
        // the canonical text; the plain shade has no primary to inherit from and stays identity.
        var on = Clean("");
        Assert.True(on.InheritBase);
        var (p2, f2) = (Lamp(on), Lamp(on, "frost"));
        Assert.True(p2.Identity);
        Assert.NotEqual(p2["shade"]!.Colour!.Hex, f2["shade"]!.Colour!.Hex);
        Assert.False(f2.Identity);
        Assert.Equal("shade;colour=" + f2["shade"]!.Colour!.Hex + "|", f2.CanonicalText);
        Assert.NotEqual("", ModifierHash.Segment(f2));
    }

    [Fact]
    public void RowsThatMoveNothingKeepIdentity()
    {
        // A row at strength 0 (atTier:3 on a tier-1 wolf), a row that never matches, and an add of 0 all leave every
        // value at its base: identity, no segment.
        var c = Clean("""
            "ladder": { "when": { "category": "beast" }, "strength": "atTier:3", "effects": [ { "layer": "L1", "select": { "design": "mane.wolf" }, "param": "density", "add": 1 } ] },
            "never": { "when": { "category": "insect" }, "effects": [ { "layer": "L1", "select": { "design": "mane.wolf" }, "param": "density", "add": 1 } ] },
            "zero": { "when": { "category": "beast" }, "effects": [ { "layer": "L1", "select": { "design": "mane.wolf" }, "param": "density", "add": 0 } ] },
            "bring": { "when": { "category": "beast" }, "strength": "atTier:3", "effects": [ { "layer": "L2", "select": { "design": "crystal.accretion" }, "param": "presence", "add": 1 } ] }
            """);
        var r = Resolve(c, "wolf", Facts(tier: 1));
        Assert.True(r.Identity, r.CanonicalText);
        Assert.Equal("", ModifierHash.Segment(r));
        Assert.Empty(r.Instances("crystal.accretion")); // a zero-strength presence add brings nothing in
        // At tier 3 the same catalog moves the mane and brings the accretion: not identity, and the segment is the hash.
        var t3 = Resolve(c, "wolf", Facts(tier: 3));
        Assert.False(t3.Identity);
        Assert.Equal("|mods=" + t3.Hash.ToString("x16"), ModifierHash.Segment(t3));
        Assert.Equal(Seed.Fnv1a64(t3.CanonicalText), t3.Hash);
        Assert.StartsWith("mane;density=2|", t3.CanonicalText);
    }
}

/// <summary>
/// The shipped data of VS1 (FOLD_IN 5.3): the three new files and visual-rows.json's classes and precedence load
/// clean, and the duplicates the migration carries cannot drift before the tasks that remove them.
/// </summary>
public class ShippedStackTests
{
    private static ModifierCatalog Shipped() => ModifierCatalog.Load(ContentPaths.TryGetContentRoot()!, Rows);

    [Fact]
    public void TheShippedFilesLoadWithNoErrorNoNoticeAndExactlyTheFirstRows()
    {
        var c = Shipped();
        Assert.True(c.Errors.Count == 0, string.Join("\n", c.Errors));
        // VS1b's first rows (PROPOSAL 4.6) and F5's gear rows (grade.glimmer, element.emitter, status.mark, each judged in
        // GearStackRowsTests; request F5-1) and nothing else: a row added by a later task is added here with its test.
        Assert.Equal(new[] { "armor.thin", "element.emitter", "element.film", "element.frost.gloss", "grade.glimmer", "role.villager.mute",
                             "seed.variation", "status.mark", "tier.finish.t2", "tier.finish.t3", "tier.finish.t4", "tier.inlay",
                             "weight.heavy", "weight.light" },
                     c.Rows.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(new[] { "items.element.bulk", "items.seed.phaseOnly", "items.tier.baseColour", "items.weight.colour" },
                     c.Bans.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Empty(c.Notices);
        Assert.InRange(c.TowardMax, 0.01, 0.99);
        Assert.InRange(c.RiderFactor, 0.01, 0.99);
        Assert.True(c.Purposes.Count >= 30);
        Assert.Equal("crystal.accretion", c.Purposes["accretion"].Fallback);
        Assert.True(c.Families["crystal.accretion"].IsShared);
        foreach (var h in new[] { "tip", "rim", "edge", "dorsal", "crown", "guard", "collar", "flank", "base" })
            Assert.True(c.Hosts.ContainsKey(h), $"host word '{h}' (VAS 2.4) is missing");
    }

    [Fact]
    public void VisualRowsPrecedenceNamesEveryRowOnceAndEveryRowHasAClass()
    {
        var rows = new VisualRows();
        rows.Load(ContentPaths.TryGetContentRoot()!);
        Assert.Empty(rows.ClassNotices);
        Assert.Equal(rows.Keys.OrderBy(k => k, StringComparer.Ordinal), rows.Precedence.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(rows.Precedence.Count, rows.Precedence.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        // The damage family is exactly the physical family; every other row is presentation.
        var damage = rows.Keys.Where(k => rows.TryGet(k, out var r) && r.Class == VisualRows.DamageClass).OrderBy(k => k);
        Assert.Equal(new[] { "crushing", "physical", "piercing", "slashing" }, damage);
        // Every row of the file declares its class (none defaults silently).
        var json = JsonNode.Parse(File.ReadAllText(Path.Combine(ContentPaths.TryGetContentRoot()!, "Definitions.JSON", "visual-rows.json")))!.AsObject();
        foreach (var block in new[] { "elements", "statuses" })
            foreach (var (k, v) in json[block]!.AsObject())
                Assert.True(v!.AsObject().ContainsKey("class"), $"{block}.{k} declares no class");
    }

    [Fact]
    public void TheGradeVocabularyAgreesWithTheLegacyRungsUntilTheirReadersMove()
    {
        // gear-looks.json rungs stay GradeRung's input until VS5/VS9 move the readers to the stack's one vocabulary;
        // until then the two copies must say the same thing word for word, or a look would change at the move.
        var c = Shipped();
        var gear = JsonNode.Parse(File.ReadAllText(Path.Combine(ContentPaths.TryGetContentRoot()!, "Definitions.JSON", "gear-looks.json")))!["rungs"]!;
        foreach (var block in new[] { "quality", "rarity" })
            foreach (var (word, n) in gear[block]!.AsObject())
            {
                var mine = block == "quality" ? c.Grades.Quality : c.Grades.Rarity;
                Assert.True(mine.TryGetValue(word, out var rung) && rung == n!.GetValue<int>(), $"grades.{block}.{word}");
            }
        var q = c.GradeOf("common", "Legendary", out _);
        Assert.Equal((4, 1.0, "quality"), (q.Rung!.Value, q.Progress, q.Source));
        var r = c.GradeOf("rare", null, out _);
        Assert.Equal((2, 0.5, "rarity"), (r.Rung!.Value, r.Progress, r.Source));
        var (none, _, _) = c.GradeOf("glorious", null, out var unknown);
        Assert.Null(none);
        Assert.Equal("glorious", unknown);
    }
}
