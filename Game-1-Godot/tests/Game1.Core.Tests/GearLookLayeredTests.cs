using System.Reflection;
using System.Text.Json.Nodes;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Visual.Tests;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Core.Tests;

/// <summary>
/// THE TOY LAYERED ARMOR (AR1b's fixture; spec 3.8, 4.8). A small gear-layers config built IN CODE from spec 3.8.1's
/// regions and 3.8.19.2's archetype rows (the numbers the spec prints), with toy outfits over them, and the SHIPPED detail
/// library given toy idioms over its shared kits. WHY IN CODE: the armor's row readers and its toy files are AR1a's,
/// written in parallel (spec 14.1.4), so a test that needs them is an Armor=Gate case run at SC-AR1; everything the layered
/// look functions do that does not read a weight row (Archetype.AtWeight, AR1a's) is tested here against data this file
/// owns, so it runs in every suite now. The weightless archetypes are read as their one row by the composer itself (spec
/// 3.8.19.2: a weight row exists only where an archetype is worn by more than one weight).
/// <para>THE TOY IS SPEC-COMPLETE WHERE THE LINTS LOOK (ARfix1, request AR/1). AR1a's catalog runs every data lint in
/// <see cref="GearLayersCatalog.Create"/>, and every clean toy asserts it raises NO notice, so the toy carries what the
/// lints read: every region of spec 3.8.1 (the body tiles, T44), each stratum's own <c>deltaMax</c> (3.8.19.2, D117: the
/// gambeson's 0.034 is in range because the soft stratum says so, never because a test reads its delta as the ceiling),
/// the worn stratum forming patches only (a strap is trim, 3.8.3), and every archetype a row, an idiom or
/// <c>holsterWear</c> names (T91, D184). A lint that names the toy is then a defect of the code under test, never noise a
/// test learned to ignore.</para>
/// </summary>
internal static class LayeredToy
{
    public static JsonObject J(string json) => (JsonObject)JsonNode.Parse(json)!;

    private static RegionRow Part(string id, string host, double s0, double s1, double? a0 = null, double? a1 = null, bool flex = false,
                                  string? rides = null, params RegionCompanion[] with)
        => new(id, host, false, new RegionBound(s0, null), new RegionBound(s1, null), a0 is null ? null : (a0.Value, a1!.Value),
               rides, flex, false, with);

    private static RegionRow Blob(string id, string host, double y0, string? lo, double y1, string? hi, double? a0 = null, double? a1 = null,
                                  bool opening = false, string? rides = null, params RegionCompanion[] with)
        => new(id, host, true, new RegionBound(y0, lo), new RegionBound(y1, hi), a0 is null ? null : (a0.Value, a1!.Value),
               rides, false, opening, with);

    /// <summary>
    /// Spec 3.8.1's regions, row for row (the canonical body), both sides of every .X region written out the way AR1a's
    /// reader writes them (<c>GearLayersConfig.ReadRegion</c>): a sided limb keeps its theta as written (90 is the outer
    /// face on either arm), an unsided host (the torso, the head) has its arc mirrored to 360 - theta for <c>.L</c>
    /// (<c>flank.L</c> 255..285, <c>temple.L</c> 240..300), and a sided <c>rides</c> or companion takes the side.
    /// <see cref="ToyFiles"/> writes the same table as the file does, and
    /// <see cref="GearLookLayeredTests.TheToyFilesMirrorTheCodeToyRowForRow"/> holds the two equal through the reader.
    /// </summary>
    public static IReadOnlyDictionary<string, RegionRow> Regions()
    {
        var r = new List<RegionRow>
        {
            Part("hips", "torso", 0.00, 0.28, rides: "spine.0"), Part("waist", "torso", 0.28, 0.38, flex: true),
            Part("belly", "torso", 0.38, 0.55, -75, 75, rides: "spine.1"), Part("chest", "torso", 0.55, 0.93, -75, 75, rides: "spine.2"),
            Part("flank.R", "torso", 0.38, 0.62, 75, 105, rides: "spine.1"), Part("flank.L", "torso", 0.38, 0.62, 255, 285, rides: "spine.1"),
            Part("axilla.R", "torso", 0.62, 0.93, 75, 105, flex: true), Part("axilla.L", "torso", 0.62, 0.93, 255, 285, flex: true),
            Part("back.lower", "torso", 0.38, 0.55, 105, 255, rides: "spine.1"), Part("back.upper", "torso", 0.55, 0.93, 105, 255, rides: "spine.2"),
            Part("gorget", "torso", 0.93, 1.00, rides: "spine.2", with: new RegionCompanion("neck", false, (0.0, 0.30), null)),
            Part("throat", "neck", 0.30, 0.70, flex: true), Part("nape", "neck", 0.70, 1.00, rides: "neck.0"),
            // The head (a blob: height y on @head, longitude phi with 0 the front and 90 the right). The face is the
            // opening; the jaw runs from the blob's bottom to y -0.100 and shells the jaw part with it.
            Blob("crown", "head", 0.030, null, 0, "apex", rides: "head.0"),
            Blob("brow", "head", -0.010, null, 0.030, null, -60, 60, rides: "head.0"),
            Blob("face", "head", -0.100, null, -0.010, null, -50, 50, opening: true),
            Blob("occiput", "head", -0.100, null, 0.030, null, 120, 240, rides: "head.0"),
            Blob("jaw", "head", 0, "bottom", -0.100, null, rides: "jaw.0", with: new RegionCompanion("jaw", false, null, null)),
        };
        foreach (var side in new[] { "R", "L" })
        {
            var right = side == "R";
            r.Add(Part("traps." + side, "traps." + side, 0.00, 1.00, rides: "spine.2"));
            // The head's sided regions, mirrored on the unsided blob: temple 60..120 and cheek 50..120 on the right.
            r.Add(Blob("temple." + side, "head", -0.010, null, 0.030, null, right ? 60 : 240, right ? 120 : 300, rides: "head.0"));
            r.Add(Blob("cheek." + side, "head", -0.100, null, -0.010, null, right ? 50 : 240, right ? 120 : 310, rides: "head.0"));
            var arm = "arm." + side;
            r.Add(Part("shoulderCap." + side, arm, 0.00, 0.20, -70, 200, rides: arm + ".0", with: new RegionCompanion("deltoid." + side, false, null, null)));
            r.Add(Part("armpit." + side, arm, 0.00, 0.20, 200, 290, flex: true));
            r.Add(Part("upperArm." + side, arm, 0.20, 0.40, rides: arm + ".0"));
            r.Add(Part("elbow.out." + side, arm, 0.40, 0.52, 45, 225, rides: arm + ".1"));
            r.Add(Part("elbow.pit." + side, arm, 0.40, 0.52, 225, 405, flex: true));
            r.Add(Part("forearm." + side, arm, 0.52, 0.86, rides: arm + ".1"));
            r.Add(Part("wrist." + side, arm, 0.86, 1.00, rides: arm + ".2"));
            r.Add(Blob("hand." + side, "hand." + side, 0, "bottom", 0, "apex", rides: arm + ".2"));
            var leg = "leg." + side;
            r.Add(Part("groin." + side, leg, 0.00, 0.12, 200, 290, flex: true));
            r.Add(Part("thigh." + side, leg, 0.00, 0.40, -70, 200, rides: leg + ".0"));
            r.Add(Part("thigh.inner." + side, leg, 0.12, 0.40, 200, 290, rides: leg + ".0"));
            r.Add(Part("knee." + side, leg, 0.40, 0.52, -90, 90, rides: leg + ".1"));
            r.Add(Part("knee.pit." + side, leg, 0.40, 0.52, 90, 270, flex: true));
            r.Add(Part("shin." + side, leg, 0.52, 0.80, rides: leg + ".1"));
            r.Add(Part("ankle." + side, leg, 0.80, 0.90, rides: leg + ".2"));
            r.Add(Part("foot." + side, leg, 0.90, 1.00, rides: leg + ".2", with: new RegionCompanion("foot." + side, true, null, null)));
        }
        return r.ToDictionary(x => x.Id, StringComparer.Ordinal);
    }

    /// <summary>Spec 3.8.1's six groups (<c>arm.X</c>, <c>leg.X</c> and <c>head</c> are every region of that part or
    /// blob), so a selector naming one covers what the spec's does: the cowl's <c>head</c> is the whole head.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Groups() => new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
    {
        ["back"] = new[] { "back.lower", "back.upper" },
        ["elbow.X"] = new[] { "elbow.out.X", "elbow.pit.X" },
        ["torso"] = new[] { "hips", "waist", "belly", "chest", "flank.*", "axilla.*", "back.lower", "back.upper" },
        ["arm.X"] = new[] { "shoulderCap.X", "armpit.X", "upperArm.X", "elbow.out.X", "elbow.pit.X", "forearm.X", "wrist.X" },
        ["leg.X"] = new[] { "groin.X", "thigh.X", "thigh.inner.X", "knee.X", "knee.pit.X", "shin.X", "ankle.X", "foot.X" },
        ["head"] = new[] { "crown", "brow", "temple.*", "face", "cheek.*", "occiput", "jaw" },
    };

    /// <summary>One stratum row at the spec's numbers: its default <paramref name="delta"/> and its own
    /// <paramref name="deltaMax"/> (spec 3.8.19.2; a row that prints none takes its delta, the Default column), never one
    /// number for both, because the range lint (T44, D117) reads the ceiling and a toy that typed delta as the ceiling
    /// would put the gambeson's printed 0.034 out of its own stratum.</summary>
    internal static StratumRow Stratum(string word, int ord, double delta, double deltaMax, string[] kinds, bool flex, string joints,
                                       params (string Key, string Idiom)[] idiom)
        => new(word, ord, kinds, delta, null, deltaMax, flex, joints,
               idiom.ToDictionary(x => x.Key, x => x.Idiom, StringComparer.Ordinal), word == "mail" ? "mail" : null);

    /// <summary>Spec 3.8.19.2's strata: soft 0.014 up to 0.034, mail 0.010 up to 0.012, rigid 0.012 up to 0.016, over
    /// 0.008 up to 0.016 (panels split at the knee); body, under, trim and worn as printed (no ceiling of their own; the
    /// toy types trim's 0.015, the one number the shipped file references). Worn forms patches only: the pack's straps
    /// are trim (spec 3.8.3, AR1a's reader refuses a worn strap).</summary>
    public static IReadOnlyDictionary<string, StratumRow> Strata() => new[]
    {
        Stratum("body", 0, 0, 0, Array.Empty<string>(), true, "cross"),
        Stratum("under", 1, 0, 0, Array.Empty<string>(), true, "cross"),
        Stratum("soft", 2, 0.014, 0.034, new[] { "shell", "headShell", "hang" }, true, "cross", ("quilted", "padded"), ("leather", "light"), ("*", "cloth")),
        Stratum("mail", 3, 0.010, 0.012, new[] { "shell", "hang" }, true, "cross", ("*", "mail")),
        Stratum("rigid", 4, 0.012, 0.016, new[] { "patch", "cop", "lames", "headShell", "hang" }, false, "stop", ("metal", "plate"), ("leather", "leatherPlate"), ("*", "plate")),
        Stratum("over", 5, 0.008, 0.016, new[] { "shell", "hang", "headShell", "drape" }, true, "panelSplit", ("headShell", "hood"), ("*", "robes")),
        Stratum("trim", 6, 0.015, 0.015, new[] { "band", "strap" }, true, "cross", ("leather", "light"), ("*", "plate")),
        Stratum("worn", 7, 0.006, 0.006, new[] { "patch" }, true, "cross"),
    }.ToDictionary(s => s.Word, StringComparer.Ordinal);

    private static Archetype A(string id, string kind, string stratum, string geometry, params string[] cover)
        => A(id, kind, stratum, 0, geometry, cover);

    private static Archetype A(string id, string kind, string stratum, int ply, string geometry, params string[] cover)
        => new(id, kind, stratum, ply, null, cover, J(geometry), new Dictionary<string, JsonObject>(StringComparer.Ordinal));

    /// <summary>Spec 3.8.19.2's archetypes the toy outfits wear, at the spec's numbers. <c>cop.shoulder.X</c> and
    /// <c>trim.belt</c> carry their weight rows (they are only composed by the Armor=Gate cases). <c>trim.baldric</c> and
    /// <c>trim.frog</c> are the two holster straps <see cref="HolsterWearRow.Defaults"/> names (D184): the toy carries
    /// them so its <c>holsterWear</c> resolves (T91), and no toy outfit wears them.</summary>
    public static IReadOnlyDictionary<string, Archetype> Assets()
    {
        var list = new List<Archetype>
        {
            A("soft.arming", "shell", "soft", """{ "delta": 0.016, "material": "cloth_padded" }""",
              "torso", "shoulderCap.*", "armpit.*", "upperArm.*", "elbow.*:0.40-0.48"),
            A("soft.gambeson", "shell", "soft",
              """{ "material": "family", "deltaKeys": { "torso": [[0, 0.028], [0.5, 0.034], [1, 0.030]], "arm.X": [[0, 0.022], [0.55, 0.022]] }, "relief": { "arm.X": { "roll": [[0, 0.030], [0.07, 0.036], [0.14, 0.004]], "puff": [[0.14, 0.004], [0.30, 0.020], [0.44, 0.004], [0.55, 0]] } } }""",
              "torso", "gorget", "shoulderCap.*", "armpit.*", "part:arm.*:0.00-0.55"),
            A("mail.hauberk", "shell", "mail", """{ "delta": 0.010, "material": "item" }""",
              "torso", "gorget", "shoulderCap.*", "armpit.*", "part:arm.*:0.00-0.82"),
            A("mail.skirt", "hang", "mail", 1,
              """{ "material": "item", "hanger": "trim.belt:edge.lower", "sides": [0, 60, 180], "top": 0.52, "length": 0.24, "width": 0.10, "thick": 0.008, "flare": { "0": 4, "60": 14, "180": 4 }, "standoff": { "0": 0.010, "60": 0.030, "180": 0.010 } }"""),
            A("rigid.cuirass", "patch", "rigid", """{ "delta": 0.012, "material": "item", "shape": [[0.38, 0.027], [0.55, 0.035], [0.75, 0.049], [0.93, 0.041]] }""",
              "chest", "belly", "back", "flank.*"),
            A("rigid.fauld", "lames", "rigid", """{ "material": "item", "span": ["torso", 0.18, 0.40, 0, 360], "n1": 2, "flare": 0.011, "hanger": "rigid.cuirass:edge.hem" }"""),
            A("lames.shoulder.X", "lames", "rigid", 1,
              """{ "material": "item", "span": ["arm.X", 0.20, 0.35, -70, 200], "n1": 1, "flare": 0.020, "hanger": "cop.shoulder.X:edge.lower" }"""),
            A("over.robe", "shell", "over", """{ "delta": 0.016, "material": "cloth", "relief": { "arm.X": { "bell": [[0, 0], [0.45, 0.004], [0.75, 0.034]] } } }""",
              "torso", "shoulderCap.*", "armpit.*", "part:arm.*:0.00-0.75"),
            A("over.gugel", "shell", "over", 1, """{ "delta": 0.008 }""", "gorget", "shoulderCap.*:0.00-0.10"),
            A("over.tabard", "shell", "over", 1, """{ "delta": 0.008, "material": "cloth", "tint": "faction" }""",
              "part:torso:0.00-0.93@-40..40", "part:torso:0.00-0.93@140..220"),
            A("trim.band", "band", "trim", """{ "d": 0.016, "material": "item" }"""),
            A("rigid.breastplate", "patch", "rigid", """{ "delta": 0.012, "material": "item" }""", "chest@-60..60"),
            A("soft.hose.X", "shell", "soft", """{ "delta": 0.014, "material": "cloth" }""", "part:leg.X:0.00-0.88"),
            // The holster straps (spec 3.8.19.2): the baldric's seats over the right shoulder's front, CENTRE-BACK at torso
            // s 0.70 and the left hip, with the back holster point on its outer face; the frog a loop of three seats hung
            // from the belt at the hip holster.hipAt names.
            A("trim.baldric", "strap", "trim",
              """{ "material": "leather", "seats": ["traps.R@-30..30", { "part": "torso", "s": 0.70, "theta": 180 }, "hips@-120..-60"], "publishes": { "point.holster.back": { "part": "torso", "s": 0.62, "theta": 180, "face": "outer" } } }"""),
            A("trim.frog", "strap", "trim",
              """{ "material": "leather", "seats": { "loop": 3, "hanger": "trim.belt:edge.lower", "at": "holster.hipAt" }, "publishes": { "point.holster.hip": { "face": "outer" } } }"""),
        };
        list.Add(new Archetype("over.cowl", "headShell", "over", 0, null, Array.Empty<string>(),
                               J("""{ "delta": 0.016, "material": "family", "size": "R+(0.045,0.045,0.045)", "cut": ["face"], "state": "up", "group": { "up": "hood", "down": null } }"""),
                               new Dictionary<string, JsonObject>(StringComparer.Ordinal))
        {
            CoverByState = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
            {
                ["up"] = new[] { "head", "nape", "throat" },
                ["down"] = new[] { "gorget" },
            },
        });
        list.Add(new Archetype("cop.shoulder.X", "cop", "rigid", 0, null, Array.Empty<string>(), J("""{ "region": "shoulderCap.X" }"""),
                               new Dictionary<string, JsonObject>(StringComparer.Ordinal)
                               {
                                   ["light"] = J("""{ "material": "leather", "cover": ["shoulderCap.X@-70..150"], "crown": 0.040 }"""),
                                   ["medium"] = J("""{ "material": "leather", "cover": ["shoulderCap.X@-40..150"], "crown": 0.030 }"""),
                                   ["heavy"] = J("""{ "material": "item", "crown": 0.060 }"""),
                               }));
        list.Add(new Archetype("trim.belt", "band", "trim", 0, null, Array.Empty<string>(), J("""{ "part": "torso" }"""),
                               new Dictionary<string, JsonObject>(StringComparer.Ordinal)
                               {
                                   ["robes"] = J("""{ "material": "cloth", "w": 0.060, "d": 0.018 }"""),
                                   ["light"] = J("""{ "material": "leather", "w": 0.045, "d": 0.016 }"""),
                                   ["medium"] = J("""{ "material": "leather", "w": 0.040, "d": 0.016 }"""),
                                   ["heavy"] = J("""{ "material": "item", "w": 0.040, "d": 0.016 }"""),
                               }));
        return list.ToDictionary(a => a.Id, StringComparer.Ordinal);
    }

    public static WearEntry W(string asset, string? placement = null, string? overrides = null)
        => new(asset, placement is null ? new JsonObject() : J(placement), overrides is null ? new JsonObject() : J(overrides));

    private static OutfitRow Outfit(string slot, string id, string baseMaterial, double? splay, string idiom, WearEntry[] wear,
                                    Dictionary<int, OutfitStep>? steps = null, OutfitVariant[]? variants = null)
        => new(slot, id, baseMaterial, splay, idiom, null, wear, steps ?? new Dictionary<int, OutfitStep>(), variants ?? Array.Empty<OutfitVariant>(),
               new Dictionary<string, IReadOnlyDictionary<int, string>>(StringComparer.Ordinal), "gear-outfits-toy.json");

    private static OutfitStep Step(WearEntry[]? add = null, string[]? remove = null, Dictionary<string, JsonObject>? set = null)
        => new(add ?? Array.Empty<WearEntry>(), remove ?? Array.Empty<string>(), set ?? new Dictionary<string, JsonObject>(StringComparer.Ordinal));

    /// <summary>The toy heavy chest (spec 3.8.9 without its two weight-row archetypes, which the gate case adds).</summary>
    public static OutfitRow Heavy(bool withWeightRows = false)
    {
        var wear = new List<WearEntry>
        {
            W("soft.arming"),
            W("mail.hauberk", """{ "cover": ["torso", "gorget", "shoulderCap.*", "armpit.*", "upperArm.*"] }"""),
            W("mail.skirt", """{ "ply": 1, "length": 0.14, "sides": [0, 45, 90, 135, 180] }"""),
            W("rigid.cuirass"), W("rigid.fauld"), W("lames.shoulder.X"),
        };
        if (withWeightRows)
        {
            wear.Add(W("cop.shoulder.X"));
            wear.Add(W("trim.belt", """{ "s": 0.10 }"""));
        }
        return Outfit("chestplate", "heavy", "item", 12.5, "plate", wear.ToArray(),
            new Dictionary<int, OutfitStep>
            {
                [2] = Step(add: new[] { W("trim.band", """{ "part": "neck", "s": 0.10, "w": 0.20 }""") }),
                [3] = Step(set: new Dictionary<string, JsonObject> { ["mail.hauberk"] = J("""{ "coverAdd": ["part:arm.*:0.40-0.55"] }""") }),
            },
            new[]
            {
                new OutfitVariant("v0", 1, Array.Empty<WearEntry>(), Array.Empty<string>(), new Dictionary<string, JsonObject>()),
                new OutfitVariant("v1", 4, Array.Empty<WearEntry>(), new[] { "sig4:ridge.flute@rigid.cuirass" }, new Dictionary<string, JsonObject>()),
            });
    }

    public static IReadOnlyDictionary<string, IReadOnlyDictionary<string, OutfitRow>> Outfits(bool withWeightRows = false)
        => new Dictionary<string, IReadOnlyDictionary<string, OutfitRow>>(StringComparer.Ordinal)
        {
            ["chestplate"] = new Dictionary<string, OutfitRow>(StringComparer.Ordinal)
            {
                ["heavy"] = Heavy(withWeightRows),
                ["padded"] = Outfit("chestplate", "padded", "cloth_padded", 7.5, "padded", new[] { W("soft.gambeson") }),
                ["mail"] = Outfit("chestplate", "mail", "item", 9, "mail", new[] { W("soft.arming"), W("mail.hauberk") }),
                ["robes"] = Outfit("chestplate", "robes", "cloth", 3, "robes", new[] { W("over.robe") }),
            },
            ["helmet"] = new Dictionary<string, OutfitRow>(StringComparer.Ordinal)
            {
                ["robes"] = Outfit("helmet", "robes", "cloth", null, "hood", new[] { W("over.cowl") }),
            },
            ["leggings"] = new Dictionary<string, OutfitRow>(StringComparer.Ordinal)
            {
                ["light"] = Outfit("leggings", "light", "cloth", null, "cloth", new[] { W("soft.hose.X") }),
            },
        };

    public static GearLayersConfig Config(bool withWeightRows = false, LayeringRow? layering = null) => new()
    {
        LayersVersion = 1, Strata = Strata(), Layering = layering ?? LayeringRow.Defaults, Regions = Regions(), Groups = Groups(),
        Kinds = new Dictionary<string, JsonObject>(StringComparer.Ordinal), Assets = Assets(), Outfits = Outfits(withWeightRows),
        Fit = new Dictionary<string, RaceLayerFit>(StringComparer.Ordinal),
        Hide = new[]
        {
            new KitHideRule("group:hood", new[] { "group:hair.top", "group:hair.tail" }, null),
            new KitHideRule("asset:over.cowl@up", new[] { "asset:over.cowl@down" }, null),
        },
        Budgets = LayerBudgets.Defaults,
        Props = new Dictionary<string, string>(StringComparer.Ordinal) { ["faction.tabard"] = "over.tabard" },
        HolsterWear = HolsterWearRow.Defaults, Files = Array.Empty<string>(),
    };

    private static ModuleCall Call(string json)
        => SelectorParser.ParseCall(J(json), out var error) ?? throw new InvalidOperationException(error);

    private static IdiomRow Idiom(string id, string edges, string[] surface, string[]? sil3 = null, string[]? sig4 = null)
    {
        static IdiomEntry Entry(string json)
        {
            var o = J(json);
            return o.ContainsKey("asset") ? new IdiomEntry(null, o) : new IdiomEntry(Call(json), null);
        }
        return new IdiomRow(id, J(edges).ToDictionary(kv => kv.Key, kv => kv.Value!.GetValue<string>(), StringComparer.Ordinal),
                            surface.Select(Call).ToList(), (sil3 ?? Array.Empty<string>()).Select(Entry).ToList(),
                            (sig4 ?? Array.Empty<string>()).Select(Entry).ToList(), "magenta");
    }

    /// <summary>The shipped detail library (gear-details.json) with toy idioms over its shared kits and the spec's tag
    /// rows (3.8.17).</summary>
    public static readonly Lazy<GearDetailsConfig> Library = new(() =>
    {
        var (shipped, warning, _) = GearDetailsConfig.Load(LookTestKit.Root);
        Assert.Null(warning);
        var lib = shipped!;
        var idioms = new[]
        {
            Idiom("plate", """{ "hem": "edge.metal", "collar": "edge.metal", "armhole": "edge.metal", "lower": "edge.metal.lower" }""",
                  new[] { """{ "m": "ridge", "variant": "medial", "from": 2, "host": { "asset": "rigid.cuirass" }, "at": "face.outer" }""" },
                  sil3: new[] { """{ "m": "edgeProfile", "variant": "cusp", "host": { "stratum": "rigid" }, "at": "edge.lower.*" }""" },
                  sig4: new[] { """{ "m": "ridge", "variant": "flute", "host": { "stratum": "rigid" }, "at": "face.outer" }""" }),
            Idiom("padded", """{ "hem": "edge.leather", "cuff": "edge.leather", "collar": "edge.leather" }""", Array.Empty<string>()),
            Idiom("mail", """{ "hem": "edge.leather", "cuff": "edge.leather" }""", Array.Empty<string>()),
            Idiom("light", """{ "hem": "edge.leather", "cuff": "edge.leather" }""", Array.Empty<string>()),
            Idiom("cloth", """{ "hem": "edge.leather" }""", Array.Empty<string>()),
            Idiom("leatherPlate", """{ "lower": "edge.leather" }""", Array.Empty<string>()),
            Idiom("robes", """{ "hem": "edge.leather", "cuff": "edge.leather" }""", Array.Empty<string>(),
                  sil3: new[] { """{ "asset": "over.cowl", "state": "down", "slot": "chestplate" }""" }),
            Idiom("hood", """{ "opening": "edge.leather" }""", Array.Empty<string>(),
                  sil3: new[] { """{ "asset": "over.gugel", "slot": "helmet" }""" }),
        }.ToDictionary(i => i.Id, StringComparer.Ordinal);
        var tags = new[]
        {
            new TagDetailRow("token:studded", "module", ("material", "leather"), Call("""{ "m": "rivet", "variant": "stud", "at": "face.outer" }"""), null, 0),
            new TagDetailRow("tag:flexible", "paramShift", ("kind", "lames"), null, "n1", 1),
            // Spec 3.8.17's row (and 3.8.19.3's text): the reinforced bands on the lower third of a rigid host's outer face,
            // its own module, never a copy of an idiom call (the plate idiom's medial ridge is already on the cuirass).
            new TagDetailRow("token:reinforced", "module", ("stratum", "rigid"),
                             Call("""{ "m": "a.segment", "variant": "bands", "at": "face.outer", "params": { "vSpan": [0.0, 0.33] } }"""), null, 0),
        };
        return new GearDetailsConfig
        {
            DetailVersion = lib.DetailVersion, Depths = lib.Depths, Tiers = lib.Tiers, Finish = lib.Finish, InkRoles = lib.InkRoles,
            ByMaterial = lib.ByMaterial, Surfaces = lib.Surfaces, Patterns = lib.Patterns, Motifs = lib.Motifs, Modules = lib.Modules,
            TrimKits = lib.TrimKits, KeepOuts = lib.KeepOuts, Levels = lib.Levels, Budgets = lib.Budgets, Idioms = idioms,
            TagDetails = tags, HeldBudgets = lib.HeldBudgets, Notices = Array.Empty<string>(),
        };
    });

    public static GearLayersCatalog Catalog(bool withWeightRows = false, LayeringRow? layering = null)
    {
        var (catalog, notices) = GearLayersCatalog.Create(Config(withWeightRows, layering), LookTestKit.Kit(), Library.Value);
        Assert.Empty(notices);
        return catalog;
    }

    /// <summary>The shipped look context on the layered path over the toy armor (spec 14.1.2.7: a test chooses its path).</summary>
    public static LookContext Ctx(GearLayersCatalog? catalog = null, GearPathMode path = GearPathMode.Layered)
        => LookTestKit.Shipped.Value.WithPaths(path, HeldPathMode.Legacy, Library.Value, catalog ?? Catalog());

    public static EquipmentItem Iron(string slot = "chestplate", string family = "heavy", int tier = 2, string material = "iron")
        => LookTestKit.Preview(slot, family, tier, material);

    public static LayeredOutfit Compose(string outfit, int step, int variant = -1, string slot = "chestplate", string material = "iron",
                                        LookContext? ctx = null, EquipmentItem? item = null)
        => GearLayers.Compose(item ?? Iron(slot, outfit, step, material), slot, outfit, step, variant, material, KitCatalog.Planoman, ctx ?? Ctx());

    public static LayeredLook Look(params LayeredOutfit[] outfits) => GearLayers.Resolve(outfits, Catalog().Config);
}

/// <summary>
/// The layered look functions (AR1b; spec 4.8, 3.8.7, 3.8.9; D123, D170, D174, D177, D183): the composer, the coverage
/// algebra, the placement text, GearLook's and LookOutfit's layered branches, the reflection rule and the base-material
/// lookup. Each case names the defect it would catch.
/// </summary>
public class GearLookLayeredTests(ITestOutputHelper output)
{
    /// <summary>A placement value as a key writes it (three decimals, half away from zero, never -0.000).</summary>
    private static string P3(double v)
        => (Math.Round(v, 3, MidpointRounding.AwayFromZero) + 0.0).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);

    public static IEnumerable<object[]> ShippedArmor => new[]
    {
        new object[] { "chestplate", "leather_tunic" }, new object[] { "chestplate", "iron_chestplate" },
        new object[] { "helmet", "steel_helm" }, new object[] { "leggings", "steel_leggings" },
        new object[] { "boots", "iron_boots" }, new object[] { "gauntlets", "iron_studded_gauntlets" },
    };

    // ---- the reflection rule (fact 160, RV4R2-20) -------------------------------------------------------------------

    /// <summary>The methods four reflection sites reach by name and arity, and the visibility each needs. A second method
    /// of one of these names (an overload of a reflected arity, or a second PUBLIC Finish, which turns PeopleKitTests'
    /// GetMethod into AmbiguousMatchException) compiles cleanly and fails only when a probe runs.</summary>
    private static readonly (Type Type, string Name, (int Arity, bool Public)[] Expected)[] Reflected =
    {
        (typeof(LookContext).Assembly.GetType("Game1.Core.Looks.LookOutfit")!, "Finish", new[] { (3, true), (6, false) }),
        (typeof(GearLook), "MapFamily", new[] { (9, false) }),
        (typeof(LookContext).Assembly.GetType("Game1.Core.Looks.LookRace")!, "Pieces", new[] { (4, true) }),
        (typeof(LookContext).Assembly.GetType("Game1.Core.Looks.LookRace")!, "WingYield", new[] { (2, true) }),
    };

    /// <summary>The methods of <paramref name="name"/> on <paramref name="type"/> against the frozen list: "" when they are
    /// exactly that list (arity and visibility), else what differs.</summary>
    internal static string SignatureDrift(Type type, string name, (int Arity, bool Public)[] expected)
    {
        var found = type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
                        .Where(m => m.Name == name).Select(m => (m.GetParameters().Length, m.IsPublic)).OrderBy(x => x).ToArray();
        var want = expected.OrderBy(x => x).ToArray();
        return found.SequenceEqual(want) ? "" : $"{type.Name}.{name}: found [{string.Join(", ", found)}], frozen [{string.Join(", ", want)}]";
    }

    [Fact]
    public void TheReflectedLookStepsKeepTheirArityAndVisibility()
    {
        foreach (var (type, name, expected) in Reflected) Assert.Equal("", SignatureDrift(type, name, expected));
        // The layered branch is a method of ANOTHER name, so no reflection site can see it.
        Assert.NotNull(Reflected[0].Type.GetMethod("FinishLayered", BindingFlags.NonPublic | BindingFlags.Static));
    }

    /// <summary>Shown to fail: a fixture type with an overload of a reflected name and arity is refused.</summary>
    [Fact]
    public void TheSignaturePinIsRedOnAFixtureOverload()
    {
        Assert.NotEqual("", SignatureDrift(typeof(FixtureWithOverload), "Finish", new[] { (3, true), (6, false) }));
        Assert.Equal("", SignatureDrift(typeof(FixtureFrozen), "Finish", new[] { (3, true), (6, false) }));
    }

    private static class FixtureFrozen
    {
        public static int Finish(int a, int b, int c) => a + b + c;
        internal static int Finish(int a, int b, int c, int d, int e, int f) => a + b + c + d + e + f;
    }

    private static class FixtureWithOverload
    {
        public static int Finish(int a, int b, int c) => a + b + c;
        internal static int Finish(int a, int b, int c, int d, int e, int f) => a + b + c + d + e + f;
        public static int Finish(int a, int b, int c, int d, int e, int f, int g) => a + b + c + d + e + f + g;
    }

    // ---- the legacy path is untouched (T84) ----------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(ShippedArmor))]
    public void TheLegacyPathIgnoresTheLayeredConfig(string slot, string itemId)
    {
        var item = LookTestKit.Item(itemId);
        var shipped = GearLook.For(item, slot, LookTestKit.Shipped.Value);
        var legacy = GearLook.For(item, slot, LayeredToy.Ctx(path: GearPathMode.Legacy));
        Assert.Equal(shipped.Pieces, legacy.Pieces);
        Assert.Equal(shipped.Notices, legacy.Notices);
        Assert.False(legacy.Layered);
        Assert.Equal("", legacy.StructureKey);
        Assert.All(legacy.Pieces, p => Assert.Null(p.Source));
    }

    [Fact]
    public void BaseMaterialOfIsTheKitFamilysOnLegacyAndTheOutfitsOnLayered()
    {
        var ctx = LookTestKit.Shipped.Value;
        foreach (var (slot, fams) in ctx.Kit.Families)
            foreach (var (family, f) in fams)
            {
                Assert.Equal(f.BaseMaterial, GearLook.BaseMaterialOf(slot, family, ctx));
                Assert.Equal(f.BaseMaterial, GearLook.BaseMaterialOf(slot, family, ctx.Kit));
            }
        Assert.Null(GearLook.BaseMaterialOf("chestplate", "no-such-family", ctx));
        // On the layered path the outfit's own base material answers (the toy padded outfit: cloth_padded).
        Assert.Equal("cloth_padded", GearLook.BaseMaterialOf("chestplate", "padded", LayeredToy.Ctx()));
        Assert.Equal("item", GearLook.BaseMaterialOf("chestplate", "heavy", LayeredToy.Ctx()));
    }

    // ---- the composer (spec 4.8, 3.8.9) ------------------------------------------------------------------------

    [Fact]
    public void TheToyHeavyChestComposesToTypedLayers()
    {
        var o = LayeredToy.Compose("heavy", 2);
        // C-3: the toy wears neither the belt its skirt hangs from nor the cops its shoulder lames hang from (both are
        // weight-row archetypes, composed only by the Armor=Gate case, which wears them and has no notice), so each piece
        // hanging from nothing is one notice, never silence. The fauld's hanger, the cuirass, is worn: no notice.
        Assert.Equal(new[]
        {
            "[layers] chestplate.heavy.mail.skirt: hanger 'trim.belt:edge.lower' is not worn in chestplate.heavy; it hangs from nothing (C-3, D113: a miss)",
            "[layers] chestplate.heavy.lames.shoulder.R: hanger 'cop.shoulder.R:edge.lower' is not worn in chestplate.heavy; it hangs from nothing (C-3, D113: a miss)",
            "[layers] chestplate.heavy.lames.shoulder.L: hanger 'cop.shoulder.L:edge.lower' is not worn in chestplate.heavy; it hangs from nothing (C-3, D113: a miss)",
        }, o.Notices);
        Assert.Equal("heavy", o.Weight);
        var rows = o.Layers.Select(l => $"{l.Stratum} p{l.Ply} {l.AssetId} {l.Kind} {l.Idiom} {l.Material}").ToList();
        Assert.Equal(new[]
        {
            "soft p0 soft.arming shell padded cloth_padded",
            "mail p0 mail.hauberk shell mail iron",
            "mail p1 mail.skirt hang mail iron",
            "rigid p0 rigid.cuirass patch plate iron",
            "rigid p0 rigid.fauld lames plate iron",
            "rigid p1 lames.shoulder.L lames plate iron",
            "rigid p1 lames.shoulder.R lames plate iron",
            "trim p0 trim.band band plate iron",
        }, rows);
        Assert.All(o.Layers, l => Assert.Equal(2, l.Tier));
        Assert.All(o.Layers, l => Assert.Equal("chestplate", l.EquipSlot));
        Assert.All(o.Layers, l => Assert.StartsWith("chestplate.heavy.", l.PieceId));
        // RA fix 2: the edge kit and the exposure-independent calls are kept apart, never one call in both.
        var cuirass = o.Layers.Single(l => l.AssetId == "rigid.cuirass");
        Assert.Contains(cuirass.EdgeKit, c => c.Module == "roll" && c.Selector == "edge.hem");
        Assert.Contains(cuirass.EdgeKit, c => c.Module == "roll" && c.Selector == "edge.armhole");
        Assert.Contains(cuirass.Details, c => c.Module == "ridge" && c.Variant == "medial");
        Assert.Empty(cuirass.Details.Select(ArmorSentence.CallText).Intersect(cuirass.EdgeKit.Select(ArmorSentence.CallText)));
        Assert.All(cuirass.EdgeKit.Concat(cuirass.Details), c => Assert.Equal(cuirass.PieceId, c.HostId));
        // RA fix 3: shells and patches hem every part they cover; lames never.
        Assert.Equal(new[] { "torso" }, cuirass.HemParts);
        Assert.Empty(o.Layers.Single(l => l.AssetId == "rigid.fauld").HemParts);
        Assert.Equal(new[] { "panel" }, o.Layers.Single(l => l.AssetId == "mail.skirt").HemParts);
        // The sided lames: each side's own span and its own side's hanger.
        var lr = o.Layers.Single(l => l.AssetId == "lames.shoulder.R");
        Assert.Equal("arm.R:0.200-0.350@-70.000..200.000", LayerCoverage.Text(lr.Cover));
        Assert.Equal("cop.shoulder.R:edge.lower", lr.Params["hanger"]!.GetValue<string>());
    }

    [Fact]
    public void TheTierLadderAddsCallsNeverBulk()
    {
        var t1 = LayeredToy.Compose("heavy", 1);
        var t2 = LayeredToy.Compose("heavy", 2);
        var t3 = LayeredToy.Compose("heavy", 3);
        var t4 = LayeredToy.Compose("heavy", 4, variant: 0);
        string Cuirass(LayeredOutfit o) => string.Join(",", o.Layers.Single(l => l.AssetId == "rigid.cuirass").Details.Select(ArmorSentence.CallText));
        Assert.DoesNotContain("ridge.medial", Cuirass(t1));                  // the medial ridge from T2 (from: 2)
        Assert.Contains("ridge.medial", Cuirass(t2));
        Assert.Contains("edgeProfile.cusp@edge.lower.*", Cuirass(t3));      // sil3 from step 3, on the outermost stratum's hosts
        Assert.Contains("ridge.flute", Cuirass(t4));                        // sig4 at step 4
        Assert.DoesNotContain("ridge.flute", Cuirass(t3));
        // Steps are cumulative: the neck band from step 2, the sleeve lengthened at step 3.
        Assert.DoesNotContain(t1.Layers, l => l.AssetId == "trim.band");
        Assert.Contains(t3.Layers, l => l.AssetId == "trim.band");
        string Hauberk(LayeredOutfit o) => LayerCoverage.Text(o.Layers.Single(l => l.AssetId == "mail.hauberk").Cover);
        Assert.DoesNotContain("arm.R:0.400-0.550", Hauberk(t2));
        Assert.Contains("arm.R:0.400-0.550", Hauberk(t3));
        // R3b: no thickness source moves with the step.
        foreach (var o in new[] { t2, t3, t4 })
            foreach (var l in o.Layers)
                Assert.Equal(t1.Layers.FirstOrDefault(x => x.AssetId == l.AssetId)?.Delta ?? l.Delta, l.Delta);
    }

    [Fact]
    public void AVariantRemovesOneResolvedSignatureCall()
    {
        var v0 = LayeredToy.Compose("heavy", 4, variant: 0);
        var v1 = LayeredToy.Compose("heavy", 4, variant: 1);
        Assert.Contains(v0.Layers.Single(l => l.AssetId == "rigid.cuirass").Details, c => c.Module == "ridge" && c.Variant == "flute");
        Assert.DoesNotContain(v1.Layers.Single(l => l.AssetId == "rigid.cuirass").Details, c => c.Module == "ridge" && c.Variant == "flute");
        Assert.Contains(v1.Layers.Single(l => l.AssetId == "rigid.fauld").Details, c => c.Module == "ridge" && c.Variant == "flute");
        // Below its minStep the variant does not apply.
        Assert.Equal(-1, LayeredToy.Compose("heavy", 3, variant: 1).Variant);
    }

    [Fact]
    public void AMissIsOneNoticeAndTheMarkedPlaceholderNeverASkippedEntry()
    {
        var cfg = LayeredToy.Config();
        var heavy = cfg.Outfits["chestplate"]["heavy"];
        var broken = heavy with { Wear = heavy.Wear.Append(LayeredToy.W("rigid.nosuch")).ToList() };
        var outfits = cfg.Outfits.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        outfits["chestplate"] = new Dictionary<string, OutfitRow>(StringComparer.Ordinal) { ["heavy"] = broken };
        var (catalog, _) = GearLayersCatalog.Create(Copy(cfg, outfits), LookTestKit.Kit(), LayeredToy.Library.Value);
        var o = LayeredToy.Compose("heavy", 2, ctx: LayeredToy.Ctx(catalog));
        Assert.Single(o.Notices, n => n.Contains("'rigid.nosuch'", StringComparison.Ordinal));
        var miss = Assert.Single(o.Layers, l => l.Kind == GearLayers.PlaceholderKind);
        Assert.Empty(miss.Cover);
        // GearLook draws it as the slot's marked band.
        var r = GearLook.For(LayeredToy.Iron(), "chestplate", LayeredToy.Ctx(catalog));
        Assert.Contains(r.Pieces, p => p.PieceId == GearLook.PlaceholderId("chestplate") && p.Source is null);
    }

    private static GearLayersConfig Copy(GearLayersConfig c, IReadOnlyDictionary<string, IReadOnlyDictionary<string, OutfitRow>> outfits)
        => With(c, outfits: outfits);

    private static GearLayersConfig With(GearLayersConfig c, IReadOnlyDictionary<string, StratumRow>? strata = null,
                                         IReadOnlyDictionary<string, Archetype>? assets = null,
                                         IReadOnlyDictionary<string, IReadOnlyDictionary<string, OutfitRow>>? outfits = null,
                                         IReadOnlyDictionary<string, RaceLayerFit>? fit = null) => new()
    {
        LayersVersion = c.LayersVersion, Strata = strata ?? c.Strata, Layering = c.Layering, Regions = c.Regions, Groups = c.Groups,
        Kinds = c.Kinds, Assets = assets ?? c.Assets, Outfits = outfits ?? c.Outfits, Fit = fit ?? c.Fit, Hide = c.Hide,
        Budgets = c.Budgets, Props = c.Props, HolsterWear = c.HolsterWear, Files = c.Files,
    };

    private static GearLayersCatalog CatalogOf(GearLayersConfig cfg)
    {
        var (catalog, notices) = GearLayersCatalog.Create(cfg, LookTestKit.Kit(), LayeredToy.Library.Value);
        Assert.Empty(notices);
        return catalog;
    }

    /// <summary>The catalog of a fixture that breaks a data lint ON PURPOSE: its notices must be exactly
    /// <paramref name="expected"/>, in the lint's order, so the fixture can neither hide a second breach nor pass once the
    /// lint stops naming its own.</summary>
    private static GearLayersCatalog CatalogAccepting(GearLayersConfig cfg, IReadOnlyList<string> expected)
    {
        var (catalog, notices) = GearLayersCatalog.Create(cfg, LookTestKit.Kit(), LayeredToy.Library.Value);
        Assert.NotEmpty(expected);
        Assert.Equal(expected, notices);
        return catalog;
    }

    /// <summary>
    /// A toy people fit with the Versyn's shape of K3 rules (spec 3.8.16) on the soft stratum: the torso becomes a
    /// harness, THEN the arms are taken off with no substitute. On the toy mail outfit the first rule leaves the arming
    /// coat its sleeves (so it is still worn when the harness replaces it), and the second empties it, so the coat is
    /// removed AFTER it was replaced: the exact path on which the carry must not read the removed draft.
    /// </summary>
    private static GearLayersConfig Substituting(GearLayersConfig cfg)
    {
        var assets = cfg.Assets.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        assets["trim.harness"] = new Archetype("trim.harness", "band", "trim", 0, null, Array.Empty<string>(),
                                               LayeredToy.J("""{ "d": 0.012, "material": "leather", "part": "torso", "s": 0.62, "w": 0.05 }"""),
                                               new Dictionary<string, JsonObject>(StringComparer.Ordinal));
        var fit = new RaceLayerFit(KitCatalog.Planoman, new Dictionary<string, string>(StringComparer.Ordinal),
            new[]
            {
                new StratumSubstitute("soft", new[] { "torso" }, "trim.harness", null),
                // The sleeves by their regions (shoulderCap.X brings its deltoid companion, which a part span of the arm
                // would leave behind as a sliver of coat).
                new StratumSubstitute("soft", new[] { "shoulderCap.*", "armpit.*", "upperArm.*", "elbow.*" }, null, null),
            },
            null, new Dictionary<string, IdiomDress>(StringComparer.Ordinal), Array.Empty<FitKeepOut>(), "whole",
            Array.Empty<KitHideRule>(), Array.Empty<string>(), new Dictionary<string, string>(StringComparer.Ordinal),
            new Dictionary<string, string>(StringComparer.Ordinal),
            new Dictionary<string, IReadOnlyDictionary<string, OutfitRow>>(StringComparer.Ordinal), "gear-fit-toy.json");
        return With(cfg, assets: assets,
                    fit: new Dictionary<string, RaceLayerFit>(StringComparer.Ordinal) { [KitCatalog.Planoman] = fit });
    }

    private static IEnumerable<string> KitText(LayerInstance l)
        => l.EdgeKit.Select(c => $"{c.Module}.{c.Variant}@{c.Selector}").OrderBy(x => x, StringComparer.Ordinal);

    /// <summary>
    /// K3 and D124: a substitute is dressed by the idiom of the asset it replaced, at the outfit's tier, even when a later
    /// rule removes that asset. The harness standing in for the arming coat takes the coat's idiom (padded) and the
    /// coat's edge kit, class for class, bound on its own piece. Shown to fail: with the carry read back from the replaced
    /// draft after step 5 (the first pass), the removed coat was never dressed and the harness had no idiom and no kit,
    /// with no notice.
    /// </summary>
    [Fact]
    public void ASubstituteCarriesTheIdiomOfTheAssetItReplacesEvenWhenTheRulesRemoveIt()
    {
        var arming = LayeredToy.Compose("mail", 2).Layers.Single(l => l.AssetId == "soft.arming");
        Assert.Equal("padded", arming.Idiom);
        Assert.NotEmpty(arming.EdgeKit);

        var o = LayeredToy.Compose("mail", 2, ctx: LayeredToy.Ctx(CatalogOf(Substituting(LayeredToy.Config()))));
        Assert.Empty(o.Notices);
        Assert.DoesNotContain(o.Layers, l => l.AssetId == "soft.arming");
        var harness = o.Layers.Single(l => l.AssetId == "trim.harness");
        Assert.Equal("padded", harness.Idiom);
        Assert.Equal(KitText(arming), KitText(harness));
        Assert.All(harness.EdgeKit, c => Assert.Equal(harness.PieceId, c.HostId));
        // The hauberk is not the rules' stratum: it keeps its own idiom, untouched.
        Assert.Equal("mail", o.Layers.Single(l => l.AssetId == "mail.hauberk").Idiom);
    }

    /// <summary>A replaced asset that resolves to no idiom (a fixture soft stratum whose map names leather only) gives the
    /// substitute none, and that is ONE notice naming both, never a silently plain harness. The fixture's map has no
    /// <c>*</c> on purpose, which T91's idiom-map rule names once per surface family the library's <c>byMaterial</c>
    /// gives and the map leaves unmapped (review 2): the catalog must raise exactly those lines and no other, typed here
    /// from the library's families, so the composer's notice is tested on a catalog whose only breach is the one made.</summary>
    [Fact]
    public void ASubstituteWhoseReplacedAssetHasNoIdiomIsOneNotice()
    {
        var cfg = Substituting(LayeredToy.Config());
        var strata = cfg.Strata.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        strata["soft"] = LayeredToy.Stratum("soft", 2, 0.014, 0.034, new[] { "shell", "headShell", "hang" }, true, "cross", ("leather", "light"));
        var unmapped = LayeredToy.Library.Value.ByMaterial.Values.Distinct(StringComparer.Ordinal)
            .Where(f => f != "leather").OrderBy(f => f, StringComparer.Ordinal)
            .Select(f => $"gear-layers.json strata.soft.idiom: the surface family \"{f}\" is mapped by neither the map nor its \"*\" (T91, review 2)")
            .ToList();
        var o = LayeredToy.Compose("mail", 2, ctx: LayeredToy.Ctx(CatalogAccepting(With(cfg, strata: strata), unmapped)));
        var notice = Assert.Single(o.Notices);
        Assert.Contains("'trim.harness' replaces chestplate.mail.soft.arming, which resolves to no idiom", notice);
        var harness = o.Layers.Single(l => l.AssetId == "trim.harness");
        Assert.Equal("", harness.Idiom);
        Assert.Empty(harness.EdgeKit);
    }

    /// <summary>
    /// C-3 and D113 (c): a piece whose hanger is not worn is one notice, never silence. A fixture variant removes the
    /// cuirass, which the fauld hangs from: the fauld is named. With the cuirass worn the fauld says nothing (the gate
    /// case, which also wears the belt and the cops, has no notice at all). Shown to fail: the hanger check deleted.
    /// </summary>
    [Fact]
    public void APieceWhoseHangerIsNotWornIsNamedNeverSilent()
    {
        var cfg = LayeredToy.Config();
        var heavy = cfg.Outfits["chestplate"]["heavy"];
        var bare = heavy with
        {
            Variants = heavy.Variants.Append(new OutfitVariant("v2", 1, Array.Empty<WearEntry>(), new[] { "rigid.cuirass" },
                                                               new Dictionary<string, JsonObject>())).ToList(),
        };
        var outfits = cfg.Outfits.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        outfits["chestplate"] = new Dictionary<string, OutfitRow>(StringComparer.Ordinal) { ["heavy"] = bare };
        var ctx = LayeredToy.Ctx(CatalogOf(Copy(cfg, outfits)));
        var o = LayeredToy.Compose("heavy", 2, variant: 2, ctx: ctx);
        Assert.DoesNotContain(o.Layers, l => l.AssetId == "rigid.cuirass");
        Assert.Single(o.Notices, n => n.StartsWith("[layers] chestplate.heavy.rigid.fauld: hanger 'rigid.cuirass:edge.hem' is not worn",
                                                   StringComparison.Ordinal));
        Assert.DoesNotContain(LayeredToy.Compose("heavy", 2, variant: 0, ctx: ctx).Notices, n => n.Contains("rigid.fauld", StringComparison.Ordinal));
    }

    [Fact]
    public void TheTagRowsSpeakOncePerHostAndTheirParamShiftIsBounded()
    {
        var item = LookTestKit.Plain("iron_studded_reinforced_gauntlets", "chestplate", "chestplate", "heavy", "flexible");
        var rows = TagDetails.RowsOf(item, LayeredToy.Library.Value);
        Assert.Equal(new[] { "token:studded", "tag:flexible", "token:reinforced" }, rows.Select(r => r.Match));
        Assert.Equal("token:studded", TagDetails.RowOf(item, LayeredToy.Library.Value)!.Match);
        var o = LayeredToy.Compose("heavy", 2, item: item);
        var fauld = o.Layers.Single(l => l.AssetId == "rigid.fauld");
        Assert.Equal(3, fauld.Params["n1"]!.GetValue<double>());               // n1 2 + 1 (finer lames, same span)
        // One row per host: every rigid lames stack (the fauld, both shoulder stacks) is flexible's host first, so
        // reinforced's rigid row does not ALSO speak there, and each skip is one notice naming the layer (D21), never a
        // silent drop: the two rows' host selectors differ (kind vs stratum), so RowsOf cannot see the clash; only the
        // layer can.
        Assert.All(o.Layers.Where(l => l.Kind == "lames"), l => Assert.DoesNotContain(l.Details, c => c.Module == "a.segment"));
        var skipped = o.Notices.Where(n => n.Contains("'token:reinforced' also reaches", StringComparison.Ordinal)).ToList();
        Assert.Equal(new[] { "chestplate.heavy.lames.shoulder.L", "chestplate.heavy.lames.shoulder.R", "chestplate.heavy.rigid.fauld" },
                     skipped.Select(n => n.Split(' ')[7].TrimEnd(',')).OrderBy(x => x, StringComparer.Ordinal));
        Assert.All(skipped, n => Assert.Contains("where 'tag:flexible' already speaks", n));
        // reinforced speaks on the cuirass (rigid, not lames) with its OWN module, once, beside the plate idiom's one
        // medial ridge: no two identical calls on one host.
        var cuirass = o.Layers.Single(l => l.AssetId == "rigid.cuirass").Details;
        var bands = Assert.Single(cuirass, c => c.Module == "a.segment");
        Assert.Equal("bands", bands.Variant);
        Assert.Single(cuirass, c => c.Module == "ridge" && c.Variant == "medial");
        Assert.Equal(cuirass.Count, cuirass.Select(ArmorSentence.CallText).Distinct().Count());
        // studded's host (leather) is absent on an all-metal chest: it draws nothing, silently (an absence, not a miss).
        Assert.DoesNotContain(o.Layers.SelectMany(l => l.Details), c => c.Module == "rivet" && c.Variant == "stud");
        Assert.DoesNotContain(o.Notices, n => n.Contains("'token:studded'", StringComparison.Ordinal));
        // The public reading says the same through its notices.
        var said = new List<string>();
        TagDetails.For(item, fauld, LayeredToy.Library.Value, said);
        Assert.Single(said, n => n.Contains("'token:reinforced' also reaches chestplate.heavy.rigid.fauld", StringComparison.Ordinal));
    }

    /// <summary>A generated item whose two rows would touch one host keeps the first, with one notice (D21).</summary>
    [Fact]
    public void TwoRowsOnOneHostKeepTheFirstWithANotice()
    {
        var lib = LayeredToy.Library.Value;
        var clashing = new GearDetailsConfig
        {
            DetailVersion = lib.DetailVersion, Depths = lib.Depths, Tiers = lib.Tiers, Finish = lib.Finish, InkRoles = lib.InkRoles,
            ByMaterial = lib.ByMaterial, Surfaces = lib.Surfaces, Patterns = lib.Patterns, Motifs = lib.Motifs, Modules = lib.Modules,
            TrimKits = lib.TrimKits, KeepOuts = lib.KeepOuts, Levels = lib.Levels, Budgets = lib.Budgets, Idioms = lib.Idioms,
            TagDetails = lib.TagDetails.Append(lib.TagDetails[2] with { Match = "tag:heavy" }).ToList(), HeldBudgets = lib.HeldBudgets,
            Notices = Array.Empty<string>(),
        };
        var notices = new List<string>();
        var rows = TagDetails.RowsOf(LookTestKit.Plain("iron_reinforced_plate", "chestplate", "chestplate", "heavy"), clashing, notices);
        Assert.Equal(new[] { "token:reinforced" }, rows.Select(r => r.Match));
        Assert.Single(notices);
    }

    // ---- the coverage algebra ------------------------------------------------------------------------------------

    [Fact]
    public void TOutReadsTheTypedProfileNeverTheScalar()
    {
        var padded = LayeredToy.Compose("padded", 1);
        var look = LayeredToy.Look(padded);
        Assert.Equal(0.034, StrataPlacer.TOut(look, "torso", 0.5, 0, StrataPlacer.AllStrata, 0), 9);
        Assert.Equal(0.028, StrataPlacer.TOut(look, "torso", 0.0, 0, StrataPlacer.AllStrata, 0), 9);
        // The sleeve's roll is relief over the keyed delta: at arm s 0.07, 0.022 + 0.036 = 0.058 (spec 3.8.15.2's padded total).
        Assert.Equal(0.058, StrataPlacer.TOut(look, "arm.R", 0.07, 90, StrataPlacer.AllStrata, 0), 9);
        // Past the sleeve (s 0.55 is its end, closed) nothing is worn.
        Assert.Equal(0, StrataPlacer.TOut(look, "arm.R", 0.60, 90, StrataPlacer.AllStrata, 0), 9);
    }

    [Fact]
    public void TheStackGrowsFromBelowAcrossStrataAndPlies()
    {
        var look = LayeredToy.Look(LayeredToy.Compose("heavy", 2));
        // The armhole: arming 0.016 + hauberk 0.010; the cuirass stops short of it.
        Assert.Equal(0.026, StrataPlacer.TOut(look, "torso", 0.775, 90, StrataPlacer.AllStrata, 0), 9);
        Assert.Equal("mail.hauberk", StrataPlacer.Beneath(look, "torso", 0.775, 90, StrataPlacer.AllStrata, 0)!.AssetId);
        // The chest: the cuirass owns its V (t_shape at s 0.75 is 0.049 > 0.026 + 0.012).
        Assert.Equal(0.049, StrataPlacer.TOut(look, "torso", 0.75, 0, StrataPlacer.AllStrata, 0), 9);
        // Under the cuirass's own ply: what it stands on.
        Assert.Equal(0.026, StrataPlacer.TOut(look, "torso", 0.75, 0, 4, 0), 9);
        // Over skin nothing is beneath.
        Assert.Null(StrataPlacer.Beneath(look, "leg.R", 0.5, 0, StrataPlacer.AllStrata, 0));
    }

    [Fact]
    public void ThetaKeysFollowTheStackRoundTheBody()
    {
        var plate = LayeredToy.Compose("heavy", 1);
        // A robe over a front-only breastplate stands at the plate's height in front and at its own delta behind (T95).
        var cfg = LayeredToy.Catalog().Config;
        var breast = plate.Layers[0] with
        {
            PieceId = "chestplate.toy.rigid.breastplate", AssetId = "rigid.breastplate", Stratum = "rigid", Ord = 4, Ply = 0, Kind = "patch",
            Cover = LayerCoverage.Compile(new[] { "chest@-60..60" }, cfg, out _), Delta = 0.012,
            Profile = plate.Layers[0].Profile with { Delta = 0.012, DeltaKeys = new Dictionary<string, IReadOnlyList<(double, double)>>() },
        };
        var robeOutfit = LayeredToy.Compose("robes", 1);
        var robe = robeOutfit.Layers.Single(l => l.AssetId == "over.robe");
        var look = new LayeredLook(Array.Empty<LayeredOutfit>(), new[] { breast, robe }, new HashSet<string>());
        var keys = StrataPlacer.ThetaKeys(look, robe, "torso", 0.7, cfg);
        Assert.Equal(36, keys.Count);
        Assert.Equal(0.012 + 0.016, keys.Single(k => k.ThetaDeg == 0).T, 9);
        Assert.Equal(0.016, keys.Single(k => k.ThetaDeg == 180).T, 9);
        // The step is a number in config: 15 degrees gives 24 keys.
        var fifteen = LayeredToy.Catalog(layering: LayeringRow.Defaults with { Sector = new SectorRow(20, 0.10, 15) }).Config;
        Assert.Equal(24, StrataPlacer.ThetaKeys(look, robe, "torso", 0.7, fifteen).Count);
    }

    [Fact]
    public void StationsAreTheSpanStepsAndEveryCellBoundary()
    {
        var hauberk = LayeredToy.Compose("heavy", 3).Layers.Single(l => l.AssetId == "mail.hauberk");
        var st = StrataPlacer.Stations(hauberk, LayeredToy.Catalog().Config).Where(s => s.Part == "arm.R").Select(s => s.S).ToList();
        Assert.Equal(new[] { 0.0, 0.1, 0.2, 0.3, 0.4, 0.5, 0.55 }, st.Select(s => Math.Round(s, 9)));
    }

    // 2026-11-27 (PLAN review4 2.1 row W4, request W4-2 item 2): the layered placement is written at five decimals
    // (LookOutfit.PL), so the off-grid key 0.0341 keeps its fourth digit where the three-decimal text wrote 0.034 and
    // lost it on the way back. Every on-grid number is written byte for byte as before (PL writes 0.000##).
    [Fact]
    public void ThePlacementTextRoundTripsAndRefusesALegacyParam()
    {
        var p = new LayerPlacement(new[] { new ThetaStation("torso", 0.5, new[] { (0.0, 0.0341), (180.0, 0.016) }) },
                                   new[] { (0.0, 0.012), (90.0, 0.03) }, new[] { "torso" }, 0x0123456789abcdefUL);
        var text = p.Format();
        Assert.Equal("L1;st=torso:0.500:0.000/0.0341,180.000/0.016;hg=0.000/0.012,90.000/0.030;hem=torso;dh=0123456789abcdef", text);
        var back = LayerPlacement.Parse(text, out var error);
        Assert.Null(error);
        Assert.Equal(text, back!.Format());
        Assert.Equal(0.0341, back.Stations.Single().Keys.Single(k => k.ThetaDeg == 0).T, 12);   // the fourth digit comes back
        Assert.Null(LayerPlacement.Parse("0.016,0.032", out error));
        Assert.NotNull(error);
        Assert.Null(LayerPlacement.Parse("L1;st=torso:0.5:;hg=;hem=;dh=0123456789abcdef", out error));
    }

    [Fact]
    public void AnEdgeIsExposedWhenOneSampleLiesOutsideEveryUpperCoverage()
    {
        var look = LayeredToy.Look(LayeredToy.Compose("heavy", 2));
        var hauberk = look.Layers.Single(l => l.AssetId == "mail.hauberk");
        var edges = new[]
        {
            new EdgeTrace("hem", "hem", new[] { ("torso", 0.0, 0.0), ("torso", 0.0, 90.0) }),          // under the fauld at s 0? no: hips
            new EdgeTrace("armhole", "armhole", new[] { ("torso", 0.775, 0.0), ("torso", 0.775, 90.0) }), // the armhole is open
            new EdgeTrace("collar", "collar", new[] { ("torso", 0.8, 0.0) }),                             // under the cuirass
            new EdgeTrace("inner.1", "inner", new[] { ("torso", 0.775, 90.0) }),
        };
        var exposed = StrataPlacer.ExposedEdges(hauberk, look, edges);
        Assert.Equal(new[] { "hem", "armhole" }, exposed);
        Assert.All(exposed, n => Assert.Contains(edges, e => e.Name == n));
    }

    // ---- GearLook and LookOutfit on the layered path -----------------------------------------------------------

    [Fact]
    public void GearLookComposesALayeredOutfitWherePresentAndFallsBackElsewhere()
    {
        var ctx = LayeredToy.Ctx();
        var r = GearLook.For(LayeredToy.Iron(), "chestplate", ctx);
        Assert.True(r.Layered);
        Assert.Equal("heavy", r.Family);
        Assert.Equal(16, r.StructureKey.Length);
        Assert.Equal(12.5f, r.ArmSplayDeg);
        Assert.All(r.Pieces, p => { Assert.NotNull(p.Source); Assert.Equal(2, p.Tier); });
        // No toy boots outfit: the revision-3 kit, unchanged.
        var boots = GearLook.For(LookTestKit.Item("iron_boots"), "boots", ctx);
        Assert.False(boots.Layered);
        Assert.Equal(GearLook.For(LookTestKit.Item("iron_boots"), "boots", LookTestKit.Shipped.Value).Pieces, boots.Pieces);
    }

    [Fact]
    public void AFinishedLayeredLookCarriesItsPlacementAndOneResolvedLook()
    {
        var ctx = LayeredToy.Ctx();
        var eq = LookTestKit.Equipped(("chestplate", LayeredToy.Iron()), ("helmet", LookTestKit.Item("steel_helm")));
        var recipe = PlayerLook.For(eq, new PlayerLookState(null), ctx);
        var look = recipe.Layered;
        Assert.NotNull(look);
        var layered = recipe.Pieces.Where(p => p.Source is not null).ToList();
        Assert.NotEmpty(layered);
        Assert.All(layered, p =>
        {
            Assert.StartsWith("L1;", p.Param);
            Assert.NotNull(LayerPlacement.Parse(p.Param, out _));
            Assert.Same(look, p.Source!.Look);
            Assert.NotNull(look!.ByPiece(p.PieceId));
        });
        // The canonical text names the tier and stratum of a layered piece and nothing of its source.
        var cuirass = layered.Single(p => p.PieceId == "chestplate.heavy.rigid.cuirass");
        Assert.EndsWith("#t2:rigid:0", cuirass.KeyText());
        Assert.DoesNotContain("Source", recipe.FullText(), StringComparison.Ordinal);
        // Two compositions are equal piece for piece and hash for hash (the source compares equal to every source).
        var again = PlayerLook.For(eq, new PlayerLookState(null), ctx);
        Assert.Equal(recipe.Pieces, again.Pieces);
        Assert.Equal(recipe.Hash, again.Hash);
        output.WriteLine(recipe.FullText());
    }

    /// <summary>D183: a guard's emblem (a revision-3 kit piece that survives AR8) sits on the layered tabard, never inside
    /// the chest it is worn over: its seat reads the layered t_out at its own angle.</summary>
    [Fact]
    public void ARolePresetsEmblemSitsOnTheLayeredTabard()
    {
        var ctx = LayeredToy.Ctx();
        // The guard as the headless probe's RoleLook finds it: the settlement-role word that names the role.
        var word = ctx.Npc.RoleRules.First(r => r.Source == "settlementRole").Map.First(kv => kv.Value == "guard").Key;
        var facts = new NpcFacts { Id = "guard:0", LookSeed = "guard:0", SettlementRole = word, Nation = "Korsheim" };
        var emblems = EmblemTable.Build(new[] { "Korsheim" }, Array.Empty<string>(), ctx.Npc);
        var recipe = NpcLook.For(facts, ctx, emblems, devMarkersOn: false);
        var look = recipe.Layered;
        Assert.NotNull(look);
        Assert.Contains(look!.Layers, l => l.AssetId == "over.tabard" && l.EquipSlot == "worn");
        Assert.DoesNotContain(recipe.Pieces, p => p.PieceId.StartsWith("faction.tabard", StringComparison.Ordinal));
        var emblem = recipe.Pieces.Single(p => p.PieceId.StartsWith("faction.emblem.", StringComparison.Ordinal) && !p.PieceId.EndsWith(".back", StringComparison.Ordinal));
        var tabardTop = StrataPlacer.TOut(look, "torso", 0.7, 0, StrataPlacer.AllStrata, 0);
        var chestTop = StrataPlacer.TOut(look, "torso", 0.7, 0, 5, 1);
        Assert.Equal("over.tabard", StrataPlacer.Beneath(look, "torso", 0.7, 0, StrataPlacer.AllStrata, 0)!.AssetId);
        Assert.True(tabardTop > chestTop);
        Assert.Equal(P3(tabardTop), emblem.Param);
        // On Legacy the guard is byte-equal to the shipped look.
        var legacy = NpcLook.For(facts, LayeredToy.Ctx(path: GearPathMode.Legacy), emblems, devMarkersOn: false);
        Assert.Equal(NpcLook.For(facts, LookTestKit.Shipped.Value, emblems, devMarkersOn: false).Hash, legacy.Hash);
    }

    // ---- the gate cases (AR1a's weight rows and parser; run at SC-AR1) ------------------------------------------

    /// <summary>Spec 3.8.9's worked heavy chest, with its two weight-row archetypes (the shoulder cop at its heavy row,
    /// the belt): it composes to typed layers, the cop at the heavy crown. Reads Archetype.AtWeight (AR1a).</summary>
    [Fact]
    [Trait(ArmorTestGates.Trait, ArmorTestGates.Gate)]
    public void TheWorkedHeavyChestComposesWithItsWeightRows()
    {
        var o = LayeredToy.Compose("heavy", 2, ctx: LayeredToy.Ctx(LayeredToy.Catalog(withWeightRows: true)));
        Assert.Empty(o.Notices);
        var cop = o.Layers.Single(l => l.AssetId == "cop.shoulder.R");
        Assert.Equal(0.060, cop.Profile.Crown, 9);
        Assert.Equal("shoulderCap.R", cop.Profile.CrownAt);
        Assert.Equal(new[] { "rigid p0 cop.shoulder.L", "rigid p0 cop.shoulder.R" },
                     o.Layers.Where(l => l.Kind == "cop").Select(l => $"{l.Stratum} p{l.Ply} {l.AssetId}"));
        var belt = o.Layers.Single(l => l.AssetId == "trim.belt");
        Assert.Equal(0.016, belt.Profile.BandD!.Value, 9);
        Assert.Equal("torso:0.080-0.120", LayerCoverage.Text(belt.Cover));
        // The light row of the same cop: leather, its narrower arc, the light crown.
        var light = GearLayers.ComposeWorn("cop.shoulder.R", "prop", "iron", 1, KitCatalog.Planoman, null,
                                           LayeredToy.Ctx(LayeredToy.Catalog(withWeightRows: true)));
        Assert.Equal(GearLayers.PlaceholderKind, light.Kind); // a weighted archetype is never a weightless worn asset
    }

    /// <summary>The toy outfit through AR1a's parser: the same outfit written as gear-layers.json and a gear-outfits file
    /// (spec 3.8.19.2's format) composes to the same typed sentence as the toy built in code.</summary>
    [Fact]
    [Trait(ArmorTestGates.Trait, ArmorTestGates.Gate)]
    public void TheToyOutfitComposesTheSameThroughTheParser()
    {
        var config = ToyFiles.Load();
        var (catalog, more) = GearLayersCatalog.Create(config, LookTestKit.Kit(), LayeredToy.Library.Value);
        Assert.Empty(more);
        var parsed = LayeredToy.Compose("heavy", 2, ctx: LayeredToy.Ctx(catalog));
        var built = LayeredToy.Compose("heavy", 2);
        Assert.Equal(built.StructureKey, parsed.StructureKey);
        Assert.Equal(ArmorSentence.KeyText(built), ArmorSentence.KeyText(parsed));
    }

    /// <summary>
    /// The toy files ARE the code toy, row for row: through AR1a's reader, <see cref="ToyFiles.Layers"/> gives the code
    /// toy's strata, regions (both sides, mirrored as the reader mirrors), groups and holster straps, and every archetype
    /// it carries is the code toy's row of that id (kind, stratum, ply, cover, geometry, weight rows). WHY a case: the two
    /// are typed by hand side by side, and the parser case above compares only what the heavy chest composes, so a region
    /// or a row typed differently in one of them (the reason the lints named the toys) would otherwise pass in silence.
    /// </summary>
    [Fact]
    [Trait(ArmorTestGates.Trait, ArmorTestGates.Gate)]
    public void TheToyFilesMirrorTheCodeToyRowForRow()
    {
        var parsed = ToyFiles.Load();
        var toy = LayeredToy.Config();
        static string Stratum(StratumRow s)
            => FormattableString.Invariant($"{s.Word} ord={s.Ord} kinds=[{string.Join(",", s.Kinds)}] d={s.Delta} ref={s.DeltaRef} max={s.DeltaMax} flex={s.Flex} joints={s.Joints} idiom=[{string.Join(",", s.Idiom.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + ":" + kv.Value))}] surface={s.Surface}");
        // Every number written invariant and by hand (a record's ToString formats by the current culture).
        static string Bound(RegionBound b) => b.Landmark ?? FormattableString.Invariant($"{b.Value}");
        static string Arc((double A0, double A1)? a) => a is { } x ? FormattableString.Invariant($"{x.A0}..{x.A1}") : "all";
        static string Region(RegionRow r)
            => $"{r.Id} host={r.Host} blob={r.Blob} y/s={Bound(r.Lo)}..{Bound(r.Hi)} arc={Arc(r.Arc)} rides={r.Rides} flex={r.Flex} opening={r.Opening} with=[" +
               string.Join(";", r.With.Select(w => $"{w.Host} blob={w.Blob} s={Arc(w.Span)} arc={Arc(w.Arc)}")) + "]";
        static IEnumerable<string> All<T>(IEnumerable<T> rows, Func<T, string> text) => rows.Select(text).OrderBy(x => x, StringComparer.Ordinal);
        Assert.Equal(All(toy.Strata.Values, Stratum), All(parsed.Strata.Values, Stratum));
        Assert.Equal(All(toy.Regions.Values, Region), All(parsed.Regions.Values, Region));
        Assert.Equal(All(toy.Groups, g => g.Key + "=" + string.Join(",", g.Value)), All(parsed.Groups, g => g.Key + "=" + string.Join(",", g.Value)));
        Assert.Equal(toy.HolsterWear, parsed.HolsterWear);
        // The files carry the heavy chest's archetypes and every one its rows and the toy library's idioms name.
        Assert.Equal(new[] { "cop.shoulder.X", "lames.shoulder.X", "mail.hauberk", "mail.skirt", "over.cowl", "over.gugel", "rigid.cuirass",
                             "rigid.fauld", "soft.arming", "trim.baldric", "trim.band", "trim.belt", "trim.frog" },
                     parsed.Assets.Keys.OrderBy(k => k, StringComparer.Ordinal));
        foreach (var (id, a) in parsed.Assets)
        {
            var b = toy.Assets[id];
            Assert.Equal($"{b.Kind} {b.Stratum} p{b.Ply} {b.Idiom}", $"{a.Kind} {a.Stratum} p{a.Ply} {a.Idiom}");
            Assert.Equal(b.Cover, a.Cover);
            Assert.Equal(All(b.CoverByState, s => s.Key + "=" + string.Join(",", s.Value)), All(a.CoverByState, s => s.Key + "=" + string.Join(",", s.Value)));
            Assert.True(JsonNode.DeepEquals(b.Geometry, a.Geometry), $"{id}: geometry {a.Geometry.ToJsonString()} is not the code toy's {b.Geometry.ToJsonString()}");
            Assert.Equal(b.ByWeight.Keys.OrderBy(k => k, StringComparer.Ordinal), a.ByWeight.Keys.OrderBy(k => k, StringComparer.Ordinal));
            foreach (var (weight, row) in a.ByWeight)
                Assert.True(JsonNode.DeepEquals(b.ByWeight[weight], row), $"{id}.byWeight.{weight}: {row.ToJsonString()} is not the code toy's {b.ByWeight[weight].ToJsonString()}");
        }
    }
}

/// <summary>
/// The toy heavy chest as spec 3.8.19.2's files (the parser gate cases' input): the same strata, regions, groups and
/// holster straps as <see cref="LayeredToy"/>, written the way the shipped file writes them (a <c>.X</c> region once, for
/// the reader to mirror), and the heavy chest's archetypes with every archetype their rows and the toy library's idioms
/// name (the cops and the belt the hangers name, the cowl and the gugel the robes' and the hood's <c>sil3</c> name, the
/// two holster straps), each the code toy's row (<see cref="GearLookLayeredTests.TheToyFilesMirrorTheCodeToyRowForRow"/>).
/// </summary>
internal static class ToyFiles
{
    public const string Layers = """
{
  "metadata": { "layersVersion": 1, "purpose": "AR1b's toy: spec 3.8.1's regions and groups, 3.8.19.2's strata and the heavy chest's rows (ARfix1: complete where the lints read)" },
  "strata": {
    "body": { "ord": 0, "kinds": [], "delta": 0, "flex": true, "joints": "cross" },
    "under": { "ord": 1, "kinds": [], "delta": 0, "flex": true, "joints": "cross" },
    "soft": { "ord": 2, "kinds": ["shell", "headShell", "hang"], "delta": 0.014, "deltaMax": 0.034, "flex": true, "joints": "cross", "idiom": { "quilted": "padded", "leather": "light", "*": "cloth" } },
    "mail": { "ord": 3, "kinds": ["shell", "hang"], "delta": 0.010, "deltaMax": 0.012, "flex": true, "joints": "cross", "idiom": "mail", "surface": "mail" },
    "rigid": { "ord": 4, "kinds": ["patch", "cop", "lames", "headShell", "hang"], "delta": 0.012, "deltaMax": 0.016, "flex": false, "joints": "stop", "idiom": { "metal": "plate", "leather": "leatherPlate", "*": "plate" } },
    "over": { "ord": 5, "kinds": ["shell", "hang", "headShell", "drape"], "delta": 0.008, "deltaMax": 0.016, "flex": true, "joints": "panelSplit", "idiom": { "headShell": "hood", "*": "robes" } },
    "trim": { "ord": 6, "kinds": ["band", "strap"], "delta": 0.015, "flex": true, "joints": "cross", "idiom": { "leather": "light", "*": "plate" } },
    "worn": { "ord": 7, "kinds": ["patch"], "delta": 0.006, "flex": true, "joints": "cross" }
  },
  "layering": {},
  "regions": {
    "hips": { "part": "torso", "s": [0.00, 0.28], "theta": "all", "rides": "spine.0" },
    "waist": { "part": "torso", "s": [0.28, 0.38], "theta": "all", "flex": true },
    "belly": { "part": "torso", "s": [0.38, 0.55], "theta": [-75, 75], "rides": "spine.1" },
    "chest": { "part": "torso", "s": [0.55, 0.93], "theta": [-75, 75], "rides": "spine.2" },
    "flank.R": { "part": "torso", "s": [0.38, 0.62], "theta": [75, 105], "rides": "spine.1" },
    "flank.L": { "part": "torso", "s": [0.38, 0.62], "theta": [255, 285], "rides": "spine.1" },
    "axilla.R": { "part": "torso", "s": [0.62, 0.93], "theta": [75, 105], "flex": true },
    "axilla.L": { "part": "torso", "s": [0.62, 0.93], "theta": [255, 285], "flex": true },
    "back.lower": { "part": "torso", "s": [0.38, 0.55], "theta": [105, 255], "rides": "spine.1" },
    "back.upper": { "part": "torso", "s": [0.55, 0.93], "theta": [105, 255], "rides": "spine.2" },
    "gorget": { "part": "torso", "s": [0.93, 1.00], "theta": "all", "rides": "spine.2", "with": [{ "part": "neck", "s": [0.0, 0.30] }] },
    "traps.X": { "part": "traps.X", "s": [0.00, 1.00], "theta": "all", "rides": "spine.2" },
    "throat": { "part": "neck", "s": [0.30, 0.70], "theta": "all", "flex": true },
    "nape": { "part": "neck", "s": [0.70, 1.00], "theta": "all", "rides": "neck.0" },
    "shoulderCap.X": { "part": "arm.X", "s": [0.00, 0.20], "theta": [-70, 200], "rides": "arm.X.0", "with": [{ "part": "deltoid.X" }] },
    "armpit.X": { "part": "arm.X", "s": [0.00, 0.20], "theta": [200, 290], "flex": true },
    "upperArm.X": { "part": "arm.X", "s": [0.20, 0.40], "theta": "all", "rides": "arm.X.0" },
    "elbow.out.X": { "part": "arm.X", "s": [0.40, 0.52], "theta": [45, 225], "rides": "arm.X.1" },
    "elbow.pit.X": { "part": "arm.X", "s": [0.40, 0.52], "theta": [225, 405], "flex": true },
    "forearm.X": { "part": "arm.X", "s": [0.52, 0.86], "theta": "all", "rides": "arm.X.1" },
    "wrist.X": { "part": "arm.X", "s": [0.86, 1.00], "theta": "all", "rides": "arm.X.2" },
    "hand.X": { "blob": "hand.X", "rides": "arm.X.2" },
    "groin.X": { "part": "leg.X", "s": [0.00, 0.12], "theta": [200, 290], "flex": true },
    "thigh.X": { "part": "leg.X", "s": [0.00, 0.40], "theta": [-70, 200], "rides": "leg.X.0" },
    "thigh.inner.X": { "part": "leg.X", "s": [0.12, 0.40], "theta": [200, 290], "rides": "leg.X.0" },
    "knee.X": { "part": "leg.X", "s": [0.40, 0.52], "theta": [-90, 90], "rides": "leg.X.1" },
    "knee.pit.X": { "part": "leg.X", "s": [0.40, 0.52], "theta": [90, 270], "flex": true },
    "shin.X": { "part": "leg.X", "s": [0.52, 0.80], "theta": "all", "rides": "leg.X.1" },
    "ankle.X": { "part": "leg.X", "s": [0.80, 0.90], "theta": "all", "rides": "leg.X.2" },
    "foot.X": { "part": "leg.X", "s": [0.90, 1.00], "theta": "all", "rides": "leg.X.2", "with": [{ "blob": "foot.X" }] },
    "crown": { "blob": "head", "y": [0.030, "apex"], "phi": "all", "rides": "head.0" },
    "brow": { "blob": "head", "y": [-0.010, 0.030], "phi": [-60, 60], "rides": "head.0" },
    "temple.X": { "blob": "head", "y": [-0.010, 0.030], "phi": [60, 120], "rides": "head.0" },
    "face": { "blob": "head", "y": [-0.100, -0.010], "phi": [-50, 50], "opening": true },
    "cheek.X": { "blob": "head", "y": [-0.100, -0.010], "phi": [50, 120], "rides": "head.0" },
    "occiput": { "blob": "head", "y": [-0.100, 0.030], "phi": [120, 240], "rides": "head.0" },
    "jaw": { "blob": "head", "y": ["bottom", -0.100], "phi": "all", "rides": "jaw.0", "with": [{ "part": "jaw" }] }
  },
  "groups": {
    "back": ["back.lower", "back.upper"],
    "elbow.X": ["elbow.out.X", "elbow.pit.X"],
    "torso": ["hips", "waist", "belly", "chest", "flank.*", "axilla.*", "back.lower", "back.upper"],
    "arm.X": ["shoulderCap.X", "armpit.X", "upperArm.X", "elbow.out.X", "elbow.pit.X", "forearm.X", "wrist.X"],
    "leg.X": ["groin.X", "thigh.X", "thigh.inner.X", "knee.X", "knee.pit.X", "shin.X", "ankle.X", "foot.X"],
    "head": ["crown", "brow", "temple.*", "face", "cheek.*", "occiput", "jaw"]
  },
  "kinds": {},
  "assets": {
    "soft.arming": { "kind": "shell", "stratum": "soft", "delta": 0.016, "material": "cloth_padded", "cover": ["torso", "shoulderCap.*", "armpit.*", "upperArm.*", "elbow.*:0.40-0.48"] },
    "mail.hauberk": { "kind": "shell", "stratum": "mail", "delta": 0.010, "material": "item", "cover": ["torso", "gorget", "shoulderCap.*", "armpit.*", "part:arm.*:0.00-0.82"] },
    "mail.skirt": { "kind": "hang", "stratum": "mail", "ply": 1, "material": "item", "hanger": "trim.belt:edge.lower", "sides": [0, 60, 180], "top": 0.52, "length": 0.24, "width": 0.10, "thick": 0.008, "flare": { "0": 4, "60": 14, "180": 4 }, "standoff": { "0": 0.010, "60": 0.030, "180": 0.010 } },
    "rigid.cuirass": { "kind": "patch", "stratum": "rigid", "delta": 0.012, "material": "item", "shape": [[0.38, 0.027], [0.55, 0.035], [0.75, 0.049], [0.93, 0.041]], "cover": ["chest", "belly", "back", "flank.*"] },
    "rigid.fauld": { "kind": "lames", "stratum": "rigid", "material": "item", "span": ["torso", 0.18, 0.40, 0, 360], "n1": 2, "flare": 0.011, "hanger": "rigid.cuirass:edge.hem" },
    "cop.shoulder.X": { "kind": "cop", "stratum": "rigid", "region": "shoulderCap.X", "byWeight": { "light": { "material": "leather", "cover": ["shoulderCap.X@-70..150"], "crown": 0.040 }, "medium": { "material": "leather", "cover": ["shoulderCap.X@-40..150"], "crown": 0.030 }, "heavy": { "material": "item", "crown": 0.060 } } },
    "lames.shoulder.X": { "kind": "lames", "stratum": "rigid", "ply": 1, "material": "item", "span": ["arm.X", 0.20, 0.35, -70, 200], "n1": 1, "flare": 0.020, "hanger": "cop.shoulder.X:edge.lower" },
    "over.cowl": { "kind": "headShell", "stratum": "over", "delta": 0.016, "material": "family", "size": "R+(0.045,0.045,0.045)", "cut": ["face"], "state": "up", "group": { "up": "hood", "down": null }, "cover": { "up": ["head", "nape", "throat"], "down": ["gorget"] } },
    "over.gugel": { "kind": "shell", "stratum": "over", "ply": 1, "delta": 0.008, "cover": ["gorget", "shoulderCap.*:0.00-0.10"] },
    "trim.band": { "kind": "band", "stratum": "trim", "d": 0.016, "material": "item" },
    "trim.belt": { "kind": "band", "stratum": "trim", "part": "torso", "byWeight": { "robes": { "material": "cloth", "w": 0.060, "d": 0.018 }, "light": { "material": "leather", "w": 0.045, "d": 0.016 }, "medium": { "material": "leather", "w": 0.040, "d": 0.016 }, "heavy": { "material": "item", "w": 0.040, "d": 0.016 } } },
    "trim.baldric": { "kind": "strap", "stratum": "trim", "material": "leather", "seats": ["traps.R@-30..30", { "part": "torso", "s": 0.70, "theta": 180 }, "hips@-120..-60"], "publishes": { "point.holster.back": { "part": "torso", "s": 0.62, "theta": 180, "face": "outer" } } },
    "trim.frog": { "kind": "strap", "stratum": "trim", "material": "leather", "seats": { "loop": 3, "hanger": "trim.belt:edge.lower", "at": "holster.hipAt" }, "publishes": { "point.holster.hip": { "face": "outer" } } }
  },
  "props": {},
  "holsterWear": { "back": "trim.baldric", "hip": "trim.frog" },
  "hide": [],
  "budgets": {}
}
""";

    public const string Chest = """
{
  "metadata": { "purpose": "AR1b's toy heavy chest (spec 3.8.9 without its weight-row archetypes)" },
  "outfits": {
    "chestplate": {
      "heavy": {
        "baseMaterial": "item", "armSplayDeg": 12.5, "idiom": "plate",
        "wear": [
          { "asset": "soft.arming" },
          { "asset": "mail.hauberk", "cover": ["torso", "gorget", "shoulderCap.*", "armpit.*", "upperArm.*"] },
          { "asset": "mail.skirt", "ply": 1, "length": 0.14, "sides": [0, 45, 90, 135, 180] },
          { "asset": "rigid.cuirass" },
          { "asset": "rigid.fauld" },
          { "asset": "lames.shoulder.X" }
        ],
        "steps": {
          "2": { "add": [ { "asset": "trim.band", "part": "neck", "s": 0.10, "w": 0.20 } ] },
          "3": { "set": { "mail.hauberk": { "coverAdd": ["part:arm.*:0.40-0.55"] } } }
        },
        "variants": [ { "id": "v0" }, { "id": "v1", "minStep": 4, "remove": ["sig4:ridge.flute@rigid.cuirass"] } ]
      }
    }
  }
}
""";

    /// <summary>The two files written to a scratch content root and read by AR1a's loader, which must take them with no
    /// warning and no notice (the reader's half of the clean toy; the catalog's lints are the caller's).</summary>
    public static GearLayersConfig Load()
    {
        var root = Path.Combine(Path.GetTempPath(), "ar1b-toy-" + Guid.NewGuid().ToString("N"));
        var defs = Path.Combine(root, "Definitions.JSON");
        Directory.CreateDirectory(defs);
        try
        {
            File.WriteAllText(Path.Combine(defs, "gear-layers.json"), Layers);
            File.WriteAllText(Path.Combine(defs, "gear-outfits-chest.json"), Chest);
            var (config, warning, notices) = GearLayersConfig.Load(root);
            Assert.Null(warning);
            Assert.Empty(notices);
            return config!;
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
