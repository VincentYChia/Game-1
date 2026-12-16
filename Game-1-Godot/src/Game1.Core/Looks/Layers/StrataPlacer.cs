using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Game1.Core.Data;

namespace Game1.Core.Looks;

// THE COVERAGE ALGEBRA (PEOPLE_AND_GEAR_BUILD_SPEC revision 4, sections 3.8.2, 3.8.4, 3.8.7, 3.8.18.3 and 4.8; D116,
// D170, D174, D177).
//
// Pure, from data, no geometry: what lies under an asset at a (part, s, theta) (t_out over every lower stratum AND every
// lower ply of its own stratum, D170), the theta keys a shell or patch stands at over a theta-varying stack (D174), the
// cross-slot resolution "hems come from the chest" (3.8.18.3), derived visibility with the state-aware semantic rules
// (D116), and which of an asset's edges are exposed (D177: read at ASSEMBLY only, never written into a piece recipe, so
// a helmet swap re-meshes no chest shell, T99).
//
// It also owns the one text format of a layered piece's placement (LookPiece.Param), so the writer (LookOutfit.Finish,
// AR1b) and the reader (LayerBuilder, AR2a) can never disagree about it: one format, one home, in Core beside the
// algebra that produces it.
//
// It also holds the BODIES of GearLayers.Compose, Resolve and ComposeWorn (the implementing halves of the partial
// methods declared in GearLayersCatalog.cs), because the composers are AR1b's and GearLayersCatalog.cs is AR1a's: the
// two run in parallel, and each fills only its own file (see GearLayersCatalog.cs's header). The composer is the
// algebra's one caller that places a whole outfit, so its body sits beside the placement it drives.
//
// ONE HOME PER FACT (SC-A0, RA fixes 1, 4, 5, 6, 17). Each question the algebra answers has one function, and every
// reader takes the one structure of the whole look (LayeredLook, built by GearLayers.Resolve): how thick an asset is at
// a point (TEff, read by TOut, the theta keys, Beneath and EnvelopeEstimate.StrataStack), where the loft stations are
// (Stations, read by the theta-key writer here and by PieceBuilder's pass-through), what lies beneath a point (Beneath,
// read by the masked gap paint and the sentence's shows=), and which edge NAMES exist (the Foundation's classifier,
// handed to ExposedEdges as traces, never re-derived in Core).
//
// EXACTNESS AND ORDER (AR1b; T26, T53). Every answer is a function of the layers' VALUES, never of the order a caller
// listed them in: the layers are walked in (ord, ply, asset id) order, ties keep the first, and the recursion of t_out
// is memoised per (ord, ply) for ONE query point, so two runs, two input orders or two threads give the same bits.

/// <summary>The theta keys of one loft station (D174): at canonical <see cref="S"/> of <see cref="Part"/>,
/// t(theta) every <c>layering.sector.thetaStepDeg</c>, the section's <c>thetaT</c>.</summary>
public sealed record ThetaStation(string Part, double S, IReadOnlyList<(double ThetaDeg, double T)> Keys);

/// <summary>
/// One published EDGE of a built asset, as Core sees it (RA fix 1): its NAME and class exactly as the Foundation's
/// classifier gave them (<c>DetailBuilder.FieldOf</c> / <c>ClassifyEdge</c>, f2b: <c>&lt;class&gt;</c> or
/// <c>&lt;class&gt;.&lt;i&gt;</c>), and its samples in canonical (part, s, theta). Made engine-side by
/// <c>AssetField.Traces</c> from the field's own anchor samples (AR2a), so the names Core reports exposed are the names
/// the field publishes: Core never invents an edge name from data (it cannot see the geometry the classifier reads).
/// Names are unique per ASSET: the asset field merges per-part fields with a stated renaming, and a collision is a notice
/// and a MISS, never a silent overwrite.
/// </summary>
/// <param name="Name">The edge's published name without the kind (<c>hem</c>, <c>lower.2</c>).</param>
/// <param name="Class">Its edge class (one of the ten worn classes of <see cref="GearGrammar"/>).</param>
/// <param name="Samples">Its samples in canonical (part, s, theta), in the field's order.</param>
public sealed record EdgeTrace(string Name, string Class, IReadOnlyList<(string Part, double S, double ThetaDeg)> Samples);

/// <summary>
/// What a layered piece's recipe needs besides its archetype row (spec 4.8, "LookOutfit.Finish ... writes into Param the
/// placement the piece needs"): the theta keys per loft station (at most five decimals, W4; D174), each hang side's hinge offset,
/// the parts whose bottom boundary is a hem, and the hash of the resolved detail lists. NO EXPOSURE (D177): exposure
/// depends on the other slots and is resolved at assembly. Every field is own-outfit data, so it may enter the piece key.
/// </summary>
/// <param name="Stations">The theta keys per loft station, in (part, s) order (<see cref="StrataPlacer.Stations"/>); empty
/// when the stack under the asset does not vary with theta.</param>
/// <param name="Hinges">A hang's hinge per SIDE (RA fix 15; D72, kept, spec 3.1.5): each side's angle in degrees and how far
/// its hinge moves out along that side until its panel clears the shells under it, in plan units, in side order (a mail
/// skirt's five sides, a robe's three panels: the front over the cuirass's V moves further than the back). Empty for
/// every other kind.</param>
/// <param name="HemParts">The parts whose bottom boundary is a hem (<see cref="LayerInstance.HemParts"/>, RA fix 3), in
/// ordinal order, read back by the asset field as the classifier's <c>EdgeFlags.Lowest</c>.</param>
/// <param name="DetailHash">The hash of the asset's resolved detail calls, BOTH lists (<see cref="LayerInstance.Details"/>
/// and <see cref="LayerInstance.EdgeKit"/>), so a changed idiom row moves the piece key.</param>
public sealed record LayerPlacement(IReadOnlyList<ThetaStation> Stations, IReadOnlyList<(double SideDeg, double Offset)> Hinges,
                                    IReadOnlyList<string> HemParts, ulong DetailHash)
{
    /// <summary>The format's version word, the Param's first field: a legacy Param (numbers joined by ",") can never
    /// start with it, so <see cref="Parse"/> tells the two apart without guessing.</summary>
    public const string Version = "L1";

    /// <summary>
    /// The placement as <see cref="LookPiece"/>'s Param text: invariant culture, each number by <see cref="LookOutfit.PL"/>
    /// (five decimals, at least three written, W4; D174's three until then), in a fixed order,
    /// so the text (and the piece's recipe id) is a function of the placement alone:
    /// <c>L1;st=&lt;part&gt;:&lt;s&gt;:&lt;theta&gt;/&lt;t&gt;,...|...;hg=&lt;deg&gt;/&lt;offset&gt;,...;hem=&lt;part&gt;,...;dh=&lt;16 hex&gt;</c>.
    /// Every field is always written (empty when it has nothing), so a reader never has to know which were left out.
    /// </summary>
    public string Format()
    {
        var sb = new StringBuilder(Version);
        sb.Append(";st=");
        for (var i = 0; i < Stations.Count; i++)
        {
            if (i > 0) sb.Append('|');
            var st = Stations[i];
            sb.Append(st.Part).Append(':').Append(LookOutfit.PL(st.S)).Append(':');
            for (var k = 0; k < st.Keys.Count; k++)
            {
                if (k > 0) sb.Append(',');
                sb.Append(LookOutfit.PL(st.Keys[k].ThetaDeg)).Append('/').Append(LookOutfit.PL(st.Keys[k].T));
            }
        }
        sb.Append(";hg=");
        for (var i = 0; i < Hinges.Count; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(LookOutfit.PL(Hinges[i].SideDeg)).Append('/').Append(LookOutfit.PL(Hinges[i].Offset));
        }
        sb.Append(";hem=").Append(string.Join(",", HemParts));
        sb.Append(";dh=").Append(DetailHash.ToString("x16", CultureInfo.InvariantCulture));
        return sb.ToString();
    }

    /// <summary>The placement back from a Param written by <see cref="Format"/>; null with <paramref name="error"/> set for
    /// any other text (a legacy Param, a truncated key list). LayerBuilder (AR2a) reads through it and never parses Param
    /// itself. The numbers come back at the precision they were written with (<see cref="LookOutfit.PL"/>).</summary>
    public static LayerPlacement? Parse(string param, out string? error)
    {
        error = null;
        if (param is null) { error = "no Param"; return null; }
        var f = param.Split(';');
        if (f.Length != 5 || f[0] != Version || !f[1].StartsWith("st=", StringComparison.Ordinal)
            || !f[2].StartsWith("hg=", StringComparison.Ordinal) || !f[3].StartsWith("hem=", StringComparison.Ordinal)
            || !f[4].StartsWith("dh=", StringComparison.Ordinal))
        {
            error = $"'{Clip(param)}' is not a layered placement ({Version};st=...;hg=...;hem=...;dh=...)";
            return null;
        }
        var stations = new List<ThetaStation>();
        foreach (var st in Items(f[1][3..], '|'))
        {
            var p = st.Split(':');
            if (p.Length != 3 || p[0].Length == 0 || !Num(p[1], out var s))
            {
                error = $"station '{st}' is not <part>:<s>:<keys>";
                return null;
            }
            var keys = new List<(double, double)>();
            foreach (var key in Items(p[2], ','))
            {
                var kv = key.Split('/');
                if (kv.Length != 2 || !Num(kv[0], out var th) || !Num(kv[1], out var t))
                {
                    error = $"theta key '{key}' of station '{p[0]}:{p[1]}' is not <theta>/<t>";
                    return null;
                }
                keys.Add((th, t));
            }
            if (keys.Count == 0)
            {
                error = $"station '{p[0]}:{p[1]}' has no theta keys";
                return null;
            }
            stations.Add(new ThetaStation(p[0], s, keys));
        }
        var hinges = new List<(double, double)>();
        foreach (var h in Items(f[2][3..], ','))
        {
            var kv = h.Split('/');
            if (kv.Length != 2 || !Num(kv[0], out var deg) || !Num(kv[1], out var off))
            {
                error = $"hinge '{h}' is not <deg>/<offset>";
                return null;
            }
            hinges.Add((deg, off));
        }
        var hem = Items(f[3][4..], ',').ToList();
        if (!ulong.TryParse(f[4][3..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var dh) || f[4].Length != 3 + 16)
        {
            error = $"detail hash '{f[4][3..]}' is not 16 hex digits";
            return null;
        }
        return new LayerPlacement(stations, hinges, hem, dh);
    }

    private static IEnumerable<string> Items(string text, char sep)
        => text.Length == 0 ? Array.Empty<string>() : text.Split(sep);

    private static bool Num(string text, out double v)
        => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && double.IsFinite(v);

    private static string Clip(string s) => s.Length <= 40 ? s : s[..40] + "...";
}

/// <summary>The coverage algebra of spec 3.8.7 (spec 4.8). Pure, no geometry.</summary>
public static class StrataPlacer
{
    /// <summary>A layer of a lower stratum, or of a lower ply of the same stratum, than (ord, ply): what may lie UNDER
    /// an asset at (ord, ply) (D170).</summary>
    private static bool Below(LayerInstance l, int belowOrd, int belowPly) => l.Ord < belowOrd || l.Ord == belowOrd && l.Ply < belowPly;

    /// <summary>A layer that lies OVER <paramref name="a"/>: a higher stratum, or a higher ply of its stratum.</summary>
    internal static bool Above(LayerInstance l, LayerInstance a) => l.Ord > a.Ord || l.Ord == a.Ord && l.Ply > a.Ply;

    /// <summary>The canonical order of layers: (ord, ply, piece id), ordinal. Every walk of the algebra reads it, so the
    /// first of two equal answers is the same whatever order a caller listed the layers in.</summary>
    internal static IOrderedEnumerable<LayerInstance> Ordered(IEnumerable<LayerInstance> layers)
        => layers.OrderBy(l => l.Ord).ThenBy(l => l.Ply).ThenBy(l => l.PieceId, StringComparer.Ordinal);

    /// <summary>
    /// The outermost present surface under (<paramref name="belowOrd"/>, <paramref name="belowPly"/>) at a canonical
    /// (part, s, theta): the largest <see cref="TEff"/> of any PRESENT layer of <paramref name="look"/> (<see cref="Stack"/>:
    /// a hidden layer adds 0, W4) of a lower stratum, or of a lower ply of the same stratum, whose
    /// coverage contains the point; a band counts with its own t (D170). 0 over bare skin. The stack's MASS: the strata and
    /// ply sums, the envelope and the splay lint read it (EnvelopeEstimate.StrataStack), and <see cref="Beneath"/> names
    /// its argmax. What an asset STANDS on is <see cref="TClear"/>, this plus the proud face detail of what lies under it.
    /// Departure from spec 4.8: the look is the one <see cref="LayeredLook"/>, never a list a caller assembled (RA fix 6).
    /// </summary>
    public static double TOut(LayeredLook look, string part, double s, double thetaDeg, int belowOrd, int belowPly)
    {
        ArgumentNullException.ThrowIfNull(look);
        return Under(Stack(look), part, s, thetaDeg, belowOrd, belowPly).T;
    }

    /// <summary>
    /// THE CLEARANCE under (<paramref name="belowOrd"/>, <paramref name="belowPly"/>) at a canonical (part, s, theta)
    /// (request AR/3, ARfix2): <see cref="TOut"/>'s walk with every layer read as its MASS plus its proud FACE detail
    /// (<see cref="LayerInstance.FaceReach"/>: a plate's ridges and flutes, a helm's segment bands, a stud's head), so what
    /// lies above stands over the relief instead of spending its own delta on it; inside the recursion, so every layer
    /// stands over the relief of what is under IT. WHY: a robe's 0.016 over a fluted plate was spent on the flutes' height
    /// and LOD0's facet sag ate the rest, so the flutes pierced the cloth (AR2a's T95 pictures). Every placement reads it
    /// (the theta and envelope keys, a hang's station and hinges, a strap's seats, the revision-3 seats on the layered
    /// surface, D183); the mass stack's own readers keep <see cref="TOut"/>, so the spec's typed stack numbers (heavy's inner
    /// arc 0.026) and what lies beneath a gap are unchanged. Equal to TOut over any stack whose layers carry no face reach.
    /// </summary>
    public static double TClear(LayeredLook look, string part, double s, double thetaDeg, int belowOrd, int belowPly)
    {
        ArgumentNullException.ThrowIfNull(look);
        var memo = new Dictionary<(int, int), (double, LayerInstance?)>();
        return Walk(Ordered(Stack(look)).ToList(), part, s, thetaDeg, belowOrd, belowPly, memo, reach: true).T;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<LayeredLook, IReadOnlyList<LayerInstance>> Stacks = new();
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<LayeredLook, IReadOnlyList<LayerInstance>> Worns = new();

    /// <summary>
    /// THE PHYSICAL STACK of a look, the thickness every reader of "what lies under this point" walks (TOut, TClear, the
    /// theta and envelope keys, a hang's station and hinges, a strap's seats, <see cref="Beneath"/> and through it
    /// EnvelopeEstimate.StrataStack and the colourway's ply pairs): the PRESENT layers (<see cref="LayeredLook.Layers"/>),
    /// in canonical order, and NOTHING HIDDEN. A hidden layer adds 0 to the stack (W4, PLAN review4 2.1 "a hidden layer
    /// counts 0"; the PROPOSAL's RC4, "the layers stack like an onion"; its step 4, "a hidden layer costs nothing").
    ///
    /// WHY. The thin method builds a figure outward in small steps, each over the VISIBLE surface beneath it, so what a
    /// layer adds is what shows. A layer is hidden only when what lies over it covers it whole (D116, grown by
    /// <c>layering.hideGrow</c>), or the winning slot's coverage holds it (3.8.18.3), or a semantic rule hid it: in every
    /// case it is not drawn, so a thickness it added would be bulk no surface shows, and each stratum over a covered one
    /// stood its own step further out. Before W4 the stack was every WORN layer (present plus covered; AR1b's reading of
    /// spec 3.8.7's "present, unhidden" as "worn", so that no thickness moved with the step, R3b): the hauberk over a fully
    /// covered arming coat stood on the coat's 0.016 that no view showed, and over the whole heavy figure those hidden steps
    /// compounded (review3's thickness unit: the layered chest 0.045 thick at T1). Now the hauberk stands on what is under
    /// the coat. The price is the one R3b named: at the step where an upper layer grows over a lower one, the upper layer
    /// moves in by the lower one's step, which in thin steps (0.002-0.006, PROPOSAL 3.3) is one step's line, not a jump.
    ///
    /// What is still WORN, the coverage of every covered layer, is <see cref="Worn"/>: exposure reads coverage, never
    /// thickness, so it keeps it. A look built by hand reads its <see cref="LayeredLook.Layers"/> as present, as before.
    /// Cached per look (the look is immutable), so the theta keys' many queries walk one list.
    /// <para>NO PAINT (row W3). A paint layer (<see cref="GearGrammar.PaintKind"/>: the base suit, an inlay) has no
    /// geometry, so it is not in the stack at all: it adds 0 to TOut, TClear and every station of every layer, and
    /// <see cref="Beneath"/> never names it (what lies beneath a gap is the nearest thing with a surface; the suit shows
    /// there by its own paint, LookAssembler.SuitPaint). A paint row carries no thickness key (a load error), but its
    /// instance still takes its stratum's default delta (0 in <c>under</c>, 0.006 in <c>worn</c>, 0.008 in <c>over</c>),
    /// so an inlay left in the stack would push everything above it out by a step no surface shows: the rule is here.</para>
    /// </summary>
    internal static IReadOnlyList<LayerInstance> Stack(LayeredLook look)
        => Stacks.GetValue(look, l => Ordered(l.Layers.Where(x => !IsPaint(x))).ToList());

    /// <summary>Whether a layer is paint (<see cref="GearGrammar.PaintKind"/>): no mesh, no thickness, no coverage that
    /// covers anything above or below it.</summary>
    public static bool IsPaint(LayerInstance l) => string.Equals(l.Kind, GearGrammar.PaintKind, StringComparison.Ordinal);

    /// <summary>
    /// THE WORN SET of a look (AR1b's physical stack before W4, kept for COVERAGE): every present layer plus every layer
    /// hidden because what is above it covers it (D116) or because the winning slot's coverage holds it (3.8.18.3). A
    /// covered layer is not drawn and adds no thickness (<see cref="Stack"/>), but it is still worn, and its coverage still
    /// covers what lies under it: an edge that runs along a covered layer's coverage is covered (<see cref="ExposedEdges"/>),
    /// so a rivet row on the edge of a coat under a tabard grown over it by <c>layering.hideGrow</c> takes no edge module.
    ///
    /// NOT worn: a layer a semantic <c>hide</c> rule ALONE hid (nothing above covers it; <see cref="HiddenSet.RuleOnly"/>,
    /// recorded by <see cref="Hidden"/> as it hides), because such a layer is not drawn and nothing stands over it; and a
    /// layer a STATE rule replaced (the cowl worn down under the same cowl worn up, RV4R-8), which is not worn at all (one
    /// cowl) even where it is also covered. A look built by hand (no <see cref="HiddenSet"/>) carries no reasons: its
    /// hidden layers are read as covered. Cached per look.
    /// </summary>
    internal static IReadOnlyList<LayerInstance> Worn(LayeredLook look)
        => Worns.GetValue(look, l =>
        {
            // Paint covers nothing (row W3): an edge under an inlay still shows, so no paint joins the worn set.
            var worn = new List<LayerInstance>(l.Layers.Where(x => !IsPaint(x)));
            var ruleOnly = l.Hidden is HiddenSet why ? why.RuleOnly : null;
            foreach (var o in l.Outfits)
                foreach (var h in o.Layers)
                {
                    if (!l.Hidden.Contains(h.PieceId) || worn.Any(w => string.Equals(w.PieceId, h.PieceId, StringComparison.Ordinal))) continue;
                    if (ruleOnly is not null && ruleOnly.Contains(h.PieceId)) continue;
                    var replaced = h.State is not null && l.Layers.Any(p => p.State is not null && p.State != h.State
                                                                           && GearLayers.BaseOf(p.AssetId) == GearLayers.BaseOf(h.AssetId));
                    if (!replaced && h.Kind != GearLayers.PlaceholderKind && !IsPaint(h)) worn.Add(h);
                }
            return Ordered(worn).ToList();
        });

    /// <summary>
    /// TOut's one loop, and <see cref="Beneath"/>'s: the argmax layer and its t. Each layer stands on what is under IT
    /// (its own t_out, the recursion of C-1), and the recursion is memoised per (ord, ply) for this one point, so a
    /// five-stratum stack costs a few dozen evaluations, not a tree of them.
    /// </summary>
    internal static (double T, LayerInstance? Layer) Under(IReadOnlyList<LayerInstance> layers, string part, double s,
                                                           double thetaDeg, int belowOrd, int belowPly)
    {
        var ordered = Ordered(layers).ToList();
        var memo = new Dictionary<(int, int), (double, LayerInstance?)>();
        return Walk(ordered, part, s, thetaDeg, belowOrd, belowPly, memo, reach: false);
    }

    /// <summary>The walk under one point: the mass stack, or with <paramref name="reach"/> the clearance
    /// (<see cref="TClear"/>). One memo serves one mode, since the two answers differ.</summary>
    private static (double T, LayerInstance? Layer) Walk(List<LayerInstance> ordered, string part, double s, double thetaDeg,
                                                         int belowOrd, int belowPly,
                                                         Dictionary<(int, int), (double, LayerInstance?)> memo, bool reach)
    {
        if (memo.TryGetValue((belowOrd, belowPly), out var known)) return known;
        var best = 0.0;
        LayerInstance? who = null;
        foreach (var l in ordered)
        {
            if (!Below(l, belowOrd, belowPly) || !Counts(l, part, s, thetaDeg)) continue;
            var under = Walk(ordered, part, s, thetaDeg, l.Ord, l.Ply, memo, reach).T;
            var t = TEff(l, part, s, thetaDeg, under) + (reach ? l.FaceReach : 0);
            // Strictly larger: of two equal surfaces the first in canonical order is "the" one beneath, so Beneath's
            // answer never depends on the order a caller listed the layers in.
            if (t > best + 1e-12)
            {
                best = t;
                who = l;
            }
        }
        memo[(belowOrd, belowPly)] = (best, who);
        return (best, who);
    }

    /// <summary>Whether a layer stands at a point: it is a real asset (a miss's placeholder covers nothing) and its
    /// coverage contains the point. A band covers its own band of s (its cells), so it counts with its own t.</summary>
    private static bool Counts(LayerInstance l, string part, double s, double thetaDeg)
        => l.Kind != GearLayers.PlaceholderKind && LayerCoverage.Contains(l.Cover, part, s, thetaDeg);

    /// <summary>
    /// THE ONE THICKNESS FORMULA (RA fix 4b): the effective outer t of <paramref name="asset"/> at a canonical (part, s,
    /// theta) when what lies under it stands at <paramref name="tOutBelow"/>: tOutBelow + delta(s) (the
    /// <see cref="LayerProfile.DeltaKeys"/> interpolated in s, else the scalar) + every <see cref="LayerProfile.Relief"/>
    /// key at s + the crown's dome; for a patch the larger of that and t_shape (<see cref="LayerProfile.Shape"/>, C-2:
    /// the plate owns its outer shape and its inner face never drops below what is under it); a band its own <c>d</c>
    /// over tOutBelow; a head shell built as a bucket at least its <see cref="LayerProfile.Size"/>'s largest offset (a
    /// volume, not a stack, review RV4R-49). TOut, the theta keys, <see cref="Beneath"/> and EnvelopeEstimate.StrataStack
    /// all read it, so the stack cap, the theta keys and the seats agree to the bit. Over a toy gambeson at torso s 0.5 it
    /// is 0.034, never the scalar 0.028.
    /// </summary>
    public static double TEff(LayerInstance asset, string part, double s, double thetaDeg, double tOutBelow)
    {
        ArgumentNullException.ThrowIfNull(asset);
        var p = asset.Profile;
        if (asset.Kind == "band") return tOutBelow + (p.BandD ?? p.Delta);
        var t = tOutBelow + DeltaAt(p, part, s) + ReliefAt(p, part, s) + Dome(asset, part, s, thetaDeg);
        if (p.Shape.Count > 0) t = Math.Max(t, Keyed(p.Shape, s));
        if (p.Size is { } size) t = Math.Max(t, Math.Max(size.Dx, Math.Max(size.Dy, size.Dz)));
        return t;
    }

    /// <summary>The delta at s on a part: its deltaKeys there (interpolated, held past the ends), else the scalar.</summary>
    private static double DeltaAt(LayerProfile p, string part, double s)
        => p.DeltaKeys.TryGetValue(part, out var keys) && keys.Count > 0 ? Keyed(keys, s) : p.Delta;

    /// <summary>Every named relief key on the part at s, summed. A relief is extra thickness WHERE IT IS KEYED (spec
    /// 3.8.3: "a roll, a puff, a bell"): outside its first and last key it adds nothing, so a sleeve's bell never thickens
    /// the shoulder.</summary>
    private static double ReliefAt(LayerProfile p, string part, double s)
    {
        if (!p.Relief.TryGetValue(part, out var named)) return 0;
        var sum = 0.0;
        foreach (var keys in named.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Value))
            if (keys.Count > 0 && s >= keys[0].S - CoverAlgebra.Eps && s <= keys[^1].S + CoverAlgebra.Eps)
                sum += Keyed(keys.Select(k => (k.S, k.Dt)).ToList(), s);
        return sum;
    }

    /// <summary>
    /// A cop's or patch's dome (spec 3.8.3: "a dome in its t keys peaking at the region's landmark"): crown x (1 - r^2),
    /// r the point's normalised distance from the dome's centre (the coverage's centre on the part, or the profile's
    /// explicit <c>crownAt</c> point), scaled by the coverage's half extents in s and theta, 0 at and past its rim. One
    /// smooth bump with its peak exactly the row's crown, so the shoulder ladder's crowns (0.040, 0.030, 0.060) are the
    /// numbers the stack sums (spec 3.8.15.2).
    /// </summary>
    private static double Dome(LayerInstance asset, string part, double s, double thetaDeg)
    {
        var p = asset.Profile;
        if (p.Crown <= 0) return 0;
        var on = asset.Cover.Where(c => string.Equals(c.Part, part, StringComparison.Ordinal)).ToList();
        if (on.Count == 0) return 0;
        (double S, double Theta)? centre = CrownPoint(p.CrownAt, part) ?? CoverAlgebra.Centre(asset.Cover, part);
        if (centre is not { } c) return 0;
        var s0 = on.Min(x => double.IsInfinity(x.S0) ? c.S - 0.1 : x.S0);
        var s1 = on.Max(x => double.IsInfinity(x.S1) ? c.S + 0.1 : x.S1);
        var hs = Math.Max(Math.Max(c.S - s0, s1 - c.S), CoverAlgebra.Eps);
        var full = on.Any(x => CoverAlgebra.IsFull((x.Th0, x.Th1)));
        var arc = full ? 360.0 : on.Sum(x => x.Th1 - x.Th0);
        var ht = Math.Max(arc / 2, CoverAlgebra.Eps);
        var dth = Math.Abs(((thetaDeg - c.Theta) % 360 + 540) % 360 - 180);
        var ds = (s - c.S) / hs;
        var r2 = ds * ds + (full ? 0 : (dth / ht) * (dth / ht));
        return p.Crown * Math.Max(0, 1 - r2);
    }

    /// <summary>An explicit dome centre written <c>&lt;part&gt;:&lt;s&gt;@&lt;theta&gt;</c> (the pack's crownAt), when it
    /// lies on <paramref name="part"/>; null otherwise (a region word: the coverage's centre is the landmark).</summary>
    private static (double S, double Theta)? CrownPoint(string? crownAt, string part)
    {
        if (crownAt is null) return null;
        var colon = crownAt.IndexOf(':');
        var at = crownAt.IndexOf('@');
        if (colon < 0 || at < colon || !string.Equals(crownAt[..colon], part, StringComparison.Ordinal)) return null;
        return double.TryParse(crownAt[(colon + 1)..at], NumberStyles.Float, CultureInfo.InvariantCulture, out var s)
               && double.TryParse(crownAt[(at + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var th)
            ? (s, th) : null;
    }

    /// <summary>Linear in s between keys (ascending s), held past the ends: the one interpolation of every keyed
    /// thickness (deltaKeys, relief, shape), as KitForm.ValueAt is for revision 3's keys.</summary>
    internal static double Keyed(IReadOnlyList<(double S, double V)> keys, double s)
    {
        if (keys.Count == 0) return 0;
        if (s <= keys[0].S) return keys[0].V;
        for (var i = 1; i < keys.Count; i++)
            if (s <= keys[i].S)
            {
                var (s0, v0) = keys[i - 1];
                var (s1, v1) = keys[i];
                return s1 - s0 <= 1e-12 ? v1 : v0 + (v1 - v0) * (s - s0) / (s1 - s0);
            }
        return keys[^1].V;
    }

    /// <summary>
    /// THE LOFT STATIONS of <paramref name="asset"/> (RA fix 5): every <c>layering.sector.spanStep</c> of canonical s
    /// across each covered span, plus each cover-cell boundary, plus (request AR/2, ARfix2) every s its own profile keys
    /// there and its dome's peak, per part, in (part, s) order. The ONE list of stations: the
    /// theta keys are written at these s (<see cref="ThetaKeys"/>), and PieceBuilder's theta-key pass-through (AR2a)
    /// interpolates linearly in s between them onto its own loft sections, so no key ever lands between two sections a
    /// second writer chose. A blob's open end (<c>apex</c>, <c>bottom</c>) is no station: the finite ends of its cells
    /// are.
    /// </summary>
    public static IReadOnlyList<(string Part, double S)> Stations(LayerInstance asset, GearLayersConfig cfg)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(cfg);
        var step = cfg.Layering.Sector.SpanStep;
        var stations = new List<(string, double)>();
        foreach (var part in CoverAlgebra.Parts(asset.Cover))
        {
            var ends = asset.Cover.Where(c => string.Equals(c.Part, part, StringComparison.Ordinal))
                                  .SelectMany(c => new[] { c.S0, c.S1 }).Where(double.IsFinite).ToList();
            if (ends.Count == 0)
            {
                stations.Add((part, 0));
                continue;
            }
            var set = new SortedSet<double>(ends.Select(Snap));
            var lo = ends.Min();
            var hi = ends.Max();
            if (step > 0)
                for (var k = 1; lo + k * step < hi - CoverAlgebra.Eps; k++)
                    set.Add(Snap(lo + k * step));
            // Request AR/2 (ARfix2): the writer now keeps every station, round stack or not, and PieceBuilder lays a shell's
            // t keys at the stations it is given and nowhere else, so a keyed thickness between two span steps would be a
            // chord across it (the gambeson's roll peaks at arm s 0.07, between 0.0 and 0.1; the cuirass's V at torso 0.75,
            // between 0.7 and 0.8). So every s the asset's own profile keys on this part is a station too, and so is the
            // peak of its dome, wherever its coverage holds them: the builder used to add exactly these when it was given no
            // station (LayerBuilder's StationsOn), and a POINT cop (its coverage compiled on the foot blob, below) stands
            // its crown at the peak instead of at the blob's middle, where the dome is 0.
            foreach (var s in OwnKeys(asset, part))
                if (OnCover(asset.Cover, part, s)) set.Add(Snap(s));
            foreach (var s in set) stations.Add((part, s));
        }
        return stations;
    }

    /// <summary>The part a patch's t_shape is keyed on (spec 3.8.19.2: the cuirass's V is the torso's), the same part
    /// LayerBuilder's StationsOn reads it on.</summary>
    private const string ShapePart = "torso";

    /// <summary>Every s an asset's own thickness is keyed at on <paramref name="part"/> (its deltaKeys, each named relief,
    /// a patch's shape on <see cref="ShapePart"/>) and its dome's peak (<see cref="Dome"/>'s centre), in no order.</summary>
    private static IEnumerable<double> OwnKeys(LayerInstance asset, string part)
    {
        var p = asset.Profile;
        if (p.DeltaKeys.TryGetValue(part, out var dk))
            foreach (var k in dk) yield return k.S;
        if (p.Relief.TryGetValue(part, out var named))
            foreach (var keys in named.Values)
                foreach (var k in keys) yield return k.S;
        if (part == ShapePart)
            foreach (var k in p.Shape) yield return k.S;
        if (p.Crown > 0 && (CrownPoint(p.CrownAt, part) ?? CoverAlgebra.Centre(asset.Cover, part)) is { } c
            && LayerCoverage.Contains(asset.Cover, part, c.S, c.Theta))
            yield return c.S;
    }

    /// <summary>Whether some cell of <paramref name="cover"/> on <paramref name="part"/> spans <paramref name="s"/> (its ends
    /// included; a blob's open end reaches without bound).</summary>
    private static bool OnCover(IReadOnlyList<CoverCell> cover, string part, double s)
        => cover.Any(c => string.Equals(c.Part, part, StringComparison.Ordinal) && s >= c.S0 - CoverAlgebra.Eps && s <= c.S1 + CoverAlgebra.Eps);

    /// <summary>A station's s on a 1e-9 grid, so 0.1 + 0.2 and 0.3 are one station (no near-duplicate sections).</summary>
    private static double Snap(double s) => Math.Round(s, 9, MidpointRounding.AwayFromZero) + 0.0;

    /// <summary>
    /// D174: t(theta) = <see cref="TEff"/>(asset, part, s, theta, <see cref="TClear"/>(...)) every <c>layering.sector.thetaStepDeg</c> of
    /// <paramref name="cfg"/> (36 keys at 10 degrees; a toy config at 15 gives 24), for one loft station of
    /// <paramref name="asset"/> on <paramref name="part"/> at canonical <paramref name="s"/> (one of
    /// <see cref="Stations"/>). A robe over a front-only breastplate stands at the plate's height in front and at its own
    /// delta behind (T95). Departure from spec 4.8: the config is an argument (the step is a number in config, D53) and the
    /// look is the one <see cref="LayeredLook"/> (RA fixes 5 and 6).
    /// </summary>
    public static IReadOnlyList<(double ThetaDeg, double T)> ThetaKeys(LayeredLook look, LayerInstance asset, string part, double s,
                                                                      GearLayersConfig cfg)
    {
        ArgumentNullException.ThrowIfNull(look);
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(cfg);
        var step = cfg.Layering.Sector.ThetaStepDeg;
        if (!(step > 0) || 360 % step > 1e-9)
            throw new ArgumentException($"layering.sector.thetaStepDeg {step} does not divide a turn", nameof(cfg));
        var n = (int)Math.Round(360 / step);
        var ordered = Ordered(Stack(look)).ToList();
        var keys = new List<(double, double)>(n);
        for (var k = 0; k < n; k++)
        {
            var theta = k * step;
            var memo = new Dictionary<(int, int), (double, LayerInstance?)>();
            var under = Walk(ordered, part, s, theta, asset.Ord, asset.Ply, memo, reach: true).T;
            keys.Add((theta, TEff(asset, part, s, theta, under)));
        }
        return keys;
    }

    // ---- the placement writer's rules (request AR/2 and AR/4; ARfix2) ---------------------------------------------------
    //
    // LookOutfit.LayerPlacementOf (LookRecipe.cs) writes a layered piece's Param from these, and only these, so the
    // writer is the contract AR2a's bench states (LayeredBench.Placement, tests/Game1.Visual.Tests/LayerBuilderTests.cs)
    // and LayerBuilderTests.WriterAgrees types the two equal. Each rule says why the builder needs it.

    /// <summary>
    /// THE ENVELOPE KEYS of one loft station (request AR/2, item 5; AR2a's T95 footprint row): the key at (s, theta_k) is
    /// <see cref="TEff"/>(asset, part, s, theta_k, U), U the LARGEST clearance under the asset (<see cref="TClear"/>: the
    /// stack and its proud face detail, request AR/3) over the closed window from the
    /// neighbouring station below (<paramref name="sBelow"/>) to the one above (<paramref name="sAbove"/>) and from
    /// theta_(k-1) to theta_(k+1): sampled every 0.01 of s (both ends and just inside them, a cover cell being half-open)
    /// and every quarter key step of theta. WHY: PieceBuilder lays the keys onto its sections and the mesher interpolates
    /// linearly between them, so a key that reads the stack only AT itself (<see cref="ThetaKeys"/>) lets the chord to its
    /// neighbour cut under a lower asset whose edge falls between the two (a robe sank 0.015 into a front-only plate's top
    /// edge between s 0.90 and 0.93). With both ends of every interval at least the window's largest t, the chord never dips
    /// under the stack; the price is a closed tent at most one key step or one station past an edge (C-5 allows a closed
    /// tent; sky is never made). Only the stack term is enveloped: the asset's own delta keys, relief, dome and shape are read
    /// at the key itself, so a gambeson's roll or a cuirass's V is never smeared. A round stack's envelope is its literal key.
    /// <paramref name="grid"/> caches the t under the asset per (s, theta) sample across one part's stations (neighbouring
    /// windows share their ends); it changes no value.
    /// </summary>
    public static IReadOnlyList<(double ThetaDeg, double T)> EnvelopeKeys(LayeredLook look, LayerInstance asset, string part, double s,
                                                                         double sBelow, double sAbove, GearLayersConfig cfg,
                                                                         Dictionary<(double S, double Theta), double>? grid = null)
    {
        ArgumentNullException.ThrowIfNull(look);
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(cfg);
        var step = cfg.Layering.Sector.ThetaStepDeg;
        if (!(step > 0) || 360 % step > 1e-9)
            throw new ArgumentException($"layering.sector.thetaStepDeg {step} does not divide a turn", nameof(cfg));
        grid ??= new Dictionary<(double, double), double>();
        var n = (int)Math.Round(360 / step);
        var blob = asset.Cover.Any(c => string.Equals(c.Part, part, StringComparison.Ordinal) && c.Blob);
        var sSamples = new SortedSet<double> { sBelow, s, sAbove };
        for (var v = sBelow; v < sAbove; v += 0.01) sSamples.Add(Math.Round(v, 6));
        // Just inside each end: a cover cell is half-open, so a lower asset ending exactly at a station is read there.
        foreach (var v in new[] { sBelow, s, sAbove })
        {
            sSamples.Add(v - 1e-6);
            sSamples.Add(v + 1e-6);
        }
        // A limb's s lives in [0, 1); a blob's band does not (its open ends reach past it), so only a limb's is clamped.
        var sList = sSamples.Where(v => v >= sBelow - 1e-6 && v <= sAbove + 1e-6)
                            .Select(v => blob ? v : Math.Clamp(v, 0, 1 - 1e-6)).Distinct().ToList();
        var ordered = Ordered(Stack(look)).ToList();
        double Under(double sv, double th)
        {
            if (!grid.TryGetValue((sv, th), out var u))
                grid[(sv, th)] = u = Walk(ordered, part, sv, th, asset.Ord, asset.Ply, new Dictionary<(int, int), (double, LayerInstance?)>(), reach: true).T;
            return u;
        }
        var keys = new List<(double, double)>(n);
        for (var k = 0; k < n; k++)
        {
            var theta = k * step;
            var u = 0.0;
            for (var q = -4; q <= 4; q++)
            {
                var th = Math.Round(((theta + q * step / 4) % 360 + 360) % 360, 6);
                foreach (var sv in sList) u = Math.Max(u, Under(sv, th));
            }
            keys.Add((theta, TEff(asset, part, s, theta, u)));
        }
        return keys;
    }

    /// <summary>
    /// THE HANGER'S LOWER EDGE of a hang (request AR/2, item 3; C-3): as (part, canonical s), the s where the panel's top
    /// tucks under its hanger: a band hanger's part and its lower end (s less half its width, its first cell's start), any
    /// other hanger's lowest finite coverage start; null when the hang names no hanger, or its hanger is not present in
    /// the look (a miss the composer has already said, DanglingHangers). The hanger is read from the PRESENT layers, as the
    /// assembly draws them. A <c>.X</c> hanger is the hang's OWN side (W4; the builder sides it so, LayerGeometry.Sided):
    /// a left shoulder hang hangs from the left cop, where reading the first of the pair would seat it on the right arm.
    /// </summary>
    public static (string Part, double S)? HangerEdge(LayeredLook look, LayerInstance hang)
    {
        ArgumentNullException.ThrowIfNull(look);
        ArgumentNullException.ThrowIfNull(hang);
        if (hang.Params["hanger"] is not JsonValue hv || !hv.TryGetValue<string>(out var hanger)) return null;
        var id = SidedFor(hanger.Split(':')[0], hang.AssetId);
        var host = look.Layers.FirstOrDefault(l => l.AssetId == id || GearLayers.BaseOf(l.AssetId) == id);
        if (host is null) return null;
        if (host.Kind == "band" && host.Cover.Count > 0) return (host.Cover[0].Part, host.Cover[0].S0);
        var c = host.Cover.Where(x => double.IsFinite(x.S0)).OrderBy(x => x.S0).FirstOrDefault();
        return c is null ? null : (c.Part, c.S0);
    }

    /// <summary>
    /// THE HINGE OFFSET of a hang's side (D72; the placement's <c>Hinges</c>, keyed by the written side, which the builder
    /// reads by the side's 0-180 mirror): the panel clears every bulge below its top ON ITS OWN HOST. Two terms, the larger
    /// wins:
    /// <list type="bullet">
    /// <item>the largest clearance under the hang (<see cref="TClear"/>) over the span its panel hangs across
    /// (<see cref="HingeHost"/>), every <c>layering.sector.spanStep</c>, without the flare's credit, so the panel may
    /// stand slightly further out than D72's exact rule, never inside. A hang from the TORSO (a belt's, a fauld's or a
    /// tabard's lower edge; or a hang with no resolvable hanger, which the builder hangs from the torso) falls over the
    /// hips onto the legs: the leg(s) the side faces (torso 0 front, 90 the right leg's outer face, 180 back, 270 the left
    /// leg's outer face; 0 and 180 face both legs) over canonical s 0-0.6, the shells and patches there (the cuisses,
    /// the chausses). A hang from any other loft part (a shoulder hang under its cop, request P1-1's sode) falls along
    /// THAT part from its hanger's edge to the part's end, at the side's own canonical angle, and reads no leg;</item>
    /// <item>(request AR/4, raised by AR2a-fix from its T3 and T4 pictures: the rigid tassets hung INSIDE the mail skirt)
    /// the outer reach of every LOWER hang's panel ON THE SAME HOST (a lower ord, or the same ord and a lower ply) with a
    /// side within 45 degrees of this one on the 0-180 key: that hang's own hinge offset at its side (this rule again, so
    /// a skirt under a tasset under a tabard chains), plus its standoff, its thickness (0.004 at least, the builder's
    /// floor; 0.008 when unwritten) and its hem's flare reach, length (0.2 when unwritten) times sin flare. The hem reach
    /// is an upper bound over the panel's height, so the upper hang clears the lower one at its hem as well as at its top;
    /// the price, a hinge a little further out than the lower panel's reach at the upper's own top, is closed by the
    /// upper's tent walls (C-3, AR2a-fix).</item>
    /// </list>
    /// WHY THE HOST (W4, PLAN review4 2.1; the PROPOSAL's RC4: "the hang hinge scans the leg from 0 to 0.6, whatever the
    /// hang spans, and adds every lower hang's reach"). Before W4 every hang read the legs, so a sode on the shoulder
    /// stood off its arm by the cuisses' stack and by the mail skirt's whole reach (0.05 and more), a plate floating a
    /// hand's width off the arm. A hang's panel touches only what it hangs over, and a lower hang beside it matters only
    /// where both hang over the same part. Every torso hang's numbers are unchanged (the same scan, the same lower hangs:
    /// all of them hang from the torso), so the mail skirt and the tassets keep AR/4's order. A lower hang's rows are read
    /// side-keyed (<see cref="SideKeyed"/>), as the builder reads them.
    /// </summary>
    public static double HingeOffset(LayeredLook look, LayerInstance hang, double sideDeg, GearLayersConfig cfg)
    {
        ArgumentNullException.ThrowIfNull(look);
        ArgumentNullException.ThrowIfNull(hang);
        ArgumentNullException.ThrowIfNull(cfg);
        var step = cfg.Layering.Sector.SpanStep;
        if (!(step > 0)) throw new ArgumentException($"layering.sector.spanStep {step} is not a positive step", nameof(cfg));
        var a = ((sideDeg % 360) + 360) % 360;
        var host = HingeHost(look, hang, cfg);
        var offset = 0.0;
        if (host is not { } own)
        {
            var legs = a < 1e-9 || Math.Abs(a - 180) < 1e-9 ? new[] { ("leg.R", a), ("leg.L", a) }
                     : a < 180 ? new[] { ("leg.R", a) } : new[] { ("leg.L", 360 - a) };
            foreach (var (leg, theta) in legs)
                for (var s = 0.0; s <= 0.6 + 1e-9; s += step)
                    offset = Math.Max(offset, TClear(look, leg, s, theta, hang.Ord, hang.Ply));
        }
        else
            // From the hanger's edge to the part's end (a limb's s lives in [0, 1), so its last sample sits just inside 1).
            for (var s = Math.Clamp(own.S, 0, 1); ; s += step)
            {
                var at = Math.Min(s, 1 - 1e-6);
                offset = Math.Max(offset, TClear(look, own.Part, at, a, hang.Ord, hang.Ply));
                if (at >= 1 - 1e-6) break;
            }
        var key = a > 180 ? 360 - a : a;
        foreach (var lower in look.Layers.Where(l => l.Kind == "hang" && l.PieceId != hang.PieceId && Below(l, hang.Ord, hang.Ply)
                                                     && HingeHost(look, l, cfg)?.Part == host?.Part))
            foreach (var node in lower.Params["sides"] as JsonArray ?? [])
            {
                if (Number(node) is not { } ls) continue;
                var la = ((ls % 360) + 360) % 360;
                var lkey = la > 180 ? 360 - la : la;
                if (Math.Abs(lkey - key) > 45) continue;
                var reach = HingeOffset(look, lower, ls, cfg)
                            + (SideKeyed(lower.Params["standoff"], lkey) ?? 0)
                            + Math.Max(SideKeyed(lower.Params["thick"], lkey) ?? 0.008, 0.004)
                            + (SideKeyed(lower.Params["length"], lkey) ?? 0.2)
                              * Math.Sin((SideKeyed(lower.Params["flare"], lkey) ?? 0) * Math.PI / 180);
                offset = Math.Max(offset, reach);
            }
        return offset;
    }

    /// <summary>
    /// THE HOST a hang's panel hangs over, for its hinge (<see cref="HingeOffset"/>): its hanger's lower edge
    /// (<see cref="HangerEdge"/>) when that edge lies on a loft part other than the torso (the panel then falls along that
    /// part from the edge: a shoulder hang down its arm); null when the edge lies on the torso, on a blob (a helm's rim:
    /// the builder hangs such a panel over the torso and legs) or cannot be found (no hanger, or none present: the builder
    /// hangs it from the torso), all of which fall over the hips onto the legs. Read from the look's layers and the region
    /// table only, so the writer and every reader of the hinge agree.
    /// </summary>
    internal static (string Part, double S)? HingeHost(LayeredLook look, LayerInstance hang, GearLayersConfig cfg)
    {
        if (HangerEdge(look, hang) is not { } edge || edge.Part == TorsoPart) return null;
        return LayerCoverage.HostKind(edge.Part, cfg) == false ? edge : null;
    }

    /// <summary>The trunk part a torso hang's hanger lies on (spec 3.8.1's canonical torso, s 0 at the hips).</summary>
    private const string TorsoPart = "torso";

    /// <summary>A hang row's value keyed by side angle, as the builder reads it (LayerBuilder's <c>FormBuilder.ByAngle</c>):
    /// a number is itself; an object of <c>"&lt;angle&gt;": value</c> keys is linear between its keys in ascending angle and
    /// held past its ends; anything else is null.</summary>
    public static double? SideKeyed(JsonNode? n, double angle)
    {
        if (Number(n) is { } v) return v;
        if (n is not JsonObject o) return null;
        var keys = o.Select(kv => (A: double.TryParse(kv.Key, NumberStyles.Float, CultureInfo.InvariantCulture, out var k) ? k : double.NaN, V: Number(kv.Value)))
                    .Where(k => double.IsFinite(k.A) && k.V is not null).Select(k => (k.A, V: k.V!.Value)).OrderBy(k => k.A).ToList();
        if (keys.Count == 0) return null;
        if (angle <= keys[0].A) return keys[0].V;
        for (var i = 1; i < keys.Count; i++)
            if (angle <= keys[i].A)
                return keys[i - 1].V + (keys[i].V - keys[i - 1].V) * (angle - keys[i - 1].A) / Math.Max(1e-9, keys[i].A - keys[i - 1].A);
        return keys[^1].V;
    }

    /// <summary>A finite double, as the builder reads a row's number (LayerBuilder's <c>Num</c>), or null.</summary>
    private static double? Number(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) && double.IsFinite(d) ? d : null;

    /// <summary>
    /// THE SEATS of a strap or a drape (spec 3.8.3; request AR/2, item 2's strap and drape), resolved to canonical (part, s,
    /// theta) exactly as LayerBuilder's strap reads them (<c>FormBuilder.Seats</c>; PlacementWriterTests pins the two
    /// equal): a strap's <c>seats</c>, a drape's <c>from</c> and <c>to</c>; an explicit <c>{part, s, theta}</c>; a SEAM seat
    /// <c>seam.side.X</c> as two points 12 degrees either side of that flank's seam at the flank's middle height; a landmark
    /// path's word (<see cref="LandmarkSeat"/>); else a coverage selector's first cell's middle. A <c>.X</c> name is the
    /// asset's own side. A seat that resolves to nothing is left out here: the builder says it (D21).
    /// </summary>
    public static IReadOnlyList<(string Part, double S, double Theta)> Seats(LayerInstance asset, GearLayersConfig cfg)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(cfg);
        var list = new List<(string, double, double)>();
        var nodes = asset.Params["seats"] as JsonArray;
        if (asset.Kind == "drape")
            nodes = new JsonArray(asset.Params["from"]?.DeepClone(), asset.Params["to"]?.DeepClone());
        foreach (var node in nodes ?? [])
        {
            if (node is JsonObject o && o["part"] is JsonValue pv && pv.TryGetValue<string>(out var p) && Number(o["s"]) is { } s)
            {
                list.Add((SidedFor(p, asset.AssetId), s, Number(o["theta"]) ?? 0));
                continue;
            }
            if (node is not JsonValue v || !v.TryGetValue<string>(out var word)) continue;
            word = SidedFor(word, asset.AssetId);
            if (word.StartsWith("seam.side.", StringComparison.Ordinal))
            {
                var right = word.EndsWith(".R", StringComparison.Ordinal);
                var th = right ? 90.0 : 270.0;
                var flank = cfg.Regions.TryGetValue(right ? "flank.R" : "flank.L", out var fr) ? (fr.Lo.Value + fr.Hi.Value) / 2 : 0.5;
                list.Add(("torso", flank, th - (right ? 12 : -12)));
                list.Add(("torso", flank, th + (right ? 12 : -12)));
                continue;
            }
            if (LandmarkSeat(word) is { } lm)
            {
                list.Add(lm);
                continue;
            }
            var sel = SelectorParser.ParseCover(word, out _);
            var cells = LayerCoverage.Compile([word], cfg, out var errors);
            if (sel is null || errors.Count > 0 || cells.Count == 0) continue;
            var c = cells[0];
            var sMid = double.IsFinite(c.S0) && double.IsFinite(c.S1) ? (c.S0 + c.S1) / 2 : 0;
            list.Add((c.Part, sMid, (c.Th0 + c.Th1) / 2));
        }
        return list;
    }

    /// <summary>The landmark paths a drape reads (spec 3.8.1) at the point a drape starts or ends on them: the NECKLINE's
    /// front, a SHOULDER-RIDGE's top, the CENTRE-BACK's and CENTRE-FRONT's middles; an EDGE of another asset
    /// (<c>trim.belt:edge.lower</c>) at the front of the hips. Null for any other word. The builder's table, word for
    /// word.</summary>
    private static (string, double, double)? LandmarkSeat(string word) => word switch
    {
        "NECKLINE" => ("torso", 0.96, 0),
        "SHOULDER-RIDGE.R" => ("torso", 0.95, 70),
        "SHOULDER-RIDGE.L" => ("torso", 0.95, 290),
        "CENTRE-BACK" => ("torso", 0.55, 180),
        "CENTRE-FRONT" => ("torso", 0.55, 0),
        _ when word.Contains(":edge.", StringComparison.Ordinal) => ("torso", 0.08, 0),
        _ => null,
    };

    /// <summary>A name's <c>.X</c> as the asset's own side (<c>.L</c> for a left asset, else <c>.R</c>), as the builder
    /// sides a seat (LayerGeometry.Sided).</summary>
    private static string SidedFor(string name, string assetId)
    {
        if (!name.Contains(".X", StringComparison.Ordinal)) return name;
        return name.Replace(".X", assetId.EndsWith(".L", StringComparison.Ordinal) ? ".L" : ".R", StringComparison.Ordinal);
    }

    /// <summary>
    /// The loft stations of a strap or a drape (request AR/2, item 2): one at every s the builder seats a point at on each
    /// part (each seat, and the five points it lays between two seats on one part, at sixths of the way), each keyed by
    /// <see cref="EnvelopeKeys"/> over its own s (the envelope in theta only), so <c>LayerThickness.Under</c> (the keys less
    /// the strap's own delta) is the stack under every point the strap lays: the cuirass's flank straps lie ON the cuirass,
    /// never buried at skin level inside the arming coat (what the builder did with no station, "else the bare body"), and
    /// a point between two theta keys never dips under a lower asset's edge there. In (part, s) order.
    /// </summary>
    public static IReadOnlyList<ThetaStation> SeatStations(LayeredLook look, LayerInstance asset, GearLayersConfig cfg)
    {
        ArgumentNullException.ThrowIfNull(look);
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(cfg);
        var seats = Seats(asset, cfg);
        var at = new SortedDictionary<string, SortedSet<double>>(StringComparer.Ordinal);
        void Add(string part, double s)
        {
            if (!at.TryGetValue(part, out var set)) at[part] = set = new SortedSet<double>();
            set.Add(Snap(s));
        }
        for (var i = 0; i < seats.Count; i++)
        {
            var (pa, sa, _) = seats[i];
            if (i > 0 && seats[i - 1].Part == pa)
                for (var q = 1; q < 6; q++) Add(pa, seats[i - 1].S + (sa - seats[i - 1].S) * (q / 6.0));
            Add(pa, sa);
        }
        var stations = new List<ThetaStation>();
        foreach (var (part, ss) in at)
        {
            var grid = new Dictionary<(double, double), double>();
            foreach (var s in ss) stations.Add(new ThetaStation(part, s, EnvelopeKeys(look, asset, part, s, s, s, cfg, grid)));
        }
        return stations;
    }

    // ---- the face reach (request AR/3; ARfix2) --------------------------------------------------------------------------

    /// <summary>
    /// The size keys of every module kind a row may bind OVER A FACE (the shared rivet, ridge, engrave and inlay; armor's
    /// quilting and segments), in the order DetailBuilder's emitters read them (<c>KindTraits.SizeKeys</c>: the first one
    /// present in the call's params or the worn block wins; <c>a*b</c> multiplies two, <c>pitch</c> standing for the run's
    /// pitch). WHY A COPY IN CORE: the placement writer is Core and must know how tall a lower asset's face detail stands,
    /// while the emitters' traits are engine code; PlacementWriterTests pins this table to
    /// <c>DetailBuilder.Emitters.TraitsOf</c> kind for kind and to every face-binding row of the shipped library, so a
    /// drift is a red case, never a robe back inside the flutes. (The traits' one home belongs in GearGrammar, a
    /// Foundation file: a request for the next FW.)
    /// </summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> FaceSizeKeys =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["rivet"] = ["R", "rOverPitch*pitch", "size"],
            ["ridge"] = ["height", "proud", "fluteHeight", "size"],
            ["engrave"] = ["line", "size"],
            ["inlay"] = ["wire", "size", "line"],
            ["a.quilt"] = ["ribHeight", "size"],
            ["a.segment"] = ["ridgeHeight", "size"],
        };

    /// <summary>
    /// THE FACE REACH of a composed asset (request AR/3; <see cref="LayerInstance.FaceReach"/>): the largest PROUD HEIGHT of
    /// the geometry its exposure-independent calls lay over its outer face (a call bound to <c>face.outer</c>, and every
    /// child of one, which binds the anchors its parent publishes on that face: a segment's seam rivets), at the asset's
    /// tier, 0 where none reaches. A call counts when its module is GEOMETRY at a people level (its ladder's lodH, lod0,
    /// lod1 or lod2 cell holds sil, relief, crease or byDepth; INK and a variant marked <c>ink</c> stand nothing up), and
    /// when it STANDS: relief drawn in its host's own body material (surface role <c>body</c>, spec 3.7.4) on a FLEXIBLE
    /// stratum (the stratum row's <c>flex</c>: cloth, padding, mail) gives under what lies on it, the way a gambeson's
    /// quilting flattens under a hauberk, so it reaches nothing; hardware (a <c>trim</c> role: rivet heads, studs, a helm's
    /// segment bands) stands on any host, and a rigid stratum's own relief (the plate's ridges and flutes) stands. WHY THIS
    /// READING: the spec's stack numbers are the flexible strata's (heavy's inner arc 0.026 "at every step", spec
    /// 3.8.15.1), and a hidden coat's quilting is never built, so counting it would add bulk nothing shows. Its
    /// height is its instance size read as the emitter reads it (<see cref="FaceSizeKeys"/>, the call's params over the
    /// module's worn block, a block range read at its first end unless the call clamps into it, a rivet's radius the
    /// pitch's <c>rOverPitch</c> at the tier's density, times the variant's <c>scale</c>), times the variant's
    /// <c>hOverR</c> where it states one (a rivet head's height over its radius: a number is a shape at every tier; a tier
    /// row, the point head's sharpness, is read at T1, because the emitter keeps a sharpened head at its T1 height and
    /// narrows its base, FW5's N20): the plate's ridges and flutes stand their whole height, a quilting rib its rib height,
    /// a gore ridge its ridge height, a stud its head. An upper bound by construction (a ridge's hump peaks at its height; a rib's top is exactly it). In canonical plan
    /// units, as every t of the algebra (the builder scales both by the race's gearScale alike). Edge-kit calls are never
    /// read (D177). A face call whose kind has no size law is one notice in <paramref name="notices"/> (D21) and reaches 0.
    /// </summary>
    public static double FaceReachOf(LayerInstance asset, GearDetailsConfig details, GearLayersConfig cfg, List<string>? notices = null)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(cfg);
        var yields = cfg.Strata.TryGetValue(asset.Stratum, out var stratum) && stratum.Flex;
        var reach = 0.0;
        foreach (var call in asset.Details) reach = Math.Max(reach, CallReach(call, asset, details, yields, notices, false));
        return reach;
    }

    private static double CallReach(DetailCall call, LayerInstance asset, GearDetailsConfig details, bool yields, List<string>? notices, bool onFace)
    {
        onFace = onFace || OnOuterFace(call.Selector);
        var reach = onFace ? ProudHeight(call, asset, details, yields, notices) : 0;
        foreach (var child in call.Children) reach = Math.Max(reach, CallReach(child, asset, details, yields, notices, onFace));
        return reach;
    }

    /// <summary>Whether a call's selector lays it over the asset's OUTER face: <c>face</c>, <c>face.outer</c> (with or
    /// without a window) or <c>face.*</c>.</summary>
    private static bool OnOuterFace(string selector)
    {
        var parts = selector.Split('.');
        if (parts[0] != GearGrammar.Word(GearGrammar.AnchorKind.Face)) return false;
        return parts.Length == 1 || parts[1].StartsWith("outer", StringComparison.Ordinal) || parts[1] == "*";
    }

    /// <summary>
    /// Whether a module row is GEOMETRY at a people level (its depth ladder's lodH, lod0, lod1 or lod2 cell holds sil,
    /// relief, crease or byDepth), the one test of whether a face detail can stand anything up (<see cref="FaceReachOf"/>).
    /// A module that is INK, or film or tint, at every people level stands nothing up and needs no size law in
    /// <see cref="FaceSizeKeys"/> (request P0-8-5, W4: the bow's lamination bands bind a face as INK and never reach). One
    /// home, so the reach and the test that every reaching kind has a size law read the same predicate.
    /// </summary>
    public static bool StandsAsGeometry(ModuleRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return new[] { row.Depth.LodH, row.Depth.Lod0, row.Depth.Lod1, row.Depth.Lod2 }
            .Any(cell => cell.Any(w => w == GearGrammar.DepthWords[(int)GearGrammar.Depth.Sil] || w == GearGrammar.DepthWords[(int)GearGrammar.Depth.Relief]
                                       || w == GearGrammar.DepthWords[(int)GearGrammar.Depth.Crease] || w == GearGrammar.DepthByDepth));
    }

    private static double ProudHeight(DetailCall call, LayerInstance asset, GearDetailsConfig details, bool yields, List<string>? notices)
    {
        // An unknown module or variant draws the marked module and says so where it is built (D21): it stands nothing up.
        if (!details.Modules.TryGetValue(call.Module, out var row) || !row.Variants.TryGetValue(call.Variant, out var variant)) return 0;
        if (variant["ink"] is JsonValue iv && iv.TryGetValue<bool>(out var inkOnly) && inkOnly) return 0;
        // Own-material relief on a flexible host gives under what lies on it (the doc above); the call's role, else its row's.
        var role = call.Params["role"] is JsonValue rv && rv.TryGetValue<string>(out var given) ? given : row.Role;
        if (yields && role == GearGrammar.SurfaceRoles[0]) return 0;
        if (!StandsAsGeometry(row)) return 0;
        if (!FaceSizeKeys.TryGetValue(call.Module, out var keys))
        {
            notices?.Add($"[layers] {asset.PieceId}: {call.Module}.{call.Variant} on its face is geometry with no size law in StrataPlacer.FaceSizeKeys (request AR/3); what lies above it does not clear it (D21)");
            return 0;
        }
        var tier = Math.Clamp(asset.Tier, GearGrammar.MinTier, GearGrammar.MaxTier);
        var block = row.Worn ?? new JsonObject();
        // The emitter's parameter view (DetailBuilder.ParamView): the call's value, clamped into a block range; a range with
        // no call value reads its first end; else the call's value, else the block's.
        double? P(string key)
        {
            var c = NumAt(call.Params[key], tier);
            if (block[key] is JsonArray range && range.Count == 2 && NumAt(range[0], tier) is { } lo && NumAt(range[1], tier) is { } hi)
                return c is { } v ? Math.Clamp(v, Math.Min(lo, hi), Math.Max(lo, hi)) : lo;
            return c ?? NumAt(block[key], tier);
        }
        // The run's pitch (DetailBuilder.PlaceRuns): pitch1 over the tier's density, none when the call counts its own n.
        var pitch = P("n") is { } n && Math.Round(n) > 0 ? 0.0 : P("pitch1") is { } p1 ? TierQuality.Pitch(p1, tier, details) : 0.0;
        var size = 0.0;
        foreach (var key in keys)
        {
            var star = key.IndexOf('*');
            if (star > 0)
            {
                double? Factor(string f) => f == "pitch" ? (pitch > 0 ? pitch : null)
                    : double.TryParse(f, NumberStyles.Float, CultureInfo.InvariantCulture, out var lit) ? lit : P(f);
                if (Factor(key[..star]) is { } x && Factor(key[(star + 1)..]) is { } y)
                {
                    size = x * y;
                    break;
                }
                continue;
            }
            if (P(key) is { } v)
            {
                size = v;
                break;
            }
        }
        if (variant["scale"] is JsonValue sv && sv.TryGetValue<double>(out var scale)) size *= scale;
        // A tier row is a SHAPE RATIO at a constant height (FW5, review-2 note N20; DetailBuilder.EmitRivet: H = R0 x
        // row[T1], R = H / row[t]): a T4 point head is narrower, never taller, so its reach is the T1 ratio's at every tier.
        // Reading row[t] here stood a robe up to twice the head's height over a T4 point, bulk no head shows (D190).
        var hOverR = variant["hOverR"] is JsonValue hv && hv.TryGetValue<string>(out var tierRow)
            ? TierQuality.Number(tierRow, GearGrammar.MinTier, details)
            : NumAt(variant["hOverR"], tier) ?? 1;
        return Math.Max(0, size * hOverR);
    }

    /// <summary>A detail parameter at a tier, as the emitters read one: a number, or a tier rung's entry (the highest tier key
    /// at or below the tier), else null.</summary>
    private static double? NumAt(JsonNode? n, int tier)
    {
        switch (n)
        {
            case JsonValue v when v.TryGetValue<double>(out var d): return d;
            case JsonValue v when v.TryGetValue<int>(out var i): return i;
            case JsonObject rung:
                JsonNode? best = null;
                var bestTier = 0;
                foreach (var (k, v) in rung)
                    if (int.TryParse(k, NumberStyles.None, CultureInfo.InvariantCulture, out var t) && t <= tier && t > bestTier)
                    {
                        best = v;
                        bestTier = t;
                    }
                return best is null ? null : NumAt(best, tier);
            default:
                return null;
        }
    }

    /// <summary>D85's principle generalised by region (spec 3.8.18.3): (winner, loser) by equipment slot, within one
    /// stratum. "Hems come from the chest": the chest over the leggings at the hips and thighs, the boots over the
    /// leggings on the shin and ankle, the helmet over the chest at the neck, the gauntlets over the chest on the elbow
    /// and forearm.</summary>
    private static readonly (string Winner, string Loser)[] SlotPrecedence =
    {
        ("chestplate", "leggings"), ("boots", "leggings"), ("helmet", "chestplate"), ("gauntlets", "chestplate"),
    };

    /// <summary>
    /// Spec 3.8.18.3: within one stratum, an overlap between two slots resolves by D85's principle generalised by region
    /// (chestplate over leggings at the hips and thighs; boots over leggings on the shin and ankle; helmet over chestplate
    /// at the neck; gauntlets over chestplate on the elbow and forearm): the loser is hidden when its coverage lies inside
    /// the winner's, else it stays under the winner, which grows over it as if one ply higher (C-1). A STEP of
    /// <see cref="GearLayers.Resolve"/>, which is its one caller; nothing else assembles a look. Across strata nothing
    /// changes: the outer stratum simply lies over the inner. The result is in (ord, ply, piece id) order and does not
    /// depend on the input's order (T26).
    /// </summary>
    public static IReadOnlyList<LayerInstance> ResolveSlots(IReadOnlyList<LayerInstance> look)
    {
        ArgumentNullException.ThrowIfNull(look);
        var list = Ordered(look).ToList();
        // Each round makes at most one change (a removal, or a winner raised one ply above its loser) and restarts, so
        // the result is the fixed point of a deterministic walk; the cap is a guard a finite look never reaches (each
        // change removes a layer or raises a ply that only overlaps can raise).
        for (var round = 0; round <= list.Count * list.Count + 1; round++)
        {
            var changed = false;
            for (var i = 0; i < list.Count && !changed; i++)
                for (var j = 0; j < list.Count && !changed; j++)
                {
                    var w = list[i];
                    var l = list[j];
                    if (i == j || w.Ord != l.Ord || w.Kind == GearLayers.PlaceholderKind || l.Kind == GearLayers.PlaceholderKind) continue;
                    if (!SlotPrecedence.Contains((w.EquipSlot, l.EquipSlot))) continue;
                    if (!CoverAlgebra.Overlaps(w.Cover, l.Cover)) continue;
                    if (CoverAlgebra.Inside(l.Cover, w.Cover, 0, 0))
                    {
                        list.RemoveAt(j);
                        changed = true;
                    }
                    else if (w.Ply <= l.Ply)
                    {
                        list[i] = w with { Ply = l.Ply + 1 };
                        changed = true;
                    }
                }
            if (!changed) break;
            list = Ordered(list).ToList();
        }
        return list;
    }

    /// <summary>
    /// D116: the piece ids hidden in a look: a piece whose coverage lies inside the union of coverage of the present
    /// strata and plies above it, that union GROWN by <c>layering.hideGrow</c> (0.010 in s, 3 degrees: a rivet row whose
    /// edge sits exactly on the tabard's hem is hidden, not left to poke out, T58); plus the semantic rules only
    /// (<c>hide</c>: headgear over hair and beard, the great helm over the beard and hood, <c>asset:over.cowl@up</c>
    /// hiding <c>asset:over.cowl@down</c> by each instance's <see cref="LayerInstance.State"/> and
    /// <see cref="LayerInstance.Group"/>). A STEP of <see cref="GearLayers.Resolve"/>.
    ///
    /// ORDER-FREE (T26): the derived test runs from the outermost layer down, each piece tested against the PRESENT
    /// (unhidden) layers above it, so the answer depends on the layers' values only; the semantic rules then run in rounds
    /// to a fixed point, a hidden hider hiding nothing (as KitCatalog.HiddenAmong does for revision 3). The rules' kit
    /// targets (hair, beard) are revision-3 kit pieces, which this function cannot see: LookOutfit's layered branch applies
    /// those through <see cref="SemanticKitTargets"/>, from the same rules.
    /// </summary>
    public static IReadOnlySet<string> Hidden(IReadOnlyList<LayerInstance> look, GearLayersConfig cfg) => HiddenWhy(look, cfg);

    /// <summary><see cref="Hidden"/> with its reasons kept: the ids, and among them the ones a semantic rule alone hid
    /// (<see cref="HiddenSet.RuleOnly"/>), which <see cref="Worn"/> leaves out of the worn set.</summary>
    internal static HiddenSet HiddenWhy(IReadOnlyList<LayerInstance> look, GearLayersConfig cfg)
    {
        ArgumentNullException.ThrowIfNull(look);
        ArgumentNullException.ThrowIfNull(cfg);
        var grow = cfg.Layering.HideGrow;
        var hidden = new HashSet<string>(StringComparer.Ordinal);
        var outerFirst = Ordered(look).Reverse().ToList();
        // Row W3: paint is never hidden by what covers it and never hides what it covers. A suit covered whole at one
        // step still shows in every gap a later level leaves (a masked armhole, a cut under two cells) and costs nothing
        // where it does not, and an inlay laid over a cuirass must never hide the cuirass it is painted on.
        foreach (var p in outerFirst)
        {
            if (p.Cover.Count == 0 || p.Kind == GearLayers.PlaceholderKind || IsPaint(p)) continue;
            var over = outerFirst.Where(l => Above(l, p) && !hidden.Contains(l.PieceId) && l.Kind != GearLayers.PlaceholderKind && !IsPaint(l))
                                 .SelectMany(l => l.Cover).ToList();
            if (over.Count > 0 && CoverAlgebra.Inside(p.Cover, over, grow.S, grow.ThetaDeg)) hidden.Add(p.PieceId);
        }
        var covered = new HashSet<string>(hidden, StringComparer.Ordinal);

        var rules = cfg.Hide.Where(r => r.InvalidReason is null).ToList();
        var ordered = Ordered(look).ToList();
        for (var round = 0; round <= ordered.Count; round++)
        {
            var next = new HashSet<string>(hidden, StringComparer.Ordinal);
            foreach (var rule in rules)
                foreach (var hider in ordered.Where(l => !hidden.Contains(l.PieceId) && Matches(rule.Hider, l)))
                    foreach (var target in rule.Hides)
                        foreach (var hit in ordered.Where(l => !ReferenceEquals(l, hider) && Matches(target, l)))
                            next.Add(hit.PieceId);
            if (next.SetEquals(hidden)) break;
            hidden = next;
        }
        var result = new HiddenSet(hidden);
        foreach (var id in hidden)
            if (!covered.Contains(id)) result.RuleOnly.Add(id);
        return result;
    }

    /// <summary>
    /// The semantic rules' targets that are revision-3 KIT selectors (<c>group:hair.top</c>, <c>group:beard</c>,
    /// <c>piece:...</c>) for the layered hiders present in <paramref name="look"/>: what LookOutfit hides among the kit
    /// pieces it still wears (hair, beard, the race's features). One reading of the same <c>hide</c> rows
    /// <see cref="Hidden"/> reads, so a hood worn up hides hair and a cowl worn down (group null) hides nothing.
    /// </summary>
    public static IReadOnlyList<string> SemanticKitTargets(LayeredLook look, GearLayersConfig cfg)
    {
        var targets = new List<string>();
        foreach (var rule in cfg.Hide.Where(r => r.InvalidReason is null))
            if (look.Layers.Any(l => Matches(rule.Hider, l)))
                foreach (var t in rule.Hides)
                    if (!targets.Contains(t)) targets.Add(t);
        return targets;
    }

    /// <summary>
    /// A hide selector against a layered instance: <c>asset:&lt;id&gt;[@&lt;state&gt;]</c> (a <c>.X</c> id names both
    /// sides; the state, when written, must be the instance's), <c>group:&lt;g&gt;</c> (the instance's state-resolved
    /// group: a cowl worn down has none, so it hides no hair), or <c>piece:&lt;id&gt;</c> (its piece id). Any other
    /// selector names no layered instance.
    /// </summary>
    internal static bool Matches(string selector, LayerInstance l)
    {
        if (selector.StartsWith("asset:", StringComparison.Ordinal))
        {
            var body = selector[6..];
            string? state = null;
            var at = body.IndexOf('@');
            if (at >= 0)
            {
                state = body[(at + 1)..];
                body = body[..at];
            }
            if (state is not null && !string.Equals(state, l.State, StringComparison.Ordinal)) return false;
            return string.Equals(body, l.AssetId, StringComparison.Ordinal)
                   || body.EndsWith(".X", StringComparison.Ordinal) && GearLayers.BaseOf(l.AssetId) == body;
        }
        if (selector.StartsWith("group:", StringComparison.Ordinal))
            return l.Group is not null && string.Equals(selector[6..], l.Group, StringComparison.Ordinal);
        if (selector.StartsWith("piece:", StringComparison.Ordinal))
            return string.Equals(selector[6..], l.PieceId, StringComparison.Ordinal);
        return false;
    }

    /// <summary>
    /// D177: the names of <paramref name="asset"/>'s published edges (<paramref name="edges"/>, from
    /// <c>AssetField.Traces</c> over its field) that are EXPOSED in <paramref name="look"/>: not <c>inner</c>, and not
    /// <c>covered</c>, i.e. at least one sample lies outside every upper stratum's and upper ply's coverage. Every returned
    /// name is one of <paramref name="edges"/>' names, in their order (RA fix 1: the Foundation's classifier is the one
    /// producer of edge names, and Core cannot see the geometry it reads). Read at assembly only (LookAssembler, AR2b),
    /// never written into a piece recipe.
    /// </summary>
    public static IReadOnlyList<string> ExposedEdges(LayerInstance asset, LayeredLook look, IReadOnlyList<EdgeTrace> edges)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(look);
        ArgumentNullException.ThrowIfNull(edges);
        // Coverage, not thickness: what is WORN above the asset (a covered layer included) covers its edge (Worn's summary).
        var over = Worn(look).Where(l => Above(l, asset) && l.Kind != GearLayers.PlaceholderKind).SelectMany(l => l.Cover).ToList();
        var exposed = new List<string>();
        foreach (var e in edges)
        {
            if (e.Class is "inner" or "covered" || e.Samples.Count == 0) continue;
            if (e.Samples.Any(p => !LayerCoverage.Contains(over, p.Part, p.S, p.ThetaDeg)) && !exposed.Contains(e.Name))
                exposed.Add(e.Name);
        }
        return exposed;
    }

    /// <summary>
    /// WHAT LIES BENEATH (RA fix 17; D175): the layer whose <see cref="TEff"/> is <see cref="TOut"/>'s argmax at the point
    /// (the same loop, so the two can never disagree), or null over bare skin. Read where a gap must SHOW the stratum
    /// beneath: the masked region paint at levels where a narrow cut is not made (the mail in the armhole read as colour
    /// at LOD1 and LOD2, the owner's "visible through gaps", at distance) and the sentence's <c>shows=</c> and
    /// <c>open</c> line. The gap swatch is resolved at ASSEMBLY from the look's region table, so a chest swap never moves
    /// a gauntlet piece key.
    /// </summary>
    public static LayerInstance? Beneath(LayeredLook look, string part, double s, double thetaDeg, int belowOrd, int belowPly)
    {
        ArgumentNullException.ThrowIfNull(look);
        return Under(Stack(look), part, s, thetaDeg, belowOrd, belowPly).Layer;
    }

    /// <summary>The ord one past the outermost stratum: "below" it is everything worn (the whole stack at a point).</summary>
    public const int AllStrata = 8;

    /// <summary>
    /// Row FX-3 (request FX-3-2, ruled in NOTES N-S2-59): the cell a cop at a POINT landmark on the foot covers, from the
    /// kind row <c>kinds.cop.point</c> of gear-layers.json: <c>phi</c> its arc round the foot blob (0 the toe) and
    /// <c>y</c> its height band on the blob, each end a number (plan units from the blob's centre) or the blob's own end
    /// word, <c>bottom</c> or <c>apex</c> (the region table's words). ONE reader for both homes (this composer, and
    /// LayerBuilder.PointCopCells for a cop the composer gave no cell), so the cell the builder cuts and the cell Core
    /// sees can never differ. A missing or malformed row is a notice naming it and NO cell (G4: never a silent default),
    /// so the cop then builds nothing and says so where it is built.
    /// </summary>
    public static CoverCell? PointCopCell(string foot, GearLayersConfig cfg, string where, List<string>? notices)
    {
        ArgumentNullException.ThrowIfNull(foot);
        ArgumentNullException.ThrowIfNull(cfg);
        static double? End(JsonNode? n)
            => n is JsonValue v && v.TryGetValue<string>(out var w) ? w switch { "bottom" => double.NegativeInfinity, "apex" => double.PositiveInfinity, _ => null }
             : LayeredComposer.Num(n);
        var row = cfg.Kinds.GetValueOrDefault("cop")?["point"] as JsonObject;
        if (row?["phi"] is JsonArray { Count: 2 } phi && LayeredComposer.Num(phi[0]) is { } a0 && LayeredComposer.Num(phi[1]) is { } a1 && a1 > a0 && a1 - a0 <= 360
            && row["y"] is JsonArray { Count: 2 } y && End(y[0]) is { } y0 && End(y[1]) is { } y1 && y1 > y0)
            return new CoverCell(foot, y0, y1, a0, a1, true);
        notices?.Add($"[layers] {where}: kinds.cop.point (a point cop's reach: phi [a0, a1], y [lo, hi]) is missing or malformed in " +
                     $"{GearLayersConfig.LayersFile}, so the cop at a toe covers no cell (G4)");
        return null;
    }
}

/// <summary>The implementing half of the layered composers (spec 4.8): <see cref="GearLayers.Compose"/>,
/// <see cref="GearLayers.Resolve"/> and <see cref="GearLayers.ComposeWorn"/> are declared, with their contracts, in
/// GearLayersCatalog.cs; AR1b fills their bodies here, in a file AR1b owns.</summary>
public static partial class GearLayers
{
    /// <summary>The kind of a MISS's stand-in instance (D21): an unknown archetype, or one worn at a weight it has no row
    /// for (RA fix 21). It covers nothing, takes no part in the algebra, and the look functions draw it as the slot's
    /// marked placeholder band, so a miss is magenta and named in a notice, never a silently skipped wear entry.</summary>
    public const string PlaceholderKind = "placeholder";

    /// <summary>The piece id of a layered instance: <c>&lt;slot&gt;.&lt;outfit&gt;.&lt;assetId&gt;</c>, side resolved
    /// (spec 4.8).</summary>
    public static string PieceIdOf(string slot, string outfit, string assetId) => $"{slot}.{outfit}.{assetId}";

    /// <summary>The archetype id of a side-resolved asset id: <c>cop.shoulder.R</c> is <c>cop.shoulder.X</c>; an unsided
    /// id is itself.</summary>
    public static string BaseOf(string assetId)
        => assetId.EndsWith(".R", StringComparison.Ordinal) || assetId.EndsWith(".L", StringComparison.Ordinal)
            ? assetId[..^1] + "X" : assetId;

    public static partial LayeredOutfit Compose(EquipmentItem item, string equipSlot, string outfit, int step, int variant,
                                                string material, string race, LookContext ctx, LayerStack.Input? stack)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(ctx);
        var catalog = ctx.Layers as GearLayersCatalog
                      ?? throw new InvalidOperationException("GearLayers.Compose needs ctx.Layers to be a loaded GearLayersCatalog " +
                                                             "(the look functions check it before choosing the layered path)");
        return LayeredComposer.Outfit(item, equipSlot, outfit, step, variant, material, race, catalog, ctx, stack);
    }

    public static partial LayeredLook Resolve(IEnumerable<LayeredOutfit> outfits, GearLayersConfig cfg, GearDetailsConfig? details)
    {
        ArgumentNullException.ThrowIfNull(outfits);
        ArgumentNullException.ThrowIfNull(cfg);
        // Slot order is the look functions' (GearLook.ArmorSlots), then the worn props and straps, so the Outfits list is
        // a function of the slots worn, never of the order a caller composed them in.
        var outs = outfits.OrderBy(o => SlotRank(o.Slot)).ThenBy(o => o.Slot, StringComparer.Ordinal)
                          .ThenBy(o => o.Outfit, StringComparer.Ordinal).ToList();
        // W7 (request AR3-7): with the detail library given, every outfit's pending bracket calls are retried here,
        // against every OTHER outfit's layers (never its own: that already failed in Outfit()). A call that binds
        // retracts its own D186 miss line from the outfit that named it and the retargeted outfit's layer carries the
        // detail instead. Left out (the default, every pre-existing caller), outs and its notices are untouched: this
        // whole block never runs and the result is exactly what it always was.
        if (details is not null && outs.Any(o => o.Pending.Count > 0))
            outs = RetryPendingBrackets(outs, cfg, details);
        var all = outs.SelectMany(o => o.Layers).ToList();
        var resolved = StrataPlacer.ResolveSlots(all);
        // HiddenWhy keeps which pieces a semantic rule alone hid (StrataPlacer.Worn leaves those out of the worn set; the
        // physical stack, StrataPlacer.Stack, holds no hidden piece at all); a slot loser added below is covered by its
        // winner, so it is never one of them.
        var hidden = StrataPlacer.HiddenWhy(resolved, cfg);
        // A loser that ResolveSlots removed (its coverage inside the winner's) is hidden too: Hidden names every piece the
        // resolution removed, so a reader asking "why is this piece gone" finds it there.
        foreach (var l in all)
            if (!resolved.Any(r => string.Equals(r.PieceId, l.PieceId, StringComparison.Ordinal))) hidden.Add(l.PieceId);
        var present = StrataPlacer.Ordered(resolved.Where(l => !hidden.Contains(l.PieceId))).ToList();
        return new LayeredLook(outs, present, hidden);
    }

    /// <summary>
    /// W7 (request AR3-7): each outfit's <see cref="LayeredOutfit.Pending"/> call, tried IN OUTFIT ORDER against
    /// every OTHER outfit's layers in the figure, each in its own current (possibly already-updated) state, so two
    /// pending calls are never both bound against a stale copy of the same target. The first other outfit whose
    /// layers the call binds on wins: a call binds once, never once per outfit it happens to match in. Binding there
    /// adds the detail to that layer and retracts the MISS line from the outfit that named the call; a call no other
    /// outfit binds is left exactly as <see cref="StrataPlacer.BindBracket"/> left it (its miss line stands).
    /// </summary>
    private static List<LayeredOutfit> RetryPendingBrackets(List<LayeredOutfit> outs, GearLayersConfig cfg, GearDetailsConfig details)
    {
        // Keyed by (slot, outfit), which is unique per spec 3.8.19.1 (ids are global, and GearLook never composes a
        // slot's outfit twice): one mutable slot per outfit, read and written by key, never by a stale reference.
        var byKey = outs.ToDictionary(KeyOf, o => o, StringComparer.Ordinal);
        var order = outs.Select(KeyOf).ToList();
        foreach (var ownerKey in order)
        {
            foreach (var p in byKey[ownerKey].Pending)
            {
                foreach (var otherKey in order)
                {
                    if (otherKey == ownerKey) continue;
                    var other = byKey[otherKey];
                    // Every matching instance in this outfit binds (the hanger's asset id matches both its .R and
                    // .L instances), exactly as the local Bind does within one outfit: a sided host is not half worn.
                    var bound = 0;
                    var updatedLayers = other.Layers.Select(l =>
                    {
                        if (l.Kind == GearLayers.PlaceholderKind || p.Call.Host is not { } h || !LayeredComposer.HostMatches(h, l, cfg, details)) return l;
                        if (p.Call.ResolveAt(p.Step, l.PieceId, p.Call.At.Length > 0 ? p.Call.At : "face.outer") is not { } resolvedCall) return l;
                        bound++;
                        return l with { Details = l.Details.Append(resolvedCall).ToList() };
                    }).ToList();
                    if (bound == 0) continue;
                    byKey[otherKey] = other with { Layers = updatedLayers };
                    byKey[ownerKey] = byKey[ownerKey] with { Notices = byKey[ownerKey].Notices.Where(n => n != p.MissLine).ToList() };
                    break;
                }
            }
        }
        return order.Select(k => byKey[k]).ToList();
    }

    private static string KeyOf(LayeredOutfit o) => o.Slot + "\u0000" + o.Outfit;

    private static int SlotRank(string slot)
    {
        var i = GearLook.ArmorSlots.ToList().IndexOf(slot);
        return i >= 0 ? i : GearLook.ArmorSlots.Count;
    }

    public static partial LayerInstance ComposeWorn(string archetypeId, string role, string material, int tier, string race,
                                                    JsonObject? placement, LookContext ctx)
    {
        ArgumentNullException.ThrowIfNull(archetypeId);
        ArgumentNullException.ThrowIfNull(ctx);
        if (role is not ("prop" or "holster"))
            throw new ArgumentException($"ComposeWorn's role is prop or holster, not '{role}'", nameof(role));
        var catalog = ctx.Layers as GearLayersCatalog
                      ?? throw new InvalidOperationException("GearLayers.ComposeWorn needs ctx.Layers to be a loaded GearLayersCatalog");
        return LayeredComposer.Worn(archetypeId, role, material, tier, race, placement, catalog, ctx);
    }
}

/// <summary>
/// THE COMPOSER'S BODY (spec 4.8, 3.8.9, 3.8.10, 3.8.16; D111, D123, D170, D171, D183): one outfit (or one worn prop) to
/// placed layer instances. Spec 4.8's order, step by step:
/// <list type="number">
/// <item>the outfit row (a family word of the slot in a gear-outfits file, else a race-only outfit in the people's fit
/// file) and its WEIGHT (RA fix 7);</item>
/// <item>its wear entries, steps 2..step applied cumulatively (remove, add, set), then the outfit idiom's bracket and
/// signature ASSET entries (sil3 from step 3, sig4 at step 4) of this slot, then the variant from its minStep (so a
/// variant may remove a bracket asset by its id, or a resolved bracket call by <c>sig4:&lt;module&gt;.&lt;variant&gt;@&lt;asset&gt;</c>);</item>
/// <item>each entry's archetype at the weight row (a weightless archetype is its one row; a missing row or archetype is
/// a MISS: one notice and the marked placeholder, RA fix 21), side resolved, its coverage compiled, its typed thickness
/// profile filled once (RA fix 4b);</item>
/// <item>the people's stratum rules (K3: forbid or substitute a stratum over some coverage; a substitute carries the
/// idiom it replaces, and a hang whose hanger was substituted re-seats on the fit's <c>reseat</c>);</item>
/// <item>each asset's idiom (D123: its own, else the OUTFIT's on the outermost stratum, else its stratum's map by
/// surface family or kind), its surface calls and its edge kit by class at the tier (kept apart, RA fix 2), its
/// archetype's children, the outfit idiom's sil3 and sig4 module calls bound to their hosts (a call that binds nothing
/// is a miss unless the people's <c>dress</c> names its stand-in, D186), and the item's tag rows (D125).</item>
/// </list>
/// Pure and order-free: equal inputs give equal layers in (ord, ply, piece id) order and equal notices.
///
/// WHAT IS NOT HERE, ON PURPOSE. The race's KEEP-OUTS (K2) name anatomy (a talon, a wing blade, a crest), which has no
/// canonical coverage: they are geometry, built once per asset by AssetField.KeepOuts (AR2a, RA fix 23), never guessed
/// here as coverage cuts. Exposure is the assembler's (D177). A hang's, strap's or drape's footprint is the builder's
/// geometry, so Core claims for it only the coverage its row or entry states.
/// </summary>
/// <summary>
/// A look's hidden piece ids WITH their reason (AR1b second pass): every id is hidden, and <see cref="RuleOnly"/> names
/// the ones a semantic <c>hide</c> rule alone hid, with nothing above covering them. The look record carries one as its
/// <c>Hidden</c> (it is a set of ids to every reader); only <see cref="StrataPlacer.Worn"/> reads the reason, to keep
/// covered layers in the worn set (their coverage) and leave rule-hidden ones out. Equality of looks is unchanged: a record compares
/// its sets by reference either way.
/// </summary>
internal sealed class HiddenSet : HashSet<string>
{
    public HiddenSet(IEnumerable<string> ids) : base(ids, StringComparer.Ordinal) { }

    /// <summary>The ids hidden by a semantic rule only (D116's coverage test did not hide them).</summary>
    public HashSet<string> RuleOnly { get; } = new(StringComparer.Ordinal);
}

internal static class LayeredComposer
{
    /// <summary>One wear entry being assembled: the asset it wears and its placement and override keys, mutable while the
    /// steps and the variant are applied, then read once.</summary>
    private sealed class Wear
    {
        public required string Asset;
        public required JsonObject Placement;
        public required JsonObject Overrides;
    }

    /// <summary>One instance before its idiom and details: everything the composer decides first.</summary>
    private sealed class Draft
    {
        public required string PieceId;
        public required string AssetId;
        public required Archetype? Arch;
        public required string Stratum;
        public required int Ord;
        public required int Ply;
        public required string Kind;
        public required IReadOnlyList<CoverCell> Cover;
        public required string Material;
        public required string Surface;
        public required string? OwnIdiom;
        public required JsonObject Params;
        public required string? State;
        public required string? Group;
        public required LayerProfile Profile;
        public required double Delta;
        public Draft? Replaces;
        public string Idiom = "";
        public readonly List<DetailCall> Details = new();
        public readonly List<DetailCall> EdgeKit = new();
        public bool IsPlaceholder => Kind == GearLayers.PlaceholderKind;
    }

    public static LayeredOutfit Outfit(EquipmentItem item, string slot, string outfitId, int step, int variant, string material,
                                       string race, GearLayersCatalog catalog, LookContext ctx, LayerStack.Input? stack = null)
    {
        var cfg = catalog.Config;
        var details = ctx.Details;
        var notices = new List<string>();
        step = Math.Clamp(step, GearGrammar.MinTier, GearGrammar.MaxTier);
        var fit = catalog.FitsOff ? null : cfg.Fit.GetValueOrDefault(race);
        var (row, weight) = FindOutfit(item, slot, outfitId, race, catalog, ctx, notices);
        if (row is null)
        {
            var miss = Placeholder(GearLayers.PieceIdOf(slot, outfitId, GearLook.PlaceholderId(slot)), "");
            return Finish(slot, outfitId, weight, step, -1, material, race, new List<LayerInstance> { Seal(miss) }, details, cfg, notices);
        }

        // 2. The wear list: step 1, then each later step up to this one (cumulative, as revision 3's steps are), then the
        // idiom's bracket and signature asset entries of this slot, then the variant.
        var wear = row.Wear.Select(Copy).ToList();
        for (var s = 2; s <= step; s++)
            if (row.Steps.TryGetValue(s, out var st)) Apply(wear, st.Add, st.Remove, st.Set, $"{row.SourceFile} {slot}.{outfitId} step {s}", notices);
        var idiomRow = details is not null && details.Idioms.TryGetValue(row.Idiom, out var ir) ? ir : null;
        if (details is not null && idiomRow is null)
            notices.Add($"[layers] {slot}.{outfitId}: its idiom '{row.Idiom}' is not in the detail library (gear-details.armor.json idioms); its bracket and signature draw nothing");
        if (idiomRow is not null)
            foreach (var (entry, _) in Bracket(idiomRow, step))
                if (entry.Asset is { } a && WearOf(a, slot) is { } w) wear.Add(w);
        var removedCalls = new List<string>();
        var v = variant >= 0 && variant < row.Variants.Count && row.Variants[variant].MinStep <= step ? row.Variants[variant] : null;
        if (v is not null)
        {
            Apply(wear, v.Add, v.Remove.Where(r => !r.Contains(':')).ToList(), v.Set,
                  $"{row.SourceFile} {slot}.{outfitId} variant {v.Id}", notices);
            removedCalls.AddRange(v.Remove.Where(r => r.Contains(':')));
        }

        // 3. The instances.
        var drafts = new List<Draft>();
        foreach (var w in wear)
            drafts.AddRange(Drafts(w.Asset, w.Placement, w.Overrides, weight, slot, outfitId, row.BaseMaterial, material, cfg,
                                   $"{slot}.{outfitId}", notices));

        // 4. K3: the people's stratum rules. The outermost stratum is read BEFORE the rules too: a substitute carries the
        // idiom its replaced asset wears as the outfit dresses it (the light coat, outermost on Planoman, is dressed by the
        // outfit's own idiom), and the rules may remove that asset and the stratum with it.
        var overOrd = cfg.Strata.TryGetValue("over", out var overRow) ? overRow.Ord : 5;
        if (fit is not null)
            Substitute(drafts, fit, weight, slot, outfitId, row.BaseMaterial, material, cfg, Outermost(drafts, overOrd), row.Idiom,
                       catalog, details, notices);

        // 5. Idioms, then every call. A substitute's idiom was carried in step 4 and is never re-derived here (its own
        // stratum, trim, would dress it as a belt).
        var outermost = Outermost(drafts, overOrd);
        foreach (var d in drafts.Where(d => d.Replaces is null)) d.Idiom = IdiomOf(d, outermost, row.Idiom, catalog, details, notices);
        // W7 (request AR3-7): a bracket or signature call that names a host and binds nothing in THIS outfit is not
        // yet a miss - its host may be worn by another slot (a cloak clasp on the collar a helmet publishes). It is
        // carried here and retried against the whole figure in GearLayers.Resolve, the one place that exists.
        var pending = new List<PendingBracket>();
        if (details is null)
            notices.Add($"[layers] {slot}.{outfitId}: the detail library did not load, so its assets carry no details");
        else
        {
            foreach (var d in drafts.Where(d => !d.IsPlaceholder))
                DressOwn(d, step, row.IdiomOverrides, cfg, details, notices);
            if (idiomRow is not null)
                pending = BindBracket(drafts, idiomRow, step, outermost, row.Idiom, removedCalls, fit, $"{slot}.{outfitId}", cfg, details, notices);
        }

        var instances = drafts.Select(Seal).ToList();
        if (details is not null)
        {
            // The item's rows are chosen ONCE per outfit (their own clashes said once, D21), then each layer takes the one
            // row whose host it is; a second row reaching a layer already claimed is said per layer.
            var tagRows = TagDetails.RowsOf(item, details, notices);
            for (var i = 0; i < instances.Count; i++)
                if (instances[i].Kind != GearLayers.PlaceholderKind)
                    instances[i] = Tagged(item.ItemId, tagRows, instances[i] with { Tier = step }, cfg, details, notices);
        }
        // The layer stack (W7, VS3a): the item's facts folded into the placed instances' purposes, once per outfit,
        // after every layer is sealed. Its values reach a piece only through its own archetype's ladder (the cut-line
        // rung); every placeholder is left out (it draws no family) and every outfit with no stack input is byte-equal
        // to the composer without it (inert first).
        var stackOut = LayerStack.Resolve($"{slot}.{outfitId}",
            instances.Where(i => i.Kind != GearLayers.PlaceholderKind)
                     .Select(i => (i.PieceId, GearLayers.BaseOf(i.AssetId))).ToList(), stack, cfg);
        notices.AddRange(stackOut.Notices);
        if (stackOut.ByPiece.Count > 0)
            instances = instances.Select(i => stackOut.ByPiece.TryGetValue(i.PieceId, out var vals) ? i with { StackValues = vals } : i).ToList();
        DanglingHangers(instances, $"{slot}.{outfitId}", notices);
        return Finish(slot, outfitId, weight, step, v is null ? -1 : variant, material, race, instances, details, cfg, notices, pending);
    }

    /// <summary>The outermost stratum's ord among the drafts at or below <c>over</c> (trim and worn are dressed by their
    /// own maps, never by the outfit's idiom), or -1 when none is worn.</summary>
    private static int Outermost(List<Draft> drafts, int overOrd)
        => drafts.Where(d => !d.IsPlaceholder && d.Kind != GearGrammar.PaintKind && d.Ord <= overOrd).Select(d => d.Ord).DefaultIfEmpty(-1).Max();

    /// <summary>
    /// C-3 and D113 (c): every hanging asset NAMES its hanger, and the hanger is worn. A <c>hang</c> with no hanger, or a
    /// <c>hang</c> or <c>lames</c> whose hanger's asset (the part before ':', either side of a <c>.X</c> id) is not among
    /// <paramref name="layers"/>, would hang from nothing; each is one notice (a miss of the data, D21), never silence:
    /// a variant's <c>remove</c>, a substitute rule without a <c>reseat</c>, or an outfit that forgot its belt all land
    /// here. A placeholder (a missed hanger) is not worn: its own miss is said where it was made, and the piece hanging
    /// from it is said here. The ONE check, run by the outfit composer and by the worn-prop outfit (the tabard's flaps hang
    /// from the tabard's hem).
    /// </summary>
    internal static void DanglingHangers(IReadOnlyList<LayerInstance> layers, string where, List<string> notices)
    {
        foreach (var l in layers)
        {
            if (l.Kind is not ("hang" or "lames")) continue;
            var hanger = Str(l.Params["hanger"]);
            if (hanger is null)
            {
                if (l.Kind == "hang") notices.Add($"[layers] {l.PieceId}: a hang names no hanger in {where}; it hangs from nothing (C-3: a miss)");
                continue;
            }
            var c = hanger.IndexOf(':');
            if (c <= 0)
            {
                notices.Add($"[layers] {l.PieceId}: hanger '{hanger}' is not an edge reference '<assetId>:<selector>' (C-3: a miss)");
                continue;
            }
            var asset = hanger[..c];
            if (!layers.Any(h => h.Kind != GearLayers.PlaceholderKind && !ReferenceEquals(h, l)
                                 && (h.AssetId == asset || GearLayers.BaseOf(h.AssetId) == asset)))
                notices.Add($"[layers] {l.PieceId}: hanger '{hanger}' is not worn in {where}; it hangs from nothing (C-3, D113: a miss)");
        }
    }

    public static LayerInstance Worn(string archetypeId, string role, string material, int tier, string race, JsonObject? placement,
                                     GearLayersCatalog catalog, LookContext ctx)
    {
        var cfg = catalog.Config;
        var details = ctx.Details;
        var notices = new List<string>();
        tier = Math.Clamp(tier, GearGrammar.MinTier, GearGrammar.MaxTier);
        var pieceId = $"worn.{role}.{archetypeId}";
        // A worn prop or strap is one instance with no weight: a sided archetype (two instances) or one with weight rows is
        // a miss here, never read at a guessed side or weight.
        // One side of a sided archetype (a tabard's right flap) is one instance; the .X id itself would be two.
        var known = cfg.Assets.TryGetValue(archetypeId, out var arch)
                    || cfg.Assets.TryGetValue(GearLayers.BaseOf(archetypeId), out arch) && GearLayers.BaseOf(archetypeId) != archetypeId;
        if (!known || archetypeId.EndsWith(".X", StringComparison.Ordinal) || arch!.ByWeight.Count > 0)
            return Measured(Seal(Placeholder(pieceId, archetypeId), "", tier, "worn"), details, cfg, notices);
        var drafts = Drafts(archetypeId, placement ?? new JsonObject(), new JsonObject(), "", "worn", "", "item", material, cfg,
                            pieceId, notices, pieceIdOverride: pieceId);
        var d = drafts[0];
        if (!d.IsPlaceholder)
        {
            d.Idiom = IdiomOf(d, -1, "", catalog, details, notices);
            if (details is not null) DressOwn(d, tier, new Dictionary<string, IReadOnlyDictionary<int, string>>(), cfg, details, notices);
        }
        return Measured(Seal(d, "", tier, "worn"), details, cfg, notices);
    }

    // ---- 1. the outfit and its weight (RA fix 7) -------------------------------------------------------------------

    private static (OutfitRow? Row, string Weight) FindOutfit(EquipmentItem item, string slot, string outfitId, string race,
                                                             GearLayersCatalog catalog, LookContext ctx, List<string> notices)
    {
        var cfg = catalog.Config;
        var familyWeight = FamilyWeight(slot, outfitId, ctx);
        if (familyWeight is not null)
        {
            if (cfg.Outfits.TryGetValue(slot, out var bySlot) && bySlot.TryGetValue(outfitId, out var shared)) return (shared, familyWeight);
            notices.Add($"[layers] {slot}.{outfitId}: no gear-outfits file outfits this family; drawn as the placeholder");
            return (null, familyWeight);
        }
        // A race-only outfit: looked up in the people's own file only, at the weight of the ITEM's own family.
        var weight = ItemWeight(item, slot, ctx) ?? "";
        if (!catalog.FitsOff && cfg.Fit.TryGetValue(race, out var fit) && fit.Outfits.TryGetValue(slot, out var mine)
            && mine.TryGetValue(outfitId, out var own))
            return (own, weight);
        notices.Add($"[layers] {slot}.{outfitId}: no outfit of that id for race '{race}'{(catalog.FitsOff ? " (fits off)" : "")}; drawn as the placeholder");
        return (null, weight);
    }

    /// <summary>The <c>familyFor</c> weight whose list holds <paramref name="family"/> in <paramref name="slot"/>, or null
    /// when it is no family word of the slot.</summary>
    internal static string? FamilyWeight(string slot, string family, LookContext ctx)
        => ctx.Gear.FamilyFor.TryGetValue(slot, out var byWeight)
            ? byWeight.Where(kv => kv.Value.Contains(family)).Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal).FirstOrDefault()
            : null;

    /// <summary>The weight the item is (GearLook.For's step 1, before any map): a preview's family's weight, else its
    /// armor-weight tag, else its subtype's default; null when none names one.</summary>
    internal static string? ItemWeight(EquipmentItem item, string slot, LookContext ctx)
    {
        if (GearLook.TryPreview(item.ItemId, out _, out var family, out _, out _)) return FamilyWeight(slot, family, ctx);
        var tagged = item.Tags.FirstOrDefault(t => ctx.Gear.WeightTags.Contains(t));
        if (tagged is not null) return tagged;
        return ctx.Gear.SubtypeWeight.TryGetValue(item.Subtype, out var byDefault) ? byDefault : null;
    }

    // ---- 2. the wear list ----------------------------------------------------------------------------------------

    private static Wear Copy(WearEntry e) => new()
    {
        Asset = e.Asset,
        Placement = (JsonObject)e.Placement.DeepClone(),
        Overrides = (JsonObject)e.Overrides.DeepClone(),
    };

    /// <summary>A step's or variant's remove (by asset id as written), add and set (keys laid over the worn entry:
    /// <c>coverAdd</c> appends, a placement key replaces, a geometry key is an override). A remove or set naming an asset
    /// the outfit does not wear is one notice: the data meant something that did not happen.</summary>
    private static void Apply(List<Wear> wear, IReadOnlyList<WearEntry> add, IReadOnlyList<string> remove,
                              IReadOnlyDictionary<string, JsonObject> set, string where, List<string> notices)
    {
        foreach (var r in remove)
            if (wear.RemoveAll(w => w.Asset == r) == 0)
                notices.Add($"[layers] {where}: remove '{r}' names no worn asset");
        wear.AddRange(add.Select(Copy));
        foreach (var (asset, keys) in set.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            var target = wear.FirstOrDefault(w => w.Asset == asset);
            if (target is null)
            {
                notices.Add($"[layers] {where}: set '{asset}' names no worn asset");
                continue;
            }
            foreach (var (key, value) in keys)
            {
                if (key == "coverAdd")
                {
                    var list = target.Placement["coverAdd"] is JsonArray had ? (JsonArray)had.DeepClone() : new JsonArray();
                    foreach (var sel in value as JsonArray ?? new JsonArray()) list.Add(sel?.DeepClone());
                    target.Placement["coverAdd"] = list;
                }
                else if (GearLayersConfig.GeometryKeys.Contains(key)) target.Overrides[key] = value?.DeepClone();
                else target.Placement[key] = value?.DeepClone();
            }
        }
    }

    /// <summary>The idiom's bracket (sil3, from step 3) and signature (sig4, at step 4) entries with their phase word.</summary>
    private static IEnumerable<(IdiomEntry Entry, string Phase)> Bracket(IdiomRow idiom, int step)
    {
        if (step >= 3) foreach (var e in idiom.Sil3) yield return (e, "sil3");
        if (step >= 4) foreach (var e in idiom.Sig4) yield return (e, "sig4");
    }

    /// <summary>An idiom asset entry <c>{ "asset", "slot", ...placement }</c> as a wear entry of <paramref name="slot"/>,
    /// or null when it is qualified for another slot (the fallen hood is the chest's, the gugel the helmet's).</summary>
    private static Wear? WearOf(JsonObject entry, string slot)
    {
        if (Str(entry["asset"]) is not { } asset) return null;
        if (Str(entry["slot"]) is { } only && only != slot) return null;
        var placement = new JsonObject();
        var overrides = new JsonObject();
        foreach (var (k, value) in entry)
        {
            if (k is "asset" or "slot" || SelectorParser.IsProse(k)) continue;
            if (GearLayersConfig.GeometryKeys.Contains(k)) overrides[k] = value?.DeepClone();
            else placement[k] = value?.DeepClone();
        }
        return new Wear { Asset = asset, Placement = placement, Overrides = overrides };
    }

    // ---- 3. instances --------------------------------------------------------------------------------------------

    private static Draft Placeholder(string pieceId, string assetId) => new()
    {
        PieceId = pieceId, AssetId = assetId, Arch = null, Stratum = "body", Ord = 0, Ply = 0, Kind = GearLayers.PlaceholderKind,
        Cover = Array.Empty<CoverCell>(), Material = "unknown", Surface = "body", OwnIdiom = null, Params = new JsonObject(),
        State = null, Group = null, Delta = 0,
        Profile = new LayerProfile(0, new Dictionary<string, IReadOnlyList<(double S, double Delta)>>(StringComparer.Ordinal),
                                   new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<(double S, double Dt)>>>(StringComparer.Ordinal),
                                   Array.Empty<(double, double)>(), 0, null, null, null),
    };

    /// <summary>
    /// One wear entry's instances: its archetype (an id as written, a <c>.X</c> archetype giving <c>.R</c> and <c>.L</c>,
    /// a <c>.R</c> or <c>.L</c> id one side of it), its row at the weight, the entry's placement keys and overrides laid
    /// over it, its coverage, material, state, group and profile. A miss (no archetype, no row at the weight, a stratum
    /// the config left out) is one notice and ONE placeholder per wear entry.
    /// </summary>
    private static List<Draft> Drafts(string asset, JsonObject placement, JsonObject overrides, string weight, string slot,
                                      string outfitId, string baseMaterial, string itemMaterial, GearLayersConfig cfg,
                                      string where, List<string> notices, string? pieceIdOverride = null)
    {
        Archetype? arch;
        string?[] sides;
        var missId = pieceIdOverride ?? GearLayers.PieceIdOf(slot, outfitId, asset);
        if (cfg.Assets.TryGetValue(asset, out arch))
            sides = asset.EndsWith(".X", StringComparison.Ordinal) ? new string?[] { "R", "L" } : new string?[] { null };
        else if (GearLayers.BaseOf(asset) != asset && cfg.Assets.TryGetValue(GearLayers.BaseOf(asset), out arch))
            sides = new string?[] { asset[^1..] };
        else
        {
            notices.Add($"[layers] {where}: wears '{asset}', which gear-layers.json does not define; drawn as the placeholder");
            return new List<Draft> { Placeholder(missId, asset) };
        }
        // The weight row (D171): a weightless archetype is its one row (there is no weight to ask for, and AtWeight's
        // overlay of no row over the geometry is the geometry); one with weight rows is read at the outfit's weight through
        // the one overlay (Archetype.AtWeight), and none for that weight is the spec table's em dash: a miss.
        var row = arch.ByWeight.Count == 0 ? (JsonObject)arch.Geometry.DeepClone() : arch.AtWeight(weight);
        if (row is null)
        {
            notices.Add($"[layers] {where}: wears '{asset}' at weight '{weight}', for which it has no row; drawn as the placeholder");
            return new List<Draft> { Placeholder(missId, asset) };
        }
        if (!cfg.Strata.TryGetValue(arch.Stratum, out var stratum) || double.IsNaN(stratum.Delta))
        {
            notices.Add($"[layers] {where}: '{asset}''s stratum '{arch.Stratum}' is not a valid stratum of gear-layers.json; drawn as the placeholder");
            return new List<Draft> { Placeholder(missId, asset) };
        }

        // The geometry the asset is built with: its row, then the entry's placement keys, then its overrides (D171: one
        // overlay order, so an override always wins and is always listed, under the silent prose key _overrides).
        var g = (JsonObject)row.DeepClone();
        var coverSel = Selectors(g["cover"]);
        var coverByState = g["cover"] as JsonObject;
        var coverAdd = Selectors(g["coverAdd"]);
        g.Remove("cover");
        g.Remove("coverAdd");
        foreach (var (k, value) in placement)
        {
            if (k == "cover") { coverSel = Selectors(value); coverByState = null; }
            else if (k == "coverAdd") coverAdd.AddRange(Selectors(value));
            else g[k] = value?.DeepClone();
        }
        foreach (var (k, value) in overrides) g[k] = value?.DeepClone();
        if (overrides.Count > 0)
        {
            var listed = new JsonArray();
            foreach (var k in overrides.Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal)) listed.Add(k);
            g["_overrides"] = listed;
        }

        var state = StateOf(arch, g);
        var group = g["group"] switch
        {
            JsonValue gv when gv.TryGetValue<string>(out var word) => word,
            JsonObject byS when state is not null => Str(byS[state]),
            _ => null,
        };
        var ply = Num(placement["ply"]) is { } p ? (int)p : arch.Ply;
        var material = MaterialOf(g, baseMaterial, itemMaterial);
        var surface = Str(g["surface"]) ?? "body";
        var ownIdiom = arch.Idiom ?? Str(g["idiom"]);

        var drafts = new List<Draft>();
        foreach (var side in sides)
        {
            var assetId = side is null ? arch.Id : arch.Id[..^1] + side;
            IReadOnlyList<string> selectors = coverByState is not null && state is not null ? Selectors(coverByState[state])
                : coverSel.Count > 0 ? coverSel
                : arch.CoverByState.Count > 0 && state is not null && arch.CoverByState.TryGetValue(state, out var sc) ? sc
                : arch.Cover;
            var cover = CoverOf(arch.Kind, g, selectors.Concat(coverAdd).ToList(), side, cfg, $"{where} {assetId}", notices);
            var delta = Num(g["delta"]) ?? stratum.Delta;
            drafts.Add(new Draft
            {
                PieceId = pieceIdOverride ?? GearLayers.PieceIdOf(slot, outfitId, assetId), AssetId = assetId, Arch = arch,
                Stratum = arch.Stratum, Ord = stratum.Ord, Ply = ply, Kind = arch.Kind, Cover = cover, Material = material,
                Surface = surface, OwnIdiom = ownIdiom, Params = side is null ? (JsonObject)g.DeepClone() : SideParams(g, side),
                State = state, Group = group, Profile = ProfileOf(arch.Kind, g, side, delta, stratum.Delta), Delta = delta,
            });
        }
        return drafts;
    }

    /// <summary>A cowl's state: the entry's, else its row's, else <c>up</c> (spec 3.8.19.2's default) for an archetype
    /// whose coverage or group is keyed by state; null for every asset that has no state.</summary>
    private static string? StateOf(Archetype arch, JsonObject g)
    {
        var keyed = arch.CoverByState.Count > 0 || g["group"] is JsonObject || g.ContainsKey("state");
        if (!keyed) return null;
        return Str(g["state"]) is { } s && GearLayersConfig.States.Contains(s) ? s : "up";
    }

    /// <summary>The material rule (D18): <c>family</c> (the default) is the outfit's base material, <c>item</c> the
    /// item's own, anything else a palette key as written; a base material of <c>item</c> is the item's.</summary>
    private static string MaterialOf(JsonObject g, string baseMaterial, string itemMaterial)
    {
        // A row tinted by the faction ("tint": "faction", the tabard) takes its wearer's swatch (the faction's tabard
        // colour, which the caller passes as the item's material): rev 3's tabard surface, kept.
        if (Str(g["tint"]) == "faction") return itemMaterial;
        var rule = Str(g["material"]) ?? "family";
        return rule switch
        {
            "family" => baseMaterial == "item" ? itemMaterial : baseMaterial,
            "item" => itemMaterial,
            _ => rule,
        };
    }

    /// <summary>
    /// An instance's coverage by its kind (spec 3.8.3): a shell, patch or head shell its selectors; a cop its selectors,
    /// else its region (a POINT, a toe, covers no cell: its dome is centred there); lames their span
    /// <c>[part, s0, s1, th0, th1]</c> (a blob part's y band); a band its <c>part</c> at <c>s</c>, <c>w</c> wide, all
    /// round; a hang, strap or drape only what its row or entry states.
    /// </summary>
    private static IReadOnlyList<CoverCell> CoverOf(string kind, JsonObject g, List<string> selectors, string? side, GearLayersConfig cfg,
                                                    string where, List<string> notices)
    {
        var sel = selectors;
        var cells = new List<CoverCell>();
        if (kind == "cop" && sel.Count == 0 && Str(g["region"]) is { } region
            && (cfg.Regions.ContainsKey(Sided(region, side ?? "R")) || cfg.Regions.ContainsKey(region)))
            sel = new List<string> { region };
        if (kind == "lames" && g["span"] is JsonArray span && span.Count == 5 && Str(span[0]) is { } spanPart
            && Num(span[1]) is { } s0 && Num(span[2]) is { } s1 && Num(span[3]) is { } a0 && Num(span[4]) is { } a1)
            foreach (var part in SideKeys(spanPart, side))
            {
                var (t0, t1) = a1 - a0 >= 360 - CoverAlgebra.Eps ? CoverAlgebra.FullArc : (a0, a1);
                cells.Add(new CoverCell(part, s0, s1, t0, t1, LayerCoverage.HostKind(part, cfg) ?? false));
            }
        if (kind == "band" && Str(g["part"]) is { } bandPart && Num(g["s"]) is { } bs)
        {
            var w = Num(g["w"]) ?? 0;
            foreach (var part in SideKeys(bandPart, side))
                cells.Add(new CoverCell(part, Math.Max(0, bs - w / 2), Math.Min(1, bs + w / 2), 0, 360, false));
        }
        if (sel.Count > 0)
        {
            var compiled = LayerCoverage.Compile(sel, cfg, side, out var errors);
            foreach (var e in errors) notices.Add($"[layers] {where}: coverage {e}");
            foreach (var c in compiled) if (!cells.Contains(c)) cells.Add(c);
        }
        // Request AR/2, item 4 (ARfix2): a cop at a POINT landmark on the foot (TOE.X, TOE.X.k: the toe cap) covers the
        // front quarter of its foot blob below the blob's middle (phi -60..60, the cap's reach), the very cells the builder
        // cuts it to (LayerBuilder.PointCopCells, its one home until now; PlacementWriterTests pins the two equal). Before,
        // the composer compiled NO cell for a point, so nothing in Core could see the cap: no station (the writer left it
        // over bare skin, inside the sabaton), no visibility, no exposure. Its dome stays centred by its region word.
        // Row FX-3 (audit S1-031, request FX-3-2): the cap's REACH is a row, kinds.cop.point (PointCopCell), read here and by
        // LayerBuilder.PointCopCells alike. It was the code's own "below the middle", which put a pale crescent along the
        // sole line under the leather dome: a sole with bare toes above it, every boot an open sandal.
        if (kind == "cop" && cells.Count == 0 && sel.Count == 0 && PointCopFoot(Str(g["region"]), side) is { } foot
            && StrataPlacer.PointCopCell(foot, cfg, where, notices) is { } cap)
            cells.Add(cap);
        return cells;
    }


    /// <summary>The foot blob a cop at a TOE landmark stands on (<c>TOE.R</c> its own side; <c>TOE.X</c>, <c>TOE.X.k</c> the
    /// instance's side, right on an unsided asset), or null for any other region word.</summary>
    private static string? PointCopFoot(string? region, string? side)
    {
        if (region is null || !region.StartsWith("TOE.", StringComparison.Ordinal)) return null;
        var written = region.Length > 4 ? region[4] : 'X';
        return $"foot.{(written is 'R' or 'L' ? written.ToString() : side ?? "R")}";
    }

    /// <summary>The typed thickness profile (RA fix 4b), its part keys side resolved: a <c>.X</c> key is the instance's
    /// own side, or both sides on an unsided asset (the gambeson's two sleeves).</summary>
    private static LayerProfile ProfileOf(string kind, JsonObject g, string? side, double delta, double stratumDelta)
    {
        var deltaKeys = new Dictionary<string, IReadOnlyList<(double S, double Delta)>>(StringComparer.Ordinal);
        if (g["deltaKeys"] is JsonObject dk)
            foreach (var (key, value) in dk.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                foreach (var part in SideKeys(key, side))
                    deltaKeys[part] = Keys(value);
        var relief = new Dictionary<string, IReadOnlyDictionary<string, IReadOnlyList<(double S, double Dt)>>>(StringComparer.Ordinal);
        if (g["relief"] is JsonObject rl)
            foreach (var (key, value) in rl.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                if (value is JsonObject named)
                    foreach (var part in SideKeys(key, side))
                    {
                        var byName = new Dictionary<string, IReadOnlyList<(double S, double Dt)>>(StringComparer.Ordinal);
                        foreach (var (name, keys) in named.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                            byName[name] = Keys(keys);
                        relief[part] = byName;
                    }
        var shape = Keys(g["shape"]);
        var crown = Num(g["crown"]) ?? 0;
        string? crownAt = g["crownAt"] switch
        {
            JsonValue cv when cv.TryGetValue<string>(out var word) => Resolved(word, side),
            JsonObject co when Str(co["part"]) is { } cp && Num(co["s"]) is { } cs && Num(co["theta"]) is { } ct
                => $"{Resolved(cp, side)}:{LookOutfit.PL(cs)}@{LookOutfit.PL(ct)}",
            _ => kind == "cop" && Str(g["region"]) is { } region ? Resolved(region, side) : null,
        };
        double? bandD = kind == "band" ? Num(g["d"]) ?? stratumDelta : null;
        var size = g["size"] switch
        {
            JsonValue sv when sv.TryGetValue<string>(out var text) => ParseSize(text),
            JsonArray sa when sa.Count == 3 && Num(sa[0]) is { } x && Num(sa[1]) is { } y && Num(sa[2]) is { } z => (0.0, x, y, z),
            _ => null,
        };
        return new LayerProfile(delta, deltaKeys, relief, shape, crown, crownAt, bandD, size);
    }

    /// <summary><c>R+(dx,dy,dz)</c>, the bucket's offsets over the blob's own radii (spec 3.8.3), as (0, dx, dy, dz): the
    /// R is the blob's own, known only to the builder, so Core carries the offsets and writes 0 for it.</summary>
    private static (double R, double Dx, double Dy, double Dz)? ParseSize(string text)
    {
        var t = text.Replace(" ", "", StringComparison.Ordinal);
        if (!t.StartsWith("R+(", StringComparison.Ordinal) || !t.EndsWith(')')) return null;
        var p = t[3..^1].Split(',');
        if (p.Length != 3) return null;
        var n = new double[3];
        for (var i = 0; i < 3; i++)
            if (!double.TryParse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture, out n[i])) return null;
        return (0.0, n[0], n[1], n[2]);
    }

    /// <summary>The instance's own Params: its geometry with every <c>.X</c> STRING value resolved to its side (a hanger
    /// <c>cop.shoulder.X:edge.lower</c> on the right lames is the right cop's), so the builder never resolves a side
    /// itself.</summary>
    private static JsonObject SideParams(JsonObject g, string side)
    {
        var copy = (JsonObject)g.DeepClone();
        foreach (var key in copy.Select(kv => kv.Key).ToList())
            if (Str(copy[key]) is { } text && text.Contains(".X", StringComparison.Ordinal))
                copy[key] = text.Replace(".X", "." + side, StringComparison.Ordinal);
        return copy;
    }

    private static string Resolved(string name, string? side)
        => side is not null && name.Contains(".X", StringComparison.Ordinal) ? name.Replace(".X", "." + side, StringComparison.Ordinal) : name;

    private static string Sided(string name, string side) => name.EndsWith(".X", StringComparison.Ordinal) ? name[..^1] + side : name;

    /// <summary>The parts a keyed name means for one instance: its own side's for a <c>.X</c> name on a sided asset, both
    /// sides' on an unsided one, the name itself otherwise.</summary>
    private static IEnumerable<string> SideKeys(string key, string? side)
    {
        if (!key.EndsWith(".X", StringComparison.Ordinal)) return new[] { key };
        return side is not null ? new[] { key[..^1] + side } : new[] { key[..^1] + "R", key[..^1] + "L" };
    }

    private static IReadOnlyList<(double S, double V)> Keys(JsonNode? node)
    {
        var keys = new List<(double S, double V)>();
        if (node is JsonArray arr)
            foreach (var k in arr)
                if (k is JsonArray pair && pair.Count == 2 && Num(pair[0]) is { } s && Num(pair[1]) is { } v) keys.Add((s, v));
        return keys.OrderBy(k => k.S).ToList();
    }

    private static List<string> Selectors(JsonNode? node)
        => node is JsonArray arr ? arr.Select(Str).Where(s => s is not null).Select(s => s!).ToList() : new List<string>();

    internal static double? Num(JsonNode? n) => n is JsonValue v && GradeRung.TryNumber(v, out var d) && double.IsFinite(d) ? d : null;

    internal static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    // ---- 4. K3: the people's stratum rules -------------------------------------------------------------------------

    /// <summary>
    /// K3 (spec 3.8.16): each <c>substitute</c> rule, in file order, removes its stratum's coverage over its <c>at</c>
    /// selectors from every instance of that stratum (an instance left with no coverage goes), and, when it names a
    /// <c>to</c> asset, wears that asset once, dressed by the idiom of the first asset it replaced (its edge kits and
    /// surface calls then bind on the substitute's own anchors: the light idiom's rivet rows become the harness studs). A
    /// hang whose hanger was a removed asset re-seats on the fit's <c>reseat</c> edge, keeping its own idiom.
    ///
    /// THE CARRY IS RESOLVED HERE, at the moment of replacing: the replaced asset's idiom as the outfit dresses it
    /// (D123, with <paramref name="wornOutermost"/>, the outermost stratum before any rule ran). It is never read back
    /// from the replaced draft later, because a rule (this one, emptying its cover, or a later rule of the same stratum:
    /// the Versyn's torso rule, then its arms rule) may remove that draft, and a removed draft is never dressed, so its
    /// idiom would be "" and the harness would lose its studs with no word said. A replaced asset that resolves to no
    /// idiom is one notice: the substitute then draws undressed, named, never silently plain.
    /// </summary>
    private static void Substitute(List<Draft> drafts, RaceLayerFit fit, string weight, string slot, string outfitId, string baseMaterial,
                                   string itemMaterial, GearLayersConfig cfg, int wornOutermost, string outfitIdiom,
                                   GearLayersCatalog catalog, GearDetailsConfig? details, List<string> notices)
    {
        var removed = new List<string>();
        foreach (var rule in fit.Substitute)
        {
            var at = LayerCoverage.Compile(rule.At, cfg, out var errors);
            foreach (var e in errors) notices.Add($"[layers] {fit.SourceFile} substitute {rule.Stratum}: {e}");
            var hit = drafts.Where(d => !d.IsPlaceholder && d.Stratum == rule.Stratum && d.Replaces is null
                                        && CoverAlgebra.Overlaps(d.Cover, at)).ToList();
            if (hit.Count == 0) continue;
            foreach (var d in hit)
            {
                d.Cover = CoverAlgebra.Subtract(d.Cover, at);
                if (d.Cover.Count == 0 && d.Kind is not ("hang" or "strap" or "drape"))
                {
                    drafts.Remove(d);
                    removed.Add(GearLayers.BaseOf(d.AssetId));
                }
            }
            if (rule.To is { } to && !drafts.Any(d => d.Arch?.Id == to))
            {
                // The replaced asset's own idiom notice (if it has none) is said once in step 5 when it survives; here a
                // scratch list keeps it from being said twice, and the substitute's own loss is said instead.
                var carried = IdiomOf(hit[0], wornOutermost, outfitIdiom, catalog, details, new List<string>());
                if (carried.Length == 0)
                    notices.Add($"[layers] {fit.SourceFile} substitute {rule.Stratum}: '{to}' replaces {hit[0].PieceId}, which resolves " +
                                "to no idiom, so the substitute carries none and draws undressed (K3: a miss of the data)");
                var place = rule.Place is null ? new JsonObject() : (JsonObject)rule.Place.DeepClone();
                foreach (var d in Drafts(to, place, new JsonObject(), weight, slot, outfitId, baseMaterial, itemMaterial, cfg,
                                         $"{fit.SourceFile} substitute {rule.Stratum}", notices))
                {
                    d.Replaces = hit[0];
                    if (!d.IsPlaceholder) d.Idiom = carried;
                    drafts.Add(d);
                }
            }
        }
        if (fit.Reseat is not { } reseat || removed.Count == 0) return;
        foreach (var d in drafts.Where(d => d.Kind == "hang"))
            if (Str(d.Params["hanger"]) is { } hanger && hanger.IndexOf(':') is var c and > 0
                && removed.Contains(GearLayers.BaseOf(hanger[..c])))
                d.Params["hanger"] = reseat;
    }

    // ---- 5. idioms and calls -------------------------------------------------------------------------------------

    /// <summary>D123: the asset's own idiom, else the outfit's on the outermost stratum (below trim and worn, which are
    /// dressed by their own maps: a belt is leather on any coat), else its stratum's map by SURFACE family (RA fix 12)
    /// or kind. None is one notice (an undressed asset is a miss of the data, never silently plain).</summary>
    private static string IdiomOf(Draft d, int outermost, string outfitIdiom, GearLayersCatalog catalog, GearDetailsConfig? details,
                                  List<string> notices)
    {
        // Row W3: paint is dressed by nothing. An idiom's calls are modules and edge kits seated on the asset's own built
        // surface, and paint builds none (it is colour on the surface beneath), so it takes no idiom and is never the
        // outermost stratum an outfit's idiom dresses (Outermost).
        if (d.IsPlaceholder || d.Kind == GearGrammar.PaintKind) return "";
        if (!string.IsNullOrEmpty(d.OwnIdiom)) return d.OwnIdiom!;
        if (d.Ord == outermost && outfitIdiom.Length > 0) return outfitIdiom;
        var family = details is not null && details.ByMaterial.TryGetValue(d.Material, out var f) ? f : d.Material;
        if (IdiomResolver.IdiomOf(d.Stratum, family, d.Kind, null, catalog) is { } idiom) return idiom;
        notices.Add($"[layers] {d.PieceId}: stratum '{d.Stratum}' gives no idiom for surface family '{family}' or kind '{d.Kind}'");
        return "";
    }

    /// <summary>An asset's own dressing at the tier: its idiom's surface calls (a call that names a host binds only that
    /// host), its edge kit per class (the outfit's <c>idiomOverrides</c> applied; an inner or covered class takes nothing),
    /// and its archetype's children (keyed by state for a cowl).</summary>
    private static void DressOwn(Draft d, int tier, IReadOnlyDictionary<string, IReadOnlyDictionary<int, string>> overrides,
                                 GearLayersConfig cfg, GearDetailsConfig details, List<string> notices)
    {
        if (d.Idiom.Length > 0)
        {
            if (!details.Idioms.TryGetValue(d.Idiom, out var idiom))
                notices.Add($"[layers] {d.PieceId}: idiom '{d.Idiom}' is not in the detail library; it draws its idiom's miss");
            else
            {
                foreach (var call in idiom.Surface)
                    if ((call.Host is not { } h || HostMatches(h, d, cfg, details)) && call.ResolveAt(tier, d.PieceId, "face.outer") is { } r)
                        d.Details.Add(r);
                foreach (var cls in GearGrammar.EdgeClasses)
                {
                    if (!GearGrammar.EdgeTakesModules(cls)) continue;
                    var kitId = OverrideKit(overrides, cls, tier) ?? (idiom.Edges.TryGetValue(cls, out var k) ? k : null);
                    if (kitId is null) continue;
                    if (!details.TrimKits.TryGetValue(kitId, out var kit))
                    {
                        notices.Add($"[layers] {d.PieceId}: edge '{cls}' names trim kit '{kitId}', which the library does not have");
                        continue;
                    }
                    foreach (var call in kit.Calls)
                        if (call.ResolveAt(tier, d.PieceId, "edge." + cls) is { } r) d.EdgeKit.Add(r);
                }
            }
        }
        var children = d.Params["children"] switch
        {
            JsonArray a => a,
            JsonObject byState when d.State is not null => byState[d.State] as JsonArray,
            _ => null,
        };
        if (children is null) return;
        foreach (var node in children)
        {
            if (node is not JsonObject c) continue;
            var call = SelectorParser.ParseCall(c, out var error);
            if (call is null)
            {
                notices.Add($"[layers] {d.PieceId}: a child call does not parse ({error})");
                continue;
            }
            if (call.ResolveAt(tier, d.PieceId, "face.outer") is { } r) d.Details.Add(r);
        }
    }

    /// <summary>The outfit's <c>idiomOverrides</c> kit for an edge class at a tier: the entry at the highest tier key at or
    /// below the tier, or null.</summary>
    private static string? OverrideKit(IReadOnlyDictionary<string, IReadOnlyDictionary<int, string>> overrides, string cls, int tier)
    {
        if (!overrides.TryGetValue(cls, out var byTier)) return null;
        string? kit = null;
        foreach (var t in byTier.Keys.OrderBy(t => t))
            if (t <= tier) kit = byTier[t];
        return kit;
    }

    /// <summary>A call's host (spec 3.7.3, <see cref="GearGrammar.HostKinds"/>) against an instance: <c>asset</c> its
    /// archetype or side-resolved id, <c>stratum</c>, <c>kind</c>, or <c>material</c> its SURFACE family (or its palette
    /// material, so <c>leather</c> names a leather bracer either way).</summary>
    internal static bool HostMatches((string Kind, string Value) host, LayerInstance l, GearLayersConfig? cfg, GearDetailsConfig details)
        => HostMatches(host, l.AssetId, l.Stratum, l.Kind, l.Material, l.Cover, cfg, details);

    private static bool HostMatches((string Kind, string Value) host, Draft d, GearLayersConfig? cfg, GearDetailsConfig details)
        => HostMatches(host, d.AssetId, d.Stratum, d.Kind, d.Material, d.Cover, cfg, details);

    private static bool HostMatches((string Kind, string Value) host, string assetId, string stratum, string kind, string material,
                                    IReadOnlyList<CoverCell> cover, GearLayersConfig? cfg, GearDetailsConfig details) => host.Kind switch
    {
        "asset" => host.Value == assetId || host.Value == GearLayers.BaseOf(assetId),
        "stratum" => host.Value == stratum,
        "kind" => host.Value == kind,
        "material" => host.Value == material || details.ByMaterial.TryGetValue(material, out var f) && host.Value == f,
        "encloses" => host.Value == "limb" && EnclosesLimb(cover, cfg),
        _ => false,
    };

    /// <summary>A limb part (<c>arm.*</c>, <c>leg.*</c>, <c>wing.*</c> (CR2: the owner's 2026-12-09 "count wings as a
    /// limb" call, scoped to this one match - the other callers of the same prefix rule, <see
    /// cref="CutLines.LowerIsLowS"/>, <c>LookRecipe</c> and <c>RaceTree</c>, are a later, fuller generalization, not
    /// widened here)) whose coverage holds more than 180 degrees of
    /// theta round some sampled station (21 stations, 5-degree steps: T56's own WornnessTests sampling). F2-1(b)'s
    /// agreement test (<c>BodyFieldTests.CoreEnclosesLimbAgreesWithThePeopleFieldOnTheHeavyFigure</c>) pins this
    /// against the engine's <c>AssetField.PeopleField.Encloses</c> on the heavy figure at T1-T4. <paramref name="cfg"/>
    /// is null only for the handful of legacy callers that never had a <c>GearLayersConfig</c> to hand (<see
    /// cref="TagDetails.For"/>'s own default); the cap-vs-tube region lookup below is skipped for them (encloses:limb
    /// hosting for those callers is coarser, same-part-blob only, exactly as it read before this fix).</summary>
    private static bool EnclosesLimb(IReadOnlyList<CoverCell> cover, GearLayersConfig? cfg)
    {
        foreach (var part in cover.Select(c => c.Part).Distinct(StringComparer.Ordinal))
        {
            if (!(part.StartsWith("arm.", StringComparison.Ordinal) || part.StartsWith("leg.", StringComparison.Ordinal)
                  || part.StartsWith("wing.", StringComparison.Ordinal))) continue;
            // A blob cell on this part (a cap seated over a joint, never a closed tube) is excluded, so a sided
            // archetype that happens to carry a blob companion on the same part never reads as a limb tube.
            if (cover.Any(c => c.Part == part && c.Blob)) continue;
            // A CAP, not a tube (request F2-1(b)): the engine's own reading excludes a part whose coverage ALSO holds
            // a body-geometry blob (the deltoid ball) riding the SAME BONE as it, which Core cannot ask directly (its
            // CoverCell carries no skeleton bone, by design: "pure coverage algebra, no geometry", this file's own
            // header). gear-layers.json's region table already pairs a loft region with its joint-cap companion
            // (humanoid-kit.json's "with": [{"part": "deltoid.X"}] on "shoulderCap.X", whose companion "deltoid.X" IS
            // that bone-riding blob, per the kit's own part geometry): any region whose own host is this part and
            // names a companion is excluded here when that companion's part is ALSO present in this same coverage,
            // which is the region authoring's own expression of "a cap sits over this part's joint", read without
            // reaching into the kit or the body mesh at all.
            if (cfg is not null && cfg.Regions.Values.Any(r => string.Equals(r.Host, part, StringComparison.Ordinal)
                                            && r.With.Any(w => cover.Any(c => string.Equals(c.Part, w.Host, StringComparison.Ordinal)))))
                continue;
            for (var k = 0; k <= 20; k++)
            {
                var s = Math.Min(k / 20.0, 1 - 1e-6);
                var arc = 0;
                for (var t = 0; t < 72; t++)
                    if (LayerCoverage.Contains(cover, part, s, t * 5.0)) arc++;
                if (arc * 5.0 > 180) return true;
            }
        }
        return false;
    }

    /// <summary>
    /// The outfit idiom's bracket and signature MODULE calls (sil3 from step 3, sig4 at step 4; spec 3.8.10): a call that
    /// names a host binds every instance that host names, at any stratum (the spangenhelm's dagged aventail); one that
    /// names none binds the outermost stratum's instances the outfit's idiom dresses. A call the variant removes
    /// (<c>sig4:&lt;module&gt;.&lt;variant&gt;@&lt;asset&gt;</c>) skips that host. A call that binds nothing is a MISS
    /// (D186: it binds on Planoman and not here) unless the people's <c>dress</c> for the idiom names stand-ins, which
    /// are bound instead, once per phase.
    ///
    /// W7 (request AR3-7): a call that NAMES A HOST may still be worn by ANOTHER slot's outfit (a cloak clasp on the
    /// collar a helmet publishes), which this outfit alone cannot see. So the miss notice is said here exactly as
    /// before (every existing caller of <see cref="GearLayers.Resolve"/>, which never retries, is byte-equal), AND the
    /// call is returned as PENDING with that EXACT notice line, so a caller that opts in
    /// (<see cref="GearLayers.Resolve"/>'s <c>details</c> parameter) can retract it if the whole figure turns out to
    /// have the host after all - silent in the outfit that is not the one wearing it, a miss only when no slot
    /// anywhere has it (the row's own words). A host-less call means THIS outfit's own outermost stratum; there is no
    /// "another slot" for it to mean, so it is never pending.
    /// </summary>
    private static List<PendingBracket> BindBracket(List<Draft> drafts, IdiomRow idiom, int step, int outermost, string idiomId, List<string> removed,
                                                     RaceLayerFit? fit, string where, GearLayersConfig cfg, GearDetailsConfig details, List<string> notices)
    {
        var standIns = fit is not null && fit.Dress.TryGetValue(idiomId, out var dress) ? dress : null;
        var dressUsed = new HashSet<string>(StringComparer.Ordinal);
        var pending = new List<PendingBracket>();
        foreach (var (entry, phase) in Bracket(idiom, step))
        {
            if (entry.Call is not { } call) continue;
            if (Bind(drafts, call, phase, step, outermost, idiomId, removed, cfg, details) > 0) continue;
            var list = standIns is null ? null : phase == "sil3" ? standIns.Sil3 : standIns.Sig4;
            if (list is { Count: > 0 })
            {
                if (dressUsed.Add(phase))
                    foreach (var stand in list)
                        if (stand.Call is { } sc) Bind(drafts, sc, phase, step, outermost, idiomId, removed, cfg, details);
                continue;
            }
            var missLine = $"[layers] {where}: {phase} call {call.Module}.{call.VariantAt(step)} binds no asset (D186: a miss)";
            notices.Add(missLine);
            if (call.Host is not null) pending.Add(new PendingBracket(call, phase, step, where, missLine));
        }
        return pending;
    }

    private static int Bind(List<Draft> drafts, ModuleCall call, string phase, int step, int outermost, string idiomId,
                            List<string> removed, GearLayersConfig cfg, GearDetailsConfig details)
    {
        var bound = 0;
        foreach (var d in drafts)
        {
            if (d.IsPlaceholder) continue;
            var hosted = call.Host is { } h ? HostMatches(h, d, cfg, details) : d.Ord == outermost && d.Idiom == idiomId;
            if (!hosted) continue;
            if (removed.Contains($"{phase}:{call.Module}.{call.VariantAt(step)}@{d.AssetId}")) continue;
            if (call.ResolveAt(step, d.PieceId, call.At.Length > 0 ? call.At : "face.outer") is { } r)
            {
                d.Details.Add(r);
                bound++;
            }
        }
        return bound;
    }

    /// <summary>D125: the item's tag row that hosts on this layer (TagDetails.ForRows, over the rows chosen once for the
    /// outfit): a module row's call joins its details; a paramShift row moves one numeric parameter of its kind by its
    /// bounded step (n1 + 1: finer lames over the same span), never a thickness. A later row that also reaches this layer
    /// is skipped with one notice (spec 3.8.17, D21).</summary>
    private static LayerInstance Tagged(string itemId, IReadOnlyList<TagDetailRow> rows, LayerInstance l, GearLayersConfig cfg, GearDetailsConfig details,
                                        List<string> notices)
    {
        var (module, shift) = TagDetails.ForRows(itemId, rows, l, cfg, details, notices);
        if (module is not null) l = l with { Details = l.Details.Append(module).ToList() };
        if (shift is { } sh && sh.Kind == l.Kind)
        {
            var p = (JsonObject)l.Params.DeepClone();
            p[sh.Param] = (Num(p[sh.Param]) ?? (sh.Param == "n1" ? 1 : 0)) + sh.Add;
            l = l with { Params = p };
        }
        return l;
    }

    // ---- sealing ------------------------------------------------------------------------------------------------

    /// <summary>A draft as its immutable instance, every required member set explicitly (SC-A0, RA fixes 2-4). The weight,
    /// tier and slot are the outfit's, set by <see cref="Finish"/> (or by the worn builder).</summary>
    private static LayerInstance Seal(Draft d) => new(
        d.PieceId, d.AssetId, d.Stratum, d.Ord, d.Ply, d.Kind, "", d.Cover, d.Delta, d.Material, d.Surface, 0, "",
        d.Idiom, d.Details.ToList(), d.Params)
    {
        EdgeKit = d.EdgeKit.ToList(),
        State = d.State,
        Group = d.Group,
        HemParts = HemPartsOf(d),
        Profile = d.Profile,
        // Unmeasured here, on purpose: a sealed draft has no tier yet and the item's tag rows join it after sealing, so its
        // face reach is measured by Measured, the composer's last step (Finish, and the worn builder), and nowhere else.
        FaceReach = 0,
    };

    private static LayerInstance Seal(Draft d, string weight, int tier, string slot)
        => Seal(d) with { Weight = weight, Tier = tier, EquipSlot = slot };

    /// <summary>Request AR/3 (ARfix2): an instance with its tier set and every call bound, its face reach measured from the
    /// detail library (<see cref="StrataPlacer.FaceReachOf"/>); 0 with no library (it then carries no calls) and on a miss's
    /// placeholder (it covers nothing). The one place the composer sets <see cref="LayerInstance.FaceReach"/>.</summary>
    private static LayerInstance Measured(LayerInstance l, GearDetailsConfig? details, GearLayersConfig cfg, List<string> notices)
        => l with { FaceReach = details is null || l.Kind == GearLayers.PlaceholderKind ? 0 : StrataPlacer.FaceReachOf(l, details, cfg, notices) };

    /// <summary>SC-A0's hem rule (RA fix 3): the bottom boundary of a shell, patch or head shell is a hem on every part it
    /// covers; a hang's is its panel's hem (the builder's per-part id <c>panel</c>); a cop's rim and a lame's lower edges
    /// are <c>lower</c>, never a hem.</summary>
    private static IReadOnlyList<string> HemPartsOf(Draft d) => d.Kind switch
    {
        "shell" or "patch" or "headShell" => CoverAlgebra.Parts(d.Cover),
        "hang" => new[] { "panel" },
        _ => Array.Empty<string>(),
    };

    private static LayeredOutfit Finish(string slot, string outfitId, string weight, int step, int variant, string material, string race,
                                        List<LayerInstance> layers, GearDetailsConfig? details, GearLayersConfig cfg, List<string> notices,
                                        IReadOnlyList<PendingBracket>? pending = null)
    {
        var placed = StrataPlacer.Ordered(layers.Select(l => Measured(l with { Weight = weight, Tier = step, EquipSlot = slot }, details, cfg, notices))).ToList();
        var draft = new LayeredOutfit(slot, outfitId, weight, step, variant, material, race, placed, "", notices) { Pending = pending ?? [] };
        return draft with { StructureKey = ArmorSentence.Key(draft) };
    }
}
