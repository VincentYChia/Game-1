using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// Row FX-8 (audit S1-038, found by FX-3: <c>Game1Work/w19/requests/FX-3-5.md</c>; ledger
/// <c>Game1Work/review6/stage1/LEDGER.md</c> row S1-038). <c>boots.heavy.rigid.sabaton.L/R</c> handed the assembler no
/// LOD0 vertex on Versyn at T1 (both feet), with no notice; T4 and the other four peoples built it. Measured through the
/// game's own chain (<see cref="ShippedArmourBench"/>, exactly as <see cref="LaneCChestSmokeTests"/> measures the chest
/// templates) - never a rule of this file's own, so a cell that cannot build is the game's own exception or empty-piece
/// list, never a judgement call here.
/// <para>ROOT CAUSE (S2.FX-8's own investigation, logged in checkpoints/people/S2.FX-8/PROGRESS.md): at T1, <c>n1: 2</c>
/// gives the sabaton two wide, heavily overlapping lames (<c>LayerBuilder.Lames</c>'s count law, D120); each one's
/// <see cref="LayerBuilder"/>.BlobLame half-height is then a large fraction of the Versyn foot blob's own horizontal
/// reach (narrower than Planoman's foot, the measured passing case at the very same tier and width) - wide enough that
/// the body mesher's field baker resolved no surface for it at all. Forcing the lame count up to what T4 already uses
/// (the diagnostic <c>FX8_FORCEN</c> env var, removed once the cause was confirmed) built it every time, so the fix
/// halves an over-wide FOOT lame instead of guessing at the baker's own threshold: a lame already inside the measured
/// safe ratio is untouched, byte for byte (Planoman's T1 sabaton and every other already-building cell keep their exact
/// plate count and ids), and only a band that crosses it splits into two, reported by name (G4).</para>
/// <para>WHAT IS PINNED: the shipped <c>boots.heavy</c> template (the sabaton's only shipped home) at T1-T4 on all five
/// peoples, every worn piece drawn; and the general rule a lame stack with no span length is a notice naming the piece,
/// never a silent empty mesh (G4), shown by a planted row exactly as <see cref="LaneCChestSmokeTests.AHangWithNoSidesIsSaidByNameAtLoadAndAtBuild"/>
/// shows the hang kind's own version of the same rule.</para>
/// Deterministic: no RNG, no clock; peoples and tiers in a fixed order.
/// </summary>
public class SabatonLameTests
{
    private readonly ITestOutputHelper _out;

    public SabatonLameTests(ITestOutputHelper output) => _out = output;

    private const string Boots = "boots";
    private static readonly int[] AllTiers = [1, 2, 3, 4];

    /// <summary>One cell's verdict line, and its problems (an exception, or an empty piece) added to <paramref name="problems"/>,
    /// exactly as <see cref="LaneCChestSmokeTests"/>'s own Judge reads a cell.</summary>
    private string Judge(ShippedArmourBench.Cell cell, List<string> problems)
    {
        var line = cell.Error is null
            ? $"built: {cell.Meshes.Count} meshes, {cell.Empty.Count} empty piece(s)"
            : $"NOT BUILT: {cell.ErrorText}";
        if (cell.Error is not null) problems.Add($"{cell.Label}: not built: {cell.ErrorText}");
        foreach (var e in cell.Empty) problems.Add($"{cell.Label}: the worn piece {e} draws no vertex");
        _out.WriteLine($"[fx8] {cell.Label}: {line}{(cell.Empty.Count > 0 ? " (" + string.Join(", ", cell.Empty) + ")" : "")}");
        return line;
    }

    /// <summary>
    /// S1-038's own cell and its gates (G1, G2): the sabaton builds on Versyn at every tier (T1 was the audited failure;
    /// T1-T4 are all measured so a future tier change cannot reopen it at a tier nobody looked at), both feet, with no
    /// worn piece left undrawn.
    /// </summary>
    [Fact]
    public void TheVersynHeavySabatonBuildsAtEveryTier()
    {
        var (c, _, _) = ShippedArmourBench.Shipped.Value;
        var problems = new List<string>();
        foreach (var tier in AllTiers)
            Judge(ShippedArmourBench.Build(c, Boots, "heavy", tier, "versyn"), problems);
        Assert.True(problems.Count == 0, "the Versyn heavy sabaton does not build at every tier:\n" + string.Join("\n", problems));
    }

    /// <summary>
    /// G2: the found cell's own template on every other people too (the fix touches BlobLame generally, scoped to the
    /// foot host, never a Versyn-only branch), T1-T4, so a narrower people than Versyn's own foot would be caught here
    /// first rather than shipping unmeasured.
    /// </summary>
    [Fact]
    public void TheHeavyBootBuildsOnEveryPeopleAtEveryTier()
    {
        var (c, _, _) = ShippedArmourBench.Shipped.Value;
        var problems = new List<string>();
        var built = 0;
        foreach (var tier in AllTiers)
            foreach (var race in ShippedArmourBench.Peoples)
            {
                var cell = ShippedArmourBench.Build(c, Boots, "heavy", tier, race);
                Judge(cell, problems);
                if (cell.Error is null && cell.Empty.Count == 0) built++;
            }
        var total = AllTiers.Length * ShippedArmourBench.Peoples.Length;
        _out.WriteLine($"[fx8] boots.heavy x T1-T4 x 5 peoples: {built} of {total} built with every piece drawn");
        Assert.True(problems.Count == 0, "boots.heavy does not build with every piece drawn on some people/tier:\n" + string.Join("\n", problems));
    }

    /// <summary>
    /// THE RULE ON A PLANTED ROW (G4; red-able by construction): the shipped files with the sabaton's <c>n1</c> taken
    /// down to 1, so its single lame spans the whole foot height - far wider than any shipped lame, past the safe ratio
    /// on every people's foot blob, not only the narrow Versyn one S1-038 found. The BUILD must say so by name
    /// (<see cref="LayerBuilder"/>'s own "splits in two" notice naming the piece, S1-038) and still draw a full plate
    /// (never hand the assembler a silent empty mesh with nothing to explain it, G4).
    /// </summary>
    [Fact]
    public void AnOverWideFootLameSplitsAndSaysSoByName()
    {
        var layersText = File.ReadAllText(Path.Combine(Env.Root, "Definitions.JSON", GearLayersConfig.LayersFile));
        var planted = JsonNode.Parse(layersText)!.AsObject();
        var sabaton = (JsonObject)planted["assets"]!["rigid.sabaton.X"]!;
        Assert.Equal("foot.X", ((JsonArray)sabaton["span"]!)[0]!.GetValue<string>());
        sabaton["n1"] = 1;
        var (cfg, loadNotices) = LoadPlanted(planted.ToJsonString());
        foreach (var n in loadNotices) _out.WriteLine($"[fx8] plant load notice: {n}");
        var (catalog, _) = GearLayersCatalog.Create(cfg, PeopleShipped.Catalog.Value, LayeredBench.Details.Value, PeopleShipped.Context.Value.Gear);
        var cell = ShippedArmourBench.Run(catalog, Boots, "heavy", 1, KitCatalog.Planoman,
                                          () => ShippedArmourBench.Compose(catalog, Boots, "heavy", 1, KitCatalog.Planoman));
        _out.WriteLine($"[fx8] plant build: {(cell.Error is null ? "built" : "NOT BUILT: " + cell.ErrorText)}, {cell.Empty.Count} empty piece(s)");
        Assert.True(cell.Look is not null, "the planted boots.heavy did not compose: " + cell.ErrorText);
        var said = cell.Notices.Where(n => n.Contains("rigid.sabaton", StringComparison.Ordinal)).Distinct(StringComparer.Ordinal).ToList();
        foreach (var n in said) _out.WriteLine($"[fx8] plant sabaton notice: {n}");
        Assert.Contains(said, n => n.Contains("splits in two", StringComparison.Ordinal) && n.Contains("S1-038", StringComparison.Ordinal));
        Assert.DoesNotContain(cell.Empty, e => e.StartsWith("boots.heavy.rigid.sabaton.", StringComparison.Ordinal));
    }

    /// <summary>
    /// G4's OTHER half, taken directly (fix step after review rv-S2.FX-8): <see cref="Game1.Godot.GearLayersConfig"/>'s
    /// own content validator (its generic <c>case "span"</c> row) already refuses a non-ascending span at LOAD time for
    /// any asset defined in a shipped JSON file (confirmed empirically: the first version of this test tried a planted
    /// file with <c>s0==s1</c> and the loader's own "each pair of a span is ascending" exception fired before
    /// <see cref="LayerBuilder"/>.Lames ever ran). So the runtime guard added by this row cannot be shown through a
    /// content FILE; it is defence for the one caller that bypasses the file loader, <see cref="LayerBuilder.BuildForms"/>
    /// itself, a PUBLIC entry point any future caller (a procedural asset, an invented item's layered path) may reach with
    /// a hand-built <see cref="LayerInstance"/> whose Params the file validator never saw. This test reaches exactly that
    /// caller: a shipped sabaton instance, read back from the real catalog, its own Params record CLONED and its span's
    /// s1 set equal to s0 (no file, no loader - the record's own <c>with</c>), fed straight into
    /// <see cref="LayeredMeshing.BuildAsset"/> the same way the real layered-meshing chain would. The placement is built
    /// from the UNMUTATED instance first (its stations come from <c>LayerInstance.Cover</c>, which the catalog already
    /// compiled from the real, valid span - never from the raw Params read fresh at build time), so only the one guard
    /// under test ever sees the broken span.
    /// </summary>
    [Fact]
    public void ALameStackWithNoSpanLengthIsSaidByNameAtBuildThroughTheBuildFormsEntryPoint()
    {
        var (c, _, _) = ShippedArmourBench.Shipped.Value;
        var look = GearLayers.Resolve([LayeredBench.Compose(c, Boots, "heavy", 1, "steel", KitCatalog.Planoman)], c.Config);
        var inst = look.Layers.Single(l => l.PieceId == "boots.heavy.rigid.sabaton.L");
        var placement = LayeredBench.Placement(look, inst, c.Config);
        var mutatedParams = inst.Params.DeepClone()!.AsObject();
        var span = (JsonArray)mutatedParams["span"]!;
        var s0 = span[1]!.DeepClone();
        span[2] = s0; // s1 := s0: a span with no length, never reachable through any shipped file (see above).
        var mutated = inst with { Params = mutatedParams };
        var details = LayeredBench.Details.Value;
        var asset = LayeredMeshing.BuildAsset(mutated, placement, LayeredBench.Body, PeopleShipped.Kit.Value, c, details);
        foreach (var n in asset.Forms.Notices) _out.WriteLine($"[fx8] BuildForms notice (mutated span): {n}");
        Assert.Contains(asset.Forms.Notices, n => n.Contains("a lame stack's span has no length", StringComparison.Ordinal)
                                                    && n.Contains(inst.PieceId, StringComparison.Ordinal));
        Assert.Empty(asset.Forms.Pieces); // "nothing is drawn" (D21): the guard returns before the per-lame loop, so no plate is built - never a crash.
    }

    /// <summary>The shipped layer, outfit and fit files in a scratch content root with gear-layers.json replaced, loaded
    /// as the game loads them (the load's notices returned, never asserted empty: the plant is MEANT to be said) - the
    /// same helper <see cref="LaneCChestSmokeTests"/> uses for its own planted rows.</summary>
    private static (GearLayersConfig Config, IReadOnlyList<string> Notices) LoadPlanted(string layers)
    {
        var root = Path.Combine(Path.GetTempPath(), "fx8-plant-" + Guid.NewGuid().ToString("N"));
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
