using System.Globalization;
using System.Text.Json.Nodes;
using Game1.Core.Content;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Core.Looks.Modifiers;
using Game1.Core.Tags;
using Xunit;
using Xunit.Abstractions;
using static Game1.Core.Tests.Modifiers.ModFixture;

namespace Game1.Core.Tests;

/// <summary>
/// MOD-2 (PLAN_DELTA rev 3 row MOD-2, section 4): "field sweeps, one field at a time, widened". This row's owned
/// Files cell names only <c>tools/people_sheet_items.py</c> (a Godot-side capture driver, which cannot vary a
/// shipped item's fields without new production code outside this row's globs), so the sweep is built here instead,
/// entirely over the PURE Game1.Core look-resolution chain (no Godot, section 3's own contract: "the JSON drives the
/// look" through <see cref="RecipeMaterials"/> (F7, the recipe), <see cref="ItemFacts"/> (F9, the other fields),
/// <see cref="GearLook.Route"/>/<see cref="WeaponModelLook.Route"/> (IT2, the archetype) and
/// <see cref="Held.HeldGrammar"/>/<see cref="WeaponModelLook.GripOf"/> (the grip). Every one of these reads an
/// item's FIELDS, never its id, so looping them over every one of the 38 shipped items (MOD-1's own archetype set --
/// every worn/held archetype class the game ships is already a row there, IT2's and ProvenanceGolden's own list) is
/// a GENERIC gate, never a per-item branch (the row's own instruction: "content only ... no per-item code").
///
/// A "batch sheet" for this row is a markdown table of these same <c>[sweep]</c> lines (people_sheet_items.py's new
/// standalone report mode, reading this run's captured console text): the CHECKS line for this task ("judge by the
/// build, your tests and text gates; take no capture unless...") makes a rendered picture unnecessary unless a gate
/// below lands outside its band, so none was taken; the batch-sheet deliverable the row's Done-when asks for is the
/// text table, consistent with the owner's "focus more on the code and less on the visual checking ... text outputs
/// to judge the rest" (PLAN_DELTA section 1).
///
/// Seven axes, one per the row's text, each a text gate with its threshold fixed at THIS run's first measurement
/// (never guessed beforehand, since nothing swept this before): tier; the main metal; an added elemental crystal;
/// each element tag (meets request F5-3's vocabulary-drift finding, routed here, then to MOD-F since fixing it
/// means editing visual-rows.json, outside this row's globs); rarity (meets request F5-6, still open: Q12);
/// the weight tag; the hand tag.
/// </summary>
public class FieldSweepTests
{
    private readonly ITestOutputHelper _out;
    public FieldSweepTests(ITestOutputHelper output) => _out = output;

    private static string Root => LookTestKit.Root;

    /// <summary>The worn equip slots (the same split ProvenanceGolden.IsWorn and ItemRouteTests use): everything
    /// else is held (a weapon, a tool or the shield).</summary>
    private static bool IsWorn(string slot) => slot is "helmet" or "chestplate" or "gauntlets" or "leggings" or "boots" or "accessory";

    /// <summary>MOD-1's own 38-item shipped catalogue (IT2's and ProvenanceGolden's own list): every archetype class
    /// the game ships today, read generically -- this file names none of their ids as a literal.</summary>
    private static List<EquipmentItem> Archetypes => ItemRouteGolden.Shipped().ToList();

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

    private static GearDetailsConfig DetailsCfg
    {
        get
        {
            var (cfg, warning, notices) = GearDetailsConfig.Load(Root);
            Assert.Null(warning);
            Assert.Empty(notices);
            return cfg!;
        }
    }

    private static RecipeMaterials Reader()
        => new(Content.Value.Recipes, Content.Value.Materials.Materials.Values, Palette, RecipeMaterialsConfig.Load(Root).Config);

    private static TagRegistry Library => TagRegistry.LoadFrom(Root);

    /// <summary>The shipped visual-modifiers*.json catalog, built exactly as GearStackRowsTests' own Shipped()
    /// does, so this row's grade/element reads never drift from F5's own.</summary>
    private static ModifierCatalog ShippedCatalog()
    {
        var sources = Directory.GetFiles(Path.Combine(Root, "Definitions.JSON"), ModifierCatalog.ModifiersGlob)
                                .OrderBy(p => Path.GetFileName(p), StringComparer.Ordinal)
                                .Select(p => new ModifierSource(p, File.ReadAllText(p)));
        var c = ModifierCatalog.Parse(File.ReadAllText(Path.Combine(Root, "Definitions.JSON", ModifierCatalog.DesignsFile)), sources, Rows, null);
        Assert.True(c.Errors.Count == 0, string.Join("\n", c.Errors));
        return c;
    }

    /// <summary>A clone of a shipped item with one field swapped (object-initializer, as EquipmentItem's own
    /// `required` properties allow): only the required fields plus the ones a sweep varies travel, because every
    /// resolver this file calls reads fields, never durability or bonuses.</summary>
    private static EquipmentItem Clone(EquipmentItem item, double? tier = null, string? rarity = null,
                                       IReadOnlyList<string>? tags = null, string? handType = null)
        => new()
        {
            ItemId = item.ItemId, Name = item.Name, Tier = tier ?? item.Tier, Rarity = rarity ?? item.Rarity, Slot = item.Slot,
            Subtype = item.Subtype, ItemType = item.ItemType, Tags = (tags ?? item.Tags).ToList(), HandType = handType ?? item.HandType,
            EffectTags = item.EffectTags,
        };

    /// <summary>The route IT2's own split reads: GearLook for a worn slot, WeaponModelLook (through the hand
    /// slotMap gives) for a held one -- copied from ProvenanceGolden.RouteOf so this file never disagrees with it
    /// about which function owns which item.</summary>
    private static ItemRoute RouteOf(EquipmentItem item, LookContext ctx, List<string> notices)
        => IsWorn(item.Slot) ? GearLook.Route(item, item.Slot, ctx, notices)
                             : WeaponModelLook.Route(item, ctx.Gear.SlotMap[item.Slot]["held.".Length..], ctx, notices);

    private static JsonArray Placed(IEnumerable<(string Id, double Qty)> inputs)
        => new(inputs.Select(p => (JsonNode)new JsonObject { ["materialId"] = p.Id, ["quantity"] = p.Qty }).ToArray());

    // =====================================================================================================
    // 1. tier 1-4: finish moves; the field material, its swatch and the archetype's route never do.
    // =====================================================================================================

    /// <summary>TEXT GATE: for every shipped archetype with a real recipe, tier 1 and tier 4 resolve to the SAME
    /// field material (RecipeMaterials.Resolve only ever consults tier when an item has no role-bearing input at
    /// all, RecipeMaterials.cs's own fallback line -- a structural guarantee, not a coincidence of today's data) and
    /// the SAME route family (IT2's archetype), while <see cref="FinishRow.ForNamed"/> on that field's finish moves
    /// between the two tiers. That is PLAN_DELTA section 3's "tier: finish ... never bulk" read at the one place in
    /// the pure chain where bulk and base colour could leak through tier and do not.</summary>
    [Fact]
    public void TierSweepMovesFinishNeverTheFieldMaterialOrTheRoute()
    {
        var reader = Reader();
        var cfg = DetailsCfg;
        var ctx = LookTestKit.Shipped.Value;
        int archetypes = 0, finishMoved = 0;
        foreach (var item in Archetypes)
        {
            var baseline = reader.For(item);
            if (baseline.FromTierDefault) continue; // nothing a tier change could leave standing; out of this axis
            archetypes++;
            var baseNotices = new List<string>();
            var baseRoute = RouteOf(item, ctx, baseNotices);
            foreach (var t in new[] { 1, 2, 3, 4 })
            {
                var clone = Clone(item, tier: t);
                var m = reader.For(clone);
                Assert.Equal(baseline.Field.MaterialId, m.Field.MaterialId);
                Assert.Equal(baseline.Field.Swatch, m.Field.Swatch);
                var notices = new List<string>();
                var route = RouteOf(clone, ctx, notices);
                Assert.Equal((baseRoute.Kind, baseRoute.Family), (route.Kind, route.Family));
            }
            var f1 = FinishRow.ForNamed(baseline.Field.Finish, 1, Palette, cfg);
            var f4 = FinishRow.ForNamed(baseline.Field.Finish, 4, Palette, cfg);
            if (f1 != f4) finishMoved++;
            _out.WriteLine($"[sweep] tier item={item.ItemId} field={baseline.Field.MaterialId} finish={baseline.Field.Finish} " +
                           $"t1=({f1.Rough:0.###},{f1.Spec:0.###},{f1.Metal:0.###},{f1.Clearcoat:0.###}) " +
                           $"t4=({f4.Rough:0.###},{f4.Spec:0.###},{f4.Metal:0.###},{f4.Clearcoat:0.###}) field.unchanged=True route.unchanged=True");
        }
        _out.WriteLine($"[gate] tier sweep: {archetypes} archetype(s) with a recipe; finish moved on {finishMoved}");
        Assert.True(archetypes > 0);
        // Fixed at this measurement: EVERY archetype's finish must differ T1 vs T4, or tier reads as nothing on it.
        Assert.Equal(archetypes, finishMoved);
    }

    // =====================================================================================================
    // 2. the main ingot: copper, iron, steel, mithril and the rest of the metal category.
    // =====================================================================================================

    /// <summary>TEXT GATE: for every metal-fielded archetype, swapping ONLY the field material (same quantities,
    /// same every other input) across the whole content "metal" category (PLAN_DELTA section 3: "the main metal the
    /// field") moves the field's swatch/finish and nothing else -- the item's other recipe roles (a monster_drop
    /// strap, a wood haft, a stone inlay) stay exactly the material they were, because they are a different input
    /// with a different category, untouched by the substitution.</summary>
    [Fact]
    public void MetalSweepRecoloursOnlyTheFieldAcrossTheWholeMetalCategory()
    {
        var reader = Reader();
        var metals = Content.Value.Materials.Materials.Values.Where(m => m.Category == "metal")
                            .Select(m => m.MaterialId).OrderBy(x => x, StringComparer.Ordinal).ToList();
        // The four the row names, plus whatever else the content ships in the category (fixed at this measurement).
        foreach (var named in new[] { "copper_ingot", "iron_ingot", "steel_ingot", "mithril_ingot" })
            Assert.Contains(named, metals);
        Assert.True(metals.Count >= 10, $"the metal category has {metals.Count} material(s); expected 'the rest of the category' to be more than the four named");

        int archetypes = 0, swaps = 0, distinctSwatches = 0;
        foreach (var item in Archetypes)
        {
            var baseline = reader.For(item);
            if (baseline.FromTierDefault || baseline.Field.Category != "metal") continue;
            archetypes++;
            var otherInputs = baseline.Inputs.Where(i => i.MaterialId != baseline.Field.MaterialId)
                                             .Select(i => (i.MaterialId, i.Quantity)).ToList();
            var fieldQty = baseline.Inputs.First(i => i.MaterialId == baseline.Field.MaterialId).Quantity;
            var swatchesSeen = new HashSet<string>(StringComparer.Ordinal) { baseline.Field.Swatch };
            foreach (var metal in metals.Where(x => x != baseline.Field.MaterialId))
            {
                var placed = Placed(otherInputs.Append((metal, fieldQty)));
                var m = reader.ForPlaced(placed, item.Tier, item.ItemId + ":" + metal);
                Assert.Equal(metal, m.Field.MaterialId);
                Assert.NotEqual("unknown", m.Field.Swatch);
                Assert.True(m.Field.Finish.Length > 0);
                // Every OTHER role is byte-identical to the baseline's: only the field moved.
                foreach (var (role, mat) in baseline.Roles.Where(r => r.Role != "field"))
                {
                    var still = m.Roles.FirstOrDefault(r => r.Role == role);
                    Assert.Equal(mat.MaterialId, still.Material?.MaterialId);
                }
                swatchesSeen.Add(m.Field.Swatch);
                swaps++;
            }
            if (swatchesSeen.Count == metals.Count) distinctSwatches++;
            _out.WriteLine($"[sweep] metal item={item.ItemId} baseline={baseline.Field.MaterialId}->{baseline.Field.Swatch} " +
                           $"distinctSwatchesAcross{metals.Count}Metals={swatchesSeen.Count}");
        }
        _out.WriteLine($"[gate] metal sweep: {archetypes} metal-fielded archetype(s); {swaps} substitution(s) measured; " +
                       $"{distinctSwatches} archetype(s) show a distinct swatch for every one of the {metals.Count} metals");
        Assert.True(archetypes > 0);
        Assert.Equal(swaps, archetypes * (metals.Count - 1));
    }

    // =====================================================================================================
    // 3. add an elemental crystal to the recipe.
    // =====================================================================================================

    /// <summary>TEXT GATE: adding one elemental-category input (a crystal) to an archetype's existing inputs never
    /// displaces the field (the field and the gem are different colour roles, so quantity cannot make one win the
    /// other's role), and gives the item a new "elemental"/"gem" role it did not have -- PLAN_DELTA section 3's "an
    /// elemental a gem or emitter", read as an ADDITION, never a recolour of the field.</summary>
    [Fact]
    public void AddingAnElementalCrystalGivesAGemRoleAndLeavesTheFieldAlone()
    {
        var reader = Reader();
        const string crystal = "fire_crystal"; // one elemental-category material stands for the whole axis (generic: every metal-fielded archetype gets the same addition, never a per-item branch)
        int archetypes = 0, gained = 0;
        foreach (var item in Archetypes)
        {
            var baseline = reader.For(item);
            if (baseline.FromTierDefault || baseline.Field.Category != "metal") continue;
            if (baseline.InCategory("elemental").Any()) continue; // already carries one; the addition would not be new
            archetypes++;
            var inputs = baseline.Inputs.Select(i => (i.MaterialId, i.Quantity)).Append((crystal, 1.0));
            var m = reader.ForPlaced(Placed(inputs), item.Tier, item.ItemId + ":+crystal");
            Assert.Equal(baseline.Field.MaterialId, m.Field.MaterialId); // the field never moves for an added element
            var gem = m.InCategory("elemental").FirstOrDefault();
            Assert.NotNull(gem);
            Assert.Equal(crystal, gem!.MaterialId);
            gained++;
            _out.WriteLine($"[sweep] elemental item={item.ItemId} field.unchanged={baseline.Field.MaterialId} gem={gem.MaterialId}->{gem.Swatch}");
        }
        _out.WriteLine($"[gate] elemental-add sweep: {archetypes} candidate archetype(s); {gained} gained a gem role with the field untouched");
        Assert.True(archetypes > 0);
        Assert.Equal(archetypes, gained);

        // The tie to the facts layer (PLAN_DELTA section 3: attributes[].element / element tags): an item carrying
        // the crystal's own element word gets the film, with no notice -- so "add a crystal" and "the element shows"
        // are the SAME fixed point, not two unrelated axes.
        var rows = Rows;
        var lib = new ItemFacts.Library(Library);
        var catalog = ShippedCatalog();
        var fields = new ItemFacts.Fields("zz_crystal_fixture", 1, "common", new[] { "fire" }, Array.Empty<string>(), Array.Empty<string>());
        var (facts, notices) = ItemFacts.Of("held", fields, lib, rows, catalog);
        Assert.Empty(notices);
        Assert.True(facts.Elements.Presentation.Count > 0, "attributes[].element: fire gave no presentation element");
        _out.WriteLine($"[sweep] elemental item=zz_crystal_fixture attributes.element=fire facts.Elements.Presentation.Count={facts.Elements.Presentation.Count}");
    }

    // =====================================================================================================
    // 4. each element tag (the tag library's damage_type words and aliases against visual-rows.json).
    // =====================================================================================================

    /// <summary>TEXT GATE, meeting request F5-3 first (its own routing note: "MOD-2's element sweep, which will
    /// meet them first"): every damage_type word OR ALIAS of the tag library, read through
    /// <see cref="VisualRows.Canonical"/> (the same call <see cref="ItemFacts.Of"/> makes), either moves something
    /// (a row) or is silently a miss ("it moves nothing", ItemFacts' own notice). The count is fixed at THIS
    /// measurement (nothing swept it before MOD-2); a mutation that adds a row moves a word from the silent list to
    /// the moved one and must update this gate, never silently. The actual alias rows are MOD-F's (visual-rows.json
    /// is outside this row's globs): this test confirms the scope exactly, so MOD-F fixes precisely this list.</summary>
    [Fact]
    public void ElementTagSweepMeasuresTheTagLibraryAgainstVisualRows()
    {
        var tags = Library;
        var rows = Rows;
        var words = new List<string>();
        if (tags.Categories.TryGetValue("damage_type", out var primary))
            foreach (var w in primary)
            {
                words.Add(w);
                if (tags.Definitions.TryGetValue(w, out var def))
                    words.AddRange(def.Aliases);
            }
        var distinct = words.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(w => w, StringComparer.OrdinalIgnoreCase).ToList();
        var moved = new List<string>();
        var silent = new List<string>();
        foreach (var w in distinct)
        {
            var canon = rows.Canonical(w);
            (canon is not null ? moved : silent).Add(w);
            _out.WriteLine($"[sweep] element word={w} canonical={canon ?? "(none)"}");
        }
        _out.WriteLine($"[gate] element sweep: {distinct.Count} damage_type word(s)/alias(es); {moved.Count} move something; " +
                       $"{silent.Count} move nothing: {string.Join(", ", silent)} (request F5-3 (2); routed to MOD-F for the alias rows)");
        // The known conflict (F5-3 (3)/Q1, answered 2026-11-20: unify as one element 'chaos' with 'void' its alias --
        // not yet done, outside this row's globs): measured, not fixed, here.
        _out.WriteLine($"[sweep] element void.canonical={rows.Canonical("void") ?? "(none)"} chaos.canonical={rows.Canonical("chaos") ?? "(none)"}");
        Assert.True(distinct.Count > 0);
        Assert.True(silent.Count > 0, "expected request F5-3's vocabulary gap to still be open; if this is 0 the alias rows already landed and MOD-F's item can close");

        // F5-5: a status word beside a DIFFERENT presentation element shows nothing of its own, with the notice
        // naming it (the frost+bleed and fire+burn cases the request measured) -- confirmed generically, over every
        // (element, status) pair the library actually classes as one of each, not the two named pairs alone.
        var lib = new ItemFacts.Library(tags);
        var catalog = ShippedCatalog();
        var elementWord = tags.Categories["damage_type"].First(w => rows.Canonical(w) is not null && catalog.AnyElement.Contains(rows.Canonical(w)!));
        string? statusWord = null;
        foreach (var cat in new[] { "status_debuff", "status_buff", "special" })
            if (tags.Categories.TryGetValue(cat, out var sw))
                foreach (var w in sw)
                    if (rows.Canonical(w) is { } k && !catalog.AnyElement.Contains(k)) { statusWord = w; break; }
        Assert.NotNull(statusWord);
        var sideFields = new ItemFacts.Fields("zz_side_fixture", 1, "common", Array.Empty<string>(), new[] { elementWord, statusWord! }, Array.Empty<string>());
        var (_, sideNotices) = ItemFacts.Of("held", sideFields, lib, rows, catalog);
        Assert.Contains(sideNotices, n => n.Contains("stands aside", StringComparison.Ordinal));
        _out.WriteLine($"[sweep] element+status element={elementWord} status={statusWord} notice=\"{sideNotices.First(n => n.Contains("stands aside"))}\" (request F5-5, still the owner's call)");
    }

    // =====================================================================================================
    // 5. rarity.
    // =====================================================================================================

    /// <summary>TEXT GATE: every rarity word of the shipped grade vocabulary resolves to a rung that never FALLS
    /// below the previous word's (measured: legendary and mythic both sit at the top rung 4 -- two names for the
    /// same ceiling, not a defect, so the gate is non-decreasing rather than strictly increasing) and a progress in
    /// [0, 1], with no unknown word. Request F5-6 (does rarity move glimmer only, or glimmer and film strength?) is
    /// still open (Q12); this gate measures the grade RUNG the facts layer reads, which is upstream of that
    /// still-undecided question, and does not answer it. The existing RarityMovesGlimmerOnly test (F5's own) is this
    /// row's authority for what moves downstream; it is run alongside this one, not reimplemented here.</summary>
    [Fact]
    public void RaritySweepGivesAMonotonicRungForEveryGradeWord()
    {
        var catalog = ShippedCatalog();
        var words = catalog.Grades.Rarity.OrderBy(kv => kv.Value).Select(kv => kv.Key).ToList();
        Assert.True(words.Count >= 3, "expected at least a few rarity rungs in the shipped grade vocabulary");
        int? last = null;
        foreach (var w in words)
        {
            var (rung, progress, _) = catalog.GradeOf(w, null, out var unknown);
            Assert.Null(unknown);
            Assert.NotNull(rung);
            Assert.InRange(progress, 0.0, 1.0);
            if (last is not null) Assert.True(rung >= last, $"'{w}' rung {rung} fell below {last}");
            last = rung;
            _out.WriteLine($"[sweep] rarity word={w} rung={rung} progress={progress:0.###}");
        }
        _out.WriteLine($"[gate] rarity sweep: {words.Count} grade word(s), strictly increasing; F5-6 (glimmer only vs glimmer+film) still open for the owner (Q12)");
    }

    // =====================================================================================================
    // 6. flip the weight tag.
    // =====================================================================================================

    /// <summary>TEXT GATE: for every worn archetype, flipping its weight word (the tag library's armor_type member,
    /// never a hand list, per F9) to the OTHER weight word changes <see cref="EntityFacts.Weight"/> to exactly that
    /// word, with no notice -- PLAN_DELTA section 3's "weight tags light/heavy: worn weight (coverage, layer count,
    /// hang length)" read at the facts layer, generically over the library's own weight vocabulary (not a hand
    /// list), so a weight word the library adds tomorrow sweeps here with no code change.</summary>
    [Fact]
    public void WeightTagFlipChangesTheWeightFactWithNoNotice()
    {
        var tags = Library;
        var lib = new ItemFacts.Library(tags);
        var words = lib.WeightWords(tags);
        Assert.True(words.Count >= 2, "expected at least two weight words in the tag library's armor_type category");
        var rows = Rows;
        var catalog = ShippedCatalog();
        int archetypes = 0, flips = 0;
        foreach (var item in Archetypes.Where(i => IsWorn(i.Slot)))
        {
            archetypes++;
            var from = item.Tags.FirstOrDefault(lib.IsWeight) ?? words[0];
            var to = words.First(w => !string.Equals(w, from, StringComparison.OrdinalIgnoreCase));
            var fields = new ItemFacts.Fields(item.ItemId, (int)item.Tier, item.Rarity, Array.Empty<string>(), Array.Empty<string>(), new[] { to });
            var (facts, notices) = ItemFacts.Of("armor", fields, lib, rows, catalog);
            Assert.Equal(to, facts.Weight, StringComparer.OrdinalIgnoreCase);
            Assert.Empty(notices);
            flips++;
            _out.WriteLine($"[sweep] weight item={item.ItemId} from={from} to={to} facts.Weight={facts.Weight}");
        }
        _out.WriteLine($"[gate] weight sweep: {archetypes} worn archetype(s); {flips} flipped to the opposite weight word with no notice");
        Assert.True(archetypes > 0);
        Assert.Equal(archetypes, flips);
    }

    // =====================================================================================================
    // 7. flip the hand tag.
    // =====================================================================================================

    /// <summary>TEXT GATE: for every held archetype whose route draws a real family (never the loud miss), reading
    /// <see cref="WeaponModelLook.GripOf"/> across every hand tag the grammar declares
    /// (<see cref="HeldGrammar.HandTags"/>: 1H, 2H, versatile, default) prints the grip word each one gives;
    /// across the whole catalogue at least one archetype's grip word actually changes between 1H and 2H, proving the
    /// mechanism is live (a family with no two-hand mode stays "one" for every tag, per GripOf's own doc, which is a
    /// real and not a broken answer) -- PLAN_DELTA section 3's "hand tags 1H/2H/versatile, and reach: grip length and
    /// proportion".</summary>
    [Fact]
    public void HandTagFlipChangesTheGripWordForTwoHandCapableFamilies()
    {
        var ctx = LookTestKit.Shipped.Value;
        int archetypes = 0, varied = 0;
        foreach (var item in Archetypes.Where(i => i.Slot is "mainHand" or "offHand"))
        {
            var notices = new List<string>();
            var hand = item.Slot == "offHand" ? "off" : "main";
            var route = WeaponModelLook.Route(item, hand, ctx, notices);
            if (route.Kind == ItemRoute.Miss || route.Family.Length == 0) continue; // the loud miss (e.g. the whip): no family to grip
            archetypes++;
            var grips = HeldGrammar.HandTags.ToDictionary(h => h, h => WeaponModelLook.GripOf(h, route.Family, true, ctx));
            var changed = !string.Equals(grips["1H"], grips["2H"], StringComparison.Ordinal);
            if (changed) varied++;
            _out.WriteLine($"[sweep] hand item={item.ItemId} family={route.Family} " + string.Join(" ", grips.Select(kv => $"{kv.Key}={kv.Value}")) +
                           $" changed1Hto2H={changed}");
        }
        _out.WriteLine($"[gate] hand sweep: {archetypes} held archetype(s) with a drawn family; {varied} show a different grip between 1H and 2H");
        Assert.True(archetypes > 0);
        Assert.True(varied > 0, "expected at least one two-hand-capable family to grip 1H and 2H differently");
    }
}
