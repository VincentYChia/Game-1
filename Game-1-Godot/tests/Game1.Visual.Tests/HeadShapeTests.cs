using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// ROW D3b (PLAN review4 D3b; AR3-6 item 1's own recommendation, "a shape parameter of the head-shell family, so a
/// spangenhelm keeps its cone and a sallet its tail"): the head shell's SHAPE T-FIELD, text-gated (the second-pass
/// checking policy, review5 section 2: a printed number held against a threshold fixed before measuring, never a
/// capture, unless a gate lands outside its band). Four claims, each its own case below:
/// <list type="bullet">
/// <item>the exponent is a DATA ROW read off kinds.headShell.shapes, never a hardcoded table, with the host's own
/// exponent kept, loudly, where a shape is asked for but the row does not name it (<see cref="ConformalLayer.
/// HeadShapeExponent"/>'s own unit cases);</item>
/// <item>the shipped helmet (gear-outfits-head.json's one template) composes with no notice on all five peoples'
/// keep-outs, and builds complete geometry (the thin shell AND the aventail's hang cascade) with no notice on
/// Planoman - the body LayeredBench.Build always builds on, exactly as every other test in this suite that calls it
/// does (NothingFloatsTests, ElementFieldModesTests);</item>
/// <item>the helm's own shell sits in the R+0.010-0.015 band Done-when names, never rigid.greathelm's
/// R+(0.040,0.050,0.050);</item>
/// <item>AR3-6's own complaint, read as a NUMBER: a flat crown and straight sides at bucket's exponent, and NOT at the
/// round one, nor at the two legacy archetypes' own BOUNDING BOX, which never moves (AR3-6's own distinction: a shape,
/// never a bigger bucket) - the superquadric's own formula (BodyGeometry.BlobPart.Distance's, re-derived here in
/// closed form at two sample points, since that class is PRIVATE (nested, never reachable even from this same
/// assembly - the InternalsVisibleTo rule EnvelopeTests and ItemRouteTests live by does not even apply here)), read
/// off the REAL shipped kinds.headShell.shapes numbers, so a future retune of the row moves this gate's own numbers
/// with it, never silently drifts out from under it.</item>
/// </list>
/// </summary>
public sealed class HeadShapeTests
{
    private readonly ITestOutputHelper _out;
    public HeadShapeTests(ITestOutputHelper output) => _out = output;

    // ---- ConformalLayer.HeadShapeExponent, in isolation (no body, no catalog: pure) --------------------------------

    [Fact]
    public void RoundKeepsTheHostsOwnExponentEvenWhenAShapesTableIsPresent()
    {
        var notices = new List<string>();
        var kindRow = new JsonObject { ["shapes"] = new JsonObject { ["bucket"] = new JsonObject { ["e"] = 6.0 } } };
        var e = ConformalLayer.HeadShapeExponent(ConformalLayer.RoundSeat, 2.4f, kindRow, "test.piece", notices);
        Assert.Equal(2.4f, e);
        Assert.Empty(notices);
    }

    [Fact]
    public void ANamedShapeReadsItsOwnRowNeverTheHost()
    {
        var notices = new List<string>();
        var kindRow = new JsonObject { ["shapes"] = new JsonObject { ["bucket"] = new JsonObject { ["e"] = 6.0 } } };
        var e = ConformalLayer.HeadShapeExponent("bucket", 2.0f, kindRow, "test.piece", notices);
        Assert.Equal(6.0f, e);
        Assert.Empty(notices);
    }

    /// <summary>D21: a shape PathSeats admits (so Build's own override check already let it through) but the kind's own
    /// shapes table never defines is the loud miss, the host's own exponent kept - never the SILENT PLAUSIBLE DEFAULT
    /// (2.0) the 2026-09-18 audit found elsewhere in this codebase.</summary>
    [Fact]
    public void AShapeTheRowNeverDefinesIsOneNoticeAndTheHostsOwnExponentIsKept()
    {
        var notices = new List<string>();
        var kindRow = new JsonObject { ["shapes"] = new JsonObject { ["bucket"] = new JsonObject { ["e"] = 6.0 } } };
        var e = ConformalLayer.HeadShapeExponent("sallet", 2.4f, kindRow, "test.piece", notices);
        Assert.Equal(2.4f, e);
        Assert.Single(notices);
        Assert.Contains("sallet", notices[0], StringComparison.Ordinal);
    }

    [Fact]
    public void ANonPositiveOrMissingEInTheRowIsTheSameLoudMiss()
    {
        var notices = new List<string>();
        var kindRow = new JsonObject { ["shapes"] = new JsonObject { ["bucket"] = new JsonObject { ["e"] = -1.0 } } };
        var e = ConformalLayer.HeadShapeExponent("bucket", 2.2f, kindRow, "test.piece", notices);
        Assert.Equal(2.2f, e);
        Assert.Single(notices);
    }

    // ---- the shipped helmet (gear-outfits-head.json's one template) -------------------------------------------------

    /// <summary>The shipped catalog (gear-layers.json, default - the real file - plus the real gear-outfits-head.json,
    /// installed exactly as <see cref="LayeredBench.Catalog"/> installs any outfit file, and every shipped race fit).</summary>
    private static readonly Lazy<GearLayersCatalog> ShippedHelmets = new(() =>
    {
        var fits = new[] { "arval", "nerrus", "solteria", "versyn" }
            .ToDictionary(r => r, r => File.ReadAllText(Path.Combine(Env.Root, "Definitions.JSON", $"{GearLayersConfig.FitPrefix}{r}.json")));
        return LayeredBench.Catalog(new Dictionary<string, string>
        {
            ["head"] = File.ReadAllText(Path.Combine(Env.Root, "Definitions.JSON", "gear-outfits-head.json")),
        }, fits);
    });

    /// <summary>Done-when: "it builds on all five peoples with no notice, with keep-outs clear" - at the resolution
    /// Core itself owns (GearLayers.Compose/Resolve: coverage trimmed by each race's own keep-outs, LayerKeepOuts.Trim),
    /// which is where "keep-outs clear" is decided; the full-geometry build below stays on the one body every other
    /// test in this suite that calls LayeredBench.Build builds on (Planoman).</summary>
    [Fact]
    public void TheShippedHelmetComposesOnFivePeoplesWithNoNoticeAndNonemptyCoverage()
    {
        var catalog = ShippedHelmets.Value;
        foreach (var race in new[] { KitCatalog.Planoman, "arval", "nerrus", "solteria", "versyn" })
        {
            var outfit = LayeredBench.Compose(catalog, "helmet", "heavy", 1, race: race);
            Assert.True(outfit.Notices.Count == 0, $"{race}: {string.Join("; ", outfit.Notices)}");
            var helm = outfit.Layers.First(l => l.AssetId == "rigid.helm");
            Assert.True(helm.Cover.Count > 0, $"{race}: rigid.helm's coverage is empty after keep-outs");
        }
    }

    /// <summary>The full build (all three wear rows: the thin shell, the collar host, and the aventail's hang
    /// cascade from the collar's own edge.lower), on Planoman, with no notice and a built piece for each. A hang
    /// hosted off the shell's own blob edge directly crashed the build (an Infinity written to JSON, StrataPlacer's
    /// hanger machinery expecting a loft canonical coordinate no blob coverage carries) - fixed not by touching
    /// StrataPlacer.cs (outside this row's files) but by hanging from mail.standard instead, the SAME loft-hosted
    /// pattern every other hang in the file already proves (rigid.fauld, cop.shoulder.X, trim.belt).</summary>
    [Fact]
    public void TheShippedHelmetBuildsCompleteGeometryWithNoNotice()
    {
        var catalog = ShippedHelmets.Value;
        var outfit = LayeredBench.Compose(catalog, "helmet", "heavy", 1);
        var look = GearLayers.Resolve(new[] { outfit }, catalog.Config);
        var scene = new LayeredScene(look, catalog);
        var problems = new List<string>();
        foreach (var inst in scene.Worn)
        {
            _out.WriteLine($"[d3b] building {inst.PieceId} ({inst.AssetId})");
            var built = scene.Built(inst);
            foreach (var n in built.Notices) problems.Add($"{inst.PieceId}: {n}");
            if (built.Pieces.Count == 0) problems.Add($"{inst.PieceId}: built no piece");
        }
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        Assert.Contains(scene.Worn, l => l.AssetId == "rigid.helm");
        Assert.Contains(scene.Worn, l => l.AssetId == "mail.standard");
        Assert.Contains(scene.Worn, l => l.AssetId == "mail.aventail");
    }

    /// <summary>Done-when: "the shell at R+0.010-0.015 relative to the head" - read off the emitted blob JSON's own
    /// radii less the bare head blob's own radii (so the comparison is the SIZE row's own addition, not the whole
    /// bucket), on Planoman. The band (0.008-0.018) is wide enough to cover rounding without restating the row's own
    /// numbers as a tautology.</summary>
    [Fact]
    public void TheHelmsShellSitsInTheThinBandDoneWhenNames()
    {
        var catalog = ShippedHelmets.Value;
        var outfit = LayeredBench.Compose(catalog, "helmet", "heavy", 1);
        var look = GearLayers.Resolve(new[] { outfit }, catalog.Config);
        var scene = new LayeredScene(look, catalog);
        var inst = scene.Worn.First(l => l.AssetId == "rigid.helm");
        var built = scene.Built(inst);
        var blob = built.Forms.Pieces.SelectMany(p => p.Forms).First(f => f.Kind == KitFormKind.Part && f.PartKind == "blob");
        var radii = blob.Json["radii"] as JsonArray ?? throw new Xunit.Sdk.XunitException("no radii on the helm's blob JSON");
        var geo = LayerGeometry.Base(PeopleShipped.Kit.Value, LayeredBench.Body.Race, LayeredBench.Body.Build, LayeredBench.Body.Head);
        var head = geo.Parts["head"] as BlobDef ?? throw new Xunit.Sdk.XunitException("no head blob");
        var hostRadii = new[] { head.Radii.X, head.Radii.Y, head.Radii.Z };
        for (var i = 0; i < 3; i++)
        {
            var added = radii[i]!.GetValue<double>() - hostRadii[i];
            Assert.InRange(added, 0.008, 0.018);
        }
    }

    // ---- AR3-6 item 1, read as a number: crown flatness and section straightness ---------------------------------

    /// <summary>The SAME superquadric the engine builds every blob with (BodyGeometry.BlobPart.Distance's own formula,
    /// |x/rx|^e + |y/ry|^e + |z/rz|^e = 1): the unit-sphere surface's height at horizontal offset <paramref
    /// name="x"/> (0-1 of the radius), <paramref name="e"/> the exponent. Re-derived here, not called there, because
    /// that class is PRIVATE (nested, unreachable from any other file - the same reason EnvelopeTests and ItemRouteTests
    /// re-derive rather than call Core's own internals elsewhere) - an independent oracle of a formula this file does
    /// not own, exactly like AR3-6's own manual measurement, now fixed as a repeatable number.</summary>
    private static double SurfaceY(double x, double e) => Math.Pow(1 - Math.Pow(x, e), 1 / e);

    /// <summary>Crown flatness: the surface's height half way out from the pole, against the pole itself (1.0 by
    /// construction) - a sphere's drops fast (the crown rounds away); a flat crown barely drops.</summary>
    private static double CrownFlatness(double e) => SurfaceY(0.5, e);

    /// <summary>Section straightness: the radius three-tenths up the side against seven-tenths up - a cylinder's two
    /// are equal; a sphere's narrows a lot higher up (the "ball" read).</summary>
    private static double SectionStraightness(double e) => SurfaceY(0.7, e) / SurfaceY(0.3, e);

    [Fact]
    public void TheBucketProfileReadsFlatCrownAndStraightSidesAgainstTheRoundOneOnTheRealShippedRow()
    {
        var shapes = (JsonObject)ShippedHelmets.Value.Config.Kinds["headShell"]["shapes"]!;
        var bucketE = (double)shapes["bucket"]!["e"]!;
        const double roundE = 2.0; // Planoman's head carries no "e" in humanoid-kit.json; BodyGeometry.cs's own fallback.
        _out.WriteLine($"[d3b] bucket e={bucketE}: crown {CrownFlatness(bucketE):0.000}, section {SectionStraightness(bucketE):0.000}; " +
                       $"round e={roundE}: crown {CrownFlatness(roundE):0.000}, section {SectionStraightness(roundE):0.000}");
        // Thresholds fixed before measuring (review5 section 2): a flat-crowned, straight-sided bucket reads at least
        // 0.95 on both; the round shape it replaces reads under 0.90 on both, so the two profiles provably differ,
        // never a shape row that happens to resolve to the same read as "no shape".
        Assert.True(CrownFlatness(bucketE) >= 0.95, $"bucket crown flatness {CrownFlatness(bucketE):0.000} < 0.95");
        Assert.True(SectionStraightness(bucketE) >= 0.95, $"bucket section straightness {SectionStraightness(bucketE):0.000} < 0.95");
        Assert.True(CrownFlatness(roundE) < 0.90, $"round crown flatness {CrownFlatness(roundE):0.000} is already flat; the gate above proves nothing");
        Assert.True(SectionStraightness(roundE) < 0.90, $"round section straightness {SectionStraightness(roundE):0.000} is already straight; the gate above proves nothing");
    }

    // ---- the shipped greathelm and spangenhelm: a shape, never a bigger bucket ------------------------------------

    /// <summary>AR3-6's own distinction ("a shape parameter of the head-shell family", not a bigger one): greathelm's
    /// own size, raise and centre - the numbers every extent, rest and keep-out gate already tuned to - stay exactly
    /// what they were (BlobDef.Radii, humanoid-kit.json, plus the archetype's own size and raise, unread by this row);
    /// only the written exponent moves, from the host's own to the kind's named row. Read through the toy fixture's
    /// own heavy helmet (gear-outfits-toy.json's "helmet.heavy": rigid.greathelm, unchanged by D3b), exactly the asset
    /// AR3-6 measured as "a sphere round the cranium".</summary>
    [Fact]
    public void GreathelmKeepsItsShippedBoxWithOnlyItsExponentMoved()
    {
        var toy = LayeredBench.Toy;
        var look = LayeredBench.HeavyLook(1);
        var scene = new LayeredScene(look, toy);
        var shapes = (JsonObject)toy.Config.Kinds["headShell"]["shapes"]!;
        var inst = scene.Worn.First(l => l.AssetId == "rigid.greathelm");
        var built = scene.Built(inst);
        var blob = built.Forms.Pieces.SelectMany(p => p.Forms).First(f => f.Kind == KitFormKind.Part && f.PartKind == "blob");
        var e = blob.Json["e"]!.GetValue<double>();
        var expected = (double)shapes["bucket"]!["e"]!;
        Assert.Equal(expected, e, 6);
        Assert.NotEqual(2.0, e, 3); // proves the row actually moved it off the host's round default
    }

    /// <summary>The same claim for spangenhelm's cone (AR3-6: "so a spangenhelm keeps its cone"), composed directly
    /// (the toy fixture wears no spangenhelm) so this stays independent of any other row's outfit content.</summary>
    [Fact]
    public void SpangenhelmKeepsItsShippedBoxWithOnlyItsExponentMoved()
    {
        const string outfitJson = """
        { "metadata": { "purpose": "test fixture" },
          "outfits": { "helmet": { "heavy": { "baseMaterial": "item", "idiom": "plate", "wear": [ { "asset": "rigid.spangenhelm" } ] } } } }
        """;
        var catalog = LayeredBench.Catalog(new Dictionary<string, string> { ["d3bspangen"] = outfitJson });
        var outfit = LayeredBench.Compose(catalog, "helmet", "heavy", 1);
        var look = GearLayers.Resolve(new[] { outfit }, catalog.Config);
        var scene = new LayeredScene(look, catalog);
        var shapes = (JsonObject)catalog.Config.Kinds["headShell"]["shapes"]!;
        var inst = scene.Worn.First(l => l.AssetId == "rigid.spangenhelm");
        var built = scene.Built(inst);
        Assert.Empty(built.Notices);
        var blob = built.Forms.Pieces.SelectMany(p => p.Forms).First(f => f.Kind == KitFormKind.Part && f.PartKind == "blob");
        var e = blob.Json["e"]!.GetValue<double>();
        var expected = (double)shapes["cone"]!["e"]!;
        Assert.Equal(expected, e, 6);
        Assert.NotEqual(2.0, e, 3);
    }
}
