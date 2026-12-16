using System.Globalization;
using System.Text;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

// ROW W1 (second-pass PLAN review4, "ConformalLayer in production"): the done-when, as TEXT GATES (PLAN_DELTA section 2).
// Every threshold below was fixed before anything was measured (checkpoints/people/S2.W1/PROGRESS.md, "DESIGN" and
// "NEXT"), restated from the spike's (S2.P1-1) where the row says "the spike's gates":
//   (1) no inner surface (the base body, an inner conformal layer) held at least PokeDeep inside an outer conformal layer's
//       coverage stands out through that layer's drawn surface by more than PokeMax: count 0, per people, per level (read
//       by (1r) below; the nearest-triangle count printed as (1) is reported);
//   (2) on every base vertex two routed layers cover, outer t minus inner t is at least layering.deltaMin and the outer's
//       stack-beneath counts the inner layer (coverage and formula agree): 0 thin, 0 disagreeing; and a mutation (the
//       innermost routed layer dropped from the stack the others stand on) turns it red;
//   (7) every people's fit compiles to a non-empty keep-out cell set, and a target that names nothing is a notice (read on
//       the spike's seed rows when W1_SEED_FITS names their folder, review2 N-S2-8; the shipped rows' emptiness is D0's);
//   the points review2 N-S2-8 routes to W10 (RoutedToW10) stay on the full verdict line; W1's own verdict sets them apart;
//   AR3-5: on Planoman and Nerrus the heavy gauntlets, bracers, elbow cops and toe cops mesh at LOD2;
//   1 and 8 threads give equal bytes; a look with no layered piece comes back as the same object (the Legacy bytes).
//   (1s) gate (1) again on the SPIKE's reading (review rv-S2.W1): an inner vertex's coverage is its nearest base vertex's
//       ConformalLayer.Eval(...).C (host- and companion-aware), measured against the outer surface's FACE triangles only
//       (rim walls left out); the same thresholds; REPORTED, not gating since W1-fix attempt 4 (see (1r));
//   (1k) the coverage mask agrees with the drawn surface: no base vertex in sight of a masked triangle stands out through the
//       outer's face by more than PokeMax, or has no face within its t plus HoleMargin (count 0); a mutation (every triangle
//       masked) turns it red;
//   (1h) holes (W1-fix, fixed before measuring): every base vertex in sight that a layer holds PokeDeep in has a face of
//       that layer within its t plus HoleMargin (count 0); mutation red;
//   (1r) GATE (1) OF RECORD, the RAY reading (W1-fix): an inner point held PokeDeep in (read AT the point's own base point,
//       exactly; the base body only where in sight) pokes when a ray along its normal meets no outer face within the
//       outer's t plus 0.01 and it stands off the nearest face by more than PokeMax; the nearest-triangle readings (1) and
//       (1s) are kept and reported, and cannot tell the outer's interior fold at a concave crease from its visible face,
//       nor (held on the nearest base vertex) a point beyond the outer's edge from one inside it (the W1-fix dumps);
//   (P)  the pose check (W1-fix, fixed before measuring): on the clearance hard poses, in the elbow and hip bands, (Pa) gate
//       (1s) on the skinned positions and (Pb) no drawn face vertex farther from the posed body than at rest + SeparationMax.
// "In sight" ((1h), (1k), (P)) leaves out a base vertex the composed body hides (inside another mesher part's bare surface); an inner
// layer is read at the vertices its drawn triangles use: a hidden or undrawn point is no surface that can poke.
// The heavy measuring facts run only with W1_GATES set (their output folder; W1_RACES limits the peoples), because they
// mesh five peoples at five levels (the spike's took 11.7 min); the fast facts run in every suite.
public class ConformalLayerTests
{
    private readonly ITestOutputHelper _out;
    public ConformalLayerTests(ITestOutputHelper o) => _out = o;

    // ---- the thresholds (fixed before measuring; the spike's values for gates 1 and 2) --------------------------------
    private const double PokeMax = 0.0005, PokeDeep = 0.012;

    private static readonly string[] AllRaces = ["planoman", "arval", "nerrus", "solteria", "versyn"];

    private static string F(double v) => v.ToString("0.0000", CultureInfo.InvariantCulture);

    // =================================================================================================================
    // Fast facts
    // =================================================================================================================

    /// <summary>The game's bytes at Legacy: a look with no layered piece (every look while GearPath is Legacy) comes back as
    /// the very list it was given, so not one byte of it can move.</summary>
    [Fact]
    public void ALookWithNoLayeredPieceComesBackAsTheSameObject()
    {
        var s = Setup.Create(new ParallelOptions { MaxDegreeOfParallelism = 4 });
        var look = PlayerLook.For(new EquipmentManager(), new PlayerLookState(null, KitCatalog.Planoman), PeopleShipped.Context.Value);
        Assert.Null(look.Layered);
        var bm = s.Asm.MeshBase(s.Kit, look.Race, look.Build, look.Head, [0]);
        var meshes = new List<PieceMesh>();
        var notices = new List<string>();
        Assert.Same(meshes, s.Asm.Conformal(look, bm, meshes, s.Kit, s.Layers, notices));
        Assert.Empty(notices);
    }

    /// <summary>
    /// The coverage mask (row W1, AR2b-3's W1 half): under the toy heavy hauberk on Planoman, at LOD0 and LOD-H, the base
    /// body's masked triangle count is printed and is above 0 and below the whole; its key is the conformal piece's own
    /// (never the formed level hash); and a MUTATION (the hauberk's coverage emptied) masks nothing, so the count fact
    /// would turn red.
    /// </summary>
    [Fact]
    public void TheCoverageMaskHidesTheBodyUnderTheHauberk()
    {
        var s = Setup.Create(new ParallelOptions { MaxDegreeOfParallelism = 4 });
        var look = s.Look(KitCatalog.Planoman, ChestAndLegs);
        var bm = s.Asm.MeshBase(s.Kit, look.Race, look.Build, look.Head, [0]);
        var h = LevelVariant.For(GearGrammar.DetailLevel.LodH, s.Details.Levels);
        s.Asm.MeshLevel(bm, "h", s.Kit.BaseRecipe(look.Race, look.Build, look.Head, h));
        var notices = new List<string>();
        var meshes = LayeredMeshing.MeshesOf(look, s.Asm, s.Builder, s.Kit, s.Layers, s.Details, h, notices, out _);
        var hauberk = s.Asm.Conformal(look, bm, meshes, s.Kit, s.Layers, notices)
                           .Where(m => m.Layered?.Conformal is { } c && c.Asset.PieceId.Contains("hauberk", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(hauberk);
        foreach (var li in new[] { 0, 3 })
        {
            var tris = bm.LevelArrays(li).IndicesCcw.Length / 3;
            int Count(Func<PieceMesh, ulong[]> mask)
            {
                var any = new bool[tris];
                foreach (var m in hauberk)
                {
                    var bits = mask(m);
                    for (var t = 0; t < tris && (t >> 6) < bits.Length; t++)
                        if ((bits[t >> 6] & (1UL << (t & 63))) != 0) any[t] = true;
                }
                return any.Count(x => x);
            }
            var n = Count(m => s.Asm.MaskAt(m, bm, li));
            var mutated = Count(m => s.Asm.CutCoverageMask(m, m.Layered!.Conformal! with { Cover = new ConformalCover([]) }, bm, li));
            _out.WriteLine($"L{PeopleMesh.LevelLetters[li]}: {n}/{tris} base triangles masked under the hauberk; mutation (coverage emptied): {mutated}");
            Assert.InRange(n, 1, tris - 1);
            Assert.Equal(0, mutated);
            foreach (var m in hauberk)
                Assert.True(bm.Masks.ContainsKey(PieceBuilder.MaskKey(m.Layered!.ConformalKey, li, LookAssembler.ConformalMaskBase + LookAssembler.ConformalVersion)),
                            "the coverage mask is not filed under the conformal piece's own key");
        }
    }

    /// <summary>1 and 8 threads give equal bytes (T18's rule) on the toy heavy chest and leggings, Planoman, LOD0 and LOD1.</summary>
    [Fact]
    public void OneAndEightThreadsGiveEqualBytes()
    {
        string Bytes(int threads, ConformalOptions? options = null)
        {
            var s = Setup.Create(new ParallelOptions { MaxDegreeOfParallelism = threads });
            var look = s.Look(KitCatalog.Planoman, ChestAndLegs);
            var bm = s.Asm.MeshBase(s.Kit, look.Race, look.Build, look.Head, [0, 1]);
            var notices = new List<string>();
            var meshes = LayeredMeshing.MeshesOf(look, s.Asm, s.Builder, s.Kit, s.Layers, s.Details, null, notices, out _);
            var c = s.Asm.Conformal(look, bm, meshes, s.Kit, s.Layers, notices, options);
            var sb = new StringBuilder();
            foreach (var m in c.Where(m => m.Layered?.Conformal is not null))
                for (var li = 0; li <= 1; li++)
                {
                    var a = m.LevelArrays(li);
                    sb.Append(m.Piece.PieceId).Append('|').Append(li).Append('|').Append(a.Positions.Length).Append('|')
                      .Append(LookHash.Fnv1a64(string.Join(",", a.Positions.Select(p => $"{p.X:R};{p.Y:R};{p.Z:R}"))).ToString("x16", CultureInfo.InvariantCulture)).Append('|')
                      .Append(LookHash.Fnv1a64(string.Join(",", a.IndicesCcw))).Append('|')
                      .Append(LookHash.Fnv1a64(string.Join(",", a.Weights.Select(w => w.ToString("R", CultureInfo.InvariantCulture))))).Append('\n');
                }
            return sb.ToString();
        }
        var one = Bytes(1);
        var eight = Bytes(8);
        _out.WriteLine(one);
        Assert.False(string.IsNullOrEmpty(one), "the toy heavy look routed no conformal piece");
        Assert.Equal(one, eight);
        // The mutation: one subdivision level fewer is a different surface, so the digest must see it (the fact can fail).
        Assert.NotEqual(one, Bytes(8, new ConformalOptions { Subdivide = 1 }));
    }

    /// <summary>
    /// The disk cache round-trips a conformal piece mesh equal: every conformal piece of the toy heavy figure (Planoman,
    /// LOD0-LOD2) is written under its own <see cref="LayeredPieceInfo.ConformalKey"/> and read back, and every array and
    /// byte is equal; the key is never the formed piece's recipe hash, which the conformal piece shares. Its LOD-H level
    /// goes through the ONE-LEVEL entry (PeopleCacheEntry.OfLevel) with its topology, and comes back equal too. The
    /// mutation: two different pieces' digests differ, so the comparison can fail. A loaded entry carries arrays only (no
    /// ConformalSource), so a caller that loads a conformal piece must take its Layered info from Conformal (request W1-1):
    /// a piece without it would mask by the layered rule, not by coverage.
    /// </summary>
    [Fact]
    public void TheDiskCacheRoundTripsAConformalPieceEqual()
    {
        var s = Setup.Create(new ParallelOptions { MaxDegreeOfParallelism = 4 });
        var look = s.Look(KitCatalog.Planoman, ChestAndLegs);
        var bm = s.Asm.MeshBase(s.Kit, look.Race, look.Build, look.Head);
        var lh = LevelVariant.For(GearGrammar.DetailLevel.LodH, s.Details.Levels);
        s.Asm.MeshLevel(bm, "h", s.Kit.BaseRecipe(look.Race, look.Build, look.Head, lh));
        var notices = new List<string>();
        var meshes = LayeredMeshing.MeshesOf(look, s.Asm, s.Builder, s.Kit, s.Layers, s.Details, lh, notices, out _);
        var conformal = s.Asm.Conformal(look, bm, meshes, s.Kit, s.Layers, notices).Where(m => m.Layered?.Conformal is not null).ToList();
        Assert.NotEmpty(conformal);
        Assert.True(conformal.Count >= 2, "the mutation needs two conformal pieces");
        Assert.NotEqual(Digest(conformal[0].LevelArrays(0)), Digest(conformal[1].LevelArrays(0)));
        var dir = Path.Combine(AppContext.BaseDirectory, "w1-cache-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var disk = new PeopleDiskCache(dir, 0x5157_0001UL, PeopleShipped.Catalog.Value.KitVersion);
            foreach (var m in conformal)
            {
                var key = m.Layered!.ConformalKey;
                Assert.NotEqual(0UL, key);
                Assert.NotEqual(m.Recipe.Hash, key);
                var entry = PeopleCacheEntry.Of(m);
                var note = disk.Store(key, entry);
                Assert.StartsWith("cache=new", note);
                var back = disk.TryLoad(key, out var warning);
                Assert.Null(warning);
                Assert.NotNull(back);
                for (var l = 0; l < 3; l++)
                {
                    Assert.Equal(Digest(entry.Lods[l]), Digest(back!.Lods[l]));
                    Assert.Equal(entry.Kinds[l], back.Kinds[l]);
                    Assert.Equal(entry.Bands[l], back.Bands[l]);
                }
                // LOD-H: the one-level entry, under the piece key and the level letter.
                var t = m.TopologyOf("h");
                Assert.NotNull(t);
                var hEntry = PeopleCacheEntry.OfLevel(m.LevelArrays(3), m.LevelKinds(3), m.LevelBands(3), m.LevelEpsilon(3), [],
                                                      new PeopleCachedTopology(t!.VertexPart, t.VertexSecond, t.D1, t.D2, t.MassVertexCount, t.CellPlan));
                var hKey = LookHash.Fnv1a64(key.ToString("x16", CultureInfo.InvariantCulture) + "|h");
                Assert.StartsWith("cache=new", disk.Store(hKey, hEntry));
                var hBack = disk.TryLoad(hKey, out var hWarning);
                Assert.Null(hWarning);
                Assert.NotNull(hBack);
                Assert.Equal(Digest(hEntry.Lods[0]), Digest(hBack!.Lods[0]));
                Assert.Equal(hEntry.Kinds[0], hBack.Kinds[0]);
                Assert.Equal(hEntry.Bands[0], hBack.Bands[0]);
                Assert.Equal(t.VertexPart, hBack.Topology[0]!.VertexPart);
                Assert.Equal(t.MassVertexCount, hBack.Topology[0]!.MassVertexCount);
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }

        static string Digest(BodyArrays a)
        {
            var inv = CultureInfo.InvariantCulture;
            return string.Join("|",
                LookHash.Fnv1a64(string.Join(",", a.Positions.Select(p => $"{p.X:R};{p.Y:R};{p.Z:R}"))).ToString("x16", inv),
                LookHash.Fnv1a64(string.Join(",", a.Normals.Select(p => $"{p.X:R};{p.Y:R};{p.Z:R}"))).ToString("x16", inv),
                LookHash.Fnv1a64(string.Join(",", a.Colors.Select(c => $"{c.R:R};{c.G:R};{c.B:R};{c.A:R}"))).ToString("x16", inv),
                LookHash.Fnv1a64(Convert.ToHexString(a.Custom0) + Convert.ToHexString(a.Custom1)).ToString("x16", inv),
                LookHash.Fnv1a64(string.Join(",", a.Bones) + "/" + string.Join(",", a.Weights.Select(w => w.ToString("R", inv)))).ToString("x16", inv),
                LookHash.Fnv1a64(string.Join(",", a.IndicesCcw) + "/" + string.Join(",", a.FlameIndicesCcw)).ToString("x16", inv));
        }
    }

    // =================================================================================================================
    // The measuring facts (W1_GATES)
    // =================================================================================================================

    private static readonly (string Slot, string Weight)[] ChestAndLegs = [("chestplate", "heavy"), ("leggings", "heavy")];
    private static readonly (string Slot, string Weight)[] HeavyLimbs = [("chestplate", "heavy"), ("gauntlets", "heavy"), ("boots", "heavy"), ("leggings", "heavy")];

    /// <summary>Gates (1) and (2) on every people at LOD0, LOD1, LOD2, LOD-H and LOD-V; (7) on every fit.</summary>
    [Fact]
    public void Gates()
    {
        var outDir = System.Environment.GetEnvironmentVariable("W1_GATES");
        if (string.IsNullOrEmpty(outDir)) return;
        Directory.CreateDirectory(outDir);
        var races = (System.Environment.GetEnvironmentVariable("W1_RACES") ?? string.Join(",", AllRaces)).Split(',');
        var s = Setup.Create(new ParallelOptions { MaxDegreeOfParallelism = 8 });
        var log = new StringBuilder();
        var red = new List<string>();
        // Gate (1) OF RECORD is the ray reading (1r), held at the point itself. The nearest-triangle readings (1) and (1s, the
        // spike's) are printed and listed below the verdict, never gating: the W1-fix dumps (gates2-15) showed both pair an
        // inner point with an interior fold flap of the outer at a concave crease, or read "held" on a base vertex up to
        // 0.03 away from the point, so their counts are not surfaces standing out (spec erratum in RESULT.md; thresholds
        // unchanged: 0 pokes > PokeMax where held >= PokeDeep).
        var reported = new List<string>();
        var routed = new List<string>();
        log.Append(KeepOutRow(s, red, routed));
        foreach (var race in races)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var b = s.BuildAll(race, ChestAndLegs);
            log.Append($"\n==== {race}: layers ").Append(string.Join(", ", b.Look.Layered!.Layers.Select(l => $"{l.PieceId}[{l.Kind},o{l.Ord}p{l.Ply}]")))
               .Append($"; built in {sw.Elapsed.TotalSeconds:0.0} s; notices {b.Notices.Count}\n");
            foreach (var n in b.Notices.Where(n => n.StartsWith("[conformal]", StringComparison.Ordinal)).Distinct().Take(30)) log.Append("  ").Append(n).Append('\n');
            foreach (var li in b.Levels)
            {
                var L = PeopleMesh.LevelLetters[li];
                var cb = BaseAt(s, b, li);
                var (pokes, lines) = Gate1(b, li);
                log.Append(lines);
                if (pokes > 0) reported.Add($"(1) {race} L{L}: {pokes} pokes");
                var (spokes, rpokes, slines) = Gate1Spike(b, cb, li);
                log.Append(slines);
                if (spokes > 0) reported.Add($"(1s) {race} L{L}: {spokes} pokes on the spike's reading");
                if (rpokes > 0) red.Add($"(1r) {race} L{L}: {rpokes} pokes on the ray reading");
                var (proud, kmut, klines) = MaskAgreement(s, b, li, cb);
                log.Append(klines);
                if (proud > 0) red.Add($"(1k) {race} L{L}: {proud} masked base corners proud or unheld");
                if (kmut == 0) red.Add($"(1km) {race} L{L}: the mask mutation was not caught");
                var (holes, hmut, hlines) = Holes(b, cb, li);
                log.Append(hlines);
                if (holes > 0) red.Add($"(1h) {race} L{L}: {holes} visible held base vertices with no face over them");
                if (hmut == 0) red.Add($"(1hm) {race} L{L}: the hole mutation was not caught");
                var (thin, disagree, mut, l2) = Gate2(s, b, li, cb);
                log.Append(l2);
                if (thin + disagree > 0) red.Add($"(2) {race} L{PeopleMesh.LevelLetters[li]}: thin {thin} disagree {disagree}");
                if (mut == 0) red.Add($"(2m) {race} L{PeopleMesh.LevelLetters[li]}: the mutation was not caught");
                if (li is 0 or 3 && System.Environment.GetEnvironmentVariable("W1_POSES") != "0")
                {
                    var (ppoke, psep, plines) = Posed(b, cb, li);
                    log.Append(plines);
                    if (ppoke > 0) red.Add($"(Pa) {race} L{L}: {ppoke} posed pokes at the elbow or hip");
                    if (psep > 0) red.Add($"(Pb) {race} L{L}: {psep} posed separations at the elbow or hip");
                }
            }
            File.WriteAllText(Path.Combine(outDir, "gates.log"), log.ToString());
        }
        // The full verdict is printed first and UNCHANGED: every gate-1 point W10 is to clear stays on it, by its count.
        log.Append("\n==== verdict: ").Append(red.Count == 0 ? "GREEN" : "RED").Append('\n');
        foreach (var r in red) log.Append("  ").Append(r).Append('\n');
        // Then W1's own verdict (review2 N-S2-8): a red line is ROUTED only when its check, people and level are in the fixed
        // table below and its count is at most the routed count. A new place, or more points in a routed place, stays red, so a
        // regression cannot hide behind a routing.
        var own = new List<string>();
        foreach (var r in red)
        {
            var m = System.Text.RegularExpressions.Regex.Match(r, @"^\((\w+)\) (\w+) L(\w): (\d+) ");
            var key = m.Success ? $"{m.Groups[1].Value} {m.Groups[2].Value} L{m.Groups[3].Value}" : "";
            if (m.Success && RoutedToW10.TryGetValue(key, out var cap) && int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture) <= cap)
                routed.Add($"{r} (routed to W10, N-S2-8; routed count {cap})");
            else own.Add(r);
        }
        log.Append("==== routed (N-S2-8): reported with their numbers, owned by the rows named\n");
        foreach (var r in routed) log.Append("  ").Append(r).Append('\n');
        log.Append("==== W1's verdict, the routed lines apart: ").Append(own.Count == 0 ? "GREEN" : "RED").Append('\n');
        foreach (var r in own) log.Append("  ").Append(r).Append('\n');
        if (reported.Count > 0) log.Append("==== reported, not gating (the nearest-triangle readings of gate 1)\n");
        foreach (var r in reported) log.Append("  ").Append(r).Append('\n');
        File.WriteAllText(Path.Combine(outDir, "gates.log"), log.ToString());
        _out.WriteLine(log.ToString());
        Assert.True(own.Count == 0, string.Join("; ", own));
    }

    /// <summary>The residual points review2 N-S2-8 routes to W10 (request W1-4: the concave creases), exactly as measured in
    /// gates23 and named in the note: key "check people Llevel", value the routed count. W10's done-when clears exactly these;
    /// the table is a record of the routing, never a threshold, so it only ever shrinks.</summary>
    private static readonly Dictionary<string, int> RoutedToW10 = new(StringComparer.Ordinal)
    {
        ["1r planoman L1"] = 3,  // the arm root, a concave crease (the arming under the hauberk at arm s 0.0-0.1)
        ["1r arval L1"] = 1,
        ["1r arval L2"] = 2,
        ["1r nerrus L2"] = 2,
        ["1r versyn L2"] = 2,
        ["1k arval Lv"] = 2,     // the groin, a concave crease (the same chausses vertices as the old (1r) Lv points)
        ["1r solteria Lh"] = 1,  // Solteria's hip (the chausses under the cuisse at leg s 0.1)
        ["Pa solteria Lh"] = 5,
    };

    /// <summary>Request AR3-5: on Planoman and Nerrus every heavy gauntlet, bracer, elbow cop and toe cop piece meshes at LOD2.</summary>
    [Fact]
    public void TheHeavyLimbPiecesDrawAtLod2()
    {
        var outDir = System.Environment.GetEnvironmentVariable("W1_GATES");
        if (string.IsNullOrEmpty(outDir)) return;
        Directory.CreateDirectory(outDir);
        var s = Setup.Create(new ParallelOptions { MaxDegreeOfParallelism = 8 });
        var log = new StringBuilder("==== AR3-5: heavy limb pieces at LOD2\n");
        var red = new List<string>();
        foreach (var race in new[] { KitCatalog.Planoman, "nerrus" })
        {
            var look = s.Look(race, HeavyLimbs);
            var bm = s.Asm.MeshBase(s.Kit, look.Race, look.Build, look.Head);
            var notices = new List<string>();
            var meshes = LayeredMeshing.MeshesOf(look, s.Asm, s.Builder, s.Kit, s.Layers, s.Details, null, notices, out _);
            var before = meshes.Where(Limb).Select(m => (m.Piece.PieceId, m.Recipe.EnemyId, V: m.LevelArrays(2).Positions.Length)).ToList();
            var c = s.Asm.Conformal(look, bm, meshes, s.Kit, s.Layers, notices);
            var limbs = c.Where(Limb).ToList();
            log.Append($"  {race}: {limbs.Count} limb pieces; before W1 empty at LOD2: {before.Count(x => x.V == 0)}\n");
            if (limbs.Count == 0) red.Add($"{race}: no limb piece in the heavy look");
            foreach (var m in limbs)
            {
                var v2 = m.LevelArrays(2).Positions.Length;
                log.Append($"    {m.Recipe.EnemyId}: LOD0 {m.LevelArrays(0).Positions.Length} LOD1 {m.LevelArrays(1).Positions.Length} LOD2 {v2}{(v2 == 0 ? " => FAIL" : "")}\n");
                if (v2 == 0) red.Add($"{race} {m.Recipe.EnemyId}: LOD2 empty");
            }
            foreach (var n in notices.Where(n => n.Contains("AR3-5", StringComparison.Ordinal)).Distinct()) log.Append("    ").Append(n).Append('\n');
        }
        log.Append(red.Count == 0 ? "  => PASS\n" : "  => FAIL\n");
        File.WriteAllText(Path.Combine(outDir, "ar3-5.log"), log.ToString());
        _out.WriteLine(log.ToString());
        Assert.True(red.Count == 0, string.Join("; ", red));

        static bool Limb(PieceMesh m)
        {
            var id = m.Recipe.EnemyId;
            return m.Instance is not null && m.Layered?.EdgeModuleOf is null
                   && (id.Contains("gauntlet", StringComparison.Ordinal) || id.Contains("bracer", StringComparison.Ordinal)
                       || id.Contains("cop.elbow", StringComparison.Ordinal) || id.Contains("cop.toe", StringComparison.Ordinal));
        }
    }

    // =================================================================================================================
    // The gates
    // =================================================================================================================

    /// <summary>
    /// Gate (1) at one level: for every conformal outer asset, every vertex of an inner surface (the base body, and every
    /// conformal asset under it in the stack) that its coverage holds at least <see cref="PokeDeep"/> in and whose nearest
    /// outer triangle faces the same way (the surfaces are a layer pair, not two sides of a limb) is measured against that
    /// triangle: standing out by more than <see cref="PokeMax"/> is a poke. Hangs, lames and straps are not inners here
    /// (they are not on the conformal path and stand off the body by design; request P1-1-1 owns their order).
    /// </summary>
    private static (int Pokes, string Lines) Gate1(Built b, int li)
    {
        var sb = new StringBuilder();
        var total = 0;
        var unit = b.Base.LevelRecipe(li).Unit;
        var outers = b.Conformal.Where(m => m.Layered?.Conformal is not null).GroupBy(m => m.Instance!.PieceId, StringComparer.Ordinal).ToList();
        foreach (var og in outers)
        {
            var cs = og.First().Layered!.Conformal!;
            var (op, ot) = Soup(og, li, unit);
            if (ot.Length == 0) continue;
            var tree = new TriIndex(op, ot);
            var parts = cs.Cover.Parts.Where(h => cs.Geo.Parts.TryGetValue(h, out var d) && d is LoftDef).ToArray();
            var inners = new List<(string Name, Vector3[] P, Vector3[] N)>();
            var ba = b.Base.LevelArrays(li);
            inners.Add(("base", ba.Positions.Select(x => x / unit).ToArray(), ba.Normals));
            foreach (var ig in outers.Where(g => LookAssembler.Above(cs.Asset, g.First().Instance!)))
            {
                var ps = new List<Vector3>(); var ns = new List<Vector3>();
                foreach (var m in ig) { var a = m.LevelArrays(li); ps.AddRange(a.Positions.Select(x => x / unit)); ns.AddRange(a.Normals); }
                inners.Add((ig.Key, ps.ToArray(), ns.ToArray()));
            }
            foreach (var (name, ip, inn) in inners)
            {
                var under = 0; var poke = 0; var max = double.NegativeInfinity;
                var where = new SortedDictionary<string, int>(StringComparer.Ordinal);
                var depth = new double[ip.Length];
                var host = new string[ip.Length];
                Parallel.For(0, ip.Length, v =>
                {
                    depth[v] = double.NegativeInfinity;
                    foreach (var h in parts)
                    {
                        if (!cs.Reach.Near(h, ip[v])) continue;
                        var r = ConformalBase.On(cs.Geo, cs.Canon, h, ip[v]);
                        var c = cs.Cover.Signed(h, r.S, r.Theta, r.Length, r.Radius);
                        if (c > depth[v]) { depth[v] = c; host[v] = string.Create(CultureInfo.InvariantCulture, $"{h}@s{Math.Round(Math.Clamp(r.S, -1, 2) * 10) / 10:0.0}"); }
                    }
                });
                for (var v = 0; v < ip.Length; v++)
                {
                    if (depth[v] < PokeDeep) continue;
                    var (d, n) = tree.Signed(ip[v]);
                    if (!double.IsFinite(d) || Math.Abs(d) > 0.02 || n.Dot(inn[v]) < 0.707f) continue;
                    under++;
                    max = Math.Max(max, d);
                    if (d <= PokeMax) continue;
                    poke++;
                    where[host[v]] = where.GetValueOrDefault(host[v]) + 1;
                }
                if (under == 0) continue;
                total += poke;
                sb.Append($"  (1) L{PeopleMesh.LevelLetters[li]} {Short(name)} under {Short(og.Key)}: {under} held, {poke} poke (max {F(max)})")
                  .Append(poke > 0 ? " at " + string.Join(", ", where.OrderByDescending(kv => kv.Value).Take(5).Select(kv => $"{kv.Key}:{kv.Value}")) : "")
                  .Append('\n');
            }
        }
        sb.Append($"  (1) L{PeopleMesh.LevelLetters[li]}: {total} pokes => {(total == 0 ? "PASS" : "FAIL")}\n");
        return (total, sb.ToString());
    }

    /// <summary>Gate (2) at one level (the spike's StackRow, on this level's base readings), with its mutation.</summary>
    /// <summary>The base level read for the conformal layers, as the assembler reads it (the gates share one per level).</summary>
    private static ConformalBase BaseAt(Setup s, Built b, int li)
    {
        var topo = b.Base.TopologyOf(PeopleMesh.LevelLetters[li])!;
        return ConformalBase.Read(s.Kit, new LayerBody(b.Look.Race, b.Look.Build, b.Look.Head), b.Look.Layered!, b.Base.LevelRecipe(li),
                                  b.Base.LevelArrays(li), topo.VertexPart, topo.VertexSecond, topo.MassVertexCount, s.Cfg, s.Par);
    }

    /// <summary>One routed asset per id: its source (cover, look), its built surface at the level and its piece meshes.</summary>
    private static List<(ConformalSource Cs, ConformalMesh Cm, List<PieceMesh> Pieces)> Routed(Built b, int li)
        => b.Conformal.Where(m => m.Layered?.Conformal is not null).GroupBy(m => m.Instance!.PieceId, StringComparer.Ordinal)
                      .Select(g => (Cs: g.First().Layered!.Conformal!, Pieces: g.ToList()))
                      .Where(x => x.Cs.Surfaces.Count > li && x.Cs.Surfaces[li] is not null)
                      .Select(x => (x.Cs, x.Cs.Surfaces[li]!, x.Pieces)).ToList();

    /// <summary>A built surface's FACE triangles (every corner before the rim walls), in plan units.</summary>
    private static int[] FaceTris(ConformalMesh cm)
    {
        var t = new List<int>(cm.Tris.Length);
        for (var i = 0; i + 2 < cm.Tris.Length; i += 3)
            if (cm.Tris[i] < cm.RimStart && cm.Tris[i + 1] < cm.RimStart && cm.Tris[i + 2] < cm.RimStart)
            { t.Add(cm.Tris[i]); t.Add(cm.Tris[i + 1]); t.Add(cm.Tris[i + 2]); }
        return t.ToArray();
    }

    /// <summary>
    /// Gate (1) on the SPIKE's reading (ZzSpikeW's gate 1, ported; review rv-S2.W1): the outer's coverage is read once per
    /// base vertex through ConformalLayer.Eval (which knows the host and its companion), an inner vertex takes its nearest
    /// base vertex's, and the inner is measured against the outer surface's face triangles only. The inners are the base
    /// body and the face vertices of every routed asset under the outer. Same thresholds as <see cref="Gate1"/>.
    /// </summary>
    private static (int Pokes, int RayPokes, string Lines) Gate1Spike(Built b, ConformalBase cb, int li)
    {
        var sb = new StringBuilder();
        var total = 0;
        var unit = b.Base.LevelRecipe(li).Unit;
        var routed = Routed(b, li);
        var ba = b.Base.LevelArrays(li);
        var grid = new ConformalNearest(cb.P, 0.02f);
        var dump = string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("W1_DUMP")) ? null : new StringBuilder();
        var rsb = new StringBuilder();
        int rtotal = 0, rtotalNear = 0, rtotalHere = 0, rtotalCut = 0;
        // (1r) asks the base body only where it is IN SIGHT, as (1h), (1k) and (P) do (the header's rule): a base vertex inside
        // another mesher part's bare surface is covered by the composed body itself and is no surface that can poke (W1-fix
        // attempt 4, gates15: Solteria's LOD2 shoulder vertices under the hauberk, 0.08 from any of its faces and hidden).
        var hiddenBase = HiddenOf(cb);
        foreach (var (cs, cm, _) in routed)
        {
            var ot = FaceTris(cm);
            if (ot.Length == 0) continue;
            // (1f) REPORTED, never gated (W1-fix attempt 4): the face triangles turned inside out by the offset (geometric
            // normal against the mean of its corners' normals): folds at concave creases. Two cures were measured and reverted,
            // each adding pokes elsewhere: a concave miter (gates20) and a fold-smoothed direction field (gates22: inverted
            // 26230 -> 5194 of 393k on Planoman, but (1r) LOD-H 0 -> 50 and LOD-V 0 -> 123). The count is W10's to act on.
            var inverted = 0;
            for (var i = 0; i + 2 < ot.Length; i += 3)
            {
                var gn = (cm.P[ot[i + 1]] - cm.P[ot[i]]).Cross(cm.P[ot[i + 2]] - cm.P[ot[i]]);
                if (gn.Dot(cm.N[ot[i]] + cm.N[ot[i + 1]] + cm.N[ot[i + 2]]) < 0) inverted++;
            }
            rsb.Append($"  (1f) L{PeopleMesh.LevelLetters[li]} {Short(cs.Asset.PieceId)}: {inverted} of {ot.Length / 3} face triangles inverted (reported)\n");
            var tree = new TriIndex(cm.P, ot);
            var guard = new CutGuard(cm);
            var baseCov = new double[cb.P.Length];
            var baseT = new double[cb.P.Length];
            var drape = ConformalLayer.DrapeOf(cb, new ConformalOptions());
            Parallel.For(0, baseCov.Length, v =>
            {
                var ev = ConformalLayer.Eval(cs.Asset, cb, cs.Cover, null, cb.Readings[v], drape);
                baseCov[v] = ev.C;
                baseT[v] = ev.T;
            });
            var inners = new List<(string Name, Vector3[] P, Vector3[] N)> { ("base", ba.Positions.Select(x => x / unit).ToArray(), ba.Normals) };
            var drawnOf = new Dictionary<string, int[]>(StringComparer.Ordinal);
            var ownOf = new Dictionary<string, int[]>(StringComparer.Ordinal) { ["base"] = Enumerable.Range(0, cb.P.Length).ToArray() };
            // Each inner point's own base point (a base vertex itself, or a layer point less its offset), for the cut guard.
            var basePt = new Dictionary<string, Vector3[]>(StringComparer.Ordinal) { ["base"] = cb.P };
            // (1r) HELD BOTH AT THE POINT AND AT ITS SAMPLE (W1-fix attempt 4): an inner layer's point is held when the outer's
            // coverage holds it PokeDeep in at the point EXACTLY - on its OWN host readings (ConformalMesh.Readings, the ones it
            // was cut and pushed out on; gates17 showed a re-read on the nearest base vertex's parts paired the right chausses
            // with the left cuisse at the crotch) - AND at its nearest base vertex, the sample the surface is cut by. At LOD1-2 a facet is wider than PokeDeep, so either reading alone counts a point within one
            // facet of the outer's edge as held: gates15 (the nearest vertex alone) read the arming's sleeve and neck edges,
            // which end AT the hauberk's and cuirass's own edges by design, as "held 0.013-0.027 in" on a vertex beyond the edge,
            // and gates16 (the point alone) read the arming's hem inside a LOD2 chausses facet that the marching cut leaves
            // out. The base body's points are base vertices: both readings are one there.
            var heldOf = new Dictionary<string, (double C, double T)[]>(StringComparer.Ordinal)
            {
                ["base"] = Enumerable.Range(0, cb.P.Length).Select(v => (baseCov[v], baseT[v])).ToArray(),
            };
            // An inner layer's DRAWN face vertices only (those its kept face triangles use): a corner the junction rule buried
            // stays in the vertex list but is drawn by no triangle (W1-fix: the first reading measured those too).
            foreach (var (ics, icm, _) in routed.Where(r => LookAssembler.Above(cs.Asset, r.Cs.Asset)))
            {
                var drawn = FaceTris(icm).Distinct().OrderBy(x => x).ToArray();
                drawnOf[ics.Asset.PieceId] = drawn;
                ownOf[ics.Asset.PieceId] = drawn.Select(x => grid.Nearest(icm.P[x] - icm.Offset[x] * icm.T[x])).ToArray();
                var own = ownOf[ics.Asset.PieceId];
                var held = new (double C, double T)[drawn.Length];
                Parallel.For(0, drawn.Length, k =>
                {
                    if (own[k] < 0) { held[k] = (double.NegativeInfinity, 0); return; }
                    var ev = ConformalLayer.Eval(cs.Asset, cb, cs.Cover, null, icm.Readings[drawn[k]], drape);
                    held[k] = (ev.C, ev.T);
                });
                heldOf[ics.Asset.PieceId] = held;
                basePt[ics.Asset.PieceId] = drawn.Select(x => icm.P[x] - icm.Offset[x] * icm.T[x]).ToArray();
                inners.Add((ics.Asset.PieceId, drawn.Select(x => icm.P[x]).ToArray(), drawn.Select(x => icm.N[x]).ToArray()));
            }
            foreach (var (name, ip, inn) in inners)
            {
                int under = 0, poke = 0, rheld = 0, rpoke = 0, rpokeNear = 0, rpokeHere = 0, rpokeCut = 0;
                var heldAt = heldOf[name];
                var bpts = basePt[name];
                var max = double.NegativeInfinity;
                var rmax = double.NegativeInfinity;
                var where = new SortedDictionary<string, int>(StringComparer.Ordinal);
                var rwhere = new SortedDictionary<string, int>(StringComparer.Ordinal);
                var ownBv = ownOf[name];
                for (var v = 0; v < ip.Length; v++)
                {
                    var bv = grid.Nearest(ip[v]);
                    var obv = ownBv[v];
                    // (1r) THE RAY READING: the inner point is under the outer surface when a ray from it along its own
                    // normal meets an outer face triangle within the outer's t there plus 0.01; it pokes when it meets none
                    // and stands off the nearest face by more than PokeMax. The nearest-triangle reading below cannot tell a
                    // fold flap of the outer at a concave crease (the arm tube leaving the deltoid cap) from the outer's
                    // visible face (W1-fix dump: a flap 0.012 under a base vertex whose own copy stands 0.016 over it).
                    // Held, for this reading, at the point's OWN base point (W1-fix): the nearest base vertex to an offset
                    // point is another limb's between the knees and at a crease, so the spike's held test paired the right
                    // chausses with the left greave and the hauberk at the trapezius with a cuirass that is not there.
                    // The previous reading (held at the nearest base vertex) is still counted and reported beside it.
                    var heldNear = obv >= 0 && baseCov[obv] >= PokeDeep;
                    var heldHere = heldAt[v].C >= PokeDeep && !(name == "base" && hiddenBase[v]);
                    // THE CUT GUARD (W1-fix attempt 5, fixed before measuring): held PokeDeep in also means the point's base
                    // point lies at least PokeDeep from the outer's DRAWN cut line. The coverage chart's distance is a
                    // distance on one part, and it jumps where the readings change part (the crotch: the left cuisse held a
                    // right-chausses point 0.024-0.036 in on one part while its own cut ran within one facet of it, gates18-19),
                    // so there the chart value alone says nothing of how far the edge is. The count without the guard is
                    // reported beside it.
                    var farCut = guard.Dist(bpts[v]) >= PokeDeep;
                    var heldChart = heldNear && heldHere;
                    var heldBoth = heldChart && farCut;
                    if (heldNear || heldHere) RayReading(obv);
                    if (bv < 0 || baseCov[bv] < PokeDeep) continue;
                    void RayReading(int hb)
                    {
                        if (heldBoth) rheld++;
                        var reach = Math.Max(heldAt[v].T, hb >= 0 ? baseT[hb] : 0) + 0.01;
                        var dirn = inn[v].Normalized();
                        if (tree.Hit(ip[v] - dirn * (float)PokeMax, dirn, reach + PokeMax)) return;
                        var du = tree.Unsigned(ip[v], 5);
                        if (du <= PokeMax) return;
                        if (heldNear) rpokeNear++;
                        if (heldHere) rpokeHere++;
                        if (heldChart && !farCut) rpokeCut++;
                        if (!heldBoth) return;
                        rpoke++;
                        rmax = Math.Max(rmax, double.IsFinite(du) ? du : 1);
                        var rr = cb.Readings[hb].Length > 0 ? cb.Readings[hb][0] : default;
                        var rk = string.Create(CultureInfo.InvariantCulture, $"{rr.Part}{(rr.Companion ? "(c)" : "")}@s{Math.Round(Math.Clamp(rr.S, -1, 2) * 10) / 10:0.0}");
                        rwhere[rk] = rwhere.GetValueOrDefault(rk) + 1;
                        // W1_DUMP (diagnosis only): the ray poke laid open, with how far along the ray the first outer face
                        // lies (both faces, up to 0.1; NaN for none) beside the reach it was allowed.
                        if (dump is not null && rpoke <= 12)
                        {
                            var far = tree.HitAt(ip[v] - dirn * (float)PokeMax, dirn, 0.1);
                            dump.Append(string.Create(CultureInfo.InvariantCulture, $"    RAY reach {reach:0.0000} first-hit {far:0.0000} held c here {heldAt[v].C:0.0000} at the nearest base vertex {baseCov[hb]:0.0000}\n"));
                            dump.Append(DumpPoke(cb, cs, cm, routed, name, drawnOf.TryGetValue(name, out var dr) ? dr[v] : v, ip[v], hb, du, tree, ot, grid));
                        }
                    }
                    var (d, n) = tree.Signed(ip[v]);
                    if (!double.IsFinite(d) || Math.Abs(d) > 0.02 || n.Dot(inn[v]) < 0.707f) continue;
                    under++;
                    max = Math.Max(max, d);
                    if (d <= PokeMax) continue;
                    poke++;
                    if (dump is not null && poke <= 24) dump.Append(DumpPoke(cb, cs, cm, routed, name, drawnOf.TryGetValue(name, out var di) ? di[v] : v, ip[v], bv, d, tree, ot, grid));
                    var r0 = cb.Readings[bv].Length > 0 ? cb.Readings[bv][0] : default;
                    var key = string.Create(CultureInfo.InvariantCulture, $"{r0.Part}{(r0.Companion ? "(c)" : "")}@s{Math.Round(Math.Clamp(r0.S, -1, 2) * 10) / 10:0.0}");
                    where[key] = where.GetValueOrDefault(key) + 1;
                }
                rtotal += rpoke;
                rtotalNear += rpokeNear;
                rtotalHere += rpokeHere;
                rtotalCut += rpokeCut;
                if (rheld > 0 || rpokeNear > 0 || rpokeHere > 0)
                    rsb.Append($"  (1r) L{PeopleMesh.LevelLetters[li]} {Short(name)} under {Short(cs.Asset.PieceId)}: {rheld} held, {rpoke} poke (max {F(rmax)}; held at the nearest base vertex alone: {rpokeNear}, at the point alone: {rpokeHere}, held on the chart but within PokeDeep of the drawn cut: {rpokeCut})")
                       .Append(rpoke > 0 ? " at " + string.Join(", ", rwhere.OrderByDescending(kv => kv.Value).Take(5).Select(kv => $"{kv.Key}:{kv.Value}")) : "")
                       .Append('\n');
                if (under == 0) continue;
                total += poke;
                sb.Append($"  (1s) L{PeopleMesh.LevelLetters[li]} {Short(name)} under {Short(cs.Asset.PieceId)}: {under} held, {poke} poke (max {F(max)})")
                  .Append(poke > 0 ? " at " + string.Join(", ", where.OrderByDescending(kv => kv.Value).Take(5).Select(kv => $"{kv.Key}:{kv.Value}")) : "")
                  .Append('\n');
            }
        }
        sb.Append($"  (1s) L{PeopleMesh.LevelLetters[li]}: {total} pokes on the spike's reading => {(total == 0 ? "PASS" : "FAIL")}\n");
        sb.Append(rsb);
        sb.Append($"  (1r) L{PeopleMesh.LevelLetters[li]}: {rtotal} pokes on the ray reading => {(rtotal == 0 ? "PASS" : "FAIL")} (reported: held at the nearest base vertex alone {rtotalNear}, at the point alone {rtotalHere}, within PokeDeep of the drawn cut {rtotalCut})\n");
        if (dump is not null) sb.Append(dump);
        return (total, rtotal, sb.ToString());
    }

    /// <summary>
    /// W1_DUMP (diagnosis only; it prints and gates nothing): one poking vertex of gate (1s) laid open - the inner vertex
    /// (its t, c, host, and how far its base point lies from the nearest base vertex: 0 for a base copy), the nearest base
    /// vertex's readings and both assets' Eval there, and the outer face triangle it was measured against (each corner's t,
    /// c, host, base-point offset, the angle between the corner normal and the triangle normal, and its distance).
    /// </summary>
    private static string DumpPoke(ConformalBase cb, ConformalSource cs, ConformalMesh cm,
                                   List<(ConformalSource Cs, ConformalMesh Cm, List<PieceMesh> Pieces)> routed,
                                   string name, int v, Vector3 q, int bv, double d, TriIndex tree, int[] ot, ConformalNearest grid)
    {
        var ic = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        var inner = routed.FirstOrDefault(r => r.Cs.Asset.PieceId == name);
        string R(ConformalBase.Reading r) => string.Create(ic, $"{r.Part}{(r.Companion ? "(c)" : "")} s{r.S:0.000} th{r.Theta:0} ds{r.DSurf:0.0000}");
        // Every mesher part the point lies within 0.003 of or inside (its signed depth off that part's bare surface).
        string Depths(Vector3 p0)
        {
            var parts = new List<string>();
            foreach (var (id, def) in cb.Geo.Parts.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                if (def is not (LoftDef or BlobDef) || !cb.Reach.Near(id, p0)) continue;
                var r = ConformalBase.On(cb.Geo, cb.Canon, id, p0);
                var dep = def is BlobDef ? r.DSurf : Math.Max(r.DSurf, r.S < 0 ? -r.S * r.Length : r.S > 1 ? (r.S - 1) * r.Length : 0);
                if (dep < 0.003) parts.Add(string.Create(ic, $"{id}:{dep:0.0000}"));
            }
            return "{" + string.Join(" ", parts) + "}";
        }
        sb.Append(string.Create(ic, $"    DUMP {Short(name)} v{v} under {Short(cs.Asset.PieceId)}: d {d:0.0000} at {Depths(inner.Cm is not null ? inner.Cm.P[v] - inner.Cm.Offset[v] * inner.Cm.T[v] : q)}"));
        if (inner.Cm is not null)
        {
            var bp = inner.Cm.P[v] - inner.Cm.Offset[v] * inner.Cm.T[v];
            var nb = grid.Nearest(bp);
            sb.Append(string.Create(ic, $"; inner t {inner.Cm.T[v]:0.0000} c {inner.Cm.C[v]:0.0000} host {inner.Cm.Host[v]} base-off {(bp - cb.P[nb]).Length():0.0000}"));
        }
        var eo = ConformalLayer.Eval(cs.Asset, cb, cs.Cover, null, cb.Readings[bv]);
        sb.Append(string.Create(ic, $"\n      bv{bv} at {(q - cb.P[bv]).Length():0.0000}: [{string.Join("; ", cb.Readings[bv].Select(R))}] outer c {eo.C:0.0000} t {eo.T:0.0000} u {eo.Under:0.0000}"));
        if (inner.Cs is not null)
        {
            var ei = ConformalLayer.Eval(inner.Cs.Asset, cb, inner.Cs.Cover, null, cb.Readings[bv]);
            sb.Append(string.Create(ic, $" inner c {ei.C:0.0000} t {ei.T:0.0000}"));
        }
        var (_, n, ti) = tree.SignedTri(q);
        if (ti >= 0)
        {
            sb.Append("\n      outer tri");
            for (var k = 0; k < 3; k++)
            {
                var o = ot[3 * ti + k];
                var bp = cm.P[o] - cm.Offset[o] * cm.T[o];
                var nb = grid.Nearest(bp);
                var ang = Math.Acos(Math.Clamp(cm.N[o].Dot(n), -1f, 1f)) * 180 / Math.PI;
                sb.Append(string.Create(ic, $"\n        o{o} t {cm.T[o]:0.0000} c {cm.C[o]:0.0000} {cm.Host[o]} base-off {(bp - cb.P[nb]).Length():0.0000} ang {ang:0} at {(cm.P[o] - q).Length():0.0000} base {Depths(bp)}"));
            }
        }
        return sb.Append('\n').ToString();
    }

    /// <summary>
    /// (1k) The coverage mask agrees with the drawn surface: for every routed asset, the base triangles its pieces mask at
    /// the level (LookAssembler.MaskAt, the game's call) are counted, and every corner of a masked triangle is measured
    /// against the asset's face triangles: a corner in sight standing out by more than PokeMax, or with no face within its t
    /// plus HoleMargin, is a hole the mask would open. The mutation masks EVERY base triangle and must find such corners.
    /// </summary>
    private static (int Proud, int MutationRed, string Lines) MaskAgreement(Setup s, Built b, int li, ConformalBase cb)
    {
        var sb = new StringBuilder();
        var hidden = HiddenOf(cb);
        var drape = ConformalLayer.DrapeOf(cb, new ConformalOptions());
        var unit = b.Base.LevelRecipe(li).Unit;
        var ba = b.Base.LevelArrays(li);
        var bp = ba.Positions.Select(x => x / unit).ToArray();
        var tris = ba.IndicesCcw;
        var total = 0;
        var assets = 0;
        var caught = 0;
        foreach (var (cs, cm, pieces) in Routed(b, li))
        {
            var ot = FaceTris(cm);
            if (ot.Length == 0) continue;
            var tree = new TriIndex(cm.P, ot);
            var masked = new bool[tris.Length / 3];
            foreach (var m in pieces)
            {
                var bits = s.Asm.MaskAt(m, b.Base, li);
                for (var t = 0; t < masked.Length && (t >> 6) < bits.Length; t++)
                    if ((bits[t >> 6] & (1UL << (t & 63))) != 0) masked[t] = true;
            }
            // A corner the body hides (inside another mesher part) is never in sight and is not asked. A visible corner is
            // PROUD when its nearest face (gate 1's pairing: within 0.02 and facing its way) lies under it by more than
            // PokeMax, and UNHELD when no face of the layer lies within its t there plus HoleMargin (the hole check's
            // reading). W1-fix measurement 3 showed the first reading's counts were artefacts: it asked hidden corners, took
            // the nearest triangle with no normal pairing (a buried flap, the other side of a limb), and its three-cell reach
            // missed the face of a layer thicker than 0.03 (the cuirass). The threshold, 0 of each, is unchanged.
            var e = new (double C, double T, double Under, int Host)[cb.P.Length];
            Parallel.For(0, e.Length, v => e[v] = ConformalLayer.Eval(cs.Asset, cb, cs.Cover, null, cb.Readings[v], drape));
            var kdump = string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("W1_DUMP")) ? null : new StringBuilder();
            (int Proud, int Unheld) Holes(bool[] mask)
            {
                var seen = new HashSet<int>();
                int proud = 0, unheld = 0;
                for (var t = 0; t < mask.Length; t++)
                {
                    if (!mask[t]) continue;
                    for (var k = 0; k < 3; k++)
                    {
                        var v = tris[3 * t + k];
                        if (!seen.Add(v) || hidden[v]) continue;
                        var du = tree.Unsigned(bp[v], 5);
                        if (!(du <= Math.Max(0, e[v].T) + HoleMargin))
                        {
                            unheld++;
                            if (kdump is not null && ReferenceEquals(mask, masked) && unheld <= 8)
                                kdump.Append(string.Create(CultureInfo.InvariantCulture,
                                    $"    UNHELD {Short(cs.Asset.PieceId)} bv{v} detail {(v < cb.Detail.Length && cb.Detail[v] ? 1 : 0)} [{string.Join("; ", cb.Readings[v].Select(r => $"{r.Part}{(r.Companion ? "(c)" : "")} s{r.S:0.000} th{r.Theta:0} ds{r.DSurf:0.0000}"))}] surface c {e[v].C:0.0000} t {e[v].T:0.0000} nearest face {du:0.0000}\n"));
                            continue;
                        }
                        // PROUD on gate 1's ray reading: a ray along the corner's normal meets no face within its t + 0.01, and
                        // the corner stands off the nearest face by more than PokeMax.
                        var dir = ba.Normals[v].Normalized();
                        if (!tree.Hit(bp[v] - dir * (float)PokeMax, dir, Math.Max(0, e[v].T) + 0.01 + PokeMax) && du > PokeMax) proud++;
                    }
                }
                return (proud, unheld);
            }
            var n = masked.Count(x => x);
            var (p, u) = Holes(masked);
            var (mp, mu) = Holes(Enumerable.Repeat(true, masked.Length).ToArray());
            total += p + u;
            assets++;
            if (mp + mu > 0) caught++;
            sb.Append($"  (1k) L{PeopleMesh.LevelLetters[li]} {Short(cs.Asset.PieceId)}: {n}/{masked.Length} base triangles masked, {p} corners proud, {u} unheld")
              .Append($" => {(p + u == 0 ? "PASS" : "FAIL")}; mutation (all masked): {mp} proud, {mu} unheld => {(mp + mu > 0 ? "RED (as it must be)" : "GREEN (NOT caught)")}\n");
            if (kdump is not null) sb.Append(kdump);
        }
        return (total, assets == 0 || caught == assets ? 1 : 0, sb.ToString());
    }

    // ---- (1h) and (P): thresholds fixed before measuring (checkpoints/people/S2.W1-fix/PROGRESS.md, 05:25) -------------
    private const double HoleMargin = 0.004, SeparationMax = 0.002;

    /// <summary>Whether the base vertex is hidden in the composed body (inside another mesher part's bare surface).</summary>
    private static bool[] HiddenOf(ConformalBase cb)
    {
        var inside = ConformalLayer.HiddenInsidePlan;
        var hidden = new bool[cb.P.Length];
        Parallel.For(0, hidden.Length, v => hidden[v] = ConformalLayer.InsideBody(cb, cb.P[v], inside, v < cb.Detail.Length && cb.Detail[v]));
        return hidden;
    }

    /// <summary>
    /// (1h) HOLES, the junction rule's control: dropping and clipping the buried sheet must never open the visible layer. Every
    /// base vertex an outer layer holds at least PokeDeep in (its own Eval, the drawn surface's reading) and that the body does
    /// not hide must have a face triangle of that layer within its t there plus HoleMargin. The mutation removes the layer's
    /// face triangles on the host of its most visible held vertices and must find holes.
    /// </summary>
    private static (int Holes, int MutationRed, string Lines) Holes(Built b, ConformalBase cb, int li)
    {
        var sb = new StringBuilder();
        var hidden = HiddenOf(cb);
        var drape = ConformalLayer.DrapeOf(cb, new ConformalOptions());
        int total = 0, assets = 0, caught = 0;
        foreach (var (cs, cm, _) in Routed(b, li))
        {
            var ot = FaceTris(cm);
            if (ot.Length == 0) continue;
            var e = new (double C, double T, double Under, int Host)[cb.P.Length];
            Parallel.For(0, e.Length, v => e[v] = ConformalLayer.Eval(cs.Asset, cb, cs.Cover, null, cb.Readings[v], drape));
            var where = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var dumpHoles = string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("W1_DUMP")) ? null : new StringBuilder();
            (int Held, int Holes) Count(int[] tris, bool record)
            {
                var tree = new TriIndex(cm.P, tris);
                var held = 0;
                var holes = 0;
                for (var v = 0; v < cb.P.Length; v++)
                {
                    if (hidden[v] || e[v].C < PokeDeep) continue;
                    held++;
                    var d = tree.Unsigned(cb.P[v], 5);
                    if (d <= e[v].T + HoleMargin) continue;
                    holes++;
                    if (record) { var k = Where(cb, v); where[k] = where.GetValueOrDefault(k) + 1; }
                    if (record && dumpHoles is not null && holes <= 12)
                    {
                        // W1_DUMP: the hole laid open - the vertex's readings and Eval, its sheet, the nearest face corner and
                        // the nearest drawn-or-not surface vertex of this layer (buried or cut away).
                        var ic = CultureInfo.InvariantCulture;
                        var rs = string.Join("; ", cb.Readings[v].Select(r => string.Create(ic, $"{r.Part}{(r.Companion ? "(c)" : "")} s{r.S:0.000} th{r.Theta:0} ds{r.DSurf:0.0000}")));
                        var any = -1;
                        var best = float.MaxValue;
                        for (var q = 0; q < cm.RimStart; q++)
                        {
                            var dq = (cm.P[q] - cm.Offset[q] * cm.T[q] - cb.P[v]).LengthSquared();
                            if (dq < best) { best = dq; any = q; }
                        }
                        dumpHoles.Append(string.Create(ic, $"    HOLE {Short(cs.Asset.PieceId)} bv{v} detail {(v < cb.Detail.Length && cb.Detail[v] ? 1 : 0)} [{rs}] c {e[v].C:0.0000} t {e[v].T:0.0000} nearest face {d:0.0000}"))
                                 .Append(any >= 0 ? string.Create(ic, $"; nearest built vertex o{any} base-off {Math.Sqrt(best):0.0000} drawn {(tris.Contains(any) ? 1 : 0)} c {cm.C[any]:0.0000}") : "")
                                 .Append('\n');
                    }
                }
                return (held, holes);
            }
            var (held, h) = Count(ot, true);
            // The mutation's host is the host of the most visible HELD vertices (their own Eval reading, the part the drawn
            // surface names each face corner by), never the host of the most face triangles (request W2-7, review2 N-S2-15):
            // a covered shoulder cop, routed by row W2, has most of its faces on arm.X but holds its vertices on the deltoid
            // companion, so removing the arm's faces opened nothing and the control read "NOT caught" on a surface with no
            // hole. An asset that holds nothing keeps the old choice; it is out of the verdict either way (held 0).
            var heldHost = Enumerable.Range(0, cb.P.Length)
                                     .Where(v => !hidden[v] && e[v].C >= PokeDeep && e[v].Host >= 0 && e[v].Host < cb.Readings[v].Length)
                                     .GroupBy(v => cb.Readings[v][e[v].Host].Part, StringComparer.Ordinal)
                                     .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
                                     .Select(g => g.Key).FirstOrDefault();
            var common = heldHost
                         ?? Enumerable.Range(0, ot.Length / 3).GroupBy(t => cm.Host[ot[3 * t]], StringComparer.Ordinal)
                                      .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).First().Key;
            var cut = Enumerable.Range(0, ot.Length / 3).Where(t => cm.Host[ot[3 * t]] != common).SelectMany(t => new[] { ot[3 * t], ot[3 * t + 1], ot[3 * t + 2] }).ToArray();
            var (_, mh) = Count(cut, false);
            total += h;
            if (held > 0) { assets++; if (mh > 0) caught++; }
            var hiddenHeld = Enumerable.Range(0, cb.P.Length).Count(v => hidden[v] && e[v].C >= PokeDeep);
            sb.Append($"  (1h) L{PeopleMesh.LevelLetters[li]} {Short(cs.Asset.PieceId)}: {held} visible held ({hiddenHeld} hidden in the body, not asked), {h} holes => {(h == 0 ? "PASS" : "FAIL")}")
              .Append(h > 0 ? " at " + string.Join(", ", where.OrderByDescending(kv => kv.Value).Take(5).Select(kv => $"{kv.Key}:{kv.Value}")) : "")
              .Append($"; mutation (faces on {common} removed): {mh} holes => {(mh > 0 ? "RED (as it must be)" : "GREEN (NOT caught)")}\n");
            if (dumpHoles is not null) sb.Append(dumpHoles);
        }
        return (total, assets == 0 || caught == assets ? 1 : 0, sb.ToString());
    }

    /// <summary>Barycentric weights of <paramref name="p"/> in triangle (a, b, c) (Ericson 3.4), clamped to the triangle.</summary>
    private static Vector3 Bary(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        var v0 = b - a; var v1 = c - a; var v2 = p - a;
        float d00 = v0.Dot(v0), d01 = v0.Dot(v1), d11 = v1.Dot(v1), d20 = v2.Dot(v0), d21 = v2.Dot(v1);
        var den = d00 * d11 - d01 * d01;
        if (Math.Abs(den) < 1e-20f) return new Vector3(1, 0, 0);
        var y = Math.Clamp((d11 * d20 - d01 * d21) / den, 0f, 1f);
        var z = Math.Clamp((d00 * d21 - d01 * d20) / den, 0f, 1f - y);
        return new Vector3(1 - y - z, y, z);
    }

    /// <summary>A base vertex's place for the logs: its first reading as part@s (0.1 steps), "(c)" through a companion.</summary>
    private static string Where(ConformalBase cb, int v)
    {
        var r = cb.Readings[v].Length > 0 ? cb.Readings[v][0] : default;
        return string.Create(CultureInfo.InvariantCulture, $"{r.Part}{(r.Companion ? "(c)" : "")}@s{Math.Round(Math.Clamp(r.S, -1, 2) * 10) / 10:0.0}");
    }

    /// <summary>Linear blend skinning of plan-unit points (four joints per vertex, as CpuSkin and the GPU skin): the skin
    /// matrices act in tiles, so the points go out by <paramref name="unit"/> and come back.</summary>
    private static (Vector3[] P, Vector3[] N) Skin(Vector3[] p, Vector3[] n, int[] bones, float[] weights, Transform3D[] skin, float unit)
    {
        var op = new Vector3[p.Length];
        var on = new Vector3[p.Length];
        Parallel.For(0, p.Length, v =>
        {
            Vector3 sp = Vector3.Zero, sn = Vector3.Zero;
            var ws = 0f;
            for (var i = 0; i < 4; i++)
            {
                var w = weights[v * 4 + i];
                if (w == 0f) continue;
                var m = skin[bones[v * 4 + i]];
                sp += (m * (p[v] * unit)) * w;
                sn += (m.Basis * n[v]) * w;
                ws += w;
            }
            op[v] = ws > 0 ? sp / ws / unit : p[v];
            on[v] = sn.LengthSquared() > 1e-20f ? sn.Normalized() : n[v];
        });
        return (op, on);
    }

    /// <summary>
    /// (P) "No layer separates at the elbow or hip in the lab's pose set": on the clearance hard poses (rest, walk8, run8),
    /// every surface skinned by its own weights, inside the ELBOW band (arm s 0.35-0.65) and the HIP band (leg s 0-0.15, torso
    /// s 0-0.1), read on the nearest base vertex at rest. (Pa) gate (1s) on the posed positions: no visible held inner vertex
    /// stands out through a posed outer face by more than PokeMax. (Pb) no drawn face vertex is farther from the posed base
    /// surface than its rest distance plus SeparationMax.
    /// </summary>
    private static (int Pokes, int Separations, string Lines) Posed(Built b, ConformalBase cb, int li)
    {
        var sb = new StringBuilder();
        var look = b.Look;
        var poses = PeopleWorld.Shipped.Value.HardPoses(look.Race, look.Build, look.Head, look.ArmSplayDeg, look.WingOutDeg, look.WingBackDeg, 0f);
        var unit = b.Base.LevelRecipe(li).Unit;
        var ba = b.Base.LevelArrays(li);
        var grid = new ConformalNearest(cb.P, 0.02f);
        var hidden = HiddenOf(cb);
        var band = new bool[cb.P.Length];
        for (var v = 0; v < band.Length; v++)
            foreach (var r in cb.Readings[v])
                if (r.Part.StartsWith("arm.", StringComparison.Ordinal) && r.S is >= 0.35 and <= 0.65
                    || r.Part.StartsWith("leg.", StringComparison.Ordinal) && r.S is >= 0 and <= 0.15
                    || r.Part == "torso" && r.S is >= 0 and <= 0.1)
                    band[v] = true;
        var routed = Routed(b, li);
        var cov = routed.ToDictionary(r => r.Cs.Asset.PieceId, r =>
        {
            var c = new double[cb.P.Length];
            Parallel.For(0, c.Length, v => c[v] = ConformalLayer.Eval(r.Cs.Asset, cb, r.Cs.Cover, null, cb.Readings[v]).C);
            return c;
        }, StringComparer.Ordinal);
        var pdrape = ConformalLayer.DrapeOf(cb, new ConformalOptions());
        var tRest = routed.ToDictionary(r => r.Cs.Asset.PieceId, r =>
        {
            var tt = new double[cb.P.Length];
            Parallel.For(0, tt.Length, v => tt[v] = ConformalLayer.Eval(r.Cs.Asset, cb, r.Cs.Cover, null, cb.Readings[v], pdrape).T);
            return tt;
        }, StringComparer.Ordinal);
        // (Pa) held as gate (1r) reads it (W1-fix attempt 4): at the inner layer point on its own host readings
        // (ConformalMesh.Readings), AND at its nearest base vertex at rest. Precomputed once, outer by inner.
        var heldPair = new Dictionary<(string, string), double[]>();
        foreach (var (ocs, _, _) in routed)
            foreach (var (ics, icm, _) in routed.Where(r => LookAssembler.Above(ocs.Asset, r.Cs.Asset)))
            {
                var dvx = FaceTris(icm).Distinct().OrderBy(x => x).ToArray();
                var hc = new double[dvx.Length];
                Parallel.For(0, dvx.Length, k =>
                {
                    hc[k] = ConformalLayer.Eval(ocs.Asset, cb, ocs.Cover, null, icm.Readings[dvx[k]], pdrape).C;
                });
                heldPair[(ocs.Asset.PieceId, ics.Asset.PieceId)] = hc;
            }
        int nearPokes = 0;
        double nearMaxA = double.NegativeInfinity;
        var drawn = routed.ToDictionary(r => r.Cs.Asset.PieceId, r => FaceTris(r.Cm).Distinct().OrderBy(x => x).ToArray(), StringComparer.Ordinal);
        // Each drawn face vertex's nearest base vertex at rest (its band) and its rest distance to the base surface.
        var restTree = new TriIndex(cb.P, ba.IndicesCcw);
        var near = routed.ToDictionary(r => r.Cs.Asset.PieceId, r => drawn[r.Cs.Asset.PieceId].Select(v => grid.Nearest(r.Cm.P[v] - r.Cm.Offset[v] * r.Cm.T[v])).ToArray(), StringComparer.Ordinal);
        var rest = routed.ToDictionary(r => r.Cs.Asset.PieceId, r => drawn[r.Cs.Asset.PieceId].Select(v => restTree.Unsigned(r.Cm.P[v], 5)).ToArray(), StringComparer.Ordinal);
        // Each drawn face vertex's OWN base point (the point of the base facet it was pushed out from: P - N t) as that
        // facet's index and barycentric weights, so the posed base point is the facet's posed corners blended alike.
        var own = routed.ToDictionary(r => r.Cs.Asset.PieceId, r => drawn[r.Cs.Asset.PieceId].Select(v =>
        {
            var b0 = r.Cm.P[v] - r.Cm.Offset[v] * r.Cm.T[v];
            var (_, _, ti) = restTree.SignedTri(b0);
            if (ti < 0) return (Tri: -1, W: Vector3.Zero, Dist: double.NaN);
            var w = Bary(b0, cb.P[ba.IndicesCcw[3 * ti]], cb.P[ba.IndicesCcw[3 * ti + 1]], cb.P[ba.IndicesCcw[3 * ti + 2]]);
            var on = cb.P[ba.IndicesCcw[3 * ti]] * w.X + cb.P[ba.IndicesCcw[3 * ti + 1]] * w.Y + cb.P[ba.IndicesCcw[3 * ti + 2]] * w.Z;
            return (Tri: ti, W: w, Dist: (double)(r.Cm.P[v] - on).Length());
        }).ToArray(), StringComparer.Ordinal);
        int nearSeps = 0;
        double nearMax = double.NegativeInfinity;
        var pdump = string.IsNullOrEmpty(System.Environment.GetEnvironmentVariable("W1_DUMP")) ? null : new StringBuilder();
        int pokes = 0, seps = 0, measured = 0, sepMeasured = 0, cutPokes = 0;
        var guards = routed.ToDictionary(r => r.Cs.Asset.PieceId, r => new CutGuard(r.Cm), StringComparer.Ordinal);
        double pmax = double.NegativeInfinity, smax = double.NegativeInfinity;
        var worst = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var pose in poses)
        {
            var (bp, bn) = Skin(cb.P, ba.Normals, ba.Bones, ba.Weights, pose.Skin, unit);
            var baseTree = new TriIndex(bp, ba.IndicesCcw);
            var posed = routed.ToDictionary(r => r.Cs.Asset.PieceId, r => Skin(r.Cm.P, r.Cm.N, r.Cm.Bones, r.Cm.Weights, pose.Skin, unit), StringComparer.Ordinal);
            foreach (var (cs, cm, _) in routed)
            {
                var id = cs.Asset.PieceId;
                var (fp, fn) = posed[id];
                var ot = FaceTris(cm);
                if (ot.Length == 0) continue;
                var tree = new TriIndex(fp, ot);
                var guard = guards[id];
                // (Pa): the base and every routed layer under this one, at their drawn vertices in the bands, each with its
                // rest base point for the cut guard ((1r)'s, fixed before measuring).
                var inners = new List<(Vector3 P, Vector3 N, int Bv, double Held, string Of, Vector3 B)>();
                for (var v = 0; v < cb.P.Length; v++)
                    if (band[v] && !hidden[v]) inners.Add((bp[v], bn[v], v, cov[id][v], "base", cb.P[v]));
                foreach (var (ics, icm, _) in routed.Where(r => LookAssembler.Above(cs.Asset, r.Cs.Asset)))
                {
                    var iid = ics.Asset.PieceId;
                    var (ip, inn) = posed[iid];
                    var dv = drawn[iid];
                    var hc = heldPair[(id, iid)];
                    for (var k = 0; k < dv.Length; k++)
                        if (near[iid][k] >= 0 && band[near[iid][k]])
                            inners.Add((ip[dv[k]], inn[dv[k]], near[iid][k], Math.Min(hc[k], cov[id][near[iid][k]]), iid, icm.P[dv[k]] - icm.Offset[dv[k]] * icm.T[dv[k]]));
                }
                foreach (var (q, qn, bv, held, of, bpt) in inners)
                {
                    if (held < PokeDeep) continue;
                    var farCut = guard.Dist(bpt) >= PokeDeep;
                    // The gate: gate 1's ray reading on the posed positions (a ray along the posed inner normal meets the
                    // posed outer face within the outer's rest t + 0.01). The nearest-triangle reading is reported.
                    measured++;
                    var dir = qn.Normalized();
                    if (!tree.Hit(q - dir * (float)PokeMax, dir, tRest[id][bv] + 0.01 + PokeMax) && tree.Unsigned(q, 5) is var du && !(du <= PokeMax))
                    {
                        if (!farCut) { cutPokes++; continue; }
                        pokes++;
                        pmax = Math.Max(pmax, double.IsFinite(du) ? du : 1);
                        var key = $"{pose.Name} {Short(id)}";
                        worst[key] = worst.GetValueOrDefault(key) + 1;
                        // W1_DUMP (diagnosis only): the posed poke laid open - which inner, where at rest, how held, the reach
                        // against the first outer face along the ray (both faces, up to 0.1).
                        if (pdump is not null && pokes <= 12)
                            pdump.Append(string.Create(CultureInfo.InvariantCulture, $"    PADUMP {pose.Name} {Short(of)} under {Short(id)} at {Where(cb, bv)}: held {held:0.0000} reach {tRest[id][bv] + 0.01:0.0000} first-hit {tree.HitAt(q - dir * (float)PokeMax, dir, 0.1):0.0000} nearest face {du:0.0000}\n"));
                    }
                    var (d, n) = tree.Signed(q);
                    if (!double.IsFinite(d) || Math.Abs(d) > 0.02 || n.Dot(qn) < 0.707f) continue;
                    nearMaxA = Math.Max(nearMaxA, d);
                    if (d > PokeMax) nearPokes++;
                }
                // (Pb): the layer's own drawn vertices in the bands, off their OWN base point (the gate), and off the
                // nearest posed base surface (reported: a vertex resting beside another body part - the crotch on the thigh,
                // the hip by the hanging hand - reads that part's surface at rest, so a swing away reads as growth).
                var dvo = drawn[id];
                for (var k = 0; k < dvo.Length; k++)
                {
                    var bv = near[id][k];
                    if (bv < 0 || !band[bv]) continue;
                    var d1n = baseTree.Unsigned(fp[dvo[k]], 5);
                    if (double.IsFinite(d1n) && double.IsFinite(rest[id][k]))
                    {
                        nearMax = Math.Max(nearMax, d1n - rest[id][k]);
                        if (d1n - rest[id][k] > SeparationMax) nearSeps++;
                    }
                    var (oti, ow, orest) = own[id][k];
                    if (oti < 0) continue;
                    var posedOn = bp[ba.IndicesCcw[3 * oti]] * ow.X + bp[ba.IndicesCcw[3 * oti + 1]] * ow.Y + bp[ba.IndicesCcw[3 * oti + 2]] * ow.Z;
                    var d1 = (double)(fp[dvo[k]] - posedOn).Length();
                    sepMeasured++;
                    var grow = d1 - orest;
                    smax = Math.Max(smax, grow);
                    if (grow > SeparationMax)
                    {
                        seps++;
                        var key = string.Create(CultureInfo.InvariantCulture, $"{Short(id)} sep at {Where(cb, bv)} (rest {Math.Round(orest * 200) / 200:0.000})");
                        worst[key] = worst.GetValueOrDefault(key) + 1;
                        // W1_DUMP (diagnosis only): the separation laid open - the vertex's own skin against its base
                        // facet's corners' (bone:weight), whether its base point is one of those corners (a kept copy),
                        // and the nearest base vertex to its base point.
                        if (pdump is not null && seps <= 16)
                        {
                            var ic = CultureInfo.InvariantCulture;
                            string Sk(int[] bo, float[] we, int x) => string.Join(" ", Enumerable.Range(0, 4).Where(i => we[x * 4 + i] > 0).Select(i => string.Create(ic, $"{bo[x * 4 + i]}:{we[x * 4 + i]:0.00}")));
                            var b0 = cm.P[dvo[k]] - cm.Offset[dvo[k]] * cm.T[dvo[k]];
                            var cs3 = new[] { ba.IndicesCcw[3 * oti], ba.IndicesCcw[3 * oti + 1], ba.IndicesCcw[3 * oti + 2] };
                            var copyOf = cs3.Where(x => (cb.P[x] - b0).Length() < 1e-5f).ToArray();
                            var nv = grid.Nearest(b0);
                            pdump.Append(string.Create(ic, $"    PDUMP {pose.Name} {Short(id)} v{dvo[k]} t {cm.T[dvo[k]]:0.0000} rest {orest:0.0000} posed {d1:0.0000} at {Where(cb, bv)}; copy of {(copyOf.Length > 0 ? copyOf[0].ToString(ic) : "none")} (nearest base v{nv} off {(cb.P[nv] - b0).Length():0.00000}); skin [{Sk(cm.Bones, cm.Weights, dvo[k])}]"));
                            foreach (var x in cs3) pdump.Append(string.Create(ic, $" | v{x} [{Sk(ba.Bones, ba.Weights, x)}]"));
                            pdump.Append(string.Create(ic, $" | nearest [{Sk(ba.Bones, ba.Weights, nv)}]\n"));
                        }
                    }
                }
            }
        }
        var lt = PeopleMesh.LevelLetters[li];
        sb.Append($"  (Pa) L{lt} {poses.Count} poses ({string.Join(",", poses.Select(p => p.Name).Take(3))}...): {measured} posed inner readings in the elbow/hip bands, {pokes} pokes on the ray reading (max {F(pmax)}) => {(pokes == 0 ? "PASS" : "FAIL")}; nearest-triangle reading (reported): {nearPokes} (max {F(nearMaxA)}); held on the chart but within PokeDeep of the drawn cut (reported): {cutPokes}\n");
        sb.Append($"  (Pb) L{lt}: {sepMeasured} posed face readings in the bands, {seps} separations > {SeparationMax} off their own base point (max growth {F(smax)}) => {(seps == 0 ? "PASS" : "FAIL")}; off the nearest posed surface (reported): {nearSeps} (max {F(nearMax)})\n");
        if (worst.Count > 0) sb.Append("       worst: ").Append(string.Join(", ", worst.OrderByDescending(kv => kv.Value).Take(8).Select(kv => $"{kv.Key}:{kv.Value}"))).Append('\n');
        if (pdump is not null) sb.Append(pdump);
        return (pokes, seps, sb.ToString());
    }

    private static (int Thin, int Disagree, int MutationRed, string Lines) Gate2(Setup s, Built b, int li, ConformalBase cb)
    {
        var floor = s.Layers.Config.Layering.DeltaMin;
        var routed = b.Conformal.Where(m => m.Layered?.Conformal is not null).Select(m => m.Layered!.Conformal!)
                                .GroupBy(c => c.Asset.PieceId, StringComparer.Ordinal).Select(g => g.First()).ToList();
        var n = cb.P.Length;
        // The drawn surface's t: read with the level's drape, as ConformalLayer.Build reads it (W1-fix).
        var drape = ConformalLayer.DrapeOf(cb, new ConformalOptions());
        (int Doubly, int Thin, int Disagree) Count(ConformalBase on, string? dropped)
        {
            var e = routed.ToDictionary(c => c.Asset.PieceId, _ => new (double C, double T, double U, int H)[n], StringComparer.Ordinal);
            foreach (var c in routed)
                Parallel.For(0, n, v => e[c.Asset.PieceId][v] = ConformalLayer.Eval(c.Asset, c.Asset.PieceId == dropped ? cb : on, c.Cover, null, cb.Readings[v], drape));
            int doubly = 0, thin = 0, dis = 0;
            for (var v = 0; v < n; v++)
            {
                var covering = routed.Where(c => e[c.Asset.PieceId][v].C >= 0).Select(c => c.Asset).OrderBy(a => a.Ord).ThenBy(a => a.Ply).ToList();
                for (var i = 0; i < covering.Count; i++)
                    for (var j = i + 1; j < covering.Count; j++)
                    {
                        var (lo, hi) = (covering[i], covering[j]);
                        if (!LookAssembler.Above(hi, lo)) continue;
                        if (dropped is not null && lo.PieceId != dropped) continue;
                        doubly++;
                        if (e[hi.PieceId][v].T - e[lo.PieceId][v].T < floor - 1e-9) thin++;
                        if (e[hi.PieceId][v].U < e[lo.PieceId][v].T - 1e-6) dis++;
                    }
            }
            return (doubly, thin, dis);
        }
        var (doubly, thinN, disN) = Count(cb, null);
        var sb = new StringBuilder($"  (2) L{PeopleMesh.LevelLetters[li]}: {doubly} doubly covered, step < {floor}: {thinN}, disagree: {disN} => {(thinN + disN == 0 ? "PASS" : "FAIL")}\n");
        var mutRed = 0;
        if (routed.Count > 1)
        {
            var drop = routed.Select(c => c.Asset).OrderBy(a => a.Ord).ThenBy(a => a.Ply).First();
            var mutLook = cb.Look with { Layers = cb.Look.Layers.Where(l => l.PieceId != drop.PieceId).ToList() };
            var mb = new ConformalBase
            {
                Kit = cb.Kit, Body = cb.Body, Look = mutLook, Geo = cb.Geo, Canon = cb.Canon, Arrays = cb.Arrays, Unit = cb.Unit, P = cb.P, N = cb.N,
                Hosts = cb.Hosts, Readings = cb.Readings, MeanEdge = cb.MeanEdge, Reach = cb.Reach, Detail = cb.Detail, DetailParts = cb.DetailParts,
            };
            var (mp, mt, md) = Count(mb, drop.PieceId);
            mutRed = mt + md;
            sb.Append($"  (2m) L{PeopleMesh.LevelLetters[li]} MUTATION: {Short(drop.PieceId)} dropped from the stack: {mp} pairs, thin {mt}, disagree {md} => {(mutRed > 0 ? "RED (as it must be)" : "GREEN (NOT caught)")}\n");
        }
        else mutRed = 1;
        return (thinN, disN, mutRed, sb.ToString());
    }

    /// <summary>Gate (7): every people's fit compiles to a non-empty keep-out cell set, and a target naming nothing is a notice.
    /// Read on the spike's seed rows when W1_SEED_FITS names their folder (review2 N-S2-8), else on the shipped rows.</summary>
    private static string KeepOutRow(Setup s, List<string> red, List<string> routed)
    {
        var sb = new StringBuilder("==== (7) keep-outs: every people's fit, compiled\n");
        var cat = PeopleShipped.Catalog.Value;
        // WHICH ROWS ARE THE GATE (review2 N-S2-8, the orchestrator's decision on request W1-2, option b): W1 judges (7) on the
        // spike's seed rows (SPIKE-W's gear-fit-*.json, the rows the plan says seed D0), read from the folder W1_SEED_FITS
        // names and compiled by the very call the shipped rows use, because gate (7) asks whether the CODE path compiles a
        // people's fit to cells, and three peoples ship no rule yet. The shipped rows are still compiled and printed; their
        // emptiness is D0's data (D0's done-when re-checks them), so with the seed folder set it is listed as routed, never
        // dropped. Without the folder the shipped rows stay the gate, as before, so nothing turns green by leaving it out.
        var seedDir = System.Environment.GetEnvironmentVariable("W1_SEED_FITS");
        var onSeeds = !string.IsNullOrEmpty(seedDir);
        sb.Append(onSeeds ? $"  the gate reads the spike's seed rows in {seedDir} (N-S2-8); the shipped rows are printed, an empty one routed to D0\n"
                          : "  the gate reads the shipped rows (W1_SEED_FITS not set)\n");
        foreach (var race in AllRaces.Where(r => r != KitCatalog.Planoman))
        {
            var fit = s.Layers.Config.Fit.GetValueOrDefault(race);
            if (fit is null) { sb.Append($"  {race}: NO FIT => FAIL\n"); (onSeeds ? routed : red).Add($"(7) {race}: no shipped fit"); continue; }
            var build = RaceTree.BuildsOf(cat, race).Keys.First();
            var head = RaceTree.HeadsOf(cat, race)[0];
            var geo = LayerGeometry.Base(s.Kit, race, build, head);
            var canon = LayerGeometry.Canon(s.Kit, race, build, head);
            var total = 0;
            foreach (var k in fit.KeepOuts) total += AssetField.KeepOutCells(k.Of, s.Layers.Config, s.Kit, race, geo, canon, out _).Count;
            sb.Append($"  {race} shipped: {fit.KeepOuts.Count} rules, {total} cells => {(total > 0 ? "PASS" : onSeeds ? "EMPTY (routed to D0, N-S2-8)" : "FAIL")}\n");
            if (total == 0) (onSeeds ? routed : red).Add($"(7) {race}: the shipped keep-out set is empty (D0's data)");
        }
        if (onSeeds)
            foreach (var race in AllRaces.Where(r => r != KitCatalog.Planoman))
            {
                var path = System.IO.Path.Combine(seedDir!, $"gear-fit-{race}.json");
                if (!System.IO.File.Exists(path)) { sb.Append($"  (7s) {race}: no seed file => FAIL\n"); red.Add($"(7s) {race}: no seed file"); continue; }
                using var doc = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(path));
                var ofs = doc.RootElement.TryGetProperty("fit", out var f) && f.TryGetProperty("keepOuts", out var ks)
                    ? ks.EnumerateArray().Select(k => k.GetProperty("of").GetString() ?? "").ToList() : new List<string>();
                var build = RaceTree.BuildsOf(cat, race).Keys.First();
                var head = RaceTree.HeadsOf(cat, race)[0];
                var geo = LayerGeometry.Base(s.Kit, race, build, head);
                var canon = LayerGeometry.Canon(s.Kit, race, build, head);
                var total = ofs.Sum(o => AssetField.KeepOutCells(o, s.Layers.Config, s.Kit, race, geo, canon, out _).Count);
                sb.Append($"  (7s) {race} on the spike's seed rows: {ofs.Count} rules, {total} cells => {(total > 0 ? "PASS" : "FAIL")}\n");
                if (total == 0) red.Add($"(7s) {race}: the seed rows compile to an empty keep-out set");
            }
        var vb = RaceTree.BuildsOf(cat, "versyn").Keys.First();
        var vh = RaceTree.HeadsOf(cat, "versyn")[0];
        var bogus = AssetField.KeepOutCells("group:nosuchfeature", s.Layers.Config, s.Kit, "versyn", LayerGeometry.Base(s.Kit, "versyn", vb, vh),
                                            LayerGeometry.Canon(s.Kit, "versyn", vb, vh), out var why);
        var caught = bogus.Count == 0 && !string.IsNullOrEmpty(why);
        sb.Append($"  mutation group:nosuchfeature: {bogus.Count} cells, reason '{why}' => {(caught ? "RED (as it must be)" : "GREEN (NOT caught)")}\n");
        if (!caught) red.Add("(7m) the empty-target mutation was not caught");
        return sb.ToString();
    }

    private static (Vector3[] P, int[] T) Soup(IEnumerable<PieceMesh> meshes, int li, float unit)
    {
        var p = new List<Vector3>(); var t = new List<int>();
        foreach (var m in meshes)
        {
            var a = m.LevelArrays(li);
            var off = p.Count;
            p.AddRange(a.Positions.Select(x => x / unit));
            t.AddRange(a.IndicesCcw.Select(i => i + off));
        }
        return (p.ToArray(), t.ToArray());
    }

    private static string Short(string id) => id.Replace("chestplate.heavy.", "").Replace("leggings.heavy.", "");

    // =================================================================================================================
    // The fixture
    // =================================================================================================================

    internal sealed class Built
    {
        public required LookRecipe Look { get; init; }
        public required BaseMesh Base { get; init; }
        public required IReadOnlyList<PieceMesh> Conformal { get; init; }
        public required List<int> Levels { get; init; }
        public required List<string> Notices { get; init; }
    }

    internal sealed class Setup
    {
        public required GearDetailsConfig Details { get; init; }
        public required GearLayersCatalog Layers { get; init; }
        public required LookContext Ctx { get; init; }
        public required LookAssembler Asm { get; init; }
        public required PeopleKit Kit { get; init; }
        public required PieceBuilder Builder { get; init; }
        public required BodyConfig Cfg { get; init; }
        public required ParallelOptions Par { get; init; }

        public static Setup Create(ParallelOptions par)
        {
            // The shipped gear-layers.json and every people's shipped fit, with AR1a's toy outfits (the shipped outfit files are
            // empty scaffolds until the archetype rows, AW-*, so the toy heavy figure is the one layered figure there is;
            // the spike measured the same figure).
            var details = LayeredBench.Details.Value;
            var fits = AllRaces.Where(r => r != KitCatalog.Planoman)
                               .ToDictionary(r => r, r => File.ReadAllText(Path.Combine(Env.Root, "Definitions.JSON", $"{GearLayersConfig.FitPrefix}{r}.json")));
            var layers = LayeredBench.Catalog(new Dictionary<string, string> { ["toy"] = File.ReadAllText(LayeredBench.ToyOutfits) }, fits);
            var ctx = PeopleShipped.Context.Value.WithPaths(GearPathMode.Layered, HeldPathMode.Legacy, details, layers);
            var asm = new LookAssembler(PeopleShipped.Catalog.Value, PeopleShipped.Config.Value, PeopleShipped.Palette.Value,
                                        PeopleShipped.Npc.Value.Muted, ctx.Gear.SlotCodes, par) { Details = details, Layers = layers.Config };
            return new Setup
            {
                Details = details!, Layers = layers, Ctx = ctx, Asm = asm, Kit = PeopleShipped.Kit.Value, Builder = PeopleShipped.Builder.Value,
                Cfg = PeopleShipped.Config.Value, Par = par,
            };
        }

        /// <summary>A player look in the given slots' weight outfits at T1 (the spike's LookOf: the outfit word is the item's
        /// subtype, as the route table reads it; the material is the outfit row's base material, else steel).</summary>
        public LookRecipe Look(string race, (string Slot, string Weight)[] slots, int tier = 1)
        {
            var eq = new EquipmentManager();
            foreach (var (slot, outfit) in slots)
            {
                var material = Layers.Config.Outfits.TryGetValue(slot, out var rows) && rows.TryGetValue(outfit, out var row) && row.BaseMaterial != "item" ? row.BaseMaterial : "steel";
                eq.Slots[slot] = new EquipmentItem
                {
                    ItemId = $"preview:{slot}:{outfit}:{tier}:{material}", Name = "Preview", Tier = tier, Rarity = "common", Slot = slot, Defense = 0,
                    ItemType = "armor", Subtype = outfit, Tags = new List<string>(),
                };
            }
            return PlayerLook.For(eq, new PlayerLookState(null, race), Ctx);
        }

        /// <summary>The look meshed at LOD0-LOD2, LOD-H and LOD-V (base body and formed pieces; the formed pieces at LOD-H),
        /// then given its conformal surfaces. <paramref name="tier"/> is the outfits' tier (W1's gates read T1; the toy
        /// layer test reads every tier, request W2-3).</summary>
        public Built BuildAll(string race, (string Slot, string Weight)[] slots, int tier = 1)
        {
            var look = Look(race, slots, tier);
            var bm = Asm.MeshBase(Kit, look.Race, look.Build, look.Head);
            var h = LevelVariant.For(GearGrammar.DetailLevel.LodH, Details.Levels);
            var v = LevelVariant.For(GearGrammar.DetailLevel.LodV, Details.Levels);
            Asm.MeshLevel(bm, "h", Kit.BaseRecipe(look.Race, look.Build, look.Head, h));
            Asm.MeshLevel(bm, "v", Kit.BaseRecipe(look.Race, look.Build, look.Head, v));
            var notices = new List<string>();
            var meshes = LayeredMeshing.MeshesOf(look, Asm, Builder, Kit, Layers, Details, h, notices, out _);
            var c = Asm.Conformal(look, bm, meshes, Kit, Layers, notices);
            return new Built { Look = look, Base = bm, Conformal = c, Levels = [0, 1, 2, 3, 4], Notices = notices };
        }
    }

    /// <summary>
    /// THE CUT GUARD of gates (1r) and (Pa) (W1-fix attempt 5): an outer layer's DRAWN cut line at rest, as base points (each
    /// cut vertex less its offset), sampled every <see cref="Step"/> along every cut segment; <see cref="Dist"/> is a base
    /// point's distance to the nearest sample (within half a step of the exact segment distance).
    /// </summary>
    private sealed class CutGuard
    {
        private const float Step = 0.002f;
        // Cells of PokeDeep: a point within PokeDeep of a sample lies in its own cell or a neighbour, so the search is the
        // 27 cells around it and never an unbounded ring walk (the first run of this guard walked rings out to far points).
        private const float Cell = (float)PokeDeep;
        private readonly Dictionary<(int, int, int), List<Vector3>> _bins = new();

        public CutGuard(ConformalMesh cm)
        {
            Vector3 B(int x) => cm.P[x] - cm.Offset[x] * cm.T[x];
            foreach (var (a, b) in cm.Cut)
            {
                var (pa, pb) = (B(a), B(b));
                var n = Math.Max(1, (int)Math.Ceiling((pb - pa).Length() / Step));
                for (var i = 0; i <= n; i++)
                {
                    var q = pa.Lerp(pb, (float)i / n);
                    var k = Key(q);
                    if (!_bins.TryGetValue(k, out var l)) _bins[k] = l = new List<Vector3>();
                    l.Add(q);
                }
            }
        }

        private static (int, int, int) Key(Vector3 p) => ((int)Math.Floor(p.X / Cell), (int)Math.Floor(p.Y / Cell), (int)Math.Floor(p.Z / Cell));

        /// <summary>The distance to the nearest cut sample when it is under one cell (PokeDeep); otherwise +infinity, which
        /// every caller reads only as "at least PokeDeep away".</summary>
        public double Dist(Vector3 p)
        {
            var (x, y, z) = Key(p);
            var best = double.PositiveInfinity;
            for (var i = -1; i <= 1; i++)
                for (var j = -1; j <= 1; j++)
                    for (var k = -1; k <= 1; k++)
                        if (_bins.TryGetValue((x + i, y + j, z + k), out var l))
                            foreach (var q in l) best = Math.Min(best, (q - p).Length());
            return best < Cell ? best : double.PositiveInfinity;
        }
    }

    /// <summary>A triangle soup's nearest triangle to a point (a uniform grid over centroids, rings out to three 0.01 cells):
    /// the signed distance along that triangle's normal, and the normal; NaN when none lies within reach (the spike's).</summary>
    private sealed class TriIndex
    {
        private readonly Vector3[] _p;
        private readonly int[] _t;
        private readonly Dictionary<(int, int, int), List<int>> _bins = new();
        private const float Cell = 0.01f;

        public TriIndex(Vector3[] p, int[] t)
        {
            _p = p; _t = t;
            // Each triangle is filed in EVERY cell its bounding box overlaps (W1-fix attempt 4), never at its centroid alone:
            // at LOD1-2 a facet is up to 0.12 across, so its centroid lies farther than the searched rings from a point ON it,
            // and the queries below read "no face" over a drawn face (gates15: Solteria's LOD2 hauberk, a face 0 away read
            // as NaN). Filed by box, every query is exact within its reach.
            for (var i = 0; i < t.Length / 3; i++)
            {
                var (a, b, c) = (p[t[3 * i]], p[t[3 * i + 1]], p[t[3 * i + 2]]);
                var (x0, y0, z0) = Key(new Vector3(Math.Min(a.X, Math.Min(b.X, c.X)), Math.Min(a.Y, Math.Min(b.Y, c.Y)), Math.Min(a.Z, Math.Min(b.Z, c.Z))));
                var (x1, y1, z1) = Key(new Vector3(Math.Max(a.X, Math.Max(b.X, c.X)), Math.Max(a.Y, Math.Max(b.Y, c.Y)), Math.Max(a.Z, Math.Max(b.Z, c.Z))));
                for (var x = x0; x <= x1; x++)
                    for (var y = y0; y <= y1; y++)
                        for (var z = z0; z <= z1; z++)
                        {
                            if (!_bins.TryGetValue((x, y, z), out var l)) _bins[(x, y, z)] = l = new List<int>();
                            l.Add(i);
                        }
            }
        }

        private static (int, int, int) Key(Vector3 q) => ((int)Math.Floor(q.X / Cell), (int)Math.Floor(q.Y / Cell), (int)Math.Floor(q.Z / Cell));

        public (double D, Vector3 N) Signed(Vector3 q)
        {
            var (d, n, _) = SignedTri(q);
            return (d, n);
        }

        /// <summary>The EXACT unsigned distance to the nearest triangle whose centroid bin lies within <paramref name="rings"/>
        /// cells (NaN for none): the hole and separation checks read it (no first-ring stop).</summary>
        public double Unsigned(Vector3 q, int rings)
        {
            var (x, y, z) = Key(q);
            var best = double.MaxValue;
            for (var i = -rings; i <= rings; i++)
                for (var j = -rings; j <= rings; j++)
                    for (var k = -rings; k <= rings; k++)
                    {
                        if (!_bins.TryGetValue((x + i, y + j, z + k), out var l)) continue;
                        foreach (var ti in l)
                        {
                            // A zero-area triangle makes Closest divide by zero; its NaN must not poison the minimum
                            // (Math.Min returns NaN): W1-fix measurement 8 read every hole at the arm root that way.
                            var dd = (Closest(q, _p[_t[3 * ti]], _p[_t[3 * ti + 1]], _p[_t[3 * ti + 2]]) - q).LengthSquared();
                            if (dd < best) best = dd;
                        }
                    }
            return best == double.MaxValue ? double.NaN : Math.Sqrt(best);
        }

        /// <summary>Whether the ray from <paramref name="o"/> along unit <paramref name="dir"/> meets a triangle within
        /// <paramref name="reach"/> (Moller-Trumbore, both faces; every bin the segment's box touches, padded one cell; each
        /// triangle is filed in every bin its box overlaps).</summary>
        public bool Hit(Vector3 o, Vector3 dir, double reach)
        {
            var e = o + dir * (float)reach;
            var (x0, y0, z0) = Key(new Vector3(Math.Min(o.X, e.X), Math.Min(o.Y, e.Y), Math.Min(o.Z, e.Z)));
            var (x1, y1, z1) = Key(new Vector3(Math.Max(o.X, e.X), Math.Max(o.Y, e.Y), Math.Max(o.Z, e.Z)));
            for (var i = x0 - 1; i <= x1 + 1; i++)
                for (var j = y0 - 1; j <= y1 + 1; j++)
                    for (var k = z0 - 1; k <= z1 + 1; k++)
                    {
                        if (!_bins.TryGetValue((i, j, k), out var l)) continue;
                        foreach (var ti in l)
                        {
                            var a = _p[_t[3 * ti]];
                            var e1 = _p[_t[3 * ti + 1]] - a;
                            var e2 = _p[_t[3 * ti + 2]] - a;
                            var pv = dir.Cross(e2);
                            var det = e1.Dot(pv);
                            if (Math.Abs(det) < 1e-12f) continue;
                            var inv = 1f / det;
                            var tv = o - a;
                            var u = tv.Dot(pv) * inv;
                            if (u < -1e-5f || u > 1 + 1e-5f) continue;
                            var qv = tv.Cross(e1);
                            var w = dir.Dot(qv) * inv;
                            if (w < -1e-5f || u + w > 1 + 1e-5f) continue;
                            var t = e2.Dot(qv) * inv;
                            if (t >= 0 && t <= reach) return true;
                        }
                    }
            return false;
        }

        /// <summary>The distance along the ray to the first triangle it meets within <paramref name="reach"/> (both faces;
        /// NaN for none): the W1_DUMP diagnosis of a ray poke reads it.</summary>
        public double HitAt(Vector3 o, Vector3 dir, double reach)
        {
            if (!Hit(o, dir, reach)) return double.NaN;
            double lo = 0, hi = reach;
            for (var it = 0; it < 24; it++) { var m = (lo + hi) / 2; if (Hit(o, dir, m)) hi = m; else lo = m; }
            return hi;
        }

        /// <summary><see cref="Signed"/> with the nearest triangle's index (-1 for none; the W1_DUMP diagnosis reads it).</summary>
        public (double D, Vector3 N, int Tri) SignedTri(Vector3 q)
        {
            var (x, y, z) = Key(q);
            var best = double.MaxValue;
            var bi = -1;
            Vector3 bc = default;
            // W1_EXACT_NEAREST=1: every centroid bin within three cells is searched and the TRUE nearest triangle taken (the
            // spike's search stopped at the first ring that held a centroid, which on a strongly curved band can pick a
            // neighbour of the nearest triangle and read a point under the surface as standing out of it).
            var exact = System.Environment.GetEnvironmentVariable("W1_EXACT_NEAREST") == "1";
            for (var r = exact ? 3 : 1; r <= 3 && bi < 0; r++)
                for (var i = -r; i <= r; i++)
                    for (var j = -r; j <= r; j++)
                        for (var k = -r; k <= r; k++)
                        {
                            if (!_bins.TryGetValue((x + i, y + j, z + k), out var l)) continue;
                            foreach (var ti in l)
                            {
                                var cp = Closest(q, _p[_t[3 * ti]], _p[_t[3 * ti + 1]], _p[_t[3 * ti + 2]]);
                                var d = (cp - q).LengthSquared();
                                if (d < best) { best = d; bi = ti; bc = cp; }
                            }
                        }
            if (bi < 0) return (double.NaN, Vector3.Zero, -1);
            var a = _p[_t[3 * bi]];
            var nrm = (_p[_t[3 * bi + 1]] - a).Cross(_p[_t[3 * bi + 2]] - a).Normalized();
            return ((q - bc).Dot(nrm), nrm, bi);
        }

        private static Vector3 Closest(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            // Ericson, Real-Time Collision Detection 5.1.5.
            var ab = b - a; var ac = c - a; var ap = p - a;
            float d1 = ab.Dot(ap), d2 = ac.Dot(ap);
            if (d1 <= 0 && d2 <= 0) return a;
            var bp = p - b; float d3 = ab.Dot(bp), d4 = ac.Dot(bp);
            if (d3 >= 0 && d4 <= d3) return b;
            var vc = d1 * d4 - d3 * d2;
            if (vc <= 0 && d1 >= 0 && d3 <= 0) return a + ab * (d1 / (d1 - d3));
            var cp = p - c; float d5 = ab.Dot(cp), d6 = ac.Dot(cp);
            if (d6 >= 0 && d5 <= d6) return c;
            var vb = d5 * d2 - d1 * d6;
            if (vb <= 0 && d2 >= 0 && d6 <= 0) return a + ac * (d2 / (d2 - d6));
            var va = d3 * d6 - d5 * d4;
            if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0) return b + (c - b) * ((d4 - d3) / (d4 - d3 + (d5 - d6)));
            var den = 1 / (va + vb + vc);
            return a + ab * (vb * den) + ac * (vc * den);
        }
    }
}
