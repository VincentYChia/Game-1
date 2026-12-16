using System.Reflection;
using System.Text.Json.Nodes;
using Game1.Core.Combat;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Core.Tags;
using Game1.Core.Vfx;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// IT2, the item route table from the JSON fields (PLAN_DELTA rev 3 row IT2, section 3): every shipped equipment item
/// routes from its fields alone, a new subtype word routes by the class words in its tags, the whip and an unknown class
/// are the loud miss, and no route names an item id. Each lint below is a function over the config, so the same function
/// is shown green on the shipped file and red on a fixture.
///
/// The mutation that turns each red:
/// - read the item id anywhere in a route (a materialOverrides-style row keyed on an id): NoRouteNamesAnItemId;
/// - send any shipped item somewhere new, reorder a slot, or change a notice: TodaysEquippablesLookByteEqual;
/// - drop the classTags step (a new subtype word is the placeholder again): ANewSubtypeWordRoutesByTheClassWordsInItsTags;
/// - give the whip a plausible class (a synonyms or classTags row for "whip"): TheWhipAndAnUnknownClassAreTheLoudMiss;
/// - let routes.synonyms drift from the sim's WeaponClass: EverySwungWordIsASynonymOfItsOwnClass;
/// - route by a tag-library word of another category (light, shield): NoRouteTagWordIsAnotherTagLibraryCategory;
/// - name a family nothing draws: EveryRouteValueIsDrawable;
/// - hardcode the slot order again and edit slotCodes: TheSlotListsAreReadFromTheFile.
/// </summary>
public class ItemRouteTests(ITestOutputHelper output)
{
    private static LookContext Legacy => LookTestKit.Shipped.Value;

    private static LookContext Composed => HeldKit.Context(HeldKit.Weapons.Value, player: false);

    /// <summary>The shipped gear-looks.json as a mutable tree (for the fixtures).</summary>
    private static JsonObject ShippedGearJson()
        => JsonNode.Parse(File.ReadAllText(Path.Combine(LookTestKit.Root, "Definitions.JSON", GearLooksConfig.FileName)))!.AsObject();

    private static GearLooksConfig GearWith(Action<JsonObject> edit)
    {
        var json = ShippedGearJson();
        edit(json);
        return GearLooksConfig.Parse(json.ToJsonString());
    }

    /// <summary>The shipped look context with a fixture gear-looks.json (and optionally a fixture held catalog).</summary>
    private static LookContext CtxWith(GearLooksConfig gear, bool composed, WeaponModelsCatalog? weapons = null)
    {
        var root = LookTestKit.Root;
        var (ctx, notices) = LookContext.Create(gear, LookTestKit.Kit(), weapons ?? HeldKit.Weapons.Value, MaterialPaletteConfig.Load(root).Config,
                                                NpcLooksConfig.Load(root).Config, GameEquipment.Rows.Value, WeaponFxConfig.Load(root),
                                                LookTestKit.Recipes.Value, root);
        Assert.Empty(notices);
        return composed ? ctx.WithPaths(GearPathMode.Legacy, HeldPathMode.Composed, HeldKit.Details.Value, null) : ctx;
    }

    private static EquipmentItem Synthetic(string id, string type, string subtype, string slot, params string[] tags)
        => new() { ItemId = id, Name = id, Tier = 2, Rarity = "common", Slot = slot, ItemType = type, Subtype = subtype, Tags = tags.ToList() };

    private static string Line(EquipmentItem item, ItemRoute r)
        => $"{item.ItemId} (type {item.ItemType}, subtype {item.Subtype}, slot {item.Slot}, tags [{string.Join(", ", item.Tags)}]) -> " +
           $"{r.Kind} {r.Family}{(r.PoseClass.Length > 0 ? " pose " + r.PoseClass : "")} | {string.Join("; ", r.Chose)}";

    // ---- the byte-equal witness ------------------------------------------------------------------------------------

    [Fact]
    public void TodaysEquippablesLookByteEqual()
    {
        var want = ItemRouteGolden.Fixture().Split('\n');
        var got = ItemRouteGolden.Text().Split('\n');
        var diffs = Enumerable.Range(0, Math.Max(want.Length, got.Length))
                              .Where(i => i >= want.Length || i >= got.Length || want[i] != got[i]).ToList();
        output.WriteLine($"[it2] G2 golden lines {want.Length - 1}, now {got.Length - 1}, differing {diffs.Count}");
        foreach (var i in diffs.Take(10))
            output.WriteLine($"  line {i + 1}:\n    was {(i < want.Length ? want[i] : "(none)")}\n    now {(i < got.Length ? got[i] : "(none)")}");
        Assert.Empty(diffs);
    }

    // ---- every shipped item, from its fields -----------------------------------------------------------------------

    [Fact]
    public void EveryShippedEquippableRoutesFromItsFields()
    {
        var byType = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var misses = new List<string>();
        foreach (var (path, ctx) in new[] { ("legacy", Legacy), ("composed", Composed) })
        {
            foreach (var item in ItemRouteGolden.Shipped())
            {
                var notices = new List<string>();
                var r = GearLook.Route(item, item.Slot, ctx, notices);
                output.WriteLine($"[it2] route {path} " + Line(item, r));
                foreach (var n in notices) output.WriteLine("    " + n);
                Assert.NotEmpty(r.Chose);
                Assert.NotEqual(ItemRoute.None, r.Kind);
                if (path == "legacy") byType[item.ItemType] = byType.GetValueOrDefault(item.ItemType) + 1;
                if (r.IsMiss)
                {
                    misses.Add($"{path}:{item.ItemId}");
                    Assert.Contains(notices, n => n.Contains("placeholder", StringComparison.Ordinal));
                }

                // The route IS what the look functions draw: the same family on the same path.
                if (r.Kind is ItemRoute.Armor)
                    Assert.Equal(r.Family, GearLook.For(item, item.Slot, ctx).Family);
                else if (r.Kind is ItemRoute.Accessory)
                    Assert.Equal(r.Family, Assert.Single(GearLook.For(item, item.Slot, ctx).Pieces).PieceId);
                else
                {
                    var hand = ctx.Gear.SlotMap[item.Slot]["held.".Length..];
                    var held = WeaponModelLook.For(item, hand, true, ctx).Held!;
                    // The composed path draws the presentation class of a D181 word; every other family is the route's.
                    if (!(r.IsMiss && held.Grammar > 0)) Assert.Equal(r.Family, held.Family);
                    Assert.Equal(r.PoseClass, held.PoseClass);
                }
            }
        }
        output.WriteLine($"[it2] G1 by type: {string.Join(", ", byType.Select(kv => $"{kv.Key} {kv.Value}"))}; misses [{string.Join(", ", misses)}]");
        Assert.Equal(new SortedDictionary<string, int>(StringComparer.Ordinal)
                     { ["accessory"] = 3, ["armor"] = 6, ["shield"] = 1, ["tool"] = 13, ["weapon"] = 15 }, byType);
        Assert.Equal(new[] { "composed:lightning_chain_whip", "legacy:lightning_chain_whip" }, misses.Order(StringComparer.Ordinal));
    }

    // ---- a new word, by its tags -----------------------------------------------------------------------------------

    [Fact]
    public void ANewSubtypeWordRoutesByTheClassWordsInItsTags()
    {
        // A cleaver: a subtype word no table and no sim row knows, with the class word "axe" in its tags (and a frost
        // element, which the route never reads: element is the stack's).
        var cleaver = Synthetic("synthetic_frost_cleaver", "weapon", "cleaver", "mainHand", "melee", "axe", "frost", "1H");
        Assert.Equal((WeaponClass.Unarmed, true, false), WeaponClass.Resolve(cleaver.ItemType, cleaver.Subtype, cleaver.Tags));
        foreach (var (path, ctx) in new[] { ("legacy", Legacy), ("composed", Composed) })
        {
            var notices = new List<string>();
            var r = GearLook.Route(cleaver, cleaver.Slot, ctx, notices);
            output.WriteLine($"[it2] G3 {path} " + Line(cleaver, r));
            foreach (var n in notices) output.WriteLine("    " + n);
            Assert.Equal(ItemRoute.Drawn, r.Kind);
            Assert.Equal("axe", r.Family);
            Assert.Equal("unarmed", r.PoseClass);   // the sim swings it bare-handed: combat is unchanged
            Assert.Contains(r.Chose, c => c.StartsWith("tag 'axe' -> axe (routes.classTags", StringComparison.Ordinal));
            Assert.Single(notices, n => n.Contains("by its tag 'axe'", StringComparison.Ordinal));
            var held = WeaponModelLook.For(cleaver, "main", true, ctx).Held!;
            Assert.Equal("axe", held.Family);
            Assert.Equal("unarmed", held.PoseClass);
        }

        // A new tool word routes by its tool class word, in the tool hand and in the main hand alike.
        var mattock = Synthetic("synthetic_mattock", "tool", "mattock", "pickaxe", "tool", "pickaxe");
        var toolHand = GearLook.Route(mattock, "pickaxe", Legacy, new List<string>());
        output.WriteLine("[it2] G3 tool hand " + Line(mattock, toolHand));
        Assert.Equal((ItemRoute.Tool, "pickaxe", "tool"), (toolHand.Kind, toolHand.Family, toolHand.PoseClass));
        var mainMattock = Synthetic("synthetic_mattock", "tool", "mattock", "mainHand", "tool", "pickaxe");
        var mainHand = GearLook.Route(mainMattock, "mainHand", Legacy, new List<string>());
        output.WriteLine("[it2] G3 main hand " + Line(mainMattock, mainHand));
        Assert.Equal((ItemRoute.Drawn, "pickaxe", "toolSwing"), (mainHand.Kind, mainHand.Family, mainHand.PoseClass));

        // A new subtype word is ONE synonyms row: the cutlass draws as sword_1h with no other edit, and still swings bare.
        var gear = GearWith(j => j["routes"]!["synonyms"]!["cutlass"] = "sword_1h");
        var cutlass = Synthetic("synthetic_cutlass", "weapon", "cutlass", "mainHand", "melee");
        var byRow = GearLook.Route(cutlass, "mainHand", CtxWith(gear, composed: true), new List<string>());
        output.WriteLine("[it2] G3 synonyms row " + Line(cutlass, byRow));
        Assert.Equal((ItemRoute.Drawn, "sword_1h", "unarmed"), (byRow.Kind, byRow.Family, byRow.PoseClass));
    }

    // ---- the loud miss ---------------------------------------------------------------------------------------------

    [Fact]
    public void TheWhipAndAnUnknownClassAreTheLoudMiss()
    {
        var whip = GameEquipment.Item("lightning_chain_whip");
        var notices = new List<string>();
        var r = GearLook.Route(whip, whip.Slot, Legacy, notices);
        output.WriteLine("[it2] G4 " + Line(whip, r));
        Assert.Equal((ItemRoute.Miss, "placeholder"), (r.Kind, r.Family));
        Assert.Contains("[looks] lightning_chain_whip: 'whip' resolves to no weapon class, shield or tool; drawn as the marked placeholder", notices);

        // Any unknown class: a class word that names a class nothing can draw is the placeholder, never a nearby model.
        var gear = GearWith(j => j["routes"]!["classTags"]!["whip"] = "whip");
        notices.Clear();
        var unknown = GearLook.Route(whip, whip.Slot, CtxWith(gear, composed: true), notices);
        output.WriteLine("[it2] G4 unknown class " + Line(whip, unknown));
        foreach (var n in notices) output.WriteLine("    " + n);
        Assert.Equal((ItemRoute.Miss, "placeholder"), (unknown.Kind, unknown.Family));
        Assert.Contains(notices, n => n.Contains("its tag 'whip' names class 'whip'", StringComparison.Ordinal));

        // An unknown subtype with no class word in its tags is the same loud miss.
        var nothing = Synthetic("synthetic_flail", "weapon", "flail", "mainHand", "melee", "heavy");
        notices.Clear();
        Assert.Equal(ItemRoute.Miss, GearLook.Route(nothing, "mainHand", Legacy, notices).Kind);
        Assert.Contains(notices, n => n.Contains("'flail' resolves to no weapon class", StringComparison.Ordinal));
    }

    // ---- no route names an item id ---------------------------------------------------------------------------------

    /// <summary>Every key and value a route reads, by the table that holds it.</summary>
    internal static IEnumerable<(string Table, string Word)> RouteWords(GearLooksConfig g)
    {
        foreach (var w in g.Routes.ShieldTypes) yield return ("routes.shieldTypes", w);
        foreach (var w in g.Routes.ToolTypes) yield return ("routes.toolTypes", w);
        foreach (var (table, map) in new[] { ("routes.synonyms", g.Routes.Synonyms), ("routes.classTags", g.Routes.ClassTags),
                                             ("routes.toolTags", g.Routes.ToolTags), ("shieldSubtypes", g.ShieldSubtypes),
                                             ("toolSubtypes", g.ToolSubtypes), ("accessorySubtypes", g.AccessorySubtypes),
                                             ("subtypeWeight", g.SubtypeWeight), ("subtypeFamily", g.SubtypeFamily), ("slotMap", g.SlotMap) })
            foreach (var (k, v) in map) { yield return (table, k); yield return (table, v); }
        foreach (var k in g.SlotCodes.Keys) yield return ("slotCodes", k);
        foreach (var w in g.WeightTags) yield return ("weightTags", w);
        foreach (var (slot, byWeight) in g.FamilyFor)
        {
            yield return ("familyFor", slot);
            foreach (var (weight, fams) in byWeight)
            {
                yield return ("familyFor", weight);
                foreach (var f in fams) yield return ("familyFor", f);
            }
        }
    }

    /// <summary>Every item id the content names (itemId and materialId, in the item files and the installed updates'
    /// files, the recipes among them).</summary>
    internal static HashSet<string> ContentItemIds()
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        void Walk(JsonNode? n)
        {
            if (n is JsonObject o)
            {
                // A material is an item too (an ingot, a pelt, a crystal): its materialId names it as itemId names gear.
                foreach (var key in new[] { "itemId", "materialId" })
                    if (o.TryGetPropertyValue(key, out var v) && v is JsonValue jv && jv.TryGetValue<string>(out var id)) ids.Add(id);
                foreach (var (_, c) in o) Walk(c);
            }
            else if (n is JsonArray a) foreach (var c in a) Walk(c);
        }
        var root = LookTestKit.Root;
        var dirs = new[] { Path.Combine(root, "items.JSON") }.Concat(Directory.GetDirectories(root, "Update-*"));
        foreach (var dir in dirs.Where(Directory.Exists))
            foreach (var f in Directory.GetFiles(dir, "*.*", SearchOption.TopDirectoryOnly)
                                       .Where(f => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal))
            {
                try { Walk(JsonNode.Parse(File.ReadAllText(f))); }
                catch (System.Text.Json.JsonException) { /* a non-JSON file under the tree names no item */ }
            }
        return ids;
    }

    internal static List<string> IdRoutes(GearLooksConfig g, HashSet<string> ids)
        => RouteWords(g).Where(tw => ids.Contains(tw.Word)).Select(tw => $"{tw.Table}: '{tw.Word}' is an item id").Distinct().ToList();

    [Fact]
    public void NoRouteNamesAnItemId()
    {
        var ids = ContentItemIds();
        var shipped = Legacy.Gear;
        var found = IdRoutes(shipped, ids);
        output.WriteLine($"[it2] G5 {RouteWords(shipped).Count()} route words against {ids.Count} content item ids: {found.Count} id route(s)");
        Assert.True(ids.Count >= 150, $"only {ids.Count} item ids found under the content root");
        Assert.Contains("iron_shortsword", ids);
        Assert.Empty(found);
        // The eight id-keyed material overrides are gone from the file (F7 reads materials from the recipe).
        Assert.False(ShippedGearJson().ContainsKey("materialOverrides"));

        // Red on a fixture: a synonyms row keyed on an item's id.
        var fixture = GearWith(j => j["routes"]!["synonyms"]!["iron_shortsword"] = "sword_1h");
        Assert.Equal(new[] { "routes.synonyms: 'iron_shortsword' is an item id" }, IdRoutes(fixture, ids));
    }

    // ---- the lints that keep the table honest ----------------------------------------------------------------------

    /// <summary>Every word the sim swings (WeaponClass's map) that routes.synonyms leaves out or draws as another class.</summary>
    internal static List<string> SynonymDrift(HeldRoutes routes)
        => WeaponClass.WordMap.Where(kv => !routes.Synonyms.TryGetValue(kv.Key, out var c) || c != kv.Value)
                      .Select(kv => $"'{kv.Key}': the sim swings {kv.Value}, routes.synonyms says {(routes.Synonyms.TryGetValue(kv.Key, out var c) ? c : "nothing")}")
                      .OrderBy(s => s, StringComparer.Ordinal).ToList();

    [Fact]
    public void EverySwungWordIsASynonymOfItsOwnClass()
    {
        var drift = SynonymDrift(Legacy.Gear.Routes);
        output.WriteLine($"[it2] G6 {WeaponClass.WordMap.Count} sim words, {WeaponClass.WordMap.Count - drift.Count} agree, drift [{string.Join("; ", drift)}]");
        Assert.Empty(drift);

        // Red on a fixture, and at run time the sim's class is drawn with a notice (a model never disagrees with its swing).
        var gear = GearWith(j => j["routes"]!["synonyms"]!["longsword"] = "sword_2h");
        Assert.Equal(new[] { "'longsword': the sim swings sword_1h, routes.synonyms says sword_2h" }, SynonymDrift(gear.Routes));
        var notices = new List<string>();
        var r = GearLook.Route(GameEquipment.Item("steel_longsword"), "mainHand", CtxWith(gear, composed: false), notices);
        Assert.Equal(("sword_1h", "sword_1h"), (r.Family, r.PoseClass));
        Assert.Contains(notices, n => n.Contains("draws 'longsword' as 'sword_2h', but the sim swings it as 'sword_1h'", StringComparison.Ordinal));
    }

    /// <summary>Request F5-2 rule 2 for the route table: a tag word a route reads is never a member of a tag-library
    /// category (by name, by definition or by alias). light is a weight and shield a status, so routing by either
    /// would turn every light tunic or warded item into something it is not.</summary>
    internal static List<string> LibraryClashes(HeldRoutes routes, TagRegistry lib)
    {
        var members = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (cat, words) in lib.Categories)
            foreach (var w in words) members.TryAdd(w, cat);
        foreach (var (name, def) in lib.Definitions) members.TryAdd(name, def.Category);
        foreach (var (alias, name) in lib.Aliases) members.TryAdd(alias, "an alias of " + name);
        return routes.ClassTags.Keys.Select(k => ("routes.classTags", k)).Concat(routes.ToolTags.Keys.Select(k => ("routes.toolTags", k)))
                     .Where(tw => members.ContainsKey(tw.k)).Select(tw => $"{tw.Item1}: '{tw.k}' is tag-library {members[tw.k]}")
                     .OrderBy(s => s, StringComparer.Ordinal).ToList();
    }

    [Fact]
    public void NoRouteTagWordIsAnotherTagLibraryCategory()
    {
        var lib = TagRegistry.LoadFrom(LookTestKit.Root);
        var clashes = LibraryClashes(Legacy.Gear.Routes, lib);
        var routes = Legacy.Gear.Routes;
        output.WriteLine($"[it2] G7 {routes.ClassTags.Count + routes.ToolTags.Count} tag words against {lib.Categories.Sum(c => c.Value.Count)} " +
                         $"library words: clashes [{string.Join("; ", clashes)}]");
        Assert.Empty(clashes);

        var fixture = GearWith(j =>
        {
            j["routes"]!["classTags"]!["light"] = "dagger";
            j["routes"]!["toolTags"]!["shield"] = "pickaxe";
        });
        var red = LibraryClashes(fixture.Routes, lib);
        output.WriteLine($"[it2] G7 fixture: [{string.Join("; ", red)}]");
        Assert.Equal(2, red.Count);
        Assert.Contains(red, s => s.StartsWith("routes.classTags: 'light'", StringComparison.Ordinal));
        Assert.Contains(red, s => s.StartsWith("routes.toolTags: 'shield'", StringComparison.Ordinal));
    }

    /// <summary>Every route value no path can draw (a held class or family neither the legacy table nor a class row
    /// knows; a shield word that is no shield family; an accessory word with no kit piece).</summary>
    internal static List<string> Undrawable(LookContext ctx)
    {
        var g = ctx.Gear;
        var bad = new List<string>();
        foreach (var (table, map) in new[] { ("routes.synonyms", g.Routes.Synonyms), ("routes.classTags", g.Routes.ClassTags),
                                             ("routes.toolTags", g.Routes.ToolTags), ("toolSubtypes", g.ToolSubtypes) })
            foreach (var (k, v) in map)
                if (!WeaponModelLook.Drawable(v, ctx)) bad.Add($"{table}.{k}: '{v}' draws nothing");
        foreach (var (k, v) in g.ShieldSubtypes)
            if (!ctx.Weapons.Families.TryGetValue(v, out var f) || f.Kind != HeldKind.Shield) bad.Add($"shieldSubtypes.{k}: '{v}' is no shield family");
        foreach (var (k, v) in g.AccessorySubtypes)
            if (!ctx.Kit.Pieces.ContainsKey(v)) bad.Add($"accessorySubtypes.{k}: '{v}' is no kit piece");
        return bad;
    }

    [Fact]
    public void EveryRouteValueIsDrawable()
    {
        foreach (var (path, ctx) in new[] { ("legacy", Legacy), ("composed", Composed) })
        {
            var bad = Undrawable(ctx);
            output.WriteLine($"[it2] G8 {path}: undrawable [{string.Join("; ", bad)}]");
            Assert.Empty(bad);
        }
        var fixture = CtxWith(GearWith(j => j["routes"]!["classTags"]!["whip"] = "whip"), composed: true);
        Assert.Equal(new[] { "routes.classTags.whip: 'whip' draws nothing" }, Undrawable(fixture));
    }

    // ---- the slot order from the file -------------------------------------------------------------------------------

    [Fact]
    public void TheSlotListsAreReadFromTheFile()
    {
        var gear = Legacy.Gear;
        output.WriteLine($"[it2] G9 worn [{string.Join(", ", GearLook.WornSlotsOf(gear))}] armor [{string.Join(", ", GearLook.ArmorSlotsOf(gear))}] " +
                         $"main {GearLook.HeldSlotOf(gear, "held.main")} off {GearLook.HeldSlotOf(gear, "held.off")}");
        Assert.Equal(new[] { "helmet", "chestplate", "gauntlets", "leggings", "boots", "accessory" }, PlayerLook.WornSlots);
        Assert.Equal(new[] { "helmet", "chestplate", "gauntlets", "leggings", "boots" }, GearLook.ArmorSlots);
        Assert.Equal(PlayerLook.WornSlots, GearLook.WornSlotsOf(gear));
        Assert.Equal(GearLook.ArmorSlots, GearLook.ArmorSlotsOf(gear));
        Assert.Equal("mainHand", GearLook.HeldSlotOf(gear, "held.main"));
        Assert.Equal("offHand", GearLook.HeldSlotOf(gear, "held.off"));

        // Red on a fixture: swap two codes and the order follows the file, not a list in code.
        var swapped = GearWith(j =>
        {
            j["slotCodes"]!["helmet"] = 5;
            j["slotCodes"]!["boots"] = 1;
        });
        Assert.Equal(new[] { "boots", "chestplate", "gauntlets", "leggings", "helmet", "accessory" }, GearLook.WornSlotsOf(swapped));
    }

    // ---- request H3-1: a drawn family with no hold row is named ------------------------------------------------------

    [Fact]
    public void ARoutedFamilyWithNoHoldRowIsNamed()
    {
        foreach (var item in ItemRouteGolden.Shipped())
        {
            var notices = new List<string>();
            GearLook.Route(item, item.Slot, Composed, notices);
            Assert.DoesNotContain(notices, n => n.Contains("has no hold row", StringComparison.Ordinal));
        }
        var json = JsonNode.Parse(File.ReadAllText(Path.Combine(LookTestKit.Root, "Definitions.JSON", WeaponModelsCatalog.FileName)))!.AsObject();
        json["hold"]!.AsObject().Remove("axe");
        var weapons = WeaponModelsCatalog.Parse(json.ToJsonString(), HeldKit.Weapons.Value.Parts);
        var fixture = new List<string>();
        var r = GearLook.Route(GameEquipment.Item("steel_battleaxe"), "mainHand", CtxWith(Legacy.Gear, composed: false, weapons), fixture);
        output.WriteLine("[it2] G10 fixture: " + string.Join(" | ", fixture));
        Assert.Equal("axe", r.Family);
        Assert.Contains("[looks] steel_battleaxe: held family 'axe' has no hold row 'axe' in weapon-models.json; it is held at a zero orientation", fixture);
    }

    // ---- request MG-S2.F0-1 item 1: the complete-mode guard can fail --------------------------------------------------

    [Fact]
    public void TheEmbeddedCopysCompleteParseThrowsOnAMissingSetting()
    {
        // The parser of the embedded copy (builtIn null, the COMPLETE reader) is private by design: BuiltIn is its one
        // caller. It is reached by reflection, as EnvelopeTests reaches Core's internals (Core grants no InternalsVisibleTo).
        var parse = typeof(GearLooksConfig).GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
                                           .Single(m => m.Name == "Parse" && m.GetParameters().Length == 2);
        var json = ShippedGearJson();
        Assert.IsType<GearLooksConfig>(parse.Invoke(null, new object?[] { json.ToJsonString(), null }));
        json.Remove("routes");
        var e = Assert.Throws<TargetInvocationException>(() => parse.Invoke(null, new object?[] { json.ToJsonString(), null }));
        var inner = Assert.IsType<FormatException>(e.InnerException);
        Assert.Contains("routes: missing from the embedded copy", inner.Message, StringComparison.Ordinal);
        // The run-time parse of the same text is one notice and the built-in's value, never a throw.
        var runtime = GearLooksConfig.Parse(json.ToJsonString());
        Assert.Contains("routes: missing, using the built-in value", runtime.Notices);
        Assert.Equal(GearLooksConfig.BuiltIn.Routes, runtime.Routes);
    }
}
