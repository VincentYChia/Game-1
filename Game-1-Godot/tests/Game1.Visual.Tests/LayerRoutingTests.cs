using System.Reflection;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// ROW W2 (second-pass PLAN review4 section 4, Phase 3: "LayerBuilder routing, kind words kept"; VAS 2.1 amendment of
/// 2026-11-14: "The kind words are rows over four paths"). The text gates of the row, each fixed before it was measured
/// and each shown able to fail:
/// <list type="number">
/// <item>every one of the shipped archetypes (62 today, with row W3's base suit) builds on Planoman, at every weight row it has and every tier,
/// with NO notice from the composer, the layer builder, the asset field or the piece builder
/// (<see cref="EveryArchetypeBuildsWithNoNoticeOnPlanoman"/>: the full count is printed; the notices that are other
/// rows' named work are set apart by class with their owner, request W2-2, and W2's own class, AR3-8's, is 0);</item>
/// <item>a do that covers the traps draws one continuous plate or gives a notice, never a silent skip
/// (<see cref="ADoThatCoversTheTrapsIsOnePlateOrANotice"/>);</item>
/// <item>a 0.004 band builds with no floor (<see cref="AFourThousandthBandBuildsWithNoFloor"/>);</item>
/// <item>the belt and the neck band build at their rows' plan width, and request AR3-8's "built at two cells" notice is
/// gone (<see cref="TheBeltAndTheNeckBandBuildAtTheirRowsPlanWidth"/>);</item>
/// <item>every kind row names one of the four paths and a seat of that path, and a kind row that names none is loud
/// (<see cref="EveryKindRowNamesAPathAndASeat"/>, <see cref="AKindRowWithNoPathIsLoudNeverASilentBuild"/>).</item>
/// </list>
/// The toy sentences' moved lines (the row's last clause) are printed by <see cref="TheToySentencesPrint"/> into
/// <c>W2_SENTENCES</c> when it is set, once before and once after the row, and the two files are diffed outside the suite.
/// </summary>
public class LayerRoutingTests(ITestOutputHelper output)
{
    private readonly ITestOutputHelper _out = output;

    // ---- the 62 archetypes -------------------------------------------------------------------------------------------

    /// <summary>
    /// The slot each archetype is worn in for the harness: where its coverage lives (a head asset under the helmet, a hand
    /// asset under the gauntlets), the chestplate for the torso and for every free asset (a belt, a strap, a drape, a
    /// pack). A slot is only where the composer reads the outfit row from; it decides no geometry, so a row is not a fact
    /// about the archetype (the harness is a test fixture, never a shipped table).
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> SlotOf = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["soft.cap"] = "helmet", ["mail.camail"] = "helmet", ["mail.aventail"] = "helmet", ["rigid.spangenhelm"] = "helmet",
        ["rigid.greathelm"] = "helmet", ["over.cowl"] = "helmet", ["over.gugel"] = "helmet", ["over.strawhat"] = "helmet",
        ["rigid.browplate"] = "helmet", ["rigid.browguard"] = "helmet", ["rigid.visor"] = "helmet",
        ["trim.cheekstrap.X"] = "helmet", ["trim.circlet"] = "helmet",
        ["soft.glove.X"] = "gauntlets", ["soft.wraps.X"] = "gauntlets", ["rigid.gauntlet.X"] = "gauntlets",
        ["lames.hand.X"] = "gauntlets", ["rigid.bracer.X"] = "gauntlets", ["cop.elbow.X"] = "gauntlets",
        ["over.bellcuff.X"] = "gauntlets",
        ["soft.hose.X"] = "leggings", ["mail.chausses.X"] = "leggings", ["rigid.cuisse.X"] = "leggings",
        ["cop.knee.X"] = "leggings", ["rigid.greave.X"] = "leggings", ["rigid.legguard.X"] = "leggings",
        ["trim.wraps.X"] = "leggings", ["soft.gaiter.X"] = "leggings",
        ["soft.boot.X"] = "boots", ["rigid.sabaton.X"] = "boots", ["cop.toe.X"] = "boots", ["trim.anklet.X"] = "boots",
    };

    /// <summary>
    /// The wear keys an archetype needs from its OUTFIT (its row leaves them to the outfit: spec 3.8.3), as the toy outfits
    /// write them where the toy wears it (gear-outfits-toy.json: the belt at s 0.1, the neck band at s 0.1 w 0.2, the flank
    /// straps across the side seams, the mail skirt's hang), and the aventail's hanger, which its row says the spangenhelm
    /// idiom's call names.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> WearKeys = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["trim.belt"] = """{ "s": 0.1 }""",
        ["trim.band"] = """{ "part": "neck", "s": 0.1, "w": 0.2 }""",
        ["trim.strap.X"] = """{ "seats": ["seam.side.X"] }""",
        ["mail.skirt"] = """{ "ply": 1, "hanger": "trim.belt:edge.lower", "length": 0.14, "sides": [0, 45, 90, 135, 180] }""",
        ["mail.aventail"] = """{ "hanger": "rigid.spangenhelm:edge.lower" }""",
        // The soft skirt's rows leave its hanger and sides to the outfit, and no toy outfit wears one: hung as the toy hangs
        // the mail skirt (from the belt's lower edge, five sides), a fixture choice, never a shipped row.
        ["soft.skirt"] = """{ "hanger": "trim.belt:edge.lower", "sides": [0, 45, 90, 135, 180] }""",
    };

    /// <summary>The family word a weight row is worn by in a slot (gear-looks.json familyFor: the chest's medium is
    /// padded or mail, every other slot's is medium).</summary>
    private static string FamilyOf(string slot, string weight)
        => weight == "medium" && slot == "chestplate" ? "padded" : weight;

    /// <summary>The outfit idiom a weight row is worn with in the harness (an outfit row must name one): the weight's own
    /// idiom in gear-details.armor.json, plate for heavy.</summary>
    private static string IdiomOf(string weight) => weight switch { "robes" => "robes", "light" => "light", "medium" => "padded", _ => "plate" };

    /// <summary>The archetypes another archetype names (its hanger, an edge or a point it seats on, a drape's ends), read
    /// off its row and its wear keys, so each is worn beside it and the reference resolves.</summary>
    private static IEnumerable<string> Needs(string id, GearLayersConfig cfg, JsonObject wear)
    {
        var words = new List<string>();
        void Walk(JsonNode? n)
        {
            switch (n)
            {
                case JsonValue v when v.TryGetValue<string>(out var s): words.Add(s); break;
                case JsonArray a: foreach (var x in a) Walk(x); break;
                case JsonObject o: foreach (var (k, x) in o) if (k != "_") Walk(x); break;
            }
        }
        Walk(cfg.Assets[id].Geometry);
        foreach (var row in cfg.Assets[id].ByWeight.Values) Walk(row);
        Walk(wear);
        foreach (var w in words)
        {
            var head = w.Split(':')[0];
            if (head == id || head.Length == 0) continue;
            var asset = cfg.Assets.ContainsKey(head) ? head
                      : cfg.Assets.Keys.FirstOrDefault(k => k.EndsWith(".X", StringComparison.Ordinal) && (head == k[..^1] + "R" || head == k[..^1] + "L"));
            if (asset is not null) yield return asset;
        }
    }

    /// <summary>One archetype's harness outfits: one per weight row it has (its one row when it has none, worn heavy).</summary>
    private static IEnumerable<(string Slot, string Family, string Text)> OutfitsOf(string id, GearLayersConfig cfg)
    {
        var slot = SlotOf.GetValueOrDefault(id, "chestplate");
        var weights = cfg.Assets[id].ByWeight.Count > 0 ? cfg.Assets[id].ByWeight.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList() : ["heavy"];
        foreach (var weight in weights)
        {
            var order = new List<string>();
            void Add(string a, int depth)
            {
                if (depth > 4 || order.Contains(a)) return;
                var keys = (JsonObject)JsonNode.Parse(WearKeys.GetValueOrDefault(a, "{}"))!;
                foreach (var need in Needs(a, cfg, keys))
                    // A need with no row at this weight cannot be worn beside it; the reference then misses, loudly.
                    if (cfg.Assets[need].ByWeight.Count == 0 || cfg.Assets[need].ByWeight.ContainsKey(weight)) Add(need, depth + 1);
                if (!order.Contains(a)) order.Add(a);
            }
            Add(id, 0);
            var wear = new JsonArray();
            foreach (var a in order)
            {
                var entry = (JsonObject)JsonNode.Parse(WearKeys.GetValueOrDefault(a, "{}"))!;
                entry["asset"] = a;
                wear.Add(entry);
            }
            var family = FamilyOf(slot, weight);
            var text = new JsonObject
            {
                ["metadata"] = new JsonObject { ["fixture"] = $"row W2's harness: {id} at its {weight} row" },
                ["outfits"] = new JsonObject { [slot] = new JsonObject { [family] = new JsonObject { ["baseMaterial"] = "item", ["idiom"] = IdiomOf(weight), ["wear"] = wear } } },
            }.ToJsonString();
            yield return (slot, family, text);
        }
    }

    /// <summary>
    /// Builds every layer of every harness outfit of <paramref name="id"/> at every tier and returns each notice as
    /// "<c>weight T&lt;tier&gt; subject: line</c>", split in two: the archetype's OWN (the composer's lines about its
    /// instances, and every line its own layers' forms, field and pieces raise through the one layered meshing chain,
    /// LayeredBench.Build), which the gate counts, and the rest (the harness outfit's own idiom calls, which bind the hosts a
    /// real outfit wears and a one-archetype outfit lacks, and the archetypes worn beside it, whose own lines are counted
    /// in their own runs), printed for the record. A build that throws is one OWN notice naming the exception (a crash is
    /// never a pass).
    /// </summary>
    private static (List<string> Own, List<string> Other) NoticesOf(string id, GearLayersConfig shipped)
    {
        var own = new List<string>();
        var other = new List<string>();
        bool Mine(string assetId) => GearLayers.BaseOf(assetId) == id || assetId == id;
        foreach (var (slot, family, text) in OutfitsOf(id, shipped))
        {
            var catalog = LayeredBench.Catalog(new Dictionary<string, string> { ["w2harness"] = text });
            for (var tier = 1; tier <= 4; tier++)
            {
                var outfit = LayeredBench.Compose(catalog, slot, family, tier);
                var look = GearLayers.Resolve([outfit], catalog.Config);
                var mineIds = outfit.Layers.Where(l => Mine(l.AssetId)).Select(l => l.PieceId).ToList();
                foreach (var n in outfit.Notices)
                    (mineIds.Any(pid => n.Contains(pid + ":", StringComparison.Ordinal) || n.Contains(pid + " ", StringComparison.Ordinal)) ? own : other)
                        .Add($"{family} T{tier} [compose]: {n}");
                foreach (var inst in look.Layers)
                {
                    var into = Mine(inst.AssetId) ? own : other;
                    try
                    {
                        foreach (var n in LayeredBench.Build(look, inst, catalog).Notices) into.Add($"{family} T{tier} {inst.PieceId}: {n}");
                    }
                    catch (Exception e)
                    {
                        into.Add($"{family} T{tier} {inst.PieceId}: CRASH {e.GetType().Name}: {e.Message.Split('.')[0]}");
                    }
                }
            }
        }
        return (own.Distinct(StringComparer.Ordinal).ToList(), other.Distinct(StringComparer.Ordinal).ToList());
    }

    /// <summary>
    /// GATE 1: every shipped archetype (the row's "all 61 archetypes", 62 since row W3's base suit under.suit) builds on Planoman with no notice, at every weight row
    /// it has and at T1-T4, worn with the archetypes it names (its hanger, the edge or point it seats on). The archetype count
    /// is printed and must be the 62 the plan counts with W3's paint asset (review2 N-S2-20); the list of notices, each with its archetype, is printed whole (the
    /// full verdict). W2's verdict then holds request AR3-8's class at 0 and every other notice to a class another row
    /// owns (<see cref="RoutedTo"/>, request W2-2, routed by review2 N-S2-11), each class keyed on the archetypes it was
    /// measured on and held at its measured count as a ceiling; an unrouted notice or a class above its ceiling is red
    /// (<see cref="GateOnesVerdictIsRedOnANewNoticeOfARoutedClassElsewhereOrAboveItsCeiling"/>). The mutation that shows the
    /// gate can fail: the band's two-cell floor restored (AR3-8's notice on every belt, neck band, anklet and shin wrap: 36
    /// before W2).
    /// </summary>
    [Fact]
    public void EveryArchetypeBuildsWithNoNoticeOnPlanoman()
    {
        var shipped = LayeredBench.Toy.Config;
        var ids = shipped.Assets.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
        var bad = new List<string>();
        var built = 0;
        foreach (var id in ids)
        {
            var (own, other) = NoticesOf(id, shipped);
            built++;
            _out.WriteLine($"[w2arch] {id} ({shipped.Assets[id].Kind}): {own.Count} notice(s); {other.Count} beside it");
            foreach (var n in own)
            {
                _out.WriteLine($"[w2arch]   OWN {n}");
                bad.Add($"{id}: {n}");
            }
            foreach (var n in other) _out.WriteLine($"[w2arch]   beside {n}");
        }
        _out.WriteLine($"[w2arch] archetypes {built}, with a notice {bad.Select(b => b.Split(':')[0]).Distinct().Count()}, notices {bad.Count}");
        // The full verdict above is printed unchanged; then W2's verdict (Verdict), with each notice another row's work set
        // apart by its class (request W2-2, routed by review2 N-S2-11), the way W1's gates set its routed points apart.
        var v = Verdict(bad);
        foreach (var (r, n) in v.Counts)
            _out.WriteLine($"[w2arch] routed (N-S2-11) to {r.Owner}, {r.Class}: {n} (ceiling {r.Ceiling}){(n > r.Ceiling ? " ABOVE ITS CEILING" : "")}");
        foreach (var u in v.Unrouted) _out.WriteLine($"[w2arch]   UNROUTED {u}");
        _out.WriteLine($"[w2arch] W2's verdict: AR3-8 floor notices {v.Floor}, unrouted notices {v.Unrouted.Count}, classes above their ceiling {v.Over.Count} => {(v.Green ? "GREEN" : "RED")}");
        Assert.Equal(62, built);
        Assert.True(v.Green, $"floor {v.Floor}; {v.Unrouted.Count} notice(s) of no routed class; above ceiling: {string.Join(", ", v.Over)}"
                             + Environment.NewLine + string.Join(Environment.NewLine, v.Unrouted));
    }

    /// <summary>
    /// One class of gate-1 notices that is ANOTHER row's named work (request W2-2, routed by review2 N-S2-11 with its owner):
    /// a notice is of the class only when its archetype is one the class was measured on AND it holds one of the class's
    /// phrases, and the class holds at most <paramref name="Ceiling"/> of them, its count when it was routed (review
    /// rv-S2.W2 finding 2: a phrase alone would absorb any new crash or any new tent wall on any archetype, and a class with
    /// no ceiling would hide a new regression inside it). A row that lands lowers its class; nothing is ever added or
    /// raised to clear a red.
    /// </summary>
    internal sealed record Route(string Owner, string Class, string[] Phrases, string[] Archetypes, int Ceiling)
    {
        public bool Holds(string archetype, string notice)
            => Archetypes.Contains(archetype, StringComparer.Ordinal) && Phrases.Any(p => notice.Contains(p, StringComparison.Ordinal));
    }

    /// <summary>The routed classes with the archetypes and counts gate 1 measured them at (S2.W2's first pass,
    /// checkpoints/people/S2.W2/1/logs/own.final.log; request W2-2's table).</summary>
    internal static readonly Route[] RoutedTo =
    [
        new("W3", "AR2a-1 narrow cuts painted in the miss swatch", ["are painted in the miss swatch there"],
            ["cop.elbow.X", "cop.knee.X", "cop.shoulder.X", "mail.camail", "over.gugel", "over.tabard", "rigid.cuirass", "rigid.cuisse.X",
             "rigid.legguard.X", "rigid.rerebrace.X", "worn.pack"], 120),
        new("W8", "tent walls (SC-AR2-1)", ["tent wall"], ["over.apron.flap.X", "over.panels"], 60),
        new("W8", "strap seat forms, with StrataPlacer.Seats", ["needs at least two seats it can resolve", "resolves to no region"],
            ["trim.cheekstrap.X", "trim.circlet", "trim.frog"], 16),
        new("W8", "the aventail's non-finite hang (a loud MISS)", ["CRASH ArgumentException"], ["mail.aventail"], 4),
        new("W6", "child roots under C-4's 25% (AR/data-2)", ["under the 25% C-4 asks"], ["over.strawhat", "soft.cap", "worn.pack"], 12),
        new("W6", "strata.worn has no idiom", ["stratum 'worn' gives no idiom"], ["worn.pack"], 4),
    ];

    /// <summary>W2's verdict on gate 1's notices (each "<c>archetype: notice</c>"): request AR3-8's "two LOD0 cells" class,
    /// W2's own, is red at any count; a notice no routed class holds is red; a routed class above its ceiling is red.</summary>
    internal sealed record GateVerdict(int Floor, List<string> Unrouted, List<(Route R, int N)> Counts, List<string> Over)
    {
        public bool Green => Floor == 0 && Unrouted.Count == 0 && Over.Count == 0;
    }

    internal static GateVerdict Verdict(IReadOnlyList<string> bad)
    {
        const string floorPhrase = "two LOD0 cells";
        var floor = bad.Count(b => b.Contains(floorPhrase, StringComparison.Ordinal));
        var unrouted = new List<string>();
        var counts = RoutedTo.ToDictionary(r => r, _ => 0);
        foreach (var b in bad)
        {
            var archetype = b.Split(':')[0];
            if (RoutedTo.FirstOrDefault(x => x.Holds(archetype, b)) is { } route) counts[route]++;
            else if (!b.Contains(floorPhrase, StringComparison.Ordinal)) unrouted.Add(b);
        }
        var list = RoutedTo.Select(r => (R: r, N: counts[r])).ToList();
        return new GateVerdict(floor, unrouted, list, list.Where(x => x.N > x.R.Ceiling).Select(x => $"{x.R.Owner} {x.R.Class} {x.N} > {x.R.Ceiling}").ToList());
    }

    /// <summary>
    /// GATE 1'S VERDICT CAN FAIL (review rv-S2.W2 finding 2): fed every routed class at exactly its ceiling it is green;
    /// one more notice of a routed class (a tent wall on over.panels) is red by the ceiling; a notice of a routed PHRASE on
    /// an archetype its class was never measured on (a crash on rigid.greave.X, as empty as the re-run's "CRASH
    /// ArgumentException: ") is red as unrouted; and one AR3-8 floor notice is red.
    /// </summary>
    [Fact]
    public void GateOnesVerdictIsRedOnANewNoticeOfARoutedClassElsewhereOrAboveItsCeiling()
    {
        var atCeiling = RoutedTo.SelectMany(r => Enumerable.Range(0, r.Ceiling)
                                                           .Select(i => $"{r.Archetypes[i % r.Archetypes.Length]}: heavy T{1 + i % 4} x#{i}: {r.Phrases[i % r.Phrases.Length]}"))
                                .ToList();
        Assert.True(Verdict(atCeiling).Green);
        var cases = new (string Name, string Extra)[]
        {
            ("above its ceiling", "over.panels: heavy T1 x#extra: side 3's tent wall a misses the body along its own line"),
            ("a routed phrase elsewhere", "rigid.greave.X: heavy T1 rigid.greave.R: CRASH ArgumentException: "),
            ("the AR3-8 floor", "trim.belt: heavy T1 trim.belt: built at two LOD0 cells"),
        };
        foreach (var (name, extra) in cases)
        {
            var v = Verdict(atCeiling.Append(extra).ToList());
            _out.WriteLine($"[w2arch] verdict mutation ({name}): floor {v.Floor}, unrouted {v.Unrouted.Count}, above ceiling {v.Over.Count} => {(v.Green ? "GREEN" : "RED")}");
            Assert.False(v.Green, name);
        }
    }

    // ---- fixtures over the shipped layer table -----------------------------------------------------------------------

    /// <summary>The shipped gear-layers.json with <paramref name="edit"/> applied to its parsed tree (a fixture asset added,
    /// a kinds row changed), as the text a bench catalog loads.</summary>
    private static string Layers(Action<JsonObject> edit)
    {
        var root = (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(Env.Root, "Definitions.JSON", GearLayersConfig.LayersFile)))!;
        edit(root);
        return root.ToJsonString();
    }

    /// <summary>A one-outfit chestplate heavy fixture wearing <paramref name="assets"/> (each with its wear keys).</summary>
    private static string ChestOutfit(params (string Asset, string Keys)[] assets)
    {
        var wear = new JsonArray();
        foreach (var (asset, keys) in assets)
        {
            var e = (JsonObject)JsonNode.Parse(keys)!;
            e["asset"] = asset;
            wear.Add(e);
        }
        return new JsonObject
        {
            ["metadata"] = new JsonObject { ["fixture"] = "row W2's fixture chest" },
            ["outfits"] = new JsonObject { ["chestplate"] = new JsonObject { ["heavy"] = new JsonObject { ["baseMaterial"] = "item", ["idiom"] = "plate", ["wear"] = wear } } },
        }.ToJsonString();
    }

    /// <summary>The layers of a fixture chest at a tier, built on Planoman: each instance with its bench build.</summary>
    private static List<(LayerInstance Inst, LayeredBench.Built Built)> BuildChest(GearLayersCatalog c, int tier = 1)
    {
        var o = LayeredBench.Compose(c, "chestplate", "heavy", tier);
        Assert.True(o.Notices.Count == 0, string.Join("\n", o.Notices));
        var look = GearLayers.Resolve([o], c.Config);
        return look.Layers.Select(l => (l, LayeredBench.Build(look, l, c))).ToList();
    }

    /// <summary>The body length (plan) of a loft part on the bench's Planoman: what one canonical s of it measures.</summary>
    private static double LengthOf(string part)
    {
        var kit = PeopleShipped.Kit.Value;
        var geo = LayerGeometry.Base(kit, LayeredBench.Body.Race, LayeredBench.Body.Build, LayeredBench.Body.Head);
        return geo.LoftSpline(geo.Loft(part)).Length;
    }

    /// <summary>The (s0, s1) span of every shell form a built asset's pieces hold on <paramref name="part"/>.</summary>
    private static List<(double S0, double S1)> Spans(LayeredBench.Built b, string part)
        => b.Forms.Pieces.SelectMany(p => p.Forms).Where(f => f.Kind == KitFormKind.Shell && f.Base == part).Select(f => (f.S0, f.S1)).ToList();

    // ---- gate 2: the do over the traps -------------------------------------------------------------------------------

    /// <summary>
    /// GATE 2: a do that covers the traps draws ONE CONTINUOUS PLATE or gives a notice, never a silent skip. Two fixture
    /// dos (rigid patches) over the shipped table: one whose torso cover runs to the neck (part:torso:0.00-1.00) plus
    /// traps.*, which PieceBuilder shells with the traps as one plate (D110: both companion shells are in its recipe, and
    /// there is no notice); one that stops at the chest's top (chest, back.upper) plus traps.*, which reaches neither
    /// trapezius root, so the traps cannot be one plate with it: one notice per trapezius, naming it, and no traps shell.
    /// The mutation that shows the gate can fail: the old silent skip (LayerBuilder's `continue` with no notice) leaves the
    /// short do with neither a traps shell nor a notice, red at the last assert.
    /// </summary>
    [Fact]
    public void ADoThatCoversTheTrapsIsOnePlateOrANotice()
    {
        var layers = Layers(root =>
        {
            var assets = (JsonObject)root["assets"]!;
            assets["rigid.do.whole"] = JsonNode.Parse("""{ "kind": "patch", "stratum": "rigid", "material": "item", "delta": 0.012, "cover": ["part:torso:0.00-1.00", "traps.*"] }""");
            assets["rigid.do.short"] = JsonNode.Parse("""{ "kind": "patch", "stratum": "rigid", "material": "item", "delta": 0.012, "cover": ["chest", "back.upper", "traps.*"] }""");
        });
        var kit = PeopleShipped.Kit.Value;
        var geo = LayerGeometry.Base(kit, LayeredBench.Body.Race, LayeredBench.Body.Build, LayeredBench.Body.Head);
        _out.WriteLine($"[w2do] traps.R root on the torso at body s {geo.RootSOn("torso", "traps.R"):0.000}; traps.L {geo.RootSOn("torso", "traps.L"):0.000}");
        foreach (var (asset, oneplate) in new[] { ("rigid.do.whole", true), ("rigid.do.short", false) })
        {
            var c = LayeredBench.Catalog(new Dictionary<string, string> { ["w2do"] = ChestOutfit((asset, "{}")) }, layers: layers);
            var (inst, b) = BuildChest(c).Single();
            var parts = b.Pieces.SelectMany(p => p.Recipe.Parts.Select(x => x.Id)).ToList();
            var traps = parts.Where(id => id.Contains(".with.traps.", StringComparison.Ordinal)).ToList();
            var said = b.Notices.Where(n => n.Contains("companion", StringComparison.Ordinal)).ToList();
            _out.WriteLine($"[w2do] {asset}: torso spans {string.Join(" ", Spans(b, "torso").Select(s => $"{s.S0:0.###}-{s.S1:0.###}"))}; traps shells {traps.Count} ({string.Join(", ", traps)}); companion notices {said.Count}");
            foreach (var n in b.Notices) _out.WriteLine($"[w2do]   {n}");
            if (oneplate)
            {
                Assert.Equal(2, traps.Count);
                Assert.Empty(b.Notices);
            }
            else
            {
                Assert.Empty(traps);
                Assert.Contains(said, n => n.Contains("'traps.R'", StringComparison.Ordinal));
                Assert.Contains(said, n => n.Contains("'traps.L'", StringComparison.Ordinal));
            }
        }
    }

    /// <summary>LayerBuilder's companion reach is PieceBuilder's own number (both private; one rule in two files).</summary>
    [Fact]
    public void TheCompanionReachIsPieceBuildersOwn()
    {
        var pb = ConstOf(typeof(PieceBuilder), "CompanionReach");
        var lb = ConstOf(typeof(LayerBuilder), "CompanionReach");
        _out.WriteLine($"[w2do] CompanionReach: PieceBuilder {pb}, LayerBuilder {lb}");
        Assert.Equal(pb, lb);
    }

    /// <summary>A private constant of <paramref name="t"/> or of one of its nested types, by name (the companion reach is
    /// private in both builders).</summary>
    private static double ConstOf(Type t, string name)
    {
        foreach (var ty in new[] { t }.Concat(t.GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public)))
            if (ty.GetField(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static) is { } f)
                return (double)f.GetRawConstantValue()!;
        throw new InvalidOperationException($"{t.Name}.{name} is gone");
    }

    /// <summary>
    /// THE COMPANION RULE AT ITS BOUNDARY (review rv-S2.W2 finding 8): LayerBuilder's verdict on a companion (CompanionShelledWith)
    /// re-states PieceBuilder's D110 predicate, so the two are held equal where they could part: a do whose torso cover
    /// ends just INSIDE the reach of the trapezius roots (body s root - 0.045) and one just OUTSIDE it (root - 0.055), each
    /// plus traps.*. Inside, PieceBuilder shells both trapezii with the torso and LayerBuilder says nothing; outside, PieceBuilder
    /// shells neither and LayerBuilder says so once per trapezius. At both, "LayerBuilder is silent" equals "PieceBuilder
    /// shells the companion". The mutation that shows it can fail: LayerBuilder.CompanionReach at 0.04 (the inside do then
    /// gets two notices while PieceBuilder still shells both).
    /// </summary>
    [Fact]
    public void ACompanionJustInsideOrOutsideTheReachIsLayerBuildersAndPieceBuildersOneVerdict()
    {
        var kit = PeopleShipped.Kit.Value;
        var body = LayeredBench.Body;
        var geo = LayerGeometry.Base(kit, body.Race, body.Build, body.Head);
        var canon = LayerGeometry.Canon(kit, body.Race, body.Build, body.Head);
        var root = Math.Min(geo.RootSOn("torso", "traps.R"), geo.RootSOn("torso", "traps.L"));
        // The canonical torso s whose body s is the wanted end (LayerGeometry.BodyS is monotone in s): bisection, 60 halvings.
        double CanonOf(double bodyS)
        {
            double lo = 0, hi = 1;
            for (var i = 0; i < 60; i++)
            {
                var mid = (lo + hi) / 2;
                if (LayerGeometry.BodyS(canon, "torso", mid) < bodyS) lo = mid; else hi = mid;
            }
            return (lo + hi) / 2;
        }
        var reach = ConstOf(typeof(PieceBuilder), "CompanionReach");
        foreach (var (name, end, inside) in new[] { ("inside", root - reach + 0.005, true), ("outside", root - reach - 0.005, false) })
        {
            var s1 = CanonOf(end);
            var asset = $"rigid.do.{name}";
            var layers = Layers(r => ((JsonObject)r["assets"]!)[asset] = JsonNode.Parse(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $$"""{ "kind": "patch", "stratum": "rigid", "material": "item", "delta": 0.012, "cover": ["part:torso:0.00-{{s1:0.000000}}", "traps.*"] }""")));
            var c = LayeredBench.Catalog(new Dictionary<string, string> { ["w2reach"] = ChestOutfit((asset, "{}")) }, layers: layers);
            var (_, b) = BuildChest(c).Single();
            var traps = b.Pieces.SelectMany(p => p.Recipe.Parts.Select(x => x.Id)).Count(id => id.Contains(".with.traps.", StringComparison.Ordinal));
            var said = b.Notices.Count(n => n.Contains("companion", StringComparison.Ordinal) && n.Contains("'traps.", StringComparison.Ordinal));
            _out.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"[w2reach] {name}: torso cover to canonical s {s1:0.000000} = body s {LayerGeometry.BodyS(canon, "torso", s1):0.0000} (roots at {root:0.0000}, reach {reach}); PieceBuilder companion shells {traps}; LayerBuilder companion notices {said}"));
            Assert.Equal(said == 0, traps == 2);
            Assert.Equal(inside ? 2 : 0, traps);
            Assert.Equal(inside ? 0 : 2, said);
        }
    }

    /// <summary>The gear-scale ratio band (row W0's rivet pattern, fixed before measuring): within 1%.</summary>
    private const double GearTolerance = 0.01;

    /// <summary>
    /// THE RIBBON SIZES ARE RELATIVE (review rv-S2.W2 finding 4): on a Nerrus (gear scale 1.1, humanoid-kit.json) the toy
    /// flank strap's width and thickness and a drape's width (over.stole, hung from the belt) are Planoman's times the Nerrus
    /// gear scale, within 1%, at T1-T4; the drape's thickness is a stack term (layering.deltaMin), the same on both. Read off
    /// the built ribbon form's profile (its half thickness and half width). The defect it catches: a strap sized at gear scale
    /// 1 on every people, which leaves a Nerrus's straps 1/1.1 of its rivets and edge kits (row W0). The mutation that shows
    /// it can fail: the gear multiply removed in LayerBuilder.Strap.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void ANerrusStrapAndDrapeArePlanomansTimesItsGearScale(int tier)
    {
        const string nerrus = "nerrus";
        var kit = PeopleShipped.Kit.Value;
        var want = LayeredMeshing.GearScaleOf(kit.Catalog, nerrus) / LayeredMeshing.GearScaleOf(kit.Catalog, KitCatalog.Planoman);
        Assert.Equal(1.1, want, 6);
        var outfit = ChestOutfit(("trim.belt", """{ "s": 0.1 }"""), ("trim.strap.X", """{ "seats": ["seam.side.X"] }"""), ("over.stole", "{}"));
        var c = LayeredBench.Catalog(new Dictionary<string, string> { ["w2ribbon"] = outfit });
        Dictionary<string, (double HalfThick, double HalfWidth)> Ribbons(string race)
        {
            var head = race == KitCatalog.Planoman ? LayeredBench.Body.Head : RaceTree.HeadsOf(kit.Catalog, race)[0];
            var look = GearLayers.Resolve([LayeredBench.Compose(c, "chestplate", "heavy", tier, "iron", race)], c.Config);
            var got = new Dictionary<string, (double, double)>(StringComparer.Ordinal);
            foreach (var inst in look.Layers.Where(l => l.Kind is "strap" or "drape"))
            {
                var a = LayeredMeshing.BuildAsset(inst, LayeredBench.Placement(look, inst, c.Config), new LayerBody(race, "standard", head), kit, c, LayeredBench.Details.Value);
                foreach (var n in a.Forms.Notices) _out.WriteLine($"[w2ribbon] {race} T{tier} {inst.PieceId}: {n}");
                var form = a.Forms.Pieces.SelectMany(p => p.Forms).FirstOrDefault(f => f.Id == $"{inst.PieceId}.{inst.Kind}");
                if (form?.Json["prof"] is JsonArray { Count: > 0 } prof && prof[0] is JsonArray k)
                    got[inst.PieceId] = (k[1]!.GetValue<double>(), k[2]!.GetValue<double>());
            }
            return got;
        }
        var plano = Ribbons(KitCatalog.Planoman);
        var ner = Ribbons(nerrus);
        Assert.Contains(plano.Keys, k => k.Contains("trim.strap", StringComparison.Ordinal));
        Assert.Contains(plano.Keys, k => k.Contains("over.stole", StringComparison.Ordinal));
        var deltaMin = c.Config.Layering.DeltaMin;
        foreach (var (id, p) in plano.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            Assert.True(ner.TryGetValue(id, out var n), $"{id} is built on Planoman but not on the Nerrus");
            var isDrape = id.Contains("over.stole", StringComparison.Ordinal);
            var wr = n.HalfWidth / p.HalfWidth;
            var tr = n.HalfThick / p.HalfThick;
            _out.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"[w2ribbon] T{tier} {id}: width {2 * p.HalfWidth:0.00000} -> {2 * n.HalfWidth:0.00000} (x{wr:0.0000}); thick {2 * p.HalfThick:0.00000} -> {2 * n.HalfThick:0.00000} (x{tr:0.0000}); want width x{want:0.0000}{(isDrape ? $", thick layering.deltaMin {deltaMin:0.00000}" : $", thick x{want:0.0000}")}"));
            Assert.True(Math.Abs(wr / want - 1) <= GearTolerance, $"{id}: width ratio {wr:0.0000}, want {want:0.0000}");
            if (isDrape)
            {
                Assert.Equal(deltaMin, 2 * p.HalfThick, 5);
                Assert.Equal(deltaMin, 2 * n.HalfThick, 5);
            }
            else Assert.True(Math.Abs(tr / want - 1) <= GearTolerance, $"{id}: thickness ratio {tr:0.0000}, want {want:0.0000}");
        }
    }

    // ---- gates 3 and 4: bands at their rows' width ---------------------------------------------------------------------

    /// <summary>
    /// GATE 3: a band 0.004 plan wide (w = 0.004 over the torso's length, at s 0.5) builds at 0.004: its shell's span is
    /// w (to the six decimals the forms carry), so its plan width is 0.004 within 1e-5, and it raises no notice. Before
    /// row W2 the two-cell floor built it at 0.044 with AR3-8's notice; restoring the floor turns this red.
    /// </summary>
    [Fact]
    public void AFourThousandthBandBuildsWithNoFloor()
    {
        var length = LengthOf("torso");
        var w = 0.004 / length;
        var layers = Layers(root =>
            ((JsonObject)root["assets"]!)["trim.thin"] = JsonNode.Parse(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $$"""{ "kind": "band", "stratum": "trim", "part": "torso", "s": 0.5, "w": {{w:R}}, "d": 0.004 }""")));
        var c = LayeredBench.Catalog(new Dictionary<string, string> { ["w2thin"] = ChestOutfit(("trim.thin", "{}")) }, layers: layers);
        var (inst, b) = BuildChest(c).Single();
        var spans = Spans(b, "torso");
        foreach (var n in b.Notices) _out.WriteLine($"[w2band]   {n}");
        Assert.Single(spans);
        var plan = (spans[0].S1 - spans[0].S0) * length;
        _out.WriteLine($"[w2band] trim.thin: torso length {length:0.0000}, w {w:0.000000} of s; built span {spans[0].S0:0.000000}-{spans[0].S1:0.000000} = {plan:0.00000} plan (want 0.00400 within 1e-5); notices {b.Notices.Count}");
        Assert.True(Math.Abs(plan - 0.004) <= 1e-5, $"the 0.004 band is built {plan:0.00000} wide");
        Assert.Empty(b.Notices);
    }

    /// <summary>
    /// GATE 4: on the toy heavy figure at T1-T4 the belt (trim.belt, w 0.04 of the torso's s) and the neck band (trim.band,
    /// w 0.2 of the neck's s, from step 2) build at their rows' width: each shell's span is the row's w, its plan width
    /// w times its part's length on Planoman (printed), and no notice says "under two LOD0 cells" (request AR3-8: 0).
    /// </summary>
    [Fact]
    public void TheBeltAndTheNeckBandBuildAtTheirRowsPlanWidth()
    {
        var c = LayeredBench.Toy;
        var floor = 0;
        var checkedBands = 0;
        for (var tier = 1; tier <= 4; tier++)
        {
            var look = LayeredBench.HeavyLook(tier);
            foreach (var inst in look.Layers.Where(l => l.AssetId is "trim.belt" or "trim.band"))
            {
                var b = LayeredBench.Build(look, inst, c);
                var part = inst.Cover[0].Part;
                var w = inst.Cover[0].S1 - inst.Cover[0].S0;
                var spans = Spans(b, part);
                var length = LengthOf(part);
                var said = b.Notices.Count(n => n.Contains("two LOD0 cells", StringComparison.Ordinal));
                floor += said;
                _out.WriteLine($"[w2band] T{tier} {inst.PieceId} on {part}: row w {w:0.0000} of s = {w * length:0.0000} plan; built {string.Join(" ", spans.Select(s => $"{s.S0:0.0000}-{s.S1:0.0000} = {(s.S1 - s.S0) * length:0.0000} plan"))}; floor notices {said}");
                Assert.Single(spans);
                Assert.True(Math.Abs(spans[0].S1 - spans[0].S0 - w) <= 2e-6, $"{inst.PieceId}: built span {spans[0].S1 - spans[0].S0:0.000000}, row w {w:0.000000}");
                checkedBands++;
            }
        }
        _out.WriteLine($"[w2band] bands checked {checkedBands}; \"built at two cells\" notices {floor} (AR3-8: want 0)");
        Assert.True(checkedBands >= 7, $"only {checkedBands} belt and band builds were read");
        Assert.Equal(0, floor);
    }

    /// <summary>
    /// GATE 4, ON THE DRAWN SURFACE: with the floor gone the formed (lattice) belt at 0.0138 plan is thinner than a LOD0
    /// cell, so the lattice holds it at no level coarser than LOD-H; its VISIBLE surface is the conformal emitter's
    /// (LookAssembler.Conformal, row W1), which cuts the base body's own mesh exactly. On the toy heavy chest and legs on
    /// Planoman at LOD0-LOD2, LOD-H and LOD-V, the drawn belt is PRESENT at every level (triangles above 0: a detail changes
    /// its form by distance, never its presence): asserted.
    /// <para>THE HEIGHT CLAUSE, MEASURED OUT OF ITS BAND (reported, not asserted; the band stays as fixed, review2 N-S2-11
    /// (3)). Fixed before measuring: the vertical extent of the drawn belt in [0.010, 0.022] at every level. Measured
    /// (S2.W2 1/logs/belt.log, again in S2.W2-fix after the colour fallback): L0 0.0225, L1 0.0230, L2 0.0156, Lh 0.0387,
    /// Lv 0.0467, so four levels lie outside it. The first pass read it as the torso's sections being tilted across the
    /// hips; the review (rv-S2.W2 finding 3) showed that cannot be, since a tilt would give one height at every level while
    /// this one rises with the mesh's resolution.</para>
    /// <para>WHAT THE HEIGHT IS (S2.W2-fix's diagnostics, added after that measurement; they move no threshold). The face's
    /// canonical s spans 0.0800-0.1200 = 0.0138 plan at every level, and its BASE points (each face vertex less its push,
    /// P - Offset x T) stand 0.0137-0.0140 high at every level: the band's own width, exactly. The base body's vertices
    /// over that span are few and flat (L0 32 of them, 0.0078 high; Lv 462, 0.0135). The rest of the height is the PUSH:
    /// the belt stands on the stack beneath it (t 0.042-0.054 plan: arming, hauberk and cuirass), pushed out along the offset
    /// direction, and the vertical part of that push spreads 0.0029 at L2, 0.0084 at L0, 0.0238 at LOD-H and 0.0388 at LOD-V.
    /// That is the offset of a thick stack over the hips' curvature, which the finer levels resolve in their normals. It is
    /// the emitter's offset field (W1's ConformalMesh.Offset, W10's crease handling), not the band's width; the capture
    /// beside it (S2.W2-fix 1/cap/strips) shows how it reads.</para>
    /// <para>THE COLOUR CLAUSE (asserted; fixed before measuring, S2.W2-fix): no drawn belt vertex is uncoloured at any level.
    /// The emitter bakes colour from the formed piece's nearest vertex, and the formed belt at its row's width meshes no
    /// vertex at LOD0-LOD2 (read through LOD0 at LOD-V), so before request W2-1 item 4 every drawn vertex there took none
    /// (L0 2911, L1 1344, L2 336, Lv 17258); LookAssembler.Share now reads the nearest finer formed level that holds one.</para>
    /// </summary>
    /// <summary>The toy belt's canonical span on the torso (gear-outfits-toy.json s 0.1, the row's w 0.04).</summary>
    private const double BeltS0 = 0.08, BeltS1 = 0.12;

    [Fact]
    public void TheBeltDrawsOnTheConformalSurfaceAtItsRowsWidthAtEveryLevel()
    {
        var s = ConformalLayerTests.Setup.Create(new ParallelOptions { MaxDegreeOfParallelism = 4 });
        var b = s.BuildAll(KitCatalog.Planoman, [("chestplate", "heavy"), ("leggings", "heavy")]);
        var belts = b.Conformal.Where(m => m.Piece.PieceId.Contains("trim.belt", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(belts);
        Assert.All(belts, m => Assert.NotNull(m.Layered?.Conformal));
        var bad = new List<string>();
        foreach (var li in b.Levels)
        {
            var letter = PeopleMesh.LevelLetters[li];
            int tris = 0, verts = 0, blank = 0;
            float lo = float.MaxValue, hi = float.MinValue;
            var unit = belts[0].Recipe.Unit;
            foreach (var m in belts)
            {
                var a = m.LevelArrays(li);
                tris += a.IndicesCcw.Length / 3;
                verts += a.Positions.Length;
                foreach (var p in a.Positions) { lo = Math.Min(lo, p.Y / unit); hi = Math.Max(hi, p.Y / unit); }
                blank += a.Colors.Count(c => c.A == 0 && c.R == 0 && c.G == 0 && c.B == 0);
            }
            var height = verts > 0 ? hi - lo : 0;
            _out.WriteLine($"[w2belt] L{letter}: drawn belt {tris} triangles, {verts} vertices, height {height:0.0000} plan (gate [0.010, 0.022], reported); uncoloured vertices {blank} (gate 0)");
            // Diagnostic (added after the height gate was measured; it moves no threshold): the emitter's own surface of the
            // belt at this level, its FACE vertices (before RimStart) by host part, and the canonical s span of those it
            // reads on the torso, as plan (span x the torso's length): the band's width along its part, which a vertical
            // extent mixes with the tilt of a torso section and with any face vertex on another host.
            if (belts[0].Layered!.Conformal!.Surfaces.ElementAtOrDefault(li) is { } cm)
            {
                var hosts = Enumerable.Range(0, cm.RimStart).GroupBy(v => cm.Host[v]).OrderBy(g => g.Key, StringComparer.Ordinal)
                                      .Select(g => $"{g.Key} {g.Count()}");
                var ss = Enumerable.Range(0, cm.RimStart).Where(v => cm.Host[v] == "torso")
                                   .SelectMany(v => cm.Readings[v].Where(r => r.Part == "torso").Select(r => r.S)).ToList();
                var span = ss.Count > 0 ? (ss.Max() - ss.Min()) * LengthOf("torso") : 0;
                var faceY = Enumerable.Range(0, cm.RimStart).Select(v => cm.P[v].Y).DefaultIfEmpty(0).ToList();
                var rimY = Enumerable.Range(cm.RimStart, cm.P.Length - cm.RimStart).Select(v => cm.P[v].Y).DefaultIfEmpty(0).ToList();
                // The face's BASE points (each face vertex less its offset, P - Offset x T: the base facet point it was
                // pushed out from) and the vertical part of that push, so the face's height splits into the base span it
                // stands on and what the stack beneath (its t) adds where the surface's normal tilts (S2.W2-fix, finding 3).
                var faceBaseY = Enumerable.Range(0, cm.RimStart).Select(v => (cm.P[v] - cm.Offset[v] * cm.T[v]).Y).DefaultIfEmpty(0).ToList();
                var pushY = Enumerable.Range(0, cm.RimStart).Select(v => (cm.Offset[v] * cm.T[v]).Y).DefaultIfEmpty(0).ToList();
                var tFace = Enumerable.Range(0, cm.RimStart).Select(v => (double)cm.T[v]).DefaultIfEmpty(0).ToList();
                _out.WriteLine($"[w2belt]   L{letter} face split: base points height {faceBaseY.Max() - faceBaseY.Min():0.0000}; t {tFace.Min():0.0000}-{tFace.Max():0.0000}; vertical part of the push {pushY.Min():0.0000} to {pushY.Max():0.0000} (spread {pushY.Max() - pushY.Min():0.0000})");
                _out.WriteLine($"[w2belt]   L{letter} diagnostic: face vertices by host {string.Join(", ", hosts)}; torso face s {(ss.Count > 0 ? $"{ss.Min():0.0000}-{ss.Max():0.0000}" : "-")} = {span:0.0000} plan along the torso (the row: 0.0800-0.1200 = 0.0138); face height {faceY.Max() - faceY.Min():0.0000}, face and rim height {Math.Max(faceY.Max(), rimY.Max()) - Math.Min(faceY.Min(), rimY.Min()):0.0000}");
            }
            // The base body beside it (finding 3): its vertices read on the torso over the band's canonical s span, by the
            // emitter's own reading rule, in plan units as the belt's height is.
            var topo = b.Base.TopologyOf(letter)!;
            var cb = ConformalBase.Read(s.Kit, new LayerBody(b.Look.Race, b.Look.Build, b.Look.Head), b.Look.Layered!, b.Base.LevelRecipe(li),
                                        b.Base.LevelArrays(li), topo.VertexPart, topo.VertexSecond, topo.MassVertexCount, s.Cfg, s.Par);
            bool InBand(ConformalBase.Reading r) => r.Part == "torso" && r.S >= BeltS0 && r.S <= BeltS1;
            var anyY = Enumerable.Range(0, cb.P.Length).Where(v => cb.Readings[v].Any(InBand)).Select(v => cb.P[v].Y).ToList();
            var firstY = Enumerable.Range(0, cb.P.Length).Where(v => cb.Readings[v].Length > 0 && InBand(cb.Readings[v][0])).Select(v => cb.P[v].Y).ToList();
            static string Extent(List<float> ys) => ys.Count == 0 ? "- (0 vertices)" : $"{ys.Max() - ys.Min():0.0000} ({ys.Count} vertices, y {ys.Min():0.0000}-{ys.Max():0.0000})";
            _out.WriteLine($"[w2belt]   L{letter} base body over torso s {BeltS0:0.00}-{BeltS1:0.00}: any torso reading {Extent(anyY)}; first reading the torso {Extent(firstY)}; drawn belt height {height:0.0000}");
            if (tris == 0) bad.Add($"L{letter}: the drawn belt has no triangle");
            if (blank > 0) bad.Add($"L{letter}: {blank} of the drawn belt's {verts} vertices take no colour");
            if (verts > 0 && (height < 0.010 || height > 0.022)) _out.WriteLine($"[w2belt]   L{letter} height clause: OUT OF BAND ({height:0.0000}; reported for the review, see the summary)");
        }
        foreach (var n in b.Notices.Where(n => n.Contains("trim.belt", StringComparison.Ordinal))) _out.WriteLine($"[w2belt]   {n}");
        Assert.True(bad.Count == 0, string.Join("; ", bad));
    }

    /// <summary>
    /// GATE 4, THE NECK BAND ON THE DRAWN SURFACE (S2.W2-fix; fixed before measuring): the toy heavy chest's neck band (T2 and
    /// up, gear-outfits-toy.json `trim.band` on the neck, w 0.2) is drawn by the conformal emitter at LOD0-LOD2, LOD-H and
    /// LOD-V with triangles above 0 at every level, either from that level's own cut or, where the base level holds no
    /// triangle in its coverage, from the nearest finer level (LookAssembler.ConformalPieces, request AR3-5). Why: the
    /// layered probe, once it drew the conformal surface (request W2-1 item 1), printed "chestplate.heavy.trim.band: no
    /// triangle of the base level lies in its coverage" with no "drawn from" line beside it, and a detail changes its form
    /// by distance, never its presence. Printed per level: the emitter's own surface triangles and the drawn triangles.
    /// </summary>
    [Fact]
    public void TheNeckBandDrawsAtEveryLevel()
    {
        var s = ConformalLayerTests.Setup.Create(new ParallelOptions { MaxDegreeOfParallelism = 4 });
        // Setup.BuildAll at T2 (its look is T1, which wears no neck band): the same steps, with the tier the band needs.
        var look = s.Look(KitCatalog.Planoman, [("chestplate", "heavy")], tier: 2);
        var bm = s.Asm.MeshBase(s.Kit, look.Race, look.Build, look.Head);
        var h = LevelVariant.For(GearGrammar.DetailLevel.LodH, s.Details.Levels);
        var v = LevelVariant.For(GearGrammar.DetailLevel.LodV, s.Details.Levels);
        s.Asm.MeshLevel(bm, "h", s.Kit.BaseRecipe(look.Race, look.Build, look.Head, h));
        s.Asm.MeshLevel(bm, "v", s.Kit.BaseRecipe(look.Race, look.Build, look.Head, v));
        var notices = new List<string>();
        var meshes = LayeredMeshing.MeshesOf(look, s.Asm, s.Builder, s.Kit, s.Layers, s.Details, h, notices, out _);
        var drawn = s.Asm.Conformal(look, bm, meshes, s.Kit, s.Layers, notices);
        var bands = drawn.Where(m => m.Piece.PieceId.EndsWith("trim.band", StringComparison.Ordinal) && m.Layered?.Conformal is not null).ToList();
        Assert.NotEmpty(bands);
        var bad = new List<string>();
        foreach (var li in new[] { 0, 1, 2, 3, 4 })
        {
            var letter = PeopleMesh.LevelLetters[li];
            var own = bands.Sum(m => m.Layered!.Conformal!.Surfaces.ElementAtOrDefault(li) is { } cm ? cm.Tris.Length / 3 : 0);
            var tris = bands.Sum(m => m.LevelArrays(li).IndicesCcw.Length / 3);
            _out.WriteLine($"[w2neck] L{letter}: the emitter's own surface {own} triangles; drawn {tris} triangles (gate: above 0)");
            if (tris == 0) bad.Add($"L{letter}: the drawn neck band has no triangle");
        }
        foreach (var n in notices.Where(n => n.Contains("trim.band", StringComparison.Ordinal) && !n.Contains("#edge", StringComparison.Ordinal)))
            _out.WriteLine($"[w2neck]   {n}");
        Assert.True(bad.Count == 0, string.Join("; ", bad));
    }

    // ---- gate 5: kind rows over four paths ---------------------------------------------------------------------------

    /// <summary>GATE 5a: every one of the ten kind words (row W3 added paint, review2 N-S2-20) has a kinds row naming one of the four paths and a seat of that
    /// path (the table is printed). A row with no path is gate 5b's mutation.</summary>
    [Fact]
    public void EveryKindRowNamesAPathAndASeat()
    {
        var cfg = LayeredBench.Toy.Config;
        foreach (var kind in GearGrammar.LayerKinds)
        {
            var route = LayerBuilder.RouteOf(kind, cfg, out var miss);
            _out.WriteLine($"[w2kind] {kind}: {(route is { } r ? $"{r.Path}/{r.Seat}" : "MISS " + miss)}");
            Assert.True(route is not null, miss);
        }
        Assert.Equal(10, GearGrammar.LayerKinds.Count());
    }

    /// <summary>
    /// GATE 5b: a kinds row that names no path (kinds.band with its path deleted) is loud and builds nothing: the toy belt
    /// then gives one notice naming kinds.band.path and no piece, never a band chosen by its kind word. And a row naming
    /// a seat its path does not have (kinds.strap.seat "span"), or a ribbon row naming no size source (kinds.strap.size
    /// removed), is loud the same way.
    /// </summary>
    [Fact]
    public void AKindRowWithNoPathIsLoudNeverASilentBuild()
    {
        foreach (var (kind, edit, word) in new (string, Action<JsonObject>, string)[]
                 {
                     ("band", row => row.Remove("path"), "kinds.band.path"),
                     ("strap", row => row["seat"] = "span", "kinds.strap.seat"),
                     // A ribbon row with no size source (S2.W2-fix, review finding 6): never a size chosen by the word.
                     ("strap", row => row.Remove("size"), "kinds.strap.size"),
                 })
        {
            var layers = Layers(root => edit((JsonObject)root["kinds"]![kind]!));
            var c = LayeredBench.Catalog(new Dictionary<string, string> { ["toy"] = File.ReadAllText(LayeredBench.ToyOutfits) }, layers: layers);
            var look = GearLayers.Resolve(new[] { "chestplate" }.Select(s => LayeredBench.Compose(c, s, "heavy", 2)), c.Config);
            var inst = look.Layers.First(l => l.Kind == kind);
            var b = LayeredBench.Build(look, inst, c);
            foreach (var n in b.Notices) _out.WriteLine($"[w2kind] {kind} mutated: {n}");
            Assert.Contains(b.Notices, n => n.Contains(word, StringComparison.Ordinal));
            Assert.Empty(b.Forms.Pieces);
        }
    }

    // ---- the toy sentences -------------------------------------------------------------------------------------------

    /// <summary>
    /// The toy outfits' armor-dump sentences (ArmorSentence.Sentence) on Planoman at T1-T4, the heavy figure's five slots
    /// and the robes chest and hood, written to <c>$W2_SENTENCES</c> when it is set (the row's "every moved line of the toy
    /// sentences is listed": the file is written before and after the row and diffed outside the suite). Skipped silently
    /// is never the case: with the variable unset it still composes every sentence and asserts each is non-empty.
    /// </summary>
    [Fact]
    public void TheToySentencesPrint()
    {
        var c = LayeredBench.Toy;
        var lines = new List<string>();
        for (var tier = 1; tier <= 4; tier++)
        {
            var heavy = new[] { "chestplate", "helmet", "gauntlets", "leggings", "boots" }.Select(s => LayeredBench.Compose(c, s, "heavy", tier)).ToList();
            var robes = new[] { "chestplate", "helmet" }.Select(s => LayeredBench.Compose(c, s, "robes", tier, "cloth")).ToList();
            foreach (var set in new[] { heavy, robes })
            {
                var look = GearLayers.Resolve(set, c.Config);
                foreach (var o in set)
                {
                    var text = ArmorSentence.Sentence(o, look, c.Config, LayeredBench.Details.Value, LayeredBench.Body.Build);
                    Assert.False(string.IsNullOrWhiteSpace(text));
                    lines.Add(text);
                }
            }
        }
        _out.WriteLine($"[w2sent] {lines.Count} sentences, {lines.Sum(l => l.Split('\n').Length)} lines");
        if (Environment.GetEnvironmentVariable("W2_SENTENCES") is { Length: > 0 } path)
            File.WriteAllText(path, string.Join("\n", lines) + "\n");
    }
}
