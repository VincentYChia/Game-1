using System.Globalization;
using System.Text.Json.Nodes;
using Game1.Core.Data;
using Game1.Core.Looks;
using Godot;

namespace Game1.Godot;

// Engine-free (PEOPLE_AND_GEAR_BUILD_SPEC 3.7.5, 3.9.8, 3.9.12.4, 5.14.1): the weapons track's half of the detail builder.
// Created EMPTY by F1c (spec 14.1.2.4) so the weapons track owns a file of its own from the first day and never edits the
// Foundation's DetailBuilder.cs (D154, D156). WE2a filled it with the generic emitters of the five held kinds - w.wrap,
// w.fuller, w.bevel, w.serration, w.lamination - each reading its variant's row of gear-details.weapons.json (D172): the
// numbers are the row's (a pitch, a strip, a relief, a count, a profile, the bands and their roles) and the shared rows'
// (the density law, the edge highlight's held width), and the only branches are on a row's KEYS, never on a variant word
// (T92 reads this file: no variant word of the library may be a string literal here). A defect found later is fixed by a
// track fix slot WEfix<n> (spec 14.1.2.8); a missing number is a data request to WEdata<n>.
//
// HOW THE HELD KINDS DRAW (spec 3.9.7.2, 3.9.11.1; the bladed default ladder):
// - w.wrap: the grip's binding. At LOD0 and LOD1 one INK band over the exposed grip in the variant's motif at its pitch by
//   the density law (closer at a higher tier); at V the strip wound as a helix round the grip at that pitch, a relief
//   strip seated on the grip's surface (a row with `windings: 2` winds both ways; H4, request WE/data-4: a row says its
//   windings, never by the keys it lacks). The cord shows the leather between its turns: the held "layer through the gap".
// - w.fuller: drawn, not carved (D27): at LOD0 an INK channel on BOTH flats over the call's s window and its width
//   fraction w of the blade (count channels side by side; a deep channel in the darkest ink role); at V the same channels
//   plus a pair of ribs per channel, ribProud proud, along its two sides, seated on the flat.
// - w.bevel: the edge's grind as facets. The highlight itself is the tier's (the shared edgeHighlight row, drawn by the
//   shader along z on every tiered surface), so the bevel writes what the highlight does not: one shoulder line per facet,
//   a border record round z = k x the held highlight width (the facet is as wide as the light it catches), and on a honed
//   edge a bright line inside the last facet (players only, C6). At V its depth is a CREASE of the host blade: the bevel
//   writes one zero-volume marker part (BevelCutMarker) along the outermost shoulder, which HeldBuilder never meshes and
//   instead cuts into the blade (the section between the shoulder and the edge made planar facets with a hard normal
//   break at each shoulder), because a facet removes metal and no added part can show it.
// - w.serration: teeth along the edge over the call's s window, at the row's pitch by the density law, each the variant's
//   profile (its rise and fall) as a tapered tooth rooted in the edge and as thick as the blade there.
// - w.lamination: INK bands across a face or along a path at the row's band fractions in the row's ink roles (a bow
//   limb's stripes).
// - the SIGN FOCUS (H4; D185): not a module but a part a kind marks "sign": true, which the held builder hands to
//   SignFocusPart before it is parsed: the sign word's profile raised into a lens (its polygon, its front width), so the
//   staff's focus, the stamp and the swing read one source.

public static partial class DetailBuilder
{
    /// <summary>The id suffix of the w.bevel crease marker part (see the file header): HeldBuilder recognises it, records the
    /// facet cut it describes, and leaves it out of the mesh.</summary>
    public const string BevelCutMarker = "bevelcut";

    /// <summary>The marker's own keys (held data on the marker part only, read by HeldBuilder and removed before any part
    /// reaches BodyConfig.ParsePart): the facet count and the facet width in tiles.</summary>
    public const string BevelFacetsKey = "bevelFacets", BevelWidthKey = "bevelWidth";

    /// <summary>Registers the held kinds' emitters (WE2a), each with its placement traits. Every held kind is a LINE form
    /// (one instance spanning the path or edge it binds) except lamination, a region; the size keys are the rows' own.</summary>
    static partial void RegisterWeaponEmitters(EmitterTable table)
    {
        // By their place in the closed vocabulary (GearGrammar.ModuleKinds, spec 3.7.5's order: ten shared, five armor,
        // five held), never as literals, so this file names no kind word T92 or a rename could miss.
        var k = GearGrammar.ModuleKinds;
        table.Add(k[15], EmitWrap, new KindTraits(InstanceForm.Line, ["strip", "size"]));
        table.Add(k[16], EmitFuller, new KindTraits(InstanceForm.Line, ["ribProud", "size"]));
        // A crease has no extent of its own (its facet widths are the tier's edge-highlight row), so its size is the unit:
        // the grammar's "geometry with no size" notice must not read a crease as a missing number.
        table.Add(k[17], EmitBevel, new KindTraits(InstanceForm.Line, ["size", "1*1"]));
        table.Add(k[18], EmitSerration, new KindTraits(InstanceForm.Line, ["tooth", "size"]));
        table.Add(k[19], EmitLamination, new KindTraits(InstanceForm.Region, ["size", "1*1"]));
    }

    // ---- shared held helpers ---------------------------------------------------------------------------------------

    /// <summary>A held call's s window (its <c>s</c> param: the composer's region along the part, e.g. a fuller's
    /// [0.06, 0.61] or bleed's serration [0.55, 0.85]), or the whole part.</summary>
    private static (float S0, float S1) WindowS(EmitInput input)
    {
        if (input.Call.Params["s"] is JsonArray a && a.Count == 2 && NumOf(a[0], 1) is { } s0 && NumOf(a[1], 1) is { } s1)
            return ((float)Math.Min(s0, s1), (float)Math.Max(s0, s1));
        return (0f, 1f);
    }

    /// <summary>The samples of a line inside an s window (the samples' canonical s on their part).</summary>
    private static List<AnchorSample> InWindow(FieldAnchor line, (float S0, float S1) w)
        => line.Samples.Where(s => s.S >= w.S0 - 1e-6f && s.S <= w.S1 + 1e-6f).ToList();

    /// <summary>The last exit of the seat surface along a ray from a point inside it (march 0.0005 tiles to 0.3, then
    /// bisect): how far a held part's surface lies from a point within it in a direction.</summary>
    private static float? ExitAlong(ISeatSurface seat, Vector3 from, Vector3 dir)
    {
        const float step = 0.0005f, max = 0.3f;
        float? lastIn = null;
        var prev = seat.Distance(from);
        for (var r = step; r <= max; r += step)
        {
            var v = seat.Distance(from + dir * r);
            if (prev <= 0f && v > 0f) { lastIn = r - step; break; }
            prev = v;
        }
        if (lastIn is not { } a) return null;
        var b = a + step;
        for (var q = 0; q < 24; q++)
        {
            var m = (a + b) / 2;
            if (seat.Distance(from + dir * m) <= 0f) a = m; else b = m;
        }
        return (a + b) / 2;
    }

    /// <summary>The depth of a held part under a surface sample: the distance to its axis along the inward normal (the
    /// deepest point of the seat field along -N, golden-section refined), the radius of a round grip.</summary>
    private static float DepthUnder(ISeatSurface seat, AnchorSample s, float max)
    {
        float lo = 0f, hi = max;
        const float g = 0.618034f;
        float F(float t) => seat.Distance(s.P - s.N * t);
        var x1 = hi - g * (hi - lo);
        var x2 = lo + g * (hi - lo);
        for (var it = 0; it < 48; it++)
        {
            if (F(x1) < F(x2)) { hi = x2; x2 = x1; x1 = hi - g * (hi - lo); }
            else { lo = x1; x1 = x2; x2 = lo + g * (hi - lo); }
        }
        return (lo + hi) / 2;
    }

    /// <summary>An INK record over a part's chart in theta (degrees) and s fractions, wrapped (D176; the chart rule
    /// u = theta / 360 x turn, v = s x length), or null when the part has no chart.</summary>
    private static InkRegion? ChartRecord(EmitInput input, string part, double th0, double th1, double s0, double s1, string kind,
                                          string motif, string role, double period, double contrast, double inset)
    {
        var chart = ChartFor(input.Host, part);
        if (chart is null) return null;
        return new InkRegion((float)(th0 / 360.0 * chart.TurnTiles), (float)(th1 / 360.0 * chart.TurnTiles),
                             (float)(s0 * chart.LengthTiles), (float)(s1 * chart.LengthTiles), kind, motif, role,
                             (float)(period * chart.UnitTiles), (float)contrast, (float)(inset * chart.UnitTiles))
        {
            Wrap = chart.TurnTiles > 0 ? (float)chart.TurnTiles : 0f,
        };
    }

    /// <summary>The surface role a held relief part takes its albedo from: the instance's role when it is one (a wrap's
    /// grip leather, a serration's body steel; from H4 also a colour role of the palette, such as a fitting's
    /// <c>accentMetal</c>, which the held builder colours from the item's colourway), else the body it is part of (a
    /// fuller's ribs stand in the blade's steel, whatever ink role the module's channel draws in).</summary>
    private static string HeldSurfaceOf(string role)
        => WeaponPartsConfig.IsHeldSurface(role) ? role : GearGrammar.SurfaceRoles[0];

    // ---- the sign focus (D185) -----------------------------------------------------------------------------------

    /// <summary>The held part key that marks a kind's part as the SIGN focus (D185; H4): <c>"sign": true</c> on one part
    /// of a kind (the staff's <c>focus.sign</c>, or any kind that carries the sign in 3D). The held builder rewrites that
    /// part from the item's sign word through <see cref="SignFocusPart"/> before it is parsed; CBS never sees the key.</summary>
    public const string SignFocusKey = WeaponPartsConfig.SignPartKey;

    /// <summary>The share of the lens's half thickness its rim keeps (the prism's half depth); the rest rises to the
    /// faces' centres as the two pyramids (the facet's tips), so the focus reads as a LENS, thick in the middle and thin
    /// at the rim (D185: "the stamp's closed outline raised into a lens"), never a coin of constant thickness.</summary>
    public const double SignLensRim = 0.35;

    /// <summary>
    /// The sign focus (D185; spec 3.9.11.1's focus row; H4, the fold-in's VS3w): the part a kind marked with
    /// <see cref="SignFocusKey"/>, as the composer placed it (its centre, rotation, radius R and half depth already in
    /// tiles), rebuilt from the item's sign word's <see cref="ShapeProfile"/>, the ONE source the stamp and the swing read
    /// (visual-rows.json <c>shapes</c>), so focus, stamp and swing agree by construction and a new shape word has a focus
    /// with no row:
    /// <list type="bullet">
    /// <item>the OUTLINE is the profile's polygon: <c>facets</c> sides when it has at least 3 (a facet part, its n-gon in
    ///   the part's own plane), else smooth (the profile's convention: 0 is smooth), a blob of the same radius;</item>
    /// <item>the LENS depth is the part's half depth x the profile's <c>frontWidth</c> (1 neutral: a broad word reads as a
    ///   fat lens, a narrow one as a thin one) x the word's bounded <c>depth</c> override, its rim
    ///   <see cref="SignLensRim"/> of it and the rest the faces' pyramids;</item>
    /// <item>the word's <c>elong</c> override stretches a smooth lens along the part's own x (the staff's length); a
    ///   faceted outline is a regular polygon and cannot stretch, so an <c>elong</c> or an <c>inner</c> (a hollow
    ///   centre) on a faceted word is drawn without it and said in <paramref name="problem"/>, never silently.</item>
    /// </list>
    /// The profile's ripple, serration, ribs and streaks are the next rungs of this emitter (spec: the ripple and
    /// serration bend the outline, the ribs are ridge children across the faces, the streaks INK); a CBS facet carries a
    /// regular outline only, so they wait for an outline part kind (request H4-3), and <paramref name="problem"/> stays
    /// null for them: their absence is the documented first step, not a miss. A key with no sign word (an empty look)
    /// keeps the part as its row wrote it.
    /// </summary>
    public static JsonObject SignFocusPart(JsonObject placed, ShapeProfile? profile, HeldSignOverride? over, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(placed);
        problem = null;
        var o = (JsonObject)placed.DeepClone();
        o.Remove(SignFocusKey);
        if (profile is null) return o;
        static double Num(JsonNode? n, double fallback) => n is JsonValue v && v.TryGetValue<double>(out var d) ? d : fallback;
        var radius = Num(o["radius"], 0);
        var half = Num(o["halfDepth"], radius) * profile.FrontWidth * (over?.Depth ?? 1.0);
        if (!(radius > 0) || !(half > 0))
        {
            problem = string.Create(CultureInfo.InvariantCulture, $"the sign part has no radius or half depth to raise ({radius:0.####}, {half:0.####}); drawn as its row wrote it");
            return o;
        }
        var centre = o["center"]?.DeepClone() ?? new JsonArray(0.0, 0.0, 0.0);
        var rot = o["rot"]?.DeepClone();
        var keep = new[] { "id", "swatch", "fuse", "rides", "lod2" };
        var outPart = new JsonObject();
        foreach (var k in keep)
            if (o[k] is { } v) outPart[k] = v.DeepClone();
        // Every other key the placed part carries is DROPPED by the rebuild, so it is said, never silent (rv-S2.H4 finding
        // 7; VAS R9). The row's keys are held to WeaponPartsConfig.SignPartKeys at load; this catches a key the composer
        // or a later row form adds on the way. Consumed (the size and the polygon this method reads or rebuilds) and kept
        // keys are not drops.
        var consumed = new[] { "kind", "center", "rot", "sides", "radius", "halfDepth" };
        var drops = o.Select(kv => kv.Key).Where(k => !keep.Contains(k) && !consumed.Contains(k)).ToList();
        string? dropNote = drops.Count > 0 ? $"the sign part's {string.Join(", ", drops.Select(k => "'" + k + "'"))} are not carried by the lens (it is rebuilt from the sign word); dropped" : null;
        outPart["center"] = centre;
        if (rot is not null) outPart["rot"] = rot;
        if (profile.Facets >= 3)
        {
            if (over?.Elong is { } e && Math.Abs(e - 1) > 1e-9 || over?.Inner is { } i && i > 0)
                problem = $"sign '{profile.Name}' is faceted ({profile.Facets} sides): its elong/inner override needs an outline part kind (request H4-3); drawn without it";
            outPart["kind"] = "facet";
            // As parsed JSON text, never a boxed int: CBS reads every number through its double form, and a JsonValue
            // built from a C# int refuses that conversion (measured: "Int32 cannot be converted to a Double").
            outPart["sides"] = JsonNode.Parse(profile.Facets.ToString(CultureInfo.InvariantCulture));
            outPart["radius"] = R6(radius);
            outPart["halfDepth"] = R6(half * SignLensRim);
            outPart["tip"] = new JsonArray(R6(half * (1 - SignLensRim)), R6(half * (1 - SignLensRim)));
        }
        else
        {
            if (over?.Inner is { } i && i > 0)
                problem = $"sign '{profile.Name}': its inner override (a hollow centre) needs an outline part kind (request H4-3); drawn without it";
            outPart["kind"] = "blob";
            // The facet's own frame: its n-gon lies in the part's x-z plane and its depth along y (BodyGeometry's facet
            // emitter), so a smooth lens is the same plane: radii (R x elong along x, the half depth along y, R along z).
            outPart["radii"] = new JsonArray(R6(radius * (over?.Elong ?? 1.0)), R6(half), R6(radius));
        }
        if (dropNote is not null) problem = problem is null ? dropNote : problem + "; " + dropNote;
        return outPart;
    }

    // ---- w.wrap ---------------------------------------------------------------------------------------------------

    /// <summary>Stations per turn of a wound strip: never more than 30 degrees between two (the shared roll's turning rule),
    /// so a strip keeps its section round the grip.</summary>
    private const int WrapStationsPerTurn = 12;

    /// <summary>The wrap row key that says how many windings a binding has (request WE/data-4; D172: a variant's meaning is
    /// written as keys, never inferred from the keys it lacks).</summary>
    public const string WrapWindingsKey = "windings";

    /// <summary>The windings counts the wrap emitter draws: one strip, or two crossed ones (a crisscross).</summary>
    public static readonly IReadOnlyList<int> WrapWindingReadings = [1, 2];

    /// <summary>
    /// The windings a wrap variant row draws (request WE/data-4, the code half; H4): its <c>windings</c> key, 1 when the
    /// row has none (a pitch alone is ONE strip, the natural reading of a new row). A count the emitter has no reading for
    /// (3, 0, a fraction, a word) is drawn as one winding and <paramref name="problem"/> says so; the held builder prints
    /// it as one notice naming the row (HeldBuilder.WrapNotices), never a guess. WHY NOT THE OLD INFERENCE: until H4 a
    /// row that wrote no strip, no relief and no motif was taken to be crossed, so an author's first wrap row written the
    /// natural way, a pitch alone, was silently a two-way crisscross (rv-WE2a's major finding; VAS R9).
    /// </summary>
    public static int WrapWindingsOf(JsonObject variantRow, int tier, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(variantRow);
        problem = null;
        if (variantRow[WrapWindingsKey] is not { } node) return 1;
        var n = NumOf(node, tier);
        if (n is { } x && Math.Abs(x - Math.Round(x)) < 1e-9 && WrapWindingReadings.Contains((int)Math.Round(x))) return (int)Math.Round(x);
        problem = string.Create(CultureInfo.InvariantCulture,
            $"{WrapWindingsKey} {node.ToJsonString()} is not a reading the wrap draws ({string.Join(" or ", WrapWindingReadings)}); drawn as one winding");
        return 1;
    }

    /// <summary>
    /// The grip's binding (spec 3.9.7.2's wrap row; 3.9.12.4): the INK band over the exposed grip at every ink level, in
    /// the variant's motif (or the hatch its turns draw), at its pitch by the density law; at V the strip itself, wound
    /// round the grip at that pitch from the bound path's start to its end, a relief strip of the block's (or variant's)
    /// strip width standing its relief proud and rooted 0.3 of its height into the grip (the roll's rule). The relief is
    /// the variant's <c>relief</c>; a wire (a variant whose turns touch, <c>turks</c>) stands half its pitch, its own
    /// diameter's half; any other strip a quarter of its width. The row's <c>windings</c> (<see cref="WrapWindingsOf"/>)
    /// says how many strips are wound: 2 winds both ways (a crisscross, the diaper motif when the row names none).
    /// </summary>
    private static IReadOnlyList<ModuleInstance> EmitWrap(EmitInput input) => EachInstance(input, (c, i, k) =>
    {
        var parts = new List<JsonObject>();
        var ink = new List<InkRegion>();
        var v = input.VariantRow;
        var line = input.Anchor;
        if (line.Samples.Count < 2) return (parts, ink, []);
        var pitch1 = NumOf(v["pitch"], c.Tier) ?? c.P.Num("pitch") ?? 0;
        var pitch = pitch1 > 0 ? TierQuality.Pitch(pitch1, c.Tier, input.Cfg) : 0;
        var strip = NumOf(v["strip"], c.Tier) ?? i.Size;
        var turks = v["turks"] is JsonValue tv && tv.TryGetValue<bool>(out var tb) && tb;
        var relief = NumOf(v["relief"], c.Tier) ?? (turks ? pitch / 2 : strip / 4);
        if (turks) strip = pitch;
        // The windings are the row's own key (request WE/data-4): absent is one; a count with no reading is one too, and
        // the held builder prints its notice (the emitter has no notice channel of its own).
        var crossed = WrapWindingsOf(v, c.Tier, out _) == 2;
        var part = line.Samples[0].Part;
        var (s0, s1) = (line.Samples.Min(s => s.S), line.Samples.Max(s => s.S));
        if (HasInk(i.Ladder, input.Host.Block) && pitch > 0)
        {
            var motif = WordOf(v["motif"], c.Tier) ?? (crossed ? GearGrammar.Motifs[7] : GearGrammar.Motifs[8]);
            if (ChartRecord(input, part, 0, 360, s0, s1, Region(1), motif, GearGrammar.InkRoles[0], pitch, 1, 0) is { } r) ink.Add(r);
        }
        if (i.Lods.Length > 0 && pitch > 0 && strip > 0 && relief > 0)
        {
            // The grip's axis under the path, per sample: the chord through the grip from the sample straight across its
            // section (the normal with its along-path part removed, so a sample near a flat end cap, whose normal tilts
            // toward the cap, still crosses the section), its midpoint the axis and its half the radius. WHY A CHORD AND
            // NOT THE DEEPEST POINT: inside a flat-capped loft the seat's distance is the nearer of the wall and the end
            // plane, so within a radius of either end it is flat over a stretch of the ray and a search for its minimum
            // lands anywhere on the plateau: the strip then wound round a centre off the axis, its turns swelling to
            // twice the grip near the guard and the pommel (WE2a's V render). The far wall is where the ray leaves.
            var axis = line.Samples.Select(sm =>
            {
                var t0 = sm.T.LengthSquared() > 0 ? sm.T.Normalized() : new Vector3(1, 0, 0);
                var across = sm.N - t0 * sm.N.Dot(t0);
                across = across.LengthSquared() > 1e-12f ? across.Normalized() : sm.N;
                var exit = ExitAlong(input.Host.Seat, sm.P - across * 0.0005f, -across) is { } e ? e + 0.0005f : 2 * DepthUnder(input.Host.Seat, sm, 0.2f);
                return (C: sm.P - across * (exit / 2), R: exit / 2, N: across, sm.Arc);
            }).ToList();
            (Vector3 C, float R, Vector3 N) AxisAt(float arc)
            {
                if (arc <= axis[0].Arc) return (axis[0].C, axis[0].R, axis[0].N);
                for (var q = 1; q < axis.Count; q++)
                    if (arc <= axis[q].Arc)
                    {
                        var seg = axis[q].Arc - axis[q - 1].Arc;
                        var u = seg > 0 ? (arc - axis[q - 1].Arc) / seg : 0f;
                        var nn = axis[q - 1].N * (1 - u) + axis[q].N * u;
                        return (axis[q - 1].C * (1 - u) + axis[q].C * u, axis[q - 1].R * (1 - u) + axis[q].R * u,
                                nn.LengthSquared() > 1e-12f ? nn.Normalized() : axis[q].N);
                    }
                return (axis[^1].C, axis[^1].R, axis[^1].N);
            }
            var length = TotalArc(line);
            var turns = length / pitch;
            var root = RollRootFraction * relief;
            foreach (var hand in crossed ? new[] { 1f, -1f } : [1f])
            {
                var n = Math.Max(2, (int)Math.Ceiling(turns * WrapStationsPerTurn) + 1);
                var ctrl = new List<Vector3>(n);
                Vector3? refN = null;
                for (var q = 0; q < n; q++)
                {
                    var f = q / (float)(n - 1);
                    var at = SampleAtArc(line, (float)(length * f));
                    var (centre, r, n0) = AxisAt((float)(length * f));
                    var t = at.T.LengthSquared() > 0 ? at.T.Normalized() : new Vector3(1, 0, 0);
                    var e1 = (n0 - t * n0.Dot(t)).Normalized();
                    var e2 = t.Cross(e1).Normalized();
                    var ang = hand * (float)(Math.Tau * turns * f);
                    var radial = e1 * MathF.Cos(ang) + e2 * MathF.Sin(ang);
                    ctrl.Add(centre + radial * (float)(r + (relief - root) / 2));
                    refN ??= radial;
                }
                AddPart(parts, c, i, k, hand > 0 ? "w" : "x", LoftAlong(ctrl, (relief + root) / 2, strip / 2, null, refN ?? new Vector3(0, 1, 0),
                                                                  CapKind.Round, CapKind.Round), HeldSurfaceOf(i.Role));
            }
            c.Units = (int)Math.Ceiling(turns) * (crossed ? 2 : 1);
        }
        return (parts, ink, []);
    });

    // ---- w.fuller -------------------------------------------------------------------------------------------------

    /// <summary>The share of a fuller's slot a channel fills when several sit side by side (the rest the land between):
    /// four fifths, so two channels read as two.</summary>
    private const double ChannelFill = 0.8;

    /// <summary>
    /// The fuller (spec 3.9.7.2: "drawn, not carved: two ridge ribs 0.0015 proud bound an INK channel"): over the call's s
    /// window of the bound spine, <c>count</c> channels across the width fraction <c>w</c> of the blade, on BOTH flats
    /// (the spine path runs on the upper flat; the lower is its reflection through the blade). INK at every ink level, in
    /// the module's role (ink.channel; a <c>deep</c> channel the darkest role, ink.dark), contrast 0 (a plain channel, no
    /// motif); at V a rib along each side of each channel, ribProud proud, seated on the flat.
    /// </summary>
    private static IReadOnlyList<ModuleInstance> EmitFuller(EmitInput input) => EachInstance(input, (c, i, k) =>
    {
        var parts = new List<JsonObject>();
        var ink = new List<InkRegion>();
        var v = input.VariantRow;
        var win = WindowS(input);
        var samples = InWindow(input.Anchor, win);
        if (samples.Count < 2) return (parts, ink, []);
        var count = Math.Max(1, (int)Math.Round(NumOf(v["count"], c.Tier) ?? 1));
        var deep = v["deep"] is JsonValue dv && dv.TryGetValue<bool>(out var db) && db;
        var width = NumOf(input.Call.Params["w"], c.Tier) ?? 0.35;
        // The channel's half-span as an eccentric angle: |z| <= w b on a section of half-width b is |theta| <= asin(w)
        // (exact on an ellipse; the lens and diamond sections of the tier law are within a degree or two).
        var spanDeg = Math.Asin(Math.Clamp(width, 0, 1)) * 180 / Math.PI;
        var role = deep ? GearGrammar.InkRoles[0] : i.Role;
        var part = samples[0].Part;
        var (s0, s1) = (samples.Min(s => s.S), samples.Max(s => s.S));
        var slot = 2 * spanDeg / count;
        var channels = Enumerable.Range(0, count).Select(q => (-spanDeg + slot * (q + 0.5), slot * ChannelFill / 2)).ToList();
        if (HasInk(i.Ladder, input.Host.Block))
            foreach (var flat in new[] { 0.0, 180.0 })
                foreach (var (centre, half) in channels)
                    if (ChartRecord(input, part, flat + centre - half, flat + centre + half, s0, s1, Region(1), GearGrammar.Motifs[0], role, 0, 0, 0) is { } r)
                        ink.Add(r);
        var proud = (double)i.Size;
        if (i.Lods.Length > 0 && proud > 0)
        {
            var root = RollRootFraction * proud;
            var ribs = channels.SelectMany(ch => new[] { ch.Item1 - ch.Item2, ch.Item1 + ch.Item2 }).Distinct().ToList();
            var seat = input.Host.Seat;
            for (var flat = 0; flat < 2; flat++)
            {
                // Per sample, once for every rib on this flat: the direction across the flat, the blade's half-width there
                // (the seat's exits either way from just under the spine) and the point on this flat's side of the spine.
                var frames = samples.Select(s =>
                {
                    var across = s.T.Cross(s.N).Normalized();
                    var half = ExitAlong(seat, s.P - s.N * 0.0005f, -across) is { } toL && ExitAlong(seat, s.P - s.N * 0.0005f, across) is { } toR
                        ? (toL + toR) / 2 : 0f;
                    var up = flat == 0 ? s.N : -s.N;
                    var mid = s.P - s.N * (flat == 0 ? 0f : 1f) * (flat == 0 ? 0f : ExitAlong(seat, s.P - s.N * 0.0001f, -s.N) ?? 0f);
                    return (across, half, up, mid);
                }).ToList();
                for (var ri = 0; ri < ribs.Count; ri++)
                {
                    var fraction = Math.Sin(ribs[ri] * Math.PI / 180);
                    var ctrl = new List<Vector3>();
                    Vector3 refN = default;
                    foreach (var (across, half, up, mid) in frames)
                    {
                        // Across the flat from the spine to the rib, then onto the surface along the flat's normal.
                        var q = mid + across * (float)(fraction * half) - up * 0.002f;
                        var exit = ExitAlong(seat, q, up);
                        if (exit is null) continue;
                        var surface = q + up * exit.Value;
                        ctrl.Add(surface + up * (float)((proud - root) / 2));
                        if (refN == default) refN = up;
                    }
                    if (ctrl.Count < 2) continue;
                    AddPart(parts, c, i, k, string.Create(CultureInfo.InvariantCulture, $"f{flat}r{ri}"),
                            LoftAlong(ctrl, (proud + root) / 2, proud / 2, null, refN, CapKind.Round, CapKind.Round), HeldSurfaceOf(i.Role));
                }
            }
            c.Units = ribs.Count * 2;
        }
        return (parts, ink, []);
    });

    // ---- w.bevel --------------------------------------------------------------------------------------------------

    /// <summary>
    /// The edge's grind (spec 3.9.11.2: "the honed edge: a narrow bright INK strip"; 3.9.7.2's edge row: "geometry is the
    /// crease plus INK; the outline never changes"). A variant with <c>facets</c> F (1 when it has none and the tier draws a
    /// highlight; none on a plain grind, whose row is empty and whose tier draws none) writes, at every ink level, one
    /// shoulder line per facet: a border record round z = f x w (w the shared edgeHighlight row's held width at the tier,
    /// gated like the highlight), in the module's role, as wide as the library's held engraving line; a <c>honedLine</c>
    /// adds a bright line inside the last facet for a player (C6). At V it writes the crease marker along the outermost
    /// shoulder (see the file header), which HeldBuilder cuts into the blade.
    /// </summary>
    private static IReadOnlyList<ModuleInstance> EmitBevel(EmitInput input) => EachInstance(input, (c, i, k) =>
    {
        var parts = new List<JsonObject>();
        var ink = new List<InkRegion>();
        var v = input.VariantRow;
        var edgeRow = input.Cfg.InkRoles.EdgeRow.StartsWith("tiers.", StringComparison.Ordinal) ? input.Cfg.InkRoles.EdgeRow[6..] : input.Cfg.InkRoles.EdgeRow;
        var lit = TierQuality.On(edgeRow, c.Tier, input.Cfg);
        var facetWidth = lit ? TierQuality.Number(edgeRow, "widthHeld", c.Tier, input.Cfg) : 0;
        // A variant row's facet count, else one facet wherever the tier draws a highlight (a plain bevel); a grind's tier
        // draws none, so a grind has no facet and no shoulder line (the dull T1 edge).
        var facets = NumOf(v["facets"], c.Tier) is { } fv ? (int)Math.Round(fv) : lit ? 1 : 0;
        var honed = v["honedLine"] is JsonValue hv && hv.TryGetValue<bool>(out var hb) && hb;
        var line = input.Anchor;
        if (facets <= 0 || !(facetWidth > 0) || line.Samples.Count < 2) return (parts, ink, []);
        var lineWidth = input.Cfg.Modules.TryGetValue(GearGrammar.ModuleKinds[4], out var eng) && NumOf(eng.Held?["line"], c.Tier) is { } lw ? lw : facetWidth / 4;
        if (HasInk(i.Ladder, input.Host.Block))
        {
            for (var f = 1; f <= facets; f++)
                ink.Add(InkAlong(input, Region(0), GearGrammar.Motifs[0], i.Role, lineWidth, 0, f * facetWidth, facetWidth * facets));
            if (honed && input.Host.Player)
                ink.Add(InkAlong(input, Region(0), GearGrammar.Motifs[0], GearGrammar.InkRoles[6], lineWidth, 0, facetWidth / 2, facetWidth * facets));
        }
        if (i.Lods.Length > 0)
        {
            // The crease marker: a hairline along the outermost shoulder (seated, inside the blade), carrying the cut.
            var inset = (float)(facets * facetWidth);
            var ctrl = line.Samples.Select(s => s.P - s.N * inset).ToList();
            var marker = LoftAlong(ctrl, 0.0002, 0.0002, null, line.Samples[0].N, CapKind.Flat, CapKind.Flat);
            marker[BevelFacetsKey] = facets;
            marker[BevelWidthKey] = R6(facetWidth);
            AddPart(parts, c, i, k, BevelCutMarker, marker, HeldSurfaceOf(i.Role));
        }
        return (parts, ink, []);
    });

    // ---- w.serration ----------------------------------------------------------------------------------------------

    /// <summary>
    /// Serration (spec 3.9.7.2's sickle and bleed rows): teeth along the bound edge over the call's s window, one per
    /// pitch (the block's <c>pitch</c> by the density law: closer at a higher tier, never bigger), each the variant's
    /// <c>profile</c> - its foot the span where the profile is 0, its crest where it peaks - as a tapered tooth from a
    /// root buried in the edge to its crest the block's <c>tooth</c> past it, as thick as half the blade there.
    /// </summary>
    private static IReadOnlyList<ModuleInstance> EmitSerration(EmitInput input) => EachInstance(input, (c, i, k) =>
    {
        var parts = new List<JsonObject>();
        var ink = new List<InkRegion>();
        var v = input.VariantRow;
        var profile = (v["profile"] as JsonArray ?? []).OfType<JsonArray>()
            .Select(a => (x: NumOf(a[0], c.Tier) ?? 0, h: NumOf(a[1], c.Tier) ?? 0)).OrderBy(p => p.x).ToList();
        var pitch1 = c.P.Num("pitch") ?? 0;
        var pitch = pitch1 > 0 ? TierQuality.Pitch(pitch1, c.Tier, input.Cfg) : 0;
        var height = (double)i.Size;
        var samples = InWindow(input.Anchor, WindowS(input));
        if (profile.Count < 2 || pitch <= 0 || height <= 0 || samples.Count < 2 || i.Lods.Length == 0) return (parts, ink, []);
        var peak = profile.OrderByDescending(p => p.h).First();
        var (foot0, foot1) = (profile[0].x, profile[^1].x);
        var window = new FieldAnchor(input.Anchor.Kind, input.Anchor.Name, input.Anchor.EdgeClass, false, 0, Rearc(samples));
        var length = TotalArc(window);
        var teeth = Math.Max(1, (int)Math.Floor(length / pitch));
        var margin = (length - teeth * pitch) / 2;
        var seat = input.Host.Seat;
        for (var t = 0; t < teeth; t++)
        {
            var baseArc = margin + t * pitch;
            var foot = SampleAtArc(window, (float)(baseArc + (foot0 + foot1) / 2 * pitch));
            var crest = SampleAtArc(window, (float)(baseArc + peak.x * pitch));
            var outward = foot.N;   // the edge's own normal: in the blade's plane, away from the blade
            var flatN = foot.T.Cross(foot.N).Normalized();
            var thick = (ExitAlong(seat, foot.P - outward * (float)height, flatN) ?? 0f) + (ExitAlong(seat, foot.P - outward * (float)height, -flatN) ?? 0f);
            var a = Math.Max(thick / 4, 0.0004);
            var root = foot.P - outward * (float)(height * 0.5);
            var tip = crest.P + outward * (float)(height * peak.h);
            var halfFoot = (foot1 - foot0) * pitch / 2;
            var o = new JsonObject
            {
                ["kind"] = "loft",
                ["ctrl"] = new JsonArray(V3(root), V3(tip)),
                ["prof"] = new JsonArray(new JsonArray(0.0, R6(a), R6(halfFoot)), new JsonArray(0.6, R6(a * 0.8), R6(halfFoot * 0.5)), new JsonArray(1.0, R6(a * 0.3), R6(halfFoot * 0.06))),
                ["caps"] = new JsonArray(Cap(CapKind.Flat), Cap(CapKind.Point)),
                ["frame"] = Lower(FrameMode.Rmf),
                ["ref"] = V3(flatN),
            };
            AddPart(parts, c, i, k, string.Create(CultureInfo.InvariantCulture, $"t{t}"), o, HeldSurfaceOf(i.Role));
        }
        c.Units = teeth;
        return (parts, ink, []);
    });

    // ---- w.lamination ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Lamination (spec 3.9.11.1's limbed row: "lamination ... serving bands"): INK bands across the bound face or along
    /// the bound path at the row's <c>bands</c> fractions, each in the row's <c>roles</c> entry of the same index: band q
    /// runs from bands[q] to the next fraction (the last to the end), so a two-fraction row is a dark stripe and a light
    /// one (stripes 0.30-0.70 in ink.low, 0.70-1 in ink.lift; a horn belly 0-0.5 dark, 0.5-1 light).
    /// </summary>
    private static IReadOnlyList<ModuleInstance> EmitLamination(EmitInput input) => EachInstance(input, (c, i, k) =>
    {
        var ink = new List<InkRegion>();
        if (!HasInk(i.Ladder, input.Host.Block)) return ([], ink, []);
        var v = input.VariantRow;
        var bands = (v["bands"] as JsonArray ?? []).Select(n => NumOf(n, c.Tier) ?? 0).ToList();
        var roles = (v["roles"] as JsonArray ?? []).Select(n => WordOf(n, c.Tier) ?? i.Role).ToList();
        var line = input.Anchor;
        if (bands.Count == 0 || line.Samples.Count == 0) return ([], ink, []);
        var part = line.Samples[0].Part;
        var th = line.Samples.Select(s => (double)s.Theta).ToList();
        var (t0, t1) = (th.Min(), th.Max());
        var (s0, s1) = (line.Samples.Min(s => s.S), line.Samples.Max(s => s.S));
        for (var q = 0; q < bands.Count; q++)
        {
            var a = bands[q];
            var b = q + 1 < bands.Count ? bands[q + 1] : 1.0;
            var role = q < roles.Count ? roles[q] : i.Role;
            // Across the face (theta) for a face; along the path (s) for a path.
            var r = line.Kind == GearGrammar.AnchorKind.Face
                ? ChartRecord(input, part, t0 + (t1 - t0) * a, t0 + (t1 - t0) * b, s0, s1, Region(1), GearGrammar.Motifs[0], role, 0, 0, 0)
                : ChartRecord(input, part, 0, 360, s0 + (s1 - s0) * a, s0 + (s1 - s0) * b, Region(1), GearGrammar.Motifs[0], role, 0, 0, 0);
            if (r is not null) ink.Add(r);
        }
        return ([], ink, []);
    });
}
