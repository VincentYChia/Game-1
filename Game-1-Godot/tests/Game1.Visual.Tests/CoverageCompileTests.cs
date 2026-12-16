using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// COVERAGE INTO FORMS (AR2a; spec 3.8.3's shell row, 3.8.6, 3.8.16, D174, D175): a layer's compiled coverage, cut into
/// atoms at every cell end, becomes ONE shell per covered part span carved by subtract fans exactly where the coverage leaves
/// a sector open; the race's keep-outs trim the coverage first (trim the default; slit, stop, ring and yield by their rules);
/// a cut narrower than two cells of a level is not made there and the gap is painted instead: in the GAP SURFACE, the base
/// suit (row W3: <c>layering.gapSurface</c>, the palette's <c>suit</c> word, its <c>base</c> role), with no notice, so a
/// masked armhole reads as the dark suit beneath, never the miss magenta (request AR2a-1, closed by W3).
///
/// Mutations that turn this file red: the fans laid round the whole section, or not at all (the armhole case); the
/// keep-outs skipped (the feature-volume case: the plate covers the feature); the level groups merged (the narrow-cut case:
/// LOD1 cut through, or LOD0 painted); a slit cut to the wrong end or a stop that keeps the feature (the mode cases); the gap
/// painted in the miss swatch again (the narrow-cut and armpit cases: a miss-colour vertex, or a swatch that is not the suit).
/// </summary>
public class CoverageCompileTests
{
    private readonly ITestOutputHelper _out;

    public CoverageCompileTests(ITestOutputHelper output) => _out = output;

    private static readonly Lazy<LayeredScene> Heavy2 = new(() => new LayeredScene(LayeredBench.HeavyLook(2), LayeredBench.Toy));

    /// <summary>Whether the asset has material just outside its support at a canonical point (a covered sector), read on
    /// the built fields: the asset's last surface crossing stands at least 0.004 out over the support's.</summary>
    private static bool Covered(Func<Vector3, float> asset, Func<Vector3, float> support, string part, double s, double th)
    {
        var (o, d) = LayeredBench.Axis(part, s, th);
        var a = LayeredBench.Ray(asset, o, d, 0.45, 0.0015).Outer;
        var u = LayeredBench.Ray(support, o, d, 0.45, 0.0015).Outer;
        return double.IsFinite(a) && a > u + 0.004;
    }

    [Fact]
    public void TheCuirassIsOneShellOpenAtItsArmholes()
    {
        var scene = Heavy2.Value;
        var cuirass = scene.Layer("chestplate.heavy.rigid.cuirass");
        var b = scene.Built(cuirass);
        var forms = b.Forms.Pieces.SelectMany(p => p.Forms).ToList();
        var shells = forms.Where(f => f.Kind == KitFormKind.Shell).ToList();
        Assert.Single(b.Forms.Pieces);
        Assert.All(shells, s => Assert.Equal("torso", s.Base));
        // Every fan carves a shell of this piece, and every fan's middle lies in an axilla sector (75-105, 255-285) above
        // s 0.62: the cuirass is closed everywhere else.
        var geo = LayerGeometry.Base(PeopleShipped.Kit.Value, "planoman", "standard", "round");
        var fans = forms.Where(f => f.Kind == KitFormKind.Cut).ToList();
        Assert.NotEmpty(fans);
        Assert.All(fans, f => Assert.Contains(shells, s => s.Id == f.CutIn));
        var support = scene.SupportOf(cuirass);
        var me = scene.FieldOf(cuirass);
        foreach (var th in new[] { 90.0, 270.0 })
        {
            Assert.False(Covered(me, support, "torso", 0.78, th), $"the cuirass covers the armhole at theta {th}");
            Assert.True(Covered(me, support, "torso", 0.50, th), $"the cuirass leaves the flank open at theta {th} (s 0.50)");
        }
        foreach (var th in new[] { 0.0, 45.0, 180.0, 135.0 })
            Assert.True(Covered(me, support, "torso", 0.78, th), $"the cuirass is open at theta {th}, s 0.78");
        _out.WriteLine($"cuirass: {shells.Count} shell(s), {fans.Count} fan slabs");
    }

    /// <summary>A toy feature volume (a fit keep-out over the back's middle, mode trim, rigid stratum) trims a toy patch:
    /// the cuirass built on a people with that keep-out is open over the feature and closed beside it; the same cuirass
    /// with the fits off covers it.</summary>
    [Fact]
    public void AToyFeatureVolumeTrimsAToyPatch()
    {
        const string fit = """
{ "metadata": { "purpose": "AR2a's toy feature volume: one keep-out over the back's middle (trim, rigid)" },
  "race": "planoman",
  "fit": { "keepOuts": [ { "of": "part:torso:0.62-0.80@160..200", "pad": 0.010, "mode": "trim", "strata": ["rigid"] } ] },
  "details": {}, "outfits": {} }
""";
        var withFit = LayeredBench.Catalog(new Dictionary<string, string> { ["toy"] = File.ReadAllText(LayeredBench.ToyOutfits) },
                                           new Dictionary<string, string> { ["planoman"] = fit });
        var look = GearLayers.Resolve(new[] { "chestplate" }.Select(s => LayeredBench.Compose(withFit, s, "heavy", 2)), withFit.Config);
        var cuirass = look.ByPiece("chestplate.heavy.rigid.cuirass")!;
        var support = LayeredBench.Union([LayeredBench.BaseBody]);
        var trimmed = LayeredBench.Union(LayeredBench.Build(look, cuirass, withFit).Pieces.Select(p => p.Recipe));
        var whole = LayeredBench.Union(LayeredBench.Build(look, cuirass, withFit.WithoutFits()).Pieces.Select(p => p.Recipe));
        Assert.False(Covered(trimmed, support, "torso", 0.71, 180), "the feature's keep-out did not trim the cuirass");
        Assert.True(Covered(trimmed, support, "torso", 0.71, 140), "the trim reached past its pad");
        Assert.True(Covered(whole, support, "torso", 0.71, 180), "with the fits off the cuirass should cover the back");
        // The trimmed opening's rim is published as edges of the asset (one home with the fans: LayerKeepOuts).
        var b = LayeredBench.Build(look, cuirass, withFit);
        var near = b.Field.Anchors.Where(a => a.Kind == GearGrammar.AnchorKind.Edge && a.Samples.Any(x => Math.Abs(x.Theta - 180) <= 30 && x.S > 0.55 && x.S < 0.86)).ToList();
        Assert.NotEmpty(near);
    }

    [Fact]
    public void TheKeepOutModesCutByTheirRules()
    {
        var geo = LayerGeometry.Base(PeopleShipped.Kit.Value, "planoman", "standard", "round");
        var canon = LayerGeometry.Canon(PeopleShipped.Kit.Value, "planoman", "standard", "round");
        var cfg = LayeredBench.Toy.Config;
        var sleeve = LayeredBench.HeavyLook(2).ByPiece("chestplate.heavy.mail.hauberk")!;
        var cells = sleeve.Cover.Where(c => c.Part == "arm.R").ToList();
        List<CoverCell> Cut(string mode)
        {
            var fit = new RaceLayerFit("planoman", new Dictionary<string, string>(), [], null, new Dictionary<string, IdiomDress>(),
                                       [new FitKeepOut("part:arm.R:0.10-0.15@80..100", 0.0, mode, null, null)], "whole", [], [],
                                       new Dictionary<string, string>(), new Dictionary<string, string>(),
                                       new Dictionary<string, IReadOnlyDictionary<string, OutfitRow>>(), "");
            return LayerKeepOuts.Trim(sleeve, "arm.R", cells, fit, cfg, geo, canon, []);
        }
        bool Holds(List<CoverCell> c, double s, double th) => LayerCoverage.Contains(c, "arm.R", s, th);
        // trim: the feature only.
        var trim = Cut("trim");
        Assert.False(Holds(trim, 0.125, 90));
        Assert.True(Holds(trim, 0.30, 90));
        Assert.True(Holds(trim, 0.125, 120));
        // slit: the feature's arc from the feature to the nearer end of the span (the shoulder, s 0).
        var slit = Cut("slit");
        Assert.False(Holds(slit, 0.05, 90));
        Assert.True(Holds(slit, 0.30, 90));
        Assert.True(Holds(slit, 0.05, 140));
        // stop: the coverage ends short of a feature nearer the start: everything up to it goes.
        var stop = Cut("stop");
        Assert.False(Holds(stop, 0.05, 200));
        Assert.True(Holds(stop, 0.30, 200));
        // yield moves the feature, never the asset.
        Assert.Equal(cells.Count, Cut("yield").Count);
    }

    /// <summary>
    /// D175, the narrow cut: the shoulder cop's armpit opening (theta 200-290 at arm s 0-0.20) is under two LOD1 cells, so
    /// the cop is two shell copies on disjoint level masks - the cut copy (h v 0) carrying the fans, and the whole copy (1 2)
    /// carrying a paint region over the opening. Row W3 paints it in the gap surface (the base suit: the palette's
    /// <c>suit</c> word, baked from the colourway's <c>base</c> role, the near-black cloth), with no notice, so the LOD1
    /// armpit shows the suit beneath the cop (request AR2a-1, closed): the colour that is right whatever the other slots
    /// wear, and baked by the piece, so a chest swap moves no gauntlet key.
    /// </summary>
    [Fact]
    public void ANarrowCutIsMaskedOutOfItsCoarseLevelsAndPainted()
    {
        var scene = Heavy2.Value;
        var cop = scene.Layer("chestplate.heavy.cop.shoulder.R");
        var b = scene.Built(cop);
        var forms = b.Forms.Pieces.SelectMany(p => p.Forms).ToList();
        var shells = forms.Where(f => f.Kind == KitFormKind.Shell && f.Base == "arm.R").ToList();
        Assert.Equal(2, shells.Count);
        var masks = shells.Select(s => s.Json["lods"]!.GetValue<string>()).OrderBy(x => x, StringComparer.Ordinal).ToList();
        Assert.Equal(["12", "hv0"], masks);
        var cutCopy = shells.Single(s => s.Json["lods"]!.GetValue<string>() == "hv0");
        var whole = shells.Single(s => s.Json["lods"]!.GetValue<string>() == "12");
        Assert.All(forms.Where(f => f.Kind == KitFormKind.Cut && f.CutIn == cutCopy.Id), f => Assert.Equal("hv0", f.Json["lods"]!.GetValue<string>()));
        Assert.DoesNotContain(forms, f => f.Kind == KitFormKind.Cut && f.CutIn == whole.Id);
        var paint = (JsonArray)whole.Json["regions"]!;
        Assert.NotEmpty(paint);
        var gap = LayeredBench.Toy.Config.Layering.GapSurface;
        Assert.Equal("suit", gap);
        Assert.All(paint, r => Assert.Equal(gap, r!["swatch"]!.GetValue<string>()));
        Assert.Null(cutCopy.Json["regions"]);
        // No notice: the gap's colour is built (AR2a-fix's AR2a-1 notice is gone with the miss swatch).
        Assert.DoesNotContain(b.Forms.Notices, n => n.Contains("request AR2a-1", StringComparison.Ordinal));
        // The LOD1 mesh paints the armpit in the suit's colour while LOD0 (the cut copy) does not, and neither draws the miss.
        var (s0, s1) = Painted(b, gap);
        var (m0, m1) = MissPainted(b);
        _out.WriteLine($"suit-colour vertices: LOD0 {s0}, LOD1 {s1}; miss-colour vertices: LOD0 {m0}, LOD1 {m1}");
        Assert.Equal(0, s0);
        Assert.True(s1 > 0, "LOD1 does not paint the armpit opening in the suit");
        Assert.Equal(0, m0);
        Assert.Equal(0, m1);
    }

    /// <summary>How many vertices of the cop's LOD0 and LOD1 meshes carry swatch <paramref name="swatch"/>'s colour
    /// (0 at both when the piece's palette does not hold the swatch at all).</summary>
    private static (int Lod0, int Lod1) Painted(LayeredBench.Built b, string swatch)
    {
        var recipe = b.Pieces[0].Recipe;
        if (!recipe.Palette.TryGetValue(swatch, out var sw)) return (0, 0);
        var key = sw.Srgb;
        int At(int lod)
        {
            var a = BodyMesher.Build(recipe, PeopleShipped.Config.Value, lod, new ParallelOptions { MaxDegreeOfParallelism = 2 }, out _);
            return a.Colors.Count(c => Math.Abs(c.R - key.R) < 0.02f && Math.Abs(c.G - key.G) < 0.02f && Math.Abs(c.B - key.B) < 0.02f);
        }
        return (At(0), At(1));
    }

    /// <summary>How many vertices of the cop's LOD0 and LOD1 meshes carry the miss colour (the miss swatch's sRGB, which
    /// every miss-painted vertex bakes, whether or not the piece's palette names the swatch).</summary>
    private static (int Lod0, int Lod1) MissPainted(LayeredBench.Built b)
    {
        var recipe = b.Pieces[0].Recipe;
        var key = recipe.Palette.TryGetValue(PieceBuilder.MissSwatch, out var sw) ? sw.Srgb : KeyOf(PeopleShipped.Palette.Value.Flair.Miss);
        int At(int lod)
        {
            var a = BodyMesher.Build(recipe, PeopleShipped.Config.Value, lod, new ParallelOptions { MaxDegreeOfParallelism = 2 }, out _);
            return a.Colors.Count(c => Math.Abs(c.R - key.R) < 0.02f && Math.Abs(c.G - key.G) < 0.02f && Math.Abs(c.B - key.B) < 0.02f);
        }
        return (At(0), At(1));
    }

    private static Color KeyOf(string hex)
    {
        var c = LookColor.FromHex(hex);
        return new Color((float)c.R, (float)c.G, (float)c.B, 1f);
    }

    /// <summary>
    /// D175 as the thin method reads it (request AR2a-1's done-when; served by row W3, so no longer an Armor=Gate case): at
    /// LOD1 the cop's masked armpit draws in what shows beneath every gap, the base suit (PROPOSAL 3.2 step 2: "a cut too
    /// narrow to mesh shows the suit instead of today's magenta miss swatch"), so no vertex of it is the miss colour and the
    /// builder raises no notice for it.
    /// </summary>
    [Fact]
    public void AMaskedArmpitDrawsTheStratumBeneathAtLodOne()
    {
        var b = Heavy2.Value.Built(Heavy2.Value.Layer("chestplate.heavy.cop.shoulder.R"));
        Assert.DoesNotContain(b.Forms.Notices, n => n.Contains("request AR2a-1", StringComparison.Ordinal));
        Assert.Equal(0, MissPainted(b).Lod1);
        Assert.True(Painted(b, LayeredBench.Toy.Config.Layering.GapSurface).Lod1 > 0, "the LOD1 armpit does not show the suit");
    }
}
