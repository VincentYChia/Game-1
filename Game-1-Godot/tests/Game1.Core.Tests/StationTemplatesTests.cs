using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Game1.Core.Data;
using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// IT7 (PLAN row IT7), the composer's half of the station templates (the builder's half, the spike's S2-S6, is
/// <c>Game1.Visual.Tests.StationTemplatesBuildTests</c>). The text gates, each with a threshold fixed in
/// checkpoints/people/S2.IT7/PROGRESS.md before it was measured:
/// <list type="bullet">
/// <item>T1 <see cref="EveryShippedStationRoutesFromItsFieldsAlone"/>: the 20 placements resolve to their content records
///   and templates with 0 notices, each printed with the field that chose it; no route word is a content id;</item>
/// <item>T2 <see cref="TheTableAndTheGrammarLintClean"/>: station-looks.json's lint is empty and no grammar or library lint
///   line names the placed chassis;</item>
/// <item>T3 <see cref="TheCollisionBoxIsEqualAcrossTiers"/>: one footprint per template whatever the tier, a tier key in a
///   footprint refused at load, and the world's BuildStations reads its box from the footprint alone;</item>
/// <item>T4 <see cref="TierIsFinishOnTheShippedStations"/>: the same outline kinds at every tier, the finish rungs arrive
///   in order (strap T2, plate T3, trim and glow T4), and every slab's bevel is crisper at T4 than at T1;</item>
/// <item>T5 the loud miss, T6 the tag route, T7 the recipe's material, T8 the frame and T9 determinism;</item>
/// <item>T10 <see cref="TheLoomDrillIsRowsOnly"/>: the loom composes at T1-T4 from rows alone.</item>
/// </list>
/// </summary>
public sealed class StationTemplatesTests(ITestOutputHelper output)
{
    /// <summary>The five shipped templates and the subtype word each is routed by (the content's own words).</summary>
    public static readonly (string Type, string Template)[] Shipped =
        [("smithing", "forge"), ("refining", "refinery"), ("adornments", "altar"), ("alchemy", "alchemy_table"), ("engineering", "engineering_bench")];

    private static readonly Lazy<StationLooksConfig> Table = new(() =>
    {
        var (cfg, warning) = StationLooksConfig.Load(LookTestKit.Root);
        Assert.True(cfg is not null, warning);
        return cfg!;
    });

    private static readonly Lazy<MaterialDatabase> Materials = new(() =>
    {
        var db = new MaterialDatabase();
        db.LoadFromFiles(LookTestKit.Root);
        return db;
    });

    private static IReadOnlyDictionary<string, string> Hints => LookTestKit.Shipped.Value.MaterialHints;

    private static StationLook LookOf(StationPlacement at, StationLooksConfig cfg, WeaponModelsCatalog weapons, ICollection<string> notices,
                                      IEnumerable<MaterialDefinition>? materials = null)
        => StationLooks.For(StationLooks.Definition(cfg, materials ?? Materials.Value.Materials.Values, at, notices), at, cfg, weapons, Hints, HeldKit.Palette);

    // ---- T1 -------------------------------------------------------------------------------------------------------

    [Fact]
    public void EveryShippedStationRoutesFromItsFieldsAlone()
    {
        var cfg = Table.Value;
        var problems = new List<string>();
        var placements = cfg.Placements();
        Assert.Equal(20, placements.Count);
        foreach (var at in placements)
        {
            var notices = new List<string>();
            var f = StationLooks.Definition(cfg, Materials.Value.Materials.Values, at, notices);
            var look = StationLooks.For(f, at, cfg, HeldKit.Weapons.Value, Hints, HeldKit.Palette);
            notices.AddRange(look.Notices);
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"[it7] T1 {at.Type} T{at.Tier} at ({at.X}, {at.Z}): record {f?.Id ?? "-"} (category {f?.Category}, type {f?.Type}, subtype {f?.Subtype}, tags [{string.Join(", ", f?.Tags ?? [])}]) -> {look.Template} by {look.Route}, form {look.Key?.Form}, material {look.Key?.Material}, {notices.Count} notices"));
            problems.AddRange(notices);
            var want = Shipped.First(s => s.Type == at.Type).Template;
            if (look.Template != want) problems.Add($"{at.Type} T{at.Tier}: routed to {look.Template}, not {want}");
            if (look.Key is null || look.Key.Tier != at.Tier) problems.Add($"{at.Type} T{at.Tier}: no key at its tier");
        }
        // No route word, template or placement word is a content item id (the table never keys a look on one item).
        var ids = Materials.Value.Materials.Keys.ToHashSet(StringComparer.Ordinal);
        var (words, hits) = RouteWordsThatAreIds(cfg, ids);
        foreach (var w in hits) problems.Add($"route word '{w}' is a content id");
        output.WriteLine($"[it7] T1 {words} route words against {ids.Count} content ids: {hits.Count} ids");
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        // The id check can fail (review rv-S2.IT7 minor 4): a route keyed on the content id forge_t1 is listed.
        var (_, red) = RouteWordsThatAreIds(Mutated(t => t["routes"]!["subtypes"]!["forge_t1"] = "forge"), ids);
        output.WriteLine($"  mutated: route word forge_t1 -> ids [{string.Join(", ", red)}]");
        Assert.Equal(new[] { "forge_t1" }, red.ToArray());
    }

    /// <summary>Every route, template and placement word of the table, and those that are content item ids (a look
    /// keyed on one item, which the table must never hold).</summary>
    private static (int Words, IReadOnlyList<string> Ids) RouteWordsThatAreIds(StationLooksConfig cfg, ISet<string> ids)
    {
        var words = cfg.Subtypes.Keys.Concat(cfg.Types.Keys).Concat(cfg.Tags.Keys).Concat(cfg.Templates.Select(t => t.Template)).ToArray();
        return (words.Length, words.Where(ids.Contains).ToList());
    }

    // ---- T2 -------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheTableAndTheGrammarLintClean()
    {
        var lint = Table.Value.Lint(HeldKit.Weapons.Value);
        var grammar = HeldGrammar.LintGrammar(HeldKit.Weapons.Value).Where(Names).ToList();
        var library = HeldGrammar.LintLibrary(HeldKit.Weapons.Value, HeldKit.Details.Value, HeldKit.Palette).Where(Names).ToList();
        output.WriteLine($"[it7] T2 table lint {lint.Count}, grammar lines naming the placed chassis {grammar.Count}, library {library.Count}");
        Assert.Empty(lint.Concat(grammar).Concat(library));
        static bool Names(string l) => l.Contains("station", StringComparison.Ordinal);
        // S1: the placed chassis adds no lint line ANYWHERE: the whole catalog's counts equal those of the same files
        // without chassis.station and weapon-parts-station.json.
        var (without, ww) = CatalogWithStationRows(new JsonObject(), withStation: false);
        Assert.True(without is not null && without.GrammarAvailable, ww);
        var (g0, g1) = (HeldGrammar.LintGrammar(without!).Count, HeldGrammar.LintGrammar(HeldKit.Weapons.Value).Count);
        var (l0, l1) = (HeldGrammar.LintLibrary(without!, HeldKit.Details.Value, HeldKit.Palette).Count,
                        HeldGrammar.LintLibrary(HeldKit.Weapons.Value, HeldKit.Details.Value, HeldKit.Palette).Count);
        output.WriteLine($"[it7] T2 whole-catalog lint lines without the placed chassis: grammar {g0}, library {l0}; with it: grammar {g1}, library {l1}");
        Assert.Equal(g0, g1);
        Assert.Equal(l0, l1);
        // And the lint can fail: a route to a template with no class row, and a column no type route takes.
        var bad = Mutated(t =>
        {
            t["routes"]!["subtypes"]!["spinning_wheel"] = "wheel";
            t["templates"]!["wheel"] = JsonNode.Parse("""{ "footprint": { "width": 1, "depth": 1, "height": 1 } }""");
            t["placements"]!["columns"]!.AsArray().Add(JsonNode.Parse("""{ "type": "spinning", "x": 16 }"""));
        });
        var red = bad.Lint(HeldKit.Weapons.Value);
        foreach (var l in red) output.WriteLine("  mutated: " + l);
        Assert.Contains(red, l => l.Contains("templates.wheel: no class row", StringComparison.Ordinal));
        Assert.Contains(red, l => l.Contains("column type 'spinning'", StringComparison.Ordinal));
    }

    // ---- T3 -------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheCollisionBoxIsEqualAcrossTiers()
    {
        var cfg = Table.Value;
        foreach (var (type, template) in Shipped)
        {
            var boxes = Enumerable.Range(1, 4).Select(t => LookOf(cfg.Placements().First(p => p.Type == type && p.Tier == t), cfg, HeldKit.Weapons.Value, new List<string>()).Footprint).ToArray();
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"[it7] T3 {type} ({template}): {string.Join(" | ", boxes.Select((b, i) => $"T{i + 1} {b.Width}x{b.Depth}x{b.Height}"))}"));
            Assert.All(boxes, b => Assert.Equal(boxes[0], b));
            Assert.Same(cfg.FootprintOf(template), boxes[3]);
        }
        // A footprint keyed by tier is refused at load (the reader is strict), so no row can give a tier its own box.
        var e = Assert.Throws<FormatException>(() => Mutated(t => t["templates"]!["forge"]!["footprint"]!["byTier"] = JsonNode.Parse("""{ "4": 1.6 }""")));
        output.WriteLine("  mutated: " + e.Message);
        Assert.Contains("byTier", e.Message, StringComparison.Ordinal);
        // The world draws the collision from the footprint alone: BuildStations' box is the footprint's, and no tier
        // arithmetic or discipline table is left in it (the billboard's 1.1 + 0.12 x tier and its two dictionaries).
        var body = BuildStationsBody();
        Assert.Contains("var size = new Vector3((float)fp.Width, (float)fp.Height, (float)fp.Depth);", body, StringComparison.Ordinal);
        Assert.Contains("new BoxShape3D { Size = size }", body, StringComparison.Ordinal);
        foreach (var gone in new[] { "0.12f", "BillboardCube", "IconCache", "Dictionary<string, Color>", "iconName" })
            Assert.DoesNotContain(gone, body, StringComparison.Ordinal);
        Assert.False(Regex.IsMatch(body, @"\*\s*(at\.)?[Tt]ier\b|\b(at\.)?[Tt]ier\s*\*"), "BuildStations multiplies by the tier");
    }

    /// <summary>WorldBootstrap.BuildStations' source (the engine side cannot be loaded here: it is a Godot node).</summary>
    private static string BuildStationsBody()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var p = Path.Combine(dir.FullName, "scripts", "WorldBootstrap.cs");
            if (!File.Exists(p)) continue;
            var s = File.ReadAllText(p);
            var a = s.IndexOf("private void BuildStations(", StringComparison.Ordinal);
            Assert.True(a >= 0, "WorldBootstrap.cs has no BuildStations");
            var b = s.IndexOf("private void BuildUi(", a, StringComparison.Ordinal);
            return s[a..(b < 0 ? s.Length : b)];
        }
        throw new FileNotFoundException("scripts/WorldBootstrap.cs");
    }

    // ---- T4 -------------------------------------------------------------------------------------------------------

    /// <summary>The finish rungs of the placed chassis's ladder, by the tier each first appears at (weapon-models.json).</summary>
    public static readonly (string Slot, int From)[] FinishRungs = [("bands", 2), ("inlay", 3), ("trim", 4), ("emitter", 4)];

    [Fact]
    public void TierIsFinishOnTheShippedStations()
    {
        var problems = new List<string>();
        foreach (var (type, template) in Shipped)
        {
            var specs = Enumerable.Range(1, 4).Select(t => HeldKit.Compose(new HeldKey(template, template, HeldGrammar.GripSpanOne, t, "", "", "iron", 0, false))).ToArray();
            var crisp = new List<string>();
            problems.AddRange(FinishProblems(template, specs, crisp));
            output.WriteLine($"[it7] T4 {template}: parts {string.Join("/", specs.Select(s => s.Parts.Count))}; bevels {string.Join("; ", crisp)}");
            foreach (var s in specs) problems.AddRange(s.Notices);
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        // The checks can fail (review rv-S2.IT7 minor 4), on real compositions out of order: a ladder whose T1 is the T2
        // station carries the strap at T1, and a ladder run backwards (T4 first) is out of rung order and blunter at T4.
        var forge = Enumerable.Range(1, 4).Select(t => HeldKit.Compose(new HeldKey("forge", "forge", HeldGrammar.GripSpanOne, t, "", "", "iron", 0, false))).ToArray();
        var strapAtT1 = FinishProblems("forge", [forge[1], forge[1], forge[2], forge[3]], []);
        var backwards = FinishProblems("forge", [forge[3], forge[2], forge[1], forge[0]], []);
        foreach (var l in strapAtT1.Concat(backwards)) output.WriteLine("  mutated: " + l);
        Assert.Contains("forge: bands present at T1 (from T2)", strapAtT1);
        Assert.Contains(backwards, l => l.Contains("is not crisper at T4", StringComparison.Ordinal));
        Assert.Contains("forge: emitter missing at T4 (from T4)", backwards);
    }

    /// <summary>
    /// T4's checks over four compositions in tier order: the outline (the core and fixture kinds) equal at every tier,
    /// each finish rung present exactly from its tier, and every bevelled slab crisper at T4 than at T1 (the bevel law's
    /// 0.45 to 0.15 of its thinnest half). A slab is paired across tiers by its slot, kind and part id with the rung
    /// digit dropped, so the pairing holds whatever order the four are given in.
    /// </summary>
    private static List<string> FinishProblems(string template, IReadOnlyList<HeldSpec> specs, List<string> crisp)
    {
        var problems = new List<string>();
        // The outline: the core and fixture kinds are the same at every tier (tier never changes what a station IS).
        static string Outline(HeldSpec s) => string.Join(",", s.Parts.Where(p => p.Slot is "plinth" or "body" or "top" or "fixture").Select(p => p.Slot + "." + p.Kind + "." + p.Id[(p.Id.LastIndexOf('.') + 1)..]));
        var o1 = Outline(specs[0]);
        for (var t = 2; t <= 4; t++)
            if (Outline(specs[t - 1]) != o1) problems.Add($"{template}: T{t}'s outline kinds differ from T1's");
        foreach (var (slot, from) in FinishRungs)
            for (var t = 1; t <= 4; t++)
                if (specs[t - 1].Parts.Any(p => p.Slot == slot) != (t >= from)) problems.Add($"{template}: {slot} {(t >= from ? "missing" : "present")} at T{t} (from T{from})");
        static string Pair(string slot, string kind, string id) => slot + "|" + kind + "|" + Regex.Replace(id, @"\.r\d\.", ".r.");
        foreach (var p in specs[0].Parts.Where(p => p.Part["bevel"] is not null))
        {
            var p4 = specs[3].Parts.FirstOrDefault(q => Pair(q.Slot, q.Kind, q.Id) == Pair(p.Slot, p.Kind, p.Id) && q.Part["bevel"] is not null);
            if (p4 is null) continue;
            var b1 = p.Part["bevel"]!.GetValue<double>();
            var b4 = p4.Part["bevel"]!.GetValue<double>();
            var suffix = Regex.Replace(p.Id, @"^.*\.r\d\.", "");
            crisp.Add(string.Create(CultureInfo.InvariantCulture, $"{p.Slot}.{p.Kind}.{suffix} {b1:0.0000}->{b4:0.0000}"));
            if (!(b4 < b1)) problems.Add($"{template}: {p.Id}'s bevel is not crisper at T4 ({b1} -> {b4})");
        }
        return problems;
    }

    // ---- T5-T7: the route's other answers ------------------------------------------------------------------------

    [Fact]
    public void AStationWhoseFieldsMapNowhereIsTheLoudMiss()
    {
        var cfg = Table.Value;
        var at = new StationPlacement("pottery", 1, 0, 0);
        var odd = new StationFields("synthetic_wheel", "station", "pottery", "kick_wheel", 1, "common", ["station", "clay"]);
        var look = StationLooks.For(odd, at, cfg, HeldKit.Weapons.Value, Hints, HeldKit.Palette);
        output.WriteLine($"[it7] T5 {look.Route} -> {look.Template ?? "MISS"}: {string.Join(" | ", look.Notices)}");
        Assert.Null(look.Template);
        Assert.Null(look.Key);
        Assert.Equal(StationLooksConfig.MissFootprint, look.Footprint);
        Assert.Single(look.Notices);
        Assert.Contains("drawn as the marked box", look.Notices[0], StringComparison.Ordinal);
        // A record of another category is never routed as a station, whatever its words.
        var notStation = StationLooks.Route(odd with { Category = "equipment", Subtype = "forge" }, cfg);
        Assert.Null(notStation.Template);
    }

    [Fact]
    public void AStationWithANewSubtypeWordRoutesByItsTags()
    {
        // An invented station whose subtype no row names and whose type is the crafting-stations-1 word, but whose tags say
        // forge: it is drawn as the forge, by the tag, with no row naming it.
        var cfg = Table.Value;
        var f = new StationFields("synthetic_anvil", "station", "crafting", "anvil_stone", 2, "uncommon", ["station", "forge", "standard"]);
        var (template, route) = StationLooks.Route(f, cfg);
        output.WriteLine($"[it7] T6 {f.Subtype}/{f.Type}/[{string.Join(",", f.Tags)}] -> {template} by {route}");
        Assert.Equal("forge", template);
        Assert.Equal("tag forge", route);
    }

    [Fact]
    public void TheMaterialComesFromTheRecipe()
    {
        var cfg = Table.Value;
        // forge_t1 is granite and iron_ingot: the metal is the field (RecipeMaterials), so the forge is iron.
        var smith1 = cfg.Placements().First(p => p.Type == "smithing" && p.Tier == 1);
        var n = new List<string>();
        var look = LookOf(smith1, cfg, HeldKit.Weapons.Value, n);
        output.WriteLine($"[it7] T7 smithing T1 material {look.Key!.Material}");
        Assert.Empty(RecipeMaterialProblems(look, n, "iron"));
        // The check can fail (review rv-S2.IT7 minor 4): forge_t2's recipe is steel, so the same check against iron is red,
        // which also shows the material follows the recipe rather than a constant.
        var n2 = new List<string>();
        var smith2 = LookOf(cfg.Placements().First(p => p.Type == "smithing" && p.Tier == 2), cfg, HeldKit.Weapons.Value, n2);
        var red = RecipeMaterialProblems(smith2, n2, "iron");
        output.WriteLine($"  mutated: smithing T2 against iron: {string.Join(" | ", red)}");
        Assert.Equal(new[] { "material steel, not iron" }, red.ToArray());
        // A station with no recipe falls back to its tier's default with ONE notice.
        var orphan = new StationFields("synthetic_forge_t3", "station", "smithing", "forge", 3, "rare", ["station"]);
        var o = StationLooks.For(orphan, smith1 with { Tier = 3 }, cfg, HeldKit.Weapons.Value, Hints, HeldKit.Palette);
        output.WriteLine($"[it7] T7 no recipe: {o.Key!.Material}; {string.Join(" | ", o.Notices)}");
        Assert.Single(o.Notices);
        Assert.Contains("has no recipe", o.Notices[0], StringComparison.Ordinal);
    }

    /// <summary>T7's check: the look's material is <paramref name="want"/> and neither the record nor the look said
    /// anything (no tier-default fallback notice).</summary>
    private static List<string> RecipeMaterialProblems(StationLook look, IEnumerable<string> notices, string want)
    {
        var problems = notices.Concat(look.Notices).ToList();
        if (look.Key?.Material != want) problems.Add($"material {look.Key?.Material ?? "none"}, not {want}");
        return problems;
    }

    // ---- T8, T9 ---------------------------------------------------------------------------------------------------

    [Fact]
    public void TheFrameIsARotationAndItsWordsAreStrict()
    {
        var f = Table.Value.Frame;
        // Shipped: up = x, front = z, so the side is y and maps to world -X (a rotation of 90 degrees about Z).
        Assert.Equal((1, 1), f.WorldOf(0));
        Assert.Equal((2, 1), f.WorldOf(2));
        Assert.Equal((0, -1), f.WorldOf(1));
        // Every legal frame is a rotation: its signed permutation matrix has determinant +1.
        for (var up = 0; up < 3; up++)
            for (var front = 0; front < 3; front++)
            {
                if (up == front) continue;
                var fr = f with { Up = up, Front = front };
                var m = new int[3, 3];
                for (var axis = 0; axis < 3; axis++)
                {
                    var (w, s) = fr.WorldOf(axis);
                    m[w, axis] = s;
                }
                var det = m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1]) - m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0]) + m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]);
                Assert.Equal(1, det);
            }
        Assert.Throws<FormatException>(() => Mutated(t => t["frame"]!["front"] = "x"));
        Assert.Throws<FormatException>(() => Mutated(t => t["frame"]!["up"] = "w"));
    }

    [Fact]
    public void TheStationsComposeDeterministically()
    {
        foreach (var (_, template) in Shipped)
            for (var t = 1; t <= 4; t++)
            {
                var k = new HeldKey(template, template, HeldGrammar.GripSpanOne, t, "", "", "iron", 0, false);
                Assert.Equal(HeldKit.Compose(k).CanonicalText, HeldKit.Compose(k).CanonicalText);
            }
        Assert.Equal(Table.Value.Placements(), StationLooksConfig.Parse(File.ReadAllText(TablePath)).Placements());
    }

    // ---- T10: the loom drill ----------------------------------------------------------------------------------------

    [Fact]
    public void TheLoomDrillIsRowsOnly()
    {
        var rows = JsonNode.Parse(LoomRows())!.AsObject();
        var problems = LoomDrillProblems(rows, output.WriteLine);
        foreach (var p in problems) output.WriteLine("  " + p);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        // The drill can fail (review rv-S2.IT7 minor 4): the same rows without their route words leave every loom
        // unrouted, so no template, no key and no finish ladder, each said.
        var unrouted = JsonNode.Parse(LoomRows())!.AsObject();
        unrouted["station-looks.json"]!["routes.subtypes"] = new JsonObject();
        unrouted["station-looks.json"]!["routes.types"] = new JsonObject();
        var red = LoomDrillProblems(unrouted, _ => { });
        foreach (var l in red) output.WriteLine("  mutated: " + l);
        Assert.Contains(red, l => l.Contains("loom T1: routed to (none), not loom", StringComparison.Ordinal));
    }

    /// <summary>
    /// T10's checks, over the drill's rows (fixtures/stations/loom-rows.json, or a fixture made from them): the rows ADDED
    /// to the shipped files key by key compose a loom at T1-T4 in the column at x 12, each routed by its subtype to the
    /// loom template with the template's one footprint, no compose notice and no lint line, exactly the one tier-default
    /// notice of a record with no recipe, and the finish rungs from their tiers. Every miss is a returned line, never a
    /// throw, so a broken fixture is red with its reasons.
    /// </summary>
    private static List<string> LoomDrillProblems(JsonObject rows, Action<string> log)
    {
        var problems = new List<string>();
        // The rows, added to the shipped files key by key; nothing shipped is edited.
        var (weapons, warning) = CatalogWithStationRows(rows["weapon-parts-station.json"]!.AsObject());
        if (weapons is null || !weapons.GrammarAvailable) return [$"the drill's parts rows do not load: {warning}"];
        var lr = rows["station-looks.json"]!.AsObject();
        var cfg = Mutated(t =>
        {
            foreach (var (w, n) in lr["routes.subtypes"]!.AsObject()) t["routes"]!["subtypes"]![w] = n!.DeepClone();
            foreach (var (w, n) in lr["routes.types"]!.AsObject()) t["routes"]!["types"]![w] = n!.DeepClone();
            foreach (var (w, n) in lr["templates"]!.AsObject()) t["templates"]![w] = n!.DeepClone();
            foreach (var n in lr["placements.columns"]!.AsArray()) t["placements"]!["columns"]!.AsArray().Add(n!.DeepClone());
        });
        var content = rows["content"]!.AsArray().Select(n => n!.AsObject()).Select(o => new MaterialDefinition
        {
            MaterialId = o["itemId"]!.GetValue<string>(), Name = o["itemId"]!.GetValue<string>(), Tier = o["tier"]!.GetValue<double>(),
            Category = o["category"]!.GetValue<string>(), Rarity = o["rarity"]!.GetValue<string>(), Placeable = true,
            ItemType = o["type"]!.GetValue<string>(), ItemSubtype = o["subtype"]!.GetValue<string>(), Tags = o["metadata"]!["tags"]!.DeepClone(),
        }).ToList();
        var materials = Materials.Value.Materials.Values.Concat(content).ToList();

        problems.AddRange(cfg.Lint(weapons));
        problems.AddRange(HeldGrammar.LintGrammar(weapons).Where(l => l.Contains("station", StringComparison.Ordinal)));
        var looms = cfg.Placements().Where(p => p.Type == "weaving").ToList();
        if (!looms.Select(p => p.Tier).SequenceEqual(new[] { 1, 2, 3, 4 })) problems.Add($"loom tiers [{string.Join(",", looms.Select(p => p.Tier))}], not 1-4");
        if (looms.Any(p => p.X != 12.0)) problems.Add("a loom is placed off its column x 12");
        var specs = new List<HeldSpec>();
        foreach (var at in looms)
        {
            var notices = new List<string>();
            var f = StationLooks.Definition(cfg, materials, at, notices);
            var look = StationLooks.For(f, at, cfg, weapons, Hints, HeldKit.Palette);
            if (look.Template != "loom") problems.Add($"loom T{at.Tier}: routed to {look.Template ?? "(none)"}, not loom");
            if (look.Route != "subtype loom") problems.Add($"loom T{at.Tier}: route '{look.Route}', not 'subtype loom'");
            if (look.Footprint != cfg.FootprintOf("loom")) problems.Add($"loom T{at.Tier}: footprint {look.Footprint}, not the template's");
            problems.AddRange(notices);
            // The synthetic records have no recipe: exactly the one tier-default notice, nothing else.
            if (look.Notices.Count != 1 || !look.Notices[0].Contains("has no recipe", StringComparison.Ordinal))
                problems.Add($"loom T{at.Tier}: notices [{string.Join(" | ", look.Notices)}], not the one no-recipe notice");
            if (look.Key is not { } key) continue;
            var spec = HeldGrammar.Compose(key, weapons, HeldKit.Details.Value, HeldKit.Rows, HeldKit.Palette);
            specs.Add(spec);
            log(string.Create(CultureInfo.InvariantCulture,
                $"[it7] T10 loom T{at.Tier}: {f?.Id} -> {look.Template} by {look.Route}, footprint {look.Footprint.Width}x{look.Footprint.Depth}x{look.Footprint.Height}, {spec.Parts.Count} parts [{string.Join(", ", spec.Parts.Select(p => p.Slot + "." + p.Kind))}], {spec.Notices.Count} compose notices"));
            problems.AddRange(spec.Notices);
        }
        if (specs.Count != 4)
        {
            problems.Add($"loom: {specs.Count} of 4 tiers composed, so its finish ladder is not checked");
            return problems;
        }
        foreach (var (slot, from) in FinishRungs)
            for (var t = 1; t <= 4; t++)
                if (specs[t - 1].Parts.Any(p => p.Slot == slot) != (t >= from)) problems.Add($"loom: {slot} {(t >= from ? "missing" : "present")} at T{t}");
        return problems;
    }

    // ---- fixtures -----------------------------------------------------------------------------------------------

    private static string TablePath => Path.Combine(LookTestKit.Root, "Definitions.JSON", StationLooksConfig.FileName);

    /// <summary>The shipped station-looks.json with one edit, through the real (strict) parser.</summary>
    private static StationLooksConfig Mutated(Action<JsonObject> edit)
    {
        var j = JsonNode.Parse(File.ReadAllText(TablePath))!.AsObject();
        edit(j);
        return StationLooksConfig.Parse(j.ToJsonString());
    }

    /// <summary>A catalog from the shipped weapon-models.json and weapon-parts-*.json with the drill's rows ADDED to
    /// weapon-parts-station.json (each block's rows inserted key by key), through the real loaders; with
    /// <paramref name="withStation"/> false, the same files without the placed chassis (its row and its parts file).</summary>
    private static (WeaponModelsCatalog? Catalog, string? Warning) CatalogWithStationRows(JsonObject add, bool withStation = true)
    {
        var defs = Path.Combine(LookTestKit.Root, "Definitions.JSON");
        var files = new List<WeaponPartsFile>();
        var notices = new List<string>();
        string? warning = null;
        foreach (var path in Directory.GetFiles(defs, WeaponPartsConfig.FileGlob).OrderBy(p => Path.GetFileName(p), StringComparer.Ordinal))
        {
            var name = Path.GetFileName(path);
            if (!withStation && name == "weapon-parts-station.json") continue;
            var j = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            if (name == "weapon-parts-station.json")
                foreach (var (block, rowsNode) in add)
                    foreach (var (key, row) in rowsNode!.AsObject())
                    {
                        Assert.False(j[block]!.AsObject().ContainsKey(key), $"the drill would EDIT {block}.{key}, not add it");
                        j[block]![key] = row!.DeepClone();
                    }
            try
            {
                var (f, n) = WeaponPartsConfig.ParseFile(name, j.ToJsonString());
                files.Add(f);
                notices.AddRange(n);
            }
            catch (FormatException e)
            {
                warning = e.Message;
            }
        }
        var parts = warning is null ? new WeaponPartsConfig { Files = files, Notices = notices } : null;
        var models = JsonNode.Parse(File.ReadAllText(Path.Combine(defs, WeaponModelsCatalog.FileName)))!.AsObject();
        if (!withStation) models["chassis"]!.AsObject().Remove("station");
        var cat = WeaponModelsCatalog.Parse(models.ToJsonString(), parts, warning);
        return (cat, warning ?? cat.GrammarWarning);
    }

    /// <summary>tests/Game1.Core.Tests/fixtures/stations/loom-rows.json.</summary>
    internal static string LoomRows()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var p = Path.Combine(dir.FullName, "tests", "Game1.Core.Tests", "fixtures", "stations", "loom-rows.json");
            if (File.Exists(p)) return File.ReadAllText(p);
        }
        throw new FileNotFoundException("fixtures/stations/loom-rows.json");
    }
}
