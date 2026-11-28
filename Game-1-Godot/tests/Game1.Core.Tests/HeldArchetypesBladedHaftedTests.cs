using System.Globalization;
using System.Text.Json.Nodes;
using Game1.Core.Combat;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Visual.Tests;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// H9a (PLAN_DELTA rev 3, row H9a): the held archetypes of the bladed and hafted chassis, the greatsword (sword_2h), the
/// dagger, the battleaxe (axe), the warhammer (hammer_2h) and the tools pickaxe, axe_tool and sickle, judged on the
/// composer by text gates whose thresholds were fixed before anything was measured
/// (checkpoints/people/S2.H9a/PROGRESS.md). Every class is reached from an item's own fields (WeaponClass's subtype
/// words, gear-looks.json's toolSubtypes), never from an item id; its proportions are its form row (keyed on the subtype
/// word) and its grip span (keyed on the hand tag). The builder's half (V and LOD0-LOD2, nothing floats, the area ratio)
/// is <c>Game1.Visual.Tests.HeldArchetypesBladedHaftedBuildTests</c>.
/// <list type="bullet">
/// <item><see cref="EveryArchetypeComposesWithNoNotice"/> (G1): every form, tier, grip span, trait set, style and muted
///   state composes with 0 notices, and the grammar lint and the refused-forms list are empty;</item>
/// <item><see cref="EveryShippedItemOfTheseClassesComposesFromItsFields"/> (G1): each shipped item that routes to one of
///   the seven classes composes through the real look path (WeaponModelLook.For, its material from its recipe) with 0
///   notices, and the archetype row each class is set at (T1, the recipe's material) is printed;</item>
/// <item><see cref="EveryWordOfTheseClassesHasOneForm"/> (G2);</item>
/// <item><see cref="NoKindOfThisRowIsACapsule"/> (G5) and <see cref="EveryTerminalOfThisRowTapers"/> (G7), each with a
///   fixture that must fail.</item>
/// </list>
/// </summary>
public sealed class HeldArchetypesBladedHaftedTests(ITestOutputHelper output)
{
    /// <summary>The seven classes of row H9a, with their chassis.</summary>
    public static readonly (string Class, string Chassis)[] Classes =
    [
        ("sword_2h", "bladed"), ("dagger", "bladed"), ("sickle", "bladed"),
        ("axe", "hafted"), ("hammer_2h", "hafted"), ("pickaxe", "hafted"), ("axe_tool", "hafted"),
    ];

    /// <summary>The kind rows this row authored (the gates G5 and G7 judge them; the shared sword_1h kinds the bladed
    /// classes also place are H6's rows and are printed, not gated).</summary>
    public static bool AuthoredHere(string chassis, string slot, string kind)
        => chassis == "hafted" || (chassis == "bladed" && slot == "blank" && kind is "sickle" or "recurve");

    private static WeaponPartsConfig Parts => HeldKit.Weapons.Value.Parts!;

    /// <summary>Every composition of a class: each of its non-latent forms, T1-T4, both grip spans, every subset of its
    /// chassis's trait tags, styles 0 and 3, player and villager.</summary>
    public static IEnumerable<HeldKey> KeysOf(string cls, string material = "iron")
    {
        var row = Parts.ClassOf(cls)!;
        var tags = Parts.TraitTagsOf(row.Chassis).OrderBy(t => t, StringComparer.Ordinal).ToArray();
        foreach (var form in Parts.Files.SelectMany(f => f.Forms).Where(f => f.Class == cls).Select(f => f.Id))
            for (var mask = 0; mask < 1 << tags.Length; mask++)
            {
                var set = HeldGrammar.TraitsOf(tags.Where((_, i) => (mask & (1 << i)) != 0), tags);
                for (var tier = 1; tier <= 4; tier++)
                    foreach (var span in HeldGrammar.GripSpans)
                        foreach (var style in new[] { 0, 3 })
                            foreach (var muted in new[] { false, true })
                                yield return new HeldKey(cls, form, span, tier, set, "crescent", material, style, muted);
            }
    }

    // ---- G1 -------------------------------------------------------------------------------------------------------

    [Fact]
    public void EveryArchetypeComposesWithNoNotice()
    {
        var lint = HeldGrammar.LintGrammar(HeldKit.Weapons.Value);
        foreach (var l in lint) output.WriteLine("  [h9alint] " + l);
        var refused = HeldGrammar.FormsRefusedAlone(HeldKit.Weapons.Value);
        foreach (var l in refused) output.WriteLine("  [h9arefused] " + l);
        var notices = new List<string>();
        var n = 0;
        foreach (var (cls, _) in Classes)
        {
            var count = 0;
            foreach (var k in KeysOf(cls))
            {
                var spec = HeldKit.Compose(k);
                count++;
                foreach (var x in spec.Notices) notices.Add($"{k.Family}/{k.Form} T{k.Tier} {k.GripSpan} [{k.Traits}] s{k.Style}{(k.Muted ? " muted" : "")}: {x}");
            }
            n += count;
            var t1 = HeldKit.Compose(new HeldKey(cls, Parts.ClassOf(cls)!.Standard, HeldGrammar.GripSpanOne, 1, "", "crescent", "iron", 0, false));
            output.WriteLine($"[h9a] G1 {cls}: {count} compositions; T1 standard slots: {string.Join(" ", t1.Slots.Where(s => s.Kind.Length > 0 && s.Layer != "finish").Select(s => s.Slot + "." + s.Kind))}");
        }
        output.WriteLine($"[h9a] G1: {n} compositions, {notices.Count} notice(s); grammar lint {lint.Count} line(s); forms refused alone {refused.Count}");
        foreach (var x in notices.Distinct().Take(40)) output.WriteLine("  " + x);
        Assert.Empty(lint);
        Assert.Empty(refused);
        Assert.Empty(notices);
    }

    private static readonly Lazy<EquipmentDatabase> Testing = new(() =>
    {
        var db = new EquipmentDatabase();
        db.LoadFromFile(Path.Combine(LookTestKit.Root, "items.JSON", "items-testing-integration.JSON"));
        return db;
    });

    /// <summary>Every shipped equipment item (the booted database and the integration-test file the game also loads),
    /// with the hand the game draws it in: a main-hand item in the main hand, a gathering tool (no slot of its own: the
    /// axe and pickaxe slots) in the tool hand (D50).</summary>
    public static IEnumerable<(EquipmentItem Item, string Hand)> ShippedHeld()
    {
        foreach (var db in new[] { GameEquipment.Booted.Value, Testing.Value })
            foreach (var id in db.Items.Keys.OrderBy(x => x, StringComparer.Ordinal))
                if (db.CreateEquipmentFromId(id) is { } item && (item.Slot is "mainHand" or "offHand" || item.ItemType == "tool"))
                    yield return (item, item.Slot is "mainHand" or "offHand" ? "main" : "tool");
    }

    [Fact]
    public void EveryShippedItemOfTheseClassesComposesFromItsFields()
    {
        var ctx = HeldKit.Context(HeldKit.Weapons.Value);
        var mine = Classes.Select(c => c.Class).ToHashSet(StringComparer.Ordinal);
        var seen = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var problems = new List<string>();
        foreach (var (item, hand) in ShippedHeld())
        {
            var r = WeaponModelLook.For(item, hand, true, ctx);
            if (r.Held is not { } look || !mine.Contains(look.Family)) continue;
            var line = $"{item.ItemId} (type {item.ItemType}, subtype {item.Subtype}, hand tag {item.HandType}, T{item.Tier}) -> {look.Family}/{look.Form} " +
                       $"span {look.GripSpan} grip {look.Grip} traits [{look.Traits}] material {look.Material}";
            (seen.TryGetValue(look.Family, out var l) ? l : seen[look.Family] = []).Add(line);
            output.WriteLine("[h9a] item " + line + (r.Notices.Count == 0 ? "" : $"; {r.Notices.Count} notice(s)"));
            foreach (var x in r.Notices) { output.WriteLine("    " + x); problems.Add($"{item.ItemId}: {x}"); }
            if (look.Grammar == 0) problems.Add($"{item.ItemId}: drawn on the legacy path, not composed");
        }
        // The archetype row each class is set at: T1 in its recipe's material, the first routed item's (the item with no
        // recipe, the greatsword's inferno_blade, falls back to its tier default with the look path's own notice).
        foreach (var (cls, _) in Classes)
            output.WriteLine(seen.TryGetValue(cls, out var l) ? $"[h9a] archetype {cls}: {l.Count} shipped item(s); first {l[0]}"
                                                               : $"[h9a] archetype {cls}: NO shipped item routes here");
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        Assert.All(Classes, c => Assert.True(seen.ContainsKey(c.Class), $"no shipped item routes to {c.Class}"));
    }

    // ---- G2 -------------------------------------------------------------------------------------------------------

    [Fact]
    public void EveryWordOfTheseClassesHasOneForm()
    {
        var gear = LookTestKit.Shipped.Value.Gear;
        var mine = Classes.Select(c => c.Class).ToHashSet(StringComparer.Ordinal);
        var words = WeaponClass.WordMap.Concat(gear.ToolSubtypes).Where(kv => mine.Contains(kv.Value)).OrderBy(kv => kv.Key, StringComparer.Ordinal).ToArray();
        var bad = words.Where(kv => Parts.Files.SelectMany(f => f.Forms).Count(f => f.Class == kv.Value && f.Words.Contains(kv.Key)) != 1)
                       .Select(kv => $"{kv.Key} -> {kv.Value}").ToList();
        foreach (var (w, c) in words) output.WriteLine($"[h9a] G2 {w} -> {c}: form {Parts.FormOf(c, w)?.Id ?? "(none)"}");
        Assert.Empty(bad);
        Assert.Empty(HeldKit.WordsWithoutOneForm(Parts));
        Assert.Empty(HeldKit.FormsWithNoWord(Parts));
    }

    // ---- G5 -------------------------------------------------------------------------------------------------------

    /// <summary>The capsule lines of a composition, split into the parts of kinds this row authored and the rest.</summary>
    private static (List<string> Mine, List<string> Theirs) Capsules(HeldSpec spec, WeaponPartsConfig parts)
    {
        var chassis = parts.ClassOf(spec.Key.Family)!.Chassis;
        var mine = new List<string>();
        var theirs = new List<string>();
        foreach (var line in HeldGrammar.LintCapsules(spec, parts, HeldKit.Details.Value))
        {
            var part = spec.Parts.Concat(spec.Pieces.SelectMany(p => p.Parts)).FirstOrDefault(p => line.Contains(" " + p.Id + " ", StringComparison.Ordinal));
            (part is not null && AuthoredHere(chassis, part.Slot, part.Kind) ? mine : theirs).Add(line);
        }
        return (mine, theirs);
    }

    [Fact]
    public void NoKindOfThisRowIsACapsule()
    {
        var mine = new List<string>();
        var theirs = new List<string>();
        foreach (var (cls, _) in Classes)
            foreach (var k in KeysOf(cls).Where(k => k.Tier >= HeldGrammar.CapsuleFreeTier && !k.Muted && k.Style == 0))
            {
                var (m, t) = Capsules(HeldKit.Compose(k), Parts);
                mine.AddRange(m);
                theirs.AddRange(t);
            }
        output.WriteLine($"[h9a] G5 capsules at T3-T4: {mine.Count} on this row's kinds; {theirs.Distinct().Count()} distinct on the shared sword_1h guard kinds (H6's rows, not gated)");
        foreach (var l in theirs.Distinct().Take(12)) output.WriteLine("  (H6) " + l);
        foreach (var l in mine) output.WriteLine("  " + l);
        Assert.Empty(mine);

        // Must fail: the butt cap's taper flattened to a constant tube with its round end (the capsule the lint names).
        var cat = WithHafted(h => h["kinds"]!["butt.cap"]!["parts"]![0]!["prof"] = JsonNode.Parse("[[0, 0.5, 0.5], [1, 0.5, 0.5]]"));
        var bad = HeldGrammar.Compose(new HeldKey("axe", "battleaxe", HeldGrammar.GripSpanOne, 3, "", "crescent", "iron", 0, false), cat!,
                                      HeldKit.Details.Value, HeldKit.Rows, HeldKit.Palette);
        var (badMine, _) = Capsules(bad, cat!.Parts!);
        output.WriteLine($"[h9a] G5 fixture (butt.cap as a constant tube): {badMine.Count} line(s): {string.Join("; ", badMine)}");
        Assert.NotEmpty(badMine);
    }

    /// <summary>The shipped catalog with one in-memory edit of weapon-parts-hafted.json, through the real loaders (a
    /// fixture: no file is written).</summary>
    public static WeaponModelsCatalog WithHafted(Action<JsonObject> hafted)
    {
        var defs = Path.Combine(LookTestKit.Root, "Definitions.JSON");
        var files = new List<WeaponPartsFile>();
        var notices = new List<string>();
        foreach (var path in Directory.GetFiles(defs, WeaponPartsConfig.FileGlob).OrderBy(p => Path.GetFileName(p), StringComparer.Ordinal))
        {
            var name = Path.GetFileName(path);
            var j = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            if (name == "weapon-parts-hafted.json") hafted(j);
            var (f, n) = WeaponPartsConfig.ParseFile(name, j.ToJsonString());
            files.Add(f);
            notices.AddRange(n);
        }
        var cat = WeaponModelsCatalog.Parse(File.ReadAllText(Path.Combine(defs, WeaponModelsCatalog.FileName)), new WeaponPartsConfig { Files = files, Notices = notices });
        Assert.True(cat.GrammarAvailable, cat.GrammarWarning);
        return cat;
    }

    // ---- G7 -------------------------------------------------------------------------------------------------------

    /// <summary>
    /// G7's reading on one composed part: for a loft that ends in a non-flat cap (point or round: a free terminal), the
    /// section area a x b at that end's station over the largest a x b of its stations. Null for a part with no such end.
    /// </summary>
    public static double? TerminalRatio(JsonObject part)
    {
        if ((string?)part["kind"] != "loft" || part["prof"] is not JsonArray prof || prof.Count < 2 || part["caps"] is not JsonArray caps) return null;
        var ab = prof.Select(st => st![1]!.GetValue<double>() * st[2]!.GetValue<double>()).ToArray();
        var max = ab.Max();
        if (!(max > 0)) return null;
        double? worst = null;
        if ((string?)caps[0] is "point" or "round") worst = ab[0] / max;
        if ((string?)caps[1] is "point" or "round") worst = Math.Max(worst ?? 0, ab[^1] / max);
        return worst;
    }

    /// <summary>The G7 threshold, fixed before measuring: a terminal's end section at most 0.6 of its largest.</summary>
    public const double TerminalCap = 0.6;

    /// <summary>G7's sweep over the item's own parts (<paramref name="pieces"/> false) or over its separate pieces
    /// (true): the worst ratio per kind, printed, and every breach.</summary>
    private List<string> Terminals(bool pieces)
    {
        var worst = new Dictionary<string, double>(StringComparer.Ordinal);
        var breaches = new List<string>();
        foreach (var (cls, chassis) in Classes)
            foreach (var k in KeysOf(cls).Where(k => !k.Muted && k.Style == 0 && k.Traits.Length == 0))
            {
                var spec = HeldKit.Compose(k);
                foreach (var p in (pieces ? spec.Pieces.SelectMany(x => x.Parts) : spec.Parts).Where(p => AuthoredHere(chassis, p.Slot, p.Kind)))
                    if (TerminalRatio(p.Part) is { } r)
                    {
                        var key = $"{p.Slot}.{p.Kind}";
                        worst[key] = Math.Max(worst.TryGetValue(key, out var w) ? w : 0, r);
                        if (r > TerminalCap + 1e-9) breaches.Add(FormattableString.Invariant($"{cls}/{k.Form} T{k.Tier} {p.Id}: {r:0.000}"));
                    }
            }
        foreach (var (key, r) in worst.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            output.WriteLine(FormattableString.Invariant($"[h9a] G7 {(pieces ? "piece " : "")}{key}: worst end/max section {r:0.000} (cap {TerminalCap})"));
        return breaches;
    }

    /// <summary>
    /// G7 on the separate pieces (the axe's edge cover). MEASURED RED (0.638 at T1 to 0.835 at T4 against the 0.6 fixed
    /// before measuring): the over law derives the sleeve from the bit with one uniform 0.004 clearance, which roughly
    /// doubles the bit's thin edge, so the sleeve's end is a blunt cap where the bit's is a terminal. The threshold is not
    /// moved and no data dodges it (the clearance is the spec's 0.004); a clearance that tapers toward a free end is a
    /// rule of the over law (HeldGrammar.PlaceOver, outside this row's files): request w19/requests/H9a-2.md. Carried as
    /// Held=Gate, red by design until that rule lands, as T6 and T93 are.
    /// </summary>
    [Fact]
    [Trait(WeaponTestGates.Trait, WeaponTestGates.Gate)]
    public void EveryPieceTerminalOfThisRowTapers()
    {
        var breaches = Terminals(pieces: true);
        Assert.True(breaches.Count == 0, string.Join("\n", breaches.Distinct()));
    }

    [Fact]
    public void EveryTerminalOfThisRowTapers()
    {
        var breaches = Terminals(pieces: false);
        Assert.True(breaches.Count == 0, string.Join("\n", breaches.Distinct()));

        // Must fail: the pick's points blunted to the eye's own section (a ball end).
        var ball = JsonNode.Parse("""{ "kind": "loft", "caps": ["point", "round"], "prof": [[0, 1.0, 1.0], [0.5, 1.0, 1.0], [1, 0.9, 0.9]] }""")!.AsObject();
        output.WriteLine(FormattableString.Invariant($"[h9a] G7 fixture (a ball end): {TerminalRatio(ball):0.000}"));
        Assert.True(TerminalRatio(ball) > TerminalCap);
    }
}
