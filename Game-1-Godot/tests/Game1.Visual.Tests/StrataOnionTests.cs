using System.Globalization;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// W4 (PLAN review4 row W4, "StrataPlacer: keep the algebra, stop the onion"; the PROPOSAL's RC4). The coverage algebra keeps
/// its one formula (TEff), its walk and its rules, and stops compounding where nothing shows:
/// <list type="bullet">
/// <item>a HIDDEN layer adds 0 to the stack (StrataPlacer.Stack is the present layers only): a covered layer made 0.05
/// thicker moves no key, no hinge and no stack value of the look, while the same layer read as present would;</item>
/// <item>wherever no hidden layer lies under a point, every placement number is the old stack's to the bit (the text gate
/// prints each station's and hinge's hash with its fix flag, so a run before W4 and a run after it can be compared);</item>
/// <item>a SHOULDER hang's hinge reads its own host and span, never a leg, nor the mail skirt hung from the belt (a fixture
/// sode under the shoulder cop, request P1-1-1's case; the shipped library has no shoulder hang yet, W8's);</item>
/// <item>review3's thin settings (its make_thin.py knobs, applied to the shipped gear-layers.json) survive the placement's text
/// at the new precision (LookOutfit.PL, five decimals), where three decimals moved them by up to a quarter of a step.</item>
/// </list>
/// Request AR/4's order (a hang's hinge clears every lower hang) is NothingFloatsTests.ATassetHangsOutsideTheMailSkirt and its
/// blind-hinge fixture, which W4 keeps green and red.
/// </summary>
public sealed class StrataOnionTests
{
    private readonly ITestOutputHelper _out;

    public StrataOnionTests(ITestOutputHelper output) => _out = output;

    /// <summary>The slots of the toy's head-to-toe heavy figure (LayeredBench.HeavyLook's).</summary>
    private static readonly string[] HeavySlots = ["chestplate", "helmet", "gauntlets", "leggings", "boots"];

    /// <summary>The toy's looks the gates read: the heavy figure and the robes (chest and hood), each at T1-T4.</summary>
    private static IEnumerable<(string Name, LayeredLook Look)> ToyLooks(GearLayersCatalog c)
    {
        for (var tier = 1; tier <= 4; tier++)
        {
            yield return ($"heavy.T{tier}", GearLayers.Resolve(HeavySlots.Select(s => LayeredBench.Compose(c, s, "heavy", tier)), c.Config));
            yield return ($"robes.T{tier}", GearLayers.Resolve(new[] { "chestplate", "helmet" }.Select(s => LayeredBench.Compose(c, s, "robes", tier)), c.Config));
        }
    }

    /// <summary>Every hidden instance of a look that is a real asset (a miss's placeholder covers nothing), once.</summary>
    private static List<LayerInstance> HiddenLayers(LayeredLook look)
        => look.Outfits.SelectMany(o => o.Layers)
                       .Where(l => look.Hidden.Contains(l.PieceId) && l.Kind != GearLayers.PlaceholderKind)
                       .GroupBy(l => l.PieceId, StringComparer.Ordinal).Select(g => g.First()).ToList();

    private static bool Below(LayerInstance l, LayerInstance a) => l.Ord < a.Ord || l.Ord == a.Ord && l.Ply < a.Ply;

    /// <summary>
    /// THE OLD PHYSICAL STACK, as a look: the present layers plus every hidden one, read as present (a hand-built look
    /// carries no hide reasons, so the algebra stands on every layer it lists). Before W4 the algebra stood on the covered
    /// layers too; this is that stack, for the comparisons below. (The toy holds no layer a semantic rule alone hid.)
    /// </summary>
    private static LayeredLook WornAsPresent(LayeredLook look)
        => new(look.Outfits, look.Layers.Concat(HiddenLayers(look)).ToList(), new HashSet<string>(StringComparer.Ordinal));

    /// <summary>
    /// The placement numbers the writer computes for one layered piece (LookOutfit.LayerPlacementOf's rules, read through
    /// StrataPlacer's public functions, before the text format): per station its keys, per hang side its hinge. Each entry
    /// is (where, the loft part or null for a hinge, its s or side, the values).
    /// </summary>
    private static List<(string Where, string? Part, double S, double[] Values)> Raw(LayeredLook look, LayerInstance inst, GearLayersConfig cfg)
    {
        var raw = new List<(string, string?, double, double[])>();
        if (inst.Kind is "shell" or "patch" or "cop" or "headShell" or "band" or "lames")
            foreach (var group in StrataPlacer.Stations(inst, cfg).GroupBy(x => x.Part, StringComparer.Ordinal))
            {
                var ss = group.Select(x => x.S).ToList();
                var grid = new Dictionary<(double S, double Theta), double>();
                for (var i = 0; i < ss.Count; i++)
                {
                    var keys = StrataPlacer.EnvelopeKeys(look, inst, group.Key, ss[i], i > 0 ? ss[i - 1] : ss[i], i + 1 < ss.Count ? ss[i + 1] : ss[i], cfg, grid);
                    raw.Add(($"st {group.Key}:{R(ss[i])}", group.Key, ss[i], keys.Select(k => k.T).ToArray()));
                }
            }
        if (inst.Kind == "hang" && StrataPlacer.HangerEdge(look, inst) is { } edge)
        {
            var step = cfg.Layering.Sector.ThetaStepDeg;
            var keys = Enumerable.Range(0, (int)Math.Round(360 / step)).Select(k => StrataPlacer.TClear(look, edge.Part, edge.S, k * step, inst.Ord, inst.Ply)).ToArray();
            raw.Add(($"hst {edge.Part}:{R(edge.S)}", edge.Part, edge.S, keys));
        }
        if (inst.Kind is "strap" or "drape")
            foreach (var st in StrataPlacer.SeatStations(look, inst, cfg))
                raw.Add(($"seat {st.Part}:{R(st.S)}", st.Part, st.S, st.Keys.Select(k => k.T).ToArray()));
        if (inst.Kind == "hang" && inst.Params["sides"] is JsonArray sides)
            foreach (var node in sides)
                if (node is JsonValue v && v.TryGetValue<double>(out var side))
                    raw.Add(($"hinge {R(side)}", null, side, [StrataPlacer.HingeOffset(look, inst, side, cfg)]));
        return raw;
    }

    private static string R(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    /// <summary>Whether a hidden layer under <paramref name="inst"/> covers a point the entry's keys read: a station's
    /// window (its s within a span step either side, every 2.5 degrees round), a hang station's point, or, for a hinge,
    /// the legs it scans and its hanger's part. Conservative: an entry flagged here MAY move, an unflagged one may not.</summary>
    private static bool FixApplies(LayeredLook look, LayerInstance inst, string? part, double s, GearLayersConfig cfg)
    {
        var under = HiddenLayers(look).Where(h => Below(h, inst)).ToList();
        if (under.Count == 0) return false;
        // A hinge also reads every lower HANG's reach, and a hang covers nothing it states: a hidden one under it is a fix.
        if (part is null && under.Any(h => h.Kind == "hang")) return true;
        var span = cfg.Layering.Sector.SpanStep;
        var parts = part is null ? new[] { "leg.R", "leg.L", "torso" } : new[] { part };
        var (s0, s1) = part is null ? (0.0, 1.0) : (s - span, s + span);
        foreach (var h in under)
            foreach (var p in parts)
                for (var sv = s0; sv <= s1 + 1e-9; sv += 0.01)
                    for (var th = 0.0; th < 360; th += 2.5)
                        if (LayerCoverage.Contains(h.Cover, p, Math.Clamp(sv, -10, 1 - 1e-6), th)) return true;
        return false;
    }

    /// <summary>
    /// A HIDDEN LAYER ADDS 0 (W4's first done-when). Every covered layer of the toy's looks, made 0.05 thicker everywhere it
    /// stands (its scalar, its keys, a band's d), stays hidden and moves NOTHING: no station key, no hang station, no seat
    /// key and no hinge of any present layer, and no stack value over its own coverage. The case can fail: the same
    /// thickened layer read as present (the stack before W4) stands the stack over its coverage at least 0.04 higher.
    /// </summary>
    [Fact]
    public void AHiddenLayerAddsNothingToTheStack()
    {
        var c = LayeredBench.Toy;
        var cfg = c.Config;
        var checkedHidden = 0;
        foreach (var (name, look) in ToyLooks(c))
            foreach (var h in HiddenLayers(look))
            {
                if (h.Profile.Size is not null) continue; // a head shell's bucket is a volume, not a step (TEff's own rule)
                const double Fat = 0.05;
                var thick = h with
                {
                    Delta = h.Delta + Fat,
                    Profile = h.Profile with
                    {
                        Delta = h.Profile.Delta + Fat,
                        BandD = h.Profile.BandD + Fat,
                        DeltaKeys = h.Profile.DeltaKeys.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<(double S, double Delta)>)kv.Value.Select(k => (k.S, k.Delta + Fat)).ToList(), StringComparer.Ordinal),
                    },
                };
                var outfits = look.Outfits.Select(o => o with { Layers = o.Layers.Select(l => l.PieceId == h.PieceId ? thick : l).ToList() }).ToList();
                var fat = GearLayers.Resolve(outfits, cfg);
                Assert.True(fat.Hidden.Contains(h.PieceId), $"{name}: {h.PieceId} is no longer hidden when thicker; the fixture moved its coverage");
                foreach (var p in look.Layers.Where(l => l.Kind != GearLayers.PlaceholderKind))
                {
                    var before = Raw(look, p, cfg);
                    var after = Raw(fat, fat.ByPiece(p.PieceId)!, cfg);
                    Assert.Equal(before.Count, after.Count);
                    for (var i = 0; i < before.Count; i++)
                        Assert.True(before[i].Values.SequenceEqual(after[i].Values),
                                    $"{name}: {p.PieceId} {before[i].Where} moved when the hidden {h.PieceId} grew {Fat}: a hidden layer added to the stack");
                }
                // Its own coverage: the stack there, and the onion's reading of it (the layer read as present).
                var points = h.Cover.Where(cc => double.IsFinite(cc.S0) && double.IsFinite(cc.S1))
                                    .Select(cc => (cc.Part, S: (cc.S0 + cc.S1) / 2, Th: (cc.Th0 + cc.Th1) / 2)).ToList();
                Assert.NotEmpty(points);
                var onion = 0.0;
                foreach (var (part, s, th) in points)
                {
                    Assert.Equal(StrataPlacer.TOut(look, part, s, th, StrataPlacer.AllStrata, 0), StrataPlacer.TOut(fat, part, s, th, StrataPlacer.AllStrata, 0));
                    onion = Math.Max(onion, StrataPlacer.TOut(WornAsPresent(fat), part, s, th, StrataPlacer.AllStrata, 0)
                                            - StrataPlacer.TOut(WornAsPresent(look), part, s, th, StrataPlacer.AllStrata, 0));
                }
                _out.WriteLine($"{name}: hidden {h.PieceId} ({h.Kind}, {h.Stratum}) +{Fat}: present layers unmoved; read as present it would move the stack {onion:0.0000}");
                Assert.True(onion >= Fat - 0.01, $"{name}: {h.PieceId} read as present moves the stack only {onion:0.0000}; the fixture cannot tell the onion from the fix");
                checkedHidden++;
            }
        _out.WriteLine($"hidden layers checked: {checkedHidden}");
        Assert.True(checkedHidden > 0, "the toy's looks hide no layer: the case says nothing");
    }

    /// <summary>
    /// THE TEXT GATE OF W4's LAST DONE-WHEN: TEff is byte-equal on the toy wherever no fix applies. For every present layer of
    /// the toy's looks, every placement number (station keys, hang stations, seat keys, hinges) against the OLD stack
    /// (<see cref="WornAsPresent"/>: the covered layers stood on too): bit for bit equal wherever no hidden layer lies under
    /// the point the number reads (<see cref="FixApplies"/>), and never higher where one does (removing a layer from a
    /// largest-of walk over a monotone formula can only lower it). One <c>[w4]</c> line per entry (look, piece, entry, fix
    /// flag, the hash of its values at full precision), so a run of this case before W4 and after it can be compared
    /// line by line: every line with <c>fix=0</c> must be identical.
    /// <para>WHAT THE IN-BUILD HALF COMPARES AGAINST (review rv-S2.W4, finding 4): a RECONSTRUCTION of the old stack, not the
    /// old code. <see cref="WornAsPresent"/> puts the hidden layers back into the look's present list, so they also join
    /// what the old code read from the present layers alone (a lower hang's term, a hanger's lookup); where a fix applies,
    /// its "lowered" and "unchanged" counts are therefore this build's against that reconstruction, and they differ from the
    /// real pre-W4 build's (522 and 38 here; 466 moved and 94 unchanged across the builds). The AUTHORITY for "byte-equal
    /// wherever no fix applies" is the cross-build comparison of the <c>[w4]</c> lines
    /// (checkpoints/people/S2.W4/1/logs/w4dump.cmp.txt: 1,082 of 1,082 <c>fix=0</c> entries bit-equal, 0 differ, and
    /// no entry rose); the in-build half guards that equality inside one build, and its "never higher" row is held against
    /// the reconstruction only.</para>
    /// </summary>
    [Fact]
    public void WhereNoHiddenLayerLiesUnderEveryNumberIsTheOldStacks()
    {
        var c = LayeredBench.Toy;
        var cfg = c.Config;
        int same = 0, fixedLower = 0, fixedSame = 0;
        foreach (var (name, look) in ToyLooks(c))
        {
            var old = WornAsPresent(look);
            foreach (var p in look.Layers.Where(l => l.Kind != GearLayers.PlaceholderKind))
            {
                var now = Raw(look, p, cfg);
                var then = Raw(old, p, cfg);
                Assert.Equal(then.Count, now.Count);
                for (var i = 0; i < now.Count; i++)
                {
                    var fix = FixApplies(look, p, now[i].Part, now[i].S, cfg);
                    var hash = LookHash.Fnv1a64(string.Join(",", now[i].Values.Select(R)));
                    _out.WriteLine($"[w4] {name} {p.PieceId} {now[i].Where} fix={(fix ? 1 : 0)} {hash:x16}");
                    var equal = now[i].Values.SequenceEqual(then[i].Values);
                    if (!fix)
                    {
                        Assert.True(equal, $"{name}: {p.PieceId} {now[i].Where}: no hidden layer lies under it, yet it is not the old stack's number");
                        same++;
                    }
                    else
                    {
                        Assert.True(now[i].Values.Zip(then[i].Values).All(z => z.First <= z.Second + 1e-12),
                                    $"{name}: {p.PieceId} {now[i].Where}: dropping a hidden layer raised it above the reconstructed old stack");
                        if (equal) fixedSame++;
                        else fixedLower++;
                    }
                }
            }
        }
        _out.WriteLine($"[w4gate] entries: {same} with no hidden layer under them, all bit-equal; {fixedLower} lowered and {fixedSame} unchanged where one is (against the in-build reconstruction of the old stack; the cross-build dump is the authority)");
        Assert.True(same > 0, "no entry is free of a hidden layer: the byte-equality says nothing");
    }

    // ---- a shoulder hang's hinge ---------------------------------------------------------------------------------------

    /// <summary>
    /// A fixture SODE on the toy heavy figure: a hang under the shoulder cop of <paramref name="side"/> (its hanger the
    /// cop's edge, its one panel on the arm's outer face, the cop's stratum and ply), cut from the mail skirt's instance so
    /// every row the hinge reads is a real hang row. The shipped library has no shoulder hang (W8's sode cascade).
    /// </summary>
    private static (LayeredLook Look, LayerInstance Sode) WithSode(LayeredLook look, string side)
    {
        var skirt = look.Layers.Single(l => l.Kind == "hang" && l.Stratum == "mail");
        var cop = look.Layers.Single(l => l.Kind == "cop" && GearLayers.BaseOf(l.AssetId) == "cop.shoulder.X" && l.AssetId.EndsWith("." + side, StringComparison.Ordinal));
        var rows = (JsonObject)skirt.Params.DeepClone();
        rows["hanger"] = "cop.shoulder.X:edge.lower";
        rows["sides"] = new JsonArray(90.0);
        rows["length"] = 0.12;
        var sode = skirt with
        {
            PieceId = $"chestplate.heavy.fixture.sode.{side}", AssetId = $"fixture.sode.{side}", Stratum = cop.Stratum, Ord = cop.Ord,
            Ply = cop.Ply, Cover = [], Params = rows,
        };
        return (look with { Layers = look.Layers.Append(sode).ToList() }, sode);
    }

    /// <summary>The look with every present layer that stands on a <paramref name="prefix"/> part, and on no
    /// <paramref name="not"/> part when one is named, made 0.05 thicker.</summary>
    private static LayeredLook Thicker(LayeredLook look, string prefix, string? not = null)
        => look with
        {
            Layers = look.Layers.Select(l => l.Cover.Any(cc => cc.Part.StartsWith(prefix, StringComparison.Ordinal))
                                             && (not is null || !l.Cover.Any(cc => cc.Part.StartsWith(not, StringComparison.Ordinal)))
                ? l with
                {
                    Profile = l.Profile with
                    {
                        Delta = l.Profile.Delta + 0.05,
                        DeltaKeys = l.Profile.DeltaKeys.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<(double S, double Delta)>)kv.Value.Select(k => (k.S, k.Delta + 0.05)).ToList(), StringComparer.Ordinal),
                    },
                }
                : l).ToList(),
        };

    /// <summary>
    /// A SHOULDER HANG'S HINGE READS NO LEG (W4's second done-when). A fixture sode under each shoulder cop of the toy heavy
    /// figure (T1-T4): its hinge is unchanged when every layer on the legs is made 0.05 thicker (the cuisses, the greaves),
    /// and with the mail skirt beside it (a lower hang at a side within 45 degrees, hung from the belt), while the skirt's
    /// own hinge moves with the legs, so the mutation is one a leg reader sees. It reads its own host: thickening the
    /// layers on its own arm raises it, and thickening the other arm's own pieces (its cop, lames and rerebrace) does not.
    /// </summary>
    [Fact]
    public void AShoulderHangsHingeReadsNoLeg()
    {
        var c = LayeredBench.Toy;
        var cfg = c.Config;
        for (var tier = 1; tier <= 4; tier++)
        {
            var look = LayeredBench.HeavyLook(tier);
            foreach (var (side, other) in new[] { ("R", "L"), ("L", "R") })
            {
                var (withSode, sode) = WithSode(look, side);
                Assert.Equal($"arm.{side}", StrataPlacer.HangerEdge(withSode, sode)?.Part);
                var h = StrataPlacer.HingeOffset(withSode, sode, 90, cfg);
                var legs = Thicker(withSode, "leg.");
                var hLegs = StrataPlacer.HingeOffset(legs, legs.ByPiece(sode.PieceId)!, 90, cfg);
                var skirt = withSode.Layers.Single(l => l.Kind == "hang" && l.Stratum == "mail");
                var skirtH = StrataPlacer.HingeOffset(withSode, skirt, 45, cfg);
                var skirtLegs = StrataPlacer.HingeOffset(legs, legs.ByPiece(skirt.PieceId)!, 45, cfg);
                var own = Thicker(withSode, $"arm.{side}");
                var hOwn = StrataPlacer.HingeOffset(own, own.ByPiece(sode.PieceId)!, 90, cfg);
                // The other arm's own pieces only (its cop, lames, rerebrace): a coat's two sleeves are one layer on both.
                var far = Thicker(withSode, $"arm.{other}", $"arm.{side}");
                var hFar = StrataPlacer.HingeOffset(far, far.ByPiece(sode.PieceId)!, 90, cfg);
                _out.WriteLine($"T{tier} sode.{side}: hinge {h:0.00000}; legs +0.05 {hLegs:0.00000} (the skirt's {skirtH:0.00000} -> {skirtLegs:0.00000}); own arm +0.05 {hOwn:0.00000}; other arm +0.05 {hFar:0.00000}");
                Assert.Equal(h, hLegs);
                Assert.True(skirtLegs > skirtH + 0.04, $"T{tier}: the skirt's hinge does not see the thicker legs; the mutation says nothing");
                Assert.True(hOwn > h + 0.04, $"T{tier} sode.{side}: its hinge does not read its own arm");
                Assert.Equal(h, hFar);
            }
        }
    }

    // ---- review3's thin settings at the new precision -----------------------------------------------------------------

    /// <summary>
    /// review3's THIN settings (review3/thickness/tools/make_thin.py, the layer half: the strata steps 0.003-0.004, deltaMin
    /// 0.002, the assets' deltas, keys, relief, shapes, crowns, hang thicknesses and standoffs), applied to the SHIPPED
    /// gear-layers.json where its keys still exist. Returns the text and how many edits applied.
    /// </summary>
    private static (string Text, int Applied) ThinLayers()
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(Env.Root, "Definitions.JSON", GearLayersConfig.LayersFile)))!.AsObject();
        var applied = 0;
        void Set(JsonObject? o, string key, JsonNode value)
        {
            if (o is null || !o.ContainsKey(key) && key is not ("deltaKeys" or "relief" or "shape" or "crown")) return;
            o[key] = value;
            applied++;
        }
        static JsonArray K(params double[][] keys) => new(keys.Select(k => (JsonNode)new JsonArray(k[0], k[1])).ToArray());
        var st = root["strata"]!.AsObject();
        foreach (var (name, delta, max) in new[] { ("soft", 0.004, 0.010), ("mail", 0.003, 0.004), ("rigid", 0.004, 0.006), ("over", 0.003, 0.006) })
        {
            Set(st[name] as JsonObject, "delta", delta);
            Set(st[name] as JsonObject, "deltaMax", max);
        }
        Set(st["worn"] as JsonObject, "delta", 0.003);
        Set(root["layering"] as JsonObject, "deltaMin", 0.002);
        Set(root["kinds"]?["lames"] as JsonObject, "flareMin", 0.002);
        Set(root["kinds"]?["lames"] as JsonObject, "flareMax", 0.004);
        var a = root["assets"]!.AsObject();
        JsonObject? A(string id) => a[id] as JsonObject;
        foreach (var id in new[] { "soft.arming", "soft.jerkin", "soft.wraps.X", "soft.cap", "rigid.rerebrace.X", "rigid.cuisse.X", "rigid.cuirass" })
            Set(A(id), "delta", 0.004);
        foreach (var id in new[] { "soft.collar", "soft.gaiter.X", "mail.standard", "mail.chausses.X", "rigid.browplate", "rigid.browguard", "rigid.visor", "rigid.legguard.X", "over.apron", "over.gugel", "over.tabard" })
            Set(A(id), "delta", 0.003);
        foreach (var id in new[] { "over.robe", "over.bellcuff.X", "over.cowl" })
            Set(A(id), "delta", 0.004);
        if (A("soft.jerkin")?["relief"]?["arm.X"] is JsonObject bell) Set(bell, "bell", K([0.22, 0], [0.44, 0.008]));
        Set(A("soft.gambeson"), "deltaKeys", new JsonObject { ["torso"] = K([0, 0.006], [0.5, 0.008], [1, 0.007]), ["arm.X"] = K([0, 0.005], [0.55, 0.005]) });
        Set(A("soft.gambeson"), "relief", new JsonObject
        {
            ["arm.X"] = new JsonObject { ["roll"] = K([0, 0.006], [0.07, 0.008], [0.14, 0.001]), ["puff"] = K([0.14, 0.001], [0.30, 0.004], [0.44, 0.001], [0.55, 0]) },
        });
        // Row W6 writes the shipped standoff as a fraction of the archetype's host radius, "<f>r" (gear-layers.json bulk);
        // the probe divides the PLAN number, so it reads the string as the loader does at step 1, round(f x hostRadius, 6),
        // and a plain number as plan units (request W6-5). The probe then writes the very numbers it wrote before W6.
        var hostRadius = root["bulk"]?["hostRadius"] as JsonObject;
        var skirtHost = A("soft.skirt")?["host"]?.GetValue<string>() ?? root["bulk"]?["reference"]?.GetValue<string>() ?? "torso";
        double PlanUnits(JsonNode node)
            => node is JsonValue v && v.TryGetValue<string>(out var rel) && rel.EndsWith('r') && hostRadius?[skirtHost] is JsonValue r
               ? Math.Round(double.Parse(rel[..^1], CultureInfo.InvariantCulture) * r.GetValue<double>(), 6)
               : node.GetValue<double>();
        foreach (var w in (A("soft.skirt")?["byWeight"] as JsonObject)?.Select(kv => kv.Value as JsonObject).ToList() ?? [])
        {
            Set(w, "thick", 0.003);
            if (w?["standoff"] is JsonObject so) Set(w, "standoff", new JsonObject(so.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)Math.Round(PlanUnits(kv.Value!) / 3, 4)))));
            else if (w?["standoff"] is JsonValue sv) Set(w, "standoff", Math.Round(PlanUnits(sv) / 3, 4));
        }
        Set(A("mail.skirt"), "thick", 0.003);
        Set(A("mail.skirt"), "standoff", new JsonObject { ["0"] = 0.003, ["60"] = 0.008, ["180"] = 0.003 });
        Set(A("mail.aventail"), "thick", 0.003);
        Set(A("mail.aventail"), "standoff", 0.002);
        Set(A("rigid.cuirass"), "shape", K([0.38, 0.008], [0.55, 0.010], [0.75, 0.014], [0.93, 0.012]));
        foreach (var (id, flare) in new[] { ("rigid.fauld", 0.002), ("lames.shoulder.X", 0.004), ("lames.hand.X", 0.002), ("rigid.sabaton.X", 0.002) })
            Set(A(id), "flare", flare);
        foreach (var (id, weight, crown) in new[] { ("cop.shoulder.X", "light", 0.012), ("cop.shoulder.X", "medium", 0.010), ("cop.shoulder.X", "heavy", 0.020),
                                                    ("cop.elbow.X", "medium", 0.008), ("cop.elbow.X", "heavy", 0.012), ("cop.knee.X", "light", 0.008),
                                                    ("cop.knee.X", "medium", 0.010), ("cop.knee.X", "heavy", 0.014), ("cop.toe.X", "light", 0.004), ("cop.toe.X", "heavy", 0.005) })
            Set(A(id)?["byWeight"]?[weight] as JsonObject, "crown", crown);
        foreach (var id in new[] { "rigid.bracer.X", "rigid.greave.X", "soft.glove.X", "soft.boot.X" })
            foreach (var w in (A(id)?["byWeight"] as JsonObject)?.Select(kv => kv.Value as JsonObject).ToList() ?? [])
            {
                Set(w, "delta", 0.004);
                if (w?["relief"] is JsonObject)
                    Set(w, "relief", id == "soft.boot.X" ? new JsonObject { ["leg.X"] = new JsonObject { ["cuff"] = K([0.74, 0.003], [0.80, 0]) } }
                                   : new JsonObject { ["arm.X"] = new JsonObject { ["cuff"] = K([0.86, 0], [id == "soft.glove.X" ? 0.93 : 0.92, 0.004], [1.0, 0.004]) } });
            }
        foreach (var (weight, w) in (A("soft.hose.X")?["byWeight"] as JsonObject)?.Select(kv => (kv.Key, kv.Value as JsonObject)).ToList() ?? [])
        {
            Set(w, "delta", weight == "medium" ? 0.005 : 0.004);
            if (w?["deltaKeys"] is JsonObject) Set(w, "deltaKeys", new JsonObject { ["leg.X"] = K([0, 0.004], [0.9, 0.005]) });
        }
        Set(A("rigid.tasset.X"), "thick", 0.003);
        Set(A("rigid.spangenhelm"), "raise", 0.012);
        foreach (var w in (A("trim.belt")?["byWeight"] as JsonObject)?.Select(kv => kv.Value as JsonObject).ToList() ?? [])
            Set(w, "d", 0.004);
        Set(A("trim.band"), "d", 0.004);
        Set(A("trim.wraps.X"), "d", 0.003);
        Set(A("trim.anklet.X"), "d", 0.004);
        return (root.ToJsonString(), applied);
    }

    /// <summary>
    /// REVIEW3's THIN SETTINGS SURVIVE AT THE NEW PRECISION (W4's fourth done-when; PROPOSAL RC3: "placement keys at three
    /// decimals flattened"). With the thin knobs installed, every placement number of every layered piece of the toy heavy
    /// figure and the robes at T1-T4 comes back from the Param text (LayerPlacement.Format, then Parse) within 0.00002 of the
    /// number written, 1% of the thinnest step (the thin deltaMin, 0.002): the bound was fixed before measuring. The case can
    /// fail: at the old three decimals some number moves by more than that bound (the worst and the count are printed).
    /// (The layered structure key and a coverage's text still write three decimals, LookOutfit.P, in other rows' files:
    /// request W4-2.)
    /// </summary>
    [Fact]
    public void ReviewThreesThinSettingsSurviveTheNewPrecision()
    {
        const double Bound = 0.00002;
        var (thin, applied) = ThinLayers();
        _out.WriteLine($"thin edits applied to the shipped gear-layers.json: {applied}");
        Assert.True(applied >= 40, $"only {applied} of review3's thin edits found their rows: the fixture no longer thins the library");
        var outfits = new Dictionary<string, string> { ["toy"] = File.ReadAllText(LayeredBench.ToyOutfits) };
        var c = LayeredBench.Catalog(outfits, null, thin);
        double worstNow = 0, worstOld = 0;
        int numbers = 0, oldMoved = 0;
        foreach (var (name, look) in ToyLooks(c))
            foreach (var p in look.Layers.Where(l => l.Kind != GearLayers.PlaceholderKind))
                foreach (var (where, part, s, values) in Raw(look, p, c.Config))
                {
                    var written = new LayerPlacement(part is null ? [] : [new ThetaStation(part, s, values.Select((v, k) => ((double)k, v)).ToList())],
                                                     part is null ? [(s, values[0])] : [], [], 0);
                    var back = LayerPlacement.Parse(written.Format(), out var error);
                    Assert.True(back is not null, error);
                    var read = part is null ? back!.Hinges.Select(hg => hg.Offset).ToArray() : back!.Stations[0].Keys.Select(k => k.T).ToArray();
                    for (var i = 0; i < values.Length; i++)
                    {
                        numbers++;
                        worstNow = Math.Max(worstNow, Math.Abs(read[i] - values[i]));
                        var three = Math.Abs(Math.Round(values[i], 3, MidpointRounding.AwayFromZero) - values[i]);
                        worstOld = Math.Max(worstOld, three);
                        if (three > Bound) oldMoved++;
                    }
                }
        _out.WriteLine($"[w4gate] thin toy: {numbers} placement numbers; worst round trip at the new precision {worstNow:0.0000000} (bound {Bound}); at three decimals {worstOld:0.0000000}, {oldMoved} numbers past the bound");
        Assert.True(numbers > 0);
        Assert.True(worstNow <= Bound, $"a thin placement number moves {worstNow:0.0000000} through the Param text, past {Bound}");
        Assert.True(oldMoved > 0, "no thin number moves at three decimals: the case cannot tell the precisions apart");
    }

    // ---- the mail under the chest's gaps, measured against the body (review rv-S2.W4, finding 1) ----------------------

    /// <summary>
    /// THE MAIL UNDER THE CHEST'S GAPS STANDS ON THE BODY, NEVER INSIDE IT (review rv-S2.W4, finding 1). W4 drops the hidden
    /// arming coat from the stack, so at T3 the hauberk and the mail skirt hung under the fauld stand up to 0.016 lower, and
    /// T46's census (GapVisibilityTests.TheHauberkShowsInTheToyHeavysGaps, a carried red) moved: below the fauld its coverage
    /// fell from 59.2% to 19.5% at LOD0 and from 31.7% to 2.5% at LOD-H, while its eye rays still meet the skirt first. A
    /// fall in coverage means one of three things, and only one of them is a defect: the mail now lies INSIDE the skin (a
    /// poke-through, if the skin there is still drawn), or its first surface out from the skin faces in (the inner face of a
    /// hang's panel, seen from the body), or it stands out past the census's 0.07 reach (a hang swinging clear of the leg).
    /// This case tells them apart. It builds the census's own figure (the toy heavy chest at step 3 through the bench, the
    /// same meshes, the same LOD0 and LOD-H assemblies), takes the census's own samples (its region sampler and its rules: a
    /// cell inside the region, open to the air), and along each sample's normal prints the signed standoff of the nearest
    /// mail surface: positive out from the skin, negative inside it.
    /// <list type="bullet">
    /// <item>OUT: the first mail surface out from the skin within 0.20 plan: COVERED (within the census's 0.07, facing out),
    ///   FACING IN (within 0.07, its face turned to the body), FAR (past 0.07) or NONE.</item>
    /// <item>INSIDE: a mail surface 0.004 to 0.03 plan under the skin (0.004 is the census's own ray start, so a facet's
    ///   rounding is not a poke; 0.03 stays inside every limb, so the far side's mail is never read). It is a VISIBLE POKE
    ///   when the dressed figure still draws the skin over it (a base triangle within 0.01 of the sample), MASKED when the
    ///   assembly has cut the skin away there.</item>
    /// </list>
    /// THE GATE, fixed before measuring: below the fauld, at LOD0 and LOD-H, no judged open sample is a visible poke (0).
    /// The armhole and the elbow pit are printed beside it, not gated (the elbow pit's own question is the eye's, and the
    /// capture answers it).
    /// </summary>
    [Fact]
    [Trait(ArmorTestGates.Trait, ArmorTestGates.Gate)]
    public void TheMailUnderTheChestsGapsStandsOnTheBodyNeverInsideIt()
    {
        const float Reach = 0.07f, Far = 0.20f, PokeFrom = 0.004f, PokeTo = 0.03f, SkinNear = 0.01f;
        const float CellLod0 = 0.022f, CellLodH = 0.011f, ShutGap = 0.09f, BandBelow = 0.10f;
        var census = typeof(GapVisibilityTests.GapCensus);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        var regionSamples = census.GetMethod("RegionSamples", flags) ?? throw new InvalidOperationException("GapCensus.RegionSamples is gone");
        var sceneType = typeof(GapVisibilityTests).GetNestedType("RayScene", System.Reflection.BindingFlags.NonPublic) ?? throw new InvalidOperationException("GapVisibilityTests.RayScene is gone");
        var firstOf = sceneType.GetMethod("First") ?? throw new InvalidOperationException("RayScene.First is gone");
        // The census's own ray scene (its BVH, both faces, least distance then least index), reached by reflection: one
        // caster, so this case and T46 can never disagree about what a ray meets.
        Func<Vector3, Vector3, float, (int Tri, float T)> Scene(Vector3[] positions, int[] tris, Func<int, bool> keep)
        {
            var scene = Activator.CreateInstance(sceneType, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance, null,
                                                 new object[] { positions, tris, keep }, null)!;
            return (o, d, t) => ((int, float))firstOf.Invoke(scene, new object[] { o, d, t })!;
        }

        var catalog = LayeredBench.Catalog(new Dictionary<string, string> { ["toy"] = File.ReadAllText(LayeredLooks.ToyOutfits) });
        var finished = LayeredLooks.Finished(catalog, ("chestplate", "heavy", 3));
        var look = LayeredLooks.Look(finished);
        var layered = finished.First(p => p.Source is not null).Source!.Look!;
        var asm = LayeredLooks.Assembler(catalog: catalog);
        var meshes = new List<PieceMesh>();
        foreach (var p in finished.Where(p => p.Source is not null))
        {
            // The bench builds fresh recipes per call, so the LOD-H variant is made from a second build (the census's rule).
            var lod0 = LayeredBench.Build(layered, p.Source!.Instance, catalog).Pieces;
            var forH = LayeredBench.Build(layered, p.Source!.Instance, catalog).Pieces;
            for (var i = 0; i < lod0.Count; i++)
            {
                var m = asm.MeshLayered(p, lod0[i].Recipe, false, lods: [0]);
                asm.MeshLevel(m, "h", LayeredLooks.HVariant(forH[i].Recipe));
                meshes.Add(m);
            }
        }
        var bm = LayeredLooks.Base(asm, levelH: true, 0);
        var unit = bm.Recipe.Unit;
        var geo = new PieceBuilder.BaseGeometry(KitCatalog.Planoman, LayeredLooks.Build, LayeredLooks.Head, bm.Recipe,
                                                PeopleShipped.Kit.Value.BaseRow(KitCatalog.Planoman, LayeredLooks.Build, LayeredLooks.Head));
        var canon = RaceTree.Canon(PeopleShipped.Kit.Value.Catalog, KitCatalog.Planoman, LayeredLooks.Build, LayeredLooks.Head);
        static int[] Tris(BodyArrays a) => a.IndicesCcw.Concat(a.FlameIndicesCcw).ToArray();
        static string F(float v) => v.ToString("0.0000", CultureInfo.InvariantCulture);

        var pokes = new List<string>();
        foreach (var (level, li, cell) in new[] { ("LOD0", 0, CellLod0), ("LOD-H", 3, CellLodH) })
        {
            var dressed = li == 0 ? asm.Assemble(look, bm, meshes, 0, out _, out _) : asm.AssemblePeople(look, bm, meshes, "h", out _).Core;
            var bare = bm.LevelArrays(li);
            var letter = li == 0 ? "0" : "h";
            var owner = new Dictionary<Vector3, int>();
            for (var m = 0; m < meshes.Count; m++)
                foreach (var q in meshes[m].Lod(letter).Positions)
                    owner.TryAdd(q, m);
            var tris = Tris(dressed);
            var tri = new int[tris.Length / 3];
            for (var t = 0; t < tri.Length; t++) tri[t] = owner.TryGetValue(dressed.Positions[tris[3 * t]], out var mi) ? mi : -1;
            bool IsMail(int t) => tri[t] >= 0 && meshes[tri[t]].Instance?.Stratum == "mail";
            string Asset(int t) => tri[t] < 0 ? "base" : meshes[tri[t]].Instance?.AssetId ?? meshes[tri[t]].Recipe.EnemyId;
            Vector3 Normal(int t) => (dressed.Normals[tris[3 * t]] + dressed.Normals[tris[3 * t + 1]] + dressed.Normals[tris[3 * t + 2]]).Normalized();
            var mail = Scene(dressed.Positions, tris, IsMail);
            var skin = Scene(dressed.Positions, tris, t => tri[t] < 0);
            var bareScene = Scene(bare.Positions, Tris(bare), _ => true);
            foreach (var gap in GapVisibilityTests.GapCensus.ChestGaps)
            {
                var below = gap.BelowAsset is null
                    ? float.PositiveInfinity
                    : meshes.Where(m => m.Instance?.AssetId == gap.BelowAsset).SelectMany(m => m.Lod(letter).Positions).Select(q => q.Y).Min();
                var floor = gap.BelowAsset is null ? float.NegativeInfinity : below - BandBelow * unit;
                var judged = new List<(Vector3 P, Vector3 N)>();
                foreach (var r in gap.Regions)
                    foreach (var o in (System.Collections.IEnumerable)regionSamples.Invoke(null, new object[] { catalog.Config, r, geo, canon, unit })!)
                    {
                        var ty = o.GetType();
                        var sp = (Vector3)ty.GetProperty("P")!.GetValue(o)!;
                        var sn = (Vector3)ty.GetProperty("N")!.GetValue(o)!;
                        var margin = (float)ty.GetProperty("Margin")!.GetValue(o)!;
                        if (!(sp.Y < below && sp.Y > floor)) continue;
                        if (gap.BelowAsset is not null) margin = MathF.Min(margin, MathF.Min(below - sp.Y, sp.Y - floor) / unit);
                        if (margin >= cell) judged.Add((sp, sn));
                    }
                int open = 0, covered = 0, facingIn = 0, far = 0, none = 0, inside = 0, visible = 0;
                var standoff = new List<float>();
                var byAsset = new SortedDictionary<string, int>(StringComparer.Ordinal);
                var deepest = 0f;
                var depths = new List<float>();
                var insideBy = new SortedDictionary<string, int>(StringComparer.Ordinal);
                foreach (var (sp, sn) in judged)
                {
                    if (bareScene(sp + sn * (0.002f * unit), sn, ShutGap * unit).Tri >= 0) continue;
                    open++;
                    // OUT, from the census's own start (0.004 under the skin), so a surface the census counts is counted here.
                    var outHit = mail(sp - sn * (0.004f * unit), sn, (Far + 0.004f) * unit);
                    if (outHit.Tri < 0) none++;
                    else
                    {
                        var d = outHit.T / unit - 0.004f;
                        standoff.Add(d);
                        var who = Asset(outHit.Tri);
                        byAsset[who] = byAsset.GetValueOrDefault(who) + 1;
                        if (d > Reach) far++;
                        else if (Normal(outHit.Tri).Dot(sn) > 0f) covered++;
                        else facingIn++;
                    }
                    // INSIDE: mail deeper than the census's start, then whether the dressed figure still draws the skin over it.
                    var inHit = mail(sp - sn * (PokeFrom * unit), -sn, (PokeTo - PokeFrom) * unit);
                    if (inHit.Tri < 0) continue;
                    inside++;
                    var depth = PokeFrom + inHit.T / unit;
                    deepest = MathF.Max(deepest, depth);
                    depths.Add(depth);
                    // Which asset lies inside, and which way its face turns (an outward face under the skin is a sheet
                    // the body has swallowed; an inward one is the far wall of a shell whose near wall stands outside).
                    var key = $"{Asset(inHit.Tri)} {(Normal(inHit.Tri).Dot(sn) > 0f ? "out" : "in")}";
                    insideBy[key] = insideBy.GetValueOrDefault(key) + 1;
                    if (skin(sp + sn * (SkinNear * unit), -sn, 2f * SkinNear * unit).Tri >= 0) visible++;
                }
                standoff.Sort();
                string Q(double f) => standoff.Count == 0 ? "-" : F(standoff[Math.Min(standoff.Count - 1, (int)(f * standoff.Count))]);
                depths.Sort();
                string D(double f) => depths.Count == 0 ? "-" : F(depths[Math.Min(depths.Count - 1, (int)(f * depths.Count))]);
                var line = $"[w4depth] {gap.Name} {level}: open {open} of {judged.Count} judged | out: covered {covered}, facing in {facingIn}, far {far}, none {none} " +
                           $"| standoff min {Q(0)} p10 {Q(0.1)} p50 {Q(0.5)} p90 {Q(0.9)} max {Q(1)} | first out by asset: " +
                           string.Join(", ", byAsset.Select(kv => $"{kv.Key} {kv.Value}")) +
                           $" | inside the skin: {inside} (depth p50 {D(0.5)} p90 {D(0.9)}, deepest {F(deepest)}; " +
                           string.Join(", ", insideBy.Select(kv => $"{kv.Key} {kv.Value}")) + $"), visible pokes {visible}";
                _out.WriteLine(line);
                if (gap.BelowAsset is not null && visible > 0) pokes.Add(line);
                Assert.True(open > 0, $"{gap.Name} {level}: no open sample; the case measured nothing");
            }
        }
        Assert.True(pokes.Count == 0, "the mail below the fauld lies inside skin the figure still draws:\n" + string.Join("\n", pokes));
    }

    // ---- the INK records of the toy figure, call by call (review rv-S2.W4, finding 6) ---------------------------------

    /// <summary>
    /// EVERY DETAIL CALL STAYS; ONLY ITS EXTENT MOVES (review rv-S2.W4, finding 6). ArmorBudgetTests'
    /// TheToyFiguresRealRecordsFitTheTable (a carried red) printed 756 wanted INK records on the toy head-to-toe heavy T4
    /// before W4 and 694 after. "A detail changes its form by distance, never its presence", so the fall must be explained:
    /// this case builds that same figure (the same five finished pieces) and prints, per piece, one <c>[w4ink]</c> line: the
    /// number of resolved detail calls and the hash of their text (module, variant, host, selector, tier, params), then the
    /// INK records by kind and motif. A run on the pre-W4 build and one on W4's are compared line by line
    /// (checkpoints/people/S2.W4-fix/1/w4ink.cmp.txt): the calls must be equal on every piece (no call dropped or added; W4
    /// moves placement, never the call list), and every record count that moves is then a call's own law over a field W4
    /// resized (a row of rivets counted from its length, a band split by its arc), not a lost detail. In-build, the case
    /// asserts only that every piece that wears a call reaches the detail builder; the cross-build comparison is the gate.
    /// WHY THE RECORDS COME FROM <see cref="LayeredMeshing.BuildAsset"/>, NOT A HAND-MADE COPY OF ARMORBUDGETTESTS' STEPS: a
    /// test that calls the detail builder over an asset's details by hand is a fourth copy of the chain, which row W0's
    /// search (LayeredMeshingTests.TheChainIsComposedInLayeredMeshingOnly) refuses; ArmorBudgetTests' own copy is carried
    /// there by request W0-1 alone. So this case reads the chain's own records (<c>Own.Ink</c>, the ones every drawing path
    /// meshes), on the bench's body at the bench's placement writer. ArmorBudgetTests' copy places at gear scale 1 on the
    /// Build body; on this figure the two gave the same lines, line for line, on both builds (checkpoints/people/S2.W4-fix/1:
    /// base_ink.txt and after_ink.txt from the copy, base_ink_chain.txt and after_ink_chain.txt from the chain), so the 756
    /// and 694 this case prints are ArmorBudgetTests' own.
    /// </summary>
    [Fact]
    [Trait(ArmorTestGates.Trait, ArmorTestGates.Gate)]
    public void TheToyFiguresDetailCallsAreTheListTheyWere()
    {
        var catalog = LayeredLooks.Catalog();
        var details = LayeredBench.Details.Value;
        var kit = PeopleShipped.Kit.Value;
        var pieces = LayeredLooks.Finished(catalog, ("chestplate", "heavy", 4), ("helmet", "heavy", 4), ("gauntlets", "heavy", 4),
                                           ("leggings", "heavy", 4), ("boots", "heavy", 4));
        var look = pieces.First(p => p.Source is not null).Source!.Look!;
        int calls = 0, records = 0;
        foreach (var p in pieces.Where(p => p.Source is not null))
        {
            var inst = p.Source!.Instance;
            var asset = LayeredMeshing.BuildAsset(inst, LayeredBench.Placement(look, inst, catalog.Config), LayeredBench.Body, kit,
                                                  catalog, details);
            var ink = asset.Own.Ink;
            var text = string.Join(";", inst.Details.Select(d => $"{d.Module}|{d.Variant}|{d.HostId}|{d.Selector}|{d.FromTier}|{d.Params.ToJsonString()}"));
            var byKind = ink.GroupBy(r => $"{r.Kind}:{r.PatternOrMotif}", StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal)
                            .Select(g => $"{g.Key} {g.Count()}");
            _out.WriteLine($"[w4ink] {inst.PieceId} calls={inst.Details.Count} {LookHash.Fnv1a64(text):x16} ink={ink.Count} | {string.Join(", ", byKind)}");
            calls += inst.Details.Count;
            records += ink.Count;
        }
        _out.WriteLine($"[w4ink] total: {calls} calls, {records} INK records");
        Assert.True(calls > 0, "the toy figure resolved no detail call: the comparison says nothing");
    }
}
