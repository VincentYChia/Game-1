using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Game1.Core.Combat;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Visual.Tests;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// H9b (PLAN_DELTA rev 3, row H9b): the held archetypes of the pole, limbed and board chassis, the spear, the staff, the
/// tool fishing_rod, the bow (its short and long forms by subtype) and the buckler, judged on the composer by text gates
/// whose thresholds were fixed before anything was measured (checkpoints/people/S2.H9b/PROGRESS.md). Every class is
/// reached from an item's own fields (WeaponClass's subtype words, gear-looks.json's shieldSubtypes and toolSubtypes),
/// never from an item id; its proportions are its form row (keyed on the subtype word) and its grip span (keyed on the
/// hand tag). The builder's half (V and LOD0-LOD2, nothing floats, the broadside area ratio) is
/// <c>Game1.Visual.Tests.HeldArchetypesPoleLimbedBoardBuildTests</c>.
/// <list type="bullet">
/// <item><see cref="EveryArchetypeComposesWithNoNotice"/> (G1): every form, tier, grip span, trait set, style and muted
///   state composes with no notice but the one class request H9b-1 routes (printed and counted, and held by
///   <see cref="NoFormNoneSlotReachesAClassWithoutItsBox"/>), and the grammar lint and the refused-forms list are
///   empty;</item>
/// <item><see cref="EveryShippedItemOfTheseClassesComposesFromItsFields"/> (G1): each shipped item that routes to one of
///   the five classes composes through the real look path (WeaponModelLook.For, its material from its recipe) with the
///   same rule, and the archetype row each class is set at (T1, the recipe's material) is printed;</item>
/// <item><see cref="EveryWordOfTheseClassesHasOneForm"/> (G2);</item>
/// <item><see cref="NoKindOfThisRowIsACapsule"/> (G5) and <see cref="EveryTerminalOfThisRowTapers"/> (G7), each with a
///   fixture that must fail.</item>
/// </list>
/// </summary>
public sealed class HeldArchetypesPoleLimbedBoardTests(ITestOutputHelper output)
{
    /// <summary>The five classes of row H9b, with their chassis.</summary>
    public static readonly (string Class, string Chassis)[] Classes =
    [
        ("spear", "pole"), ("staff", "pole"), ("fishing_rod", "pole"), ("bow", "limbed"), ("buckler", "board"),
    ];

    /// <summary>Every kind of these three chassis files is this row's (each file was empty before it).</summary>
    public static bool AuthoredHere(string chassis) => chassis is "pole" or "limbed" or "board";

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

    // ---- request H9b-1's notice class ---------------------------------------------------------------------------

    private static readonly Regex NoBox = new(@"slot '([a-z_]+)' places '[a-z_]+\.[a-z_.]+' but the class has no box for it; nothing drawn", RegexOptions.CultureInvariant);

    /// <summary>
    /// Whether a notice is request H9b-1's class: a slot the composition's FORM names 'none', whose chassis ladder still
    /// brings a kind there (a ladder that starts at 'none' makes the form's 'none' a T1 floor only), and which the class
    /// has no box for, so nothing is drawn and the composer says so. The geometry is already what the form asks for; the
    /// notice is the composer's reading of 'none' (request w19/requests/H9b-1.md). Anything else is a G1 breach.
    /// </summary>
    public static bool IsH9b1(string notice, HeldKey key)
    {
        var m = NoBox.Match(notice);
        if (!m.Success) return false;
        var slot = m.Groups[1].Value;
        var cls = Parts.ClassOf(key.Family);
        var form = Parts.FormById(key.Family, key.Form);
        return cls is not null && !cls.Boxes.ContainsKey(slot) && form is not null && form.Kinds.TryGetValue(slot, out var k) && k == HeldGrammar.NoKind;
    }

    // ---- G1 -------------------------------------------------------------------------------------------------------

    [Fact]
    public void EveryArchetypeComposesWithNoNotice()
    {
        var lint = HeldGrammar.LintGrammar(HeldKit.Weapons.Value);
        foreach (var l in lint) output.WriteLine("  [h9blint] " + l);
        var refused = HeldGrammar.FormsRefusedAlone(HeldKit.Weapons.Value);
        foreach (var l in refused) output.WriteLine("  [h9brefused] " + l);
        var notices = new List<string>();
        var routed = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var n = 0;
        foreach (var (cls, _) in Classes)
        {
            var count = 0;
            foreach (var k in KeysOf(cls))
            {
                var spec = HeldKit.Compose(k);
                count++;
                foreach (var x in spec.Notices)
                {
                    if (IsH9b1(x, k)) { var key = $"{k.Family}/{k.Form}: {NoBox.Match(x).Groups[1].Value}"; routed[key] = routed.TryGetValue(key, out var c) ? c + 1 : 1; continue; }
                    notices.Add($"{k.Family}/{k.Form} T{k.Tier} {k.GripSpan} [{k.Traits}] s{k.Style}{(k.Muted ? " muted" : "")}: {x}");
                }
            }
            n += count;
            var t1 = HeldKit.Compose(new HeldKey(cls, Parts.ClassOf(cls)!.Standard, HeldGrammar.GripSpanOne, 1, "", "crescent", "iron", 0, false));
            var t4 = HeldKit.Compose(new HeldKey(cls, Parts.ClassOf(cls)!.Standard, HeldGrammar.GripSpanOne, 4, "", "crescent", "iron", 0, false));
            output.WriteLine($"[h9b] G1 {cls}: {count} compositions; T1 standard slots: {string.Join(" ", t1.Slots.Where(s => s.Kind.Length > 0 && s.Layer != "finish").Select(s => s.Slot + "." + s.Kind))}");
            output.WriteLine($"[h9b] G1 {cls}: T4 standard slots: {string.Join(" ", t4.Slots.Where(s => s.Kind.Length > 0 && s.Layer != "finish").Select(s => s.Slot + "." + s.Kind))}");
        }
        output.WriteLine($"[h9b] G1: {n} compositions, {notices.Count} notice(s) outside request H9b-1; grammar lint {lint.Count} line(s); forms refused alone {refused.Count}");
        foreach (var (k, c) in routed) output.WriteLine($"  [H9b-1, routed] {k}: {c} composition(s)");
        foreach (var x in notices.Distinct().Take(40)) output.WriteLine("  " + x);
        Assert.Empty(lint);
        Assert.Empty(refused);
        Assert.Empty(notices);
    }

    /// <summary>
    /// Request H9b-1's own gate (Held=Gate, red by design until the composer reads a form's 'none' as the slot's absence
    /// at every tier, or the chassis ladder stops bringing the T2+ kind to a class with no box): over every composition of
    /// the five classes, no notice of that class. The drawn geometry is already right (the composer draws nothing there);
    /// the threshold is not moved and no data dodges it (a zero-part sentinel kind per slot would hide the composer's
    /// reading instead of fixing it).
    /// </summary>
    [Fact]
    [Trait(WeaponTestGates.Trait, WeaponTestGates.Gate)]
    public void NoFormNoneSlotReachesAClassWithoutItsBox()
    {
        var lines = new List<string>();
        foreach (var (cls, _) in Classes)
            foreach (var k in KeysOf(cls).Where(k => k.Style == 0 && !k.Muted && k.Traits.Length == 0))
                foreach (var x in HeldKit.Compose(k).Notices.Where(x => IsH9b1(x, k)))
                    lines.Add($"{k.Family}/{k.Form} T{k.Tier} {k.GripSpan}: {x}");
        Assert.True(lines.Count == 0, $"{lines.Count} notice(s) of request H9b-1:\n" + string.Join("\n", lines.Distinct().Take(30)));
    }

    private static readonly Lazy<EquipmentDatabase> Testing = new(() =>
    {
        var db = new EquipmentDatabase();
        db.LoadFromFile(Path.Combine(LookTestKit.Root, "items.JSON", "items-testing-integration.JSON"));
        return db;
    });

    /// <summary>Every shipped equipment item (the booted database and the integration-test file the game also loads),
    /// with the hand the game draws it in: a main- or off-hand item in the main hand (a fishing rod is a main-hand tool,
    /// a shield a main-hand item, D50), a gathering tool with no hand slot in the tool hand.</summary>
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
                       $"span {look.GripSpan} grip {look.Grip} traits [{look.Traits}] sign {look.Sign} material {look.Material}";
            (seen.TryGetValue(look.Family, out var l) ? l : seen[look.Family] = []).Add(line);
            if (look.Grammar == 0) { problems.Add($"{item.ItemId}: drawn on the legacy path, not composed ({string.Join("; ", r.Notices)})"); continue; }
            var key = HeldGrammar.KeyOf(look, false);
            var own = r.Notices.Where(x => !IsH9b1(x, key)).ToList();
            output.WriteLine("[h9b] item " + line + (r.Notices.Count == 0 ? "" : $"; {r.Notices.Count} notice(s), {r.Notices.Count - own.Count} of request H9b-1"));
            foreach (var x in own) { output.WriteLine("    " + x); problems.Add($"{item.ItemId}: {x}"); }
        }
        // The archetype row each class is set at: T1 in its recipe's material, the first routed item's.
        foreach (var (cls, _) in Classes)
            output.WriteLine(seen.TryGetValue(cls, out var l) ? $"[h9b] archetype {cls}: {l.Count} shipped item(s); first {l[0]}"
                                                               : $"[h9b] archetype {cls}: NO shipped item routes here");
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        Assert.All(Classes, c => Assert.True(seen.ContainsKey(c.Class), $"no shipped item routes to {c.Class}"));
    }

    // ---- G2 -------------------------------------------------------------------------------------------------------

    [Fact]
    public void EveryWordOfTheseClassesHasOneForm()
    {
        var gear = LookTestKit.Shipped.Value.Gear;
        var mine = Classes.Select(c => c.Class).ToHashSet(StringComparer.Ordinal);
        var words = WeaponClass.WordMap.Concat(gear.ShieldSubtypes).Concat(gear.ToolSubtypes).Where(kv => mine.Contains(kv.Value))
                                       .OrderBy(kv => kv.Key, StringComparer.Ordinal).ToArray();
        var bad = words.Where(kv => Parts.Files.SelectMany(f => f.Forms).Count(f => f.Class == kv.Value && f.Words.Contains(kv.Key)) != 1)
                       .Select(kv => $"{kv.Key} -> {kv.Value}").ToList();
        foreach (var (w, c) in words) output.WriteLine($"[h9b] G2 {w} -> {c}: form {Parts.FormOf(c, w)?.Id ?? "(none)"}");
        Assert.Empty(bad);
        Assert.Empty(HeldKit.WordsWithoutOneForm(Parts));
        Assert.Empty(HeldKit.FormsWithNoWord(Parts));
        Assert.All(Classes, c => Assert.Contains(words, kv => kv.Value == c.Class));
    }

    // ---- G5 -------------------------------------------------------------------------------------------------------

    [Fact]
    public void NoKindOfThisRowIsACapsule()
    {
        var mine = new List<string>();
        foreach (var (cls, chassis) in Classes)
            foreach (var k in KeysOf(cls).Where(k => k.Tier >= HeldGrammar.CapsuleFreeTier && !k.Muted && k.Style == 0))
                if (AuthoredHere(chassis)) mine.AddRange(HeldGrammar.LintCapsules(HeldKit.Compose(k), Parts, HeldKit.Details.Value));
        output.WriteLine($"[h9b] G5 capsules at T3-T4 on this row's kinds: {mine.Count}");
        foreach (var l in mine.Distinct()) output.WriteLine("  " + l);
        Assert.Empty(mine);

        // Must fail: the butt ferrule's taper flattened to a constant tube with a round end (the capsule the lint names: a
        // constant-section loft with a round cap; the shipped ferrule ends in a flat shoe, so the fixture writes the round
        // end itself).
        var cat = WithChassis("pole", p =>
        {
            var part = p["kinds"]!["butt.ferrule"]!["parts"]![0]!;
            part["prof"] = JsonNode.Parse("[[0, 0.5, 0.5], [1, 0.5, 0.5]]");
            part["caps"] = JsonNode.Parse("""["round", "flat"]""");
        });
        var bad = HeldGrammar.LintCapsules(HeldGrammar.Compose(new HeldKey("spear", "spear", HeldGrammar.GripSpanOne, 3, "", "crescent", "iron", 0, false), cat,
                                                               HeldKit.Details.Value, HeldKit.Rows, HeldKit.Palette), cat.Parts!, HeldKit.Details.Value);
        output.WriteLine($"[h9b] G5 fixture (butt.ferrule as a constant tube): {bad.Count} line(s): {string.Join("; ", bad)}");
        Assert.NotEmpty(bad);
    }

    /// <summary>The shipped catalog with one in-memory edit of one chassis file, through the real loaders (a fixture: no
    /// file is written).</summary>
    public static WeaponModelsCatalog WithChassis(string chassis, Action<JsonObject> edit)
    {
        var defs = Path.Combine(LookTestKit.Root, "Definitions.JSON");
        var files = new List<WeaponPartsFile>();
        var notices = new List<string>();
        foreach (var path in Directory.GetFiles(defs, WeaponPartsConfig.FileGlob).OrderBy(p => Path.GetFileName(p), StringComparer.Ordinal))
        {
            var name = Path.GetFileName(path);
            var j = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            if (name == WeaponPartsConfig.FilePrefix + chassis + WeaponPartsConfig.FileSuffix) edit(j);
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

    [Fact]
    public void EveryTerminalOfThisRowTapers()
    {
        var worst = new Dictionary<string, double>(StringComparer.Ordinal);
        var breaches = new List<string>();
        foreach (var (cls, chassis) in Classes)
            foreach (var k in KeysOf(cls).Where(k => !k.Muted && k.Style == 0 && k.Traits.Length == 0))
            {
                var spec = HeldKit.Compose(k);
                foreach (var p in spec.Parts.Concat(spec.Pieces.SelectMany(x => x.Parts)).Where(_ => AuthoredHere(chassis)))
                    if (TerminalRatio(p.Part) is { } r)
                    {
                        var key = $"{p.Slot}.{p.Kind}";
                        worst[key] = Math.Max(worst.TryGetValue(key, out var w) ? w : 0, r);
                        if (r > TerminalCap + 1e-9) breaches.Add(FormattableString.Invariant($"{cls}/{k.Form} T{k.Tier} {p.Id}: {r:0.000}"));
                    }
            }
        foreach (var (key, r) in worst.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            output.WriteLine(FormattableString.Invariant($"[h9b] G7 {key}: worst end/max section {r:0.000} (cap {TerminalCap})"));
        Assert.True(breaches.Count == 0, string.Join("\n", breaches.Distinct()));

        // Must fail: a terminal blunted to its own largest section (a ball end).
        var ball = JsonNode.Parse("""{ "kind": "loft", "caps": ["point", "round"], "prof": [[0, 1.0, 1.0], [0.5, 1.0, 1.0], [1, 0.9, 0.9]] }""")!.AsObject();
        output.WriteLine(FormattableString.Invariant($"[h9b] G7 fixture (a ball end): {TerminalRatio(ball):0.000}"));
        Assert.True(TerminalRatio(ball) > TerminalCap);
    }
}
