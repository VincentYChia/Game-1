using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Game1.Core.Looks;
using Game1.Godot;
using Godot;
using Xunit;
using Xunit.Abstractions;

namespace Game1.Visual.Tests;

/// <summary>
/// The held tests' shared kit (WE2a): the shipped configs loaded once, sword_1h's keys, and ONE cached build per key and
/// level, so the tests of this file and HeldSeatTests read the same meshes (a build is a pure function of its key, T62,
/// so a cache can never hand one test another's answer).
/// </summary>
internal static class HeldBuildKit
{
    private static readonly Lazy<(PeopleConfigSet Set, BodyConfig Cfg)> Loaded = new(() =>
    {
        var set = PeopleConfigs.Load(Env.Root);
        var (cfg, _, _) = BodyConfig.Load(Env.Root);
        Assert.NotNull(set.Weapons);
        Assert.NotNull(set.Details);
        Assert.NotNull(cfg);
        return (set, cfg!);
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    public static PeopleConfigSet Set => Loaded.Value.Set;
    public static BodyConfig Cfg => Loaded.Value.Cfg;
    public static WeaponModelsCatalog Weapons => Set.Weapons!;
    public static GearDetailsConfig Details => Set.Details!;
    public static MaterialPaletteConfig Palette => Set.Palette;
    public static MutedRule Muted => Set.Npc.Muted;

    /// <summary>sword_1h's three forms (weapon-parts-bladed.json), in file order.</summary>
    public static readonly string[] Forms = ["sword", "shortsword", "longsword"];

    /// <summary>Every trait set of the bladed chassis: each subset of its trait tags, sorted and comma-joined (the
    /// grammar's own law, <see cref="HeldGrammar.TraitsOf"/>), the empty set first.</summary>
    public static IReadOnlyList<string> TraitSets
    {
        get
        {
            var tags = Weapons.Parts!.TraitTagsOf("bladed").OrderBy(t => t, StringComparer.Ordinal).ToArray();
            var sets = new List<string>();
            for (var mask = 0; mask < 1 << tags.Length; mask++)
                sets.Add(HeldGrammar.TraitsOf(tags.Where((_, i) => (mask & (1 << i)) != 0), tags));
            return sets;
        }
    }

    public static HeldKey Key(string form, int tier, string traits = "", int style = 3, bool muted = false,
                              string span = HeldGrammar.GripSpanTwo, string material = "steel")
        => new("sword_1h", form, span, tier, traits, "crescent", material, style, muted);

    public static HeldSpec Compose(HeldKey key) => HeldGrammar.Compose(key, Weapons, Details, Env.Rows, Palette);

    /// <summary>The three shipped sword_1h items at their own keys, as WE1's typed sentences record them
    /// (tests/Game1.Core.Tests/fixtures/held/*.sentence, line 1: the composed path's key law, RW fix 19).</summary>
    public static readonly (string Item, HeldKey Key)[] Shipped =
    [
        ("iron_shortsword", new HeldKey("sword_1h", "shortsword", HeldGrammar.GripSpanTwo, 1, "", "crescent", "iron", 0, false)),
        ("steel_longsword", new HeldKey("sword_1h", "longsword", HeldGrammar.GripSpanTwo, 2, "", "crescent", "steel", 1, false)),
        ("blood_reaver", new HeldKey("sword_1h", "longsword", HeldGrammar.GripSpanOne, 4, "bleed,lifesteal", "droplet", "steel", 6, false)),
    ];

    /// <summary>The parsed geometry of a composed item (its kind instances, their rows and baked shapes), as the builder
    /// derives it: what T63, T64's business end and T66's tip angle measure.</summary>
    public static HeldBuilder.HeldGeometry Geometry(HeldSpec spec)
    {
        var notices = new List<string>();
        var plan = HeldBuilder.Plan.Of(spec, spec.Parts, "", Cfg, Palette, Muted, notices, Details, Weapons);
        return new HeldBuilder.HeldGeometry(spec, Weapons, plan, null, notices);
    }

    /// <summary>The parallelism of a sweep: half the machine, at most 8 (runlock3's build slot runs 4-core jobs side by
    /// side, and a build already splits its own work).</summary>
    public static readonly ParallelOptions Sweep = new() { MaxDegreeOfParallelism = Math.Clamp(System.Environment.ProcessorCount / 2, 1, 8) };

    private static readonly ConcurrentDictionary<HeldKey, Lazy<HeldMeshes>> Lods = new();
    private static readonly ConcurrentDictionary<HeldKey, Lazy<(PeopleArrays V, HeldBuilder.HeldVReport Report)>> Vs = new();

    /// <summary>LOD0-LOD2 of a key, built once per test process.</summary>
    public static HeldMeshes Build(HeldKey key)
        => Lods.GetOrAdd(key, k => new Lazy<HeldMeshes>(() => HeldBuilder.Build(Compose(k), Weapons, Details, Cfg, null, Palette, Muted))).Value;

    /// <summary>V of a key, built once per test process.</summary>
    public static (PeopleArrays V, HeldBuilder.HeldVReport Report) BuildV(HeldKey key)
        => Vs.GetOrAdd(key, k => new Lazy<(PeopleArrays, HeldBuilder.HeldVReport)>(() =>
        {
            var v = HeldBuilder.BuildV(Compose(k), Weapons, Details, Cfg, null, out var rep, Palette, Muted);
            return (v, rep);
        })).Value;

    /// <summary>A spec whose parts of the named kind instances are moved along the item axis by <paramref name="dx"/>
    /// tiles (a fixture: a guard moved off its seat, fact 148's grip gap). Every centre and centreline is moved; the
    /// calls, ink and anchors are kept, so only the seat changes.</summary>
    public static HeldSpec Shift(HeldSpec spec, Func<HeldPart, bool> which, double dx)
        => spec with { Parts = spec.Parts.Select(p => which(p) ? p with { Part = ShiftPart(p.Part, dx) } : p).ToArray() };

    public static HeldPiece Shift(HeldPiece piece, double dx)
        => piece with { Parts = piece.Parts.Select(p => p with { Part = ShiftPart(p.Part, dx) }).ToArray() };

    private static JsonObject ShiftPart(JsonObject part, double dx)
    {
        var o = (JsonObject)part.DeepClone();
        if (o["center"] is JsonArray c && c.Count == 3) c[0] = c[0]!.GetValue<double>() + dx;
        if (o["ctrl"] is JsonArray ctrl)
            foreach (var pt in ctrl.OfType<JsonArray>()) pt[0] = pt[0]!.GetValue<double>() + dx;
        return o;
    }
}

/// <summary>
/// Broadside raster masks of a held mesh (T64; spec 3.9.11.6, T4's held distance rows): the model alone, orthographic,
/// seen from +Y (its length axis x across the image, its widest perpendicular axis z up it: a blade's width, a guard's
/// span), one fixed frame for every tier so masks compare pixel for pixel, a pixel set when its centre lies inside a
/// projected triangle, and the 2x2 opening of T4's distance half (only mass at least 2 px thick counts).
/// </summary>
internal static class HeldMask
{
    /// <summary>eye14's scale at the 1080-px frame (spec 11.1, T4): 68.5 px per tile.</summary>
    public const double Eye14 = 68.5;

    /// <summary>game14's: 53.1 px per tile.</summary>
    public const double Game14 = 53.1;

    /// <summary>The fixed frame (tiles): x from the pommel's far side to past a long blade's tip, z across.</summary>
    public const double X0 = -0.45, X1 = 1.45, Z0 = -0.5, Z1 = 0.5;

    public static bool[,] Raster(BodyArrays a, double ppt)
    {
        var w = (int)Math.Ceiling((X1 - X0) * ppt);
        var h = (int)Math.Ceiling((Z1 - Z0) * ppt);
        var m = new bool[w, h];
        var p = a.Positions;
        var ix = a.IndicesCcw;
        for (var t = 0; t + 2 < ix.Length; t += 3)
        {
            var (ax, az) = (p[ix[t]].X, p[ix[t]].Z);
            var (bx, bz) = (p[ix[t + 1]].X, p[ix[t + 1]].Z);
            var (cx, cz) = (p[ix[t + 2]].X, p[ix[t + 2]].Z);
            var area = (bx - ax) * (cz - az) - (cx - ax) * (bz - az);
            if (Math.Abs(area) < 1e-14) continue;
            var i0 = Math.Max(0, (int)Math.Floor((Math.Min(ax, Math.Min(bx, cx)) - X0) * ppt - 0.5));
            var i1 = Math.Min(w - 1, (int)Math.Ceiling((Math.Max(ax, Math.Max(bx, cx)) - X0) * ppt - 0.5));
            var j0 = Math.Max(0, (int)Math.Floor((Math.Min(az, Math.Min(bz, cz)) - Z0) * ppt - 0.5));
            var j1 = Math.Min(h - 1, (int)Math.Ceiling((Math.Max(az, Math.Max(bz, cz)) - Z0) * ppt - 0.5));
            for (var i = i0; i <= i1; i++)
                for (var j = j0; j <= j1; j++)
                {
                    if (m[i, j]) continue;
                    var x = X0 + (i + 0.5) / ppt;
                    var z = Z0 + (j + 0.5) / ppt;
                    var w0 = (bx - x) * (cz - z) - (cx - x) * (bz - z);
                    var w1 = (cx - x) * (az - z) - (ax - x) * (cz - z);
                    var w2 = (ax - x) * (bz - z) - (bx - x) * (az - z);
                    if ((w0 >= 0 && w1 >= 0 && w2 >= 0) || (w0 <= 0 && w1 <= 0 && w2 <= 0)) m[i, j] = true;
                }
        }
        return m;
    }

    /// <summary>The 2x2 opening (an erosion then a dilation by a 2x2 square): a stroke under 2 px thick is removed.</summary>
    public static bool[,] Open2x2(bool[,] m)
    {
        var (w, h) = (m.GetLength(0), m.GetLength(1));
        var e = new bool[w, h];
        for (var i = 0; i + 1 < w; i++)
            for (var j = 0; j + 1 < h; j++)
                e[i, j] = m[i, j] && m[i + 1, j] && m[i, j + 1] && m[i + 1, j + 1];
        var d = new bool[w, h];
        for (var i = 0; i < w; i++)
            for (var j = 0; j < h; j++)
                d[i, j] = e[i, j] || (i > 0 && e[i - 1, j]) || (j > 0 && e[i, j - 1]) || (i > 0 && j > 0 && e[i - 1, j - 1]);
        return d;
    }

    /// <summary>A mask's area (tiles squared), its extent along the length axis and perpendicular to it (tiles, pixel
    /// centre to pixel centre, as WE2h's sheet measures them).</summary>
    public static (double Area, double Along, double Perp) Measure(bool[,] m, double ppt)
    {
        var (w, h) = (m.GetLength(0), m.GetLength(1));
        int n = 0, i0 = int.MaxValue, i1 = -1, j0 = int.MaxValue, j1 = -1;
        for (var i = 0; i < w; i++)
            for (var j = 0; j < h; j++)
            {
                if (!m[i, j]) continue;
                n++;
                i0 = Math.Min(i0, i); i1 = Math.Max(i1, i);
                j0 = Math.Min(j0, j); j1 = Math.Max(j1, j);
            }
        return n == 0 ? (0, 0, 0) : (n / (ppt * ppt), (i1 - i0) / ppt, (j1 - j0) / ppt);
    }
}

/// <summary>
/// The held builder's checks as functions of what was built (WE2a), so each test runs one on the shipped data and its
/// fixture runs the SAME function on a known-bad input: a check that cannot fail is never written (spec 11's rule).
/// </summary>
internal static class HeldChecks
{
    // ---- T64: tier is not bulk ----------------------------------------------------------------------------------

    /// <summary>Spec 3.9.11.6's caps: area T(n) / T1 at most 1.20 (the length gain included), the extent perpendicular to
    /// the length axis at most 1.15. Flags until WE8 calibrates them (spec 11.4.2), so the shipped sweep PRINTS them.</summary>
    public const double AreaCap = 1.20, PerpCap = 1.15;

    /// <summary>
    /// The kind instances of an item's BUSINESS END (the chassis's <c>businessEnd.fromStation</c>, spec 3.9.10.1's
    /// "what the form factor and the length row scale"): every kind seated on the from-station's anchor (the blank and
    /// the ricasso on <c>face.root</c>) and every kind seated on one of theirs, transitively, read from the kind rows, never
    /// from a slot name. WHY A SECOND WINDOW (WE2a, measured): the whole-item extent is the guard's span, so standoff
    /// mass inside that span - revision 3's ricasso flukes, 0.05 past the blade's edges - moves the whole-item ratios by
    /// 1.06-1.10 (area) and at most 1.07 (perpendicular), under both caps; the business end is the dominant mass the
    /// bracket is carried by (D135), and there the flukes double the extent. The guard and the pommel are fittings whose
    /// signature is MEANT to change the outline (T71), so they stay out of the second window and in the first.
    /// </summary>
    public static HashSet<string> BusinessEnd(HeldSpec spec)
    {
        var geo = HeldBuildKit.Geometry(spec);
        var chassis = HeldBuildKit.Weapons.Parts!.ClassOf(spec.Key.Family)?.Chassis;
        var from = chassis is null || !HeldBuildKit.Weapons.Chassis.TryGetValue(chassis, out var row) ? null : row.BusinessEnd?.FromStation;
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (from is null) return set;
        foreach (var i in geo.Instances)
            if (i.Row is { } r && r.Consumes.Split('.') is [_, var station, ..] && station == from) set.Add(i.Id);
        for (var grew = true; grew;)
        {
            grew = false;
            foreach (var i in geo.Instances)
                if (!set.Contains(i.Id) && i.Host is { } h && set.Contains(h.Id)) grew |= set.Add(i.Id);
        }
        return set;
    }

    /// <summary>The broadside opened mask of a level, of every part or (with <paramref name="only"/>) of the triangles
    /// whose three vertices belong to the named kind instances (a vertex's instance is its part's chart asset).</summary>
    public static bool[,] Mask(PeopleArrays level, HeldLevelSide side, double ppt, IReadOnlySet<string>? only = null)
    {
        var core = level.Core;
        if (only is not null)
        {
            bool Keep(int v) => side.Parts.TryGetValue(side.VertexPart[v], out var p) && only.Contains(p.Chart.AssetId);
            var ix = core.IndicesCcw;
            var kept = new List<int>(ix.Length);
            for (var t = 0; t + 2 < ix.Length; t += 3)
                if (Keep(ix[t]) && Keep(ix[t + 1]) && Keep(ix[t + 2])) { kept.Add(ix[t]); kept.Add(ix[t + 1]); kept.Add(ix[t + 2]); }
            core = new BodyArrays
            {
                Positions = core.Positions, Normals = core.Normals, Colors = core.Colors, Custom0 = core.Custom0, Custom1 = core.Custom1,
                Bones = core.Bones, Weights = core.Weights, IndicesCcw = kept.ToArray(), FlameIndicesCcw = [], Version = core.Version,
                Stats = core.Stats, Rest = core.Rest,
            };
        }
        return HeldMask.Open2x2(HeldMask.Raster(core, ppt));
    }

    /// <summary>T64's reading of one tier against T1: the area and perpendicular ratios and whether both caps hold.</summary>
    public static (double Area, double Perp, bool Holds) Bulk(bool[,] t1, bool[,] tn, double ppt)
    {
        var a = HeldMask.Measure(t1, ppt);
        var b = HeldMask.Measure(tn, ppt);
        if (!(a.Area > 0) || !(a.Perp > 0)) return (double.NaN, double.NaN, false);
        var (ra, rp) = (b.Area / a.Area, b.Perp / a.Perp);
        return (ra, rp, ra <= AreaCap && rp <= PerpCap);
    }

    // ---- T66: tier sharpens and polishes --------------------------------------------------------------------------

    /// <summary>T66's sharpness ratio: T4's tip angle at most 0.6 of T1's (spec 3.9.11.2).</summary>
    public const double TipFall = 0.6;

    /// <summary>
    /// The tip angle (degrees): the angle between the blank's two edges over its last 10% (spec 3.9.11.2), read from
    /// the shape the mesher meshes - the loft that publishes the anchor the item's point kind consumes - as twice the
    /// angle whose tangent is its half width at s 0.9 over the distance along its axis from that section to the tip
    /// (the point cap's apex, found by leaving the shape along the axis from s 1).
    /// </summary>
    public static double TipAngle(HeldSpec spec)
    {
        var loft = TipLoft(spec);
        var s9 = loft.SectionAt(0.9f);
        var s1 = loft.SectionAt(1f);
        var tip = s1.Center;
        for (var r = 0f; r < 0.2f; r += 0.00005f)
        {
            var q = s1.Center + s1.Frame.T * r;
            if (loft.Distance(q) > 0f) break;
            tip = q;
        }
        return 2.0 * Math.Atan2(s9.B, (tip - s9.Center).Dot(s9.Frame.T)) * 180.0 / Math.PI;
    }

    /// <summary>The point law of the kind the composition's point slot holds (spec 3.9.7.2: <c>standard</c>'s law is
    /// empty, <c>needle</c>'s names its own start). T66 reads its rule from it (the recorded needle decision).</summary>
    public static HeldPointLaw PointLawOf(HeldSpec spec) => PointKindOf(spec).Point!;

    /// <summary>The tip's half width as MESHED (tiles): the loft's section at s 1. The loft floors every half extent
    /// at 0.002 tiles (spec 3.2, the Foundation's floor, request WE2a-1), so a fine point's last steps read as that
    /// floor here; printed beside <see cref="TipHalfWidthWritten"/>, never judged.</summary>
    public static double TipHalfWidth(HeldSpec spec) => TipLoft(spec).SectionAt(1f).B;

    /// <summary>The tip's half width as the point law WRITES it: the last station's half width (prof <c>[s, a, b]</c>)
    /// of the loft the point kind rewrote, the same loft <c>HeldGrammar.ApplyPointLaw</c> picks (the host kind's first
    /// loft with a profile), i.e. <c>w.tipWidth</c> x the kind's <c>tipScale</c> x the root half width. This is the
    /// number the needle decision's "its tip width narrows" is about; the mesher's floor is the Foundation's.</summary>
    public static double TipHalfWidthWritten(HeldSpec spec)
    {
        var parts = HeldBuildKit.Weapons.Parts!;
        var chassis = parts.ClassOf(spec.Key.Family)!.Chassis;
        var consumes = PointKindOf(spec).Consumes;
        var loft = spec.Parts.First(p => parts.KindOf(chassis, HeldGrammar.KindKey(p.Slot, p.Kind)) is { } k
                                         && SelectorParser.Bind(consumes, k.Publishes, out _) is { Count: > 0 }
                                         && (string?)p.Part["kind"] == "loft" && p.Part["prof"] is JsonArray);
        return loft.Part["prof"]!.AsArray()[^1]![2]!.GetValue<double>();
    }

    static HeldKindRow PointKindOf(HeldSpec spec)
    {
        var parts = HeldBuildKit.Weapons.Parts!;
        var chassis = parts.ClassOf(spec.Key.Family)!.Chassis;
        return spec.Slots.Where(s => s.Kind.Length > 0).Select(s => parts.KindOf(chassis, HeldGrammar.KindKey(s.Slot, s.Kind)))
                   .FirstOrDefault(k => k?.Point is not null)
               ?? throw new InvalidOperationException($"{spec.Key.Family} composes no point kind");
    }

    // The loft the mesher meshes whose published anchor the point kind consumes: the shape the law rewrote.
    static BodyGeometry.LoftShape TipLoft(HeldSpec spec)
    {
        var geo = HeldBuildKit.Geometry(spec);
        var consumes = PointKindOf(spec).Consumes;
        var host = geo.Instances.First(i => i.Row is { } r && SelectorParser.Bind(consumes, r.Publishes, out _) is { Count: > 0 });
        return (BodyGeometry.LoftShape)geo.Shapes[host.Parts.First(i => geo.Shapes[i] is BodyGeometry.LoftShape)];
    }

    /// <summary>
    /// T66's point rule on T1-T4's tip angles, read from the point kind (the recorded needle decision, WEdata2 and
    /// <c>owners/ERRATA.md</c>; VAS 4.3: a tier acts relative to a kind's own profile). For a kind that names no start
    /// of its own (<c>standard</c>: the tier's point law) each step is strictly sharper and T4 is at most 0.6 of T1. For
    /// a kind with its own start (<c>needle</c>) the 0.6 does not bind, because its point length is the kind's, not the
    /// tier's: each step is strictly sharper and its tip half width (<paramref name="halfWidths"/>, required then)
    /// strictly narrows, the only way such a kind sharpens with tier.
    /// </summary>
    public static IReadOnlyList<string> TipProblems(IReadOnlyList<double> angles, IReadOnlyList<double>? halfWidths = null, bool ownStart = false)
    {
        var p = new List<string>();
        for (var t = 1; t < angles.Count; t++)
            if (!(angles[t] < angles[t - 1])) p.Add(FormattableString.Invariant($"T{t + 1}'s tip angle {angles[t]:0.00} is not below T{t}'s {angles[t - 1]:0.00}"));
        if (!ownStart)
        {
            if (angles.Count == 4 && !(angles[3] <= TipFall * angles[0]))
                p.Add(FormattableString.Invariant($"T4's tip angle {angles[3]:0.00} is {angles[3] / angles[0]:0.000} of T1's {angles[0]:0.00} (at most {TipFall})"));
            return p;
        }
        if (halfWidths is null || halfWidths.Count != angles.Count)
        {
            p.Add("a point kind with its own start is judged by its tip width, and no tip widths were given");
            return p;
        }
        for (var t = 1; t < halfWidths.Count; t++)
            if (!(halfWidths[t] < halfWidths[t - 1])) p.Add(FormattableString.Invariant($"T{t + 1}'s tip half width {halfWidths[t]:0.0000} is not below T{t}'s {halfWidths[t - 1]:0.0000}"));
        return p;
    }

    /// <summary>T66's polish rule: on every metal surface role, CUSTOM0.g (the roughness byte) strictly falls T1 to T4.
    /// <paramref name="byTier"/>[t] maps a role to its roughness bytes at tier t + 1.</summary>
    public static IReadOnlyList<string> PolishProblems(IReadOnlyList<IReadOnlyDictionary<string, byte[]>> byTier)
    {
        var p = new List<string>();
        foreach (var role in byTier.SelectMany(d => d.Keys).Distinct(StringComparer.Ordinal).OrderBy(r => r, StringComparer.Ordinal))
            for (var t = 1; t < byTier.Count; t++)
            {
                if (!byTier[t].TryGetValue(role, out var now) || !byTier[t - 1].TryGetValue(role, out var was)) continue;
                if (now.Distinct().Count() != 1 || was.Distinct().Count() != 1)
                    p.Add($"{role}: the roughness is not one value over the surface at T{t} or T{t + 1}");
                else if (!(now[0] < was[0])) p.Add($"{role}: roughness byte {now[0]} at T{t + 1} does not fall below T{t}'s {was[0]}");
            }
        return p;
    }

    /// <summary>The roughness bytes of each metal surface role of a level (a part of the metal family with a finish).</summary>
    public static IReadOnlyDictionary<string, byte[]> MetalRoughness(PeopleArrays level, HeldLevelSide side, string metalFamily)
    {
        var d = new Dictionary<string, List<byte>>(StringComparer.Ordinal);
        for (var v = 0; v < side.VertexPart.Length; v++)
        {
            if (!side.Parts.TryGetValue(side.VertexPart[v], out var p) || p.Family != metalFamily || p.Finish is null) continue;
            (d.TryGetValue(p.Role, out var l) ? l : d[p.Role] = []).Add(level.Core.Custom0[v * 4 + 1]);
        }
        return d.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray());
    }

    /// <summary>The crease rule at V (T66; spec 3.9.11.2): on one loft part, the positions on a section line (the ridge:
    /// local z 0, theta 0 or 180, <paramref name="ridge"/> true; the edges: local y 0) carried by two vertices whose
    /// normals differ by more than a degree, against all such positions inside the loft (s in [0.05, 0.95]). A seam copy
    /// carries its original's normal and never counts.</summary>
    public static (int Split, int Total) LineSplits(PeopleArrays v, HeldLevelSide side, string loftPartId, bool ridge)
    {
        var groups = new Dictionary<(long, long, long), List<int>>();
        for (var i = 0; i < side.VertexPart.Length; i++)
        {
            if (!side.Parts.TryGetValue(side.VertexPart[i], out var p) || p.Chart.PartId != loftPartId) continue;
            var l = side.Local[i].L;
            var s = side.S[i];
            if (s < 0.05f || s > 0.95f) continue;
            var onLine = ridge ? Math.Abs(l.Z) < 1e-4f && Math.Abs(l.Y) > 0.5f : Math.Abs(l.Y) < 1e-4f && Math.Abs(l.Z) > 0.5f;
            if (!onLine) continue;
            var q = v.Core.Positions[i];
            var k = ((long)Math.Round(q.X * 1e6), (long)Math.Round(q.Y * 1e6), (long)Math.Round(q.Z * 1e6));
            (groups.TryGetValue(k, out var g) ? g : groups[k] = []).Add(i);
        }
        var split = 0;
        foreach (var g in groups.Values)
        {
            var max = 0.0;
            foreach (var a in g)
                foreach (var b in g)
                    max = Math.Max(max, Math.Acos(Math.Clamp(v.Core.Normals[a].Dot(v.Core.Normals[b]), -1f, 1f)) * 180 / Math.PI);
            if (max > 1.0) split++;
        }
        return (split, groups.Count);
    }

    // ---- T72: the held budgets print (D187; review-2 note N24) ------------------------------------------------------

    /// <summary>The failures of a set of budget lines under a budgets mode (FW4w's <see cref="DetailBudgets.ResolveMode"/>):
    /// none in <c>report</c> (every line is printed, an over-row is a flag), every over-gate line in <c>enforce</c>.</summary>
    public static IReadOnlyList<string> BudgetProblems(IEnumerable<(string Id, HeldBudgetLine Line)> lines, string mode)
        => mode == DetailBudgets.Enforce
            ? lines.Where(l => l.Line.Vertices > l.Line.Gate).Select(l => l.Line.Line(l.Id) + " (enforce)").ToArray()
            : [];

    // ---- T75: the masks -------------------------------------------------------------------------------------------

    /// <summary>
    /// T75 (spec 5.6, 5.14.1 step 3): CUSTOM0.r is 255 exactly on the PUBLISHED hum region (the hum part, s in
    /// [S0, S1], players only) and 0 everywhere else; CUSTOM0.a is 255 on the <c>body</c> and <c>trim</c> roles and 0 on
    /// <c>grip</c>, <c>haft</c> and <c>void</c> (spec 5.6's list, typed here, never read back from the builder's own rule).
    /// A class whose surfaces are colour roles (H6's sword_1h, request H6-5) glints the same way: the bare-steel
    /// <c>field</c> and the polished <c>accentMetal</c> fittings stand where body and trim stood, and the <c>strap</c> grip
    /// is matte like leather always is.
    /// </summary>
    public static IReadOnlyList<string> MaskProblems(PeopleArrays level, HeldLevelSide side, HeldSpec published)
    {
        var p = new List<string>();
        var hum = published.Anchors.Hum;
        var c0 = level.Core.Custom0;
        int wrongHum = 0, wrongGlint = 0, humOn = 0, glintOn = 0, glintOff = 0;
        for (var v = 0; v < side.VertexPart.Length; v++)
        {
            if (!side.Parts.TryGetValue(side.VertexPart[v], out var part)) { p.Add($"vertex {v} has no part"); continue; }
            var expectHum = !published.Key.Muted && hum is { } h && part.Chart.PartId == published.Anchors.HumPart
                            && side.S[v] >= h.S0 - 1e-6f && side.S[v] <= h.S1 + 1e-6f;
            if (expectHum) humOn++;
            if ((c0[v * 4] == 255) != expectHum || (c0[v * 4] != 0 && c0[v * 4] != 255)) wrongHum++;
            byte? glint = part.Role switch { "body" or "trim" or "field" or "accentMetal" => 255, "grip" or "haft" or "void" or "strap" => 0, _ => null };
            if (glint == 255) glintOn++;
            if (glint == 0) glintOff++;
            if (glint is { } g && c0[v * 4 + 3] != g) wrongGlint++;
        }
        if (wrongHum > 0) p.Add($"{wrongHum} vertices' hum (CUSTOM0.r) disagree with the published region {hum} on {published.Anchors.HumPart}");
        if (hum is not null && !published.Key.Muted && humOn == 0) p.Add("no vertex lies on the published hum region");
        if (wrongGlint > 0) p.Add($"{wrongGlint} vertices' glint mask (CUSTOM0.a) disagree with spec 5.6's roles");
        if (glintOn == 0 || glintOff == 0) p.Add($"the glint rule saw {glintOn} glinting and {glintOff} matte vertices; a sword has both");
        return p;
    }

    // ---- T78: the chart is whole ----------------------------------------------------------------------------------

    /// <summary>T78: every vertex's (u, v) inside its own part's chart (v in [0, length], u in [0, wrap] - one wrap
    /// higher on the seam's high side - or [0, length] on an open part), and its seam weight 255 (one part per vertex,
    /// fact 140; on a blob or slab at LOD0 the Foundation's pole fade, SurfaceChart.PoleWeight, is the only other value).
    /// F8 (requests AR2b-1 and FW5-3): the high side is a seam COPY (<c>Source[v] != v</c>) or a MOVED vertex - the
    /// split raises in place, keeping its index, a low-side vertex every triangle of which crosses the seam, so it is no
    /// copy and yet its u is one wrap up. <see cref="MovedUp"/> recognises one by the split's own rule, proven by its
    /// triangles; a raise its triangles do not need is still outside its chart (HeldChartIsRedOnAnUnneededRaise).</summary>
    public static IReadOnlyList<string> ChartProblems(PeopleArrays level, HeldLevelSide side, GearGrammar.DetailLevel lvl)
    {
        var p = new List<string>();
        var precision = SurfaceChart.PrecisionOf(lvl)!.Value;
        var eps = precision == SurfaceChart.ChannelPrecision.Float ? 1e-4 : 0.004;
        var moved = MovedUp(level, side.WrapU, precision, (float)eps);
        var bad = 0;
        string? first = null;
        for (var v = 0; v < side.VertexPart.Length; v++)
        {
            var part = side.Parts[side.VertexPart[v]];
            var u = SurfaceChart.ReadC2(level.Custom2, precision, v, 0);
            var vv = SurfaceChart.ReadC2(level.Custom2, precision, v, 1);
            var len = part.Chart.Length;
            var wrap = side.WrapU[v];
            var copy = side.Source[v] != v || moved[v];
            var uOk = wrap > 0 ? (copy ? u >= wrap - eps && u <= 2 * wrap + eps : u >= -eps && u <= wrap + eps) : u >= -eps && u <= len + eps;
            var vOk = vv >= -eps && vv <= len + eps;
            var seam = level.Custom3[v * 4 + 3];
            var seamOk = seam == 255 || (lvl == GearGrammar.DetailLevel.Lod0 && part.Chart.BindSpace && seam == BodyMesher.Unorm8(SurfaceChart.PoleWeight(side.Local[v])));
            if (uOk && vOk && seamOk) continue;
            bad++;
            first ??= FormattableString.Invariant($"vertex {v} on {part.Chart.PartId}: u {u:0.0000} (wrap {wrap:0.0000}{(copy ? ", seam high side" : "")}), v {vv:0.0000} (length {len:0.0000}), seam {seam}");
        }
        if (bad > 0) p.Add($"{bad} vertices outside their part's chart or off one part; first: {first}");
        return p;
    }

    /// <summary>
    /// The vertices the theta-seam split MOVED one wrap up in place (SurfaceChart.SplitSeam, request AR2b-1), read back
    /// from the level alone by the split's own rule: a vertex whose u lies one wrap up (the copies' band, [wrap,
    /// 2 wrap]; the low half's own bound, 1.5 wrap, is not a usable edge, because a vertex charted on the half-wrap line
    /// reads a hair above it once raised and re-quantised: the T3 faceted pommel's at 1.5005 wrap), that some triangle
    /// reads, and every triangle (solid or flame) of which would span more than half its wrap with that vertex one wrap
    /// lower - so the raise is exactly what makes each of its triangles read inside one turn. A raise any of its
    /// triangles does not need fails it (the split never makes one). The split publishes the
    /// same set as <c>HighSide</c>; the held side record (HeldLevelSide) does not carry it yet (request F8-1), so the
    /// checker proves each move from the triangles instead of reading a flag.
    /// </summary>
    public static bool[] MovedUp(PeopleArrays level, float[] wrapU, SurfaceChart.ChannelPrecision precision, float eps)
    {
        var n = wrapU.Length;
        var used = new bool[n];
        var needed = new bool[n];
        Array.Fill(needed, true);
        float U(int v) => SurfaceChart.ReadC2(level.Custom2, precision, v, 0);
        void Read(int[] idx)
        {
            for (var t = 0; t + 2 < idx.Length; t += 3)
                for (var k = 0; k < 3; k++)
                {
                    var v = idx[t + k];
                    used[v] = true;
                    var w = wrapU[v];
                    int a = idx[t + (k + 1) % 3], b = idx[t + (k + 2) % 3];
                    // A triangle across two charts' wraps is never split (SplitSeam skips it), so it needs no raise.
                    if (!(w > 0) || wrapU[a] != w || wrapU[b] != w) { needed[v] = false; continue; }
                    // Not needed only when it CLEARLY reads inside one turn lowered (half a wrap less the channel's eps):
                    // the split's own test ran on the unraised bytes, so a triangle it judged a hair over the half-wrap
                    // line can read a hair under it after the raise is re-quantised.
                    float low = U(v) - w, ua = U(a), ub = U(b);
                    if (Math.Max(low, Math.Max(ua, ub)) - Math.Min(low, Math.Min(ua, ub)) <= w * 0.5f - eps) needed[v] = false;
                }
        }
        Read(level.Core.IndicesCcw);
        Read(level.Core.FlameIndicesCcw);
        var moved = new bool[n];
        for (var v = 0; v < n; v++)
        {
            var w = wrapU[v];
            var u = U(v);
            moved[v] = used[v] && needed[v] && w > 0 && u >= w - eps && u <= 2 * w + eps;
        }
        return moved;
    }

    // ---- T101's held half: the INK regions fit ---------------------------------------------------------------------

    /// <summary>
    /// T101's held half (spec 11.4.5; D176, note N16): the item's table fits <see cref="InkRegions.MaxRecords"/>; every
    /// vertex's field byte and border index name a record of <paramref name="table"/> (or none); the full-chart field
    /// records are first, one per drawing (pattern, role, period, contrast); and every vertex of a part whose records
    /// carry a full-chart surface record names a field record (a surface pattern is never dropped).
    /// </summary>
    public static IReadOnlyList<string> InkProblems(PeopleArrays level, HeldLevelSide side, IReadOnlyList<InkRegion> table,
                                                    GearGrammar.DetailLevel lvl)
    {
        var p = new List<string>();
        if (table.Count > InkRegions.MaxRecords) p.Add($"{table.Count} INK records, over the table's {InkRegions.MaxRecords}");
        var everywhere = table.Select((r, i) => (r, i)).Where(x => InkRegions.IsEverywhere(x.r)).Select(x => x.i).ToArray();
        if (everywhere.Length > 0 && everywhere[^1] != everywhere.Length - 1) p.Add($"the full-chart field records are not first (at {string.Join(",", everywhere)})");
        var drawings = everywhere.Select(i => (table[i].PatternOrMotif, table[i].Role, table[i].Period, table[i].Contrast)).ToArray();
        if (drawings.Distinct().Count() != drawings.Length) p.Add("two full-chart field records draw the same drawing");
        var precision = SurfaceChart.PrecisionOf(lvl)!.Value;
        int past = 0, dropped = 0;
        for (var v = 0; v < side.VertexPart.Length; v++)
        {
            var field = level.Custom3[v * 4];
            var border = SurfaceChart.ReadC2(level.Custom2, precision, v, 3);
            if ((field != InkRegions.NoRegionByte && field >= table.Count) || (border >= 0 && border >= table.Count)) past++;
            var part = side.Parts[side.VertexPart[v]];
            if (field == InkRegions.NoRegionByte && part.Records.Any(r => r < table.Count && InkRegions.IsEverywhere(table[r]))) dropped++;
        }
        if (past > 0) p.Add($"{past} vertices name a record past the table's {table.Count}");
        if (dropped > 0) p.Add($"{dropped} vertices of a patterned surface name no field record (a surface pattern dropped)");
        return p;
    }

    /// <summary>A stable hash of every array of a level (T62's bytes; equal across processes and thread counts).</summary>
    public static ulong Bytes(PeopleArrays a)
    {
        var h = 14695981039346656037UL;
        void Add(ReadOnlySpan<byte> b) { foreach (var x in b) { h ^= x; h *= 1099511628211UL; } }
        void F(float[] f) => Add(System.Runtime.InteropServices.MemoryMarshal.AsBytes(f.AsSpan()));
        F(a.Core.Positions.SelectMany(q => new[] { q.X, q.Y, q.Z }).ToArray());
        F(a.Core.Normals.SelectMany(q => new[] { q.X, q.Y, q.Z }).ToArray());
        F(a.Core.Colors.SelectMany(c => new[] { c.R, c.G, c.B, c.A }).ToArray());
        Add(a.Core.Custom0);
        Add(a.Core.Custom1);
        Add(System.Runtime.InteropServices.MemoryMarshal.AsBytes(a.Core.IndicesCcw.AsSpan()));
        Add(a.Custom2);
        Add(a.Custom3);
        F(a.Uv);
        F(a.Uv2);
        F(a.Tangent);
        foreach (var r in a.Regions) Add(System.Text.Encoding.UTF8.GetBytes(r.ToString()));
        return h;
    }
}

/// <summary>
/// HeldBuilder (WE2a; spec 5.14.1, 3.9.11, 11.4.2, 11.4.5): sword_1h end to end, at V, LOD0, LOD1 and LOD2. Each test
/// names the case that turns it red, and each fixture runs the same check on that case:
/// <list type="bullet">
/// <item><see cref="RecipesAreTheSpecs"/> (spec 5.14.1 step 2, 5.2's last paragraph; D175): the LOD recipe is DETAIL on
///   the root at the held cells, V is the one-level variant <c>"v"</c> with RingMax 48, RingSnap 4, CreaseDeg 35 and the
///   id <c>.v</c>. Red on: <c>PieceLevels = "1"</c> (JF-4's stale spelling), a dropped switch.</item>
/// <item><see cref="EveryLevelCarriesItsChannels"/> (D168, RW fix 26): LOD0 and V carry CUSTOM2/CUSTOM3/TANGENT at their
///   precisions (and V the bind channels), LOD1 and LOD2 Core only, every level the SAME table instance, and T2-T4
///   build with no notice. Red on: a copied table; LOD0 uploaded through ToStaticMesh's channel-less arrays.</item>
/// <item><see cref="TierIsNotBulk"/> (T64, printed): the whole item and its business end, broadside, opened 2x2 at
///   eye14, every tier against T1; <see cref="TierIsNotBulkIsRedOnTheFlukes"/>: revision 3's step-3 ricasso flukes on
///   T3 (spec 3.3, 3.9.11.5).</item>
/// <item><see cref="TierSharpensTheRidge"/> and <see cref="TierSharpensThePoint"/> (T66): split normals on the ridge at
///   T3 and T4 and on the edges at T4 (V), none below; the tip angle falls each step, and the rule's second half is
///   read from the point kind (the recorded needle decision): T4 at most 0.6 x T1 for the tier's own point law
///   (<c>standard</c>), the tip width narrowing each step for a kind with its own start (<c>needle</c>)
///   (<c>Held=Gate</c>: green on WEdata2's rows, 0.58-0.60; the old rows gave 0.71); red on a <c>w.tipWidth</c> row
///   that rises at T3 (<see cref="TierSharpensIsRedOnARisingRow"/>), on the needle judged by the 0.6, and on the
///   crease word ignored.</item>
/// <item><see cref="TierPolishes"/> (T66): the metal surfaces' roughness byte falls T1 to T4; red on a finish read by
///   grade (a constant tier) and on a rising row (<see cref="TierPolishesIsRedOnARisingFinish"/>).</item>
/// <item><see cref="HeldBudgets"/> (T72, D187, note N24): prints every level's vertices against its former gate and its
///   target for the shipped items and every form at T4 with every trait set; red only under <c>enforce</c>
///   (<see cref="HeldBudgetsAreRedOnlyUnderEnforce"/>).</item>
/// <item><see cref="MasksAreWhereTheyShouldBe"/> (T75): hum exactly on the published region, glint by role; red on the
///   hum read as s >= 0.70 (fact 149; <see cref="MasksAreRedOnTheOldHumRegion"/>).</item>
/// <item><see cref="HeldChartIsWhole"/> (T78): every (u, v) inside its part's chart, seam weight 255; red on a merged-part
///   mesh path (<see cref="HeldChartIsRedOnAMergedPart"/>) and on a vertex raised one wrap that the seam split would
///   not have moved (<see cref="HeldChartIsRedOnAnUnneededRaise"/>, F8).</item>
/// <item><see cref="InkRegionsFit"/> (T101's held half): the table fits, every index names a record, the full-chart
///   field records first and one per drawing, no patterned vertex without a field; red on JF's truncation restored
///   (<see cref="InkRegionsAreRedOnATruncatedTable"/>).</item>
/// <item><see cref="BytesAreAFunctionOfTheKey"/> (T62's held bytes): equal at 1 and 8 threads, and printed for the
///   cross-process comparison (two runs of the same filter, HELD_BYTES_OUT).</item>
/// <item><see cref="EveryCompositionBuildsWithNoNotice"/> (<c>Held=Gate</c>; spec 14.1.5 WE2a's done-when): every form x
///   T1-T4 x styles 0 and 3 x trait set at V, LOD0, LOD1 and LOD2 with no notice and T78, T101 holding, T64 printed.
///   Green on WEdata2's rows (request WE/data-2: T1's grind and plain wrap are INK rows; the old rows printed two grind
///   notices on every T1); the step close runs it.</item>
/// </list>
/// </summary>
public sealed class HeldBuilderTests(ITestOutputHelper output)
{
    /// <summary>The standard suite's representative compositions: every form at every tier, style 3, bare and with the two
    /// traits that add geometry to the blade (serration, the deep channel). The full product is the gate case's.</summary>
    private static IEnumerable<HeldKey> Representative()
    {
        foreach (var form in HeldBuildKit.Forms)
            foreach (var traits in new[] { "", "bleed,lifesteal" })
                for (var tier = 1; tier <= 4; tier++)
                    yield return HeldBuildKit.Key(form, tier, traits);
    }

    private static IEnumerable<HeldKey> LongswordTiers() => Enumerable.Range(1, 4).Select(t => HeldBuildKit.Key("longsword", t));

    private static void BuildAll(IEnumerable<HeldKey> keys, bool v)
        => Parallel.ForEach(keys.ToArray(), HeldBuildKit.Sweep, k => { HeldBuildKit.Build(k); if (v) HeldBuildKit.BuildV(k); });

    // ---- recipes and channels -----------------------------------------------------------------------------------

    [Fact]
    public void RecipesAreTheSpecs()
    {
        var spec = HeldBuildKit.Compose(HeldBuildKit.Key("longsword", 4, "bleed,lifesteal"));
        var notices = new List<string>();
        var r = HeldBuilder.Recipe(spec, HeldBuildKit.Weapons.Cells, HeldBuildKit.Cfg, notices, HeldBuildKit.Palette, HeldBuildKit.Muted);
        var cv = HeldBuildKit.Weapons.CellsV!;
        var v = HeldBuilder.RecipeV(spec, cv, HeldBuildKit.Cfg, notices, HeldBuildKit.Palette, HeldBuildKit.Muted);
        Assert.Empty(notices);
        Assert.Equal(1f, r.Unit);
        Assert.Equal(new[] { "root" }, BodyRules.JointOrder(r));
        Assert.All(r.Parts, p => { Assert.Equal(Fuse.Detail, p.Fuse); Assert.Equal(BodyRules.RootJoint, p.Rides); });
        Assert.Equal(HeldBuildKit.Weapons.Cells.Select(c => (float)c), r.PieceCells!);
        Assert.Null(r.PieceOrigins);
        Assert.Null(r.PieceLevels);
        Assert.Null(r.RingMax);
        Assert.Null(r.CreaseDeg);
        Assert.Equal("v", v.PieceLevels);
        Assert.Equal(new[] { (float)cv.Cell }, v.PieceCells!);
        Assert.Equal(48, v.RingMax);
        Assert.Equal(4, v.RingSnap);
        Assert.Equal(35f, v.CreaseDeg);
        Assert.Equal(r.EnemyId + HeldBuilder.VRecipeSuffix, v.EnemyId);
        Assert.Equal(r.Parts.Length, v.Parts.Length);
        Assert.NotEqual(r.Hash, v.Hash);
    }

    [Fact]
    public void EveryLevelCarriesItsChannels()
    {
        BuildAll(LongswordTiers(), v: true);
        foreach (var key in LongswordTiers())
        {
            var m = HeldBuildKit.Build(key);
            var (v, rep) = HeldBuildKit.BuildV(key);
            var n0 = m.Lod0.Core.Positions.Length;
            var nv = v.Core.Positions.Length;
            Assert.Equal("0", m.Lod0.Level);
            Assert.Equal(n0 * 8, m.Lod0.Custom2.Length);       // LOD0: RGBA_HALF (D168)
            Assert.Equal(n0 * 4, m.Lod0.Custom3.Length);
            Assert.Equal(n0 * 4, m.Lod0.Tangent.Length);
            Assert.Empty(m.Lod0.Uv);                            // the bind channels are V's alone
            Assert.Equal("v", v.Level);
            Assert.Equal(nv * 16, v.Custom2.Length);            // V: RGBA_FLOAT
            Assert.Equal(nv * 2, v.Uv.Length);
            Assert.Equal(nv * 2, v.Uv2.Length);
            foreach (var lite in new[] { m.Lod1, m.Lod2 })
            {
                Assert.Empty(lite.Custom2);
                Assert.Empty(lite.Custom3);
            }
            // One table, one home (RW fix 26): every level's Regions IS the item's table.
            Assert.Same(m.Regions, m.Lod0.Regions);
            Assert.Same(m.Regions, m.Lod1.Regions);
            Assert.Same(m.Regions, m.Lod2.Regions);
            Assert.Equal(m.Regions, v.Regions);
            if (key.Tier >= 2)
            {
                Assert.True(m.Notices.Count == 0, string.Join("\n", m.Notices));
                Assert.True(rep.Notices.Count == 0, string.Join("\n", rep.Notices));
            }
            Assert.Equal(3, m.Budget.Count);
            Assert.True(nv > n0, $"V ({nv}) is finer than LOD0 ({n0})");
        }
    }

    // ---- T64 ------------------------------------------------------------------------------------------------------

    [Fact]
    public void TierIsNotBulk()
    {
        var keys = HeldBuildKit.Forms.SelectMany(f => new[] { "", "bleed,lifesteal", "fast,precision" }.SelectMany(tr =>
            new[] { 0, 3 }.SelectMany(st => Enumerable.Range(1, 4).Select(t => HeldBuildKit.Key(f, t, tr, st))))).ToArray();
        BuildAll(keys, v: false);
        var flags = 0;
        foreach (var g in keys.GroupBy(k => (k.Form, k.Traits, k.Style)))
        {
            var t1 = g.First(k => k.Tier == 1);
            var m1 = HeldBuildKit.Build(t1);
            var be1 = HeldChecks.BusinessEnd(HeldBuildKit.Compose(t1));
            var whole1 = HeldChecks.Mask(m1.Lod0, m1.Side0!, HeldMask.Eye14);
            var end1 = HeldChecks.Mask(m1.Lod0, m1.Side0!, HeldMask.Eye14, be1);
            foreach (var k in g.Where(k => k.Tier > 1))
            {
                var m = HeldBuildKit.Build(k);
                var be = HeldChecks.BusinessEnd(HeldBuildKit.Compose(k));
                var w = HeldChecks.Bulk(whole1, HeldChecks.Mask(m.Lod0, m.Side0!, HeldMask.Eye14), HeldMask.Eye14);
                var e = HeldChecks.Bulk(end1, HeldChecks.Mask(m.Lod0, m.Side0!, HeldMask.Eye14, be), HeldMask.Eye14);
                Assert.False(double.IsNaN(w.Area) || double.IsNaN(e.Area), $"{k}: no mask to measure");
                if (!w.Holds || !e.Holds) flags++;
                output.WriteLine(FormattableString.Invariant(
                    $"[held] T64 sword_1h/{k.Form} [{k.Traits}] s{k.Style} T{k.Tier}/T1: whole area {w.Area:0.000} perp {w.Perp:0.000}{(w.Holds ? "" : " FLAG")}; business end area {e.Area:0.000} perp {e.Perp:0.000}{(e.Holds ? "" : " FLAG")} (caps {HeldChecks.AreaCap} / {HeldChecks.PerpCap}, eye14 opened; flags until WE8)"));
            }
        }
        output.WriteLine($"[held] T64 flags: {flags} (printed, never red until WE8 gates them; spec 11.4.2)");
    }

    [Fact]
    public void TierIsNotBulkIsRedOnTheFlukes()
    {
        // Revision 3's step-3 sword_1h (spec 3.3, the row 3.9.11.5 retires): two ricasso flukes, O c=(0.12, 0, +-0.072)
        // R=(0.030, 0.008, 0.026), standing 0.05 past the blade's edges at its root, added to T3's ricasso kind.
        foreach (var form in HeldBuildKit.Forms)
        {
            var t1 = HeldBuildKit.Key(form, 1);
            var spec = HeldBuildKit.Compose(HeldBuildKit.Key(form, 3));
            var ric = spec.Parts.First(p => p.Slot == "ricasso");
            var inst = ric.Id[..ric.Id.LastIndexOf('.')];
            var parts = spec.Parts.ToList();
            foreach (var (z, n) in new[] { (0.072, 90), (-0.072, 91) })
                parts.Add(ric with
                {
                    Id = FormattableString.Invariant($"{inst}.{n}"),
                    Part = new JsonObject
                    {
                        ["id"] = FormattableString.Invariant($"fluke{n}"), ["kind"] = "blob", ["center"] = new JsonArray(0.12, 0.0, z),
                        ["radii"] = new JsonArray(0.030, 0.008, 0.026), ["swatch"] = "body",
                    },
                });
            var flukes = spec with { Parts = parts };
            var fm = HeldBuilder.Build(flukes, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null, HeldBuildKit.Palette, HeldBuildKit.Muted);
            var m1 = HeldBuildKit.Build(t1);
            var w = HeldChecks.Bulk(HeldChecks.Mask(m1.Lod0, m1.Side0!, HeldMask.Eye14), HeldChecks.Mask(fm.Lod0, fm.Side0!, HeldMask.Eye14), HeldMask.Eye14);
            var e = HeldChecks.Bulk(HeldChecks.Mask(m1.Lod0, m1.Side0!, HeldMask.Eye14, HeldChecks.BusinessEnd(HeldBuildKit.Compose(t1))),
                                    HeldChecks.Mask(fm.Lod0, fm.Side0!, HeldMask.Eye14, HeldChecks.BusinessEnd(flukes)), HeldMask.Eye14);
            output.WriteLine(FormattableString.Invariant($"[held] T64 fixture {form} T3 + revision 3's flukes: whole area {w.Area:0.000} perp {w.Perp:0.000}; business end area {e.Area:0.000} perp {e.Perp:0.000}"));
            Assert.False(e.Holds, $"{form}: the flukes must break the business end's caps (perp {e.Perp:0.000})");
        }
    }

    // ---- T66 ------------------------------------------------------------------------------------------------------

    [Fact]
    public void TierSharpensTheRidge()
    {
        BuildAll(LongswordTiers(), v: true);
        foreach (var key in LongswordTiers())
        {
            var (v, rep) = HeldBuildKit.BuildV(key);
            var side = rep.Side!;
            var blade = HeldBuildKit.Compose(key).Parts.First(p => p.Slot == "blank").Id;
            var ridge = HeldChecks.LineSplits(v, side, blade, ridge: true);
            var edges = HeldChecks.LineSplits(v, side, blade, ridge: false);
            output.WriteLine($"[held] T66 crease longsword T{key.Tier}: ridge {ridge.Split}/{ridge.Total} split, edges {edges.Split}/{edges.Total} split");
            Assert.True(ridge.Total > 20 && edges.Total > 20, $"T{key.Tier}: too few ridge or edge positions to judge ({ridge.Total}, {edges.Total})");
            var (wantRidge, wantEdges) = HeldBuilder.Plan.CreaseOf(TierQuality.Word("w.crease", key.Tier, HeldBuildKit.Details));
            Assert.Equal(key.Tier >= 3, wantRidge);   // spec 3.9.11.2's crease row: ridge from T3, edges at T4
            Assert.Equal(key.Tier >= 4, wantEdges);
            // The ridge is a dihedral of about 11 degrees, under the mesher's 35-degree crease switch, so below T3 it is
            // smooth and from T3 the builder's crease splits it. The edges are a lens's or a diamond's corner, which the
            // Foundation's switch already breaks wherever the section is sharp past 35 degrees (T2's lens, 68 of 72), so
            // only T4's "and the edges" is asserted: every edge position split.
            if (wantRidge) Assert.True(ridge.Split >= 0.9 * ridge.Total, $"T{key.Tier}: the ridge is split at {ridge.Split} of {ridge.Total} positions");
            else Assert.Equal(0, ridge.Split);
            if (wantEdges) Assert.True(edges.Split >= 0.9 * edges.Total, $"T{key.Tier}: the edges are split at {edges.Split} of {edges.Total} positions");
        }
    }

    [Fact]
    [Trait(WeaponTestGates.Trait, WeaponTestGates.Gate)]
    public void TierSharpensThePoint()
    {
        var problems = new List<string>();
        int tierLaw = 0, ownStart = 0;
        foreach (var form in HeldBuildKit.Forms)
            foreach (var traits in HeldBuildKit.TraitSets)
            {
                var specs = Enumerable.Range(1, 4).Select(t => HeldBuildKit.Compose(HeldBuildKit.Key(form, t, traits))).ToArray();
                var angles = specs.Select(HeldChecks.TipAngle).ToArray();
                var widths = specs.Select(HeldChecks.TipHalfWidthWritten).ToArray();
                var meshed = specs.Select(HeldChecks.TipHalfWidth).ToArray();
                // The rule is the KIND's (the recorded needle decision): a point kind that names its own start keeps
                // it, so only the tier's own point law owes the 0.6. The kind comes from the traits, never the tier,
                // so one composition's law is every tier's; a tier that changed it would be a grammar fault, named.
                var laws = specs.Select(HeldChecks.PointLawOf).ToArray();
                if (laws.Any(l => l.Start != laws[0].Start)) problems.Add($"{form} [{traits}]: the point kind's start differs between tiers");
                var own = laws[0].Start is not null;
                if (own) ownStart++; else tierLaw++;
                output.WriteLine(FormattableString.Invariant($"[held] T66 tip sword_1h/{form} [{traits}] {(own ? $"own start {laws[0].Start:0.00}" : "tier law")}: {string.Join(", ", angles.Select(a => a.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)))} deg, T4/T1 {angles[3] / angles[0]:0.000}; tip half width written {string.Join(", ", widths.Select(w => w.ToString("0.00000", System.Globalization.CultureInfo.InvariantCulture)))}, meshed {string.Join(", ", meshed.Select(w => w.ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture)))}"));
                problems.AddRange(HeldChecks.TipProblems(angles, widths, own).Select(p => $"{form} [{traits}]: {p}"));
            }
        output.WriteLine($"[held] T66 tip: {tierLaw} trait sets on the tier's point law, {ownStart} on a kind with its own start");
        // Both kinds must be judged: a selector that read every point as one of them would let the other's rule lapse.
        Assert.True(tierLaw > 0 && ownStart > 0, $"the sweep judged {tierLaw} tier-law and {ownStart} own-start points; both must be present");
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void TierSharpensIsRedOnARisingRow()
    {
        // A w.tipWidth row that rises at T3 widens T3's point: its angle rises above T2's.
        Assert.NotEmpty(HeldChecks.TipProblems([25.4, 23.1, 24.0, 15.0]));
        // A point that only shortens its taper a little (the old rows' 0.71 ratio) is red on the 0.6 rule.
        Assert.NotEmpty(HeldChecks.TipProblems([25.4, 23.1, 20.4, 18.0]));
        Assert.Empty(HeldChecks.TipProblems([25.4, 21.0, 18.0, 15.0]));
        // A kind with its own start owes no 0.6 (the needle's 0.80 passes) but must narrow its tip each step: red on a
        // tip width that holds at T3, and on no widths at all (the rule cannot be read without them).
        Assert.Empty(HeldChecks.TipProblems([25.4, 23.1, 21.6, 20.4], [0.010, 0.0075, 0.005, 0.0033], ownStart: true));
        Assert.NotEmpty(HeldChecks.TipProblems([25.4, 23.1, 21.6, 20.4], [0.010, 0.0075, 0.0075, 0.0033], ownStart: true));
        Assert.NotEmpty(HeldChecks.TipProblems([25.4, 23.1, 21.6, 20.4], null, ownStart: true));
        // ...and read by the tier's law the same needle is red: the decision is what keeps it green.
        Assert.NotEmpty(HeldChecks.TipProblems([25.4, 23.1, 21.6, 20.4], [0.010, 0.0075, 0.005, 0.0033]));
        // The measure itself: the shipped longsword's angle falls each step (the point lengthens and narrows).
        var angles = Enumerable.Range(1, 4).Select(t => HeldChecks.TipAngle(HeldBuildKit.Compose(HeldBuildKit.Key("longsword", t)))).ToArray();
        output.WriteLine(FormattableString.Invariant($"[held] T66 tip longsword: {string.Join(", ", angles.Select(a => a.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)))} deg"));
        for (var t = 1; t < 4; t++) Assert.True(angles[t] < angles[t - 1], $"T{t + 1} {angles[t]:0.00} vs T{t} {angles[t - 1]:0.00}");
    }

    [Fact]
    public void TierPolishes()
    {
        var keys = HeldBuildKit.Forms.SelectMany(f => Enumerable.Range(1, 4).Select(t => HeldBuildKit.Key(f, t))).ToArray();
        BuildAll(keys, v: false);
        var metal = HeldBuildKit.Details.ByMaterial["steel"];
        foreach (var form in HeldBuildKit.Forms)
        {
            var byTier = Enumerable.Range(1, 4).Select(t =>
            {
                var m = HeldBuildKit.Build(HeldBuildKit.Key(form, t));
                return HeldChecks.MetalRoughness(m.Lod0, m.Side0!, metal);
            }).ToArray();
            // The class's metal surfaces are colour roles (H6, request H6-5): the blade's field and the fittings' accentMetal.
            Assert.Contains("field", byTier[0].Keys);
            Assert.Contains("accentMetal", byTier[0].Keys);
            output.WriteLine($"[held] T66 polish {form}: " + string.Join("; ", byTier.Select((d, i) => $"T{i + 1} " + string.Join(",", d.Select(kv => $"{kv.Key}={kv.Value[0]}")))));
            var p = HeldChecks.PolishProblems(byTier);
            Assert.True(p.Count == 0, string.Join("\n", p));
        }
    }

    [Fact]
    public void TierPolishesIsRedOnARisingFinish()
    {
        IReadOnlyDictionary<string, byte[]> D(byte b) => new Dictionary<string, byte[]> { ["body"] = [b, b] };
        Assert.NotEmpty(HeldChecks.PolishProblems([D(148), D(120), D(130), D(61)]));    // a row that rises at T3
        Assert.NotEmpty(HeldChecks.PolishProblems([D(148), D(148), D(148), D(148)]));   // read by grade: one value
        Assert.Empty(HeldChecks.PolishProblems([D(148), D(120), D(89), D(61)]));
    }

    // ---- T72 ------------------------------------------------------------------------------------------------------

    [Fact]
    public void HeldBudgets()
    {
        // The shipped items at their own keys and every form at T4, bare and with every trait (the heaviest set); the
        // gate sweep prints every composition's lines (every trait set at every tier): its 384 compositions at V and
        // LOD0-LOD2 take about 8 minutes on one build slot (WE2a's g0 run), so the standard suite builds only these.
        var all = HeldGrammar.TraitsOf(HeldBuildKit.Weapons.Parts!.TraitTagsOf("bladed"), HeldBuildKit.Weapons.Parts.TraitTagsOf("bladed").ToArray());
        var keys = HeldBuildKit.Shipped.Select(s => s.Key)
            .Concat(HeldBuildKit.Forms.SelectMany(f => new[] { HeldBuildKit.Key(f, 4), HeldBuildKit.Key(f, 4, all) })).Distinct().ToArray();
        BuildAll(keys, v: true);
        var lines = new List<(string Id, HeldBudgetLine Line)>();
        foreach (var k in keys)
        {
            var m = HeldBuildKit.Build(k);
            var (_, rep) = HeldBuildKit.BuildV(k);
            var name = HeldBuildKit.Shipped.FirstOrDefault(s => s.Key == k).Item ?? $"sword_1h/{k.Form} T{k.Tier} [{k.Traits}]";
            lines.Add((rep.RecipeId, rep.Budget));
            foreach (var b in m.Budget) lines.Add((m.RecipeId, b));
            output.WriteLine($"[held] T72 {name}:");
            output.WriteLine("  " + rep.Budget.Line(rep.RecipeId));
            foreach (var b in m.Budget) output.WriteLine("  " + b.Line(m.RecipeId));
            foreach (var n in m.Notices.Concat(rep.Notices).Where(n => n.Contains("step", StringComparison.Ordinal)))
                output.WriteLine("  degrade: " + n);
        }
        // D187 / spec 13.2: report-only unless the file or PEOPLE_BUDGETS says enforce (read through FW4w's resolver,
        // never through PeopleTestGates: review-2 note N24).
        var (mode, ignored) = DetailBudgets.ResolveMode(HeldBuildKit.Details.Budgets.Mode, System.Environment.GetEnvironmentVariable("PEOPLE_BUDGETS"));
        if (ignored is not null) output.WriteLine($"[held] PEOPLE_BUDGETS='{ignored}' is no budgets mode; ignored");
        output.WriteLine($"[held] T72 mode {mode}: {lines.Count(l => l.Line.Vertices > l.Line.Gate)} of {lines.Count} lines over their former gate, {lines.Count(l => l.Line.Vertices > l.Line.Target)} over target");
        var problems = HeldChecks.BudgetProblems(lines, mode);
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void HeldBudgetsAreRedOnlyUnderEnforce()
    {
        var over = new[] { ("people.held.sword_1h.fixture", new HeldBudgetLine("V", 44791, 8000, 6000)) };
        var under = new[] { ("people.held.sword_1h.fixture", new HeldBudgetLine("LOD1", 563, 900, 700)) };
        Assert.Empty(HeldChecks.BudgetProblems(over, DetailBudgets.Report));
        Assert.NotEmpty(HeldChecks.BudgetProblems(over, DetailBudgets.ResolveMode(DetailBudgets.Report, "enforce").Mode));
        Assert.Empty(HeldChecks.BudgetProblems(under, DetailBudgets.Enforce));
        Assert.Contains("OVER-GATE", over[0].Item2.Line(over[0].Item1));
    }

    // ---- T75 ------------------------------------------------------------------------------------------------------

    [Fact]
    public void MasksAreWhereTheyShouldBe()
    {
        var keys = Representative().Append(HeldBuildKit.Key("longsword", 3, muted: true)).ToArray();
        BuildAll(keys, v: false);
        BuildAll([HeldBuildKit.Key("longsword", 4)], v: true);
        foreach (var k in keys)
        {
            var spec = HeldBuildKit.Compose(k);
            Assert.Equal((0.85f, 1.0f), spec.Anchors.Hum);   // the sword's hum: the blade's last 15% (fact 149)
            var m = HeldBuildKit.Build(k);
            var p = HeldChecks.MaskProblems(m.Lod0, m.Side0!, spec);
            Assert.True(p.Count == 0, $"{k}: " + string.Join("\n", p));
        }
        var key = HeldBuildKit.Key("longsword", 4);
        var (v, rep) = HeldBuildKit.BuildV(key);
        var pv = HeldChecks.MaskProblems(v, rep.Side!, HeldBuildKit.Compose(key));
        Assert.True(pv.Count == 0, "V: " + string.Join("\n", pv));
        // A villager's item does not hum (C10, R6).
        var muted = HeldBuildKit.Build(HeldBuildKit.Key("longsword", 3, muted: true));
        Assert.DoesNotContain(Enumerable.Range(0, muted.Lod0.Core.Positions.Length), i => muted.Lod0.Core.Custom0[i * 4] != 0);
        // LOD1 and LOD2 carry the same masks in Core (the lite levels' post-pass).
        var lite = HeldBuildKit.Build(key);
        Assert.Contains(Enumerable.Range(0, lite.Lod2.Core.Positions.Length), i => lite.Lod2.Core.Custom0[i * 4] == 255);
    }

    [Fact]
    public void MasksAreRedOnTheOldHumRegion()
    {
        // Revision 2's reading of the hum predicate (fact 149): s >= 0.70, the blade's last 30%.
        var key = HeldBuildKit.Key("longsword", 2);
        var spec = HeldBuildKit.Compose(key);
        var old = spec with { Anchors = spec.Anchors with { Hum = (0.70f, 1.0f) } };
        var m = HeldBuilder.Build(old, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null, HeldBuildKit.Palette, HeldBuildKit.Muted);
        Assert.NotEmpty(HeldChecks.MaskProblems(m.Lod0, m.Side0!, spec));
    }

    // ---- T78 ------------------------------------------------------------------------------------------------------

    [Fact]
    public void HeldChartIsWhole()
    {
        var keys = Representative().ToArray();
        BuildAll(keys, v: false);
        BuildAll(LongswordTiers(), v: true);
        foreach (var k in keys)
        {
            var m = HeldBuildKit.Build(k);
            var p = HeldChecks.ChartProblems(m.Lod0, m.Side0!, GearGrammar.DetailLevel.Lod0);
            Assert.True(p.Count == 0, $"{k} LOD0: " + string.Join("\n", p));
        }
        foreach (var k in LongswordTiers())
        {
            var (v, rep) = HeldBuildKit.BuildV(k);
            var p = HeldChecks.ChartProblems(v, rep.Side!, GearGrammar.DetailLevel.V);
            Assert.True(p.Count == 0, $"{k} V: " + string.Join("\n", p));
        }
    }

    [Fact]
    public void HeldChartIsRedOnAMergedPart()
    {
        // A merged-part mesh path: two parts' vertices charted as one (the guard's read on the grip's chart), so the
        // guard's v runs past the grip's length and its seam is between parts.
        var m = HeldBuildKit.Build(HeldBuildKit.Key("longsword", 2));
        var side = m.Side0!;
        var grip = side.Parts.First(p => p.Value.Chart.PartId.StartsWith("grip.", StringComparison.Ordinal)).Key;
        var merged = side with { VertexPart = side.VertexPart.Select(p => side.Parts[p].Chart.PartId.StartsWith("blank.", StringComparison.Ordinal) ? grip : p).ToArray() };
        Assert.NotEmpty(HeldChecks.ChartProblems(m.Lod0, merged, GearGrammar.DetailLevel.Lod0));
    }

    [Fact]
    public void HeldChartIsRedOnAnUnneededRaise()
    {
        // F8 (request FW5-3 item 3): the checker accepts a vertex one wrap up only where the split would have moved it. An
        // original vertex in the low quarter (and clear of u 0, whose raise lands on u = wrap, still inside the chart)
        // raised one wrap that its triangles do NOT need (none of them reaches the high half) is a vertex outside its
        // chart, exactly as before the move: T78 stays red on it.
        var m = HeldBuildKit.Build(HeldBuildKit.Key("longsword", 2));
        var side = m.Side0!;
        var precision = SurfaceChart.PrecisionOf(GearGrammar.DetailLevel.Lod0)!.Value;
        Assert.Empty(HeldChecks.ChartProblems(m.Lod0, side, GearGrammar.DetailLevel.Lod0));
        float U(byte[] c2, int v) => SurfaceChart.ReadC2(c2, precision, v, 0);
        var idx = m.Lod0.Core.IndicesCcw;
        var nearSeam = new HashSet<int>();
        for (var t = 0; t + 2 < idx.Length; t += 3)
            if (side.WrapU[idx[t]] > 0 && new[] { idx[t], idx[t + 1], idx[t + 2] }.Any(v => U(m.Lod0.Custom2, v) > side.WrapU[v] * 0.5f))
                nearSeam.UnionWith(new[] { idx[t], idx[t + 1], idx[t + 2] });
        var drawn = idx.ToHashSet();
        var victim = Enumerable.Range(0, side.VertexPart.Length).First(v =>
            side.WrapU[v] > 0 && side.Source[v] == v && drawn.Contains(v) && !nearSeam.Contains(v)
            && U(m.Lod0.Custom2, v) > side.WrapU[v] * 0.1f && U(m.Lod0.Custom2, v) < side.WrapU[v] * 0.25f);
        var c2 = (byte[])m.Lod0.Custom2.Clone();
        SurfaceChart.WriteC2(c2, precision, victim, 0, U(c2, victim) + side.WrapU[victim]);
        var raised = new PeopleArrays
        {
            Core = m.Lod0.Core, Custom2 = c2, Custom3 = m.Lod0.Custom3, Uv = m.Lod0.Uv, Uv2 = m.Lod0.Uv2,
            Tangent = m.Lod0.Tangent, Regions = m.Lod0.Regions, Level = m.Lod0.Level,
        };
        Assert.False(HeldChecks.MovedUp(raised, side.WrapU, precision, 1e-4f)[victim]);
        Assert.NotEmpty(HeldChecks.ChartProblems(raised, side, GearGrammar.DetailLevel.Lod0));
    }

    // ---- T101's held half -----------------------------------------------------------------------------------------

    [Fact]
    public void InkRegionsFit()
    {
        var keys = Representative().ToArray();
        BuildAll(keys, v: false);
        BuildAll(LongswordTiers(), v: true);
        foreach (var k in keys)
        {
            var m = HeldBuildKit.Build(k);
            Assert.DoesNotContain(m.Notices, n => n.Contains("over the cap", StringComparison.Ordinal));
            var p = HeldChecks.InkProblems(m.Lod0, m.Side0!, m.Regions, GearGrammar.DetailLevel.Lod0);
            Assert.True(p.Count == 0, $"{k} LOD0: " + string.Join("\n", p));
            Assert.Contains(m.Regions, InkRegions.IsEverywhere);   // the blade's metal surface is a full-chart record (N16)
        }
        foreach (var k in LongswordTiers())
        {
            var (v, rep) = HeldBuildKit.BuildV(k);
            var p = HeldChecks.InkProblems(v, rep.Side!, v.Regions, GearGrammar.DetailLevel.V);
            Assert.True(p.Count == 0, $"{k} V: " + string.Join("\n", p));
            output.WriteLine($"[held] T101 longsword T{k.Tier}: {v.Regions.Count} INK records ({v.Regions.Count(InkRegions.IsEverywhere)} full-chart field), cap {InkRegions.MaxRecords}");
        }
    }

    [Fact]
    public void InkRegionsAreRedOnATruncatedTable()
    {
        // JF's truncation restored: the table cut short, so vertices keep indices past it and a surface loses its field.
        var m = HeldBuildKit.Build(HeldBuildKit.Key("longsword", 4));
        var cut = m.Regions.Take(1).ToArray();
        Assert.NotEmpty(HeldChecks.InkProblems(m.Lod0, m.Side0!, cut, GearGrammar.DetailLevel.Lod0));
        // And a table whose surface records are not first.
        var reordered = m.Regions.Reverse().ToArray();
        Assert.NotEmpty(HeldChecks.InkProblems(m.Lod0, m.Side0!, reordered, GearGrammar.DetailLevel.Lod0));
    }

    // ---- T62's held bytes -----------------------------------------------------------------------------------------

    [Fact]
    public void BytesAreAFunctionOfTheKey()
    {
        // T3 with serration and the deep channel: the crease, the bevel cut, the teeth and the ribs all at V.
        var spec = HeldBuildKit.Compose(HeldBuildKit.Key("longsword", 3, "bleed,lifesteal"));
        var one = new ParallelOptions { MaxDegreeOfParallelism = 1 };
        var eight = new ParallelOptions { MaxDegreeOfParallelism = 8 };
        var a = HeldBuilder.Build(spec, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, one, HeldBuildKit.Palette, HeldBuildKit.Muted);
        var b = HeldBuilder.Build(spec, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, eight, HeldBuildKit.Palette, HeldBuildKit.Muted);
        var va = HeldBuilder.BuildV(spec, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, one, HeldBuildKit.Palette, HeldBuildKit.Muted);
        var vb = HeldBuilder.BuildV(spec, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, eight, HeldBuildKit.Palette, HeldBuildKit.Muted);
        var lines = new List<string>();
        foreach (var (name, x, y) in new[] { ("LOD0", a.Lod0, b.Lod0), ("LOD1", a.Lod1, b.Lod1), ("LOD2", a.Lod2, b.Lod2), ("V", va, vb) })
        {
            Assert.Equal(HeldChecks.Bytes(x), HeldChecks.Bytes(y));
            lines.Add(FormattableString.Invariant($"[heldbytes] {a.RecipeId} {name} verts={x.Core.Positions.Length} {HeldChecks.Bytes(x):x16}"));
        }
        foreach (var l in lines) output.WriteLine(l);
        if (System.Environment.GetEnvironmentVariable("HELD_BYTES_OUT") is { Length: > 0 } path) File.WriteAllLines(path, lines);
    }

    // ---- the done-when sweep (Held=Gate) ----------------------------------------------------------------------------

    [Fact]
    [Trait(WeaponTestGates.Trait, WeaponTestGates.Gate)]
    public void EveryCompositionBuildsWithNoNotice()
    {
        var keys = HeldBuildKit.Forms.SelectMany(f => HeldBuildKit.TraitSets.SelectMany(tr =>
            new[] { 0, 3 }.SelectMany(st => Enumerable.Range(1, 4).Select(t => HeldBuildKit.Key(f, t, tr, st))))).ToArray();
        var problems = new ConcurrentBag<string>();
        var printed = new ConcurrentBag<string>();
        var t1Masks = new ConcurrentDictionary<(string, string, int), (bool[,] Whole, bool[,] End)>();
        // T1 first (its masks are every tier's reference), then the rest; each build is checked and dropped.
        foreach (var batch in new[] { keys.Where(k => k.Tier == 1).ToArray(), keys.Where(k => k.Tier > 1).ToArray() })
            Parallel.ForEach(batch, HeldBuildKit.Sweep, k =>
            {
                var spec = HeldBuildKit.Compose(k);
                var m = HeldBuilder.Build(spec, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null, HeldBuildKit.Palette, HeldBuildKit.Muted);
                var v = HeldBuilder.BuildV(spec, HeldBuildKit.Weapons, HeldBuildKit.Details, HeldBuildKit.Cfg, null, out var rep, HeldBuildKit.Palette, HeldBuildKit.Muted);
                var name = $"sword_1h/{k.Form} T{k.Tier} [{k.Traits}] s{k.Style}";
                foreach (var n in m.Notices.Concat(rep.Notices).Distinct()) problems.Add($"{name}: {n}");
                foreach (var p in HeldChecks.ChartProblems(m.Lod0, m.Side0!, GearGrammar.DetailLevel.Lod0)
                             .Concat(HeldChecks.ChartProblems(v, rep.Side!, GearGrammar.DetailLevel.V))
                             .Concat(HeldChecks.InkProblems(m.Lod0, m.Side0!, m.Regions, GearGrammar.DetailLevel.Lod0))
                             .Concat(HeldChecks.InkProblems(v, rep.Side!, v.Regions, GearGrammar.DetailLevel.V))
                             .Concat(HeldChecks.MaskProblems(m.Lod0, m.Side0!, spec)))
                    problems.Add($"{name}: {p}");
                var whole = HeldChecks.Mask(m.Lod0, m.Side0!, HeldMask.Eye14);
                var end = HeldChecks.Mask(m.Lod0, m.Side0!, HeldMask.Eye14, HeldChecks.BusinessEnd(spec));
                if (k.Tier == 1) t1Masks[(k.Form, k.Traits, k.Style)] = (whole, end);
                else
                {
                    var r = t1Masks[(k.Form, k.Traits, k.Style)];
                    var w = HeldChecks.Bulk(r.Whole, whole, HeldMask.Eye14);
                    var e = HeldChecks.Bulk(r.End, end, HeldMask.Eye14);
                    printed.Add(FormattableString.Invariant($"[held] T64 {name}/T1: whole {w.Area:0.000}/{w.Perp:0.000}{(w.Holds ? "" : " FLAG")}, business end {e.Area:0.000}/{e.Perp:0.000}{(e.Holds ? "" : " FLAG")}"));
                }
                printed.Add($"[held] T72 {name}: V {rep.Budget.Vertices}, LOD0 {m.Budget[0].Vertices}, LOD1 {m.Budget[1].Vertices}, LOD2 {m.Budget[2].Vertices}");
            });
        foreach (var l in printed.OrderBy(x => x, StringComparer.Ordinal)) output.WriteLine(l);
        output.WriteLine($"[held] swept {keys.Length} compositions at V, LOD0, LOD1 and LOD2: {problems.Count} problem line(s)");
        Assert.True(problems.IsEmpty, string.Join("\n", problems.OrderBy(x => x, StringComparer.Ordinal).Take(60)));
    }
}
