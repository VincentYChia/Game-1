using System.Globalization;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// T29, NO POKE-THROUGH (PEOPLE_AND_GEAR_BUILD_SPEC 5.3 "What it guarantees", D28, D80, 11.2 T29; task W2d; revision
/// 3's race loops, the emerging-part rule and the trapezius companion, task S8a: spec 3.1.8, D110, T40).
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
/// REVISION 3. The same casts per race (spec 3.1.8, T40): every family the race's fit admits worn alone (standard build,
/// first head) and every role preset worn by the race through the preview, on the race's assembled look. Two rules of
/// spec 11.2 T29's revision 3: (1) a ray whose first hit is an EMERGING part (spec 3.1.8: a race feature part or non-key
/// anatomy part whose root lies inside a present shell and whose tip is outside it, RaceRigid) at a point outside the
/// shell it emerges through is not counted: the shell is understood to be slit there, and T22 holds the crossing to its
/// rule; (2) G's trapezius and deltoid caps are covered by their shellWith companions (D110): a torso shell also shells
/// the trapezius, an arm shell the deltoid, so their skin under the cloth is hidden like the torso's and is a poke when
/// it shows. Each cast also counts its pokes by the FIRST surface (a base part, read from the mesher's own per-vertex
/// part, or a piece id), so a fixture can name what showed.
///
/// Shipped-kit cases: Planoman's carry KitTuningSkip (W2c), the races' RaceTuningSkip (W2e; revision 4, review-2 note 1:
/// LegacyKitSkip, because each dresses a race in the legacy gear, which LC1 cannot fix). REVISION 4 (D162, F1a): the
/// three Planoman cases stay red on the legacy kit for W2c-F5 (gait skinning: a narrow band and the shell under it are
/// skinned differently, so the band slips under in walk and run; and the base through shells at tMin at LOD1); the
/// thicker-shell lever is typed by W1c's tests, so they are parked under LegacyKitSkip, and the layered kit's
/// conformance and inter-layer gates (T45, T46, AR2a, AR2b) replace them. Fixtures, unskipped, red as
/// designed: a torso shell at t = 0.004 fails at LOD1 (its facets sag past it, so the torso shows through); its twin at
/// t = 0.030 is green; (revision 3) a tunic on G with the trapezius's shellWith removed pokes at the shoulder line (the
/// trapezius, in the `under` swatch, shows through the tunic), while the shipped G with its companion does not; and the
/// toy race's crest, emerging through a hood, is no poke under rule (1) while the same casts with the rule switched off
/// count its spines.
///
/// Mutations that turn this file red (scratchpad/w13/appendixA/W2d.md and S8a.md): cast at the unassembled pieces (the
/// masked skin comes back and the 0.030 twin pokes); drop the 0.05 window to 0 (the 0.004 fixture goes green); count a
/// shell behind whatever the part it lies on (the bare upper arm leaving a sleeveless torso shell turns the 0.030 twin
/// red: 38 rays); REVISION 3: never exempt an emerging part (Fire's exemptEmerging ignored) - the crest fixture's
/// exempt casts count the spines and it goes red; label a poke by the nearest base REGION instead of the owning part
/// (the trapezius is torso by its joint) - the companion fixture finds no trapezius poke and goes red.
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
        /// <summary>Revision 3: the pokes counted by their first surface (a base part id, or a piece id).</summary>
        public IReadOnlyDictionary<string, int> ByFirst { get; init; } = new Dictionary<string, int>(StringComparer.Ordinal);

        public override string ToString() => string.Create(CultureInfo.InvariantCulture,
            $"{Pose,-11} LOD{Lod} rays {Rays} hit {Hits} pokes {Pokes} ({100.0 * Pokes / Rays:0.00}%){(Pokes > 0 ? "  e.g. " + Example : "")}");
    }

    /// <summary>
    /// Every piece's cuts as solids of their own: for each cut form k of a piece, a piece "test.cut.&lt;id&gt;.&lt;k&gt;"
    /// whose one part is the cut's part with the same place and size, unjoined (the world's own kit with these added, so
    /// the builder places them exactly as it places the cut). Revision 3: one cut-solid world per BODY-AND-CUTS (the
    /// kit's base, arms, builds, heads, races and canon, and every piece that has a cut, hashed), so a race's cuts are
    /// built on the race's body, and every fixture that leaves those alone (a vest, a pad) shares the shipped one.
    /// </summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<ulong, Lazy<PeopleWorld>> CutWorlds = new();

    internal static PeopleWorld CutSolids(PeopleWorld w)
    {
        var j = w.Json;
        var text = string.Join("|", new[] { "base", "arms", "builds", "heads", "races", "canon" }.Select(k => j[k]?.ToJsonString() ?? ""))
                   + string.Join("|", j["pieces"]!.AsArray().OfType<JsonObject>()
                                     .Where(p => p["parts"] is JsonArray ps && ps.OfType<JsonObject>().Any(f => (string?)f["form"] == "cut")).Select(p => p.ToJsonString()));
        return CutWorlds.GetOrAdd(LookHash.Fnv1a64(text), _ => new Lazy<PeopleWorld>(() => w.Derive($"cut solids of {w.Name}", AddCutSolids))).Value;
    }

    private static void AddCutSolids(JsonObject j)
    {
        foreach (var p in j["pieces"]!.AsArray().OfType<JsonObject>().ToArray())
        {
            var id = (string?)p["id"];
            if (id is null || p["parts"] is not JsonArray) continue;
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
    }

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

    /// <summary>Fires the 2,000 rays at one assembled figure in one pose. <paramref name="exemptEmerging"/> (revision 3,
    /// default on) applies rule (1); a fixture switches it off to show what the rule removes. <paramref name="density"/>
    /// (revision 3, default 1: spec 11.2's 5 x 10 offsets per view) multiplies the offset grid on both axes, so a fixture
    /// about a part a few hundredths of a tile thick (a crest spine) is met by enough rays to be seen; every gated run
    /// casts the spec's 2,000.</summary>
    internal static Cast Fire(Figure f, PosedSkin pose, bool exemptEmerging = true, int density = 1)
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
            var w = CutSolids(f.World);
            var list = new List<TriBvh>();
            for (var k = 0; w.Kit.Pieces.TryGetValue(CutSolidId(id, k), out var cp); k++)
            {
                var mesh = w.Piece(f.Look.Race, f.Look.Build, f.Look.Head, PeopleShipped.Worn(cp), f.Look.Muted).Lod(0);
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

        // Revision 3: which surface a hit lands on, as (source mesh, owning part): the base body's part or a piece's,
        // from the mesher's own per-vertex part (PartsOfVertices), so a talon is not its hand and a spine is its own.
        (int Source, string Part) Owner(int triangle)
        {
            var v = tri[3 * triangle];
            var src = f.Sources.Mesh[v];
            var idx = f.Sources.Vertex[v];
            return (src, src < 0 ? f.BaseParts[idx] : f.PieceParts(src)[idx]);
        }
        // Rule (1): every (member, shell) pair where the member emerges through the shell in this pose.
        var emerging = new HashSet<(int Source, string Part, int Shell)>();
        if (exemptEmerging)
        {
            var members = RaceRigid.Members(f);
            if (members.Count > 0)
            {
                var posed = new PosedLook(f, pose);
                foreach (var m in members)
                    foreach (var shell in RaceRigid.ShellsUnder(posed, m))
                        if (RaceRigid.Through(posed, m, shell, kit.Clearance.MaxPenetration) is not null) emerging.Add((m.Piece, m.Part, shell));
            }
        }
        var byFirst = new Dictionary<string, int>(StringComparer.Ordinal);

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
                int nu = 5 * density, nv = 10 * density;
                for (var i = 0; i < nu; i++)
                    for (var j = 0; j < nv; j++)
                    {
                        rays++;
                        var o = centre + u * (u0 + (i + 0.5f) / nu * (u1 - u0)) + v * (v0 + (j + 0.5f) / nv * (v1 - v0)) - d * (radius + 1f);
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
                            if (emerging.Count > 0)
                            {
                                var (src, part) = Owner(h0.Tri);
                                if (emerging.Contains((src, part, hk.Tag))) break;   // rule (1): the shell is slit there
                            }
                            pokes++;
                            var hv = tri[3 * h0.Tri];
                            var label = f.Sources.Mesh[hv] < 0 ? f.BaseParts[f.Sources.Vertex[hv]] : f.Look.Pieces[f.Sources.Mesh[hv]].PieceId;
                            byFirst[label] = byFirst.GetValueOrDefault(label) + 1;
                            if (example.Length == 0)
                                example = string.Create(CultureInfo.InvariantCulture,
                                    $"az {azDeg} el {elDeg}: {Name(h0.Tag)} (layer {Layer(h0.Tag)}) {((hk.T - h0.T) / f.Unit):0.0000} plan in front of {Name(hk.Tag)} (layer {Layer(hk.Tag)})");
                            break;
                        }
                    }
            }
        return new Cast(pose.Name, f.Lod, rays, hits, pokes, example) { ByFirst = byFirst };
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
    // Shipped kit: Planoman (LegacyKitSkip on the legacy kit, W2c-F5) and the races (LegacyKitSkip: the legacy gear on a
    // race, review-2 note 1)
    // ==================================================================================================================

    [Fact(Skip = PeopleTestGates.LegacyKitSkip)]
    public void NoFamilyAlonePokesThrough()
    {
        var w = Shipped;
        var fails = Check(w, w.EveryFamilyAlone().Select(o => ($"{o.Slot}.{o.Family} s{o.Step} v{o.Variant}", w.Wear("standard", new[] { o }))).ToArray());
        Assert.True(fails.Count == 0, $"{fails.Count} casts over the allowance:\n" + string.Join("\n", fails));
    }

    [Fact(Skip = PeopleTestGates.LegacyKitSkip)]
    public void NoRandomOutfitPokesThrough()
    {
        var w = Shipped;
        var fails = Check(w, w.RandomOutfits().Select((o, i) => ($"outfit {i}", w.Wear("standard", o))).ToArray());
        Assert.True(fails.Count == 0, $"{fails.Count} casts over the allowance:\n" + string.Join("\n", fails));
    }

    [Fact(Skip = PeopleTestGates.LegacyKitSkip)]
    public void NoRolePresetPokesThrough()
    {
        var w = Shipped;
        var fails = Check(w, w.RoleLooks());
        Assert.True(fails.Count == 0, $"{fails.Count} casts over the allowance:\n" + string.Join("\n", fails));
    }

    /// <summary>Spec 3.1.8 revision 3, T40: every race but Planoman wearing every family its fit admits, alone, on its
    /// standard build and first head.</summary>
    // Revision 4 (review-2 note 1, F1a): LegacyKitSkip, not RaceTuningSkip. This case dresses a race in the LEGACY gear,
    // which LC1 (the races' body numbers, its one RaceTuningSkip edit) cannot make green and AR6 replaces with the layered
    // kit fitted by rules (AR6v-AR6s, AR6c); so it waits on the legacy kit's retirement (AR8), never on LC1.
    [Fact(Skip = PeopleTestGates.LegacyKitSkip)]
    public void NoRaceFamilyAlonePokesThrough()
    {
        var w = Shipped;
        var races = w.Races.Where(r => r != KitCatalog.Planoman).ToArray();
        Assert.True(races.Length > 0, "the shipped kit holds no race but Planoman (S7b writes the four)");
        var fails = Check(w, races.SelectMany(race => w.EveryFamilyAlone(race)
            .Select(o => ($"{race} {o.Slot}.{o.Family} s{o.Step} v{o.Variant}", w.WearRace(race, "standard", new[] { o })))).ToArray());
        Assert.True(fails.Count == 0, $"{fails.Count} casts over the allowance on the races:\n" + string.Join("\n", fails));
    }

    /// <summary>Spec 3.1.8 revision 3, T40: every role preset worn by every race (through the preview).</summary>
    // Revision 4 (review-2 note 1, F1a): LegacyKitSkip, not RaceTuningSkip. This case dresses a race in the LEGACY gear,
    // which LC1 (the races' body numbers, its one RaceTuningSkip edit) cannot make green and AR6 replaces with the layered
    // kit fitted by rules (AR6v-AR6s, AR6c); so it waits on the legacy kit's retirement (AR8), never on LC1.
    [Fact(Skip = PeopleTestGates.LegacyKitSkip)]
    public void NoRaceRolePresetPokesThrough()
    {
        var w = Shipped;
        var races = w.Races.Where(r => r != KitCatalog.Planoman).ToArray();
        Assert.True(races.Length > 0, "the shipped kit holds no race but Planoman (S7b writes the four)");
        var fails = Check(w, races.SelectMany(w.RoleLooks).ToArray());
        Assert.True(fails.Count == 0, $"{fails.Count} casts over the allowance on the races' role presets:\n" + string.Join("\n", fails));
    }

    // ==================================================================================================================
    // Fixtures (unskipped)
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

    /// <summary>
    /// Revision 3, spec 11.2 T29's fixture (D110): "a tunic on G with the trapezius's shellWith removed must fail (the
    /// under swatch at the shoulder line)". The light chest at step 1 on the shipped G (standard build, round head) at
    /// rest, cast at LOD0: without the companion the tunic's torso shell copies the torso alone and G's trapezius stands
    /// through it, so rays meet the trapezius first with the tunic right behind; with it (the shipped kit) no ray does.
    /// </summary>
    [Fact]
    public void GsTrapeziusShowsThroughATunicWithoutItsCompanion()
    {
        var items = new[] { new Outfit("chestplate", "light", 1, 0) };
        int TrapsPokes(PeopleWorld w, string name)
        {
            var look = w.Wear("standard", items);
            var c = Fire(w.Assemble(look, 0), w.Rest("standard", "round", look.ArmSplayDeg));
            var traps = c.ByFirst.Where(kv => kv.Key.StartsWith("traps.", StringComparison.Ordinal)).Sum(kv => kv.Value);
            _out.WriteLine($"{name}: {c}; first surfaces: {string.Join(", ", c.ByFirst.Select(kv => $"{kv.Key} {kv.Value}"))}");
            return traps;
        }
        var bare = PeopleWorld.Fixture("tunic without the trapezius companion", j =>
        {
            foreach (var part in j["base"]!["parts"]!.AsArray().OfType<JsonObject>().Where(p => ((string?)p["id"] ?? "").StartsWith("traps.", StringComparison.Ordinal)))
                Assert.True(part.Remove("shellWith"), "the shipped trapezius names no shellWith companion: the fixture would test nothing");
        });
        Assert.True(TrapsPokes(bare, "no companion") > 0, "the trapezius did not show through a tunic that does not shell it");
        Assert.Equal(0, TrapsPokes(Shipped, "shipped G"));
    }

    /// <summary>
    /// Revision 3, rule (1): the toy race (S1a's fixture kit) wearing the robes hood over its spined crest, whose spines
    /// root inside the head and so inside the hood. At rest at LOD0 the spines emerge through the hood (T22 holds the
    /// crossing), and the rays that meet a spine outside the hood with the hood right behind are not counted; the same
    /// casts with the rule switched off count them, which is what the rule removes. The casts are 12 times denser on
    /// each axis than the gate's (288,000 rays): at 2,000 rays over a whole figure the offsets are about 0.1 tiles apart
    /// and a spine 0.03 thick is rarely met at all.
    /// </summary>
    [Fact]
    public void ACrestEmergingThroughAHoodIsNoPoke()
    {
        var w = PeopleWorld.Toy.Value;
        var look = w.WearRace("toy", "standard", new[] { new Outfit("helmet", "robes", 1) }, features: new Dictionary<string, string> { ["ears"] = "none" });
        var f = w.Assemble(look, 0);
        var pose = f.Rest();
        var pl = new PosedLook(f, pose);
        var crest = RaceRigid.Members(f).Where(m => m.Name.StartsWith("toy.crest.spined/", StringComparison.Ordinal)).ToArray();
        var through = crest.SelectMany(m => RaceRigid.ShellsUnder(pl, m).Select(sh => RaceRigid.Through(pl, m, sh, w.Kit.Clearance.MaxPenetration)))
                           .Where(e => e is not null).ToArray();
        foreach (var e in through) _out.WriteLine(e!.ToString());
        Assert.NotEmpty(through);
        int CrestPokes(Cast c) => c.ByFirst.Where(kv => kv.Key == "toy.crest.spined").Sum(kv => kv.Value);
        var exempt = Fire(f, pose, density: 12);
        var counted = Fire(f, pose, exemptEmerging: false, density: 12);
        _out.WriteLine($"rule on: {exempt}, crest pokes {CrestPokes(exempt)}; rule off: {counted}, crest pokes {CrestPokes(counted)}");
        Assert.Equal(0, CrestPokes(exempt));
        Assert.True(CrestPokes(counted) > 0, "with the rule off no ray met a spine with the hood behind it: the fixture shows nothing");
    }
}
