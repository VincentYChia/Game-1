using System.Globalization;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// T30, COVERS AND SEATS FIT (PEOPLE_AND_GEAR_BUILD_SPEC 3.1.4 covers, 3.1.5 anchors and seats, 3.1.6, D72, D73, D85,
/// 11.2 T30; task W2d). Every check is at rest, on the LOD0 meshes CPU-skinned (EnvelopeTests.cs's probe), in plan units.
///
///   * Covers enclose their part: every piece with `covers` encloses its base part on every head shape and build,
///     outside its own cuts: every vertex of the covered part lies inside the piece. A cut (CUT, k 0) is a hard subtract,
///     so "inside the piece outside its cuts" is exactly "inside the piece before its cuts": the check builds each covers
///     piece with its cuts removed (an uncut fixture of the shipped kit) and asks every covered vertex to be inside it.
///   * Caps and open helms leave the eyes: for the cap and open-helm families (and the keeper's soft cap and the straw
///     hat), each eye blob keeps at least half of its front-facing vertices with a clear line forward through every piece.
///   * Hair stands out: every hair, beard and knot piece has a vertex at least 0.008 outside the head blob.
///   * No rigid part is buried: at least half of a rigid piece's vertices are outside every shell under it (the shells on
///     the parts it sits on, and the base body's region of those parts).
///   * The Battle Master (guard, step 3, his emblem on): no rigid piece through the tabard (a ray from the front or back
///     whose first surface is a rigid non-faction piece with the tabard right behind it) and no hem panel inside it (no
///     rigid vertex deeper than clearance.maxPenetration inside a tabard piece).
///
/// Shipped-kit cases carry KitTuningSkip (W2c). Fixtures, unskipped, red as designed: revision 0's head offsets (the
/// great helm and the knot anchored at the head.0 JOINT, the base of the skull, instead of the head blob's centre, D73)
/// fail the enclosure and the hair rows; a hood with no face cut covers both eyes; a knee pad buried in the trousers; the
/// Battle Master's tabard without its hide rules (D85). Green twins: a cap with its brow cut, a knot on the head anchor,
/// the knee pad at standoff 0.020.
///
/// Mutations that turn this file red (scratchpad/w13/appendixA/W2d.md): test the covered vertices against the CUT piece
/// (the face of every hood fails); look for the eyes along -x (the back of the head, always covered by a cap); count a
/// rigid vertex as outside when it is merely outside the base body (the buried knee pad goes green).
/// </summary>
public class FitTests
{
    private readonly ITestOutputHelper _out;

    public FitTests(ITestOutputHelper output) => _out = output;

    private static PeopleWorld Shipped => PeopleWorld.Shipped.Value;

    /// <summary>The shipped kit with every covers piece's cuts removed: the piece "before its cuts".</summary>
    private static readonly Lazy<PeopleWorld> Uncut = new(() => PeopleWorld.Fixture("uncut covers", UncutEdit));

    private static void UncutEdit(JsonObject j)
    {
        foreach (var p in j["pieces"]!.AsArray().OfType<JsonObject>().Where(p => p["covers"] is not null))
        {
            var parts = p["parts"]!.AsArray();
            foreach (var cut in parts.OfType<JsonObject>().Where(f => (string?)f["form"] == "cut").ToArray()) parts.Remove(cut);
        }
    }

    // ==================================================================================================================
    // Measures
    // ==================================================================================================================

    /// <summary>For each covers piece of a look (in its own uncut world): the largest signed distance of a covered
    /// vertex to it (plan units; must be negative: inside).</summary>
    internal static List<(string Piece, string Part, double Worst)> Enclosure(PeopleWorld uncut, LookRecipe look)
    {
        var f = uncut.Assemble(look, 0);
        var pl = new PosedLook(f, f.Rest());
        var list = new List<(string, string, double)>();
        for (var i = 0; i < pl.Count; i++)
        {
            var kp = pl.Kit(i);
            if (kp.Covers is not { } part) continue;
            var bvh = pl.PieceBvh(i);
            var worst = double.NegativeInfinity;
            foreach (var v in pl.RegionVertices(part)) worst = Math.Max(worst, bvh.Signed(pl.BasePoints[v]).Signed);
            list.Add((kp.Id, part, worst / f.Unit));
        }
        return list;
    }

    /// <summary>For each eye: the fraction of its front-facing vertices (posed normal more than 60 degrees toward the
    /// front) whose line forward (+x) meets no piece.</summary>
    internal static (double Right, double Left) EyesClear(PeopleWorld w, LookRecipe look)
    {
        var f = w.Assemble(look, 0);
        var pl = new PosedLook(f, f.Rest());
        var bvhs = Enumerable.Range(0, pl.Count).Select(pl.PieceBvh).Where(b => !b.Empty).ToArray();
        var kinds = f.Base.Kinds[0]!;
        var bind = f.Base.Lod(0).Positions;
        var hits = new List<TriBvh.Hit>();
        double Clear(int side)
        {
            int front = 0, clear = 0;
            for (var v = 0; v < kinds.Length; v++)
            {
                if (kinds[v] != (byte)PeopleVertexKind.Eye || Math.Sign(bind[v].Z) != side || pl.BaseNormals[v].X <= 0.5f) continue;
                front++;
                var o = pl.BasePoints[v] + Vector3.Right * 1e-4f;   // Vector3.Right is +x
                var blocked = false;
                foreach (var b in bvhs)
                {
                    hits.Clear();
                    b.Hits(o, Vector3.Right, hits);
                    if (hits.Count > 0) { blocked = true; break; }
                }
                if (!blocked) clear++;
            }
            return front == 0 ? 0 : clear / (double)front;
        }
        return (Clear(1), Clear(-1));
    }

    /// <summary>The largest signed distance of a piece's vertices to the head blob (plan units).</summary>
    internal static double OutsideTheHead(PeopleWorld w, LookRecipe look, string pieceId)
    {
        var f = w.Assemble(look, 0);
        var pl = new PosedLook(f, f.Rest());
        var i = Enumerable.Range(0, pl.Count).Single(k => pl.Piece(k).PieceId == pieceId);
        var head = pl.RegionBvh("head");
        return pl.Points(i).Length == 0 ? double.NegativeInfinity : pl.Points(i).Max(q => head.Signed(q).Signed) / f.Unit;
    }

    /// <summary>For each rigid piece and each shell under it: the fraction of the piece's vertices outside that shell.</summary>
    internal static List<(string Piece, string Under, double Outside)> Burial(PeopleWorld w, LookRecipe look)
    {
        var f = w.Assemble(look, 0);
        var pl = new PosedLook(f, f.Rest());
        var list = new List<(string, string, double)>();
        for (var i = 0; i < pl.Count; i++)
        {
            if (!PieceParts.IsRigid(pl.Piece(i)) || pl.Points(i).Length == 0) continue;
            foreach (var (name, bvh) in pl.Under(i))
                list.Add((pl.Piece(i).PieceId, name, pl.Points(i).Count(q => bvh.Signed(q).Signed >= 0f) / (double)pl.Points(i).Length));
        }
        return list;
    }

    /// <summary>
    /// The tabard rows: rays along -x over the front panel's footprint and along +x over the back's, 0.005 tiles apart,
    /// at the ASSEMBLED figure (what is drawn); a ray is "through" when its first surface is a rigid non-faction piece and
    /// a tabard surface lies within 0.05 plan units behind it. And the deepest rigid non-faction vertex inside a tabard
    /// piece. Faction pieces (the emblems) sit on the tabard by design.
    /// </summary>
    internal static (int Through, int Rays, double Deepest, string Example) Tabard(PeopleWorld w, LookRecipe look)
    {
        var f = w.Assemble(look, 0);
        var pose = f.Rest();
        var (p, n) = f.Posed(pose);
        var tri = f.Triangles;
        var tags = new int[tri.Length / 3];
        for (var t = 0; t < tags.Length; t++) tags[t] = f.Sources.Mesh[tri[3 * t]];
        var bvh = new TriBvh(p, n, tri, tags);
        bool IsTabard(int tag) => tag >= 0 && f.Look.Pieces[tag].PieceId.StartsWith("faction.tabard", StringComparison.Ordinal);
        bool IsRigidOther(int tag) => tag >= 0 && f.Look.Pieces[tag].Layer >= 4 && !f.Look.Pieces[tag].PieceId.StartsWith("faction.", StringComparison.Ordinal);
        var window = (float)(NoPokeThroughTests.Window * f.Unit);
        int through = 0, rays = 0;
        var example = "";
        var hits = new List<TriBvh.Hit>();
        // The tabard's footprint in y and z (its posed vertices), front and back halves by the sign of x.
        foreach (var side in new[] { 1, -1 })
        {
            var pts = Enumerable.Range(0, p.Length).Where(v => IsTabard(f.Sources.Mesh[v]) && Math.Sign(p[v].X) == side).Select(v => p[v]).ToArray();
            if (pts.Length == 0) continue;
            float y0 = pts.Min(q => q.Y), y1 = pts.Max(q => q.Y), z0 = pts.Min(q => q.Z), z1 = pts.Max(q => q.Z);
            var d = new Vector3(-side, 0, 0);
            for (var y = y0; y <= y1; y += 0.005f)
                for (var z = z0; z <= z1; z += 0.005f)
                {
                    rays++;
                    hits.Clear();
                    bvh.Hits(new Vector3(side * 2f, y, z), d, hits);
                    if (hits.Count == 0) continue;
                    hits.Sort((a, b) => a.T.CompareTo(b.T));
                    var h0 = hits[0];
                    if (!IsRigidOther(h0.Tag)) continue;
                    if (!hits.Skip(1).Any(h => IsTabard(h.Tag) && h.T - h0.T <= window)) continue;
                    through++;
                    if (example.Length == 0)
                        example = string.Create(CultureInfo.InvariantCulture, $"{f.Look.Pieces[h0.Tag].PieceId} in front of the tabard at y {y:0.000} z {z:0.000}");
                }
        }
        var pl = new PosedLook(f, pose);
        var deepest = 0.0;
        var tabards = Enumerable.Range(0, pl.Count).Where(i => IsTabard(i) && !pl.PieceBvh(i).Empty).ToArray();
        for (var i = 0; i < pl.Count; i++)
        {
            if (!IsRigidOther(i)) continue;
            foreach (var t in tabards)
                foreach (var q in pl.Points(i))
                {
                    if (!pl.PieceBvh(t).NearBox(q, 0f)) continue;
                    var s = -pl.PieceBvh(t).Signed(q).Signed / f.Unit;
                    if (s > deepest) { deepest = s; if (example.Length == 0) example = $"{pl.Piece(i).PieceId} inside {pl.Piece(t).PieceId}"; }
                }
        }
        return (through, rays, deepest, example);
    }

    /// <summary>Every family of a slot at every step and variant, worn alone.</summary>
    private static IEnumerable<Outfit> Families(PeopleWorld w, Func<KitFamily, bool> which)
        => w.EveryFamilyAlone().Where(o => which(w.Kit.Families[o.Slot][o.Family]));

    // ==================================================================================================================
    // Shipped kit (KitTuningSkip)
    // ==================================================================================================================

    [Fact(Skip = PeopleTestGates.KitTuningSkip)]
    public void CoversEncloseTheirPart()
    {
        var w = Uncut.Value;
        var fails = new List<string>();
        var looks = new List<(string Name, LookRecipe Look)>();
        foreach (var build in PeopleKit.Builds)
            foreach (var head in PeopleKit.Heads)
            {
                foreach (var o in Families(w, f => w.Kit.PiecesFor(f, 4, f.VariantsAt(4).Count == 0 ? -1 : 0).Concat(w.Kit.PiecesFor(f, 1, f.VariantsAt(1).Count == 0 ? -1 : 0))
                                                     .Any(id => w.Kit.Pieces[id].Covers is not null)))
                    looks.Add(($"{build} {head} {o.Slot}.{o.Family} s{o.Step} v{o.Variant}", w.Wear(build, new[] { o }, head)));
                looks.Add(($"{build} {head} prop.softcap", w.Wear(build, Array.Empty<Outfit>(), head, new[] { PeopleShipped.Worn(w.Kit.Pieces["prop.softcap"]) })));
            }
        var rows = new List<(string, string, string, double)>[looks.Count];
        Parallel.For(0, looks.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, k =>
            rows[k] = Enclosure(w, looks[k].Look).Select(r => (looks[k].Name, r.Piece, r.Part, r.Worst)).ToList());
        foreach (var (name, piece, part, worst) in rows.SelectMany(r => r))
        {
            var line = string.Create(CultureInfo.InvariantCulture, $"{name,-40} {piece,-18} covers {part,-7} worst {worst:+0.0000;-0.0000} plan");
            _out.WriteLine(line);
            if (!(worst < 0)) fails.Add(line + "  <- a covered vertex outside");
        }
        Assert.True(fails.Count == 0, $"{fails.Count} covers do not enclose their part:\n" + string.Join("\n", fails));
    }

    [Fact(Skip = PeopleTestGates.KitTuningSkip)]
    public void CapsAndOpenHelmsLeaveTheEyes()
    {
        var w = Shipped;
        bool CapOrOpen(KitFamily f) => f.EquipSlot == "helmet" && w.Kit.PiecesFor(f, 1, -1).Any(id => w.Kit.Pieces[id].Group is "cap" || id == "helm.open");
        var fails = new List<string>();
        foreach (var build in PeopleKit.Builds)
            foreach (var head in PeopleKit.Heads)
            {
                var looks = Families(w, CapOrOpen).Select(o => ($"{o.Family} s{o.Step} v{o.Variant}", w.Wear(build, new[] { o }, head))).ToList();
                foreach (var prop in new[] { "prop.softcap", "prop.strawhat" })
                    looks.Add((prop, w.Wear(build, Array.Empty<Outfit>(), head, new[] { PeopleShipped.Worn(w.Kit.Pieces[prop]) })));
                foreach (var (name, look) in looks)
                {
                    var (r, l) = EyesClear(w, look);
                    var line = string.Create(CultureInfo.InvariantCulture, $"{build} {head} {name,-24} eyes clear R {r:0.00} L {l:0.00}");
                    _out.WriteLine(line);
                    if (r < 0.5 || l < 0.5) fails.Add(line + "  <- an eye covered");
                }
            }
        Assert.True(fails.Count == 0, $"{fails.Count} caps or open helms cover an eye:\n" + string.Join("\n", fails));
    }

    [Fact(Skip = PeopleTestGates.KitTuningSkip)]
    public void HairStandsOutsideTheHead()
    {
        var w = Shipped;
        var floor = 0.008;
        var fails = new List<string>();
        foreach (var build in PeopleKit.Builds)
            foreach (var head in PeopleKit.Heads)
                foreach (var id in new[] { "hair.crop", "hair.tail", "hair.knot", "beard.short", "beard.full" })
                {
                    var out_ = OutsideTheHead(w, w.Wear(build, Array.Empty<Outfit>(), head, new[] { PeopleShipped.Worn(w.Kit.Pieces[id]) }), id);
                    var line = string.Create(CultureInfo.InvariantCulture, $"{build} {head} {id,-12} stands {out_:+0.0000;-0.0000} plan outside the head");
                    _out.WriteLine(line);
                    if (!(out_ >= floor)) fails.Add(line + $"  <- under {floor}");
                }
        Assert.True(fails.Count == 0, $"{fails.Count} hair pieces inside the head:\n" + string.Join("\n", fails));
    }

    [Fact(Skip = PeopleTestGates.KitTuningSkip)]
    public void NoRigidPartIsBuried()
    {
        var w = Shipped;
        var looks = w.EveryFamilyAlone().Select(o => ($"{o.Slot}.{o.Family} s{o.Step} v{o.Variant}", w.Wear("standard", new[] { o }))).ToArray();
        var rows = new List<(string, string, string, double)>[looks.Length];
        Parallel.For(0, looks.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, k =>
            rows[k] = Burial(w, looks[k].Item2).Select(r => (looks[k].Item1, r.Piece, r.Under, r.Outside)).ToList());
        var fails = new List<string>();
        foreach (var (name, piece, under, outside) in rows.SelectMany(r => r).Where(r => r.Item4 < 0.75))
        {
            var line = string.Create(CultureInfo.InvariantCulture, $"{name,-30} {piece,-22} over {under,-20} {outside:P0} outside");
            _out.WriteLine(line);
            if (outside < 0.5) fails.Add(line + "  <- buried");
        }
        Assert.True(fails.Count == 0, $"{fails.Count} rigid pieces buried:\n" + string.Join("\n", fails));
    }

    [Fact(Skip = PeopleTestGates.KitTuningSkip)]
    public void TheBattleMasterWearsTheTabardCleanly()
    {
        var w = Shipped;
        var look = w.BattleMaster();
        Assert.Contains(look.Pieces, p => p.PieceId == "faction.tabard");
        var (through, rays, deepest, example) = Tabard(w, look);
        _out.WriteLine($"battle master: {through} of {rays} rays through the tabard; deepest rigid vertex inside it {deepest:0.0000} plan; {example}");
        Assert.True(through == 0, $"{through} rays see a rigid piece through the tabard ({example})");
        Assert.True(deepest <= w.Kit.Clearance.MaxPenetration, $"a rigid piece {deepest:0.0000} plan inside the tabard ({example})");
    }

    // ==================================================================================================================
    // Fixtures (unskipped)
    // ==================================================================================================================

    /// <summary>Revision 0's head offsets (D73): the great helm and the knot anchored at the head.0 joint (the base of
    /// the skull) with their authored offsets. The helm no longer encloses the head and the knot sinks inside it. Twin:
    /// a knot on the head anchor, 0.02 above the skull, stands out.</summary>
    [Fact]
    public void RevisionZerosHeadOffsetsFail()
    {
        var w = PeopleWorld.Fixture("revision 0 head offsets", j =>
        {
            // The round head's radii written out (R is defined only on a named anchor): h = R + (0.018, 0.022, 0.018).
            PeopleWorld.AddPiece(j, """{ "id": "test.helm0", "slot": "HEAD", "layer": 4, "surface": "body", "group": "helm", "covers": "head", "parts": [ { "kind": "slab", "place": { "joint": "head.0", "off": [0.006, -0.004, 0] }, "half": [0.108, 0.120, 0.102], "bevel": 0.03, "taper": 0.04 } ] }""");
            PeopleWorld.AddPiece(j, """{ "id": "test.knot0", "slot": "HEAD", "layer": 0, "surface": "hair", "group": "hair.top", "parts": [ { "kind": "blob", "place": { "joint": "head.0", "off": [-0.05, 0.088, 0] }, "radii": [0.032, 0.032, 0.032] } ] }""");
            PeopleWorld.AddPiece(j, """{ "id": "test.knot", "slot": "HEAD", "layer": 0, "surface": "hair", "group": "hair.top", "parts": [ { "kind": "blob", "place": { "anchor": "head", "off": [-0.05, "R.y+0.020", 0] }, "radii": [0.032, 0.032, 0.032] } ] }""");
        });
        var helm = Enclosure(w, w.Wear("standard", Array.Empty<Outfit>(), extra: new[] { PeopleShipped.Worn(w.Kit.Pieces["test.helm0"]) })).Single();
        _out.WriteLine($"helm at head.0: worst covered vertex {helm.Worst:+0.0000;-0.0000} plan");
        Assert.True(helm.Worst >= 0, "a helm anchored at the skull's base still enclosed the head");

        double Knot(string id) => OutsideTheHead(w, w.Wear("standard", Array.Empty<Outfit>(), extra: new[] { PeopleShipped.Worn(w.Kit.Pieces[id]) }), id);
        var sunk = Knot("test.knot0");
        var out_ = Knot("test.knot");
        _out.WriteLine($"knot at head.0 stands {sunk:+0.0000;-0.0000}; knot on the head anchor {out_:+0.0000;-0.0000} plan");
        Assert.True(sunk < 0.008, "a knot anchored at the skull's base stood outside the head");
        Assert.True(out_ >= 0.008, "a knot 0.02 above the skull did not stand outside the head");
    }

    /// <summary>A hood with no face cut covers both eyes (red); a cap with its brow cut leaves them (green).</summary>
    [Fact]
    public void AClosedHoodCoversTheEyes()
    {
        var w = PeopleWorld.Fixture("hoods", j =>
        {
            PeopleWorld.AddPiece(j, """{ "id": "test.hood", "slot": "HEAD", "layer": 1, "surface": "body", "group": "hood", "covers": "head", "parts": [ { "form": "shell", "base": "head", "t": 0.014 } ] }""");
            PeopleWorld.AddPiece(j, """{ "id": "test.cap", "slot": "HEAD", "layer": 1, "surface": "body", "group": "cap", "covers": "head", "parts": [ { "form": "shell", "base": "head", "t": 0.014 }, { "form": "cut", "kind": "slab", "place": { "anchor": "head", "off": [0, -0.075, 0] }, "half": [0.2, 0.08, 0.2] } ] }""");
        });
        (double R, double L) Eyes(string id) => EyesClear(w, w.Wear("standard", Array.Empty<Outfit>(), extra: new[] { PeopleShipped.Worn(w.Kit.Pieces[id]) }));
        var hood = Eyes("test.hood");
        var cap = Eyes("test.cap");
        _out.WriteLine($"closed hood: eyes clear R {hood.R:0.00} L {hood.L:0.00}; cap: R {cap.R:0.00} L {cap.L:0.00}");
        Assert.True(hood.R < 0.5 && hood.L < 0.5, "a closed hood left an eye clear");
        Assert.True(cap.R >= 0.5 && cap.L >= 0.5, "a cap with its brow cut covered an eye");
    }

    /// <summary>A knee pad buried in the trousers under it (standoff -0.06, its centre inside the leg) is buried; at
    /// standoff 0.020 it is not.</summary>
    [Fact]
    public void ABuriedPadIsCaught()
    {
        foreach (var (standoff, buried) in new[] { ("-0.06", true), ("0.020", false) })
        {
            var w = PeopleWorld.Fixture($"knee pad {standoff}", j =>
                PeopleWorld.PieceJson(j, "kneepad.light.X")["parts"]![0]!["place"]!["standoff"] = JsonNode.Parse(standoff));
            var rows = Burial(w, w.Wear("standard", new[] { new Outfit("leggings", "light", 3) })).Where(r => r.Piece == "kneepad.light.R").ToArray();
            foreach (var r in rows) _out.WriteLine($"knee pad standoff {standoff}: over {r.Under} {r.Outside:P0} outside");
            Assert.NotEmpty(rows);
            Assert.Equal(buried, rows.Any(r => r.Outside < 0.5));
        }
    }

    /// <summary>The Battle Master's tabard without its hide rule (D85): the front hems and the rigid chest-front pieces
    /// show under it, and the check sees them through it or inside it.</summary>
    [Fact]
    public void ATabardWithoutItsHideRulesIsCaught()
    {
        var w = PeopleWorld.Fixture("tabard without hide rules", j =>
        {
            var rules = j["hideRules"]!.AsArray();
            rules.Remove(rules.OfType<JsonObject>().Single(r => (string?)r["hider"] == "piece:faction.tabard"));
        });
        var look = w.BattleMaster();
        Assert.Contains(look.Pieces, p => w.Kit.Pieces[p.PieceId].Group == "hem.front");
        var (through, rays, deepest, example) = Tabard(w, look);
        _out.WriteLine($"no hide rules: {through} of {rays} rays through the tabard; deepest rigid vertex inside it {deepest:0.0000} plan; {example}");
        Assert.True(through > 0 || deepest > w.Kit.Clearance.MaxPenetration, "the tabard without its hide rules passed");
    }
}
