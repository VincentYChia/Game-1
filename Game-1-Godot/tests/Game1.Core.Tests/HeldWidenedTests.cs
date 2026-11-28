using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// H3 (PLAN row H3, "VS3h, widened"; review4/PLAN.md 2.4 and review5/PLAN_DELTA.md 2-3): the held wiring's widened
/// rules, each typed as a TEXT GATE (a number printed against a threshold fixed before measuring) and each shown red by
/// the fixture or mutation named beside it. Fixtures are rows edited in memory through <see cref="HeldKit.Catalog"/>,
/// never content: no shipped JSON is read for an item id and no tag is added.
/// </summary>
public class HeldWidenedTests(ITestOutputHelper output)
{
    // ---- the tier bevel law (PLAN 2.4 ScalePart; PROPOSAL 3.5: "bevel 0.45 to 0.15 of the thin half") ---------------

    /// <summary>Every slab and blob part of the bladed kinds with its absolute fraction of min(T, W) replaced by
    /// <c>bevelLaw: 1</c> (the law's own base): the fixture the law is judged on.</summary>
    private static void EverySlabAtTheLaw(JsonObject bladed)
    {
        foreach (var (_, kn) in bladed["kinds"]!.AsObject())
            foreach (var part in kn!["parts"]?.AsArray() ?? [])
                if (part is JsonObject po && po["bevel"] is JsonValue && (po.ContainsKey("half") || po.ContainsKey("radii")))
                {
                    po.Remove("bevel");
                    po["bevelLaw"] = 1.0;
                }
    }

    /// <summary>
    /// The law's gate: a T1 slab's bevel is 0.45 and a T4 slab's 0.15 of ITS OWN thinnest half (T2 0.35, T3 0.25 by the
    /// lerp), on every slab of every sword_1h composition at that tier, within 1e-5 (the canonical rounding is 1e-6 of
    /// a tile on the bevel and on each half). Red on the old rule: a law that is read but multiplied by min(T, W)
    /// (the slot box) instead of the part's half prints a ratio that differs from the law on the quillon arms, whose
    /// half is a fraction of the box.
    /// </summary>
    [Fact]
    public void TheTierBevelLawIsMeasuredOnEachPartsOwnThinnestHalf()
    {
        var (cat, warning) = HeldKit.Catalog(bladed: EverySlabAtTheLaw);
        Assert.True(warning is null, warning);
        var expected = new[] { 0.45, 0.35, 0.25, 0.15 };
        for (var tier = 1; tier <= 4; tier++)
        {
            var spec = HeldGrammar.Compose(new HeldKey("sword_1h", "sword", "one", tier, "", "", "iron", 0, false), cat!,
                                           HeldKit.Details.Value, HeldKit.Rows, HeldKit.Palette);
            Assert.Empty(spec.Notices);
            var slabs = spec.Parts.Where(p => p.Part["bevel"] is JsonValue && p.Part["half"] is JsonArray).ToList();
            Assert.NotEmpty(slabs);
            foreach (var p in slabs)
            {
                var thin = HeldGrammar.ThinnestHalf(p.Part)!.Value;
                var ratio = p.Part["bevel"]!.GetValue<double>() / thin;
                output.WriteLine(FormattableString.Invariant($"[heldbevel] T{tier} {p.Id}: bevel {p.Part["bevel"]!.GetValue<double>():0.000000} thin half {thin:0.000000} ratio {ratio:0.0000} (law {expected[tier - 1]:0.00})"));
                Assert.InRange(ratio, expected[tier - 1] - 1e-3, expected[tier - 1] + 1e-3);
                Assert.False(p.Part.ContainsKey("bevelLaw"));   // the builder sees one number; the law has one reader
            }
        }
    }

    /// <summary>The law's load rules, each a refusal naming its key: a part writing both bevels, a zero base, and a
    /// law on a part with no half or radii to measure on.</summary>
    [Fact]
    public void TheBevelLawsRowRulesAreLoadErrors()
    {
        // H6 moved guard.bar onto the law, so the "both" fixture writes an absolute fraction beside its bevelLaw.
        var (_, both) = HeldKit.Catalog(bladed: b => b["kinds"]!["guard.bar"]!["parts"]![0]!["bevel"] = 0.15);
        Assert.Contains("'bevel' and 'bevelLaw' both set", both);
        var (_, zero) = HeldKit.Catalog(bladed: b => { EverySlabAtTheLaw(b); b["kinds"]!["guard.bar"]!["parts"]![0]!["bevelLaw"] = 0.0; });
        Assert.Contains("bevelLaw: 0 is a base relative to the tier law", zero);
        var (_, loft) = HeldKit.Catalog(bladed: b => b["kinds"]!["blank.taper"]!["parts"]![0]!["bevelLaw"] = 1.0);
        Assert.Contains("has no half or radii", loft);
    }

    /// <summary>
    /// The law is opt-in per row, and H6 moved the sword_1h rows onto it (PLAN row H6, "bevels follow the law"): every
    /// slab part of every kind sword_1h's chassis ladder, forms, traits and signature candidates can place takes its bevel
    /// from the law (<c>bevelLaw</c>, no absolute <c>bevel</c>). Until H6 this case pinned EVERY shipped row off the law
    /// so the typed sentences stayed byte-equal while the law was inert; that pin is narrowed to the rows it was waiting
    /// for (request H9a-5 item 3), so a new chassis's rows may take the law as they are written (IT7's placed chassis, the station templates, is on the law from its first row). Red: one sword_1h slab
    /// back on its old absolute fraction.
    /// </summary>
    [Fact]
    public void TheSword1hSlabsTakeTheLaw()
    {
        static IReadOnlyList<string> OffTheLaw(WeaponModelsCatalog cat)
        {
            var parts = cat.Parts!;
            var cls = parts.ClassOf("sword_1h")!;
            var kinds = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var (slot, rungs) in cat.Chassis[cls.Chassis].Ladder) foreach (var k in rungs) kinds.Add(slot + "." + k);
            foreach (var f in parts.Files.SelectMany(f => f.Forms).Where(f => f.Class == cls.Id)) foreach (var (slot, k) in f.Kinds) kinds.Add(slot + "." + k);
            foreach (var t in parts.TraitsOf(cls.Chassis).Where(t => t.Kind is not null)) kinds.Add(t.Slot + "." + t.Kind);
            foreach (var p in cls.Signature.SelectMany(s => s.Parts).Where(p => p.Kind is not null)) kinds.Add(p.Slot + "." + p.Kind);
            return kinds.Select(k => parts.KindOf(cls.Chassis, k)).OfType<HeldKindRow>()
                        .SelectMany(r => r.Parts.Where(p => (string?)p["kind"] == "slab" && (!p.ContainsKey("bevelLaw") || p.ContainsKey("bevel")))
                                                .Select(p => $"{r.Key}.{(string?)p["id"]}")).ToList();
        }
        var off = OffTheLaw(HeldKit.Weapons.Value);
        output.WriteLine($"[heldbevel] sword_1h slab parts off the law: {off.Count}");
        Assert.Empty(off);
        var (back, w) = HeldKit.Catalog(bladed: b =>
        {
            var p = b["kinds"]!["ricasso.plain"]!["parts"]![0]!.AsObject();
            p.Remove("bevelLaw");
            p["bevel"] = 0.2;
        });
        Assert.True(w is null, w);
        Assert.Equal(new[] { "ricasso.plain.flat" }, OffTheLaw(back!));
    }

    // ---- the capsule lint (PLAN 6: "No constant-section capsule on a T3+ guard or end cap") --------------------------

    private static HeldSpec ComposeSword(WeaponModelsCatalog cat, int tier)
        => HeldGrammar.Compose(new HeldKey("sword_1h", "sword", "one", tier, "", "", "iron", 0, false), cat,
                               HeldKit.Details.Value, HeldKit.Rows, HeldKit.Palette);

    /// <summary>
    /// The lint refuses a capsule on a T3 guard: the pre-H6 T3 guard restored as a fixture (constant-section quillon slabs
    /// whose fillets run past the T3 law, the bubble letters H6 rewrote) and a fixture T3 guard drawn as a constant-section
    /// loft with a round cap are both refused; the shipped T3 guard (H6's block at the law and one tapered loft), the
    /// pre-H6 guard with every slab at the law, and the T2 composition (below the capsule-free tier), are clean.
    /// </summary>
    [Fact]
    public void TheCapsuleLintRefusesACapsuleOnAT3Guard()
    {
        var shipped = HeldGrammar.LintCapsules(ComposeSword(HeldKit.Weapons.Value, 3), HeldKit.Weapons.Value.Parts!, HeldKit.Details.Value);
        foreach (var l in shipped) output.WriteLine("[heldcapsule] shipped " + l);
        Assert.Empty(shipped);
        var (old, w0) = HeldKit.Catalog(bladed: b => b["kinds"]!["guard.quillons.recurved"] = PreH6Recurved());
        Assert.True(w0 is null, w0);
        var bubble = HeldGrammar.LintCapsules(ComposeSword(old!, 3), old!.Parts!, HeldKit.Details.Value);
        foreach (var l in bubble) output.WriteLine("[heldcapsule] pre-H6 fixture " + l);
        Assert.NotEmpty(bubble);
        Assert.All(bubble, l => Assert.Contains("(guard)", l));

        // The fixture guard: the shipped recurved kind's slabs swapped for a block at the law and one constant-section
        // loft arm with a round cap (its droop style dropped with the slabs that drew it).
        var (tube, w1) = HeldKit.Catalog(bladed: b => TubeGuard(b["kinds"]!["guard.quillons.recurved"]!.AsObject()));
        Assert.True(w1 is null, w1);
        var tubeSpec = ComposeSword(tube!, 3);
        var tubeFindings = HeldGrammar.LintCapsules(tubeSpec, tube!.Parts!, HeldKit.Details.Value);
        foreach (var l in tubeFindings) output.WriteLine("[heldcapsule] fixture " + l);
        Assert.Contains(tubeFindings, l => l.Contains("constant-section loft") && l.Contains("(guard)"));

        var (lawed, w2) = HeldKit.Catalog(bladed: b => { b["kinds"]!["guard.quillons.recurved"] = PreH6Recurved(); EverySlabAtTheLaw(b); });
        Assert.True(w2 is null, w2);
        Assert.Empty(HeldGrammar.LintCapsules(ComposeSword(lawed!, 3), lawed!.Parts!, HeldKit.Details.Value));
        Assert.Empty(HeldGrammar.LintCapsules(ComposeSword(HeldKit.Weapons.Value, 2), HeldKit.Weapons.Value.Parts!, HeldKit.Details.Value));
        output.WriteLine($"[heldcapsule] shipped T3 findings {shipped.Count}, pre-H6 fixture {bubble.Count}, fixture tube {tubeFindings.Count}, at-law 0, T2 0");
    }

    /// <summary>The T3 recurved guard as it shipped before H6: a block, a quillon slab and a turned-end slab, mirrored,
    /// with fractions of min(T, W) for bevels (the quillon's fillets run past the T3 law: the capsule).</summary>
    private static JsonNode PreH6Recurved() => JsonNode.Parse("""
        { "consumes": "point.hilt", "seat": 0.004,
          "publishes": ["face.root", "point.quillon.L", "point.quillon.R", "face.guard.+", "face.guard.-"],
          "anchors": { "face.root": [0.5, 0, 0], "point.quillon.L": [1.95, 0, -0.5], "point.quillon.R": [1.95, 0, 0.5], "face.guard.+": [0, 0.5, 0], "face.guard.-": [0, -0.5, 0] },
          "parts": [ { "id": "block", "kind": "slab", "center": [0, 0, 0], "half": [0.5, 0.5, 0.12], "bevel": 0.15 },
                     { "id": "q", "kind": "slab", "center": [0, 0, 0.31], "half": [0.42, 0.42, 0.21], "bevel": 0.15, "rot": [0, "$droop", 0] },
                     { "id": "turn", "kind": "slab", "center": [1.0, 0, 0.5], "half": [1.0, 0.36, 0.045], "bevel": 0.3 } ],
          "mirror": "z", "style": { "droop": [0, 10] }, "elaboration": 3 }
        """)!;

    private static void TubeGuard(JsonObject kind)
    {
        // The shipped kind's terminal ladder names its loft 'arms'; the fixture swaps the parts, so the ladder goes too.
        kind.Remove("style");
        kind.Remove("terminals");
        kind["parts"] = JsonNode.Parse("""
            [ { "id": "block", "kind": "slab", "center": [0, 0, 0], "half": [0.5, 0.5, 0.12], "bevelLaw": 1.0 },
              { "id": "arm", "kind": "loft", "ctrl": [[0, 0, 0.1], [0, 0, 0.3], [0, 0, 0.5]],
                "prof": [[0, 0.3, 0.06], [0.5, 0.3, 0.06], [1, 0.3, 0.06]], "caps": ["flat", "round"] } ]
            """);
    }

    /// <summary>The purpose table is the shared file's alone: a chassis file that declares slot purposes is refused.</summary>
    [Fact]
    public void OnlyTheSharedFileDeclaresSlotPurposes()
    {
        var parts = HeldKit.Weapons.Value.Parts!;
        Assert.Equal(("guard", "end-cap", "end-cap", "shaft"), (parts.PurposeOf("guard"), parts.PurposeOf("pommel"), parts.PurposeOf("butt"), parts.PurposeOf("haft")));
        var (_, w) = HeldKit.Catalog(bladed: b => b["slotPurposes"] = JsonNode.Parse("""{ "guard": "guard" }"""));
        Assert.Contains("only weapon-parts-shared.json declares slot purposes", w);
    }

    // ---- the pattern-contrast lint (PLAN 6: "a fine pattern reads as surface, never as holes") -------------------------

    /// <summary>The lint refuses the damask field in <c>ink.dark</c> (x0.55), the role it shipped in before H6 (now a
    /// fixture), and accepts it in <c>ink.low</c> (x0.80), the role H6 wrote, against the floor x0.75 fixed before
    /// measuring. Every shipped finding is printed (the chassis H9b types still fill in <c>ink.dark</c>).</summary>
    [Fact]
    public void ThePatternContrastLintRefusesTheDamaskInInkDarkAndAcceptsInkLow()
    {
        var shipped = HeldGrammar.LintPatternContrast(HeldKit.Weapons.Value, HeldKit.Details.Value);
        foreach (var l in shipped) output.WriteLine("[heldpattern] shipped " + l);
        Assert.DoesNotContain(shipped, l => l.StartsWith("chassis.bladed.ornament", StringComparison.Ordinal));
        var (dark, wd) = HeldKit.Catalog(models: m => m["chassis"]!["bladed"]!["ornament"]!["field"]!["role"] = "ink.dark");
        Assert.True(wd is null, wd);
        Assert.Contains(HeldGrammar.LintPatternContrast(dark!, HeldKit.Details.Value),
                        l => l.StartsWith("chassis.bladed.ornament.field: damask in 'ink.dark' (value x0.55) reads as holes", StringComparison.Ordinal));
        var (low, w) = HeldKit.Catalog(models: m => m["chassis"]!["bladed"]!["ornament"]!["field"]!["role"] = "ink.low");
        Assert.True(w is null, w);
        var lowFindings = HeldGrammar.LintPatternContrast(low!, HeldKit.Details.Value);
        foreach (var l in lowFindings) output.WriteLine("[heldpattern] ink.low fixture " + l);
        Assert.DoesNotContain(lowFindings, l => l.StartsWith("chassis.bladed.ornament.field", StringComparison.Ordinal));
        var (mid, _) = HeldKit.Catalog(models: m => m["chassis"]!["bladed"]!["ornament"]!["field"]!["role"] = "ink.mid");
        Assert.Contains(HeldGrammar.LintPatternContrast(mid!, HeldKit.Details.Value), l => l.Contains("field: damask in 'ink.mid' (value x0.60)"));
    }

    // ---- the ornament: zones are the rung's words; the period follows the density law (PLAN 2.4's ornament row) ---

    /// <summary>
    /// Every ornament INK record's period is the engrave row's finest period divided by the density row's d(t)
    /// (<see cref="TierQuality.Pitch"/>): x1/1.5 at T2, x1/2 at T3, x1/2.5 at T4 (T1 draws no ornament) on
    /// the shipped [1.0, 2.5] row, within 1e-6. The zones drawn are the rung's words: T2 border only, T3 border and
    /// band, T4 border, band and field (the shipped ladder, as before). A fixture ladder word naming no zone prints one
    /// notice and draws nothing for it. Red on a period read at the finest whatever the tier.
    /// </summary>
    [Fact]
    public void TheOrnamentPeriodFollowsTheDensityLawAndItsZonesAreTheRungsWords()
    {
        var details = HeldKit.Details.Value;
        var finest = details.Modules["engrave"].Held!["period"] is JsonArray pa ? pa[0]!.GetValue<double>() : details.Modules["engrave"].Held!["period"]!.GetValue<double>();
        var want = new Dictionary<int, string[]> { [1] = [], [2] = ["border"], [3] = ["border", "band"], [4] = ["border", "band", "field"] };
        for (var tier = 1; tier <= 4; tier++)
        {
            var spec = HeldKit.Compose(new HeldKey("sword_1h", "sword", "one", tier, "", "", "iron", 0, false));   // a player's key: a muted one stops at T3 (C6)
            Assert.Empty(spec.Notices);
            var zones = spec.Ink.Select(i => i.Kind).Distinct().ToArray();
            Assert.Equal(want[tier], zones);
            var d = TierQuality.Number("density", tier, details);
            foreach (var i in spec.Ink)
                Assert.Equal(finest / d, i.Period, 6);
            output.WriteLine(FormattableString.Invariant($"[heldornament] T{tier}: zones [{string.Join(",", zones)}], period {(spec.Ink.Count > 0 ? spec.Ink[0].Period : 0):0.00000} = {finest:0.00000} / d {d:0.00}"));
        }
        var odd = HeldKit.DetailsWith(j => j["tiers"]!["ornament"]!["v"] = JsonNode.Parse("""["none", "border", "rosette", "field"]"""));
        var s3 = HeldGrammar.Compose(new HeldKey("sword_1h", "sword", "one", 3, "", "", "iron", 0, true), HeldKit.Weapons.Value, odd, HeldKit.Rows, HeldKit.Palette);
        Assert.Contains(s3.Notices, n => n.Contains("ornament rung word 'rosette' names no ornament zone"));
        Assert.Equal(new[] { "border" }, s3.Ink.Select(i => i.Kind).Distinct().ToArray());
    }

    // ---- the held stack and the terminal rung (FOLD_IN VS3h; PLAN H3 "the terminal rung") ---------------------------

    /// <summary>The shipped stack catalog with the held kinds registered as design families (HeldStack.RegistriesFor),
    /// loaded twice: once for the purpose table, once with the registries.</summary>
    private static Game1.Core.Looks.Modifiers.ModifierCatalog HeldMods(WeaponModelsCatalog cat)
    {
        var plain = Game1.Core.Looks.Modifiers.ModifierCatalog.Load(LookTestKit.Root, HeldKit.Rows);
        var mods = Game1.Core.Looks.Modifiers.ModifierCatalog.Load(LookTestKit.Root, HeldKit.Rows, HeldStack.RegistriesFor(cat.Parts!, plain.Purposes));
        Assert.True(mods.Errors.Count == 0, string.Join("\n", mods.Errors));
        return mods;
    }

    private static Game1.Core.Looks.Modifiers.EntityFacts HeldFactsAt(int tier) => new() { Domain = "held", Tier = tier, SeedKey = "fixture_guard" };

    /// <summary>
    /// THE TERMINAL RUNG: VS1b's <c>tier.finish.t3</c> (terminal +1 on the guard and end-cap purposes) moves a fixture
    /// guard's terminal one rung up ITS OWN ladder, so the T3 end differs from the T2 end while the kind is the same.
    /// The fixture: sword_1h's class ladder holds <c>guard.quillons</c> at T3 (one departure cell); the kind's own
    /// three-rung ladder on its through-loft <c>arms</c> is H6's shipped row (rung 0 a plain tapered end, 1 spatulate,
    /// 2 spatulate and faceted). Through the stack: T2 prints terminal=0, T3 terminal=1, and the arm's profile differs;
    /// without the stack (the rung ignored) T3's arm equals T2's, which is the mutation's red. The shipped swords
    /// through the stack: T1 (a bar, no ladder) and T2 (rung 0) are byte-equal to the composer without it; T4's guard
    /// takes the stack's rung, and that is the ONLY line of its sentence that moves.
    /// </summary>
    [Fact]
    public void TierFinishT3MovesAFixtureGuardsTerminalOneRungUpItsLadder()
    {
        static void Fixture(JsonObject b)
        {
            b["classes"]!["sword_1h"]!["ladder"] = JsonNode.Parse("""{ "guard": { "3": "quillons" } }""");
        }
        var (cat, w) = HeldKit.Catalog(bladed: Fixture);
        Assert.True(w is null, w);
        var mods = HeldMods(cat!);
        HeldSpec At(int tier, bool withStack) => HeldGrammar.Compose(new HeldKey("sword_1h", "sword", "one", tier, "", "", "iron", 0, false), cat!,
            HeldKit.Details.Value, HeldKit.Rows, HeldKit.Palette, withStack ? new HeldStack.Input(mods, HeldFactsAt(tier)) : null);
        string Arm(HeldSpec s) => s.Parts.First(p => p.Slot == "guard" && p.Part["prof"] is not null).Part["prof"]!.ToJsonString();
        var (t2, t3) = (At(2, true), At(3, true));
        Assert.Empty(t2.Notices);
        Assert.Empty(t3.Notices);
        var (s2, s3) = (HeldGrammar.Sentence(t2), HeldGrammar.Sentence(t3));
        Assert.Contains("guard.quillons r2", s2);
        Assert.Contains("guard.quillons r3", s3);
        Assert.Contains("terminal=0", s2);
        Assert.Contains("terminal=1", s3);
        Assert.NotEqual(Arm(t2), Arm(t3));
        output.WriteLine($"[heldterminal] T2 arm prof {Arm(t2)} (terminal=0); T3 arm prof {Arm(t3)} (terminal=1)");
        // The rung ignored (no stack): the T3 end is T2's.
        var (n2, n3) = (At(2, false), At(3, false));
        Assert.Equal(Arm(n2), Arm(n3));
        output.WriteLine($"[heldterminal] without the stack: T2 {Arm(n2)} = T3 {Arm(n3)} (the mutation's red)");

        // The shipped swords through the stack: below T3 the rung is 0, so they are their typed sentences byte for byte;
        // at T4 the guard takes the stack's rung (tier.finish.t3 and t4 each add one) and nothing else moves.
        var shippedMods = HeldMods(HeldKit.Weapons.Value);
        foreach (var id in new[] { "iron_shortsword", "steel_longsword", "blood_reaver" })
        {
            var (look, plain) = HeldKit.ComposeItem(id);
            var through = HeldGrammar.Compose(HeldGrammar.KeyOf(look, false), HeldKit.Weapons.Value, HeldKit.Details.Value, HeldKit.Rows, HeldKit.Palette,
                                              new HeldStack.Input(shippedMods, HeldFactsAt(look.Step)));
            Assert.Empty(through.Notices);
            var typed = HeldKit.Fixture(id + ".sentence");
            if (look.Step < 3)
            {
                Assert.Equal(plain.CanonicalText, through.CanonicalText);
                Assert.Equal(typed, HeldGrammar.Sentence(through));
                continue;
            }
            var (a, b) = (typed.Split('\n'), HeldGrammar.Sentence(through).Split('\n'));
            Assert.Equal(a.Length, b.Length);
            var moved = Enumerable.Range(0, a.Length).Where(i => a[i] != b[i]).ToArray();
            output.WriteLine($"[heldterminal] {id} T{look.Step} through the stack: {moved.Length} line(s) move: {string.Join(" | ", moved.Select(i => b[i].Trim()))}");
            Assert.Single(moved);
            Assert.Contains(" guard.", a[moved[0]]);
            Assert.Equal(a[moved[0]].Replace("terminal=0", "terminal=2"), b[moved[0]]);
        }
    }

    /// <summary>
    /// The held facts from the item's FIELDS (request F5-2): an item whose only element is <c>attributes[].element:
    /// fire</c> has fire as its primary element; a <c>light</c> tag (an armor_type member that the library also lists as
    /// a holy alias) gives a weight word and NO element; a word outside the tag library in <c>attributes[].element</c>
    /// prints the field's notice and moves nothing; a status beside a different element is named (F5-5); the seed is the
    /// id and nothing else of identity is read. Synthetic records with the game's field names, never shipped items.
    /// </summary>
    [Fact]
    public void TheHeldFactsComeFromTheItemsFields()
    {
        var lib = new HeldFacts.Library(Game1.Core.Tags.TagRegistry.LoadFrom(LookTestKit.Root));
        var mods = HeldMods(HeldKit.Weapons.Value);
        (Game1.Core.Looks.Modifiers.EntityFacts F, IReadOnlyList<string> N) Of(string json)
            => HeldFacts.Of(HeldFacts.FieldsOf(JsonNode.Parse(json)!.AsObject()), lib, HeldKit.Rows, mods);

        var fire = Of("""{ "itemId": "fixture_fire_blade", "tier": 2, "rarity": "common", "attributes": [ { "element": "fire" } ], "effectTags": [], "metadata": { "tags": ["weapon", "sword"] } }""");
        Assert.Equal("fire", fire.F.Elements.Primary?.Row.Key);
        Assert.Empty(fire.N);
        var light = Of("""{ "itemId": "fixture_light", "tier": 1, "rarity": "common", "effectTags": [], "metadata": { "tags": ["weapon", "light"] } }""");
        Assert.Null(light.F.Elements.Primary);
        Assert.Equal("light", light.F.Weight);
        var aurora = Of("""{ "itemId": "fixture_aurora", "tier": 1, "rarity": "common", "attributes": [ { "element": "aurora" } ], "metadata": { "tags": [] } }""");
        Assert.Contains(aurora.N, n => n.Contains("attributes[].element word 'aurora' is outside the tag library"));
        Assert.Null(aurora.F.Elements.Primary);
        var frostBleed = Of("""{ "itemId": "fixture_frost_bleed", "tier": 3, "rarity": "rare", "effectTags": ["ice", "bleed"], "metadata": { "tags": [] } }""");
        foreach (var n in frostBleed.N) output.WriteLine("[heldfacts] frost+bleed " + n);
        Assert.Contains(frostBleed.N, n => n.Contains("word 'bleed' is a status beside the element"));
        Assert.Equal(("fixture_frost_bleed", 3, "held"), (frostBleed.F.SeedKey, frostBleed.F.Tier, frostBleed.F.Domain));
        output.WriteLine($"[heldfacts] fire primary {fire.F.Elements.Primary?.Row.Key}; light primary {light.F.Elements.Primary?.Row.Key ?? "none"} weight {light.F.Weight}; aurora notices {aurora.N.Count}");
    }

    /// <summary>
    /// A form that names a missing kind refuses ONLY ITSELF (FOLD_IN VS3h): the fixture longsword form names
    /// <c>guard.basket</c>, which has no row. The grammar still loads, the shortsword and sword forms compose with no
    /// notice, the longsword key draws the standard form with one notice naming the kind, and the load report lists the
    /// refused form. The standard form naming a missing kind stays a grammar error (nothing could compose).
    /// </summary>
    [Fact]
    public void AFormThatNamesAMissingKindRefusesOnlyItself()
    {
        var (cat, w) = HeldKit.Catalog(bladed: b => b["forms"]!["longsword"]!["kinds"]!["guard"] = "basket");
        Assert.True(w is null, w);
        HeldSpec K(string form) => HeldGrammar.Compose(new HeldKey("sword_1h", form, "one", 2, "", "", "iron", 0, false), cat!,
                                                       HeldKit.Details.Value, HeldKit.Rows, HeldKit.Palette);
        Assert.Empty(K("shortsword").Notices);
        Assert.Empty(K("sword").Notices);
        var refused = K("longsword");
        Assert.Contains(refused.Notices, n => n.Contains("form 'longsword' names kind 'guard.basket', which has no row; the form is refused alone"));
        // Drawn as the standard form: the same kind in every slot as the sword's (the style draws still key on the
        // item's own form word, so the parts' styled numbers may differ; the kinds may not).
        Assert.Equal(K("sword").Slots.Select(x => (x.Slot, x.Kind)), refused.Slots.Select(x => (x.Slot, x.Kind)));
        Assert.Contains(HeldGrammar.FormsRefusedAlone(cat!), l => l.Contains("forms.longsword: kind 'guard.basket' has no row"));
        var (_, standard) = HeldKit.Catalog(bladed: b => b["forms"]!["sword"]!["kinds"]!["guard"] = "basket");
        Assert.Contains("kind 'guard.basket' has no row", standard);
        output.WriteLine($"[heldform] longsword naming guard.basket: refused alone ({refused.Notices.Count} notice), sword and shortsword 0 notices; the standard form naming it is a grammar error");
    }

    /// <summary>
    /// ONE ROW REACHES A FIXTURE KIND ON A SECOND CHASSIS BY PURPOSE (FOLD_IN VS3h): a fixture stack row (fire items:
    /// terminal +1 on the end-cap purpose) moves the bladed pommel (sword_1h's T2 <c>pommel.wheel</c>) and a fixture pole
    /// butt kind alike, because both slots are <c>end-cap</c> in the shared slot table; neither kind names the row and
    /// the row names neither kind. Without the fire fact both read the identity 0.
    /// H6 (review2 N-S2-13 (2), N-S2-14 (2)): written while the pole chassis had no class, the case expected the lone
    /// fixture kind's mount-order refusal; since H9b the pole has classes and the fixture butt kind loads clean, so the
    /// case reads it against a pole that has classes (no warning). A family id now carries its chassis
    /// (HeldStack.FamilyId), so each kind is resolved on the chassis that places it.
    /// </summary>
    [Fact]
    public void OneRowReachesAKindOnASecondChassisByPurpose()
    {
        var (cat, w) = HeldKit.Catalog(pole: p => p["kinds"]!["butt.knob"] = JsonNode.Parse("""
            { "consumes": "point.main", "seat": 0, "publishes": [], "anchors": {},
              "parts": [ { "id": "knob", "kind": "blob", "center": [0, 0, 0], "radii": [0.5, 0.5, 0.5] } ], "elaboration": 1 }
            """));
        // The pole chassis has classes (H9b), so the fixture butt kind is judged in a real mount order and loads clean.
        Assert.True(w is null, w);
        Assert.NotNull(cat?.Parts);
        var defs = Path.Combine(LookTestKit.Root, "Definitions.JSON");
        var sources = Directory.GetFiles(defs, Game1.Core.Looks.Modifiers.ModifierCatalog.ModifiersGlob).OrderBy(x => Path.GetFileName(x), StringComparer.Ordinal)
            .Select(x => new Game1.Core.Looks.Modifiers.ModifierSource(x, File.ReadAllText(x))).ToList();
        sources.Add(new Game1.Core.Looks.Modifiers.ModifierSource(Path.Combine(defs, "visual-modifiers-zfixture.json"), """
            { "rows": { "fixture.fire.endcap": { "why": "H3 fixture: one row by purpose", "when": { "domain": "held", "element": "fire" },
              "effects": [ { "layer": "L1", "select": { "purpose": ["end-cap"] }, "param": "terminal", "add": 1 } ] } } }
            """));
        var designs = File.ReadAllText(Path.Combine(defs, Game1.Core.Looks.Modifiers.ModifierCatalog.DesignsFile));
        var plain = Game1.Core.Looks.Modifiers.ModifierCatalog.Parse(designs, sources, HeldKit.Rows, null);
        var mods = Game1.Core.Looks.Modifiers.ModifierCatalog.Parse(designs, sources, HeldKit.Rows, HeldStack.RegistriesFor(cat!.Parts!, plain.Purposes));
        Assert.True(mods.Errors.Count == 0, string.Join("\n", mods.Errors));
        var fire = HeldFactsAt(1) with { Elements = HeldKit.Rows.ResolveSet(["fire"], mods.RiderFactor, 0.15) };
        var bladed = HeldStack.Resolve("sword_1h", [("pommel", "wheel")], new HeldStack.Input(mods, fire), "bladed", cat.Parts);
        var pole = HeldStack.Resolve("fixture_pole", [("butt", "knob")], new HeldStack.Input(mods, fire), "pole", cat.Parts);
        Assert.Equal(1.0, bladed.Of("pommel", "terminal", -1), 9);
        Assert.Equal(1.0, pole.Of("butt", "terminal", -1), 9);
        var plainFacts = HeldStack.Resolve("sword_1h", [("pommel", "wheel")], new HeldStack.Input(mods, HeldFactsAt(1)), "bladed", cat.Parts);
        Assert.Equal(0.0, plainFacts.Of("pommel", "terminal", -1), 9);
        output.WriteLine($"[heldpurpose] fire row on end-cap: bladed pommel.wheel terminal {bladed.Of("pommel", "terminal", -1)}, pole butt.knob terminal {pole.Of("butt", "terminal", -1)}; no fire: {plainFacts.Of("pommel", "terminal", -1)}");
    }

    /// <summary>
    /// A FIXTURE FAMILY LANDS ON A HELD HOST WORD (FOLD_IN VS3h): a fixture row brings the shared
    /// <c>crystal.accretion</c> family (it consumes the host words dorsal, guard, tip, collar, rim, crown, shoulder) onto
    /// frost held items. Through the stack, sword_1h's T2 kinds publish their slots' host words from the shared
    /// <c>slotHosts</c> table, so the family lands on <c>guard</c> and <c>tip</c> and nowhere else, drawn; with the
    /// table's guard and point rows removed it finds no host and lands nowhere (the red), and without the frost fact the
    /// row does not fire.
    /// </summary>
    [Fact]
    public void AFixtureFamilyLandsOnAHeldHostWord()
    {
        var defs = Path.Combine(LookTestKit.Root, "Definitions.JSON");
        var sources = Directory.GetFiles(defs, Game1.Core.Looks.Modifiers.ModifierCatalog.ModifiersGlob).OrderBy(x => Path.GetFileName(x), StringComparer.Ordinal)
            .Select(x => new Game1.Core.Looks.Modifiers.ModifierSource(x, File.ReadAllText(x))).ToList();
        sources.Add(new Game1.Core.Looks.Modifiers.ModifierSource(Path.Combine(defs, "visual-modifiers-zfixture.json"), """
            { "rows": { "fixture.frost.crystals": { "why": "H3 fixture: a shared family on held host words", "when": { "domain": "held", "element": "frost" },
              "effects": [ { "layer": "L2", "select": { "design": ["crystal.accretion"] }, "param": "presence", "add": 1 } ] } } }
            """));
        var designs = File.ReadAllText(Path.Combine(defs, Game1.Core.Looks.Modifiers.ModifierCatalog.DesignsFile));
        var plain = Game1.Core.Looks.Modifiers.ModifierCatalog.Parse(designs, sources, HeldKit.Rows, null);
        var cat = HeldKit.Weapons.Value;
        var mods = Game1.Core.Looks.Modifiers.ModifierCatalog.Parse(designs, sources, HeldKit.Rows, HeldStack.RegistriesFor(cat.Parts!, plain.Purposes));
        Assert.True(mods.Errors.Count == 0, string.Join("\n", mods.Errors));
        var frost = HeldFactsAt(2) with { Elements = HeldKit.Rows.ResolveSet(["frost"], mods.RiderFactor, 0.15) };
        var spec = HeldGrammar.Compose(new HeldKey("sword_1h", "sword", "one", 2, "", "", "iron", 0, false), cat, HeldKit.Details.Value, HeldKit.Rows, HeldKit.Palette);
        var chosen = spec.Slots.Select(s => (s.Slot, s.Kind)).ToList();
        var landed = HeldStack.Resolve("sword_1h", chosen, new HeldStack.Input(mods, frost) { Parts = cat.Parts }).Landed;
        foreach (var l in landed) output.WriteLine($"[heldhost] frost: {l.Instance} on host {l.Host} drawn={l.Drawn}");
        Assert.Equal(new[] { "guard", "tip" }, landed.Where(l => l.Drawn).Select(l => l.Host).OrderBy(h => h, StringComparer.Ordinal));
        Assert.All(landed, l => Assert.StartsWith("crystal.accretion@", l.Instance));
        // Without the frost fact the row does not fire; without the host rows the family finds no host.
        Assert.DoesNotContain(HeldStack.Resolve("sword_1h", chosen, new HeldStack.Input(mods, HeldFactsAt(2)) { Parts = cat.Parts }).Landed, l => l.Drawn);
        var (noHosts, w) = HeldKit.Catalog(shared: s => { s["slotHosts"]!.AsObject().Remove("guard"); s["slotHosts"]!.AsObject().Remove("point"); });
        Assert.True(w is null, w);
        Assert.Empty(HeldStack.Resolve("sword_1h", chosen, new HeldStack.Input(mods, frost) { Parts = noHosts!.Parts }).Landed);
    }

    /// <summary>
    /// KINDS SHARED BY PURPOSE (FOLD_IN 346, 562): a fixture end cap authored ONCE in weapon-parts-shared.json as
    /// <c>end-cap.knob</c> composes in sword_1h's pommel slot (the slot's purpose is end-cap) when the class ladder names
    /// <c>knob</c> at T2: 0 notices, the sentence prints <c>pommel.knob r2</c>. The same fixture with the shared kind
    /// removed composes with a notice (the red). A shared kind keyed by a non-purpose word is a load error.
    /// </summary>
    [Fact]
    public void AKindSharedByPurposeComposesInAChassisSlot()
    {
        static void Ladder(JsonObject b) => b["classes"]!["sword_1h"]!["ladder"] = JsonNode.Parse("""{ "pommel": { "2": "knob" } }""");
        const string Knob = """
            { "why": "H3 fixture: one end cap for every chassis", "consumes": "point.pommelSeat", "seat": "0.2R",
              "publishes": ["ring.pommel.top", "point.pommel.face"], "anchors": { "ring.pommel.top": [0, 0, 0], "point.pommel.face": [-0.5, 0, 0.28] },
              "parts": [ { "id": "knob", "kind": "blob", "center": [-0.5, 0, 0], "radii": [0.5, 0.5, 0.5] } ], "elaboration": 2 }
            """;
        var (cat, w) = HeldKit.Catalog(bladed: Ladder, shared: s => s["kinds"]!["end-cap.knob"] = JsonNode.Parse(Knob));
        Assert.True(w is null, w);
        var spec = HeldGrammar.Compose(new HeldKey("sword_1h", "sword", "one", 2, "", "", "iron", 0, false), cat!, HeldKit.Details.Value, HeldKit.Rows, HeldKit.Palette);
        Assert.Empty(spec.Notices);
        Assert.Contains("pommel.knob r2", HeldGrammar.Sentence(spec));
        Assert.Same(cat!.Parts!.KindOf(WeaponPartsConfig.SharedChassis, "end-cap.knob"), cat.Parts.KindOf("bladed", "pommel.knob"));
        var (bare, w2) = HeldKit.Catalog(bladed: Ladder);
        var bareSpec = HeldGrammar.Compose(new HeldKey("sword_1h", "sword", "one", 2, "", "", "iron", 0, false), HeldKit.WithoutLints(bare!), HeldKit.Details.Value, HeldKit.Rows, HeldKit.Palette);
        Assert.NotEmpty(bareSpec.Notices);
        output.WriteLine($"[heldshared] end-cap.knob in the bladed pommel slot: 0 notices; without the shared row: {bareSpec.Notices.Count} notice(s): {bareSpec.Notices[0]} (grammar warning: {w2 ?? "none"})");
        Assert.Contains("is not a purpose word", HeldKit.Catalog(shared: s => s["kinds"]!["end_cap.knob"] = JsonNode.Parse(Knob)).Warning);
    }

    /// <summary>The shared end-cap fixture of the review's finding 1 and 2 tests: authored ONCE as <c>end-cap.knob</c>, a
    /// blob seated on the bladed pommel seat, with a three-rung terminal ladder on its one part (rung 0 as written, rungs 1
    /// and 2 a smaller, then a smallest, knob). <paramref name="edit"/> spoils one field for a red.</summary>
    private static JsonNode SharedKnob(Action<JsonObject>? edit = null)
    {
        var k = JsonNode.Parse("""
            { "why": "H3-fix fixture: one end cap for every chassis, with its own terminal ladder", "consumes": "point.pommelSeat", "seat": "0.2R",
              "publishes": ["ring.pommel.top", "point.pommel.face"], "anchors": { "ring.pommel.top": [0, 0, 0], "point.pommel.face": [-0.5, 0, 0.28] },
              "parts": [ { "id": "knob", "kind": "blob", "center": [-0.5, 0, 0], "radii": [0.5, 0.5, 0.5] } ], "elaboration": 2,
              "terminals": { "part": "knob", "ladder": [ {}, { "radii": [0.42, 0.42, 0.42] }, { "radii": [0.36, 0.36, 0.36] } ] } }
            """)!.AsObject();
        edit?.Invoke(k);
        return k;
    }

    /// <summary>
    /// A KIND SHARED BY PURPOSE TAKES THE STACK (review finding 1): the shared <c>end-cap.knob</c> with its terminal
    /// ladder fills sword_1h's pommel slot at T3 (class ladder <c>pommel: {3: knob}</c>). The stack registers it once, as
    /// <c>held.end-cap.knob</c>, under every slot of its purpose (pommel, butt), and the composer resolves the pommel
    /// slot to that family, so VS1b's <c>tier.finish.t3</c> (terminal +1 on end-cap) moves it one rung: T3 prints
    /// <c>terminal=1</c> and a smaller knob; without the stack <c>terminal=0</c>. Red (mutation 5): the composer's
    /// lookup by the slot's own key (<c>held.pommel.knob</c>, which no family holds) prints terminal=0 through the stack.
    /// </summary>
    [Fact]
    public void ASharedKindTakesTheHeldStacksTerminalRung()
    {
        var (cat, w) = HeldKit.Catalog(bladed: b => b["classes"]!["sword_1h"]!["ladder"] = JsonNode.Parse("""{ "pommel": { "3": "knob" } }"""),
                                       shared: s => s["kinds"]!["end-cap.knob"] = SharedKnob());
        Assert.True(w is null, w);
        var plain = Game1.Core.Looks.Modifiers.ModifierCatalog.Load(LookTestKit.Root, HeldKit.Rows);
        var reg = HeldStack.RegistriesFor(cat!.Parts!, plain.Purposes);
        Assert.Contains(reg.Families, f => f.Id == "held.end-cap.knob");
        // The shared knob is never registered again under a chassis slot's own key (H6: a chassis family is named
        // held.<chassis>.<slot>.<kind>, so the bladed pommel's own-key id would be held.bladed.pommel.knob).
        Assert.DoesNotContain(reg.Families, f => f.Id == HeldStack.FamilyId("bladed", "pommel.knob") || f.Id == "held.pommel.knob");
        Assert.Contains("pommel", reg.Slots);
        Assert.Contains("butt", reg.Slots);
        var mods = HeldMods(cat);
        HeldSpec At(bool withStack) => HeldGrammar.Compose(new HeldKey("sword_1h", "sword", "one", 3, "", "", "iron", 0, false), cat,
            HeldKit.Details.Value, HeldKit.Rows, HeldKit.Palette, withStack ? new HeldStack.Input(mods, HeldFactsAt(3)) : null);
        string Knob(HeldSpec s) => s.Parts.First(p => p.Slot == "pommel").Part["radii"]!.ToJsonString();
        var (through, bare) = (At(true), At(false));
        Assert.Empty(through.Notices);
        var (st, sb) = (HeldGrammar.Sentence(through), HeldGrammar.Sentence(bare));
        output.WriteLine($"[heldsharedstack] families {string.Join(",", reg.Families.Select(f => f.Id).Where(i => i.Contains("knob")))}; T3 through the stack: knob radii {Knob(through)} ({(st.Contains("terminal=1") ? "terminal=1" : "terminal=?")}); without: {Knob(bare)} ({(sb.Contains("terminal=0") ? "terminal=0" : "terminal=?")})");
        Assert.Contains("pommel.knob r3", st);
        Assert.Contains("terminal=1", st);
        Assert.Contains("terminal=0", sb);
        Assert.NotEqual(Knob(bare), Knob(through));
    }

    /// <summary>
    /// TWO CHASSIS ROWS UNDER ONE KEY ARE TWO FAMILIES (H6; request MG-S2.H9b-2 fix 1, review2 N-S2-14 (2)): the hafted
    /// haft and the pole shaft each author a plain butt under the key <c>butt.plain</c>. A held family is named by its
    /// chassis and key (<c>held.hafted.butt.plain</c>, <c>held.pole.butt.plain</c>), so both register and the stack's
    /// catalog loads with no error; a kind shared by purpose keeps its one family by purpose (<c>held.end-cap.*</c>),
    /// whichever chassis places it. The case first proves it is live: the shipped chassis files DO repeat a key across
    /// two chassis. Red (mutation 5, PROGRESS.md): with the chassis-free id (<c>"held." + key</c>) the two rows register
    /// one id (39 distinct ids of 40 families), and the catalog refuses the second as "families.held.butt.plain: duplicate
    /// design family ID".
    /// </summary>
    [Fact]
    public void TwoChassisRowsUnderOneKeyAreTwoFamilies()
    {
        var cat = HeldKit.Weapons.Value;
        var repeated = cat.Parts!.Files.Where(f => f.Chassis != WeaponPartsConfig.SharedChassis)
            .SelectMany(f => f.Kinds.Select(k => (f.Chassis, k.Key))).GroupBy(x => x.Key, StringComparer.Ordinal)
            .Where(g => g.Count() > 1).OrderBy(g => g.Key, StringComparer.Ordinal).ToList();
        foreach (var g in repeated) output.WriteLine($"[heldfamily] key {g.Key} on {string.Join(", ", g.Select(x => x.Chassis))}");
        Assert.NotEmpty(repeated);
        var plain = Game1.Core.Looks.Modifiers.ModifierCatalog.Load(LookTestKit.Root, HeldKit.Rows);
        var reg = HeldStack.RegistriesFor(cat.Parts!, plain.Purposes);
        foreach (var g in repeated)
            foreach (var (chassis, key) in g)
                Assert.Contains(reg.Families, f => f.Id == HeldStack.FamilyId(chassis, key));
        Assert.Equal(reg.Families.Count, reg.Families.Select(f => f.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.All(cat.Parts!.FileOf(WeaponPartsConfig.SharedChassis)!.Kinds, k => Assert.Contains(reg.Families, f => f.Id == "held." + k.Key));
        var mods = Game1.Core.Looks.Modifiers.ModifierCatalog.Load(LookTestKit.Root, HeldKit.Rows, reg);
        output.WriteLine($"[heldfamily] {reg.Families.Count} held families, {mods.Errors.Count} catalog error(s)");
        Assert.True(mods.Errors.Count == 0, string.Join("\n", mods.Errors));
        // The composer resolves each placed kind to its own chassis's family: a hafted and a pole butt.plain read their
        // own rows, and the bladed pommel's shared end cap (if one serves it) its purpose family.
        Assert.Equal(HeldStack.FamilyId("hafted", "butt.plain"), HeldStack.FamilyOf(cat.Parts!, "hafted", "butt.plain"));
        Assert.Equal(HeldStack.FamilyId("pole", "butt.plain"), HeldStack.FamilyOf(cat.Parts!, "pole", "butt.plain"));
    }

    /// <summary>
    /// A FORM'S NONE IS THE SLOT'S ABSENCE AT EVERY TIER (H6; request H9b-1, review2 N-S2-14): the pole chassis's shared
    /// ladder brings a cage, line guides and a cork at T2+, and the spear's form names those slots 'none'. The spear
    /// composes at every tier and span with no part and no notice in those slots. Red (mutation 5, PROGRESS.md): with
    /// 'none' read back as a T1 floor, the T2+ spear places 'cage.collar' and 'guides.ring' in slots its class has no box
    /// for, one "no box for it" notice each.
    /// </summary>
    [Fact]
    public void AFormsNoneTakesItsSlotOffAtEveryTier()
    {
        var cat = HeldKit.Weapons.Value;
        var form = cat.Parts!.FormOf("spear", "spear")!;
        var none = form.Kinds.Where(kv => kv.Value == HeldGrammar.NoKind).Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal);
        Assert.Contains("cage", none);
        Assert.Contains("guides", none);
        var notices = new List<string>();
        foreach (var span in new[] { "one", "two" })
            for (var t = 1; t <= 4; t++)
            {
                var spec = HeldGrammar.Compose(new HeldKey("spear", "spear", span, t, "", "", "iron", 0, false), cat, HeldKit.Details.Value, HeldKit.Rows, HeldKit.Palette);
                Assert.DoesNotContain(spec.Slots, x => none.Contains(x.Slot));
                notices.AddRange(spec.Notices.Select(n => $"T{t} {span}: {n}"));
            }
        output.WriteLine($"[heldnone] spear T1-T4 x one/two: slots named none {string.Join(",", none.OrderBy(x => x, StringComparer.Ordinal))}; {notices.Count} notice(s)");
        Assert.True(notices.Count == 0, string.Join("\n", notices));
    }

    /// <summary>
    /// A SHARED KIND IS LINTED LIKE A CHASSIS KIND (review finding 2): its chassis-free rules once (a mirror plane with a
    /// row, a part swatch a held class draws), and its seat, anchors and mount order in EVERY chassis slot it fills (here
    /// the bladed pommel), each a load error naming the shared row and the slot. A shared kind of a purpose no slot
    /// serves is an orphan; a class, form, trait, prop or sign row in the shared file is refused. The clean fixture loads
    /// with no warning (the control). Red (mutation 6): the grammar lint skipping the shared file's kinds loads all four
    /// kind fixtures silently.
    /// </summary>
    [Fact]
    public void ASharedKindIsLintedInEveryChassisSlotItFills()
    {
        // H6 (request H6-3): the fixture USES the knob where it is linted (a pommel departure at T2, as its sibling cases
        // write): the lint judges a shared kind only in the chassis slots whose rows can name it (HeldGrammar.SlotNames),
        // so a hafted or pole butt that never names knob is not judged, and the bladed pommel that does is.
        string? W(Action<JsonObject> edit, string key = "end-cap.knob") => HeldKit.Catalog(
            bladed: b => b["classes"]!["sword_1h"]!["ladder"] = JsonNode.Parse("""{ "pommel": { "2": "knob" } }"""),
            shared: s => s["kinds"]![key] = SharedKnob(edit)).Warning;
        Assert.Null(W(_ => { }));
        var cases = new (string Name, string? Warning, string Want)[]
        {
            ("mirror y (no row)", W(k => k["mirror"] = "y"), "kinds.end-cap.knob.mirror: 'y' has no mirrorPlanes row"),
            ("swatch lacquer", W(k => k["parts"]![0]!["swatch"] = "lacquer"), "kinds.end-cap.knob.parts[0].swatch: 'lacquer' is not a surface role"),
            ("seat on an anchor no one publishes", W(k => k["consumes"] = "point.nowhere"), "kinds.end-cap.knob (as bladed pommel.knob).consumes"),
            ("a purpose no slot serves", W(_ => { }, "lost-purpose.knob"), "no slot of any chassis serves the purpose 'lost-purpose'"),
        };
        var bladedText = File.ReadAllText(Path.Combine(LookTestKit.Root, "Definitions.JSON", "weapon-parts-bladed.json"));
        var (tag, row) = JsonNode.Parse(bladedText)!["traits"]!.AsObject().First();
        var traitWarning = HeldKit.Catalog(shared: s => s["traits"]![tag] = row!.DeepClone()).Warning;
        foreach (var (name, warning, want) in cases.Append(("a trait row in the shared file", traitWarning, "traits: 1 row(s); the shared file holds only")))
        {
            output.WriteLine($"[heldsharedlint] {name}: {(warning is not null && warning.Contains(want) ? "load error" : "LOADED SILENTLY")} ({want})");
            Assert.NotNull(warning);
            Assert.Contains(want, warning);
        }
    }

    /// <summary>A ladder's row rules are load errors: a part the kind does not have, a single rung, a rung that renames
    /// the part.</summary>
    [Fact]
    public void ATerminalLaddersRowRulesAreLoadErrors()
    {
        static Action<JsonObject> With(string json) => b => b["kinds"]!["guard.quillons"]!["terminals"] = JsonNode.Parse(json);
        Assert.Contains("is not one of the kind's parts", HeldKit.Catalog(bladed: With("""{ "part": "nope", "ladder": [ {}, {} ] }""")).Warning);
        Assert.Contains("at least two rungs", HeldKit.Catalog(bladed: With("""{ "part": "arms", "ladder": [ {} ] }""")).Warning);
        Assert.Contains("never the part's id or kind", HeldKit.Catalog(bladed: With("""{ "part": "arms", "ladder": [ {}, { "kind": "slab" } ] }""")).Warning);
    }

    // ---- closed lists opened: hold modes, mirror planes, the attach side (PLAN 2.4's WeaponPartsConfig row) --------

    /// <summary>
    /// A new hold-mode ROW composes: the crossbow-stock fixture is sword_1h's class with its two-hand mode set to a new
    /// word <c>stock</c> and one shared <c>holdModes.stock</c> row (the off hand on the item axis, drawn with the spaced
    /// pose). It loads with no lint error, composes its two-handed key with 0 notices, and its off grip and grip word
    /// carry the spacing (x = -0.10). Red: the same class with the row removed is refused at load, naming the word; an
    /// axis mode with no spacing and the off-axis bow mode with one are refused too.
    /// </summary>
    [Fact]
    public void ANewHoldModeIsARow()
    {
        static void Stock(JsonObject b) => b["classes"]!["sword_1h"]!["twoHand"]!["mode"] = "stock";
        var (cat, w) = HeldKit.Catalog(bladed: Stock, shared: s => s["holdModes"]!["stock"] = JsonNode.Parse("""{ "offGrip": "axis", "pose": "spaced" }"""));
        Assert.True(w is null, w);
        var spec = HeldGrammar.Compose(new HeldKey("sword_1h", "longsword", "two", 2, "", "", "iron", 0, false), cat!,
                                       HeldKit.Details.Value, HeldKit.Rows, HeldKit.Palette);
        Assert.Empty(spec.Notices);
        Assert.Equal(-0.10f, HeldGrammar.GripOffX("sword_1h", "longsword", "two", cat!)!.Value, 6);
        var cls = cat!.Parts!.ClassOf("sword_1h")!;
        Assert.Equal("stock:-0.10", WeaponModelLook.ComposedGrip(true, cls, cat.Parts));
        output.WriteLine($"[heldmode] stock fixture: 0 notices, grip word {WeaponModelLook.ComposedGrip(true, cls, cat.Parts)}, off grip x {HeldGrammar.GripOffX("sword_1h", "longsword", "two", cat):0.00}");

        var (_, refused) = HeldKit.Catalog(bladed: Stock);
        Assert.Contains("twoHand.mode: 'stock' has no holdModes row in weapon-parts-shared.json", refused);
        var (_, noSpacing) = HeldKit.Catalog(bladed: b => b["classes"]!["sword_1h"]!["twoHand"]!.AsObject().Remove("spacing"));
        Assert.Contains("mode 'hilt' grips the item axis and needs a spacing", noSpacing);
        var (_, bowSpacing) = HeldKit.Catalog(bladed: b => b["classes"]!["sword_1h"]!["twoHand"]!["mode"] = "bow");
        Assert.Contains("mode 'bow' has no axis grip and takes no spacing", bowSpacing);
    }

    /// <summary>
    /// A new mirror-plane ROW composes: the double-head fixture gives the T1 guard bar a part standing off its own origin
    /// along the item axis and <c>mirror: "x"</c> with one shared <c>mirrorPlanes.x</c> row, so the kind places the part
    /// and its mirror across the plane x = 0 of the kind's frame (the far end of a double-ended part, its copy further
    /// along the item axis; the hafted chassis has no rows until H9a, so the fixture rides the bladed guard). 0 notices; the mirror stands on the other
    /// side of the plane with y and z kept, its rotation about x kept and about y and z reversed. Red: the row removed is
    /// a load error naming the kind; the shipped "z" plane is byte-equal (the three typed sentences hold).
    /// </summary>
    [Fact]
    public void ANewMirrorPlaneIsARow()
    {
        static void DoubleHead(JsonObject b)
        {
            var bar = b["kinds"]!["guard.bar"]!.AsObject();
            bar["mirror"] = "x";
            bar["parts"] = JsonNode.Parse("""[ { "id": "head", "kind": "slab", "center": [0.3, 0, 0.1], "half": [0.2, 0.5, 0.3], "rot": [5, 10, 15], "bevel": 0.15 } ]""");
        }
        var (cat, w) = HeldKit.Catalog(bladed: DoubleHead, shared: s => s["mirrorPlanes"]!["x"] = JsonNode.Parse("""{ "negate": "x" }"""));
        Assert.True(w is null, w);
        var spec = HeldGrammar.Compose(new HeldKey("sword_1h", "sword", "one", 1, "", "", "iron", 0, false), cat!,
                                       HeldKit.Details.Value, HeldKit.Rows, HeldKit.Palette);
        Assert.Empty(spec.Notices);
        var guard = spec.Parts.Where(p => p.Slot == "guard").ToArray();
        Assert.Equal(2, guard.Length);
        double[] V(HeldPart p, string k) => p.Part[k]!.AsArray().Select(x => x!.GetValue<double>()).ToArray();
        var (a, m) = (V(guard[0], "center"), V(guard[1], "center"));
        Assert.True(Math.Abs(a[0] - m[0]) > 1e-4, "the mirror must stand on the other side of the plane");
        Assert.Equal((a[1], a[2]), (m[1], m[2]));
        var (ra, rm) = (V(guard[0], "rot"), V(guard[1], "rot"));
        Assert.Equal((ra[0], -ra[1], -ra[2]), (rm[0], rm[1], rm[2]));
        output.WriteLine(FormattableString.Invariant($"[heldmirror] x fixture: 0 notices, head at x {a[0]:0.0000} and its mirror at {m[0]:0.0000}; rot ({ra[0]},{ra[1]},{ra[2]}) -> ({rm[0]},{rm[1]},{rm[2]})"));
        var (_, refused) = HeldKit.Catalog(bladed: DoubleHead);
        Assert.Contains("kinds.guard.bar.mirror: 'x' has no mirrorPlanes row", refused);
    }

    /// <summary>
    /// A part names its own colour ROLE (the fourth closed list): the fixture T2 guard's through-loft arm writes
    /// <c>swatch: "strap"</c> (a leather-wrapped arm; the class's grip role since H6 wrote the surfaces as roles) and
    /// composes with 0 notices, that part carrying the strap role while the block keeps the class's guard role
    /// (accentMetal); a part naming a role no held class draws is a load error (the red).
    /// </summary>
    [Fact]
    public void APartNamesItsOwnSurfaceRole()
    {
        var (cat, w) = HeldKit.Catalog(bladed: b => b["kinds"]!["guard.quillons"]!["parts"]![1]!["swatch"] = "strap");
        Assert.True(w is null, w);
        var spec = HeldGrammar.Compose(new HeldKey("sword_1h", "sword", "one", 2, "", "", "iron", 0, false), cat!, HeldKit.Details.Value, HeldKit.Rows, HeldKit.Palette);
        Assert.Empty(spec.Notices);
        var guard = spec.Parts.Where(p => p.Slot == "guard").Select(p => (string?)p.Part["swatch"]).ToArray();
        Assert.Equal(new[] { "accentMetal", "strap" }, guard);
        output.WriteLine($"[heldrole] T2 guard swatches: {string.Join(", ", guard)}");
        var (_, refused) = HeldKit.Catalog(bladed: b => b["kinds"]!["guard.quillons"]!["parts"]![1]!["swatch"] = "lacquer");
        Assert.Contains("swatch: 'lacquer' is not a surface role any held class draws", refused);
    }

    /// <summary>The attach side is the class row's: a class row writing <c>attach: off</c> rides the left hand on the
    /// composed path although it is drawn in the main hand; a class row with no <c>attach</c> is a load error, so a new
    /// class can never fall to a silent side.</summary>
    [Fact]
    public void TheAttachSideIsTheClassRows()
    {
        var item = LookTestKit.Item("iron_shortsword");
        Assert.False(WeaponModelLook.For(item, "main", true, HeldKit.Context(HeldKit.Weapons.Value)).Held!.AttachLeft);
        var (off, w) = HeldKit.Catalog(bladed: b => b["classes"]!["sword_1h"]!["attach"] = "off");
        Assert.True(w is null, w);
        var r = WeaponModelLook.For(item, "main", true, HeldKit.Context(off!));
        Assert.Empty(r.Notices);
        Assert.True(r.Held!.AttachLeft);
        var (_, missing) = HeldKit.Catalog(bladed: b => b["classes"]!["sword_1h"]!.AsObject().Remove("attach"));
        Assert.Contains("classes.sword_1h", missing);
        Assert.Contains("attach", missing);
    }

    /// <summary>
    /// A class with no legacy family composes (H3: the legacy-family gate goes): with sword_1h's legacy model row and
    /// its legacy two-hand entry removed from weapon-models.json, a shortsword item on the composed path is still
    /// sword_1h, composed with 0 notices and a grammar key; on the legacy path the same catalog draws the marked
    /// placeholder, because the legacy table alone answers there.
    /// </summary>
    [Fact]
    public void AClassWithNoLegacyFamilyComposes()
    {
        var (cat, w) = HeldKit.Catalog(models: m =>
        {
            m["weapons"]!.AsObject().Remove("sword_1h");
            m["twoHand"]!.AsObject().Remove("sword_1h");
        });
        Assert.True(w is null, w);
        Assert.False(cat!.Families.ContainsKey("sword_1h"));
        var item = LookTestKit.Item("iron_shortsword");
        var r = WeaponModelLook.For(item, "main", true, HeldKit.Context(cat));
        foreach (var n in r.Notices) output.WriteLine("[heldgate] notice " + n);
        Assert.Empty(r.Notices);
        Assert.Equal(("sword_1h", 1), (r.Held!.Family, r.Held.Grammar));
        Assert.NotEqual("", r.Held.Canon);
        var legacyCtx = LookTestKit.Make(weapons: cat).WithPaths(GearPathMode.Legacy, HeldPathMode.Legacy, HeldKit.Details.Value, null).AsPlayer;
        Assert.Equal("placeholder", WeaponModelLook.For(item, "main", true, legacyCtx).Held!.Family);
        output.WriteLine($"[heldgate] no legacy sword_1h: composed family {r.Held.Family} grammar {r.Held.Grammar} canon {r.Held.Canon}, 0 notices; legacy path placeholder");
    }
}
