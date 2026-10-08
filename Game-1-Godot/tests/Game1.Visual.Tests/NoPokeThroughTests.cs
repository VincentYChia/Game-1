using System.Globalization;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// T29, NO POKE-THROUGH (PEOPLE_AND_GEAR_BUILD_SPEC 5.3 "What it guarantees", D28, D80, 11.2 T29; task W2d).
///
/// Masking removes an inner triangle only when it is deeper inside an outer shell than the shell's facets can sag; the
/// layering rule (t at least tMin) is what keeps a kept inner surface from showing through a shell at LOD0 and LOD1.
/// This proves it the way a viewer would see it, by rays: 2,000 per look per pose (8 azimuths x 5 elevations x 50 offsets
/// on a 5 x 10 grid over the figure's extent across the ray), fired from outside the figure at the ASSEMBLED, masked
/// mesh, CPU-skinned. A ray is a poke-through when its first surface belongs to an inner layer and a shell of a higher
/// layer (a garment shell, over-garment or band: layers 1-3) lies within 0.05 plan units behind it on the same ray.
/// LOD0: none. LOD1: at most 0.1% of the rays. LOD2 (beyond 48 tiles): reported, at rest.
///
/// What counts as "behind it", read conservatively so a ray that sees two separate surfaces is never a poke (records,
/// departure): the shell is one meant to hide the first surface (one of its shell or band forms covers the base part that
/// surface lies on, at the surface's s along the part's bone: a torso shell hides the torso's skin, never the bare upper
/// arm leaving it, and a sash hides the torso shell over its own width, never the stretch beside it where the ray enters
/// the sash's flat end cap, D31; an inner PIECE is under the shell only on its own parts, so hair hanging over the back
/// is never "under" the shirt; and a cut shell hides nothing inside its cuts: the face a hood leaves open is not under
/// the hood), its surface is ENTERED there (the
/// ray travels against its normal), and the ray has not left the first surface's solid on the way (a forearm in front of
/// the torso is a forearm, not skin poking through a chest shell). The two surfaces' normals are NOT required to agree:
/// that filter hid exactly the poke the layering lint exists for, a base join's fillet (the hip's) bulging through a
/// shell thinner than k/4 + 0.004 at a steep angle (seen on the 0.004 fixture while this file was written).
///
/// Scope (3.1.8): every family, step and variant worn alone (standard build, round head); the random outfits; every
/// role preset's variants 0-3 with and without the veteran bonus, emblems on, and the Battle Master; at rest and at the
/// walk8 and run8 phases.
///
/// Shipped-kit cases carry KitTuningSkip (W2c). Fixture, unskipped, red as designed: a torso shell at t = 0.004 fails at
/// LOD1 (its facets sag past it, so the torso shows through); its twin at t = 0.030 is green.
///
/// Mutations that turn this file red (scratchpad/w13/appendixA/W2d.md): cast at the unassembled pieces (the masked skin
/// comes back and the 0.030 twin pokes); drop the 0.05 window to 0 (the 0.004 fixture goes green); count a shell behind
/// whatever the part it lies on (the bare upper arm leaving a sleeveless torso shell turns the 0.030 twin red: 38 rays).
/// </summary>
public class NoPokeThroughTests
{
    private readonly ITestOutputHelper _out;

    public NoPokeThroughTests(ITestOutputHelper output) => _out = output;

    private static PeopleWorld Shipped => PeopleWorld.Shipped.Value;

    /// <summary>The poke-through window, plan units (spec 11.2 T29).</summary>
    internal const double Window = 0.05;
    /// <summary>LOD1's allowance: a fraction of the rays (spec 11.2 T29).</summary>
    internal const double Lod1Allowance = 0.001;

    internal sealed record Cast(string Pose, int Lod, int Rays, int Hits, int Pokes, string Example)
    {
        public override string ToString() => string.Create(CultureInfo.InvariantCulture,
            $"{Pose,-11} LOD{Lod} rays {Rays} hit {Hits} pokes {Pokes} ({100.0 * Pokes / Rays:0.00}%){(Pokes > 0 ? "  e.g. " + Example : "")}");
    }

    /// <summary>
    /// Every shipped piece's cuts as solids of their own: for each cut form k of a piece, a piece "test.cut.&lt;id&gt;.&lt;k&gt;"
    /// whose one part is the cut's part with the same place and size, unjoined (the shipped kit with these added, so the
    /// builder places them exactly as it places the cut).
    /// </summary>
    internal static readonly Lazy<PeopleWorld> CutSolids = new(() => PeopleWorld.Fixture("cut solids", j =>
    {
        foreach (var p in j["pieces"]!.AsArray().OfType<JsonObject>().ToArray())
        {
            var id = (string?)p["id"];
            if (id is null) continue;
            var k = 0;
            foreach (var cut in p["parts"]!.AsArray().OfType<JsonObject>().Where(f => (string?)f["form"] == "cut").ToArray())
            {
                var part = (JsonObject)cut.DeepClone();
                part.Remove("form");
                part.Remove("in");
                part.Remove("k");
                var piece = new JsonObject
                {
                    ["id"] = CutSolidId(id, k++), ["slot"] = (string?)p["slot"] ?? "HEAD", ["layer"] = 4, ["surface"] = "body",
                    ["parts"] = new JsonArray(part),
                };
                j["pieces"]!.AsArray().Add(piece);
            }
        }
    }));

    internal static string CutSolidId(string pieceId, int k) => $"test.cut.{pieceId}.{k}";

    /// <summary>The stretches of base parts a piece's shell and band forms cover (side-resolved), as (part, s0, s1).</summary>
    internal static IReadOnlyList<(string Part, double S0, double S1)> Spans(KitCatalog kit, string pieceId)
    {
        if (!kit.Pieces.TryGetValue(pieceId, out var kp)) return Array.Empty<(string, double, double)>();
        var side = kp.Side.Length > 0 ? kp.Side : "R";
        var list = new List<(string, double, double)>();
        foreach (var f in kp.Forms)
        {
            var part = f.Base.EndsWith(".X", StringComparison.Ordinal) ? f.Base[..^1] + side : f.Base;
            if (f.Kind == KitFormKind.Shell) list.Add((part, f.S0, f.S1));
            else if (f.Kind == KitFormKind.Band) list.Add((part, f.BandS - f.BandW / 2, f.BandS + f.BandW / 2));
        }
        return list;
    }

    /// <summary>Fires the 2,000 rays at one assembled figure in one pose.</summary>
    internal static Cast Fire(Figure f, PosedSkin pose)
    {
        var (p, n) = f.Posed(pose);
        var tri = f.Triangles;
        var tags = new int[tri.Length / 3];
        for (var t = 0; t < tags.Length; t++) tags[t] = f.Sources.Mesh[tri[3 * t]];
        var bvh = new TriBvh(p, n, tri, tags);
        int Layer(int tag) => tag < 0 ? 0 : f.Look.Pieces[tag].Layer;
        bool Shell(int tag) => tag >= 0 && Layer(tag) is >= 1 and <= 3;
        string Name(int tag) => tag < 0 ? "base" : f.Look.Pieces[tag].PieceId;
        // What a shell is meant to hide: the stretch of each base part its own forms cover (a shell's span, a band's
        // width; a whole blob for a shell on the head, a hand or a foot). A surface point is placed on the base body by
        // its nearest base vertex (pieces are offsets of the body, so the nearest body vertex is under it): that vertex's
        // part (region and side) and, for a loft, its s along the part's bone in the bind pose. A shell hides the point only
        // if one of its forms covers that part at that s (D31: shells on different chains, or on different stretches of one
        // chain, meet; the bare skin beside a band, or the torso shell beside a sash, is never "under" it).
        var kit = f.World.Kit;
        var unit = f.Unit;
        var spans = f.Look.Pieces.Select(lp => Spans(kit, lp.PieceId)).ToArray();
        var baseArrays = f.Base.Lod(f.Lod);
        var baseKinds = f.Base.Kinds[f.Lod]!;
        var basePosed = new Lazy<(TriBvh Bvh, int[] Tri)>(() =>
        {
            var (bp, bn) = CpuSkin.Apply(baseArrays, pose.Skin);
            var bt = baseArrays.IndicesCcw.Concat(baseArrays.FlameIndicesCcw).ToArray();
            return (new TriBvh(bp, bn, bt), bt);
        });
        var splines = f.Base.Recipe.Bones.ToDictionary(b => b.Id, b => new BodyGeometry.BoneSpline(b.Ctrl, b.Frame, b.RmfRef), StringComparer.Ordinal);
        (string Part, double S) Place(Vector3 point)
        {
            var (bvhBase, bt) = basePosed.Value;
            var bv = bt[3 * bvhBase.Signed(point).Tri];
            var side = baseArrays.Positions[bv].Z >= 0 ? "R" : "L";
            // The point itself carried back to the bind pose through its nearest base vertex's blended skin matrix (the
            // skin is locally that one affine map), so its s is the point's own, not the vertex's: a band is only a few
            // lattice cells wide, and a vertex's s can miss its span by a cell.
            var k4 = baseArrays.Bones.Length / baseArrays.Positions.Length;
            Vector3 c0 = Vector3.Zero, c1 = Vector3.Zero, c2 = Vector3.Zero, o = Vector3.Zero;
            var wsum = 0f;
            for (var k = 0; k < k4; k++)
            {
                var wgt = baseArrays.Weights[bv * k4 + k];
                if (wgt == 0f) continue;
                var m = pose.Skin[baseArrays.Bones[bv * k4 + k]];
                c0 += m.Basis.Column0 * wgt; c1 += m.Basis.Column1 * wgt; c2 += m.Basis.Column2 * wgt; o += m.Origin * wgt;
                wsum += wgt;
            }
            var blend = new Transform3D(new Basis(c0 / wsum, c1 / wsum, c2 / wsum), o / wsum);
            var bind = blend.AffineInverse() * point;
            var (part, bone) = (PeopleVertexKind)baseKinds[bv] switch
            {
                PeopleVertexKind.Torso => ("torso", "spine"), PeopleVertexKind.Neck => ("neck", "neck"),
                PeopleVertexKind.Head or PeopleVertexKind.Eye => ("head", ""), PeopleVertexKind.Arm => ("arm." + side, "arm." + side),
                PeopleVertexKind.Hand => ("hand." + side, ""), PeopleVertexKind.Leg => ("leg." + side, "leg." + side),
                PeopleVertexKind.Foot => ("foot." + side, ""), _ => ("other", ""),
            };
            if (bone.Length == 0 || !splines.TryGetValue(bone, out var sp)) return (part, double.NaN);
            var q = bind / unit;
            double bestS = 0, bestD = double.MaxValue;
            for (var k = 0; k <= 400; k++)
            {
                var d = sp.PointAt(k / 400f).DistanceSquaredTo(q);
                if (d < bestD) { bestD = d; bestS = k / 400.0; }
            }
            return (part, bestS);
        }
        // A cut shell (the hood's face, the cap's brow) hides nothing inside its own cuts: each cut is meshed as a solid of
        // its own (CutSolids) and posed with the figure, and a point inside one is not under the shell.
        var cutBvh = new Dictionary<string, TriBvh[]>(StringComparer.Ordinal);
        TriBvh[] CutsOf(int tag)
        {
            var id = f.Look.Pieces[tag].PieceId;
            if (cutBvh.TryGetValue(id, out var have)) return have;
            var w = CutSolids.Value;
            var list = new List<TriBvh>();
            for (var k = 0; w.Kit.Pieces.TryGetValue(CutSolidId(id, k), out var cp); k++)
            {
                var mesh = w.Piece(f.Look.Build, f.Look.Head, PeopleShipped.Worn(cp), f.Look.Muted).Lod(0);
                var (cpP, cpN) = CpuSkin.Apply(mesh, pose.Skin);
                list.Add(new TriBvh(cpP, cpN, mesh.IndicesCcw.Concat(mesh.FlameIndicesCcw).ToArray()));
            }
            return cutBvh[id] = list.ToArray();
        }
        var partsOf = f.Look.Pieces.Select(lp => kit.Pieces.TryGetValue(lp.PieceId, out var kp) ? PieceParts.Of(kit, kp) : new HashSet<string>()).ToArray();
        bool Covers(int shellTag, int innerTag, Vector3 point)
        {
            var (part, sAt) = Place(point);
            // A piece is only under the shell on the parts it lies on itself: hair hanging over the back lies on the head,
            // and a shirt's torso shell behind it is not hiding it.
            if (innerTag >= 0 && !partsOf[innerTag].Contains(part)) return false;
            if (!spans[shellTag].Any(x => x.Part == part && (double.IsNaN(sAt) || (sAt >= x.S0 && sAt <= x.S1)))) return false;
            return !CutsOf(shellTag).Any(c => c.NearBox(point, 0f) && c.Signed(point).Signed < 0f);
        }
        var window = (float)(Window * f.Unit);

        Vector3 min = new(float.MaxValue, float.MaxValue, float.MaxValue), max = -min;
        foreach (var q in p) { min = min.Min(q); max = max.Max(q); }
        var centre = (min + max) / 2;
        var radius = (max - min).Length() / 2;
        var corners = Enumerable.Range(0, 8).Select(k => new Vector3((k & 1) == 0 ? min.X : max.X, (k & 2) == 0 ? min.Y : max.Y, (k & 4) == 0 ? min.Z : max.Z)).ToArray();

        int rays = 0, hits = 0, pokes = 0;
        var example = "";
        var list = new List<TriBvh.Hit>();
        foreach (var azDeg in Enumerable.Range(0, 8).Select(k => k * 45.0))
            foreach (var elDeg in new[] { -40.0, -20.0, 0.0, 20.0, 40.0 })
            {
                double az = azDeg * Math.PI / 180, el = elDeg * Math.PI / 180;
                var toViewer = new Vector3((float)(Math.Cos(el) * Math.Cos(az)), (float)Math.Sin(el), (float)(Math.Cos(el) * Math.Sin(az)));
                var d = -toViewer;
                var u = d.Cross(Vector3.Up).Normalized();
                var v = u.Cross(d).Normalized();
                float u0 = corners.Min(c => (c - centre).Dot(u)), u1 = corners.Max(c => (c - centre).Dot(u));
                float v0 = corners.Min(c => (c - centre).Dot(v)), v1 = corners.Max(c => (c - centre).Dot(v));
                for (var i = 0; i < 5; i++)
                    for (var j = 0; j < 10; j++)
                    {
                        rays++;
                        var o = centre + u * (u0 + (i + 0.5f) / 5f * (u1 - u0)) + v * (v0 + (j + 0.5f) / 10f * (v1 - v0)) - d * (radius + 1f);
                        list.Clear();
                        bvh.Hits(o, d, list);
                        if (list.Count == 0) continue;
                        hits++;
                        list.Sort((a, b) => a.T.CompareTo(b.T));
                        var h0 = list[0];
                        var n0 = h0.Normal.Normalized();
                        for (var k = 1; k < list.Count && list[k].T - h0.T <= window; k++)
                        {
                            var hk = list[k];
                            if (hk.Tag == h0.Tag && !hk.Front) break;   // the ray left the first surface's solid
                            if (!Shell(hk.Tag) || Layer(hk.Tag) <= Layer(h0.Tag) || !hk.Front) continue;
                            if (!Covers(hk.Tag, h0.Tag, o + d * h0.T)) continue;
                            pokes++;
                            if (example.Length == 0)
                                example = string.Create(CultureInfo.InvariantCulture,
                                    $"az {azDeg} el {elDeg}: {Name(h0.Tag)} (layer {Layer(h0.Tag)}) {((hk.T - h0.T) / f.Unit):0.0000} plan in front of {Name(hk.Tag)} (layer {Layer(hk.Tag)})");
                            break;
                        }
                    }
            }
        return new Cast(pose.Name, f.Lod, rays, hits, pokes, example);
    }

    /// <summary>Every cast of a look: LOD0 and LOD1 over the hard poses, LOD2 at rest (reported).</summary>
    internal static List<Cast> FireAll(PeopleWorld w, LookRecipe look)
    {
        var list = new List<Cast>();
        foreach (var lod in new[] { 0, 1 })
        {
            var f = w.Assemble(look, lod);
            foreach (var pose in f.HardPoses()) list.Add(Fire(f, pose));
        }
        var f2 = w.Assemble(look, 2);
        list.Add(Fire(f2, f2.Rest()));
        return list;
    }

    private static bool Fails(Cast c) => c.Lod == 0 ? c.Pokes > 0 : c.Lod == 1 && c.Pokes > Lod1Allowance * c.Rays;

    private List<string> Check(PeopleWorld w, IReadOnlyList<(string Name, LookRecipe Look)> looks)
    {
        var results = new List<Cast>[looks.Count];
        Parallel.For(0, looks.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, k => results[k] = FireAll(w, looks[k].Look));
        var fails = new List<string>();
        for (var k = 0; k < looks.Count; k++)
        {
            var worst0 = results[k].Where(c => c.Lod == 0).MaxBy(c => c.Pokes)!;
            var worst1 = results[k].Where(c => c.Lod == 1).MaxBy(c => c.Pokes)!;
            var lod2 = results[k].Single(c => c.Lod == 2);
            _out.WriteLine($"{looks[k].Name,-44} worst LOD0 {worst0.Pokes} ({worst0.Pose}), LOD1 {worst1.Pokes} ({worst1.Pose}), LOD2 rest {lod2.Pokes}");
            foreach (var c in results[k].Where(Fails)) fails.Add($"{looks[k].Name}: {c}");
        }
        return fails;
    }

    // ==================================================================================================================
    // Shipped kit (KitTuningSkip)
    // ==================================================================================================================

    [Fact(Skip = PeopleTestGates.KitTuningSkip)]
    public void NoFamilyAlonePokesThrough()
    {
        var w = Shipped;
        var fails = Check(w, w.EveryFamilyAlone().Select(o => ($"{o.Slot}.{o.Family} s{o.Step} v{o.Variant}", w.Wear("standard", new[] { o }))).ToArray());
        Assert.True(fails.Count == 0, $"{fails.Count} casts over the allowance:\n" + string.Join("\n", fails));
    }

    [Fact(Skip = PeopleTestGates.KitTuningSkip)]
    public void NoRandomOutfitPokesThrough()
    {
        var w = Shipped;
        var fails = Check(w, w.RandomOutfits().Select((o, i) => ($"outfit {i}", w.Wear("standard", o))).ToArray());
        Assert.True(fails.Count == 0, $"{fails.Count} casts over the allowance:\n" + string.Join("\n", fails));
    }

    [Fact(Skip = PeopleTestGates.KitTuningSkip)]
    public void NoRolePresetPokesThrough()
    {
        var w = Shipped;
        var fails = Check(w, w.RoleLooks());
        Assert.True(fails.Count == 0, $"{fails.Count} casts over the allowance:\n" + string.Join("\n", fails));
    }

    // ==================================================================================================================
    // Fixture (unskipped)
    // ==================================================================================================================

    /// <summary>A torso shell at t = 0.004, worn alone, pokes through at LOD1 beyond the allowance (spec 11.2 T29's
    /// fixture); the same shell at t = 0.030 does not, at rest at LOD0 or LOD1.</summary>
    [Fact]
    public void AThinShellPokesThroughAtLod1()
    {
        PeopleWorld Vest(string t) => PeopleWorld.Fixture($"vest t {t}", j =>
        {
            PeopleWorld.AddPiece(j, $$"""{ "id": "test.vest", "layer": 1, "surface": "body", "parts": [ { "form": "shell", "base": "torso", "span": [0, 1], "t": {{t}} } ] }""");
            j["families"]!["chestplate"]!["test.vest"] = JsonNode.Parse("""
                { "weight": "light", "baseMaterial": "leather", "armSplayDeg": 6,
                  "steps": { "1": ["test.vest"], "2": [], "3": [], "4": [] }, "replaces": {}, "variants": [], "signature": [] }
                """);
        });
        var items = new[] { new Outfit("chestplate", "test.vest", 1) };
        var thin = Vest("0.004");
        var thinLook = thin.Wear("standard", items);
        var thinCast = Fire(thin.Assemble(thinLook, 1), thin.Rest("standard", "round", thinLook.ArmSplayDeg));
        _out.WriteLine("t 0.004: " + thinCast);
        Assert.True(Fails(thinCast), $"a 0.004 shell poked through on only {thinCast.Pokes} of {thinCast.Rays} rays at LOD1");

        var thick = Vest("0.030");
        var thickLook = thick.Wear("standard", items);
        foreach (var lod in new[] { 0, 1 })
        {
            var c = Fire(thick.Assemble(thickLook, lod), thick.Rest("standard", "round", thickLook.ArmSplayDeg));
            _out.WriteLine("t 0.030: " + c);
            Assert.False(Fails(c), $"a 0.030 shell poked through at LOD{lod}: {c}");
        }
    }
}
