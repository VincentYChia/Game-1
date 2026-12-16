using System.Reflection;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// THE PLACEMENT WRITER (ARfix2, the armor code fix slot: requests AR/2, AR/4 and AR/3; PGS 14.1.4's ARfix2 row as FOLD 5.3
/// amends it). LookOutfit.LayerPlacementOf (Core) writes what every layered piece stands on into its Param, through the rules
/// StrataPlacer now owns (every station kept, the envelope keys, the hang's station under its hanger, a strap's seat
/// stations, request AR/4's hinges), and the composer measures each asset's proud face detail so what lies above clears it.
/// AR2a's <c>LayerBuilderTests.WriterAgrees</c> holds the writer equal to the bench on the toy heavy chest at T2; these cases
/// hold it on the WHOLE toy figure at every tier, and check each new rule on BUILT geometry, each with the fixture that
/// turns it red:
/// <list type="bullet">
/// <item>the strap's seats are the builder's own reading (Core's port against LayerBuilder's, by reflection), and the
/// cuirass's flank straps lie on the stack under them (red: the same strap with no station, built at skin level);</item>
/// <item>a toe cap's coverage is the cells the builder cuts it to, and it stands on its sabaton (red: no coverage, built
/// over bare skin, as before);</item>
/// <item>the face reach's size law is the emitters' (DetailBuilder.Emitters' traits, kind for kind);</item>
/// <item>request AR/3's footprint row: a tabard over a plate D116 leaves DRAWN stands at least half its delta over every
/// ridge of the plate the reach law describes (red: the plate's reach taken away, the tabard built as before); the built
/// ridges that stand past their row's declared height are a system finding gated as an Armor=Gate case
/// (APlatesRidgesStandWithinTheirReach, request ARfix2-1).</item>
/// </list>
/// </summary>
public class PlacementWriterTests
{
    private readonly ITestOutputHelper _out;

    public PlacementWriterTests(ITestOutputHelper output) => _out = output;

    private static readonly string[] Slots = ["chestplate", "helmet", "gauntlets", "leggings", "boots"];

    /// <summary>The toy heavy figure head to toe at a tier, its pieces finished ONCE through LookOutfit.Finish (the
    /// writer), as PlayerLook finishes a look.</summary>
    private static IReadOnlyList<LookPiece> Finished(int tier)
    {
        var c = LayeredBench.Toy;
        var ctx = LayeredBench.Ctx(c);
        var worn = new List<LookPiece>();
        foreach (var slot in Slots) worn.AddRange(GearLook.For(LayeredBench.Preview(slot, "heavy", tier, "iron"), slot, ctx).Pieces);
        return PeopleShipped.Finish(worn, "standard", ctx);
    }

    /// <summary>Where two Params first differ, for the failure line.</summary>
    private static string FirstDifference(string want, string got)
    {
        var i = 0;
        while (i < want.Length && i < got.Length && want[i] == got[i]) i++;
        static string Around(string s, int at) => s.Length == 0 ? "(empty)" : s.Substring(Math.Max(0, at - 30), Math.Min(s.Length, at + 50) - Math.Max(0, at - 30));
        return $"at char {i}: bench '...{Around(want, i)}...' writer '...{Around(got, i)}...'";
    }

    // ---- request AR/2 and AR/4: the writer is the bench on the whole figure ------------------------------------------

    /// <summary>
    /// Every layered piece of the toy heavy figure head to toe, at every tier, carries exactly the placement the bench
    /// writes (stations of every kind, the envelope, the hang station, the strap seats, the hinges with their lower-hang
    /// term). NOT VACUOUS: every kind that stands on what is under it carries stations here (the old writer cleared a round
    /// stack's and wrote none for a band, a lame stack, a hang or a strap), and the figure holds each of those kinds.
    /// </summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void TheWriterIsTheBenchOnTheWholeToyFigure(int tier)
    {
        var c = LayeredBench.Toy;
        var finished = Finished(tier).Where(p => p.Source is not null).ToList();
        var stationed = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var problems = new List<string>();
        foreach (var p in finished)
        {
            var inst = p.Source!.Instance;
            var want = LayeredBench.Placement(p.Source.Look!, inst, c.Config);
            var text = want.Format();
            if (text != p.Param) problems.Add($"{p.PieceId} ({inst.Kind}): {FirstDifference(text, p.Param)}");
            stationed[inst.Kind] = stationed.GetValueOrDefault(inst.Kind) + (want.Stations.Count > 0 ? 1 : 0);
        }
        _out.WriteLine($"T{tier}: {finished.Count} layered pieces; with stations by kind: {string.Join(", ", stationed.Select(kv => $"{kv.Key} {kv.Value}"))}");
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        foreach (var kind in new[] { "shell", "patch", "cop", "lames", "band", "hang", "strap" })
            Assert.True(stationed.GetValueOrDefault(kind) > 0, $"T{tier}: no {kind} of the toy figure carries a station; the agreement says nothing about it");
    }

    // ---- request AR/2 item 2: a strap's seats ----------------------------------------------------------------------

    /// <summary>LayerBuilder's own reading of a strap's or a drape's seats (its private <c>FormBuilder.Seats</c>, reached by
    /// reflection so the test reads the builder itself, never a third copy).</summary>
    private static List<(string, double, double)> BuilderSeats(LayerInstance a, GearLayersCatalog c)
    {
        var fb = typeof(LayerBuilder).GetNestedType("FormBuilder", BindingFlags.NonPublic)
                 ?? throw new InvalidOperationException("LayerBuilder.FormBuilder is gone; the strap's seats have one builder");
        var builder = Activator.CreateInstance(fb, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                                               [a, new LayerPlacement([], [], [], 0), LayeredBench.Body, PeopleShipped.Kit.Value, c, LayeredBench.Details.Value], null)!;
        var seats = fb.GetMethod("Seats", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? throw new InvalidOperationException("FormBuilder.Seats is gone");
        return (List<(string, double, double)>)seats.Invoke(builder, null)!;
    }

    /// <summary>
    /// StrataPlacer.Seats, the writer's port of the builder's seat reading, gives the builder's very seats, to the bit, for
    /// the toy figure's composed straps and for every strap and drape archetype the shipped gear-layers.json types (each
    /// side of a sided one): explicit {part, s, theta} seats, region and sub-arc selectors, seam seats, landmark words and
    /// another asset's edge. A drift in either copy is red here, never a strap seated where the builder does not lay it.
    /// </summary>
    [Fact]
    public void TheSeatsAreTheBuildersOwn()
    {
        var c = LayeredBench.Toy;
        var look = LayeredBench.HeavyLook(2);
        var template = look.Layers.First(l => l.Kind == "strap");
        var cases = new List<LayerInstance>(look.Layers.Where(l => l.Kind is "strap" or "drape"));
        foreach (var (id, arch) in c.Config.Assets.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (arch.Kind is not ("strap" or "drape")) continue;
            var ids = id.EndsWith(".X", StringComparison.Ordinal) ? new[] { id[..^1] + "R", id[..^1] + "L" } : new[] { id };
            foreach (var sided in ids)
                cases.Add(template with { AssetId = sided, PieceId = $"fixture.{sided}", Kind = arch.Kind, Params = (JsonObject)arch.Geometry.DeepClone() });
        }
        var seen = 0;
        foreach (var a in cases)
        {
            var core = StrataPlacer.Seats(a, c.Config).ToList();
            var builder = BuilderSeats(a, c);
            _out.WriteLine($"{a.AssetId} ({a.Kind}): {core.Count} seats: {string.Join(" ", core.Select(x => $"{x.Part}:{x.S:0.###}@{x.Theta:0.#}"))}");
            Assert.Equal(builder, core.Select(x => (x.Part, x.S, x.Theta)).ToList());
            seen += core.Count;
        }
        Assert.True(cases.Count >= 8 && seen >= 16, $"only {cases.Count} straps and drapes with {seen} seats were read");
    }

    /// <summary>The points a strap's loft is laid through (its <c>ctrl</c>), as the builder made them from a placement.</summary>
    private static List<Vector3> StrapPoints(LayeredLook look, LayerInstance strap, GearLayersCatalog c, LayerPlacement place)
    {
        var built = LayeredBench.Build(look, strap, c, place);
        var form = built.Forms.Pieces.SelectMany(p => p.Forms).First(f => f.Id == $"{strap.PieceId}.{strap.Kind}");
        return ((JsonArray)form.Json["ctrl"]!).Select(n => new Vector3((float)n![0]!.GetValue<double>(), (float)n[1]!.GetValue<double>(), (float)n[2]!.GetValue<double>())).ToList();
    }

    /// <summary>
    /// The toy chest's flank straps (trim.strap.X over seam.side.X) lie ON the stack under them: each point of the strap's
    /// loft stands out from where the bare body would put it by at least the t under the strap there (StrataPlacer.TClear, the
    /// arming coat, the hauberk and the cuirass's flank), less a thousandth for the keys' three decimals. The fixture: the
    /// same strap built with no station, as the writer left it before (the builder then reads the bare body), stands nothing
    /// out, so the row is red on it.
    /// </summary>
    [Fact]
    public void TheFlankStrapsLieOnTheStackUnderThem()
    {
        var c = LayeredBench.Toy;
        var look = LayeredBench.HeavyLook(2);
        var straps = look.Layers.Where(l => l.Kind == "strap").ToList();
        Assert.NotEmpty(straps);
        foreach (var strap in straps)
        {
            var seats = StrataPlacer.Seats(strap, c.Config);
            // The builder's points: each seat, with five between two seats on one part (LayerBuilder's Strap).
            var at = new List<(string Part, double S, double Theta)>();
            for (var i = 0; i < seats.Count; i++)
            {
                if (i > 0 && seats[i - 1].Part == seats[i].Part)
                    for (var q = 1; q < 6; q++)
                    {
                        var f = q / 6.0;
                        // LayerBuilder's LerpAngle: the short way round, wrapped into [0, 360).
                        var d = ((seats[i].Theta - seats[i - 1].Theta) % 360 + 540) % 360 - 180;
                        at.Add((seats[i].Part, seats[i - 1].S + (seats[i].S - seats[i - 1].S) * f, ((seats[i - 1].Theta + d * f) % 360 + 360) % 360));
                    }
                at.Add(seats[i]);
            }
            var seated = StrapPoints(look, strap, c, LayeredBench.Placement(look, strap, c.Config));
            var bare = StrapPoints(look, strap, c, new LayerPlacement([], [], [], 0));
            Assert.Equal(at.Count, seated.Count);
            var worst = double.MaxValue;
            var most = 0.0;
            for (var i = 0; i < at.Count; i++)
            {
                var under = StrataPlacer.TClear(look, at[i].Part, at[i].S, at[i].Theta, strap.Ord, strap.Ply);
                var lift = (seated[i] - bare[i]).Length();
                worst = Math.Min(worst, lift - under);
                most = Math.Max(most, under);
            }
            _out.WriteLine($"{strap.PieceId}: {at.Count} points; the stack under it up to {most:0.0000}; lift less stack, worst {worst:0.0000}");
            Assert.True(most > 0.02, $"{strap.PieceId}: the stack under the flank strap is only {most:0.0000}: the case does not read the cuirass");
            Assert.True(worst >= -0.001, $"{strap.PieceId}: a point of the strap stands {-worst:0.0000} inside the stack under it");
            // The fixture is the stationless strap itself: its lift is 0 by construction, so with the stack over 0.02 (just
            // asserted) the row is red on it by more than 0.019.
        }
    }

    // ---- request AR/2 item 4: a POINT cop ----------------------------------------------------------------------------

    /// <summary>
    /// The toe caps (cop.toe.X at TOE.X) are composed with the coverage the builder cuts them to (LayerBuilder.PointCopCells,
    /// read with the coverage taken away), so Core and the builder agree; with it the writer gives each a station on its
    /// foot, and the builder stands the cap on the sabaton: no "built over bare skin" notice, and its shell's t at least the
    /// sabaton's t under it plus its own crown. The fixture: the same cap with its coverage taken away (the composer's old
    /// output) is built over bare skin and says so.
    /// </summary>
    [Fact]
    public void AToeCapCoversWhatTheBuilderCutsAndStandsOnItsSabaton()
    {
        var c = LayeredBench.Toy;
        var look = LayeredBench.HeavyLook(2);
        var caps = look.Layers.Concat(look.Outfits.SelectMany(o => o.Layers)).Where(l => l.AssetId.StartsWith("cop.toe.", StringComparison.Ordinal))
                              .GroupBy(l => l.PieceId).Select(g => g.First()).ToList();
        Assert.Equal(2, caps.Count);
        foreach (var cap in caps)
        {
            // Row FX-3 (request FX-3-4): the cap's reach is the row kinds.cop.point, read by ONE reader
            // (StrataPlacer.PointCopCell) for both homes, so the builder reads it through the loaded config; with no config
            // there is no row, so no cell (G4: never a built-in reach).
            Assert.Null(LayerBuilder.PointCopCells(cap with { Cover = [] }));
            var cells = LayerBuilder.PointCopCells(cap with { Cover = [] }, c.Config);
            Assert.NotNull(cells);
            Assert.Equal(cells, cap.Cover.ToList());
            var place = LayeredBench.Placement(look, cap, c.Config);
            var foot = cells![0].Part;
            Assert.Contains(place.Stations, st => st.Part == foot);
            var built = LayeredBench.Build(look, cap, c, place);
            Assert.DoesNotContain(built.Notices, n => n.Contains("bare skin", StringComparison.Ordinal));
            var shell = built.Forms.Pieces.SelectMany(p => p.Forms).First(f => f.Kind == KitFormKind.Shell);
            var t = shell.Keys.Max(k => k.V);
            var under = place.Stations.Where(st => st.Part == foot).Max(st => st.Keys.Max(k => k.T)) - cap.Profile.Delta;
            _out.WriteLine($"{cap.PieceId}: cover {LayerCoverage.Text(cap.Cover)}; shell t {t:0.0000}; keys less delta {under:0.0000}; crown {cap.Profile.Crown}");
            Assert.True(t >= cap.Profile.Crown + cap.Profile.Delta + 0.005, $"{cap.PieceId}: its shell stands {t:0.0000}, no higher than over bare skin");
            // The fixture: the old composer's empty coverage, built from the old writer's empty placement.
            var old = cap with { Cover = [] };
            var oldBuilt = LayeredBench.Build(look, old, c, new LayerPlacement([], [], [], 0));
            Assert.Contains(oldBuilt.Notices, n => n.Contains("bare skin", StringComparison.Ordinal));
        }
    }

    // ---- request AR/3: the face reach ---------------------------------------------------------------------------------

    /// <summary>
    /// The face reach's size law is the emitters' own: for every kind StrataPlacer.FaceSizeKeys lists, the size keys equal
    /// DetailBuilder.Emitters' registered traits, in order; and every module row of the shipped detail library that binds a
    /// FACE and is GEOMETRY at a people level (StrataPlacer.StandsAsGeometry, the predicate the reach itself applies) is
    /// listed. A kind added or re-keyed in either place without the other is red here. WHY THE FILTER (request P0-8-5, W4):
    /// an INK-only module stands nothing up, so ProudHeight reads no size law for it, and the held track's INK-only
    /// lamination bands (<c>w.lamination</c>, bind face, INK at every level) turned the sweep red for a law nothing reads.
    /// The skipped INK-only face kinds are printed.
    /// </summary>
    [Fact]
    public void TheFaceReachLawIsTheEmittersOwn()
    {
        foreach (var (kind, keys) in StrataPlacer.FaceSizeKeys)
        {
            var traits = DetailBuilder.Emitters.TraitsOf(kind);
            Assert.True(traits is not null, $"{kind}: no emitter is registered for it");
            Assert.Equal(traits!.SizeKeys, keys);
        }
        var problems = FaceKindsWithoutALaw(LayeredBench.Details.Value.Modules, out var faceKinds, out var inkOnly);
        _out.WriteLine($"face-binding geometry kinds in the library: {string.Join(", ", faceKinds)}; INK-only face kinds (no law needed): {string.Join(", ", inkOnly)}");
        Assert.NotEmpty(faceKinds);
        Assert.True(problems.Count == 0, string.Join("; ", problems));
    }

    /// <summary>The sweep of <see cref="TheFaceReachLawIsTheEmittersOwn"/> over a detail library's module rows: every
    /// face-binding module that stands as geometry and has no size law, as one line each.</summary>
    internal static List<string> FaceKindsWithoutALaw(IReadOnlyDictionary<string, ModuleRow> modules, out List<string> faceKinds, out List<string> inkOnly)
    {
        var face = modules.Where(kv => kv.Value.Bind.Contains(GearGrammar.AnchorKind.Face)).ToList();
        faceKinds = face.Where(kv => StrataPlacer.StandsAsGeometry(kv.Value)).Select(kv => kv.Key).ToList();
        inkOnly = face.Where(kv => !StrataPlacer.StandsAsGeometry(kv.Value)).Select(kv => kv.Key).ToList();
        return faceKinds.Where(k => !StrataPlacer.FaceSizeKeys.ContainsKey(k))
                        .Select(k => $"{k} binds a face and has no size law in StrataPlacer.FaceSizeKeys").ToList();
    }

    /// <summary>
    /// THE SWEEP CAN FAIL (request P0-8-5's two mutations): an INK-only face kind of the shipped library that has no size
    /// law, turned to RELIEF at lod0, is a geometry face kind with no size law, and the sweep names it; so is a face geometry row copied under a kind
    /// FaceSizeKeys has never heard of. The filter exempts only what stands nothing up.
    /// </summary>
    [Fact]
    public void TheFaceReachSweepNamesAGeometryKindWithNoLaw()
    {
        var modules = LayeredBench.Details.Value.Modules;
        Assert.Empty(FaceKindsWithoutALaw(modules, out var geometry, out var inkOnly));
        var relief = GearGrammar.DepthWords[(int)GearGrammar.Depth.Relief];
        // The INK-only kinds with no law (the held lamination bands); engrave and inlay are INK now but keep their law.
        var lawless = inkOnly.Where(k => !StrataPlacer.FaceSizeKeys.ContainsKey(k)).ToList();
        _out.WriteLine($"INK-only face kinds with no size law: {string.Join(", ", lawless)}");
        foreach (var kind in lawless)
        {
            var turned = modules.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
            turned[kind] = turned[kind] with { Depth = turned[kind].Depth with { Lod0 = [relief] } };
            var problems = FaceKindsWithoutALaw(turned, out _, out _);
            _out.WriteLine($"{kind} at lod0 relief: {string.Join("; ", problems)}");
            Assert.Contains(problems, p => p.StartsWith(kind + " ", StringComparison.Ordinal));
        }
        var copied = modules.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        copied["zz.w4.fixture"] = modules[geometry[0]] with { Id = "zz.w4.fixture" };
        Assert.Contains(FaceKindsWithoutALaw(copied, out _, out _), p => p.StartsWith("zz.w4.fixture ", StringComparison.Ordinal));
    }

    /// <summary>
    /// The face reach of the toy figure's assets, read from the library's rows: the cuirass carries none at T1 and the
    /// ridge row's worn fluteHeight (its range's first end, as the emitter reads it) from T2, where its medial ridge joins;
    /// the arming coat's quilting (body-role relief on the flexible soft stratum) gives under the hauberk and reaches
    /// nothing, while the same coat read on a RIGID stratum would stand its rib height (so the yield is the rule that zeroes
    /// it, not a missing call); and the clearance over the cuirass at the chest (TClear) is its TEff plus exactly that
    /// reach, so everything above stands over the ridge, while the mass stack (TOut) is the cuirass's TEff alone.
    /// W9 (request W9-2 item 2, review2 N-S2-9 (2)): the shipped a.quilt PAINTS since W9 (film at LOD-H and LOD0), so it
    /// stands nothing up on any stratum and the shipped rows cannot tell the yield from the ladder. The coat's two reads are
    /// therefore taken on the quilt's relief form (DetailFixture.ReliefLib, its pre-W9 ladder in memory): on its own soft
    /// stratum it still reaches nothing, on a rigid one it stands its rib, so the yield is the rule that zeroes it.
    /// </summary>
    [Fact]
    public void TheFaceReachIsTheTallestFaceDetail()
    {
        var details = LayeredBench.Details.Value;
        var relief = DetailFixture.ReliefLib.Value;
        var flute = ((JsonArray)details.Modules["ridge"].Worn!["fluteHeight"]!)[0]!.GetValue<double>();
        var rib = relief.Modules["a.quilt"].Worn!["ribHeight"]!.GetValue<double>();
        for (var tier = 1; tier <= 4; tier++)
        {
            var look = LayeredBench.HeavyLook(tier);
            var worn = look.Layers.Concat(look.Outfits.SelectMany(o => o.Layers)).GroupBy(l => l.PieceId).Select(g => g.First()).ToList();
            _out.WriteLine($"T{tier}: " + string.Join(", ", worn.Where(l => l.FaceReach > 0).Select(l => $"{l.AssetId} {l.FaceReach:0.0000}")));
            var cuirass = worn.Single(l => l.AssetId == "rigid.cuirass");
            var coat = worn.Single(l => l.AssetId == "soft.arming");
            Assert.Equal(tier == 1 ? 0 : flute, cuirass.FaceReach, 9);
            Assert.Equal(0, coat.FaceReach, 9);
            Assert.Equal(0, StrataPlacer.FaceReachOf(coat, relief, LayeredBench.Toy.Config), 9);
            Assert.Equal(rib, StrataPlacer.FaceReachOf(coat with { Stratum = "rigid" }, relief, LayeredBench.Toy.Config), 9);
            var under = StrataPlacer.TClear(look, "torso", 0.75, 0, cuirass.Ord, cuirass.Ply);
            // What stands on the cuirass clears its ridge; the mass stack (the spec's typed sums) does not move.
            Assert.Equal(StrataPlacer.TEff(cuirass, "torso", 0.75, 0, under) + cuirass.FaceReach,
                         StrataPlacer.TClear(look, "torso", 0.75, 0, cuirass.Ord + 1, 0), 9);
            Assert.Equal(StrataPlacer.TEff(cuirass, "torso", 0.75, 0, StrataPlacer.TOut(look, "torso", 0.75, 0, cuirass.Ord, cuirass.Ply)),
                         StrataPlacer.TOut(look, "torso", 0.75, 0, cuirass.Ord + 1, 0), 9);
        }
    }

    /// <summary>
    /// A POINT HEAD reaches its T1 height at every tier (FW5, review-2 note N20; D190): the emitter
    /// (DetailBuilder.EmitRivet) keeps a head whose <c>hOverR</c> names a tier row (the point's sharpness,
    /// <c>tipRatio.crest</c>, 1.0 at T1 to 2.0 at T4) at its T1 height for its placed size and narrows its base, so the face
    /// reach reads that row at T1: R0 x row[T1], R0 the worn block's rOverPitch x the tier's pitch; a numeric head (the
    /// dome) is its own ratio at every tier. The fixture is the law before FW5 (R0 x row[t]): from T2 it stands taller than
    /// this, so a robe over a T4 point would stand up to twice the head out, bulk no head shows. The call is laid on the
    /// toy cuirass's face for the case (no shipped row lays a point head on a face today, so the law is held before one does).
    /// W9 (request W9-2 item 2, review2 N-S2-9 (2)): the shipped rivet PAINTS at LOD0 since W9, and at LOD-H stands
    /// only a head capped at the mesher floor (the stop-gap, QUESTIONS 10 (b)), so the law is read on the rivet's
    /// relief form (DetailFixture.ReliefLib: its pre-W9 ladder and head radius, in memory), the head this law sizes
    /// wherever a rivet row stands one.
    /// </summary>
    [Fact]
    public void APointHeadReachesItsT1HeightAtEveryTier()
    {
        var details = DetailFixture.ReliefLib.Value;
        var rivet = details.Modules["rivet"];
        Assert.Equal("tipRatio.crest", rivet.Variants["point"]["hOverR"]!.GetValue<string>());
        var domeRatio = rivet.Variants["dome"]["hOverR"]!.GetValue<double>();
        var rOverPitch = rivet.Worn!["rOverPitch"]!.GetValue<double>();
        var pitch1 = rivet.Worn!["pitch1"]!.GetValue<double>();
        var atT1 = TierQuality.Number("tipRatio.crest", GearGrammar.MinTier, details);
        for (var tier = GearGrammar.MinTier; tier <= GearGrammar.MaxTier; tier++)
        {
            var look = LayeredBench.HeavyLook(tier);
            var cuirass = look.Layers.Concat(look.Outfits.SelectMany(o => o.Layers)).First(l => l.AssetId == "rigid.cuirass");
            LayerInstance With(string variant)
                => cuirass with { Details = [new DetailCall("rivet", variant, cuirass.PieceId, "face.outer", GearGrammar.MinTier, new JsonObject())] };
            var r0 = rOverPitch * TierQuality.Pitch(pitch1, tier, details);
            var point = StrataPlacer.FaceReachOf(With("point"), details, LayeredBench.Toy.Config);
            var dome = StrataPlacer.FaceReachOf(With("dome"), details, LayeredBench.Toy.Config);
            var beforeFw5 = r0 * TierQuality.Number("tipRatio.crest", tier, details);
            _out.WriteLine($"T{tier}: R0 {r0:0.00000}; point head reach {point:0.00000} (the law before FW5 {beforeFw5:0.00000}); dome {dome:0.00000}");
            Assert.Equal(r0 * atT1, point, 9);
            Assert.Equal(r0 * domeRatio, dome, 9);
            if (tier > GearGrammar.MinTier)
                Assert.True(beforeFw5 > point + 1e-4, $"T{tier}: the law before FW5 gives {beforeFw5:0.00000}, no taller than {point:0.00000}: the case cannot tell the two apart");
        }
    }

    /// <summary>Request AR/3's fixture: an arming coat, the shipped cuirass and a TABARD over both (its front and back panels
    /// only, so the cuirass's flanks show and D116 leaves the plate DRAWN, with its ridges built), at T4.</summary>
    private const string TabardOverPlate = """
{
  "metadata": { "purpose": "ARfix2's request AR/3 fixture: a tabard's panels over a ridged cuirass whose flanks show (D116 leaves it drawn)" },
  "outfits": {
    "chestplate": {
      "heavy": { "baseMaterial": "item", "idiom": "cloth",
               "wear": [ { "asset": "soft.arming" }, { "asset": "rigid.cuirass" }, { "asset": "over.tabard" } ] }
    }
  }
}
""";

    private static readonly Lazy<LayeredScene> TabardScene = new(() =>
    {
        var c = LayeredBench.Catalog(new Dictionary<string, string> { ["ar3"] = TabardOverPlate });
        return new LayeredScene(GearLayers.Resolve([LayeredBench.Compose(c, "chestplate", "heavy", 4)], c.Config), c);
    });

    /// <summary>
    /// THE FOOTPRINT ROW over the DRESSED plate (request AR/3's done-when): along rays from the torso's axis over the part of
    /// the plate the tabard covers (every 0.01 of s and 2 degrees of theta, 6 degrees in from the tabard's edges), the
    /// plate's outer surface is read on its BUILT LOD0 mesh, detail parts included (its ridges), and the tabard's on its
    /// MASS field; where the plate's mesh stands proud of its own mass (a ridge, more than 2 mm), the tabard must stand at
    /// least half its delta over it, so the cloth is never drawn into the ridge's facets. Returns the reads (clearance, the
    /// detail's height, s, theta), worst first.
    /// <para>W9 (request W9-2 item 4, review2 N-S2-9 (3)): a ray that STARTS ON THE PLATE'S OWN MASS is left out and counted
    /// in <paramref name="onMass"/>. Where the cuirass's lower face crosses the torso's axis (s 0.38 on the toy figure) the
    /// mass field is about zero at the ray's origin, so the bare read is the mass's own lower face a fraction of a millimetre
    /// out (0.0001) while the dressed read is the plate's real outer surface a tenth out: the difference is the whole plate,
    /// not a ridge. The test is the two reads themselves (bare under <see cref="OnMassBare"/> while dressed stands more than
    /// <see cref="OnMassSpan"/> past it), so a ridge standing on the plate can never be taken for one.</para>
    /// </summary>
    private static List<(double Clear, double Detail, double S, double Theta)> TabardOverRidges(LayeredScene scene, LayeredBench.Built tabard, out int onMass)
    {
        var cfg = PeopleShipped.Config.Value;
        var plate = scene.Layer("chestplate.heavy.rigid.cuirass");
        var tab = scene.Layer("chestplate.heavy.over.tabard");
        var tris = new List<(Vector3 A, Vector3 B, Vector3 C, Vector3 Mid, float R)>();
        foreach (var piece in scene.Built(plate).Pieces)
        {
            // The mesh is in tiles; each recipe's own unit takes it back to plan, where the fields and the axis live.
            var unit = piece.Recipe.Unit;
            var a = BodyMesher.Build(piece.Recipe, cfg, 0, new ParallelOptions { MaxDegreeOfParallelism = 4 }, out _);
            for (var i = 0; i + 2 < a.IndicesCcw.Length; i += 3)
            {
                var p0 = a.Positions[a.IndicesCcw[i]] / unit;
                var p1 = a.Positions[a.IndicesCcw[i + 1]] / unit;
                var p2 = a.Positions[a.IndicesCcw[i + 2]] / unit;
                var mid = (p0 + p1 + p2) / 3;
                tris.Add((p0, p1, p2, mid, Math.Max((p0 - mid).Length(), Math.Max((p1 - mid).Length(), (p2 - mid).Length()))));
            }
        }
        var bareField = scene.FieldOf(plate);
        var tabField = LayeredBench.Union(tabard.Pieces.Select(p => p.Recipe));
        var rays = new List<(double S, double Theta)>();
        for (var k = 2; k <= 91; k++)
            for (var th = -180.0; th < 180; th += 2)
            {
                var s = k / 100.0;
                var t = (th + 360) % 360;
                if (!LayerCoverage.Contains(plate.Cover, "torso", s, t)) continue;
                if (!LayerCoverage.Contains(tab.Cover, "torso", s, (t + 6) % 360) || !LayerCoverage.Contains(tab.Cover, "torso", s, (t + 354) % 360)) continue;
                rays.Add((s, t));
            }
        var reads = new (double, double, double, double)?[rays.Count];
        var startsOnMass = 0;
        Parallel.For(0, rays.Count, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i =>
        {
            var (o, d) = LayeredBench.Axis("torso", rays[i].S, rays[i].Theta);
            var far = double.NaN;
            foreach (var (a, b, cc, mid, r) in tris)
            {
                var w = mid - o;
                var along = w.Dot(d);
                if (along < 0 || w.LengthSquared() - along * along > (r + 1e-4f) * (r + 1e-4f)) continue;
                if (Hit(o, d, a, b, cc) is { } t && (double.IsNaN(far) || t > far)) far = t;
            }
            var bare = LayeredBench.Ray(bareField, o, d, 0.45, 0.001).Outer;
            var cloth = LayeredBench.Ray(tabField, o, d, 0.45, 0.001).Outer;
            if (double.IsFinite(far) && double.IsFinite(bare) && bare < OnMassBare && far - bare > OnMassSpan)
            {
                Interlocked.Increment(ref startsOnMass);
                return;
            }
            if (double.IsFinite(far) && double.IsFinite(bare) && double.IsFinite(cloth)) reads[i] = (cloth - far, far - bare, rays[i].S, rays[i].Theta);
        });
        onMass = startsOnMass;
        return reads.Where(r => r is not null).Select(r => r!.Value).OrderBy(r => r.Item1).ToList();
    }

    /// <summary>A bare read this close to the axis is the plate's mass met at the ray's origin (its lower face), not its
    /// outer surface: 2 mm, the same floor <see cref="Crests"/> holds a ridge to.</summary>
    private const double OnMassBare = 0.002;

    /// <summary>How far past such a bare read the dressed read must stand for the ray to be the whole plate, not a ridge:
    /// 2 cm. A plate's outer surface lies a body's depth off the torso's axis (about a tenth on the toy figure), never
    /// within 2 mm of it, so a bare read that close has no plate surface to measure a ridge from; the span is the second
    /// guard that the dressed read is the plate's far surface (0.1 at s 0.38) and not a detail standing on a real read.</summary>
    private const double OnMassSpan = 0.02;

    /// <summary>Moller-Trumbore: the ray parameter where it meets the triangle, or null.</summary>
    private static double? Hit(Vector3 o, Vector3 d, Vector3 a, Vector3 b, Vector3 c)
    {
        var e1 = b - a;
        var e2 = c - a;
        var p = d.Cross(e2);
        var det = e1.Dot(p);
        if (Math.Abs(det) < 1e-12) return null;
        var inv = 1 / det;
        var tv = o - a;
        var u = tv.Dot(p) * inv;
        if (u < 0 || u > 1) return null;
        var q = tv.Cross(e1);
        var v = d.Dot(q) * inv;
        if (v < 0 || u + v > 1) return null;
        var t = e2.Dot(q) * inv;
        return t > 0 ? t : null;
    }

    /// <summary>The least the tabard's outer surface may stand over a ridge's top: half its delta (D116's drawn plate,
    /// request AR/3: "the robe stands at least half its delta over every flute top"), so the cloth is never drawn into the
    /// ridge's facets at LOD0.</summary>
    private static double HalfDelta(LayeredScene scene) => scene.Layer("chestplate.heavy.over.tabard").Profile.Delta / 2;

    /// <summary>How far past its declared face reach a ridge read on the built mesh may stand and still be the geometry the
    /// reach law describes (the LOD0 mesh's cell error over a relief): 2 mm.</summary>
    private const double ReachSlack = 0.002;

    /// <summary>The rays that meet a RIDGE the reach law describes: the dressed plate stands proud of its own mass by more
    /// than 2 mm (a ridge, not the plate's skin) and by no more than its declared face reach plus <see cref="ReachSlack"/>
    /// (its crests and humps, request AR/3's "flute tops"). Higher geometry is the emitter exceeding the row's declared height
    /// (<see cref="APlatesRidgesStandWithinTheirReach"/>), which no reach read from the rows can clear.</summary>
    private static List<(double Clear, double Detail, double S, double Theta)> Crests(IEnumerable<(double Clear, double Detail, double S, double Theta)> reads, double reach)
        => reads.Where(r => r.Detail > 0.002 && r.Detail <= reach + ReachSlack).OrderBy(r => r.Clear).ToList();

    /// <summary>
    /// REQUEST AR/3's done-when: over the dressed plate's ridges the tabard stands at least half its delta. The plate must
    /// be DRAWN (D116 leaves it: its flanks lie outside the tabard), carry a face reach, and show ridges under the tabard; the
    /// rays read are the ridges the reach law describes (<see cref="Crests"/>), and the rays where the built ridge stands
    /// higher than its row declares are counted and named here, and gated by <see cref="APlatesRidgesStandWithinTheirReach"/>.
    /// </summary>
    [Fact]
    public void ATabardClearsTheRidgesOfAPlateItLeavesDrawn()
    {
        var scene = TabardScene.Value;
        var plate = scene.Layer("chestplate.heavy.rigid.cuirass");
        Assert.DoesNotContain(plate.PieceId, scene.Look.Hidden);
        Assert.True(plate.FaceReach > 0, "the fixture's cuirass carries no face detail: the case reads nothing");
        _out.WriteLine($"cuirass face reach {plate.FaceReach:0.0000}; calls: {string.Join("; ", plate.Details.Select(d => $"{d.Module}.{d.Variant}@{d.Selector}"))}");
        var reads = TabardOverRidges(scene, scene.Built(scene.Layer("chestplate.heavy.over.tabard")), out var onMass);
        var crests = Crests(reads, plate.FaceReach);
        var over = reads.Where(r => r.Detail > plate.FaceReach + ReachSlack).ToList();
        foreach (var r in crests.Take(4)) _out.WriteLine($"tabard over a ridge {r.Clear:0.0000} (ridge {r.Detail:0.0000}) at s {r.S:0.00} theta {r.Theta:0}");
        _out.WriteLine($"{reads.Count} rays under the tabard ({onMass} more start on the plate's own mass and are left out), {crests.Count} on a ridge within its reach; {over.Count} where the built ridge stands past its reach (to {(over.Count == 0 ? 0 : over.Max(r => r.Detail)):0.0000}, s {(over.Count == 0 ? 0 : over.Min(r => r.S)):0.00}-{(over.Count == 0 ? 0 : over.Max(r => r.S)):0.00})");
        Assert.True(crests.Count >= 30, $"only {crests.Count} rays meet a ridge under the tabard: the row reads no ridge");
        Assert.True(crests[0].Clear >= HalfDelta(scene), $"the tabard stands only {crests[0].Clear:0.0000} over a ridge at s {crests[0].S:0.00}, theta {crests[0].Theta:0} (at least {HalfDelta(scene):0.0000})");
    }

    /// <summary>
    /// The fixture that shows the row can fail: the same tabard placed over a look whose cuirass carries no face reach (the
    /// stack as it was before request AR/3) stands its delta over the plate's MASS and spends it on the ridge.
    /// <para>W9 (request W9-2 item 2, review2 N-S2-9 (2)): the shipped medial ridge is ONE keel that follows its host since
    /// W9 (PGS D206, request ARfix2-1) and stands within its reach (0.0057 of 0.0060), so a blind tabard over it still keeps
    /// half its delta (0.0059 against 0.0040; ARfix2's splayed staves stood 0.023 and made this control red). The shipped
    /// plate can no longer show the failure, so the vehicle is the same plate with its ridge calls laid as the row's
    /// MERIDIAN echo (the ridge row's own narrow variant, which the LOD0 mesh holds at its full height), its reach read from
    /// the rows as the composer reads it: there the tabard that sees the reach clears every crest by half its delta and the
    /// blind one sits in them. The shipped keel's blind read is printed beside it.</para>
    /// </summary>
    [Fact]
    public void ATabardBlindToTheRidgesSitsInThem()
    {
        var scene = TabardScene.Value;
        var tab = scene.Layer("chestplate.heavy.over.tabard");
        var reach = scene.Layer("chestplate.heavy.rigid.cuirass").FaceReach;
        var shipped = Crests(TabardOverRidges(scene, BuiltBlind(scene.Look, tab, scene), out _), reach);
        _out.WriteLine($"the shipped keel, blind to the reach: worst {shipped[0].Clear:0.0000} at s {shipped[0].S:0.00}, theta {shipped[0].Theta:0} over {shipped.Count} ridge rays (half the delta {HalfDelta(scene):0.0000})");

        var echo = MeridianScene.Value;
        var plate = echo.Layer("chestplate.heavy.rigid.cuirass");
        Assert.True(plate.FaceReach > 0, "the meridian plate carries no face reach: the vehicle reads nothing");
        var seeing = Crests(TabardOverRidges(echo, echo.Built(echo.Layer("chestplate.heavy.over.tabard")), out _), plate.FaceReach);
        var crests = Crests(TabardOverRidges(echo, BuiltBlind(echo.Look, tab, echo), out var onMass), plate.FaceReach);
        _out.WriteLine($"the meridian echo (reach {plate.FaceReach:0.0000}): seeing the reach worst {seeing[0].Clear:0.0000} over {seeing.Count} ridge rays; blind worst {crests[0].Clear:0.0000} at s {crests[0].S:0.00}, theta {crests[0].Theta:0} over {crests.Count} ({onMass} rays on the plate's own mass left out)");
        Assert.True(seeing.Count >= 30 && crests.Count >= 30, $"only {seeing.Count} / {crests.Count} rays meet a meridian ridge under the tabard: the vehicle reads no ridge");
        Assert.True(seeing[0].Clear >= HalfDelta(echo), $"the tabard that sees the reach stands only {seeing[0].Clear:0.0000} over a meridian ridge: the vehicle is not one the row passes");
        Assert.True(crests[0].Clear < HalfDelta(echo), "a tabard blind to the ridges still clears them by half its delta: the row cannot fail");
    }

    /// <summary>The tabard built over <paramref name="look"/> with the cuirass's face reach taken away (the stack before
    /// request AR/3).</summary>
    private static LayeredBench.Built BuiltBlind(LayeredLook look, LayerInstance tab, LayeredScene scene)
    {
        var blind = look with { Layers = look.Layers.Select(l => l.AssetId == "rigid.cuirass" ? l with { FaceReach = 0 } : l).ToList() };
        return LayeredBench.Build(blind, tab, scene.Catalog, LayeredBench.Placement(blind, tab, scene.Catalog.Config));
    }

    /// <summary>The control's vehicle (W9): <see cref="TabardScene"/> with the cuirass's ridge calls laid as the ridge
    /// row's meridian variant and its face reach read from the rows (StrataPlacer.FaceReachOf, as the composer reads it).</summary>
    private static readonly Lazy<LayeredScene> MeridianScene = new(() =>
    {
        var scene = TabardScene.Value;
        var plate = scene.Layer("chestplate.heavy.rigid.cuirass");
        var echo = plate with { Details = plate.Details.Select(d => d.Module == "ridge" ? d with { Variant = "meridian" } : d).ToList() };
        echo = echo with { FaceReach = StrataPlacer.FaceReachOf(echo, LayeredBench.Details.Value, scene.Catalog.Config) };
        return new LayeredScene(scene.Look with { Layers = scene.Look.Layers.Select(l => l.PieceId == plate.PieceId ? echo : l).ToList() }, scene.Catalog);
    });

    /// <summary>
    /// A SYSTEM FINDING made a gate case (ARfix2; request ARfix2-1, for the next Foundation window and a data slot): a built
    /// ridge stands no higher over its plate than the row's declared height, its face reach, plus <see cref="ReachSlack"/>.
    /// GREEN SINCE W9 (request W9-2 item 4, review2 N-S2-9 (3)): the medial ridge is one keel whose section follows its host
    /// (PGS D206, DetailBuilder.EmitRidge), and the last 14 rays, at s 0.38, started on the cuirass's own mass (bare read
    /// 0.0001, dressed 0.1057: the whole plate, not a ridge), which <see cref="TabardOverRidges"/> now leaves out and counts.
    /// The finding as ARfix2 recorded it, an Armor=Gate case for SC-AR2 to carry: the plate idiom's MEDIAL ridge (one keel by its name) is echoed
    /// across the whole face by the ridge row's worn pitch1, and each copy is laid as a flat 0.16-wide section in the tangent
    /// plane of a curved torso, so its flanks stand up to about 0.023 off the plate (the "staves" splayed round the belly in
    /// ARfix2's pictures) - past what any reach read from the rows can clear, so they pierce the tabard over them. The fix is
    /// the emitter's (a section that wraps its host) and the row's (a medial ridge is one line), never this placement.
    /// </summary>
    [Fact]
    [Trait(ArmorTestGates.Trait, ArmorTestGates.Gate)]
    public void APlatesRidgesStandWithinTheirReach()
    {
        var scene = TabardScene.Value;
        var reach = scene.Layer("chestplate.heavy.rigid.cuirass").FaceReach;
        var reads = TabardOverRidges(scene, scene.Built(scene.Layer("chestplate.heavy.over.tabard")), out var onMass);
        var over = reads.Where(r => r.Detail > reach + ReachSlack).OrderByDescending(r => r.Detail).ToList();
        foreach (var r in over.Take(6)) _out.WriteLine($"the ridge stands {r.Detail:0.0000} over the plate at s {r.S:0.00} theta {r.Theta:0} (its reach {reach:0.0000})");
        _out.WriteLine($"{over.Count} of {reads.Count} rays under the tabard meet ridge geometry past its declared reach; {onMass} rays started on the plate's own mass and were left out");
        Assert.True(over.Count == 0, $"{over.Count} rays meet a ridge standing past its declared reach {reach:0.0000}, up to {(over.Count == 0 ? 0 : over[0].Detail):0.0000} at s {(over.Count == 0 ? 0 : over[0].S):0.00} (request ARfix2-1)");
    }
}
