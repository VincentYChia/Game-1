using System.Globalization;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// T11, BUILD IS NOT ARMOR WEIGHT, BY NUMBERS (PEOPLE_AND_GEAR_BUILD_SPEC D23, D31, D82, D83, 9.1 "The bulk cue survives",
/// 11.1 T11; task W2d).
///
/// Builds speak mainly in height and only quietly in the arms (D23); armor weight speaks through cues a build cannot
/// imitate (shoulder mass, hem flare, torso depth, sleeve length, arm splay). So, on the CPU-skinned rest meshes (each
/// chest family worn alone, variant 0, round head): the front-view outline half-width, normalised by the figure's height,
/// at six heights read off the figure's own rest joints (shoulder: arm.R.0; chest: spine.2; elbow: arm.R.1; waist:
/// spine.1; hand: the base hand blob's centre; hem: 0.10 plan units below the hip, spine.0, through every family's hem).
/// The half-width at a height is half the width of the figure's cross-section there, arms included (the front view's
/// outline). For every pair of chest families f != g at the standard build, the largest difference over the heights is
/// at least twice the largest build difference (slim or broad against standard, over the heights) of either family. It
/// holds at every step 1-4 (a pair is compared at one step).
///
/// The shipped case carries KitTuningSkip (W2c). Fixtures, unskipped: revision 0's broad build (arm z x1.09, limb x1.14,
/// spec D23's RDB-3) must fail (a broad tunic reads as a standard cuirass); a fixture whose builds differ in height
/// alone passes.
///
/// Mutations that turn this file red (scratchpad/w13/appendixA/W2d.md): normalise by the standard figure's height for
/// every build (height then reads as width and the height-only twin goes red); measure the half-width at the torso only
/// (the arms leave the outline: revision 0's broad build, which moves only the arms, goes green).
/// </summary>
public class BuildVersusWeightTests
{
    private readonly ITestOutputHelper _out;

    public BuildVersusWeightTests(ITestOutputHelper output) => _out = output;

    internal static readonly string[] HeightNames = { "shoulder", "chest", "elbow", "waist", "hand", "hem" };

    /// <summary>The six normalised half-widths of a chest family worn alone on a build.</summary>
    internal static double[] Widths(PeopleWorld w, string build, string family, int step)
    {
        var f0 = w.Kit.Families["chestplate"][family];
        var look = w.Wear(build, new[] { new Outfit("chestplate", family, step, f0.VariantsAt(step).Count == 0 ? -1 : 0) });
        var f = w.Assemble(look, 0);
        var pose = f.Rest();
        var (p, _) = f.Posed(pose);
        var rig = w.Assembler.Rig(f.Base);
        float J(string joint) { var j = rig.IndexOf(joint); return (pose.Skin[j] * (-rig.Binds[j].Origin)).Y; }
        var baseP = CpuSkin.Apply(f.Base.Lod(0), pose.Skin).P;
        var kinds = f.Base.Kinds[0]!;
        var hand = Enumerable.Range(0, kinds.Length).Where(v => kinds[v] == (byte)PeopleVertexKind.Hand).Average(v => baseP[v].Y);
        var heights = new[] { J("arm.R.0"), J("spine.2"), J("arm.R.1"), J("spine.1"), (float)hand, J("spine.0") - 0.10f * f.Unit };
        var tall = p.Max(q => q.Y);
        var tri = f.Triangles;
        return heights.Select(h =>
        {
            float lo = float.MaxValue, hi = float.MinValue;
            for (var t = 0; t + 2 < tri.Length; t += 3)
                for (var e = 0; e < 3; e++)
                {
                    var a = p[tri[t + e]];
                    var b = p[tri[t + (e + 1) % 3]];
                    if ((a.Y - h) * (b.Y - h) > 0 || a.Y == b.Y) continue;
                    var z = a.Z + (b.Z - a.Z) * (h - a.Y) / (b.Y - a.Y);
                    lo = Math.Min(lo, z);
                    hi = Math.Max(hi, z);
                }
            return hi < lo ? 0.0 : (hi - lo) / 2.0 / tall;
        }).ToArray();
    }

    internal sealed record PairRow(int Step, string F, string G, double Weight, double BuildF, double BuildG)
    {
        public bool Ok => Weight >= 2 * Math.Max(BuildF, BuildG);

        public override string ToString() => string.Create(CultureInfo.InvariantCulture,
            $"s{Step} {F,-8} vs {G,-8} weight diff {Weight:0.0000}   build diff {F} {BuildF:0.0000}, {G} {BuildG:0.0000}   ratio {Weight / Math.Max(1e-9, Math.Max(BuildF, BuildG)):0.00}{(Ok ? "" : "  <- BUILD READS AS WEIGHT")}");
    }

    /// <summary>Every pair of chest families at each step: the weight difference against twice the build difference.</summary>
    internal static List<PairRow> Pairs(PeopleWorld w, IEnumerable<int> steps, IReadOnlyList<string> otherBuilds, Action<string>? log = null)
    {
        var fams = w.Kit.Families["chestplate"].Keys.Where(n => !n.StartsWith("test.", StringComparison.Ordinal)).ToArray();
        var rows = new List<PairRow>();
        foreach (var step in steps)
        {
            var std = fams.ToDictionary(f => f, f => Widths(w, "standard", f, step));
            var build = fams.ToDictionary(f => f, f => otherBuilds.Max(b => Widths(w, b, f, step).Zip(std[f], (x, y) => Math.Abs(x - y)).Max()));
            foreach (var f in fams)
                log?.Invoke(string.Create(CultureInfo.InvariantCulture,
                    $"s{step} {f,-8} {string.Join("  ", HeightNames.Zip(std[f], (n, x) => n + " " + x.ToString("0.0000", CultureInfo.InvariantCulture)))}   build diff {build[f]:0.0000}"));
            for (var i = 0; i < fams.Length; i++)
                for (var j = i + 1; j < fams.Length; j++)
                {
                    var d = std[fams[i]].Zip(std[fams[j]], (x, y) => Math.Abs(x - y)).Max();
                    rows.Add(new PairRow(step, fams[i], fams[j], d, build[fams[i]], build[fams[j]]));
                }
        }
        return rows;
    }

    [Fact(Skip = PeopleTestGates.KitTuningSkip)]
    public void BuildIsNotArmorWeight()
    {
        var rows = Pairs(PeopleWorld.Shipped.Value, new[] { 1, 2, 3, 4 }, new[] { "slim", "broad" }, _out.WriteLine);
        foreach (var r in rows) _out.WriteLine(r.ToString());
        var bad = rows.Where(r => !r.Ok).ToArray();
        Assert.True(bad.Length == 0, $"{bad.Length} family pairs a build could imitate:\n" + string.Join("\n", bad.Select(r => r.ToString())));
    }

    /// <summary>Revision 0's broad build (arm z x1.09, limb x1.14) makes some pair of chest families no further apart than
    /// twice what the build moves (red); builds that differ in height alone leave every pair apart (green).</summary>
    [Fact]
    public void RevisionZerosBroadBuildReadsAsWeight()
    {
        var rev0 = PeopleWorld.Fixture("revision 0 broad build", j =>
        {
            var broad = j["builds"]!["broad"]!.AsObject();
            broad["armZ"] = 1.09;
            broad["limb"] = 1.14;
        });
        var red = Pairs(rev0, new[] { 1 }, new[] { "broad" }, _out.WriteLine);
        foreach (var r in red) _out.WriteLine("revision 0: " + r);
        Assert.Contains(red, r => !r.Ok);

        var height = PeopleWorld.Fixture("height-only builds", j =>
        {
            foreach (var b in new[] { "slim", "broad" })
            {
                var o = j["builds"]![b]!.AsObject();
                o["armZ"] = 1.0;
                o["legZ"] = 1.0;
                o["limb"] = 1.0;
            }
        });
        var green = Pairs(height, new[] { 1 }, new[] { "slim", "broad" });
        foreach (var r in green) _out.WriteLine("height only: " + r);
        Assert.DoesNotContain(green, r => !r.Ok);
    }
}
