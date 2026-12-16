using System.Globalization;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// T4, TIER CHANGES SHAPE VISIBLY: the close half's visibility and the distance half's headless replica
/// (PEOPLE_AND_GEAR_BUILD_SPEC 11.1 T4, D17, D89, R3, R8; task W2d). W1c's PieceBuilderTests.EveryStepAddsStructure owns
/// the structural half (a step adds or replaces a piece, never a scale); the sheets (people_sheet.py, W2c) own the eye8,
/// game14 and eye14 captures, which are the gate.
///
/// The close half (CloseHalf, D17): for every family, variant and step T to T+1, worn alone over the base at rest, every
/// ADDED piece stands at least layering.visibleStep proud of the union of everything under it (the largest field_under
/// over the piece's vertices: the signed distance to the base body and every other present piece of its layer or below),
/// and every REPLACEMENT stands that far from the piece it replaces (the largest |field_old| over the new piece's
/// vertices); measured on the LOD0 meshes, CPU-skinned at rest, in plan units. A piece with no vertex (a band narrower
/// than a lattice cell meshes empty, W1c flag 1) stands nowhere and fails.
///
/// The distance half's replica (ThirdStepChangesTheOutline, D89): the CPU-skinned rest meshes of steps 2 and 3, worn
/// alone (standard build, round head, variant 0), rasterised orthographically at game14's scale (53.1 px per tile at the
/// 1080-px frame, spec 12), level, front and three-quarter (yaw 45); full masks and region masks (triangles whose three
/// vertices are weighted most to a joint of the slot's set); each full mask opened by a 2x2 square, so only mass at least
/// 2 px thick counts; the window is the union of the two region masks dilated by 2 px. Row (a), the bracket: the pixels
/// where the opened step-2 and step-3 masks differ inside the window cover at least 0.012 tiles^2 in the better of the two
/// views. Row (b), the signature's outline IoU, is printed for W2c beside it (the captures gate it). Nothing below the
/// ground is drawn (the canvas starts at y 0).
///
/// Shipped-kit cases carry KitTuningSkip (W2c). Fixtures, unskipped, red as designed: revision 2's light chest, whose step
/// 3 adds only studs on the front (bracket about 0); a step 3 whose only addition is a band 0.016 proud (its 1-px rim is
/// removed by the opening), and one that adds a whisker (a rod under a pixel thick, 0.72 plan units long: area only the
/// opening keeps from counting); revision 0's tunic.hemband at d 0.006 (the close rule). Green twins: a step 3 that adds a
/// flare standing 0.05 proud of the sleeve; the hem band at d 0.020.
///
/// Mutations that turn this file red (scratchpad/w13/appendixA/W2d.md): skip the 2x2 opening (the whisker fixture goes
/// green); take field_under against the base body only (the d 0.006 band reads 0.020 proud of the skin and
/// goes green); flip the signed distance (the d 0.006 band goes green).
///
/// REVISION 4 (F1a, W2c-F6, D162). The two Planoman cases read only the families the player's race may wear
/// (PlanomanFamilies: no `races` list); a race-only family is worn only on its own race, by both halves, in
/// RaceOnlyFamiliesStepVisiblyOnTheirOwnRace (LegacyKitSkip, review-2 note 1: legacy gear on a race, which AR6 replaces;
/// its fixture ARaceOnlyFamilyIsWornOnItsOwnRace runs unskipped on the toy race). Mutation
/// (scratchpad/w13/appendixA/F1a.md): let PlanomanFamilies keep the race-only families (W2c's reading) - both Planoman
/// cases go red on exactly the race rows.
/// </summary>
public class StepVisibilityTests
{
    private readonly ITestOutputHelper _out;

    public StepVisibilityTests(ITestOutputHelper output) => _out = output;

    private static PeopleWorld Shipped => PeopleWorld.Shipped.Value;

    /// <summary>Pixels per tile at game14 at the 1080-px frame (spec 12).</summary>
    internal const float Game14Scale = 53.1f;
    /// <summary>The bracket's floor for armor, tiles^2 (spec 11.1 T4 (a)).</summary>
    internal const double ArmorBracket = 0.012;
    /// <summary>The signature's outline-IoU ceiling (spec 11.1 T4 (b)); printed, the captures gate it.</summary>
    internal const double SignatureIou = 0.85;

    // ==================================================================================================================
    // The close half
    // ==================================================================================================================

    internal sealed record CloseRow(string Family, int Step, string Variant, string Piece, string Kind, double Proud, double Floor)
    {
        public bool Ok => Proud >= Floor;

        public override string ToString() => string.Create(CultureInfo.InvariantCulture,
            $"{Family,-22} s{Step - 1}->s{Step} {Variant,-3} {Kind,-8} {Piece,-24} {Proud:+0.0000;-0.0000} plan (floor {Floor:0.000}){(Ok ? "" : "  <- NOT VISIBLE")}");
    }

    /// <summary>The new id each replaced id becomes at <paramref name="step"/>, side for side (KitCatalog.PiecesFor's rule).</summary>
    private static Dictionary<string, string> ReplacedBy(KitFamily f, int step)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!f.Replaces.TryGetValue(step, out var reps)) return map;
        foreach (var (oldRef, newRefs) in reps)
        {
            var sides = oldRef.EndsWith(".X", StringComparison.Ordinal) ? new[] { "R", "L" } : new[] { "" };
            foreach (var side in sides)
            {
                var oldId = side.Length > 0 ? oldRef[..^1] + side : oldRef;
                foreach (var n in newRefs)
                    foreach (var newId in n.EndsWith(".X", StringComparison.Ordinal) && side.Length > 0 ? new[] { n[..^1] + side } : KitCatalog.Expand(n))
                        map[newId] = oldId;
            }
        }
        return map;
    }

    /// <summary>The close half for one family: a row per added or replacing piece at every step and variant. Revision 4
    /// (W2c-F6, F1a): worn by <paramref name="race"/> (Planoman, the player's race, unless named): the outfit is the
    /// SOURCE family, dressed through the race's fit (PeopleWorld.WearRace; Planoman wears it as built), the pieces each
    /// step adds are read from the family the race DRAWS (PeopleWorld.Drawn), and the body is posed at the look's own rest
    /// (Figure.Rest, which for Planoman is the rest this half always used). A Planoman row is unchanged.</summary>
    internal static List<CloseRow> CloseHalf(PeopleWorld w, string slot, string family, string race = KitCatalog.Planoman)
    {
        var rows = new List<CloseRow>();
        var f = w.Kit.Families[slot][family];
        var floor = w.Kit.Layering.VisibleStep;
        for (var step = 2; step <= 4; step++)
        {
            var variants = f.VariantsAt(step);
            for (var v = variants.Count == 0 ? -1 : 0; v < Math.Max(variants.Count, 0); v++)
            {
                var vName = v < 0 ? "-" : variants[v].Id;
                var before = f.VariantsAt(step - 1);
                var vb = v < 0 ? -1 : before.ToList().FindIndex(x => x.Id == variants[v].Id);
                if (vb < 0 && before.Count > 0) vb = 0;
                var oNow = new Outfit(slot, family, step, v);
                var oBefore = new Outfit(slot, family, step - 1, vb);
                var (fNow, dvNow) = w.Drawn(race, oNow);
                var (fBefore, dvBefore) = w.Drawn(race, oBefore);
                var idsBefore = w.Kit.PiecesFor(fBefore, step - 1, dvBefore).ToHashSet(StringComparer.Ordinal);
                var idsNow = w.Kit.PiecesFor(fNow, step, dvNow);
                var added = idsNow.Where(id => !idsBefore.Contains(id)).ToArray();
                if (added.Length == 0) continue;
                var replaced = ReplacedBy(fNow, step);
                var lookNow = w.WearRace(race, "standard", new[] { oNow });
                var lookBefore = w.WearRace(race, "standard", new[] { oBefore });
                var figNow = w.Assemble(lookNow, 0);
                var figThen = w.Assemble(lookBefore, 0);
                var now = new PosedLook(figNow, figNow.Rest());
                var then = new PosedLook(figThen, figThen.Rest());
                var unit = now.Figure.Unit;
                foreach (var id in added)
                {
                    var i = lookNow.Pieces.ToList().FindIndex(p => p.PieceId == id);
                    var famName = race == KitCatalog.Planoman ? $"{slot}.{family}" : $"{race} {slot}.{family}";
                    if (i < 0) { rows.Add(new CloseRow(famName, step, vName, id, "hidden", double.NegativeInfinity, floor)); continue; }
                    var pts = now.Points(i);
                    if (pts.Length == 0) { rows.Add(new CloseRow(famName, step, vName, id, "empty", double.NegativeInfinity, floor)); continue; }
                    if (replaced.TryGetValue(id, out var oldId) && lookBefore.Pieces.ToList().FindIndex(p => p.PieceId == oldId) is var oi and >= 0)
                    {
                        // A replacement: the largest |field_old| over the new piece's vertices.
                        var old = then.PieceBvh(oi);
                        var best = pts.Max(q => Math.Abs(old.Signed(q).Signed));
                        rows.Add(new CloseRow(famName, step, vName, id, "replaces", best / unit, floor));
                        continue;
                    }
                    // An addition: the largest field_under, the union being the base body and every other present piece of
                    // this piece's layer or below.
                    var layer = lookNow.Pieces[i].Layer;
                    var under = new List<TriBvh> { now.BaseBvh };
                    for (var j = 0; j < lookNow.Pieces.Count; j++)
                        if (j != i && lookNow.Pieces[j].Layer <= layer && !now.PieceBvh(j).Empty) under.Add(now.PieceBvh(j));
                    var proud = pts.Max(q => under.Min(b => b.Signed(q).Signed));
                    rows.Add(new CloseRow(famName, step, vName, id, "adds", proud / unit, floor));
                }
            }
        }
        return rows;
    }

    /// <summary>Every family the player's race may wear (a race-only family is the race's: W2c-F6, below).</summary>
    [Fact(Skip = PeopleTestGates.KitTuningSkip)]
    public void EveryStepAddsAVisiblePiece()
    {
        var w = Shipped;
        var fams = PlanomanFamilies(w);
        var all = new List<CloseRow>[fams.Length];
        Parallel.For(0, fams.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, k => all[k] = CloseHalf(w, fams[k].Slot, fams[k].Family));
        var rows = all.SelectMany(r => r).ToArray();
        foreach (var r in rows) _out.WriteLine(r.ToString());
        var bad = rows.Where(r => !r.Ok).ToArray();
        Assert.True(bad.Length == 0, $"{bad.Length} step pieces not visible:\n" + string.Join("\n", bad.Select(r => r.ToString())));
    }

    /// <summary>Revision 0's tunic.hemband (d 0.006) stands under visibleStep and is red; the same band at d 0.020 is
    /// green. Both are 0.12 wide, so they mesh at LOD0 and the rule, not an empty mesh, decides.</summary>
    [Fact]
    public void AThinBandIsNotAVisibleStep()
    {
        var w = PeopleWorld.Fixture("hem bands", j =>
        {
            foreach (var (id, d) in new[] { ("test.band6", "0.006"), ("test.band20", "0.020") })
            {
                PeopleWorld.AddPiece(j, $$"""{ "id": "{{id}}", "surface": "trim", "layer": 3, "parts": [ { "form": "band", "base": "torso", "s": 0.06, "w": 0.12, "d": {{d}} } ] }""");
                j["families"]!["chestplate"]![id] = JsonNode.Parse($$"""
                    { "weight": "light", "baseMaterial": "leather", "armSplayDeg": 6,
                      "steps": { "1": ["tunic.torso"], "2": ["{{id}}"], "3": [], "4": [] }, "replaces": {}, "variants": [], "signature": [] }
                    """);
            }
        });
        var thin = CloseHalf(w, "chestplate", "test.band6").Single(r => r.Piece == "test.band6");
        var thick = CloseHalf(w, "chestplate", "test.band20").Single(r => r.Piece == "test.band20");
        _out.WriteLine(thin.ToString());
        _out.WriteLine(thick.ToString());
        Assert.False(thin.Ok, "a band 0.006 proud passed the close rule");
        Assert.True(thick.Ok, "a band 0.020 proud failed the close rule");
    }

    // ==================================================================================================================
    // The distance half's replica
    // ==================================================================================================================

    /// <summary>The joints of each armor slot's region mask (spec 11.1 T4's distance half).</summary>
    internal static readonly IReadOnlyDictionary<string, string[]> RegionJoints = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["chestplate"] = new[] { "spine.0", "spine.1", "spine.2", "neck.0", "arm.R.0", "arm.L.0", "leg.R.0", "leg.L.0" },
        ["helmet"] = new[] { "neck.0", "head.0", "jaw.0" },
        ["gauntlets"] = new[] { "arm.R.1", "arm.R.2", "arm.L.1", "arm.L.2" },
        ["leggings"] = new[] { "leg.R.0", "leg.R.1", "leg.R.2", "leg.L.0", "leg.L.1", "leg.L.2" },
        ["boots"] = new[] { "leg.R.1", "leg.R.2", "leg.L.1", "leg.L.2" },
    };

    /// <summary>A binary image: W x H, row 0 at the top.</summary>
    internal sealed class Mask
    {
        public Mask(int w, int h) { W = w; H = h; Px = new bool[w * h]; }
        public int W { get; }
        public int H { get; }
        public bool[] Px { get; }
        public bool this[int x, int y] => x >= 0 && y >= 0 && x < W && y < H && Px[y * W + x];
        public int Count => Px.Count(b => b);

        public Mask Map(Func<int, int, bool> f)
        {
            var m = new Mask(W, H);
            for (var y = 0; y < H; y++) for (var x = 0; x < W; x++) m.Px[y * W + x] = f(x, y);
            return m;
        }

        /// <summary>Opening by a 2x2 square: an erosion then a dilation by the same element, so every feature thinner
        /// than 2 px (and the facet and anti-aliasing fringe) is removed and everything thicker is kept as it was.</summary>
        public Mask Open2x2()
        {
            var e = Map((x, y) => this[x, y] && this[x + 1, y] && this[x, y + 1] && this[x + 1, y + 1]);
            return Map((x, y) => e[x, y] || e[x - 1, y] || e[x, y - 1] || e[x - 1, y - 1]);
        }

        /// <summary>Dilation by a (2r+1)-square (r px in every direction).</summary>
        public Mask Dilate(int r)
        {
            var src = this;
            return Map((x, y) =>
            {
                for (var dy = -r; dy <= r; dy++) for (var dx = -r; dx <= r; dx++) if (src[x + dx, y + dy]) return true;
                return false;
            });
        }

        /// <summary>The contour: set pixels with a 4-neighbour unset.</summary>
        public Mask Contour() => Map((x, y) => this[x, y] && (!this[x - 1, y] || !this[x + 1, y] || !this[x, y - 1] || !this[x, y + 1]));
    }

    /// <summary>
    /// The full and region masks of a posed figure, orthographic and level, at <paramref name="scale"/> px per tile, the
    /// figure turned by <paramref name="yawDeg"/> (0 the front, 45 the three-quarter). The canvas is fixed (3.2 tiles wide,
    /// centred on the body axis, and 2.6 tiles tall from the ground up), so two looks are compared pixel for pixel and
    /// nothing below the ground is drawn. A pixel is set when its centre is inside a projected triangle.
    /// </summary>
    internal static (Mask Full, Mask Region) Masks(Figure f, PosedSkin pose, double yawDeg, IReadOnlyCollection<string> regionJoints, float scale)
    {
        var (p, _) = f.Posed(pose);
        var rig = f.World.Assembler.Rig(f.Base);
        var set = regionJoints.Select(rig.IndexOf).Where(i => i >= 0).ToHashSet();
        var dom = CpuSkin.DominantJoint(f.Arrays);
        const float halfWidth = 1.6f, height = 2.6f;
        var w = (int)Math.Ceiling(2 * halfWidth * scale);
        var h = (int)Math.Ceiling(height * scale);
        var full = new Mask(w, h);
        var region = new Mask(w, h);
        var yaw = yawDeg * Math.PI / 180.0;
        float s = (float)Math.Sin(yaw), c = (float)Math.Cos(yaw);
        var uv = p.Select(q => ((q.X * s + q.Z * c + halfWidth) * scale, (height - q.Y) * scale)).ToArray();
        var tri = f.Triangles;
        for (var t = 0; t + 2 < tri.Length; t += 3)
        {
            var inRegion = set.Contains(dom[tri[t]]) && set.Contains(dom[tri[t + 1]]) && set.Contains(dom[tri[t + 2]]);
            Fill(full, uv[tri[t]], uv[tri[t + 1]], uv[tri[t + 2]]);
            if (inRegion) Fill(region, uv[tri[t]], uv[tri[t + 1]], uv[tri[t + 2]]);
        }
        return (full, region);
    }

    private static void Fill(Mask m, (float X, float Y) a, (float X, float Y) b, (float X, float Y) c)
    {
        var x0 = Math.Max(0, (int)Math.Floor(Math.Min(a.X, Math.Min(b.X, c.X)) - 0.5f));
        var x1 = Math.Min(m.W - 1, (int)Math.Ceiling(Math.Max(a.X, Math.Max(b.X, c.X)) - 0.5f));
        var y0 = Math.Max(0, (int)Math.Floor(Math.Min(a.Y, Math.Min(b.Y, c.Y)) - 0.5f));
        var y1 = Math.Min(m.H - 1, (int)Math.Ceiling(Math.Max(a.Y, Math.Max(b.Y, c.Y)) - 0.5f));
        var area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        if (Math.Abs(area) < 1e-9f) return;
        for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
            {
                float px = x + 0.5f, py = y + 0.5f;
                var w0 = (b.X - a.X) * (py - a.Y) - (b.Y - a.Y) * (px - a.X);
                var w1 = (c.X - b.X) * (py - b.Y) - (c.Y - b.Y) * (px - b.X);
                var w2 = (a.X - c.X) * (py - c.Y) - (a.Y - c.Y) * (px - c.X);
                if ((w0 >= 0 && w1 >= 0 && w2 >= 0) || (w0 <= 0 && w1 <= 0 && w2 <= 0)) m.Px[y * m.W + x] = true;
            }
    }

    internal sealed record DistanceRow(string Family, double FrontBracket, double ThreeQBracket, double FrontIou, double ThreeQIou)
    {
        public double Bracket => Math.Max(FrontBracket, ThreeQBracket);
        public bool BracketOk => Bracket >= ArmorBracket;

        public override string ToString() => string.Create(CultureInfo.InvariantCulture,
            $"{Family,-22} bracket front {FrontBracket:0.0000} 3q {ThreeQBracket:0.0000} (best {Bracket:0.0000}, floor {ArmorBracket})" +
            $"   signature IoU front {FrontIou:0.000} 3q {ThreeQIou:0.000} (ceiling {SignatureIou}){(BracketOk ? "" : "  <- NO BRACKET")}");
    }

    /// <summary>Rows (a) and (b) of one family, compared between two steps (a: 2 against 3; b: 1 against 4), in both
    /// views at game14's scale.</summary>
    internal static DistanceRow Distance(PeopleWorld w, string slot, string family, string race = KitCatalog.Planoman)
    {
        var f = w.Kit.Families[slot][family];
        // Revision 4 (W2c-F6): worn by the race (Planoman unless named) through its fit, as CloseHalf is.
        Figure At(int step) => w.Assemble(w.WearRace(race, "standard", new[] { new Outfit(slot, family, step, f.VariantsAt(step).Count == 0 ? -1 : 0) }), 0);
        var fig = new[] { At(1), At(2), At(3), At(4) };
        var joints = RegionJoints[slot];
        double Bracket(Figure a, Figure b, double yaw)
        {
            var (fa, ra) = Masks(a, a.Rest(), yaw, joints, Game14Scale);
            var (fb, rb) = Masks(b, b.Rest(), yaw, joints, Game14Scale);
            var window = ra.Map((x, y) => ra[x, y] || rb[x, y]).Dilate(2);
            var oa = fa.Open2x2();
            var ob = fb.Open2x2();
            var n = 0;
            for (var i = 0; i < oa.Px.Length; i++) if (window.Px[i] && oa.Px[i] != ob.Px[i]) n++;
            return n / (double)(Game14Scale * Game14Scale);
        }
        double Iou(Figure a, Figure b, double yaw)
        {
            var (fa, ra) = Masks(a, a.Rest(), yaw, joints, Game14Scale);
            var (fb, rb) = Masks(b, b.Rest(), yaw, joints, Game14Scale);
            var window = ra.Map((x, y) => ra[x, y] || rb[x, y]).Dilate(2);
            var oa = fa.Open2x2();
            var ob = fb.Open2x2();
            var ca = oa.Contour();
            var cb = ob.Contour();
            var band = ca.Map((x, y) => ca[x, y] || cb[x, y]).Dilate(3);
            int inter = 0, union = 0;
            for (var i = 0; i < oa.Px.Length; i++)
            {
                if (!band.Px[i] || !window.Px[i]) continue;
                if (oa.Px[i] && ob.Px[i]) inter++;
                if (oa.Px[i] || ob.Px[i]) union++;
            }
            return union == 0 ? 1.0 : inter / (double)union;
        }
        return new DistanceRow(race == KitCatalog.Planoman ? $"{slot}.{family}" : $"{race} {slot}.{family}", Bracket(fig[1], fig[2], 0), Bracket(fig[1], fig[2], 45), Iou(fig[0], fig[3], 0), Iou(fig[0], fig[3], 45));
    }

    /// <summary>Every family the player's race may wear (a race-only family is the race's: W2c-F6, below).</summary>
    [Fact(Skip = PeopleTestGates.KitTuningSkip)]
    public void ThirdStepChangesTheOutline()
    {
        var w = Shipped;
        var fams = PlanomanFamilies(w);
        var rows = new DistanceRow[fams.Length];
        Parallel.For(0, fams.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, k => rows[k] = Distance(w, fams[k].Slot, fams[k].Family));
        foreach (var r in rows) _out.WriteLine(r.ToString());
        var bad = rows.Where(r => !r.BracketOk).ToArray();
        Assert.True(bad.Length == 0, $"{bad.Length} families whose step 3 does not change the outline at game14:\n" + string.Join("\n", bad.Select(r => r.ToString())));
    }

    /// <summary>
    /// Revision 4, W2c-F6 (F1a): the families the player's race may wear, as (slot, family): every family with no
    /// `races` list (spec 3.1.7, 3.1.12). A race-only family is reached only through its race's fit.family map; worn on
    /// Planoman its race pieces build as nothing on G (they are authored on the race's own body), so W2c's two cases read
    /// "+0.0000, NOT VISIBLE" for every step of the ten race-only families: 39 close rows and 9 bracket rows that measured
    /// a body the family is never drawn on. PeopleWorld.EveryFamilyAlone draws the same line for every other T-test.
    /// </summary>
    internal static (string Slot, string Family)[] PlanomanFamilies(PeopleWorld w)
        => w.Kit.Families.SelectMany(kv => kv.Value.Where(f => f.Value.Races.Count == 0).Select(f => (kv.Key, f.Key))).ToArray();

    /// <summary>Revision 4, W2c-F6: every race-only family with each loaded race that owns it, as (race, slot, family).</summary>
    internal static (string Race, string Slot, string Family)[] RaceOnlyFamilies(PeopleWorld w)
        => w.Kit.Families.SelectMany(kv => kv.Value.Where(f => f.Value.Races.Count > 0)
                .SelectMany(f => f.Value.Races.Where(r => w.Kit.Races.TryGetValue(r, out var b) && b.InvalidReason is null).Select(r => (r, kv.Key, f.Key))))
            .ToArray();

    /// <summary>
    /// Revision 4, W2c-F6's fixture (F1a), unskipped, on S1a's toy-race kit, whose one race-only family is the helmet
    /// toy.band (races ["toy"], a cranium band growing a rim, a fin and a gem by step): the partition puts it in
    /// RaceOnlyFamilies with its race and never in PlanomanFamilies, and every other family the other way; worn on its own
    /// race the close half finds the fin and the gem standing visibly proud, while worn on Planoman (W2c's reading) every
    /// added piece reads exactly 0 proud, the symptom of the 39 shipped rows: a body the family is never drawn on.
    /// </summary>
    [Fact]
    public void ARaceOnlyFamilyIsWornOnItsOwnRace()
    {
        var w = PeopleWorld.Toy.Value;
        var player = PlanomanFamilies(w);
        var race = RaceOnlyFamilies(w);
        Assert.Equal(new[] { ("toy", "helmet", "toy.band") }, race);
        Assert.DoesNotContain(("helmet", "toy.band"), player);
        Assert.Equal(w.Kit.Families.Sum(kv => kv.Value.Count), player.Length + race.Length);
        var rows = CloseHalf(w, "helmet", "toy.band", "toy");
        var far = Distance(w, "helmet", "toy.band", "toy");
        foreach (var r in rows) _out.WriteLine(r.ToString());
        _out.WriteLine(far.ToString());
        Assert.Equal(new[] { "toy.band.rim", "toy.band.fin", "toy.band.gem" }, rows.Select(r => r.Piece));
        Assert.StartsWith("toy helmet.toy.band", far.Family, StringComparison.Ordinal);
        // On its own race the fin and the gem stand visibly proud (the rim is a band narrower than a lattice cell on the
        // toy and meshes empty, W1c flag 1: a fact of the toy's data, not of this rule, so it is not asserted).
        Assert.All(rows.Where(r => r.Piece != "toy.band.rim"), r => Assert.True(r.Ok, $"{r}: not visible on its own race"));
        // W2c's reading, the same family worn on Planoman: every added piece reads exactly 0 proud, because the race's
        // pieces are authored on the race's body and measure nothing on G (the 39 shipped rows W2c-F6 reported).
        var wrong = CloseHalf(w, "helmet", "toy.band");
        foreach (var r in wrong) _out.WriteLine("on planoman (W2c's reading): " + r);
        Assert.Equal(rows.Select(r => r.Piece), wrong.Select(r => r.Piece));
        Assert.All(wrong, r => Assert.Equal(0.0, r.Proud));
    }

    /// <summary>
    /// Revision 4, W2c-F6 (F1a): "race-only families are worn only on their own race". Both halves of T4 for every
    /// race-only family, worn by each race that owns it (standard build, the race's first head, its default features),
    /// through its fit, posed at that race's rest: the close half (every added piece visibleStep proud) and the distance
    /// replica's bracket. It dresses the four races in the legacy race-only gear, which AR6 replaces with layered gear
    /// fitted by rules, so it waits on the legacy kit's retirement (LegacyKitSkip, review-2 note 1), never on LC1.
    /// </summary>
    // Revision 4 (review-2 note 1, F1a): LegacyKitSkip, not RaceTuningSkip. This case dresses a race in the LEGACY gear,
    // which LC1 (the races' body numbers, its one RaceTuningSkip edit) cannot make green and AR6 replaces with the layered
    // kit fitted by rules (AR6v-AR6s, AR6c); so it waits on the legacy kit's retirement (AR8), never on LC1.
    [Fact(Skip = PeopleTestGates.LegacyKitSkip)]
    public void RaceOnlyFamiliesStepVisiblyOnTheirOwnRace()
    {
        var w = Shipped;
        var fams = RaceOnlyFamilies(w);
        Assert.True(fams.Length > 0, "the shipped kit holds no race-only family (S7c writes them)");
        var close = new List<CloseRow>[fams.Length];
        var far = new DistanceRow[fams.Length];
        Parallel.For(0, fams.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, k =>
        {
            close[k] = CloseHalf(w, fams[k].Slot, fams[k].Family, fams[k].Race);
            far[k] = Distance(w, fams[k].Slot, fams[k].Family, fams[k].Race);
        });
        foreach (var r in close.SelectMany(r => r)) _out.WriteLine(r.ToString());
        foreach (var r in far) _out.WriteLine(r.ToString());
        var bad = close.SelectMany(r => r).Where(r => !r.Ok).Select(r => r.ToString()).Concat(far.Where(r => !r.BracketOk).Select(r => r.ToString())).ToArray();
        Assert.True(bad.Length == 0, $"{bad.Length} race-only step rows not visible on their own race:\n" + string.Join("\n", bad));
    }

    /// <summary>
    /// The replica's machinery on fixture families copied from the light chest (its step 1 and 2): revision 2's step 3
    /// (studs only) and a step 3 that adds only a band 0.016 proud are red; a step 3 that adds a flare standing 0.05 proud
    /// of the sleeve is green.
    /// </summary>
    [Fact]
    public void TheReplicaSeesTheBracket()
    {
        var w = PeopleWorld.Fixture("bracket fixtures", j =>
        {
            PeopleWorld.AddPiece(j, """{ "id": "test.flare.X", "slot": "UPPER_ARMS", "layer": 4, "surface": "body", "parts": [ { "form": "tube", "bone": "arm.X", "joint": "arm.X.0", "span": [0.0, 0.40], "t": [[0.0, 0.03], [0.40, 0.05]] } ] }""");
            PeopleWorld.AddPiece(j, """{ "id": "test.midband", "layer": 3, "surface": "trim", "parts": [ { "form": "band", "base": "torso", "s": 0.50, "w": 0.15, "d": 0.016 } ] }""");
            PeopleWorld.AddPiece(j, """{ "id": "test.whisker", "layer": 4, "surface": "trim", "parts": [ { "kind": "slab", "place": { "seat": { "part": "torso", "s": 0.6, "dir": "outer" }, "standoff": 0.0 }, "half": [0.006, 0.006, 0.36] } ] }""");
            foreach (var (name, step3) in new[] { ("test.studs", "\"tunic.studs\""), ("test.band", "\"test.midband\""), ("test.flare", "\"tunic.studs\", \"test.flare.X\""), ("test.whisker", "\"test.whisker\"") })
                j["families"]!["chestplate"]![name] = JsonNode.Parse($$"""
                    { "weight": "light", "baseMaterial": "leather", "armSplayDeg": 6,
                      "steps": { "1": ["tunic.torso", "tunic.sleeve.X", "tunic.belt", "tunic.hem.F.X", "tunic.hem.O.X"], "2": ["tunic.hemband"],
                                 "3": [{{step3}}], "4": [] },
                      "replaces": {}, "variants": [], "signature": [] }
                    """);
        });
        var studs = Distance(w, "chestplate", "test.studs");
        var band = Distance(w, "chestplate", "test.band");
        var flare = Distance(w, "chestplate", "test.flare");
        var whisker = Distance(w, "chestplate", "test.whisker");
        _out.WriteLine("revision 2 studs: " + studs);
        _out.WriteLine("band 0.016:       " + band);
        _out.WriteLine("flare 0.05:       " + flare);
        _out.WriteLine("whisker:          " + whisker);
        Assert.False(studs.BracketOk, "revision 2's studs-only step 3 passed the bracket");
        Assert.False(band.BracketOk, "a band-only step 3 passed the bracket (the opening should remove its rim)");
        Assert.True(flare.BracketOk, "a flare 0.05 proud failed the bracket");
        // A whisker: a rod 0.012 plan units thick (under a pixel at game14) standing 0.72 out from the torso's side. Long
        // enough to count as area if it were counted, too thin to be mass: the 2x2 opening removes it, so it is no bracket
        // (without the opening this row turns green, which is how the opening is shown to matter).
        Assert.False(whisker.BracketOk, "a sub-pixel whisker passed the bracket (the 2x2 opening should remove it)");
    }
}
