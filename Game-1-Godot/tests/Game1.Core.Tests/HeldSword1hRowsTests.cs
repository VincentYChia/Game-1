using System.Globalization;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Core.Looks.Modifiers;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// H6 (review4/PLAN.md row H6, "sword_1h rows in the method's style", as amended by review5/PLAN_DELTA.md sections 2-3):
/// the sword_1h rows of weapon-parts-bladed.json judged on the composer by TEXT GATES whose thresholds were fixed before
/// anything was measured (checkpoints/people/S2.H6/PROGRESS.md, G1-G6). The rows are content-neutral system config: every
/// look is reached from an item's own fields (its class word, tier, tags and recipe material) through the class row, never
/// from an item id. The builder's half (every level builds, nothing floats, the area ratio, the crossed wrap) is
/// <c>Game1.Visual.Tests.HeldSword1hBuildTests</c>.
/// <list type="bullet">
/// <item><see cref="EverySword1hCompositionComposesWithNoNotice"/> (G1): every form, tier, grip span, trait set, style
///   and muted state, without the held stack and with it, and the T4 signature's second candidate;</item>
/// <item><see cref="NoSword1hGuardOrEndCapIsACapsule"/> (G2): the capsule lint, green on the shipped rows, red on the
///   pre-H6 guard restored as a fixture;</item>
/// <item><see cref="TheT2ToT4GuardsAreContinuousTaperedSweptLoftsWithTerminals"/> (G3);</item>
/// <item><see cref="EverySword1hSlabTakesTheTierBevelLaw"/> (G4);</item>
/// <item><see cref="TheSword1hSurfacesAreColourRoles"/> (G5);</item>
/// <item><see cref="NoShippedFillReadsAsHoles"/> (G6).</item>
/// </list>
/// </summary>
public sealed class HeldSword1hRowsTests(ITestOutputHelper output)
{
    private static WeaponPartsConfig Parts => HeldKit.Weapons.Value.Parts!;

    /// <summary>G1's styles: the first, a middle and the last of the class's eight (D140).</summary>
    public static readonly int[] Styles = [0, 3, 7];

    /// <summary>The guard kinds of T2-T4 (G3): the class ladder's T2 and T3 rungs and both T4 signature candidates' guards.</summary>
    public static readonly string[] SweptGuards = ["quillons", "quillons.recurved", "lunate", "swept"];

    /// <summary>Every G1 key: forms x every trait subset x T1-T4 x styles x grip spans x player and muted, iron.</summary>
    public static IEnumerable<HeldKey> Keys(int minTier = 1)
    {
        var tags = HeldKit.Traits;
        foreach (var form in Parts.Files.SelectMany(f => f.Forms).Where(f => f.Class == "sword_1h" && !f.Latent).Select(f => f.Id))
            for (var mask = 0; mask < 1 << tags.Length; mask++)
            {
                var set = string.Join(",", tags.Where((_, i) => (mask & (1 << i)) != 0));
                for (var tier = minTier; tier <= 4; tier++)
                    foreach (var style in Styles)
                        foreach (var span in HeldGrammar.GripSpans)
                            foreach (var muted in new[] { false, true })
                                yield return new HeldKey("sword_1h", form, span, tier, set, "crescent", "iron", style, muted);
            }
    }

    /// <summary>The shipped catalog with sword_1h's signature candidates rotated so the second is the T4 winner (the
    /// lab's own rule, PeopleLab.Weapons CatalogWithCandidate), through the real loaders: a fixture, no file written.</summary>
    public static readonly Lazy<WeaponModelsCatalog> Candidate2 = new(() =>
    {
        var (cat, w) = HeldKit.Catalog(bladed: b =>
        {
            var sig = b["classes"]!["sword_1h"]!["signature"]!.AsArray();
            var first = sig[0]!.DeepClone();
            sig.RemoveAt(0);
            sig.Add(first);
        });
        Assert.True(w is null, w);
        return cat!;
    });

    /// <summary>The held stack over a catalog's kinds (HeldStack.RegistriesFor), as H3's cases load it.</summary>
    public static ModifierCatalog Mods(WeaponModelsCatalog cat)
    {
        var plain = ModifierCatalog.Load(LookTestKit.Root, HeldKit.Rows);
        var mods = ModifierCatalog.Load(LookTestKit.Root, HeldKit.Rows, HeldStack.RegistriesFor(cat.Parts!, plain.Purposes));
        Assert.True(mods.Errors.Count == 0, string.Join("\n", mods.Errors));
        return mods;
    }

    private static readonly Lazy<ModifierCatalog> ShippedMods = new(() => Mods(HeldKit.Weapons.Value));
    private static readonly Lazy<ModifierCatalog> Candidate2Mods = new(() => Mods(Candidate2.Value));

    /// <summary>A key composed on a catalog, with the held stack at the key's tier or without it.</summary>
    public static HeldSpec Compose(HeldKey k, WeaponModelsCatalog cat, ModifierCatalog? mods)
        => HeldGrammar.Compose(k, cat, HeldKit.Details.Value, HeldKit.Rows, HeldKit.Palette,
                               mods is null ? null : new HeldStack.Input(mods, new EntityFacts { Domain = "held", Tier = k.Tier, SeedKey = "h6_gate" }));

    /// <summary>Every G1 composition: (label, spec), on the shipped catalog with and without the stack, and the second
    /// candidate's T4 keys with and without it.</summary>
    private static IEnumerable<(string Label, HeldSpec Spec)> AllCompositions()
    {
        foreach (var k in Keys())
        {
            yield return ("c1", Compose(k, HeldKit.Weapons.Value, null));
            yield return ("c1+stack", Compose(k, HeldKit.Weapons.Value, ShippedMods.Value));
        }
        foreach (var k in Keys(minTier: 4))
        {
            yield return ("c2", Compose(k, Candidate2.Value, null));
            yield return ("c2+stack", Compose(k, Candidate2.Value, Candidate2Mods.Value));
        }
    }

    private static string Name(HeldKey k)
        => $"{k.Family}/{k.Form} T{k.Tier} {k.GripSpan} [{k.Traits}] s{k.Style}{(k.Muted ? " muted" : "")}";

    // ---- G1 -------------------------------------------------------------------------------------------------------

    [Fact]
    public void EverySword1hCompositionComposesWithNoNotice()
    {
        var lint = HeldGrammar.LintGrammar(HeldKit.Weapons.Value).Concat(HeldGrammar.LintGrammar(Candidate2.Value)).ToList();
        foreach (var l in lint) output.WriteLine("  [h6lint] " + l);
        var refused = HeldGrammar.FormsRefusedAlone(HeldKit.Weapons.Value);
        foreach (var l in refused) output.WriteLine("  [h6refused] " + l);
        var notices = new List<string>();
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var (label, spec) in AllCompositions())
        {
            counts[label] = counts.TryGetValue(label, out var c) ? c + 1 : 1;
            foreach (var n in spec.Notices) notices.Add($"{label} {Name(spec.Key)}: {n}");
        }
        output.WriteLine($"[h6] G1: {string.Join(", ", counts.Select(kv => $"{kv.Key} {kv.Value}"))} compositions; {notices.Count} notice(s); grammar lint {lint.Count}; forms refused alone {refused.Count}");
        foreach (var x in notices.Distinct().Take(40)) output.WriteLine("  " + x);
        // The T2-T4 guards as composed at style 0, span one (what the slice draws), with their terminal rung.
        foreach (var (k, cat, mods) in new[]
                 {
                     (new HeldKey("sword_1h", "longsword", "one", 2, "", "crescent", "iron", 0, false), HeldKit.Weapons.Value, ShippedMods.Value),
                     (new HeldKey("sword_1h", "longsword", "one", 3, "", "crescent", "iron", 0, false), HeldKit.Weapons.Value, ShippedMods.Value),
                     (new HeldKey("sword_1h", "longsword", "one", 4, "", "crescent", "iron", 0, false), HeldKit.Weapons.Value, ShippedMods.Value),
                     (new HeldKey("sword_1h", "longsword", "one", 4, "", "crescent", "iron", 0, false), Candidate2.Value, Candidate2Mods.Value),
                 })
        {
            var line = HeldGrammar.Sentence(Compose(k, cat, mods)).Split('\n').First(l => l.Contains(" guard.", StringComparison.Ordinal));
            output.WriteLine($"[h6] G1 T{k.Tier}{(ReferenceEquals(cat, Candidate2.Value) ? " candidate 2" : "")} with the stack: {line.Trim()}");
        }
        Assert.Empty(lint);
        Assert.Empty(refused);
        Assert.Empty(notices);
    }

    /// <summary>
    /// G1b (reported beside G1): the three shipped swords composed from their own fields (HeldKit.ComposeItem: class word,
    /// tier, tags, recipe material), each sentence printed whole (the proposed typed fixtures, request H6-1), and every
    /// line that differs from the typed fixture checked to be a line H6's rows own: the guard, the ornament band and field,
    /// and the scabbard's surface word (the class surfaces became roles). Any other moved line is a breach.
    /// </summary>
    [Fact]
    public void TheShippedSentencesMoveOnlyWhereH6sRowsAre()
    {
        var breaches = new List<string>();
        foreach (var id in new[] { "iron_shortsword", "steel_longsword", "blood_reaver" })
        {
            var (_, spec) = HeldKit.ComposeItem(id);
            Assert.Empty(spec.Notices);
            var now = HeldGrammar.Sentence(spec).Split('\n');
            foreach (var l in now) output.WriteLine($"[h6sentence {id}] {l}");
            var typed = HeldKit.Fixture(id + ".sentence").Split('\n');
            var moved = now.Except(typed, StringComparer.Ordinal).ToArray();
            output.WriteLine($"[h6] G1b {id}: {moved.Length} line(s) differ from the typed fixture");
            foreach (var l in moved)
            {
                var t = l.Trim();
                var mine = t.StartsWith("fittings guard.", StringComparison.Ordinal) || t.StartsWith("ornament band:", StringComparison.Ordinal)
                           || t.StartsWith("ornament field:", StringComparison.Ordinal) || (t.StartsWith("fittings sheath.", StringComparison.Ordinal) && t.Contains(" surface=", StringComparison.Ordinal))
                           || t.StartsWith(spec.Key.Family + "/", StringComparison.Ordinal);   // line 1's structure hash moves with the guard
                output.WriteLine($"    {(mine ? "H6" : "BREACH")}: {t}");
                if (!mine) breaches.Add($"{id}: {t}");
            }
        }
        Assert.Empty(breaches);
    }

    // ---- G2 -------------------------------------------------------------------------------------------------------

    [Fact]
    public void NoSword1hGuardOrEndCapIsACapsule()
    {
        var lines = new List<string>();
        var n = 0;
        foreach (var (label, spec) in AllCompositions().Where(x => x.Spec.Key.Tier >= HeldGrammar.CapsuleFreeTier))
        {
            n++;
            var cat = label.StartsWith("c2", StringComparison.Ordinal) ? Candidate2.Value : HeldKit.Weapons.Value;
            lines.AddRange(HeldGrammar.LintCapsules(spec, cat.Parts!, HeldKit.Details.Value).Select(l => $"{label}: {l}"));
        }
        output.WriteLine($"[h6] G2 capsules at T3-T4: {n} compositions, {lines.Count} line(s)");
        foreach (var l in lines.Distinct().Take(20)) output.WriteLine("  " + l);
        Assert.Empty(lines);

        // Must fail: the pre-H6 recurved guard (three slabs, the quillon's fillets past the T3 law) restored as a fixture.
        var (old, w) = HeldKit.Catalog(bladed: b => b["kinds"]!["guard.quillons.recurved"] = JsonNode.Parse("""
            { "consumes": "point.hilt", "seat": 0.004,
              "publishes": ["face.root", "point.quillon.L", "point.quillon.R", "face.guard.+", "face.guard.-"],
              "anchors": { "face.root": [0.5, 0, 0], "point.quillon.L": [1.95, 0, -0.5], "point.quillon.R": [1.95, 0, 0.5], "face.guard.+": [0, 0.5, 0], "face.guard.-": [0, -0.5, 0] },
              "parts": [ { "id": "block", "kind": "slab", "center": [0, 0, 0], "half": [0.5, 0.5, 0.12], "bevel": 0.15 },
                         { "id": "q", "kind": "slab", "center": [0, 0, 0.31], "half": [0.42, 0.42, 0.21], "bevel": 0.15 },
                         { "id": "turn", "kind": "slab", "center": [1.0, 0, 0.5], "half": [1.0, 0.36, 0.045], "bevel": 0.3 } ],
              "mirror": "z", "elaboration": 3 }
            """));
        Assert.True(w is null, w);
        var bad = HeldGrammar.LintCapsules(Compose(new HeldKey("sword_1h", "sword", "one", 3, "", "crescent", "iron", 0, false), old!, null), old!.Parts!, HeldKit.Details.Value);
        output.WriteLine($"[h6] G2 fixture (the pre-H6 recurved slabs): {bad.Count} line(s)");
        foreach (var l in bad) output.WriteLine("  " + l);
        Assert.NotEmpty(bad);
    }

    // ---- G3 -------------------------------------------------------------------------------------------------------

    /// <summary>The thresholds of G3, fixed before measuring.</summary>
    public const double AnchorTol = 0.002, TaperCap = 0.6, SweepMinL = 0.5;

    /// <summary>
    /// G3 on one guard kind row, in its own frame scaled by the class's guard box (ctrl x L, anchors x of L / y of T / z
    /// of W, prof b x W): the through-loft is the kind's terminal part; (a) its ends lie on the two quillon anchors; (b)
    /// the smallest b from the axis station to an end over b at the axis station (the station nearest the ctrl point
    /// closest to the item axis, by chord length); (c) the largest distance of a ctrl point from the chord of the two ends,
    /// in L; (d) the ladder's rungs; (e) the other parts: the block slab on the axis and lofts. Returns the breaches and
    /// prints the readings.
    /// </summary>
    private List<string> GuardBreaches(WeaponPartsConfig parts, string kind)
    {
        var e = new List<string>();
        var row = parts.KindOf("bladed", "guard." + kind)!;
        var box = parts.ClassOf("sword_1h")!.Boxes["guard"];
        var (l, w, t) = (box.L(HeldGrammar.GripSpanOne), box.W, box.T);
        if (row.Terminals is not { } term) { e.Add($"guard.{kind}: no terminal ladder"); return e; }
        var arms = row.Parts.First(p => (string?)p["id"] == term.Part);
        if ((string?)arms["kind"] != "loft") { e.Add($"guard.{kind}: the terminal part '{term.Part}' is not a loft"); return e; }
        double[] P(JsonNode? n) => n!.AsArray().Select(x => x!.GetValue<double>()).ToArray();
        var ctrl = arms["ctrl"]!.AsArray().Select(P).ToArray();
        var ends = new[] { ctrl[0], ctrl[^1] };
        var quillons = new[] { "point.quillon.L", "point.quillon.R" }.Select(a => row.Anchors[a]).ToArray();
        // (a) each end on one quillon anchor, in tiles.
        var worstEnd = ends.Max(c => quillons.Min(q => Math.Sqrt(Math.Pow(c[0] * l - q.X * l, 2) + Math.Pow(c[1] * l - q.Y * t, 2) + Math.Pow(c[2] * l - q.Z * w, 2))));
        var crosses = ctrl.Min(c => c[2]) < 0 && ctrl.Max(c => c[2]) > 0;
        if (worstEnd > AnchorTol + 1e-9 || !crosses) e.Add(FormattableString.Invariant($"guard.{kind} (a): an end {worstEnd:0.0000} tiles off its quillon anchor (cap {AnchorTol}), crosses the axis {crosses}"));
        // (b) the taper from the axis station.
        var cum = new double[ctrl.Length];
        for (var i = 1; i < ctrl.Length; i++) cum[i] = cum[i - 1] + Math.Sqrt(Enumerable.Range(0, 3).Sum(j => Math.Pow(ctrl[i][j] - ctrl[i - 1][j], 2)));
        var axisI = Enumerable.Range(0, ctrl.Length).OrderBy(i => ctrl[i][0] * ctrl[i][0] + ctrl[i][2] * ctrl[i][2]).First();
        var sAxis = cum[axisI] / cum[^1];
        var prof = arms["prof"]!.AsArray().Select(P).ToArray();
        double BAt(double s)
        {
            for (var i = 0; i < prof.Length - 1; i++)
                if (s >= prof[i][0] - 1e-12 && s <= prof[i + 1][0] + 1e-12)
                    return prof[i][2] + (s - prof[i][0]) / Math.Max(prof[i + 1][0] - prof[i][0], 1e-12) * (prof[i + 1][2] - prof[i][2]);
            return s < prof[0][0] ? prof[0][2] : prof[^1][2];
        }
        var bAxis = BAt(sAxis);
        var taper = prof.Min(p => p[2]) / bAxis;
        if (!(taper <= TaperCap + 1e-9)) e.Add(FormattableString.Invariant($"guard.{kind} (b): smallest b / axis b {taper:0.000} (cap {TaperCap})"));
        // (c) the sweep: the centreline's largest distance from its end chord, in L.
        var ch = Enumerable.Range(0, 3).Select(j => ends[1][j] - ends[0][j]).ToArray();
        var chLen = Math.Sqrt(ch.Sum(x => x * x));
        var sweep = ctrl.Max(c =>
        {
            var d = Enumerable.Range(0, 3).Select(j => c[j] - ends[0][j]).ToArray();
            var along = d.Zip(ch, (a, b) => a * b).Sum() / chLen;
            return Math.Sqrt(Math.Max(0, d.Sum(x => x * x) - along * along));
        });
        if (!(sweep >= SweepMinL - 1e-9)) e.Add(FormattableString.Invariant($"guard.{kind} (c): sweep {sweep:0.000} L (floor {SweepMinL})"));
        // (d) three rungs or more, pairwise different as drawn.
        var drawn = term.Ladder.Select(r =>
        {
            var pj = (JsonObject)arms.DeepClone();
            foreach (var (k, v) in r) pj[k] = v?.DeepClone();
            return pj.ToJsonString();
        }).ToArray();
        var distinct = drawn.Distinct(StringComparer.Ordinal).Count();
        if (term.Ladder.Count < 3 || distinct != drawn.Length) e.Add($"guard.{kind} (d): {term.Ladder.Count} rung(s), {distinct} distinct as drawn (at least 3, all distinct)");
        // (e) the other parts: one block slab on the axis, every other part a loft.
        var slabs = row.Parts.Where(p => (string?)p["kind"] == "slab").ToList();
        var others = row.Parts.Where(p => (string?)p["kind"] is not ("slab" or "loft")).Select(p => (string?)p["id"]).ToList();
        var blockOnAxis = slabs.Count == 1 && P(slabs[0]["center"]).Select(Math.Abs).Max() < 1e-9;
        if (!blockOnAxis || others.Count > 0) e.Add($"guard.{kind} (e): {slabs.Count} slab(s) (one block on the axis), other kinds [{string.Join(", ", others)}]");
        output.WriteLine(FormattableString.Invariant(
            $"[h6] G3 guard.{kind}: ends {worstEnd:0.0000} tiles off the quillon anchors (cap {AnchorTol}); axis station s {sAxis:0.000} b {bAxis:0.0000}, smallest b {prof.Min(p => p[2]):0.0000}, taper {taper:0.000} (cap {TaperCap}); sweep {sweep:0.000} L (floor {SweepMinL}); {term.Ladder.Count} terminal rungs, {distinct} distinct; {slabs.Count} slab, {row.Parts.Count(p => (string?)p["kind"] == "loft")} loft(s)"));
        return e;
    }

    [Fact]
    public void TheT2ToT4GuardsAreContinuousTaperedSweptLoftsWithTerminals()
    {
        // The kinds are the ones the class actually places at T2-T4 (read from compositions, never a list alone).
        var placed = Keys(minTier: 2).Where(k => !k.Muted && k.Style == 0 && k.Traits.Length == 0)
                                     .SelectMany(k => new[] { Compose(k, HeldKit.Weapons.Value, null), k.Tier == 4 ? Compose(k, Candidate2.Value, null) : null })
                                     .OfType<HeldSpec>().SelectMany(s => s.Parts).Where(p => p.Slot == "guard").Select(p => p.Kind)
                                     .Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray();
        output.WriteLine($"[h6] G3 guard kinds placed at T2-T4: {string.Join(", ", placed)}");
        Assert.Equal(SweptGuards.OrderBy(x => x, StringComparer.Ordinal), placed);
        var breaches = SweptGuards.SelectMany(g => GuardBreaches(Parts, g)).ToList();
        foreach (var b in breaches) output.WriteLine("  " + b);
        Assert.Empty(breaches);

        // Must fail: the lunate's arms flattened to a straight constant bar (no sweep, no taper) and its ladder cut to one
        // repeated rung.
        var (flat, w) = HeldKit.Catalog(bladed: b =>
        {
            var k = b["kinds"]!["guard.lunate"]!.AsObject();
            var arms = k["parts"]![1]!.AsObject();
            arms["ctrl"] = JsonNode.Parse("[[3.3, 0, -4.4], [3.3, 0, 0], [3.3, 0, 4.4]]");
            arms["prof"] = JsonNode.Parse("[[0, 0.4, 0.062], [0.5, 0.4, 0.062], [1, 0.4, 0.062]]");
            k["terminals"]!["ladder"] = JsonNode.Parse("[{}, {}, {}]");
        });
        Assert.True(w is null, w);
        var red = GuardBreaches(flat!.Parts!, "lunate");
        foreach (var r in red) output.WriteLine("  [h6] G3 fixture: " + r);
        Assert.Contains(red, r => r.Contains("(b)"));
        Assert.Contains(red, r => r.Contains("(c)"));
        Assert.Contains(red, r => r.Contains("(d)"));
    }

    // ---- G4 -------------------------------------------------------------------------------------------------------

    [Fact]
    public void EverySword1hSlabTakesTheTierBevelLaw()
    {
        var law = Enumerable.Range(1, 4).Select(t => TierQuality.Number("bevel", t, HeldKit.Details.Value)).ToArray();
        var breaches = new List<string>();
        var slabs = 0;
        var rows = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (label, spec) in AllCompositions().Where(x => x.Label is "c1" or "c2" && !x.Spec.Key.Muted && x.Spec.Key.Style == 0))
        {
            var cat = label == "c2" ? Candidate2.Value : HeldKit.Weapons.Value;
            foreach (var p in spec.Parts.Concat(spec.Pieces.SelectMany(x => x.Parts)).Where(p => (string?)p.Part["kind"] == "slab"))
            {
                slabs++;
                var row = cat.Parts!.KindOf("bladed", p.Slot + "." + p.Kind);
                if (row is null) { breaches.Add($"{p.Id}: no kind row bladed {p.Slot}.{p.Kind}"); continue; }
                rows.Add(row.Key);
                // The row's own slab parts (the composed id carries the part's index, not its row id): each takes the law.
                foreach (var src in row.Parts.Where(x => (string?)x["kind"] == "slab"))
                    if (!src.ContainsKey("bevelLaw") || src.ContainsKey("bevel")) breaches.Add($"{row.Key}.{(string?)src["id"]}: a slab part that does not take bevelLaw");
                var thin = HeldGrammar.ThinnestHalf(p.Part)!.Value;
                var ratio = (p.Part["bevel"]?.GetValue<double>() ?? 0) / thin;
                if (Math.Abs(ratio - law[spec.Key.Tier - 1]) > 1e-3)
                    breaches.Add(FormattableString.Invariant($"{Name(spec.Key)} {p.Id}: bevel / thin half {ratio:0.0000} against the T{spec.Key.Tier} law {law[spec.Key.Tier - 1]:0.00}"));
            }
        }
        output.WriteLine($"[h6] G4 bevel law: {slabs} composed slabs over the kinds {string.Join(", ", rows)}; {breaches.Count} breach(es); law {string.Join(" / ", law.Select(x => x.ToString("0.00", CultureInfo.InvariantCulture)))}");
        foreach (var b in breaches.Distinct().Take(20)) output.WriteLine("  " + b);
        Assert.Empty(breaches);
    }

    // ---- G5 -------------------------------------------------------------------------------------------------------

    [Fact]
    public void TheSword1hSurfacesAreColourRoles()
    {
        var cls = Parts.ClassOf("sword_1h")!;
        var palette = HeldKit.Palette;
        var words = cls.Surfaces.Values.Concat(cls.SurfaceChoices.Values.SelectMany(x => x)).Distinct(StringComparer.Ordinal).ToArray();
        // Every word is a colour role. G5's parenthetical, "not a surfaceRoles word", was mis-stated before measuring:
        // material-palette.json writes "haft" BOTH as the colour role and as the surface word that names that same role
        // (surfaceRoles.haft colour haft), and wood has no other role (categoryRoles.wood), so the word is a role by
        // either reading. What the gate means is held instead: a word that is also a surface word names ITSELF as its
        // colour, so no class surface is a word that resolves to some other role (the old body/trim/grip). Reported
        // with the overlap printed (RESULT.md, spec errata).
        var notRoles = words.Where(x => !palette.Roles.ContainsKey(x)).ToArray();
        var aliased = words.Where(x => palette.SurfaceRoles.TryGetValue(x, out var row) && row.Colour != x).ToArray();
        var overlap = words.Where(x => palette.SurfaceRoles.ContainsKey(x)).ToArray();
        output.WriteLine($"[h6] G5 class surfaces: {string.Join(", ", cls.Surfaces.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value))}; sheath choice [{string.Join(", ", cls.SurfaceChoices.TryGetValue("sheath", out var sh) ? sh : Array.Empty<string>())}]; {notRoles.Length} not a colour role; {aliased.Length} surface word naming another role; also a surface word (naming itself): [{string.Join(", ", overlap)}]");
        Assert.Empty(notRoles);
        Assert.Empty(aliased);
        var want = new Dictionary<string, string> { ["guard"] = "accentMetal", ["pommel"] = "accentMetal", ["blank"] = "field", ["ricasso"] = "field", ["grip"] = "strap" };
        foreach (var tier in new[] { 1, 4 })
        {
            var spec = HeldKit.Compose(new HeldKey("sword_1h", "longsword", "one", tier, "", "crescent", "steel", 0, false));
            foreach (var p in spec.Parts.Where(p => want.ContainsKey(p.Slot)))
                Assert.True((string?)p.Part["swatch"] == want[p.Slot], $"T{tier} {p.Id}: swatch {(string?)p.Part["swatch"]}, want {want[p.Slot]}");
            output.WriteLine($"[h6] G5 T{tier} swatches: {string.Join(", ", spec.Parts.Select(p => p.Slot + ":" + (string?)p.Part["swatch"]).Distinct(StringComparer.Ordinal))}");
        }
    }

    // ---- G6 -------------------------------------------------------------------------------------------------------

    /// <summary>G6: no ornament fill of any chassis reads as a field of holes. H6 moved bladed's and hafted's fills to
    /// ink.low with its rows, and pole's, limbed's and board's by request H6-4 (review2 N-S2-16 (3)), so the gate reads the
    /// whole catalog: a new chassis that types a fill in a line role is red here the day it lands.</summary>
    [Fact]
    public void NoShippedFillReadsAsHoles()
    {
        var lines = HeldGrammar.LintPatternContrast(HeldKit.Weapons.Value, HeldKit.Details.Value);
        foreach (var l in lines) output.WriteLine("  [h6] G6 lint " + l);
        var mine = lines.Where(l => l.StartsWith("chassis.bladed.", StringComparison.Ordinal) || l.StartsWith("chassis.hafted.", StringComparison.Ordinal)).ToList();
        output.WriteLine($"[h6] G6 pattern contrast: {lines.Count} line(s) in all, {mine.Count} on bladed or hafted");
        Assert.Empty(mine);
        Assert.Empty(lines);
    }
}
