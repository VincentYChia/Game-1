using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Xunit;
using Xunit.Abstractions;
using Vector3 = Godot.Vector3;

namespace Game1.Visual.Tests;

/// <summary>
/// T37, RACE DISTINCTNESS BY SILHOUETTE: the headless replica (PEOPLE_AND_GEAR_BUILD_SPEC revision 3: D89, D99, T36,
/// T37; task S8b). people_sheet.py measures the same rows on the `races` captures from W2e, and the captures are the gate;
/// this replica is the machinery the gate's numbers can be checked against without a window.
///
/// What it measures, as StepVisibilityTests' replica does and for the same reason (spec 11.1 "Why these numbers": a
/// replica that rasterised its own primitives would have to get every flat cap and cut right again): the ASSEMBLED LOD0
/// look, CPU-skinned at rest and placed by the solver's BodyLocal (so the rest crouch stands every figure on the ground
/// and the feet align), projected orthographically at the 1080-px frame's scale in eight views: game14 (53.1 px per tile,
/// the game camera's pitch, -18.3 degrees) and eye14 (68.5 px per tile, level), each from the front, the three-quarter
/// (yaw 45), the side (yaw 90) and the back (yaw 180). A pixel is set when its centre is inside a projected triangle, and
/// every mask is opened by a 2x2 square (D89's machinery: only mass at least 2 px thick counts). Three metrics per pair
/// of figures, each the IoU of two opened masks, and a pair's value is its WORST (most similar, the largest) view:
///   (A) the full figure at native scale, feet on one row and the body axis on one column, never rescaled (size counts);
///   (B) head and shoulders: aligned at the crown and the axis, each figure's crop from 0.35 H above its crown to 0.45 H
///       below it, H its body's projected height (the crown and H are the BODY's: the base body less its non-key anatomy,
///       the height T39 stores, so a crest or an arch does not move the crop), 2.4 tiles wide;
///   (C) height-normalised: each figure drawn at a scale that brings its body's crown to 1.70 tiles, feet aligned (the
///       shape without the size).
/// Every cross-race pair: A &lt; 0.85, B &lt; 0.85, C &lt; 0.89; every pair of figures of one race AND ONE BUILD (its heads,
/// hair and layer combinations): C &gt;= 0.89. The figures are every combination of each race's layers that reads at play
/// distance (T36's list, typed in <see cref="RaceSilhouette.Rungs"/>: spec 3.1.11's "first reads at" column holds no data
/// key) on every build, bare; the resident preset's rows are printed, never gated. Each race's figure most like another
/// race's is named.
///
/// The same-build rule (LC8, the owner's CP1 answer "planoman-builds", 2026-10-16: "Builds are a distance read, keep the
/// bodies as they are. The 'look alike' check then compares only figures of the same build"). A build (slim, standard,
/// broad) is the size-and-weight read the ladder puts at distance (spec 2.4), so a broad figure is MEANT to change the far
/// outline against a slim one of its own people; asking the two to stay within C's floor would ask the build to say
/// nothing. So two figures of one race and two builds are not held to the within-race floor; they are still held, each,
/// against every other people's figures on every build (the cross-race rows are unchanged), which is the half that keeps
/// a build from turning its people into another. Heads, hair and layers still vary inside one build and stay gated, and
/// the cross-build within-race pairs are still MEASURED and printed (their least C per race), only not gated. The rule is
/// generic, for every people and every future build, never a Planoman case (<see cref="RaceSilhouette.Gated"/>).
///
/// Gates (spec 11): the shipped five-race case carries RaceTuningSkip (W2e). Unskipped, on S1a's toy-race kit, each red
/// as T37 designs it: Planoman against itself fails A and C; Planoman against a copy whose shoulders are 10% broader fails
/// C (a small change is not a new race); two toy races differing only in skin tone fail A, B and C; a toy race differing
/// only by a crest seen edge-on in profile fails its side-view row, and so fails as a pair, though its front-view row
/// passes. Added: a copy of Planoman 25% taller (fit x 1.25) passes A (size counts) and fails C (the same shape), which
/// is what C's normalisation is for.
///
/// Mutations that turn this file red (each run once, seen red and restored byte-identical; scratchpad/w13/appendixA/S8b.md):
/// measure only the front and three-quarter views (RD's first set) - AnEdgeOnCrestFailsItsSideViewRow goes red (the pair
/// would pass on its front row); skip C's normalisation - AScaledCopyIsTheSameShape goes red (C reads as A). LC8's
/// (scratchpad/w13/appendixA/LC8.md): <see cref="RaceSilhouette.Gated"/> holding every within-race pair again (the old
/// rule) - TheFiveRacesAreApartBySilhouette goes red on the three slim-against-broad Planoman rows and
/// OnlyOneBuildIsHeldToItsPeoplesFloor goes red; holding no within-race pair - OnlyOneBuildIsHeldToItsPeoplesFloor goes red.
/// </summary>
internal static class RaceSilhouette
{
    /// <summary>T37's thresholds (spec 11.2): cross-race A and B below 0.85, C below 0.89; within a race C at least 0.89.</summary>
    public const double CrossA = 0.85, CrossB = 0.85, CrossC = 0.89, WithinC = 0.89;

    /// <summary>The height C brings every body's crown to, tiles (the model's 1.70, Planoman's standard stature).</summary>
    public const double NormalHeight = 1.70;

    /// <summary>One view: the 1080-px frame's scale at 14 tiles, the yaw (0 the front, the figure facing +x) and the pitch.</summary>
    internal sealed record View(string Name, float Scale, double YawDeg, double PitchDeg);

    /// <summary>Spec 12's cameras at 14 tiles (game14: FOV 72, pitch -18.3; eye14: FOV 58.72, level) and the four sides.</summary>
    public static readonly View[] Views =
        new[] { ("game14", 53.1f, -18.3), ("eye14", 68.5f, 0.0) }
            .SelectMany(c => new[] { ("front", 0.0), ("tq", 45.0), ("side", 90.0), ("back", 180.0) }
                .Select(s => new View($"{c.Item1}_{s.Item1}", c.Item2, s.Item2, c.Item3)))
            .ToArray();

    /// <summary>
    /// T36's list (spec 11.2): per race, the detail layers whose rung is game14 or eye14 (spec 3.1.11's "first reads at"
    /// column, which no data key carries, so it is typed here from the spec), whether Planoman's hair varies, and the
    /// look STATES that read at play distance besides the layers (the Nerrus visor, D105: a feature piece worn in place of
    /// the crown, hidden-crown and all). Every race's head shapes vary too (the Versyn muzzle is a head, spec 3.1.11).
    /// A race not listed here varies its heads only. Planoman 12 x 3 builds = 36, Versyn 18 x 3 = 54, Arval 2 x 3 = 6,
    /// Nerrus 3 x 3 = 9, Solteria 8 x 3 = 24.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, (string[] Layers, bool Hair, string[] States)> Rungs =
        new Dictionary<string, (string[], bool, string[])>(StringComparer.Ordinal)
        {
            ["planoman"] = (Array.Empty<string>(), true, Array.Empty<string>()),
            ["versyn"] = (new[] { "trailers", "crest" }, false, Array.Empty<string>()),
            ["arval"] = (new[] { "ears" }, false, Array.Empty<string>()),
            ["nerrus"] = (new[] { "crown" }, false, new[] { "nerrus.visor" }),
            ["solteria"] = (new[] { "head", "ears", "veil" }, false, Array.Empty<string>()),
        };

    /// <summary>The figure count T37 types per race (spec 11.2): what <see cref="Combinations"/> must produce on the
    /// shipped kit.</summary>
    public static readonly IReadOnlyDictionary<string, int> SpecCounts = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["planoman"] = 36, ["versyn"] = 54, ["arval"] = 6, ["nerrus"] = 9, ["solteria"] = 24,
    };

    /// <summary>One look to draw: its label (race, build, head and every varied choice) and the look.</summary>
    internal sealed record Combo(string Label, LookRecipe Look);

    /// <summary>
    /// Every combination of a race's play-distance layers on every build, bare (no gear): the race's heads x each listed
    /// layer's options (every other layer at its default) x Planoman's hair forms, plus one figure per state (every layer
    /// at its default, the state's pieces added and the race's hide rules settling what they hide). Dressed through
    /// PeopleWorld.WearRace, the probe's one door for a race look.
    /// </summary>
    public static IReadOnlyList<Combo> Combinations(PeopleWorld w, string race, (string[] Layers, bool Hair, string[] States) rung)
    {
        var kit = w.Kit;
        var list = new List<Combo>();
        var layers = race == KitCatalog.Planoman ? new Dictionary<string, KitFeatureLayer>() : kit.Races[race].Features.ToDictionary(kv => kv.Key, kv => kv.Value);
        var axes = new List<(string Name, string[] Options)>();
        foreach (var name in rung.Layers)
        {
            Assert.True(layers.TryGetValue(name, out var layer), $"{w.Name}: race '{race}' has no detail layer '{name}' (T36's list)");
            axes.Add((name, layer!.Options.Keys.ToArray()));
        }
        IEnumerable<IReadOnlyList<(string, string)>> Product(int i)
        {
            if (i == axes.Count) { yield return Array.Empty<(string, string)>(); yield break; }
            foreach (var o in axes[i].Options)
                foreach (var rest in Product(i + 1))
                    yield return new[] { (axes[i].Name, o) }.Concat(rest).ToArray();
        }
        var hairs = rung.Hair ? kit.Hair.Keys.ToArray() : new[] { "" };
        foreach (var build in RaceTree.BuildsOf(kit, race).Keys)
            foreach (var head in RaceTree.HeadsOf(kit, race))
            {
                foreach (var choice in Product(0))
                    foreach (var hair in hairs)
                    {
                        var features = choice.ToDictionary(c => c.Item1, c => c.Item2, StringComparer.Ordinal);
                        var extra = hair.Length == 0 ? null
                            : kit.Hair[hair].SelectMany(KitCatalog.Expand).Select(id => PeopleShipped.Worn(kit.Pieces[id])).ToArray();
                        var label = $"{race} {build} {head}" + string.Concat(choice.Select(c => $" {c.Item1}={c.Item2}")) + (hair.Length > 0 ? $" hair={hair}" : "");
                        list.Add(new Combo(label, w.WearRace(race, build, Array.Empty<Outfit>(), head, features, extra)));
                    }
                foreach (var state in rung.States)
                {
                    var notices = new List<string>();
                    var extra = CoreLooks.RacePieces(KitCatalog.Expand(state), $"T37 state {state}", w.Ctx, notices).ToArray();
                    Assert.True(notices.Count == 0, string.Join("; ", notices));
                    list.Add(new Combo($"{race} {build} {head} state={state}", w.WearRace(race, build, Array.Empty<Outfit>(), head, null, extra)));
                }
            }
        return list;
    }

    // ---- masks ------------------------------------------------------------------------------------------------------

    /// <summary>A packed binary image (W x H, row 0 at the top): area IoU by popcount.</summary>
    internal sealed class Bits
    {
        public Bits(int w, int h) { W = w; H = h; Words = new ulong[(w * h + 63) / 64]; }
        public int W { get; }
        public int H { get; }
        public ulong[] Words { get; }
        public void Set(int x, int y) { var i = y * W + x; Words[i >> 6] |= 1UL << (i & 63); }
        public bool Get(int x, int y) { if (x < 0 || y < 0 || x >= W || y >= H) return false; var i = y * W + x; return (Words[i >> 6] >> (i & 63) & 1UL) != 0; }
        public int Count => Words.Sum(BitOperations.PopCount);

        /// <summary>|a and not b|: the pixels a adds to b (T40's name-feature area: the look with them minus without).</summary>
        public static int Minus(Bits a, Bits b)
        {
            if (a.W != b.W || a.H != b.H) throw new ArgumentException("masks of different frames");
            var n = 0;
            for (var i = 0; i < a.Words.Length; i++) n += BitOperations.PopCount(a.Words[i] & ~b.Words[i]);
            return n;
        }

        /// <summary>|a and b| / |a or b| (1 when both are empty: two empty masks do not differ).</summary>
        public static double Iou(Bits a, Bits b)
        {
            if (a.W != b.W || a.H != b.H) throw new ArgumentException("masks of different frames");
            long and = 0, or = 0;
            for (var i = 0; i < a.Words.Length; i++) { and += BitOperations.PopCount(a.Words[i] & b.Words[i]); or += BitOperations.PopCount(a.Words[i] | b.Words[i]); }
            return or == 0 ? 1.0 : and / (double)or;
        }
    }

    /// <summary>The frame every A and C mask is drawn in, in tiles: the axis at the centre, the ground at <see cref="Below"/>
    /// from the bottom (a pitched view projects the toes a little below it).</summary>
    private const float HalfWidth = 1.3f, Above = 2.9f, Below = 0.4f;

    /// <summary>B's crop frame, tiles: 2.4 wide; the window inside it is each figure's own [0.35 H above, 0.45 H below].</summary>
    private const float CropHalfWidth = 1.2f, CropUp = 1.1f, CropDown = 1.3f;

    /// <summary>One figure's masks: per view, A (native), B (head and shoulders, crown-aligned) and C (normalised). Its
    /// race and build are the look's own (never parsed from the label), so the same-build rule reads what was drawn.</summary>
    internal sealed record Shape(string Label, string Race, string Build, Bits[] A, Bits[] B, Bits[] C, double Crown);

    /// <summary>Opening by a 2x2 square (StepVisibilityTests.Mask.Open2x2's rule) on a plain pixel array.</summary>
    private static bool[] Open(bool[] px, int w, int h)
    {
        bool At(bool[] a, int x, int y) => x >= 0 && y >= 0 && x < w && y < h && a[y * w + x];
        var e = new bool[px.Length];
        for (var y = 0; y < h; y++) for (var x = 0; x < w; x++) e[y * w + x] = At(px, x, y) && At(px, x + 1, y) && At(px, x, y + 1) && At(px, x + 1, y + 1);
        var o = new bool[px.Length];
        for (var y = 0; y < h; y++) for (var x = 0; x < w; x++) o[y * w + x] = At(e, x, y) || At(e, x - 1, y) || At(e, x, y - 1) || At(e, x - 1, y - 1);
        return o;
    }

    /// <summary>Fills the pixels whose centres lie inside a triangle (StepVisibilityTests' rule).</summary>
    private static void Fill(bool[] px, int w, int h, (float X, float Y) a, (float X, float Y) b, (float X, float Y) c)
    {
        var x0 = Math.Max(0, (int)Math.Floor(Math.Min(a.X, Math.Min(b.X, c.X)) - 0.5f));
        var x1 = Math.Min(w - 1, (int)Math.Ceiling(Math.Max(a.X, Math.Max(b.X, c.X)) - 0.5f));
        var y0 = Math.Max(0, (int)Math.Floor(Math.Min(a.Y, Math.Min(b.Y, c.Y)) - 0.5f));
        var y1 = Math.Min(h - 1, (int)Math.Ceiling(Math.Max(a.Y, Math.Max(b.Y, c.Y)) - 0.5f));
        var area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        if (Math.Abs(area) < 1e-9f) return;
        for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
            {
                float px0 = x + 0.5f, py0 = y + 0.5f;
                var w0 = (b.X - a.X) * (py0 - a.Y) - (b.Y - a.Y) * (px0 - a.X);
                var w1 = (c.X - b.X) * (py0 - b.Y) - (c.Y - b.Y) * (px0 - b.X);
                var w2 = (a.X - c.X) * (py0 - c.Y) - (a.Y - c.Y) * (px0 - c.X);
                if ((w0 >= 0 && w1 >= 0 && w2 >= 0) || (w0 <= 0 && w1 <= 0 && w2 <= 0)) px[y * w + x] = true;
            }
    }

    /// <summary>
    /// The view's image coordinates of a body-space point (tiles): u along the camera's right (sin yaw, 0, cos yaw), v
    /// along its up. The camera stands on the side the yaw names (toward t = (cos yaw, 0, -sin yaw)), raised by the pitch
    /// and looking down at it, so its up is y cos p - t sin p: a point nearer the camera draws lower, as it does on screen.
    /// Orthographic: at 14 tiles the perspective across a 2-tile figure is a few percent, the same for every figure.
    /// </summary>
    public static (float U, float V) Project(View view, Vector3 q)
    {
        var yaw = view.YawDeg * Math.PI / 180.0;
        var pitch = -view.PitchDeg * Math.PI / 180.0;   // the camera looks DOWN by |pitch|
        var u = q.X * Math.Sin(yaw) + q.Z * Math.Cos(yaw);
        var t = q.X * Math.Cos(yaw) - q.Z * Math.Sin(yaw);
        var v = q.Y * Math.Cos(pitch) - t * Math.Sin(pitch);
        return ((float)u, (float)v);
    }

    /// <summary>Rasterises the triangles into the A/C frame of a view (<paramref name="scale"/> px per tile, so every
    /// figure of a view shares one frame), the figure drawn <paramref name="content"/> times its size about its feet and
    /// axis (1 for A; C's normalising factor), opened 2x2.</summary>
    internal static bool[] Raster((float U, float V)[] uv, int[] tris, float scale, float content, out int w, out int h)
    {
        w = (int)Math.Ceiling(2 * HalfWidth * scale);
        h = (int)Math.Ceiling((Above + Below) * scale);
        var px = new bool[w * h];
        var xy = uv.Select(p => ((p.U * content + HalfWidth) * scale, (Above - p.V * content) * scale)).ToArray();
        for (var t = 0; t + 2 < tris.Length; t += 3) Fill(px, w, h, xy[tris[t]], xy[tris[t + 1]], xy[tris[t + 2]]);
        return Open(px, w, h);
    }

    internal static Bits Pack(bool[] px, int w, int h)
    {
        var b = new Bits(w, h);
        for (var i = 0; i < px.Length; i++) if (px[i]) b.Set(i % w, i / w);
        return b;
    }

    /// <summary>
    /// A figure's masks. The look is assembled at LOD0 (the one assembler, masking included), CPU-skinned at the rest the
    /// probe solves for it (its splay and wing yield) and placed by the solver's BodyLocal; its BODY (the base body less
    /// every non-key anatomy part and wing part, RaceFeatures and RaceHit.WingParts) gives the crown and H.
    /// </summary>
    public static Shape Of(PeopleWorld w, string label, LookRecipe look)
    {
        var f = w.Assemble(look, 0);
        var (skin, local) = RaceHit.RestWithLocal(w, look.Race, look.Build, look.Head, look.ArmSplayDeg, 0f, look.WingOutDeg, look.WingBackDeg);
        var (p, _) = CpuSkin.Apply(f.Arrays, skin);
        var world = p.Select(q => local * q).ToArray();
        var parts = f.BaseParts;
        var anatomy = RaceFeatures.AnatomyParts(f);
        var wings = RaceHit.WingParts(f.Base.Recipe);
        var body = Enumerable.Range(0, world.Length)
            .Where(v => f.Sources.Mesh[v] < 0 && !anatomy.Contains(parts[f.Sources.Vertex[v]]) && !wings.Contains(parts[f.Sources.Vertex[v]])).ToArray();
        Assert.True(body.Length > 0, $"{label}: no body vertex");
        var crown = body.Max(v => world[v].Y);
        var tris = f.Triangles;
        var a = new Bits[Views.Length];
        var bb = new Bits[Views.Length];
        var c = new Bits[Views.Length];
        for (var i = 0; i < Views.Length; i++)
        {
            var view = Views[i];
            var uv = world.Select(q => Project(view, q)).ToArray();
            var full = Raster(uv, tris, view.Scale, 1f, out var fw, out var fh);
            a[i] = Pack(full, fw, fh);

            // B: crown-aligned on the BODY's projected crown, the window each figure's own 0.35 H up and 0.45 H down.
            var crownV = body.Max(v => uv[v].V);
            var footV = body.Min(v => uv[v].V);
            var hTiles = crownV - footV;
            var cw = (int)Math.Ceiling(2 * CropHalfWidth * view.Scale);
            var up = (int)Math.Ceiling(CropUp * view.Scale);
            var ch = up + (int)Math.Ceiling(CropDown * view.Scale);
            var crop = new Bits(cw, ch);
            var crownRow = (Above - crownV) * view.Scale;
            var x0 = (int)Math.Round((HalfWidth - CropHalfWidth) * view.Scale);
            var top = crownRow - 0.35 * hTiles * view.Scale;
            var bottom = crownRow + 0.45 * hTiles * view.Scale;
            for (var y = 0; y < fh; y++)
            {
                if (y + 0.5 < top || y + 0.5 > bottom) continue;
                var cy = (int)Math.Round(y - crownRow) + up;
                if (cy < 0 || cy >= ch) continue;
                for (var x = 0; x < cw; x++)
                    if (full[y * fw + x + x0]) crop.Set(x, cy);
            }
            bb[i] = crop;

            // C: the body's crown brought to 1.70 tiles.
            var norm = Raster(uv, tris, view.Scale, (float)(NormalHeight / crown), out var nw, out var nh);
            c[i] = Pack(norm, nw, nh);
        }
        return new Shape(label, look.Race, look.Build, a, bb, c, crown);
    }

    /// <summary>A pair's per-view IoUs and its value per metric: the worst (largest) view.</summary>
    internal sealed record Pair(Shape X, Shape Y, double[] A, double[] B, double[] C)
    {
        public (double V, string View) Worst(double[] m)
        {
            var i = Array.IndexOf(m, m.Max());
            return (m[i], Views[i].Name);
        }

        public override string ToString()
        {
            var (a, av) = Worst(A); var (b, bv) = Worst(B); var (c, cv) = Worst(C);
            return FormattableString.Invariant($"{X.Label} / {Y.Label}: A {a:0.000} ({av}) B {b:0.000} ({bv}) C {c:0.000} ({cv})");
        }

        public string Rows(string metric)
        {
            var m = metric switch { "A" => A, "B" => B, _ => C };
            return string.Join(" ", Views.Select((v, i) => FormattableString.Invariant($"{v.Name} {m[i]:0.000}")));
        }
    }

    public static Pair Compare(Shape x, Shape y)
        => new(x, y,
               Enumerable.Range(0, Views.Length).Select(i => Bits.Iou(x.A[i], y.A[i])).ToArray(),
               Enumerable.Range(0, Views.Length).Select(i => Bits.Iou(x.B[i], y.B[i])).ToArray(),
               Enumerable.Range(0, Views.Length).Select(i => Bits.Iou(x.C[i], y.C[i])).ToArray());

    /// <summary>
    /// Whether a within-race pair is held to C's floor: only when both figures are of one build (the same-build rule, the
    /// owner's CP1 answer "planoman-builds"; this file's header). Every cross-race pair is gated whatever its builds, and
    /// this is never asked of one. The one place the rule lives, so <see cref="Gate"/>, its printout and the fixture that
    /// proves the rule cannot drift apart.
    /// </summary>
    public static bool Gated(Shape x, Shape y) => x.Race != y.Race || string.Equals(x.Build, y.Build, StringComparison.Ordinal);

    /// <summary>
    /// T37's gated rows over a set of figures (spec 11.2): every cross-race pair against A, B and C's ceilings, every
    /// within-race pair OF ONE BUILD against C's floor (<see cref="Gated"/>). Prints, per race pair, the most similar pair in
    /// each metric with its view, per race the least similar same-build pair (gated) and the least similar cross-build pair
    /// (measured, printed, not gated) with the count of each, and each race's figure most like another race's (its "minimal
    /// combination", the one most likely to drift toward a neighbour). Returns the failing lines.
    /// </summary>
    public static List<string> Gate(IReadOnlyList<Shape> shapes, ITestOutputHelper output)
    {
        var fails = new List<string>();
        var worstCross = new Dictionary<string, (double V, Pair P, string M)>(StringComparer.Ordinal);
        var minimal = new Dictionary<string, (double V, string Label, string Against, string M)>(StringComparer.Ordinal);
        var worstWithin = new Dictionary<string, (double V, Pair P)>(StringComparer.Ordinal);
        var worstAcross = new Dictionary<string, (double V, Pair P)>(StringComparer.Ordinal);
        var counted = new Dictionary<string, (int Gated, int Printed)>(StringComparer.Ordinal);
        var pairs = new List<(int, int)>();
        for (var i = 0; i < shapes.Count; i++) for (var j = i + 1; j < shapes.Count; j++) pairs.Add((i, j));
        var results = new Pair[pairs.Count];
        Parallel.For(0, pairs.Count, new ParallelOptions { MaxDegreeOfParallelism = 8 }, k => results[k] = Compare(shapes[pairs[k].Item1], shapes[pairs[k].Item2]));
        foreach (var p in results)
        {
            if (p.X.Race == p.Y.Race)
            {
                var (c, cv) = p.Worst(p.C);
                var gated = Gated(p.X, p.Y);
                counted.TryGetValue(p.X.Race, out var n);
                counted[p.X.Race] = gated ? (n.Gated + 1, n.Printed) : (n.Gated, n.Printed + 1);
                var into = gated ? worstWithin : worstAcross;
                if (!into.TryGetValue(p.X.Race, out var cur) || c < cur.V) into[p.X.Race] = (c, p);
                if (gated && !(c >= WithinC)) fails.Add(WithinRow(p.X.Race, p.X.Label, p.Y.Label) + FormattableString.Invariant($"{c:0.000} ({cv}) under {WithinC}: a head, hair or layer turns the race into another"));
                continue;
            }
            var key = string.Join("/", new[] { p.X.Race, p.Y.Race }.OrderBy(r => r, StringComparer.Ordinal));
            foreach (var (m, limit, vals) in new[] { ("A", CrossA, p.A), ("B", CrossB, p.B), ("C", CrossC, p.C) })
            {
                var (v, view) = p.Worst(vals);
                var k2 = key + " " + m;
                if (!worstCross.TryGetValue(k2, out var cur) || v > cur.V) worstCross[k2] = (v, p, view);
                foreach (var (me, them) in new[] { (p.X, p.Y), (p.Y, p.X) })
                {
                    var mk = me.Race + " " + m;
                    if (!minimal.TryGetValue(mk, out var mc) || v > mc.V) minimal[mk] = (v, me.Label, them.Label, view);
                }
                if (!(v < limit)) fails.Add(FormattableString.Invariant($"{p.X.Label} / {p.Y.Label}: {m} {v:0.000} ({view}) not under {limit}"));
            }
        }
        foreach (var (k, (v, p, view)) in worstCross.OrderByDescending(kv => kv.Value.V))
            output.WriteLine(FormattableString.Invariant($"cross {k,-22} {v:0.000} ({view})  {p.X.Label} / {p.Y.Label}"));
        foreach (var race in counted.Keys.OrderBy(r => r, StringComparer.Ordinal))
        {
            var (g, pr) = counted[race];
            output.WriteLine(FormattableString.Invariant($"within {race,-10} {g} same-build pairs gated at C >= {WithinC}, {pr} cross-build pairs measured, not gated (builds are a distance read)"));
            if (worstWithin.TryGetValue(race, out var w))
                output.WriteLine(FormattableString.Invariant($"within {race,-10} least C {w.V:0.000}  {w.P.X.Label} / {w.P.Y.Label}"));
            if (worstAcross.TryGetValue(race, out var a))
                output.WriteLine(FormattableString.Invariant($"across {race,-10} least C {a.V:0.000}  {a.P.X.Label} / {a.P.Y.Label} (printed, not gated)"));
        }
        foreach (var (k, (v, label, against, view)) in minimal.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            output.WriteLine(FormattableString.Invariant($"minimal {k,-12} {v:0.000} ({view})  {label}  (against {against})"));
        return fails;
    }

    /// <summary>
    /// The identity of a within-race row: the head of its failing line, up to and including "C " (the measured value
    /// follows). <see cref="Gate"/> writes every within-race row through this, and a parked row is recognised through it,
    /// so the two can never drift apart: if the line's wording changes here, both change together, and a parked pair can
    /// only ever match its own row, never a prefix of another (the trailing " C " ends the second label).
    /// </summary>
    public static string WithinRow(string race, string x, string y) => $"within {race}: {x} / {y} C ";

    /// <summary>Every bare figure of the named races (their play-distance combinations, every build), drawn.</summary>
    public static List<Shape> Figures(PeopleWorld w, IReadOnlyDictionary<string, (string[] Layers, bool Hair, string[] States)> rungs, ITestOutputHelper output)
    {
        var combos = rungs.SelectMany(kv => Combinations(w, kv.Key, kv.Value)).ToArray();
        var shapes = new Shape[combos.Length];
        Parallel.For(0, combos.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i => shapes[i] = Of(w, combos[i].Label, combos[i].Look));
        foreach (var g in shapes.GroupBy(s => s.Race)) output.WriteLine($"{w.Name}: {g.Key} {g.Count()} figures");
        return shapes.ToList();
    }
}

public class RaceSilhouetteTests
{
    private readonly ITestOutputHelper _out;

    public RaceSilhouetteTests(ITestOutputHelper output) => _out = output;

    private static PeopleWorld Shipped => PeopleWorld.Shipped.Value;

    /// <summary>
    /// The three within-Planoman pairs T37 once PARKED, retired (LC8, 2026-10-16), and why, written down so the history of
    /// the rule is read where the rule lives. LC1-fix found exactly three within-Planoman C rows red on the shipped kit (the
    /// slim build with the long head and no hair against the broad build with round or square head and long or knot hair:
    /// 0.887, 0.875 and 0.890 rounded, under 0.89), red at frozen F1 too, and depending only on Planoman's root builds and
    /// hair, which lane C may not touch (D163, T87). LC6 parked them one by one on a skip, PlanomanWithinSkip, whose reason
    /// put the question to the owner at CP1: "should Planoman builds read apart at distance?". The owner answered
    /// ("planoman-builds", 2026-10-16): "Builds are a distance read, keep the bodies as they are. The 'look alike' check then
    /// compares only figures of the same build ... The three parked pairs are retired with that reason written down." So the
    /// skip, its pair list and its row filter are gone: each of the three is a slim figure against a broad one, which the
    /// same-build rule (<see cref="RaceSilhouette.Gated"/>) no longer holds to the within-race floor, and every row T37 still
    /// gates is gated whole, with no exemption. The bodies are untouched. The main case pins this list: each pair must
    /// still name two shipped Planoman figures of two DIFFERENT builds (so the reason it was retired for still holds) and
    /// is printed with its measured C, so the retired rows stay visible.
    /// </summary>
    private static readonly (string X, string Y)[] RetiredPlanomanPairs =
    {
        ("planoman slim long hair=none", "planoman broad round hair=long"),
        ("planoman slim long hair=none", "planoman broad square hair=long"),
        ("planoman slim long hair=none", "planoman broad square hair=knot"),
    };

    /// <summary>The toy kit's rungs: Planoman's heads and hair (as shipped), the toy's heads, crest and trailers.</summary>
    private static readonly IReadOnlyDictionary<string, (string[] Layers, bool Hair, string[] States)> ToyRungs =
        new Dictionary<string, (string[], bool, string[])>(StringComparer.Ordinal)
        {
            ["planoman"] = (Array.Empty<string>(), true, Array.Empty<string>()),
            ["toy"] = (new[] { "crest", "trailers" }, false, Array.Empty<string>()),
        };

    private static RaceSilhouette.Shape Standard(PeopleWorld w, string race, string label, IReadOnlyDictionary<string, string>? features = null)
    {
        var head = RaceHit.HeadOf(w, race);
        return RaceSilhouette.Of(w, label, w.WearRace(race, "standard", Array.Empty<Outfit>(), head, features));
    }

    // ==================================================================================================================
    // Shipped kit: the five races (RaceTuningSkip: W2e)
    // ==================================================================================================================

    /// <summary>T37 on the shipped kit: every play-distance combination of the five races on every build, gated; the
    /// resident preset of each race (variant 0, through the preview) printed beside it.</summary>
    [Fact(Skip = PeopleTestGates.RaceTuningSkip)]
    public void TheFiveRacesAreApartBySilhouette()
    {
        var w = Shipped;
        foreach (var (race, n) in RaceSilhouette.SpecCounts)
            Assert.Equal(n, RaceSilhouette.Combinations(w, race, RaceSilhouette.Rungs[race]).Count);
        var shapes = RaceSilhouette.Figures(w, RaceSilhouette.Rungs, _out);
        var fails = RaceSilhouette.Gate(shapes, _out);

        _out.WriteLine("resident preset, variant 0 (printed, not gated):");
        var residents = RaceSilhouette.Rungs.Keys.Select(race =>
        {
            var (name, look) = w.RoleLooks(race).First(r => r.Name.Contains("resident", StringComparison.Ordinal));
            return RaceSilhouette.Of(w, name, look);
        }).ToArray();
        for (var i = 0; i < residents.Length; i++)
            for (var j = i + 1; j < residents.Length; j++)
                _out.WriteLine("    " + RaceSilhouette.Compare(residents[i], residents[j]));

        foreach (var f in fails) _out.WriteLine("FAIL " + f);
        // Every row T37 gates is gated here, whole: no pair is exempt (the three once parked are cross-build pairs, which
        // the same-build rule does not hold to the within-race floor; RetiredPlanomanPairs). Each retired pair must still
        // name two shipped Planoman figures of two different builds, else the reason it was retired for no longer holds
        // and the list must be re-read; its C is printed so the retired rows stay in view.
        var byLabel = shapes.Where(f => f.Race == KitCatalog.Planoman).ToDictionary(f => f.Label, StringComparer.Ordinal);
        foreach (var (x, y) in RetiredPlanomanPairs)
        {
            var named = byLabel.TryGetValue(x, out var sx) & byLabel.TryGetValue(y, out var sy);
            Assert.True(named, $"retired pair {x} / {y} no longer names two shipped Planoman figures: re-read RetiredPlanomanPairs");
            var (a, b) = (sx!, sy!);
            Assert.False(RaceSilhouette.Gated(a, b), $"retired pair {x} / {y} is of one build ({a.Build}): the same-build rule would gate it, so its retirement no longer holds");
            var p = RaceSilhouette.Compare(a, b);
            var (c, cv) = p.Worst(p.C);
            _out.WriteLine(FormattableString.Invariant($"retired pair {x} / {y}: builds {a.Build} / {b.Build}, C {c:0.000} ({cv}), measured, not gated (builds are a distance read)"));
        }
        Assert.True(fails.Count == 0, $"{fails.Count} T37 rows fail:\n" + string.Join("\n", fails.Take(40)));
    }

    /// <summary>T37 over Planoman alone on the shipped kit (the player's people; LC8 unparked it with the same-build rule):
    /// every pair of one build, across its heads and hair (3 builds x 66 pairs = 198), held to C's floor, and the 432
    /// cross-build pairs printed, not gated. The main case gates the same rows among all five peoples; this one reads
    /// Planoman's on their own, so a change to Planoman's heads or hair is named here without the other peoples' rows.</summary>
    [Fact]
    public void PlanomanBuildsAndHairStayOneRace()
    {
        var w = Shipped;
        var rungs = RaceSilhouette.Rungs.Where(kv => kv.Key == KitCatalog.Planoman).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        var fails = RaceSilhouette.Gate(RaceSilhouette.Figures(w, rungs, _out), _out);
        foreach (var f in fails) _out.WriteLine("FAIL " + f);
        Assert.True(fails.Count == 0, $"{fails.Count} within-Planoman T37 rows fail:\n" + string.Join("\n", fails));
    }

    /// <summary>
    /// The same-build rule on typed masks (no kit), so the rule is proven apart from any figure it happens to measure.
    /// Two figures of one people on two builds with DISJOINT masks (C 0: as unlike as two figures can be) are not held to
    /// the within-race floor (no row); the same two with the second moved onto the first's build are (one row, under
    /// 0.89); and a figure of ANOTHER people on another build with the first's exact masks fails A, B and C, because the
    /// cross-race rows still compare every build. Red if the rule holds every within-race pair again (the first
    /// assertion), holds none (the second), or spares cross-race pairs of two builds (the third).
    /// </summary>
    [Fact]
    public void OnlyOneBuildIsHeldToItsPeoplesFloor()
    {
        static RaceSilhouette.Bits Block(int x0)
        {
            var b = new RaceSilhouette.Bits(40, 40);
            for (var y = 4; y < 36; y++) for (var x = x0; x < x0 + 12; x++) b.Set(x, y);
            return b;
        }
        static RaceSilhouette.Shape Figure(string label, string race, string build, int x0)
        {
            var m = Enumerable.Range(0, RaceSilhouette.Views.Length).Select(_ => Block(x0)).ToArray();
            return new RaceSilhouette.Shape(label, race, build, m, m, m, 1.7);
        }
        var slim = Figure("p slim", "p", "slim", 2);
        var broad = Figure("p broad", "p", "broad", 24);
        var fails = RaceSilhouette.Gate(new[] { slim, broad }, _out);
        Assert.True(fails.Count == 0, "a cross-build pair of one people was held to the within-race floor:\n" + string.Join("\n", fails));

        var alsoSlim = broad with { Label = "p slim, other head", Build = "slim" };
        fails = RaceSilhouette.Gate(new[] { slim, alsoSlim }, _out);
        Assert.Single(fails);
        Assert.StartsWith(RaceSilhouette.WithinRow("p", slim.Label, alsoSlim.Label), fails[0], StringComparison.Ordinal);

        var twin = slim with { Label = "q broad, the same outline", Race = "q", Build = "broad" };
        fails = RaceSilhouette.Gate(new[] { slim, twin }, _out);
        foreach (var m in new[] { " A ", " B ", " C " })
            Assert.True(fails.Any(l => l.Contains("q broad, the same outline:" + m, StringComparison.Ordinal)),
                        $"two peoples on two builds with one outline passed{m.TrimEnd()}: the cross-race rows must compare every build");
    }

    // ==================================================================================================================
    // The machinery on S1a's toy-race kit (unskipped)
    // ==================================================================================================================

    /// <summary>The replica over the toy kit's two races (Planoman 36 figures, the toy 24): every cross-race row passes
    /// (a postured, winged, crested toy against revision 2's Planoman is plainly another race), which shows the gate can
    /// pass; the within-race rows are printed (the toy kit's Planoman builds and hair were never tuned for C's floor, and
    /// the shipped five are W2e's gate).</summary>
    [Fact]
    public void TheReplicaRunsOverEveryCombination()
    {
        var w = PeopleWorld.Toy.Value;
        Assert.Equal(36, RaceSilhouette.Combinations(w, "planoman", ToyRungs["planoman"]).Count);
        Assert.Equal(24, RaceSilhouette.Combinations(w, "toy", ToyRungs["toy"]).Count);
        var shapes = RaceSilhouette.Figures(w, ToyRungs, _out);
        var fails = RaceSilhouette.Gate(shapes, _out);
        var within = fails.Where(l => l.StartsWith("within ", StringComparison.Ordinal)).ToArray();
        _out.WriteLine($"{within.Length} within-race rows under C's floor on the toy kit (information)");
        foreach (var f in within.Take(20)) _out.WriteLine("    " + f);
        var cross = fails.Except(within).ToArray();
        Assert.True(cross.Length == 0, "cross-race rows over the line on the toy kit:" + Environment.NewLine + string.Join(Environment.NewLine, cross.Take(20)));
    }

    /// <summary>Planoman against itself must fail A and C (the identical figure is no other race).</summary>
    [Fact]
    public void PlanomanAgainstItselfFailsAAndC()
    {
        var w = PeopleWorld.Toy.Value;
        var p = RaceSilhouette.Compare(Standard(w, "planoman", "planoman"), Standard(w, "planoman", "planoman again"));
        _out.WriteLine(p.ToString());
        Assert.False(p.Worst(p.A).V < RaceSilhouette.CrossA, "a figure against itself passed A");
        Assert.False(p.Worst(p.C).V < RaceSilhouette.CrossC, "a figure against itself passed C");
    }

    /// <summary>Planoman against a copy whose shoulders are 10% broader (every build's armZ x 1.10) must fail C: a small
    /// change is not a new race (the model put it at 0.91-0.95).</summary>
    [Fact]
    public void TenPercentBroaderShouldersFailC()
    {
        var w = PeopleWorld.Toy.Value;
        var broad = w.Derive("planoman shoulders x1.10", j =>
        {
            foreach (var (_, b) in j["builds"]!.AsObject()) b!["armZ"] = (double)b["armZ"]! * 1.10;
        });
        var p = RaceSilhouette.Compare(Standard(w, "planoman", "planoman"), Standard(broad, "planoman", "planoman, shoulders x1.10"));
        _out.WriteLine(p.ToString());
        _out.WriteLine("C " + p.Rows("C"));
        Assert.False(p.Worst(p.C).V < RaceSilhouette.CrossC, "10% broader shoulders passed C as another race");
    }

    /// <summary>Two toy races differing only in skin tone must fail A, B and C: colour is not silhouette.</summary>
    [Fact]
    public void ASkinToneIsNoSilhouette()
    {
        var w = PeopleWorld.Toy.Value;
        var look = w.WearRace("toy", "standard", Array.Empty<Outfit>());
        LookRecipe Tone(int i) => new()
        {
            KitVersion = look.KitVersion, Race = look.Race, Build = look.Build, Head = look.Head, SkinTone = i, AccentTone = look.AccentTone,
            HairTone = look.HairTone, UnderlayerTint = look.UnderlayerTint, Muted = look.Muted, ArmSplayDeg = look.ArmSplayDeg,
            WingOutDeg = look.WingOutDeg, WingBackDeg = look.WingBackDeg, Pieces = look.Pieces, Held = look.Held, Flair = look.Flair,
            Mark = look.Mark, DevMarker = look.DevMarker, Notices = look.Notices,
        };
        var pale = RaceSilhouette.Of(w, "toy, skin 0", Tone(0));
        var dark = RaceSilhouette.Of(w, "toy, skin 4", Tone(4));
        Assert.NotEqual(w.Assemble(Tone(0), 0).Arrays.Colors, w.Assemble(Tone(4), 0).Arrays.Colors);
        var p = RaceSilhouette.Compare(pale, dark);
        _out.WriteLine(p.ToString());
        Assert.False(p.Worst(p.A).V < RaceSilhouette.CrossA, "two skin tones passed A");
        Assert.False(p.Worst(p.B).V < RaceSilhouette.CrossB, "two skin tones passed B");
        Assert.False(p.Worst(p.C).V < RaceSilhouette.CrossC, "two skin tones passed C");
    }

    /// <summary>
    /// A toy race differing only by a crest seen edge-on in profile: a fin standing over the head, wide across (z) and a
    /// hair's breadth thick front to back (x), added to the default crest. From the front it changes the outline past
    /// A's ceiling (that row passes); from the side it is edge-on, under a pixel, opened away, so the side-view row fails,
    /// and so does the pair, whose value is its worst view: a race read only from the front is not named from the side.
    /// </summary>
    [Fact]
    public void AnEdgeOnCrestFailsItsSideViewRow()
    {
        var w = PeopleWorld.Toy.Value;
        var fin = w.Derive("toy with an edge-on fin", j => PeopleWorld.PieceJson(j, "toy.crest.spined")["parts"]!.AsArray().Add(JsonNode.Parse(
            """{ "kind": "slab", "center": [0.0, 1.30, 0.0], "half": [0.003, 0.10, 0.30], "rides": "head.0", "lod2": true }""")));
        var p = RaceSilhouette.Compare(Standard(w, "toy", "toy"), Standard(fin, "toy", "toy with an edge-on fin"));
        _out.WriteLine(p.ToString());
        _out.WriteLine("A " + p.Rows("A"));
        int Ix(string view)
        {
            var i = Array.FindIndex(RaceSilhouette.Views, v => v.Name == view);
            Assert.True(i >= 0, $"T37's view {view} is not measured (the eight views are game14 and eye14 x front, tq, side, back)");
            return i;
        }
        Assert.True(p.A[Ix("eye14_front")] < RaceSilhouette.CrossA, "the fin does not change the front outline: the fixture shows nothing");
        Assert.False(p.A[Ix("eye14_side")] < RaceSilhouette.CrossA, "the edge-on fin read from the side");
        Assert.False(p.Worst(p.A).V < RaceSilhouette.CrossA, "the pair passed A on its front row: the side view was not counted");
    }

    /// <summary>
    /// Added: C is the shape without the size. Planoman against a copy 25% taller (every build's fit x 1.25, so every
    /// plan-unit proportion is kept) passes A (size counts) and fails C (it is the same shape).
    /// </summary>
    [Fact]
    public void AScaledCopyIsTheSameShape()
    {
        var w = PeopleWorld.Toy.Value;
        var tall = w.Derive("planoman fit x1.25", j =>
        {
            foreach (var (_, b) in j["builds"]!.AsObject()) b!["fit"] = (double)b["fit"]! * 1.25;
        });
        var p = RaceSilhouette.Compare(Standard(w, "planoman", "planoman"), Standard(tall, "planoman", "planoman x1.25"));
        _out.WriteLine(p.ToString());
        Assert.True(p.Worst(p.A).V < RaceSilhouette.CrossA, "a figure 25% taller read the same at native scale");
        Assert.False(p.Worst(p.C).V < RaceSilhouette.CrossC, "a figure 25% taller passed C: the height was not normalised away");
    }
}
