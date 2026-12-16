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
/// 11.2 T30; task W2d; revision 3's race loops, the cranium-following helmets and the eye cuts on G's three heads, task
/// S8a: spec 3.1.8, 3.1.12, D99, D100, D110, T40, Gate 2S). Every check is at rest, on the LOD0 meshes CPU-skinned
/// (EnvelopeTests.cs's probe), in plan units.
///
///   * Covers enclose their part: every piece with `covers` encloses its base part on every head shape and build,
///     outside its own cuts: every vertex of the covered part that lies outside the piece's cut solids lies inside the
///     piece before its cuts (the check builds each covers piece with its cuts removed, an uncut fixture of the shipped
///     kit, and asks each such vertex to be inside it; revision 4, below).
///   * Caps and open helms leave the eyes: for the cap and open-helm families (and the keeper's soft cap and the straw
///     hat), each eye blob keeps at least half of its front-facing vertices with a clear line forward through every piece.
///   * Hair stands out: every hair, beard and knot piece has a vertex at least 0.008 outside the head blob.
///   * No rigid part is buried: at least half of a rigid piece's vertices are outside every shell under it (the shells on
///     the parts it sits on, and the base body's region of those parts).
///   * The Battle Master (guard, step 3, his emblem on): no rigid piece through the tabard (a ray from the front or back
///     whose first surface is a rigid non-faction piece with the tabard right behind it) and no hem panel inside it (no
///     rigid vertex deeper than clearance.maxPenetration inside a tabard piece).
///
/// REVISION 3. (1) The eye cuts on G's three heads (Gate 2S checks them through this file): every head piece with a
/// cut (the deep hood, the soft cap, the open helm, the keeper's soft cap) worn alone on the shipped G's round, long and
/// square heads leaves both eyes clear. It is unskipped: the cuts are carried to G by the canonical frame (D100 rule
/// 3), a geometry rule S7a shipped and nobody tunes, and Gate 2S must see it with the tuning skips in place. (2) The
/// race loops (spec 3.1.8, T40): every race but Planoman, on every build and head, wearing every family its fit admits
/// and its role props: covers enclose, and so does every shell whose base is a race part that is not one of G's region
/// parts (the Arval's cranium-following helmets, SH base=cranium: D99's protected teardrop), measured on the cranium's
/// own vertices (the mesher's per-vertex part); the race's caps and open helms leave its eyes; no rigid part is buried.
/// (3) Revision 0's head offsets re-typed for G (S7a's report: on G's smaller head the revision-2 numbers no longer sank
/// the knot): the fixture carries revision 0's numbers to this body by the anchor ratio (D100 rule 3) and applies them
/// at the head.0 joint, which is revision 0's error itself, so it fails on whatever head the kit draws.
///
/// Shipped-kit cases: Planoman's carry KitTuningSkip (W2c; revision 4: LegacyKitSkip where they stay red on the legacy
/// kit, D162), the races' RaceTuningSkip (W2e; revision 4, review-2 note 1: LegacyKitSkip, because each dresses a race in
/// the legacy gear, which LC1 cannot fix and AR6 replaces). Fixtures, unskipped, red
/// as designed: revision 0's head offsets (the great helm and the knot anchored at the head.0 JOINT, the base of the
/// skull, instead of the head blob's centre, D73) fail the enclosure and the hair rows; a hood with no face cut covers
/// both eyes; a knee pad buried in the trousers; the Battle Master's tabard without its hide rules (D85); (revision 3,
/// on S1a's toy race) a cranium helmet 0.012 inside the cranium does not enclose it. Green twins: a cap with its brow
/// cut, a knot on the head anchor, the knee pad at standoff 0.020, the toy's own cranium helmet.
///
/// Mutations that turn this file red (scratchpad/w13/appendixA/W2d.md and S8a.md): test the covered vertices against
/// the CUT piece (the face of every hood fails); look for the eyes along -x (the back of the head, always covered by a
/// cap); count a rigid vertex as outside when it is merely outside the base body (the buried knee pad goes green);
/// REVISION 3: measure a race-part shell against the base REGION of its joint instead of the part's own vertices (the
/// cranium is head by its joint, and the head a cranium helmet never covers fails the toy's own helmet); apply revision
/// 0's offsets at the head ANCHOR (the knot0 fixture stands out and goes green where it must be red).
///
/// REVISION 4 (F1a, W2c-F3, D162). "Outside its own cuts" is read literally (Enclosure): a covered vertex inside one of
/// the piece's own cut solids is in the opening the cut makes and is not owed; W2d's departure 8 had equated that with
/// "inside the piece before its cuts", which made G's jaw (inside the open helm's face cut and the soft cap's brow cut)
/// fail 129 rows. The rule holds everywhere Enclosure is read, the race loops included. Fixture, unskipped:
/// ACoveredVertexInsideItsPiecesOwnCutIsNotOwed. Mutation (scratchpad/w13/appendixA/F1a.md): drop the cut exemption
/// (every covered vertex owed again) - the fixture's rule row goes red, and CoversEncloseTheirPart (parked; run
/// unparked) returns from its 36 ear rows to W2c's 129.
/// </summary>
public class FitTests
{
    private readonly ITestOutputHelper _out;

    public FitTests(ITestOutputHelper output) => _out = output;

    private static PeopleWorld Shipped => PeopleWorld.Shipped.Value;

    /// <summary>The shipped kit with every covers piece's cuts removed: the piece "before its cuts".</summary>
    private static readonly Lazy<PeopleWorld> Uncut = new(() => PeopleWorld.Fixture("uncut covers", UncutEdit));

    /// <summary>Revision 3: the same of another world (a toy-race fixture's kit), one per world.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PeopleWorld, PeopleWorld> UncutWorlds = new();

    internal static PeopleWorld UncutOf(PeopleWorld w)
        => ReferenceEquals(w, Shipped) ? Uncut.Value : UncutWorlds.GetValue(w, x => x.Derive($"uncut {x.Name}", UncutEdit));

    private static void UncutEdit(JsonObject j)
    {
        // Revision 3: and every race-owned piece, whose shells on a race part are checked as a cover's are.
        foreach (var p in j["pieces"]!.AsArray().OfType<JsonObject>().Where(p => p["covers"] is not null || p["race"] is not null))
        {
            var parts = p["parts"]!.AsArray();
            foreach (var cut in parts.OfType<JsonObject>().Where(f => (string?)f["form"] == "cut").ToArray()) parts.Remove(cut);
        }
    }

    // ==================================================================================================================
    // Measures
    // ==================================================================================================================

    /// <summary>For each covers piece of a look (in its own uncut world): the largest signed distance of a covered
    /// vertex to it (plan units; must be negative: inside). Revision 3: also every shell (SH) whose base is a part that is
    /// not one of G's region parts (a race's ctrl-loft cranium, D110), against that part's own vertices, read from the
    /// mesher's per-vertex part (the cranium is "head" by its joint, and the head is not what a cranium helmet covers),
    /// over the shell's SPAN and outside the part's FILLET into what it is joined to: a vertex whose nearest point on the
    /// part's own spline (bind pose) lies before the span's start or past its end, or that the mesher's report places in
    /// the smooth union's blend with the join target (PartsOfVertices.Fillet: the cranium's root bulging into the head by
    /// up to k/4), is body the head's own piece covers, never this shell's, exactly as a cover is judged outside its
    /// cuts.
    ///
    /// Revision 4, W2c-F3 (F1a): "outside its own cuts" is now read literally. W2d's departure 8 took "inside the piece
    /// outside its cuts" to be "inside the piece before its cuts" and tested EVERY covered vertex against the uncut piece;
    /// the two readings differ exactly at a covered vertex that lies inside one of the piece's cut solids, where the cut
    /// opens the piece on purpose: G's jaw stands in the open helm's face cut and under the soft cap's brow cut, outside
    /// the uncut shell by up to 0.021, and failed 129 rows although the drawn piece encloses everything it still covers.
    /// So with <paramref name="cut"/> (the world BEFORE its cuts were removed, whose pieces carry them) a covered vertex
    /// inside one of the piece's cut solids (NoPokeThroughTests.CutSolids: each CUT form built as a solid of its own,
    /// posed with the figure at rest) is not one the piece owes; every other covered vertex must be inside the uncut
    /// piece, as before. A cut that grew to swallow the part would exempt all of it, so such a row reports that it
    /// measured nothing: a row whose part lies wholly inside the cuts has worst +infinity and fails.</summary>
    internal static List<(string Piece, string Part, double Worst)> Enclosure(PeopleWorld uncut, LookRecipe look, PeopleWorld? cut = null)
    {
        var f = uncut.Assemble(look, 0);
        var pl = new PosedLook(f, f.Rest());
        var list = new List<(string, string, double)>();
        for (var i = 0; i < pl.Count; i++)
        {
            var kp = pl.Kit(i);
            var cuts = cut is null ? Array.Empty<TriBvh>() : CutSolidsAt(cut, f, pl.Pose, pl.Piece(i).PieceId);
            var targets = new List<string>();
            if (kp.Covers is { } covered) targets.Add(covered);
            var spans = kp.Forms.Where(x => x.Kind == KitFormKind.Shell && PieceParts.Region(SidedBase(kp, x)).Region == PeopleVertexKind.Other)
                          .ToDictionary(x => SidedBase(kp, x), x => (x.S0, x.S1));
            targets.AddRange(spans.Keys.Where(b => !targets.Contains(b)));
            foreach (var part in targets)
            {
                var bvh = pl.PieceBvh(i);
                var verts = PieceParts.Region(part).Region != PeopleVertexKind.Other
                    ? pl.RegionVertices(part).ToArray()
                    : Enumerable.Range(0, f.BaseParts.Length).Where(v => f.BaseParts[v] == part && !f.BaseFillet[v] && WithinSpan(f, part, spans[part], v)).ToArray();
                Assert.True(verts.Length > 0, $"{look.Race} {look.Build} {look.Head}: {kp.Id} encloses {part}, which has no vertex");
                // W2c-F3: a covered vertex inside one of the piece's own cut solids is in the opening the cut makes.
                var owed = verts.Where(v => !cuts.Any(c => c.NearBox(pl.BasePoints[v], 0f) && c.Signed(pl.BasePoints[v]).Signed < 0)).ToArray();
                var worst = owed.Length == 0 ? double.PositiveInfinity : double.NegativeInfinity;
                foreach (var v in owed) worst = Math.Max(worst, bvh.Signed(pl.BasePoints[v]).Signed);
                list.Add((kp.Id, part, worst / f.Unit));
            }
        }
        return list;
    }

    /// <summary>
    /// Revision 4, W2c-F3: the cut solids of piece <paramref name="pieceId"/> in world <paramref name="cut"/> (each of its
    /// CUT forms built as a solid piece of its own by NoPokeThroughTests.CutSolids, so it lands exactly where the cut
    /// subtracts: the same raw part, the same rides, the same canonical map), on the figure's race, build and head,
    /// CPU-skinned with <paramref name="pose"/>. Empty for a piece with no cut.
    /// </summary>
    private static TriBvh[] CutSolidsAt(PeopleWorld cut, Figure f, PosedSkin pose, string pieceId)
    {
        var w = NoPokeThroughTests.CutSolids(cut);
        var list = new List<TriBvh>();
        for (var k = 0; w.Kit.Pieces.TryGetValue(NoPokeThroughTests.CutSolidId(pieceId, k), out var cp); k++)
        {
            var mesh = w.Piece(f.Look.Race, f.Look.Build, f.Look.Head, PeopleShipped.Worn(cp), f.Look.Muted).Lod(0);
            var (p, n) = CpuSkin.Apply(mesh, pose.Skin);
            list.Add(new TriBvh(p, n, mesh.IndicesCcw.Concat(mesh.FlameIndicesCcw).ToArray()));
        }
        return list.ToArray();
    }

    /// <summary>A shell's base part on the piece's own side. KitForm.Base keeps the AUTHORED name (both sides of a
    /// ".X" piece share one authored form list), so bracer.light.L's "arm.X" is arm.L. PieceParts.Region knows only
    /// ".R" and ".L", so an unresolved side-free base read as a non-region (race) part and the rows looked for the
    /// vertices of a part named "arm.X", which no body has: Gate 2S's unskipped run aborted on every arm and foot shell
    /// ("encloses arm.X, which has no vertex"). A one-sided piece keeps its base as written.</summary>
    private static string SidedBase(KitPiece kp, KitForm x)
        => kp.Side.Length > 0 ? x.Base.Replace(".X", "." + kp.Side, StringComparison.Ordinal) : x.Base;

    /// <summary>Whether base vertex <paramref name="v"/> of a race loft part projects inside a shell's span on the part's
    /// own spline (sampled at 400 points, bind pose, plan units): its nearest sample lies past the span's start (the first
    /// sample stands for "behind the start" when the span starts at the loft's root, where the part is joined) and before
    /// its end, unless the span runs to the loft's tip, whose cap the shell copies and encloses.</summary>
    private static bool WithinSpan(Figure f, string part, (double S0, double S1) span, int v)
    {
        if (f.Base.Recipe.Parts.FirstOrDefault(x => x.Id == part) is not LoftDef loft) return true;
        var spline = new BodyGeometry.BoneSpline(loft.Ctrl, loft.Frame, loft.Ref);
        var q = f.Base.Lod(f.Lod).Positions[v] / f.Unit;
        var best = 0;
        var bestD = float.MaxValue;
        for (var k = 0; k <= 400; k++)
        {
            var d = spline.PointAt(k / 400f).DistanceSquaredTo(q);
            if (d < bestD) { bestD = d; best = k; }
        }
        var s = best / 400.0;
        return s > span.S0 && (s < span.S1 || span.S1 >= 1.0);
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
    // Shipped kit: G's eye cuts (unskipped), Planoman (KitTuningSkip; LegacyKitSkip where red on the legacy kit) and
    // the races (LegacyKitSkip: the legacy gear on a race, review-2 note 1)
    // ==================================================================================================================

    /// <summary>The head pieces with a cut (spec 11.3 CutPiecesBuild's list less the crop, which covers no eye): the
    /// deep hood's face, the soft cap's and the keeper's cap's brow, the open helm's face.</summary>
    internal static readonly string[] CutHeadPieces = { "hood.deep", "cap.soft", "helm.open", "prop.softcap" };

    /// <summary>
    /// Revision 3, Gate 2S: "the head pieces' cuts open both eyes on all three G heads". Each cut head piece worn alone on
    /// the shipped G (standard build) with each of its three heads leaves at least half of each eye's front-facing
    /// vertices with a clear line forward. Unskipped (see the class summary): the cut sizes reach G through D100 rule 3,
    /// which no tuning task owns.
    /// </summary>
    [Fact]
    public void TheHeadPiecesCutsOpenBothEyesOnGsThreeHeads()
    {
        var w = Shipped;
        var fails = new List<string>();
        foreach (var head in PeopleKit.Heads)
            foreach (var id in CutHeadPieces)
            {
                Assert.True(w.Kit.Pieces[id].Forms.Any(x => x.Kind == KitFormKind.Cut), $"{id} has no cut: the list is stale");
                var (r, l) = EyesClear(w, w.Wear("standard", Array.Empty<Outfit>(), head, new[] { PeopleShipped.Worn(w.Kit.Pieces[id]) }));
                var line = string.Create(CultureInfo.InvariantCulture, $"standard {head,-6} {id,-14} eyes clear R {r:0.00} L {l:0.00}");
                _out.WriteLine(line);
                if (r < 0.5 || l < 0.5) fails.Add(line + "  <- an eye covered");
            }
        Assert.True(fails.Count == 0, $"{fails.Count} cut head pieces cover an eye on G:\n" + string.Join("\n", fails));
    }

    /// <summary>Revision 4: parked under LegacyKitSkip (D162). With the cut exemption (W2c-F3) the 129 rows fall to 36, and
    /// each of them is the EAR on the long and square heads, standing 0.0002-0.0012 plan outside helm.open (the medium
    /// helmet) and helm.great (the heavy one) at every step; on the round head both helms enclose it. W2c gave the ears
    /// room on the round head only. A kit number of the legacy helms, which AR5b's helmets replace with layered assets;
    /// the legacy kit is not re-tuned (F1a's records list the 36 rows).</summary>
    [Fact(Skip = PeopleTestGates.LegacyKitSkip)]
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
            rows[k] = Enclosure(w, looks[k].Look, Shipped).Select(r => (looks[k].Name, r.Piece, r.Part, r.Worst)).ToList());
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

    /// <summary>The worn-prop pieces every role preset can carry (npc-looks.json's presets), the props a race's fit decides
    /// on (spec 3.1.12: replaced or asBuilt).</summary>
    private static IReadOnlyList<string> WornProps(PeopleWorld w)
        => w.Ctx.Npc.Presets.Values.SelectMany(p => p.Props.Values).Where(id => w.Kit.Pieces.ContainsKey(id)).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray();

    /// <summary>
    /// Revision 3 (spec 3.1.8, 3.1.12, T40): on every race but Planoman, every build and head, every family its fit
    /// admits whose pieces carry a cover or a shell on a race part (at step 1 or 4), every step and variant, and each
    /// worn prop alone (its fit's replacement worn in its place): every cover encloses its part and every race-part
    /// shell its part (the Arval's cranium-following helmets enclose the teardrop).
    /// </summary>
    // Revision 4 (review-2 note 1, F1a): LegacyKitSkip, not RaceTuningSkip. This case dresses a race in the LEGACY gear,
    // which LC1 (the races' body numbers, its one RaceTuningSkip edit) cannot make green and AR6 replaces with the layered
    // kit fitted by rules (AR6v-AR6s, AR6c); so it waits on the legacy kit's retirement (AR8), never on LC1.
    [Fact(Skip = PeopleTestGates.LegacyKitSkip)]
    public void EveryRaceCoverAndCraniumHelmetEncloses()
    {
        var shipped = Shipped;
        var races = shipped.Races.Where(r => r != KitCatalog.Planoman).ToArray();
        Assert.True(races.Length > 0, "the shipped kit holds no race but Planoman (S7b writes the four)");
        var fails = new List<string>();
        foreach (var race in races)
            fails.AddRange(RaceEnclosures(shipped, race, all: true));
        Assert.True(fails.Count == 0, $"{fails.Count} race covers or cranium shells do not enclose their part:\n" + string.Join("\n", fails));
    }

    /// <summary>The enclosure rows of one race (every build and head when <paramref name="all"/>, else the standard
    /// build's first head); returns the failures and prints every row.</summary>
    private List<string> RaceEnclosures(PeopleWorld cut, string race, bool all)
    {
        var uncut = UncutOf(cut);
        var kit = uncut.Kit;
        bool Encloses(IEnumerable<string> ids) => ids.Any(id => kit.Pieces[id].Covers is not null
            || kit.Pieces[id].Forms.Any(x => x.Kind == KitFormKind.Shell && PieceParts.Region(SidedBase(kit.Pieces[id], x)).Region == PeopleVertexKind.Other));
        var looks = new List<(string Name, LookRecipe Look)>();
        var builds = all ? RaceTree.BuildsOf(kit, race).Keys.ToArray() : new[] { "standard" };
        var heads = all ? RaceTree.HeadsOf(kit, race).ToArray() : new[] { RaceTree.HeadsOf(kit, race)[0] };
        foreach (var build in builds)
            foreach (var head in heads)
            {
                foreach (var o in uncut.EveryFamilyAlone(race))
                {
                    var (f, v) = uncut.Drawn(race, o);
                    if (!Encloses(kit.PiecesFor(f, o.Step, v))) continue;
                    looks.Add(($"{race} {build} {head} {o.Slot}.{o.Family} s{o.Step} v{o.Variant}", uncut.WearRace(race, build, new[] { o }, head)));
                }
                foreach (var prop in WornProps(uncut))
                    looks.Add(($"{race} {build} {head} {prop}", uncut.WearRace(race, build, Array.Empty<Outfit>(), head, extra: new[] { PeopleShipped.Worn(kit.Pieces[prop]) })));
            }
        var rows = new List<(string, string, string, double)>[looks.Count];
        Parallel.For(0, looks.Count, new ParallelOptions { MaxDegreeOfParallelism = 4 }, k =>
            rows[k] = Enclosure(uncut, looks[k].Look, cut).Select(r => (looks[k].Name, r.Piece, r.Part, r.Worst)).ToList());
        var fails = new List<string>();
        foreach (var (name, piece, part, worst) in rows.SelectMany(r => r))
        {
            var line = string.Create(CultureInfo.InvariantCulture, $"{name,-48} {piece,-22} encloses {part,-8} worst {worst:+0.0000;-0.0000} plan");
            _out.WriteLine(line);
            if (!(worst < 0)) fails.Add(line + "  <- a vertex of the part outside");
        }
        return fails;
    }

    /// <summary>Revision 3 (T40): on every race but Planoman, every build and head, the caps and open helms it may wear
    /// (after its map) and the worn hats, each alone, leave both of its eyes clear.</summary>
    // Revision 4 (review-2 note 1, F1a): LegacyKitSkip, not RaceTuningSkip. This case dresses a race in the LEGACY gear,
    // which LC1 (the races' body numbers, its one RaceTuningSkip edit) cannot make green and AR6 replaces with the layered
    // kit fitted by rules (AR6v-AR6s, AR6c); so it waits on the legacy kit's retirement (AR8), never on LC1.
    [Fact(Skip = PeopleTestGates.LegacyKitSkip)]
    public void EveryRaceCapAndOpenHelmLeavesTheEyes()
    {
        var w = Shipped;
        var races = w.Races.Where(r => r != KitCatalog.Planoman).ToArray();
        Assert.True(races.Length > 0, "the shipped kit holds no race but Planoman (S7b writes the four)");
        var fails = new List<string>();
        foreach (var race in races)
            foreach (var build in RaceTree.BuildsOf(w.Kit, race).Keys)
                foreach (var head in RaceTree.HeadsOf(w.Kit, race))
                {
                    var looks = w.EveryFamilyAlone(race).Where(o => o.Slot == "helmet")
                        .Where(o => { var (f, v) = w.Drawn(race, o); return w.Kit.PiecesFor(f, 1, -1).Any(id => w.Kit.Pieces[id].Group is "cap" || id == "helm.open"); })
                        .Select(o => ($"{o.Family} s{o.Step} v{o.Variant}", w.WearRace(race, build, new[] { o }, head))).ToList();
                    foreach (var prop in new[] { "prop.softcap", "prop.strawhat" })
                        looks.Add((prop, w.WearRace(race, build, Array.Empty<Outfit>(), head, extra: new[] { PeopleShipped.Worn(w.Kit.Pieces[prop]) })));
                    foreach (var (name, look) in looks)
                    {
                        var (r, l) = EyesClear(w, look);
                        var line = string.Create(CultureInfo.InvariantCulture, $"{race} {build} {head} {name,-24} eyes clear R {r:0.00} L {l:0.00}");
                        _out.WriteLine(line);
                        if (r < 0.5 || l < 0.5) fails.Add(line + "  <- an eye covered");
                    }
                }
        Assert.True(fails.Count == 0, $"{fails.Count} race caps or open helms cover an eye:\n" + string.Join("\n", fails));
    }

    /// <summary>Revision 3 (T40): on every race but Planoman, every family its fit admits worn alone (standard build,
    /// first head): no rigid piece is buried in the shells under it.</summary>
    // Revision 4 (review-2 note 1, F1a): LegacyKitSkip, not RaceTuningSkip. This case dresses a race in the LEGACY gear,
    // which LC1 (the races' body numbers, its one RaceTuningSkip edit) cannot make green and AR6 replaces with the layered
    // kit fitted by rules (AR6v-AR6s, AR6c); so it waits on the legacy kit's retirement (AR8), never on LC1.
    [Fact(Skip = PeopleTestGates.LegacyKitSkip)]
    public void NoRaceRigidPartIsBuried()
    {
        var w = Shipped;
        var races = w.Races.Where(r => r != KitCatalog.Planoman).ToArray();
        Assert.True(races.Length > 0, "the shipped kit holds no race but Planoman (S7b writes the four)");
        var looks = races.SelectMany(race => w.EveryFamilyAlone(race)
            .Select(o => ($"{race} {o.Slot}.{o.Family} s{o.Step} v{o.Variant}", w.WearRace(race, "standard", new[] { o })))).ToArray();
        var rows = new List<(string, string, string, double)>[looks.Length];
        Parallel.For(0, looks.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, k =>
            rows[k] = Burial(w, looks[k].Item2).Select(r => (looks[k].Item1, r.Piece, r.Under, r.Outside)).ToList());
        var fails = new List<string>();
        foreach (var (name, piece, under, outside) in rows.SelectMany(r => r).Where(r => r.Item4 < 0.75))
        {
            var line = string.Create(CultureInfo.InvariantCulture, $"{name,-36} {piece,-22} over {under,-20} {outside:P0} outside");
            _out.WriteLine(line);
            if (outside < 0.5) fails.Add(line + "  <- buried");
        }
        Assert.True(fails.Count == 0, $"{fails.Count} race rigid pieces buried:\n" + string.Join("\n", fails));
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
    /// a knot on the head anchor, 0.02 above the skull, stands out.
    ///
    /// Revision 3 (S8a, S7a's report): revision 0 authored these numbers on revision 2's head (radii 0.090, 0.098,
    /// 0.084: the helm's half extents R + (0.018, 0.022, 0.018) = (0.108, 0.120, 0.102), the knot 0.088 up), and typed
    /// as they were they no longer sink the knot into G's smaller head. Its ERROR is the joint, not the numbers, so the
    /// numbers are carried to the drawn head by D100 rule 3's anchor ratio (the round head's radii over the canonical
    /// head's, read from the kit; 1 without a canon block) and placed at the joint, as revision 0 placed them: the fixture
    /// then shows revision 0's mistake on whichever head the kit draws. The twin is unchanged (the builder maps its
    /// anchored "R + 0.020" itself).</summary>
    [Fact]
    public void RevisionZerosHeadOffsetsFail()
    {
        var shippedKit = Shipped.Kit;
        var g = new RaceBody(RaceTree.Compose(shippedKit, KitCatalog.Planoman, "standard", "round")).Radii("head");
        var canon = shippedKit.Canon is { } c ? c.Radii["head"] : g;
        double kx = g.X / canon.X, ky = g.Y / canon.Y, kz = g.Z / canon.Z;
        string N(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);
        var w = PeopleWorld.Fixture("revision 0 head offsets", j =>
        {
            PeopleWorld.AddPiece(j, $$"""{ "id": "test.helm0", "slot": "HEAD", "layer": 4, "surface": "body", "group": "helm", "covers": "head", "parts": [ { "kind": "slab", "place": { "joint": "head.0", "off": [{{N(0.006 * kx)}}, {{N(-0.004 * ky)}}, 0] }, "half": [{{N(0.108 * kx)}}, {{N(0.120 * ky)}}, {{N(0.102 * kz)}}], "bevel": 0.03, "taper": 0.04 } ] }""");
            PeopleWorld.AddPiece(j, $$"""{ "id": "test.knot0", "slot": "HEAD", "layer": 0, "surface": "hair", "group": "hair.top", "parts": [ { "kind": "blob", "place": { "joint": "head.0", "off": [{{N(-0.05 * kx)}}, {{N(0.088 * ky)}}, 0] }, "radii": [0.032, 0.032, 0.032] } ] }""");
            PeopleWorld.AddPiece(j, """{ "id": "test.knot", "slot": "HEAD", "layer": 0, "surface": "hair", "group": "hair.top", "parts": [ { "kind": "blob", "place": { "anchor": "head", "off": [-0.05, "R.y+0.020", 0] }, "radii": [0.032, 0.032, 0.032] } ] }""");
        });
        _out.WriteLine(string.Create(CultureInfo.InvariantCulture, $"anchor ratio (G round over canonical): {kx:0.0000} {ky:0.0000} {kz:0.0000}"));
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

    /// <summary>
    /// Revision 4, W2c-F3's fixture (F1a): the soft cap (a head shell with a brow cut, a slab under the crown) worn alone
    /// on the shipped G, slim build, round head, where W2c measured the jaw +0.0098 outside the uncut shell. Read with its
    /// own cut (the rule), every covered vertex it owes is inside: green. Read as W2d did, every covered vertex against
    /// the uncut piece: red (the jaw, which the brow cut leaves open). And the same cap with its cut moved half a tile to
    /// the side, where it opens nothing of the head: red again, so a vertex is excused only by the solid of a cut that
    /// actually opens the piece there, never by the piece merely having a cut.
    /// </summary>
    [Fact]
    public void ACoveredVertexInsideItsPiecesOwnCutIsNotOwed()
    {
        static double Worst(PeopleWorld cut, bool withCuts)
        {
            var look = cut.Wear("slim", Array.Empty<Outfit>(), "round", new[] { PeopleShipped.Worn(cut.Kit.Pieces["cap.soft"]) });
            return Enclosure(UncutOf(cut), look, withCuts ? cut : null).Single(r => r.Piece == "cap.soft").Worst;
        }
        var shipped = Shipped;
        var rule = Worst(shipped, withCuts: true);
        var old = Worst(shipped, withCuts: false);
        var aside = PeopleWorld.Fixture("cap.soft cut moved aside", j =>
            PeopleWorld.PieceJson(j, "cap.soft")["parts"]![1]!["place"]!["off"] = new JsonArray(0.5, -0.075, 0));
        var moved = Worst(aside, withCuts: true);
        _out.WriteLine(string.Create(CultureInfo.InvariantCulture, $"cap.soft slim round: outside its cut {rule:+0.0000;-0.0000}, every vertex {old:+0.0000;-0.0000}, cut moved aside {moved:+0.0000;-0.0000} plan"));
        Assert.True(rule < 0, $"the soft cap leaves a vertex it owes outside ({rule:0.0000})");
        Assert.True(old > 0, $"read as W2d did the soft cap encloses the head ({old:0.0000}): the fixture no longer shows W2c-F3");
        Assert.True(moved > 0, $"a cut that opens nothing of the head still excused a vertex ({moved:0.0000})");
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

    /// <summary>
    /// Revision 3 (T30's race half, T40: "a cranium-following Arval helmet encloses the cranium"), on S1a's toy race,
    /// whose medium helmet draws as its race-only family helmet.toy.band (fit.family) and whose step 1, toy.band.cranium,
    /// is a shell on the toy's ctrl-loft cranium (SH base=cranium, t 0.014): it encloses every vertex the mesher gives the
    /// cranium over its span, outside its fillet into the head, on both toy heads; the same shell at t = -0.012 (inside the
    /// cranium) does not. (The fillet is the smooth union's blend, where the body bulges up to k/4 past the loft: S4 found
    /// this shell only 0.0007 tiles inside there, the Arval helmets' root W2e will look at, S4's records.)
    /// </summary>
    [Fact]
    public void ACraniumHelmetEnclosesTheCranium()
    {
        var helmet = new[] { new Outfit("helmet", "medium", 1) };
        double Worst(PeopleWorld w, string head)
        {
            var look = w.WearRace("toy", "standard", helmet, head);
            Assert.Contains(look.Pieces, p => p.PieceId == "toy.band.cranium");
            var row = Enclosure(UncutOf(w), look, w).Single(r => r.Piece == "toy.band.cranium");
            Assert.Equal("cranium", row.Part);
            _out.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{w.Name} {head}: toy.band.cranium over the cranium, worst {row.Worst:+0.0000;-0.0000} plan"));
            return row.Worst;
        }
        var toy = PeopleWorld.Toy.Value;
        foreach (var head in RaceTree.HeadsOf(toy.Kit, "toy"))
            Assert.True(Worst(toy, head) < 0, $"the toy's cranium helmet leaves a cranium vertex outside on the {head} head");
        var inner = PeopleWorld.ToyFixture("toy cranium shell 0.012 inside", j =>
            PeopleWorld.PieceJson(j, "toy.band.cranium")["parts"]![0]!["t"] = -0.012);
        Assert.True(Worst(inner, RaceTree.HeadsOf(inner.Kit, "toy")[0]) > 0, "a shell 0.012 inside the cranium enclosed it");
    }
}
