using System.Text.Json.Nodes;
using Game1.Core.Combat;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Visual.Tests;
using Xunit;

namespace Game1.Core.Tests;

/// <summary>
/// The held grammar's composer (people spec 3.9.5, 4.9, 11.4.2, 11.4.5; WE1): the typed sentences of the three shipped
/// sword_1h items, and T61, T62, T65, T67, T68, T70 (its data half), T76, T96, T97 and T74's derivation half, each
/// typed here and each shown red on its named mutation (scratchpad/w13/appendixA/WE1.md lists them):
/// <list type="bullet">
/// <item><see cref="TheThreeShippedSwordsComposeToTheirTypedSentences"/> and <see cref="SteelLongswordSentenceIsTheSpec"/>
///   (T97): the edge highlight typed at x1.20 in the shared row, or the length multiplied by 1.04 at T2, turns them red;</item>
/// <item><see cref="EveryWordHasAForm"/> (T61, sword_1h's words; every other word's case carries Held=Gate until MB):
///   removing a form row, or a fixture form <c>cutlass</c> with no presentation class, turns it red;</item>
/// <item><see cref="Deterministic"/> (T62): a composer that reads a kind's keys in their authored order (the canonical
///   text's sorting removed) turns it red on the shuffled fixtures;</item>
/// <item><see cref="TierElaborates"/> (T65): a T3 guard that only re-scales the T2 guard (equal elaboration);</item>
/// <item><see cref="HeldTierIsAPrefix"/> (T96): a signature guard that publishes no point.quillon.*, and the bead finial
///   restored with <c>until: 2</c> (refused at load);</item>
/// <item><see cref="TraitIsShapeOnly"/> (T67): a floor trait applied to every slot; a trait row that sets a rung
///   (refused at load);</item>
/// <item><see cref="StyleIsDetailOnly"/> (T68): the style written into the structure key;</item>
/// <item><see cref="SignCoverage"/> (T70's data half): a sign override with depth 2.0; a motif named like a shape word;</item>
/// <item><see cref="SignPartition"/> (T76): a cartouche at s 0.25-0.35; and <see cref="TheOrnamentYieldsToTheSign"/>
///   (D137, the owner's QUESTIONS 9): the composer's yield removed;</item>
/// <item><see cref="TheGripWordIsMinusSpacing"/> (T74's derivation half): the legacy twoHand x restored as the grip;</item>
/// <item>WE1-fix: <see cref="TheScabbardHoldsTheBlade"/> (D184's over law; red on the first pass's fixed-profile
///   scabbard, <see cref="TheScabbardIsRedOnTheFixedProfile"/>, and followed round a curved fixture blank),
///   <see cref="TheNeedleWritesItsTipSection"/>, <see cref="AVillagersItemDrawsNoBrightCutAndNoSignature"/> (C6) and
///   <see cref="EveryMissIsSaid"/> (D21), each shown red by a logged mutation of the composer.</item>
/// </list>
/// The cross-chassis cases (every other class's word, the staff's focus) carry <c>Held=Gate</c> until MB.
/// </summary>
public class HeldGrammarTests(Xunit.Abstractions.ITestOutputHelper output)
{
    // ---- the typed sentences (spec 14.1.5 WE1's done-when; T97) -------------------------------------------------------

    [Theory]
    [InlineData("iron_shortsword")]
    [InlineData("steel_longsword")]
    [InlineData("blood_reaver")]
    public void TheThreeShippedSwordsComposeToTheirTypedSentences(string itemId)
    {
        var (look, spec) = HeldKit.ComposeItem(itemId);
        Assert.Equal(1, look.Grammar);
        Assert.Empty(spec.Notices);
        Assert.Equal(HeldKit.Fixture(itemId + ".sentence"), HeldGrammar.Sentence(spec));
    }

    /// <summary>
    /// T97: spec 3.9.5's printed sentence of steel_longsword, as typed in <c>fixtures/held/steel_longsword.sentence</c>,
    /// is <see cref="HeldGrammar.Sentence"/>'s, so the spec's numbers are the shared rows' (L 0.778 = 0.72 x 1.06 x 1.02,
    /// <c>ink.edge</c> 0.006 x 1.10, the metal finish 0.47 / 0.48 / 0.90 at q = 1/3: FW3's real-metal row, metal 0.85
    /// rising to 1.00 as it polishes (D195), re-measured here by WEfix1 as spec 14.1.2.8 asks after an FW; and the quillon
    /// finial's crest printing <c>along="repeat"</c>: FW3a's point forms repeat round a CLOSED line, so at a point anchor
    /// the key places nothing more, but the sentence prints every scalar key of the variant row, an exact print of the
    /// row). The typed facts are also asserted one by one, so a fixture regenerated from a wrong composer cannot hide
    /// the number that moved.
    /// </summary>
    [Fact]
    public void SteelLongswordSentenceIsTheSpec()
    {
        var (look, spec) = HeldKit.ComposeItem("steel_longsword");
        var s = HeldGrammar.Sentence(spec);
        Assert.Equal(HeldKit.Fixture("steel_longsword.sentence"), s);
        Assert.Equal(("sword_1h", "longsword", "two", "", "crescent"), (look.Family, look.Form, look.GripSpan, look.Traits, look.Sign));
        Assert.StartsWith("sword_1h/longsword T2 steel two [] sign=crescent ", s);
        Assert.Contains("blank.taper r2 ON face.root seat 0.004: L=0.778 (0.72x1.06x1.02) W=0.093 T=0.010 sec=2.0 distal=0.65 crease=none", s);
        Assert.Contains("point.standard r2 ON point.tip: start=0.75 tip=0.097W", s);   // WEdata2: w.pointStart T2 0.80 -> 0.75 (request WE/data-3)
        Assert.Contains("+ w.bevel(bevel) ALONG edge.blade.* ink.edge 0.006 x1.10", s);
        Assert.Contains("+ w.fuller(groove) ALONG path.spine s=[0.06,0.61] w=0.35", s);
        Assert.Contains("guard.quillons r2 ON point.hilt seat 0.004: L=0.024 terminal=0", s);   // H6: one through-loft, its plain end
        Assert.Contains("ricasso.plain r2 ON face.root seat 0.004: L=0.030", s);
        Assert.Contains("sheath.scabbard r2 OVER blank +0.004 past 0.020: L=0.802 (blank 0.782+0.020)", s);
        Assert.Contains("+ crest(finial.bead) AT point.quillon.*", s);
        Assert.Contains("grip.round r2 ON point.main: L=0.210 (two)", s);
        Assert.Contains("+ w.wrap(spiral) ALONG path.grip pitch=0.008", s);
        Assert.Contains("+ fitting.end@ring.grip.top: roll(round) ALONG ring.grip.top", s);
        Assert.Contains("pommel.wheel r2 ON point.pommelSeat seat 0.2R", s);
        Assert.Contains("+ roll(flat) ALONG ring.pommel.top", s);
        Assert.Contains("ornament border: engrave(border, line, ink.mid) ALONG edge.blade.* inset 0.004", s);
        Assert.Contains("sign crescent: stamp(ring) OVER face.flat.* on blank s 0.02-0.08 R 0.016", s);
        Assert.Contains("finish metal r2: rough 0.47 spec 0.48 metal 0.90", s);
    }

    // ---- T61: every word has a form ------------------------------------------------------------------------------------

    /// <summary>
    /// T61 for sword_1h's words (WE1): every <c>WeaponClass.WordMap</c> word of a class the grammar has rows for
    /// resolves to EXACTLY ONE form of that class, and every non-latent form names a real word of its class's map or
    /// carries a declared presentation class (D181). Today that is sword_1h's sword, shortsword and longsword; a class a
    /// later task types joins this case by data. The whole-map case is <see cref="EveryShippedWordHasAForm"/> (Held=Gate
    /// until MB).
    /// </summary>
    [Fact]
    public void EveryWordHasAForm()
    {
        var parts = HeldKit.Weapons.Value.Parts!;
        var words = WeaponClass.WordMap.Where(kv => parts.ClassOf(kv.Value) is not null).ToArray();
        Assert.Equal(new[] { "longsword", "shortsword", "sword" }, words.Where(kv => kv.Value == "sword_1h").Select(kv => kv.Key).OrderBy(w => w, StringComparer.Ordinal));
        Assert.Empty(HeldKit.WordsWithoutOneForm(parts));
        Assert.Empty(HeldKit.FormsWithNoWord(parts));
    }

    /// <summary>T61's mutations: a removed form row (the word then has none) and a fixture form <c>cutlass</c> that names
    /// no word of its class and carries no presentation class.</summary>
    [Fact]
    public void EveryWordHasAFormIsRedOnItsFixtures()
    {
        var removed = HeldKit.Catalog(bladed: b => b["forms"]!.AsObject().Remove("longsword")).Catalog!;
        Assert.Equal(new[] { "longsword" }, HeldKit.WordsWithoutOneForm(removed.Parts!));
        var cutlass = HeldKit.Catalog(bladed: b => b["forms"]!["cutlass"] = JsonNode.Parse("""{ "class": "sword_1h", "factor": 1.0, "kinds": { "blank": "taper" } }""")).Catalog!;
        Assert.Equal(new[] { "cutlass" }, HeldKit.FormsWithNoWord(cutlass.Parts!));
    }

    /// <summary>T61 over EVERY word (WordMap, shieldSubtypes, toolSubtypes): red until every chassis is typed, so it
    /// carries Held=Gate and MB runs it.</summary>
    [Fact]
    [Trait(WeaponTestGates.Trait, WeaponTestGates.Gate)]
    public void EveryShippedWordHasAForm()
    {
        var parts = HeldKit.Weapons.Value.Parts!;
        var gear = LookTestKit.Shipped.Value.Gear;
        var missing = new List<string>();
        foreach (var (word, cls) in WeaponClass.WordMap.Concat(gear.ShieldSubtypes).Concat(gear.ToolSubtypes).OrderBy(kv => kv.Key, StringComparer.Ordinal))
            if (parts.FormOf(cls, word) is null) missing.Add($"{word} -> {cls}");
        Assert.True(missing.Count == 0, "words with no form row:\n" + string.Join("\n", missing));
    }

    /// <summary>
    /// D181's mechanism on a fixture word: a presentation class (<c>whip</c>) declared on a form row draws a word combat
    /// leaves unmapped through the grammar, its pose class staying <c>unarmed</c> (combat unchanged), and a presentation
    /// class that IS a combat class is refused (W5). The shipped whip is typed by WE3c; this is the mechanism only.
    /// </summary>
    [Fact]
    public void APresentationClassDrawsAWordCombatLeavesUnmapped()
    {
        var (cat, _) = HeldKit.Catalog(pole: p =>
        {
            p["classes"]!["whip"] = JsonNode.Parse("""{ "standard": "whip", "presentation": true, "attach": "main", "hands": 1, "length": 1.9, "styles": 1, "distance": "thin", "boxes": {}, "ladder": {}, "signature": [], "surfaces": {} }""");
            p["forms"]!["whip"] = JsonNode.Parse("""{ "class": "whip", "factor": 1.0, "kinds": {} }""");
        });
        Assert.True(cat!.GrammarAvailable, cat.GrammarWarning);
        var whip = new EquipmentItem
        {
            ItemId = "fixture_whip", Name = "whip", Tier = 3, Rarity = "epic", Slot = "mainHand", Subtype = "whip", ItemType = "weapon",
            Tags = ["melee"],
        };
        var ctx = HeldKit.Context(cat);
        var r = WeaponModelLook.For(whip, "main", true, ctx);
        Assert.Equal(("whip", "unarmed", 1, "whip"), (r.Held!.Family, r.Held.PoseClass, r.Held.Grammar, r.Held.Form));
        // The same word on the legacy path is the marked placeholder (fact 138): the grammar adds a look, never a swing.
        Assert.Equal("placeholder", WeaponModelLook.For(whip, "main", true, ctx.WithPaths(GearPathMode.Legacy, HeldPathMode.Legacy, ctx.Details, null)).Held!.Family);
        var (refused, _) = HeldKit.Catalog(bladed: b => b["classes"]!["sword_1h"]!["presentation"] = true);
        Assert.Contains("presentation", refused!.GrammarWarning);
    }

    // ---- T62: deterministic --------------------------------------------------------------------------------------------

    /// <summary>
    /// T62: one key gives one canonical text whatever order the files list their keys in (every object of the parts
    /// files and of the chassis rows shuffled, 1,000 times) and on 1 or 8 threads. The headless half (two processes) is
    /// WE2h's held-dump.
    /// </summary>
    [Fact]
    public void Deterministic()
    {
        var keys = HeldKit.AllKeys().Where((_, i) => i % 7 == 0).Take(12).ToArray();
        var want = keys.Select(k => HeldKit.Compose(k).CanonicalText).ToArray();
        var rng = new Random(20261015);   // the shuffles are a test fixture, never the composer's
        for (var round = 0; round < 1000; round++)
        {
            var (cat, warning) = HeldKit.Catalog(shuffle: rng);
            Assert.True(cat!.GrammarAvailable, warning ?? cat.GrammarWarning);
            var k = keys[round % keys.Length];
            Assert.Equal(want[round % keys.Length], HeldGrammar.Compose(k, cat, HeldKit.Details.Value, HeldKit.Rows, HeldKit.Palette).CanonicalText);
        }
        foreach (var threads in new[] { 1, 8 })
        {
            var got = new string[keys.Length * 8];
            Parallel.For(0, got.Length, new ParallelOptions { MaxDegreeOfParallelism = threads },
                         i => got[i] = HeldKit.Compose(keys[i % keys.Length]).CanonicalText);
            for (var i = 0; i < got.Length; i++) Assert.Equal(want[i % keys.Length], got[i]);
        }
    }

    // ---- T65 and T96: the tier ladder elaborates, and every tier is a prefix of the next ------------------------------

    /// <summary>
    /// T65: for every form and trait set of sword_1h, the seed-free structure key's token count rises strictly T1 to
    /// T4, and a slot whose kind changes between two tiers changes to a kind of strictly higher elaboration (a rung that
    /// only re-scales the last is not elaboration).
    /// </summary>
    [Fact]
    public void TierElaborates() => Assert.Empty(HeldKit.ElaborationBreaches(HeldKit.Weapons.Value));

    [Fact]
    public void TierElaboratesIsRedOnARescaledRung()
    {
        var (cat, _) = HeldKit.Catalog(bladed: b => b["kinds"]!["guard.quillons.recurved"]!["elaboration"] = 2);
        Assert.Contains(HeldKit.ElaborationBreaches(cat!), x => x.Contains("guard"));
    }

    /// <summary>
    /// T96: for every form and trait set, the module-kind multiset at T(t+1) contains T(t)'s, and each slot's kind at
    /// T(t+1) publishes every anchor its kind at T(t) published, so a bound module carries up (the finial from the T2
    /// quillons to the T4 signature). No call carries an <c>until</c>: the call grammar refuses the key.
    /// </summary>
    [Fact]
    public void HeldTierIsAPrefix() => Assert.Empty(HeldKit.PrefixBreaches(HeldKit.Weapons.Value));

    [Fact]
    public void HeldTierIsAPrefixIsRedOnItsFixtures()
    {
        // A signature guard that publishes no quillon points: the finial falls off at T4 (and the data lint says so).
        var (cat, _) = HeldKit.Catalog(bladed: b =>
        {
            var lunate = b["kinds"]!["guard.lunate"]!.AsObject();
            lunate["publishes"] = new JsonArray("face.root", "face.guard.+", "face.guard.-");
            lunate["anchors"] = JsonNode.Parse("""{ "face.root": [0.5, 0, 0], "face.guard.+": [0, 0.5, 0], "face.guard.-": [0, -0.5, 0] }""");
        });
        Assert.Contains("T96", cat!.GrammarWarning);
        var lenient = HeldKit.WithoutLints(cat);
        Assert.Contains(HeldKit.PrefixBreaches(lenient), x => x.Contains("crest"));
        // The bead finial restored with until: 2 (revision 3's form): the call grammar has no such key.
        var (until, _) = HeldKit.Catalog(models: m => m["chassis"]!["bladed"]!["details"]![0]!["until"] = 2);
        Assert.Contains("until", until!.GrammarWarning);
    }

    // ---- T67, T68: traits are shape only, styles are detail only -------------------------------------------------------

    /// <summary>
    /// T67: two keys differing in one trait differ only in that trait's slots (their kinds, rungs and the calls they
    /// own), and in the signature it displaces; every other slot's sentence line is identical.
    /// </summary>
    [Fact]
    public void TraitIsShapeOnly() => Assert.Empty(HeldKit.TraitLeaks(HeldKit.Weapons.Value));

    [Fact]
    public void TraitIsShapeOnlyIsRedOnARungRow()
    {
        var (cat, _) = HeldKit.Catalog(bladed: b => b["traits"]!["precision"]![0]!["rung"] = 3);
        Assert.Null(cat!.Parts);
        Assert.Contains("rung", cat.GrammarWarning);
    }

    /// <summary>T68: the structure key and every part id are identical across styles 0-7 for every form, tier and trait
    /// set, while the drawn parameters do vary (the T3 polygonal pommel's 8 or 10 facets; until H6 the T2 quillons'
    /// droop, which H6 bent into the guard's centreline so the quillon anchors sit on the ends the finials ride): a style
    /// moves detail, never structure.</summary>
    [Fact]
    public void StyleIsDetailOnly()
    {
        var drawn = new HashSet<string>(StringComparer.Ordinal);
        foreach (var k in HeldKit.AllKeys().Where(k => k.Style == 0))
        {
            var s0 = HeldKit.Compose(k);
            for (var style = 1; style < 8; style++)
            {
                var s = HeldKit.Compose(k with { Style = style });
                Assert.Equal(s0.StructureKey, s.StructureKey);
                Assert.Equal(s0.Parts.Select(p => p.Id), s.Parts.Select(p => p.Id));
                if (k.Tier == 3) drawn.Add(s.Parts.First(p => p.Slot == "pommel" && p.Part["sides"] is not null).Part["sides"]!.ToJsonString());
            }
        }
        Assert.True(drawn.Count > 1, "the pommel's facets never varied: the style draws nothing");
    }

    // ---- T70 (data half) and T76 ---------------------------------------------------------------------------------------

    /// <summary>
    /// T70's data half: every shape word but <c>missing</c> resolves a stamp profile (the <c>shapes</c> table is the one
    /// stamp source), every element and damage row's shape word is in <c>shapes</c>, the sign words are disjoint from
    /// the glyphs, the glyph families, the emblem shapes and the motif vocabulary (case-insensitive; RV4-R35), and a
    /// per-word focus override stays inside the pole chassis's bounds (D185). The focus mesh half is WE2b's.
    /// </summary>
    [Fact]
    public void SignCoverage()
    {
        var rows = HeldKit.Rows;
        var words = rows.Shapes.Keys.Where(w => !w.StartsWith('_')).ToArray();
        foreach (var w in words.Where(w => w != "missing")) Assert.False(rows.ShapeFor(w).IsFallback, w);
        foreach (var key in rows.Keys)
            if (rows.TryGet(key, out var row)) Assert.True(rows.Shapes.ContainsKey(row.Shape), $"row {key}: shape '{row.Shape}' is not in shapes");
        var ctx = LookTestKit.Shipped.Value;
        var reserved = DetailReservedWords.Of(ctx.Gear, ctx.Npc, rows);
        foreach (var w in words)
        {
            Assert.DoesNotContain(reserved.Glyphs, g => string.Equals(g, w, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(reserved.GlyphFamilies, g => string.Equals(g, w, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(GearGrammar.Motifs, g => string.Equals(g, w, StringComparison.OrdinalIgnoreCase));
        }
        Assert.Equal("missing", HeldKit.Weapons.Value.MissStamp);
        // The bound half (D185): an override outside the pole's bounds is a load error.
        var (cat, _) = HeldKit.Catalog(pole: p => p["signs"] = JsonNode.Parse("""{ "crescent": { "depth": 2.0 } }"""));
        Assert.Contains("depth", cat!.GrammarWarning);
        var (inside, _) = HeldKit.Catalog(pole: p => p["signs"] = JsonNode.Parse("""{ "crescent": { "depth": 1.2 } }"""));
        Assert.True(inside!.GrammarAvailable, inside.GrammarWarning);
    }

    /// <summary>The focus half of T70 through the grammar: every shape word composes a staff focus through the generic
    /// <c>sign</c> kind with no notice. The pole chassis's kinds are WE2b's, so it waits for MB.</summary>
    [Fact]
    [Trait(WeaponTestGates.Trait, WeaponTestGates.Gate)]
    public void EveryShapeWordComposesAFocus()
    {
        var cat = HeldKit.Weapons.Value;
        Assert.NotNull(cat.Parts!.ClassOf("staff"));
        foreach (var w in HeldKit.Rows.Shapes.Keys.Where(w => !w.StartsWith('_') && w != "missing"))
        {
            var s = HeldGrammar.Compose(new HeldKey("staff", "staff", "two", 3, "", w, "wood_dark", 0, false), cat, HeldKit.Details.Value, HeldKit.Rows, HeldKit.Palette);
            Assert.Empty(s.Notices);
        }
    }

    /// <summary>T76: on every class with rows, the cartouche, the ornament band and field (as the composer draws them, after
    /// the sign partition rule <see cref="HeldGrammar.YieldToSign"/>), the glyph display path and the hum region are
    /// pairwise disjoint where they share a part (s spans half-open), so the sign, the tier's ornament, the flair glyph
    /// and the hum each own their own surface (D137). The band and the field are the ornament's own homes, layered by
    /// tier, so that one pair is not a breach. The one declared exception is C10 (spec 3.7.9.2): INK lying WHOLLY
    /// inside the hum, where the hum carries dark ink only: a cartouche (the hafted head's cheeks, spec 3.9.7.1) or a band
    /// or field in a darkening role (the limbed riser); a cartouche straddling the hum's edge, or a band in a bright role,
    /// is still a breach. Reds: a cartouche at s 0.25-0.35 (the display's), one at s 0.80-0.90 (across the hum's edge),
    /// the limbed band in ink.bright, and the rows read raw (without the yield: the pole socket and the limbed riser);
    /// the controls, a cartouche at s 0.88-0.95 inside the bladed hum and the shipped limbed band in its dark role inside
    /// the riser's hum, are clean.</summary>
    [Fact]
    public void SignPartition()
    {
        var shipped = HeldKit.PartitionOverlaps(HeldKit.Weapons.Value).ToList();
        Assert.DoesNotContain(shipped, x => x.Contains("hum overlap", StringComparison.Ordinal));   // C10's controls
        var (cat, _) = HeldKit.Catalog(models: m => m["chassis"]!["bladed"]!["cartouche"]!["s"] = new JsonArray(0.25, 0.35));
        Assert.Contains(HeldKit.PartitionOverlaps(cat!), x => x.Contains("cartouche") && x.Contains("display"));
        var (straddle, _) = HeldKit.Catalog(models: m => m["chassis"]!["bladed"]!["cartouche"]!["s"] = new JsonArray(0.80, 0.90));
        Assert.Contains(HeldKit.PartitionOverlaps(straddle!), x => x.Contains("cartouche and hum overlap"));
        var (inside, _) = HeldKit.Catalog(models: m => m["chassis"]!["bladed"]!["cartouche"]!["s"] = new JsonArray(0.88, 0.95));
        Assert.DoesNotContain(HeldKit.PartitionOverlaps(inside!), x => x.StartsWith("bladed:", StringComparison.Ordinal));
        var (bright, _) = HeldKit.Catalog(models: m => m["chassis"]!["limbed"]!["ornament"]!["band"]!["role"] = "ink.bright");
        Assert.Contains(HeldKit.PartitionOverlaps(bright!), x => x == "limbed: band and hum overlap on riser");
        // The sign partition rule's red (the owner's QUESTIONS 9): the rows as written put the pole's and the limbed
        // chassis's cartouche inside their ornament band and the limbed field, which C10 does not cover; only the
        // composer's yield keeps them apart, so the raw reading names exactly those sites.
        var raw = HeldKit.PartitionOverlaps(HeldKit.Weapons.Value, raw: true).ToList();
        foreach (var l in raw) output.WriteLine("[signpartition] raw " + l);
        Assert.Equal(new[] { "limbed: cartouche and band overlap on riser", "limbed: cartouche and field overlap on riser",
                             "pole: cartouche and band overlap on socket" }, raw.Order(StringComparer.Ordinal));
        Assert.True(shipped.Count == 0, "[signpartition] shipped:\n" + string.Join("\n", shipped));
    }

    /// <summary>
    /// The sign partition RULE in the composition (D137; the owner's QUESTIONS 9, 2026-11-28): an ornament band or field
    /// on the sign's part keeps the longer piece the cartouche leaves free, the root piece on a tie, so the spear's T3
    /// socket band (s 0-1 under a cartouche at 0.2-0.8) draws at s 0-0.2 and the bow's T4 riser band and field (0-1
    /// under 0.3-0.7) at 0-0.3. Fixtures: a pole cartouche at s 0-0.3 leaves the band the tip piece 0.3-1; one over the
    /// whole socket leaves no band and one notice; a band the sign does not reach (the bladed blank's) is untouched.
    /// Red: the composer's yield removed, the rows drawn as written (w19/H6 mutation 13).
    /// </summary>
    [Fact]
    public void TheOrnamentYieldsToTheSign()
    {
        static HeldSpec Spear(WeaponModelsCatalog cat, int t)
            => HeldGrammar.Compose(new HeldKey("spear", "spear", HeldGrammar.GripSpanOne, t, "", "", "iron", 0, false),
                                   cat, HeldKit.Details.Value, HeldKit.Rows, HeldKit.Palette);
        static (float, float)[] Spans(HeldSpec s, string kind, string slot)
            => s.Ink.Where(i => i.Kind == kind && s.Parts.Any(p => p.Id == i.PartId && p.Slot == slot)).Select(i => (i.S0, i.S1)).ToArray();
        var cat = HeldKit.Weapons.Value;
        var spear = Spear(cat, 3);
        output.WriteLine($"[signyield] spear T3 socket band {string.Join(" ", Spans(spear, "band", "socket"))}");
        Assert.Equal(new[] { (0f, 0.2f) }, Spans(spear, "band", "socket"));
        Assert.DoesNotContain(spear.Notices, n => n.Contains("cartouche", StringComparison.Ordinal));
        var bow = HeldGrammar.Compose(new HeldKey("bow", "bow", HeldGrammar.GripSpanOne, 4, "", "", "wood_dark", 0, false),
                                      cat, HeldKit.Details.Value, HeldKit.Rows, HeldKit.Palette);
        output.WriteLine($"[signyield] bow T4 riser band {string.Join(" ", Spans(bow, "band", "riser"))} field {string.Join(" ", Spans(bow, "field", "riser"))}");
        Assert.Equal(new[] { (0f, 0.3f) }, Spans(bow, "band", "riser"));
        Assert.Equal(new[] { (0f, 0.3f) }, Spans(bow, "field", "riser"));
        var sword = HeldGrammar.Compose(new HeldKey("sword_1h", "sword", HeldGrammar.GripSpanOne, 4, "", "", "iron", 0, false),
                                        cat, HeldKit.Details.Value, HeldKit.Rows, HeldKit.Palette);
        Assert.Equal(new[] { (0.08f, 0.28f) }, Spans(sword, "band", "blank"));
        var (low, w0) = HeldKit.Catalog(models: m => m["chassis"]!["pole"]!["cartouche"]!["s"] = new JsonArray(0.0, 0.3));
        Assert.True(w0 is null, w0);
        Assert.Equal(new[] { (0.3f, 1f) }, Spans(Spear(low!, 3), "band", "socket"));
        var (whole, w1) = HeldKit.Catalog(models: m => m["chassis"]!["pole"]!["cartouche"]!["s"] = new JsonArray(0.0, 1.0));
        Assert.True(w1 is null, w1);
        var gone = Spear(whole!, 3);
        Assert.Empty(Spans(gone, "band", "socket"));
        Assert.Contains(gone.Notices, n => n.Contains("ornament band on socket", StringComparison.Ordinal)
                                           && n.Contains("wholly under the sign's cartouche", StringComparison.Ordinal));
    }

    // ---- T74's derivation half, the off grip, the strangler ------------------------------------------------------------

    /// <summary>
    /// T74's derivation half (RV4-R24; D141): on the grammar path the Grip word's x is -spacing (sword_1h: hilt:-0.10),
    /// the same number HeldAnchors.GripOffX carries; a versatile sword's grip is at least 0.20 long and reaches the second
    /// fist; a one-fist item (blood_reaver: default hand tag, hands 1) has no off grip at all (null, RW fix 15).
    /// </summary>
    [Fact]
    public void TheGripWordIsMinusSpacing()
    {
        var (look, spec) = HeldKit.ComposeItem("steel_longsword");
        Assert.Equal("hilt:-0.10", look.Grip);
        Assert.Equal(-0.10f, spec.Anchors.GripOffX);
        var grip = spec.Parts.Single(p => p.Slot == "grip").Part["ctrl"]!.AsArray();
        var (x0, x1) = (grip[0]![0]!.GetValue<double>(), grip[1]![0]!.GetValue<double>());
        Assert.True(x1 - x0 >= 0.20 - 1e-9, $"a versatile sword_1h's grip is {x1 - x0} long (at least 0.20)");
        // The off fist's span [x - 0.045, x + 0.045] lies on the grip.
        Assert.InRange(-0.10 - 0.045, x0 - 1e-9, x1);
        var (reaver, reaverSpec) = HeldKit.ComposeItem("blood_reaver");
        Assert.Equal(("one", "one"), (reaver.GripSpan, reaver.Grip));
        Assert.Null(reaverSpec.Anchors.GripOffX);
        Assert.Null(HeldGrammar.GripOffX("sword_1h", "longsword", HeldGrammar.GripSpanOne, HeldKit.Weapons.Value));
    }

    /// <summary>
    /// The strangler (D157; T84's Core half): on the legacy path WeaponModelLook.For returns revision 3's look exactly
    /// (Grammar 0, no grammar token in its keys); on the composed path the look carries the grammar fields and its mesh
    /// key hashes the composed canonical text, so an edit of a kind's number re-meshes the item with no key word moving.
    /// </summary>
    [Fact]
    public void TheComposedMeshKeyHashesTheCanonicalText()
    {
        var item = LookTestKit.Item("steel_longsword");
        var legacy = WeaponModelLook.For(item, "main", true, LookTestKit.Shipped.Value.AsPlayer).Held!;
        Assert.Equal(0, legacy.Grammar);
        Assert.DoesNotContain("|g=", legacy.MeshText(3, false));
        var (composed, spec) = HeldKit.ComposeItem("steel_longsword");
        Assert.Equal(LookHash.Fnv1a64(spec.CanonicalText).ToString("x16"), composed.Canon);
        Assert.Contains("|canon=" + composed.Canon, composed.MeshText(3, false));
        // One number of one kind moved: the same key words, a different canonical text, a different mesh key.
        var (edited, _) = HeldKit.Catalog(bladed: b => b["kinds"]!["pommel.wheel"]!["parts"]![1]!["radii"] = new JsonArray(0.14, 0.15, 0.15));
        var other = WeaponModelLook.For(item, "main", true, HeldKit.Context(edited!)).Held!;
        Assert.Equal((composed.Family, composed.Form, composed.Variant), (other.Family, other.Form, other.Variant));
        Assert.NotEqual(composed.MeshKey(3, false), other.MeshKey(3, false));
    }

    /// <summary>
    /// The villagers' held half on the grammar path (RV4R2-11; WE1 owns NpcLook.Held.cs): a preset whose held class has
    /// rows composes at its standard form, default hands, no traits, no sign, style 0, muted (the shipped guard's spear,
    /// since H9b's pole rows; and the same preset re-pointed at sword_1h); a class with no rows yet (the guard re-pointed
    /// at the mace, which no parts file declares) keeps its legacy model silently; and on the legacy path the look is
    /// revision 3's.
    /// H6 (review2 N-S2-13 (2), request MG-S2.H9b-1): this case was written while the pole chassis had no class, so it
    /// read the shipped guard's spear as its no-rows control. The spear now composes (H9b's row's intended effect), so
    /// the case expects the composed spear, and the no-rows control moves to a class that still has no rows, keeping
    /// both halves of what it checks.
    /// </summary>
    [Fact]
    public void APresetsHeldClassComposesBehindTheSwitch()
    {
        var shipped = LookTestKit.Shipped.Value;
        var guard = new NpcFacts { Id = "g", LookSeed = "g", SettlementRole = "Guard" };
        var table = EmblemTable.Build([], [], shipped.Npc);
        var legacy = NpcLook.For(guard, shipped, table, false).Held.Single();
        var spear = NpcLook.For(guard, HeldKit.Context(HeldKit.Weapons.Value, player: false), table, false).Held.Single();
        Assert.Equal(0, legacy.Grammar);   // the legacy path: revision 3's look
        Assert.Equal((1, "spear", "spear", "two", "", "", 0), (spear.Grammar, spear.Family, spear.Form, spear.GripSpan, spear.Traits, spear.Sign, spear.Variant));
        Assert.Equal(16, spear.Canon.Length);
        // A class with no rows: the composed path keeps the legacy look, byte-equal.
        Assert.Null(HeldKit.Weapons.Value.Parts!.ClassOf("mace"));
        var maceText = File.ReadAllText(LookConfigTests.ShippedPath(NpcLooksConfig.FileName)).Replace("\"class\": \"spear\"", "\"class\": \"mace\"");
        var maceNpc = NpcLooksConfig.Parse(maceText);
        var maceLegacy = NpcLook.For(guard, LookTestKit.Make(npc: maceNpc), EmblemTable.Build([], [], maceNpc), false).Held.Single();
        var maceComposed = NpcLook.For(guard, LookTestKit.Make(npc: maceNpc).WithPaths(GearPathMode.Legacy, HeldPathMode.Composed, HeldKit.Details.Value, null),
                                       EmblemTable.Build([], [], maceNpc), false).Held.Single();
        Assert.Equal(("mace", 0), (maceLegacy.Family, maceLegacy.Grammar));
        Assert.Equal(maceLegacy, maceComposed);
        var npcText = File.ReadAllText(LookConfigTests.ShippedPath(NpcLooksConfig.FileName)).Replace("\"class\": \"spear\"", "\"class\": \"sword_1h\"");
        var swordCtx = LookTestKit.Make(npc: NpcLooksConfig.Parse(npcText)).WithPaths(GearPathMode.Legacy, HeldPathMode.Composed, HeldKit.Details.Value, null);
        var held = NpcLook.For(guard, swordCtx, EmblemTable.Build([], [], swordCtx.Npc), false).Held.Single();
        Assert.Equal((1, "sword_1h", "sword", "one", "", "", 0), (held.Grammar, held.Family, held.Form, held.GripSpan, held.Traits, held.Sign, held.Variant));
        Assert.Equal(16, held.Canon.Length);
    }

    /// <summary>RW fix 22 and fix 27: a hand tag outside the grammar's words is one notice (never a silent one-fist
    /// grip), and a trait whose slot the chassis lacks stays in the key and prints its line in the sentence.</summary>
    [Fact]
    public void AHandTagTypoAndASlotlessTraitAreSaid()
    {
        var typo = new EquipmentItem
        {
            ItemId = "fixture_typo", Name = "typo", Tier = 2, Rarity = "common", Slot = "mainHand", Subtype = "longsword",
            ItemType = "weapon", Tags = ["melee", "sword"], HandType = "3H",
        };
        var r = WeaponModelLook.For(typo, "main", true, HeldKit.Context(HeldKit.Weapons.Value));
        Assert.Contains(r.Notices, n => n.Contains("hand tag '3H'"));
        var (cat, _) = HeldKit.Catalog(bladed: b => b["traits"]!["reach"] = JsonNode.Parse("""[ { "slot": "socket", "kind": "langets" } ]"""));
        var s = HeldGrammar.Compose(new HeldKey("sword_1h", "sword", "one", 2, "reach", "", "iron", 0, false), cat!, HeldKit.Details.Value, HeldKit.Rows, HeldKit.Palette);
        Assert.Contains("trait reach has no slot socket", HeldGrammar.Sentence(s));
    }

    /// <summary>RW fix 2's law on the shipped rows: the lifesteal channel holds at T4 (the ladder says double); the fast
    /// fuller is a floor (single from T1, the ladder's double at T4); precision's needle claims the point at every tier.</summary>
    [Fact]
    public void TheSlotKindLawHolds()
    {
        string Kind(HeldSpec s, string slot) => s.Slots.Single(x => x.Slot == slot).Kind;
        var reaver = HeldKit.ComposeItem("blood_reaver").Spec;
        Assert.Equal(("channel", "lunate", "honed"), (Kind(reaver, "fuller"), Kind(reaver, "guard"), Kind(reaver, "edge")));
        HeldSpec K(int tier, string traits) => HeldKit.Compose(new HeldKey("sword_1h", "sword", "one", tier, traits, "", "iron", 0, false));
        Assert.Equal(("single", "double"), (Kind(K(1, "fast"), "fuller"), Kind(K(4, "fast"), "fuller")));
        Assert.Equal(new[] { "needle", "needle" }, new[] { Kind(K(1, "precision"), "point"), Kind(K(4, "precision"), "point") });
        Assert.Equal(("standard", "taper", "leaf"), (Kind(K(1, ""), "point"), Kind(K(4, ""), "blank"),
                                                    Kind(HeldKit.Compose(new HeldKey("sword_1h", "shortsword", "one", 4, "", "", "iron", 0, false)), "blank")));
    }

    /// <summary>RW fix 6: one draw per PARAMETER, so a parameter added to a kind leaves every other drawn value of every
    /// shipped item unchanged ("scale to infinity": a designer who adds a knob re-rolls nothing).</summary>
    [Fact]
    public void AddingAStyleParameterReRollsNothing()
    {
        // H6: the drawn value watched is the T3 polygonal pommel's facet count (the T2 droop became the guard's centreline).
        var (cat, _) = HeldKit.Catalog(bladed: b =>
        {
            var k = b["kinds"]!["pommel.polygonal"]!.AsObject();
            k["parts"]![1]!["taper"] = "$flare";
            k["style"]!["flare"] = new JsonArray(0, 0.2);
        });
        static string Sides(HeldSpec s) => s.Parts.First(p => p.Slot == "pommel" && p.Part["sides"] is not null).Part["sides"]!.ToJsonString();
        foreach (var key in HeldKit.AllKeys().Where(k => k.Tier == 3))
            Assert.Equal(Sides(HeldKit.Compose(key)), Sides(HeldGrammar.Compose(key, cat!, HeldKit.Details.Value, HeldKit.Rows, HeldKit.Palette)));
    }

    // ---- WE1-fix: the scabbard over the blank, the needle's tip section, the villagers' C6, the misses ------------------

    /// <summary>
    /// D184 / spec 3.9.6-3.9.7.2 (WE1-fix): for every sword_1h form x trait set x tier, the scabbard holds the blade.
    /// Along the whole blade (200 stations plus the point cap) some covering loft runs through the blade's centreline
    /// point with its half thickness and half width at least the blade's + 0.004 (- 1e-6), its section exponent at least
    /// the blade's and 2, and the scabbard reaches exactly 0.02 beyond the blade's point. Red on WE1's first-pass
    /// fixed-profile scabbard (<see cref="TheScabbardIsRedOnTheFixedProfile"/>).
    /// </summary>
    [Fact]
    public void TheScabbardHoldsTheBlade() => Assert.Empty(HeldKit.ScabbardBreaches(HeldKit.Weapons.Value));

    /// <summary>WE1's first-pass scabbard (a fixed-profile loft on a 0.74 x 0.101 x 0.019 box) restored as a fixture: the
    /// shortsword's leaf blade pokes out of its sides at s 0.6 (clearance -0.0034 at every tier), the review's
    /// measurement.</summary>
    [Fact]
    public void TheScabbardIsRedOnTheFixedProfile()
    {
        var (cat, warning) = HeldKit.Catalog(models: m => m["chassis"]!["bladed"]!["businessEnd"]!["slots"]!.AsArray().Add("sheath"), bladed: b =>
        {
            b["classes"]!["sword_1h"]!["boxes"]!["sheath"] = JsonNode.Parse("""{ "L": 0.74, "W": 0.101, "T": 0.019 }""");
            b["classes"]!["sword_1h"]!["surfaces"]!["sheath"] = "leather";
            b["kinds"]!["sheath.scabbard"] = JsonNode.Parse("""
                { "consumes": "face.root", "seat": "0.2R",
                  "publishes": ["point.sheath.throat", "ring.sheath.locket", "ring.sheath.chape"],
                  "anchors": { "point.sheath.throat": [0, 0, 0], "ring.sheath.locket": [0.04, 0, 0], "ring.sheath.chape": [0.96, 0, 0] },
                  "parts": [ { "id": "scabbard", "kind": "loft", "ctrl": [[0, 0, 0], [1, 0, 0]], "prof": [[0, 0.5, 0.5], [0.1, 0.5, 0.5], [0.8, 0.5, 0.42], [1, 0.42, 0.22]], "caps": ["flat", "point"] } ],
                  "bindings": [ { "kit": "fitting.end", "at": "ring.sheath.locket", "from": 1 }, { "kit": "fitting.end", "at": "ring.sheath.chape", "from": 1 } ],
                  "elaboration": 1 }
                """);
        });
        Assert.True(cat!.GrammarAvailable, warning);
        var breaches = HeldKit.ScabbardBreaches(cat).ToList();
        foreach (var tier in new[] { 1, 2, 3, 4 })
            Assert.Contains(breaches, x => x.StartsWith($"shortsword [] T{tier}: blade s=0.600 ", StringComparison.Ordinal) && x.Contains("width"));
    }

    /// <summary>
    /// The over law follows the bend (WE1-fix): a fixture blank whose centreline curves (WE3a's curved, recurved and
    /// waved blanks are rows like it) gets a scabbard whose body runs the SAME control points, and it holds the blade along
    /// the curve; the end leaves along the last control segment.
    /// </summary>
    [Fact]
    public void TheScabbardFollowsACurvedBlank()
    {
        var (cat, warning) = HeldKit.Catalog(bladed: b =>
            b["kinds"]!["blank.taper"]!["parts"]![0]!["ctrl"] = JsonNode.Parse("[[0, 0, 0], [0.35, 0, 0.03], [0.7, 0, 0.09], [1, 0, 0.17]]"));
        Assert.True(cat!.GrammarAvailable, warning);
        var spec = HeldGrammar.Compose(new HeldKey("sword_1h", "sword", "one", 3, "", "crescent", "iron", 0, false), cat, HeldKit.Details.Value, HeldKit.Rows, HeldKit.Palette);
        Assert.Empty(spec.Notices);
        var blade = spec.Parts.Single(p => p.Slot == "blank").Part;
        var sheath = spec.Pieces.Single(p => p.Name == HeldGrammar.PieceSheath).Parts;
        Assert.Equal(blade["ctrl"]!.ToJsonString(), sheath[0].Part["ctrl"]!.ToJsonString());
        Assert.Equal(4, blade["ctrl"]!.AsArray().Count);
        Assert.Empty(HeldKit.ScabbardBreaches(cat));
    }

    /// <summary>
    /// The needle's tip section is DATA on the placed loft (WE1-fix): a precision key's blank loft carries
    /// <c>"tipSec": [s0, superN]</c> (the point start 0.65 and the diamond's 1.0), which HeldBuilder reads verbatim; a key
    /// with the standard point carries none. One reader of the point law: the composer.
    /// </summary>
    [Fact]
    public void TheNeedleWritesItsTipSection()
    {
        foreach (var tier in new[] { 1, 4 })
        {
            var needle = HeldKit.Compose(new HeldKey("sword_1h", "sword", "one", tier, "precision", "", "iron", 0, false));
            Assert.Equal("[0.65,1]", needle.Parts.Single(p => p.Slot == "blank").Part["tipSec"]?.ToJsonString());
            var standard = HeldKit.Compose(new HeldKey("sword_1h", "sword", "one", tier, "", "", "iron", 0, false));
            Assert.False(standard.Parts.Single(p => p.Slot == "blank").Part.ContainsKey("tipSec"));
        }
    }

    /// <summary>
    /// C6 in the composer (WE1-fix): a villager's (muted) T4 key draws as T3 - no class signature (the T3 recurved
    /// quillons, not the lunate guard), the T3 structure exactly, the clamp printed - and no resolved call anywhere (kit
    /// children and the sheath's calls included) carries <c>ink.bright</c>; the player's T4 does carry some, so the walk
    /// is not vacuous. The filter is independent of the clamp: a fixture binding with role ink.bright from T1 is kept for
    /// the player and dropped for the villager.
    /// </summary>
    [Fact]
    public void AVillagersItemDrawsNoBrightCutAndNoSignature()
    {
        var player = HeldKit.Compose(new HeldKey("sword_1h", "longsword", "two", 4, "", "crescent", "steel", 0, false));
        var villager = HeldKit.Compose(new HeldKey("sword_1h", "longsword", "two", 4, "", "crescent", "steel", 0, true));
        var villagerT3 = HeldKit.Compose(new HeldKey("sword_1h", "longsword", "two", 3, "", "crescent", "steel", 0, true));
        Assert.True(HeldKit.BrightCalls(player).Count > 0);
        Assert.Empty(HeldKit.BrightCalls(villager));
        Assert.Equal("lunate", player.Slots.Single(x => x.Slot == "guard").Kind);
        Assert.Equal("quillons.recurved", villager.Slots.Single(x => x.Slot == "guard").Kind);
        Assert.Equal(villagerT3.StructureKey, villager.StructureKey);
        Assert.Contains(HeldGrammar.MutedLine(4), villager.TraitLines);
        Assert.Contains("muted T4 drawn at T3 (C6)", HeldGrammar.Sentence(villager));
        Assert.DoesNotContain(HeldKit.AllKeys().Where(k => k.Muted).Select(HeldKit.Compose), s => HeldKit.BrightCalls(s).Count > 0);
        // The filter alone: a bright engrave bound from T1 on the plain wrap.
        var (cat, warning) = HeldKit.Catalog(bladed: b => b["kinds"]!["wrap.plain"]!["bindings"]!.AsArray()
            .Add(JsonNode.Parse("""{ "m": "engrave", "variant": "band", "at": "path.grip", "params": { "motif": "line", "role": "ink.bright" } }""")));
        Assert.True(cat!.GrammarAvailable, warning);
        HeldSpec T1(bool muted) => HeldGrammar.Compose(new HeldKey("sword_1h", "sword", "one", 1, "", "", "iron", 0, muted), cat, HeldKit.Details.Value, HeldKit.Rows, HeldKit.Palette);
        Assert.Single(HeldKit.BrightCalls(T1(false)));
        Assert.Empty(HeldKit.BrightCalls(T1(true)));
    }

    /// <summary>
    /// D21 in the composer (WE1-fix): every miss the first pass filled with a plausible default is now one notice. A
    /// material outside the palette; a palette material with no byMaterial row; a shading class with no finish row; an
    /// engrave row with no held period (then no ornament). The shipped items have none of them (their sentences carry no
    /// notice), and the finish is keyed by the palette's shading class: iron's is metal.
    /// </summary>
    [Fact]
    public void EveryMissIsSaid()
    {
        var key = new HeldKey("sword_1h", "sword", "one", 2, "", "", "iron", 0, false);
        Assert.Empty(HeldKit.Compose(key).Notices);
        var noMaterial = HeldKit.Compose(key with { Material = "zinc" });
        Assert.Contains(noMaterial.Notices, n => n.Contains("'zinc' is not a palette material"));
        Assert.Contains("finish none r2: no finish row (see the notices)", HeldGrammar.Sentence(noMaterial));
        var paletteText = File.ReadAllText(LookConfigTests.ShippedPath(MaterialPaletteConfig.FileName));
        var extra = MaterialPaletteConfig.Parse(paletteText.Replace("\"iron\":", "\"orichalcum\": { \"hex\": \"#5A4A2A\", \"mat\": \"metal\" },\n    \"iron\":"));
        var noFamily = HeldGrammar.Compose(key with { Material = "orichalcum" }, HeldKit.Weapons.Value, HeldKit.Details.Value, HeldKit.Rows, extra);
        Assert.Contains(noFamily.Notices, n => n.Contains("'orichalcum' has no byMaterial row"));
        var velvet = MaterialPaletteConfig.Parse(paletteText.Replace("\"mat\": \"crystal\"", "\"mat\": \"velvet\""));
        var noFinish = HeldGrammar.Compose(key with { Material = "crystal" }, HeldKit.Weapons.Value, HeldKit.Details.Value, HeldKit.Rows, velvet);
        Assert.Contains(noFinish.Notices, n => n.Contains("shading class 'velvet'") && n.Contains("no finish row"));
        var details = HeldKit.DetailsWith(shared => shared["modules"]!["engrave"]!["params"]!["held"]!.AsObject().Remove("period"));
        var noPeriod = HeldGrammar.Compose(key, HeldKit.Weapons.Value, details, HeldKit.Rows, HeldKit.Palette);
        Assert.Contains(noPeriod.Notices, n => n.Contains("no held period"));
        Assert.Empty(noPeriod.Ink);
    }
}

/// <summary>
/// The held tests' shared fixtures (WE1): the shipped grammar, the composed look context, the typed sentence files, and
/// catalogs built from the shipped files with one edit (a JSON mutation of weapon-models.json or a parts file), each
/// loaded through the real loaders, so a fixture is refused exactly where the shipped file would be.
/// </summary>
internal static class HeldKit
{
    public static readonly Lazy<WeaponModelsCatalog> Weapons = new(() =>
    {
        var w = LookTestKit.Weapons();
        Assert.True(w.GrammarAvailable, w.GrammarWarning);
        return w;
    });

    public static readonly Lazy<GearDetailsConfig> Details = new(() =>
    {
        var (cfg, warning, _) = GearDetailsConfig.Load(LookTestKit.Root);
        Assert.True(cfg is not null, warning);
        return cfg!;
    });

    public static VisualRows Rows => GameEquipment.Rows.Value;

    /// <summary>The placed device chassis (weapon-models.json chassis.device, IT9d): the turrets' template. The shared kit
    /// names it, so T61's route words (<see cref="FormsWithNoWord"/>) and the device drill read one name and the kit never
    /// depends on a drill file.</summary>
    public const string DeviceChassis = "device";

    /// <summary>The shipped material records (the placeable devices among them), loaded once for every T61 call.</summary>
    private static readonly Lazy<MaterialDatabase> ShippedMaterials = new(() =>
    {
        var db = new MaterialDatabase();
        db.LoadFromFiles(LookTestKit.Root);
        return db;
    });

    /// <summary>The shipped material palette (the finish's shading class, WE1-fix).</summary>
    public static MaterialPaletteConfig Palette => LookTestKit.Shipped.Value.Palette;

    /// <summary>The shipped look context on the composed path, as a player's (or a villager's) context sees it.</summary>
    public static LookContext Context(WeaponModelsCatalog weapons, bool player = true)
    {
        var ctx = LookTestKit.Make(weapons: weapons).WithPaths(GearPathMode.Legacy, HeldPathMode.Composed, Details.Value, null);
        return player ? ctx.AsPlayer : ctx;
    }

    private static readonly Lazy<EquipmentDatabase> Testing = new(() =>
    {
        var db = new EquipmentDatabase();
        db.LoadFromFile(Path.Combine(LookTestKit.Root, "items.JSON", "items-testing-integration.JSON"));
        return db;
    });

    /// <summary>A shipped item (blood_reaver lives in the integration-test item file) through the composed look path.</summary>
    public static (HeldLook Look, HeldSpec Spec) ComposeItem(string itemId)
    {
        var item = itemId == "blood_reaver" ? Testing.Value.CreateEquipmentFromId(itemId)! : LookTestKit.Item(itemId);
        var r = WeaponModelLook.For(item, "main", true, Context(Weapons.Value));
        Assert.True(r.Notices.Count == 0, string.Join("\n", r.Notices));
        var look = r.Held!;
        return (look, HeldGrammar.Compose(HeldGrammar.KeyOf(look, false), Weapons.Value, Details.Value, Rows, Palette));
    }

    public static HeldSpec Compose(HeldKey key) => HeldGrammar.Compose(key, Weapons.Value, Details.Value, Rows, Palette);

    /// <summary>A typed fixture under tests/Game1.Core.Tests/fixtures/held/, line endings as LF.</summary>
    public static string Fixture(string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var p = Path.Combine(dir.FullName, "tests", "Game1.Core.Tests", "fixtures", "held", name);
            if (File.Exists(p)) return File.ReadAllText(p).Replace("\r\n", "\n");
            p = Path.Combine(dir.FullName, "fixtures", "held", name);
            if (File.Exists(p)) return File.ReadAllText(p).Replace("\r\n", "\n");
        }
        throw new FileNotFoundException("fixtures/held/" + name);
    }

    /// <summary>The trait tags of sword_1h's chassis, sorted (the subsets below).</summary>
    public static string[] Traits => Weapons.Value.Parts!.TraitTagsOf("bladed").ToArray();

    /// <summary>Every sword_1h key: forms x every trait subset x T1-T4 x styles 0 and 3 x grip spans one and two x
    /// player and muted (WE1-fix: the muted path has its own stamp, ornament, clamp and filter branches, and grip span one
    /// is blood_reaver's), iron.</summary>
    public static IEnumerable<HeldKey> AllKeys()
    {
        var tags = Traits;
        foreach (var form in new[] { "sword", "shortsword", "longsword" })
            for (var mask = 0; mask < 1 << tags.Length; mask++)
            {
                var set = string.Join(",", tags.Where((_, i) => (mask & (1 << i)) != 0));
                for (var tier = 1; tier <= 4; tier++)
                    foreach (var style in new[] { 0, 3 })
                        foreach (var span in HeldGrammar.GripSpans)
                            foreach (var muted in new[] { false, true })
                                yield return new HeldKey("sword_1h", form, span, tier, set, "crescent", "iron", style, muted);
            }
    }

    /// <summary>The highest tier a key's ladder runs to: T4, or <see cref="HeldGrammar.MutedMaxTier"/> for a villager's
    /// (C6: a muted T4 is drawn as T3, so T65's strict rise ends there).</summary>
    public static int TopTier(HeldKey k) => k.Muted ? HeldGrammar.MutedMaxTier : 4;

    /// <summary>The WordMap words of a class the grammar has rows for that resolve to no form, or to more than one (T61).</summary>
    public static IReadOnlyList<string> WordsWithoutOneForm(WeaponPartsConfig parts)
        => WeaponClass.WordMap.Where(kv => parts.ClassOf(kv.Value) is not null)
            .Where(kv => parts.Files.SelectMany(f => f.Forms).Count(f => f.Class == kv.Value && f.Words.Contains(kv.Key)) != 1)
            .Select(kv => kv.Key).OrderBy(w => w, StringComparer.Ordinal).ToArray();

    /// <summary>The non-latent forms that name no word of their class's maps and declare no presentation class (T61).
    /// IT7: a station template's map is station-looks.json's subtype routes (the placed chassis is routed there, never by
    /// the held maps), so its words join the maps. IT9d: a placed device's class is its content record's type (or a
    /// class word among its tags) and its form the record's subtype (the device drill's route), so the subtype words the
    /// shipped device records carry join the maps: a device form whose word no shipped device carries stays red.</summary>
    public static IReadOnlyList<string> FormsWithNoWord(WeaponPartsConfig parts)
    {
        var gear = LookTestKit.Shipped.Value.Gear;
        var stations = StationLooksConfig.Load(LookTestKit.Root).Config?.Subtypes ?? new Dictionary<string, string>();
        var devices = ShippedMaterials.Value.Materials.Values
            .Where(m => m.Category == "device" && m.ItemSubtype.Length > 0 && parts.ClassOf(m.ItemType) is { Chassis: DeviceChassis })
            .Select(m => new KeyValuePair<string, string>(m.ItemSubtype, m.ItemType));
        var maps = WeaponClass.WordMap.Concat(gear.ShieldSubtypes).Concat(gear.ToolSubtypes).Concat(stations).Concat(devices).ToArray();
        return parts.Files.SelectMany(f => f.Forms)
            .Where(f => parts.ClassOf(f.Class) is not { Presentation: true }
                        && !f.Words.Any(w => maps.Any(kv => kv.Key == w && kv.Value == f.Class)))
            .Select(f => f.Id).ToArray();
    }

    public static IEnumerable<string> ElaborationBreaches(WeaponModelsCatalog cat)
    {
        foreach (var k in AllKeys().Where(k => k.Style == 0 && k.Tier == 1))
        {
            HeldSpec? prev = null;
            for (var tier = 1; tier <= TopTier(k); tier++)
            {
                var s = HeldGrammar.Compose(k with { Tier = tier }, cat, Details.Value, Rows, Palette);
                if (prev is not null)
                {
                    var (a, b) = (prev.StructureKey.Split(' ').Length, s.StructureKey.Split(' ').Length);
                    if (b <= a) yield return $"{k.Form} [{k.Traits}] {k.GripSpan}{(k.Muted ? " muted" : "")} T{tier}: {b} structure tokens, not above T{tier - 1}'s {a}";
                    foreach (var slot in s.Slots.Where(x => x.Kind.Length > 0 && x.Layer != "finish"))
                        if (prev.Slots.FirstOrDefault(x => x.Slot == slot.Slot) is { } was && was.Kind != slot.Kind
                            && Elaboration(cat, slot.Slot, slot.Kind) <= Elaboration(cat, was.Slot, was.Kind))
                            yield return $"{k.Form} [{k.Traits}] T{tier}: {slot.Slot} changes {was.Kind} -> {slot.Kind} with no rise in elaboration";
                }
                prev = s;
            }
        }
    }

    private static int Elaboration(WeaponModelsCatalog cat, string slot, string kind)
        => cat.Parts!.KindOf("bladed", HeldGrammar.KindKey(slot, kind))?.Elaboration ?? 0;

    public static IEnumerable<string> PrefixBreaches(WeaponModelsCatalog cat)
    {
        static List<string> Modules(HeldSpec s)
        {
            var list = new List<string>();
            void Walk(IEnumerable<DetailCall> calls)
            {
                foreach (var c in calls) { list.Add(c.Module); Walk(c.Children); }
            }
            Walk(s.Calls);
            foreach (var p in s.Pieces) Walk(p.Calls);
            return list;
        }
        foreach (var k in AllKeys().Where(k => k.Style == 0 && k.Tier == 1))
        {
            HeldSpec? prev = null;
            for (var tier = 1; tier <= 4; tier++)
            {
                var s = HeldGrammar.Compose(k with { Tier = tier }, cat, Details.Value, Rows, Palette);
                if (prev is not null)
                {
                    var now = Modules(s);
                    foreach (var g in Modules(prev).GroupBy(m => m, StringComparer.Ordinal))
                        if (now.Count(m => m == g.Key) < g.Count())
                            yield return $"{k.Form} [{k.Traits}] T{tier}: module '{g.Key}' x{g.Count()} at T{tier - 1}, x{now.Count(m => m == g.Key)} at T{tier}";
                    foreach (var was in prev.Slots.Where(x => x.Kind.Length > 0 && x.Layer is "core" or "fittings" or "bindings" or "surface"))
                    {
                        var row0 = cat.Parts!.KindOf("bladed", HeldGrammar.KindKey(was.Slot, was.Kind));
                        var nowSlot = s.Slots.FirstOrDefault(x => x.Slot == was.Slot);
                        var row1 = nowSlot is null ? null : cat.Parts.KindOf("bladed", HeldGrammar.KindKey(nowSlot.Slot, nowSlot.Kind));
                        foreach (var a in row0?.Publishes ?? [])
                            if (row1 is null || !row1.Publishes.Contains(a))
                                yield return $"{k.Form} [{k.Traits}] T{tier}: {was.Slot} loses anchor {a}";
                    }
                }
                prev = s;
            }
        }
    }

    public static IEnumerable<string> TraitLeaks(WeaponModelsCatalog cat)
    {
        var parts = cat.Parts!;
        foreach (var tag in Traits)
        {
            var slots = parts.TraitsOf("bladed").Where(r => r.Tag == tag).Select(r => r.Slot).ToHashSet(StringComparer.Ordinal);
            foreach (var k in AllKeys().Where(k => k.Style == 0 && !k.Traits.Split(',').Contains(tag)))
            {
                var with = k with { Traits = string.Join(",", k.Traits.Split(',', StringSplitOptions.RemoveEmptyEntries).Append(tag).OrderBy(t => t, StringComparer.Ordinal)) };
                var a = HeldGrammar.Compose(k, cat, Details.Value, Rows, Palette);
                var b = HeldGrammar.Compose(with, cat, Details.Value, Rows, Palette);
                // The displaced signature's slots move too (D139), so they are the trait's at T4.
                var moved = new HashSet<string>(slots, StringComparer.Ordinal);
                if (k.Tier == 4)
                    foreach (var line in b.TraitLines.Where(l => l.StartsWith("signature ", StringComparison.Ordinal)))
                        foreach (var sig in parts.ClassOf("sword_1h")!.Signature.SelectMany(s => s.Parts)) moved.Add(sig.Slot);
                foreach (var line in a.Slots.Where(x => x.Kind.Length > 0 && !moved.Contains(x.Slot) && x.Layer != "finish"))
                {
                    var other = b.Slots.FirstOrDefault(x => x.Slot == line.Slot);
                    if (other is null || other.Kind != line.Kind || other.Rung != line.Rung || !other.Modules.SequenceEqual(line.Modules))
                        yield return $"{tag} on {k.Form} T{k.Tier} [{k.Traits}] moves slot {line.Slot}";
                }
            }
        }
    }

    /// <summary>C10 (spec 3.7.9.2; H6, requests MG-S2.H9a-1 and MG-S2.H9b-1): the one overlap the partition allows. The
    /// hum region carries INK, dark only (capped at the T2 ornament), and the element's emission is added over it, so an
    /// INK region lying WHOLLY inside the hum on the same part shares it: the sign's cartouche (the hafted head's
    /// cheeks, spec 3.9.7.1) or an ornament band whose role darkens its ground (factor under 1 in gear-details.json's
    /// inkRoles; the limbed riser, spec 3.9.9.2). A region that only reaches into the hum is not inside it, and a band in
    /// a bright role is not dark ink: both stay breaches. The glyph display is flair, never INK, so it never shares.</summary>
    private static bool InkInsideHum((string Name, string Part, double S0, double S1, string Role) a, (string Name, string Part, double S0, double S1, string Role) b)
    {
        var (x, h) = b.Name == "hum" ? (a, b) : a.Name == "hum" ? (b, a) : default;
        if (x.Name is null || h.Name is null || x.S0 < h.S0 - 1e-9 || x.S1 > h.S1 + 1e-9) return false;
        var factors = HeldKit.Details.Value.InkRoles.Factors;
        return x.Name == "cartouche" || (x.Name is "band" or "field" && factors.TryGetValue(x.Role, out var f) && f < 1);
    }

    public static IEnumerable<string> PartitionOverlaps(WeaponModelsCatalog cat, bool raw = false)
    {
        foreach (var ch in cat.ChassisRows)
        {
            if (cat.Parts!.FileOf(ch.Id) is not { Classes.Count: > 0 }) continue;
            var regions = new List<(string Name, string Part, double S0, double S1, string Role)> { ("cartouche", ch.Cartouche.Part, ch.Cartouche.S0, ch.Cartouche.S1, "") };
            // The ornament's band and field as the composer DRAWS them (H6, the owner's QUESTIONS 9): after the sign
            // partition rule, so the lint judges the drawn site and the row may keep spec 3.9.9.2's ("the socket's band").
            // raw reads the rows as written instead (the rule's red: the pole socket and the limbed riser).
            if (ch.Ornament is { } orn)
                foreach (var (zone, region, motifs, role) in new[] { ("band", orn.Band, orn.BandMotifs, orn.BandRole), ("field", orn.Field, orn.FieldMotifs, orn.FieldRole) })
                    if (region is not null && motifs.Count > 0 && (raw ? region : HeldGrammar.YieldToSign(region, ch.Cartouche)) is { } r)
                        regions.Add((zone, r.Part, r.S0, r.S1, role));
            if (ch.Display is { } d) regions.Add(("display", d.Part, d.S0, d.S1, ""));
            if (ch.Hum is { } h) regions.Add(("hum", h.Part, h.S0, h.S1, ""));
            for (var i = 0; i < regions.Count; i++)
                for (var j = i + 1; j < regions.Count; j++)
                    if (regions[i].Part == regions[j].Part && regions[i].S0 < regions[j].S1 - 1e-9 && regions[j].S0 < regions[i].S1 - 1e-9
                        && !InkInsideHum(regions[i], regions[j])
                        && !(regions[i].Name == "band" && regions[j].Name == "field"))   // the ornament's own homes, layered by tier (3.9.9.2)
                        yield return $"{ch.Id}: {regions[i].Name} and {regions[j].Name} overlap on {regions[i].Part}";
        }
    }

    /// <summary>The shipped catalog with its lints switched off (for a mutation whose composition, not only its load, is
    /// what a test reads): the same rows, GrammarWarning cleared.</summary>
    public static WeaponModelsCatalog WithoutLints(WeaponModelsCatalog c) => new()
    {
        // Every member of the refused catalog, its GrammarWarning left null: the lints run inside Parse, and a test that
        // reads a refused grammar's COMPOSITION (what would have shipped) composes from the same rows.
        Ladder = c.Ladder, Families = c.Families, Focus = c.Focus, ArrowMaterial = c.ArrowMaterial, Arrow = c.Arrow, Props = c.Props,
        Placeholder = c.Placeholder, Grip = c.Grip, TwoHand = c.TwoHand, DefaultHandsMap = c.DefaultHandsMap, Holster = c.Holster,
        Hold = c.Hold, HoldVillager = c.HoldVillager, Cells = c.Cells, GrammarVersion = c.GrammarVersion, Chassis = c.Chassis,
        ChassisRows = c.ChassisRows, CellsV = c.CellsV, Hand = c.Hand, MissStamp = c.MissStamp, Parts = c.Parts,
    };

    /// <summary>
    /// A catalog from the shipped weapon-models.json and weapon-parts-*.json with edits: <paramref name="models"/> on the
    /// models file, <paramref name="bladed"/> and <paramref name="pole"/> on those parts files, and, with
    /// <paramref name="shuffle"/>, every object of the parts files and of the chassis rows re-ordered (T62's fixture).
    /// A parts file the strict loader refuses gives a catalog whose GrammarWarning carries the refusal.
    /// </summary>
    public static (WeaponModelsCatalog? Catalog, string? Warning) Catalog(Action<JsonObject>? models = null, Action<JsonObject>? bladed = null,
                                                                          Action<JsonObject>? pole = null, Random? shuffle = null,
                                                                          Action<JsonObject>? shared = null)
    {
        var defs = Path.Combine(LookTestKit.Root, "Definitions.JSON");
        var m = JsonNode.Parse(File.ReadAllText(Path.Combine(defs, WeaponModelsCatalog.FileName)))!.AsObject();
        models?.Invoke(m);
        if (shuffle is not null) m["chassis"] = Shuffle(m["chassis"]!, shuffle);
        var files = new List<WeaponPartsFile>();
        var notices = new List<string>();
        string? warning = null;
        foreach (var path in Directory.GetFiles(defs, WeaponPartsConfig.FileGlob).OrderBy(p => Path.GetFileName(p), StringComparer.Ordinal))
        {
            var name = Path.GetFileName(path);
            var j = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            if (name == "weapon-parts-bladed.json") bladed?.Invoke(j);
            if (name == "weapon-parts-pole.json") pole?.Invoke(j);
            if (name == "weapon-parts-shared.json") shared?.Invoke(j);   // H3: the shared rows (purposes, hold modes, mirror planes)
            if (shuffle is not null) j = Shuffle(j, shuffle).AsObject();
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
        var cat = WeaponModelsCatalog.Parse(m.ToJsonString(), parts, warning);
        return (cat, warning ?? cat.GrammarWarning);
    }

    /// <summary>The shipped detail library with one edit of gear-details.json (the shared file), parsed through the real
    /// loader; asserts it still loads.</summary>
    public static GearDetailsConfig DetailsWith(Action<JsonObject> shared)
    {
        var defs = Path.Combine(LookTestKit.Root, "Definitions.JSON");
        var j = JsonNode.Parse(File.ReadAllText(Path.Combine(defs, GearDetailsConfig.FileName)))!.AsObject();
        shared(j);
        string? Read(string name) => File.Exists(Path.Combine(defs, name)) ? File.ReadAllText(Path.Combine(defs, name)) : null;
        var (cfg, warning, _) = GearDetailsConfig.Parse(j.ToJsonString(), Read(GearDetailsConfig.ArmorFileName), Read(GearDetailsConfig.WeaponsFileName),
                                                        DetailLintContext.FromRoot(LookTestKit.Root, null));
        Assert.True(cfg is not null, warning);
        return cfg!;
    }

    /// <summary>Every resolved call of a composition (item and pieces, children included) whose role is a player-only ink
    /// role: its params' role, else its variant row's, else its module row's (DetailBuilder's order).</summary>
    public static IReadOnlyList<string> BrightCalls(HeldSpec s)
    {
        var d = Details.Value;
        var list = new List<string>();
        void Walk(IEnumerable<DetailCall> calls)
        {
            foreach (var c in calls)
            {
                var role = c.Params["role"] is JsonValue pv ? pv.ToString()
                         : d.Modules.TryGetValue(c.Module, out var row) && row.Variants.TryGetValue(c.Variant, out var vr) && vr["role"] is JsonValue rv ? rv.ToString()
                         : d.Modules.TryGetValue(c.Module, out var mr) ? mr.Role : "";
                if (GearGrammar.PlayerOnlyInkRoles.Contains(role)) list.Add($"{c.Module}({c.Variant})@{c.Selector}");
                Walk(c.Children);
            }
        }
        Walk(s.Calls);
        foreach (var p in s.Pieces) Walk(p.Calls);
        return list;
    }

    /// <summary>
    /// The scabbard's containment law (WE1-fix; D184, spec 3.9.6 and 3.9.7.2) over every sword_1h form x trait set x tier
    /// (style 0, grip span one, the player's): at 201 stations along the blade's centreline and at its point cap, some
    /// sheath loft passes through the blade's centreline point (within 1e-6) with half thickness and half width at least
    /// the blade's + 0.004 - 1e-6 there (both profiles read piecewise-linearly, on the control polyline, the same reading
    /// for both, so equal breakpoints with a uniform offset read exactly the offset); every sheath loft's superN is at
    /// least the blade's and 2; and the scabbard's point reaches 0.02 beyond the blade's (both point caps included). A
    /// blade with no sheath piece is a breach too. One line per breach, naming the key and the station.
    /// </summary>
    public static IEnumerable<string> ScabbardBreaches(WeaponModelsCatalog cat)
    {
        const double Off = 0.004, Past = 0.02, Eps = 1e-6;
        foreach (var form in new[] { "sword", "shortsword", "longsword" })
            for (var mask = 0; mask < 1 << Traits.Length; mask++)
            {
                var set = string.Join(",", Traits.Where((_, i) => (mask & (1 << i)) != 0));
                for (var tier = 1; tier <= 4; tier++)
                {
                    var spec = HeldGrammar.Compose(new HeldKey("sword_1h", form, "one", tier, set, "", "iron", 0, false), cat, Details.Value, Rows, Palette);
                    var name = $"{form} [{set}] T{tier}";
                    var blade = Loft.Of(spec.Parts.Single(p => p.Slot == "blank").Part);
                    var sheath = spec.Pieces.FirstOrDefault(p => p.Name == HeldGrammar.PieceSheath);
                    if (sheath is null) { yield return $"{name}: no sheath piece"; continue; }
                    var covers = sheath.Parts.Where(p => (string?)p.Part["kind"] == "loft").Select(p => Loft.Of(p.Part)).ToList();
                    foreach (var c in covers)
                        if (c.SuperN < Math.Max(2.0, blade.SuperN) - Eps) yield return $"{name}: a sheath loft's superN {c.SuperN} is below max(2, the blade's {blade.SuperN})";
                    // The blade's own stations, then its point cap (CBS: length min(a, b) of the end station, shrinking).
                    var samples = new List<(string Where, double[] P, double A, double B)>();
                    for (var i = 0; i <= 200; i++)
                    {
                        var s = i / 200.0;
                        var (a, b) = blade.Half(s);
                        samples.Add((string.Create(System.Globalization.CultureInfo.InvariantCulture, $"blade s={s:0.000}"), blade.Point(s), a, b));
                    }
                    var (aT, bT) = blade.Half(1);
                    var cap = Math.Min(aT, bT);
                    foreach (var u in new[] { 0.25, 0.5, 0.96 })
                    {
                        var tip = blade.Point(1);
                        samples.Add(($"blade cap u={u}", [tip[0] + blade.EndDir[0] * cap * u, tip[1] + blade.EndDir[1] * cap * u, tip[2] + blade.EndDir[2] * cap * u], aT * (1 - u), bT * (1 - u)));
                    }
                    foreach (var (where, p, a, b) in samples)
                    {
                        var best = (Width: double.NegativeInfinity, Thick: double.NegativeInfinity);
                        foreach (var c in covers)
                            if (c.Project(p) is { } f)
                            {
                                var (ca, cb) = c.HalfWithCap(f);
                                if (Math.Min(cb - b, ca - a) > Math.Min(best.Width, best.Thick)) best = (cb - b, ca - a);
                            }
                        if (double.IsNegativeInfinity(best.Width)) yield return $"{name}: {where} lies outside every sheath loft";
                        else if (best.Width < Off - Eps || best.Thick < Off - Eps)
                            yield return string.Create(System.Globalization.CultureInfo.InvariantCulture,
                                $"{name}: {where} clearance width {best.Width:0.0000} thickness {best.Thick:0.0000} (at least {Off})");
                    }
                    var t0 = blade.Point(1);
                    var bladeTip = new[] { t0[0] + blade.EndDir[0] * cap, t0[1] + blade.EndDir[1] * cap, t0[2] + blade.EndDir[2] * cap };
                    var beyond = covers.Max(c => c.ReachBeyond(bladeTip, blade.EndDir));
                    if (Math.Abs(beyond - Past) > 1e-5)
                        yield return string.Create(System.Globalization.CultureInfo.InvariantCulture,
                            $"{name}: the scabbard reaches {beyond:0.0000} beyond the blade's point, not {Past}");
                }
            }
    }

    /// <summary>A placed loft read the way the containment check reads it: its control polyline by arc fraction, its
    /// profile piecewise-linear, its caps' lengths (CBS: min(a, b) of the end station for a point or round cap).</summary>
    private sealed record Loft(List<double[]> Ctrl, List<(double S, double A, double B)> Prof, double SuperN, bool EndCap)
    {
        public static Loft Of(JsonObject part) => new(
            part["ctrl"]!.AsArray().Select(c => new[] { c![0]!.GetValue<double>(), c[1]!.GetValue<double>(), c[2]!.GetValue<double>() }).ToList(),
            part["prof"]!.AsArray().Select(st => (st![0]!.GetValue<double>(), st[1]!.GetValue<double>(), st[2]!.GetValue<double>())).ToList(),
            part["superN"] is JsonValue n ? n.GetValue<double>() : 2.0,
            (string?)(part["caps"] as JsonArray)?[1] != "flat");

        private double[] Cum()
        {
            var cum = new double[Ctrl.Count];
            for (var i = 1; i < Ctrl.Count; i++) cum[i] = cum[i - 1] + Dist(Ctrl[i - 1], Ctrl[i]);
            return cum;
        }

        public double Length => Cum()[^1];

        public double[] EndDir
        {
            get
            {
                var (p, q) = (Ctrl[^2], Ctrl[^1]);
                var l = Dist(p, q);
                return [(q[0] - p[0]) / l, (q[1] - p[1]) / l, (q[2] - p[2]) / l];
            }
        }

        public double[] Point(double s)
        {
            var cum = Cum();
            var t = s * cum[^1];
            for (var i = 1; i < Ctrl.Count; i++)
                if (t <= cum[i] + 1e-12)
                {
                    var u = (t - cum[i - 1]) / Math.Max(1e-12, cum[i] - cum[i - 1]);
                    return [Ctrl[i - 1][0] + u * (Ctrl[i][0] - Ctrl[i - 1][0]), Ctrl[i - 1][1] + u * (Ctrl[i][1] - Ctrl[i - 1][1]), Ctrl[i - 1][2] + u * (Ctrl[i][2] - Ctrl[i - 1][2])];
                }
            return Ctrl[^1];
        }

        public (double A, double B) Half(double s)
        {
            if (s <= Prof[0].S) return (Prof[0].A, Prof[0].B);
            for (var i = 1; i < Prof.Count; i++)
                if (s <= Prof[i].S)
                {
                    var u = (s - Prof[i - 1].S) / Math.Max(1e-12, Prof[i].S - Prof[i - 1].S);
                    return (Prof[i - 1].A + u * (Prof[i].A - Prof[i - 1].A), Prof[i - 1].B + u * (Prof[i].B - Prof[i - 1].B));
                }
            return (Prof[^1].A, Prof[^1].B);
        }

        /// <summary>The half sizes at arc fraction f, where f above 1 runs into the end cap (shrinking linearly to 0 over
        /// its length, as CBS's point cap does).</summary>
        public (double A, double B) HalfWithCap(double f)
        {
            if (f <= 1) return Half(f);
            var (a, b) = Half(1);
            var cap = Math.Min(a, b);
            var u = (f - 1) * Length / Math.Max(1e-12, cap);
            return (a * Math.Max(0, 1 - u), b * Math.Max(0, 1 - u));
        }

        /// <summary>The arc fraction of the polyline point nearest <paramref name="p"/> (past the end along the end
        /// direction into the cap, as a fraction above 1), or null when the nearest point is more than 1e-6 off.</summary>
        public double? Project(double[] p)
        {
            var cum = Cum();
            double? best = null;
            var bestD = double.PositiveInfinity;
            for (var i = 1; i < Ctrl.Count; i++)
            {
                var (a, b) = (Ctrl[i - 1], Ctrl[i]);
                var d = new[] { b[0] - a[0], b[1] - a[1], b[2] - a[2] };
                var l2 = d[0] * d[0] + d[1] * d[1] + d[2] * d[2];
                var t = ((p[0] - a[0]) * d[0] + (p[1] - a[1]) * d[1] + (p[2] - a[2]) * d[2]) / l2;
                var max = i == Ctrl.Count - 1 && EndCap ? 1 + Math.Min(Half(1).A, Half(1).B) / Math.Sqrt(l2) : 1;
                if (t < -1e-9 || t > max + 1e-9) continue;
                var q = new[] { a[0] + t * d[0], a[1] + t * d[1], a[2] + t * d[2] };
                var dist = Dist(p, q);
                if (dist < bestD) { bestD = dist; best = (cum[i - 1] + t * Math.Sqrt(l2)) / cum[^1]; }
            }
            return bestD <= 1e-6 ? best : null;
        }

        /// <summary>How far this loft's point (its last control point plus its cap along its end direction) lies beyond
        /// <paramref name="tip"/>, measured along <paramref name="dir"/> (the blade's end direction).</summary>
        public double ReachBeyond(double[] tip, double[] dir)
        {
            var cap = EndCap ? Math.Min(Half(1).A, Half(1).B) : 0;
            var (e, d) = (Ctrl[^1], EndDir);
            return (e[0] + d[0] * cap - tip[0]) * dir[0] + (e[1] + d[1] * cap - tip[1]) * dir[1] + (e[2] + d[2] * cap - tip[2]) * dir[2];
        }

        private static double Dist(double[] p, double[] q) => Math.Sqrt((p[0] - q[0]) * (p[0] - q[0]) + (p[1] - q[1]) * (p[1] - q[1]) + (p[2] - q[2]) * (p[2] - q[2]));
    }

    /// <summary>Every object's keys re-ordered (arrays keep their order: a list is ordered data, a map is not).</summary>
    private static JsonNode Shuffle(JsonNode node, Random rng) => node switch
    {
        JsonObject o => new JsonObject(o.Select(kv => KeyValuePair.Create(kv.Key, kv.Value is null ? null : Shuffle(kv.Value, rng)))
                                        .OrderBy(_ => rng.Next()).ToList()),
        JsonArray a => new JsonArray(a.Select(x => x is null ? null : Shuffle(x, rng)).ToArray()),
        _ => node.DeepClone(),
    };
}
