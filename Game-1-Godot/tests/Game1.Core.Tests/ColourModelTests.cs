using System.Text.Json.Nodes;
using Game1.Core.Data;
using Game1.Core.Looks;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// F3 (PLAN review4 row F3 as amended by review5/PLAN_DELTA rev 3; PROPOSAL 3.4): the colour model and the finish rows,
/// bound to the content's material categories. Each case is a line of the row's done-when and names the mutation that
/// turns it red; every threshold is the palette's own <c>lints</c> row or the row's own number, fixed before measuring.
/// <list type="bullet">
/// <item>An item that names only a material gets a derived colourway (plate = the material, fittings = a contrasting
/// metal, lacing = dark leather, base = near-black cloth). Mutation: fittingMetals naming only the item's own metal.</item>
/// <item>The ply step on the toy: every covered pair differs by plyStep in value or by its finish; the same toy read as
/// today's bake (no step) is red.</item>
/// <item>Ramps rotate hue: the red lacquer ramp runs from h32 at L*28 to h19 at L*67 within 3 degrees; today's value-only
/// bake of the same red is red.</item>
/// <item>The seven lints, each red on its own fixture; the shipped derived colourways printed.</item>
/// <item>Steel's f0 is physical while its albedo passes T33.</item>
/// <item>The category role table binds to the content's materials; a mutated category name is a load error.</item>
/// <item>The surface roles and the finish ids are data.</item>
/// </list>
/// </summary>
public class ColourModelTests(ITestOutputHelper output)
{
    private static MaterialPaletteConfig Shipped => MaterialPaletteConfig.Load(LookConfigTests.Root).Config;

    private static JsonObject ShippedJson()
        => JsonNode.Parse(File.ReadAllText(LookConfigTests.ShippedPath(MaterialPaletteConfig.FileName)))!.AsObject();

    private static readonly Lazy<GearDetailsConfig> Details = new(() => GearDetailsConfig.Load(LookConfigTests.Root).Config!);

    private static string F(double v) => v.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);

    // ---- the derived colourway ------------------------------------------------------------------------------------

    /// <summary>
    /// PLAN F3: "an item that names only a material gets a derived colourway: plate = the material, fittings = a
    /// contrasting metal, lacing = dark leather, base = near-black cloth". Checked on every metal of the palette: the field
    /// is the material's own albedo, the fittings another metal of the other warmth, the cord a leather far darker than the
    /// palette's leather, the base a cloth below L* 10 (the reference ladder's darkest step is L* 6).
    /// </summary>
    [Fact]
    public void AnItemThatNamesOnlyAMaterialGetsADerivedColourway()
    {
        var p = Shipped;
        foreach (var (metal, sw) in p.Materials.Where(m => m.Value.Mat == "metal").OrderBy(m => m.Key, StringComparer.Ordinal))
        {
            var cw = p.ColourwayFor(metal);
            Assert.Empty(cw.Notices);
            var field = cw["field"]!;
            var fit = cw["accentMetal"]!;
            var cord = cw["cord"]!;
            var bas = cw["base"]!;
            output.WriteLine($"[colourway] {metal}: field {field.Albedo}/{field.F0} {field.Finish}; fittings {fit.Source} {fit.Albedo}/{fit.F0} " +
                             $"{fit.Finish}; cord {cord.Albedo} L*{F(cord.Value * 100)}; base {bas.Albedo} L*{F(bas.Value * 100)}");
            Assert.Equal(sw.Hex, field.Albedo);
            Assert.Equal("material:" + metal, field.Source);
            Assert.StartsWith("material:", fit.Source, StringComparison.Ordinal);
            var fitMetal = fit.Source["material:".Length..];
            Assert.NotEqual(metal, fitMetal);
            Assert.Equal("metal", p.Materials[fitMetal].Mat);
            var warm = ColourLints.IsWarm(LookColor.FromHex(sw.Hex).ToLch(), p.Lints);
            Assert.NotEqual(warm, ColourLints.IsWarm(LookColor.FromHex(p.Materials[fitMetal].Hex).ToLch(), p.Lints));
            Assert.Equal("vinyl", cord.Mat);
            Assert.True(cord.Value < LookColor.FromHex(p.Materials["leather"].Hex).Lab().L / 100 - 0.10, $"{metal}: the lacing is not dark leather");
            Assert.Equal("matte", bas.Mat);
            Assert.True(bas.Value < 0.10, $"{metal}: the base cloth is L* {F(bas.Value * 100)}, not near-black");
        }
        // The shipped pairs read as a smith would pair them: steel and iron take bronze, bronze and copper take steel.
        Assert.Equal("bronze", p.FittingFor("steel"));
        Assert.Equal("bronze", p.FittingFor("iron"));
        Assert.Equal("steel", p.FittingFor("bronze"));
        Assert.Equal("steel", p.FittingFor("copper"));

        // Mutation: a fitting list holding only steel leaves a steel item no contrasting metal; the rule falls to no
        // fitting at all, which the colourway says (the case above would be red: the source is no material).
        var j = ShippedJson();
        j["fittingMetals"] = new JsonArray("steel");
        var only = MaterialPaletteConfig.Parse(j.ToJsonString());
        Assert.Null(only.FittingFor("steel"));
        Assert.Contains(only.ColourwayFor("steel").Notices, n => n.Contains("role 'accentMetal'", StringComparison.Ordinal));
    }

    /// <summary>Inheritance: lacquer.red inherits derived and replaces its field only; every other role is derived's, and a
    /// colourway that inherits a missing one says so.</summary>
    [Fact]
    public void AColourwayInheritsItsParentsRoles()
    {
        var p = Shipped;
        var derived = p.ColourwayFor("steel");
        var red = p.ColourwayFor("steel", "lacquer.red");
        Assert.Equal(derived.Roles.Select(r => r.Role), red.Roles.Select(r => r.Role));
        foreach (var r in derived.Roles.Where(r => r.Role != "field")) Assert.Equal(r, red[r.Role]);
        Assert.Equal("lacquer", red["field"]!.Finish);
        Assert.Equal("lacquer.red", red["field"]!.Ramp);
        Assert.NotEqual(derived["field"]!.Albedo, red["field"]!.Albedo);
        Assert.Equal(derived.Areas, red.Areas);
        var j = ShippedJson();
        j["colourways"]!["lacquer.red"]!["inherits"] = "derivd";
        var broken = MaterialPaletteConfig.Parse(j.ToJsonString());
        Assert.Contains(broken.Notices, n => n.StartsWith("colourways.lacquer.red.inherits: 'derivd'", StringComparison.Ordinal));
        Assert.Contains(broken.ColourwayFor("steel", "lacquer.red").Notices, n => n.Contains("'derivd'", StringComparison.Ordinal));
    }

    // ---- the ply step ---------------------------------------------------------------------------------------------

    /// <summary>
    /// PLAN F3: "on the toy, every outward layer differs from the one beneath by at least plyStep in value, or by its
    /// finish id (a test over every covered pair; a fixture with a same-value, same-finish ply is red)". The toy is AR1b's
    /// code toy (the heavy chest with its cop and belt rows, the mail, padded and robes chests, the robes hood and the light
    /// leggings) at every tier, and AR1a's file toy (the head-to-toe heavy figure) at T1 and T4; the pairs are the coverage
    /// algebra's own (StrataPlacer.Beneath). A plate over mail differs by its finish id (metal against the mail family's
    /// row). The red fixture is the same toy read as today's bake (no step): the hand lames over the gauntlet shell (one
    /// iron, one metal finish) and the gugel over the robe's cowl (one cloth, one matte finish) are then one value.
    /// </summary>
    [Fact]
    public void EveryOutwardPlyOfTheToyStepsValueOrFinish()
    {
        var palette = Shipped;
        // The shipped detail library (the toy's Library copies no finishByFamily, and the mail row is what tells a hauberk's
        // finish from a plate's).
        var details = Details.Value;
        var ctx = LayeredToy.Ctx(LayeredToy.Catalog(withWeightRows: true));
        var looks = new List<(string Name, LayeredLook Look, GearLayersConfig Layers)>();
        var codeLayers = LayeredToy.Catalog(withWeightRows: true).Config;
        foreach (var tier in new[] { 1, 2, 3, 4 })
        {
            looks.Add(($"heavy T{tier}", LayeredToy.Look(LayeredToy.Compose("heavy", tier, ctx: ctx)), codeLayers));
            looks.Add(($"mail T{tier}", LayeredToy.Look(LayeredToy.Compose("mail", tier, ctx: ctx)), codeLayers));
            looks.Add(($"padded T{tier}", LayeredToy.Look(LayeredToy.Compose("padded", tier, ctx: ctx, material: "cloth_padded")), codeLayers));
            looks.Add(($"robes T{tier}", LayeredToy.Look(LayeredToy.Compose("robes", tier, ctx: ctx, material: "cloth"),
                                                          LayeredToy.Compose("robes", tier, slot: "helmet", ctx: ctx, material: "cloth"),
                                                          LayeredToy.Compose("light", tier, slot: "leggings", ctx: ctx, material: "cloth")), codeLayers));
        }
        // AR1a's FILE toy too (gear-*-toy.json: the head-to-toe heavy figure, whose mail stratum carries the mail family, so
        // a plate over mail differs by its finish id and needs no value step).
        using (var fileToy = LayerToy.Load())
        {
            var fctx = LayeredToy.Ctx(fileToy.Catalog);
            foreach (var tier in new[] { 1, 4 })
                looks.Add(($"file heavy figure T{tier}", GearLayers.Resolve(
                    new[] { "chestplate", "helmet", "gauntlets", "leggings", "boots" }.Select(slot => LayeredToy.Compose("heavy", tier, slot: slot, ctx: fctx)),
                    fileToy.Config), fileToy.Config));
        }
        var pairsTotal = 0;
        var redTotal = 0;
        foreach (var (name, look, layers) in looks)
        {
            var pairs = PlyColours.Pairs(look);
            pairsTotal += pairs.Count;
            var stepped = PlyColours.Resolve(look, palette, details, layers);
            var fails = PlyColours.Failures(look, stepped, palette.PlyStep);
            var bare = PlyColours.Failures(look, PlyColours.Resolve(look, palette, details, layers, stepping: false), palette.PlyStep);
            redTotal += bare.Count;
            output.WriteLine($"[plystep] {name}: {pairs.Count} covered pairs, {stepped.Count(x => x.Steps > 0)} stepped, failures {fails.Count} (unstepped {bare.Count})");
            foreach (var s in stepped.Where(x => x.Steps > 0)) output.WriteLine($"  stepped {s.PieceId} to {F(s.Value)} ({s.Finish})");
            var by = stepped.ToDictionary(x => x.PieceId, StringComparer.Ordinal);
            foreach (var pr in pairs.Where(pr => by.ContainsKey(pr.Over) && by.ContainsKey(pr.Under)))
                output.WriteLine($"  pair {pr.Over} ({by[pr.Over].Finish} {F(by[pr.Over].Value)}) over {pr.Under} ({by[pr.Under].Finish} {F(by[pr.Under].Value)})");
            Assert.True(fails.Count == 0, name + ": " + string.Join("; ", fails));
        }
        Assert.True(pairsTotal > 0, "the toy has no covered pair: the check reads nothing");
        // The red fixture: today's bake (no ply step) leaves same-material, same-finish plies at one value.
        Assert.True(redTotal > 0, "the unstepped toy has no failing pair, so the ply-step check cannot fail");
        var figure = looks.Single(l => l.Name == "file heavy figure T4");
        Assert.Contains(PlyColours.Failures(figure.Look, PlyColours.Resolve(figure.Look, palette, details, figure.Layers, stepping: false), palette.PlyStep),
                        f => f.Contains("lames.hand", StringComparison.Ordinal));
    }

    // ---- ramps --------------------------------------------------------------------------------------------------

    /// <summary>The hue error of a colour against the reference hue, the short way round, in degrees.</summary>
    private static double HueError(LookColor c, double h) => Math.Abs((c.ToLch().H - h + 540) % 360 - 180);

    /// <summary>
    /// PLAN F3: "ramps rotate hue: a red lacquer ramp fixture runs from h32 at L*28 to h19 at L*67 (within 3 degrees;
    /// review3/reference/red_ramp.png), and the same fixture is red under today's value-only bake". The ramp is the
    /// palette's lacquer.red row (the reference's measured bins). Today's bake multiplies HSV value only, so the same red
    /// taken from the ramp's L*38 bin to L*28 and L*67 keeps that bin's hue (about 28) at both ends: off by more than 3 at
    /// the light end.
    /// </summary>
    [Fact]
    public void RampsRotateHueAndTheValueOnlyBakeDoesNot()
    {
        var stops = Shipped.Ramps["lacquer.red"];
        bool Holds(Func<double, LookColor> at, out string why)
        {
            var dark = at(28);
            var light = at(67);
            why = $"L*28 h {F(dark.ToLch().H)} L*{F(dark.Lab().L)}, L*67 h {F(light.ToLch().H)} L*{F(light.Lab().L)}";
            return HueError(dark, 32) <= 3 && HueError(light, 19) <= 3 && Math.Abs(dark.Lab().L - 28) <= 1 && Math.Abs(light.Lab().L - 67) <= 1;
        }
        Assert.True(Holds(l => MaterialPaletteConfig.RampAt(stops, l), out var ramped), "the ramp: " + ramped);
        output.WriteLine("[ramp] lacquer.red: " + ramped);
        var mid = MaterialPaletteConfig.RampAt(stops, 38);
        var valueOnly = Holds(l => mid.ScaleValue(ColourLints.FactorForL(mid, l)), out var flat);
        output.WriteLine("[ramp] value-only bake of the L*38 red: " + flat);
        Assert.False(valueOnly, "today's value-only bake reproduces the hue turn, so the ramp case cannot fail: " + flat);

        // The ramp reaches a resolved role too: lacquer.red's field keeps the bake's lightness and takes the ramp's hue.
        var field = Shipped.ColourwayFor("steel", "lacquer.red")["field"]!;
        var l0 = LookColor.FromHex(Shipped.Materials["steel"].Hex).Lab().L;
        var lab = LookColor.FromHex(field.Albedo);
        Assert.True(Math.Abs(lab.Lab().L - l0) < 1.0, $"the ramp moved the field's lightness ({F(l0)} to {F(lab.Lab().L)})");
        Assert.True(HueError(lab, MaterialPaletteConfig.RampAt(stops, l0).ToLch().H) < 3, "the field does not take the ramp's hue");
    }

    /// <summary>
    /// Review rv-S2.F3, finding 1: a lacquered or ramped metal role reads by its COAT, never by the bare metal's
    /// reflectance. lacquer.red's field of steel: no F0 (so Read is the red albedo), its C* above the palette's neutral
    /// line, its hue within 3 degrees of the ramp's at its own lightness, and steel's f0 kept as UnderF0 for the edge wear
    /// (PROPOSAL 3.4 item 8). The derived (bare) field of the same steel still reads by f0. Mutation: the same field with a
    /// METAL finish and no ramp reads as bare steel again (F0 back, UnderF0 gone), so the rule turns on the data.
    /// </summary>
    [Fact]
    public void ALacqueredMetalReadsByItsCoatAndKeepsTheMetalBeneath()
    {
        var p = Shipped;
        var steelF0 = p.Materials["steel"].F0!;
        var bare = p.ColourwayFor("steel")["field"]!;
        Assert.Equal(steelF0, bare.F0);
        Assert.Null(bare.UnderF0);
        var red = p.ColourwayFor("steel", "lacquer.red")["field"]!;
        var lch = red.Lch;
        var rampH = MaterialPaletteConfig.RampAt(p.Ramps["lacquer.red"], LookColor.FromHex(red.Albedo).Lab().L).ToLch().H;
        output.WriteLine($"[coat] lacquer.red steel field: read {red.Read} (albedo {red.Albedo}, F0 {red.F0 ?? "none"}, under {red.UnderF0}) " +
                         $"L*{F(lch.L)} C*{F(lch.C)} h {F(lch.H)}; ramp h {F(rampH)}; neutral <= {F(p.Lints.NeutralChroma)}");
        Assert.Null(red.F0);
        Assert.Equal(red.Albedo, red.Read);
        Assert.Equal(steelF0, red.UnderF0);
        Assert.True(lch.C > p.Lints.NeutralChroma, $"the lacquered field reads neutral (C* {F(lch.C)})");
        Assert.True(Math.Abs((lch.H - rampH + 540) % 360 - 180) <= 3, $"the lacquered field's hue {F(lch.H)} is off the ramp's {F(rampH)}");

        // A coat by finish alone (no ramp): the field on a lacquer finish reads by its albedo too.
        var j = ShippedJson();
        j["colourways"]!["lacquer.red"]!["roles"]!["field"] = JsonNode.Parse("""{ "material": "$material", "finish": "lacquer" }""");
        var coatOnly = MaterialPaletteConfig.Parse(j.ToJsonString()).ColourwayFor("steel", "lacquer.red")["field"]!;
        Assert.Null(coatOnly.F0);
        Assert.Equal(steelF0, coatOnly.UnderF0);
        // The mutation: a metal finish and no ramp is bare metal again.
        j["colourways"]!["lacquer.red"]!["roles"]!["field"] = JsonNode.Parse("""{ "material": "$material", "finish": "polished" }""");
        var metal = MaterialPaletteConfig.Parse(j.ToJsonString()).ColourwayFor("steel", "lacquer.red")["field"]!;
        Assert.Equal(steelF0, metal.F0);
        Assert.Null(metal.UnderF0);
    }

    /// <summary>
    /// Review rv-S2.F3, finding 5: a caller that bakes one role passes on that role's notices only. A tabard piece's
    /// material is no palette row, so the derived colourway misses every $material role (field, second, mail.rings, trim);
    /// its strap (the palette's leather) has no notice of its own and NoticesFor("strap") is empty, while
    /// NoticesFor("field") holds the field's line and NoticesFor("spike") follows the spike to the fittings it copies.
    /// </summary>
    [Fact]
    public void ARoleReadPassesOnOnlyItsOwnNotices()
    {
        var cw = Shipped.ColourwayFor("tabard.0");
        output.WriteLine($"[notices] tabard.0: {cw.Notices.Count} in all; strap {cw.NoticesFor("strap").Count()}; field {cw.NoticesFor("field").Count()}");
        Assert.True(cw.Notices.Count >= 4, string.Join(" | ", cw.Notices));
        Assert.Empty(cw.NoticesFor("strap"));
        Assert.Single(cw.NoticesFor("field"));
        Assert.Empty(cw.NoticesFor("spike"));
        // The fittings missing (a fitting list naming no palette metal): the spike, which copies the fittings, says so.
        var j = ShippedJson();
        j["fittingMetals"] = JsonNode.Parse("[\"tin\"]");
        var b = MaterialPaletteConfig.Parse(j.ToJsonString()).ColourwayFor("steel");
        Assert.Contains(b.NoticesFor("spike"), n => n.Contains(" role 'accentMetal':", StringComparison.Ordinal));
        Assert.Empty(b.NoticesFor("strap"));
    }

    // ---- the lints -----------------------------------------------------------------------------------------------

    private static RoleColour Role(string role, string cls, string hex, string finish = "matte", string? f0 = null, string? ramp = null)
        => new(role, cls, hex, f0 is null ? "matte" : "metal", f0, finish, ramp, "fixture:" + role);

    private static Colourway Look(IEnumerable<(RoleColour Role, double Area)> roles, params RolePair[] neighbours)
    {
        var list = roles.ToList();
        return new Colourway("fixture", "fixture", list.Select(x => x.Role).ToList(),
                             list.ToDictionary(x => x.Role.Role, x => x.Area, StringComparer.Ordinal), neighbours, Array.Empty<string>());
    }

    /// <summary>A green fixture every lint passes: a neutral steel field (by its reflectance), a near-black base, dark cool
    /// lacing, bright fittings at 3%.</summary>
    private static List<(RoleColour, double)> Green() =>
    [
        (Role("field", "field", "#3E5566", "metal", "#C4C7CA"), 0.60),
        (Role("base", "ground", "#17151A"), 0.20),
        (Role("cord", "line", "#20232E", "vinyl"), 0.17),
        (Role("accentMetal", "accent", "#5A5A58", "polished", "#FCFAF5"), 0.03),
    ];

    /// <summary>
    /// PLAN F3: "the lints (value spread at least 0.6; accent area at most 5%; neighbouring roles differ in value or finish;
    /// the saturation hierarchy: one dominant field, neutral or C* 45-55, accents by value, highlights less saturated than
    /// their base, cool darks under a warm field) are each red on a fixture". One green fixture, then one edit per lint
    /// that turns that lint, and only that lint, red.
    /// </summary>
    [Fact]
    public void EachColourLintIsRedOnItsFixture()
    {
        var p = Shipped;
        var rule = p.Lints;
        List<string> Run(Colourway c) => ColourLints.Check(c, rule, p.PlyStep, p.Ramps);
        Assert.Empty(Run(Look(Green(), new RolePair("cord", "field"))));

        void Red(string lint, Colourway c)
        {
            var found = Run(c);
            output.WriteLine($"[lint] {lint}: {string.Join(" | ", found)}");
            Assert.Contains(found, f => f.StartsWith(lint + ":", StringComparison.Ordinal));
        }

        // valueSpread: everything mid grey, from L* 35 to 55.
        Red("valueSpread", Look([(Role("field", "field", "#555555"), 0.7), (Role("base", "ground", "#848484"), 0.3)]));
        // accentArea: fittings at 10% of the plan.
        Red("accentArea", Look(Green().Select(x => x.Item1.Role == "accentMetal" ? (x.Item1, 0.10) : x)));
        // neighbours: the lacing painted the base's colour, one finish.
        Red("neighbours", Look(Green().Select(x => x.Item1.Role == "cord" ? (Role("cord", "line", "#17151A"), x.Item2) : x), new RolePair("cord", "base")));
        // dominantField: a muddy brown field, C* about 30 (neither neutral nor 45-55).
        Red("dominantField", Look(Green().Select(x => x.Item1.Role == "field" ? (Role("field", "field", "#7A5A3A"), x.Item2) : x)));
        // accentsByValue: fittings at the field's own value (a reflectance as bright as the steel's).
        Red("accentsByValue", Look(Green().Select(x => x.Item1.Role == "accentMetal" ? (Role("accentMetal", "accent", "#604818", "polished", "#C8C8C0"), x.Item2) : x)));
        // highlights: a ramp whose brightest stop is MORE saturated than its base.
        var hot = new Dictionary<string, IReadOnlyList<RampStop>> { ["hot"] = [new RampStop(20, 30, 30), new RampStop(80, 70, 30)] };
        var hotLook = Look(Green().Select(x => x.Item1.Role == "field" ? (Role("field", "field", "#8A3A2A", "lacquer", null, "hot"), x.Item2) : x));
        var hotFound = ColourLints.Check(hotLook, rule, p.PlyStep, hot);
        output.WriteLine($"[lint] highlights: {string.Join(" | ", hotFound)}");
        Assert.Contains(hotFound, f => f.StartsWith("highlights:", StringComparison.Ordinal));
        // coolDarks: a warm red field (C* about 50) over a WARM dark brown lacing.
        var warmField = LookColor.FromLch(40, 50, 30).ToHex();
        var warmDark = LookColor.FromLch(20, 25, 60).ToHex();
        Red("coolDarks", Look([(Role("field", "field", warmField, "lacquer"), 0.6), (Role("base", "ground", "#17151A"), 0.2),
                               (Role("cord", "line", warmDark, "vinyl"), 0.17), (Role("accentMetal", "accent", "#604818", "polished", "#F7DAB7"), 0.03)]));
        // ...and the same warm field over a COOL dark lacing is green on that lint.
        Assert.DoesNotContain(Run(Look([(Role("field", "field", warmField, "lacquer"), 0.6), (Role("base", "ground", "#17151A"), 0.2),
                                        (Role("cord", "line", LookColor.FromLch(20, 25, 260).ToHex(), "vinyl"), 0.17),
                                        (Role("accentMetal", "accent", "#604818", "polished", "#F7DAB7"), 0.03)])),
                              f => f.StartsWith("coolDarks:", StringComparison.Ordinal));
        Assert.Equal(7, ColourLints.Names.Count);
    }

    /// <summary>
    /// The lints on the SHIPPED data: the derived colourway of every metal and the lacquer.red colourway of steel, printed
    /// (a text gate: each line with its numbers). Asserted green for the cool metals the plan names (steel, iron); a warm
    /// metal's result is printed and reported, never tuned here (the thresholds were fixed before measuring).
    /// </summary>
    [Fact]
    public void TheShippedColourwaysAreLinted()
    {
        var p = Shipped;
        foreach (var metal in p.Materials.Where(m => m.Value.Mat == "metal").Select(m => m.Key).OrderBy(k => k, StringComparer.Ordinal))
        {
            var cw = p.ColourwayFor(metal);
            var found = ColourLints.Check(cw, p.Lints, p.PlyStep, p.Ramps);
            var values = string.Join(" ", cw.Roles.Where(r => cw.Areas.ContainsKey(r.Role)).Select(r => $"{r.Role}={F(r.Value)}/C{F(r.Lch.C)}"));
            output.WriteLine($"[colourlint] derived {metal}: {(found.Count == 0 ? "green" : string.Join(" | ", found))}; {values}");
            // steel and iron: every lint green except accentsByValue, which request F3-4 routes (by physical reflectance a
            // bronze fitting and a steel plate differ by hue, not value; the rendered metal value is the finish board's).
            if (metal is "steel" or "iron")
            {
                var other = found.Where(f => !f.StartsWith("accentsByValue:", StringComparison.Ordinal)).ToList();
                Assert.True(other.Count == 0, metal + ": " + string.Join("; ", other));
            }
        }
        var red = ColourLints.Check(p.ColourwayFor("steel", "lacquer.red"), p.Lints, p.PlyStep, p.Ramps);
        output.WriteLine($"[colourlint] lacquer.red steel: {(red.Count == 0 ? "green" : string.Join(" | ", red))}");
    }

    // ---- metal f0 ------------------------------------------------------------------------------------------------

    /// <summary>
    /// PLAN F3: "steel's f0 is physical while its albedo still passes the read-apart lint". Physical: steel's reflectance
    /// in linear light sits in the measured iron and steel band (0.50 to 0.62 luminance; the PBR guide's iron is 0.56) and
    /// is neutral (C* at most 3); its albedo is the one T33 reads (MaterialsReadApart, unchanged). Every metal carries an f0
    /// brighter than its albedo (a metal's specular is its colour), and an f0 on a non-metal is a notice.
    /// </summary>
    [Fact]
    public void SteelsF0IsPhysicalWhileItsAlbedoReadsApart()
    {
        var p = Shipped;
        var steel = p.Materials["steel"];
        var f0 = LookColor.FromHex(steel.F0!);
        output.WriteLine($"[f0] steel {steel.F0}: linear luminance {F(f0.LinearLuminance)}, C* {F(f0.ToLch().C)}; albedo {steel.Hex} luma {F(LookColor.FromHex(steel.Hex).Luma)}");
        Assert.InRange(f0.LinearLuminance, 0.50, 0.62);
        Assert.True(f0.ToLch().C <= 3, "steel's reflectance is not neutral");
        Assert.Equal("#3E5566", steel.Hex);
        var (failures, _, _) = MaterialPaletteTests.ReadApart(p.Materials, p.ValueBands["TORSO"]);
        Assert.Empty(failures);
        foreach (var (name, sw) in p.Materials.Where(m => m.Value.Mat == "metal"))
        {
            Assert.NotNull(sw.F0);
            Assert.True(LookColor.FromHex(sw.F0!).LinearLuminance > LookColor.FromHex(sw.Hex).LinearLuminance, name);
        }
        var j = ShippedJson();
        j["materials"]!["leather"]!["f0"] = "#C4C7CA";
        Assert.Contains(MaterialPaletteConfig.Parse(j.ToJsonString()).Notices, n => n.StartsWith("materials.leather.f0", StringComparison.Ordinal));
    }

    // ---- the category role table (PLAN_DELTA section 3) -----------------------------------------------------------

    private static MaterialDatabase Content()
    {
        var db = new MaterialDatabase();
        db.LoadFromFiles(LookConfigTests.Root);
        Assert.True(db.Loaded, "the content materials did not load");
        return db;
    }

    private static IEnumerable<string> TagsOf(MaterialDefinition m)
        => (m.Tags as JsonArray ?? new JsonArray()).Select(t => t!.GetValue<string>());

    /// <summary>
    /// PLAN_DELTA F3: "a role table maps each material category (metal, wood, monster_drop by tag, stone, elemental) to a
    /// colour role, and a mutated category name is a load error". The shipped table binds to the content's materials (read
    /// only), and the delta's own examples route by their JSON alone: an ingot of metal is the field, wood the haft, a
    /// monster_drop with leather the strap, carapace a second plate, fang a spike, an elemental crystal a gem, stone the
    /// stone role. Mutations: the category metal spelt metall, and a byTag word no shipped material carries, each throw.
    /// </summary>
    [Fact]
    public void TheCategoryRoleTableBindsAndAMutatedCategoryIsALoadError()
    {
        var p = Shipped;
        var db = Content();
        var unrouted = p.BindCategories(db.Materials.Values);
        output.WriteLine($"[category] bound {p.CategoryRoles.Count} rows; categories no row routes (no gear input): {string.Join(", ", unrouted)}");
        foreach (var cat in new[] { "metal", "wood", "monster_drop", "stone", "elemental" })
            Assert.Contains(p.CategoryRoles, r => r.Category == cat);
        string? RoleOf(string id) => p.RoleOfMaterial(db.Materials[id].Category, TagsOf(db.Materials[id]));
        var expected = new (string Id, string Role)[]
        {
            ("iron_ingot", "field"), ("oak_plank", "haft"), ("wolf_pelt", "strap"), ("beetle_carapace", "second"),
            ("dire_fang", "spike"), ("fire_crystal", "gem"),
        };
        foreach (var (id, role) in expected)
        {
            output.WriteLine($"[category] {id}: {db.Materials[id].Category} [{string.Join(",", TagsOf(db.Materials[id]))}] -> {RoleOf(id)}");
            Assert.Equal(role, RoleOf(id));
        }
        var stone = db.Materials.Values.First(m => m.Category == "stone");
        Assert.Equal("stone", p.RoleOfMaterial(stone.Category, TagsOf(stone)));
        // Every shipped material of a routed category takes a role (none falls through to null).
        foreach (var m in db.Materials.Values.Where(m => p.CategoryRoles.Any(r => r.Category == m.Category)))
            Assert.True(p.RoleOfMaterial(m.Category, TagsOf(m)) is not null, $"{m.MaterialId} ({m.Category}) routes to no role");

        var j = ShippedJson();
        var rows = j["categoryRoles"]!.AsObject();
        var metal = rows["metal"]!.DeepClone();
        rows.Remove("metal");
        rows["metall"] = metal;
        var mutated = MaterialPaletteConfig.Parse(j.ToJsonString());
        var e = Assert.Throws<InvalidDataException>(() => mutated.BindCategories(db.Materials.Values));
        output.WriteLine("[category] mutation metall: " + e.Message);
        Assert.Contains("categoryRoles.metall", e.Message, StringComparison.Ordinal);

        var k = ShippedJson();
        k["categoryRoles"]!["monster_drop"]!["byTag"]!["leathr"] = "strap";
        var e2 = Assert.Throws<InvalidDataException>(() => MaterialPaletteConfig.Parse(k.ToJsonString()).BindCategories(db.Materials.Values));
        Assert.Contains("byTag.leathr", e2.Message, StringComparison.Ordinal);
        // A row naming a role the palette lacks is a notice at parse.
        var r = ShippedJson();
        r["categoryRoles"]!["wood"]!["role"] = "shaft";
        Assert.Contains(MaterialPaletteConfig.Parse(r.ToJsonString()).Notices, n => n.StartsWith("categoryRoles.wood: 'shaft'", StringComparison.Ordinal));
    }

    // ---- roles and finishes are data ------------------------------------------------------------------------------

    /// <summary>
    /// PLAN F3 (GearGrammar.cs:278-334, "roles ... move to data"): GearGrammar.SurfaceRoles is the palette's surfaceRoles
    /// table in file order; the nine words code switches on are rows; the glint mask is each row's flag; a new surface
    /// word is one row with no C# (parsed with no notice and listed), and a row naming an unknown colour role is a notice.
    /// </summary>
    [Fact]
    public void TheSurfaceRolesAreData()
    {
        var p = Shipped;
        Assert.Equal(p.SurfaceRoleWords, GearGrammar.SurfaceRoles);
        Assert.Equal(p.SurfaceRoles.Keys.OrderBy(k => k, StringComparer.Ordinal), p.SurfaceRoleWords.OrderBy(k => k, StringComparer.Ordinal));
        foreach (var w in new[] { "body", "trim", "grip", "haft", "void", "leather", "thread", "fur_dark", "fur_light" })
            Assert.Contains(w, GearGrammar.SurfaceRoles);
        Assert.Equal("body", GearGrammar.SurfaceRoles[0]);
        Assert.Equal(new[] { "body", "trim" }, GearGrammar.SurfaceRoles.Where(GearGrammar.GlintMask));
        // Every colour role the stack declares (visual-designs.json colourRoles) is a palette role.
        var designs = JsonNode.Parse(File.ReadAllText(Path.Combine(LookConfigTests.Root, "Definitions.JSON", "visual-designs.json")))!;
        foreach (var (role, _) in designs["colourRoles"]!.AsObject().Where(kv => !kv.Key.StartsWith('_')))
            Assert.True(p.Roles.ContainsKey(role), $"the stack's colour role '{role}' is not a palette role");

        var j = ShippedJson();
        j["surfaceRoles"]!["felt"] = JsonNode.Parse("""{ "colour": "base" }""");
        var more = MaterialPaletteConfig.Parse(j.ToJsonString());
        Assert.Empty(more.Notices);
        Assert.Equal("felt", more.SurfaceRoleWords[^1]);
        var k = ShippedJson();
        k["surfaceRoles"]!["felt"] = JsonNode.Parse("""{ "colour": "felted" }""");
        Assert.Contains(MaterialPaletteConfig.Parse(k.ToJsonString()).Notices, n => n.StartsWith("surfaceRoles.felt.colour", StringComparison.Ordinal));
    }

    /// <summary>
    /// PLAN F3 ("named finish rows ... tier moves a row's parameters"): FinishRow.ForNamed reads one id space over the
    /// palette's named rows and gear-details.json's class and family rows; a class id reads exactly FinishRow.For (the
    /// bytes assembly writes, so Legacy is unmoved); lacquer keeps its clearcoat at T1; polish lowers a named row's
    /// roughness with tier; every finish a shipped colourway names resolves; no id is in two tables; an unknown id throws.
    /// </summary>
    [Fact]
    public void TheNamedFinishRowsShareOneIdSpaceWithTheClassRows()
    {
        var p = Shipped;
        var cfg = Details.Value;
        foreach (var tier in new[] { 1, 2, 3, 4 })
        {
            foreach (var cls in cfg.Finish.Keys)
            {
                var (r, s, m, c) = FinishRow.ForNamed(cls, tier, p, cfg);
                Assert.Equal(FinishRow.For(cls, tier, cfg), (r, s, m));
                Assert.Equal(0f, c);
            }
            var (mr, ms, mm, _) = FinishRow.ForNamed("mail", tier, p, cfg);
            Assert.Equal(FinishRow.For("metal", tier, cfg, "mail"), (mr, ms, mm));
        }
        Assert.Equal(0.8f, FinishRow.ForNamed("lacquer", 1, p, cfg).Clearcoat, 5);
        foreach (var id in p.Finishes.Keys)
            Assert.True(FinishRow.ForNamed(id, 4, p, cfg).Rough < FinishRow.ForNamed(id, 1, p, cfg).Rough, id + ": polish does not smooth it");
        Assert.Empty(p.Finishes.Keys.Intersect(cfg.Finish.Keys.Concat(cfg.FinishByFamily.Keys)));
        var ids = FinishRow.Ids(p, cfg);
        output.WriteLine("[finish] ids: " + string.Join(", ", ids));
        foreach (var name in new[] { "polished", "brushed", "matte", "lacquer", "oxidized", "blued", "gilded", "blackened" })
            Assert.Contains(name, ids);
        foreach (var cw in p.Colourways.Keys)
            foreach (var role in p.ColourwayFor("steel", cw).Roles)
                Assert.Contains(role.Finish, ids);
        Assert.Throws<KeyNotFoundException>(() => FinishRow.ForNamed("lacqer", 2, p, cfg));
    }

    /// <summary>The colour model's load notices: the shipped file has none, and each dangling reference is one notice.</summary>
    [Fact]
    public void TheColourModelSaysEveryDanglingReference()
    {
        Assert.Empty(MaterialPaletteConfig.Parse(File.ReadAllText(LookConfigTests.ShippedPath(MaterialPaletteConfig.FileName))).Notices);
        var cases = new (Action<JsonObject> Edit, string Notice)[]
        {
            (j => j["colourways"]!["derived"]!["roles"]!["cord"]!["swatch"] = "leather.drak", "colourways.derived.roles.cord.swatch"),
            (j => j["colourways"]!["derived"]!["roles"]!["haft"]!["material"] = "wood_grey", "colourways.derived.roles.haft.material"),
            (j => j["colourways"]!["derived"]!["roles"]!["field"]!["ramp"] = "lacquer.blu", "colourways.derived.roles.field.ramp"),
            (j => j["roles"]!["field"]!["class"] = "fields", "roles.field.class"),
            (j => j["fittingMetals"]!.AsArray().Add("leather"), "fittingMetals"),
            (j => j["ramps"]!["lacquer.red"]!.AsArray().Add(JsonNode.Parse("[10, 20, 30]")), "ramps.lacquer.red[5]"),
            (j => j["plyStep"] = 0, "plyStep"),
            (j => j["colourways"]!.AsObject().Remove("lacquer.red") , ""),
        };
        foreach (var (edit, notice) in cases)
        {
            var j = ShippedJson();
            edit(j);
            var notices = MaterialPaletteConfig.Parse(j.ToJsonString()).Notices;
            if (notice.Length == 0) Assert.Empty(notices);
            else Assert.Contains(notices, n => n.StartsWith(notice, StringComparison.Ordinal));
        }
    }
}
