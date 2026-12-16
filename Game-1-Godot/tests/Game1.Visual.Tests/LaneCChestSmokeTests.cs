using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// The chest templates built the way the game builds them, every piece of them DRAWN.
/// <para>HISTORY (row FX-1; audit S1-002, S1-003, S3-035). S2.LANE-C wrote this file to catch a chest that cannot build,
/// but its first case meshed each layer instance on its own (BuildAsset, BuildPiece, BodyMesher.Build), never assembled,
/// and excused a piece of 0 vertices as "a trait of the headless harness"; S2.CR1 added an assembled case, but it judged
/// only the whole figure's vertex count, which the base body alone keeps above 0. So the light and padded chests, whose
/// skirt had no <c>sides</c> and meshed nothing, failed on every people and tier in the lab and the battery while these
/// cases had nothing to say about which piece was empty. The cases below build through the game's own chain
/// (<see cref="ShippedArmourBench"/>: PlayerLook.For, LayeredMeshing.MeshesOf, LookAssembler.Conformal, LookAssembler.Assemble, on the SHIPPED
/// layer, outfit and fit files, as PeopleConfigs loads them) and fail on any worn piece that draws no vertex
/// (<see cref="ShippedArmourBench.Cell.Empty"/>), whether or not the assembler happens to throw for it.</para>
/// <para>WHAT IS PINNED: every shipped chest template at T1-T4 on Planoman; the light and padded chests at T1-T4 on all five
/// peoples; the shipped <c>leather_tunic</c> (it routes to the light chest, from its JSON fields) drawn on the layered path
/// on all five peoples; and the hang rule itself on a planted row (a skirt with no sides is a load notice and a build
/// error, each naming the asset, never an empty mesh: fix guideline G4); and the seat gate on a planted row (a skirt
/// whose hanger the outfit does not wear is said by the builder and fails <see cref="Seated"/>; row FX-1's fix step).</para>
/// Deterministic: no RNG, no clock; templates, tiers and peoples in a fixed order.
/// </summary>
public class LaneCChestSmokeTests
{
    private readonly ITestOutputHelper _out;

    public LaneCChestSmokeTests(ITestOutputHelper output) => _out = output;

    private const string Chest = "chestplate";

    /// <summary>The audit's failing templates (S1-002): the two chest outfits whose skirt is a soft hang.</summary>
    private static readonly string[] SkirtedChests = ["light", "padded"];

    private static readonly int[] AllTiers = [1, 2, 3, 4];

    /// <summary>One cell's verdict line, and its problems (an exception, or an empty piece) added to <paramref name="problems"/>.</summary>
    private string Judge(ShippedArmourBench.Cell cell, List<string> problems)
    {
        var line = cell.Error is null
            ? $"built: {cell.Meshes.Count} meshes, {cell.Empty.Count} empty piece(s)"
            : $"NOT BUILT: {cell.ErrorText}";
        if (cell.Error is not null) problems.Add($"{cell.Label}: not built: {cell.ErrorText}");
        foreach (var e in cell.Empty) problems.Add($"{cell.Label}: the worn piece {e} draws no vertex");
        _out.WriteLine($"[fx1] {cell.Label}: {line}{(cell.Empty.Count > 0 ? " (" + string.Join(", ", cell.Empty) + ")" : "")}");
        return line;
    }

    /// <summary>
    /// Every chest template the shipped outfit files claim, at T1-T4 on Planoman, through the game's chain, with every worn
    /// piece drawn. (The two cases this replaces: S2.LANE-C's per-instance mesh, which excused an empty piece, and S2.CR1's
    /// assembled case, which judged only the figure's total.)
    /// </summary>
    [Fact]
    public void EveryShippedChestTemplateAssemblesWithEveryPieceDrawn()
    {
        var (c, _, _) = ShippedArmourBench.Shipped.Value;
        var outfits = ShippedArmourBench.Templates(c).Where(t => t.Slot == Chest).Select(t => t.Outfit).ToList();
        Assert.Contains("light", outfits);
        Assert.Contains("padded", outfits);
        var problems = new List<string>();
        var cells = 0;
        foreach (var outfit in outfits)
            foreach (var tier in AllTiers)
            {
                Judge(ShippedArmourBench.Build(c, Chest, outfit, tier, KitCatalog.Planoman), problems);
                cells++;
            }
        _out.WriteLine($"[fx1] planoman chest templates: {cells} cells, {problems.Count} problem(s)");
        Assert.True(problems.Count == 0, "a chest template does not draw every worn piece:\n" + string.Join("\n", problems));
    }

    /// <summary>
    /// Audit S1-002's cells: the light and the padded chest, T1-T4, on all five peoples (40 cells), each built and each worn
    /// piece drawn (G2: the found cell, more of its kind, and peoples other than Planoman).
    /// </summary>
    [Fact]
    public void TheLightAndPaddedChestsBuildOnEveryPeopleAtEveryTier()
    {
        var (c, _, _) = ShippedArmourBench.Shipped.Value;
        var problems = new List<string>();
        var built = 0;
        foreach (var outfit in SkirtedChests)
            foreach (var tier in AllTiers)
                foreach (var race in ShippedArmourBench.Peoples)
                {
                    var cell = ShippedArmourBench.Build(c, Chest, outfit, tier, race);
                    Judge(cell, problems);
                    if (cell.Error is null && cell.Empty.Count == 0) built++;
                    Seated(cell, problems);
                }
        var total = SkirtedChests.Length * AllTiers.Length * ShippedArmourBench.Peoples.Length;
        _out.WriteLine($"[fx1] light+padded x T1-T4 x 5 peoples: {built} of {total} built with every piece drawn");
        Assert.True(problems.Count == 0, "the light or padded chest does not build:\n" + string.Join("\n", problems));
    }

    /// <summary>
    /// THE SEAT (G4): the skirt of a built cell hangs from a hanger its own outfit wears, so Core wrote it a station
    /// (<c>st=&lt;part&gt;:&lt;s&gt;</c> in its placement, StrataPlacer.HangerEdge) and neither the composer nor the builder said
    /// it hangs from nothing (StrataPlacer.DanglingHangers' "is not worn", LayerBuilder.HangerEdge's "is not in the look" and
    /// "has no station"). The padded skirt failed exactly this before row FX-1: its default hanger, the belt, is not worn by
    /// the padded chest, so its placement carried "st=" empty and the builder seated it, silently, on the band row of a belt
    /// nobody draws.
    /// </summary>
    private void Seated(ShippedArmourBench.Cell cell, List<string> problems)
    {
        if (cell.Look is not { } look) return;
        foreach (var p in look.Pieces.Where(p => p.Source?.Instance is { } i && GearLayers.BaseOf(i.AssetId) == "soft.skirt"))
        {
            var st = p.Param.Split(';').FirstOrDefault(k => k.StartsWith("st=", StringComparison.Ordinal)) ?? "st=";
            var station = st.Length > 3 ? st[3..].Split(':') : [];
            _out.WriteLine($"[fx1-seat] {cell.Label}: {p.PieceId} hangs from {p.Source!.Instance!.Params["hanger"]} at " +
                           (station.Length >= 2 ? $"{station[0]} s {station[1]}" : "NO STATION"));
            if (station.Length < 2) problems.Add($"{cell.Label}: {p.PieceId} resolves no seat (no station in its placement)");
        }
        var misses = look.Notices.Concat(cell.Notices)
                         .Where(n => n.Contains("soft.skirt", StringComparison.Ordinal)
                                     && (n.Contains("is not worn", StringComparison.Ordinal) || n.Contains("is not in the look", StringComparison.Ordinal)
                                         || n.Contains("has no station", StringComparison.Ordinal) || n.Contains("names no hanger", StringComparison.Ordinal)))
                         .Distinct(StringComparer.Ordinal).ToList();
        foreach (var n in misses) problems.Add($"{cell.Label}: seat notice: {n}");
    }

    /// <summary>
    /// The shipped <c>leather_tunic</c>, from the game's own equipment files, equipped alone on each of the five peoples: it
    /// is drawn ON THE LAYERED PATH (every chest piece of its look is a layered asset, and its skirt is among them, so the
    /// item reached the light template from its JSON fields, never a legacy fall-back) and every worn piece draws.
    /// </summary>
    [Fact]
    public void TheShippedLeatherTunicDrawsOnTheLayeredPathOnEveryPeople()
    {
        var (c, _, _) = ShippedArmourBench.Shipped.Value;
        var problems = new List<string>();
        foreach (var race in ShippedArmourBench.Peoples)
        {
            var cell = ShippedArmourBench.BuildItem(c, Chest, "leather_tunic", race);
            Judge(cell, problems);
            Seated(cell, problems);
            if (cell.Look is not { } look) continue;
            var chest = look.Pieces.Where(p => p.EquipSlot == Chest).ToList();
            var legacy = chest.Where(p => p.Source is null).Select(p => p.PieceId).ToList();
            var skirt = chest.Count(p => p.Source?.Instance is { } i && GearLayers.BaseOf(i.AssetId) == "soft.skirt");
            _out.WriteLine($"[fx1] {race} leather_tunic: {chest.Count} chest pieces, {legacy.Count} not layered, {skirt} skirt piece(s)");
            if (chest.Count == 0) problems.Add($"{race} leather_tunic: no chest piece in the look");
            if (legacy.Count > 0) problems.Add($"{race} leather_tunic: pieces not on the layered path: {string.Join(", ", legacy)}");
            if (skirt == 0) problems.Add($"{race} leather_tunic: no soft.skirt piece (it did not reach the light chest template)");
        }
        Assert.True(problems.Count == 0, "the shipped leather_tunic does not draw on the layered path:\n" + string.Join("\n", problems));
    }

    /// <summary>
    /// THE RULE ON A PLANTED ROW (G4; red-able by construction): the shipped files with soft.skirt's sides taken out of both
    /// of its weight rows. The load must say so, naming the asset (GearLayersFileReader.CheckWornHangSides), and building
    /// the light chest must stop with an error that names the hang (LayerBuilder's Hang), never with an empty piece or the
    /// assembler's "no mesh was handed in". A second plant gives one weight row sides and not the other: a broken row,
    /// refused at load by name (HangSidesAtEveryWeight).
    /// </summary>
    [Fact]
    public void AHangWithNoSidesIsSaidByNameAtLoadAndAtBuild()
    {
        var layersText = File.ReadAllText(Path.Combine(Env.Root, "Definitions.JSON", GearLayersConfig.LayersFile));

        // Plant 1: no sides anywhere on the skirt (it then leaves them to the outfit, and no outfit names them).
        var bare = JsonNode.Parse(layersText)!.AsObject();
        var weights = (JsonObject)bare["assets"]!["soft.skirt"]!["byWeight"]!;
        foreach (var (_, row) in weights) ((JsonObject)row!).Remove("sides");
        ((JsonObject)bare["assets"]!["soft.skirt"]!).Remove("sides");
        var (cfg, notices) = LoadPlanted(bare.ToJsonString());
        foreach (var n in notices) _out.WriteLine($"[fx1] plant 1 notice: {n}");
        Assert.Contains(notices, n => n.Contains("outfits.chestplate.light", StringComparison.Ordinal) && n.Contains("'soft.skirt'", StringComparison.Ordinal)
                                      && n.Contains("names none", StringComparison.Ordinal));
        Assert.Contains(notices, n => n.Contains("outfits.chestplate.padded", StringComparison.Ordinal) && n.Contains("'soft.skirt'", StringComparison.Ordinal));
        var (catalog, _) = GearLayersCatalog.Create(cfg, PeopleShipped.Catalog.Value, LayeredBench.Details.Value, PeopleShipped.Context.Value.Gear);
        var cell = ShippedArmourBench.Run(catalog, Chest, "light", 1, KitCatalog.Planoman,
                                          () => ShippedArmourBench.Compose(catalog, Chest, "light", 1, KitCatalog.Planoman));
        _out.WriteLine($"[fx1] plant 1 build: {(cell.Error is null ? "built (WRONG)" : cell.ErrorText)}");
        Assert.NotNull(cell.Error);
        Assert.Contains("soft.skirt", cell.ErrorText, StringComparison.Ordinal);
        Assert.Contains("a hang needs sides", cell.ErrorText, StringComparison.Ordinal);
        Assert.DoesNotContain("no mesh was handed in", cell.ErrorText, StringComparison.Ordinal);

        // Plant 2: the light row names sides, the medium row resolves none.
        var half = JsonNode.Parse(layersText)!.AsObject();
        ((JsonObject)half["assets"]!["soft.skirt"]!["byWeight"]!["medium"]!).Remove("sides");
        ((JsonObject)half["assets"]!["soft.skirt"]!).Remove("sides");
        var (halfCfg, halfNotices) = LoadPlanted(half.ToJsonString());
        foreach (var n in halfNotices) _out.WriteLine($"[fx1] plant 2 notice: {n}");
        Assert.Contains(halfNotices, n => n.Contains("assets.soft.skirt", StringComparison.Ordinal) && n.Contains("medium", StringComparison.Ordinal)
                                          && n.Contains("resolve none", StringComparison.Ordinal));
        Assert.False(halfCfg.Assets.ContainsKey("soft.skirt"), "a hang row with a weight that resolves no sides must be refused");
    }

    /// <summary>
    /// THE SEAT GATE ON A PLANTED ROW (review rv-S2.FX-1, finding 2; red-able by construction): the shipped files with
    /// soft.skirt's medium <c>hanger</c> taken out, so the padded skirt falls back to the asset's top-level default,
    /// <c>trim.belt:edge.lower</c>, a belt the padded chest does not wear. That is exactly the miss row FX-1 found (the
    /// skirt seated, silently, on the band row of a belt nobody draws), so both new checks must say it: the builder's
    /// LayerBuilder.HangerEdge notice "is not in the look", naming the skirt, and <see cref="Seated"/>, which must report
    /// the skirt as having no station and the miss notice as a problem. Without this plant neither check was ever seen red
    /// (shipped content now seats every skirt), so a regression in either would pass silently.
    /// </summary>
    [Fact]
    public void ASkirtHungFromAnUnwornHangerIsSaidAndFailsTheSeatGate()
    {
        var layersText = File.ReadAllText(Path.Combine(Env.Root, "Definitions.JSON", GearLayersConfig.LayersFile));
        var planted = JsonNode.Parse(layersText)!.AsObject();
        Assert.True(((JsonObject)planted["assets"]!["soft.skirt"]!["byWeight"]!["medium"]!).Remove("hanger"),
                    "the plant expects soft.skirt's medium row to name its own hanger (row FX-1)");
        var (cfg, notices) = LoadPlanted(planted.ToJsonString());
        foreach (var n in notices) _out.WriteLine($"[fx1] plant 3 load notice: {n}");
        var (catalog, _) = GearLayersCatalog.Create(cfg, PeopleShipped.Catalog.Value, LayeredBench.Details.Value, PeopleShipped.Context.Value.Gear);
        var cell = ShippedArmourBench.Run(catalog, Chest, "padded", 1, KitCatalog.Planoman,
                                          () => ShippedArmourBench.Compose(catalog, Chest, "padded", 1, KitCatalog.Planoman));
        _out.WriteLine($"[fx1] plant 3 build: {(cell.Error is null ? "built" : "NOT BUILT: " + cell.ErrorText)}");
        Assert.True(cell.Look is not null, "the planted padded chest did not compose: " + cell.ErrorText);
        var said = cell.Look!.Notices.Concat(cell.Notices).Where(n => n.Contains("soft.skirt", StringComparison.Ordinal)).Distinct(StringComparer.Ordinal).ToList();
        foreach (var n in said) _out.WriteLine($"[fx1] plant 3 skirt notice: {n}");
        Assert.Contains(said, n => n.Contains("'trim.belt:edge.lower' is not in the look", StringComparison.Ordinal));
        var problems = new List<string>();
        Seated(cell, problems);
        foreach (var p in problems) _out.WriteLine($"[fx1] plant 3 seat gate (RED, as planted): {p}");
        Assert.Contains(problems, p => p.Contains("soft.skirt", StringComparison.Ordinal) && p.Contains("resolves no seat", StringComparison.Ordinal));
        Assert.Contains(problems, p => p.Contains("seat notice", StringComparison.Ordinal) && p.Contains("is not in the look", StringComparison.Ordinal));
    }

    /// <summary>The shipped layer, outfit and fit files in a scratch content root with gear-layers.json replaced, loaded as
    /// the game loads them (the load's notices returned, never asserted empty: the plant is MEANT to be said).</summary>
    private static (GearLayersConfig Config, IReadOnlyList<string> Notices) LoadPlanted(string layers)
    {
        var root = Path.Combine(Path.GetTempPath(), "fx1-plant-" + Guid.NewGuid().ToString("N"));
        var defs = Path.Combine(root, "Definitions.JSON");
        Directory.CreateDirectory(defs);
        try
        {
            var shipped = Path.Combine(Env.Root, "Definitions.JSON");
            foreach (var f in Directory.GetFiles(shipped, GearLayersConfig.OutfitsPrefix + "*.json").Concat(Directory.GetFiles(shipped, GearLayersConfig.FitPrefix + "*.json")))
                File.Copy(f, Path.Combine(defs, Path.GetFileName(f)));
            File.WriteAllText(Path.Combine(defs, GearLayersConfig.LayersFile), layers);
            var (config, warning, notices) = GearLayersConfig.Load(root);
            Assert.True(config is not null, $"the planted layered config did not load: {warning}");
            return (config!, notices);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
