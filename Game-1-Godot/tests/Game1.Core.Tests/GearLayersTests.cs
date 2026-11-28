using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Visual.Tests;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// T44 (the strata and coverage lint) and T91 (<c>InitialValuesCompile</c>, the layer-file half) over AR1a's row readers
/// (PEOPLE_AND_GEAR_BUILD_SPEC revision 4, 3.8.1, 3.8.19.2, 11.4.1, 11.4.5; task AR1a).
///
/// WHAT IS PINNED. The machinery's tests run on FIXTURE configs (spec 11.4): <c>fixtures/gear-layers-toy.json</c> (the
/// shipped table frozen as AR1a wrote it), <c>gear-outfits-toy.json</c> (3.8.9's heavy chest literally and a head-to-toe
/// heavy figure), <c>gear-fit-toy.json</c> (3.8.19.2's printed Versyn fit) and <c>gear-details-armor-toy.json</c>,
/// installed by <see cref="LayerToy"/> in a scratch content root beside every other shipped file. The one shipped case
/// (<see cref="TheShippedLayerFilesLoadWithZeroNotices"/>) holds the files the game reads to zero warnings and zero
/// notices; AR7's tuning edits values, never the posture, so it stays green through AR7.
///
/// HOW EACH CAN FAIL (the named mutations; each red case below IS one, shown red on its own fixture):
/// - T44: a rigid patch covering <c>axilla.R</c>; a mail shell with delta 0.004; two overlapping regions; a region id
///   defined twice; the camail at ply 0 over the hauberk; a chest-owned couter; an outfit typing a <c>crown</c> on 12% of
///   its placements; an outfit setting <c>crown</c> 0.060 on <c>cop.shoulder.X</c> at the heavy row, which gives it; a
///   race-only outfit named for a family word; a wear entry at a weight the archetype has no row for.
/// - T91: <c>shin:0.80-1.0</c> (outside <c>shin</c>); <c>elbow.*:0.40-0.52</c> with the <c>elbow.X</c> group deleted;
///   a chest step adding <c>rigid.couter.X</c>; <c>trim.belt.hips</c>; <c>over.cowl</c> with delta 0.045;
///   <c>strata.rigid.idiom</c> with neither <c>horn</c> nor <c>*</c>; a prop naming no archetype.
/// - T54's layer-file row: <c>kinds.hang.tuck</c> beside <c>noFloat.hangTuck</c>.
/// - The reader: a ninth stratum, a stratum's ord moved, a strap in the worn stratum, a broken archetype (left out with
///   one notice while every other row loads), a written <c>lookShareH</c>, a hide selector in no form.
/// The coverage cases need the coverage compiler (LayerCoverage.Compile, the layered look functions' AR1b), so they
/// carry <c>Armor=Gate</c> and run at SC-AR1 and after (spec 11.4: in-step integration cases).
/// </summary>
public class GearLayersTests(ITestOutputHelper output)
{
    // ---- the shipped files ---------------------------------------------------------------------------------------

    /// <summary>Spec 14.1.4's done-when: the shipped layer files raise zero warnings and zero notices, through the
    /// loader AND the catalog's lints, against the shipped library, kit and gear-looks.json.</summary>
    [Fact]
    public void TheShippedLayerFilesLoadWithZeroNotices()
    {
        var root = LookConfigTests.Root;
        var (cfg, warning, notices) = GearLayersConfig.Load(root);
        Assert.NotNull(cfg);
        Assert.Null(warning);
        Assert.Empty(notices);
        var details = GearDetailsConfig.Load(root).Config;
        Assert.NotNull(details);
        var (_, created) = GearLayersCatalog.Create(cfg!, KitCatalog.Load(root).Config, details, GearLooksConfig.Load(root).Config);
        Assert.Empty(created);
    }

    // ---- the rows, read literally ---------------------------------------------------------------------------------

    /// <summary>Spec 3.8.19.2's strata and layering, typed: the eight words in D111's order, the stratum maps (a single
    /// idiom read as <c>{ "*": id }</c>), trim's delta resolved from the library (RA fix 13: 0.015, never copied), and
    /// the layering defaults with D130's inter-layer AO.</summary>
    [Fact]
    public void TheStrataAndLayeringReadLiterally()
    {
        using var toy = LayerToy.Load();
        var c = toy.Config;
        Assert.Equal(GearGrammar.Strata, c.Strata.Values.OrderBy(s => s.Ord).Select(s => s.Word));
        Assert.Equal(["shell", "headShell", "hang", "cop"], c.Strata["soft"].Kinds);
        Assert.Equal(0.034, c.Strata["soft"].DeltaMax);
        Assert.Equal("mail", Assert.Single(c.Strata["mail"].Idiom).Value);
        Assert.Equal("*", Assert.Single(c.Strata["mail"].Idiom).Key);
        Assert.Equal("mail", c.Strata["mail"].Surface);
        Assert.False(c.Strata["rigid"].Flex);
        Assert.Equal("stop", c.Strata["rigid"].Joints);
        Assert.Equal("panelSplit", c.Strata["over"].Joints);
        Assert.Equal("modules.roll.params.worn.proudMin", c.Strata["trim"].DeltaRef);
        Assert.Equal(0.015, c.Strata["trim"].Delta);
        Assert.Equal(0.015, c.Strata["trim"].DeltaMax);
        Assert.Equal(["patch"], c.Strata["worn"].Kinds);
        var l = c.Layering;
        Assert.Equal((0.008, 0.5, 0.050, 0.060), (l.DeltaMin, l.MaskKappa, l.StackCap.Torso, l.StackCap.UpperArm));
        Assert.Equal(new NoFloatRow(0.006, 0.012, 0.70, 0.002, 0.010, 0.004, 0.03, 0.25), l.NoFloat);
        Assert.Equal(new SectorRow(20, 0.10, 10), l.Sector);
        Assert.Equal(new HideGrowRow(0.010, 3), l.HideGrow);
        Assert.Equal(0.10, l.OneOffCap);
        Assert.Equal(new InterAoRow(4, 0.004, 0.030), l.InterAo);
        Assert.Equal(new LookShare([9500, 3000, 1150], [3000, 500, 0], [1500, 500, 250]).Shells, c.Budgets.LookShare.Shells);
        Assert.Null(c.Budgets.LookShareH);
        Assert.Equal(HolsterWearRow.Defaults, c.HolsterWear);
        Assert.Equal("worn.pack", c.Props["prop.satchel"]);
    }

    /// <summary>
    /// Spec 3.8.1's regions: the <c>.X</c> rows mirrored (both sides present), the seven flexion zones exactly
    /// (RV4-R3), and THE MIRROR RULE: on an unsided host (the torso, the head) the left arc is 360 minus the right
    /// (<c>flank.L</c> 255..285, <c>temple.L</c> 240..300), on a limb it is kept (a limb's theta is already mirrored).
    /// </summary>
    [Fact]
    public void TheRegionsMirrorAndTheFlexionZonesAreSeven()
    {
        using var toy = LayerToy.Load();
        var r = toy.Config.Regions;
        Assert.Equal(56, r.Count);
        Assert.Equal(["armpit.X", "axilla.X", "elbow.pit.X", "groin.X", "knee.pit.X", "throat", "waist"],
                     r.Values.Where(x => x.Flex).Select(x => x.Id.EndsWith(".R") || x.Id.EndsWith(".L") ? x.Id[..^1] + "X" : x.Id).Distinct().Order(StringComparer.Ordinal));
        Assert.Equal((255.0, 285.0), r["flank.L"].Arc);
        Assert.Equal((75.0, 105.0), r["flank.R"].Arc);
        Assert.Equal((240.0, 300.0), r["temple.L"].Arc);
        Assert.Equal((-70.0, 200.0), r["shoulderCap.L"].Arc);
        Assert.Equal("arm.L", r["shoulderCap.L"].Host);
        Assert.Equal("arm.L.0", r["shoulderCap.L"].Rides);
        Assert.Equal("deltoid.L", Assert.Single(r["shoulderCap.L"].With).Host);
        Assert.True(r["hand.R"].Blob);
        Assert.Equal(("bottom", "apex"), (r["hand.R"].Lo.Landmark, r["hand.R"].Hi.Landmark));
        Assert.Equal("apex", r["crown"].Hi.Landmark);
        Assert.Equal(0.030, r["crown"].Lo.Value);
        Assert.Equal("bottom", r["jaw"].Lo.Landmark);
        Assert.True(r["face"].Opening);
        Assert.Equal((225.0, 405.0), r["elbow.pit.R"].Arc);
        Assert.Equal(["elbow.out.X", "elbow.pit.X"], toy.Config.Groups["elbow.X"]);
    }

    /// <summary>
    /// <see cref="Archetype.AtWeight"/>: the weight row laid over the default row (a whole value per key), its
    /// <c>cover</c> replacing the default and its <c>coverAdd</c> appended, never left in the result; null at a
    /// weight with no row (the spec table's em dash); one row at every weight when the archetype has none; and a fresh
    /// object each call, so an outfit's edit never reaches the shared archetype.
    /// </summary>
    [Fact]
    public void AtWeightLaysTheWeightRowOverTheDefault()
    {
        using var toy = LayerToy.Load();
        var a = toy.Config.Assets;
        var boot = a["soft.boot.X"].AtWeight("heavy")!;
        Assert.Equal(["foot.X", "ankle.X", "part:leg.X:0.74-0.90"], boot["cover"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.False(boot.ContainsKey("coverAdd"));
        Assert.Equal(0.012, boot["delta"]!.GetValue<double>());
        Assert.Equal("leather", boot["material"]!.GetValue<string>());
        Assert.Equal(["shoulderCap.X@-70..150"], a["cop.shoulder.X"].AtWeight("light")!["cover"]!.AsArray().Select(x => x!.GetValue<string>()));
        Assert.Equal(0.060, a["cop.shoulder.X"].AtWeight("heavy")!["crown"]!.GetValue<double>());
        Assert.Equal("shoulderCap.X", a["cop.shoulder.X"].AtWeight("heavy")!["region"]!.GetValue<string>());
        Assert.Null(a["cop.shoulder.X"].AtWeight("robes"));
        Assert.Null(a["cop.elbow.X"].AtWeight("light"));
        var hauberk = a["mail.hauberk"];
        Assert.Empty(hauberk.ByWeight);
        Assert.True(JsonNode.DeepEquals(hauberk.AtWeight("robes"), hauberk.AtWeight("heavy")));
        hauberk.AtWeight("heavy")!["delta"] = 0.5;
        Assert.False(hauberk.AtWeight("heavy")!.ContainsKey("delta"));
        Assert.Equal(["up", "down"], a["over.cowl"].CoverByState.Keys);
        Assert.Equal(["traps.*", "gorget"], a["over.cowl"].CoverByState["down"]);
        Assert.IsType<JsonObject>(a["over.cowl"].AtWeight("robes")!["cover"]);
        Assert.Equal(2, a["mail.standard"].Ply);
        Assert.Equal(["part:leg.X:0.00-0.88"], a["mail.chausses.X"].Cover);
    }

    /// <summary>
    /// A weight row's <c>coverAdd</c> on a state-keyed cover (the cowl's up and down) names no state to add to: the reader
    /// refuses the row with one notice, and <see cref="Archetype.AtWeight"/> throws on a record built around the reader,
    /// so the addition is never dropped without a word (review of AR1a, minor 3).
    /// </summary>
    [Fact]
    public void ACoverAddOnAStateKeyedCoverIsRefused()
    {
        AssertNotice(f => Layers(f)["assets"]!["over.cowl"]!["byWeight"] = J("""{ "robes": { "coverAdd": ["nape"] } }"""),
                     "byWeight.robes.coverAdd: over.cowl's cover is keyed by state");
        var cowl = new Archetype("toy.cowl", "headShell", "over", 0, null, [], new JsonObject(),
                                 new Dictionary<string, JsonObject> { ["robes"] = J("""{ "coverAdd": ["nape"] }""") })
        {
            CoverByState = new Dictionary<string, IReadOnlyList<string>> { ["up"] = ["head"], ["down"] = ["gorget"] },
        };
        Assert.Throws<InvalidOperationException>(() => cowl.AtWeight("robes"));
    }

    /// <summary>
    /// Without a weight (a race-only outfit: no <c>familyFor</c> list holds it) D182's equal-override check compares the
    /// archetype's DEFAULT row (<see cref="Archetype.AtDefault"/>), never whichever weight row comes first in the file:
    /// <c>crown</c> 0.04 on <c>cop.shoulder.X</c> is the LIGHT row's value but no default value, so it is a real one-off
    /// (counted against the cap), while <c>delta</c> 0.010 on <c>rigid.browplate</c> is its default row's value and red
    /// (review of AR1a, minor 4).
    /// </summary>
    [Fact]
    public void ARaceOnlyOverrideIsJudgedAgainstTheDefaultRow()
    {
        using (var toy = LayerToy.Load(f => Fit(f)["outfits"]!["helmet"]!["browband"]!["wear"]!.AsArray()
                                               .Add(J("""{ "asset": "cop.shoulder.X", "crown": 0.04 }"""))))
        {
            Assert.DoesNotContain(toy.Notices, n => n.Contains("sets the value cop.shoulder.X's row already gives", StringComparison.Ordinal));
            Assert.Contains(toy.Notices, n => n.Contains("1 of 3 placements carry an override", StringComparison.Ordinal));
        }
        AssertNotice(f => Fit(f)["outfits"]!["helmet"]!["browband"]!["wear"]![0]!["delta"] = 0.010,
                     "wear[0].delta: sets the value rigid.browplate's row already gives (0.01)");
        using var clean = LayerToy.Load();
        Assert.True(JsonNode.DeepEquals(clean.Config.Assets["mail.hauberk"].AtDefault(), clean.Config.Assets["mail.hauberk"].AtWeight("heavy")));
        Assert.False(clean.Config.Assets["cop.shoulder.X"].AtDefault().ContainsKey("crown"));
    }

    /// <summary>
    /// SC-A0's question to AR1a (RA fix 12): a cowl worn DOWN looks up its idiom by kind and would get <c>hood</c>. The
    /// answer recorded here: the composer reads a down cowl's kind as <c>drape</c> for the stratum lookup (spec 3.8.3:
    /// "<c>down</c> lays the cowl as a drape"), so a fallen hood is dressed by <c>robes</c> (the robes idiom's own
    /// bracket) and a hood worn up by <c>hood</c>; the stratum map keys kinds only, so the surface family never decides.
    /// </summary>
    [Fact]
    public void ACowlWornDownIsDressedAsADrape()
    {
        using var toy = LayerToy.Load();
        Assert.Equal("hood", toy.Catalog.StratumIdiom("over", "cloth", "headShell"));
        Assert.Equal("robes", toy.Catalog.StratumIdiom("over", "cloth", "drape"));
        Assert.Equal("padded", toy.Catalog.StratumIdiom("soft", "quilted", "shell"));
        Assert.Equal("cloth", toy.Catalog.StratumIdiom("soft", "wool", "shell"));
        Assert.Equal("leatherPlate", toy.Catalog.StratumIdiom("rigid", "horn", "cop"));
    }

    /// <summary>The toy outfits and fit read: D171's placement keys and geometry overrides kept apart, the steps and
    /// variants, the fit's rules (spec 3.8.19.2's printed Versyn block), and the race-only outfit.</summary>
    [Fact]
    public void TheOutfitsAndTheFitRead()
    {
        using var toy = LayerToy.Load();
        Assert.Empty(toy.Notices);
        var heavy = toy.Config.Outfits["chestplate"]["heavy"];
        Assert.Equal(("item", "plate", 12.5), (heavy.BaseMaterial, heavy.Idiom, heavy.ArmSplayDeg!.Value));
        Assert.Equal(9, heavy.Wear.Count);
        Assert.True(heavy.Wear.All(w => w.Overrides.Count == 0));
        Assert.Equal(0.14, heavy.Wear[2].Placement["length"]!.GetValue<double>());
        Assert.Equal("trim.band", Assert.Single(heavy.Steps[2].Add).Asset);
        Assert.True(heavy.Steps[3].Set.ContainsKey("mail.hauberk"));
        Assert.Equal(["sig4:crest.haute@cop.shoulder.R"], heavy.Variants[1].Remove);
        Assert.Equal(4, heavy.Variants[1].MinStep);
        var fit = toy.Config.Fit["versyn"];
        Assert.Equal(8, fit.Substitute.Count);
        Assert.Null(fit.Substitute[0].To);
        Assert.Equal(0.30, fit.Substitute[4].Place!["s"]!.GetValue<double>());
        Assert.Equal("trim.harness:edge.hips", fit.Reseat);
        Assert.Equal("roll", fit.Dress["robes"].Sil3[0].Call!.Module);
        Assert.Equal(7, fit.KeepOuts.Count);
        Assert.Equal(("group:crest", "slit"), (fit.KeepOuts[0].Of, fit.KeepOuts[0].Mode));
        Assert.Equal("whole", fit.FootCover);
        Assert.Empty(fit.Family);
        Assert.Equal("pattern:mail.scale", fit.Details["pattern:mail.butted"]);
        Assert.Equal(["versyn"], fit.Outfits["helmet"]["browband"].Races);
    }

    // ---- the reader's posture: a broken row is one notice, the rest loads ---------------------------------------------

    /// <summary>
    /// Spec 3.8.19.1: "an entry missing a required key is invalid and draws the marked placeholder". One broken
    /// archetype is ONE notice naming its path, and it is left out while every other row loads; a ninth stratum, a
    /// stratum's ord moved and a strap in the worn stratum are each one notice; a written <c>lookShareH</c> is one
    /// notice and ignored (RA fix 19); a hide selector in no form is one notice.
    /// </summary>
    [Fact]
    public void ABrokenRowIsOneNoticeAndTheRestLoads()
    {
        using (var toy = LayerToy.Load(f => Layers(f)["assets"]!["soft.arming"]!.AsObject().Remove("stratum")))
        {
            Assert.Equal(60, toy.Config.Assets.Count);
            Assert.Contains(toy.Notices, n => n.StartsWith("gear-layers.json assets.soft.arming: invalid", StringComparison.Ordinal));
            // ... and what names it is then a miss, loudly: the heavy chest's wear entry.
            Assert.Contains(toy.Notices, n => n.Contains("\"soft.arming\" is no archetype", StringComparison.Ordinal));
        }
        AssertNotice(f => Layers(f)["strata"]!["robe"] = J("""{ "ord": 8, "kinds": [], "delta": 0, "flex": true, "joints": "cross" }"""),
                     "strata.robe: \"robe\" is not one of the eight strata");
        AssertNotice(f => Layers(f)["strata"]!["mail"]!["ord"] = 4, "strata.mail: invalid (strata.mail.ord: 4 is not the stack order");
        AssertNotice(f => Layers(f)["strata"]!["worn"]!["kinds"] = new JsonArray("patch", "strap"), "a strap may form only trim");
        AssertNotice(f => Layers(f)["budgets"]!["lookShareH"] = J("""{ "shells": [28000, 8000, 4000] }"""), "budgets.lookShareH: not written");
        AssertNotice(f => Layers(f)["hide"]!.AsArray().Add(J("""{ "hider": "hood", "hides": ["group:hair.top"] }""")), "hide[5]: invalid");
        AssertNotice(f => Layers(f)["assets"]!["soft.arming"]!["surface"] = "tabard", "assets.soft.arming: invalid");
    }

    // ---- T44: the data lints, each red on its fixture --------------------------------------------------------------

    /// <summary>T44: two overlapping regions (the hips grown into the waist) and a hole (the belly narrowed), each red.</summary>
    [Fact]
    public void TheRegionsTileWithNoOverlapAndNoHole()
    {
        AssertNotice(f => Layers(f)["regions"]!["hips"]!["s"] = new JsonArray(0.0, 0.30), "hips and waist overlap at s 0.29");
        AssertNotice(f => Layers(f)["regions"]!["belly"]!["theta"] = new JsonArray(-60, 60), "torso: a hole at s");
        AssertNotice(f => Layers(f)["regions"]!["flank.R"] = J("""{ "part": "torso", "s": [0.38, 0.62], "theta": [75, 105] }"""),
                     "the region \"flank.R\" is defined twice");
    }

    /// <summary>T44 and T91: a mail shell with delta 0.004 (below deltaMin), and <c>over.cowl</c> with delta 0.045 (over the
    /// over stratum's 0.016), each red.</summary>
    [Fact]
    public void EveryDeltaLiesInsideItsStratumsRange()
    {
        AssertNotice(f => Layers(f)["assets"]!["mail.camail"]!["delta"] = 0.004, "assets.mail.camail.delta: delta 0.004 lies outside the mail stratum's range [0.008, 0.012]");
        AssertNotice(f => Layers(f)["assets"]!["over.cowl"]!["delta"] = 0.045, "assets.over.cowl.delta: delta 0.045 lies outside the over stratum's range");
        AssertNotice(f => Layers(f)["assets"]!["soft.gambeson"]!["deltaKeys"]!["torso"]!.AsArray()[1] = new JsonArray(0.5, 0.040),
                     "assets.soft.gambeson.deltaKeys.torso: delta 0.04 lies outside the soft stratum's range");
    }

    /// <summary>T44's one-off budget (D171, D182): an outfit typing a <c>crown</c> on more than 10% of its placements is
    /// red; setting <c>crown</c> 0.060 on <c>cop.shoulder.X</c>, the value its heavy row already gives, is red; the
    /// literal 3.8.9 recipe (placement keys only) is clean.</summary>
    [Fact]
    public void OverridesAreCountedAndAnEqualOverrideIsAnError()
    {
        AssertNotice(f => Wear(f, "chestplate", "heavy")[5]!["crown"] = 0.060,
                     "wear[5].crown: sets the value cop.shoulder.X's row already gives (0.06)");
        AssertNotice(f =>
        {
            Wear(f, "chestplate", "heavy")[5]!["crown"] = 0.050;
            Wear(f, "chestplate", "heavy")[3]!["crown"] = 0.040;
        }, "2 of 10 placements carry an override (20%), over the one-off cap 0.1");
        using var clean = LayerToy.Load();
        Assert.DoesNotContain(clean.Notices, n => n.Contains("override", StringComparison.Ordinal));
    }

    /// <summary>Fix 7 and fix 21 (T44): a race-only outfit named for a family word of its slot is red ("ids are global");
    /// a wear entry at a weight the archetype has no row for (a heavy outfit wearing <c>soft.skirt</c>) is red.</summary>
    [Fact]
    public void RaceOnlyIdsAndMissingWeightRowsAreRefused()
    {
        AssertNotice(f => Fit(f)["outfits"]!["helmet"]!["heavy"] = Fit(f)["outfits"]!["helmet"]!["browband"]!.DeepClone(),
                     "a race-only outfit may not take the family word \"heavy\" of helmet");
        AssertNotice(f => Wear(f, "chestplate", "heavy").Add(J("""{ "asset": "soft.skirt", "hanger": "trim.belt:edge.lower", "sides": [0] }""")),
                     "soft.skirt has no heavy row");
    }

    /// <summary>T91's references, each red: a chest step adding <c>rigid.couter.X</c> (no such archetype),
    /// <c>trim.belt.hips</c>, <c>strata.rigid.idiom</c> with neither <c>horn</c> nor <c>*</c>, a prop naming no
    /// archetype, a stratum map that mixes families and kinds (SC-A0 Q9), an idiom the library lacks.</summary>
    [Fact]
    public void EveryIdTheLayerFilesNameResolves()
    {
        AssertNotice(f => Outfit(f, "chestplate", "heavy")["steps"]!["3"]!["add"] = JsonNode.Parse("""[ { "asset": "rigid.couter.X" } ]""")!.AsArray(),
                     "\"rigid.couter.X\" is no archetype");
        AssertNotice(f => Wear(f, "chestplate", "heavy")[8]!["asset"] = "trim.belt.hips", "\"trim.belt.hips\" is no archetype");
        AssertNotice(f => { var m = Layers(f)["strata"]!["rigid"]!["idiom"]!.AsObject(); m.Remove("horn"); m.Remove("*"); },
                     "strata.rigid.idiom: the surface family \"horn\" is mapped by neither the map nor its \"*\"");
        AssertNotice(f => Layers(f)["props"]!["prop.pack"] = "worn.bag", "props.prop.pack: \"worn.bag\" is no archetype");
        AssertNotice(f => Layers(f)["strata"]!["over"]!["idiom"]!["cloth"] = "robes", "the map keys both surface families and layer kinds");
        AssertNotice(f => Outfit(f, "helmet", "heavy")["idiom"] = "bascinet", "the idiom \"bascinet\" is not in gear-details.armor.json");
        AssertNotice(f => Layers(f)["hide"]!.AsArray().Add(J("""{ "hider": "asset:over.coif", "hides": ["group:hair.top"] }""")),
                     "\"asset:over.coif\" names no archetype");
    }

    /// <summary>T54's layer-file row (one key per fact): <c>kinds.hang.tuck</c> beside <c>noFloat.hangTuck</c> is red,
    /// and so is a strap kind restating the strap module's own width.</summary>
    [Fact]
    public void AKindRowNeverRestatesANumberAnotherKeyOwns()
    {
        AssertNotice(f => Layers(f)["kinds"]!["hang"]!["tuck"] = 0.010, "kinds.hang.tuck: a second home for layering.noFloat.hangTuck");
        AssertNotice(f => Layers(f)["kinds"]!["strap"]!["width"] = 0.02, "kinds.strap.width: a second home for modules.strap.params.worn.width");
    }

    // ---- T44 and T91: the coverage half (needs the coverage compiler; Armor=Gate) ---------------------------------------

    /// <summary>T91: every selector the layer files print compiles through LayerCoverage.Compile, no rigid asset covers a
    /// flexion zone, and the toy figure's wear entries lie inside their slots with no equal-ply overlap.</summary>
    [Fact]
    [Trait(ArmorTestGates.Trait, ArmorTestGates.Gate)]
    public void EverySelectorCompilesAndTheToyFigureIsClean()
    {
        using var toy = LayerToy.Load();
        Assert.Empty(GearLayersLint.Coverage(toy.Config, toy.Looks.FamilyFor));
    }

    /// <summary>T44's and T91's coverage reds, each on its fixture: a rigid patch covering <c>axilla.R</c>; the camail at
    /// ply 0 over the hauberk (an equal-ply overlap); a chest-owned couter; <c>shin:0.80-1.0</c>; <c>elbow.*:0.40-0.52</c>
    /// with the <c>elbow.X</c> group deleted.</summary>
    [Fact]
    [Trait(ArmorTestGates.Trait, ArmorTestGates.Gate)]
    public void TheCoverageLintsAreRedOnTheirFixtures()
    {
        AssertCoverage(f => Layers(f)["assets"]!["rigid.cuirass"]!["cover"]!.AsArray().Add("axilla.R"),
                       "a rigid patch covers the flexion zone axilla.R");
        AssertCoverage(f => Wear(f, "chestplate", "heavy").Add(J("""{ "asset": "mail.camail", "ply": 0 }""")),
                       "mail.camail shares a cover cell with mail.hauberk in the mail stratum at ply 0");
        AssertCoverage(f => Outfit(f, "chestplate", "heavy")["steps"]!["2"]!["add"]!.AsArray().Add(J("""{ "asset": "rigid.bracer.X" }""")),
                       "rigid.bracer.X's coverage leaves the chestplate's regions");
        AssertCoverage(f => Layers(f)["assets"]!["rigid.greave.X"]!["cover"] = new JsonArray("shin.X:0.80-1.0"), "reaches outside");
        AssertCoverage(f => Layers(f)["groups"]!.AsObject().Remove("elbow.X"), "elbow.*:0.40-0.48");
    }

    // ---- SignatureBudget (T91's budget half; a flag at AR1a) ------------------------------------------------------------

    /// <summary>
    /// T91's budget half (review 2b, RV4R2-51), a FLAG at AR1a: the bracket and signature cost per idiom at T3 and T4 and
    /// the INK record estimate on the toy head-to-toe heavy figure, printed for AR2b (which types the SIL share). It
    /// asserts only what makes the print honest: every idiom has a T3 and a T4 line, T4's cost is at least T3's (sig4
    /// adds), and the figure's estimate is counted.
    /// </summary>
    [Fact]
    public void SignatureBudgetPrintsItsCounts()
    {
        using var toy = LayerToy.Load();
        var figure = toy.Config.Outfits.Values.SelectMany(o => o.Where(kv => kv.Key == "heavy").Select(kv => (kv.Value, "heavy")));
        var lines = GearLayersLint.SignatureBudget(toy.Config, toy.Details, figure);
        foreach (var line in lines) output.WriteLine(line);
        foreach (var idiom in toy.Details.Idioms.Keys)
        {
            var t3 = Cost(Assert.Single(lines, l => l.StartsWith($"[signature] {idiom} T3 ", StringComparison.Ordinal)));
            var t4 = Cost(Assert.Single(lines, l => l.StartsWith($"[signature] {idiom} T4 ", StringComparison.Ordinal)));
            Assert.True(t4 >= t3, $"{idiom}: the T4 signature adds to the T3 bracket ({t3} -> {t4})");
        }
        var t4ink = Assert.Single(lines, l => l.StartsWith("[signature] figure T4 ink:", StringComparison.Ordinal));
        Assert.DoesNotContain("records=0 ", t4ink, StringComparison.Ordinal);
        foreach (var tier in new[] { 3, 4 })
        {
            // Every outfit of the figure has its placed line, and the total is their sum (the number AR2b types from).
            var placed = figure.Select(f => Cost(Assert.Single(lines, l => l.StartsWith($"[signature] figure {f.Value.Slot}.{f.Value.Id} T{tier} ", StringComparison.Ordinal)))).Sum();
            Assert.Equal(placed, Cost(Assert.Single(lines, l => l.StartsWith($"[signature] figure T{tier} total ", StringComparison.Ordinal))));
        }
        // Two placed lines counted by hand from the fixture rows. The heavy chest at T3: plate's cusp on every rigid
        // lower edge - the cuirass 1, the fauld's lames 4 (n1 2 by the count law), the shoulder cops 2, the shoulder
        // lames 4 (n1 1 -> 2 a side), D74's rerebraces 2 and tassets 4 (two panels a side) - and nothing on the mail
        // skirt, an inner stratum the call does not name: 17. The heavy gauntlets at T4: cusp on the gauntlet shells 2,
        // the hand lames 10 (n1 2 -> 5 a side), the bracers 2 and the elbow cops 2, plus one undulate hem a hand: 18
        // profiled edges; the gadlings 2 x 3 knuckles and the elbow wings 2: 8 crests; fluting on 8 rigid faces.
        Assert.Contains("kinds=edgeProfilex17 instances=17", Assert.Single(lines, l => l.StartsWith("[signature] figure chestplate.heavy T3 ", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.Contains("kinds=crestx8,edgeProfilex18,ridgex8 ", Assert.Single(lines, l => l.StartsWith("[signature] figure gauntlets.heavy T4 ", StringComparison.Ordinal)), StringComparison.Ordinal);
        static int Cost(string line) => int.Parse(line.Split(" sil=")[1].Split('/')[0], System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// T91's red case for the budget half (spec 11.4.5: "a fixture idiom adding a <c>crest.wing</c> to every lame"; review
    /// of AR1a, major 1): the bracket is counted per PLACED instance on the figure, so one more <c>sil3</c> call on
    /// <c>{ "kind": "lames" }</c> raises the figure's crest count by every worn lame asset times its sides - on the toy
    /// heavy figure the shoulder lames (2), the fauld (1), the hand lames (2) and the sabatons (2): 7 - and never by 1, as
    /// a per-call count would. The expected number is counted from the fixture's own rows, then pinned.
    /// </summary>
    [Fact]
    public void ACrestOnEveryLameIsCountedPerPlacedLame()
    {
        using var toy = LayerToy.Load();
        using var more = LayerToy.Load(f =>
        {
            f[GearDetailsConfig.ArmorFileName]["idioms"]!["plate"]!["sil3"]!.AsArray()
                .Add(J("""{ "m": "crest", "variant": "wing", "host": { "kind": "lames" }, "at": "point.apex" }"""));
            // With every lame a bracket host, T54 refuses the tag row that shifts a lame stack's n1 ("never a parameter
            // of a sil3 or sig4 host", spec 3.8.17), so the fixture idiom drops that row: the case is the count, not T54.
            var tags = f[GearDetailsConfig.ArmorFileName]["tagDetails"]!.AsArray();
            tags.Remove(tags.Single(t => t!["match"]!.GetValue<string>() == "tag:flexible"));
        });
        Assert.Empty(more.Notices);
        var lames = toy.Config.Outfits.Values.SelectMany(o => o.Where(kv => kv.Key == "heavy").Select(kv => kv.Value)).Where(o => o.Idiom == "plate")
                       .SelectMany(o => o.Wear.Concat(o.Steps.Where(s => s.Key <= 3).SelectMany(s => s.Value.Add)))
                       .Where(e => toy.Config.Assets.TryGetValue(e.Asset, out var a) && a.Kind == "lames")
                       .Sum(e => e.Asset.EndsWith(".X", StringComparison.Ordinal) ? 2 : 1);
        Assert.Equal(7, lames);
        foreach (var tier in new[] { 3, 4 })
            Assert.Equal(Crests(toy, tier) + lames, Crests(more, tier));

        static int Crests(LayerToy t, int tier)
        {
            var figure = t.Config.Outfits.Values.SelectMany(o => o.Where(kv => kv.Key == "heavy").Select(kv => (kv.Value, "heavy")));
            var total = Assert.Single(GearLayersLint.SignatureBudget(t.Config, t.Details, figure),
                                      l => l.StartsWith($"[signature] figure T{tier} total ", StringComparison.Ordinal));
            var kinds = total.Split(" kinds=")[1].Split(' ')[0].Split(',');
            return kinds.Where(k => k.StartsWith("crestx", StringComparison.Ordinal))
                        .Sum(k => int.Parse(k["crestx".Length..], System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    /// <summary>
    /// The anchor counts the placed figure multiplies by (spec 3.8.4, counted from data): a lame stack's lower edges
    /// follow the count law (the fauld, n1 2: 4 at T3, 5 at T4), a hang's edges are its panels (a tasset: 2), a
    /// gauntlet's knuckles are <see cref="GearLayersLint.KnucklesPerHand"/>, a sided POINT pair is 2, a sleeve ring on an
    /// unsided coat is both arms, and an apex is one; the idiom's slot-qualified asset entries join their own slot's
    /// outfit only, and only from their tier.
    /// </summary>
    [Fact]
    public void TheAnchorsAreCountedFromTheRows()
    {
        using var toy = LayerToy.Load();
        var chest = toy.Config.Outfits["chestplate"]["heavy"];
        var worn = GearLayersLint.WornAt(toy.Config, toy.Details, chest, "heavy", 3);
        GearLayersLint.WornAsset W(string id) => Assert.Single(worn, w => w.Id == id);
        Assert.Equal(4, GearLayersLint.Anchors("edge.lower.*", W("rigid.fauld"), 3, toy.Details));
        Assert.Equal(5, GearLayersLint.Anchors("edge.lower.*", W("rigid.fauld"), 4, toy.Details));
        Assert.Equal(2, GearLayersLint.Anchors("edge.lower.*", W("rigid.tasset.X"), 3, toy.Details));
        Assert.Equal(1, GearLayersLint.Anchors("point.apex", W("cop.shoulder.X"), 3, toy.Details));
        Assert.Equal(2, GearLayersLint.Anchors("ring.arm.X.s0.14", W("soft.arming"), 3, toy.Details));
        Assert.Equal(2, GearLayersLint.Anchors("point.temple.*", W("rigid.cuirass"), 3, toy.Details));
        Assert.Equal(2, W("rigid.rerebrace.X").Sides);
        var hands = GearLayersLint.WornAt(toy.Config, toy.Details, toy.Config.Outfits["gauntlets"]["heavy"], "heavy", 4);
        Assert.Equal(GearLayersLint.KnucklesPerHand,
                     GearLayersLint.Anchors("point.knuckle.*", Assert.Single(hands, w => w.Id == "rigid.gauntlet.X"), 4, toy.Details));
        Assert.DoesNotContain(hands, w => w.Id == "rigid.rerebrace.X");
        Assert.DoesNotContain(GearLayersLint.WornAt(toy.Config, toy.Details, chest, "heavy", 2), w => w.Id == "rigid.rerebrace.X");
    }

    // ---- helpers ------------------------------------------------------------------------------------------------------

    internal static JsonObject J(string json) => JsonNode.Parse(json)!.AsObject();

    internal static JsonObject Layers(IDictionary<string, JsonObject> f) => f[GearLayersConfig.LayersFile];

    internal static JsonObject Fit(IDictionary<string, JsonObject> f) => f[LayerToy.FitFile];

    internal static JsonObject Outfit(IDictionary<string, JsonObject> f, string slot, string id) => f[LayerToy.OutfitsFile]["outfits"]![slot]![id]!.AsObject();

    internal static JsonArray Wear(IDictionary<string, JsonObject> f, string slot, string id) => Outfit(f, slot, id)["wear"]!.AsArray();

    /// <summary>The fixture's mutation must give a notice containing <paramref name="needle"/> (and the unmutated toy gives
    /// none: <see cref="TheOutfitsAndTheFitRead"/>).</summary>
    internal static void AssertNotice(Action<IDictionary<string, JsonObject>> edit, string needle)
    {
        using var toy = LayerToy.Load(edit);
        Assert.True(toy.Notices.Any(n => n.Contains(needle, StringComparison.Ordinal)),
                    $"expected a notice containing \"{needle}\"; got:\n{string.Join("\n", toy.Notices)}");
    }

    private static void AssertCoverage(Action<IDictionary<string, JsonObject>> edit, string needle)
    {
        using var toy = LayerToy.Load(edit);
        var lines = GearLayersLint.Coverage(toy.Config, toy.Looks.FamilyFor);
        Assert.True(lines.Any(n => n.Contains(needle, StringComparison.Ordinal)),
                    $"expected a coverage line containing \"{needle}\"; got:\n{string.Join("\n", lines)}");
    }
}

/// <summary>
/// AR1a's toy content root, shared by GearLayersTests, GearDetailsArmorTests, TierIsQualityTests and TierLadderTests: a
/// scratch copy of every shipped Definitions.JSON file with the four layered-armor fixtures installed under the names the
/// loaders read (gear-layers.json, gear-details.armor.json, gear-outfits-toy.json, gear-fit-versyn.json) and the shipped
/// outfit and fit files removed, so the toy is the only armor the root holds. An edit runs on the parsed fixtures before
/// they are written. The load is the game's own: the detail library, the layer loader, and the catalog with the kit and
/// gear-looks.json, so every notice a test reads is one the game would print.
/// </summary>
internal sealed class LayerToy : IDisposable
{
    public const string OutfitsFile = "gear-outfits-toy.json";
    public const string FitFile = "gear-fit-versyn.json";

    private readonly DirectoryInfo _dir;

    private LayerToy(DirectoryInfo dir, GearLayersCatalog? catalog, GearDetailsConfig? details, GearLooksConfig looks,
                     string? warning, IReadOnlyList<string> notices)
    {
        _dir = dir;
        CatalogOrNull = catalog;
        DetailsOrNull = details;
        Looks = looks;
        Warning = warning;
        Notices = notices;
    }

    public string Root => _dir.FullName;
    public GearLayersCatalog? CatalogOrNull { get; }
    public GearLayersCatalog Catalog => CatalogOrNull ?? throw new InvalidOperationException($"the toy layer table did not load: {Warning}");
    public GearLayersConfig Config => Catalog.Config;
    public GearDetailsConfig? DetailsOrNull { get; }
    public GearDetailsConfig Details => DetailsOrNull ?? throw new InvalidOperationException("the toy library did not load");
    public GearLooksConfig Looks { get; }
    public string? Warning { get; }

    /// <summary>The loader's notices, then the catalog's (each prefixed with its file), in that order.</summary>
    public IReadOnlyList<string> Notices { get; }

    public static LayerToy Load(Action<IDictionary<string, JsonObject>>? edit = null)
    {
        var dir = Directory.CreateTempSubdirectory("layertoy_");
        var defs = Directory.CreateDirectory(Path.Combine(dir.FullName, "Definitions.JSON"));
        foreach (var file in Directory.GetFiles(Path.Combine(LookConfigTests.Root, "Definitions.JSON")))
        {
            var name = Path.GetFileName(file);
            if (name.StartsWith(GearLayersConfig.OutfitsPrefix, StringComparison.Ordinal) || name.StartsWith(GearLayersConfig.FitPrefix, StringComparison.Ordinal))
                continue;
            File.Copy(file, Path.Combine(defs.FullName, name));
        }
        var files = new Dictionary<string, JsonObject>(StringComparer.Ordinal)
        {
            [GearLayersConfig.LayersFile] = Fixture("gear-layers-toy.json"),
            [GearDetailsConfig.ArmorFileName] = Fixture("gear-details-armor-toy.json"),
            [OutfitsFile] = Fixture("gear-outfits-toy.json"),
            [FitFile] = Fixture("gear-fit-toy.json"),
        };
        edit?.Invoke(files);
        foreach (var (name, json) in files)
            File.WriteAllText(Path.Combine(defs.FullName, name), json.ToJsonString());
        var details = GearDetailsConfig.Load(dir.FullName).Config;
        var looks = GearLooksConfig.Load(dir.FullName).Config;
        var (cfg, warning, notices) = GearLayersConfig.Load(dir.FullName);
        GearLayersCatalog? catalog = null;
        var all = notices.ToList();
        if (cfg is not null)
        {
            var (cat, created) = GearLayersCatalog.Create(cfg, KitCatalog.Load(dir.FullName).Config, details, looks);
            catalog = cat;
            all.AddRange(created);
        }
        return new LayerToy(dir, catalog, details, looks, warning, all);
    }

    private static JsonObject Fixture(string name) => JsonNode.Parse(File.ReadAllText(KitCatalogTests.FixturePath(name)))!.AsObject();

    public void Dispose()
    {
        try
        {
            _dir.Delete(recursive: true);
        }
        catch (IOException)
        {
            // A scratch directory a scanner still holds is left for the OS to clear; the test's verdict does not depend on it.
        }
    }
}
