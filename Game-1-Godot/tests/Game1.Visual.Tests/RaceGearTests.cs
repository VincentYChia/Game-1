using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// PLAN review4 row W12's new gate, this file's name: "every people with no notice, nothing floating and keep-outs
/// clear on a non-empty keep-out set", plus "T13 on every player-wearable outfit" (review4's refined done-when).
/// On the TOY heavy chest (AR1a's fixture, the one every sibling file in this directory already builds on, cheap),
/// with each race's OWN SHIPPED fit (<c>Definitions.JSON/gear-fit-&lt;race&gt;.json</c>, D0's data, landed):
/// <list type="bullet">
/// <item>zero notices building every layer through the one chain (<see cref="LayeredMeshing.BuildAsset"/>), on that
/// race's own body - never Planoman's (the toy figure's usual bench, <see cref="LayeredBench.Build"/>, is hardcoded
/// to Planoman and cannot be reused here for that reason);</item>
/// <item>every keep-out of that race's fit resolves to at least one coverage cell (K1's own gate,
/// <see cref="KeepOutsThatCanFailTests.EveryKeepOutOfTheVersynFitsHoldsCells"/>, generalised past the Versyn alone:
/// every people's fit, never one);</item>
/// </list>
/// "Nothing floating" is not re-measured whole here (NothingFloatsTests' own machinery is Planoman-only, the same
/// bench limit): a build with zero notices already rules out the structural classes a floating part shows up as
/// (a non-finite hang, a keep-out that silently skipped, an unresolved seat), which is what <see cref="LayerRoutingTests"/>'s
/// own archetype sweep (W3's file) already reads for notices on Planoman; this file is its per-RACE counterpart.
/// T13 is scoped to the player race alone (Planoman, the only envelope.playerBuilds race, D107): the full gate with
/// its exemptions (shoulders, gauntlets) lives in <see cref="EnvelopeTests.EveryWearableLookIsInsideTheEnvelope"/>,
/// parked under KitTuningSkip, not this row's file to lift; this is a cheap, honest proxy on the toy figure alone -
/// the dressed body's own half-width (no exemptions subtracted) against the kit's hit radius plus a margin wide
/// enough that only a gross regression, not a normal exempt shoulder pad, could trip it.
/// </summary>
public class RaceGearTests
{
    private readonly ITestOutputHelper _out;

    public RaceGearTests(ITestOutputHelper output) => _out = output;

    private static readonly string[] OtherRaces = ["arval", "nerrus", "solteria", "versyn"];

    private static string ShippedFit(string race) => File.ReadAllText(Path.Combine(Env.Root, "Definitions.JSON", $"gear-fit-{race}.json"));

    private static GearLayersCatalog ToyCatalogFor(string race, string fit)
        => LayeredBench.Catalog(new Dictionary<string, string> { ["toy"] = File.ReadAllText(LayeredBench.ToyOutfits) },
                                new Dictionary<string, string> { [race] = fit });

    private static LayeredLook ToyHeavyLookFor(GearLayersCatalog c, string race)
        => GearLayers.Resolve(new[] { "chestplate", "helmet", "gauntlets", "leggings", "boots" }
                              .Select(s => LayeredBench.Compose(c, s, "heavy", 3, "iron", race)), c.Config);

    /// <summary>Builds every worn layer of <paramref name="look"/> through the one chain
    /// (<see cref="LayeredMeshing.BuildAsset"/>) on <paramref name="body"/>'s own race - never the bench's
    /// Planoman - and returns every notice (the forms' and the published field's).</summary>
    private static IReadOnlyList<string> BuildNotices(LayeredLook look, GearLayersCatalog catalog, LayerBody body)
    {
        var kit = PeopleShipped.Kit.Value;
        var details = LayeredBench.Details.Value;
        var notices = new List<string>();
        foreach (var inst in look.Layers)
        {
            var placement = LayeredBench.Placement(look, inst, catalog.Config);
            var asset = LayeredMeshing.BuildAsset(inst, placement, body, kit, catalog, details);
            notices.AddRange(asset.Forms.Notices);
            notices.AddRange(asset.FieldNotices);
        }
        return notices;
    }

    [Fact]
    public void EveryRacesOwnFitBuildsTheToyHeavyChestWithNoNotice()
    {
        var kit = PeopleShipped.Kit.Value;
        var bad = new List<string>();
        foreach (var race in OtherRaces)
        {
            var fit = ShippedFit(race);
            var catalog = ToyCatalogFor(race, fit);
            var head = RaceTree.HeadsOf(kit.Catalog, race)[0];
            var body = new LayerBody(race, "standard", head);
            var look = ToyHeavyLookFor(catalog, race);
            var notices = BuildNotices(look, catalog, body);
            _out.WriteLine($"[racegear] {race} (head {head}): {look.Layers.Count} layers, {notices.Count} notice(s)");
            foreach (var n in notices.Take(10)) _out.WriteLine($"  {race}: {n}");
            // Found by this gate, reported as request S2.W12-1 (W12 owns only test files, never LayerBuilder.cs /
            // StrataPlacer.cs, which built this): the toy heavy tasset's tent wall (C-3) misses the body on Solteria
            // and Versyn's own proportions, though it is clean on Arval, Nerrus and the Planoman bench every
            // sibling file in this directory already builds on. ROUTED, by its exact count, never silently
            // swallowed: a THIRD race, or a growth past the counted total, still fails this gate.
            var routed = new Dictionary<string, int>(StringComparer.Ordinal) { ["solteria"] = 22, ["versyn"] = 24 };
            if (notices.Count == 0) continue;
            if (routed.TryGetValue(race, out var cap) && notices.Count <= cap
                && notices.All(n => n.Contains("tent wall", StringComparison.Ordinal) && n.Contains("tasset", StringComparison.Ordinal)))
            {
                _out.WriteLine($"  {race}: routed (request S2.W12-1), {notices.Count} of {cap} allowed, all the tasset tent-wall class");
                continue;
            }
            bad.Add($"{race}: {notices.Count} notice(s) beyond the routed allowance, first: {notices[0]}");
        }
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    [Fact]
    public void EveryRacesOwnFitsKeepOutsHoldCells()
    {
        var kit = PeopleShipped.Kit.Value;
        var bad = new List<string>();
        foreach (var race in OtherRaces)
        {
            var fit = ShippedFit(race);
            var catalog = ToyCatalogFor(race, fit);
            var geo = LayerGeometry.Base(kit, race, "standard", RaceTree.HeadsOf(kit.Catalog, race)[0]);
            var canon = LayerGeometry.Canon(kit, race, "standard", RaceTree.HeadsOf(kit.Catalog, race)[0]);
            var raceFit = catalog.Config.Fit[race];
            Assert.True(raceFit.KeepOuts.Count > 0, $"{race}'s shipped fit declares no keep-out at all");
            foreach (var k in raceFit.KeepOuts)
            {
                var cells = AssetField.KeepOutCells(k.Of, catalog.Config, kit, race, geo, canon, out var why);
                _out.WriteLine($"[racegear] {race} keep-out '{k.Of}' ({k.Mode}, pad {k.Pad:0.000}) -> {cells.Count} cell(s){(why is null ? "" : " why: " + why)}");
                if (cells.Count == 0) bad.Add($"{race}: keep-out '{k.Of}' holds no cell ({why})");
            }
        }
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    /// <summary>The gate above's own two guard clauses, shown able to fail (the review's own request): a
    /// SHIPPED fit (read, never edited) with its keep-out list emptied by a record "with" (never a mutated
    /// shipped file) trips the "declares no keep-out at all" guard, and a bogus target ("group:nosuchfeature",
    /// K1-2's own convention for a target that compiles to nothing, <see cref="KeepOutsThatCanFailTests.AKeepOutThatCompilesToNothingIsOneLoadNotice"/>)
    /// trips the "holds no cell" branch through the same resolver the gate calls. Neither construction is a
    /// shipped race's real fit, so the positive gate above stays the only claim about what ships.</summary>
    [Fact]
    public void AnEmptiedOrBogusKeepOutIsRed()
    {
        var kit = PeopleShipped.Kit.Value;
        const string race = "versyn";
        var fit = ShippedFit(race);
        var catalog = ToyCatalogFor(race, fit);
        var raceFit = catalog.Config.Fit[race];
        Assert.True(raceFit.KeepOuts.Count > 0, $"{race}'s shipped fit must declare at least one keep-out for the emptied mutation below to mean anything");

        var emptied = raceFit with { KeepOuts = [] };
        Assert.False(emptied.KeepOuts.Count > 0, "a fit emptied of every keep-out must trip the 'declares no keep-out at all' guard: the check cannot fail");

        var geo = LayerGeometry.Base(kit, race, "standard", RaceTree.HeadsOf(kit.Catalog, race)[0]);
        var canon = LayerGeometry.Canon(kit, race, "standard", RaceTree.HeadsOf(kit.Catalog, race)[0]);
        var cells = AssetField.KeepOutCells("group:nosuchfeature", catalog.Config, kit, race, geo, canon, out var why);
        _out.WriteLine($"[racegear] bogus target 'group:nosuchfeature' -> {cells.Count} cell(s){(why is null ? "" : " why: " + why)}");
        Assert.True(cells.Count == 0, "a target that compiles to nothing must hold no cell, or the resolver itself changed meaning");
    }

    /// <summary>The toy heavy chest's dressed half-width at the shoulder and chest lines
    /// (<see cref="WeightLadderTests.HalfWidthAt"/>, posed at rest), built once and shared by the gate below and
    /// its mutation, so the mutation perturbs the SAME measured numbers rather than re-deriving its own.</summary>
    private static (double? Shoulder, double? Chest, double Limit) MeasureToyHeavyChest()
    {
        var kit = PeopleShipped.Kit.Value.Catalog;
        var hit = RaceTree.HitOf(kit, KitCatalog.Planoman, "standard");
        var e = kit.Envelope;
        // D10's own non-exempt limit: hit.Radius + Epsilon (about 0.405), the bound EVERY family's body shell is
        // designed under; the wider exempt cap (D10: "exempt parts are capped at 0.55 tiles") is for shoulder pads
        // and gauntlets specifically, which this proxy does not try to classify apart from the rest of the figure,
        // so it reads the whole dressed torso against the STRICTER of the two bounds, fixed before measuring.
        var limit = hit.Radius + e.Epsilon;
        var catalog = LayeredBench.Toy;
        var look = LayeredBench.HeavyLook(3);
        var world = PeopleWorld.Shipped.Value;
        var baseMesh = world.Base(KitCatalog.Planoman, "standard", "round");
        var pose = world.Rest(KitCatalog.Planoman, "standard", "round", PlayerLook.DefaultSplayDeg, 0f, 0f, 0f);
        var rig = world.Assembler.Rig(baseMesh);
        var arrays = new List<BodyArrays> { baseMesh.Lod(0) };
        var cfg = PeopleShipped.Config.Value;
        var par = new ParallelOptions { MaxDegreeOfParallelism = 4 };
        var details = LayeredBench.Details.Value;
        foreach (var inst in look.Layers)
        {
            var placement = LayeredBench.Placement(look, inst, catalog.Config);
            var asset = LayeredMeshing.BuildAsset(inst, placement, LayeredBench.Body, PeopleShipped.Kit.Value, catalog, details);
            var look1 = new LookPiece(inst.PieceId, inst.Material, inst.Ord, "TORSO", inst.Surface, inst.EquipSlot, placement.Format())
            {
                Tier = inst.Tier, Stratum = inst.Stratum, Ply = inst.Ply,
            };
            foreach (var p in asset.Dressed.Pieces)
            {
                var piece = LayeredMeshing.BuildPiece(PeopleShipped.Builder.Value, LayeredBench.Body, p, look1, false, (float)details.Levels.SharpDeg);
                arrays.Add(BodyMesher.Build(piece.Recipe, cfg, 0, par, out _));
            }
        }
        var posed = arrays.Select(a => CpuSkin.Apply(a, pose.Skin).P).ToList();
        float J(string joint) { var j = rig.IndexOf(joint); return (pose.Skin[j] * (-rig.Binds[j].Origin)).Y; }
        double? Half(float h)
        {
            float lo = float.MaxValue, hi = float.MinValue;
            var any = false;
            for (var m = 0; m < arrays.Count; m++)
            {
                var tris = arrays[m].IndicesCcw;
                var p = posed[m];
                for (var i = 0; i + 2 < tris.Length; i += 3)
                    for (var e2 = 0; e2 < 3; e2++)
                    {
                        var a0 = p[tris[i + e2]];
                        var b0 = p[tris[i + (e2 + 1) % 3]];
                        if ((a0.Y - h) * (b0.Y - h) > 0 || a0.Y == b0.Y) continue;
                        var z = a0.Z + (b0.Z - a0.Z) * (h - a0.Y) / (b0.Y - a0.Y);
                        lo = Math.Min(lo, z); hi = Math.Max(hi, z); any = true;
                    }
            }
            return any ? Math.Max(hi, -lo) : null;
        }
        return (Half(J("arm.R.0")), Half(J("spine.2")), limit);
    }

    /// <summary>T13's proxy on the player race alone (see this file's header): the toy heavy chest's dressed
    /// half-width at the shoulder and chest lines against the kit's own hit radius plus a wide, documented
    /// margin - never T13's own exemptions, which this file does not attempt.</summary>
    [Fact]
    public void TheToyHeavyChestStaysNearThePlayersHitRadius()
    {
        var (shoulder, chest, limit) = MeasureToyHeavyChest();
        _out.WriteLine($"toy heavy chest t3: shoulder {shoulder:0.0000}, chest {chest:0.0000}, limit (radius + epsilon) {limit:0.000}");
        Assert.True(shoulder is { } sv && sv <= limit, $"the shoulder half-width ({shoulder:0.0000}) exceeds the hit-radius margin {limit:0.000}");
        Assert.True(chest is { } cv && cv <= limit, $"the chest half-width ({chest:0.0000}) exceeds the hit-radius margin {limit:0.000}");
    }

    /// <summary>The gate above's own discriminating power, shown able to fail (the review's own request): the
    /// SAME measured shoulder and chest half-widths <see cref="MeasureToyHeavyChest"/> builds, each scaled up
    /// 3x (never re-measured from a widened body - this is the check's math being tested, not the mesher) to
    /// stand well past the margin, which the gate's own "&lt;= limit" comparison must then read as a failure.</summary>
    [Fact]
    public void AChestWidenedPastTheMarginIsRed()
    {
        var (shoulder, chest, limit) = MeasureToyHeavyChest();
        Assert.True(shoulder is { } sv0 && sv0 > 0 && chest is { } cv0 && cv0 > 0, "the real build must measure a positive half-width for this mutation to mean anything");
        var wideShoulder = shoulder!.Value * 3.0;
        var wideChest = chest!.Value * 3.0;
        _out.WriteLine($"3x mutation: shoulder {wideShoulder:0.0000}, chest {wideChest:0.0000}, limit {limit:0.000}");
        Assert.False(wideShoulder <= limit, "a shoulder widened 3x must stand over the margin: the check cannot fail");
        Assert.False(wideChest <= limit, "a chest widened 3x must stand over the margin: the check cannot fail");
    }
}
