using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// T56, WORN-NESS (PEOPLE_AND_GEAR_BUILD_SPEC revision 4, 11.4.1; task AR2a, the shipped outfits at AR7): every rigid asset
/// that encloses a limb or the torso (its coverage holds more than 180 degrees round some station of a part) shows how it is
/// worn - a strap, a hinge rivet or a lace - on an EXPOSED <c>seam.side</c> or <c>seam.back</c> it publishes: a plate that
/// wraps a body must buckle, hinge or lace somewhere a viewer can see, or it reads as a moulded shell, not armour.
///
/// "Shows" is read on what was BUILT and PUBLISHED: the asset's own field must publish the seam (AssetField), no upper layer
/// may cover it there (Core's coverage of every layer above), and either a strap asset of the look runs across that seam
/// (its built path straddles the seam's theta inside the asset's span) or one of the asset's own calls of a strap, rivet or
/// a.lace module binds that seam. Red on the cuirass without its flank straps (the spec's fixture).
///
/// A strap is judged on the SEAM'S OWN PART (AR2a-fix, the review's finding 6): its path points are read round that part's
/// bone spline in the builder's theta frame (LayerGeometry.Dir), so a cuisse's strap on leg.R is measured round the thigh,
/// never round the torso; a strapped cuisse is the green fixture of that rule, and the same figure without the strap is red.
/// </summary>
public class WornnessTests
{
    private readonly ITestOutputHelper _out;

    public WornnessTests(ITestOutputHelper output) => _out = output;

    private static readonly string[] WornModules = ["strap", "rivet", GearGrammar.ArmorPrefix + "lace"];

    /// <summary>The assets of a look that fail T56, each with the reason.</summary>
    internal static List<string> Unworn(LayeredScene scene)
    {
        var problems = new List<string>();
        var look = scene.Look;
        var straps = look.Layers.Where(l => l.Kind == "strap").Select(l => (Layer: l, Built: scene.Built(l))).ToList();
        foreach (var a in look.Layers.Where(l => l.Stratum == "rigid"))
        {
            var encloses = a.Cover.Select(c => c.Part).Distinct(StringComparer.Ordinal)
                .Where(p => !a.Cover.Any(c => c.Part == p && c.Blob))
                .FirstOrDefault(p => Enumerable.Range(0, 21).Any(k => ArcHeld(a.Cover, p, k / 20.0) > 180));
            if (encloses is null) continue;
            var field = scene.Built(a).Field;
            var seams = field.Anchors.Where(x => x.Kind == GearGrammar.AnchorKind.Seam
                                                 && (x.Name.StartsWith("side.", StringComparison.Ordinal) || x.Name.StartsWith("back", StringComparison.Ordinal))).ToList();
            var above = look.Layers.Where(l => l.Ord > a.Ord || l.Ord == a.Ord && l.Ply > a.Ply).ToList();
            var exposed = seams.Where(s => s.Samples.Any(x => !above.Any(l => LayerCoverage.Contains(l.Cover, x.Part, x.S, x.Theta)))).ToList();
            if (exposed.Count == 0)
            {
                problems.Add($"{a.PieceId}: encloses {encloses} but publishes no exposed seam.side or seam.back");
                continue;
            }
            var byCall = a.Details.Concat(a.EdgeKit).Any(c => WornModules.Contains(c.Module)
                                                             && exposed.Any(s => DetailBuilder.Match(c.Selector, [s]) is { Ok: true, Matched.Count: > 0 }));
            var byStrap = straps.Any(st => exposed.Any(seam => Crosses(st.Built, seam)));
            if (!byCall && !byStrap)
                problems.Add($"{a.PieceId}: encloses {encloses}; no strap, hinge rivet or lace on its exposed {string.Join(", ", exposed.Select(e => "seam." + e.Name))}");
        }
        return problems;
    }

    /// <summary>Degrees of theta a coverage holds round one station of a part.</summary>
    private static double ArcHeld(IReadOnlyList<CoverCell> cover, string part, double s)
        => Enumerable.Range(0, 72).Count(k => LayerCoverage.Contains(cover, part, Math.Min(s, 1 - 1e-6), k * 5.0)) * 5.0;

    /// <summary>Whether a built strap runs across a seam: its path has points on both sides of the seam's theta within 30
    /// degrees, at an s the seam spans, read round the SEAM'S part (the torso for a cuirass, the thigh for a cuisse).</summary>
    private static bool Crosses(LayeredBench.Built strap, DetailBuilder.FieldAnchor seam)
    {
        var path = strap.Field.Anchors.FirstOrDefault(x => x.Kind == GearGrammar.AnchorKind.Path);
        if (path is null || seam.Samples.Count == 0) return false;
        var th = seam.Samples[0].Theta;
        var part = seam.Samples[0].Part;
        var s0 = seam.Samples.Min(x => x.S);
        var s1 = seam.Samples.Max(x => x.S);
        var kit = PeopleShipped.Kit.Value;
        var geo = LayerGeometry.Base(kit, LayeredBench.Body.Race, LayeredBench.Body.Build, LayeredBench.Body.Head);
        if (geo.Parts[part] is BlobDef) return false;
        var spline = geo.LoftSpline(geo.Loft(part));
        // The strap point's body theta round the part's axis at its nearest axis point, in the builder's own frame (theta
        // 0 and 90 are LayerGeometry.Dir's), and its spline s there. A point that lies PAST the part's end (its offset from
        // the nearest axis point runs more along the axis than across it) is not round this part at all and is skipped:
        // without that, the chest's flank strap, seated on the torso above the hip, projects onto the thigh's top and
        // reads as crossing the cuisse's side seam (AR2a-fix's probe), so an unstrapped cuisse passed.
        (double Off, double S)? Side(Vector3 p)
        {
            var best = 0.0;
            var bd = double.MaxValue;
            for (var k = 0; k <= 100; k++)
            {
                var d = (spline.PointAt(k / 100f) - p).LengthSquared();
                if (d < bd) { bd = d; best = k / 100.0; }
            }
            var v = p - spline.PointAt((float)best);
            var tangent = (spline.PointAt((float)Math.Min(best + 0.01, 1)) - spline.PointAt((float)Math.Max(best - 0.01, 0))).Normalized();
            if (Math.Abs(v.Dot(tangent)) > 0.5 * v.Length()) return null;
            var deg = Math.Atan2(v.Dot(LayerGeometry.Dir(geo, part, best, 90)), v.Dot(LayerGeometry.Dir(geo, part, best, 0))) * 180 / Math.PI;
            return ((((deg - th) % 360) + 540) % 360 - 180, best);
        }
        var offs = path.Samples.Select(x => Side(x.P)).Where(o => o.HasValue).Select(o => o!.Value).Where(o => o.S >= s0 - 0.05 && o.S <= s1 + 0.05).ToList();
        return offs.Any(o => o.Off < 0 && o.Off > -30) && offs.Any(o => o.Off > 0 && o.Off < 30);
    }

    private static readonly Lazy<LayeredScene> Chest = new(() =>
    {
        var c = LayeredBench.Toy;
        return new LayeredScene(GearLayers.Resolve([LayeredBench.Compose(c, "chestplate", "heavy", 2)], c.Config), c);
    });

    /// <summary>The heavy chest's cuirass (3.8.9's recipe: <c>trim.strap.X</c> seated on <c>seam.side.X</c>) is worn. The
    /// chest's other enclosing rigid assets (the shoulder cops, the shoulder lames, the fauld) publish their side and back
    /// seams but carry no strap, rivet or lace on them in the shipped plate idiom; that is data, the idiom's or the outfits'
    /// to add (request AR/data-1, scratchpad/w19/requests/AR/data-1.md), checked by the parked whole-figure case below,
    /// and printed here.</summary>
    [Fact]
    public void TheHeavyChestsCuirassIsStrappedAtItsSideSeams()
    {
        var all = Unworn(Chest.Value);
        foreach (var line in all) _out.WriteLine(line);
        var problems = all.Where(x => x.StartsWith("chestplate.heavy.rigid.cuirass:", StringComparison.Ordinal)).ToList();
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        // The flank straps are what carries it: the cuirass encloses the torso, and the straps cross its seam.side.R and .L.
        var cuirass = Chest.Value.Built(Chest.Value.Layer("chestplate.heavy.rigid.cuirass"));
        Assert.Contains(cuirass.Field.Anchors, x => x.Kind == GearGrammar.AnchorKind.Seam && x.Name == "side.R");
        Assert.Contains(cuirass.Field.Anchors, x => x.Kind == GearGrammar.AnchorKind.Seam && x.Name == "side.L");
    }

    /// <summary>The spec's fixture: the same heavy chest without its flank straps (<c>trim.strap.X</c> removed from the
    /// outfit, nothing else): the cuirass is a moulded shell, red.</summary>
    [Fact]
    public void TheCuirassWithoutItsFlankStrapsIsRed()
    {
        var toy = JsonNode.Parse(File.ReadAllText(LayeredBench.ToyOutfits))!.AsObject();
        var wear = toy["outfits"]!["chestplate"]!["heavy"]!["wear"]!.AsArray();
        var strap = wear.First(w => w!["asset"]!.GetValue<string>() == "trim.strap.X");
        wear.Remove(strap);
        var c = LayeredBench.Catalog(new Dictionary<string, string> { ["nostrap"] = toy.ToJsonString() });
        var scene = new LayeredScene(GearLayers.Resolve([LayeredBench.Compose(c, "chestplate", "heavy", 2)], c.Config), c);
        var problems = Unworn(scene);
        _out.WriteLine(string.Join("\n", problems));
        Assert.Contains(problems, p => p.StartsWith("chestplate.heavy.rigid.cuirass:", StringComparison.Ordinal));
    }

    /// <summary>The whole toy heavy figure: the enclosing plates the shipped plate idiom leaves unstrapped (the shoulder cops
    /// and lames, the fauld, the rerebraces from T3, the cuisses, the bracers, the greaves and the great helm's jaw) are the
    /// shipped outfits' to dress (request AR/data-1 and its addendum; AR5's and AR7's rows); parked until AR7 tunes the
    /// layered kit.</summary>
    [Fact(Skip = ArmorTestGates.LayerTuningSkip)]
    public void EveryEnclosingPlateOfTheHeavyFigureIsWorn()
    {
        var problems = Unworn(new LayeredScene(LayeredBench.HeavyLook(3), LayeredBench.Toy));
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    /// <summary>The toy heavy leggings at T3 with a buckled strap across each cuisse's side seam (<c>trim.strap.X</c> seated
    /// by explicit {part, s, theta} on leg.X, 12 degrees either side of the seam at the seam's middle s), and without it.</summary>
    private static (LayeredScene Strapped, LayeredScene Bare) CuisseScenes()
    {
        var bare = new LayeredScene(LayeredBench.HeavyLook(3), LayeredBench.Toy);
        var cuisse = bare.Built(bare.Layer("leggings.heavy.rigid.cuisse.R"));
        var seam = cuisse.Field.Anchors.First(x => x.Kind == GearGrammar.AnchorKind.Seam && x.Name == "side.R");
        var sMid = (seam.Samples.Min(x => x.S) + seam.Samples.Max(x => x.S)) / 2;
        var th = seam.Samples[0].Theta;
        var toy = JsonNode.Parse(File.ReadAllText(LayeredBench.ToyOutfits))!.AsObject();
        var wear = toy["outfits"]!["leggings"]!["heavy"]!["wear"]!.AsArray();
        JsonObject Seat(double theta) => new() { ["part"] = "leg.X", ["s"] = Math.Round(sMid, 3), ["theta"] = theta };
        wear.Add(new JsonObject { ["asset"] = "trim.strap.X", ["seats"] = new JsonArray(Seat(th - 12), Seat(th + 12)) });
        var c = LayeredBench.Catalog(new Dictionary<string, string> { ["cuissestrap"] = toy.ToJsonString() });
        var look = GearLayers.Resolve(new[] { "chestplate", "helmet", "gauntlets", "leggings", "boots" }.Select(s => LayeredBench.Compose(c, s, "heavy", 3)), c.Config);
        return (new LayeredScene(look, c), bare);
    }

    /// <summary>A strapped LIMB plate is worn: the rule reads the strap round the thigh, not the torso. The same figure
    /// without the strap lists both cuisses (the check can fail), as the parked whole-figure case will until the data lands.</summary>
    [Fact]
    public void AStrappedCuisseIsWorn()
    {
        var (strapped, bare) = CuisseScenes();
        var bareAll = Unworn(bare);
        foreach (var line in bareAll) _out.WriteLine("bare: " + line);
        var before = bareAll.Where(p => p.Contains("rigid.cuisse.", StringComparison.Ordinal)).ToList();
        Assert.True(before.Count == 2, "the toy's cuisses are not red without a strap: the fixture reads nothing. Unworn on the bare figure:\n" + string.Join("\n", bareAll));
        var after = Unworn(strapped);
        foreach (var line in after) _out.WriteLine("strapped: " + line);
        Assert.DoesNotContain(after, p => p.Contains("rigid.cuisse.", StringComparison.Ordinal));
        Assert.Contains(strapped.Look.Layers, l => l.Kind == "strap" && l.PieceId.StartsWith("leggings.heavy.trim.strap", StringComparison.Ordinal));
    }
}
