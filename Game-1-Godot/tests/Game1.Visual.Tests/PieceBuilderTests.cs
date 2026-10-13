using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Game1.Core.Data;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// THE PIECE BUILDER (PEOPLE_AND_GEAR_BUILD_SPEC 5.2 "A piece recipe", 3.1.3-3.1.6, D18-D20, D27, D72, D73, D78; T3, T4's
/// structural half, T27, and the builder halves of T9 and T14; task W1c).
///
/// What these cases pin:
///   * every piece of every family (every step, every variant, worn alone with the Param its outfit gives it) and every
///     hair, beard, accessory, faction and worn-prop piece builds at every LOD on every build, head pieces on every head,
///     with no exception, no invalid piece and no builder notice; the mesher adds only the creature system's routine
///     diagnostics (EveryPieceBuildsAtEveryLod);
///   * T3, material never shapes: two materials (and the muted flag) give byte-identical positions, normals, bones,
///     weights and indices, and different colours (MaterialNeverShapes);
///   * T4's structural half: every step adds a piece or replaces one by something that is not a uniform scale of it,
///     so tier is structure, never size (EveryStepAddsStructure);
///   * T27: a piece's key moves with its material, muted flag, placement, build, head (head-built pieces only) and kit
///     version, and a mask's key moves with the outer piece's thickness (PieceKeyCarriesEverything);
///   * T9's builder half: a muted piece's every swatch is at most 0.45 saturated and none emits (MutedSwatches);
///   * T14's tie to the code: each surface the builder bakes takes its colour from the source section 2.3 names
///     (SurfacesBakeTheirSource);
///   * the hanging frame (D78): an arm-chain form placed in the bind equals the same form placed on a hanging arm and
///     turned by bindSplayDeg (HangingFrameIsTurnedIntoTheBind); an ".L" piece is the mirrored ".R" one; shells
///     inflate their base by t (layer 2 raised to t_under + tMin); seats stand on the outermost present surface and
///     panels hang past the bulges under them (SeatsReadWhatIsUnder); the Euler round trip of the builder's frames.
///
/// Mutations that turn this file red (section 11): read the material in a placement or size (MaterialNeverShapes); drop
/// the muted transform or let a hum emit when muted (MutedSwatches); leave kitVersion out of PieceKey or the material
/// out of the recipe id (PieceKeyCarriesEverything); skip the hanging-frame turn (HangingFrameIsTurnedIntoTheBind);
/// skip the trim step or the value band (SurfacesBakeTheirSource); re-sample a shell without its t keys or leave a
/// layer-2 shell unraised (ShellsInflateTheirBase: the billow's peak, the boot shaft); seat on the bare base surface
/// instead of the outermost present one, or hang a panel without its hinge offset (SeatsReadWhatIsUnder); stand in an
/// integer zero triple for an anchored form written with no off (AnAnchoredFormWithoutAnOffBuildsOnTheMaps, FX-2S). The fixtures inside the cases are permanent: a family whose step adds
/// nothing and a family whose step only scales a piece (EveryStepAddsStructure), and a kit whose shell is 0.004 thicker
/// (the mask key).
/// </summary>
public class PieceBuilderTests
{
    private readonly ITestOutputHelper _out;

    public PieceBuilderTests(ITestOutputHelper output) => _out = output;

    private static readonly ParallelOptions Par = new() { MaxDegreeOfParallelism = 2 };

    private static PieceBuilder Builder => PeopleShipped.Builder.Value;
    private static KitCatalog Kit => PeopleShipped.Catalog.Value;
    private static BodyConfig Cfg => PeopleShipped.Config.Value;

    /// <summary>One piece dressed alone over the base, with the Param LookOutfit gives it.</summary>
    private static LookPiece Dressed(string id, string build = "standard", string bodyMaterial = "leather")
        => PeopleShipped.Finish(new[] { PeopleShipped.Worn(Kit.Pieces[id], bodyMaterial) }, build)[0];

    /// <summary>The creature system's routine mesher diagnostics: enemies print every one of these kinds at boot
    /// ([bodynotice], the W0 bodies capture), so a piece printing them is the mesher doing its ordinary job.</summary>
    private static bool Routine(string notice)
        => notice.Contains("demoted to DETAIL", StringComparison.Ordinal)
           || notice.Contains("clamped to", StringComparison.Ordinal) && notice.Contains("bevel", StringComparison.Ordinal)
           || notice.Contains("curvature guard", StringComparison.Ordinal)
           || notice.Contains("root is not buried", StringComparison.Ordinal);

    // ---- every piece builds ----------------------------------------------------------------------------------------

    [Fact]
    public void EveryPieceBuildsAtEveryLod()
    {
        var pieces = PeopleShipped.EveryWornPiece.Value;
        var jobs = new List<(string Build, LookPiece Piece, string Head)>();
        foreach (var build in PeopleKit.Builds)
            foreach (var p in pieces)
                foreach (var h in PieceBuilder.IsHeadBuilt(Kit.Pieces[p.PieceId]) ? PeopleKit.Heads : new[] { "round" })
                    jobs.Add((build, p, h));
        var problems = new ConcurrentBag<string>();
        var routine = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        var emptyLod0 = new ConcurrentBag<string>();
        var vertices = new ConcurrentDictionary<int, int>();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Parallel.ForEach(jobs, new ParallelOptions { MaxDegreeOfParallelism = 6 }, job =>
        {
            var tag = $"{job.Build}/{job.Head} {job.Piece.PieceId} [{job.Piece.Param}]";
            try
            {
                var res = Builder.Build(job.Build, job.Head, job.Piece, muted: false);
                if (res.InvalidReason is not null) problems.Add($"{tag}: invalid: {res.InvalidReason}");
                foreach (var n in res.Notices) problems.Add($"{tag}: builder notice: {n}");
                for (var lod = 0; lod < 3; lod++)
                {
                    var a = BodyMesher.Build(res.Recipe, Cfg, lod, Par);
                    foreach (var n in a.Stats.Notices)
                    {
                        if (!Routine(n)) problems.Add($"{tag} LOD{lod}: mesher notice: {n}");
                        else routine.AddOrUpdate(n.Contains("demoted", StringComparison.Ordinal) ? "demoted to DETAIL"
                                                 : n.Contains("bevel", StringComparison.Ordinal) ? "bevel clamped"
                                                 : n.Contains("curvature", StringComparison.Ordinal) ? "curvature guard"
                                                 : "root not buried", 1, (_, c) => c + 1);
                    }
                    if (lod == 0 && a.IndicesCcw.Length + a.FlameIndicesCcw.Length == 0) emptyLod0.Add(tag);
                    if (job.Build == "standard") vertices.AddOrUpdate(lod, a.Positions.Length, (_, c) => c + a.Positions.Length);
                }
            }
            catch (Exception e)
            {
                problems.Add($"{tag}: EXCEPTION {e.GetType().Name}: {e.Message}");
            }
        });
        _out.WriteLine($"{pieces.Count} distinct worn pieces; {jobs.Count} builds (3 builds, head pieces on 3 heads) x 3 LODs in {sw.ElapsedMilliseconds} ms");
        _out.WriteLine($"standard build, vertices over every piece build: LOD0 {vertices.GetValueOrDefault(0)}, LOD1 {vertices.GetValueOrDefault(1)}, LOD2 {vertices.GetValueOrDefault(2)}");
        foreach (var (kind, count) in routine.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            _out.WriteLine($"routine mesher diagnostic '{kind}': {count}");
        foreach (var e in emptyLod0.OrderBy(x => x, StringComparer.Ordinal))
            _out.WriteLine($"FLAG (W2c) empty at LOD0, thinner along its bone than the lattice samples: {e}");
        foreach (var p in problems.OrderBy(x => x, StringComparer.Ordinal)) _out.WriteLine("PROBLEM " + p);
        Assert.Empty(problems);
        Assert.True(pieces.Count >= 300, $"only {pieces.Count} worn pieces enumerated");
    }

    // ---- T3: material never shapes -----------------------------------------------------------------------------------

    [Fact]
    public void MaterialNeverShapes()
    {
        var failures = new ConcurrentBag<string>();
        var compared = 0;
        Parallel.ForEach(PeopleShipped.EveryWornPiece.Value, new ParallelOptions { MaxDegreeOfParallelism = 6 }, p =>
        {
            var a = Builder.Build("standard", "round", p with { Material = "iron" }, muted: false);
            var b = Builder.Build("standard", "round", p with { Material = "leather" }, muted: false);
            var m = Builder.Build("standard", "round", p with { Material = "iron" }, muted: true);
            var readsMaterial = a.Recipe.Palette.Keys.Any(k => k is "body" or "trim" or "hum" or "tabard" or "emblem");
            for (var lod = 0; lod < 3; lod++)
            {
                var ma = BodyMesher.Build(a.Recipe, Cfg, lod, Par);
                foreach (var (other, what) in new[] { (b, "leather"), (m, "muted") })
                {
                    var mb = BodyMesher.Build(other.Recipe, Cfg, lod, Par);
                    var tag = $"{p.PieceId} LOD{lod} iron vs {what}";
                    if (!ma.Positions.SequenceEqual(mb.Positions)) failures.Add($"{tag}: positions differ");
                    if (!ma.Normals.SequenceEqual(mb.Normals)) failures.Add($"{tag}: normals differ");
                    if (!ma.Bones.SequenceEqual(mb.Bones)) failures.Add($"{tag}: bones differ");
                    if (!ma.Weights.SequenceEqual(mb.Weights)) failures.Add($"{tag}: weights differ");
                    if (!ma.IndicesCcw.SequenceEqual(mb.IndicesCcw) || !ma.FlameIndicesCcw.SequenceEqual(mb.FlameIndicesCcw))
                        failures.Add($"{tag}: indices differ");
                    if (readsMaterial && what == "leather" && ma.Colors.Length > 0 && ma.Colors.SequenceEqual(mb.Colors))
                        failures.Add($"{tag}: the colours did not change with the material");
                }
            }
            Interlocked.Increment(ref compared);
        });
        _out.WriteLine($"{compared} pieces x 3 LODs: iron against leather and against muted iron");
        foreach (var f in failures.OrderBy(x => x, StringComparer.Ordinal)) _out.WriteLine(f);
        Assert.Empty(failures);
    }

    // ---- T4's structural half ----------------------------------------------------------------------------------------

    /// <summary>
    /// Every size number of a part, in a fixed order: a blob's radii, a slab's half extents, a facet's radius, half depth
    /// and tips, a loft's profile half-axes, a membrane's thickness. Two parts are a uniform scale of each other when
    /// their numbers are proportional by one factor.
    /// </summary>
    private static IEnumerable<double> Sizes(PartDef p) => p switch
    {
        BlobDef b => new double[] { b.Radii.X, b.Radii.Y, b.Radii.Z },
        SlabDef s => new double[] { s.Half.X, s.Half.Y, s.Half.Z },
        FacetDef f => new double[] { f.Radius, f.HalfDepth, f.TipTop, f.TipBottom },
        LoftDef l => l.Prof.SelectMany(k => new double[] { k.A, k.B }),
        MembraneDef m => new double[] { m.Thickness },
        _ => Array.Empty<double>(),
    };

    /// <summary>The factor by which <paramref name="next"/>'s parts are a uniform scale of <paramref name="prior"/>'s
    /// (every size ratio within 1% of one factor, the same part kinds in the same order), or null when they are not.</summary>
    internal static double? ScaleOf(BodyRecipe prior, BodyRecipe next)
    {
        if (prior.Parts.Length != next.Parts.Length) return null;
        var ratios = new List<double>();
        for (var i = 0; i < prior.Parts.Length; i++)
        {
            if (prior.Parts[i].Kind != next.Parts[i].Kind) return null;
            var a = Sizes(prior.Parts[i]).ToArray();
            var b = Sizes(next.Parts[i]).ToArray();
            if (a.Length != b.Length) return null;
            for (var k = 0; k < a.Length; k++)
                if (Math.Abs(a[k]) > 1e-9) ratios.Add(b[k] / a[k]);
                else if (Math.Abs(b[k]) > 1e-9) return null;
        }
        if (ratios.Count == 0) return null;
        var mean = ratios.Average();
        return ratios.All(r => Math.Abs(r / mean - 1) <= 0.01) ? mean : null;
    }

    /// <summary>
    /// T4's structural half on a kit: for every family, every variant and every step T (1-3), step T+1's piece set
    /// differs from step T's (a grade-free structure key, the sorted piece ids), and the step either ADDS a piece or
    /// REPLACES one by something that is not a uniform scale of it. A step may also scale a piece (the great pauldron is
    /// the step-3 pauldron one pad step up, spec 3.1.7), but never as its only change: then tier would be size (D17,
    /// CBS D22). Returns one line per failure; the scaled replacements found are written to <paramref name="scaled"/>.
    /// </summary>
    internal static List<string> StepProblems(KitCatalog kit, PieceBuilder builder, LookContext ctx, List<string> scaled)
    {
        var lines = new List<string>();
        foreach (var (slot, fams) in kit.Families)
            foreach (var (name, f) in fams.Where(kv => kv.Value.InvalidReason is null))
            {
                var variantIds = new List<string?> { null };
                variantIds.AddRange(f.Variants.Select(v => (string?)v.Id));
                foreach (var vid in variantIds)
                    for (var t = 1; t <= 3; t++)
                    {
                        int Index(int step) => vid is null ? -1 : f.VariantsAt(step).ToList().FindIndex(v => v.Id == vid);
                        if (vid is not null && (Index(t) < 0 || Index(t + 1) < 0)) continue;
                        var before = kit.PiecesFor(f, t, Index(t));
                        var after = kit.PiecesFor(f, t + 1, Index(t + 1));
                        var where = $"{slot}.{name}{(vid is null ? "" : " " + vid)} step {t} -> {t + 1}";
                        string Key(IEnumerable<string> ids) => string.Join(",", ids.OrderBy(i => i, StringComparer.Ordinal));
                        if (Key(before) == Key(after)) { lines.Add($"{where}: adds and replaces nothing"); continue; }
                        IReadOnlyList<(string Old, IReadOnlyList<string> New)> reps =
                            f.Replaces.TryGetValue(t + 1, out var rs) ? rs : Array.Empty<(string Old, IReadOnlyList<string> New)>();
                        var replacements = reps
                            .SelectMany(r => KitCatalog.Expand(r.Old).Select(o => (Old: o, New: r.New.SelectMany(KitCatalog.Expand).ToArray())))
                            .Where(r => before.Contains(r.Old)).ToArray();
                        var replacedNew = replacements.SelectMany(r => r.New).ToHashSet(StringComparer.Ordinal);
                        if (after.Except(before).Any(id => !replacedNew.Contains(id))) continue;   // it adds a piece
                        var structural = false;
                        foreach (var (old, news) in replacements)
                        {
                            // A replacement by several pieces (the fauld by two tassets) changes the structure by itself.
                            var oldNew = news.Where(n => n.EndsWith(old[^2..], StringComparison.Ordinal) || !old.EndsWith(".R") && !old.EndsWith(".L")).ToArray();
                            if (oldNew.Length != 1) { structural = true; break; }
                            LookPiece In(IReadOnlyList<string> outfit, string id)
                                => PeopleShipped.Finish(outfit.Select(x => PeopleShipped.Worn(kit.Pieces[x])), "standard", ctx).First(p => p.PieceId == id);
                            var a = builder.Build("standard", "round", In(before, old), false).Recipe;
                            var b = builder.Build("standard", "round", In(after, oldNew[0]), false).Recipe;
                            var k = ScaleOf(a, b);
                            if (k is { } kv)
                            {
                                scaled.Add($"{where}: {old} -> {oldNew[0]} is a uniform x{kv:0.000}");
                                continue;
                            }
                            structural = true;
                        }
                        if (!structural) lines.Add($"{where}: implemented as a scale (no piece added, every replacement a uniform scale)");
                    }
            }
        return lines;
    }

    [Fact]
    public void EveryStepAddsStructure()
    {
        var scaled = new List<string>();
        var shipped = StepProblems(Kit, Builder, PeopleShipped.Context.Value, scaled);
        foreach (var s in scaled) _out.WriteLine("scaled replacement beside an added piece: " + s);
        foreach (var l in shipped) _out.WriteLine("SHIPPED " + l);
        Assert.Empty(shipped);

        // Fixture 1: a family whose step 2 adds nothing (the light chest without its hem band).
        var root = KitJson();
        root["families"]!["chestplate"]!["light"]!["steps"]!["2"] = new JsonArray();
        var nothing = KitCatalog.Parse(root.ToJsonString());
        var l1 = StepProblems(nothing, PeopleShipped.BuilderFor(nothing), PeopleShipped.ContextFor(nothing), new List<string>());
        _out.WriteLine("fixture 'adds nothing': " + string.Join(" | ", l1));
        Assert.Contains(l1, l => l.StartsWith("chestplate.light step 1 -> 2: adds and replaces nothing", StringComparison.Ordinal));

        // Fixture 2: a step implemented as a scale (the heavy leggings' step 3 reduced to a knee cop 1.5 times the
        // step-1 one, on the same seat).
        root = KitJson();
        root["pieces"]!.AsArray().Add(JsonNode.Parse("""
            { "id": "test.poleyn.big.X", "surface": "trim", "parts": [
                { "kind": "blob", "place": { "seat": { "part": "leg.X", "s": 0.48, "dir": "front" }, "standoff": 0.004 }, "radii": [0.054, 0.060, 0.057], "e": 2.8 } ] }
            """));
        var heavy = root["families"]!["leggings"]!["heavy"]!;
        heavy["steps"]!["3"] = new JsonArray();
        heavy["replaces"] = JsonNode.Parse("""{ "3": { "poleyn.X": "test.poleyn.big.X" } }""");
        var scale = KitCatalog.Parse(root.ToJsonString());
        var l2 = StepProblems(scale, PeopleShipped.BuilderFor(scale), PeopleShipped.ContextFor(scale), new List<string>());
        _out.WriteLine("fixture 'scale': " + string.Join(" | ", l2));
        Assert.Contains(l2, l => l.StartsWith("leggings.heavy step 2 -> 3: implemented as a scale", StringComparison.Ordinal));
    }

    private static JsonObject KitJson()
        => JsonNode.Parse(File.ReadAllText(System.IO.Path.Combine(Env.Root, "Definitions.JSON", KitCatalog.FileName)))!.AsObject();

    // ---- T27: keys ---------------------------------------------------------------------------------------------------

    [Fact]
    public void PieceKeyCarriesEverything()
    {
        var v = Kit.KitVersion;
        ulong Key(LookPiece p, string build = "standard", string head = "round", bool muted = false)
            => PieceBuilder.PieceKey(Builder.Build(build, head, p, muted).Recipe, v);

        var robe = Dressed("robe.torso", bodyMaterial: "cloth");
        var basis = Key(robe);
        Assert.NotEqual(basis, Key(robe with { Material = "leather" }));             // material
        Assert.NotEqual(basis, Key(robe, muted: true));                              // muted
        Assert.NotEqual(basis, Key(robe, build: "slim"));                            // build
        Assert.Equal(basis, Key(robe, head: "long"));                                // not head-built: one key for every head
        Assert.NotEqual(basis, PieceBuilder.PieceKey(Builder.Build("standard", "round", robe, false).Recipe, v + 1));   // kitVersion

        var pad = Dressed("pad.light.R");
        Assert.NotEqual(Key(pad), Key(pad with { Param = "0.031" }));                // placement parameter
        var hood = Dressed("hood.deep");
        Assert.NotEqual(Key(hood), Key(hood, head: "long"));                         // head (a head-built piece)
        Assert.NotEqual(Key(hood, head: "long"), Key(hood, head: "square"));

        // The recipe id names every input the key must carry (spec 5.2).
        var id = Builder.Build("standard", "round", pad, false).Recipe.EnemyId;
        Assert.Equal($"people.piece.standard.-.pad.light.R.{pad.Material}.0.{pad.Param}", id);
        Assert.Equal("people.piece.broad.square.hood.deep.leather.1.", Builder.Build("broad", "square", hood with { Material = "leather" }, true).Recipe.EnemyId);

        // The mask key Q reads moves with the outer piece P's thickness: a kit whose robe torso is 0.004 thicker.
        var root = KitJson();
        var robeTorso = root["pieces"]!.AsArray().OfType<JsonObject>().First(p => (string?)p["id"] == "robe.torso");
        robeTorso["parts"]![0]!["t"] = 0.020;
        var thicker = KitCatalog.Parse(root.ToJsonString());
        var outerA = Builder.Build("standard", "round", robe, false).Recipe.Hash;
        var outerB = PeopleShipped.BuilderFor(thicker).Build("standard", "round", robe, false).Recipe.Hash;
        Assert.NotEqual(outerA, outerB);
        Assert.NotEqual(PieceBuilder.MaskKey(outerA, 0, 1), PieceBuilder.MaskKey(outerB, 0, 1));
        Assert.NotEqual(PieceBuilder.MaskKey(outerA, 0, 1), PieceBuilder.MaskKey(outerA, 1, 1));
        Assert.NotEqual(PieceBuilder.MaskKey(outerA, 0, 1), PieceBuilder.MaskKey(outerA, 0, 2));
        Assert.Equal(PieceBuilder.MaskKey(outerA, 0, 1), PieceBuilder.MaskKey(outerA, 0, 1));
    }

    // ---- T9's builder half ---------------------------------------------------------------------------------------------

    [Fact]
    public void MutedSwatches()
    {
        var anyHot = false;
        foreach (var p in PeopleShipped.EveryWornPiece.Value)
        {
            var muted = Builder.Build("standard", "round", p, muted: true).Recipe;
            var plain = Builder.Build("standard", "round", p, muted: false).Recipe;
            foreach (var (key, sw) in muted.Palette)
            {
                if (key is PieceBuilder.MissSwatch or PieceBuilder.MissDarkSwatch) continue;
                var s = LookColor.FromHex("#" + sw.Srgb.ToHtml(false)).ToHsv().S;
                Assert.True(s <= 0.45 + 1e-9, $"{p.PieceId} muted swatch '{key}' has saturation {s:0.000}");
                Assert.Equal(0f, sw.Emit);
            }
            foreach (var (_, sw) in plain.Palette)
                if (LookColor.FromHex("#" + sw.Srgb.ToHtml(false)).ToHsv().S > 0.45) anyHot = true;
            if (p.PieceId == "acc.amulet") Assert.Equal(1f, plain.Palette["hum"].Emit);
        }
        // The transform does something: the same pieces unmuted carry a swatch above the cap (leather is 0.63).
        Assert.True(anyHot, "no unmuted swatch is above 0.45, so the muted check proves nothing");
    }

    // ---- T14's tie to the code ----------------------------------------------------------------------------------------

    private static EquipmentItem Preview(string slot, string family, int tier, string material)
        => new()
        {
            ItemId = $"preview:{slot}:{family}:{tier}:{material}", Name = "Preview", Tier = tier, Rarity = "common", Slot = slot,
            Subtype = family, ItemType = "armor", Tags = new List<string>(),
        };

    [Fact]
    public void SurfacesBakeTheirSource()
    {
        var palette = PeopleShipped.Palette.Value;
        var ctx = PeopleShipped.Context.Value;
        // The albedo rows of section 2.3 the piece builder bakes, and the rows baked elsewhere (the base body's keys by
        // LookAssembler, the held models by HeldBuilder). A new albedo row in neither list is a surface nobody bakes.
        // Revision 3 (FX-2S, shipping S3's two held-back rows once S4 baked them): "fixed" is baked here, from the race
        // palette (the row below); "accent" is a key the builder writes and LookAssembler substitutes with the look's
        // accent tone, as it does skin and hair (RaceBaseTests' key decode holds that).
        var baked = new[] { "body", "trim", "hum", "void", "tabard", "emblem", "fixed" };
        var elsewhere = new[] { "skin", "hair", "accent", "eye", "under", "shoe", "grip", "haft" };
        var albedo = ctx.Gear.Channels.Where(c => c.Channel == "albedo").Select(c => c.Surface).ToArray();
        Assert.Equal(baked.Concat(elsewhere).OrderBy(x => x, StringComparer.Ordinal), albedo.OrderBy(x => x, StringComparer.Ordinal));

        string Expect(string hex, string slot, bool trim = false, bool muted = false)
        {
            var c = LookColor.FromHex(hex);
            if (trim) c = c.ScaleValue(palette.TrimValue);
            c = c.ScaleValue(palette.ValueBands[slot]);
            var h = c.ToHex();
            return muted ? RoleTints.Mute(h, PeopleShipped.Npc.Value.Muted) : h;
        }
        string Got(BodyRecipe r, string key) => "#" + r.Palette[key].Srgb.ToHtml(false).ToUpperInvariant();

        // body, source "familyOrPiece": the heavy chest's cuirass bakes the family material (the item's iron), its arming
        // sleeve the piece's fixed cloth_padded; GearLook is the source of both materials.
        var chest = GearLook.For(Preview("chestplate", "heavy", 2, "iron"), "chestplate", ctx).Pieces;
        var outfit = PeopleShipped.Finish(chest, "standard");
        var cuirass = Builder.Build("standard", "round", outfit.First(p => p.PieceId == "plate.torso"), false).Recipe;
        Assert.Equal(Expect(palette.Materials["iron"].Hex, "TORSO"), Got(cuirass, "body"));
        var sleeve = Builder.Build("standard", "round", outfit.First(p => p.PieceId == "arming.sleeve.R"), false).Recipe;
        Assert.Equal(Expect(palette.Materials["cloth_padded"].Hex, "UPPER_ARMS"), Got(sleeve, "body"));
        // trim, source "item": the gorget, at trimValue of the item's material, NECK band.
        var gorget = Builder.Build("standard", "round", outfit.First(p => p.PieceId == "plate.gorget"), false).Recipe;
        Assert.Equal(Expect(palette.Materials["iron"].Hex, "NECK", trim: true), Got(gorget, "trim"));
        // hum, source "item" (albedo) and the hum mask (emissive): the amulet's stone.
        var amulet = Builder.Build("standard", "round", Dressed("acc.amulet") with { Material = "steel" }, false).Recipe;
        Assert.Equal(Expect(palette.Materials["steel"].Hex, "NECK"), Got(amulet, "hum"));
        Assert.Equal(1f, amulet.Palette["hum"].Emit);
        Assert.Equal(0f, amulet.Palette["body"].Emit);
        // void, source "palette.void": the great helm's slit, whatever its piece's material.
        var slit = Builder.Build("standard", "round", Dressed("helm.great.slit") with { Material = "steel" }, false).Recipe;
        Assert.Equal(Expect(palette.Void, "HEAD"), Got(slit, "void"));
        // tabard and emblem, source "emblemTable": the index the table gives, the emblem at emblemValue; villagers, muted.
        var tabard = Builder.Build("standard", "round", Dressed("faction.tabard") with { Material = "tabard.3" }, true).Recipe;
        Assert.Equal(Expect(palette.Tabard[3], "TORSO", muted: true), Got(tabard, "tabard"));
        var emblem = Builder.Build("standard", "round", Dressed("faction.emblem.circle") with { Material = "emblem.3" }, true).Recipe;
        Assert.Equal(Expect(LookColor.FromHex(palette.Tabard[3]).WithValue(palette.EmblemValue).ToHex(), "TORSO", muted: true), Got(emblem, "emblem"));
        // fixed, source "racePalette": the toy's always-worn mount bakes the swatch it names (armature) from the toy's
        // palette exactly as written, on a villager too (identity: never banded, never muted, D20 as amended).
        var toy = PeopleWorld.Toy.Value;
        var mountPiece = PeopleShipped.Worn(toy.Kit.Pieces["toy.mount"]) with { Param = "0.000,0.000,0.000,0.000,0.000" };
        var mount = toy.Builder.Build("toy", "standard", "blunt", mountPiece, true).Recipe;
        var armature = (string)PeopleWorld.ToyJson()["races"]!["toy"]!["palette"]!["armature"]!["hex"]!;
        Assert.Equal(armature.ToUpperInvariant(), Got(mount, "fixed"));
    }

    // ---- the hanging frame (D78) ---------------------------------------------------------------------------------------

    [Fact]
    public void HangingFrameIsTurnedIntoTheBind()
    {
        // The same arm-chain forms placed (a) in the bind, by the shipped kit, and (b) on an arm that hangs straight down
        // (arms.hangCtrl, bindSplayDeg 0, so no turn), then turned by the shipped bindSplayDeg outward about the forward
        // axis through the shoulder. D78 says they are one placement. Seats (a pad, studs), a hand anchor (studs, an
        // R-sized block) and the side's mirror are covered. The pivot is the kit's own shoulder, hangCtrl[0] (S7a: G's
        // (0, 0.9216, 0.1359), where revision 2 typed (0, 0.925, 0.135); a pivot 0.0035 off turns a point near the
        // shoulder 0.003 away at 55 degrees, which is how this case saw the stale number). Tolerance: the base row's
        // controls are the bind's turn (45 degrees since FX-2S; D101 said 55) rounded to 0.0001, which moves a point at
        // the hand by under 0.001.
        var root = KitJson();
        root["arms"]!["bindSplayDeg"] = 0.0;
        var arm = root["base"]!["bones"]!.AsArray().OfType<JsonObject>().First(b => (string?)b["id"] == "arm.R");
        arm["ctrl"] = root["arms"]!["hangCtrl"]!.DeepClone();
        var hanging = KitCatalog.Parse(root.ToJsonString());
        var hb = PeopleShipped.BuilderFor(hanging);
        var a = Kit.BindSplayDeg * Math.PI / 180;
        var sh = Kit.HangCtrl[0];
        var shoulder = new Vector3((float)sh.X, (float)sh.Y, (float)sh.Z);
        Vector3 Turn(Vector3 p, bool left)
        {
            var d = p - (left ? shoulder with { Z = -shoulder.Z } : shoulder);
            var t = left ? -a : a;
            var q = new Vector3(d.X, (float)(d.Y * Math.Cos(t) + d.Z * Math.Sin(t)), (float)(-d.Y * Math.Sin(t) + d.Z * Math.Cos(t)));
            return q + (left ? shoulder with { Z = -shoulder.Z } : shoulder);
        }
        static Vector3 CentreOf(PartDef p) => p switch
        {
            BlobDef b => b.Center, SlabDef s => s.Center, FacetDef f => f.Center,
            _ => throw new InvalidOperationException(p.Id),
        };
        var worst = 0f;
        foreach (var id in new[] { "pad.light.R", "pad.light.L", "bracer.studs.R", "bracer.studs.L", "glove.studs.R", "gauntlet.block.L", "couter.R" })
        {
            var piece = Dressed(id);
            var bind = Builder.Build("standard", "round", piece, false).Recipe;
            var hang = hb.Build("standard", "round", piece, false).Recipe;
            Assert.Equal(bind.Parts.Length, hang.Parts.Length);
            for (var i = 0; i < bind.Parts.Length; i++)
            {
                var want = Turn(CentreOf(hang.Parts[i]), id.EndsWith(".L", StringComparison.Ordinal));
                var got = CentreOf(bind.Parts[i]);
                var err = (want - got).Length();
                worst = Math.Max(worst, err);
                Assert.True(err < 0.002f, $"{id} part {bind.Parts[i].Id}: bind centre {got} is {err:0.0000} from the turned hanging centre {want}");
            }
        }
        _out.WriteLine($"worst bind-vs-turned-hang centre difference: {worst:0.00000} plan units");
    }

    // ---- shells, mirrors, frames -------------------------------------------------------------------------------------

    [Fact]
    public void ShellsInflateTheirBase()
    {
        var geo = Builder.Base("standard", "round");
        // Every bone s below is authored on the canonical body (D100) and lands on G's own joints through the canonical
        // frame's bone-s map, the ONE implementation (RaceTree.Canon, which PieceBuilder and the placer both call). S7a
        // re-typed this case from revision 2's raw spans (the sleeve's [0, 0.75], the billow's peak at leg s 0.55),
        // which now sit at G's mapped s; what it pins is unchanged: a shell is its base plus t, key by key.
        var canon = RaceTree.Canon(Kit, KitCatalog.Planoman, "standard", "round");
        Assert.False(canon.IsIdentity);
        // A layer-1 shell on a loft: every re-sampled key is the base half-axes plus t at the key's bone s (the sleeve's
        // t keys, 0.016 at s 0 and 0.024 at s 0.75, ride the same map as its span).
        var sleeve = (LoftDef)Builder.Build("standard", "round", Dressed("robe.sleeve.R"), false).Recipe.Parts[0];
        var baseArm = geo.Loft("arm.R");
        var s1 = canon.BoneS("arm.R", 0.75);
        Assert.Equal("arm.R", sleeve.Bone);
        Assert.Equal(0f, sleeve.T0);
        Assert.Equal(s1, sleeve.T1, 5);
        foreach (var k in sleeve.Prof)
        {
            var s = sleeve.T1 * k.S;
            var t = 0.016 + (0.024 - 0.016) * s / s1;
            var (ba, bb) = geo.ProfileAt(baseArm, s);
            Assert.Equal(ba + t, k.A, 5);
            Assert.Equal(bb + t, k.B, 5);
        }
        // The billow's peak (t 0.074 at canonical leg s 0.55) is a profile key: the 1/8 grid alone would round it off.
        var billow = (LoftDef)Builder.Build("standard", "round", Dressed("trousers.billow.R"), false).Recipe.Parts[0];
        var peakS = canon.BoneS("leg.R", 0.55);
        var peak = billow.Prof.Single(k => Math.Abs(billow.T0 + (billow.T1 - billow.T0) * k.S - peakS) < 1e-5);
        Assert.Equal(geo.ProfileAt(geo.Loft("leg.R"), peakS).A + 0.074, peak.A, 5);
        // A layer-2 shell is raised to t_under + tMin: the boot shaft over the light trousers (t 0.014) is 0.028.
        var shaft = Dressed("boot.shaft.R");
        var over = PeopleShipped.Finish(new[] { PeopleShipped.Worn(Kit.Pieces["trousers.R"]), PeopleShipped.Worn(Kit.Pieces["boot.shaft.R"]) }, "standard")
                                .First(p => p.PieceId == "boot.shaft.R");
        Assert.Equal("0.000", shaft.Param);
        Assert.Equal("0.014", over.Param);
        var bare = (LoftDef)Builder.Build("standard", "round", shaft, false).Recipe.Parts[0];
        var covered = (LoftDef)Builder.Build("standard", "round", over, false).Recipe.Parts[0];
        var s0 = bare.T0 + (bare.T1 - bare.T0) * bare.Prof[0].S;
        var leg0 = geo.ProfileAt(geo.Loft("leg.R"), s0).A;
        Assert.Equal(leg0 + 0.014, bare.Prof[0].A, 5);
        Assert.Equal(leg0 + 0.014 + 0.014, covered.Prof[0].A, 5);
        // A band stands d proud of what is under it: the tunic's belt over the tunic (t_out 0.014) is 0.030.
        var belt = PeopleShipped.Finish(new[] { PeopleShipped.Worn(Kit.Pieces["tunic.torso"]), PeopleShipped.Worn(Kit.Pieces["tunic.belt"]) }, "standard")
                                .First(p => p.PieceId == "tunic.belt");
        var band = (LoftDef)Builder.Build("standard", "round", belt, false).Recipe.Parts[0];
        var torso0 = geo.ProfileAt(geo.Loft("torso"), band.T0 + (band.T1 - band.T0) * band.Prof[0].S).A;
        Assert.Equal(torso0 + 0.014 + 0.016, band.Prof[0].A, 5);
        Assert.Equal((CapKind.Flat, CapKind.Flat), (band.CapStart, band.CapEnd));
    }

    [Fact]
    public void SeatsReadWhatIsUnder()
    {
        // D72, spec 5.4: a seated part stands on the OUTERMOST PRESENT surface, so the same pad worn over a sleeve sits
        // the sleeve's thickness farther out than on the bare shoulder; and a panel's hinge moves out past a bulge under
        // it (the robe's back shin panel over the billowing trousers, O10C-3), by the offset LookOutfit measured.
        static Vector3 Centre(BodyRecipe r) => r.Parts[0] switch { BlobDef b => b.Center, SlabDef s => s.Center, _ => throw new InvalidOperationException() };
        var bare = Dressed("pad.light.R");
        var dressed = PeopleShipped.Finish(new[] { PeopleShipped.Worn(Kit.Pieces["tunic.sleeve.R"]), PeopleShipped.Worn(Kit.Pieces["pad.light.R"]) }, "standard")
                                   .First(p => p.PieceId == "pad.light.R");
        Assert.Equal("0.000", bare.Param);
        Assert.Equal("0.014", dressed.Param);
        var moved = (Centre(Builder.Build("standard", "round", dressed, false).Recipe) - Centre(Builder.Build("standard", "round", bare, false).Recipe)).Length();
        _out.WriteLine($"pad.light.R over the tunic sleeve moved {moved:0.00000} plan units (t_out 0.014)");
        Assert.True(Math.Abs(moved - 0.014) < 0.001, $"the pad moved {moved} for a sleeve 0.014 thick");

        // The bare panel is the reference, with its own Param: on G the rest frame (D108) places every leg panel against
        // the leg posed in the rig's rest crouch, and the crouched knee already needs a small hinge offset under the
        // back-shin panel with nothing worn (0.007 at the standard build, S7a; revision 2's straight leg needed 0), so
        // the move the billow causes is the difference of the two placements. The rest frame turns the panel by a few
        // degrees about the knee, under the 0.004 tolerance's reach along x.
        var panel = Dressed("robe.panel.BS.R");
        var overBillow = PeopleShipped.Finish(new[] { PeopleShipped.Worn(Kit.Pieces["trousers.billow.R"]), PeopleShipped.Worn(Kit.Pieces["robe.panel.BS.R"]) }, "standard")
                                      .First(p => p.PieceId == "robe.panel.BS.R");
        double Part(LookPiece p, int i) => double.Parse(p.Param.Split(',')[i], System.Globalization.CultureInfo.InvariantCulture);
        var hinge = Part(overBillow, 1) - Part(panel, 1);
        var tTop = Part(overBillow, 0) - Part(panel, 0);
        var back = -(Centre(Builder.Build("standard", "round", overBillow, false).Recipe) - Centre(Builder.Build("standard", "round", panel, false).Recipe)).X;
        _out.WriteLine($"robe.panel.BS.R over the billow: Param {overBillow.Param} (bare {panel.Param}), moved back {back:0.00000}");
        // Revision 4 (F1a, re-typing W2c's tuning, D162): W2c moved the back-shin panel's top below the knee (top 0.26),
        // where the billow is narrower, so the bulge it hinges over is 0.025 (Param 0.039,0.045 over the billow against
        // the bare panel's 0.000,0.020), under revision 3's floor of 0.03. The floor is now 0.02: a hinge that ignored the
        // billow moves 0 (the bare panel's own crouch offset cancels in the difference), so the row still proves that
        // LookOutfit measures what is under the panel; the legacy kit keeps W2c's panel until AR8.
        Assert.True(hinge > 0.02, $"LookOutfit measured no bulge under the panel ({overBillow.Param} against bare {panel.Param})");
        Assert.True(Math.Abs(back - (hinge + tTop)) < 0.004, $"the panel moved {back} back for a hinge {hinge} plus t_top {tTop} beyond the bare panel's");
    }

    /// <summary>
    /// D100 rule 3 on the shipped G (S7a's done-when): the thin bands written as R minus a bare number on the head's
    /// y axis (cap.band's R.y - 0.086, helm.open.rim's R.y - 0.084, helm.great.rim's R.y - 0.088, authored on revision
    /// 2's head of y-radius 0.098) keep a positive height on G's smaller heads (0.0714-0.0818), because the canonical
    /// frame maps R + d to R (1 + d / R_canon): 0.0737 x (1 - 0.086 / 0.098) = 0.0090 on the round head. Every head and
    /// build. Its fixture: the same kit without its canon block (the maps off) gives each band a negative height on G,
    /// so the piece cannot be built as written.
    /// </summary>
    [Fact]
    public void ThinHeadBandsKeepAHeight()
    {
        var bands = new (string Id, double D)[] { ("cap.band", 0.086), ("helm.open.rim", 0.084), ("helm.great.rim", 0.088) };
        static double HalfY(BodyRecipe r) => r.Parts[0] switch { BlobDef b => b.Radii.Y, SlabDef s => s.Half.Y, var p => throw new InvalidOperationException(p.Id) };
        foreach (var build in PeopleKit.Builds)
            foreach (var head in PeopleKit.Heads)
                foreach (var (id, d) in bands)
                {
                    var res = Builder.Build(build, head, Dressed(id, build), false);
                    Assert.True(res.InvalidReason is null, $"{id} {build}/{head}: {res.InvalidReason}");
                    var ry = Kit.Heads[head].Radii.Y;
                    var want = ry * (1 - d / Kit.Canon!.Radii["head"].Y);
                    var got = HalfY(res.Recipe);
                    if (build == "standard") _out.WriteLine($"{id} on the {head} head: height {got:0.00000} plan units (R.y {ry:0.0000})");
                    Assert.True(got > 0, $"{id} {build}/{head}: height {got}");
                    Assert.Equal(want, got, 5);
                }

        var root = KitJson();
        root.Remove("canon");
        var unmapped = PeopleShipped.BuilderFor(KitCatalog.Parse(root.ToJsonString()));
        foreach (var (id, _) in bands)
        {
            var res = unmapped.Build("standard", "round", Dressed(id), false);
            var reading = res.InvalidReason is null ? $"height {HalfY(res.Recipe):0.00000}" : $"invalid ({res.InvalidReason})";
            _out.WriteLine($"without canon: {id} {reading}");
            Assert.True(res.InvalidReason is not null || HalfY(res.Recipe) <= 0, $"without canon {id} still kept a height on G");
        }
    }

    /// <summary>
    /// D100 rule 3 on a named anchor written with no "off" (FX-2S, S7a's departure 1): on the canonical maps the builder
    /// maps an anchored form's offset axis by axis, and for a place that writes no offset it stands in a zero triple. That
    /// triple was once built from integer literals, whose JsonValues KitExpr.Eval refuses as doubles ("a value of type
    /// System.Int32 cannot be converted to a System.Double"), so every such form was drawn as the marked placeholder at
    /// every build and head; S7a worked round it by writing the great helm's horn an explicit [0, 0, 0]. The rows: the
    /// horn with its explicit offset removed (an anchored loft, the "anchor" place mode) and two fixture pieces, a blob on
    /// the head and studs on the hand (the studs' own anchor path), each built with no offset and with an explicit zero
    /// one: both must build, valid and with no placeholder part, to the same geometry. The old integer triple turns every
    /// row red.
    /// </summary>
    [Fact]
    public void AnAnchoredFormWithoutAnOffBuildsOnTheMaps()
    {
        var root = KitJson();
        var horn = root["pieces"]!.AsArray().OfType<JsonObject>().Single(p => (string?)p["id"] == "helm.great.horn.X");
        var hornPlace = horn["parts"]![0]!["place"]!.AsObject();
        Assert.True(hornPlace.Remove("off"), "the shipped horn writes no explicit off: the row would test nothing");
        foreach (var (id, part) in new[]
        {
            ("test.knob", """{ "kind": "blob", "place": { "anchor": "head" }, "radii": [0.010, 0.010, 0.010] }"""),
            ("test.knob.off", """{ "kind": "blob", "place": { "anchor": "head", "off": [0, 0, 0] }, "radii": [0.010, 0.010, 0.010] }"""),
            ("test.studs.X", """{ "form": "studs", "place": { "anchor": "hand.X" }, "n": 2, "step": [0, 0, 0.016], "r": 0.012 }"""),
            ("test.studs.off.X", """{ "form": "studs", "place": { "anchor": "hand.X", "off": [0, 0, 0] }, "n": 2, "step": [0, 0, 0.016], "r": 0.012 }"""),
        })
        {
            var slot = id.StartsWith("test.knob", StringComparison.Ordinal) ? "HEAD" : "HANDS";
            root["pieces"]!.AsArray().Add(JsonNode.Parse($$"""{ "id": "{{id}}", "slot": "{{slot}}", "layer": 4, "surface": "trim", "parts": [ {{part}} ] }"""));
        }
        var kit = KitCatalog.Parse(root.ToJsonString());
        Assert.NotNull(kit.Canon);   // the maps are on: the anchored path is the one under test
        var builder = PeopleShipped.BuilderFor(kit);
        foreach (var (bare, twin, shipped) in new[]
        {
            ("helm.great.horn.R", "helm.great.horn.R", true), ("helm.great.horn.L", "helm.great.horn.L", true),
            ("test.knob", "test.knob.off", false), ("test.studs.R", "test.studs.off.R", false), ("test.studs.L", "test.studs.off.L", false),
        })
            foreach (var build in PeopleKit.Builds)
                foreach (var head in PeopleKit.Heads)
                {
                    var a = builder.Build(build, head, PeopleShipped.Worn(kit.Pieces[bare]), false);
                    var b = (shipped ? Builder : builder).Build(build, head, PeopleShipped.Worn((shipped ? Kit : kit).Pieces[twin]), false);
                    Assert.True(a.InvalidReason is null, $"{bare} {build}/{head} with no off: {a.InvalidReason}");
                    Assert.DoesNotContain(a.Recipe.Parts, p => p.Swatch == PieceBuilder.MissDarkSwatch);
                    Assert.True(b.InvalidReason is null, $"{twin} {build}/{head}: {b.InvalidReason}");
                    Assert.Equal(b.Recipe.Parts.Select(p => Describe(p).Replace(twin, bare, StringComparison.Ordinal)), a.Recipe.Parts.Select(Describe));
                }
    }

    [Fact]
    public void LeftIsTheMirroredRight()
    {
        foreach (var id in new[] { "robe.panel.F", "pad.light", "bracer.studs", "helm.great.horn", "mail.skirt.O", "robe.panelhem.O" })
        {
            var r = Builder.Build("standard", "round", Dressed(id + ".R"), false).Recipe;
            var l = Builder.Build("standard", "round", Dressed(id + ".L"), false).Recipe;
            var mirrored = r.Parts.Select(BodyRules.Mirror).ToArray();
            Assert.Equal(mirrored.Length, l.Parts.Length);
            for (var i = 0; i < l.Parts.Length; i++)
                Assert.Equal(Describe(mirrored[i]), Describe(l.Parts[i]));
        }
    }

    /// <summary>A part's geometry and references as text, numbers at 1e-5 (records compare arrays by reference).</summary>
    private static string Describe(PartDef p)
    {
        static string N(float v) => Math.Round(v, 5).ToString("0.#####", System.Globalization.CultureInfo.InvariantCulture);
        static string V(Vector3 v) => $"({N(v.X)},{N(v.Y)},{N(v.Z)})";
        var head = $"{p.Id}|{p.Kind}|{p.Swatch}|{p.Rides}|{p.Bone}|{p.JoinPart}|{N(p.JoinK)}|{p.Op}|{p.Fuse}";
        return head + p switch
        {
            LoftDef l => $"|{string.Join(";", l.Ctrl.Select(V))}|{N(l.T0)}-{N(l.T1)}|{string.Join(";", l.Prof.Select(k => $"{N(k.S)},{N(k.A)},{N(k.B)}"))}|{l.CapStart}{l.CapEnd}",
            BlobDef b => $"|{V(b.Center)}|{V(b.Radii)}|{N(b.Rot.X)},{N(b.Rot.Y)},{N(b.Rot.Z)},{N(b.Rot.W)}|{N(b.E)}",
            SlabDef s => $"|{V(s.Center)}|{V(s.Half)}|{N(s.Rot.X)},{N(s.Rot.Y)},{N(s.Rot.Z)},{N(s.Rot.W)}",
            FacetDef f => $"|{V(f.Center)}|{N(f.Radius)}|{N(f.HalfDepth)}|{N(f.Rot.X)},{N(f.Rot.Y)},{N(f.Rot.Z)},{N(f.Rot.W)}",
            MembraneDef m => $"|{string.Join(";", m.Spars.Select(sp => string.Join(",", sp.Select(V))))}|{N(m.Thickness)}|{m.ScallopCount}",
            _ => "",
        };
    }

    [Fact]
    public void PiecesRideTheBodysSkeleton()
    {
        // Spec 5.2: a piece's Bones are the base recipe's own array, so its skin indices are the body's joint order
        // (BodyRules.JointOrder) and assembly never remaps a bone; and it sits on the build's lattice.
        var geo = Builder.Base("standard", "round");
        foreach (var p in PeopleShipped.EveryWornPiece.Value.Take(40))
        {
            var r = Builder.Build("standard", "round", p, false).Recipe;
            Assert.Equal(BodyRules.JointOrder(geo.Recipe), BodyRules.JointOrder(r));
            Assert.Equal(PeopleShipped.Kit.Value.Lattice("standard").Cells, r.PieceCells);
            Assert.Equal(PeopleShipped.Kit.Value.Lattice("standard").Origins, r.PieceOrigins);
            Assert.Equal(BodyRecipe.Fnv1a64(r.CanonicalText()), r.Hash);
            Assert.All(r.Parts, part => Assert.True(part.Rides is null || BodyRules.JointOrder(r).Contains(part.Rides), $"{p.PieceId}: {part.Id} rides {part.Rides}"));
        }
    }

    [Fact]
    public void PlaceholdersAreMarked()
    {
        // D21: a placeholder piece (an unknown subtype's) and an unknown piece id both draw the MISS-banded band.
        var ph = Builder.Build("standard", "round", new LookPiece("placeholder.chestplate", "unknown", 3, "TORSO", "body", "chestplate", ""), false);
        Assert.Null(ph.InvalidReason);
        Assert.Empty(ph.Notices);
        var band = Assert.Single(ph.Recipe.Parts);
        Assert.Equal("spine", ((LoftDef)band).Bone);                                    // the torso loft's bone
        Assert.Equal(PieceBuilder.MissDarkSwatch, band.Swatch);
        Assert.Contains(band.Regions, r => r.Kind == RegionKind.Band && r.Swatch == PieceBuilder.MissSwatch && r.Count == 6);
        Assert.Equal("#FF00FF", "#" + ph.Recipe.Palette[PieceBuilder.MissSwatch].Srgb.ToHtml(false).ToUpperInvariant());
        Assert.True(BodyMesher.Build(ph.Recipe, Cfg, 0, Par).IndicesCcw.Length > 0);

        var unknown = Builder.Build("standard", "round", new LookPiece("no.such.piece", "iron", 4, "HEAD", "body", "helmet", ""), false);
        Assert.NotNull(unknown.InvalidReason);
        Assert.Single(unknown.Notices);
        Assert.Equal("neck", ((LoftDef)Assert.Single(unknown.Recipe.Parts)).Bone);      // a helmet's band rings the neck
    }

    [Fact]
    public void EulerAnglesRoundTrip()
    {
        // The builder writes every frame it computes as Euler degrees for the species parser; read back by the body
        // system's own rule (BodyRules.EulerDegrees) it must be the same rotation, gimbal lock included.
        foreach (var (x, y, z) in new[] { (0.0, 0.0, 0.0), (10.0, -20.0, 30.0), (-120.0, 45.0, 170.0), (33.0, 90.0, -15.0), (5.0, -90.0, 60.0), (179.0, 1.0, -179.0) })
        {
            var m = PieceRotation.FromEulerDegrees(x, y, z);
            var (ex, ey, ez) = m.ToEulerDegrees();
            var q = BodyRules.EulerDegrees(new Vector3((float)ex, (float)ey, (float)ez));
            foreach (var v in new[] { new Vector3(1, 0, 0), new Vector3(0, 1, 0), new Vector3(0, 0, 1), new Vector3(0.3f, -0.5f, 0.8f) })
                Assert.True((m.Apply(v) - q * v).Length() < 1e-4f, $"({x}, {y}, {z}) -> ({ex:0.###}, {ey:0.###}, {ez:0.###}) turns {v} differently");
        }
    }
}
