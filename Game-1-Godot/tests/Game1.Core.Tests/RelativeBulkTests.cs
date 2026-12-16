using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Core.Looks.Modifiers;
using Xunit;
using Xunit.Abstractions;
using static Game1.Core.Tests.Modifiers.ModFixture;

namespace Game1.Core.Tests;

/// <summary>
/// ROW W6, RELATIVE BULK (PLAN review4 section 4 row W6; PROPOSAL rev 2 3.3, 3.10, 4.1; VAS 2.1 "thickness is relative and
/// thin"). gear-layers.json writes every thickness literal as a fraction of its host radius (<c>&lt;f&gt;r</c>), and the
/// reader resolves each to plan units once (<see cref="BulkRow"/>), with the ONE armor-domain row's multiplier.
///
/// THE GATES, each fixed before measuring:
/// <list type="bullet">
/// <item>ONE ARMOR ROW HALVES EVERY OUTFIT'S STEPS: visual-modifiers-armor.json's <c>armor.thin</c> at <c>mul 0.5</c>, folded
///   through the real stack for every armor purpose it selects at every weight, gives one multiplier, 0.5 exactly; loaded
///   with it, every step every layer of the toy heavy figure and the toy robes adds over what is under it, at every
///   station and every 30 degrees, at T1-T4, is half the shipped one within 1e-6 (the micro-plan grid), and so is every
///   thickness the composer typed (delta, keys, relief, shape, crown, band d, size; a hang's thick and standoff).</item>
/// <item>NO ABSOLUTE THICKNESS LITERAL IS LEFT: <see cref="GearLayersLint.AbsoluteBulk"/> is empty on the shipped files, one
///   line for a plain number pasted into a thickness key, one line for a file with no unit.</item>
/// <item>THE REWRITE MOVES NO NUMBER: the shipped file resolves, key by key, to its plan-unit original (the frozen
///   <c>fixtures/gear-layers-plan-w6.json</c>) with only this row's deliberate data edits applied to it (the cap's bill,
///   the worn stratum's idiom), so every builder, gate and hash reads what it read before.</item>
/// <item>THE HOST RADII ARE THE KIT'S: each <c>bulk.hostRadius</c> equals Planoman's base body measured by the rule the
///   block states, so the unit is a derived fact, never a hand-set factor (VAS R10).</item>
/// <item>T49 NEVER LESS ELABORATE: a one-tier trim kit loads with no notice; an outfit's override that makes a higher tier
///   draw less than the tier below is one notice.</item>
/// </list>
/// </summary>
public class RelativeBulkTests(ITestOutputHelper output)
{
    private static string Root => LookConfigTests.Root;

    /// <summary>The config readers' prose rule (metadata, why, "_"-prefixed keys say why and are no data).</summary>
    private static bool Prose(string key) => key is "metadata" or "why" || key.StartsWith('_');
    private static string Shipped(string file) => Path.Combine(Root, "Definitions.JSON", file);

    // ---- a scratch content root ---------------------------------------------------------------------------------------

    /// <summary>A scratch content root holding the given layer text and outfit files only (the files GearLayersConfig
    /// reads; no shipped outfit scaffold claims a slot there).</summary>
    private sealed class Scratch : IDisposable
    {
        public Scratch(string layers, IReadOnlyDictionary<string, string>? outfits = null)
        {
            Dir = Directory.CreateTempSubdirectory("w6bulk_");
            var defs = Directory.CreateDirectory(Path.Combine(Dir.FullName, "Definitions.JSON"));
            File.WriteAllText(Path.Combine(defs.FullName, GearLayersConfig.LayersFile), layers);
            foreach (var (name, text) in outfits ?? new Dictionary<string, string>())
                File.WriteAllText(Path.Combine(defs.FullName, $"{GearLayersConfig.OutfitsPrefix}{name}.json"), text);
        }

        public DirectoryInfo Dir { get; }

        public (GearLayersConfig Config, IReadOnlyList<string> Notices) Load(double step = 1.0)
        {
            var (cfg, warning, notices) = GearLayersConfig.Load(Dir.FullName, step);
            Assert.True(cfg is not null, warning);
            Assert.True(warning is null, warning);
            return (cfg!, notices);
        }

        public void Dispose() => Dir.Delete(recursive: true);
    }

    private static string ToyOutfits => File.ReadAllText(KitCatalogTests.FixturePath("gear-outfits-toy.json"));

    private static readonly Lazy<GearDetailsConfig> Details = new(() => GearDetailsConfig.Load(Root).Config!);
    private static readonly Lazy<KitCatalog> Kit = new(() => KitCatalog.Load(Root).Config!);
    private static readonly Lazy<GearLooksConfig> Looks = new(() => GearLooksConfig.Load(Root).Config!);

    private static GearLayersCatalog Catalog(GearLayersConfig cfg)
    {
        var (catalog, notices) = GearLayersCatalog.Create(cfg, Kit.Value, Details.Value, Looks.Value);
        Assert.True(notices.Count == 0, string.Join("\n", notices));
        return catalog;
    }

    // ---- 1. the one armor row halves every outfit's steps ------------------------------------------------------------

    /// <summary>The armor purposes <c>armor.thin</c> selects, each given a fixture family whose step is 1, so the fold
    /// returns the multiplier itself (the armor families are VS3a's, W7; the row and the fold are the shipped ones).</summary>
    private static IReadOnlyList<string> ArmorPurposes(ModifierCatalog c) => [.. c.Rows["armor.thin"].Effects.Single().Select.Terms["purpose"]];

    /// <summary>One fixture family per purpose implementing its whole interface (a family that leaves an interface
    /// parameter unmapped is refused, VAS 3.3), every parameter at base 1, so the folded value is the rows' product.</summary>
    private static Registries StepFamilies(IEnumerable<string> purposes)
    {
        var designs = JsonNode.Parse(File.ReadAllText(Path.Combine(Root, "Definitions.JSON", ModifierCatalog.DesignsFile)))!;
        var r = new Registries();
        foreach (var p in purposes)
        {
            var pars = new JsonObject();
            var impl = new JsonObject();
            foreach (var (name, decl) in designs["purposes"]![p]!["interface"]!.AsObject())
            {
                pars[name] = new JsonObject { ["base"] = 1.0, ["range"] = new JsonArray(0, 100), ["unit"] = decl!["unit"]!.DeepClone(), ["kind"] = decl["kind"]!.DeepClone() };
                impl[name] = name;
            }
            r.Families.Add(("test", "w6." + p, new JsonObject
            {
                ["purpose"] = p, ["owner"] = new JsonArray("w6"), ["read"] = "far", ["params"] = pars, ["implements"] = impl,
            }));
        }
        return r;
    }

    /// <summary>The shipped designs and modifier files, with visual-modifiers-armor.json's armor.thin mul set to
    /// <paramref name="thin"/> (null: the shipped file untouched).</summary>
    private static ModifierCatalog Stack(double? thin, Registries? families)
    {
        var sources = Directory.GetFiles(Path.Combine(Root, "Definitions.JSON"), ModifierCatalog.ModifiersGlob)
                               .OrderBy(p => Path.GetFileName(p), StringComparer.Ordinal)
                               .Select(p =>
                               {
                                   var text = File.ReadAllText(p);
                                   if (thin is { } m && Path.GetFileName(p) == "visual-modifiers-armor.json")
                                   {
                                       var o = JsonNode.Parse(text)!;
                                       var effect = o["rows"]!["armor.thin"]!["effects"]!.AsArray().Single()!;
                                       // W6t set the shipped mul to 0.35 (soft/rigid land at 4-7%/4-6% of the torso
                                       // radius); this guard just pins the fixture's starting point before the test
                                       // below overrides it with its own thin value, so a future re-tune that forgets
                                       // this test is told, not silently measured against the wrong baseline.
                                       Assert.Equal(0.35, effect["mul"]!.GetValue<double>());
                                       effect["mul"] = m;
                                       text = o.ToJsonString();
                                   }
                                   return new ModifierSource(p, text);
                               }).ToList();
        var c = ModifierCatalog.Parse(File.ReadAllText(Path.Combine(Root, "Definitions.JSON", ModifierCatalog.DesignsFile)), sources, Rows, families);
        Assert.True(c.Errors.Count == 0, string.Join("\n", c.Errors));
        return c;
    }

    /// <summary>The step multiplier the stack folds for every armor purpose at every weight, as the IDENTITY ratio
    /// (<paramref name="thin"/> against a synthetic mul of 1, never the file's own shipped mul, W6t: a re-tune of the
    /// shipped armor.thin value must not change what this helper measures, so the weight rows, which also move step,
    /// cancel against an identity baseline that stays fixed): one number, or a failure naming the purposes that differ.</summary>
    private double FoldedStep(double thin)
    {
        var purposes = ArmorPurposes(Stack(null, null));
        var families = StepFamilies(purposes);
        var template = new Dictionary<string, TemplateDecl>(StringComparer.Ordinal)
        {
            ["w6"] = new TemplateDecl
            {
                Id = "w6",
                Hosts = Array.Empty<string>(),
                Components = purposes.Select(p => new ComponentDecl
                {
                    Name = p, Design = "w6." + p, Swatch = "field", SwatchClass = "neutral", Colour = Swatch("#808080", neutral: true),
                }).ToArray(),
            },
        };
        var identity = Stack(1.0, families);
        var mutated = Stack(thin, families);
        var steps = new SortedSet<double>();
        foreach (var weight in new[] { "light", "medium", "heavy" })
            foreach (var tier in new[] { 1, 4 })
            {
                var f = Facts("armor", "w6", "w6", tier, null, "w6_fixture", x => x with { Weight = weight });
                var (a, ea) = ComponentSet.Build("w6", null, template, identity);
                var (b, eb) = ComponentSet.Build("w6", null, template, mutated);
                Assert.True(ea.Count == 0 && eb.Count == 0, string.Join("\n", ea.Concat(eb)));
                var ra = Game1.Core.Looks.Modifiers.Stack.Resolve(f, a, identity);
                var rb = Game1.Core.Looks.Modifiers.Stack.Resolve(f, b, mutated);
                foreach (var p in purposes)
                {
                    var ratio = Value(rb, p, "step") / Value(ra, p, "step");
                    output.WriteLine($"[w6fold] {weight} T{tier} {p}: step {Value(ra, p, "step"):0.######} -> {Value(rb, p, "step"):0.######} (x{ratio:0.######})");
                    steps.Add(Math.Round(ratio, 12));
                }
            }
        Assert.True(steps.Count == 1, $"armor.thin folds to more than one multiplier: {string.Join(", ", steps)}");
        return steps.Single();
    }

    private static IEnumerable<(string Name, LayeredLook Look)> ToyLooks(GearLayersCatalog c)
    {
        var ctx = LookTestKit.Shipped.Value.WithPaths(GearPathMode.Layered, HeldPathMode.Legacy, Details.Value, c);
        LayeredOutfit Compose(string slot, string outfit, int tier)
            => GearLayers.Compose(LookTestKit.Preview(slot, outfit, tier, "iron"), slot, outfit, tier, -1, "iron", KitCatalog.Planoman, ctx);
        for (var tier = 1; tier <= 4; tier++)
        {
            yield return ($"heavy T{tier}", GearLayers.Resolve(new[] { "chestplate", "helmet", "gauntlets", "leggings", "boots" }
                                                                .Select(s => Compose(s, "heavy", tier)), c.Config));
            yield return ($"robes T{tier}", GearLayers.Resolve(new[] { Compose("chestplate", "robes", tier), Compose("helmet", "robes", tier) }, c.Config));
        }
    }

    /// <summary>Every number of an instance that its thickness comes from, by name, in a fixed order.</summary>
    private static IEnumerable<(string Key, double Value)> Thicknesses(LayerInstance l)
    {
        var p = l.Profile;
        yield return ("delta", p.Delta);
        foreach (var (part, keys) in p.DeltaKeys.OrderBy(k => k.Key, StringComparer.Ordinal))
            for (var i = 0; i < keys.Count; i++) yield return ($"deltaKeys.{part}[{i}]", keys[i].Delta);
        foreach (var (part, named) in p.Relief.OrderBy(k => k.Key, StringComparer.Ordinal))
            foreach (var (name, keys) in named.OrderBy(k => k.Key, StringComparer.Ordinal))
                for (var i = 0; i < keys.Count; i++) yield return ($"relief.{part}.{name}[{i}]", keys[i].Dt);
        for (var i = 0; i < p.Shape.Count; i++) yield return ($"shape[{i}]", p.Shape[i].T);
        yield return ("crown", p.Crown);
        if (p.BandD is { } d) yield return ("d", d);
        if (p.Size is { } z) { yield return ("size.x", z.Dx); yield return ("size.y", z.Dy); yield return ("size.z", z.Dz); }
        foreach (var key in new[] { "thick", "standoff", "raise" })
            switch (l.Params[key])
            {
                case JsonValue v when v.TryGetValue<double>(out var x): yield return (key, x); break;
                case JsonObject byAngle:
                    foreach (var (angle, n) in byAngle.OrderBy(k => k.Key, StringComparer.Ordinal))
                        if (n is JsonValue av && av.TryGetValue<double>(out var y)) yield return ($"{key}.{angle}", y);
                    break;
            }
        if (l.Kind == "lames" && l.Params["flare"] is JsonValue fv && fv.TryGetValue<double>(out var flare)) yield return ("flare", flare);
    }

    [Fact]
    public void OneArmorRowHalvesEveryOutfitsSteps()
    {
        const double Grid = 1e-6;
        var step = FoldedStep(0.5);
        output.WriteLine($"[w6] armor.thin mul 0.5 folds to one step multiplier for every armor purpose and weight: {step}");
        Assert.Equal(0.5, step, 12);

        using var root = new Scratch(File.ReadAllText(Shipped(GearLayersConfig.LayersFile)), new Dictionary<string, string> { ["toy"] = ToyOutfits });
        var (full, fn) = root.Load();
        var (half, hn) = root.Load(step);
        Assert.Empty(fn);
        Assert.Empty(hn);
        Assert.Equal(step, half.Bulk!.Step);
        var cFull = Catalog(full);
        var cHalf = Catalog(half);

        var looks = ToyLooks(cFull).Zip(ToyLooks(cHalf)).ToList();
        int thick = 0, stations = 0, layers = 0, referenced = 0;
        double worstThick = 0, worstStep = 0, worstStack = 0;
        string worstAt = "";
        foreach (var ((name, a), (_, b)) in looks)
        {
            Assert.Equal(a.Layers.Select(l => l.PieceId), b.Layers.Select(l => l.PieceId));
            foreach (var (la, lb) in a.Layers.Zip(b.Layers))
            {
                if (la.Kind == GearLayers.PlaceholderKind) continue;
                layers++;
                var ta = Thicknesses(la).ToList();
                var tb = Thicknesses(lb).ToList();
                Assert.Equal(ta.Select(t => t.Key), tb.Select(t => t.Key));
                foreach (var ((key, x), (_, y)) in ta.Zip(tb))
                {
                    // A trim layer's scalar delta is its stratum's REFERENCE to the detail library (strata.trim.delta is
                    // modules.roll.params.worn.proudMin: one key per fact, RA fix 13), a module size of gear-details.json
                    // that gearScale owns, not a literal of this file; a band stands at its own d and a strap at the strap
                    // module's thick, so no step reads it (the station steps below prove it). Counted, never compared.
                    if (key == "delta" && full.Strata[la.Stratum].DeltaRef is not null && (full.Assets.GetValueOrDefault(la.AssetId) ?? full.Assets.GetValueOrDefault(la.AssetId[..^1] + "X")) is { } own0
                        && own0.AtDefault()["delta"] is null)
                    {
                        referenced++;
                        continue;
                    }
                    thick++;
                    // A negative literal is a shape (a shell pulled in or down), which the bulk row leaves where it is.
                    var e = Math.Abs(y - (x < 0 ? x : x * step));
                    if (e > worstThick) { worstThick = e; worstAt = $"{name} {la.PieceId}.{key} {x} -> {y}"; }
                }
                foreach (var (part, s) in StrataPlacer.Stations(la, full))
                    for (var theta = 0.0; theta < 360; theta += 30)
                    {
                        stations++;
                        var belowA = StrataPlacer.TOut(a, part, s, theta, la.Ord, la.Ply);
                        var belowB = StrataPlacer.TOut(b, part, s, theta, lb.Ord, lb.Ply);
                        var stepA = StrataPlacer.TEff(la, part, s, theta, belowA) - belowA;
                        var stepB = StrataPlacer.TEff(lb, part, s, theta, belowB) - belowB;
                        var es = Math.Abs(stepB - stepA * step);
                        if (es > worstStep) { worstStep = es; worstAt = $"{name} {la.PieceId} step at {part}:{s:0.###}@{theta} {stepA} -> {stepB}"; }
                        worstStack = Math.Max(worstStack, Math.Abs(belowB - belowA * step));
                    }
            }
        }
        output.WriteLine($"[w6] {looks.Count} looks, {layers} layers: {thick} thickness numbers ({referenced} trim deltas by reference, not compared), worst |half - full x {step}| {worstThick:0.0000000}; " +
                         $"{stations} station steps, worst {worstStep:0.0000000}; the stack beneath, worst {worstStack:0.0000000} (gate {Grid}){(worstAt.Length > 0 ? "; worst at " + worstAt : "")}");
        Assert.True(layers > 0 && stations > 0);
        Assert.True(worstThick <= Grid, $"a thickness does not halve: {worstAt}");
        Assert.True(worstStep <= Grid, $"a step does not halve: {worstAt}");
        Assert.True(worstStack <= Grid, $"the stack beneath does not halve ({worstStack})");
        // The step floor and the strata's ranges halve with the steps they bound, so a halved catalog is judged as one.
        Assert.Equal(full.Layering.DeltaMin * step, half.Layering.DeltaMin, 9);
        foreach (var (word, s) in full.Strata.Where(kv => kv.Value.DeltaRef is null))
            Assert.Equal(s.DeltaMax * step, half.Strata[word].DeltaMax, 9);
        // What is a gate stays a gate: the conformance and sampler numbers do not move with the bulk.
        Assert.Equal(full.Layering.NoFloat, half.Layering.NoFloat);
        Assert.Equal(full.Layering.StackCap, half.Layering.StackCap);
        Assert.Equal(full.Layering.InterAo, half.Layering.InterAo);
    }

    /// <summary>A file with no unit block reads its literals as written, so the step moves nothing there (the frozen
    /// fixtures read exactly as before).</summary>
    [Fact]
    public void APlanUnitFileIgnoresTheStep()
    {
        using var root = new Scratch(File.ReadAllText(KitCatalogTests.FixturePath("gear-layers-plan-w6.json")));
        var (a, _) = root.Load();
        var (b, _) = root.Load(0.5);
        Assert.Null(a.Bulk);
        Assert.Equal(a.Assets["rigid.cuirass"].Geometry["delta"]!.GetValue<double>(), b.Assets["rigid.cuirass"].Geometry["delta"]!.GetValue<double>());
        Assert.Equal(a.Layering, b.Layering);
    }

    // ---- 2. no absolute thickness literal is left -------------------------------------------------------------------

    [Fact]
    public void NoAbsoluteThicknessLiteralIsLeft()
    {
        var (cfg, warning, notices) = GearLayersConfig.Load(Root);
        Assert.Null(warning);
        Assert.Empty(notices);
        var bulk = cfg!.Bulk;
        Assert.NotNull(bulk);
        output.WriteLine($"[w6lint] shipped: {bulk!.Relative} relative literals resolved, {bulk.Absolute.Count} absolute; hosts named by {bulk.Hosts.Count} archetypes of {cfg.Assets.Count}");
        Assert.Empty(GearLayersLint.AbsoluteBulk(cfg));
        // Every relative word of the file resolved (none left for a reader to meet as a string): the count the reader
        // reports is the count of <f>r words in the text, a bucket size's terms included.
        var words = 0;
        void Count(JsonNode? n)
        {
            switch (n)
            {
                case JsonObject o: foreach (var (k, v) in o) if (!Prose(k)) Count(v); break;
                case JsonArray a: foreach (var v in a) Count(v); break;
                case JsonValue v when v.TryGetValue<string>(out var w):
                    var terms = w.StartsWith("R+(", StringComparison.Ordinal) ? w[3..^1].Split(',') : [w];
                    words += terms.Count(t => System.Text.RegularExpressions.Regex.IsMatch(t.Trim(), @"^-?(\d+(\.\d*)?|\.\d+)r$"));
                    break;
            }
        }
        Count(JsonNode.Parse(File.ReadAllText(Shipped(GearLayersConfig.LayersFile))));
        Assert.True(words > 100, $"only {words} relative words: the file is not the relative rewrite");
        Assert.Equal(words, bulk.Relative);

        // Red on its fixtures: a plain number pasted into one thickness key is one line naming it; so is an outfit's
        // plan-unit override; a file with no unit is one line.
        var text = File.ReadAllText(Shipped(GearLayersConfig.LayersFile));
        var edited = JsonNode.Parse(text)!;
        edited["assets"]!["rigid.cuirass"]!["delta"] = 0.012;
        const string Outfit = """{ "metadata": { "purpose": "w6" }, "outfits": { "chestplate": { "heavy": { "baseMaterial": "item", "idiom": "plate", "wear": [ { "asset": "rigid.cuirass", "crown": 0.004 } ] } } } }""";
        using (var root = new Scratch(edited.ToJsonString(), new Dictionary<string, string> { ["w6"] = Outfit }))
        {
            var (c, _) = root.Load();
            var lines = GearLayersLint.AbsoluteBulk(c);
            foreach (var l in lines) output.WriteLine($"[w6lint] fixture: {l}");
            Assert.Equal(2, lines.Count);
            Assert.Contains(lines, l => l.Contains("assets.rigid.cuirass.delta: an absolute thickness literal", StringComparison.Ordinal));
            Assert.Contains(lines, l => l.Contains("gear-outfits-w6.json outfits.chestplate.heavy.wear[0].crown", StringComparison.Ordinal));
            // It is still READ as written (plan units): a breach of the method, never a misread.
            Assert.Equal(0.012, c.Assets["rigid.cuirass"].Geometry["delta"]!.GetValue<double>());
        }
        using (var plan = new Scratch(File.ReadAllText(KitCatalogTests.FixturePath("gear-layers-plan-w6.json"))))
        {
            var lines = GearLayersLint.AbsoluteBulk(plan.Load().Config);
            Assert.Single(lines);
            Assert.Contains("no bulk block", lines[0], StringComparison.Ordinal);
        }
    }

    /// <summary>An outfit's relative override resolves through its archetype's own host (an override is a relative row of
    /// the archetype it overrides), and a relative word that cannot resolve is loud.</summary>
    [Fact]
    public void AnOverrideIsARelativeRowOfItsArchetype()
    {
        const string Outfit = """{ "metadata": { "purpose": "w6" }, "outfits": { "gauntlets": { "heavy": { "baseMaterial": "item", "idiom": "plate", "wear": [ { "asset": "cop.elbow.X", "crown": "0.5r" } ] } } } }""";
        using var root = new Scratch(File.ReadAllText(Shipped(GearLayersConfig.LayersFile)), new Dictionary<string, string> { ["w6"] = Outfit });
        var (c, notices) = root.Load();
        Assert.Empty(notices);
        var entry = c.Outfits["gauntlets"]["heavy"].Wear.Single();
        Assert.Equal("arm", c.Bulk!.Hosts["cop.elbow.X"]);
        Assert.Equal(Math.Round(0.5 * c.Bulk.HostRadius["arm"], 6), entry.Overrides["crown"]!.GetValue<double>(), 12);

        var noHost = JsonNode.Parse(File.ReadAllText(Shipped(GearLayersConfig.LayersFile)))!;
        noHost["assets"]!["rigid.cuirass"]!.AsObject().Remove("host");
        using var broken = new Scratch(noHost.ToJsonString());
        var (b, said) = broken.Load();
        foreach (var n in said) output.WriteLine($"[w6] {n}");
        Assert.Contains(said, n => n.Contains("assets.rigid.cuirass.delta: \"", StringComparison.Ordinal) && n.Contains("names no host", StringComparison.Ordinal));
        Assert.False(b.Assets.ContainsKey("rigid.cuirass"), "an unresolvable row must be left out (D21), never built at a guessed thickness");
    }

    // ---- 3. the rewrite moves no number -------------------------------------------------------------------------------

    /// <summary>This row's deliberate data edits, applied to the plan-unit original, so the comparison below is exact.</summary>
    private static void DeliberateEdits(JsonNode plan)
    {
        // Request AR/data-2: the cap's bill rooted in its cap.
        plan["assets"]!["soft.cap"]!["parts"]![0]!["center"] = new JsonArray(0.020, 0, 0);
        plan["assets"]!["soft.cap"]!["parts"]![0]!["half"] = new JsonArray(0.050, 0.006, 0.045);
        // Request W2-2: the worn stratum names the idiom that dresses its pack.
        plan["strata"]!["worn"]!["idiom"] = new JsonObject { ["cloth"] = "cloth", ["*"] = "cloth" };
        // Request W2-2: the straw hat's brim and the pack's bedroll rooted in their hosts.
        RootEdits(plan);
    }

    /// <summary>The brim and bedroll rows as row W6 re-authored them (request W2-2's C-4 class).</summary>
    internal static void RootEdits(JsonNode plan)
    {
        var brim = plan["assets"]!["over.strawhat"]!["parts"]![0]!;
        brim["ctrl"] = BrimRing(BrimMid);
        // A horizontal ring's first profile radius is radial, its second vertical (the loft's section frame).
        brim["prof"] = new JsonArray(new JsonArray(0, BrimHalfWidth, BrimHalfThick), new JsonArray(1, BrimHalfWidth, BrimHalfThick));
        brim["off"] = new JsonArray(0, BrimDrop, 0);
        var bedroll = plan["assets"]!["worn.pack"]!["parts"]![0]!;
        bedroll["off"] = new JsonArray(BedrollInto, BedrollLift, 0);
        bedroll["ctrl"] = new JsonArray(new JsonArray(0, 0, -BedrollHalfLength), new JsonArray(0, 0, BedrollHalfLength));
    }

    /// <summary>The brim's ring: its mid radius, half width and half thickness (plan; a free child's size, gearScale's).</summary>
    internal const double BrimMid = 0.090, BrimHalfWidth = 0.075, BrimHalfThick = 0.004, BrimDrop = -0.075;

    /// <summary>How far above the pack's apex (negative: below it, under the pack), how far into it, and how
    /// far to each side the bedroll's axis lies (plan).</summary>
    internal const double BedrollLift = -0.17, BedrollInto = 0.02, BedrollHalfLength = 0.18;

    /// <summary>The brim ring's 13 control points at mid radius <paramref name="r"/> (every 30 degrees, closed).</summary>
    internal static JsonArray BrimRing(double r)
    {
        var a = new JsonArray();
        foreach (var deg in Enumerable.Range(0, 13).Select(i => i * 30.0))
        {
            var t = deg * Math.PI / 180;
            a.Add(new JsonArray(Math.Round(r * Math.Cos(t), 4), 0, Math.Round(r * Math.Sin(t), 4)));
        }
        return a;
    }

    [Fact]
    public void TheRewriteResolvesToItsPlanUnitOriginal()
    {
        var plan = JsonNode.Parse(File.ReadAllText(KitCatalogTests.FixturePath("gear-layers-plan-w6.json")))!;
        DeliberateEdits(plan);
        using var a = new Scratch(plan.ToJsonString());
        using var b = new Scratch(File.ReadAllText(Shipped(GearLayersConfig.LayersFile)));
        var (p, pn) = a.Load();
        var (r, rn) = b.Load();
        Assert.Empty(pn);
        Assert.Empty(rn);
        Assert.Equal(p.Strata.Keys.Order(StringComparer.Ordinal), r.Strata.Keys.Order(StringComparer.Ordinal));
        foreach (var (word, s) in p.Strata)
        {
            var t = r.Strata[word];
            Assert.True((s.Delta, s.DeltaMax, s.DeltaRef, s.Ord) == (t.Delta, t.DeltaMax, t.DeltaRef, t.Ord) || (double.IsNaN(s.Delta) && double.IsNaN(t.Delta)),
                        $"strata.{word}: {s.Delta}/{s.DeltaMax} against {t.Delta}/{t.DeltaMax}");
            Assert.Equal(s.Idiom.OrderBy(k => k.Key), t.Idiom.OrderBy(k => k.Key));
        }
        Assert.Equal(p.Layering, r.Layering);
        Assert.Equal(p.Kinds.Keys.Order(StringComparer.Ordinal), r.Kinds.Keys.Order(StringComparer.Ordinal));
        foreach (var (kind, row) in p.Kinds) Same(row, r.Kinds[kind], "kinds." + kind);
        Assert.Equal(p.Assets.Keys.Order(StringComparer.Ordinal), r.Assets.Keys.Order(StringComparer.Ordinal));
        var compared = 0;
        foreach (var (id, arch) in p.Assets)
        {
            var other = r.Assets[id];
            Assert.Equal((arch.Kind, arch.Stratum, arch.Ply), (other.Kind, other.Stratum, other.Ply));
            compared += Same(arch.AtDefault(), other.AtDefault(), $"assets.{id}");
            foreach (var w in GearLayersConfig.Weights)
                if (arch.AtWeight(w) is { } row) compared += Same(row, other.AtWeight(w)!, $"assets.{id}.byWeight.{w}");
        }
        output.WriteLine($"[w6same] {p.Assets.Count} archetypes, {compared} numbers equal to their plan-unit original; " +
                         $"{r.Bulk!.Relative} relative literals resolved");
        // The plan's 61 archetypes plus row W3's base suit (under.suit, a paint layer with no thickness key, merge 076).
        Assert.Equal(62, p.Assets.Count);
    }

    /// <summary>Two JSON trees equal, numbers by value (a resolved double against the original text), a bucket size by
    /// its three numbers; the count of numbers compared.</summary>
    private static int Same(JsonNode? a, JsonNode? b, string path)
    {
        switch (a)
        {
            case JsonObject oa:
            {
                var ob = Assert.IsType<JsonObject>(b);
                Assert.True(oa.Select(kv => kv.Key).Where(k => !Prose(k)).Order(StringComparer.Ordinal)
                              .SequenceEqual(ob.Select(kv => kv.Key).Where(k => !Prose(k)).Order(StringComparer.Ordinal)),
                            $"{path}: keys {string.Join(",", oa.Select(kv => kv.Key))} against {string.Join(",", ob.Select(kv => kv.Key))}");
                // Prose ("_", why) is no number and says why: this row rewrote some of it.
                return oa.Where(kv => !Prose(kv.Key)).Sum(kv => Same(kv.Value, ob[kv.Key], $"{path}.{kv.Key}"));
            }
            case JsonArray aa:
            {
                var ab = Assert.IsType<JsonArray>(b);
                Assert.True(aa.Count == ab.Count, $"{path}: {aa.Count} items against {ab.Count}");
                return aa.Select((x, i) => Same(x, ab[i], $"{path}[{i}]")).Sum();
            }
            case JsonValue va when va.GetValueKind() == System.Text.Json.JsonValueKind.Number:
                Assert.True(b is JsonValue vb && vb.GetValueKind() == System.Text.Json.JsonValueKind.Number && va.GetValue<double>() == vb.GetValue<double>(),
                            $"{path}: {va.ToJsonString()} against {b?.ToJsonString()}");
                return 1;
            case JsonValue sa when sa.TryGetValue<string>(out var text) && text.StartsWith("R+(", StringComparison.Ordinal):
                Assert.Equal(Terms(text), Terms(b!.GetValue<string>()));
                return 3;
            default:
                Assert.True(JsonNode.DeepEquals(a, b), $"{path}: {a?.ToJsonString()} against {b?.ToJsonString()}");
                return 0;
        }
    }

    /// <summary>A bucket size's three numbers.</summary>
    private static double[] Terms(string size)
        => size.Replace(" ", "", StringComparison.Ordinal)[3..^1].Split(',')
               .Select(t => double.Parse(t, System.Globalization.CultureInfo.InvariantCulture)).ToArray();

    // ---- 4. the host radii are the kit's -------------------------------------------------------------------------------

    [Fact]
    public void TheHostRadiiAreTheKitsOwn()
    {
        var kit = JsonNode.Parse(File.ReadAllText(Shipped(KitCatalog.FileName)))!;
        var parts = kit["base"]!["parts"]!.AsArray().OfType<JsonObject>().ToDictionary(p => p["id"]!.GetValue<string>(), StringComparer.Ordinal);
        double Loft(string id) => parts[id]["prof"]!.AsArray().OfType<JsonArray>().Max(row => Math.Min(row[1]!.GetValue<double>(), row[2]!.GetValue<double>()));
        double Blob(string id) => parts[id]["radii"]!.AsArray().Min(x => x!.GetValue<double>());
        var measured = new Dictionary<string, double>
        {
            ["torso"] = Loft("torso"), ["neck"] = Loft("neck"), ["traps"] = Loft("traps.R"), ["arm"] = Loft("arm.R"), ["leg"] = Loft("leg.R"),
            ["head"] = Blob("head"), ["jaw"] = Blob("jaw"), ["hand"] = Blob("hand.R"), ["foot"] = Blob("foot.R"),
        };
        var bulk = GearLayersConfig.Load(Root).Config!.Bulk!;
        foreach (var (host, r) in bulk.HostRadius.OrderBy(k => k.Key, StringComparer.Ordinal))
            output.WriteLine($"[w6hosts] {host}: written {r}, measured {measured.GetValueOrDefault(host, double.NaN)}");
        Assert.Equal(measured.Keys.Order(StringComparer.Ordinal), bulk.HostRadius.Keys.Order(StringComparer.Ordinal));
        foreach (var (host, r) in measured) Assert.Equal(r, bulk.HostRadius[host], 12);
        Assert.Equal("torso", bulk.Reference);
        // Every archetype that carries a thickness names a host of the table (the lint above proves none is left plan).
        Assert.All(bulk.Hosts.Values, h => Assert.Contains(h, bulk.HostRadius.Keys));
    }

    // ---- 5. T49: never less elaborate ---------------------------------------------------------------------------------

    /// <summary>A one-tier trim kit (every call from T2, the same modules at T2-T4: tier then reads in finish) is accepted,
    /// where the old strict-growth rule refused it.</summary>
    [Fact]
    public void T49AcceptsAOneTierTrimKit()
    {
        var dir = Directory.CreateTempSubdirectory("w6t49_");
        try
        {
            var defs = Directory.CreateDirectory(Path.Combine(dir.FullName, "Definitions.JSON"));
            foreach (var f in Directory.GetFiles(Path.Combine(Root, "Definitions.JSON")))
                File.Copy(f, Path.Combine(defs.FullName, Path.GetFileName(f)));
            var path = Path.Combine(defs.FullName, GearDetailsConfig.ArmorFileName);
            var armor = JsonNode.Parse(File.ReadAllText(path))!;
            foreach (var call in armor["trimKits"]!["a.edge.cloth"]!["calls"]!.AsArray()) call!["from"] = 2;
            File.WriteAllText(path, armor.ToJsonString());
            var details = GearDetailsConfig.Load(dir.FullName).Config!;
            var kit = details.TrimKits["a.edge.cloth"];
            var counts = Enumerable.Range(1, 4).Select(t => GearLayersLint.KitAt(kit, t).Count).ToList();
            output.WriteLine($"[w6t49] a.edge.cloth one-tier: modules per tier {string.Join(", ", counts)} ({string.Join(" ", GearLayersLint.KitAt(kit, 4))})");
            Assert.Equal(counts[1], counts[2]);
            Assert.Equal(counts[2], counts[3]);
            // Judged on the FULL load (rv-S2.W6 finding 2): KitLadder alone cannot return a line on any library (its
            // summary), so asserting it empty would prove nothing. GearLayersCatalog.Create runs every lint, both T49
            // halves among them, over the shipped layer files and this library; the one-tier kit is accepted when the
            // load says no T49 line and nothing beyond what the shipped library's own load says. Its refusing twin is
            // T49RefusesALessElaborateHigherTier, red through the same Create.
            var layers = GearLayersConfig.Load(Root).Config!;
            var accepted = GearLayersCatalog.Create(layers, Kit.Value, details, Looks.Value).Notices;
            var shipped = GearLayersCatalog.Create(layers, Kit.Value, Details.Value, Looks.Value).Notices;
            output.WriteLine($"[w6t49] full load with the one-tier kit: {accepted.Count} notices, {accepted.Count(n => n.Contains("(T49)", StringComparison.Ordinal))} of them T49 (the shipped library's load: {shipped.Count})");
            Assert.DoesNotContain(accepted, n => n.Contains("(T49)", StringComparison.Ordinal));
            Assert.Equal(shipped, accepted);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    /// <summary>An outfit override that makes the plate's hem draw the mail kit at T4 drops T3's engrave and rivets: one
    /// notice naming the drop; an override that keeps every module (the hem's own kit from T2) is silent.</summary>
    [Fact]
    public void T49RefusesALessElaborateHigherTier()
    {
        static string Outfit(string overrides) =>
            $$"""{ "metadata": { "purpose": "w6" }, "outfits": { "chestplate": { "heavy": { "baseMaterial": "item", "idiom": "plate", "wear": [ { "asset": "rigid.cuirass" } ], "idiomOverrides": {{overrides}} } } } }""";
        var layers = File.ReadAllText(Shipped(GearLayersConfig.LayersFile));
        using (var bad = new Scratch(layers, new Dictionary<string, string> { ["w6"] = Outfit("""{ "hem": { "4": "a.edge.mail" } }""") }))
        {
            var lines = GearLayersLint.OverrideLadder(bad.Load().Config, Details.Value);
            foreach (var l in lines) output.WriteLine($"[w6t49] {l}");
            var line = Assert.Single(lines);
            Assert.Contains("idiomOverrides.hem: at tier 4", line, StringComparison.Ordinal);
            Assert.Contains("dropping engrave, rivet", line, StringComparison.Ordinal);
            Assert.Contains(GearLayersCatalog.Create(bad.Load().Config, Kit.Value, Details.Value, Looks.Value).Notices, n => n.Contains("never less elaborate", StringComparison.Ordinal));
        }
        using (var good = new Scratch(layers, new Dictionary<string, string> { ["w6"] = Outfit("""{ "hem": { "2": "edge.metal" } }""") }))
            Assert.Empty(GearLayersLint.OverrideLadder(good.Load().Config, Details.Value));
    }
}
